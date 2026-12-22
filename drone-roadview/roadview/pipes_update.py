"""만들어 둔 로드뷰 폴더에 관로만 새로 넣기 (360 사진 · 영상은 안 건드림 · 몇 초).

    python -m roadview.pipes_update 결과폴더 관로.shp [--dia-field 관경] [--label-field 이름] [--depth 1.2]
"""
from __future__ import annotations

import argparse
import json
import os
import sys

from . import pipeload
from .geo import Geo


def _read_js(path, var):
    s = open(path, encoding='utf-8').read()
    return json.loads(s.split('=', 1)[1].strip().rstrip(';'))


def _write_atomic(path, text):
    tmp = path + '.tmp'
    with open(tmp, 'w', encoding='utf-8') as f:
        f.write(text)
    os.replace(tmp, path)


def fields_of(path):
    """관로 파일 고르기 창용: SHP 면 속성 항목 · 예시 값 · 관경 짐작."""
    ext = os.path.splitext(path)[1].lower()
    if ext == '.shp':
        from .shp import read_dbf, read_shp_lines, guess_dia_field, prj_crs
        fields, recs = read_dbf(path)
        recs = [r for r in recs if r]
        out = []
        for name, *_ in fields:
            vals = []
            for r in recs:
                v = r.get(name)
                if v not in (None, '') and v not in vals:
                    vals.append(v)
                if len(vals) >= 6:
                    break
            out.append({'name': name, 'samples': [('%g' % v) if isinstance(v, float) else str(v) for v in vals]})
        crs = prj_crs(path)
        return {'path': path, 'kind': 'shp', 'name': os.path.basename(path), 'fields': out,
                'guess_dia': guess_dia_field(fields, recs), 'lines': len(read_shp_lines(path)),
                'note': ('좌표계 ' + crs.to_string()) if crs else '.prj 없음 → 프로젝트 좌표계로 봄'}
    if ext == '.dxf':
        return {'path': path, 'kind': 'dxf', 'name': os.path.basename(path), 'fields': [], 'guess_dia': None,
                'note': '3D 폴리선 높이 씀 · 도면층 이름의 D300 같은 글자로 관경'}
    raise ValueError('관로 파일은 .shp 또는 .dxf')


def update(out, path, dia_field=None, label_field=None, depth=None, layers=None, default_dia=200.0, log=print):
    """→ (선 조각 수, 알림)."""
    P = _read_js(os.path.join(out, 'data', 'project.js'), 'RV_PROJECT')
    crs = P.get('crs', 'EPSG:5186')
    E0, N0 = float(P['origin']['E']), float(P['origin']['N'])
    shots = P['shots']
    sen = [(s['e'] + E0, s['n'] + N0) for s in shots]
    sg = [s['groundZ'] for s in shots]
    pats = [x.strip() for x in layers.split(',')] if layers else None
    lay, lines, note = pipeload.load(path, crs, dia_field, label_field, pats, default_dia)
    n_raw = len(lines)
    lines = pipeload.densify(lines, 5.0)
    raw = [p for ln in lines for p in ln['pts']]
    lines = pipeload.clip_near(lines, sen, 200.0)
    if n_raw and not lines and sen:
        raise ValueError(pipeload.far_msg(raw, (min(s[0] for s in sen), min(s[1] for s in sen), max(s[0] for s in sen), max(s[1] for s in sen))))
    lines = pipeload.ground_for(lines, sen, sg)
    geo = Geo(crs)
    pl = []
    for ln in lines:
        pts = [[round(p[0] - E0, 3), round(p[1] - N0, 3), (round(p[2], 3) if (ln['hasZ'] and p[2] is not None) else None)]
               for p in ln['pts']]
        ll = [[round(v, 8) for v in geo.en_to_ll(p[0], p[1])] for p in ln['pts']]
        pl.append(dict(layer=ln['layer'], label=ln['label'], dia=round(ln['dia'], 4), hasZ=bool(ln['hasZ']),
                       pts=pts, g=[round(v, 3) if v is not None else None for v in ln['g']], ll=ll,
                       ctrl=ln.get('ctrl') or list(range(len(pts))), **({'attrs': ln['attrs']} if ln.get('attrs') else {})))
    _write_atomic(os.path.join(out, 'data', 'pipes.js'),
                  'window.RV_PIPES = ' + json.dumps({'layers': lay, 'lines': pl, 'origin': {'E': E0, 'N': N0},
                                                     'source': os.path.basename(path)}, ensure_ascii=False) + ';\n')
    if depth is not None:
        P['depth'] = P['cover'] = float(depth)
        _write_atomic(os.path.join(out, 'data', 'project.js'),
                      'window.RV_PROJECT = ' + json.dumps(P, ensure_ascii=False, indent=1) + ';\n')
    msg = '관로 %d개 → 경로 200 m 안 조각 %d개%s' % (n_raw, len(pl), (' · ' + note) if note else '')
    log(msg)
    return len(pl), msg


def reground(out, fn, var, dem=None):
    """만들기를 다시 할 때 — 있던 관로 · 지장물(고친 것 포함)은 그대로 두고 땅 높이(g)만 새 촬영점 땅 높이로 (1124).
    dem = 점마다 수치지도 높이 함수(절대 좌표 · 지형 그대로 모드) 또는 None.
    → 줄 수 · 파일 없으면 0 · 원점이 달라 못 쓰면 None (그대로 두면 엉뚱한 곳에 그려진다)."""
    import numpy as np
    path = os.path.join(out, 'data', fn)
    if not os.path.exists(path):
        return 0
    try:
        P = _read_js(os.path.join(out, 'data', 'project.js'), 'RV_PROJECT')
        D = _read_js(path, var)
        E0, N0 = float(P['origin']['E']), float(P['origin']['N'])
        o = D.get('origin') or {}
        if abs(float(o['E']) - E0) > 1e-3 or abs(float(o['N']) - N0) > 1e-3:
            return None
    except (OSError, ValueError, KeyError, TypeError, IndexError):
        return None
    shots = P['shots']
    sen = [(s['e'], s['n']) for s in shots]
    sg = [s['groundZ'] for s in shots]
    tmp = pipeload.ground_for([{'pts': ln['pts']} for ln in D.get('lines', [])], sen, sg)
    for ln, t in zip(D.get('lines', []), tmp):
        gs = t['g']
        if dem is not None:
            dz = dem([p[0] + E0 for p in ln['pts']], [p[1] + N0 for p in ln['pts']])
            gs = [float(v) if np.isfinite(v) else x for v, x in zip(dz, gs)]
        ln['g'] = [round(v, 3) if v is not None else None for v in gs]
    pts = [p for p in (D.get('points') or []) if isinstance(p, dict) and 'x' in p and 'y' in p]   # 점 지장물 (obstacles.js 새 꼴)
    if pts:
        tmp = pipeload.ground_for([{'pts': [[p['x'], p['y'], None]]} for p in pts], sen, sg)
        for p, t in zip(pts, tmp):
            v = t['g'][0]
            if dem is not None:
                dz = dem([p['x'] + E0], [p['y'] + N0])[0]
                v = float(dz) if np.isfinite(dz) else v
            p['g'] = round(v, 3) if v is not None else None
    _write_atomic(path, 'window.%s = ' % var + json.dumps(D, ensure_ascii=False) + ';\n')
    return len(D.get('lines', []))


TRIM_FILE = 'trim.json'


def load_trims(out):
    """data/trim.json → [{video: 영상 이름, t0, t1}] (지운 사진점 시간 구간 · 다시 만들기에서 뺌)."""
    try:
        with open(os.path.join(out, 'data', TRIM_FILE), encoding='utf-8') as f:
            v = json.load(f)
        return [r for r in v if isinstance(r, dict) and r.get('video') and
                isinstance(r.get('t0'), (int, float)) and isinstance(r.get('t1'), (int, float))]
    except (OSError, ValueError):
        return []


def trim_shots(out, ids):
    """위성지도에서 고른 사진점 지우기 (처음 · 끝 쓸데없는 구간 · JACK 1124) → (지운 수, 알림).

    project.js 에서 빼고 그 사진 파일(영상에서 다시 만들 수 있는 것)은 지운다. 영상 사진은 영상 이름 + 시간 구간을
    data/trim.json 에 남겨 다시 만들어도 안 돌아오게 한다. 맞춤 · 관로 · 원점은 그대로."""
    ids = {str(i) for i in (ids or [])}
    d = os.path.join(out, 'data')
    P = _read_js(os.path.join(d, 'project.js'), 'RV_PROJECT')
    shots = P.get('shots', [])
    gone = [s for s in shots if s.get('id') in ids]
    keep = [s for s in shots if s.get('id') not in ids]
    if not gone:
        return 0, '고른 사진점 없음'
    if len(keep) < 2:
        return 0, '사진점이 2개 이상 남아야 함'
    vname = {v.get('id'): v.get('name') for v in P.get('videos', [])}
    trims = load_trims(out)
    for vid in sorted({s.get('video') for s in gone}):
        name = vname.get(vid)
        if not name or str(name).startswith('360 사진'):   # 사진 모드는 시간 기준이 없어 기록 안 함
            continue
        ts = sorted(float(s['time']) for s in gone if s.get('video') == vid)
        kt = sorted(float(s['time']) for s in keep if s.get('video') == vid)
        # 이어진 덩어리마다 한 구간 (사이에 남긴 사진이 끼면 나눔)
        run = [ts[0]]
        for t in ts[1:]:
            if any(run[-1] < k < t for k in kt):
                trims.append({'video': name, 't0': round(run[0] - 0.01, 3), 't1': round(run[-1] + 0.01, 3)})
                run = [t]
            else:
                run.append(t)
        trims.append({'video': name, 't0': round(run[0] - 0.01, 3), 't1': round(run[-1] + 0.01, 3)})
    _write_atomic(os.path.join(d, TRIM_FILE), json.dumps(trims, ensure_ascii=False, indent=1) + '\n')
    P['shots'] = keep
    _write_atomic(os.path.join(d, 'project.js'),
                  'window.RV_PROJECT = ' + json.dumps(P, ensure_ascii=False, indent=1) + ';\n')
    try:
        with open(os.path.join(d, 'pano_index.json'), encoding='utf-8') as f:
            idx = json.load(f)
        _write_atomic(os.path.join(d, 'pano_index.json'), json.dumps({k: v for k, v in idx.items() if k not in ids}))
    except (OSError, ValueError):
        pass
    for s in gone:
        for p in (os.path.join(d, 'pano', s['id'] + '.js'), os.path.join(d, 'thumb', s['id'] + '.jpg')):
            try:
                os.remove(p)
            except OSError:
                pass
    return len(gone), '사진점 %d개 지움 · 남은 %d개' % (len(gone), len(keep))


# ---------------------------------------------------------------- 지장물

# 지장물 종류 표 = 기준 (화면은 자료에 써 넣은 code · tag · color 만 읽고 넣기 창 목록도 pick_obstacles 가 이 표를 돌려줌)
# code: 목록 이름 · 표시 글(땅 위 반복 글 · 이름표 · None = 사용자 글) · 색(지하시설물 표시 관례) · 도형 · 기본값
OBST_KINDS = [
    {'code': 'water', 'name': '상수도', 'tag': '상수', 'color': '#3b82f6', 'geom': 'line', 'dia': 200},
    {'code': 'sewer', 'name': '하수도', 'tag': '하수', 'color': '#a16207', 'geom': 'line', 'dia': 300, 'subs': [
        {'code': 'hume', 'name': '흄관 (중력식)', 'tag': '하수'},
        {'code': 'pvc', 'name': 'PE/PVC (중력식)', 'tag': '하수'},
        {'code': 'press', 'name': '압력관', 'tag': '하수(압)'}]},
    {'code': 'storm', 'name': '우수', 'tag': '우수', 'color': '#0891b2', 'geom': 'line', 'dia': 450},
    {'code': 'gas', 'name': '가스', 'tag': 'GAS', 'color': '#eab308', 'geom': 'line', 'dia': 150},
    {'code': 'tel', 'name': '통신', 'tag': '통신', 'color': '#22c55e', 'geom': 'line', 'dia': 100},
    {'code': 'elec', 'name': '전기', 'tag': '전기', 'color': '#ef4444', 'geom': 'line', 'dia': 150},
    {'code': 'box', 'name': '암거(박스)', 'tag': 'BOX', 'color': '#94a3b8', 'geom': 'line', 'box': {'w': 2.0, 'h': 2.0, 'n': 1, 't': 0.3}},
    {'code': 'user', 'name': '사용자 지정', 'tag': None, 'color': '#c084fc', 'geom': 'line', 'dia': 200},
    {'code': 'mh', 'name': '맨홀', 'tag': 'MH', 'color': '#a16207', 'geom': 'point', 'pt': {'shape': 'round', 'dia': 0.9, 'depth': 2.0}},
    {'code': 'valve', 'name': '밸브실', 'tag': 'V', 'color': '#3b82f6', 'geom': 'point', 'pt': {'shape': 'rect', 'w': 1.5, 'l': 1.5, 'depth': 1.8}},
    {'code': 'pole', 'name': '전주', 'tag': '전주', 'color': '#ef4444', 'geom': 'point', 'pt': {'shape': 'pole', 'dia': 0.3, 'height': 10.0}},
    {'code': 'hydrant', 'name': '소화전', 'tag': 'H', 'color': '#f43f5e', 'geom': 'point', 'pt': {'shape': 'pole', 'dia': 0.2, 'height': 0.8}},
    {'code': 'puser', 'name': '사용자 지정', 'tag': None, 'color': '#c084fc', 'geom': 'point', 'pt': {'shape': 'round', 'dia': 1.0, 'depth': 1.5}},
]
OBST_KIND = {k['code']: k for k in OBST_KINDS}
OBST_FILE = 'obstacles.js'


def obst_kinds(geom):
    """넣기 창 목록 (선 · 점 SHP 마다 다름)."""
    return [k for k in OBST_KINDS if k['geom'] == geom]


def obst_info(path):
    """지장물 파일 고르기 창용: 선/점 구분 · 속성 항목 · 숫자 항목 · 개수 · 종류 목록. 다각형 · 그 밖 = ValueError."""
    from .shp import shp_geom, read_shp_lines, read_shp_points, guess_dia_field, read_dbf, prj_crs
    if os.path.splitext(path)[1].lower() != '.shp':
        raise ValueError('지장물 파일은 .shp')
    geom = shp_geom(path)
    if geom not in ('line', 'point'):
        raise ValueError('선 · 점 SHP 만 (이 파일 = %s)' % ('다각형' if geom == 'polygon' else '다른 도형'))
    fields, recs = read_dbf(path)
    recs = [r for r in recs if r]
    out, numeric = [], []
    for name, ftype, *_ in fields:
        vals = []
        for r in recs:
            v = r.get(name)
            if v not in (None, '') and v not in vals:
                vals.append(v)
            if len(vals) >= 6:
                break
        out.append({'name': name, 'samples': [('%g' % v) if isinstance(v, float) else str(v) for v in vals]})
        if ftype in 'NFOIB':
            numeric.append(name)
    crs = prj_crs(path)
    n = len(read_shp_lines(path)) if geom == 'line' else len(read_shp_points(path))
    return {'path': path, 'kind': 'shp', 'name': os.path.basename(path), 'geom': geom, 'fields': out,
            'numeric_fields': numeric, 'guess_dia': guess_dia_field(fields, recs) if geom == 'line' else None, 'n': n,
            'kinds': obst_kinds(geom),
            'note': ('좌표계 ' + crs.to_string()) if crs else '.prj 없음 → 프로젝트 좌표계로 봄'}


def _obst_read(out):
    """있는 data/obstacles.js → 새 꼴 (groups · lines · points). 옛 꼴 (groups 없음) = 옛 층마다 한 묶음으로 옮김."""
    p = os.path.join(out, 'data', OBST_FILE)
    if not os.path.exists(p):
        return None
    try:
        D = _read_js(p, 'RV_OBST')
    except (OSError, ValueError, IndexError):
        return None
    if not isinstance(D, dict):
        return None
    D.setdefault('lines', [])
    D.setdefault('points', [])
    if not isinstance(D.get('groups'), list):
        lays = D.get('layers') or []
        src = str(D.get('source') or '')
        D['groups'] = []
        for i, l in enumerate(lays or [{'name': '지장물', 'color': '#9aa3b2'}]):
            D['groups'].append({'id': 'old%d' % i, 'code': '', 'name': str(l.get('name') or '지장물'), 'file': src,
                                'geom': 'line', 'color': str(l.get('color') or '#9aa3b2'), 'n': 0})
        for ln in D['lines']:
            k = ln.get('layer') if isinstance(ln.get('layer'), int) and 0 <= ln.get('layer') < len(D['groups']) else 0
            ln['group'] = D['groups'][k]['id']
            ln.setdefault('tag', ln.get('kind') or D['groups'][k]['name'])
            if ln.get('depth') is None and isinstance(D.get('defaultDepth'), (int, float)):
                ln['depth'] = float(D['defaultDepth'])     # 옛 공통 기본 깊이를 줄마다 박아 둠 (다른 묶음 기본 깊이와 섞이지 않게)
    return D


def _obst_write(out, D):
    """묶음 순서대로 layers 를 다시 짓고 (옛 화면 = 층 색 · kind 글로 그림) 줄 · 점의 묶음 수를 세어 씀."""
    gids = [g['id'] for g in D['groups']]
    for g in D['groups']:
        g['n'] = sum(1 for q in D['lines'] if q.get('group') == g['id']) + sum(1 for q in D['points'] if q.get('group') == g['id'])
    D['layers'] = [{'name': g['name'], 'color': g['color']} for g in D['groups']]
    D['kinds'] = obst_kinds('point')                 # 보기 화면 [찍기] 의 점 종류 · 기본 치수 (표 = 여기 한 곳)
    for ln in D['lines']:
        ln['layer'] = gids.index(ln['group']) if ln.get('group') in gids else 0
        ln['kind'] = ln.get('tag') or ln.get('kind') or '지장물'
    _write_atomic(os.path.join(out, 'data', OBST_FILE), 'window.RV_OBST = ' + json.dumps(D, ensure_ascii=False) + ';\n')


def save_obst_points(out, text):
    """보기 화면이 고친 점 지장물 (더블클릭 치수 · 직접 찍기 · 지우기) → data/obstacles.js 의 points 만 바꿔 씀.
    text = 'window.RV_OBST = {...};' 또는 JSON · 줄 · 다른 칸은 그대로 · 찍은 점 묶음 (id 'pick_…') 만 새로 받음. → 점 수."""
    s = str(text or '')
    if '=' in s.split('{', 1)[0]:
        s = s.split('=', 1)[1]
    s = s.strip().rstrip(';').strip()
    V = json.loads(s)
    if not isinstance(V, dict) or not isinstance(V.get('points'), list):
        raise ValueError('지장물 점 자료 꼴이 아님')
    D = _obst_read(out)
    if V.get('full') is True:                     # 묶음 불러오기 · 지우기를 되돌린 뒤 (JACK 1216) = 줄 · 묶음까지 화면 것으로
        ls, gs = V.get('lines'), V.get('groups')
        gs = [] if gs is None else gs                # 아주 옛 자료 (묶음 칸 없음)
        ls = [] if ls is None else ls
        if not isinstance(ls, list) or not isinstance(gs, list) or not all(isinstance(q, dict) for q in ls + gs):
            raise ValueError('지장물 자료 꼴이 아님')
        ids = {str(g.get('id')) for g in gs}
        D = {k: v for k, v in V.items() if k != 'full'}
        D['groups'] = [g for g in gs if g.get('id')]
        D['lines'] = [q for q in ls if q.get('group') is None or str(q.get('group')) in ids]
    if D is None:
        raise ValueError('지장물 파일 없음')
    gids = {g['id'] for g in D['groups']}
    for g in V.get('groups') or []:               # 찍은 점 묶음 (종류 = 표의 점 종류만)
        if isinstance(g, dict) and str(g.get('id', '')).startswith('pick_') and g.get('code') in OBST_KIND and g['id'] not in gids:
            K = OBST_KIND[g['code']]
            if K['geom'] == 'point':
                D['groups'].append({'id': g['id'], 'code': K['code'], 'name': K['tag'] or K['name'], 'kind': K['name'], 'file': '',
                                    'geom': 'point', 'color': K['color'], 'n': 0, 'pt': dict(K['pt'])})
                gids.add(g['id'])
    pts = []
    for p in V['points']:
        if not isinstance(p, dict) or p.get('group') not in gids:
            continue
        try:
            x, y = float(p['x']), float(p['y'])
        except (KeyError, TypeError, ValueError):
            continue
        q = {k: p[k] for k in ('group', 'code', 'tag', 'label', 'll', 'on') if k in p}
        q.update(x=round(x, 3), y=round(y, 3), shape=p.get('shape') if p.get('shape') in ('round', 'rect', 'pole') else 'round')
        q['g'] = round(float(p['g']), 3) if isinstance(p.get('g'), (int, float)) else None
        for k in ('dia', 'w', 'l', 'depth', 'height'):
            if isinstance(p.get(k), (int, float)) and p[k] > 0:
                q[k] = round(min(float(p[k]), 50.0), 3)
        pts.append(q)
    D['points'] = pts
    used = {p['group'] for p in pts}
    D['groups'] = [g for g in D['groups'] if not (str(g['id']).startswith('pick_') and g['id'] not in used)]
    _obst_write(out, D)
    return len(pts)


def remove_obstacles(out, group_id):
    """묶음 하나 지우기 → (남은 묶음 수, 알림). 다 지우면 빈 자료 (화면 = 지장물 없음)."""
    D = _obst_read(out)
    if not D or not any(g['id'] == group_id for g in D['groups']):
        return None, '그 묶음 없음'
    g = next(g for g in D['groups'] if g['id'] == group_id)
    D['groups'] = [q for q in D['groups'] if q['id'] != group_id]
    D['lines'] = [q for q in D['lines'] if q.get('group') != group_id]
    D['points'] = [q for q in D['points'] if q.get('group') != group_id]
    _obst_write(out, D)
    return len(D['groups']), '지장물 묶음 지움 · %s · %s' % (g['name'], g.get('file') or '')


def _num(v, scale=1.0):
    if isinstance(v, str):
        v = ''.join(ch for ch in v if ch.isdigit() or ch == '.')
        try:
            v = float(v)
        except ValueError:
            return None
    return float(v) * scale if isinstance(v, (int, float)) and v > 0 else None


def _pos(v, lo, hi, dflt):
    try:
        v = float(v)
    except (TypeError, ValueError):
        return dflt
    return min(max(v, lo), hi) if v == v else dflt


def update_obstacles(out, path, type_field=None, dia_field=None, depth_field=None, label_field=None,
                     default_depth=1.0, log=print, code=None, name=None, sub=None, default_dia=None, box=None, pt=None):
    """지장물 SHP → data/obstacles.js 에 묶음 하나 더하기 (같은 파일 · 같은 종류 = 그 묶음 바꿈 · 터파기 없음 · 고치기 없음).
    code = 종류 (OBST_KINDS) · 없으면 옛 호출 (type_field · label_field) = 사용자 지정 묶음. → (줄 · 점 수, 알림)."""
    import hashlib
    from .shp import read_dbf, read_shp_lines, read_shp_points, prj_crs, shp_geom
    geom = shp_geom(path)
    if geom not in ('line', 'point'):
        raise ValueError('선 · 점 SHP 만')
    if code not in OBST_KIND:                    # 옛 호출 · 모르는 코드 = 사용자 지정
        code = 'user' if geom == 'line' else 'puser'
        name = name or os.path.splitext(os.path.basename(path))[0]
    K = OBST_KIND[code]
    if K['geom'] != geom:
        raise ValueError('%s SHP 에 %s 종류는 못 씀' % ('선' if geom == 'line' else '점', K['name']))
    tag = K['tag']
    sb = None
    if K.get('subs'):
        sb = next((s for s in K['subs'] if s['code'] == sub), K['subs'][0])
        tag = sb['tag']
    if tag is None:
        tag = str(name or '').strip()[:12]
        if not tag:
            raise ValueError('사용자 지정 = 이름 필요')
    bx = None
    if K.get('box'):
        b0, b = K['box'], box if isinstance(box, dict) else {}
        bx = {'w': round(_pos(b.get('w'), 0.2, 20, b0['w']), 3), 'h': round(_pos(b.get('h'), 0.2, 20, b0['h']), 3),
              'n': int(_pos(b.get('n'), 1, 4, b0['n'])), 't': round(_pos(b.get('t'), 0.05, 2, b0['t']), 3)}
    ps = None
    if K.get('pt'):
        p0, q = K['pt'], pt if isinstance(pt, dict) else {}
        ps = {'shape': p0['shape']}
        for k in ('dia', 'w', 'l', 'depth', 'height'):
            if k in p0:
                ps[k] = round(_pos(q.get(k), 0.05, 50, p0[k]), 3)
    M = _mapping(out)
    if M:                                        # 3D 매핑 프로젝트: 원점 · 좌표계 = mapping.js (땅 · 범위는 아래)
        crs = M.get('crs', 'EPSG:5186')
        E0, N0 = float(M['origin'][0]), float(M['origin'][1])
    else:
        P = _read_js(os.path.join(out, 'data', 'project.js'), 'RV_PROJECT')
        crs = P.get('crs', 'EPSG:5186')
        E0, N0 = float(P['origin']['E']), float(P['origin']['N'])
        shots = P['shots']
        sen = [(s['e'] + E0, s['n'] + N0) for s in shots]
        sg = [s['groundZ'] for s in shots]
    fields, recs = read_dbf(path)
    src = prj_crs(path)
    tr = None
    note = ''
    if src is not None:
        from pyproj import CRS, Transformer
        if not src.equals(CRS.from_user_input(crs)):
            tr = Transformer.from_crs(src, CRS.from_user_input(crs), always_xy=True)
            note = '좌표계 %s → %s' % (src.to_string(), crs)
    else:
        note = '.prj 없음 → %s 로 봄' % crs
    dd = _pos(default_depth, 0, 20, 1.0)
    ddia = _num(default_dia, 0.001) if default_dia not in (None, '') else None   # 비우면 화면 기본 (0.15 m) · 표의 값은 창에 미리 채울 뿐
    lbl = lambda r: (str(r.get(label_field, '')).strip() if (r and label_field) else '') or tag   # noqa: E731
    gid = 'g' + hashlib.sha1(('%s|%s' % (os.path.normcase(os.path.abspath(path)), code)).encode('utf-8')).hexdigest()[:10]
    geo = Geo(crs)
    ol, opts, n_raw = [], [], 0
    if geom == 'line':
        lines = []
        for idx, pts in read_shp_lines(path):
            r = recs[idx] if idx < len(recs) else None
            if r is None and recs:
                continue
            pts = [[*tr.transform(p[0], p[1]), None] for p in pts] if tr else [[p[0], p[1], None] for p in pts]
            dia = (_num(r.get(dia_field), 0.001) if (r and dia_field) else None) or ddia
            dep = (_num(r.get(depth_field)) if (r and depth_field) else None)
            lines.append({'label': lbl(r), 'dia': dia, 'depth': dd if dep is None else dep, 'hasZ': False, 'pts': pts})
        n_raw = len(lines)
        lines = pipeload.densify(lines, 5.0)
        raw = [p for ln in lines for p in ln['pts']]
        if M:
            lines = _mapping_clip_ground(out, M, lines)
        else:
            lines = pipeload.clip_near(lines, sen, 200.0)
            lines = pipeload.ground_for(lines, sen, sg)
        for ln in lines:
            q = dict(group=gid, code=code, tag=tag, kind=tag, label=ln['label'],
                     dia=round(ln['dia'], 4) if ln['dia'] else None, depth=round(ln['depth'], 3),
                     pts=[[round(p[0] - E0, 3), round(p[1] - N0, 3), None] for p in ln['pts']],
                     g=[round(v, 3) if v is not None else None for v in ln['g']],
                     ll=[[round(v, 8) for v in geo.en_to_ll(p[0], p[1])] for p in ln['pts']])
            if bx:                               # 암거: 바깥 폭 · 높이 → 옛 화면은 관경 = 큰 쪽으로 관을 그림 (간섭 어림도 이 값)
                q['box'] = dict(bx)
                q['dia'] = round(max(bx['w'] * bx['n'] + bx['t'] * (bx['n'] + 1), bx['h'] + 2 * bx['t']), 3)
            ol.append(q)
    else:
        pts = []
        for idx, xy in read_shp_points(path):
            r = recs[idx] if idx < len(recs) else None
            if r is None and recs:
                continue
            x, y = tr.transform(xy[0], xy[1]) if tr else xy
            dep = _num(r.get(depth_field)) if (r and depth_field) else None
            pts.append({'pts': [[x, y, None]], 'label': lbl(r), 'depth': dep})
        n_raw = len(pts)
        raw = [p['pts'][0] for p in pts]
        # 밸브실 · 맨홀은 관에 붙는 것 (JACK 1214): 이미 넣은 선 지장물 중심선 2 m 안이면 그 위로 옮기고 그 관과 이어 둠
        D0 = _obst_read(out) or {'lines': []}
        o0 = D0.get('origin') or {}
        oE, oN = float(o0.get('E', E0) or E0), float(o0.get('N', N0) or N0)
        segs, per = [], {}
        for ln in D0.get('lines', []):
            gk = str(ln.get('group') or '')
            k = per[gk] = per.get(gk, -1) + 1
            q = [(p[0] + oE, p[1] + oN) for p in ln.get('pts') or [] if isinstance(p, (list, tuple)) and len(p) >= 2]
            segs.extend((a, b, gk, k) for a, b in zip(q[:-1], q[1:]))
        if code not in ('mh', 'valve'):                  # 관에 붙는 것은 밸브실 · 맨홀뿐 — 전주 · 소화전 · 사용자 점은 제자리 (1214 검토: 가스관 옆 전주가 관 위로 옮겨짐)
            segs = []
        for p in pts:
            x, y = p['pts'][0][0], p['pts'][0][1]
            best = None
            for a, b, gk, k in segs:
                if min(a[0], b[0]) - 2.0 > x or max(a[0], b[0]) + 2.0 < x or min(a[1], b[1]) - 2.0 > y or max(a[1], b[1]) + 2.0 < y:
                    continue                             # 먼 조각은 건너뜀 (점 · 조각이 많을 때 시간)
                dx, dy = b[0] - a[0], b[1] - a[1]
                L2 = dx * dx + dy * dy
                t = min(max(((x - a[0]) * dx + (y - a[1]) * dy) / L2, 0.0), 1.0) if L2 > 0 else 0.0
                qx, qy = a[0] + dx * t, a[1] + dy * t
                d = ((qx - x) ** 2 + (qy - y) ** 2) ** 0.5
                if d <= 2.0 and (best is None or d < best[0]):
                    best = (d, qx, qy, gk, k)
            if best:
                p['pts'][0][0], p['pts'][0][1] = best[1], best[2]
                p['on'] = {'group': best[3], 'line': best[4]}
        if M:
            x0, y0, x1, y1 = M['bbox']
            pts = [p for p in pts if x0 - 30 <= p['pts'][0][0] <= x1 + 30 and y0 - 30 <= p['pts'][0][1] <= y1 + 30]
            try:
                from .mapping import ground_sampler
                gs = ground_sampler(out)
            except Exception:                         # noqa: BLE001 — 땅 자료 없는 옛 프로젝트
                gs = None
            for p in pts:
                v = gs([p['pts'][0][0]], [p['pts'][0][1]])[0] if gs else float('nan')
                p['g'] = [float(v) if v == v else None]
        else:
            r2 = 200.0 ** 2
            pts = [p for p in pts if any((p['pts'][0][0] - a) ** 2 + (p['pts'][0][1] - b) ** 2 <= r2 for a, b in sen)] if sen else pts
            pts = pipeload.ground_for(pts, sen, sg)
        for p in pts:
            x, y = p['pts'][0][0], p['pts'][0][1]
            q = dict(group=gid, code=code, tag=tag, label=p['label'], x=round(x - E0, 3), y=round(y - N0, 3),
                     g=round(p['g'][0], 3) if p['g'][0] is not None else None,
                     ll=[round(v, 8) for v in geo.en_to_ll(x, y)], **ps)
            if p['depth'] is not None and 'depth' in q:
                q['depth'] = round(p['depth'], 3)
            if p.get('on'):
                q['on'] = p['on']
            opts.append(q)
    if n_raw and not ol and not opts:                 # 모두 현장 밖 → 빈 묶음을 남기지 않고 알림
        bb = M['bbox'] if M else ((min(s[0] for s in sen), min(s[1] for s in sen), max(s[0] for s in sen), max(s[1] for s in sen)) if sen else None)
        if bb:
            raise ValueError(pipeload.far_msg(raw, bb))
    D = _obst_read(out) or {'groups': [], 'lines': [], 'points': []}
    o = D.get('origin') or {}
    try:
        dx, dy = float(o.get('E', E0)) - E0, float(o.get('N', N0)) - N0
    except (TypeError, ValueError):
        dx = dy = 0.0
    if abs(dx) > 1e-6 or abs(dy) > 1e-6:          # 있던 자료 원점이 다르면 지금 원점으로 옮김
        for ln in D['lines']:
            ln['pts'] = [[round(p[0] + dx, 3), round(p[1] + dy, 3), p[2] if len(p) > 2 else None] for p in ln.get('pts') or []]
        for p in D['points']:
            p['x'], p['y'] = round(p['x'] + dx, 3), round(p['y'] + dy, 3)
    grp = {'id': gid, 'code': code, 'name': tag, 'kind': K['name'], 'file': os.path.basename(path), 'geom': geom,
           'color': K['color'], 'n': 0}
    if sb:
        grp['sub'] = sb['code']
        grp['subName'] = sb['name']
    if bx:
        grp['box'] = dict(bx)
    if ps:
        grp['pt'] = dict(ps)
    old = next((i for i, g in enumerate(D['groups']) if g['id'] == gid), None)
    if old is None:
        D['groups'].append(grp)
    else:
        D['groups'][old] = grp
    D['lines'] = [q for q in D['lines'] if q.get('group') != gid] + ol
    D['points'] = [q for q in D['points'] if q.get('group') != gid] + opts
    D['origin'] = {'E': E0, 'N': N0}
    D['defaultDepth'] = dd
    D['source'] = os.path.basename(path)
    _obst_write(out, D)
    n = len(ol) + len(opts)
    cut = n_raw - (len(opts) if geom == 'point' else 0)
    rng = '매핑 범위 안' if M else '경로 200 m 안'
    if geom == 'point':
        nf = sum(1 for q in opts if not q.get('on'))
        msg = '%s 점 %d개 → %s %d개%s%s' % (tag, n_raw, rng, n, (' · 범위 밖 %d개 뺌' % cut) if cut else '', (' · 관 없는 점 %d개' % nf) if nf else '')
    else:
        msg = '%s 선 %d개 → %s 조각 %d개' % (tag, n_raw, rng, n)
    msg += (' · 묶음 바꿈' if old is not None else '') + ((' · ' + note) if note else '')
    log(msg)
    return n, msg


def _mapping(out):
    """3D 매핑 프로젝트 (data/project.js 없음 · data/mapping.js 있음) 면 RV_MAPPING · 아니면 None."""
    if os.path.exists(os.path.join(out, 'data', 'project.js')):
        return None
    p = os.path.join(out, 'data', 'mapping.js')
    return _read_js(p, 'RV_MAPPING') if os.path.exists(p) else None


def _mapping_clip_ground(out, M, lines, pad=30.0):
    """3D 매핑 프로젝트: 매핑 범위 (+pad) 안 덩어리마다 한 줄 · 땅 높이 g = 매끈한 땅 (DTM · 관로와 같음)."""
    import numpy as np
    from .mapping import ground_sampler
    x0, y0, x1, y1 = M['bbox']
    inside = lambda p: x0 - pad <= p[0] <= x1 + pad and y0 - pad <= p[1] <= y1 + pad   # noqa: E731
    cut = []
    for ln in lines:
        run = []
        for p in ln['pts']:
            if inside(p):
                run.append(p)
            else:
                if len(run) >= 2:
                    cut.append(dict(ln, pts=run))
                run = []
        if len(run) >= 2:
            cut.append(dict(ln, pts=run))
    try:
        g = ground_sampler(out)
    except Exception:                                 # noqa: BLE001 — 땅 자료가 하나도 없는 옛 프로젝트 (1126 검토)
        g = None
    for ln in cut:
        gz = g([p[0] for p in ln['pts']], [p[1] for p in ln['pts']]) if g else [np.nan] * len(ln['pts'])
        ln['g'] = [float(v) if np.isfinite(v) else None for v in gz]
    return cut


# ---------------------------------------------------------------- 고친 관로 → SHP (중심선)

# 가시설 (RV_PIPES.lines[i].shore = [{a: 시작 측점 m, b: 끝 측점 m, t: 종류}] · 측점 = 줄 첫 점부터 평면 길이)
SHORE_NAMES = {'panel': '조립식간이흙막이', 'hpile': '토류벽흙막이', 'sheet': '시트파일'}
MAT_NAMES = {'ci': '주철관', 'steel': '강관', 'plastic': '비금속관'}      # RV_PIPES.lines[i].mat (보기 화면에서 고름)
# 관 매달기 (RV_PIPES.lines[i].hang[j] · 보기 화면 map3d.js HG_TYPE · HG_KIND 와 같은 이름 · 값이 없으면 기본 = 측면 브래킷 · 강관)
HANG_TYPES = {'frame': 'ㄱ형강 틀(TYPE-A)', 'bracket': '측면 브래킷', 'hanger': '거더 사이 행거', 'anchor': '바닥판 밑 앵커', 'shelf': '방호벽 바깥 받침대'}
HANG_KINDS = {'steel': '강관(도복장)', 'sus': '스테인리스 강관', 'dcip': '덕타일주철관', 'pe': 'PE관', 'dual': '이중보온관'}
HANG_DUAL = [(80, 250), (100, 250), (150, 350), (200, 450), (300, 560)]   # 단열이중관 외경 표 (관경 → 외경 mm · 상세도 · 표 밖 = 어림) — map3d.js HG_DUAL 과 같음


def _hang_dual_a(mm):
    i = 0
    while i + 2 < len(HANG_DUAL) and mm > HANG_DUAL[i + 1][0]:
        i += 1
    (d0, a0), (d1, a1) = HANG_DUAL[i], HANG_DUAL[i + 1]
    return max(mm + 20, a0 + (a1 - a0) * (mm - d0) / (d1 - d0))


def _hang_qty(h, dia, length):
    """매달기 수량 (map3d.js hgQty 와 같은 셈 · 근거 = 2019 관망정비 관매달기 상세도 · 강구조공 수량산출서 (사용자 제공 1222)):
    개소 = 올림(길이 ÷ 지지 간격 · 기본 4 m) · TYPE-A 개소당 ㄱ형강 11.47 kg (틀 안 250 = 도면값 · 그 밖 = 1.68 + 4 × (안치수 − 0.25) m 비례 어림 × 6.85 kg/m)
    · 할증 5 % 올림 · 앵커 2 · 페인트 0.3 × ㄱ형강 길이 ㎡ · 강관비계 = 길이 × 3.0 ㎡ · ㄱ형강 틀이 아니면 철골 = None."""
    import math
    num = lambda v: isinstance(v, (int, float)) and not isinstance(v, bool)   # noqa: E731
    sup = min(max(float(h['support']), 1.0), 6.0) if num(h.get('support')) else 4.0
    mm = (dia or 0.2) * 1000
    ins = float(h['insul']) if num(h.get('insul')) else ((_hang_dual_a(mm) - mm) / 2 if h.get('kind') == 'dual' else 0.0)
    fi = float(h['frame_in']) if num(h.get('frame_in')) else min(max(round(mm + 2 * ins), 150), 800)
    n = max(1, math.ceil(length / sup - 1e-9))
    q = {'HANG_N': n, 'SCAF_M2': round(length * 3.0, 2)}
    if (h.get('type') or 'frame') == 'frame':
        dl = 4 * (fi / 1000 - 0.25)
        kg1 = 11.47 + dl * 6.85
        q.update({'ANGLE_KG': round(math.ceil(kg1 * 1.05 * 100 - 1e-6) / 100 * n, 2), 'ANCHOR_N': 2 * n, 'PAINT_M2': round(round(0.3 * (1.68 + dl), 2) * n, 2)})
    return q


def _hang_pipe(h, dia=None):
    """매달기 구간의 관 종류 글 (이중보온관 = 내관 · 외피 · 보온 두께 함께 · 보온 값이 없으면 외경 표에서)."""
    k = h.get('kind') if h.get('kind') in HANG_KINDS else 'steel'
    if k != 'dual':
        ins = h.get('insul')
        return HANG_KINDS[k] + (' 보온%dmm' % round(ins) if isinstance(ins, (int, float)) and ins > 0 else '')
    inner = {'steel': '강관', 'dcip': '덕타일', 'pe': 'PE'}.get(h.get('inner'), '강관')
    jacket = {'pe': 'PE', 'al': '알루미늄'}.get(h.get('jacket'), 'PE')
    mm = (dia or 0.2) * 1000
    ins = h.get('insul') if isinstance(h.get('insul'), (int, float)) else (_hang_dual_a(mm) - mm) / 2
    return '이중보온관(%s/%s %dmm)' % (inner, jacket, round(ins))


def guess_mat(text):
    """관 이름 · 묶음 글자로 관종 짐작 (보기 화면과 같은 규칙) · 모르면 주철관."""
    import re
    u = str(text or '').upper()
    if re.search(r'비금속|폴리|PVC|HDPE|GRP|(?<![A-Z])PE(?![A-Z])', u):
        return 'plastic'
    if re.search(r'강관|STEEL|STPW|STS|(?<![A-Z])SP(?![A-Z])', u):
        return 'steel'
    return 'ci'


def _cut_at(xy, s_marks):
    """평면 줄 xy 를 측점들에서 자른 조각들 → [(s0, s1, [[x, y], …])]. 측점은 줄 안 값만."""
    seg = [((xy[k + 1][0] - xy[k][0]) ** 2 + (xy[k + 1][1] - xy[k][1]) ** 2) ** 0.5 for k in range(len(xy) - 1)]
    L = sum(seg)
    cuts = sorted({0.0, L} | {min(max(float(s), 0.0), L) for s in s_marks})

    def at(s):                                   # 측점 s 의 자리 · 그 앞 꼭짓점 번호
        acc = 0.0
        for k, d in enumerate(seg):
            if s <= acc + d or k == len(seg) - 1:
                t = 0.0 if d <= 0 else min(max((s - acc) / d, 0.0), 1.0)
                return [xy[k][0] + (xy[k + 1][0] - xy[k][0]) * t, xy[k][1] + (xy[k + 1][1] - xy[k][1]) * t], k
            acc += d
        return list(xy[-1]), len(xy) - 2

    out = []
    for s0, s1 in zip(cuts[:-1], cuts[1:]):
        if s1 - s0 < 1e-6:
            continue
        p0, k0 = at(s0)
        p1, k1 = at(s1)
        acc, mid = 0.0, []
        for k, d in enumerate(seg):              # 두 측점 사이 꼭짓점
            acc += d
            if s0 + 1e-6 < acc < s1 - 1e-6:
                mid.append(list(xy[k + 1]))
        out.append((s0, s1, [p0] + mid + [p1]))
    return out


def export_pipes_shp(out, shp_path):
    """data/pipes.js 의 원래 꼭짓점(ctrl · 고친 점 포함)만으로 중심선 SHP. → 선 수.
    가시설 구간은 그 자리에서 선을 끊고 SHORING 속성에 가시설 이름 (1124 JACK)."""
    from .shp import write_lines
    from pyproj import CRS
    D = _read_js(os.path.join(out, 'data', 'pipes.js'), 'RV_PIPES')
    M = _mapping(out)
    if M:                                        # 3D 매핑 프로젝트: 관로 원점 (없으면 매핑 원점) · 매핑 좌표계
        o = D.get('origin') or {}
        P = {'crs': M.get('crs', 'EPSG:5186')}
        E0, N0 = float(o.get('E', M['origin'][0])), float(o.get('N', M['origin'][1]))
    else:
        P = _read_js(os.path.join(out, 'data', 'project.js'), 'RV_PROJECT')
        E0, N0 = float(P['origin']['E']), float(P['origin']['N'])
    names = [l.get('name', '') for l in D.get('layers', [])]
    lines = []
    for ln in D.get('lines', []):
        pts = ln['pts']
        idx = ln.get('ctrl') or list(range(len(pts)))
        xy = [[pts[i][0] + E0, pts[i][1] + N0] for i in idx if 0 <= i < len(pts)]
        if len(xy) < 2:
            continue
        dia = ln.get('dia')
        shore = [q for q in (ln.get('shore') or [])
                 if isinstance(q, dict) and isinstance(q.get('a'), (int, float)) and isinstance(q.get('b'), (int, float))]
        hang = [h for h in (ln.get('hang') or [])                        # 관 매달기 구간 (1222 · 보기 화면 hangFix 가 적음 · s0 ~ s1 = 들어가는 ~ 나오는 절점 측점)
                if isinstance(h, dict) and isinstance(h.get('s0'), (int, float)) and isinstance(h.get('s1'), (int, float))]
        marks = [v for q in shore for v in (q['a'], q['b'])] + [v for h in hang for v in (h['s0'], h['s1'])]
        for s0, s1, part in _cut_at(xy, marks):
            mid = 0.5 * (s0 + s1)
            q = next((q for q in shore if min(q['a'], q['b']) - 1e-6 <= mid <= max(q['a'], q['b']) + 1e-6), None)
            hq = next((h for h in hang if min(h['s0'], h['s1']) - 1e-6 <= mid <= max(h['s0'], h['s1']) + 1e-6), None)
            lines.append({'pts': part, 'rec': {
                'DIA_MM': round(dia * 1000) if dia else None,
                'NAME': ln.get('label') or '',
                'GROUP': names[ln['layer']] if isinstance(ln.get('layer'), int) and ln['layer'] < len(names) else '',
                'LEN_M': s1 - s0,
                'PIPE_MAT': MAT_NAMES[ln['mat'] if ln.get('mat') in MAT_NAMES else guess_mat(
                    '%s %s' % (ln.get('label') or '',
                               names[ln['layer']] if isinstance(ln.get('layer'), int) and ln['layer'] < len(names) else ''))],
                'SHORING': SHORE_NAMES.get(q.get('t'), str(q.get('t') or '')) if q else '',
                'HANG': HANG_TYPES.get(hq.get('type'), HANG_TYPES['frame']) if hq else '',
                'HANG_PIPE': _hang_pipe(hq, dia) if hq else '',
                **(_hang_qty(hq, dia, float(hq['hl']) if isinstance(hq.get('hl'), (int, float)) else s1 - s0) if hq else {})}})   # hl = 매단 길이 (보기 화면이 적음 · 없으면 구간 길이)
    fields = [('DIA_MM', 'N', 6, 0), ('NAME', 'C', 60, 0), ('GROUP', 'C', 30, 0), ('LEN_M', 'N', 12, 2),
              ('PIPE_MAT', 'C', 20, 0), ('SHORING', 'C', 30, 0), ('HANG', 'C', 30, 0), ('HANG_PIPE', 'C', 40, 0),
              ('HANG_N', 'N', 6, 0), ('ANGLE_KG', 'N', 12, 2), ('ANCHOR_N', 'N', 6, 0), ('PAINT_M2', 'N', 12, 2), ('SCAF_M2', 'N', 12, 2)]   # 매달기 수량 (개소 · ㄱ형강 kg 할증 포함 · 앵커 · 페인트 · 강관비계)
    wkt = CRS.from_user_input(P.get('crs', 'EPSG:5186')).to_wkt('WKT1_ESRI')
    return write_lines(shp_path, lines, fields, wkt, 'cp949')


EXTRA_SHP = [('valves', '_밸브실'), ('temp', '_임시점용'), ('perm', '_영구점용')]


def export_extra_shp(out, shp_path, extra):
    """관로 SHP 와 함께 나가는 다각형 SHP 들 (JACK 1215): 밸브실 평면 영역 · 임시점용 (터파기 범위) · 영구점용 (관 넓이).
    extra = {valves | temp | perm: [{'pts': [[E, N], …] (실제 좌표), 'rec': {속성: 값}}]} — 보기 화면이 셈한 것 그대로.
    파일 = <관로 이름>_밸브실.shp · _임시점용.shp · _영구점용.shp (없는 것은 안 씀) → [(파일, 개수)]"""
    from .shp import write_lines
    from pyproj import CRS
    M = _mapping(out)
    crs = (M or {}).get('crs') or _read_js(os.path.join(out, 'data', 'project.js'), 'RV_PROJECT').get('crs', 'EPSG:5186')
    wkt = CRS.from_user_input(crs).to_wkt('WKT1_ESRI')
    base = os.path.splitext(shp_path)[0]
    done = []
    for key, tail in EXTRA_SHP:
        rows = [q for q in ((extra or {}).get(key) or []) if isinstance(q, dict) and isinstance(q.get('pts'), list) and len(q['pts']) >= 3]
        if not rows:
            continue
        names, fields = [], []
        for q in rows:
            for k in (q.get('rec') or {}):
                if k not in names:
                    names.append(k)
        for k in names:                              # 숫자만 든 칸 = 숫자 (소수 3) · 그 밖 = 글자
            vals = [q['rec'].get(k) for q in rows if q.get('rec')]
            num = all(v is None or (isinstance(v, (int, float)) and not isinstance(v, bool)) for v in vals)
            fields.append((k, 'N', 14, 0 if num and all(v is None or float(v) == int(v) for v in vals) and k.endswith(('_MM', '_N')) else 3) if num else (k, 'C', 50, 0))
        n = write_lines(base + tail + '.shp', rows, fields, wkt, 'cp949', poly=True)
        done.append((os.path.basename(base + tail + '.shp'), n))
    return done


def main(argv=None):
    ap = argparse.ArgumentParser(description='로드뷰 폴더에 관로만 새로 넣기')
    ap.add_argument('out')
    ap.add_argument('pipes')
    ap.add_argument('--dia-field')
    ap.add_argument('--label-field')
    ap.add_argument('--depth', type=float)
    ap.add_argument('--layers')
    ap.add_argument('--default-dia', type=float, default=200.0)
    a = ap.parse_args(argv)
    try:
        sys.stdout.reconfigure(encoding='utf-8')
    except Exception:
        pass
    update(a.out, a.pipes, a.dia_field, a.label_field, a.depth, a.layers, a.default_dia)
    return 0


if __name__ == '__main__':
    sys.exit(main())
