# -*- coding: utf-8 -*-
"""3D 설계 = 지도 기반 3D 프로젝트 만들기 (JACK 1221 · 본선 발표 의견 «드론 3D 가 아니어도 설계 도구가 되게» · 계획_지도기반3D.md).

드론 사진 없이 지형 자료 + 위에서 본 그림으로 3D 매핑 프로젝트와 **같은 꼴**의 폴더를 만든다 → 3D 설계 화면 (viewer/map3d) 이 그대로 엶.
    data/mapping.js   원점 · 범위 · 좌표계 · source (지도 기반 표시)
    data/mesh.json + tiles/tNN.bin · tNN.jpg   지형 격자를 세모로 (위치 float32×3 · 질감 float32×2 · 세모마다 셋) · 겉 그림
    data/dem.js       땅 높이 격자 (관로 깊이 · 종단 · 부지정지 수량이 읽는 것)
1단계 (지금): 지형 = 사내 지형 DB 등고선 + 표고점 · 겉 그림 = 위성지도 (못 받으면 음영 지형).
높이 = 등고선 간격 수준 (1:5,000 = 5 m 간격) → 화면에 «지도 기반 지형 · 개략» 딱지.

    rv_cli design --out 결과폴더 --poly "위도,경도;위도,경도;…" --title 이름 [--crs EPSG:5186] [--tex sat|shade]
"""
from __future__ import annotations

import argparse
import base64
import io
import json
import math
import os
import sys
import time
from concurrent.futures import ThreadPoolExecutor

import numpy as np

TILE_M = 512.0          # 조각 한 변 (m)
TEX_PX = 2048           # 조각 겉 그림 한 변 (화소)
MAX_KM2 = 25.0          # 한 번에 만드는 넓이 한도
MIN_M = 60.0            # 가장 짧은 변
DEM_T = 128             # dem.js 타일 (칸)
UA = {'User-Agent': 'Mozilla/5.0', 'Referer': 'http://localhost'}


def _say(msg):
    print(time.strftime('%H:%M:%S ') + msg, flush=True)


def _step(pct, label):
    print('@진행 %.1f -1 %s' % (pct, label), flush=True)


# ---------------------------------------------------------------- 주소 · 지번 검색 (VWorld 검색 · 지금 지도 키)
def search(query, size=8):
    """주소 (도로명 · 지번) · 행정구역 · 장소 이름 → [{title, sub, lat, lon}] (가까운 뜻 순). 키 없음 · 연결 안 됨 = RuntimeError."""
    import urllib.parse
    import urllib.request
    from .keys import vworld_key
    q = str(query or '').strip()
    if len(q) < 2:
        return []
    key = vworld_key()[0]
    if not key:
        raise RuntimeError('지도 키 없음 → 설정에서 지도 키 넣기')
    m = _latlon(q)
    if m:
        return [{'title': '%.6f, %.6f' % m, 'sub': '좌표', 'lat': m[0], 'lon': m[1]}]
    out, seen, err = [], set(), None

    def one(typ, cat):
        p = dict(service='search', request='search', version='2.0', crs='EPSG:4326', size=size, page=1, query=q, type=typ,
                 format='json', errorformat='json', key=key)
        if cat:
            p['category'] = cat
        r = urllib.request.urlopen(urllib.request.Request('https://api.vworld.kr/req/search?' + urllib.parse.urlencode(p), headers=UA), timeout=8)
        d = json.loads(r.read().decode('utf-8')).get('response') or {}
        return ((d.get('result') or {}).get('items') or []) if d.get('status') == 'OK' else []
    for typ, cat, name in (('address', 'road', '도로명'), ('address', 'parcel', '지번'), ('district', 'L4', '행정구역'), ('place', '', '장소')):
        try:
            items = one(typ, cat)
        except Exception as ex:                          # noqa: BLE001 — 한 갈래가 안 돼도 나머지는 봄
            err = ex
            continue
        for it in items:
            try:
                lon, lat = float(it['point']['x']), float(it['point']['y'])
            except (KeyError, TypeError, ValueError):
                continue
            a = it.get('address') if isinstance(it.get('address'), dict) else {}
            title = str(it.get('title') or a.get('road') or a.get('parcel') or q).strip()
            sub = ' · '.join(v for v in (name, str(a.get('parcel') or '') if typ != 'district' and a.get('parcel') != title else '') if v)
            k = (round(lat, 5), round(lon, 5))
            if k in seen or not (32 < lat < 39.5 and 123 < lon < 132.5):
                continue
            seen.add(k)
            out.append({'title': title[:60], 'sub': sub[:60], 'lat': lat, 'lon': lon})
    if not out and err is not None:
        raise RuntimeError('검색 연결 안 됨 (%s)' % type(err).__name__)
    return out[:size * 2]


def _latlon(q):
    """«36.5, 127.26» 꼴 → (위도, 경도)"""
    import re
    m = re.fullmatch(r'\s*(-?\d{1,3}(?:\.\d+)?)\s*[, ]\s*(-?\d{1,3}(?:\.\d+)?)\s*', q)
    if not m:
        return None
    a, b = float(m.group(1)), float(m.group(2))
    if 32 < a < 39.5 and 123 < b < 132.5:
        return a, b
    if 32 < b < 39.5 and 123 < a < 132.5:
        return b, a
    return None


# ---------------------------------------------------------------- 범위
def poly_to_crs(poly_ll, crs):
    """[[위도, 경도], …] → (n,2) 도면 좌표 (E, N) · 반시계 · 닫는 점 뺌."""
    import pyproj
    P = np.array([[float(q[0]), float(q[1])] for q in poly_ll], float)
    if len(P) >= 2 and np.allclose(P[0], P[-1]):
        P = P[:-1]
    if len(P) < 3:
        raise ValueError('범위 = 점 3개 이상')
    E, N = pyproj.Transformer.from_crs('EPSG:4326', crs, always_xy=True).transform(P[:, 1], P[:, 0])
    X = np.stack([np.asarray(E, float), np.asarray(N, float)], 1)
    if not np.isfinite(X).all():
        raise ValueError('범위 좌표 변환 실패')
    a = 0.5 * float(np.sum(X[:, 0] * np.roll(X[:, 1], -1) - np.roll(X[:, 0], -1) * X[:, 1]))
    return (X if a > 0 else X[::-1]), abs(a)


def check_range(X, area):
    w, h = X[:, 0].max() - X[:, 0].min(), X[:, 1].max() - X[:, 1].min()
    if min(w, h) < MIN_M:
        raise ValueError('범위가 너무 작음 (한 변 %d m 이상)' % MIN_M)
    if area > MAX_KM2 * 1e6:
        raise ValueError('범위가 너무 넓음 (%.0f km² · 한 번에 %.0f km² 까지)' % (area / 1e6, MAX_KM2))


def in_poly(X, x, y):
    """점들 (x, y 배열) 이 다각형 X 안인지 (짝수 – 홀수)."""
    x = np.asarray(x, float); y = np.asarray(y, float)
    inside = np.zeros(x.shape, bool)
    n = len(X)
    for i in range(n):
        x0, y0 = X[i]; x1, y1 = X[(i + 1) % n]
        if y0 == y1:
            continue
        c = ((y0 > y) != (y1 > y)) & (x < (x1 - x0) * (y - y0) / (y1 - y0) + x0)
        inside ^= c
    return inside


def grid_cell(area):
    """지형 격자 칸 (m) — 넓이에 맞춰 (세모 약 120만 안)."""
    for c in (2.0, 4.0, 5.0, 8.0, 10.0):                   # 등고선으로 만든 매끈한 땅 = 2 m 면 충분 (1 m = 조각 파일만 4배)
        if area / (c * c) <= 600000:
            return c
    return 10.0


# ---------------------------------------------------------------- 지형
def terrain_db(bbox, crs, margin=300.0, sigma=20.0):
    """사내 지형 DB 등고선 + 표고점 → (높이 함수 f(E, N), {등고선 수, 간격, 표고점 수}). 없으면 RuntimeError."""
    from .terrain import GridDem, contours_from_db, lines_to_points, spot_heights_from_db
    epsg = int(crs.split(':')[1])
    L = []
    for m in (margin, 1000.0, 2500.0):                    # 평지 = 등고선이 드묾 → 넓혀서 찾음
        b = (bbox[0] - m, bbox[1] - m, bbox[2] + m, bbox[3] + m)
        L = contours_from_db(b, epsg)
        if len(L) >= 3 and len({float(a[0, 2]) for a in L}) >= 2:
            break
    S = spot_heights_from_db(b, epsg)
    if not L and len(S) < 3:
        raise RuntimeError('이 범위에 사내 지형 자료 (등고선 · 표고점) 없음')
    pts = lines_to_points(L, 5.0) if L else np.zeros((0, 3))
    if len(S):
        pts = np.vstack([pts, S])
    lv = sorted({float(a[0, 2]) for a in L})
    gap = min((b2 - a2 for a2, b2 in zip(lv, lv[1:])), default=0.0)
    span = max(bbox[2] - bbox[0], bbox[3] - bbox[1]) + 2 * m
    dem = GridDem(pts, cell=max(5.0, span / 1500.0), sigma=sigma)
    z0 = float(np.median(pts[:, 2]))

    def f(E, N):                                          # 자료 밖 (삼각망 바깥) = 가까운 값으로 (가장자리가 뚫리지 않게)
        z = dem(E, N)
        bad = ~np.isfinite(z)
        if bad.any():
            ex = np.clip(E, dem.bbox[0], dem.bbox[2]); ny = np.clip(N, dem.bbox[1], dem.bbox[3])
            z2 = dem(ex, ny)
            z = np.where(bad, np.where(np.isfinite(z2), z2, z0), z)
        return z
    return f, {'contours': len(L), 'interval': round(gap, 2), 'spots': int(len(S)), 'margin': m}


# ---------------------------------------------------------------- 겉 그림
def _mercator_px(lat, lon, z):
    s = 256.0 * (2 ** z)
    r = np.radians(lat)
    return (lon + 180.0) / 360.0 * s, (1.0 - np.log(np.tan(r) + 1.0 / np.cos(r)) / math.pi) / 2.0 * s


class SatTiles:
    """VWorld 위성 그림 조각 (z 단계) — 한 번 받은 것은 기억 · 못 받은 칸 = None."""

    def __init__(self, key, z, cache=None):
        self.key, self.z, self.mem, self.cache, self.bad = key, z, {}, cache, 0
        if cache:
            os.makedirs(cache, exist_ok=True)

    def one(self, tx, ty):
        from PIL import Image
        k = (tx, ty)
        if k in self.mem:
            return self.mem[k]
        f = os.path.join(self.cache, '%d_%d_%d.jpg' % (self.z, tx, ty)) if self.cache else None
        b = None
        if f and os.path.exists(f):
            b = open(f, 'rb').read()
        else:
            import urllib.request
            for _ in range(2):
                try:
                    r = urllib.request.urlopen(urllib.request.Request(
                        'https://api.vworld.kr/req/wmts/1.0.0/%s/Satellite/%d/%d/%d.jpeg' % (self.key, self.z, ty, tx), headers=UA), timeout=12)
                    if 'image' in (r.headers.get('Content-Type') or ''):
                        b = r.read()
                        break
                    r.read()
                    break                                # 그 칸에 그림 없음 (xml 답)
                except Exception:                        # noqa: BLE001
                    time.sleep(0.4)
            if b and f:
                with open(f, 'wb') as fp:
                    fp.write(b)
        im = None
        if b:
            try:
                im = np.asarray(Image.open(io.BytesIO(b)).convert('RGB'))
                if im.shape[:2] != (256, 256):
                    im = None
            except Exception:                            # noqa: BLE001
                im = None
        if im is None:
            self.bad += 1
        self.mem[k] = im
        return im

    def mosaic(self, x0, y0, x1, y1):
        """화소 범위 (전체 좌표) → (그림, 왼쪽 위 화소 x, y) · 받은 칸 비율."""
        tx0, ty0, tx1, ty1 = int(x0 // 256), int(y0 // 256), int(x1 // 256), int(y1 // 256)
        jobs = [(tx, ty) for ty in range(ty0, ty1 + 1) for tx in range(tx0, tx1 + 1)]
        with ThreadPoolExecutor(12) as ex:
            got = list(ex.map(lambda q: self.one(*q), jobs))
        M = np.zeros(((ty1 - ty0 + 1) * 256, (tx1 - tx0 + 1) * 256, 3), np.uint8)
        ok = 0
        for (tx, ty), im in zip(jobs, got):
            if im is not None:
                M[(ty - ty0) * 256:(ty - ty0 + 1) * 256, (tx - tx0) * 256:(tx - tx0 + 1) * 256] = im
                ok += 1
        for k in [q for q in self.mem if not (tx0 - 1 <= q[0] <= tx1 + 1 and ty0 - 1 <= q[1] <= ty1 + 1)]:   # 메모리 = 이웃 조각 것만
            del self.mem[k]
        return M, tx0 * 256, ty0 * 256, ok / float(len(jobs))


def sat_zoom(area, lat):
    """넓이에 맞는 위성 그림 단계 (19 = 약 0.24 m/화소 · 위도 36°)."""
    for z in (19, 18, 17, 16):
        mpp = 156543.03 * math.cos(math.radians(lat)) / (2 ** z)
        if area / (mpp * mpp) <= 9.0e8 or z == 16:        # 받을 화소 약 9억 (조각 약 14,000 장) 안
            return z
    return 16


def tex_sat(sat, crs, e0, n0, size, px):
    """도면 좌표 네모 (왼쪽 아래 e0, n0 · 한 변 size m) → px × px 그림 (북 = 위) · 받은 비율."""
    import pyproj
    g = 64                                                # 거친 격자에서 좌표를 바꾸고 화소마다는 선형 보간 (512 m 안 오차 ≪ 1 화소)
    u = np.linspace(0.0, 1.0, g + 1)
    E, N = np.meshgrid(e0 + u * size, n0 + size - u * size)
    lon, lat = pyproj.Transformer.from_crs(crs, 'EPSG:4326', always_xy=True).transform(E, N)
    gx, gy = _mercator_px(np.asarray(lat), np.asarray(lon), sat.z)
    M, ox, oy, rate = sat.mosaic(gx.min() - 2, gy.min() - 2, gx.max() + 2, gy.max() + 2)
    if rate <= 0:
        return None, 0.0
    t = (np.arange(px) + 0.5) / px * g
    i0 = np.clip(np.floor(t).astype(int), 0, g - 1); f = t - i0

    def up(A):                                            # (g+1)² → px²
        R = A[:, i0] * (1 - f) + A[:, i0 + 1] * f
        return R[i0, :] * (1 - f)[:, None] + R[i0 + 1, :] * f[:, None]
    X, Y = up(gx) - ox - 0.5, up(gy) - oy - 0.5
    x0 = np.clip(np.floor(X).astype(int), 0, M.shape[1] - 2); y0 = np.clip(np.floor(Y).astype(int), 0, M.shape[0] - 2)
    fx = np.clip(X - x0, 0, 1)[..., None]; fy = np.clip(Y - y0, 0, 1)[..., None]
    out = (M[y0, x0] * (1 - fx) + M[y0, x0 + 1] * fx) * (1 - fy) + (M[y0 + 1, x0] * (1 - fx) + M[y0 + 1, x0 + 1] * fx) * fy
    return np.clip(out + 0.5, 0, 255).astype(np.uint8), rate


def tex_shade(Z, cell, px):
    """음영 지형 그림 (위성 그림을 못 받았을 때) — 높이 색 + 북서쪽 빛."""
    from PIL import Image
    gy, gx = np.gradient(Z, cell)
    nrm = np.sqrt(gx * gx + gy * gy + 1.0)
    sh = np.clip((-gx * -0.5 + gy * -0.5 + 0.8) / nrm / 1.07, 0.25, 1.0)     # 빛 = 북서 · 위
    t = (Z - np.nanmin(Z)) / max(1e-6, float(np.nanmax(Z) - np.nanmin(Z)))
    c = np.stack([120 + 70 * t, 140 + 40 * t, 105 + 30 * t], -1) * sh[..., None]
    im = Image.fromarray(np.clip(c, 0, 255).astype(np.uint8)[::-1]).resize((px, px), Image.BILINEAR)   # 행 = 북 → 남
    return np.asarray(im)


# ---------------------------------------------------------------- 만들기
def build(out, poly_ll, title, crs='EPSG:5186', tex='sat', roads=True, bldg=True, trees=True, opts=None, say=_say, step=_step):
    """지도 기반 3D 프로젝트 폴더 (out) 를 만듦 → mapping.js 내용 (dict)."""
    from PIL import Image
    from .mapping import CRS_CHOICES, copy_viewer
    if crs not in CRS_CHOICES:
        raise ValueError('좌표계 %s 는 고를 수 없음' % crs)
    X, area = poly_to_crs(poly_ll, crs)
    check_range(X, area)
    b = (float(X[:, 0].min()), float(X[:, 1].min()), float(X[:, 0].max()), float(X[:, 1].max()))
    o = dict(cell=0, sigma=20, zoom=19, smooth=20, margin=6, crossfall=0.02, floor_h=3.5, no_floor=0, tree_den=1.0)   # 세부 옵션 (처음 화면 카드 «⋯»)
    o.update({k: float(v) for k, v in (opts or {}).items() if k in o})
    cell = float(o['cell']) if o['cell'] in (1, 2, 5, 10) and area / o['cell'] ** 2 <= 2.5e6 else grid_cell(area)
    say('3D 설계 · 지도 기반 · 범위 %.0f × %.0f m (%.2f km²) · 격자 %.0f m · %s' % (b[2] - b[0], b[3] - b[1], area / 1e6, cell, crs))
    step(3, '지형 받기')
    t0 = time.time()
    f, info = terrain_db(b, crs, sigma=min(60.0, max(0.0, o['sigma'])))
    say('  지형 = 사내 지형 DB · 등고선 %d줄 (간격 %s m) · 표고점 %d개 · %.1f초' % (info['contours'], info['interval'] or '?', info['spots'], time.time() - t0))
    # 격자 = 조각 경계에 맞춤 (조각끼리 꼭짓점이 같게) · 범위보다 한 칸 넉넉히
    gx0 = math.floor(b[0] / cell) * cell; gy0 = math.floor(b[1] / cell) * cell
    nx = int(math.ceil((b[2] - gx0) / cell)) + 1; ny = int(math.ceil((b[3] - gy0) / cell)) + 1
    xs = gx0 + np.arange(nx) * cell; ys = gy0 + np.arange(ny) * cell
    GE, GN = np.meshgrid(xs, ys)
    Z = f(GE, GN).astype(np.float64)
    if not np.isfinite(Z).all():
        raise RuntimeError('지형 높이를 못 구함')
    # 도로 다듬기 (JACK 1221 · 부지정지 · 관로 애드인의 VWorld 도로 다듬기 · roadview/roadsmooth.py) — 못 받으면 알리고 그대로
    rinfo, rmask = None, None
    if roads:
        step(6, '도로 다듬기')
        try:
            from . import roadsmooth
            from .keys import vworld_key
            t0 = time.time()
            cen, lnk = roadsmooth.fetch(vworld_key()[0], crs, (b[0] - 30, b[1] - 30, b[2] + 30, b[3] + 30))
            Z, ri = roadsmooth.apply(Z, gx0, gy0, cell, cen, lnk, margin=min(20.0, max(0.0, o['margin'])), smooth_len=min(100.0, max(4.0, o['smooth'])), crossfall=min(0.05, max(0.0, o['crossfall'])))
            rinfo = {k: (round(v, 2) if isinstance(v, float) else v) for k, v in ri.items() if k != 'mask'}
            rmask = ri['mask']
            say('  도로 다듬기 = 중심선 %d줄 · %.0f m · 가장 크게 %.2f m 옮김 · 둑 · 입체로 뺀 길이 %.0f m · %.1f초' % (ri['roads'], ri['len'], ri['max_shift'], ri['skipped'], time.time() - t0))
        except Exception as ex:                          # noqa: BLE001
            say('  ⚠ 도로 다듬기 못 함 (%s) → 지형 그대로' % (str(ex)[:80] or type(ex).__name__))
    keep = in_poly(X, GE[:-1, :-1] + cell / 2, GN[:-1, :-1] + cell / 2)     # 칸 가운데가 범위 안
    if not keep.any():
        raise RuntimeError('범위 안에 지형 칸이 없음')
    zin = Z[:-1, :-1][keep]
    origin = [round((b[0] + b[2]) / 2, 1), round((b[1] + b[3]) / 2, 1), round(float(zin.min()), 1)]
    data = os.path.join(out, 'data'); tdir = os.path.join(data, 'tiles'); work = os.path.join(out, 'work')
    os.makedirs(tdir, exist_ok=True); os.makedirs(os.path.join(out, '결과물'), exist_ok=True)
    for fn in os.listdir(tdir):
        os.remove(os.path.join(tdir, fn))
    # 겉 그림
    sat, zl = None, 0
    if tex == 'sat':
        from .keys import vworld_key
        key = vworld_key()[0]
        if key:
            import pyproj
            lon0, lat0 = pyproj.Transformer.from_crs(crs, 'EPSG:4326', always_xy=True).transform(origin[0], origin[1])
            zl = min(sat_zoom(area, lat0), int(o['zoom']) if o['zoom'] in (17, 18, 19) else 19)
            sat = SatTiles(key, zl, os.path.join(work, 'wmts'))
        else:
            say('  ⚠ 지도 키 없음 → 음영 지형으로')
    tk = int(round(TILE_M / cell))                        # 조각 한 변 (칸)
    tiles, tris, mn, mx = [], 0, np.full(3, np.inf), np.full(3, -np.inf)
    cols, rows = int(math.ceil((nx - 1) / tk)), int(math.ceil((ny - 1) / tk))
    todo = [(iy, ix) for iy in range(rows) for ix in range(cols) if keep[iy * tk:(iy + 1) * tk, ix * tk:(ix + 1) * tk].any()]
    rates, prev, satf = [], None, {}                  # satf = 위성 그림이 든 조각 (건물 겉 그림을 거기서 오림)
    for n, (iy, ix) in enumerate(todo):
        step(8 + 84.0 * n / len(todo), '지형 · 겉 그림 %d / %d' % (n + 1, len(todo)))
        r0, c0 = iy * tk, ix * tk
        r1, c1 = min(r0 + tk, ny - 1), min(c0 + tk, nx - 1)
        K = keep[r0:r1, c0:c1]
        e0, n0 = xs[c0], ys[r0]; size = tk * cell
        # 세모: 칸마다 둘 · 꼭짓점 차례 = 위에서 봐 반시계
        jj, ii = np.nonzero(K)
        a = np.stack([c0 + ii, r0 + jj], 1); bq = a + [1, 0]; cq = a + [1, 1]; dq = a + [0, 1]
        idx = np.concatenate([np.stack([a, bq, cq], 1), np.stack([a, cq, dq], 1)], 0).reshape(-1, 2)   # (세모 × 3, [열, 행])
        E = xs[idx[:, 0]]; N = ys[idx[:, 1]]; H = Z[idx[:, 1], idx[:, 0]]
        pos = np.stack([E - origin[0], N - origin[1], H - origin[2]], 1).astype(np.float32)
        uv = np.stack([(E - e0) / size, (N - n0) / size], 1)      # 그림 = 북이 위 → v 는 아래서 위로 (보기 화면이 뒤집어 읽음)
        uv[:, 1] = 1.0 - uv[:, 1]
        im, rate = (tex_sat(sat, crs, e0, n0, size, TEX_PX) if sat else (None, 0.0))
        if im is None or rate < 0.5:
            zz = Z[r0:r0 + tk + 1, c0:c0 + tk + 1]
            if zz.shape != (tk + 1, tk + 1):
                zz = np.pad(zz, ((0, tk + 1 - zz.shape[0]), (0, tk + 1 - zz.shape[1])), mode='edge')
            im = tex_shade(zz, cell, TEX_PX // 2)
        rates.append(rate)
        k = len(tiles)
        with open(os.path.join(tdir, 't%02d.bin' % k), 'wb') as fp:
            fp.write(pos.tobytes()); fp.write(uv.astype(np.float32).tobytes())
        Image.fromarray(im).save(os.path.join(tdir, 't%02d.jpg' % k), quality=88)
        if sat and rate >= 0.5 and im.shape[0] == TEX_PX:
            satf[(iy, ix)] = (os.path.join(tdir, 't%02d.jpg' % k), e0, n0, size)
        if prev is None or (iy, ix) == todo[len(todo) // 2]:
            prev = im
        tiles.append({'bin': 'tiles/t%02d.bin' % k, 'tex': 'tiles/t%02d.jpg' % k, 'verts': int(len(pos)), 'tris': int(len(pos) // 3), 'texsize': [int(im.shape[1]), int(im.shape[0])]})
        tris += len(pos) // 3; mn = np.minimum(mn, pos.min(0)); mx = np.maximum(mx, pos.max(0))
    # 건물 · 나무 (JACK 1221 · DH 부지정지 [3D 보기] 규칙 · roadview/mapextras.py) — 못 받으면 알리고 없이
    binfo = tinfo = None
    if bldg or trees:
        from . import mapextras as MX
        from .keys import vworld_key

        def ground(E, N):                                 # 격자 겹선형
            fx, fy = (np.asarray(E, float) - gx0) / cell, (np.asarray(N, float) - gy0) / cell
            ix = np.clip(np.floor(fx).astype(int), 0, nx - 2); iy = np.clip(np.floor(fy).astype(int), 0, ny - 2)
            tx, ty = np.clip(fx - ix, 0, 1), np.clip(fy - iy, 0, 1)
            return (Z[iy, ix] * (1 - tx) + Z[iy, ix + 1] * tx) * (1 - ty) + (Z[iy + 1, ix] * (1 - tx) + Z[iy + 1, ix + 1] * tx) * ty
        inside = lambda E, N: in_poly(X, E, N)            # noqa: E731
        asz, foot = None, []

        def add_tile(pos, uv, kind, tex=None, tsz=None):
            nonlocal tris, mn, mx, asz
            if tex is None and asz is None:
                asz = MX.make_atlas(os.path.join(tdir, 'x_atlas.jpg'))
            k = len(tiles)
            with open(os.path.join(tdir, 't%02d.bin' % k), 'wb') as fp:
                fp.write(pos.tobytes()); fp.write(uv.tobytes())
            tiles.append({'bin': 'tiles/t%02d.bin' % k, 'tex': tex or 'tiles/x_atlas.jpg', 'verts': int(len(pos)), 'tris': int(len(pos) // 3), 'texsize': tsz or asz, 'kind': kind})
            tris += len(pos) // 3; mn = np.minimum(mn, pos.min(0)); mx = np.maximum(mx, pos.max(0))
        if bldg:
            step(93, '건물')
            try:
                t0 = time.time()
                fh = min(6.0, max(2.5, o['floor_h']))
                B = MX.fetch_buildings(vworld_key()[0], crs, b, no_floor=int(o['no_floor']))
                if len(B) > MX.MAX_BLDG:
                    say('  ⚠ 건물 %d동 → 넓은 것부터 %d동만' % (len(B), MX.MAX_BLDG))
                    B = sorted(B, key=lambda q: -len(q['ring']))[:MX.MAX_BLDG]
                B = [q for q in B if bool(inside(np.array([q['ring'][:, 0].mean()]), np.array([q['ring'][:, 1].mean()]))[0])]
                skins, cache = None, {}
                if satf:                                  # 건물 겉 = 위성지도 색 (지붕은 그 자리 그림 그대로 · 벽은 그 색에 맞춤)
                    def sample(e0, n0, e1, n1, w, h):
                        outp = np.full((h, w, 3), 128, np.uint8); hit = False
                        for (jy, jx), (fn, te, tn, ts) in satf.items():
                            if te >= e1 or te + ts <= e0 or tn >= n1 or tn + ts <= n0:
                                continue
                            if fn not in cache:
                                if len(cache) > 6:
                                    cache.clear()
                                cache[fn] = Image.open(fn).convert('RGB')
                            T = cache[fn]; s = T.size[0] / ts
                            a0, a1, b0, b1 = max(e0, te), min(e1, te + ts), max(n0, tn), min(n1, tn + ts)
                            px0, px1 = int(round((a0 - e0) / (e1 - e0) * w)), int(round((a1 - e0) / (e1 - e0) * w))
                            py0, py1 = int(round((n1 - b1) / (n1 - n0) * h)), int(round((n1 - b0) / (n1 - n0) * h))
                            if px1 <= px0 or py1 <= py0:
                                continue
                            piece = T.crop((int((a0 - te) * s), int((tn + ts - b1) * s), max(int((a0 - te) * s) + 1, int((a1 - te) * s)), max(int((tn + ts - b1) * s) + 1, int((tn + ts - b0) * s))))
                            outp[py0:py1, px0:px1] = np.asarray(piece.resize((px1 - px0, py1 - py0), Image.BILINEAR)); hit = True
                        return outp if hit else None
                    skins = MX.BuildingSkins(B, sample)
                pg, foot = MX.building_mesh(B, ground, inside, origin, floor_h=fh, skin=skins if skins and skins.skin else None)
                for k2, (bp, bu) in sorted(pg.items()):
                    if skins and skins.skin:
                        Image.fromarray(skins.pages[k2]).save(os.path.join(tdir, 'x_bldg%d.jpg' % k2), quality=90)
                        add_tile(bp, bu, 'bldg', 'tiles/x_bldg%d.jpg' % k2, [skins.PAGE, skins.PAGE])
                    else:
                        add_tile(bp, bu, 'bldg')
                binfo = {'n': len(foot), 'floor_h': fh, 'skin': 'sat' if skins and skins.skin else 'plain'}
                say('  건물 = %d동 (층수 × %.1f m · 층수 없는 건물은 %s) · %.1f초' % (len(foot), fh, '1층으로' if o['no_floor'] else '뺌', time.time() - t0))
            except Exception as ex:                      # noqa: BLE001
                say('  ⚠ 건물 못 넣음 (%s)' % (str(ex)[:80] or type(ex).__name__))
        if trees:
            step(96, '나무 (임상도)')
            try:
                t0 = time.time()
                stands = MX.fetch_forest(crs, b)
                no = np.zeros(Z.shape, bool) if rmask is None else rmask.copy()
                if foot:
                    no |= MX.raster_polys([f[0] for f in foot], gx0, gy0, cell, Z.shape, grow=1.0)

                def ok(E, N):
                    ix = np.clip(np.round((E - gx0) / cell).astype(int), 0, nx - 1); iy = np.clip(np.round((N - gy0) / cell).astype(int), 0, ny - 1)
                    return inside(E, N) & ~no[iy, ix]
                tE, tN, tH, tW, tK = MX.scatter_trees(stands, b, ok, density=min(1.0, max(0.05, o['tree_den'])))
                n0 = len(tE)
                if n0 > MX.MAX_TREES:                     # 고르게 솎음
                    pick = np.sort(np.random.default_rng(3).choice(n0, MX.MAX_TREES, replace=False))
                    tE, tN, tH, tW, tK = tE[pick], tN[pick], tH[pick], tW[pick], tK[pick]
                tsz = MX.make_tree_atlas(os.path.join(tdir, 'x_trees.png')) if len(tE) else None
                for tp, tu in MX.tree_mesh(tE, tN, ground(tE, tN), tH, tW, tK, origin):
                    add_tile(tp, tu, 'tree', 'tiles/x_trees.png', tsz)
                tinfo = {'n': int(len(tE)), 'all': int(n0), 'stands': len(stands)}
                say('  나무 = 임상도 %d면 → %d그루%s · %.1f초' % (len(stands), len(tE), '' if n0 == len(tE) else ' (전체 %d그루에서 솎음)' % n0, time.time() - t0))
            except Exception as ex:                      # noqa: BLE001
                say('  ⚠ 나무 못 넣음 (%s)' % (str(ex)[:80] or type(ex).__name__))
    got = float(np.mean(rates)) if rates and sat else 0.0
    texk = 'sat' if sat and got >= 0.5 else 'shade'
    if sat and texk != 'sat':
        say('  ⚠ 위성 그림을 못 받음 (연결 · 키 확인) → 음영 지형으로')
    elif sat:
        say('  겉 그림 = 위성지도 %d단계%s' % (zl, '' if got > 0.98 else ' · 일부 못 받음 (%.0f %%)' % (got * 100)))
    with open(os.path.join(data, 'mesh.json'), 'w', encoding='utf-8') as fp:
        json.dump({'crs': crs, 'height': '수치지도 표고', 'origin': origin, 'tris': int(tris), 'tiles': tiles, 'min': mn.tolist(), 'max': mx.tolist()}, fp, indent=1)
    step(94, '땅 높이 · 마무리')
    # dem.js (행 = 남 → 북 · 칸 값 = 표고 절대값 · x0/y0 = 원점 기준 첫 칸 자리) · 범위 밖 = 없음
    kn = np.zeros((ny, nx), bool)
    kn[:-1, :-1] |= keep; kn[1:, :-1] |= keep; kn[:-1, 1:] |= keep; kn[1:, 1:] |= keep
    Zs = np.where(kn, Z, np.nan).astype('<f4')
    dt = {}
    for iy in range((ny - 1) // DEM_T + 1):
        for ix in range((nx - 1) // DEM_T + 1):
            sub = np.full((DEM_T + 1, DEM_T + 1), np.nan, '<f4')
            blk = Zs[iy * DEM_T:iy * DEM_T + DEM_T + 1, ix * DEM_T:ix * DEM_T + DEM_T + 1]
            sub[:blk.shape[0], :blk.shape[1]] = blk
            if np.isfinite(sub).any():
                dt['%d_%d' % (ix, iy)] = base64.b64encode(sub.tobytes()).decode('ascii')
    with open(os.path.join(data, 'dem.js'), 'w', encoding='utf-8') as fp:
        fp.write('window.RV_DEM = ' + json.dumps({'cell': cell, 'tile': DEM_T, 'x0': round(gx0 - origin[0], 3), 'y0': round(gy0 - origin[1], 3),
                                                  'tiles': dt, 'kind': 'ground'}) + ';\n')
    src = {'kind': 'map', 'terrain': 'db', 'terrain_name': '사내 지형 DB 등고선', 'interval': info['interval'], 'contours': info['contours'],
           'spots': info['spots'], 'tex': texk, 'tex_zoom': zl if texk == 'sat' else 0, 'cell': cell, 'area_m2': round(area), 'roads': rinfo, 'bldg': binfo, 'trees': tinfo}
    proj = {'version': 1, 'kind': 'mapping', 'title': title, 'crs': crs, 'height': '수치지도 표고', 'origin': origin, 'quality': 'map',
            'photos': 0, 'registered': 0, 'rtk_rms': None, 'cell': cell, 'bbox': list(b), 'outputs': ['mesh'], 'made': time.strftime('%Y-%m-%d %H:%M'),
            'source': src, 'range': [[round(float(p[0]), 3), round(float(p[1]), 3)] for p in X]}
    with open(os.path.join(data, 'mapping.js'), 'w', encoding='utf-8') as fp:
        fp.write('window.RV_MAPPING = ' + json.dumps(proj, ensure_ascii=False, indent=1) + ';\n')
    if prev is not None:
        Image.fromarray(prev).resize((640, 640)).save(os.path.join(data, '미리보기.png'))
    acc = ('등고선 간격 %s m → 높이 오차 약 ±%s m' % (info['interval'], round(info['interval'] / 2, 1))) if info['interval'] else '표고점만으로 만든 지형 → 높이 오차 큼'
    with open(os.path.join(out, '결과물', '정보.txt'), 'w', encoding='utf-8') as fp:
        fp.write('\n'.join([
            '3D 설계 (지도 기반) 정보 · %s' % proj['made'], '',
            '[자료]',
            '지형: 사내 지형 DB 등고선 %d줄 · 표고점 %d개 (수치지형도 기반)' % (info['contours'], info['spots']),
            '겉 그림: %s' % ('위성지도 (VWorld · %d단계)' % zl if texk == 'sat' else '음영 지형 (위성 그림 없음)'),
            '격자: %.0f m · 세모 %d개 · 넓이 %.3f km²' % (cell, tris, area / 1e6),
            '도로 다듬기: %s' % ('VWorld 도로중심선 %d줄 · %.0f m · 가장 크게 %.2f m 옮김' % (rinfo['roads'], rinfo['len'], rinfo['max_shift']) if rinfo else '안 함'),
            '건물: %s' % ('VWorld 건물 %d동 · 높이 = 지상층수 × %.1f m (어림)' % (binfo['n'], binfo['floor_h']) if binfo else '없음'),
            '나무: %s' % ('임상도 %d면 → %d그루 (자리 · 키는 임상도 값으로 뿌린 것 · 실제 나무 자리 아님)' % (tinfo['stands'], tinfo['n']) if tinfo else '없음'), '',
            '[좌표]',
            '수평: %s %s' % (crs, CRS_CHOICES.get(crs, '')),
            '수직: 수치지형도 표고',
            '원점(3D 보기 자료): E %.1f · N %.1f · H %.1f' % tuple(origin),
            '범위: E %.1f ~ %.1f · N %.1f ~ %.1f' % (b[0], b[2], b[1], b[3]), '',
            '[정확도]',
            '⚠ 드론 측량이 아닌 지도 기반 지형 (개략) · %s' % acc,
            '   건물 · 나무 · 담장 · 도로 턱 같은 지물은 지형에 없음 · 수량 · EL 은 개략 검토용',
        ]) + '\n')
    copy_viewer(out)
    step(100, '끝')
    say('끝 · 세모 %d개 · 조각 %d개 · %s' % (tris, len(tiles), out))
    return proj


def _main(argv=None):
    ap = argparse.ArgumentParser(description='3D 설계 = 지도 기반 3D 프로젝트 만들기')
    ap.add_argument('--out', required=True, help='결과 폴더')
    ap.add_argument('--poly', required=True, help='범위 «위도,경도;위도,경도;…» 또는 그 글이 든 파일')
    ap.add_argument('--title', default='')
    ap.add_argument('--crs', default='EPSG:5186')
    ap.add_argument('--tex', default='sat', choices=('sat', 'shade'))
    ap.add_argument('--no-roads', action='store_true', help='도로 다듬기 끔')
    ap.add_argument('--opts', default='', help='세부 옵션 JSON')
    ap.add_argument('--no-bldg', action='store_true', help='건물 끔')
    ap.add_argument('--no-trees', action='store_true', help='나무 (임상도) 끔')
    a = ap.parse_args(argv)
    try:
        sys.stdout.reconfigure(encoding='utf-8')
    except Exception:                                    # noqa: BLE001
        pass
    s = open(a.poly, encoding='utf-8').read() if os.path.exists(a.poly) else a.poly
    poly = [[float(v) for v in q.split(',')[:2]] for q in s.replace('\n', ';').split(';') if q.strip()]
    out = os.path.abspath(a.out)
    os.makedirs(out, exist_ok=True)
    if os.path.exists(os.path.join(out, 'data', 'project.js')) or (os.path.exists(os.path.join(out, 'data', 'mapping.js')) and not _is_map_project(out)):
        _say('이미 다른 프로젝트가 든 폴더 → 다른 저장 위치'); return 2
    try:
        build(out, poly, a.title or os.path.basename(out), a.crs, a.tex, roads=not a.no_roads, bldg=not a.no_bldg, trees=not a.no_trees, opts=json.loads(a.opts) if a.opts else None)
    except (ValueError, RuntimeError) as ex:
        _say('못 만듦 · %s' % ex)
        return 2
    return 0


def _is_map_project(out):
    try:
        t = open(os.path.join(out, 'data', 'mapping.js'), encoding='utf-8').read()
        return (json.loads(t.split('=', 1)[1].strip().rstrip(';')).get('source') or {}).get('kind') == 'map'
    except Exception:                                    # noqa: BLE001
        return False


def main(argv=None):
    from . import trace
    return trace.guard(_main, argv)


if __name__ == '__main__':
    sys.exit(main())
