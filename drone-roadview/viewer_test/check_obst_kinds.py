"""지장물 종류 넣기 시험 (JACK 1214 «종류 선택 · 캐드 선 무늬 · 암거»).

    python -X utf8 check_obst_kinds.py --proj <3D 매핑 시험 사본 폴더> [--shots <폴더>] [--no-ui]

  프로그램 쪽: 지어낸 선 · 점 SHP (프로젝트 원점 둘레 상대 좌표) → 가스 넣기 → 상수 더하기 → 묶음 둘 · 색 · 표시 글 ·
               하수 압력관 글 · 암거 box 칸 · 점 배열 · 같은 파일 다시 = 교체 · 다각형 거절 · 사용자 지정 이름 · 묶음 지우기 ·
               옛 obstacles.js (groups 없음) 에 더하기 · 옛 인자 (type_field) 호출
  화면 쪽 (화면 없는 Edge · hostmock): 점/선에 따라 목록 · 사용자 지정 = 이름 칸 · 암거 = 치수 칸 + 미리보기 SVG 가 값 따라 바뀜 ·
               하수 관종 · import_obstacles 인자 · 묶음 목록 · 투시 끔 = 땅 위 글 · 투시 켬 = 숨김 · 암거 그물 세모 수 · JS 오류 0
  시험 사본의 data/obstacles.js 는 끝나면 처음 상태로 되돌림.
"""
import argparse
import json
import os
import shutil
import struct
import sys
import tempfile
import time

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, ROOT)
sys.path.insert(0, HERE)
from roadview import pipes_update as pu  # noqa: E402
from roadview.shp import write_lines  # noqa: E402

R = {'ok': True, 'n': 0, 'bad': 0}


def report(name, ok, text=''):
    R['n'] += 1
    R['bad'] += 0 if ok else 1
    R['ok'] &= bool(ok)
    print('   %-48s %s  %s' % (name, text, '통과' if ok else '실패'))
    return bool(ok)


def read_obst(proj):
    return pu._read_js(os.path.join(proj, 'data', 'obstacles.js'), 'RV_OBST')


def write_points(path, pts, recs, fields):
    """점 SHP (type 1) · DBF 는 write_lines 의 DBF 를 빌려 씀 (선 하나짜리로 쓴 뒤 .shp/.shx 만 점으로 바꿈)."""
    write_lines(path, [{'pts': [p, (p[0] + 1, p[1])], 'rec': r} for p, r in zip(pts, recs)], fields, None, 'cp949')
    base = os.path.splitext(path)[0]
    xs, ys = [p[0] for p in pts], [p[1] for p in pts]
    bb = (min(xs), min(ys), max(xs), max(ys))
    body = [struct.pack('<i2d', 1, *p) for p in pts]

    def header(words):
        return struct.pack('>7i', 9994, 0, 0, 0, 0, 0, words) + struct.pack('<2i4d4d', 1000, 1, *bb, 0, 0, 0, 0)
    shp = b''.join(struct.pack('>2i', i + 1, len(b) // 2) + b for i, b in enumerate(body))
    off, shx = 50, b''
    for b in body:
        shx += struct.pack('>2i', off, len(b) // 2)
        off += 4 + len(b) // 2
    with open(base + '.shp', 'wb') as f:
        f.write(header(50 + len(shp) // 2) + shp)
    with open(base + '.shx', 'wb') as f:
        f.write(header(50 + len(shx) // 2) + shx)


def polygon_shp(path):
    write_lines(path, [{'pts': [(0, 0), (1, 0), (1, 1), (0, 0)], 'rec': {'A': 1}}], [('A', 'N', 4, 0)], None, 'cp949')
    with open(path, 'r+b') as f:            # 머리 도형 종류만 5 (다각형) 로
        f.seek(32)
        f.write(struct.pack('<i', 5))


def make_inputs(tmp, E0, N0, bbox):
    """프로젝트 원점 둘레 지어낸 선 · 점 (범위 안 · 하나는 범위 밖)."""
    cx, cy = (bbox[0] + bbox[2]) / 2, (bbox[1] + bbox[3]) / 2
    F = [('DIA', 'N', 6, 0), ('DEP', 'N', 8, 2), ('NM', 'C', 20, 0)]
    gas = os.path.join(tmp, '가스.shp')
    write_lines(gas, [{'pts': [(cx - 40, cy - 10), (cx + 40, cy - 10)], 'rec': {'DIA': 200, 'DEP': 0.8, 'NM': 'G1'}},
                      {'pts': [(cx - 40, cy + 15), (cx + 40, cy + 25)], 'rec': {'DIA': None, 'DEP': None, 'NM': 'G2'}}], F, None, 'cp949')
    water = os.path.join(tmp, '상수.shp')
    write_lines(water, [{'pts': [(cx - 30, cy + 5), (cx + 30, cy + 5)], 'rec': {'DIA': 300, 'DEP': 1.2, 'NM': 'W1'}}], F, None, 'cp949')
    box = os.path.join(tmp, '암거.shp')
    write_lines(box, [{'pts': [(cx - 20, cy - 30), (cx + 20, cy - 30), (cx + 25, cy - 20)], 'rec': {'DIA': None, 'DEP': 1.0, 'NM': 'B1'}}], F, None, 'cp949')
    pts = os.path.join(tmp, '맨홀.shp')
    write_points(pts, [(cx, cy + 4), (cx + 10, cy - 5), (bbox[2] + 500, cy)], [{'DIA': None, 'DEP': 2.5, 'NM': 'M1'}, {'DIA': None, 'DEP': None, 'NM': 'M2'},
                                                                          {'DIA': None, 'DEP': None, 'NM': '밖'}], F)
    poly = os.path.join(tmp, '면.shp')
    polygon_shp(poly)
    return gas, water, box, pts, poly


def test_backend(proj):
    print('== 프로그램 쪽')
    M = pu._mapping(proj)
    E0, N0 = float(M['origin'][0]), float(M['origin'][1])
    tmp = tempfile.mkdtemp(prefix='obk_')
    gas, water, box, pts, poly = make_inputs(tmp, E0, N0, M['bbox'])
    ob = os.path.join(proj, 'data', 'obstacles.js')
    if os.path.exists(ob):
        os.remove(ob)
    # 파일 정보 (선 / 점 / 다각형)
    i1, i2 = pu.obst_info(gas), pu.obst_info(pts)
    report('정보: 선 SHP → geom line · 선 목록', i1['geom'] == 'line' and [k['code'] for k in i1['kinds']] ==
           ['water', 'sewer', 'storm', 'gas', 'tel', 'elec', 'box', 'user'] and i1['n'] == 2 and 'DIA' in i1['numeric_fields'],
           '%s · %s' % (i1['geom'], ','.join(k['name'] for k in i1['kinds'])))
    report('정보: 점 SHP → geom point · 점 목록', i2['geom'] == 'point' and [k['code'] for k in i2['kinds']] ==
           ['mh', 'valve', 'pole', 'hydrant', 'puser'] and i2['n'] == 3, '%s · %s' % (i2['geom'], ','.join(k['name'] for k in i2['kinds'])))
    try:
        pu.obst_info(poly)
        report('정보: 다각형 → 거절', False)
    except ValueError as ex:
        report('정보: 다각형 → «선 · 점 SHP 만»', '선 · 점 SHP 만' in str(ex), str(ex))
    # 가스 넣기
    n, msg = pu.update_obstacles(proj, gas, None, 'DIA', 'DEP', None, 1.1, log=lambda s: None, code='gas', default_dia=150)
    D = read_obst(proj)
    g = D['groups']
    report('가스 넣기 → 묶음 1 · GAS · 노랑', len(g) == 1 and g[0]['name'] == 'GAS' and g[0]['color'] == '#eab308' and g[0]['n'] == n == 2,
           msg)
    L = D['lines']
    report('가스 줄: tag · code · 관경 (항목 → 0.2 · 비면 기본 0.15) · 깊이 (항목 0.8 · 비면 기본 1.1)',
           all(q['tag'] == 'GAS' and q['code'] == 'gas' and q['group'] == g[0]['id'] for q in L)
           and sorted((q['dia'], q['depth']) for q in L) == [(0.15, 1.1), (0.2, 0.8)],
           json.dumps([(q['dia'], q['depth']) for q in L]))
    report('옛 화면용 layers · kind · layer', D['layers'] == [{'name': 'GAS', 'color': '#eab308'}] and all(q['kind'] == 'GAS' and q['layer'] == 0 for q in L))
    # 상수 더하기
    pu.update_obstacles(proj, water, dia_field='DIA', depth_field='DEP', log=lambda s: None, code='water')
    D = read_obst(proj)
    report('상수 더하기 → 묶음 둘 (가스 그대로)', [q['name'] for q in D['groups']] == ['GAS', '상수'] and D['groups'][1]['color'] == '#3b82f6'
           and len(D['lines']) == 3 and sum(q['tag'] == 'GAS' for q in D['lines']) == 2,
           ' · '.join('%s %s %d' % (q['name'], q['color'], q['n']) for q in D['groups']))
    # 같은 파일 다시 = 교체 (기본 깊이 바꿈)
    gid = D['groups'][0]['id']
    n2, msg2 = pu.update_obstacles(proj, gas, dia_field='DIA', depth_field=None, default_depth=2.0, log=lambda s: None, code='gas')
    D = read_obst(proj)
    report('같은 파일 · 같은 종류 다시 → 그 묶음 바꿈', len(D['groups']) == 2 and D['groups'][0]['id'] == gid and
           sorted(q['depth'] for q in D['lines'] if q['tag'] == 'GAS') == [2.0, 2.0] and '묶음 바꿈' in msg2, msg2)
    # 하수 압력관 · 사용자 지정 · 암거 · 점
    pu.update_obstacles(proj, water, log=lambda s: None, code='sewer', sub='press')
    pu.update_obstacles(proj, water, log=lambda s: None, code='user', name='난방관열수송관가나다라마')
    pu.update_obstacles(proj, box, depth_field='DEP', log=lambda s: None, code='box', box={'w': 2.5, 'h': 2.0, 'n': 2, 't': 0.35})
    nm, msg_mh = pu.update_obstacles(proj, pts, depth_field='DEP', log=lambda s: None, code='mh', pt={'dia': 1.2})
    D = read_obst(proj)
    wid = next(q['id'] for q in D['groups'] if q['code'] == 'water')
    on = [p for p in D['points'] if p.get('on')]
    report('점 → 관 2 m 안 = 상수 중심선 위로 · on {group, line} · 관 없는 점 알림',
           len(on) == 1 and on[0]['on'] == {'group': wid, 'line': 0} and abs(on[0]['y'] - (D['lines'][[q['group'] for q in D['lines']].index(wid)]['pts'][0][1])) < 0.01
           and '관 없는 점 1개' in msg_mh, msg_mh)
    report('자료에 점 종류 표 (kinds · 찍기용)', [k['code'] for k in D.get('kinds', [])] == ['mh', 'valve', 'pole', 'hydrant', 'puser'])
    # 보기 화면이 고친 점 저장 (치수 · 찍은 점 · 지운 것)
    V = {'points': [dict(D['points'][0], shape='rect', w=2.0, l=1.6, depth=2.2),
                    {'group': 'pick_valve', 'code': 'valve', 'tag': 'V', 'x': 1.0, 'y': 2.0, 'g': 30.0, 'shape': 'rect', 'w': 1.5, 'l': 1.5, 'depth': 1.8, 'on': {'group': wid, 'line': 0}},
                    {'group': 'gbad', 'x': 0, 'y': 0}],
         'groups': [{'id': 'pick_valve', 'code': 'valve'}, {'id': 'pick_x', 'code': 'gas'}]}
    nsv = pu.save_obst_points(proj, 'window.RV_OBST = ' + json.dumps(V) + ';')
    D2 = read_obst(proj)
    report('save_obst_points → 점 바꿈 · 찍은 묶음 생김 · 모르는 묶음 · 선 종류 묶음 버림 · 줄 그대로',
           nsv == 2 and D2['points'][0]['shape'] == 'rect' and D2['points'][0]['w'] == 2.0 and any(g['id'] == 'pick_valve' and g['name'] == 'V' for g in D2['groups'])
           and not any(g['id'] == 'pick_x' for g in D2['groups']) and len(D2['lines']) == len(D['lines']), '점 %d' % nsv)
    pu.save_obst_points(proj, json.dumps({'points': D['points'], 'groups': []}))
    D = read_obst(proj)
    report('찍은 점 다 지우면 찍기 묶음도 빠짐', not any(str(g['id']).startswith('pick_') for g in D['groups']) and len(D['points']) == 2)
    by = {q['code']: q for q in D['groups']}
    report('하수 압력관 → «하수(압)» · 갈색', by['sewer']['name'] == '하수(압)' and by['sewer']['sub'] == 'press' and by['sewer']['color'] == '#a16207')
    report('사용자 지정 → 이름 12자 · 보라', by['user']['name'] == '난방관열수송관가나다라마'[:12] and by['user']['color'] == '#c084fc', by['user']['name'])
    bl = [q for q in D['lines'] if q['code'] == 'box']
    bxo = max(2.5 * 2 + 0.35 * 3, 2.0 + 0.7)
    report('암거 → box {w,h,n,t} · dia = 바깥 큰 쪽 · 깊이 항목', len(bl) == 1 and bl[0]['box'] == {'w': 2.5, 'h': 2.0, 'n': 2, 't': 0.35}
           and abs(bl[0]['dia'] - bxo) < 1e-6 and bl[0]['tag'] == 'BOX' and bl[0]['depth'] == 1.0, json.dumps(bl[0].get('box')) + ' dia %s' % bl[0].get('dia'))
    P = D['points']
    report('맨홀 점 → 범위 밖 1개 뺌 · round · 지름 1.2 · 깊이 (항목 2.5 · 비면 2.0)',
           len(P) == 2 and all(p['shape'] == 'round' and p['dia'] == 1.2 and p['tag'] == 'MH' for p in P)
           and sorted(p['depth'] for p in P) == [2.0, 2.5] and all(p['g'] is not None for p in P), json.dumps([(p['x'], p['y'], p['depth'], p['g']) for p in P]))
    try:
        pu.update_obstacles(proj, pts, log=lambda s: None, code='gas')
        report('점 SHP 에 선 종류 → 거절', False)
    except ValueError as ex:
        report('점 SHP 에 선 종류 → 거절', True, str(ex))
    try:
        pu.update_obstacles(proj, gas, log=lambda s: None, code='user', name='  ')
        report('사용자 지정 이름 없음 → 거절', False)
    except ValueError as ex:
        report('사용자 지정 이름 없음 → 거절', True, str(ex))
    # 지우기
    left, msg = pu.remove_obstacles(proj, by['user']['id'])
    D = read_obst(proj)
    report('묶음 지우기 → 그 묶음 줄만 빠짐', left == 5 and not any(q['code'] == 'user' for q in D['lines']) and len(D['groups']) == 5
           and [l['name'] for l in D['layers']] == [q['name'] for q in D['groups']], msg)
    report('없는 묶음 지우기 → None', pu.remove_obstacles(proj, 'gxxxx')[0] is None)
    # 옛 obstacles.js (groups 없음) 에 더하기
    old = {'layers': [{'name': '가스', 'color': '#ffd400'}, {'name': '통신', 'color': '#3ddc84'}],
           'lines': [{'layer': 0, 'kind': '가스', 'label': 'G', 'dia': 0.2, 'depth': None, 'pts': [[0, 0, None], [5, 0, None]], 'g': [30, 30]},
                     {'layer': 1, 'kind': '통신', 'label': '통신', 'dia': None, 'depth': 0.6, 'pts': [[0, 3, None], [5, 3, None]], 'g': [30, 30]}],
           'origin': {'E': E0, 'N': N0}, 'defaultDepth': 1.3, 'source': '옛.shp'}
    with open(ob, 'w', encoding='utf-8') as f:
        f.write('window.RV_OBST = ' + json.dumps(old, ensure_ascii=False) + ';\n')
    pu.update_obstacles(proj, water, log=lambda s: None, code='water')
    D = read_obst(proj)
    report('옛 자료 + 상수 → 옛 층 = 묶음 둘 (색 그대로) + 상수', [(q['name'], q['color']) for q in D['groups']] ==
           [('가스', '#ffd400'), ('통신', '#3ddc84'), ('상수', '#3b82f6')] and len(D['lines']) == 3,
           ' · '.join(q['name'] for q in D['groups']))
    report('옛 줄 깊이 없음 → 옛 기본 깊이 1.3 을 박음', [q['depth'] for q in D['lines'][:2]] == [1.3, 0.6])
    # 옛 인자 호출 (type_field · label_field)
    n3, _ = pu.update_obstacles(proj, gas, 'NM', 'DIA', None, 'NM', 1.0, log=lambda s: None)
    D = read_obst(proj)
    gu = [q for q in D['groups'] if q['code'] == 'user']
    report('옛 인자 → 사용자 지정 묶음 (이름 = 파일 이름)', n3 == 2 and len(gu) == 1 and gu[0]['name'] == '가스', json.dumps(gu, ensure_ascii=False)[:120])
    shutil.rmtree(tmp, ignore_errors=True)
    return gas, water, box, pts


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--proj', required=True)
    ap.add_argument('--shots', default=None)
    ap.add_argument('--no-ui', action='store_true')
    a = ap.parse_args()
    try:
        sys.stdout.reconfigure(encoding='utf-8')
    except (AttributeError, ValueError):
        pass
    proj = os.path.abspath(a.proj)
    ob = os.path.join(proj, 'data', 'obstacles.js')
    keep = open(ob, 'rb').read() if os.path.exists(ob) else None
    try:
        test_backend(proj)
        if not a.no_ui:
            import check_obst_kinds_ui as ui
            ui.run(proj, a.shots or os.path.join(tempfile.gettempdir(), 'obk_shots'), report)
    finally:
        if keep is None:
            if os.path.exists(ob):
                os.remove(ob)
        else:
            with open(ob, 'wb') as f:
                f.write(keep)
    print('전체: %d 중 %d 실패 → %s' % (R['n'], R['bad'], '통과' if R['ok'] else '실패'))
    return 0 if R['ok'] else 1


if __name__ == '__main__':
    sys.exit(main())
