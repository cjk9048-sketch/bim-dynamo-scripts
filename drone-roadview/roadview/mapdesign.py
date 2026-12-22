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


# ---------------------------------------------------------------- 예상 시간 (JACK 1221 «AI 초해상화가 오래 걸려 예상 시간과 차이 · 수행 중엔 예상 시간이 안 뜸»)
# 단계마다 걸리는 초를 어림 (이 PC 에서 잰 값으로 배움 · design_speed.json) → 막대는 «걸리는 시간» 에 비례 · 남은 초를 «@진행» 줄에 실어 보냄 (app.Job 이 끝 시각으로 보여 줌)
SPEED0 = {'base': 6.0, 'tile': 5.0, 'furn': 10.0, 'bldg_load': 14.0, 'bldg': 0.03, 'bldg_plain': 0.004, 'trees': 3.0, 'sr_load': 8.0, 'sr': 9.0, 'sr_cpu': 150.0}
SEGS = (('base', 0.0, 8.0), ('tile', 8.0, 92.0), ('furn', 92.0, 93.0), ('bldg', 93.0, 95.5), ('trees', 95.5, 97.0), ('sr', 97.0, 99.5), ('end', 99.5, 100.0))


def speed_file():
    d = os.path.join(os.environ.get('LOCALAPPDATA') or os.path.expanduser('~'), 'DH.Roadview')
    os.makedirs(d, exist_ok=True)
    return os.path.join(d, 'design_speed.json')


def speed():
    s = dict(SPEED0)
    try:
        d = json.load(open(speed_file(), encoding='utf-8'))
        s.update({k: float(v) for k, v in d.items() if k in s and 0 < float(v) < 3600})
    except Exception:                                    # noqa: BLE001
        pass
    return s


def estimate(area_m2, w, h, o, ai=True, cuda=True, sp=None):
    """단계별 예상 초 {단계: 초} — 처음 화면 (design.js) 도 같은 식을 씀 (app.design_info 가 빠르기를 넘김)"""
    sp = sp or speed()
    nt = max(1.0, (w / TILE_M + 0.6) * (h / TILE_M + 0.6) * min(1.0, area_m2 / max(1.0, w * h) + 0.15))
    nb = area_m2 / 1e6 * 500.0                            # 건물 수 어림 (받아 보면 고침)
    return {'base': sp['base'] + (4.0 if o.get('roads') else 0.0), 'tile': nt * sp['tile'] * (1.0 if o.get('sat') else 0.35),
            'furn': sp['furn'] if o.get('furn') else 0.1,
            'bldg': 0.1 if not o.get('bldg') else (sp['bldg_load'] + nb * sp['bldg'] if (o.get('bldg_ai') and ai) else 2.0 + nb * sp['bldg_plain']),
            'trees': sp['trees'] if o.get('trees') else 0.1,
            'sr': (sp['sr_load'] + nt * (sp['sr'] if cuda else sp['sr_cpu'])) if (o.get('sat') and o.get('sat_ai') and ai) else 0.1, 'end': 1.0}, nt


class Prog:
    """명목 퍼센트 (코드에 적힌 0 ~ 100) → 걸리는 시간에 비례한 퍼센트 · 남은 초"""

    def __init__(self, est):
        self.est = dict(est); self.t0 = time.time(); self.t_seg = {}; self.cur = None

    def set(self, name, sec):
        self.est[name] = max(0.1, float(sec))

    def emit(self, nominal, label):
        tot = sum(self.est[k] for k, _, _ in SEGS)
        done = 0.0
        for k, a0, a1 in SEGS:
            if nominal >= a1 and k != 'end':
                done += self.est[k]
                continue
            f = min(1.0, max(0.0, (nominal - a0) / (a1 - a0)))
            if self.cur != k:
                if self.cur is not None:
                    self.t_seg[self.cur] = time.time() - self.t_cur
                self.cur, self.t_cur = k, time.time()
            el = time.time() - self.t_cur
            if el > self.est[k] * max(f, 0.05) * 1.3 and f < 0.98:      # 어림보다 느림 → 이 단계 어림을 늘림
                self.est[k] = max(self.est[k], el / max(f, 0.3) if f > 0.2 else el * 1.5)
                tot = sum(self.est[q] for q, _, _ in SEGS)
            done += self.est[k] * f
            break
        left = max(0.0, tot - done)
        print('@진행 %.1f %d %s' % (min(100.0, 100.0 * done / tot) if nominal < 100 else 100.0, int(round(left)), label), flush=True)

    def learn(self, counts):
        """이번에 잰 빠르기를 PC 에 적어 둠 (반반 섞음)"""
        if self.cur is not None:
            self.t_seg[self.cur] = time.time() - self.t_cur
        sp = speed(); new = {}
        nt, nb = max(1, counts.get('tiles', 1)), counts.get('blds', 0)
        if 'tile' in self.t_seg and counts.get('sat'):
            new['tile'] = self.t_seg['tile'] / nt
        if 'sr' in self.t_seg and counts.get('sr') and self.t_seg['sr'] > sp['sr_load']:
            new['sr' if counts.get('cuda', True) else 'sr_cpu'] = (self.t_seg['sr'] - sp['sr_load']) / nt
        if 'bldg' in self.t_seg and counts.get('bldg_ai') and nb >= 30 and self.t_seg['bldg'] > sp['bldg_load']:
            new['bldg'] = (self.t_seg['bldg'] - sp['bldg_load']) / nb
        if 'furn' in self.t_seg and counts.get('furn'):
            new['furn'] = self.t_seg['furn']
        try:
            d = {}
            if os.path.exists(speed_file()):
                d = json.load(open(speed_file(), encoding='utf-8'))
            for k, v in new.items():
                d[k] = round(0.5 * float(d.get(k, v)) + 0.5 * v, 4)
            with open(speed_file(), 'w', encoding='utf-8') as fp:
                json.dump(d, fp)
        except Exception:                                # noqa: BLE001
            pass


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


def route_range(path, buffer_m=50.0, crs_hint='EPSG:5186'):
    """노선 SHP (선) + 버퍼 거리 → 범위 다각형 (JACK 1221 «노선으로 가져오기 — SHP 를 고르고 그 노선 기준으로 버퍼 거리를 주고 가져오기»).
    좌표계 = .prj → 없으면 값이 경위도 꼴이면 4326 · 아니면 창에서 고른 좌표계. 떨어진 노선이 여러 덩어리면 가장 넓은 것 하나 (범위는 다각형 하나라서).
    → {poly: [[위도, 경도]…], lines: [[[위도, 경도]…]…] (화면에 그릴 노선), len_m, parts, crs}"""
    import pyproj
    from shapely.geometry import LineString
    from shapely.ops import unary_union
    from . import shp as SHP
    buffer_m = float(buffer_m)
    if not (5.0 <= buffer_m <= 2000.0):
        raise ValueError('버퍼 거리 = 5 ~ 2000 m')
    rows = SHP.read_shp_lines(path)
    L = [np.array([[q[0], q[1]] for q in pts], float) for _, pts in rows if len(pts) >= 2]
    if not L:
        raise ValueError('선이 없는 SHP (노선 = 선 SHP)')
    A = np.vstack(L)
    c = SHP.prj_crs(path)
    src = c if c is not None else ('EPSG:4326' if (np.abs(A[:, 0]) <= 180).all() and (np.abs(A[:, 1]) <= 90).all() else crs_hint)
    work = 'EPSG:5186'                                        # 버퍼는 m 좌표에서
    f = pyproj.Transformer.from_crs(src, work, always_xy=True)
    b = pyproj.Transformer.from_crs(work, 'EPSG:4326', always_xy=True)
    G = []
    for P in L:
        x, y = f.transform(P[:, 0], P[:, 1])
        Q = np.stack([np.asarray(x, float), np.asarray(y, float)], 1)
        if np.isfinite(Q).all():
            G.append(LineString(Q))
    if not G:
        raise ValueError('좌표 변환 실패 (좌표계 확인)')
    U = unary_union(G)
    B = U.buffer(buffer_m, quad_segs=6).simplify(max(0.5, buffer_m * 0.02))
    parts = list(B.geoms) if B.geom_type == 'MultiPolygon' else [B]
    big = max(parts, key=lambda g: g.area)
    R = np.array(big.exterior.coords, float)[:-1]
    lon, lat = b.transform(R[:, 0], R[:, 1])
    if not (np.isfinite(lat).all() and 32 < float(np.mean(lat)) < 39.5 and 123 < float(np.mean(lon)) < 132.5):
        raise ValueError('노선이 우리나라 밖 (좌표계 확인)')
    lines = []
    for g in G:
        q = np.array(g.simplify(1.0).coords, float)
        lo, la = b.transform(q[:, 0], q[:, 1])
        lines.append([[round(float(a), 7), round(float(o), 7)] for a, o in zip(la, lo)])
    return {'poly': [[round(float(a), 7), round(float(o), 7)] for a, o in zip(lat, lon)], 'lines': lines, 'len_m': float(U.length), 'parts': len(parts),
            'crs': (src.to_string() if hasattr(src, 'to_string') else str(src))}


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
    lv = sorted({float(a[0, 2]) for a in L})
    gap = min((b2 - a2 for a2, b2 in zip(lv, lv[1:])), default=0.0)
    span = max(bbox[2] - bbox[0], bbox[3] - bbox[1]) + 2 * m
    off = np.zeros((0, 3))
    S = np.asarray(S, float).reshape(-1, 3) if len(S) else np.zeros((0, 3))
    if len(S) and len(pts) >= 50:
        # ★[JACK 1221 영상 «도로가 불쑥 솟았고» · 실측: 고가도로 위에 찍힌 표고점이 땅보다 20 ~ 27 m 높음] 표고점 가운데 등고선 땅과 크게 다른 것 = 다리 · 구조물 위의 점
        #   → 땅에는 넣지 않고 따로 돌려줌 (도로 높이의 근거 — roadfurn.plan_bridges 가 다리 높이 · 범위를 정하는 데 씀)
        d0 = GridDem(pts, cell=max(5.0, span / 1500.0), sigma=sigma)
        dz = S[:, 2] - d0(S[:, 0], S[:, 1])
        bad = np.isfinite(dz) & (np.abs(dz) > max(6.0, 1.2 * gap))
        off, S = S[bad], S[~bad]
    if len(S):
        pts = np.vstack([pts, S])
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
    return f, {'contours': len(L), 'interval': round(gap, 2), 'spots': int(len(S)), 'margin': m, 'off': off, 'spots_all': np.vstack([S, off]) if len(off) else S}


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
def build(out, poly_ll, title, crs='EPSG:5186', tex='sat', roads=True, bldg=True, trees=True, furn=True, opts=None, say=_say, step=_step):
    """지도 기반 3D 프로젝트 폴더 (out) 를 만듦 → mapping.js 내용 (dict)."""
    from PIL import Image
    from .mapping import CRS_CHOICES, copy_viewer
    if crs not in CRS_CHOICES:
        raise ValueError('좌표계 %s 는 고를 수 없음' % crs)
    X, area = poly_to_crs(poly_ll, crs)
    check_range(X, area)
    b = (float(X[:, 0].min()), float(X[:, 1].min()), float(X[:, 0].max()), float(X[:, 1].max()))
    o = dict(cell=0, sigma=20, zoom=19, smooth=20, margin=6, crossfall=0.02, floor_h=3.5, no_floor=0, tree_den=1.0, bldg_ai=1, f_bridge=1, f_sign=1, f_mark=1, grass=1, sat_ai=1, f_portal=0, river=1, river_depth=2.5, lots=1, fine_prof=1, lay_polys=0, membrane=1, channels=1)   # 세부 옵션 (처음 화면 카드 «⋯»)
    o.update({k: float(v) for k, v in (opts or {}).items() if k in o})
    cell = float(o['cell']) if o['cell'] in (1, 2, 5, 10) and area / o['cell'] ** 2 <= 2.5e6 else grid_cell(area)
    say('3D 설계 · 지도 기반 · 범위 %.0f × %.0f m (%.2f km²) · 격자 %.0f m · %s' % (b[2] - b[0], b[3] - b[1], area / 1e6, cell, crs))
    ai_ok, cuda_ok = False, False
    try:
        from . import ai_budae as _AB
        _st = _AB.status(); ai_ok, cuda_ok = bool(_st.get('ready')), bool(_st.get('cuda'))
    except Exception:                                    # noqa: BLE001
        pass
    est, nt_est = estimate(area, b[2] - b[0], b[3] - b[1], dict(roads=roads, sat=tex == 'sat', furn=furn, bldg=bldg, bldg_ai=o['bldg_ai'], trees=trees, sat_ai=o['sat_ai']), ai_ok, cuda_ok)
    prog = Prog(est)
    if step is _step:                                     # 명령줄 · 앱에서 돌 때 = 시간에 맞춘 막대 + 남은 초
        step = prog.emit
        from . import mapextras as _MX, roadfurn as _RF
        _MX.EMIT = prog.emit; _RF.EMIT = prog.emit
    step(3, '지형 받기')
    t0 = time.time()
    f, info = terrain_db(b, crs, sigma=min(60.0, max(0.0, o['sigma'])))
    say('  지형 = 사내 지형 DB · 등고선 %d줄 (간격 %s m) · 표고점 %d개%s · %.1f초' % (info['contours'], info['interval'] or '?', info['spots'], (' (구조물 위 %d개는 땅에서 뺌)' % len(info['off'])) if len(info['off']) else '', time.time() - t0))
    # 격자 = 조각 경계에 맞춤 (조각끼리 꼭짓점이 같게) · 범위보다 한 칸 넉넉히
    gx0 = math.floor(b[0] / cell) * cell; gy0 = math.floor(b[1] / cell) * cell
    nx = int(math.ceil((b[2] - gx0) / cell)) + 1; ny = int(math.ceil((b[3] - gy0) / cell)) + 1
    xs = gx0 + np.arange(nx) * cell; ys = gy0 + np.arange(ny) * cell
    GE, GN = np.meshgrid(xs, ys)
    Z = f(GE, GN).astype(np.float64)
    if not np.isfinite(Z).all():
        raise RuntimeError('지형 높이를 못 구함')
    # 하천 (JACK 1221 «하천이 있는데 전부 평평해 — 하천 경계도 가져와 3D 지표면에») — 하천 면 자료로 물길을 새김 (도로 다듬기 앞: 하천을 건너는 길은 그 뒤에 다시 다듬어짐)
    vinfo, rv, rv_rings = None, [], []
    lot = {'n': 0, 'M': None, 'C': None, 'X': None, 'R': None, 'br': 0, 'mb': [], 'small': [], 'rp': [], 'st': [], 'tn': [], 'brs': [], 'BR': None, 'chans': [], 'CH': None}      # 지적 물길 (구거 · 하천 필지) · M = 필지 칸 · C = 도로 밑 틈을 이은 칸 · X = 다리 밑으로 이어 깎을 칸

    def carve(Z_, keep=None):                             # 하천 물길 새기기 (keep = 깎지 않을 칸 — 다리를 안 세우는 설정일 때 도로 자리)
        from . import mapextras as MXr2
        Zc, rings_ = Z_, rv_rings
        if lot['st'] and lot['brs'] and o.get('channels', 1):      # ★[JACK 1222 «1번 2번 같이 만들어 줘»] 다리가 걸린 물길 = 하천중심선 + 다리 폭으로 먼저 새김 (mapextras.stream_channels)
            try:
                chans = MXr2.stream_channels(lot['st'], lot['brs'])
                if chans:
                    ko = None if lot['R'] is None else (lot['R'] if lot['BR'] is None else (lot['R'] & ~lot['BR']))      # 도로 자리는 안 깎음 (다리 자리는 깎음)
                    if keep is not None:
                        ko = keep if ko is None else (ko | keep)
                    Zc, CHm = MXr2.carve_channels(Z_, gx0, gy0, cell, chans, ko)
                    lot['chans'], lot['CH'] = chans, CHm
                    # 그 물길이 지나는 하천 면 (하천망) 은 따로 새기지 않음 — 넓고 치우친 면이 다리에서 벗어난 자리에 또 하나의 물길을 만들던 것
                    rings_ = [R_ for R_ in rv_rings if not (MXr2.raster_polys([R_], gx0, gy0, cell, Z_.shape) & CHm).any()]
                    say('  물길 (하천중심선 + 다리 %d곳) = %d줄 · %.0f ㎡ · 깊이 %.1f ~ %.1f m (어림 · 다리 편집의 형하고로 고침)%s' % (
                        sum(len(c_['at']) for c_ in chans), len(chans), CHm.sum() * cell * cell, min(float(c_['D'].max()) for c_ in chans), max(float(c_['D'].max()) for c_ in chans),
                        (' · 하천망 면 %d개는 뺌' % (len(rv_rings) - len(rings_))) if len(rings_) < len(rv_rings) else ''))
            except Exception as exc:                     # noqa: BLE001
                say('  ⚠ 물길 (하천중심선) 못 새김 (%s)' % (str(exc)[:70] or type(exc).__name__))
                Zc, rings_ = Z_, rv_rings
        Zn, ra, rd = MXr2.carve_rivers(Zc, gx0, gy0, cell, rings_, depth=min(6.0, max(0.5, float(o.get('river_depth', 2.5)))))
        if keep is not None:
            Zn = np.where(keep, Z_, Zn)
        if rv_rings:
            say('  하천 = %d면 (%s) · 물길 %.0f ㎡ · 가장 깊이 %.1f m 낮춤' % (len(rv), ' · '.join(sorted({q[1] for q in rv if q[1]})[:6]) or '이름 없음', ra, rd))
        vi = {'n': len(rv), 'area_m2': round(ra), 'max_depth': round(rd, 2), 'names': sorted({q[1] for q in rv if q[1]})[:6]}
        if lot['M'] is not None:                          # 작은 물길 (지적 구거 · 하천 필지): 얕게 (큰 하천 깊이의 반 · 1.5 m 까지) · 하천 면과 겹치는 칸은 다시 안 깎음
            LM = lot['M'] if lot['R'] is None else (lot['M'] & ~lot['R'])      # 도로 자리는 안 깎음 (다리 없는 건넘 = 관 · 암거 · 도로가 꺼지지 않게)
            if lot['X'] is not None:
                LM = LM | lot['X']                            # 작은 다리 밑은 이어 깎음
            if keep is not None:
                LM = LM & ~keep
            rm = MXr2.raster_polys(rv_rings, gx0, gy0, cell, Z_.shape) if rv_rings else None
            if lot['CH'] is not None:                     # 물길 (하천중심선 + 다리) 로 이미 새긴 칸은 또 깎지 않음 (재 본 것 1222: 다리 밑만 1.4 m 더 파임 = 두 번 깎임)
                import cv2 as _cv
                chg_ = _cv.dilate(lot['CH'].astype(np.uint8), np.ones((5, 5), np.uint8)) > 0
                LM = LM & ~chg_; rm = chg_ if rm is None else (rm | chg_)
            Zn, la, ld = MXr2.carve_rivers(Zn, gx0, gy0, cell, [], depth=min(1.5, max(0.5, float(o.get('river_depth', 2.5)) / 2)), mask=LM, skip=rm)
            say('  작은 물길 (지적 구거 · 하천 %d필지) = %.0f ㎡ · 가장 깊이 %.1f m 낮춤' % (lot['n'], la, ld))
            vi.update({'lots': lot['n'], 'lots_m2': round(la), 'lots_depth': round(ld, 2)})
        if lot['st']:                                     # 하천중심선 (수치지형도): 아직 안 새긴 곳에 좁은 도랑 (폭 3 m · 깊이 0.8 m 까지) · 도로 자리는 안 깎음
            bands_ = [np.vstack([P_ + RFx_n(P_) * 1.5, (P_ - RFx_n(P_) * 1.5)[::-1]]) for P_ in lot['st'] if len(P_) >= 2]
            SM = MXr2.raster_polys(bands_, gx0, gy0, cell, Z_.shape, grow=0.5)
            done_ = (Zn < Z_ - 0.05)                      # 하천 면 · 지적 물길로 이미 낮춘 칸
            SM &= ~done_
            if lot['R'] is not None:
                SM &= ~lot['R'] if lot['X'] is None else ~(lot['R'] & ~lot['X'])
            if keep is not None:
                SM &= ~keep
            if SM.any():
                Zn, sa, sd = MXr2.carve_rivers(Zn, gx0, gy0, cell, [], depth=0.8, mask=SM, skip=done_)
                say('  도랑 (수치지형도 하천중심선 %d줄) = %.0f ㎡ · 가장 깊이 %.1f m 낮춤' % (len(lot['st']), sa, sd))
                vi.update({'streams': len(lot['st']), 'streams_m2': round(sa)})
        return Zn, vi
    def RFx_n(seg):                                       # 선의 왼쪽 법선 (점마다)
        t_ = np.gradient(seg, axis=0); t_ = t_ / np.maximum(np.hypot(t_[:, 0], t_[:, 1]), 1e-9)[:, None]
        return np.stack([-t_[:, 1], t_[:, 0]], 1)
    from . import mapextras as MX0
    if o.get('river', 1):
        try:
            from . import mapextras as MXr
            from .keys import vworld_key as _vk
            t0 = time.time()
            rv = MXr.fetch_rivers(_vk()[0], crs, (b[0] - 20, b[1] - 20, b[2] + 20, b[3] + 20))
            if rv:
                rv_rings = [q[0] for q in rv]
            else:
                say('  하천 = 이 범위에 하천 면 자료 없음')
        except Exception as ex:                          # noqa: BLE001
            say('  ⚠ 하천 못 넣음 (%s)' % (str(ex)[:70] or type(ex).__name__))
        try:                                             # ★[JACK 1222 «수치지도에서도 교량인지 확인이 안 되나»] 작은 다리 = 사내 지형 DB 의 수치지형도 교량 (교통링크 · BTI 에 없는 농로 · 마을길 다리)
            from .terrain import map_bridges_from_db
            lot['mb'] = map_bridges_from_db((b[0] - 20, b[1] - 20, b[2] + 20, b[3] + 20), int(str(crs).split(':')[-1]))
        except Exception as ex:                          # noqa: BLE001
            say('  수치지형도 교량 못 읽음 (%s) → 교통링크 · 제원의 다리만' % (str(ex)[:60] or type(ex).__name__))
        try:                                             # ★[JACK 1222 «수치지형도 도로경계랑 하천중심선, 터널도 써 줘»]
            from .terrain import map_extras_from_db
            mx_ = map_extras_from_db((b[0] - 20, b[1] - 20, b[2] + 20, b[3] + 20), int(str(crs).split(':')[-1]))
            lot.update({'rp': mx_['roads'], 'st': mx_['streams'], 'tn': mx_['tunnels']})
            say('  수치지형도 = 도로경계 %d면 · 하천중심선 %d줄 · 터널 %d면 · 교량 %d면' % (len(lot['rp']), len(lot['st']), len(lot['tn']), len(lot['mb'])))
        except Exception as ex:                          # noqa: BLE001
            say('  수치지형도 도로경계 · 하천중심선 · 터널 못 읽음 (%s)' % (str(ex)[:60] or type(ex).__name__))
        if o.get('lots', 1):                             # 작은 물길 (지적 구거 · 하천 필지) = 물길만 새김 · 다리는 수치지형도 교량으로 (지적으로 다리를 찾으면 골짜기 길 · 고속도로 밑 도랑까지 잡힘 — 1222 시험)
            try:                                             # ★[JACK 1222 «작은 다리 · 하천 둑의 다리가 안 만들어졌어»] 하천망에 없는 소하천 · 도랑 = 지적 지목 (구거 · 하천)
                from . import mapextras as MXl
                from .keys import vworld_key as _vk2
                wl = MXl.fetch_waterlots(_vk2()[0], crs, (b[0] - 20, b[1] - 20, b[2] + 20, b[3] + 20))
                if wl:
                    LM0 = MXl.raster_polys([q[0] for q in wl], gx0, gy0, cell, Z.shape)
                    if LM0.any():
                        lot.update({'n': len(wl), 'M': LM0, 'C': MXl.close_mask(LM0, cell)})
            except Exception as ex:                          # noqa: BLE001
                say('  ⚠ 작은 물길 (지적) 못 받음 (%s)' % (str(ex)[:70] or type(ex).__name__))
    # 도로 다듬기 (JACK 1221 · 부지정지 · 관로 애드인의 VWorld 도로 다듬기 · roadview/roadsmooth.py) — 못 받으면 알리고 그대로
    rinfo, rmask, cen, lnk, ltyp, xb, planned, prof = None, None, None, [], [], (0, 0), [], {}
    if roads or furn:
        step(6, '도로 다듬기')
        try:
            from . import roadsmooth
            from .keys import vworld_key
            t0 = time.time()
            cen, lnk, ltyp = roadsmooth.fetch(vworld_key()[0], crs, (b[0] - 30, b[1] - 30, b[2] + 30, b[3] + 30))
            if rv_rings or lot['M'] is not None or lot['mb'] or lot['st']:
                try:                                     # 이 덩어리가 틀어져도 도로 다듬기 · 다리 찾기는 계속 (검토 M5)
                    # ★[JACK 1221 스샷 «도로 경계가 들어갔을 텐데 왜 도로가 무너졌지 · 교량이 빠진 곳이 있어»] 하천 물길을 새기면 하천을 건너는 도로 밑까지 파임 (자료에 «교량» 표시가 없는 작은 다리)
                    #   → 도로 중심선이 하천 면을 건너는 곳마다 «교량» 으로 더함 (상판이 서고 그 밑으로 물길) · 다리를 안 세우는 설정이면 도로 자리는 안 깎음
                    from . import roadfurn as RFx
                    br = [RFx._resample(np.asarray(P_, float), 3.0)[0] for P_, ty_ in zip(lnk, ltyp) if ty_ in ('교량', '고가도로') and len(P_) >= 2]   # 3 m 마다 (긴 다리는 꼭짓점이 드물어 «가까운 다리» 검사가 샜음 · 1222)
                    nx_ = 0
                    band = np.zeros(Z.shape, bool)
                    for c_ in cen:
                        if len(c_['pts']) < 2:
                            continue
                        Qr = RFx._resample(c_['pts'], 2.0)[0]
                        inr = np.zeros(len(Qr), bool)
                        for R_ in rv_rings:
                            if Qr[:, 0].max() < R_[:, 0].min() or Qr[:, 0].min() > R_[:, 0].max() or Qr[:, 1].max() < R_[:, 1].min() or Qr[:, 1].min() > R_[:, 1].max():
                                continue
                            inr |= in_poly(R_, Qr[:, 0], Qr[:, 1])
                        i_ = 0
                        while i_ < len(Qr):
                            if not inr[i_]:
                                i_ += 1; continue
                            j_ = i_
                            while j_ + 1 < len(Qr) and inr[j_ + 1]:
                                j_ += 1
                            L_ = (j_ - i_) * 2.0
                            if 3.0 <= L_ <= 400.0 and i_ > 0 and j_ < len(Qr) - 1:       # 양쪽 둑이 있는 건넘만 (하천을 따라 가는 길 · 끝이 물속인 선은 뺌)
                                seg = Qr[max(0, i_ - 4):min(len(Qr), j_ + 5)]         # 둑 밖 8 m 까지
                                mid = seg[len(seg) // 2]
                                if not any(np.hypot(B_[:, 0] - mid[0], B_[:, 1] - mid[1]).min() < 15.0 for B_ in br):
                                    if furn and o['f_bridge']:
                                        lnk.append(seg.copy()); ltyp.append('교량'); br.append(seg); nx_ += 1
                                    else:
                                        band |= MX0.raster_polys([np.vstack([seg + RFx_n(seg) * (c_['w'] / 2 + 2), (seg - RFx_n(seg) * (c_['w'] / 2 + 2))[::-1]])], gx0, gy0, cell, Z.shape, grow=1.0)
                            i_ = j_ + 1
                    if lot['C'] is not None and o.get('lot_bridges', 0):   # (끔) 작은 물길 건넘: 틈을 이은 칸 위를 1 m 마다 · 4 ~ 30 m (물길을 따라 가는 길 = 길어서 빠짐 · 4 m 안 도랑 = 관 · 암거로 보고 그대로)
                        LX = np.zeros(Z.shape, bool)
                        for c_ in cen:
                            if len(c_['pts']) < 2 or c_['w'] >= 12.0:    # 넓은 길 (고속도로 · 4차로) 은 뺌: 그런 길의 다리는 교통링크 · BTI 에 있고, 흙쌓기 밑 도랑은 관 · 암거
                                continue
                            Qr = RFx._resample(c_['pts'], 1.0)[0]
                            ix_ = np.clip(np.round((Qr[:, 0] - gx0) / cell).astype(int), 0, Z.shape[1] - 1); iy_ = np.clip(np.round((Qr[:, 1] - gy0) / cell).astype(int), 0, Z.shape[0] - 1)
                            inr = lot['C'][iy_, ix_]
                            i_ = 0
                            while i_ < len(Qr):
                                if not inr[i_]:
                                    i_ += 1; continue
                                j_ = i_
                                while j_ + 1 < len(Qr) and inr[j_ + 1]:
                                    j_ += 1
                                L_ = float(j_ - i_)
                                if 4.0 <= L_ <= 30.0 and i_ > 0 and j_ < len(Qr) - 1:
                                    seg = Qr[max(0, i_ - 6):min(len(Qr), j_ + 7)]         # 둑 밖 6 m 까지
                                    mid = Qr[(i_ + j_) // 2]
                                    # 건너는 각도 (1222 시험: 골짜기 길처럼 물길을 따라 비스듬히 가는 길에 다리가 섬): 둘레 25 m 물길 칸의 긴 방향과 길 방향이 45° 안으로 나란하면 뺌
                                    cx_, cy_ = int(round((mid[0] - gx0) / cell)), int(round((mid[1] - gy0) / cell)); rr_ = int(round(25.0 / cell))
                                    wy_, wx_ = np.nonzero(lot['M'][max(0, cy_ - rr_):cy_ + rr_ + 1, max(0, cx_ - rr_):cx_ + rr_ + 1])
                                    along = False
                                    if len(wx_) >= 12:
                                        ev_, vec_ = np.linalg.eigh(np.cov(np.vstack([wx_, wy_]).astype(float)))
                                        td_ = Qr[j_] - Qr[i_]; td_ = td_ / max(float(np.hypot(td_[0], td_[1])), 1e-9)
                                        along = ev_[1] > 2.0 * max(ev_[0], 1e-9) and abs(float(vec_[:, 1] @ td_)) > 0.707
                                    if not along and not any(np.hypot(B_[:, 0] - mid[0], B_[:, 1] - mid[1]).min() < 15.0 for B_ in br):
                                        run = Qr[max(0, i_ - 1):j_ + 2]
                                        lot.setdefault('at', []).append([round(float(mid[0]), 1), round(float(mid[1]), 1), round(L_, 1)])
                                        bp = [np.vstack([run + RFx_n(run) * (c_['w'] / 2 + 3), (run - RFx_n(run) * (c_['w'] / 2 + 3))[::-1]])]
                                        if furn and o['f_bridge']:
                                            lnk.append(seg.copy()); ltyp.append('교량'); br.append(seg); lot['br'] += 1
                                            LX |= MX0.raster_polys(bp, gx0, gy0, cell, Z.shape, grow=1.0) & lot['C']      # 다리 밑 = 물길을 이어 깎음
                                        else:
                                            band |= MX0.raster_polys(bp, gx0, gy0, cell, Z.shape, grow=1.0)
                                i_ = j_ + 1
                        lot['X'] = LX if LX.any() else None
                    # 수치지형도 작은 다리 (이미 «교량» 링크가 있는 곳 · 하천 건넘으로 더한 곳은 뺌): 축을 따라 «교량» 으로 · 그 밑 물길은 이어 깎음
                    for m_ in lot['mb']:
                        a_, b_ = np.asarray(m_['a'], float), np.asarray(m_['b'], float)
                        if not (6.0 <= m_['len'] <= 120.0 and 2.0 <= m_['w'] <= 30.0) or float(np.hypot(*(b_ - a_))) < 5.0:
                            continue
                        mid = (a_ + b_) / 2
                        if not in_poly(X, np.array([mid[0]]), np.array([mid[1]]))[0] or any(np.hypot(B_[:, 0] - mid[0], B_[:, 1] - mid[1]).min() < max(15.0, m_['len'] * 0.6) for B_ in br):
                            continue
                        lot['small'].append({'a': a_, 'b': b_, 'w': float(m_['w']), 'name': m_['name']})
                        br.append(RFx._resample(np.array([a_, b_]), 3.0)[0])
                    lot['brs'] = [(B_, float(np.hypot(*np.diff(B_, axis=0).T).sum())) for B_ in br if len(B_) >= 2]      # 다리 전부 (자료 링크 · 하천 건넘 · 수치지형도 작은 다리) = 물길 폭 · 자리의 기준
                    if lot['brs']:
                        lot['BR'] = MX0.raster_polys([np.vstack([B_ + RFx_n(B_) * 8.0, (B_ - RFx_n(B_) * 8.0)[::-1]]) for B_, _ in lot['brs']], gx0, gy0, cell, Z.shape, grow=1.0)
                    if (lot['M'] is not None or lot['st']) and cen:
                        lot['R'] = MX0.raster_polys([np.vstack([q_ + RFx_n(q_) * (c_['w'] / 2 + 2), (q_ - RFx_n(q_) * (c_['w'] / 2 + 2))[::-1]]) for c_ in cen if len(c_['pts']) >= 2 for q_ in [np.asarray(c_['pts'], float)]], gx0, gy0, cell, Z.shape, grow=1.0)
                    if lot['C'] is not None and lot['small'] and furn and o['f_bridge']:
                        bp_ = []
                        for m_ in lot['small']:
                            sg_ = np.array([m_['a'], m_['b']]); n_ = RFx_n(sg_)
                            bp_.append(np.vstack([sg_ + n_ * (m_['w'] / 2 + 2), (sg_ - n_ * (m_['w'] / 2 + 2))[::-1]]))
                        LX = MX0.raster_polys(bp_, gx0, gy0, cell, Z.shape, grow=1.0) & lot['C']
                        lot['X'] = LX if LX.any() else None
                    Z, vinfo = carve(Z, band if band.any() else None)
                    if nx_ or lot['br']:
                        vinfo['bridges'] = nx_ + lot['br']
                        say('  하천을 건너는 도로 = 다리 %d곳 더함 (자료에 교량 표시가 없던 곳 · 작은 물길 %d곳)' % (nx_ + lot['br'], lot['br']))
                    if lot.get('at'):
                        vinfo['lot_bridges'] = lot['at']
                    lot['M'] = None; lot['st'] = []
                    rv_rings = []
                except Exception as ex:                  # noqa: BLE001
                    say('  ⚠ 하천 건넘 다리 못 넣음 (%s)' % (str(ex)[:60] or type(ex).__name__))
            xb = (0, 0)
            if furn and o['f_bridge']:                       # 링크에 표시 없는 다리 (제원 좌표 · 골짜기 건넘) → «교량» 링크로 더함: 다듬기에서 빠지고 상판이 세워짐
                try:
                    from . import roadfurn as RF0

                    def ground0(E, N):                        # 다듬기 전 땅 (격자 겹선형)
                        fx, fy = (np.asarray(E, float) - gx0) / cell, (np.asarray(N, float) - gy0) / cell
                        ix = np.clip(np.floor(fx).astype(int), 0, nx - 2); iy = np.clip(np.floor(fy).astype(int), 0, ny - 2)
                        tx, ty = np.clip(fx - ix, 0, 1), np.clip(fy - iy, 0, 1)
                        return (Z[iy, ix] * (1 - tx) + Z[iy, ix + 1] * tx) * (1 - ty) + (Z[iy + 1, ix] * (1 - tx) + Z[iy + 1, ix + 1] * tx) * ty
                    prof = RF0.road_profiles(cen, lnk, ltyp, info.get('spots_all'), say, ground0)
                    planned = RF0.plan_bridges(cen, lnk, ltyp, ground0, info.get('spots_all'), crs, b, say, prof)
                    if prof:                                  # 도로 종단대로 앞뒤 도로를 깎고 쌓음 (다리와 이어지고 · 터널 입구까지 파임)
                        Z, gmx, gln = RF0.grade_profiles(Z, gx0, gy0, cell, prof, [q['path'] for q in planned])
                        say('  도로 종단 = 표고점으로 잡은 도로 %d줄 · 깎기 · 쌓기 %.0f m (가장 크게 %.1f m)' % (len(prof), gln, gmx))
                    for m_ in lot['small']:                    # 수치지형도 작은 다리: 높이 = 양 끝 (2 m 밖) 땅을 곧게 이음 → 도로와 같은 높이
                        a_, b_ = m_['a'], m_['b']; d_ = (b_ - a_) / max(float(np.hypot(*(b_ - a_))), 1e-9)
                        Qs = RF0._resample(np.array([a_, b_]), 5.0)[0]
                        za_, zb_ = float(ground0(*(a_ - d_ * 2.0))), float(ground0(*(b_ + d_ * 2.0)))
                        planned.append({'path': Qs, 'z': np.linspace(za_, zb_, len(Qs)), 'w': m_['w'], 'src': 'map', 'small': True, 'name': m_.get('name') or ''})
                    if lot['small']:
                        say('  수치지형도 작은 다리 = %d곳 (교통링크 · 제원에 없던 다리 · 폭 %s m)' % (len(lot['small']), ' · '.join('%.1f' % m_['w'] for m_ in lot['small'][:8])))
                    ex = [q['path'] for q in planned]
                    lnk = list(lnk) + ex; ltyp = list(ltyp) + ['교량'] * len(ex)       # 다듬기에서 뺄 범위 = 늘린 다리 전체
                    xb = (sum(1 for q in planned if q['z'] is not None), sum(1 for q in planned if q['src'] == 'bti'))
                except Exception as ex2:                     # noqa: BLE001
                    say('  ⚠ 다리 찾기 못 함 (%s)' % (str(ex2)[:60] or type(ex2).__name__))
            if not roads:
                raise StopIteration
            Z, ri = roadsmooth.apply(Z, gx0, gy0, cell, cen, lnk, margin=min(20.0, max(0.0, o['margin'])), smooth_len=min(100.0, max(4.0, o['smooth'])), crossfall=min(0.05, max(0.0, o['crossfall'])))
            rinfo = {k: (round(v, 2) if isinstance(v, float) else v) for k, v in ri.items() if k != 'mask'}
            rmask = ri['mask']
            say('  도로 다듬기 = 중심선 %d줄 · %.0f m · 가장 크게 %.2f m 옮김 · 둑 · 입체로 뺀 길이 %.0f m · %.1f초' % (ri['roads'], ri['len'], ri['max_shift'], ri['skipped'], time.time() - t0))
        except StopIteration:
            pass
        except Exception as ex:                          # noqa: BLE001
            say('  ⚠ 도로 %s (%s) → 지형 그대로' % ('다듬기 못 함' if roads else '자료 못 받음', str(ex)[:80] or type(ex).__name__))
    if rv_rings or lot['M'] is not None or lot['st']:     # 도로를 안 받았거나 못 받음 = 여기서 물길만 새김
        try:
            Z, vinfo = carve(Z, None if not cen else MX0.raster_polys([np.vstack([q_ + RFx_n(q_) * (c_['w'] / 2 + 2), (q_ - RFx_n(q_) * (c_['w'] / 2 + 2))[::-1]]) for c_ in cen if len(c_['pts']) >= 2 for q_ in [np.asarray(c_['pts'], float)]], gx0, gy0, cell, Z.shape, grow=1.0))      # 다리를 못 세운 경우 = 도로 자리는 안 깎음 (도로가 파이지 않게)
        except Exception as ex:                          # noqa: BLE001
            say('  ⚠ 하천 못 넣음 (%s)' % (str(ex)[:70] or type(ex).__name__))
        rv_rings = []; lot['M'] = None; lot['st'] = []
    # ★[JACK 1222 스샷 «아무 상관없는 곳인데 도로가 파였어 — 다듬기가 들어갔다면 오류가 없어야 · 다리가 드레이프처럼 · 주저앉은 끝에 맞춤»] 도로 마무리 (모든 땅 손질이 끝난 뒤 한 번)
    #   ① 도로 홈 메우기: 중심선을 1 m 마다 따라가며 앞뒤 15 m 안의 둑보다 꺼진 곳 (물길 새김 · 다리로 뺀 구간의 끝 · 등고선 골) 을 둑 높이까지 올림 — 다리 · 터널 자리는 뺌 (재 본 현장: 8곳 · 가장 깊이 3 m)
    #   ② 작은 다리 자리: 상판 높이 = 마무리된 양 끝 도로 높이를 곧게 이음 · 상판 밑 땅은 1.7 m 아래로 낮춤 (상판이 땅에 묻혀 사진이 덮이지 않게)
    try:
        if cen:
            from . import roadfurn as RFz
            from . import mapextras as MXz

            def zat(E, N):
                fx, fy = (np.asarray(E, float) - gx0) / cell, (np.asarray(N, float) - gy0) / cell
                ix = np.clip(np.floor(fx).astype(int), 0, nx - 2); iy = np.clip(np.floor(fy).astype(int), 0, ny - 2)
                tx, ty = np.clip(fx - ix, 0, 1), np.clip(fy - iy, 0, 1)
                return (Z[iy, ix] * (1 - tx) + Z[iy, ix + 1] * tx) * (1 - ty) + (Z[iy + 1, ix] * (1 - tx) + Z[iy + 1, ix + 1] * tx) * ty
            brz = [RFz._resample(np.asarray(P_, float), 3.0)[0] for P_, ty_ in zip(lnk, ltyp) if ty_ in ('교량', '고가도로', '터널', '지하도로') and len(P_) >= 2]
            brz += [RFz._resample(np.asarray(q_['path'], float), 3.0)[0] for q_ in (planned or []) if len(q_['path']) >= 2]
            BZ = np.vstack(brz) if brz else np.zeros((0, 2))
            if o.get('fine_prof', 1):                        # ★[JACK 1222 «도로 종단 먼저 방식으로 좁은 길까지 넓혀 줘»] 표고점 종단이 없는 길 전부: 종단을 먼저 잡고 땅을 맞춤 (roadfurn.fine_profiles)
                try:
                    brs_ = [(np.asarray(q_['path'], float), bool(q_.get('small'))) for q_ in (planned or []) if len(q_['path']) >= 2]
                    brs_ += [(np.asarray(P_, float), False) for P_, ty_ in zip(lnk, ltyp) if ty_ in ('교량', '고가도로') and len(P_) >= 2]
                    tns_ = [np.asarray(P_, float) for P_, ty_ in zip(lnk, ltyp) if ty_ in ('터널', '지하도로') and len(P_) >= 2]
                    pfN, stN = RFz.fine_profiles(cen, prof, zat, info.get('spots_all'), lot['rp'], brs_, tns_)
                    if pfN:
                        Z2, gmN, _ = RFz.grade_profiles(Z, gx0, gy0, cell, pfN, [RFz._resample(b_[0], 3.0)[0] for b_ in brs_])
                        Z[:] = Z2
                        say('  도로망 종단 = 길 %d줄 · %.0f m · 교차로 %d곳 높이 맞춤 · 도로 위 표고점 %d개 (최대 경사 5 · 8 · 12 %% · 깎기 · 쌓기 가장 크게 %.1f m)' % (stN['roads'], stN['len'], stN['nodes'], stN['spots'], gmN))
                    if False and lot['rp'] and o.get('lay_polys', 0):  # (끔 · 1222 시험: 도로 면 안의 턱 5.0 → 5.3 % 로 나아지지 않음 — 길마다 가까운 종단을 따오는 경계에 새 턱) 도로경계 면 전체를 종단 높이로 (띠 밖이던 교차로 · 넓어지는 곳까지)
                        Z3, laA, laB = RFz.lay_polys(Z, gx0, gy0, cell, list(pfN.values()) + list((prof or {}).values()), lot['rp'], [RFz._resample(b_[0], 3.0)[0] for b_ in brs_])
                        Z[:] = Z3
                        say('  도로경계 면 = %.0f ㎡ 를 종단 높이로 깖 (그중 새로 고쳐진 넓이 %.0f ㎡)' % (laA, laB))
                except Exception as exf:                 # noqa: BLE001
                    say('  ⚠ 좁은 길 종단 못 맞춤 (%s)' % (str(exf)[:70] or type(exf).__name__))
            if lot['rp'] and o.get('membrane', 1):         # ★[JACK 1222 «도로 면의 13 % 는 다듬기가 안 닿는 문제 모두 해결»] 도로경계 면 전체를 매끈하게 (중심선 높이는 그대로 · 그 사이 · 넓어지는 곳 · 중심선 없는 면)
                try:
                    pfs_ = list((prof or {}).values()) + list((locals().get('pfN') or {}).values())
                    Z4, mA, mB, mC = RFz.membrane(Z, gx0, gy0, cell, pfs_, lot['rp'], brz, [RFz._resample(np.asarray(P_, float), 3.0)[0] for P_, ty_ in zip(lnk, ltyp) if ty_ in ('터널', '지하도로') and len(P_) >= 2])
                    Z[:] = Z4
                    say('  도로 면 고르기 = %.0f ㎡ (그중 띠 밖이던 곳 · 중심선 없는 면 %.0f ㎡ · 가장 크게 %.1f m 고침)' % (mA, mB, mC))
                except Exception as exm:                 # noqa: BLE001
                    say('  ⚠ 도로 면 고르기 못 함 (%s)' % (str(exm)[:70] or type(exm).__name__))
            for pb_ in (planned or []):
                if not pb_.get('small') or len(pb_['path']) < 2:
                    continue
                a_, b_ = np.asarray(pb_['path'][0], float), np.asarray(pb_['path'][-1], float)
                L_ = float(np.hypot(*(b_ - a_)))
                if L_ < 4.0:
                    continue
                d_ = (b_ - a_) / L_; n_ = np.array([-d_[1], d_[0]])
                # ★[JACK 1222 «도로 다듬기 안 먹는 거 파악하고 수정 — 제일 중요» · 재 본 것: 다리 b4 상판이 도로보다 2.2 ~ 2.6 m · b5 한쪽이 1.9 m 떠 있음]
                #   상판 높이를 다리 테두리 끝의 땅 (도로 옆 둑 · 비탈에 걸림) 에서 읽고, 양 끝이 다르면 높은 쪽으로 평평하게 한 탓 → 이제 = 그 다리가 놓인 도로 종단 높이 그대로
                Bp_ = RFz._resample(np.array([a_, b_]), 1.0)[0]
                host, hov = None, 0                       # 이 다리가 놓인 길 = 다리와 가장 길게 겹치는 중심선 (3 m 안) — 끝점에서 가장 가까운 선을 고르면 교차로에서 다른 길을 집음
                for c2_ in cen:
                    if len(c2_['pts']) < 2:
                        continue
                    Q2_ = RFz._resample(c2_['pts'], 1.0)[0]
                    ov_ = int((np.hypot(Bp_[:, None, 0] - Q2_[None, :, 0], Bp_[:, None, 1] - Q2_[None, :, 1]).min(1) < max(3.0, float(pb_['w']) / 2 + 1.5)).sum())
                    if ov_ > hov:
                        host, hov = Q2_, ov_

                def road_z(q_, u_):
                    if host is None or hov < max(3, len(Bp_) // 3):
                        return float(zat(*(q_ + u_ * 2.0)))
                    j_ = int(np.hypot(host[:, 0] - q_[0], host[:, 1] - q_[1]).argmin())
                    # 다리 «밖» 3 m 의 중심선 점 (재 본 것 1222: 중심선이 다리 끝에서 끝나면 안쪽 3 m = 물길 바닥을 읽어 상판 한쪽이 71.5 · 그 끝 밖 땅은 76.3)
                    for k_ in (min(j_ + 3, len(host) - 1), max(j_ - 3, 0)):
                        if float((host[k_] - q_) @ u_) > 1.0:
                            return float(zat(host[k_][0], host[k_][1]))
                    return float(zat(*(q_ + u_ * 2.0)))
                za_, zb_ = road_z(a_, -d_), road_z(b_, d_)
                pb_['z'] = np.linspace(za_, zb_, len(pb_['path']))
                hw_ = float(pb_['w']) / 2 + 1.5
                P0, P1 = a_ + d_ * 1.2, b_ - d_ * 1.2
                Mb = MXz.raster_polys([np.array([P0 + n_ * hw_, P1 + n_ * hw_, P1 - n_ * hw_, P0 - n_ * hw_])], gx0, gy0, cell, Z.shape)
                if Mb.any():
                    # ★[JACK 1222 스샷 «다리 부분 아래만 쑥 파이게 — 하천 부분 높이가 제대로 반영이 안 된 것 같아» · 재 본 것: 물길 방향 75.5 → 다리 밑 73.3 → 75.1] 상판 밑을 무조건 1.7 m 낮추던 것 → 양옆 (상류 · 하류 · 상판 가장자리 밖 1.5 m) 의 땅 높이를 가로로 이어 줌 (옆 물길이 얕으면 얕게 · 깊으면 깊게) · 상판에 묻히지만 않게 (상판 − 0.3 아래)
                    al_ = np.clip(((GE - a_[0]) * d_[0] + (GN - a_[1]) * d_[1]) / L_, 0, 1)
                    lt_ = np.clip(((GE - a_[0]) * n_[0] + (GN - a_[1]) * n_[1] + hw_) / (2 * hw_), 0, 1)
                    cx_, cy_ = a_[0] + d_[0] * al_ * L_, a_[1] + d_[1] * al_ * L_
                    zl_ = zat(cx_ - n_[0] * (hw_ + 1.5), cy_ - n_[1] * (hw_ + 1.5)); zr_ = zat(cx_ + n_[0] * (hw_ + 1.5), cy_ + n_[1] * (hw_ + 1.5))
                    Z[:] = np.where(Mb, np.minimum(np.minimum(Z, zl_ + (zr_ - zl_) * lt_), za_ + (zb_ - za_) * al_ - 0.3), Z)
    except Exception as ex:                              # noqa: BLE001
        say('  ⚠ 도로 마무리 못 함 (%s)' % (str(ex)[:70] or type(ex).__name__))
    keep = in_poly(X, GE[:-1, :-1] + cell / 2, GN[:-1, :-1] + cell / 2)     # 칸 가운데가 범위 안
    if not keep.any():
        raise RuntimeError('범위 안에 지형 칸이 없음')
    zin = Z[:-1, :-1][keep]
    origin = [round((b[0] + b[2]) / 2, 1), round((b[1] + b[3]) / 2, 1), round(float(zin.min()), 1)]
    data = os.path.join(out, 'data'); tdir = os.path.join(data, 'tiles'); work = os.path.join(out, 'work')
    os.makedirs(tdir, exist_ok=True); os.makedirs(os.path.join(out, '결과물'), exist_ok=True)
    try:                                                  # ★[JACK 1222 «보이지는 않지만 도로경계가 데이터로 있어야겠다 — AI 가 자리를 읽을 수가 없대»] 도로 중심선 · 폭 · 도로경계 면을 프로젝트에 (data/roads.js · RV_ROADS · 도면 좌표)
        rj = {'version': 1, 'crs': crs,
              'centers': [{'pts': [[round(float(q_[0]), 2), round(float(q_[1]), 2)] for q_ in c_['pts']], 'w': round(float(c_['w']), 2)} for c_ in (cen or []) if len(c_['pts']) >= 2],
              'polys': [[[round(float(q_[0]), 2), round(float(q_[1]), 2)] for q_ in R_] for R_ in (lot['rp'] or []) if len(R_) >= 3]}
        with open(os.path.join(data, 'roads.js'), 'w', encoding='utf-8') as fp:
            fp.write('window.RV_ROADS = ' + json.dumps(rj, ensure_ascii=False, separators=(',', ':')) + ';\n')
    except Exception as exr:                              # noqa: BLE001
        say('  도로 자료 못 남김 (%s)' % (str(exr)[:60] or type(exr).__name__))
    import shutil as _shu
    for fn in os.listdir(tdir):                           # 앞 판 조각 지움 (폴더가 섞여 있어도 — 검토 H1: 폴더에 os.remove → 오류)
        fp_ = os.path.join(tdir, fn)
        if os.path.isdir(fp_):
            _shu.rmtree(fp_, ignore_errors=True)
        else:
            os.remove(fp_)
    _shu.rmtree(os.path.join(data, '_원본보관'), ignore_errors=True)      # [고친 그림 넣기] 의 원본 보관 = 앞 판 조각 → 새로 만들면 버림 (새 조각 위에 옛 그림이 덮이지 않게)
    ai_fills, ai_roads, foot = None, None, []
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
    sp0 = speed()
    prog.set('tile', len(todo) * sp0['tile'] * (1.0 if sat else 0.35))
    if sat and o['sat_ai'] and ai_ok:
        prog.set('sr', sp0['sr_load'] + len(todo) * (sp0['sr'] if cuda_ok else sp0['sr_cpu']))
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
    binfo = tinfo = finfo = None
    if bldg or trees or furn:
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
        if furn and cen is not None:                      # 도로 시설 (JACK 1221 «교량 · 터널 · 표지판 · 바닥 표지 문구» · roadview/roadfurn.py) — 건물보다 먼저 (노면 표시를 땅 그림에 그려 둠)
            step(92.5, '교량 · 터널 · 표지')
            try:
                from . import roadfurn as RF
                t0 = time.time()
                fopts = {'bridge': o['f_bridge'], 'sign': o['f_sign'], 'mark': o['f_mark'], 'portal': o['f_portal'], 'road_polys': lot['rp'], 'map_tunnels': lot['tn'], 'map_bridges': [{'rings': m_.get('rings') or []} for m_ in lot['mb']]}
                fm, fat, marks, fi, decks = RF.build(lnk, ltyp, cen, ground, inside, origin, crs, b, fopts, say, satf, planned, prof)
                try:                                 # 다리를 나중에 고칠 수 있게 (JACK 1222 · roadview/bridge_edit.py): 입력을 남기고 · 다리 목록을 적음 · 앞 판에서 고친 값은 버림
                    from . import bridge_edit as BE
                    BE.save_inputs(out, {'lnk': lnk, 'ltyp': ltyp, 'cen': cen, 'planned': planned, 'prof': prof, 'origin': origin, 'crs': crs, 'b': b, 'opts': fopts, 'X': X, 'spots': info.get('spots_all')})
                    BE.write_edits(out, {}); BE.write_list(out, fi.get('decks_meta') or [], first=True)
                except Exception as exb:             # noqa: BLE001
                    say('  다리 고치기 자료 못 남김 (%s)' % (str(exb)[:60] or type(exb).__name__))
                import shutil as _sh
                for dfn, dmesh in decks.items():          # 교량 상판 윗면 = 그 자리 위성사진 (원본을 따로 떠 둠 — 땅 그림은 아래에서 다리를 지움)
                    if dmesh is not None:
                        dk = 'x_deck_' + os.path.basename(dfn)
                        _sh.copyfile(dfn, os.path.join(tdir, dk))
                        add_tile(dmesh[0], dmesh[1], 'furn', 'tiles/' + dk, [TEX_PX, TEX_PX])
                ai_fills, ai_roads = fi.pop('fills', {}), fi.pop('under', None)      # 다리 자리 = 프로그램이 그리지 않음 (JACK 1221 «퀄리티가 떨어져 — 그 기능 전부 없애») → 맨 끝에서 «AI 보정 자료» 로 내보냄 (aipack)
                if fm is not None:
                    fsz = fat.save(os.path.join(tdir, 'x_furn.png'))
                    add_tile(fm[0], fm[1], 'furn', 'tiles/x_furn.png', fsz)
                fi['painted'] = RF.paint_marks(satf, marks)
                finfo = {k: v for k, v in fi.items() if k not in ('names', 'fills', 'under', 'decks_meta')}
                say('  도로 시설 = 교량 %d (표고점으로 높이 맞춤 %d · 제원 좌표로 %d) · 터널 %d (제원 짝 %d%s) · 표지판 %d · 안내판 %d · 노면 표시 %d · %.1f초' % (
                    fi['bridges'], xb[0], xb[1], fi['tunnels'], fi['matched'], (' · ' + ', '.join(fi['names'][:4])) if fi['names'] else '', fi['signs'], fi['boards'], fi['painted'], time.time() - t0))
            except Exception as ex:                      # noqa: BLE001
                if os.environ.get('RV_TRACE'):
                    import traceback; traceback.print_exc()
                say('  ⚠ 도로 시설 못 넣음 (%s)' % (str(ex)[:80] or type(ex).__name__))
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
                prog.set('bldg', (sp0['bldg_load'] + len(B) * sp0['bldg']) if (satf and o['bldg_ai'] and ai_ok) else 2.0 + len(B) * sp0['bldg_plain'])
                skins, cache, bk = None, {}, None
                if not satf:                              # 사진이 없으면 넓은 쪽을 남김
                    dinf = {}
                    B, ndup = MX.dedupe_buildings(B, info=dinf)
                    if dinf.get('groups'):
                        say('  겹친 건물 %d묶음 → %d동 뺌 (사진 없음 · 넓은 쪽)' % (dinf['groups'], ndup))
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
                    dinf = {}
                    B, ndup = MX.dedupe_buildings(B, sample, info=dinf)      # 같은 건물이 두 번 든 것 = 위성사진과 맞는 쪽만 남김
                    if dinf.get('groups'):
                        say('  겹친 건물 %d묶음 → %d동 뺌 (사진 대조) · 애매 %d' % (dinf['groups'], ndup, dinf.get('ambig', 0)))
                    kinds, how, snap = None, '어림', 0
                    if o['bldg_ai']:                      # ★ AI 가 위성사진을 직접 봄 (JACK 1221 «로컬형 AI 가 적극적으로 개입해 실사와 비슷하게») — 사진 속 지붕 자리 · 색 · 종류
                        step(93.2, 'AI 가 건물 자리 맞추는 중')
                        res = MX.ai_scene(B, satf, work, say)
                        if res:
                            kinds, how = {i: (v['kind'], v['conf']) for i, v in res.items()}, 'AI'
                            for i, q in enumerate(B):
                                v = res.get(i)
                                if not v or v['iou'] < 0.5 or math.hypot(v['dx'], v['dy']) > 6.5:
                                    continue                # 못 맞춤 = 자료 자리 그대로 · 지붕은 읽은 색으로 칠함
                                if q['floors'] <= 4:        # 낮은 건물 = 건물을 사진 자리로 옮김 (땅에 깔린 사진 속 건물과 겹치게)
                                    q['ring'] = q['ring'] + np.array((v['dx'], v['dy'])); q['tex'] = (0.0, 0.0)
                                else:                       # 높은 건물 = 자리는 자료대로 (사진은 지붕이 기울어 찍힘) · 지붕 그림만 사진 속 지붕에서
                                    q['tex'] = (v['dx'], v['dy'])
                                q['photo'], q['col'] = True, v.get('col')
                                snap += 1
                        else:
                            how = '어림 (AI 엔진 없음)'
                    skins = MX.BuildingSkins(B, sample)
                    skins.pack(B, kinds or MX.guess_kinds(B, skins.cols))
                    cnt = {k: sum(1 for v in skins.kinds.values() if v[0] == k) for k in MX.KINDS}
                    say('  건물 종류 (%s) = %s' % (how, ' · '.join('%s %d' % (MX.KIND_KO[k], n) for k, n in cnt.items() if n)))
                    bk = {'how': 'ai' if kinds else 'guess', 'count': cnt, 'snapped': snap}
                    if kinds:
                        say('  AI 가 사진에 맞춘 건물 = %d / %d동 (자리 · 지붕 색을 사진에서 · 지붕은 그 색으로 그림)' % (snap, len(B)))
                    if os.environ.get('RV_BLDG_DEBUG'):   # 판정 확인용 모음 그림 (개발 때만)
                        for kk in MX.KINDS:
                            L = [i for i, v in skins.kinds.items() if v[0] == kk][:60]
                            sh = Image.new('RGB', (10 * 100, 6 * 100), (30, 30, 30))
                            for n2, i in enumerate(L):
                                q = Image.fromarray(skins.crops[i][0]); q.thumbnail((96, 96)); sh.paste(q, ((n2 % 10) * 100 + 2, (n2 // 10) * 100 + 2))
                            sh.save(os.path.join(os.environ['RV_BLDG_DEBUG'], 'kind_%s.jpg' % kk))
                pg, foot = MX.building_mesh(B, ground, inside, origin, floor_h=fh, skin=skins if skins and skins.skin else None)
                for k2, (bp, bu) in sorted(pg.items()):
                    if skins and skins.skin:
                        Image.fromarray(skins.pages[k2]).save(os.path.join(tdir, 'x_bldg%d.jpg' % k2), quality=90)
                        add_tile(bp, bu, 'bldg', 'tiles/x_bldg%d.jpg' % k2, [skins.PAGE, skins.PAGE])
                    else:
                        add_tile(bp, bu, 'bldg')
                binfo = {'n': len(foot), 'floor_h': fh, 'skin': 'sat' if skins and skins.skin else 'plain', 'kinds': bk if skins and skins.skin else None}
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
                ngrass = 0
                if satf:                                  # 사진을 봄: 숲 자료 안이라도 사진이 분명한 포장 · 건물이면 안 심음 (고속도로 위 나무 · 1221 스샷) · 숲 자료 밖의 녹지 = 풀
                    pix = MX.TilePix(satf)
                    if len(tE):
                        keepm = ~MX.is_paved(pix(tE, tN))
                        tE, tN, tH, tW, tK = tE[keepm], tN[keepm], tH[keepm], tW[keepm], tK[keepm]
                    if False and o['grass']:              # ★[JACK 1221 스샷 «이상한 X 모양 풀 좀 다 없애»] 사진 녹지의 풀 뿌리기 끔 (엇갈린 판이 위에서 X 로 보임) — 코드만 둠
                        st = MX.raster_polys([q['rings'][0] for q in stands], gx0, gy0, cell, Z.shape) if stands else np.zeros(Z.shape, bool)
                        no2 = no | st

                        def ok2(E, N):
                            ix = np.clip(np.round((E - gx0) / cell).astype(int), 0, nx - 1); iy = np.clip(np.round((N - gy0) / cell).astype(int), 0, ny - 1)
                            return inside(E, N) & ~no2[iy, ix]
                        gE, gN, gH, gW = MX.scatter_grass(b, ok2, pix)
                        if len(gE) > 120000:
                            pk = np.sort(np.random.default_rng(4).choice(len(gE), 120000, replace=False)); gE, gN, gH, gW = gE[pk], gN[pk], gH[pk], gW[pk]
                        ngrass = len(gE)
                        tE, tN, tH, tW, tK = np.concatenate([tE, gE]), np.concatenate([tN, gN]), np.concatenate([tH, gH]), np.concatenate([tW, gW]), np.concatenate([tK, np.full(ngrass, 5)]).astype(int)
                n0 = len(tE)
                if n0 > MX.MAX_TREES + 120000:             # 고르게 솎음
                    pick = np.sort(np.random.default_rng(3).choice(n0, MX.MAX_TREES + 120000, replace=False))
                    tE, tN, tH, tW, tK = tE[pick], tN[pick], tH[pick], tW[pick], tK[pick]
                tsz = MX.make_tree_atlas(os.path.join(tdir, 'x_trees.png')) if len(tE) else None
                for tp, tu in (MX.tree_mesh(tE, tN, ground(tE, tN), tH, tW, tK, origin) if len(tE) else []):
                    add_tile(tp, tu, 'tree', 'tiles/x_trees.png', tsz)
                tinfo = {'n': int(len(tE) - ngrass), 'grass': int(ngrass), 'all': int(n0), 'stands': len(stands)}
                say('  나무 = 임상도 %d면 → %d그루 · 풀 (사진 녹지) %d포기%s · %.1f초' % (len(stands), len(tE) - ngrass, ngrass, '' if n0 == len(tE) else ' (전체 %d그루에서 솎음)' % n0, time.time() - t0))
            except Exception as ex:                      # noqa: BLE001
                say('  ⚠ 나무 못 넣음 (%s)' % (str(ex)[:80] or type(ex).__name__))
    got = float(np.mean(rates)) if rates and sat else 0.0
    texk = 'sat' if sat and got >= 0.5 else 'shade'
    if sat and texk != 'sat':
        say('  ⚠ 위성 그림을 못 받음 (연결 · 키 확인) → 음영 지형으로')
    elif sat:
        say('  겉 그림 = 위성지도 %d단계%s' % (zl, '' if got > 0.98 else ' · 일부 못 받음 (%.0f %%)' % (got * 100)))
    sr_n = 0
    if satf and texk == 'sat' and o['sat_ai']:            # ★ 위성지도 AI 초해상화 (JACK 1221 «AI 초해상화가 필요해») — 가까이 볼 때 그림 (tex_hi · 2배 크기)
        step(97, '위성지도 AI 초해상화')
        from . import mapextras as MX2
        t0 = time.time()
        jobs = [(fn, fn[:-4] + '_hi.jpg') for (fn, _, _, _) in satf.values()]
        sr_n = MX2.ai_sr(jobs, work, say)
        if sr_n:
            for t in tiles:
                hi = os.path.join(data, t['tex'][:-4] + '_hi.jpg')
                if not t.get('kind') and os.path.exists(hi):
                    t['tex_hi'] = t['tex'][:-4] + '_hi.jpg'; t['texsize_hi'] = [TEX_PX * 2, TEX_PX * 2]
            say('  위성지도 AI 초해상화 = %d장 (가까이 볼 때 2배 선명) · %.0f초' % (sr_n, time.time() - t0))
    apk = 0
    try:                                                  # 다리 자리 AI 보정 자료 (초해상화 그림 · 지울 자리 · 도로 경계 · 건물 경계 안내 · 지시문 · 스킬) — 생성형 AI 에 넘길 묶음
        if satf and texk == 'sat' and ai_fills:
            from . import aipack
            apk = aipack.export(out, satf, ai_fills, ai_roads, [f[0] for f in (foot or [])], say, road_polys=lot['rp'])
    except Exception as ex:                              # noqa: BLE001
        say('  ⚠ 다리 자리 AI 보정 자료 못 만듦 (%s)' % (str(ex)[:70] or type(ex).__name__))
    with open(os.path.join(data, 'mesh.json'), 'w', encoding='utf-8') as fp:
        json.dump({'crs': crs, 'height': '수치지도 표고', 'origin': origin, 'tris': int(tris), 'tiles': tiles, 'min': mn.tolist(), 'max': mx.tolist()}, fp, indent=1)
    step(99.6, '땅 높이 · 마무리')
    # dem.js (행 = 남 → 북 · 칸 값 = 표고 절대값 · x0/y0 = 원점 기준 첫 칸 자리) · 범위 밖 = 없음
    kn = np.zeros((ny, nx), bool)
    kn[:-1, :-1] |= keep; kn[1:, :-1] |= keep; kn[:-1, 1:] |= keep; kn[1:, 1:] |= keep
    try:                                                  # 다리 끝점을 나중에 고칠 때 (JACK 1222) 땅을 다시 다듬는 바탕 = 처음 만든 땅 격자
        os.makedirs(work, exist_ok=True)
        np.savez_compressed(os.path.join(work, 'terrain0.npz'), Z=Z.astype('<f4'), g=np.array([gx0, gy0, cell], float), kn=kn,
                            ch=(lot['CH'] if lot['CH'] is not None else np.zeros(Z.shape, bool)))
        with open(os.path.join(work, 'channels.json'), 'w', encoding='utf-8') as fp:      # 물길 (다리의 형하고를 고치면 이 길을 따라 바닥을 올리고 내림 · bridge_edit.regrade)
            json.dump([{'Q': np.round(c_['Q'], 2).tolist(), 'W': np.round(c_['W'], 2).tolist(), 'D': np.round(c_['D'], 2).tolist(), 'at': [[int(k_), m_] for k_, m_ in c_['at']]} for c_ in lot['chans']], fp)
        if os.path.exists(os.path.join(work, 'terrain_cur.npz')):
            os.remove(os.path.join(work, 'terrain_cur.npz'))
    except Exception:                                    # noqa: BLE001
        pass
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
           'spots': info['spots'], 'tex': texk, 'tex_ai': sr_n, 'tex_zoom': zl if texk == 'sat' else 0, 'cell': cell, 'area_m2': round(area), 'roads': rinfo, 'river': vinfo, 'ai_pack': apk, 'bldg': binfo, 'trees': tinfo, 'furn': finfo}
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
    prog.learn({'tiles': len(todo), 'blds': (binfo or {}).get('n', 0), 'sat': texk == 'sat', 'sr': bool(sr_n), 'cuda': cuda_ok, 'bldg_ai': bool(binfo and (binfo.get('kinds') or {}).get('how') == 'ai'), 'furn': bool(finfo)})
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
    ap.add_argument('--no-furn', action='store_true', help='교량 · 터널 · 표지 · 노면 표시 끔')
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
        build(out, poly, a.title or os.path.basename(out), a.crs, a.tex, roads=not a.no_roads, bldg=not a.no_bldg, trees=not a.no_trees, furn=not a.no_furn, opts=json.loads(a.opts) if a.opts else None)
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
