"""DH 연동 «바뀐 것만 넣기»(CAPS ADD · DhEdit.pas) 시험 — EPANET 을 실제로 띄워 통로로 묶음을 보낸다.

사용: python -X utf8 tools/linkadd.py <Epanet2w_DH.exe> <출력 폴더> [큰 관망 관 수(8700)]

격자 관망(배수지 1 · 절점 W×H · [TITLE] 에 표식 «DHDOCK t1»)을 /dhlink 로 띄우고:
  ① 더하기(ADDJUNC · ADDPIPE · 꺾인 점) ② 관 나누기(SETPIPE + ADDPIPE) ③ 옮기기 · 값(MOVENODE · SETJUNC)
  ④ 지우기(DELLINK · DELNODE) ⑤ 모두 아니면 하나도 안(중간 줄이 틀리면 아무것도 안 바뀜) ⑥ 표식 다름
  ⑦ 붙은 링크가 있는 절점 지우기 ⑧ 숫자 틀림(쉼표 소수점) ⑨ 사람이 고친 것으로 안 침(CHANGED 없음 · RELOAD 받음)
  ⑩ RUN 이 넣은 관까지 해석 · 표식 ⑪ 큰 관망에서 «묶음 → ADDOK» 과 «RELOAD → PONG» 시간
을 EXPORT 로 받은 INP 와 통로 답으로 확인한다. APPDATA · TEMP 는 출력 폴더 안으로(사용자 설정을 안 건드림).
좌표 · 이름은 모두 지어낸 값.
"""
import os
import re
import subprocess
import sys
import time

import win32con
import win32gui

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import linktest as lt  # noqa: E402


def grid(path, w, h, token, demands=False):
    L = ['[TITLE]', 'DH linkadd %d x %d' % (w, h), 'DHDOCK ' + token, '', '[JUNCTIONS]']
    for y in range(h):
        for x in range(w):
            L.append('J%d_%d 10 0.002' % (x, y))
    L += ['', '[RESERVOIRS]', 'R1 60', '', '[PIPES]']
    n = 1
    L.append('P1 R1 J0_0 100 400 110 0 Open')
    for y in range(h):
        for x in range(w):
            if x + 1 < w:
                n += 1
                L.append('P%d J%d_%d J%d_%d 100 300 110 0 Open' % (n, x, y, x + 1, y))
            if y + 1 < h:
                n += 1
                L.append('P%d J%d_%d J%d_%d 100 300 110 0 Open' % (n, x, y, x, y + 1))
    if demands:      # 수요 범주 둘(J1_1 — 검토 1211 H1)
        L += ['', '[DEMANDS]', 'J1_1	0.001		;home', 'J1_1	0.002		;shop']
    L += ['', '[OPTIONS]', ' Units LPS', ' Headloss H-W', '', '[TIMES]', ' Duration 0', '',
          '[COORDINATES]', 'R1 -100 0']
    for y in range(h):
        for x in range(w):
            L.append('J%d_%d %d %d' % (x, y, x * 100, y * 100))
    L += ['', '[END]', '']
    with open(path, 'w', encoding='ascii', newline='\r\n') as f:
        f.write('\n'.join(L))
    return n


def read_inp(path):
    """INP → {'token', 'junc': {id: (elev, dem)}, 'pipes': {id: (n1, n2, len, dia, rough, loss, st)},
    'coords': {id: (x, y)}, 'verts': {id: [(x, y)]}}"""
    d = {'token': '', 'junc': {}, 'pipes': {}, 'coords': {}, 'verts': {}, 'demands': {}}
    sec = ''
    with open(path, encoding='cp949', errors='replace') as f:
        for raw in f:
            line = raw.split(';')[0].strip()
            if not line:
                continue
            if line.startswith('['):
                sec = line.upper()
                continue
            t = line.split()
            if sec == '[TITLE]' and line.startswith('DHDOCK '):
                d['token'] = line[7:].strip()
            elif sec == '[JUNCTIONS]':
                d['junc'][t[0]] = (float(t[1]), float(t[2]) if len(t) > 2 else 0.0)
            elif sec == '[PIPES]':
                d['pipes'][t[0]] = (t[1], t[2], float(t[3]), float(t[4]), float(t[5]),
                                    float(t[6]) if len(t) > 6 else 0.0, t[7] if len(t) > 7 else 'Open')
            elif sec == '[COORDINATES]':
                d['coords'][t[0]] = (float(t[1]), float(t[2]))
            elif sec == '[VERTICES]':
                d['verts'].setdefault(t[0], []).append((float(t[1]), float(t[2])))
            elif sec == '[DEMANDS]':
                d['demands'].setdefault(t[0], []).append(float(t[1]))
    return d


class Run:
    def __init__(self, exe, out, recv, name, w, h, demands=False):
        from guitest import App
        self.exe, self.out, self.recv = exe, out, recv
        self.inp = os.path.join(out, name + '.inp')
        self.pipes = grid(self.inp, w, h, 't1', demands)
        envdir = os.path.join(out, 'env_' + name)
        del lt.GOT[:]
        self.t_open = time.time()
        # guitest.App — APPDATA · TEMP 를 출력 폴더 안으로 · 속성 창 고치기(lt.edit_prop)에 씀
        self.app = App(exe, args=[self.inp, '/dhlink=%X' % recv], appdata=envdir, tempdir=envdir)
        self.proc = self.app.proc
        hello = lt.wait_for(lambda s: s.startswith('HELLO '), 180)
        if not hello:
            raise RuntimeError('HELLO 없음')
        self.main = int(hello.split()[1], 16)
        lt.pump(1.0)
        self.n_exp = 0

    def send(self, text):
        return lt.send(self.main, self.recv, text)

    def batch(self, lines, sec=30):
        """묶음 보내고 ADDOK · ADDFAIL 을 기다림 → (답, 왕복 ms)"""
        t0 = time.time()
        ok = self.send('\n'.join(lines))
        if not ok:
            return None, 0
        got = lt.wait_for(lambda s: s.startswith('ADDOK') or s.startswith('ADDFAIL'), sec, t0)
        return got, (time.time() - t0) * 1000

    def export(self):
        self.n_exp += 1
        p = os.path.join(self.out, 'exp_%d.inp' % self.n_exp)
        t0 = time.time()
        self.send('EXPORT ' + p)
        got = lt.wait_for(lambda s: s.startswith('EXPORTED') or s.startswith('EXPORTFAIL'), 60, t0)
        if not got or not got.startswith('EXPORTED'):
            raise RuntimeError('EXPORT 안 됨: %s' % got)
        return read_inp(p)

    def changed_since(self, t0):
        return any(t >= t0 and s == 'CHANGED' for t, s in lt.GOT)

    def close(self):
        try:
            win32gui.PostMessage(self.main, win32con.WM_CLOSE, 0, 0)
            self.proc.wait(15)
        except Exception:
            pass
        if self.proc.poll() is None:
            self.proc.kill()


def near(a, b, tol=1e-6):
    return abs(a - b) <= tol


def small(exe, out, recv):
    r = Run(exe, out, recv, 'small', 6, 5)
    chk = lt.check
    try:
        caps = [s for t, s in lt.GOT if s.startswith('CAPS ')]
        chk(bool(caps) and 'ADD' in caps[0].split()[1:], 'CAPS 에 ADD: %s' % caps[:1])
        d0 = r.export()
        chk(d0['token'] == 't1' and 'J0_0' in d0['junc'], '처음 관망 · 표식 t1')

        # ① 더하기 — 새 절점 둘 · 새 관 둘(꺾인 점 둘) · 표식 t2(바탕 t1)
        t0 = time.time()
        got, ms = r.batch(['ADDJUNC X1 150.5 -40.25 12.5 0.003',
                           'ADDJUNC X2 250 -40 13 0 PAT1',
                           'ADDPIPE PX1 J0_0 X1 120.75 150 120 10,-20;100.5,-30.25 0 Open',
                           'ADDPIPE PX2 X1 X2 99.5 100 110 - 0.2 Closed',
                           'MARK t2 t1'])
        chk(got is not None and got.startswith('ADDOK 5 ') and got.endswith(' t2'), '① 더하기 ADDOK: %s · 왕복 %d ms' % (got, ms))
        lt.pump(0.6)
        chk(not r.changed_since(t0), '① 사람이 고친 것으로 안 침(CHANGED 없음)')
        d = r.export()
        chk(d['token'] == 't2', '① 표식 t2: %s' % d['token'])
        chk('X1' in d['junc'] and near(d['junc']['X1'][0], 12.5) and near(d['junc']['X1'][1], 0.003), '① X1 표고 · 수요: %s' % (d['junc'].get('X1'),))
        chk(d['coords'].get('X1') == (150.5, -40.25), '① X1 자리: %s' % (d['coords'].get('X1'),))
        p = d['pipes'].get('PX1')
        chk(p is not None and p[:2] == ('J0_0', 'X1') and near(p[2], 120.75) and near(p[3], 150) and near(p[4], 120), '① PX1 끝 · 길이 · 관경 · 조도: %s' % (p,))
        chk(d['verts'].get('PX1') == [(10.0, -20.0), (100.5, -30.25)], '① PX1 꺾인 점 차례: %s' % (d['verts'].get('PX1'),))
        p2 = d['pipes'].get('PX2')
        chk(p2 is not None and near(p2[5], 0.2) and p2[6].upper() == 'CLOSED' and 'PX2' not in d['verts'], '① PX2 부손실 · 상태 · 꺾인 점 없음: %s' % (p2,))

        # ② 관 나누기 — P2(J0_0 → J1_0)를 앞 토막(J0_0 → XS)과 뒤 토막(XS → J1_0)으로
        got, ms = r.batch(['ADDJUNC XS 50 0 10',
                           'SETPIPE P2 J0_0 XS 50 -',
                           'ADDPIPE P2T XS J1_0 50 300 110 - 0 Open',
                           'MARK t3 t2'])
        chk(got is not None and got.startswith('ADDOK'), '② 나누기 ADDOK: %s · 왕복 %d ms' % (got, ms))
        d = r.export()
        chk(d['pipes']['P2'][:3] == ('J0_0', 'XS', 50.0) and near(d['pipes']['P2'][3], 300), '② 앞 토막 끝 · 길이(값은 그대로): %s' % (d['pipes']['P2'],))
        chk(d['pipes'].get('P2T', ('',))[:2] == ('XS', 'J1_0'), '② 뒤 토막: %s' % (d['pipes'].get('P2T'),))

        # ③ 옮기기 · 값 — J1_1 옮김 · 표고 · 수요 · 붙은 관 길이와 꺾인 점
        got, ms = r.batch(['MOVENODE J1_1 130 120', 'SETJUNC J1_1 11.25 0.004',
                           'SETPIPE P5 J1_0 J1_1 125.5 110,60', 'MARK t4 t3'])
        d = r.export()
        chk(got is not None and got.startswith('ADDOK') and d['coords'].get('J1_1') == (130.0, 120.0) and near(d['junc']['J1_1'][0], 11.25)
            and near(d['junc']['J1_1'][1], 0.004) and near(d['pipes']['P5'][2], 125.5) and d['verts'].get('P5') == [(110.0, 60.0)],
            '③ 옮기기 · 값 · 붙은 관: %s · %s · %s' % (got, d['coords'].get('J1_1'), d['pipes'].get('P5')))

        # ④ 지우기 — 관 먼저 · 절점
        got, ms = r.batch(['DELLINK PX2', 'DELNODE X2', 'MARK t5 t4'])
        d = r.export()
        chk(got is not None and got.startswith('ADDOK') and 'PX2' not in d['pipes'] and 'X2' not in d['junc'] and 'X2' not in d['coords'],
            '④ 지우기: %s' % got)

        # ⑤ 모두 아니면 하나도 안 — 둘째 줄의 끝 절점이 없음
        got, ms = r.batch(['ADDJUNC Y1 0 -300 9', 'ADDPIPE PY1 Y1 NOPE 10 100 110 -', 'MARK t6 t5'])
        d = r.export()
        chk(got is not None and got.startswith('ADDFAIL t6 2 ') and 'Y1' not in d['junc'] and d['token'] == 't5', '⑤ 중간 줄 틀림 → 하나도 안 바뀜: %s' % got)

        # ⑥ 표식 다름 — 바탕이 지금 것이 아님
        got, ms = r.batch(['ADDJUNC Z1 0 -400 9', 'MARK t7 tWRONG'])
        d = r.export()
        chk(got is not None and got.startswith('ADDFAIL t7 2 ') and 'Z1' not in d['junc'] and d['token'] == 't5', '⑥ 표식 다름: %s' % got)

        # ⑦ 붙은 링크가 있는 절점 지우기
        got, ms = r.batch(['DELNODE J2_2', 'MARK t8 t5'])
        d = r.export()
        chk(got is not None and got.startswith('ADDFAIL t8 1 ') and 'J2_2' in d['junc'], '⑦ 붙은 링크가 있는 절점: %s' % got)

        # ⑧ 숫자 틀림(쉼표 소수점 · 모르는 명령 · 이름 겹침)
        got1, _ = r.batch(['ADDJUNC W1 1,5 2 3', 'MARK t9 t5'])
        got2, _ = r.batch(['ADDJUNC J0_0 1 2 3', 'MARK t9 t5'])
        got3, _ = r.batch(['ADDJUNC j0_0 1 2 3', 'MARK t9 t5'])
        got4, _ = r.batch(['FOO 1', 'MARK t9 t5'])
        got5, _ = r.batch(['ADDJUNC * 1 2 3', 'MARK t9 t5'])      # 재검토 1211 ③ «*» = «그대로» 표시라 이름 아님
        d = r.export()
        chk(all(g is not None and g.startswith('ADDFAIL') for g in (got1, got2, got3, got4, got5)) and 'W1' not in d['junc'] and '*' not in d['junc'] and d['token'] == 't5',
            '⑧ 숫자 · 이름 겹침(대소문자 무관) · 모르는 명령 · «*» 이름: %s | %s | %s | %s | %s' % (got1, got2, got3, got4, got5))

        # ⑨ MARK 만 · 그 뒤 RELOAD 는 거절 안 됨(사람이 고친 것이 남지 않음)
        got, ms = r.batch(['MARK t10 t5'])
        d = r.export()
        chk(got is not None and got.startswith('ADDOK 1 ') and d['token'] == 't10', '⑨ MARK 만: %s' % got)
        t0 = time.time()
        r.send('RELOAD ' + r.inp)
        r.send('PING')
        pong = lt.wait_for(lambda s: s == 'PONG' or s == 'RELOADNO', 60, t0)
        d = r.export()
        chk(pong == 'PONG' and d['token'] == 't1' and 'X1' not in d['junc'], '⑨ 묶음 뒤 RELOAD 받음(RELOADNO 아님): %s · 표식 %s' % (pong, d['token']))

        # ⑩ RUN — 넣은 관까지 해석 · 해석 INP 의 표식
        got, ms = r.batch(['ADDJUNC X1 150 -40 12 0.003', 'ADDPIPE PX1 J0_0 X1 120 150 120 -', 'MARK t11 t1'])
        t0 = time.time()
        r.send('RUN')
        run = lt.wait_for(lambda s: s.startswith('RUN ') or s.startswith('RUNFAIL'), 60, t0)
        ok = False
        if run and run.startswith('RUN '):
            tin = run[4:].split('|')[0]
            dr = read_inp(tin)
            ok = dr['token'] == 't11' and 'PX1' in dr['pipes'] and 'X1' in dr['junc']
        chk(got is not None and got.startswith('ADDOK') and ok, '⑩ RUN 이 넣은 관까지 · 표식 t11: %s' % run)
    finally:
        r.close()


def human(exe, out, recv):
    """검토 1211 H1 · M3 · H2 — 사람이 EPANET 에서 고친 상태(아직 캐드로 안 감)에서 묶음:
    ⑫ 수요 범주 둘인 절점 — SETJUNC 표고만(수요 «*») = 범주 그대로 · 수요를 보내면 거절
    ⑬ 사람이 관 조도를 고침 → 캐드 묶음은 관경만(«*» 칸) → 조도는 사람 값 · 관경은 캐드 값
    ⑭ 그 묶음 뒤 CHANGED 가 다시 옴(캐드가 EXPORT 로 받아 가게 — 묶음은 다시 읽기처럼 거절되지 않음)"""
    r = Run(exe, out, recv, 'human', 4, 3, demands=True)
    chk = lt.check
    try:
        d0 = r.export()
        chk(sorted(d0['demands'].get('J1_1', [])) == [0.001, 0.002], '⑫ 처음 J1_1 수요 범주 둘: %s' % d0['demands'].get('J1_1'))
        got, _ = r.batch(['SETJUNC J1_1 12.5 *', 'MARK h2 t1'])
        d = r.export()
        chk(got is not None and got.startswith('ADDOK') and abs(d['junc']['J1_1'][0] - 12.5) < 1e-9 and sorted(d['demands'].get('J1_1', [])) == [0.001, 0.002],
            '⑫ 표고만(수요 «*») → 범주 그대로: %s · 표고 %s · 범주 %s' % (got, d['junc']['J1_1'][0], d['demands'].get('J1_1')))
        got, _ = r.batch(['SETJUNC J1_1 * 0.5', 'MARK h3 h2'])
        d = r.export()
        chk(got is not None and got.startswith('ADDFAIL h3 1 ') and sorted(d['demands'].get('J1_1', [])) == [0.001, 0.002] and d['token'] == 'h2',
            '⑫ 범주 둘인 절점의 수요 → 거절 · 그대로: %s' % got)
        # ⑬ 사람이 P3 조도(속성 창 7번째 줄)를 90 으로 — 캐드로 아직 안 감(EXPORT 안 함)
        t_edit = time.time()
        shown = lt.edit_prop(r.app, r.main, recv, 'LINK', 'P3', 7, '90')
        lt.pump(0.8)
        changed1 = r.changed_since(t_edit)
        t_b = time.time()
        got, ms = r.batch(['SETPIPE P3 * * * * 250 * * *', 'MARK h4 h2'])
        lt.pump(1.0)
        changed2 = r.changed_since(t_b)
        d = r.export()
        p3 = d['pipes'].get('P3')
        chk(bool(shown) and got is not None and got.startswith('ADDOK') and p3 is not None and abs(p3[3] - 250) < 1e-9 and abs(p3[4] - 90) < 1e-9,
            '⑬ 사람이 고친 조도 90 그대로 · 관경만 250: %s · 관 %s' % (got, p3))
        chk(changed1 and changed2, '⑭ 사람 고침 → CHANGED · 그 뒤 묶음 끝에도 CHANGED 다시(EXPORT 전): %s · %s' % (changed1, changed2))
        # EXPORT 로 받아 간 뒤의 묶음에는 CHANGED 가 없음(남은 고침 없음)
        t_c = time.time()
        got, _ = r.batch(['MOVENODE J0_0 1 1', 'MARK h5 h4'])
        lt.pump(1.0)
        chk(got is not None and got.startswith('ADDOK') and not r.changed_since(t_c), '⑭ 받아 간 뒤의 묶음엔 CHANGED 없음: %s' % got)

        # ⑮ 재검토 1211 중간 — 사람 고침 뒤 캐드가 6초 동안 응답 없음(이 시험이 메시지를 안 받음 · 5초 넘으면 Windows 가 «멈춘 창»
        #    으로 보고 곧 실패) → EPANET 은 포기하지 않고 2초마다 다시 → 응답하면 CHANGED 가 옴(전: 8번 · 약 2초 뒤 포기)
        r.export()                                          # 고침 표시를 끈 상태에서
        shown = edit_prop_nopump(r.app, r.main, recv, 'LINK', 'P3', 7, '80')
        t_h = time.time()
        time.sleep(6.0)                                     # 메시지를 안 받음 = 응답 없는 캐드
        late = lt.wait_for(lambda s: s == 'CHANGED', 5, t_h)
        chk(bool(shown) and late == 'CHANGED', '⑮ 캐드가 6초 응답 없어도 CHANGED 를 포기 안 함 → 응답하면 옴: %s (%.1f초)' %
            (late, (next((t for t, s in lt.GOT if t >= t_h and s == 'CHANGED'), t_h) - t_h)))

        # ⑯ 재검토 1211 낮음 ② — 고친 것이 남은 채 묶음 → 묶음 끝 CHANGED 를 캐드가 못 받음(4초 응답 없음) → 다시 보내 옴
        t_b = time.time()
        r.send('\n'.join(['MOVENODE J0_0 2 2', 'MARK h6 h5']))
        time.sleep(4.0)
        again = lt.wait_for(lambda s: s == 'CHANGED', 5, t_b)
        chk(again == 'CHANGED', '⑯ 묶음 끝 CHANGED 를 못 받아도 다시 옴: %s' % again)
        r.export()
    finally:
        r.close()


def edit_prop_nopump(app, main_hwnd, recv, kind, oid, row, value):
    """lt.edit_prop 와 같되 값을 넣고 Enter 를 보낸 뒤 메시지를 받지 않고 돌아옴(곧 이어 «응답 없는 캐드»를 흉내 내려고)."""
    import win32api
    got = lt.prop_window(app, main_hwnd, recv, kind, oid)
    if not got:
        return None
    pe, pgrid, fedit, rh = got
    for _ in range(25):
        win32gui.PostMessage(pgrid, win32con.WM_KEYDOWN, win32con.VK_UP, 0x00480001)
        win32gui.PostMessage(pgrid, win32con.WM_KEYUP, win32con.VK_UP, 0xC0480001)
    lt.pump(0.6)
    gw = win32gui.GetClientRect(pgrid)[2]
    lp = win32api.MAKELONG(gw * 3 // 4, row * rh + rh // 2)
    win32gui.PostMessage(pgrid, win32con.WM_LBUTTONDOWN, win32con.MK_LBUTTON, lp)
    win32gui.PostMessage(pgrid, win32con.WM_LBUTTONUP, 0, lp)
    lt.pump(0.6)
    shown = bool(win32gui.IsWindow(fedit) and win32gui.IsWindowVisible(fedit))
    if shown:
        win32gui.SendMessage(fedit, win32con.WM_SETTEXT, 0, value)
        win32gui.PostMessage(fedit, win32con.WM_CHAR, 13, 0x001C0001)
    return shown


def big(exe, out, recv, pipes):
    import math
    w = max(2, int(round(math.sqrt(pipes / 2.0))))
    h = max(2, int(round(pipes / 2.0 / w)))
    r = Run(exe, out, recv, 'big', w, h)
    try:
        print('큰 관망: 관 %d · 여는 데 %.1f s' % (r.pipes, time.time() - r.t_open))
        # 새 선 하나 = 절점 하나 + 관 나눔 + 새 관(캐드의 «선 하나 그림»과 같은 꼴)
        times, ep = [], []
        for k in range(5):
            tok, base = 'b%d' % (k + 1), ('t1' if k == 0 else 'b%d' % k)
            # 가로 관 P(2+2k) = J k_0 → J k+1_0 를 가운데 NXk 에서 나누고 NXk 에서 아래로 새 관
            got, ms = r.batch(['ADDJUNC NX%d %d 0 10' % (k, 50 + k * 100),
                               'SETPIPE P%d J%d_0 NX%d 50 -' % (2 + 2 * k, k, k),
                               'ADDPIPE PT%d NX%d J%d_0 50 300 110 - 0 Open' % (k, k, k + 1),
                               'ADDJUNC NY%d %d -100 10' % (k, 50 + k * 100),
                               'ADDPIPE PN%d NX%d NY%d 100 150 110 -' % (k, k, k),
                               'MARK %s %s' % (tok, base)])
            times.append(ms)
            if got and got.startswith('ADDOK'):
                ep.append(int(got.split()[2]))
            lt.check(got is not None and got.startswith('ADDOK'), '⑪ 큰 관망 묶음 %d: %s · 왕복 %d ms' % (k + 1, got, ms))
        # 견줌: 같은 관망을 RELOAD → PONG
        rl = []
        for k in range(3):
            t0 = time.time()
            r.send('RELOAD ' + r.inp)
            r.send('PING')
            pong = lt.wait_for(lambda s: s == 'PONG' or s == 'RELOADNO', 120, t0)
            rl.append((time.time() - t0) * 1000)
            lt.check(pong == 'PONG', '⑪ RELOAD %d: %s · %d ms' % (k + 1, pong, rl[-1]))
        print('== 큰 관망(관 %d): 묶음 왕복 %s ms(EPANET 처리 %s ms) · RELOAD→PONG %s ms'
              % (r.pipes, [int(t) for t in times], ep, [int(t) for t in rl]))
        return times, ep, rl
    finally:
        r.close()


def main():
    exe, out = sys.argv[1:3]
    pipes = int(sys.argv[3]) if len(sys.argv) > 3 else 8700
    os.makedirs(out, exist_ok=True)
    recv = lt.make_receiver()
    small(exe, out, recv)
    human(exe, out, recv)
    big(exe, out, recv, pipes)
    lt.summary()
    sys.exit(1 if lt.FAILS else 0)


if __name__ == '__main__':
    main()
