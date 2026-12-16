"""3D 매핑 보기 · AI 부대공 «미확인 구간 · 직접 추가» 시험 (JACK 1214): check_map3d_ai.py 의 시험 관로 · 가짜 결과 · 가짜 프로그램 API 를 빌려 씀.
AI 엔진은 쓰지 않음 — 가짜 결과에 미확인 구간 (cls unk) 둘 · 직접 입력 (kind manual) 하나를 더한 data/ai_budae_test.js.

    python -X utf8 -I check_map3d_ai_unk.py --out <3D 매핑 결과 폴더 (check_map3d_ai 와 같은 것)> --shots <그림 폴더>

  g  ai_budae.merge · keep_polys (화면 없음): 직접 입력 · 해당 없음은 남고 옛 미확인 (고르기 전) 은 새 결과로 바뀜 · 사람이 고른 넓이 = 도면 좌표 다각형
  u  미확인 줄 = «미확인 · 넓이 · 추정» · 종류 고르기 칸 (포장 넷 + 해당 없음) · 단추 «미확인» (있을 때만) · 머리줄 수에 들어감 · 수량엔 안 들어감
     해당 없음 → 아님 (수량 그대로) · 다시 «종류 고르기» → 미확인 · 아스팔트 → 맞음 + 수량에 겹친 넓이 더함
  d  직접 입력 줄 (먼저 · «직접 입력» 표 · 지우기) · 수량 = 그 관에 그대로 · [추가] (종류 · 수량 · 메모 · 단위 m / m²) · 0 은 안내만 · [저장] 자료 · 지우기 → 수량 되돌림
  b  브라우저 (웹 공유): 직접 추가 칸 없음 · 직접 입력 줄은 보이고 지우기 없음 · 미확인 줄에 고르기 칸 없음
  모든 쪽 JS 오류 0
"""
import argparse
import json
import os
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)
sys.path.insert(0, HERE)
sys.path.insert(0, REPO)
from cdp import Edge  # noqa: E402
import check_edit as ce  # noqa: E402
import check_map3d_ai as T  # noqa: E402
from check_map3d_ug import J, R, cat_open, errs, report, serve, shot, ui_click  # noqa: E402

KQ = ['bd_curb', 'bd_wall', 'bd_wallA', 'bd_sidewalk', 'bd_asphalt', 'bd_concrete', 'bd_unpaved', 'bd_etc', 'bd_etcL']


def merge_check():
    from roadview import ai_budae as A
    sq = lambda x0, y0, x1, y1: [[x0, y0, 0], [x1, y0, 0], [x1, y1, 0], [x0, y1, 0]]   # noqa: E731
    old = {'origin': [100.0, 200.0, 0], 'features': [
        {'id': 'm1', 'cls': 'curb', 'kind': 'manual', 'pts': [], 'qty': 5, 'status': 'ok'},
        {'id': 'f1', 'cls': 'unk', 'kind': 'area', 'pts': sq(0, 0, 2, 2), 'status': 'no'},
        {'id': 'f2', 'cls': 'unk', 'kind': 'area', 'pts': sq(5, 0, 7, 2), 'status': 'ai'},
        {'id': 'f3', 'cls': 'asphalt', 'kind': 'area', 'pts': sq(10, 0, 12, 2), 'status': 'ok', 'attrs': {'from': 'unk'}},
        {'id': 'f4', 'cls': 'curb', 'kind': 'line', 'pts': [[0, 0, 0], [3, 0, 0]], 'status': 'ok'}]}
    kp = A.keep_polys(old)
    report('g 사람이 고른 넓이 = 해당 없음 · 맞음 넓이만 (직접 입력 · 선 · 고르기 전 뺌) · 도면 좌표', len(kp) == 2 and kp[0][0] == [100.0, 200.0] and kp[1][0] == [110.0, 200.0], str(kp))
    new = {'features': [{'cls': 'unk', 'kind': 'area', 'pts': sq(5, 0, 7, 2), 'status': 'ai'},
                        {'cls': 'asphalt', 'kind': 'area', 'pts': sq(20, 0, 22, 2), 'status': 'ai'}]}
    nu = new['features'][0]
    m, kept = A.merge(old, new)
    ids = [f.get('id') for f in m['features']]
    un = [f for f in m['features'] if f['cls'] == 'unk' and f.get('status') == 'ai']   # 옛 f2 는 버리고 새 미확인 하나 (빈 id 를 다시 쓸 수 있음)
    ok = kept == 4 and 'm1' in ids and 'f1' in ids and 'f3' in ids and len(un) == 1 and un[0] is nu and len(ids) == 6 and len(set(ids)) == 6
    report('g merge: 직접 입력 · 해당 없음 · 맞음 남김 · 옛 미확인 (고르기 전) 은 새 결과로 · id 안 겹침', ok, str(ids))


def extend(ai, A):
    """가짜 결과 + 미확인 둘 (uk1 고르기 전 · uk2 해당 없음 · 관 A 띠 안) + 직접 입력 하나 (관 B · 보도블록 7.5 m²)."""
    rect = lambda s0, s1, t0, t1: [(s0, t0), (s1, t0), (s1, t1), (s0, t1)]   # noqa: E731
    o = ai['origin']
    mp = T.read_js(os.path.join(OUT, 'data', 'mapping.js'))['origin']
    P = T.read_js(os.path.join(OUT, 'data', 'pipes.js'))
    po = P.get('origin') or {'E': mp[0], 'N': mp[1]}
    TX, TY = po['E'] - mp[0], po['N'] - mp[1]
    xy = lambda st: [[round(A(s, t)[0] + TX - T.AI_OFF[0], 4), round(A(s, t)[1] + TY - T.AI_OFF[1], 4), None] for s, t in st]   # noqa: E731
    e = json.loads(json.dumps(ai))
    e['classes']['unk'] = '미확인'
    e['features'] += [
        {'id': 'uk1', 'cls': 'unk', 'kind': 'area', 'pts': xy(rect(56, 59, -0.3, 0.3)), 'height': None, 'conf': 0.0, 'src': ['zone'],
         'attrs': {'state': '모름', 'material': '', 'photo': None, 'area': 1.8, 'guess': '풀 · 나무'}, 'status': 'ai', 'note': '인식 안 됨'},
        {'id': 'uk2', 'cls': 'unk', 'kind': 'area', 'pts': xy(rect(2, 4, -0.3, 0.3)), 'height': None, 'conf': 0.0, 'src': ['zone'],
         'attrs': {'state': '모름', 'material': '', 'photo': None, 'area': 1.2, 'guess': ''}, 'status': 'no', 'note': '인식 안 됨'},
        {'id': 'm1', 'cls': 'sidewalk', 'kind': 'manual', 'pts': [], 'qty': 7.5, 'height': None, 'conf': 1, 'src': ['manual'],
         'attrs': {'state': '모름', 'material': '', 'photo': None, 'unit': 'm²', 'pipe': 1}, 'status': 'ok', 'note': '시험 보도'}]
    assert o == e['origin']
    # 원본 드론 사진 근거 (JACK 1214) — as1 에 근거 그림 · 결과에 판단 근거 · 알림
    from PIL import Image
    os.makedirs(os.path.join(OUT, 'data', 'ai_photo'), exist_ok=True)
    Image.new('RGB', (48, 48), (40, 200, 90)).save(os.path.join(OUT, 'data', 'ai_photo', 'test_1.jpg'))
    for f in e['features']:
        if f['id'] == 'as1':
            f['src'] = f['src'] + ['photo']
            f['attrs'].update(pcrop='data/ai_photo/test_1.jpg', pname='DJI_TEST_0001.JPG')
    e['basis'] = 'photo'
    e['notes'] = ['연석 판정 신뢰 낮음 · 수직 촬영']
    return e


def totals(ed, inp):
    ed.js('__t.look(0, 30, 60, 60, 0)')
    ed.frames(3)
    if J(ed, "document.getElementById('qtyBox').hidden || document.getElementById('qtyBox').dataset.view !== 'budae'"):
        ui_click(ed, inp, 'qkBudae')
        ed.frames(3)
    return {k: J(ed, "__ai.q('%s', true)" % k) for k in KQ}


def same(a, b, skip=(), tol=1e-3):
    return all(abs(a[k] - b[k]) <= tol for k in KQ if k not in skip)


def main():
    global OUT
    ap = argparse.ArgumentParser()
    ap.add_argument('--out', required=True)
    ap.add_argument('--shots', required=True)
    a = ap.parse_args()
    try:
        sys.stdout.reconfigure(encoding='utf-8')
    except (AttributeError, ValueError):
        pass
    OUT, SD = os.path.abspath(a.out), os.path.abspath(a.shots)
    os.makedirs(SD, exist_ok=True)
    print('== g merge (화면 없음)')
    merge_check()
    T.prep(OUT)
    ai, ai_txt, (A, Bf, TX, TY) = T.make_data(OUT)
    tp = os.path.join(OUT, 'data', 'ai_budae_test.js')
    srv, base = serve(OUT)
    ed = Edge(os.path.join(SD, '_prof'), T.WIN, gl=False).__enter__()
    inp = ce.Inp(ed)
    try:
        print('== 바탕 수량 (미확인 · 직접 입력 없는 결과)')
        report('열림', T.page(ed, base + 'index_ai_host.html'))
        ed.js('localStorage.clear()')
        T.page(ed, base + 'index_ai_host.html')
        cat_open(ed, inp, 'hd_ai')
        q0 = totals(ed, inp)
        report('바탕 수량 읽힘', all(v == v for v in q0.values()), str({k: round(v, 2) for k, v in q0.items()}))
        report('옛 꼴 결과 = 미확인 단추 숨김 · 직접 입력 0', J(ed, "document.getElementById('aiK_unk').hidden") and J(ed, '__map3d.ai.st().man') == 0)

        e = extend(ai, A)
        open(tp, 'w', encoding='utf-8').write('window.RV_AI = ' + json.dumps(e, ensure_ascii=False) + ';\n')
        T.page(ed, base + 'index_ai_host.html')
        st = J(ed, '__map3d.ai.st()')
        report('u 결과 읽힘 (후보 12 · 직접 입력 1)', st['n'] == 12 and st['man'] == 1, '%s · %s' % (st['n'], st['man']))
        errs(ed, '열기')

        print('== u 미확인 구간')
        cat_open(ed, inp, 'hd_ai')
        ed.frames(2)
        kd = J(ed, "[...document.querySelectorAll('#aiKinds .tg')].filter((b) => !b.hidden).map((b) => [b.dataset.k, Number(b.querySelector('.n').textContent)])")
        report('u 단추 일곱 (미확인 1 · 해당 없음 뺌)', len(kd) == 7 and dict(kd).get('unk') == 1, str(kd))
        report('u 머리줄 «확인 전 8» (가짜 결과 7 + 미확인 구간 1)', J(ed, "document.getElementById('aiTag').textContent") == '확인 전 8', J(ed, "document.getElementById('aiTag').textContent"))
        t1 = J(ed, "__ai.row('uk1').querySelector('.aiGo').textContent")
        report('u 줄 글 «미확인 · 1.8 m² · 풀 · 나무 추정» (신뢰도 없음)', t1.startswith('미확인 · 1.8 m²') and '풀 · 나무 추정' in t1 and '%' not in t1, t1)
        report('u 고르기 전 = 상태 표 없음', J(ed, "__ai.row('uk1').querySelectorAll('.tag').length") == 0)
        opts = J(ed, "[...__ai.row('uk1').querySelectorAll('select option')].map((o) => o.value)")
        report('u 종류 고르기 칸 = 포장 넷 + 해당 없음', opts == ['', 'sidewalk', 'asphalt', 'concrete', 'unpaved', '_name', 'none'] and J(ed, "__ai.row('uk1').querySelector('select').value") == '', str(opts))
        report('u 해당 없음 줄 = «해당 없음» 표 · 고르기 칸 값 none', J(ed, "__ai.row('uk2').querySelector('.tag').textContent") == '해당 없음' and
               J(ed, "__ai.row('uk2').querySelector('select').value") == 'none')
        report('u 맞음 · 아님 단추 없음 (미확인 줄)', J(ed, "!__ai.row('uk1').querySelector('.aiOk') && !__ai.row('uk1').querySelector('.aiNo')"))
        q1 = totals(ed, inp)
        note = J(ed, "document.getElementById('qNote').textContent")
        report('u 수량 = 미확인 안 넣음 (아스팔트 그대로) · 직접 입력 보도블록 +7.5', same(q1, q0, ('bd_sidewalk',)) and abs(q1['bd_sidewalk'] - q0['bd_sidewalk'] - 7.5) < 1e-3,
               str({k: round(q1[k] - q0[k], 3) for k in KQ}))
        report('u 수량 메모 «미확인 구간 1건 뺌 · 직접 입력 1건»', '미확인 구간 1건 뺌' in note and '직접 입력 1건' in note, note)
        shot(ed, SD, 'u1_미확인_목록.png')
        cat_open(ed, inp, 'hd_ai')
        ed.js("__ai.setSel('uk1', 'none')")
        ed.frames(2)
        f = J(ed, "__map3d.ai.feat('uk1')")
        report('u 해당 없음 → 아님 · 머리줄 «확인 전 7»', f['st'] == 'no' and f['cls'] == 'unk' and J(ed, "document.getElementById('aiTag').textContent") == '확인 전 7')
        ed.js("__ai.setSel('uk1', '')")
        ed.frames(2)
        report('u 다시 «종류 고르기» → 미확인 · «미확인 8»', J(ed, "__map3d.ai.feat('uk1').st") == 'ai' and J(ed, "document.getElementById('aiTag').textContent") == '확인 전 8')
        ed.js("__ai.setSel('uk1', 'asphalt')")
        ed.frames(2)
        f = J(ed, "__map3d.ai.feat('uk1')")
        report('u 아스팔트 고름 → 아스팔트 · 맞음', f['cls'] == 'asphalt' and f['st'] == 'ok', str(f and (f['cls'], f['st'])))
        q2 = totals(ed, inp)
        report('u 수량: 아스팔트 + 1.8 (겹친 넓이) · 나머지 그대로', same(q2, q1, ('bd_asphalt',)) and abs(q2['bd_asphalt'] - q1['bd_asphalt'] - 1.8) < 1e-3,
               '%.3f' % (q2['bd_asphalt'] - q1['bd_asphalt']))
        errs(ed, '미확인')

        print('== p 원본 사진 근거 (JACK 1214)')
        cat_open(ed, inp, 'hd_ai')
        nt = J(ed, "document.getElementById('aiNote').hidden ? '' : document.getElementById('aiNote').textContent")
        report('p 근거 한 줄 «근거 · 원본 사진 + 정사영상 · 연석 판정 신뢰 낮음 …»', nt.startswith('근거 · 원본 사진 + 정사영상') and '연석 판정 신뢰 낮음' in nt, nt)
        report('p 원본 근거 있는 줄만 [원본] 단추 (as1 하나)', J(ed, "document.querySelectorAll('#aiList .aiPc').length") == 1 and J(ed, "!!__ai.row('as1').querySelector('.aiPc')"))
        inp.click(*J(ed, "__ai.rect('as1', '.aiPc')"))
        ok = ed.wait_js("!document.getElementById('phBox').hidden && (document.getElementById('phImg').getAttribute('src') || '') === 'data/ai_photo/test_1.jpg' && document.getElementById('phMsg').textContent === ''", 10)
        report('p [원본] → 사진 창에 근거 그림 · 사진 이름', ok and J(ed, "document.getElementById('phName').textContent") == 'DJI_TEST_0001.JPG',
               J(ed, "document.getElementById('phName').textContent + ' · ' + document.getElementById('phMsg').textContent"))
        shot(ed, SD, 'p1_원본사진_근거.png')
        ed.js("document.getElementById('phX').click()")
        errs(ed, '원본 사진')

        print('== v 항목 자리 로드뷰 (JACK 1214)')
        cat_open(ed, inp, 'hd_ai')
        nrv = J(ed, "[...document.querySelectorAll('#aiList .aiRow')].filter((r) => !!r.querySelector('.aiRv')).length")
        nrow = J(ed, "document.querySelectorAll('#aiList .aiRow:not(.man)').length")
        report('v 도형 있는 줄마다 [로드뷰] (직접 입력 줄 없음) · 풍선 글', nrv == nrow and J(ed, "!__ai.row('m1').querySelector('.aiRv')") and
               J(ed, "__ai.row('as1').querySelector('.aiRv').title") == '이 자리 로드뷰 보기', '%s / %s' % (nrv, nrow))
        for fid in ('as1', 'c1'):
            inp.click(*J(ed, "__ai.rect('%s', '.aiRv')" % fid))
            ed.wait_js("__host.calls.some((c) => c.name === 'roadview_at')", 5)
            ed.frames(2)
            got = J(ed, "(() => { const c = __host.calls.filter((c) => c.name === 'roadview_at').pop(); return c && c.arg; })()")
            want = J(ed, "(() => { const F = __map3d.ai.feat('%s'), o = window.RV_MAPPING.origin; return [F.c[0] + o[0], F.c[1] + o[1]]; })()" % fid)
            report('v [로드뷰] (%s · %s) → roadview_at(E, N) = 그 항목 자리 (도면 좌표)' % (fid, '넓이 무게중심' if fid == 'as1' else '선 가운데'),
                   bool(got) and abs(got[0] - want[0]) < 1e-6 and abs(got[1] - want[1]) < 1e-6 and abs(got[0]) > 1000 and J(ed, '__map3d.ai.st().sel') == fid,
                   str(got and [round(v, 3) for v in got]))
            ed.js("__host.calls = __host.calls.filter((c) => c.name !== 'roadview_at')")
        errs(ed, '로드뷰')

        print('== d 직접 입력')
        cat_open(ed, inp, 'hd_ai')
        od = J(ed, '__ai.order()')
        r1 = J(ed, "(() => { const r = __ai.row('m1'); return r && [r.querySelector('.aiGo').textContent, r.querySelector('.tag').textContent, !!r.querySelector('.aiDel')]; })()")
        report('d 직접 입력 줄 = 맨 위 · «보도블록 · 7.5 m² · 시험 보도» · «직접 입력» · 지우기', od[0] == 'm1' and r1 and r1[0].startswith('보도블록 · 7.5 m²') and '시험 보도' in r1[0] and
               r1[1] == '직접 입력' and r1[2], str(r1))
        ed.js("document.getElementById('aiManBox').open = true")      # 숫자로만 넣기 = 접어 둠 (JACK 1216)
        ed.frames(1)
        report('d 직접 추가 칸 보임 (프로그램 · 관로 있음) · 종류 여섯', J(ed, "!document.getElementById('aiMan').hidden") and
               J(ed, "[...document.getElementById('aiManCls').options].map((o) => o.value)") == ['curb', 'wall', 'sidewalk', 'asphalt', 'concrete', 'unpaved'])
        ed.js("(() => { const s = document.getElementById('aiManCls'); s.value = 'asphalt'; s.dispatchEvent(new Event('change')); })()")
        report('d 단위 = 포장 m² · 연석 m', J(ed, "document.getElementById('aiManU').textContent") == 'm²')
        ed.js("(() => { const s = document.getElementById('aiManCls'); s.value = 'curb'; s.dispatchEvent(new Event('change')); })()")
        report('d 단위 연석 = m', J(ed, "document.getElementById('aiManU').textContent") == 'm')
        ed.js("document.getElementById('aiManQty').value = '0'")
        ed.js("document.getElementById('aiManAdd').scrollIntoView({ block: 'nearest' })")
        ui_click(ed, inp, 'aiManAdd')
        ed.frames(2)
        report('d 수량 0 → 안내만 (안 더함)', J(ed, '__map3d.ai.st().man') == 1 and '수량' in J(ed, "document.getElementById('toast').textContent"), J(ed, "document.getElementById('toast').textContent"))
        ed.js("document.getElementById('aiManQty').value = '12.5'; document.getElementById('aiManNote').value = '시험 메모'")
        ui_click(ed, inp, 'aiManAdd')
        ed.frames(2)
        st = J(ed, '__map3d.ai.st()')
        rows = J(ed, "[...document.querySelectorAll('#aiList .aiRow.man')].map((r) => r.querySelector('.aiGo').textContent)")
        report('d [추가] → 직접 입력 2 · 줄 «연석 · 12.5 m · 시험 메모» · 칸 비움', st['man'] == 2 and any(t.startswith('연석 · 12.5 m') and '시험 메모' in t for t in rows) and
               J(ed, "document.getElementById('aiManQty').value") == '', str(rows))
        shot(ed, SD, 'd1_직접추가.png')
        q3 = totals(ed, inp)
        report('d 수량: 연석 + 12.5 · 나머지 그대로', same(q3, q2, ('bd_curb',)) and abs(q3['bd_curb'] - q2['bd_curb'] - 12.5) < 1e-3, '%.3f' % (q3['bd_curb'] - q2['bd_curb']))
        n0 = len(J(ed, '__ai.saves()'))
        ed.js("document.getElementById('bSave').click()")
        ok = ed.wait_js('__host.calls.filter((c) => c.name === "ai_save").length > %d' % n0, 5)
        ed.frames(5)
        sv = J(ed, '__ai.saves()')
        last = sv[-1]['data'] if sv else {}
        fs = {x['id']: x for x in last.get('features', [])}
        man = [x for x in last.get('features', []) if x.get('kind') == 'manual']
        nm = [x for x in man if x['id'] != 'm1']
        report('d [저장] 자료 = 직접 입력 둘 (도형 없음 · 수량 · 메모 · 관) · uk1 아스팔트 맞음 (from unk) · uk2 해당 없음 · 14 항목',
               ok and len(man) == 2 and len(nm) == 1 and nm[0]['cls'] == 'curb' and nm[0]['qty'] == 12.5 and nm[0]['pts'] == [] and nm[0]['status'] == 'ok' and
               nm[0]['note'] == '시험 메모' and 'pipe' in nm[0]['attrs'] and fs['uk1']['cls'] == 'asphalt' and fs['uk1']['status'] == 'ok' and
               fs['uk1']['attrs'].get('from') == 'unk' and fs['uk2']['status'] == 'no' and len(fs) == 14, str(nm[:1]))
        cat_open(ed, inp, 'hd_ai')
        ed.js("__ai.rect('m1', '.aiDel')")
        inp.click(*J(ed, "__ai.rect('m1', '.aiDel')"))
        ed.frames(2)
        report('d 지우기 → 직접 입력 1 · 줄 없음', J(ed, '__map3d.ai.st().man') == 1 and J(ed, "!__ai.row('m1')"))
        q4 = totals(ed, inp)
        report('d 지우기 → 보도블록 − 7.5 (관 B 에 붙었던 것)', same(q4, q3, ('bd_sidewalk',)) and abs(q3['bd_sidewalk'] - q4['bd_sidewalk'] - 7.5) < 1e-3,
               '%.3f' % (q3['bd_sidewalk'] - q4['bd_sidewalk']))
        # 석축 = 높이 칸 (JACK 1214 · 넓이 = 길이 × 높이)
        cat_open(ed, inp, 'hd_ai')
        report('d 높이 칸 = 석축일 때만', J(ed, "document.getElementById('aiManHw').hidden"))
        ed.js("(() => { const s = document.getElementById('aiManCls'); s.value = 'wall'; s.dispatchEvent(new Event('change')); })()")
        report('d 석축 고르면 높이 칸 보임', J(ed, "!document.getElementById('aiManHw').hidden"))
        ed.js("document.getElementById('aiManQty').value = '8'; document.getElementById('aiManH').value = ''")
        ui_click(ed, inp, 'aiManAdd')
        ed.frames(2)
        report('d 석축 높이 없음 → 안내만', J(ed, '__map3d.ai.st().man') == 1 and '높이' in J(ed, "document.getElementById('toast').textContent"), J(ed, "document.getElementById('toast').textContent"))
        ed.js("document.getElementById('aiManQty').value = '8'; document.getElementById('aiManH').value = '2.5'")
        ui_click(ed, inp, 'aiManAdd')
        ed.frames(2)
        wr = J(ed, "[...document.querySelectorAll('#aiList .aiRow.man')].map((r) => r.querySelector('.aiGo').textContent).find((t) => t.indexOf('석축') === 0) || ''")
        report('d 석축 추가 → 줄 «석축 · 8.0 m · 높이 2.5»', J(ed, '__map3d.ai.st().man') == 2 and wr.startswith('석축 · 8.0 m · 높이 2.5'), wr)
        q5 = totals(ed, inp)
        report('d 수량: 석축 + 8 m · 석축 넓이 + 20 m² (8 × 2.5)', same(q5, q4, ('bd_wall', 'bd_wallA')) and abs(q5['bd_wall'] - q4['bd_wall'] - 8) < 1e-3 and
               abs(q5['bd_wallA'] - q4['bd_wallA'] - 20) < 1e-3, '%.3f · %.3f' % (q5['bd_wall'] - q4['bd_wall'], q5['bd_wallA'] - q4['bd_wallA']))
        errs(ed, '직접 입력')

        print('== n 이름 쳐 넣기 · 화면에 그려 추가 (JACK 1216)')
        cat_open(ed, inp, 'hd_ai')
        q6 = totals(ed, inp); cat_open(ed, inp, 'hd_ai')
        ed.js("__ai.setSel('uk2', '')"); ed.frames(2)                     # 해당 없음 → 다시 미확인
        ed.js("__ai.setSel('uk2', '_name')"); ed.frames(1)
        report('n 직접 입력… → 글 칸 (커서 들어감)', J(ed, "document.activeElement.className") == 'aiName')
        ed.js("(() => { const i = document.activeElement; i.value = '가드레일 밑 흙'; i.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true })); })()"); ed.frames(2)
        rw = J(ed, "[__ai.row('uk2').querySelector('.aiGo').textContent, __ai.row('uk2').querySelector('.tag').textContent]")
        report('n 이름 · 넓이 · 맞음', rw[0].startswith('가드레일 밑 흙 · 1.2 m²') and rw[1] == '맞음', str(rw))
        q7 = totals(ed, inp); cat_open(ed, inp, 'hd_ai')
        report('n 수량 = 기타 + 1.2 m² · 나머지 그대로', same(q7, q6, ('bd_etc',)) and abs(q7['bd_etc'] - q6['bd_etc'] - 1.2) < 1e-3, '%.3f' % (q7['bd_etc'] - q6['bd_etc']))
        # 아스팔트 위에 화단을 그림 → 화단 + · 아스팔트 − (같은 땅 두 번 안 셈) : 관 A 가운데 점을 따라 0.4 × 0.4 m
        ed.js("(() => { const s = document.getElementById('aiDwCls'); s.value = 'etc'; s.dispatchEvent(new Event('change')); document.getElementById('aiDwName').value = ''; document.getElementById('aiDwGo').scrollIntoView({ block: 'nearest' }); })()")
        ui_click(ed, inp, 'aiDwGo'); ed.frames(1)
        report('n 이름 없으면 그리기 안 시작', J(ed, "document.getElementById('toast').textContent").startswith('이름 먼저'))
        tri = J(ed, """(() => { const A = __map3d.ai.cells(), as = __map3d.ai.feat('uk1'), c = as.c;
            return [[c[0] - .2, c[1] - .2], [c[0] + .2, c[1] - .2], [c[0] + .2, c[1] + .2], [c[0] - .2, c[1] + .2]].map((p) => [p[0], p[1], c[2]]); })()""")
        ed.js("document.getElementById('aiDwName').value = '화단'; document.getElementById('aiDwGo').scrollIntoView({ block: 'nearest' })")
        ui_click(ed, inp, 'aiDwGo'); ed.frames(1)
        ed.js("__map3d.ai.drawPts(%s)" % json.dumps(tri)); ed.frames(2)
        e0 = J(ed, "(() => { const r = [...document.querySelectorAll('#aiList .aiRow')].find((x) => x.querySelector('.aiGo').textContent.indexOf('화단') === 0); return r && [r.dataset.id, r.querySelector('.aiGo').textContent, !!r.querySelector('.aiDel')]; })()")
        report('n 그린 것 = 줄 «화단 · 0.2 m²» · 지우기', bool(e0) and e0[1].startswith('화단 · 0.2 m²') and e0[2], str(e0))
        q8 = totals(ed, inp); cat_open(ed, inp, 'hd_ai')
        was = J(ed, "__map3d.ai.feat('uk1').cls")
        report('n 수량 합 그대로 (화단 + 0.16 · %s − 0.16)' % was, abs(q8['bd_etc'] - q7['bd_etc'] - .16) < 2e-3 and abs(q8['bd_' + was] - q7['bd_' + was] + .16) < 2e-3,
               '%.3f · %.3f' % (q8['bd_etc'] - q7['bd_etc'], q8['bd_' + was] - q7['bd_' + was]))
        shot(ed, SD, 'n1_화단.png')
        inp.click(*J(ed, "__ai.rect('%s', '.aiDel')" % e0[0])); ed.frames(2)
        q9 = totals(ed, inp)
        report('n 지우기 → 처음으로', all(abs(q9[k] - q7[k]) < 1e-6 for k in q7))
        errs(ed, '이름 · 그리기')

        print('== b 브라우저 (보기만)')
        open(tp, 'w', encoding='utf-8').write('window.RV_AI = ' + json.dumps(e, ensure_ascii=False) + ';\n')
        T.page(ed, base + 'index_ai.html')
        cat_open(ed, inp, 'hd_ai')
        ed.frames(2)
        report('b 직접 추가 칸 없음 · 직접 입력 줄 보임 (지우기 없음) · 미확인 줄 고르기 칸 없음 · [로드뷰] 없음',
               J(ed, "document.getElementById('aiMan').hidden && !!__ai.row('m1') && !__ai.row('m1').querySelector('.aiDel') && !__ai.row('uk1').querySelector('select') && "
                     "!document.querySelector('#aiList .aiRv')"))
        qb = totals(ed, inp)
        report('b 수량 = 프로그램 쪽 처음과 같음 (미확인 뺌 · 직접 입력 넣음)', same(qb, q1), str({k: round(qb[k] - q1[k], 3) for k in KQ}))
        shot(ed, SD, 'b1_브라우저.png')
        errs(ed, '브라우저')
    finally:
        open(tp, 'w', encoding='utf-8').write(ai_txt)
        try:
            ed.__exit__(None, None, None)
        finally:
            srv.shutdown()
    print()
    if R['errs']:
        print('JS 오류:')
        for w, e_ in R['errs'][:10]:
            print('  ', w, e_)
    print('모두 통과' if R['ok'] else '실패: ' + ', '.join(R['fails']))
    print('그림:', SD)
    return 0 if R['ok'] else 1


OUT = ''
if __name__ == '__main__':
    sys.exit(main())
