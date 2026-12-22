"""수치지도 땅 높이 (DEM).

두 가지 원천:
  1) 사내 GIS DB (PostGIS public.contour — Civil 3D «서버 지표면»과 같은 자료). 접속 정보는 DH.Grading 설치 폴더의
     dh.keys.json «gisdb» (저장소에 없음). 범위로 잘라 받는다.
  2) 국토지리정보원 수치지도 DXF — 등고선 F00171{1,2}{0-4} · 표고점 F0027217 만 (그레이딩 NgiiDxf 규칙:
     713x 글자 빼기 · 표고 0 버림 · (0,0,z) 더미점 · BLOCKS 안 읽음).
점들로 삼각망(TIN)을 만들어 아무 점의 땅 높이를 선형 보간한다.
"""
from __future__ import annotations

import json
import math
import os
import re

import numpy as np

NGII_LAYERS = re.compile(r'^F00171[12][0-4]$|^F0027217$')


# ---------------------------------------------------------------- 사내 DB

def _keys():
    """사내 GIS DB 접속 정보 — 부지정지 설치 폴더 → 에어로사이트 설치 폴더 (keys.install_key_files · 1209)."""
    from .keys import install_key_files
    for p, _ in install_key_files():
        if not os.path.exists(p):
            continue
        try:
            g = json.load(open(p, encoding='utf-8-sig')).get('gisdb')
            if g:
                return g
        except Exception:
            pass
    return None


def db_available():
    g = _keys()
    return bool(g and g.get('host') and g.get('user'))


def contours_from_db(bbox, crs_epsg=5186, simplify=0.5, timeout=20):
    """bbox(x0,y0,x1,y1 · 프로젝트 좌표계) 안 등고선 → [(N,3) 배열]. 접속 · 비밀번호는 어디에도 안 찍는다."""
    import pg8000.native
    g = _keys()
    if not g:
        raise RuntimeError('사내 GIS DB 접속 정보 없음 (DH.Grading 설치 · dh.keys.json)')
    try:
        con = pg8000.native.Connection(user=g['user'], password=g.get('password', ''), host=g['host'],
                                       port=int(g.get('port', 5432)), database=g.get('database', 'postgres'),
                                       timeout=timeout, ssl_context=None)
    except Exception as ex:
        raise RuntimeError('사내 GIS DB 에 못 붙음 (회사 망 · VPN 확인) — %s' % type(ex).__name__) from None
    try:
        srid_row = con.run('SELECT ST_SRID(geom) FROM public.contour LIMIT 1')
        dbsrid = int(srid_row[0][0])
        # pg8000 은 값을 글자로 넘길 수 있다 → 좌표계 번호가 proj 글자로 읽힘 (1123 실측) → 형을 못 박는다
        sql = """
WITH p AS (SELECT CAST(:x0 AS float8) x0, CAST(:y0 AS float8) y0, CAST(:x1 AS float8) x1, CAST(:y1 AS float8) y1,
                  CAST(:srid AS integer) srid, CAST(:dbsrid AS integer) dbsrid, CAST(:simp AS float8) simp),
     b AS (SELECT ST_MakeEnvelope(p.x0, p.y0, p.x1, p.y1, p.srid) AS gd,
                  ST_Transform(ST_MakeEnvelope(p.x0, p.y0, p.x1, p.y1, p.srid), p.dbsrid) AS g6, p.srid, p.simp FROM p)
SELECT c.cont, ST_AsText(ST_SimplifyPreserveTopology(
         ST_CollectionExtract(ST_Intersection(ST_Transform(c.geom, b.srid), b.gd), 2), b.simp)) AS wkt
FROM public.contour c, b
WHERE c.geom && b.g6 AND ST_Intersects(c.geom, b.g6)"""
        rows = con.run(sql, x0=bbox[0], y0=bbox[1], x1=bbox[2], y1=bbox[3], srid=crs_epsg, dbsrid=dbsrid,
                       simp=simplify)
    finally:
        con.close()
    lines = []
    for cont, wkt in rows:
        if cont is None or wkt is None:
            continue
        z = float(cont)
        if z == 0.0:
            continue
        for part in re.findall(r'\(([^()]+)\)', wkt):
            xy = [tuple(map(float, q.split()[:2])) for q in part.split(',') if q.strip()]
            if len(xy) >= 2:
                a = np.array([[x, y, z] for x, y in xy])
                lines.append(a)
    return lines


# ---------------------------------------------------------------- 수치지도 DXF

def points_from_ngii_dxf(paths, bbox=None):
    """수치지도 DXF 여러 장 → 높이 점 (N,3). bbox 로 거름(있으면)."""
    import ezdxf
    pts = []
    for path in paths:
        doc = ezdxf.readfile(path)
        for e in doc.modelspace():
            lay = e.dxf.layer.upper()
            if not NGII_LAYERS.match(lay):
                continue
            t = e.dxftype()
            cand = []
            if t == 'POLYLINE':
                cand = [tuple(v.dxf.location) for v in e.vertices]
            elif t == 'LWPOLYLINE':
                z = float(e.dxf.elevation) if e.dxf.hasattr('elevation') else 0.0
                cand = [(p[0], p[1], z) for p in e.get_points('xy')]
            elif t == 'POINT':
                cand = [tuple(e.dxf.location)]
            elif t == 'INSERT':
                cand = [tuple(e.dxf.insert)]
            elif t == 'LINE':
                cand = [tuple(e.dxf.start), tuple(e.dxf.end)]
            for x, y, z in cand:
                if z == 0.0 or (abs(x) < 1e-6 and abs(y) < 1e-6):
                    continue
                pts.append((x, y, z))
    a = np.array(pts, float).reshape(-1, 3)
    if bbox is not None and len(a):
        m = (a[:, 0] >= bbox[0]) & (a[:, 0] <= bbox[2]) & (a[:, 1] >= bbox[1]) & (a[:, 1] <= bbox[3])
        a = a[m]
    return a


# ---------------------------------------------------------------- 삼각망

class Dem:
    """높이 점 → 삼각망 선형 보간. 밖은 NaN."""

    def __init__(self, pts, densify=None):
        import matplotlib.tri as mtri
        pts = np.asarray(pts, float)
        # 같은 자리 점 합치기 (삼각망 깨짐 막기) — 1 cm 격자
        key = np.round(pts[:, :2] * 100).astype(np.int64)
        _, idx = np.unique(key, axis=0, return_index=True)
        pts = pts[np.sort(idx)]
        if len(pts) < 3:
            raise ValueError('높이 점이 모자람 (%d)' % len(pts))
        self.x0, self.y0 = pts[:, 0].mean(), pts[:, 1].mean()     # 큰 좌표 → 정밀도 위해 옮김
        self.tri = mtri.Triangulation(pts[:, 0] - self.x0, pts[:, 1] - self.y0)
        self.interp = mtri.LinearTriInterpolator(self.tri, pts[:, 2])
        self.n = len(pts)
        self.bbox = (pts[:, 0].min(), pts[:, 1].min(), pts[:, 0].max(), pts[:, 1].max())

    def __call__(self, x, y):
        v = self.interp(np.asarray(x, float) - self.x0, np.asarray(y, float) - self.y0)
        return np.ma.filled(v.astype(float), np.nan)


class GridDem:
    """높이 점 → 격자 DEM (cell m) · 가우스(sigma m)로 고르게 → 겹선형. 자료 밖은 NaN.

    등고선 삼각망은 계단이 진다 — 같은 높이 등고선끼리 이은 평평한 삼각형 + 등고선을 넘는 곳 급경사
    (0012 실측: 25.00 평지 134곳 · 5 m 사이 1.54 m). 관이 그대로 따라가면 «뚝 떨어짐».
    평면 설계용(1124 JACK «DEM 으로 · 평균매설깊이만큼 내린 선») → 격자로 옮겨 고르게.
    평평하거나 한쪽으로 기운 땅(도로 · 비탈)은 가우스로 바뀌지 않고 굽은 곳만 무뎌진다.
    """

    def __init__(self, pts, cell=5.0, sigma=20.0):
        tin = Dem(pts)
        self.n, self.bbox, self.cell = tin.n, tin.bbox, float(cell)
        x0, y0, x1, y1 = tin.bbox
        self.gx0 = math.floor(x0 / cell) * cell
        self.gy0 = math.floor(y0 / cell) * cell
        nx = int(math.ceil((x1 - self.gx0) / cell)) + 1
        ny = int(math.ceil((y1 - self.gy0) / cell)) + 1
        xs = self.gx0 + np.arange(nx) * cell
        Z = np.empty((ny, nx))
        for r in range(ny):                                   # 한 줄씩 (메모리)
            Z[r] = tin(xs, np.full(nx, self.gy0 + r * cell))
        M = np.isfinite(Z)
        if sigma > 0:
            rad = max(1, int(math.ceil(3 * sigma / cell)))
            k = np.exp(-0.5 * (np.arange(-rad, rad + 1) * cell / sigma) ** 2)
            k /= k.sum()

            def blur(A):
                A = np.array([np.convolve(row, k, mode='same') for row in A])
                return np.array([np.convolve(col, k, mode='same') for col in A.T]).T

            num = blur(np.where(M, Z, 0.0))
            den = blur(M.astype(float))
            with np.errstate(invalid='ignore', divide='ignore'):
                Z = np.where(M & (den > 1e-6), num / np.maximum(den, 1e-12), np.nan)
        self.Z = Z

    def __call__(self, x, y):
        x = np.asarray(x, float); y = np.asarray(y, float)
        fx = (x - self.gx0) / self.cell
        fy = (y - self.gy0) / self.cell
        ny, nx = self.Z.shape
        ok = (fx >= 0) & (fy >= 0) & (fx <= nx - 1) & (fy <= ny - 1)
        c0 = np.clip(np.floor(fx).astype(int), 0, nx - 2)
        r0 = np.clip(np.floor(fy).astype(int), 0, ny - 2)
        tx = np.clip(fx - c0, 0, 1); ty = np.clip(fy - r0, 0, 1)
        Z = self.Z
        v = ((Z[r0, c0] * (1 - tx) + Z[r0, c0 + 1] * tx) * (1 - ty) +
             (Z[r0 + 1, c0] * (1 - tx) + Z[r0 + 1, c0 + 1] * tx) * ty)
        return np.where(ok, v, np.nan)


def map_bridges_from_db(bbox, crs_epsg=5186, timeout=20):
    """bbox 안 수치지형도 교량 (1:5,000 · vworld.n3a_a0070000 · 면 · leng 연장 · widt 폭 · name · rvnm 하천) → [{a, b (긴 축 양 끝 · 프로젝트 좌표), len, w, name, river}]
    JACK 1222 «수치지도에서도 교량인지 확인이 안 되나» — 농로 · 마을길의 작은 다리는 교통링크 · BTI · 브이월드 API 에 없고 수치지형도에만 있음. 못 읽으면 RuntimeError."""
    import math
    import pg8000.native
    g = _keys()
    if not g:
        raise RuntimeError('사내 GIS DB 접속 정보 없음')
    try:
        con = pg8000.native.Connection(user=g['user'], password=g.get('password', ''), host=g['host'],
                                       port=int(g.get('port', 5432)), database=g.get('database', 'postgres'),
                                       timeout=timeout, ssl_context=None)
    except Exception as ex:
        raise RuntimeError('사내 GIS DB 에 못 붙음 (회사 망 · VPN 확인) — %s' % type(ex).__name__) from None
    try:
        dbsrid = int(con.run('SELECT ST_SRID(geom) FROM vworld.n3a_a0070000 LIMIT 1')[0][0])
        rows = con.run("""
WITH b AS (SELECT ST_Transform(ST_MakeEnvelope(CAST(:x0 AS float8), CAST(:y0 AS float8), CAST(:x1 AS float8),
                                               CAST(:y1 AS float8), CAST(:srid AS integer)), CAST(:dbsrid AS integer)) AS g6)
SELECT p.name, p.leng, p.widt, p.rvnm, ST_AsText(ST_OrientedEnvelope(ST_Transform(p.geom, CAST(:srid AS integer)))),
       ST_AsText(ST_SimplifyPreserveTopology(ST_Transform(p.geom, CAST(:srid AS integer)), 0.2))
FROM vworld.n3a_a0070000 p, b WHERE p.geom && b.g6 LIMIT 3000""",
                       x0=float(bbox[0]), y0=float(bbox[1]), x1=float(bbox[2]), y1=float(bbox[3]), srid=int(crs_epsg), dbsrid=dbsrid)
    except Exception as ex:
        raise RuntimeError('수치지형도 교량 못 읽음 — %s' % type(ex).__name__) from None
    finally:
        con.close()
    out = []
    import re
    import numpy as np
    for name, leng, widt, rvnm, wkt, wkt2 in rows:
        try:
            rg = [np.array([[float(v) for v in t.split()[:2]] for t in m_.split(',')], float) for m_ in re.findall(r'\(\(([^()]+)\)', wkt2 or '')]
            body = wkt[wkt.index('((') + 2:wkt.index('))')]
            P = [tuple(float(v) for v in q.split()[:2]) for q in body.split(',')][:4]
            if len(P) < 4:
                continue
            e01 = math.hypot(P[1][0] - P[0][0], P[1][1] - P[0][1]); e12 = math.hypot(P[2][0] - P[1][0], P[2][1] - P[1][1])
            if e01 >= e12:                                # 긴 변 방향 = 다리 축 · 양 끝 = 짧은 변 가운데
                a = ((P[0][0] + P[3][0]) / 2, (P[0][1] + P[3][1]) / 2); b2 = ((P[1][0] + P[2][0]) / 2, (P[1][1] + P[2][1]) / 2); L, W = e01, e12
            else:
                a = ((P[0][0] + P[1][0]) / 2, (P[0][1] + P[1][1]) / 2); b2 = ((P[2][0] + P[3][0]) / 2, (P[2][1] + P[3][1]) / 2); L, W = e12, e01
            ln = float(leng) if leng not in (None, '') and float(leng) > 0 else L
            wd = float(widt) if widt not in (None, '') and float(widt) > 0 else W
            out.append({'a': a, 'b': b2, 'len': ln, 'w': wd, 'box': (L, W), 'name': str(name or ''), 'river': str(rvnm or ''), 'rings': [r_ for r_ in rg if len(r_) >= 4]})
        except Exception:                                # noqa: BLE001
            continue
    return out


def map_extras_from_db(bbox, crs_epsg=5186, timeout=25):
    """bbox 안 수치지형도 (1:5,000) 의 도로경계 · 하천중심선 · 터널 → {'roads': [(n,2) 고리…], 'streams': [(n,2) 선…], 'tunnels': [{ring, name, len, w, h}]}
    JACK 1222 «수치지형도 도로경계랑 하천중심선, 터널도 써 줘» · vworld.n3a_a0010000 (도로경계 면) · n3l_e0020000 (하천중심선) · n3a_a0110020 (터널 면 · widt 폭 · heig 높이)
    층마다 따로 읽음 (하나가 없어도 나머지는 줌) · 접속을 못 하면 RuntimeError."""
    import re
    import numpy as np
    import pg8000.native
    g = _keys()
    if not g:
        raise RuntimeError('사내 GIS DB 접속 정보 없음')
    try:
        con = pg8000.native.Connection(user=g['user'], password=g.get('password', ''), host=g['host'],
                                       port=int(g.get('port', 5432)), database=g.get('database', 'postgres'),
                                       timeout=timeout, ssl_context=None)
    except Exception as ex:
        raise RuntimeError('사내 GIS DB 에 못 붙음 (회사 망 · VPN 확인) — %s' % type(ex).__name__) from None
    kw = dict(x0=float(bbox[0]), y0=float(bbox[1]), x1=float(bbox[2]), y1=float(bbox[3]), srid=int(crs_epsg))

    def q(table, cols, limit):
        dbsrid = int(con.run('SELECT ST_SRID(geom) FROM vworld.%s LIMIT 1' % table)[0][0])
        return con.run("""
WITH b AS (SELECT ST_Transform(ST_MakeEnvelope(CAST(:x0 AS float8), CAST(:y0 AS float8), CAST(:x1 AS float8),
                                               CAST(:y1 AS float8), CAST(:srid AS integer)), CAST(:dbsrid AS integer)) AS g6)
SELECT %s ST_AsText(ST_SimplifyPreserveTopology(ST_Transform(p.geom, CAST(:srid AS integer)), 0.3))
FROM vworld.%s p, b WHERE p.geom && b.g6 LIMIT %d""" % (cols, table, limit), dbsrid=dbsrid, **kw)

    def pts(txt):
        return np.array([[float(v) for v in t.split()[:2]] for t in txt.split(',')], float)

    def rings(wkt):                                      # 다각형마다 바깥 고리
        return [R[:-1] if len(R) > 3 and np.allclose(R[0], R[-1]) else R for R in (pts(m) for m in re.findall(r'\(\(([^()]+)\)', wkt or '')) if len(R) >= 4]

    def lines(wkt):
        return [L for L in (pts(m) for m in re.findall(r'\(([^()]+)\)', wkt or '')) if len(L) >= 2]
    out = {'roads': [], 'streams': [], 'tunnels': []}
    try:
        try:
            for (w,) in q('n3a_a0010000', '', 20000):
                out['roads'] += rings(w)
        except Exception:                                # noqa: BLE001
            pass
        try:
            for (w,) in q('n3l_e0020000', '', 20000):
                out['streams'] += lines(w)
        except Exception:                                # noqa: BLE001
            pass
        try:
            for name, leng, widt, heig, w in q('n3a_a0110020', 'p.name, p.leng, p.widt, p.heig,', 2000):
                f = lambda v: float(v) if v not in (None, '') else 0.0                # noqa: E731
                for R in rings(w):
                    out['tunnels'].append({'ring': R, 'name': str(name or ''), 'len': f(leng), 'w': f(widt), 'h': f(heig)})
        except Exception:                                # noqa: BLE001
            pass
    finally:
        con.close()
    return out


def spot_heights_from_db(bbox, crs_epsg=5186, timeout=20):
    """bbox 안 표고점 (수치지형도 1:5,000 · vworld.n3p_f0020000 · nume = 표고) → (N,3). 없거나 못 읽으면 빈 배열."""
    import pg8000.native
    g = _keys()
    if not g:
        return np.zeros((0, 3))
    try:
        con = pg8000.native.Connection(user=g['user'], password=g.get('password', ''), host=g['host'],
                                       port=int(g.get('port', 5432)), database=g.get('database', 'postgres'),
                                       timeout=timeout, ssl_context=None)
    except Exception:
        return np.zeros((0, 3))
    try:
        dbsrid = int(con.run('SELECT ST_SRID(geom) FROM vworld.n3p_f0020000 LIMIT 1')[0][0])
        rows = con.run("""
WITH b AS (SELECT ST_Transform(ST_MakeEnvelope(CAST(:x0 AS float8), CAST(:y0 AS float8), CAST(:x1 AS float8),
                  CAST(:y1 AS float8), CAST(:srid AS integer)), CAST(:dbsrid AS integer)) AS g6)
SELECT ST_X(ST_Transform(p.geom, CAST(:srid AS integer))), ST_Y(ST_Transform(p.geom, CAST(:srid AS integer))), p.nume
FROM vworld.n3p_f0020000 p, b WHERE p.geom && b.g6""",
                       x0=bbox[0], y0=bbox[1], x1=bbox[2], y1=bbox[3], srid=crs_epsg, dbsrid=dbsrid)
    except Exception:
        return np.zeros((0, 3))
    finally:
        con.close()
    a = np.array([[float(x), float(y), float(z)] for x, y, z in rows if z is not None and float(z) > 0], float)
    return a.reshape(-1, 3)


def lines_to_points(lines, step=2.0):
    """등고선 선 → 점 (step m 간격으로 촘촘히 — 삼각형이 등고선을 가로지르지 않게)."""
    out = []
    for a in lines:
        out.append(a[:1])
        for p, q in zip(a[:-1], a[1:]):
            L = float(np.hypot(*(q[:2] - p[:2])))
            n = max(1, int(L // step))
            t = (np.arange(1, n + 1) / n)[:, None]
            out.append(p + (q - p) * t)
    return np.concatenate(out) if out else np.zeros((0, 3))


def dem_tiles(dem, shot_en, origin, cell=4.0, tile=128, radius=200.0):
    """보기 화면용 높이 타일 → dict (RV_DEM). 촬영점 radius(m) 안쪽 칸만 값, 나머지 NaN.

    타일 (ix,iy) 는 (tile+1)² 값: 행 r = 남→북, 열 c = 서→동, 한 줄씩 겹침 (이웃 타일 안 봐도 겹선형).
    좌표는 원점(origin) 기준 상대값.
    """
    import base64
    S = np.asarray(shot_en, float)
    if len(S) == 0:
        return None
    E0, N0 = origin
    x0 = math.floor((S[:, 0].min() - radius - E0) / cell) * cell
    y0 = math.floor((S[:, 1].min() - radius - N0) / cell) * cell
    nx = int(math.ceil((S[:, 0].max() + radius - E0 - x0) / cell)) + 1
    ny = int(math.ceil((S[:, 1].max() + radius - N0 - y0) / cell)) + 1
    keep = np.zeros((ny, nx), bool)
    rc = int(math.ceil(radius / cell))
    yy, xx = np.mgrid[-rc:rc + 1, -rc:rc + 1]
    disk = (xx * xx + yy * yy) * cell * cell <= radius * radius
    for e, n in S:
        cx = int(round((e - E0 - x0) / cell)); cy = int(round((n - N0 - y0) / cell))
        a0, a1 = max(0, cy - rc), min(ny, cy + rc + 1)
        b0, b1 = max(0, cx - rc), min(nx, cx + rc + 1)
        keep[a0:a1, b0:b1] |= disk[a0 - (cy - rc):a1 - (cy - rc), b0 - (cx - rc):b1 - (cx - rc)]
    tiles = {}
    for iy in range(0, (ny - 1) // tile + 1):
        for ix in range(0, (nx - 1) // tile + 1):
            r0, c0 = iy * tile, ix * tile
            sub = keep[r0:r0 + tile + 1, c0:c0 + tile + 1]
            if not sub.any():
                continue
            rr = np.arange(tile + 1); cc = np.arange(tile + 1)
            gx = E0 + x0 + (c0 + cc)[None, :] * cell + 0 * rr[:, None]
            gy = N0 + y0 + (r0 + rr)[:, None] * cell + 0 * cc[None, :]
            z = dem(gx, gy).astype(np.float32)
            k = np.zeros((tile + 1, tile + 1), bool)
            k[:sub.shape[0], :sub.shape[1]] = sub
            # 값 있는 칸 둘레 한 칸까지는 살림 (겹선형이 가장자리에서 NaN 에 안 걸리게)
            k2 = k.copy()
            k2[1:, :] |= k[:-1, :]; k2[:-1, :] |= k[1:, :]; k2[:, 1:] |= k[:, :-1]; k2[:, :-1] |= k[:, 1:]
            z = np.where(k2, z, np.nan).astype('<f4')
            if np.isfinite(z).any():
                tiles['%d_%d' % (ix, iy)] = base64.b64encode(z.tobytes()).decode('ascii')
    return {'cell': cell, 'tile': tile, 'x0': x0, 'y0': y0, 'tiles': tiles}


def grid(dem, bbox, cell, keep=None):
    """보기 화면용 격자 (cell m). keep(x,y)→bool 로 경로 근처만 남김 (나머지 NaN)."""
    xs = np.arange(bbox[0], bbox[2] + cell, cell)
    ys = np.arange(bbox[1], bbox[3] + cell, cell)
    gx, gy = np.meshgrid(xs, ys)
    z = dem(gx, gy)
    if keep is not None:
        z = np.where(keep(gx, gy), z, np.nan)
    return xs[0], ys[0], cell, z.astype(np.float32)
