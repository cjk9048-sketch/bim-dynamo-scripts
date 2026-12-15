"""함께 처리 화면 시험 (실제 WebView2 · 작은 창 · 실제 Api · 실제 도우미 프로세스).

    python viewer_test\\check_home_cluster.py [시험폴더]

설정 파일(cluster.json)은 시험 폴더로 돌림 → 쓰는 사람 설정은 안 건드림. 파일 창은 안 띄움(고르기 = 시험 폴더).
처음 화면 [도우미 모드] (공유 폴더 없음 → «함께 처리» 화면으로) → 공유 폴더 고르기 → 내 매핑에 쓰기 → 도우미 모드 켬 →
도우미 목록에 이 PC → 매핑 화면 «함께 처리 · 도우미 1대» · 예상 시간 줄어듦 → 끔 → 도우미 프로세스 끝.
"""
import json
import os
import shutil
import sys
import tempfile
import time
from pathlib import Path

os.environ['RV_CLUSTER_SAMEHOST'] = '1'          # 같은 PC 도우미도 셈 (시험)
sys.path.insert(0, os.path.abspath(os.path.join(os.path.dirname(__file__), '..')))
import webview  # noqa: E402
from roadview import app as A  # noqa: E402

ROOT = os.path.abspath(sys.argv[1]) if len(sys.argv) > 1 else tempfile.mkdtemp(prefix='rv_clu_ui_')
BOARD = os.path.join(ROOT, 'board')
FAIL = []


def ok(name, cond, val=None):
    if not cond:
        FAIL.append(name)
    print(('통과 ' if cond else '실패 ') + name + ('' if val is None else ' · ' + json.dumps(val, ensure_ascii=False)[:220]))
    sys.stdout.flush()


def cfg():
    try:
        return json.loads(A.CLUSTER_CFG.read_text(encoding='utf-8'))
    except (OSError, ValueError):
        return {}


def run(w, api):
    J = w.evaluate_js

    def wait(expr, t=30, step=0.4):
        t0 = time.time()
        while time.time() - t0 < t:
            try:
                if J(expr):
                    return True
            except Exception:
                pass
            time.sleep(step)
        return False
    txt = lambda i: J('(document.getElementById("%s") || {}).textContent || ""' % i)          # noqa: E731
    vis = lambda i: J('(() => { const e = document.getElementById("%s"); return !!(e && !e.closest(".hide") && e.offsetParent); })()' % i)   # noqa: E731
    on = lambda i: J('document.getElementById("%s").classList.contains("on")' % i)           # noqa: E731
    click = lambda i: J('document.getElementById("%s").click()' % i)                          # noqa: E731
    try:
        ok('화면 준비', wait('!!window.RVCluster && !!window.RV', 20))
        time.sleep(1.5)
        ok('왼쪽 맨 밑 [설정] (톱니바퀴) · 접힘 = 병렬 처리 · 연결 점검 숨김', vis('bSet') and txt('bSet').strip() == '설정' and not vis('bHelper') and not vis('bCheck')
           and J('(() => { const s = document.getElementById("bSet").getBoundingClientRect(), o = document.getElementById("bOpen").getBoundingClientRect(); return s.top > o.bottom; })()'))
        click('bSet')
        ok('[설정] 누르면 두 단추 펼침', vis('bHelper') and vis('bCheck') and J('document.querySelectorAll("#setBox > button").length') == 4 and vis('bNas') and vis('bKeys'))
        click('bSet')
        ok('다시 누르면 접힘', not vis('bHelper') and not vis('bCheck'))
        click('bSet')
        ok('[병렬 처리] 보임 · 꺼짐 · 접힘', vis('bHelper') and not on('bHelper') and txt('bHelper').strip() == '병렬 처리'
           and J('!!document.getElementById("bHelper").closest("#side")') and not vis('cUse'), txt('bHelper'))
        ok('옛 «함께 처리» 화면 · 메뉴 없음', not J('!!document.getElementById("pageCluster")') and not J('!!document.querySelector(".nav[data-page=cluster]")'))
        # 큰 카드 = 움직이는 3D 드론 + 영상 바탕 (사진 안 씀 · JACK 1127 «애니메이션으로»)
        wait("[...document.querySelectorAll('.hero .art')].every((a) => a.classList.contains('g3on'))", 10)
        r = J("[...document.querySelectorAll('.hero .art')].map((a) => [a.classList.contains('g3on'), !!a.querySelector('img.photo'), a.classList.contains('phon')])")
        ok('큰 카드 둘 = 움직이는 3D 드론 (사진 없음)', len(r) == 2 and all(x[0] and not x[1] and not x[2] for x in r), r)
        # 누르면 펼침 → 메인 / 참여 고르기 (JACK 1215) · 다시 누르면 접힘
        click('bHelper')
        ok('누르면 펼침 · 메인 / 참여 두 단추', wait('!document.getElementById("cPanel").classList.contains("hide")', 5) and vis('cUse') and vis('cHelp')
           and txt('cUse').startswith('메인') and txt('cHelp').startswith('참여') and J('document.getElementById("bHelper").getAttribute("aria-expanded")') == 'true')
        click('bHelper')
        ok('다시 누르면 접힘', not vis('cUse'))
        click('bHelper')
        # 공유 폴더 없이 참여 → 알림 · 안 켜짐
        click('cHelp'); time.sleep(0.8)
        ok('도우미 안 켜짐', api._helper is None and not on('cHelp'))
        ok('«공유 폴더 먼저»', wait('document.getElementById("cUseSub").textContent.indexOf("공유 폴더") >= 0', 5), txt('cUseSub'))
        # 공유 폴더 고르기 (파일 창 대신 시험 폴더)
        click('cPick')
        ok('공유 폴더 칸', wait('document.getElementById("cBoard").value === %s' % json.dumps(BOARD), 10), J('document.getElementById("cBoard").value'))
        ok('설정 저장 · 공유 폴더', cfg().get('board') == BOARD, cfg())
        ok('게시판 폴더 만듦', os.path.isdir(os.path.join(BOARD, 'helpers')) and os.path.isdir(os.path.join(BOARD, 'runs')))
        ok('켜 둔 도우미 없음 글', vis('cEmpty'), txt('cEmpty'))
        click('cUse')
        ok('메인 켬', wait('document.getElementById("cUse").classList.contains("on")', 5) and cfg().get('use') is True, cfg())
        ok('왼쪽 단추 글 «메인» · [설정] 에도', wait('document.getElementById("cState").textContent.indexOf("메인") === 0', 5) and on('bHelper') and on('bSet') and txt('sState') == '메인', txt('cState'))
        # 도우미 모드 켬 → 실제 도우미 프로세스 · 게시판 심장박동 → 목록
        click('cHelp')
        ok('도우미 켬 (단추)', wait('document.getElementById("cHelp").classList.contains("on")', 5))
        ok('설정 저장 · 도우미', cfg().get('helper') is True, cfg())
        ok('참여 켜면 메인 꺼짐 (둘 중 하나)', wait('!document.getElementById("cUse").classList.contains("on")', 5) and cfg().get('use') is False, cfg())
        hp = api._helper.proc.pid if api._helper else None
        ok('도우미 프로세스', bool(hp) and api._helper.alive(), hp)
        ok('도우미 목록 (1)', wait('document.getElementById("cCnt").textContent === "(1)" && !!document.querySelector("#cList .share:not(.gone)")', 60),
           [txt('cCnt'), txt('cList')])
        ok('이 PC 상태 글', wait('document.getElementById("cMe").textContent.indexOf("기다리는 중") >= 0', 20), txt('cMe'))
        ok('목록 글 (코어 · GB)', '코어' in txt('cList') and 'GB' in txt('cList'), txt('cList'))
        ok('빈 글 숨김', not vis('cEmpty'))
        # 처음 화면 단추도 켜짐
        ok('왼쪽 단추 켜짐', wait('document.getElementById("bHelper").classList.contains("on")', 10), txt('bHelper'))
        ok('왼쪽 단추 글 «참여»', wait('document.getElementById("cState").textContent.indexOf("참여") === 0', 10), txt('cState'))
        # 메인 고르면 참여 꺼짐 → 다시 참여 (목록 · 매핑 화면 시험용으로 둘 다 필요 = 같은 PC 도우미는 시험에서만)
        click('cUse')
        ok('메인 고르면 참여 꺼짐', wait('document.getElementById("cUse").classList.contains("on") && !document.getElementById("cHelp").classList.contains("on")', 10)
           and cfg().get('use') is True and cfg().get('helper') is False and api._helper is None, cfg())
        api.helper_toggle(True)                      # 시험: 메인 PC 에 도우미를 직접 띄움 (화면에서는 못 함)
        hp_b = api._helper.proc.pid if api._helper else None
        # 매핑 화면 «함께 처리» 줄 · 예상 시간
        J('RVMap.open()')
        ok('매핑 화면 «함께 처리» 줄', wait('document.getElementById("mClu").textContent === "켜짐"', 10) and vis('mClu'), [txt('mClu'), txt('mCluSub')])
        ok('«참여 PC 1대»', wait('document.getElementById("mCluSub").textContent === "참여 PC 1대"', 60), txt('mCluSub'))
        ph = [{'name': 'P%03d.JPG' % i, 'lat': 37.0 + i * 1e-5, 'lon': 127.0 + i * 1e-5, 'look_lat': 37.0 + i * 1e-5, 'look_lon': 127.0 + i * 1e-5, 'rtk': 50}
              for i in range(100)]
        J('RVMap._test.setPhotos("C:/시험", %s, "C:/시험_결과")' % json.dumps(ph))
        J('document.querySelector("#mQ button[data-q=normal]").click()')
        e_on = txt('mEst')
        ok('예상 시간에 PC 2대', 'PC 2대' in e_on, e_on)
        click('mClu')
        ok('매핑 화면에서 끔', wait('document.getElementById("mClu").textContent === "꺼짐"', 5) and cfg().get('use') is False, cfg())
        e_off = txt('mEst')
        def num(t):                                  # 예상 시간 «1시간 54분» · «8분» → 분
            m = __import__('re').search(r'(?:(\d+)시간)?\s*(?:(\d+)분)?', t.split('사진')[0].replace('예상 시간', ''))
            return int(m.group(1) or 0) * 60 + int(m.group(2) or 0)
        ok('함께 처리가 예상 시간을 줄임', num(e_on) < num(e_off) and 'PC 2대' not in e_off, [e_on, e_off])
        click('mClu')
        ok('다시 켬 (참여 중이었으면 참여 끔)', wait('document.getElementById("mClu").textContent === "켜짐"', 10) and cfg().get('use') is True and api._helper is None, cfg())
        J('RVMap.close()')
        ok('프로세스 %s 끝' % hp_b, not A_alive(hp_b))
        # 참여 켰다 끔 → 프로세스 끝 · 게시판에서 빠짐
        click('cHelp')
        ok('참여 다시 켬', wait('document.getElementById("cHelp").classList.contains("on")', 10) and api._helper is not None)
        hp = api._helper.proc.pid
        click('cHelp')
        ok('도우미 끔 (단추)', wait('!document.getElementById("cHelp").classList.contains("on")', 10))
        ok('설정 저장 · 도우미 끔', cfg().get('helper') is False, cfg())
        ok('도우미 프로세스 끝', api._helper is None and not A_alive(hp), hp)
        time.sleep(2)
        ok('이 PC 상태 글 비움', txt('cMe') == '', txt('cMe'))
        # 다시 켰다 끄기 (빠르게 두 번 · 남는 프로세스 없음)
        click('cHelp'); time.sleep(1.5)
        hp2 = api._helper.proc.pid if api._helper else None
        click('cHelp'); time.sleep(2.0)
        ok('다시 켰다 끄기', hp2 is not None and api._helper is None, hp2)
        for pid in (hp, hp2):
            if pid:
                ok('프로세스 %d 없음' % pid, not A_alive(pid))
    finally:
        if api._helper:
            api._helper.stop()
            api._helper = None
        w.destroy()


def A_alive(pid):
    from roadview.cluster import _pid_alive
    time.sleep(0.5)
    return _pid_alive(pid)


def main():
    shutil.rmtree(ROOT, ignore_errors=True)
    os.makedirs(ROOT, exist_ok=True)
    A.CLUSTER_CFG = Path(ROOT) / 'cluster.json'       # 쓰는 사람 설정 대신
    api = A.Api()
    api.pick_folder = lambda: BOARD                     # 파일 창 대신
    api.pick_mapping_folder = lambda: None
    w = webview.create_window('시험', A.HOME_HTML.resolve().as_uri(), js_api=api, width=1500, height=920, minimized=True)
    api._window = w
    webview.start(run, (w, api), gui='edgechromium', private_mode=True)
    print('== %d 실패' % len(FAIL), FAIL)
    return 1 if FAIL else 0


if __name__ == '__main__':
    sys.exit(main())
