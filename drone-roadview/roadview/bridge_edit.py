# -*- coding: utf-8 -*-
"""다리 고치기 (JACK 1222 «다리는 MCP 로 고쳐지게 — 교각이 하부 도로에 섰거나 · 차선이 잘못 만들어졌거나»)

3D 설계 (지도 기반) 의 다리는 만들 때 한 번 그물로 구워짐 → 고치려면 다시 구워야 함.
    만들 때   work/furn_in.pkl  = 도로 시설을 만든 입력 (중심선 · 링크 · 계획된 다리 · 종단 · 옵션) — mapdesign 이 남김
              data/bridges.js   = 다리 목록 (window.RV_BRIDGES · id · 이름 · 길이 · 폭 · 차선 · 교각 자리)
    고칠 때   data/bridges_edit.json = 다리마다 고친 값 {id: {lanes, w, dz, hidden, piers: [s…]}}
              → refurn(): 같은 입력 + 고친 값으로 도로 시설 그물만 다시 만들어 그 조각 (tiles/x_furn.png 을 쓰는 조각) 을 바꿔 씀 → 화면이 그 조각만 다시 읽음
명령 (cmd): bridges.list · bridge.set · bridge.pier.move · bridge.pier.add · bridge.pier.delete · bridge.reset → {'ok', 'data' | 'msg'}
"""
from __future__ import annotations

import json
import os
import pickle

CMDS = ('bridges.list', 'bridge.set', 'bridge.end', 'bridge.pier.move', 'bridge.pier.add', 'bridge.pier.delete', 'bridge.reset')
LANES = ('one', 'two', 'four', 'none')


def _p(out, *a):
    return os.path.join(out, *a)


def save_inputs(out, d):
    """만들 때 부름: 다시 굽는 데 쓸 입력을 남김"""
    os.makedirs(_p(out, 'work'), exist_ok=True)
    tmp = _p(out, 'work', 'furn_in.pkl.tmp')
    with open(tmp, 'wb') as fp:
        pickle.dump(d, fp, protocol=4)
    os.replace(tmp, _p(out, 'work', 'furn_in.pkl'))


def write_list(out, meta, first=False):
    if first:                                            # 처음 만든 다리 목록 (끝점을 옮기기 전 자리 · 높이) — 땅을 다시 다듬을 때 기준
        with open(_p(out, 'work', 'bridges0.json'), 'w', encoding='utf-8') as fp:
            json.dump(meta, fp, ensure_ascii=False)
    tmp = _p(out, 'data', 'bridges.js.tmp')
    with open(tmp, 'w', encoding='utf-8') as fp:
        fp.write('window.RV_BRIDGES = ' + json.dumps({'version': 1, 'bridges': meta}, ensure_ascii=False, separators=(',', ':')) + ';\n')
    os.replace(tmp, _p(out, 'data', 'bridges.js'))


def read_list(out):
    try:
        t = open(_p(out, 'data', 'bridges.js'), encoding='utf-8').read()
        return json.loads(t.split('=', 1)[1].strip().rstrip(';')).get('bridges') or []
    except Exception:                                    # noqa: BLE001
        return None


def read_edits(out):
    try:
        d = json.load(open(_p(out, 'data', 'bridges_edit.json'), encoding='utf-8'))
        return d if isinstance(d, dict) else {}
    except Exception:                                    # noqa: BLE001
        return {}


def write_edits(out, ed):
    f = _p(out, 'data', 'bridges_edit.json')
    if not ed:
        if os.path.exists(f):
            os.remove(f)
        return
    with open(f + '.tmp', 'w', encoding='utf-8') as fp:
        json.dump(ed, fp, ensure_ascii=False)
    os.replace(f + '.tmp', f)


def refurn(out, edits=None, say=lambda s: None):
    """도로 시설 그물만 다시 만들어 조각을 바꿔 씀 → 다리 목록 (meta)"""
    import numpy as np
    from . import roadfurn as RF
    from .mapdesign import in_poly
    from .mapping import demjs_sampler
    f = _p(out, 'work', 'furn_in.pkl')
    if not os.path.exists(f):
        raise RuntimeError('이 프로젝트는 다리를 고칠 자료가 없음 → 3D 설계를 다시 만든 뒤 가능')
    with open(f, 'rb') as fp:
        I = pickle.load(fp)
    mj = _p(out, 'data', 'mesh.json')
    mesh = json.load(open(mj, encoding='utf-8'))
    ti = next((t for t in mesh.get('tiles', []) if t.get('kind') == 'furn' and str(t.get('tex', '')).endswith('x_furn.png')), None)
    if ti is None:
        raise RuntimeError('도로 시설 조각이 없음 → 3D 설계를 다시 만든 뒤 가능')
    dem = demjs_sampler(out)
    X = np.asarray(I['X'], float)
    opts = dict(I['opts']); opts['bridge_edit'] = edits if edits is not None else read_edits(out)
    fm, fat, _marks, fi, _decks = RF.build(I['lnk'], I['ltyp'], I['cen'], lambda E, N: dem(np.asarray(E, float), np.asarray(N, float)), lambda E, N: in_poly(X, E, N),
                                           I['origin'], I['crs'], I['b'], opts, say, None, I['planned'], I['prof'])
    if fm is None:                                       # 다 숨겨 세모가 하나도 없음 = 꼭짓점 0 인 조각
        pos = np.zeros((0, 3), np.float32); uv = np.zeros((0, 2), np.float32)
    else:
        pos, uv = fm
        ti['texsize'] = fat.save(_p(out, 'data', 'tiles', 'x_furn.png'))
    bn = _p(out, 'data', ti['bin'])
    with open(bn + '.tmp', 'wb') as fp:
        fp.write(np.asarray(pos, np.float32).tobytes()); fp.write(np.asarray(uv, np.float32).tobytes())
    os.replace(bn + '.tmp', bn)
    ti['verts'] = int(len(pos)); ti['tris'] = int(len(pos) // 3)
    with open(mj + '.tmp', 'w', encoding='utf-8') as fp:
        json.dump(mesh, fp, ensure_ascii=False, separators=(',', ':'))
    os.replace(mj + '.tmp', mj)
    meta = fi.get('decks_meta') or []
    write_list(out, meta)
    return meta


def regrade(out, edits, say=lambda s: None):
    """끝점을 고친 다리가 올라탄 길 (다음 교차로까지) 을 다시 다듬고 땅 조각 · dem.js 를 고쳐 씀 → 높이가 바뀐 땅 조각 [bin 경로]
    ★[JACK 1222 «그 지점까지 바꾸고 높이 조정이 끝나면 해당 교량뿐만 아니라 그 경계에 있는 도로도 같이 다시 보정 — 절점 위치만 뾰족하게가 아니고»]
      늘 «처음 만든 땅» (work/terrain0.npz) 에서 다시 셈 → 여러 번 고쳐도 쌓이지 않고 · 처음대로 (reset) 하면 땅도 처음대로."""
    import base64
    import numpy as np
    from . import roadfurn as RF
    from . import mapextras as MX
    f0 = _p(out, 'work', 'terrain0.npz')
    if not os.path.exists(f0) or not os.path.exists(_p(out, 'work', 'bridges0.json')):
        raise RuntimeError('이 프로젝트는 땅을 다시 다듬을 자료가 없음 → 3D 설계를 다시 만든 뒤 가능')
    T = np.load(f0)
    Z0 = T['Z'].astype(np.float64); gx0, gy0, cell = [float(v) for v in T['g']]; kn = T['kn']
    ny, nx = Z0.shape
    with open(_p(out, 'work', 'furn_in.pkl'), 'rb') as fp:
        I = pickle.load(fp)
    meta0 = json.load(open(_p(out, 'work', 'bridges0.json'), encoding='utf-8'))
    Z = Z0.copy()

    def zat(E, N):
        fx, fy = (np.asarray(E, float) - gx0) / cell, (np.asarray(N, float) - gy0) / cell
        ix = np.clip(np.floor(fx).astype(int), 0, nx - 2); iy = np.clip(np.floor(fy).astype(int), 0, ny - 2)
        tx, ty = np.clip(fx - ix, 0, 1), np.clip(fy - iy, 0, 1)
        return (Z[iy, ix] * (1 - tx) + Z[iy, ix + 1] * tx) * (1 - ty) + (Z[iy + 1, ix] * (1 - tx) + Z[iy + 1, ix + 1] * tx) * ty
    pins, brs, moved = [], [], []
    for m in meta0:
        en = ((edits or {}).get(m['id']) or {}).get('ends') or {}
        ea, eb = en.get('a') or [None, None, None], en.get('b') or [None, None, None]
        P = np.array(m['path'], float)
        a2 = np.array(ea[:2], float) if ea[0] is not None else P[0]; b2 = np.array(eb[:2], float) if eb[0] is not None else P[-1]
        if ea[0] is not None or eb[0] is not None:
            ch = b2 - a2; l2 = float(ch @ ch) or 1e-9
            P = np.array([a2] + [q_ for q_ in P[1:-1] if 0.08 < float((q_ - a2) @ ch) / l2 < 0.92] + [b2], float)
        brs.append((P, bool(m.get('small'))))
        if en:
            za = float(ea[2]) if ea[2] is not None else float(m['z0']); zb = float(eb[2]) if eb[2] is not None else float(m['z1'])
            d_ = (b2 - a2) / max(float(np.hypot(*(b2 - a2))), 1e-9)
            for q_, u_, z_ in ((a2, -d_, za), (b2, d_, zb)):  # 끝점 밖 2 m (둑 위 도로) 의 지금 높이와 새 상판 높이 (− 0.15) 의 차 = 그 끝에서 도로를 올리고 내릴 양
                dz_ = (z_ - 0.15) - float(zat(*(q_ + u_ * 2.0)))
                if abs(dz_) > 0.03:
                    pins.append((float(q_[0]), float(q_[1]), dz_, float(u_[0]), float(u_[1])))
            moved.append((P, float(m['w']), za, zb, bool(m.get('small'))))
    if pins:
        # 고치는 양 = 끝점에서 멀어질수록 완만히 0 으로 (거리 R = 높이 차 ÷ 4 % · 15 m 는 넘게 · 부드러운 S 꼴) — 그 범위 안의 길 전부 (만나는 길 포함) 가 같은 양만큼 따라오므로
        #   교차로에서 길끼리 어긋나지 않고, 끝점만 뾰족해지지 않음. 늘 처음 땅에서 셈하므로 다시 고쳐도 쌓이지 않음.
        def delta(E, N):
            E = np.asarray(E, float); N = np.asarray(N, float); out_ = np.zeros(E.shape)
            for px_, py_, dz_, ux_, uy_ in pins:
                R_ = max(15.0, abs(dz_) / 0.04)
                u_ = np.clip(1.0 - np.hypot(E - px_, N - py_) / R_, 0, 1)
                side_ = np.clip(((E - px_) * ux_ + (N - py_) * uy_ + 2.0) / 4.0, 0, 1)      # 그 끝의 바깥쪽 (다리 반대편 끝 쪽 땅은 안 건드림)
                v_ = dz_ * u_ * u_ * (3 - 2 * u_) * side_
                out_ = np.where(np.abs(v_) > np.abs(out_), v_, out_)
            return out_
        BP = [RF._resample(b_[0], 3.0)[0] for b_ in brs]
        pf = {}
        for ci, c in enumerate(I['cen']):
            if len(c['pts']) < 2:
                continue
            Q1 = RF._resample(c['pts'], 1.0)[0]
            dl = delta(Q1[:, 0], Q1[:, 1])
            ii = np.nonzero(np.abs(dl) > 0.02)[0]
            if not len(ii):
                continue
            pf[ci] = {'Q': Q1, 'z': zat(Q1[:, 0], Q1[:, 1]) + dl, 'lo': int(ii[0]), 'hi': int(ii[-1]), 'w': float(c['w']), 'portals': []}
        if pf:
            Z2, _, _ = RF.grade_profiles(Z, gx0, gy0, cell, pf, BP)
            Z[:] = Z2
        GE, GN = np.meshgrid(gx0 + np.arange(nx) * cell, gy0 + np.arange(ny) * cell)
        for P, w, za, zb, sm_ in moved:                   # 고친 다리 밑 땅 = 상판 1.7 m 아래로 (상판이 땅에 묻히지 않게) · 작은 다리만 (큰 다리는 원래 떠 있음)
            a_, b_ = P[0], P[-1]; L_ = float(np.hypot(*(b_ - a_)))
            if not sm_ or L_ < 4.0:
                continue
            d_ = (b_ - a_) / L_; n_ = np.array([-d_[1], d_[0]]); hw = w / 2 + 1.5
            P0, P1 = a_ + d_ * 1.2, b_ - d_ * 1.2
            Mb = MX.raster_polys([np.array([P0 + n_ * hw, P1 + n_ * hw, P1 - n_ * hw, P0 - n_ * hw])], gx0, gy0, cell, Z.shape)
            if Mb.any():
                al = np.clip(((GE - a_[0]) * d_[0] + (GN - a_[1]) * d_[1]) / L_, 0, 1)
                Z[:] = np.where(Mb, np.minimum(Z, za + (zb - za) * al - 1.7), Z)
    fc = _p(out, 'work', 'terrain_cur.npz')
    cur = np.load(fc)['Z'].astype(np.float64) if os.path.exists(fc) else Z0
    D = Z - cur
    if float(np.abs(D).max()) < 1e-4:
        return []
    mp = json.loads(open(_p(out, 'data', 'mapping.js'), encoding='utf-8').read().split('=', 1)[1].strip().rstrip(';'))
    E0, N0 = float(mp['origin'][0]), float(mp['origin'][1])
    mesh = json.load(open(_p(out, 'data', 'mesh.json'), encoding='utf-8'))
    changed = []
    for t in mesh.get('tiles', []):                       # 땅 조각 = 꼭짓점 높이만 고침 (자리 · 세모 · 겉 그림 그대로)
        if t.get('kind'):
            continue
        bn = _p(out, 'data', t['bin']); nv = int(t['verts'])
        raw = np.fromfile(bn, np.float32)
        pos = raw[:nv * 3].reshape(-1, 3).copy()
        fx, fy = (pos[:, 0] + E0 - gx0) / cell, (pos[:, 1] + N0 - gy0) / cell
        ix = np.clip(np.floor(fx).astype(int), 0, nx - 2); iy = np.clip(np.floor(fy).astype(int), 0, ny - 2)
        tx, ty = np.clip(fx - ix, 0, 1), np.clip(fy - iy, 0, 1)
        dz = (D[iy, ix] * (1 - tx) + D[iy, ix + 1] * tx) * (1 - ty) + (D[iy + 1, ix] * (1 - tx) + D[iy + 1, ix + 1] * tx) * ty
        if float(np.abs(dz).max()) < 1e-4:
            continue
        pos[:, 2] += dz.astype(np.float32)
        with open(bn + '.tmp', 'wb') as fp:
            fp.write(pos.tobytes()); fp.write(raw[nv * 3:].tobytes())
        os.replace(bn + '.tmp', bn); changed.append(t['bin'])
    origin = mp['origin']
    Zs = np.where(kn, Z, np.nan).astype('<f4'); DT = 128; dt = {}
    old = json.loads(open(_p(out, 'data', 'dem.js'), encoding='utf-8').read().split('=', 1)[1].strip().rstrip(';'))
    DT = int(old.get('tile') or 128)
    for iy_ in range((ny - 1) // DT + 1):
        for ix_ in range((nx - 1) // DT + 1):
            sub = np.full((DT + 1, DT + 1), np.nan, '<f4')
            blk = Zs[iy_ * DT:iy_ * DT + DT + 1, ix_ * DT:ix_ * DT + DT + 1]
            sub[:blk.shape[0], :blk.shape[1]] = blk
            if np.isfinite(sub).any():
                dt['%d_%d' % (ix_, iy_)] = base64.b64encode(sub.tobytes()).decode('ascii')
    old['tiles'] = dt
    with open(_p(out, 'data', 'dem.js.tmp'), 'w', encoding='utf-8') as fp:
        fp.write('window.RV_DEM = ' + json.dumps(old) + ';\n')
    os.replace(_p(out, 'data', 'dem.js.tmp'), _p(out, 'data', 'dem.js'))
    np.savez_compressed(fc, Z=Z.astype('<f4'))
    return changed


def set_ends(out, bid, a=None, b=None):
    """다리 끝점 (a 시점 · b 종점 = {E?, N?, z?}) 을 고침 → {'ok', 'bridge', 'tiles', 'dem'} | {'ok': False, 'msg'}"""
    import numpy as np
    from .mapdesign import in_poly
    meta = read_list(out)
    if meta is None:
        return {'ok': False, 'msg': '다리 목록 없음 (3D 설계로 다시 만든 프로젝트에서만)'}
    m = next((q for q in meta if q['id'] == str(bid)), None)
    if m is None:
        return {'ok': False, 'msg': 'id 는 다리 번호 (bridges.list 의 id · 예: b0)'}
    ed = read_edits(out); old = json.loads(json.dumps(ed))
    cur = dict(ed.get(m['id']) or {}); en = {k: list(v) for k, v in (cur.get('ends') or {}).items()}
    try:
        I = pickle.load(open(_p(out, 'work', 'furn_in.pkl'), 'rb'))
    except Exception:                                    # noqa: BLE001
        return {'ok': False, 'msg': '이 프로젝트는 다리를 고칠 자료가 없음 → 3D 설계를 다시 만든 뒤 가능'}
    polys = [np.asarray(R_, float) for R_ in ((I['opts'] or {}).get('road_polys') or []) if len(R_) >= 3]
    n = 0
    for key, v, z_now in (('a', a, m['z0']), ('b', b, m['z1'])):
        if not isinstance(v, dict):
            continue
        e = en.get(key) or [None, None, None]
        if v.get('E') is not None or v.get('N') is not None:
            E, N = _num(v.get('E')), _num(v.get('N'))
            if E is None or N is None:
                return {'ok': False, 'msg': 'E · N 은 도면 좌표 (둘 다)'}
            if not polys:
                return {'ok': False, 'msg': '도로경계 자료 없음 → 자리는 못 옮김 (높이만)'}
            if not any(R_[:, 0].min() <= E <= R_[:, 0].max() and R_[:, 1].min() <= N <= R_[:, 1].max() and bool(in_poly(R_, np.array([E]), np.array([N]))[0]) for R_ in polys):
                return {'ok': False, 'msg': '도로경계 밖 → 그 도로 안에서만'}
            e[0], e[1] = round(E, 2), round(N, 2); n += 1
        if v.get('z') is not None:
            z = _num(v.get('z'))
            if z is None or abs(z - float(z_now)) > 15:
                return {'ok': False, 'msg': 'z 는 상판 윗면 EL (지금 높이에서 ±15 m 안)'}
            e[2] = round(z, 2); n += 1
        en[key] = e
    if not n:
        return {'ok': False, 'msg': 'a (시점) · b (종점) 의 E,N 또는 z'}
    A = en.get('a') or [None] * 3; B = en.get('b') or [None] * 3
    xa = A[:2] if A[0] is not None else m.get('a') or m['path'][0]; xb = B[:2] if B[0] is not None else m.get('b') or m['path'][-1]
    if float(np.hypot(xa[0] - xb[0], xa[1] - xb[1])) < 6.0:
        return {'ok': False, 'msg': '두 끝점이 너무 가까움 (6 m 넘게)'}
    cur['ends'] = en; ed[m['id']] = cur
    try:
        write_edits(out, ed)
        tiles = regrade(out, ed)
        meta2 = refurn(out, ed)
    except Exception as ex:                              # noqa: BLE001
        write_edits(out, old)
        try:
            regrade(out, old); refurn(out, old)
        except Exception:                                # noqa: BLE001
            pass
        return {'ok': False, 'msg': '다시 못 만듦 (%s)' % (str(ex)[:80] or type(ex).__name__)}
    m2 = next((q for q in meta2 if q['id'] == m['id']), None)
    return {'ok': True, 'bridge': dict(m2, edited=True) if m2 else None, 'tiles': tiles, 'dem': bool(tiles)}


def _num(v):
    if isinstance(v, bool) or v is None:
        return None
    try:
        x = float(v)
    except (TypeError, ValueError):
        return None
    return x if x == x and abs(x) < 1e9 else None


def _int(v):
    x = _num(v)
    return int(x) if x is not None and x >= 0 and x == int(x) else None


def command(out, req):
    """req = {'cmd', …} → {'ok': True, 'data'} | {'ok': False, 'msg'} · 고친 뒤 화면이 조각을 다시 읽어야 하면 data['reload'] = True"""
    cmd = str(req.get('cmd') or '')
    meta = read_list(out)
    if meta is None:
        return {'ok': False, 'msg': '다리 목록 없음 (3D 설계로 다시 만든 프로젝트에서만 · 다리가 없는 현장일 수도)'}
    ed = read_edits(out)
    show = lambda m: dict(m, edited=m['id'] in ed)       # noqa: E731
    if cmd == 'bridges.list':
        return {'ok': True, 'data': {'bridges': [show(m) for m in meta], 'n': len(meta),
                                     'note': 's = 다리 시작점에서 다리를 따라 잰 거리 (m) · 교각 자리 piers[i].s (5 m 단위로 섬) · piers[i].on_road = 아랫길 위에 섬 (옮겨야 함 → bridge.pier.move 로 ds 를 ±5 ~ 15 m 씩 주어 on_road 가 false 가 될 때까지) · lanes: one 한 방향 2차로 · two 왕복 2차로 · four 왕복 4차로 · none 무늬 없음'}}
    if cmd == 'bridge.reset' and req.get('id') in (None, ''):
        if not ed:
            return {'ok': True, 'data': {'changed': 0}}
        old = dict(ed)
        tiles = []
        try:
            write_edits(out, {})
            if any((v_ or {}).get('ends') for v_ in old.values()):
                tiles = regrade(out, {})
            meta = refurn(out, {})
        except Exception as ex:                          # noqa: BLE001
            write_edits(out, old)
            return {'ok': False, 'msg': '다리를 다시 못 만듦 (%s)' % (str(ex)[:80] or type(ex).__name__)}
        return {'ok': True, 'data': {'changed': len(old), 'reload': True, 'tiles': tiles, 'ground': bool(tiles)}}
    bid = str(req.get('id') if req.get('id') is not None else '')
    m = next((q for q in meta if q['id'] == bid), None)
    if m is None:
        return {'ok': False, 'msg': 'id 는 다리 번호 (bridges.list 의 id · 예: b0)'}
    cur = dict(ed.get(bid) or {})
    L = float(m['len'])
    piers = [float(p['s']) for p in m.get('piers') or []]
    if cmd == 'bridge.end':
        end = req.get('end')
        if end not in ('start', 'end'):
            return {'ok': False, 'msg': 'end = start (시점) · end (종점)'}
        v = {}
        if req.get('E') is not None or req.get('N') is not None:
            v['E'], v['N'] = req.get('E'), req.get('N')
        if req.get('z') is not None and req.get('dz') is not None:
            return {'ok': False, 'msg': 'z · dz 중 하나'}
        if req.get('z') is not None:
            v['z'] = req.get('z')
        elif req.get('dz') is not None:
            dz = _num(req.get('dz'))
            if dz is None:
                return {'ok': False, 'msg': 'dz 는 수 (m)'}
            v['z'] = float(m['z0'] if end == 'start' else m['z1']) + dz
        r = set_ends(out, bid, a=v if end == 'start' else None, b=v if end == 'end' else None)
        return {'ok': True, 'data': {'bridge': r['bridge'], 'tiles': r['tiles'], 'reload': True, 'ground': True}} if r.get('ok') else {'ok': False, 'msg': r.get('msg')}
    if cmd == 'bridge.reset':
        if bid not in ed:
            return {'ok': True, 'data': {'changed': 0, 'bridge': show(m)}}
        cur = None
    elif cmd == 'bridge.set':
        n = 0
        if req.get('lanes') is not None:
            if req['lanes'] not in LANES:
                return {'ok': False, 'msg': 'lanes = one (한 방향 2차로) · two (왕복 2차로) · four (왕복 4차로) · none'}
            cur['lanes'] = req['lanes']; n += 1
        if req.get('w') is not None:
            w = _num(req['w'])
            if w is None or not 2.5 <= w <= 60:
                return {'ok': False, 'msg': 'w 는 폭 2.5 ~ 60 (m)'}
            cur['w'] = round(w, 2); n += 1
        if req.get('dz') is not None:
            dz = _num(req['dz'])
            if dz is None or not -10 <= dz <= 10:
                return {'ok': False, 'msg': 'dz 는 높이 −10 ~ 10 (m · 처음 높이에서)'}
            cur['dz'] = round(dz, 2); n += 1
        if req.get('hidden') is not None:
            if not isinstance(req['hidden'], bool):
                return {'ok': False, 'msg': 'hidden = true · false'}
            cur['hidden'] = req['hidden']; n += 1
        if not n:
            return {'ok': False, 'msg': 'lanes · w · dz · hidden 중 하나'}
    elif cmd in ('bridge.pier.move', 'bridge.pier.delete'):
        i = _int(req.get('pier'))
        if i is None or i >= len(piers):
            return {'ok': False, 'msg': '교각 없음 · pier 는 0 ~ %d' % (len(piers) - 1) if piers else '이 다리에는 교각이 없음'}
        if cmd == 'bridge.pier.delete':
            piers.pop(i)
        else:
            s = _num(req.get('s')); ds = _num(req.get('ds'))
            if (s is None) == (ds is None):
                return {'ok': False, 'msg': 's (다리 시작에서 m) 또는 ds (± m) 중 하나'}
            s = s if s is not None else piers[i] + ds
            if not 1.0 <= s <= L - 1.0:
                return {'ok': False, 'msg': '교각 자리는 1 ~ %.1f (m · 다리 안)' % (L - 1.0)}
            piers[i] = s
        cur['piers'] = sorted(round(v, 2) for v in piers)
    elif cmd == 'bridge.pier.add':
        s = _num(req.get('s'))
        if s is None or not 1.0 <= s <= L - 1.0:
            return {'ok': False, 'msg': 's 는 교각 자리 1 ~ %.1f (m · 다리 시작에서)' % (L - 1.0)}
        if any(abs(s - v) < 2.0 for v in piers):
            return {'ok': False, 'msg': '2 m 안에 이미 교각이 있음'}
        if len(piers) >= 200:
            return {'ok': False, 'msg': '교각은 200개까지'}
        cur['piers'] = sorted(round(v, 2) for v in piers + [s])
    else:
        return {'ok': False, 'msg': '모르는 명령 — ' + cmd}
    old = dict(ed)
    if cur is None:
        ed.pop(bid, None)
    else:
        ed[bid] = cur
    tiles = []
    try:
        write_edits(out, ed)
        if any((v_ or {}).get('ends') for v_ in old.values()) or any((v_ or {}).get('ends') for v_ in ed.values()):
            tiles = regrade(out, ed)                     # 끝점을 고쳤던 다리를 처음대로 = 땅도 처음대로
        meta = refurn(out, ed)
    except Exception as ex:                              # noqa: BLE001
        write_edits(out, old)
        try:
            refurn(out, old)
        except Exception:                                # noqa: BLE001
            pass
        return {'ok': False, 'msg': '다리를 다시 못 만듦 (%s)' % (str(ex)[:80] or type(ex).__name__)}
    m2 = next((q for q in meta if q['id'] == bid), None)
    return {'ok': True, 'data': {'bridge': dict(m2, edited=bid in ed) if m2 else None, 'reload': True, 'tiles': tiles, 'ground': bool(tiles)}}
