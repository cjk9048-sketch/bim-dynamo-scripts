# -*- coding: utf-8 -*-
"""도로 다듬기 (JACK 1221 «DH 관로 · 부지정지의 브이월드 도로 다듬기 기능도 넣어줘») — 격자 지형판.

원본 = civil3d-grading `DH.Grading.Core/RoadSmooth.cs` · `VWorldRoads.cs` (JACK 1122 «수치지도 지표면에서 도로가 울퉁불퉁 — 관은 도로에 묻으니 도로가 깔끔해야 종단이 말이 됨»).
같은 규칙을 격자 (DEM) 위에서:
  ① VWorld 도로중심선 (LT_L_N3A0020000 · 도로폭 rvwd · 차로 rdln) + 표준노드링크 (LT_L_MOCTLINK · 교량 · 터널 · 고가 · 지하)
  ② 도로폭 = rvwd · 없으면 차로 × 3.25 + 1 · 그것도 없으면 6 m (1.5 ~ 60 m) → 중심선 ± 폭/2 = 도로 면
  ③ 중심선을 1 m 마다 읽어 (가운데 · 좌 · 우 평균) 길이 방향 이동평균 (20 m) — 울퉁불퉁만 펴고 경사는 그대로
  ④ 읽은 높이가 다듬은 선에서 2 m 넘게 튀는 곳 = 둑 · 입체 → 둘레 25 m 는 안 다듬음 · 교량 · 터널 링크 둘레도
  ⑤ 도로 면 안 = 다듬은 중심 높이 − 횡단 기울기 2 % × 거리 (가로로 판판) · 바깥 6 m 띠 = 원래 땅과 비탈로 이음
"""
from __future__ import annotations

import json
import math
import urllib.parse
from concurrent.futures import ThreadPoolExecutor

import numpy as np

from .cadastral import CadError, _btxt, _get, split_box

CENTER, LINK = 'LT_L_N3A0020000', 'LT_L_MOCTLINK'
STEP, SMOOTH_LEN, JUMP_MAX, EXCLUDE_R, MARGIN, CROSSFALL = 1.0, 20.0, 2.0, 25.0, 6.0, 0.02
MAX_LINES = 60000


def width_of(w, lanes):
    """도로폭 (m) — 자료 폭과 차로 수로 셈한 폭 가운데 큰 쪽 + 길어깨 3 m (자료 폭이 차도만이거나 모자란 길이 많음 · 1221 스샷: 가장자리 차로가 안 펴짐)"""
    v = max(w if w > 0.5 else 0.0, lanes * 3.5 + 1.0 if lanes > 0 else 0.0) or 6.0
    return min(60.0, max(1.5, v + 3.0))


def _num(v):
    try:
        f = float(v)
        return f if math.isfinite(f) else 0.0
    except (TypeError, ValueError):
        return 0.0


def fetch(key, crs, box, log=lambda s: None):
    """box (E0, N0, E1, N1 · crs) → (중심선 [{pts (n,2), w}], 입체 링크 선 [(n,2)], 그 종류 [교량 · 고가도로 · 터널 · 지하도로 …]). 실패 = CadError."""
    if not key:
        raise CadError('지도 키 없음')
    k = urllib.parse.quote(key, safe='')

    def one(arg):
        b, layer, what = arg
        out = []
        pg = 1
        while True:
            url = ('https://api.vworld.kr/req/data?service=data&version=2.0&request=GetFeature&format=json'
                   '&size=1000&page=%d&data=%s&crs=%s&geomFilter=BOX(%s)&geometry=true&attribute=true&key=%s&domain=https://dh.map' % (pg, layer, crs, _btxt(b), k))
            try:
                r = (json.loads(_get(url, what, 20)).get('response') or {})
            except ValueError:
                raise CadError(what + ' — 알 수 없는 답')
            st = r.get('status')
            if st == 'NOT_FOUND':
                break
            if st != 'OK':
                e = r.get('error') or {}
                raise CadError('%s 오류 — %s' % (what, (str(e.get('code') or '') + ' ' + str(e.get('text') or st or '')).strip()[:80]))
            for f in ((r.get('result') or {}).get('featureCollection') or {}).get('features') or []:
                g, p = f.get('geometry') or {}, f.get('properties') or {}
                c = g.get('coordinates') or []
                for part in (c if g.get('type') == 'MultiLineString' else [c] if g.get('type') == 'LineString' else []):
                    q = [(float(v[0]), float(v[1])) for v in part if isinstance(v, (list, tuple)) and len(v) >= 2]
                    if len(q) >= 2:
                        out.append((str(p.get('scls') or '').strip(), str(p.get('rd_type_h') or '').strip(), _num(p.get('rvwd')), int(_num(p.get('rdln'))), q))
            if pg >= int((r.get('page') or {}).get('total') or 1) or len(out) > MAX_LINES:
                break
            pg += 1
        return layer, out
    boxes = split_box(tuple(float(v) for v in box))
    jobs = [(b, CENTER, '도로중심선') for b in boxes] + [(b, LINK, '교통링크') for b in boxes]
    log('도로 받는 중')
    with ThreadPoolExecutor(4) as ex:
        got = list(ex.map(one, jobs))
    seen, centers, links, ltypes = set(), [], [], []
    for layer, L in got:
        for code, typ, w, lanes, q in L:
            sig = (layer, code, typ, w, lanes, tuple((round(x, 2), round(y, 2)) for x, y in q))    # 두 칸에 걸친 선 = 두 번 옴
            if sig in seen:
                continue
            seen.add(sig)
            if layer == CENTER:
                if not code or (code.startswith('A0023') and code != 'A0023119'):               # A0023119 = 도로 아닌 선
                    centers.append({'pts': np.array(q, float), 'w': width_of(w, lanes)})
            elif typ and typ != '일반도로':                                                       # 교량 · 터널 · 고가 · 지하
                links.append(np.array(q, float)); ltypes.append(typ)
    return centers, links, ltypes


def _resample(P, step):
    d = np.hypot(*np.diff(P, axis=0).T)
    L = float(d.sum())
    if L < step:
        return None
    s = np.concatenate([[0.0], np.cumsum(d)])
    t = np.linspace(0.0, L, int(math.ceil(L / step)) + 1)
    return np.stack([np.interp(t, s, P[:, 0]), np.interp(t, s, P[:, 1])], 1)


def _movavg(z, half):
    """이동평균 (NaN 은 빼고 · 끝은 있는 만큼)"""
    ok = np.isfinite(z)
    k = np.ones(2 * half + 1)
    n = len(z)                                           # 'same' 은 긴 쪽 길이로 돌려줌 → 짧은 선은 가운데만
    def cv(a):
        r = np.convolve(a, k, 'full')
        return r[half:half + n]
    num = cv(np.where(ok, z, 0.0)); den = cv(ok.astype(float))
    with np.errstate(invalid='ignore', divide='ignore'):
        return np.where(den > 0, num / np.maximum(den, 1e-9), np.nan)


def apply(Z, gx0, gy0, cell, centers, links, margin=MARGIN, smooth_len=SMOOTH_LEN, crossfall=CROSSFALL):
    """격자 Z (행 = 남 → 북 · [iy, ix] = (gx0 + ix·cell, gy0 + iy·cell)) 를 도로 따라 다듬음 → (새 Z, 정보).

    정보 = {roads 쓴 중심선 수, len 다듬은 길이 m, cells 바뀐 칸, max_shift 가장 크게 옮긴 높이 m, skipped 둑 · 입체로 뺀 길이 m, mask 도로 면 (bool)}"""
    ny, nx = Z.shape
    info = {'roads': 0, 'len': 0.0, 'cells': 0, 'max_shift': 0.0, 'skipped': 0.0, 'mask': np.zeros(Z.shape, bool)}

    def ground(x, y):                                     # 겹선형 · 밖 = NaN
        fx, fy = (x - gx0) / cell, (y - gy0) / cell
        okk = (fx >= 0) & (fx <= nx - 1) & (fy >= 0) & (fy <= ny - 1)
        ix = np.clip(np.floor(fx).astype(int), 0, nx - 2); iy = np.clip(np.floor(fy).astype(int), 0, ny - 2)
        tx, ty = fx - ix, fy - iy
        z = (Z[iy, ix] * (1 - tx) + Z[iy, ix + 1] * tx) * (1 - ty) + (Z[iy + 1, ix] * (1 - tx) + Z[iy + 1, ix + 1] * tx) * ty
        return np.where(okk, z, np.nan)
    # 입체 (교량 · 터널) 둘레 = 칸 표시
    excl = np.zeros(Z.shape, bool)

    def stamp(M, x, y, r):
        ix0, ix1 = int(math.floor((x - r - gx0) / cell)), int(math.ceil((x + r - gx0) / cell))
        iy0, iy1 = int(math.floor((y - r - gy0) / cell)), int(math.ceil((y + r - gy0) / cell))
        ix0, iy0, ix1, iy1 = max(ix0, 0), max(iy0, 0), min(ix1, nx - 1), min(iy1, ny - 1)
        if ix1 < ix0 or iy1 < iy0:
            return None
        X = gx0 + np.arange(ix0, ix1 + 1) * cell; Y = gy0 + np.arange(iy0, iy1 + 1) * cell
        d = np.hypot(X[None, :] - x, Y[:, None] - y)
        if M is not None:
            M[iy0:iy1 + 1, ix0:ix1 + 1] |= d <= r
        return slice(iy0, iy1 + 1), slice(ix0, ix1 + 1), d
    for L in links:
        P = _resample(L, 5.0)
        for x, y in (P if P is not None else L):
            stamp(excl, x, y, EXCLUDE_R)
    half = max(1, int(round(smooth_len / STEP / 2)))
    pts = []                                              # (x, y, 다듬은 z, 반폭)
    for c in centers:
        P = _resample(c['pts'], STEP)
        if P is None:
            continue
        hw = c['w'] / 2.0
        t = np.gradient(P, axis=0); tl = np.hypot(t[:, 0], t[:, 1]); tl[tl < 1e-9] = 1.0
        nxv, nyv = -t[:, 1] / tl, t[:, 0] / tl
        o = min(15.0, max(0.5, hw)) * 0.85
        S = np.stack([ground(P[:, 0], P[:, 1]), ground(P[:, 0] + nxv * o, P[:, 1] + nyv * o), ground(P[:, 0] - nxv * o, P[:, 1] - nyv * o)])
        with np.errstate(invalid='ignore'):
            cnt = np.isfinite(S).sum(0)
            raw = np.where(cnt > 0, np.nansum(S, 0) / np.maximum(cnt, 1), np.nan)
        if not np.isfinite(raw).any():
            continue
        sm = _movavg(raw, half)
        jump = np.isfinite(raw) & np.isfinite(sm) & (np.abs(raw - sm) > JUMP_MAX)             # 둑 · 입체
        if jump.any():
            hr = int(EXCLUDE_R / STEP)
            near = np.convolve(jump.astype(float), np.ones(2 * hr + 1), 'full')[hr:hr + len(jump)] > 0
        else:
            near = jump
        ix = np.clip(np.round((P[:, 0] - gx0) / cell).astype(int), 0, nx - 1); iy = np.clip(np.round((P[:, 1] - gy0) / cell).astype(int), 0, ny - 1)
        good = np.isfinite(sm) & ~near & ~excl[iy, ix]
        info['skipped'] += float((np.isfinite(raw) & ~good).sum() * STEP)
        if good.sum() < 2:
            continue
        info['roads'] += 1; info['len'] += float(good.sum() * STEP)
        for x, y, z in zip(P[good, 0], P[good, 1], sm[good]):
            pts.append((x, y, z, hw))
    if not pts:
        return Z, info
    D = np.full(Z.shape, np.inf); ZC = np.zeros(Z.shape); HW = np.zeros(Z.shape)
    for x, y, z, hw in pts:
        w = stamp(None, x, y, hw + margin)
        if w is None:
            continue
        sy, sx, d = w
        # 가까운 중심점이 이김 · 다만 도로 면 안 (d ≤ 반폭) 이 띠 (여유) 보다 먼저
        score = np.where(d <= hw, d, d + 1000.0)
        cur = np.where(D[sy, sx] <= HW[sy, sx], D[sy, sx], D[sy, sx] + 1000.0)
        m = (d <= hw + margin) & (score < cur)
        if m.any():
            D[sy, sx][m] = d[m]; ZC[sy, sx][m] = z; HW[sy, sx][m] = hw
    hit = np.isfinite(D)
    inside = hit & (D <= HW)
    # ★[JACK 1221 스샷 «아직도 도로가 울퉁불퉁»] 넓은 도로 = 상 · 하행 중심선이 따로 → 그 사이 (중앙분리대) 와 차로 사이에 턱 · 줄무늬.
    #   ① 도로 면의 좁은 틈 (8 m 안) 을 메워 한 면으로 ② 면 전체를 가로 · 세로로 고르게 (면 안에서만 평균 — 바깥 땅은 안 섞임) ③ 바깥 띠는 그 면에서 비탈로 이음

    def nb(A, fill):                                      # 여덟 이웃 + 자기 (9장) 쌓기
        P = np.pad(A, 1, constant_values=fill)
        return [P[1 + dy:1 + dy + ny, 1 + dx:1 + dx + nx] for dy in (-1, 0, 1) for dx in (-1, 0, 1)]

    def dilate(M):
        return np.any(nb(M, False), 0)

    def erode(M):
        return np.all(nb(M, True), 0)
    gap = max(1, int(round(4.0 / cell)))
    road = inside.copy()
    for _ in range(gap):
        road = dilate(road)
    for _ in range(gap):
        road = erode(road)
    road |= inside
    road &= ~excl
    T = np.where(inside, ZC - crossfall * np.minimum(D, HW), 0.0)
    Wt = inside.astype(float)
    def box(A, r):                                        # 네모 평균의 합 (반경 r 칸 · 누적합으로 빠르게)
        C = np.cumsum(np.cumsum(np.pad(A, ((r + 1, r), (r + 1, r))), 0), 1)
        return C[2 * r + 1:, 2 * r + 1:] - C[:-2 * r - 1, 2 * r + 1:] - C[2 * r + 1:, :-2 * r - 1] + C[:-2 * r - 1, :-2 * r - 1]
    rb = max(1, int(round(8.0 / cell)))
    for _ in range(3):                                    # 면 안 평균 세 번 (약 ±9 m 퍼짐 — 넓은 도로도 가로로 한 높이) · 메운 틈도 여기서 채워짐
        num = box(T * Wt, rb); den = box(Wt, rb)
        T = np.where(road & (den > 0.5), num / np.maximum(den, 1e-9), T)
        Wt = (road & (den > 0.5)).astype(float)
    okr = road & (Wt > 0)
    out = Z.copy()
    out[okr] = T[okr]
    # 바깥 띠: 한 칸씩 넓히며 도로 면 높이를 밖으로 늘이고 원래 땅과 섞음
    nband = max(1, int(round(margin / cell))) if margin > 0 else 0
    cur, Tc = okr.copy(), np.where(okr, T, 0.0)
    for k in range(1, nband + 1):
        ring = dilate(cur) & ~cur & ~excl
        if not ring.any():
            break
        num = np.sum(nb(Tc * cur, 0.0), 0); den = np.sum(nb(cur.astype(float), 0.0), 0)
        ext = num / np.maximum(den, 1e-9)
        t = k / float(nband + 1); t = t * t * (3 - 2 * t)
        out[ring] = (1 - t) * ext[ring] + t * Z[ring]
        Tc = np.where(ring, ext, Tc); cur = cur | ring
    bad = ~np.isfinite(out) | excl
    out[bad] = Z[bad]
    ch = ~bad & (np.abs(out - Z) > 1e-3)
    info['cells'] = int(ch.sum())
    info['max_shift'] = float(np.abs(out - Z)[ch].max()) if ch.any() else 0.0
    info['mask'] = okr & ~bad
    return out, info
