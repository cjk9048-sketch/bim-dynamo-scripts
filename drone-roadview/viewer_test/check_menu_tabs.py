"""결과 화면 오른쪽 칸 «위 탭 4개» 시험 (JACK 1214 · 계획_메뉴정리.md «가» 안): 3D 화면 · 360 화면 · 화면 없는 Edge.
3D = check_map3d_ai 의 시험 폴더 · 가짜 프로그램 API (index_ai_host.html) · 브라우저 (index_ai.html) · 360 = check_ui360 의 시험 폴더.

    python -X utf8 check_menu_tabs.py --out <3D 매핑 결과 폴더 (check_map3d_ai 와 같은 것)> --src360 <make_synth --trench 폴더> --work360 <빈 시험 폴더> --shots <그림 폴더>

  a  3D 프로그램: 처음 = 보기 탭 · 탭마다 보이는 카테고리 · 다른 탭 카테고리를 catSet · reveal 로 펴면 탭이 넘어감 · 진짜 마우스로 탭 누르기
     옮긴 단추 (그림 저장 · SHP 내보내기 = 내보내기 결과물 · 검사점 = 검토) 가 눌림 · 검토 탭 숫자 = AI 미확인 수 · 탭마다 그림
  b  3D 브라우저: 내보내기 탭 숨김 (탭 3) · 그림 저장 = 보기 칸 · 검사점 카테고리 없음
  m  3D 스마트폰 (?view=mobile + 터치): 탭 줄 없음 · 아래 단추 줄 그대로 · 시점 · 수량 칸이 탭에 안 가려짐 · 태블릿 (?view=tablet) = 탭 44 px 안팎
  r  360 프로그램 · 브라우저: 같은 4 탭 (사진 위치 보정 = 설계) · 옮긴 단추 · 내보내기 탭 숨김
  모든 쪽 JS 오류 0
"""
import argparse
import os
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from cdp import Edge  # noqa: E402
import check_edit as ce  # noqa: E402
import check_map3d_ai as T  # noqa: E402
import check_ui360 as U  # noqa: E402
from check_map3d_ug import J, R, errs, report, serve, shot, ui_click  # noqa: E402

WANT3 = {'see': ['view', 'meas'], 'design': ['pipe', 'trench', 'shore', 'river', 'grade'], 'review': ['ai', 'qty', 'cf', 'chk'], 'export': ['out', 'web']}
WANT360 = {'see': ['view'], 'design': ['pipe', 'trench', 'shore', 'river', 'cal'], 'review': ['ai', 'qty', 'cf'], 'export': ['out', 'web']}
VIS_CATS = "[...document.querySelectorAll('%s .cat')].filter((c) => c.getClientRects().length).map((c) => c.dataset.cat)"
VIS_TABS = "[...document.querySelectorAll('#sideTabs [data-tab]')].filter((b) => b.getClientRects().length).map((b) => b.dataset.tab)"
ON_TAB = "(document.querySelector('#sideTabs .on') || {}).dataset.tab"


def calls(ed, name):
    return J(ed, "window.__host.calls.filter((c) => c.name === '%s').length" % name)


def tab_click(ed, inp, t):
    inp.el_click('tab_' + t)
    ed.frames(3)


def check3d(ed, inp, base, SD):
    print('== a 3D 프로그램')
    report('열림 (프로그램 흉내)', T.page(ed, base + 'index_ai_host.html'))
    ed.js('localStorage.clear()')
    T.page(ed, base + 'index_ai_host.html')
    ed.frames(5)
    report('a 처음 = 보기 탭 · 탭 4개 · 보이는 카테고리 = 보기 · 재기', J(ed, '__map3d.tab()') == 'see' and J(ed, ON_TAB) == 'see' and
           J(ed, VIS_TABS) == ['see', 'design', 'review', 'export'] and J(ed, VIS_CATS % '#side') == WANT3['see'], str([J(ed, VIS_TABS), J(ed, VIS_CATS % '#side')]))
    report('a 탭 글 = 보기 · 설계 · 검토 · 내보내기', J(ed, "[...document.querySelectorAll('#sideTabs [data-tab]')].map((b) => b.childNodes[0].textContent)") == ['보기', '설계', '검토', '내보내기'])
    report('a 재기 이름 «재기» · 검사점 단추 = 검토 탭 «검사점»', J(ed, "document.querySelector('#hd_meas b').textContent") == '재기' and
           J(ed, "document.getElementById('bCheck').closest('.cat').dataset.cat") == 'chk')
    names = {'see': '1_보기', 'design': '2_설계', 'review': '3_검토', 'export': '4_내보내기'}
    for t in ('design', 'review', 'export', 'see'):
        tab_click(ed, inp, t)
        vc = J(ed, VIS_CATS % '#side')
        report('a [%s] 누르기 → 그 탭 카테고리만' % names[t][2:], J(ed, '__map3d.tab()') == t and vc == WANT3[t], str(vc))
        if t in ('review', 'export'):
            ed.js("__map3d.catSet('%s', true)" % ('ai' if t == 'review' else 'out'))
            ed.frames(3)
        shot(ed, SD, '3d_pc_%s.png' % names[t])
    # 검토 탭 숫자 = AI 미확인
    tg = J(ed, "document.getElementById('aiTag').textContent")
    n = J(ed, "document.getElementById('tabN_review').textContent")
    want = tg.replace('미확인 ', '') if tg.startswith('미확인 ') else ''
    report('a 검토 탭 숫자 = AI 머리줄 미확인 수', n == want and n != '', '%s · %s' % (tg, n))
    # 코드가 다른 탭 카테고리를 폄 → 탭 넘어감
    tab_click(ed, inp, 'see')
    ed.js("__map3d.catSet('grade', true)")
    ed.frames(2)
    report('a 보기 탭에서 catSet(부지정지) → 설계 탭 · 부지정지 보임', J(ed, '__map3d.tab()') == 'design' and 'grade' in J(ed, VIS_CATS % '#side'))
    ed.js("__map3d.reveal('qkBudae')")
    ed.frames(2)
    report('a reveal(부대공 수량 단추) → 검토 탭', J(ed, '__map3d.tab()') == 'review' and J(ed, "!!document.getElementById('qkBudae').getClientRects().length"))
    ed.js("__map3d.catSet('out', false)")
    ed.frames(1)
    report('a 접기 (catSet false) = 탭 그대로', J(ed, '__map3d.tab()') == 'review')
    # 옮긴 단추
    report('a 그림 저장 · SHP 내보내기 = 내보내기 결과물 칸 (프로그램)', J(ed, "document.getElementById('vShot').parentNode.id") == 'tbBtns' and
           J(ed, "document.getElementById('bShpOut').parentNode.id") == 'tbBtns' and J(ed, "document.querySelector('#side .cat[data-cat=pipe]').contains(document.getElementById('bShpOut'))") is False)
    ui_click(ed, inp, 'vShot')
    ok = ed.wait_js("window.__host.calls.some((c) => c.name === 'save_image')", 5)
    report('a [그림 저장] 누르기 → 내보내기 탭 · save_image', ok and J(ed, '__map3d.tab()') == 'export')
    n0 = calls(ed, 'export_pipes_shp')
    ui_click(ed, inp, 'bShpOut')
    ok = ed.wait_js("window.__host.calls.filter((c) => c.name === 'export_pipes_shp').length > %d" % n0, 5)
    report('a [SHP 내보내기] 누르기 → export_pipes_shp', ok)
    ui_click(ed, inp, 'bCheck')
    ok = ed.wait_js("window.__host.calls.some((c) => c.name === 'pick_checkpoints')", 5)
    ed.frames(3)
    report('a [검사점] 누르기 → 검토 탭 · pick_checkpoints', ok and J(ed, '__map3d.tab()') == 'review' and J(ed, "__map3d.catIs('chk')"))
    report('a 결과물 칸 = 다듬기 줄 나눔 (잘라내기 · DEM · 땅 아님 · 중간 파일)', J(ed, "['tbCut','tbDem','ngDraw','tbWork'].every((i) => document.getElementById(i).parentNode.id === 'tbFix')"))
    # 굴린 뒤에도 탭 줄이 위에 붙음
    tab_click(ed, inp, 'review')
    ed.js("__map3d.catSet('qty', true); __map3d.catSet('cf', true); document.getElementById('side').scrollTop = 99999")
    ed.frames(3)
    st = J(ed, "(() => { const s = document.getElementById('side').getBoundingClientRect(), t = document.getElementById('sideTabs').getBoundingClientRect(); return [document.getElementById('side').scrollTop, Math.round(t.top - s.top), Math.round(t.height)]; })()")
    report('a 칸을 굴려도 탭 줄 = 칸 맨 위 · 높이 38 px 안팎', st[0] > 0 and -1 <= st[1] <= 12 and 34 <= st[2] <= 44, str(st))
    shot(ed, SD, '3d_pc_5_굴림.png')
    errs(ed, '3D 프로그램')

    print('== b 3D 브라우저')
    T.page(ed, base + 'index_ai.html')
    ed.frames(5)
    report('b 탭 3 (내보내기 숨김) · 처음 = 보기', J(ed, VIS_TABS) == ['see', 'design', 'review'] and J(ed, '__map3d.tab()') == 'see', str(J(ed, VIS_TABS)))
    report('b 그림 저장 = 보기 칸 · 보임', J(ed, "document.getElementById('vShot').closest('.cat').dataset.cat") == 'view' and J(ed, "!!document.getElementById('vShot').getClientRects().length"))
    tab_click(ed, inp, 'review')
    report('b 검토 = AI · 개략공사비 · 간섭 (검사점 없음)', J(ed, VIS_CATS % '#side') == ['ai', 'qty', 'cf'], str(J(ed, VIS_CATS % '#side')))
    errs(ed, '3D 브라우저')


def check_mobile(ed, base, SD):
    print('== m 3D 스마트폰 · 태블릿')
    ed.call('Emulation.setDeviceMetricsOverride', {'width': 390, 'height': 844, 'deviceScaleFactor': 1, 'mobile': True, 'screenWidth': 390, 'screenHeight': 844})
    ed.call('Emulation.setTouchEmulationEnabled', {'enabled': True, 'maxTouchPoints': 5})
    T.page(ed, base + 'index_ai.html?view=mobile')
    ed.frames(5)
    report('m 스마트폰 = html.mob · 탭 줄 없음 · 아래 단추 줄 다섯', J(ed, "document.documentElement.classList.contains('mob')") and J(ed, "!document.getElementById('sideTabs').getClientRects().length") and
           J(ed, "[...document.querySelectorAll('#mBar button')].map((b) => b.id)") == ['mb_view', 'mb_layer', 'mb_qty', 'mb_map', 'mb_more'])
    for t, want in (('qty', ['qty']), ('layer', ['view', 'trench']), ('view', ['view'])):
        ed.js("document.getElementById('mb_%s').click()" % t)
        ed.frames(3)
        vc = J(ed, VIS_CATS % '#side')
        report('m [%s] → 칸 보임 (탭에 안 가려짐)' % t, vc == want, str(vc))
    shot(ed, SD, '3d_phone.png')
    errs(ed, '스마트폰')
    ed.call('Emulation.setDeviceMetricsOverride', {'width': 820, 'height': 1180, 'deviceScaleFactor': 1, 'mobile': True, 'screenWidth': 820, 'screenHeight': 1180})
    T.page(ed, base + 'index_ai.html?view=tablet')
    ed.frames(5)
    h = J(ed, "Math.round(document.getElementById('sideTabs').getBoundingClientRect().height)")
    report('m 태블릿 = 탭 줄 있음 · 높이 44 px 안팎 · 처음 보기', J(ed, "document.documentElement.classList.contains('tab')") and 40 <= h <= 48 and J(ed, '__map3d.tab()') == 'see', str(h))
    ed.js("__map3d.catSet('trench', true)")
    ed.frames(3)
    shot(ed, SD, '3d_tablet_portrait.png')
    errs(ed, '태블릿')
    ed.call('Emulation.clearDeviceMetricsOverride', {})
    ed.call('Emulation.setTouchEmulationEnabled', {'enabled': False})


def check360(ed, inp, src, work, SD):
    print('== r 360')
    host_page = U.setup(src, work)
    pg = U.Page(ed, work, host_page)
    report('r 열림 (프로그램 흉내)', pg.load(True))
    report('r 처음 = 보기 탭 · 탭 4개 · 보기만', J(ed, '__rv360.tab()') == 'see' and J(ed, VIS_TABS) == ['see', 'design', 'review', 'export'] and
           J(ed, VIS_CATS % '#opts') == WANT360['see'], str([J(ed, VIS_TABS), J(ed, VIS_CATS % '#opts')]))
    for t in ('design', 'review', 'export', 'see'):
        tab_click(ed, inp, t)
        vc = J(ed, VIS_CATS % '#opts')
        report('r [%s] → 그 탭 카테고리만' % t, J(ed, '__rv360.tab()') == t and vc == WANT360[t], str(vc))
    ed.js("__rv360.catSet('river', true)")
    ed.frames(2)
    report('r 보기 탭에서 catSet(하천) → 설계 탭', J(ed, '__rv360.tab()') == 'design')
    report('r 그림 저장 · SHP 내보내기 = 내보내기 결과물 칸', J(ed, "document.getElementById('vShot').parentNode.id") == 'exBtns' and J(ed, "document.getElementById('bShpOut').parentNode.id") == 'exBtns')
    ce.Inp(ed).el_click('vShot')
    ok = ed.wait_js("window.__host.calls.some((c) => c.name === 'save_image')", 5)
    report('r [그림 저장] → 내보내기 탭 · save_image', ok and J(ed, '__rv360.tab()') == 'export')
    inp.el_click('bShpOut')
    ok = ed.wait_js("window.__host.calls.some((c) => c.name === 'export_pipes_shp')", 5)
    report('r [SHP 내보내기] → export_pipes_shp', ok)
    tab_click(ed, inp, 'design')
    ed.js("__rv360.catSet('pipe', true)")
    ed.frames(3)
    shot(ed, SD, '360_pc_설계.png')
    errs(ed, '360 프로그램')
    pg.load(False)
    report('r 브라우저 = 탭 3 (내보내기 숨김) · 그림 저장 = 보기 칸', J(ed, VIS_TABS) == ['see', 'design', 'review'] and
           J(ed, "document.getElementById('vShot').closest('.cat').dataset.cat") == 'view', str(J(ed, VIS_TABS)))
    errs(ed, '360 브라우저')


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--out', required=True)
    ap.add_argument('--src360', required=True)
    ap.add_argument('--work360', required=True)
    ap.add_argument('--shots', required=True)
    a = ap.parse_args()
    try:
        sys.stdout.reconfigure(encoding='utf-8')
    except (AttributeError, ValueError):
        pass
    OUT, SD = os.path.abspath(a.out), os.path.abspath(a.shots)
    os.makedirs(SD, exist_ok=True)
    T.prep(OUT)
    ai, ai_txt, _ = T.make_data(OUT)
    tp = os.path.join(OUT, 'data', 'ai_budae_test.js')
    srv, base = serve(OUT)
    ed = Edge(os.path.join(SD, '_prof'), T.WIN, gl=False).__enter__()
    inp = ce.Inp(ed)
    try:
        check3d(ed, inp, base, SD)
        check_mobile(ed, base, SD)
    finally:
        open(tp, 'w', encoding='utf-8').write(ai_txt)
        try:
            ed.__exit__(None, None, None)
        finally:
            srv.shutdown()
    work = os.path.abspath(a.work360)
    ed = Edge(work + '_prof', U.cv.WIN).__enter__()          # 360 = WebGL 켬 (check_ui360 과 같음)
    try:
        check360(ed, ce.Inp(ed), os.path.abspath(a.src360), work, SD)
    finally:
        ed.__exit__(None, None, None)
    time.sleep(0.1)
    print()
    if R['errs']:
        print('JS 오류:')
        for w, e_ in R['errs'][:10]:
            print('  ', w, e_)
    print('모두 통과' if R['ok'] else '실패: ' + ', '.join(R['fails']))
    print('그림:', SD)
    return 0 if R['ok'] else 1


if __name__ == '__main__':
    sys.exit(main())
