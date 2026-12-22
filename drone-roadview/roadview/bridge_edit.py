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
import threading

CMDS = ('bridges.list', 'bridge.set', 'bridge.end', 'bridge.ext', 'bridge.prof', 'bridge.pier.move', 'bridge.pier.add', 'bridge.pier.delete', 'bridge.reset', 'bridge.add', 'bridge.delete', 'bridge.copy', 'bridge.undo')
ADDED = '+'                                                 # 고친 값 파일에서 «사람이 새로 넣은 다리» 목록의 열쇠 [{id: 'n1', path, w, name}]
HIST_MAX = 20
_LOCK = threading.RLock()                                 # 고치기는 한 번에 하나 (화면 단추 · AI 명령이 겹치면 파일이 엇갈림 · 검토 1222)
SEC_TYPES = ('slab', 'girder', 'box', 'rahmen', 'steel')
SEC_NUM = {'deck_t': (0.2, 2.0), 'girder_h': (0.0, 5.0), 'girder_n': (1, 12), 'girder_w': (0.2, 8.0), 'rail_h': (0.3, 3.0), 'pier_w': (0.4, 6.0), 'pier_n': (1, 4), 'span': (5.0, 100.0),
           'pave_t': (0.0, 0.2), 'curb_w': (0.0, 2.0), 'pier_t': (0.3, 4.0), 'cap_h': (0.0, 3.0), 'cap_t': (0.5, 4.0), 'foot_h': (0.0, 2.0), 'wing': (0.0, 12.0), 'abut_t': (0.4, 3.0)}
SEC_PICK = {'type': SEC_TYPES, 'rail': ('wall', 'rail', 'both', 'none'), 'pier': ('T', 'wall', 'column'), 'pier_shape': ('round', 'rect')}
SEC_MAT = {'pave': ('asphalt', 'concrete'), 'deck': ('asphalt', 'concrete'), 'side': ('concrete', 'steel'), 'body': ('concrete', 'steel'), 'pier': ('concrete', 'steel'), 'abut': ('concrete', 'stone')}
SEC_BYTYPE = ('deck_t', 'girder_h', 'girder_n', 'girder_w', 'pave_t', 'rail', 'rail_h', 'pier', 'pier_shape', 'pier_t', 'cap_h')      # 형식을 바꾸면 (준 칸 말고는) 그 형식의 기본으로 돌아가는 칸 (재질은 mat 전부)
SEC_COPY = ('type', 'deck_t', 'girder_h', 'rail', 'rail_h', 'pier', 'pier_w', 'mat', 'pave_t', 'curb_w', 'pier_shape', 'pier_t', 'cap_h', 'cap_t', 'foot_h', 'abut_t')      # 단면 복사로 옮기는 칸
LANES = ('one', 'two', 'four', 'plain', 'none')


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
        for f_ in ('bridges_hist.json', 'tiles_z0.npz', 'terrain_cur.npz'):      # 앞 판의 되돌리기 기록 · 조각 기준은 새 판과 안 맞음
            if os.path.exists(_p(out, 'work', f_)):
                os.remove(_p(out, 'work', f_))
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


def _hist(out):
    try:
        h = json.load(open(_p(out, 'work', 'bridges_hist.json'), encoding='utf-8'))
        return h if isinstance(h, list) else []
    except Exception:                                    # noqa: BLE001
        return []


def _hist_push(out, old):
    """고치기 전 값을 기록 (한 단계 되돌리기 · HIST_MAX 칸)"""
    h = _hist(out); h.append(old); h = h[-HIST_MAX:]
    os.makedirs(_p(out, 'work'), exist_ok=True)
    with open(_p(out, 'work', 'bridges_hist.json'), 'w', encoding='utf-8') as fp:
        json.dump(h, fp, ensure_ascii=False)


class _SafeUnpickler(pickle.Unpickler):
    """work/furn_in.pkl 은 numpy 배열 · 기본 꼴 (dict · list · 수 · 글) 뿐 → 그 밖의 것은 안 받음 (남에게 받은 프로젝트의 파일이 코드를 돌리지 못하게 · 검토 1222)"""
    _OK = {'dict', 'list', 'tuple', 'set', 'frozenset', 'int', 'float', 'complex', 'str', 'bool', 'bytes', 'bytearray', 'slice', 'range'}

    def find_class(self, module, name):
        if module == 'builtins' and name in self._OK:
            return super().find_class(module, name)
        if module.split('.')[0] == 'numpy' and name in ('ndarray', 'dtype', '_reconstruct', 'scalar', '_frombuffer') or (module.startswith('numpy') and name in ('float64', 'float32', 'int64', 'int32', 'bool_', 'uint8')):
            return super().find_class(module, name)
        raise pickle.UnpicklingError('받지 않는 꼴 — %s.%s' % (module, name))


def load_inputs(out):
    with open(_p(out, 'work', 'furn_in.pkl'), 'rb') as fp:
        return _SafeUnpickler(fp).load()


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
    I = load_inputs(out)
    mj = _p(out, 'data', 'mesh.json')
    mesh = json.load(open(mj, encoding='utf-8'))
    ti = next((t for t in mesh.get('tiles', []) if t.get('kind') == 'furn' and str(t.get('tex', '')).endswith('x_furn.png')), None)
    if ti is None:
        raise RuntimeError('도로 시설 조각이 없음 → 3D 설계를 다시 만든 뒤 가능')
    dem = demjs_sampler(out)
    X = np.asarray(I['X'], float)
    opts = dict(I['opts']); opts['bridge_edit'] = edits if edits is not None else read_edits(out)
    planned = list(I['planned'])
    for nb in (opts['bridge_edit'].get(ADDED) or []):      # 사람이 새로 넣은 다리 (JACK 1222 보강 · 자료에 없는 다리) = 작은 다리로 · 높이 = 양 끝 (2 m 밖) 땅을 곧게
        try:
            P_ = RF._resample(np.asarray(nb['path'], float), 5.0)[0]
            d_ = (P_[-1] - P_[0]) / max(float(np.hypot(*(P_[-1] - P_[0]))), 1e-9)
            za_ = float(dem(np.array([P_[0][0] - d_[0] * 2.0]), np.array([P_[0][1] - d_[1] * 2.0]))[0]); zb_ = float(dem(np.array([P_[-1][0] + d_[0] * 2.0]), np.array([P_[-1][1] + d_[1] * 2.0]))[0])
            if np.isfinite(za_) and np.isfinite(zb_):
                planned.append({'path': P_, 'z': np.linspace(za_, zb_, len(P_)), 'w': float(nb['w']), 'src': 'user', 'small': True, 'name': str(nb.get('name') or ''), 'id': str(nb['id'])})
        except Exception:                                # noqa: BLE001
            continue
    try:                                                 # 처음 만들 때 사진에서 읽은 차선 (다시 구울 때는 사진을 안 읽음)
        opts['lanes0'] = {q['id']: q.get('lanes') for q in json.load(open(_p(out, 'work', 'bridges0.json'), encoding='utf-8'))}
    except Exception:                                    # noqa: BLE001
        pass
    fm, fat, _marks, fi, _decks = RF.build(I['lnk'], I['ltyp'], I['cen'], lambda E, N: dem(np.asarray(E, float), np.asarray(N, float)), lambda E, N: in_poly(X, E, N),
                                           I['origin'], I['crs'], I['b'], opts, say, None, planned, I['prof'])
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


def retrim(P, xa, xb):
    """선 P 의 시점을 xa · 종점을 xb (m · + 늘림 · − 줄임) 만큼 다리 방향으로 고침 (JACK 1222 미세보정) — 줄일 때는 4 m 는 남김"""
    import numpy as np
    P = np.asarray(P, float)
    seg = np.hypot(*np.diff(P, axis=0).T); cum = np.concatenate([[0.0], np.cumsum(seg)]); L = float(cum[-1])
    if L < 1e-6:
        return P
    ca, cb = max(0.0, -float(xa)), max(0.0, -float(xb))
    if ca + cb > L - 4.0:
        k = (L - 4.0) / max(ca + cb, 1e-9); ca, cb = ca * max(k, 0.0), cb * max(k, 0.0)
    at = lambda s_: np.array([np.interp(s_, cum, P[:, 0]), np.interp(s_, cum, P[:, 1])])      # noqa: E731
    mid = [q_ for q_, c_ in zip(P, cum) if ca + 1e-6 < c_ < L - cb - 1e-6]
    out = [at(ca)] + mid + [at(L - cb)]
    d0 = (P[1] - P[0]) / max(float(np.hypot(*(P[1] - P[0]))), 1e-9); d1 = (P[-1] - P[-2]) / max(float(np.hypot(*(P[-1] - P[-2]))), 1e-9)
    if xa > 0:
        out = [out[0] - d0 * float(xa)] + out
    if xb > 0:
        out = out + [out[-1] + d1 * float(xb)]
    return np.array(out, float)


def rigid(P, a2, b2):
    """선 P 를 늘이지 않고 통째로 돌려 옮김: 시점 → a2 · 방향 = a2 → b2 (길이는 처음 그대로)"""
    import numpy as np
    P = np.asarray(P, float); a2 = np.asarray(a2, float); b2 = np.asarray(b2, float)
    v0 = P[-1] - P[0]; v1 = b2 - a2
    if float(np.hypot(*v0)) < 1e-6 or float(np.hypot(*v1)) < 1e-6:
        return P
    th = float(np.arctan2(v1[1], v1[0]) - np.arctan2(v0[1], v0[0])); c, s_ = np.cos(th), np.sin(th)
    D = P - P[0]
    return a2[None, :] + np.stack([D[:, 0] * c - D[:, 1] * s_, D[:, 0] * s_ + D[:, 1] * c], 1)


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
    I = load_inputs(out)
    meta0 = json.load(open(_p(out, 'work', 'bridges0.json'), encoding='utf-8'))
    Z = Z0.copy()

    def zat(E, N):
        fx, fy = (np.asarray(E, float) - gx0) / cell, (np.asarray(N, float) - gy0) / cell
        ix = np.clip(np.floor(fx).astype(int), 0, nx - 2); iy = np.clip(np.floor(fy).astype(int), 0, ny - 2)
        tx, ty = np.clip(fx - ix, 0, 1), np.clip(fy - iy, 0, 1)
        return (Z[iy, ix] * (1 - tx) + Z[iy, ix + 1] * tx) * (1 - ty) + (Z[iy + 1, ix] * (1 - tx) + Z[iy + 1, ix + 1] * tx) * ty
    zones, brs, moved = [], [], []
    CQ = [RF._resample(c['pts'], 1.0)[0] for c in I['cen'] if len(c['pts']) >= 2]
    for m in meta0:
        en = ((edits or {}).get(m['id']) or {}).get('ends') or {}
        ea, eb = en.get('a') or [None, None, None], en.get('b') or [None, None, None]
        P = np.array(m['path'], float)
        ex = ((edits or {}).get(m['id']) or {}).get('ext') or {}
        if abs(float(ex.get('a') or 0)) > 0.01 or abs(float(ex.get('b') or 0)) > 0.01:
            P = retrim(P, float(ex.get('a') or 0), float(ex.get('b') or 0))
            if not en:
                moved.append((P, float(m['w']), float(m['z0']), float(m['z1']), bool(m.get('small'))))
        brs.append((P, bool(m.get('small'))))
        if not en:
            continue
        a2, b2 = P[0], P[-1]
        za = float(ea[2]) if ea[2] is not None else float(m['z0']); zb = float(eb[2]) if eb[2] is not None else float(m['z1'])
        d_ = (b2 - a2) / max(float(np.hypot(*(b2 - a2))), 1e-9)
        for q_, u_, z_, e_ in ((a2, -d_, za, ea), (b2, d_, zb, eb)):
            # ★[JACK 1222 «교량은 평면 위치 고정 · 절점을 끌어서 놓는 위치까지는 같은 레벨로 절점이 속한 도로가 정지»]
            #   구간 = 다리 끝 → 절점 (끌어 놓은 자리): 두 점을 모두 8 m 안으로 지나는 중심선이 있으면 그 사이 (굽은 길도 따라감) · 없으면 곧은 선 (중심선 자료가 없는 길도 됨)
            seg = np.array([q_, q_ + u_ * 1.5], float)        # 절점을 안 옮김 = 끝 바로 밖 1.5 m 만
            if e_[0] is not None:
                r_ = np.array(e_[:2], float); best = None
                for Qc in CQ:
                    da = np.hypot(Qc[:, 0] - q_[0], Qc[:, 1] - q_[1]); dr = np.hypot(Qc[:, 0] - r_[0], Qc[:, 1] - r_[1])
                    i0, i1 = int(da.argmin()), int(dr.argmin())
                    if da[i0] < 8.0 and dr[i1] < 8.0 and i0 != i1 and (best is None or da[i0] + dr[i1] < best[0]):
                        best = (float(da[i0] + dr[i1]), Qc[i0:i1 + 1] if i1 > i0 else Qc[i1:i0 + 1][::-1])
                seg = np.vstack([q_[None, :], best[1], r_[None, :]]) if best is not None else np.array([q_, r_], float)
            zones.append((RF._resample(seg, 0.5)[0], np.asarray(q_, float), np.asarray(u_, float), z_ - 0.15, max(float(m['w']) / 2 + 1.0, 3.0)))
        moved.append((P, float(m['w']), za, zb, bool(m.get('small'))))
    for nb in ((edits or {}).get(ADDED) or []):           # 새로 넣은 다리 = 다리 밑을 양옆 땅 높이로 이음 (상판에 묻히지 않게)
        try:
            Pn = np.asarray(nb['path'], float); dn = (Pn[-1] - Pn[0]) / max(float(np.hypot(*(Pn[-1] - Pn[0]))), 1e-9)
            moved.append((Pn, float(nb['w']), float(zat(*(Pn[0] - dn * 2.0))) + 0.15, float(zat(*(Pn[-1] + dn * 2.0))) + 0.15, True))
            brs.append((Pn, True))
        except Exception:                                # noqa: BLE001
            continue
    GE, GN = np.meshgrid(gx0 + np.arange(nx) * cell, gy0 + np.arange(ny) * cell)
    if zones or moved:
        import cv2
        polys = [np.asarray(R_, float) for R_ in ((I['opts'] or {}).get('road_polys') or []) if len(R_) >= 3]
        RP = MX.raster_polys(polys, gx0, gy0, cell, Z.shape) if polys else np.zeros(Z.shape, bool)
        for S_, q_, u_, zl, hw in zones:                      # 구간마다: 가운데 띠 = 그 높이 · 이어지는 도로 = 멀어질수록 완만히 원래 높이로 · 도로 밖 = 1:1.5 비탈
            bm = np.ones(Z.shape, np.uint8)
            ix = np.round((S_[:, 0] - gx0) / cell).astype(int); iy = np.round((S_[:, 1] - gy0) / cell).astype(int)
            ok = (ix >= 0) & (ix < nx) & (iy >= 0) & (iy < ny)
            if not ok.any():
                continue
            bm[iy[ok], ix[ok]] = 0
            dist = cv2.distanceTransform(bm, cv2.DIST_L2, 5) * cell
            out_ = ((GE - q_[0]) * u_[0] + (GN - q_[1]) * u_[1]) > -0.5       # 다리 끝의 바깥쪽만 (다리 밑 · 반대편 끝 쪽 땅은 안 건드림)
            core = out_ & (dist <= hw) & (RP | (dist <= min(hw, 2.5)))
            if not core.any():
                continue
            Rt = max(15.0, float(np.abs(zl - Z[core]).max()) / 0.04)          # 이어지는 길이 = 높이 차 ÷ 4 % (15 m 는 넘게)
            t_ = np.clip((dist - hw) / Rt, 0, 1); wgt = 1.0 - t_ * t_ * (3 - 2 * t_)
            road = out_ & RP & ~core & (dist <= hw + Rt)
            Z[:] = np.where(road, Z + (zl - Z) * wgt, Z)
            skirt = out_ & ~RP & ~core & (dist <= hw + 12.0)
            lim = (dist - min(hw, 2.5)) / 1.5
            Z[:] = np.where(skirt, np.clip(Z, zl - lim, zl + lim), Z)
            Z[:] = np.where(core, zl, Z)
        for P, w, za, zb, sm_ in moved:                   # 고친 다리 밑 땅 = 상판 1.7 m 아래로 (상판이 땅에 묻히지 않게) · 작은 다리만 (큰 다리는 원래 떠 있음)
            a_, b_ = P[0], P[-1]; L_ = float(np.hypot(*(b_ - a_)))
            if not sm_ or L_ < 4.0:
                continue
            d_ = (b_ - a_) / L_; n_ = np.array([-d_[1], d_[0]]); hw = w / 2 + 1.5
            P0, P1 = a_ + d_ * 1.2, b_ - d_ * 1.2
            Mb = MX.raster_polys([np.array([P0 + n_ * hw, P1 + n_ * hw, P1 - n_ * hw, P0 - n_ * hw])], gx0, gy0, cell, Z.shape)
            if Mb.any():                                  # 다리 밑 = 양옆 땅 높이를 가로로 이어 줌 (만들 때와 같은 셈 · 구덩이를 따로 파지 않음) · 상판에 묻히지만 않게
                al = np.clip(((GE - a_[0]) * d_[0] + (GN - a_[1]) * d_[1]) / L_, 0, 1)
                lt = np.clip(((GE - a_[0]) * n_[0] + (GN - a_[1]) * n_[1] + hw) / (2 * hw), 0, 1)
                cx, cy = a_[0] + d_[0] * al * L_, a_[1] + d_[1] * al * L_
                zl_ = zat(cx - n_[0] * (hw + 1.5), cy - n_[1] * (hw + 1.5)); zr_ = zat(cx + n_[0] * (hw + 1.5), cy + n_[1] * (hw + 1.5))
                Z[:] = np.where(Mb, np.minimum(np.minimum(Z, zl_ + (zr_ - zl_) * lt), za + (zb - za) * al - 0.3), Z)
    # ★[JACK 1222 «2번처럼 하면 그 위치만 파이는 거 아니야? → 1번 2번 같이»] 다리의 형하고를 고침 (bed_dz · + = 더 깊게) = 그 다리 밑만이 아니라 **그 물길을 따라** 바닥을 올리고 내림
    #   다리 사이는 곧게 잇고 · 다리 밖은 가까운 다리 값 그대로 · 물길 끝 20 m 에서 0 으로. 물길 자료가 다리 곁 (12 m) 에 없으면 다리와 직각으로 앞뒤 40 m 만 (완만히 0 으로).
    dzs = [(m, float(((edits or {}).get(m['id']) or {}).get('bed_dz') or 0.0)) for m in meta0]
    dzs = [(np.array(m['path'], float)[len(m['path']) // 2], np.array(m['path'], float), float(m['len']), v, float(m['w'])) for m, v in dzs if abs(v) > 0.01]
    foot = list(dzs)
    if dzs:
        import cv2
        try:
            chs = json.load(open(_p(out, 'work', 'channels.json'), encoding='utf-8'))
        except Exception:                                # noqa: BLE001
            chs = []
        CHm = T['ch'].astype(bool) if 'ch' in T.files else None
        jobs = []                                         # (Q, W, hb, 자리마다 Δ, 새긴 칸만?)
        left = list(dzs)
        for c in chs:                                     # 그 다리가 걸린 물길 (만들 때 적어 둔 자리 · 8 m 안에서 가장 가까운 것) — 같은 물길의 다른 다리는 안 고쳤으면 0 → 다리 사이는 곧게 · 바깥은 가까운 다리 값 그대로
            Q = np.asarray(c['Q'], float); W = np.asarray(c['W'], float); Dd = np.asarray(c['D'], float)
            at = [(int(k_), np.asarray(m_, float)) for k_, m_ in (c.get('at') or [])]
            val = {k_: 0.0 for k_, _ in at}; hit = False
            for it in list(left):
                dd_ = [(float(np.hypot(*(m_ - it[0]))), k_) for k_, m_ in at]
                if dd_ and min(dd_)[0] < 8.0:
                    val[min(dd_)[1]] = it[3]; left = [x_ for x_ in left if x_ is not it]; hit = True      # (remove 는 배열을 == 로 견줘 오류)
            if not hit:
                continue
            ks = sorted(val); st = np.arange(len(Q), dtype=float)
            jobs.append((Q, W, np.maximum(1.0, W / 2 - Dd * 1.5), np.interp(st, ks, [val[k_] for k_ in ks]), True))
        for mid, P, Lb, v, _w in left:                        # 물길 자료 없음 = 다리와 직각으로 앞뒤 40 m
            d_ = (P[-1] - P[0]) / max(float(np.hypot(*(P[-1] - P[0]))), 1e-9); n_ = np.array([-d_[1], d_[0]])
            Q = RF._resample(np.array([mid - n_ * 40.0, mid + n_ * 40.0]), 1.0)[0]; st = np.arange(len(Q), dtype=float)
            u_ = np.clip(1.0 - np.abs(st - st[-1] / 2) / (st[-1] / 2), 0, 1); W = np.full(len(Q), float(np.clip(Lb - 3.0, 3.0, 30.0)))
            jobs.append((Q, W, np.maximum(1.0, W / 2 - 2.0), v * u_ * u_ * (3 - 2 * u_), False))
        SH = np.zeros(Z.shape)                            # 칸마다 내릴 양 (겹치면 큰 쪽 하나만 — 더하지 않음)
        for Q, W, hb, dl, only in jobs:
            ix = np.round((Q[:, 0] - gx0) / cell).astype(int); iy = np.round((Q[:, 1] - gy0) / cell).astype(int)
            ok = (ix >= 0) & (ix < nx) & (iy >= 0) & (iy < ny)
            if not ok.any():
                continue
            src = np.ones(Z.shape, np.uint8); src[iy[ok], ix[ok]] = 0
            dist, lab = cv2.distanceTransformWithLabels(src, cv2.DIST_L2, 5, labelType=cv2.DIST_LABEL_PIXEL)
            lut = np.zeros(int(lab.max()) + 1, np.int32); lut[lab[iy[ok], ix[ok]]] = np.nonzero(ok)[0]
            k = lut[lab]; dm = dist * cell
            wg = np.clip((W[k] / 2 - dm) / np.maximum(W[k] / 2 - hb[k], 0.5), 0, 1)      # 바닥 = 1 · 둑 가장자리 = 0 (둑 높이는 그대로)
            msk = dm <= W[k] / 2 + 0.5
            if only and CHm is not None and CHm.any():
                msk &= cv2.dilate(CHm.astype(np.uint8), np.ones((3, 3), np.uint8)) > 0      # 처음에 새긴 칸만 (다리 없는 도로 밑은 그대로)
            sh_ = np.where(msk, dl[k] * wg, 0.0)
            SH = np.where(np.abs(sh_) > np.abs(SH), sh_, SH)
        GE_, GN_ = np.meshgrid(gx0 + np.arange(nx) * cell, gy0 + np.arange(ny) * cell)
        for mid, P, Lb, v, w_ in foot:                    # 다리 밑 전체 (물길 옆 낮은 땅까지) 도 같은 양 — 재 본 것 1222: 물길만 올리면 다리 밑 옆자리가 그대로라 형하고가 안 줄어듦
            a_, b_ = P[0], P[-1]; L_ = float(np.hypot(*(b_ - a_)))
            if L_ < 4.0:
                continue
            d_ = (b_ - a_) / L_; n_ = np.array([-d_[1], d_[0]])
            al_ = (GE_ - a_[0]) * d_[0] + (GN_ - a_[1]) * d_[1]; lt_ = np.abs((GE_ - a_[0]) * n_[0] + (GN_ - a_[1]) * n_[1])
            wf_ = np.clip((np.minimum(al_, L_ - al_) - 0.5) / 2.0, 0, 1) * np.clip((w_ / 2 + 4.0 - lt_) / 2.5, 0, 1)      # 양 끝 2.5 m · 옆 2.5 m 는 서서히
            sh_ = v * wf_
            SH = np.where(np.abs(sh_) > np.abs(SH), sh_, SH)
        Z -= SH
    fc = _p(out, 'work', 'terrain_cur.npz')
    cur = np.load(fc)['Z'].astype(np.float64) if os.path.exists(fc) else Z0
    D = Z - Z0; Dc = cur - Z0
    fz = _p(out, 'work', 'tiles_z0.npz')
    z0s = dict(np.load(fz)) if os.path.exists(fz) else {}
    if float(np.abs(Z - cur).max()) < 1e-4 and z0s:
        return []
    mp = json.loads(open(_p(out, 'data', 'mapping.js'), encoding='utf-8').read().split('=', 1)[1].strip().rstrip(';'))
    E0, N0 = float(mp['origin'][0]), float(mp['origin'][1])
    mesh = json.load(open(_p(out, 'data', 'mesh.json'), encoding='utf-8'))
    changed = []; new_z0 = False
    for t in mesh.get('tiles', []):
        key = str(t.get('bin', '')).replace('/', '_').replace('.', '_'); nv = int(t.get('verts') or 0)
        if t.get('kind') or (key in z0s and len(z0s[key]) == nv):
            continue
        pos = np.fromfile(_p(out, 'data', t['bin']), np.float32)[:nv * 3].reshape(-1, 3)
        fx, fy = (pos[:, 0] + E0 - gx0) / cell, (pos[:, 1] + N0 - gy0) / cell
        ix = np.clip(np.floor(fx).astype(int), 0, nx - 2); iy = np.clip(np.floor(fy).astype(int), 0, ny - 2)
        tx, ty = np.clip(fx - ix, 0, 1), np.clip(fy - iy, 0, 1)
        z0s[key] = (pos[:, 2] - ((Dc[iy, ix] * (1 - tx) + Dc[iy, ix + 1] * tx) * (1 - ty) + (Dc[iy + 1, ix] * (1 - tx) + Dc[iy + 1, ix + 1] * tx) * ty)).astype(np.float32); new_z0 = True
    if new_z0:
        np.savez_compressed(fz, **z0s); new_z0 = False
    for t in mesh.get('tiles', []):                       # 땅 조각 = 꼭짓점 높이만 고침 (자리 · 세모 · 겉 그림 그대로)
        if t.get('kind'):
            continue
        bn = _p(out, 'data', t['bin']); nv = int(t['verts'])
        raw = np.fromfile(bn, np.float32)
        pos = raw[:nv * 3].reshape(-1, 3).copy()
        fx, fy = (pos[:, 0] + E0 - gx0) / cell, (pos[:, 1] + N0 - gy0) / cell
        ix = np.clip(np.floor(fx).astype(int), 0, nx - 2); iy = np.clip(np.floor(fy).astype(int), 0, ny - 2)
        tx, ty = np.clip(fx - ix, 0, 1), np.clip(fy - iy, 0, 1)
        bil = lambda G_: (G_[iy, ix] * (1 - tx) + G_[iy, ix + 1] * tx) * (1 - ty) + (G_[iy + 1, ix] * (1 - tx) + G_[iy + 1, ix + 1] * tx) * ty      # noqa: E731
        key = t['bin'].replace('/', '_').replace('.', '_')
        if key not in z0s or len(z0s[key]) != nv:            # 이 조각의 처음 높이 (한 번만 뜸 · 옛 프로젝트 = 지금 높이 − 지금까지 고친 양)
            z0s[key] = (pos[:, 2] - bil(Dc)).astype(np.float32); new_z0 = True
        zn = (z0s[key] + bil(D)).astype(np.float32)
        if float(np.abs(zn - pos[:, 2]).max()) < 1e-4:
            continue
        pos[:, 2] = zn
        with open(bn + '.tmp', 'wb') as fp:
            fp.write(pos.tobytes()); fp.write(raw[nv * 3:].tobytes())
        os.replace(bn + '.tmp', bn); changed.append(t['bin'])
    if new_z0:
        np.savez_compressed(fz, **z0s)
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
    with _LOCK:
        return _set_ends(out, bid, a, b)


def _set_ends(out, bid, a=None, b=None):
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
        I = load_inputs(out)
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
            if e[2] is None and v.get('z') is None:
                e[2] = round(float(z_now), 2)                # 평평하게 할 높이 = 지금 그 끝의 상판 높이 (높이 조정 · 늘림을 한 뒤여도 턱이 안 생기게)
        if v.get('z') is not None:
            z = _num(v.get('z'))
            if z is None or abs(z - float(z_now)) > 15:
                return {'ok': False, 'msg': 'z 는 상판 윗면 EL (지금 높이에서 ±15 m 안)'}
            e[2] = round(z, 2); n += 1
        en[key] = e
    if not n:
        return {'ok': False, 'msg': 'a (시점) · b (종점) 의 E,N 또는 z'}
    for key, q0 in (('a', m.get('a') or m['path'][0]), ('b', m.get('b') or m['path'][-1])):      # 절점 자리 = 그 끝에서 평평하게 할 데까지 (다리는 안 움직임) · 다리 끝에서 300 m 안
        e = en.get(key)
        if e and e[0] is not None:
            dd = float(np.hypot(e[0] - q0[0], e[1] - q0[1]))
            if dd > 300.0:
                return {'ok': False, 'msg': '다리 끝에서 300 m 안'}
            if dd < 0.5:
                e[0], e[1] = None, None                       # 다리 끝 그 자리 = 평평하게 할 구간 없음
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
    _hist_push(out, old)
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
    with _LOCK:
        return _command(out, req)


def _command(out, req):
    """req = {'cmd', …} → {'ok': True, 'data'} | {'ok': False, 'msg'} · 고친 뒤 화면이 조각을 다시 읽어야 하면 data['reload'] = True"""
    cmd = str(req.get('cmd') or '')
    meta = read_list(out)
    if meta is None:
        return {'ok': False, 'msg': '다리 목록 없음 (3D 설계로 다시 만든 프로젝트에서만 · 다리가 없는 현장일 수도)'}
    ed = read_edits(out)
    show = lambda m: dict(m, edited=m['id'] in ed)       # noqa: E731
    if cmd == 'bridges.list':
        return {'ok': True, 'data': {'bridges': [show(m) for m in meta], 'n': len(meta),
                                     'note': 's = 다리 시작점에서 다리를 따라 잰 거리 (m) · 교각 자리 piers[i].s (자동 = 5 m 단위로 섬 · 손으로 놓은 자리는 그대로) · piers[i].on_road = 아랫길 위에 섬 (옮겨야 함 → bridge.pier.move 로 ds 를 ±5 ~ 15 m 씩 주어 on_road 가 false 가 될 때까지) · lanes: one 한 방향 2차로 · two 왕복 2차로 · four 왕복 4차로 · plain 줄 없는 아스팔트 · none 콘크리트'}}
    def apply(new, note):                                 # 고친 값 전체를 바꿔 쓰고 다시 구움 (실패 = 앞 값으로) → 응답
        old = json.loads(json.dumps(ed))
        geo = lambda E_: any(isinstance(v_, dict) and (v_.get('ends') or v_.get('ext') or v_.get('bed_dz')) for v_ in E_.values()) or bool(E_.get(ADDED))      # noqa: E731
        tiles = []
        try:
            write_edits(out, new)
            if geo(old) or geo(new):
                tiles = regrade(out, new)
            meta2 = refurn(out, new)
        except Exception as ex:                          # noqa: BLE001
            write_edits(out, old)
            try:
                regrade(out, old); refurn(out, old)
            except Exception:                            # noqa: BLE001
                pass
            return {'ok': False, 'msg': '다리를 다시 못 만듦 (%s)' % (str(ex)[:80] or type(ex).__name__)}
        if note != 'undo':
            _hist_push(out, old)
        return {'ok': True, 'data': {'bridges': [dict(q, edited=q['id'] in new) for q in meta2], 'n': len(meta2), 'reload': True, 'tiles': tiles, 'ground': bool(tiles), 'undo_left': len(_hist(out))}}
    if cmd == 'bridge.undo':                              # 다리 고친 것 한 단계 되돌리기 (관 · 도로의 Ctrl+Z 와는 따로)
        h = _hist(out)
        if not h:
            return {'ok': False, 'msg': '되돌릴 것 없음'}
        prev = h.pop()
        r = apply(prev if isinstance(prev, dict) else {}, 'undo')
        if r.get('ok'):
            with open(_p(out, 'work', 'bridges_hist.json'), 'w', encoding='utf-8') as fp:
                json.dump(h, fp, ensure_ascii=False)
            r['data']['undo_left'] = len(h)
        return r
    if cmd == 'bridge.add':                               # 자료에 없는 다리를 새로 넣음: pts [[E, N] 둘 이상] · w (폭 m) · name?
        import numpy as np
        pts = req.get('pts')
        if not isinstance(pts, list) or not 2 <= len(pts) <= 50:
            return {'ok': False, 'msg': 'pts 는 [[E, N] …] (시점 → 종점 · 2 ~ 50점 · 도면 좌표)'}
        P = []
        for q in pts:
            e_, n_ = (_num(q[0]), _num(q[1])) if isinstance(q, (list, tuple)) and len(q) >= 2 else (None, None)
            if e_ is None or n_ is None:
                return {'ok': False, 'msg': 'pts 의 점 = [E, N]'}
            P.append([round(e_, 2), round(n_, 2)])
        Ln = float(sum(np.hypot(P[i + 1][0] - P[i][0], P[i + 1][1] - P[i][1]) for i in range(len(P) - 1)))
        w = _num(req.get('w')) if req.get('w') is not None else 6.0
        if not 6.0 <= Ln <= 2000.0:
            return {'ok': False, 'msg': '다리 길이는 6 ~ 2000 m (준 점 사이 %.1f m)' % Ln}
        if w is None or not 2.5 <= w <= 60:
            return {'ok': False, 'msg': 'w 는 폭 2.5 ~ 60 (m)'}
        new = json.loads(json.dumps(ed)); lst = list(new.get(ADDED) or [])
        if len(lst) >= 50:
            return {'ok': False, 'msg': '새 다리는 50개까지'}
        k = 1
        while any(q.get('id') == 'n%d' % k for q in lst):
            k += 1
        lst.append({'id': 'n%d' % k, 'path': P, 'w': round(w, 2), 'name': str(req.get('name') or '')[:40]})
        new[ADDED] = lst
        r = apply(new, 'add')
        if r.get('ok'):
            r['data']['id'] = 'n%d' % k
        return r
    if cmd == 'bridge.copy':                              # 한 다리의 단면 (형식 · 치수 · 재질 · 간격) 을 다른 다리들에 그대로: from · to [번호…] | "all"
        src = next((q for q in meta if q['id'] == str(req.get('from'))), None)
        if src is None:
            return {'ok': False, 'msg': 'from 은 다리 번호'}
        to = req.get('to')
        ids = [q['id'] for q in meta if q['id'] != src['id']] if to == 'all' else [str(v) for v in to] if isinstance(to, list) else []
        if not ids or any(not any(q['id'] == i_ for q in meta) for i_ in ids):
            return {'ok': False, 'msg': 'to 는 다리 번호 목록 또는 "all"'}
        full = src.get('sec') or {}; mine = (ed.get(src['id']) or {}).get('sec') or {}
        sec = {k_: v_ for k_, v_ in full.items() if k_ in SEC_COPY}      # 거더 수 · 폭 · 기둥 수는 받는 다리 폭에 따라 다시
        if req.get('span') is True and mine.get('span'):
            sec['span'] = mine['span']                        # 기둥 간격은 따로 달라고 할 때만 (간격을 정하면 아랫길 피하기가 꺼짐)
        if mine.get('wing') is not None:
            sec['wing'] = mine['wing']                        # 날개벽 길이 = 사람이 정했을 때만 (기본은 받는 다리 길이에 따라 min(6, 0.2 L))
        new = json.loads(json.dumps(ed))
        for i_ in ids:
            c_ = dict(new.get(i_) or {}); c_['sec'] = json.loads(json.dumps(sec)); c_.pop('piers', None); new[i_] = c_
        return apply(new, 'copy')
    if cmd == 'bridge.delete':                            # 새로 넣은 다리 = 없앰 · 자료의 다리 = 숨김 (번호는 그대로)
        bid0 = str(req.get('id') if req.get('id') is not None else '')
        if not any(q['id'] == bid0 for q in meta):
            return {'ok': False, 'msg': 'id 는 다리 번호 (bridges.list 의 id)'}
        new = json.loads(json.dumps(ed))
        if any(q.get('id') == bid0 for q in (new.get(ADDED) or [])):
            new[ADDED] = [q for q in new[ADDED] if q.get('id') != bid0]; new.pop(bid0, None)
            if not new[ADDED]:
                new.pop(ADDED)
        else:
            c_ = dict(new.get(bid0) or {}); c_['hidden'] = True; new[bid0] = c_
        return apply(new, 'delete')
    if cmd == 'bridge.reset' and req.get('id') in (None, ''):
        if not ed:
            return {'ok': True, 'data': {'changed': 0}}
        old = dict(ed)
        tiles = []
        try:
            write_edits(out, {})
            if any(isinstance(v_, dict) and (v_.get('ends') or v_.get('ext') or v_.get('bed_dz')) for v_ in old.values()) or bool(old.get(ADDED)):
                tiles = regrade(out, {})
            meta = refurn(out, {})
        except Exception as ex:                          # noqa: BLE001
            write_edits(out, old)
            try:
                regrade(out, old); refurn(out, old)
            except Exception:                            # noqa: BLE001
                pass
            return {'ok': False, 'msg': '다리를 다시 못 만듦 (%s)' % (str(ex)[:80] or type(ex).__name__)}
        if old:
            _hist_push(out, old)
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
                return {'ok': False, 'msg': 'lanes = one (한 방향 2차로) · two (왕복 2차로) · four (왕복 4차로) · plain (줄 없는 아스팔트) · none (콘크리트)'}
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
        if req.get('name') is not None:
            cur['name'] = str(req['name']).strip()[:40]; n += 1
        if req.get('clear') is not None:                # 형하고 (상판 밑 → 물길 바닥 m) = 그 물길을 따라 바닥을 올리고 내림 (다리는 그대로)
            c_ = _num(req['clear'])
            if c_ is None or not 0.3 <= c_ <= 12.0:
                return {'ok': False, 'msg': 'clear 는 형하고 0.3 ~ 12 (m · 상판 밑에서 바닥까지)'}
            if m.get('clear') is None:
                return {'ok': False, 'msg': '이 다리는 지금 형하고를 못 잼'}
            v_ = round(float(cur.get('bed_dz') or 0.0) + (c_ - float(m['clear'])), 2)
            if not -6.0 <= v_ <= 10.0:
                return {'ok': False, 'msg': '처음 바닥에서 −6 ~ +10 m 안으로 (지금 요청 = %+.1f m)' % v_}
            cur['bed_dz'] = v_; n += 1
        if req.get('sec') is not None:                  # 단면 · 재질 · 기둥 간격 (JACK 1222 «대표 단면 · 부위별 재질과 치수 · 모양») — 준 칸만 바꿈
            sv = req['sec']
            if not isinstance(sv, dict):
                return {'ok': False, 'msg': 'sec 는 {type · deck_t · girder_h · girder_n · girder_w · pave_t · curb_w · rail · rail_h · pier · pier_shape · pier_w · pier_t · pier_n · cap_h · cap_t · foot_h · span · wing · abut_t · mat {pave · side · body · pier · abut}}'}
            sec = dict(cur.get('sec') or {})
            if sv.get('type') in SEC_TYPES and sv['type'] != (sec.get('type') or m.get('sec', {}).get('type')):
                for kk in SEC_BYTYPE:                         # 형식을 바꿈 = 그 형식의 기본 치수 · 재질부터 (JACK 1222 «다리 종류에 따라 재질은 알맞은 것으로 미리») — 준 칸은 아래에서 다시 들어감
                    if kk not in sv:
                        sec.pop(kk, None)
                sec.pop('mat', None)
            for k_, v_ in sv.items():
                if k_ in SEC_PICK:
                    if v_ not in SEC_PICK[k_]:
                        return {'ok': False, 'msg': '%s = %s' % (k_, ' · '.join(SEC_PICK[k_]))}
                    sec[k_] = v_
                elif k_ in SEC_NUM:
                    x_ = _num(v_); lo_, hi_ = SEC_NUM[k_]
                    if x_ is None or not lo_ <= x_ <= hi_:
                        return {'ok': False, 'msg': '%s 는 %s ~ %s' % (k_, lo_, hi_)}
                    sec[k_] = int(round(x_)) if k_ in ('girder_n', 'pier_n') else round(x_, 2)
                elif k_ == 'mat':
                    if not isinstance(v_, dict):
                        return {'ok': False, 'msg': 'mat 는 {pave · side · body · pier · abut}'}
                    mm = dict(sec.get('mat') or {})
                    for pk, pv in v_.items():
                        if pk not in SEC_MAT or pv not in SEC_MAT[pk]:
                            return {'ok': False, 'msg': 'mat.%s = %s' % (pk, ' · '.join(SEC_MAT.get(pk, ('pave', 'side', 'body', 'pier', 'abut'))))}
                        mm[pk] = pv
                        if pk in ('pave', 'deck'):            # 교면 = pave (옛 이름 deck 도 받음 · 둘을 늘 같게)
                            mm['pave'] = mm['deck'] = pv
                    sec['mat'] = mm
                else:
                    return {'ok': False, 'msg': 'sec 에 없는 칸 — ' + str(k_)[:20]}
            cur['sec'] = sec; n += 1
            if 'span' in sv and isinstance(cur.get('piers'), list):
                cur.pop('piers')                          # 간격을 바꿈 = 손으로 놓은 교각은 버리고 그 간격으로 다시
        if not n:
            return {'ok': False, 'msg': 'lanes · w · dz · hidden · name · clear · sec 중 하나'}
    elif cmd == 'bridge.ext':
        L00 = L
        try:
            m0_ = next(q for q in json.load(open(_p(out, 'work', 'bridges0.json'), encoding='utf-8')) if q['id'] == bid); L00 = float(m0_['len'])
        except Exception:                                # noqa: BLE001
            pass
        ex = dict(cur.get('ext') or {}); n = 0; xa0 = float(ex.get('a') or 0.0)
        for k_ in ('a', 'b'):
            if req.get(k_) is None:
                continue
            x_ = _num(req[k_])
            if x_ is None or not -L00 / 3.0 <= x_ <= 100.0:
                return {'ok': False, 'msg': '%s 는 −%.1f ~ 100 (m · + 늘림 · − 줄임 · 처음 길이 %.1f m 기준)' % (k_, L00 / 3.0, L00)}
            ex[k_] = round(x_, 2); n += 1
        if not n:
            return {'ok': False, 'msg': 'a (시점) · b (종점) 를 늘릴 · 줄일 길이 (m)'}
        cur['ext'] = ex
        sh = float(ex.get('a') or 0.0) - xa0              # 시점이 움직인 만큼 시점 기준 거리 (교각 · 종단 절점) 를 옮겨 제자리에
        if abs(sh) > 1e-6:
            if isinstance(cur.get('piers'), list):
                cur['piers'] = sorted(round(v + sh, 2) for v in cur['piers'])
            if cur.get('prof'):
                cur['prof'] = [[round(q[0] + sh, 2), q[1]] for q in cur['prof']]
        Ln = L00 + float(ex.get('a') or 0.0) + float(ex.get('b') or 0.0)      # 새 길이 = 그 밖에 남은 교각 · 종단 절점은 지움
        if isinstance(cur.get('piers'), list):
            cur['piers'] = [v for v in cur['piers'] if 1.0 <= v <= Ln - 1.0]
        if cur.get('prof'):
            cur['prof'] = [q for q in cur['prof'] if 0.5 < q[0] < Ln - 0.5]
            if not cur['prof']:
                cur.pop('prof')
    elif cmd == 'bridge.prof':
        nodes = req.get('nodes')
        if not isinstance(nodes, list) or len(nodes) > 50:
            return {'ok': False, 'msg': 'nodes 는 [[s, z] …] (50개까지 · 빈 목록 = 없앰)'}
        pn = []
        for q in nodes:
            s_ = _num(q[0]) if isinstance(q, (list, tuple)) and len(q) >= 2 else None; z_ = _num(q[1]) if s_ is not None else None
            if s_ is None or z_ is None or not 0.5 < s_ < L - 0.5 or abs(z_ - float(m['z0'])) > 40:
                return {'ok': False, 'msg': '절점 = [s (0.5 ~ %.1f m), z (상판 윗면 EL)]' % (L - 0.5)}
            pn.append([round(s_, 2), round(z_, 2)])
        pn.sort()
        if any(pn[i + 1][0] - pn[i][0] < 1.0 for i in range(len(pn) - 1)):
            return {'ok': False, 'msg': '절점 사이는 1 m 넘게'}
        if pn:
            cur['prof'] = pn
        else:
            cur.pop('prof', None)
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
        if any(isinstance(v_, dict) and (v_.get('ends') or v_.get('ext') or v_.get('bed_dz')) for v_ in old.values()) or bool(old.get(ADDED)) or any(isinstance(v_, dict) and (v_.get('ends') or v_.get('ext') or v_.get('bed_dz')) for v_ in ed.values()) or bool(ed.get(ADDED)):
            tiles = regrade(out, ed)                     # 끝점 · 길이를 고쳤던 다리를 처음대로 = 땅도 처음대로
        meta = refurn(out, ed)
        if cmd == 'bridge.set' and req.get('clear') is not None and cur is not None:      # 넣은 형하고와 나온 값이 어긋나면 (둑 쪽은 덜 내려감) 두 번까지 맞춤
            want = float(req['clear']); tl = set(tiles)
            for _ in range(2):
                got = next((q.get('clear') for q in meta if q['id'] == bid), None)
                if got is None or abs(got - want) < 0.08:
                    break
                v2 = round(float(cur.get('bed_dz') or 0.0) + (want - got), 2)
                if not -6.0 <= v2 <= 10.0:
                    break
                cur['bed_dz'] = v2; ed[bid] = cur
                write_edits(out, ed); tl |= set(regrade(out, ed)); meta = refurn(out, ed)
            tiles = sorted(tl)
    except Exception as ex:                              # noqa: BLE001
        write_edits(out, old)
        try:
            regrade(out, old); refurn(out, old)
        except Exception:                                # noqa: BLE001
            pass
        return {'ok': False, 'msg': '다리를 다시 못 만듦 (%s)' % (str(ex)[:80] or type(ex).__name__)}
    _hist_push(out, old)
    m2 = next((q for q in meta if q['id'] == bid), None)
    return {'ok': True, 'data': {'bridge': dict(m2, edited=bid in ed) if m2 else None, 'reload': True, 'tiles': tiles, 'ground': bool(tiles)}}
