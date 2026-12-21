# -*- coding: utf-8 -*-
"""3D 설계 (지도 기반) 의 건물 · 나무 (JACK 1221 «건물 · 임상도를 포함해 3D 화하는 건 DH 부지정지 때를 반영 · API 키도 그거 활용»).

원본 규칙 = civil3d-grading (DH 부지정지 [3D 보기]):
  건물  `VWorldBuildings.cs` · `Core/Web3DBuildings.cs` — VWorld 데이터 API `LT_C_BLDGINFO` · 높이 = 지상층수 (grnd_flr) × 3.5 m ·
        층수 없으면 안 그림 · 바닥 = 건물 자리 땅의 가장 낮은 곳.
  나무  `Core/Forest/*` — 회사 임상도 API (dh.keys.json «gisapi» · 레이어 tb_fgdi_im5000 · EPSG 5186 · NDJSON + base64 WKB · 회사망에서만) ·
        수종 코드 → 모양 · 임분고 → 키 · 밀도 → 간격 · 전국 공통 격자에 한 그루씩 (해시로 흔듦 · 늘 같은 자리).
보기 화면 (viewer/map3d.js) 은 질감 세모만 그리므로 (빛 계산 없음) 건물 · 나무를 **세모 조각 + 그림 한 장 (명암을 미리 칠한 것)** 으로 만든다.
"""
from __future__ import annotations

import base64
import json
import math
import os
import struct
import urllib.parse
import urllib.request
from concurrent.futures import ThreadPoolExecutor

import numpy as np

from .cadastral import CadError, _btxt, _get, split_box

FLOOR_H = 3.5
MAX_BLDG = 8000
MAX_TREES = 80000
FOREST_LAYER = 'tb_fgdi_im5000'
FOREST_MAX = 200000
ATLAS = 2048
CELL = 512
PAD = 4.0


# ================================================================ 그림 한 장 (PNG · 투명 있음 · 명암을 미리 칠함)
def _cell(c, r):
    """칸 (열, 행) → (u0, v0, u1, v1) · 가장자리 번짐 여유"""
    return ((c * CELL + PAD) / ATLAS, (r * CELL + PAD) / ATLAS, ((c + 1) * CELL - PAD) / ATLAS, ((r + 1) * CELL - PAD) / ATLAS)


WALLS = [(0, 0), (2, 0), (0, 1)]         # 벽 무늬 3가지 (밝은 면 칸 · 어두운 면은 그 오른쪽 칸)
ROOFS = [(2, 1), (3, 1), (3, 3)]
# 나무 그림 = 따로 한 장 (x_trees.png · 4 × 4 칸) — 같은 수종도 꼴이 여럿 (JACK 1221 «같은 침엽수라도 다 똑같은 모양이 아니라 진짜 산처럼»)
#   꼴을 늘려도 세모 수는 그대로 (그림 칸만 다름) → 가벼움
TREE_VARS = {'con': 3, 'con2': 3, 'broad': 3, 'broad2': 2, 'bamboo': 1, 'leaf': 2, 'needle': 2}
TREE_CELL, TREE_SPAN = {}, {}
_k = 0
for _n, _m in TREE_VARS.items():
    for _i in range(_m):
        TREE_CELL['%s_%d' % (_n, _i)] = (_k % 4, _k // 4); _k += 1
WALL_BAYS, WALL_FLOORS = 4, 8            # 벽 칸 하나 = 가로 4칸 (칸 3 m) × 8층
BAY_M = 3.0


def _paint_trees(A, rng):
    """나무 그림 (JACK 1221 «나무 텍스처 너무 떨어져 · 실제 나무 같은 모양으로») — 잎을 작은 점 수천 개로 찍음 · 어두운 것부터 · 빛 = 왼쪽 위."""
    from PIL import Image, ImageDraw
    C = CELL

    def cell(name, base):
        im = Image.new('RGBA', (C, C), tuple(base) + (0,))      # 투명한 곳도 잎 색 (가장자리가 검게 번지지 않게)
        return im, ImageDraw.Draw(im)

    def put(name, im):
        c, r = TREE_CELL[name]
        A[r * C:(r + 1) * C, c * C:(c + 1) * C] = np.asarray(im)

    def dabs(d, pts, base, lo=0.45, hi=1.25, size=(3.0, 6.5), streak=0.0, ang=None):
        """pts = [(x, y, 밝기 0~1)] → 어두운 것부터 찍음 · streak > 0 = 가는 잎 (솔잎 · 댓잎)"""
        pts = sorted(pts, key=lambda q: q[2])
        for x, y, l in pts:
            k = lo + (hi - lo) * l
            j = rng.normal(0, 0.06, 3)
            col = tuple(int(min(255, max(0, base[i] * (k + j[i])))) for i in range(3)) + (255,)
            r = rng.uniform(*size)
            if streak > 0:
                a = (ang if ang is not None else rng.uniform(0, math.pi)) + rng.normal(0, 0.5)
                dx, dy = math.cos(a) * r * streak, math.sin(a) * r * streak
                d.line((x - dx, y - dy, x + dx, y + dy), fill=col, width=2)
            else:
                d.ellipse((x - r, y - r * rng.uniform(0.6, 1.0), x + r, y + r * rng.uniform(0.6, 1.0)), fill=col)

    def clump(cx, cy, rx, ry, n, glob=1.0):
        """잎 뭉치 하나 — 가운데 빽빽 · 가장자리 성김 · 왼쪽 위가 밝음"""
        out = []
        for _ in range(n):
            a, q = rng.uniform(0, 2 * math.pi), abs(rng.normal(0, 0.5))
            if q > 1.05:
                continue
            x, y = math.cos(a) * q, math.sin(a) * q
            l = 0.5 + 0.5 * (-x * 0.55 - y * 0.8)
            out.append((cx + x * rx, cy + y * ry, min(1.0, max(0.0, l * 0.75 + 0.2 * rng.random())) * glob))
        return out

    def trunk(d, x0, y0, x1, y1, w0, w1, col, bend=0.0):
        n = 14
        for i in range(n):
            t0, t1 = i / n, (i + 1) / n
            xa = x0 + (x1 - x0) * t0 + math.sin(t0 * math.pi) * bend; xb = x0 + (x1 - x0) * t1 + math.sin(t1 * math.pi) * bend
            ya, yb = y0 + (y1 - y0) * t0, y0 + (y1 - y0) * t1
            wa, wb = w0 + (w1 - w0) * t0, w0 + (w1 - w0) * t1
            d.polygon([(xa - wa, ya), (xa + wa, ya), (xb + wb, yb), (xb - wb, yb)], fill=tuple(col) + (255,))
            d.polygon([(xa + wa * 0.15, ya), (xa + wa, ya), (xb + wb, yb), (xb + wb * 0.15, yb)], fill=tuple(int(v * 0.68) for v in col) + (255,))   # 그늘 쪽
    def hue(base, amt=0.1):
        j = rng.normal(0, amt, 3) * np.array((0.6, 0.35, 0.6)) + rng.normal(0, amt * 0.5)
        return tuple(int(min(255, max(0, base[i] * (1 + j[i])))) for i in range(3))
    # ---- 활엽수 (둥글고 넓은 꼴 · 길쭉한 꼴) — 꼴마다 수관 크기 · 치우침 · 색 · 빈틈이 다름
    for kind, nvar, base0, rx0, ry0 in (('broad', 3, (72, 118, 48), 200, 160), ('broad2', 2, (98, 132, 52), 148, 195)):
        for v in range(nvar):
            name = '%s_%d' % (kind, v)
            base = hue(base0)
            rx, ry = rx0 * rng.uniform(0.82, 1.0), ry0 * rng.uniform(0.85, 1.0)
            cx, cy = 256 + rng.uniform(-22, 22), 22 + ry + rng.uniform(0, 30)
            im, d = cell(name, base)
            bark = hue((96, 76, 58), 0.06)
            tw = rng.uniform(11, 16)
            trunk(d, 256, 508, cx, cy + 30, tw, tw * 0.55, bark, bend=rng.uniform(-10, 10))
            for _ in range(7):
                a = rng.uniform(-1.25, 1.25); L = rng.uniform(0.45, 0.8)
                d.line((cx, cy + 60, cx + math.sin(a) * rx * L, cy + 30 - math.cos(a) * ry * L * 0.9), fill=tuple(int(q * 0.8) for q in bark) + (255,), width=5)
            P = []
            for _ in range(int(rng.uniform(24, 36))):
                a, q = rng.uniform(0, 2 * math.pi), math.sqrt(rng.random()) * 0.8
                x, y = cx + math.cos(a) * q * rx, cy + math.sin(a) * q * ry
                g = 0.62 + 0.38 * (0.5 + 0.5 * (-(x - cx) / rx * 0.5 - (y - cy) / ry * 0.85))
                P += clump(x, y, rng.uniform(40, 72), rng.uniform(32, 56), 230, g)
            dabs(d, P, base, 0.38, 1.3)
            TREE_SPAN[name] = 2 * (rx + 40) / C
            put(name, im)
    # ---- 소나무 (줄기가 드러나고 위쪽에 납작한 잎 뭉치) — 굽은 정도 · 뭉치 자리 · 높이가 다름
    for v in range(3):
        name = 'con_%d' % v
        base = hue((50, 90, 60), 0.07)
        im, d = cell(name, base)
        bend, lean = rng.uniform(-26, 26), rng.uniform(-18, 18)
        low = rng.uniform(230, 300)                         # 잎이 시작되는 높이 (화소)
        trunk(d, 256, 508, 256 + lean, 120, rng.uniform(10, 14), 5, hue((150, 96, 66), 0.05), bend=bend)
        P, wmax = [], 0
        for k in range(int(rng.uniform(5, 9))):
            t = k / 8.0
            cy = 60 + (low - 60) * t + rng.normal(0, 10)
            cx = 256 + lean * (1 - t) + rng.uniform(-1, 1) * (60 + 70 * t)
            rx, ry = rng.uniform(70, 125), rng.uniform(26, 42)
            wmax = max(wmax, abs(cx - 256) + rx)
            d.line((256 + lean * (1 - t), cy + 40, cx, cy + 8), fill=(120, 80, 56, 255), width=5)
            for _ in range(5):
                P += clump(cx + rng.normal(0, rx * 0.45), cy + rng.normal(0, ry * 0.3), rx * 0.55, ry * 0.8, 240, 0.75 + 0.25 * (1 - cy / 300.0))
        dabs(d, P, base, 0.4, 1.3, size=(3.2, 6.0), streak=1.3)
        TREE_SPAN[name] = min(0.95, 2 * wmax / C)
        put(name, im)
    # ---- 뾰족한 침엽수 — 넓은 꼴 (전나무) · 가는 꼴 (낙엽송 · 밝은 색) · 아래가 빈 꼴 (잣나무)
    for v, (wk, base0, y_lo, droop) in enumerate(((150, (40, 84, 54), 470, 0.28), (105, (72, 110, 56), 455, 0.16), (128, (34, 72, 58), 400, 0.36))):
        name = 'con2_%d' % v
        base = hue(base0, 0.05)
        im, d = cell(name, base)
        trunk(d, 256, 508, 256 + rng.uniform(-4, 4), 50, 8, 2, hue((88, 66, 50), 0.05))
        P = []
        ph = rng.uniform(0, 6)
        for y in range(28, y_lo, 9):
            hw = 12 + (y - 28) / float(y_lo - 28) * wk * (0.8 + 0.3 * math.sin(y * 0.19 + ph))
            for _ in range(int(22 + hw * 2.4)):
                t = rng.uniform(-1, 1) * rng.uniform(0.3, 1) ** 0.5
                yy = y + abs(t) * hw * droop + rng.normal(0, 4)
                P.append((256 + t * hw, yy, min(1.0, max(0.0, 0.5 + 0.5 * (-t * 0.6) - 0.25 * ((yy - y) / 18.0) + 0.15 * rng.random()))))
        dabs(d, P, base, 0.38, 1.3, size=(3.5, 6.5), streak=1.3, ang=math.pi / 2.6)
        TREE_SPAN[name] = 2 * (wk * 1.1 + 14) / C
        put(name, im)
    # ---- 대나무 (가는 줄기 여럿 · 위쪽에 댓잎)
    im, d = cell('bamboo_0', (112, 146, 70))
    P = []
    for k in range(7):
        x0 = 256 + (k - 3) * 26 + rng.normal(0, 6); lean = rng.normal(0, 26)
        trunk(d, x0, 508, x0 + lean, 70 + rng.uniform(0, 60), 3.2, 1.6, (126, 150, 70), bend=lean * 0.3)
        for _ in range(9):
            t = rng.uniform(0.25, 1.0)
            P += clump(x0 + lean * t + rng.normal(0, 14), 508 - (438 - rng.uniform(0, 40)) * t, 30, 18, 70, 0.7 + 0.3 * t)
    dabs(d, P, (116, 152, 72), 0.45, 1.25, size=(3.0, 6.0), streak=1.6)
    TREE_SPAN['bamboo_0'] = 0.5
    put('bamboo_0', im)
    # ---- 위에서 본 수관 (활엽 · 침엽) — 수관 윗면을 채우는 판 · 꼴 둘씩
    for v in range(2):
        base = hue((80, 124, 50), 0.07)
        im, d = cell('leaf_%d' % v, base)
        P = []
        for _ in range(16):
            a, q = rng.uniform(0, 2 * math.pi), math.sqrt(rng.random()) * 0.6
            P += clump(256 + math.cos(a) * q * 230, 256 + math.sin(a) * q * 230, 80, 80, 300, 0.8 + 0.2 * rng.random())
        dabs(d, P, base, 0.45, 1.28)
        put('leaf_%d' % v, im)
        base = hue((44, 88, 58), 0.06)
        im, d = cell('needle_%d' % v, base)
        P = []
        for _ in range(20):
            a, q = rng.uniform(0, 2 * math.pi), math.sqrt(rng.random()) * 0.62
            P += clump(256 + math.cos(a) * q * 232, 256 + math.sin(a) * q * 232, 84, 84, 330, 0.75 + 0.25 * rng.random())
        for k in range(11):
            a = k / 11.0 * 2 * math.pi + rng.normal(0, 0.1)
            P += [(256 + math.cos(a) * t * 240 + rng.normal(0, 12), 256 + math.sin(a) * t * 240 + rng.normal(0, 12), 0.5 + 0.4 * rng.random()) for t in rng.uniform(0.55, 1.0, 110)]
        dabs(d, P, base, 0.42, 1.25, size=(3.5, 6.5), streak=1.3)
        put('needle_%d' % v, im)


def make_tree_atlas(path):
    """나무 그림 한 장 (PNG · 투명) → 크기"""
    from PIL import Image
    A = np.zeros((ATLAS, ATLAS, 4), np.uint8)
    _paint_trees(A, np.random.default_rng(21))
    Image.fromarray(A, 'RGBA').save(path, optimize=True)
    return [ATLAS, ATLAS]


def make_atlas(path):
    from PIL import Image
    rng = np.random.default_rng(7)
    A = np.zeros((ATLAS, ATLAS, 4), np.float32)
    A[..., 3] = 255

    def put(c, r, img):
        A[r * CELL:(r + 1) * CELL, c * CELL:(c + 1) * CELL, :3] = img

    def noise(amp, blur=1):
        n = rng.normal(0, 1, (CELL, CELL)).astype(np.float32)
        for _ in range(blur):
            n = (n + np.roll(n, 1, 0) + np.roll(n, 1, 1) + np.roll(n, -1, 0) + np.roll(n, -1, 1)) / 5
        return (n / max(1e-6, n.std()) * amp)[..., None]
    # 벽: 바탕 + 층마다 창 줄
    for (c, r), base, glass in zip(WALLS, ((206, 200, 188), (168, 152, 138), (176, 186, 196)), ((70, 92, 112), (62, 78, 94), (86, 122, 150))):
        for k, shade in enumerate((1.0, 0.66)):
            img = np.ones((CELL, CELL, 3), np.float32) * np.array(base, np.float32) + noise(5, 2)
            fh, bw = CELL / WALL_FLOORS, CELL / WALL_BAYS
            for f in range(WALL_FLOORS):
                y0, y1 = int(f * fh + fh * 0.22), int(f * fh + fh * 0.72)
                for b in range(WALL_BAYS):
                    x0, x1 = int(b * bw + bw * 0.16), int(b * bw + bw * 0.84)
                    img[y0:y1, x0:x1] = np.array(glass, np.float32) * (0.85 + 0.3 * rng.random())
                    img[y0:y1, (x0 + x1) // 2 - 1:(x0 + x1) // 2 + 1] = np.array(base, np.float32) * 0.8
                img[int(f * fh):int(f * fh) + 2] = np.array(base, np.float32) * 0.78                    # 층 줄눈
            put(c + k, r, img * shade)
    for (c, r), base in zip(ROOFS, ((150, 152, 150), (126, 132, 130), (166, 164, 158))):
        put(c, r, np.ones((CELL, CELL, 3), np.float32) * np.array(base, np.float32) + noise(4, 3))
    Image.fromarray(np.clip(A, 0, 255).astype(np.uint8)[..., :3]).save(path, quality=90)
    return [ATLAS, ATLAS]


# ================================================================ 건물
def fetch_buildings(key, crs, box, no_floor=0):
    """box (E0, N0, E1, N1) → [{ring (n,2) 바깥 고리 · 닫는 점 뺌, floors}] · 층수 없는 건물은 뺌. 실패 = CadError."""
    if not key:
        raise CadError('지도 키 없음')
    k = urllib.parse.quote(key, safe='')

    def one(b):
        out, pg = [], 1
        while True:
            url = ('https://api.vworld.kr/req/data?service=data&version=2.0&request=GetFeature&format=json'
                   '&size=1000&page=%d&data=LT_C_BLDGINFO&crs=%s&geomFilter=BOX(%s)&geometry=true&attribute=true&key=%s&domain=https://dh.map' % (pg, crs, _btxt(b), k))
            try:
                r = (json.loads(_get(url, '건물 자료', 20)).get('response') or {})
            except ValueError:
                raise CadError('건물 자료 — 알 수 없는 답')
            st = r.get('status')
            if st == 'NOT_FOUND':
                break
            if st != 'OK':
                e = r.get('error') or {}
                raise CadError('건물 자료 오류 — %s' % ((str(e.get('code') or '') + ' ' + str(e.get('text') or st or '')).strip()[:80]))
            for f in ((r.get('result') or {}).get('featureCollection') or {}).get('features') or []:
                g, p = f.get('geometry') or {}, f.get('properties') or {}
                try:
                    fl = float(p.get('grnd_flr') or 0)
                except (TypeError, ValueError):
                    fl = 0
                if not (fl >= 1 and fl == int(fl) and fl <= 150):
                    if not no_floor:
                        continue
                    fl = 1                               # 층수 없는 건물 = 1층으로 (옵션)
                c = g.get('coordinates') or []
                for poly in (c if g.get('type') == 'MultiPolygon' else [c] if g.get('type') == 'Polygon' else []):
                    if not poly:
                        continue
                    q = [(float(v[0]), float(v[1])) for v in poly[0] if isinstance(v, (list, tuple)) and len(v) >= 2]
                    if len(q) >= 4:
                        out.append((q[:-1] if q[0] == q[-1] else q, int(fl)))
            if pg >= int((r.get('page') or {}).get('total') or 1) or len(out) > MAX_BLDG * 2:
                break
            pg += 1
        return out
    with ThreadPoolExecutor(4) as ex:
        got = list(ex.map(one, split_box(tuple(float(v) for v in box))))
    seen, out = set(), []
    for L in got:
        for q, fl in L:
            sig = (round(q[0][0], 1), round(q[0][1], 1), len(q), fl)
            if sig in seen:
                continue
            seen.add(sig)
            P = np.array(q, float)
            keep = np.ones(len(P), bool)                 # 겹친 점 빼기
            keep[1:] = np.hypot(*(P[1:] - P[:-1]).T) > 0.02
            P = P[keep]
            if len(P) < 3:
                continue
            a = 0.5 * float(np.sum(P[:, 0] * np.roll(P[:, 1], -1) - np.roll(P[:, 0], -1) * P[:, 1]))
            if abs(a) < 4.0:
                continue
            out.append({'ring': P if a > 0 else P[::-1], 'floors': fl})          # 반시계
    return out


def earclip(P):
    """단순 다각형 (반시계 · (n,2)) → 세모 [(i, j, k)] · 꼬인 꼴이면 되는 데까지."""
    n = len(P)
    idx = list(range(n))
    out = []

    def cross(o, a, b):
        return (P[a][0] - P[o][0]) * (P[b][1] - P[o][1]) - (P[a][1] - P[o][1]) * (P[b][0] - P[o][0])
    guard = 0
    while len(idx) > 3 and guard < 4 * n * n:
        m = len(idx)
        cut = False
        for t in range(m):
            i, j, k = idx[t - 1], idx[t], idx[(t + 1) % m]
            if cross(i, j, k) <= 1e-12:
                continue
            ax, ay, bx, by, cx, cy = P[i][0], P[i][1], P[j][0], P[j][1], P[k][0], P[k][1]
            ok = True
            for q in idx:
                if q in (i, j, k):
                    continue
                px, py = P[q][0], P[q][1]
                d1 = (bx - ax) * (py - ay) - (by - ay) * (px - ax)
                d2 = (cx - bx) * (py - by) - (cy - by) * (px - bx)
                d3 = (ax - cx) * (py - cy) - (ay - cy) * (px - cx)
                if d1 >= 0 and d2 >= 0 and d3 >= 0:
                    ok = False
                    break
            if ok:
                out.append((i, j, k)); idx.pop(t); cut = True
                break
        guard += m
        if not cut:                                      # 귀가 없음 (꼬임 · 겹침) → 부채꼴로 마무리
            break
    for t in range(1, len(idx) - 1):
        out.append((idx[0], idx[t], idx[t + 1]))
    return out


def building_mesh(blds, ground, inside, origin, floor_h=FLOOR_H, skin=None):
    """건물들 → {쪽: (pos (n,3) float32 원점 기준, uv (n,2))} · 발자국 [(ring, z0, h)]. ground(E, N) = 땅 높이 · inside(E, N) = 범위 안인가.
    skin(i) = 그 건물의 그림 자리 {page, wall, walld, roof (e0, n0, e1, n1, u0, v0, u1, v1)} (위성지도 색 · BuildingSkins) · 없으면 기본 그림 (쪽 0)."""
    pages, foot = {}, []
    for bi, b in enumerate(blds):
        R = b['ring']
        cx, cy = float(R[:, 0].mean()), float(R[:, 1].mean())
        if not bool(inside(np.array([cx]), np.array([cy]))[0]):
            continue
        S = [R]                                           # 바닥 = 꼭짓점 · 둘레 2 m 표본 가운데 가장 낮은 땅
        for i in range(len(R)):
            a, c = R[i], R[(i + 1) % len(R)]
            m = int(np.hypot(*(c - a)) // 2.0)
            if m > 0:
                t = (np.arange(1, m + 1) / (m + 1))[:, None]
                S.append(a + (c - a) * t)
        S = np.vstack(S)
        z = ground(S[:, 0], S[:, 1])
        z = z[np.isfinite(z)]
        if not len(z):
            continue
        z0, z1 = float(z.min()), float(z.max())
        sk = skin(bi) if skin else None
        pos, uv = pages.setdefault(sk['page'] if sk else 0, ([], []))
        h = b['floors'] * floor_h
        top = max(z0 + h, z1 + 2.5)                       # 비탈에서도 지붕이 땅 위로
        wc, wr = WALLS[(int(cx * 7 + cy * 13) + b['floors']) % len(WALLS)]
        rc, rr = ROOFS[int(cx * 3 + cy * 5) % len(ROOFS)]
        fl_n = max(1, int(round((top - z0) / floor_h)))
        for i in range(len(R)):
            a, c = R[i], R[(i + 1) % len(R)]
            L = float(np.hypot(*(c - a)))
            if L < 0.05:
                continue
            nx, ny = (c[1] - a[1]) / L, -(c[0] - a[0]) / L            # 바깥 법선 (반시계 고리)
            lit = (nx * -0.55 + ny * -0.6) < 0.15                     # 해 = 남동쪽 위 → 그쪽을 보는 벽이 밝음
            u0, v0, u1, v1 = (sk['wall'] if lit else sk['walld']) if sk else _cell(wc + (0 if lit else 1), wr)
            nseg = max(1, int(math.ceil(L / (WALL_BAYS * BAY_M))))
            for s in range(nseg):
                t0, t1 = s / nseg, (s + 1) / nseg
                p0, p1 = a + (c - a) * t0, a + (c - a) * t1
                du = min(1.0, max(0.25, round(L / nseg / BAY_M) / WALL_BAYS))
                for f0 in range(0, fl_n, WALL_FLOORS):
                    f1 = min(fl_n, f0 + WALL_FLOORS)
                    za, zb = z0 + (top - z0) * f0 / fl_n, z0 + (top - z0) * f1 / fl_n
                    ua, ub = u0, u0 + (u1 - u0) * du
                    vb, va = v0, v0 + (v1 - v0) * (f1 - f0) / WALL_FLOORS   # 그림은 위 → 아래 · 위층이 v0
                    q = [(p0[0], p0[1], za, ua, va), (p1[0], p1[1], za, ub, va), (p1[0], p1[1], zb, ub, vb), (p0[0], p0[1], zb, ua, vb)]
                    for t in (0, 1, 2, 0, 2, 3):
                        pos.append(q[t][:3]); uv.append(q[t][3:])
        u0, v0, u1, v1 = _cell(rc, rr)
        mn, sz = R.min(0), np.maximum(R.max(0) - R.min(0), 1e-6)
        for i, j, k in earclip(R):
            for t in (i, j, k):
                pos.append((R[t, 0], R[t, 1], top))
                if sk:                                    # 지붕 = 그 자리 위성지도 그림 그대로
                    e0, n0, e1, n1, a0, b0, a1, b1 = sk['roof']
                    uv.append((a0 + (a1 - a0) * (R[t, 0] - e0) / (e1 - e0), b0 + (b1 - b0) * (n1 - R[t, 1]) / (n1 - n0)))
                    continue
                uv.append((u0 + (u1 - u0) * (R[t, 0] - mn[0]) / max(sz), v0 + (v1 - v0) * (R[t, 1] - mn[1]) / max(sz)))
        foot.append((R, z0, top - z0))
    out = {}
    for pg, (pos, uv) in pages.items():
        if pos:
            out[pg] = ((np.array(pos, np.float64) - np.array(origin, np.float64)).astype(np.float32), np.array(uv, np.float32))
    return out, foot


class BuildingSkins:
    """건물 겉 그림을 위성지도에서 (JACK 1221 «위성지도상의 건물 색상 고려해서 건물 모델 텍스처»).

    지붕 = 건물 자리의 위성지도 그림을 그대로 오려 붙임 · 벽 = 그 건물 색 (오린 그림 가운데 쪽 중간값) 에 맞춘 창 무늬 — 비슷한 색끼리 16가지로 묶음.
    그림 한 쪽 (PAGE²): 위 512 줄 = 벽 무늬 (16색 × 밝은 면 · 그늘 면) · 그 아래 = 지붕 조각들."""
    PAGE, WALL_H, NPAL = 2048, 512, 16

    def __init__(self, blds, sample, res=0.25, max_px=420):
        """sample(e0, n0, e1, n1, w, h) → (h, w, 3) uint8 위성 그림 (북 = 위) 또는 None"""
        self.pages, self.skin = [], {}
        crops, cols = {}, {}
        for i, b in enumerate(blds):
            R = b['ring']
            e0, n0, e1, n1 = R[:, 0].min() - 0.5, R[:, 1].min() - 0.5, R[:, 0].max() + 0.5, R[:, 1].max() + 0.5
            k = min(1.0, max_px / max((e1 - e0) / res, (n1 - n0) / res))
            w, h = max(4, int((e1 - e0) / res * k)), max(4, int((n1 - n0) / res * k))
            im = sample(e0, n0, e1, n1, w, h)
            if im is None:
                continue
            crops[i] = (im, (e0, n0, e1, n1))
            c = im[h // 4:max(h // 4 + 1, h - h // 4), w // 4:max(w // 4 + 1, w - w // 4)].reshape(-1, 3)
            cols[i] = np.median(c, 0)
        if not crops:
            return
        ids = list(crops)
        # 벽 색 = 지붕 색을 밝은 회백색 쪽으로 반쯤 (위에서 찍은 그림이라 벽 자체는 안 보임 → 어울리는 색으로 어림)
        W = np.array([cols[i] for i in ids], float) * 0.55 + np.array((208, 203, 194.0)) * 0.45
        W = np.clip(W, 70, 235)
        K = min(self.NPAL, len(ids))
        cen = W[np.linspace(0, len(ids) - 1, K).astype(int)].copy()
        for _ in range(8):                               # 색 묶기 (k-평균)
            lab = np.argmin(((W[:, None] - cen[None]) ** 2).sum(-1), 1)
            for k in range(K):
                if (lab == k).any():
                    cen[k] = W[lab == k].mean(0)
        lab = np.argmin(((W[:, None] - cen[None]) ** 2).sum(-1), 1)
        self.palette = cen
        P = self.PAGE
        cw, ch = P // self.NPAL, self.WALL_H // 2
        rng = np.random.default_rng(5)
        head = np.zeros((self.WALL_H, P, 3), np.float32)
        for k in range(K):
            base = cen[k]
            glass = np.array((70, 92, 112.0)) * 0.7 + base * 0.18
            cell = np.ones((ch, cw, 3), np.float32) * base + rng.normal(0, 3.5, (ch, cw, 1))
            fh, bw = ch / WALL_FLOORS, cw / WALL_BAYS
            for f in range(WALL_FLOORS):
                y0, y1 = int(f * fh + fh * 0.22), int(f * fh + fh * 0.72)
                for bb in range(WALL_BAYS):
                    x0, x1 = int(bb * bw + bw * 0.18), int(bb * bw + bw * 0.82)
                    cell[y0:y1, x0:x1] = glass * (0.85 + 0.3 * rng.random())
                cell[int(f * fh)] = base * 0.8
            head[0:ch, k * cw:(k + 1) * cw] = cell
            head[ch:2 * ch, k * cw:(k + 1) * cw] = cell * 0.66
        head = np.clip(head, 0, 255).astype(np.uint8)

        def wall(k, dark):
            return ((k * cw + 2.0) / P, ((ch if dark else 0) + 2.0) / P, ((k + 1) * cw - 2.0) / P, ((2 * ch if dark else ch) - 2.0) / P)

        def new_page():
            A = np.full((P, P, 3), 128, np.uint8); A[:self.WALL_H] = head
            self.pages.append(A)
            return [self.WALL_H + 2, 2, 0]               # 선반: y · x · 줄 높이
        cur = new_page()
        for n, i in sorted(enumerate(ids), key=lambda q: -crops[q[1]][0].shape[0]):          # 키 큰 조각부터 선반에
            im, box = crops[i]
            h, w = im.shape[:2]
            if cur[1] + w + 2 > P:
                cur[0] += cur[2] + 2; cur[1] = 2; cur[2] = 0
            if cur[0] + h + 2 > P:
                cur = new_page()
            y, x = cur[0], cur[1]
            self.pages[-1][y:y + h, x:x + w] = im
            cur[1] += w + 2; cur[2] = max(cur[2], h)
            self.skin[i] = {'page': len(self.pages) - 1, 'wall': wall(lab[n], False), 'walld': wall(lab[n], True),
                            'roof': box + ((x + 0.5) / P, (y + 0.5) / P, (x + w - 0.5) / P, (y + h - 0.5) / P)}

    def __call__(self, i):
        return self.skin.get(i)


def raster_polys(rings, gx0, gy0, cell, shape, grow=0.0):
    """다각형들이 덮는 칸 (칸 가운데 기준 · grow m 만큼 넉넉히) → bool 격자"""
    from .mapdesign import in_poly
    M = np.zeros(shape, bool)
    ny, nx = shape
    for R in rings:
        ix0, ix1 = int(math.floor((R[:, 0].min() - grow - gx0) / cell)), int(math.ceil((R[:, 0].max() + grow - gx0) / cell))
        iy0, iy1 = int(math.floor((R[:, 1].min() - grow - gy0) / cell)), int(math.ceil((R[:, 1].max() + grow - gy0) / cell))
        ix0, iy0, ix1, iy1 = max(ix0, 0), max(iy0, 0), min(ix1, nx - 1), min(iy1, ny - 1)
        if ix1 < ix0 or iy1 < iy0:
            continue
        X, Y = np.meshgrid(gx0 + np.arange(ix0, ix1 + 1) * cell, gy0 + np.arange(iy0, iy1 + 1) * cell)
        m = in_poly(R, X, Y)
        if grow > 0:                                      # 테두리 가까운 칸도
            for i in range(len(R)):
                a, c = R[i], R[(i + 1) % len(R)]
                d = c - a; L2 = float(d @ d) or 1e-9
                t = np.clip(((X - a[0]) * d[0] + (Y - a[1]) * d[1]) / L2, 0, 1)
                m |= np.hypot(X - (a[0] + t * d[0]), Y - (a[1] + t * d[1])) <= grow
        M[iy0:iy1 + 1, ix0:ix1 + 1] |= m
    return M


# ================================================================ 임상도 (회사 API)
def gisapi_base():
    from .keys import install_key_files
    for p, _ in install_key_files():
        if not os.path.exists(p):
            continue
        try:
            v = json.load(open(p, encoding='utf-8-sig')).get('gisapi')
            if v:
                return str(v).rstrip('/')
        except Exception:                                # noqa: BLE001
            pass
    return None


def _wkb_polys(b):
    """WKB (Polygon · MultiPolygon · EWKB · Z 있어도) → [[바깥 고리 (n,2), 구멍…], …]"""
    out = []

    def geom(o):
        e = '<' if b[o] == 1 else '>'
        t, = struct.unpack_from(e + 'I', b, o + 1); o += 5
        has_z = bool(t & 0x80000000) or 1000 <= (t & 0xFFFF) < 2000
        if t & 0x20000000:
            o += 4
        base = (t & 0xFFFF) % 1000
        dim = 3 if has_z else 2
        if base == 3:
            n, = struct.unpack_from(e + 'I', b, o); o += 4
            rings = []
            for _ in range(n):
                m, = struct.unpack_from(e + 'I', b, o); o += 4
                a = np.frombuffer(b, e + 'f8', m * dim, o).reshape(m, dim)[:, :2].astype(float); o += m * dim * 8
                rings.append(a)
            if rings and len(rings[0]) >= 4:
                out.append(rings)
        elif base in (6, 7):
            n, = struct.unpack_from(e + 'I', b, o); o += 4
            for _ in range(n):
                o = geom(o)
        else:
            raise ValueError('도형 꼴 %d' % base)
        return o
    geom(0)
    return out


def fetch_forest(crs, box, timeout=120):
    """box (E0, N0, E1, N1 · crs) → [{rings [(n,2) crs 좌표 …], frtp, koftr, dnst, height, dm, fror}] · API 없음 · 안 닿음 = RuntimeError."""
    base = gisapi_base()
    if not base:
        raise RuntimeError('임상도 주소 없음')
    import pyproj
    tf = pyproj.Transformer.from_crs(crs, 'EPSG:5186', always_xy=True) if crs != 'EPSG:5186' else None
    tb = pyproj.Transformer.from_crs('EPSG:5186', crs, always_xy=True) if tf else None
    x0, y0, x1, y1 = [float(v) for v in box]
    if tf:
        xs, ys = tf.transform([x0, x1, x1, x0], [y0, y0, y1, y1])
        x0, x1, y0, y1 = min(xs), max(xs), min(ys), max(ys)
    bb = '%.2f,%.2f,%.2f,%.2f' % (x0, y0, x1, y1)

    def get(path, t):
        return urllib.request.urlopen(urllib.request.Request(base + path, headers={'User-Agent': 'dh'}), timeout=t)
    try:
        get('/health', 4).read()
    except Exception:                                    # noqa: BLE001
        raise RuntimeError('임상도 서버 안 닿음 (회사망에서만)')
    try:
        n = int(json.loads(get('/v1/features/count?layer=%s&bbox=%s' % (FOREST_LAYER, bb), 30).read().decode('utf-8')).get('count') or 0)
    except Exception as ex:                              # noqa: BLE001
        raise RuntimeError('임상도 개수 못 받음 (%s)' % type(ex).__name__)
    if n == 0:
        return []
    if n > FOREST_MAX:
        raise RuntimeError('임상도 너무 많음 (%d개)' % n)
    out, after, seen, names = [], None, set(), []
    for _ in range(1000):
        r = get('/v1/features/wkb?layer=%s&bbox=%s&count=10000%s' % (FOREST_LAYER, bb, '' if after is None else '&after=%s' % after), timeout)
        end = None
        for ln in r:
            ln = ln.strip()
            if not ln:
                continue
            d = json.loads(ln.decode('utf-8'))
            t = d.get('type')
            if t == 'schema':
                names = [f.get('name') for f in d.get('fields') or []]
            elif t == 'feature':
                a = dict(zip(names, d.get('attrs') or []))
                if a.get('gid') in seen:
                    continue
                seen.add(a.get('gid'))
                try:
                    polys = _wkb_polys(base64.b64decode(d['wkb']))
                except Exception:                        # noqa: BLE001
                    continue
                for rings in polys:
                    if tb:
                        rings = [np.stack(tb.transform(q[:, 0], q[:, 1]), 1) for q in rings]
                    out.append({'rings': rings, 'frtp': str(a.get('frtp_cd') or '').strip(), 'koftr': str(a.get('koftr_grou') or '').strip(),
                                'dnst': str(a.get('dnst_cd') or '').strip(), 'height': str(a.get('height') or '').strip(), 'dm': str(a.get('dmcls_cd') or '').strip(),
                                'fror': str(a.get('fror_cd') or '').strip()})
            elif t == 'end':
                end = d
            elif t == 'error':
                raise RuntimeError('임상도 오류 — %s' % str(d.get('message') or d)[:80])
        if end is None:
            raise RuntimeError('임상도 답이 끊김')
        after = end.get('next_after')
        if after is None:
            break
    return out


# ---- 임상도 코드 → 나무 (DH.Grading.Core/Forest/ForestCodes.cs 와 같은 규칙)
def _kind(koftr, frtp):
    """→ 'con' | 'con2' | 'broad' | 'broad2' | 'bamboo' | 'mix'"""
    try:
        k = int(koftr)
    except ValueError:
        k = 0
    if k in (11, 14, 15, 10):
        return 'con'
    if k in (13, 16, 19, 12, 17, 18, 20):
        return 'con2'
    if k in (31, 32, 33, 34, 38, 41, 39, 46, 47):
        return 'broad'
    if k in (30, 35, 36, 40, 42, 43, 48, 21, 37, 44, 45, 49) or 60 <= k <= 68:
        return 'broad2'
    if k == 78:
        return 'bamboo'
    if k == 77:
        return 'mix'
    return {'1': 'con', '2': 'broad2', '3': 'mix', '4': 'bamboo'}.get(frtp, 'broad2')


def _height_range(height, dm, frtp):
    try:
        h = int(height)
    except ValueError:
        h = None
    if h == 0:
        return None                                      # 1 m 미만 = 안 심음
    if h is not None and 0 < h <= 40:
        return (39.0, 42.0) if h >= 40 else (max(0.5, h - 1.0), h + 1.0)
    if frtp == '4':
        return (8.0, 14.0)
    return {'0': (2.0, 6.0), '1': (6.0, 12.0), '2': (12.0, 18.0), '3': (18.0, 24.0)}.get(dm, (6.0, 12.0))


def _crown(kind, h, dm):
    w = 1.5 if kind == 'bamboo' else 0.28 * h + 0.8 if kind in ('con', 'con2') else 0.45 * h + 1.0
    w *= 0.9 if dm == '1' else 1.15 if dm == '3' else 1.0
    return min(25.0, w)


def _hash01(ix, iy, salt):
    """칸 번호 → 0 ~ 1 (늘 같은 값 · numpy 배열)"""
    h = (ix.astype(np.uint64) * np.uint64(0x9E3779B97F4A7C15)) ^ (iy.astype(np.uint64) * np.uint64(0xC2B2AE3D27D4EB4F)) ^ np.uint64(salt * 0x165667B19E3779F9 & 0xFFFFFFFFFFFFFFFF)
    h ^= h >> np.uint64(30); h *= np.uint64(0xBF58476D1CE4E5B9); h ^= h >> np.uint64(27); h *= np.uint64(0x94D049BB133111EB); h ^= h >> np.uint64(31)
    return (h >> np.uint64(11)).astype(np.float64) / float(1 << 53)


def scatter_trees(stands, box, ok, density=1.0):
    """임상도 면 → 나무 [(E, N, 키, 수관 폭, 모양)] 배열들. ok(E, N) = 심어도 되는 자리 (범위 안 · 건물 · 도로 아님)."""
    from .mapdesign import in_poly
    E, N, H, W, K = [], [], [], [], []
    names = ['con', 'con2', 'broad', 'broad2', 'bamboo']
    for st in stands:
        hr = _height_range(st['height'], st['dm'], st['frtp'])
        if hr is None:
            continue
        kind = _kind(st['koftr'], st['frtp'])
        hm = (hr[0] + hr[1]) / 2
        wavg = (_crown('con', hm, st['dm']) + _crown('broad', hm, st['dm'])) / 2 if kind == 'mix' else _crown(kind, hm, st['dm'])
        cover = {'A': 0.45, 'B': 0.65}.get(st['dnst'], 0.85)
        s = round(min(28.0, max(2.5, wavg / math.sqrt(cover) / math.sqrt(density))) / 0.5) * 0.5
        R = st['rings'][0]
        x0, y0, x1, y1 = max(R[:, 0].min(), box[0]), max(R[:, 1].min(), box[1]), min(R[:, 0].max(), box[2]), min(R[:, 1].max(), box[3])
        if x1 <= x0 or y1 <= y0:
            continue
        ix = np.arange(int(math.floor(x0 / s)), int(math.ceil(x1 / s)) + 1); iy = np.arange(int(math.floor(y0 / s)), int(math.ceil(y1 / s)) + 1)
        if len(ix) * len(iy) > 4_000_000:
            continue
        IX, IY = np.meshgrid(ix, iy)
        IX, IY = IX.ravel(), IY.ravel()
        j = 0.2 if st['fror'] == '1' else 0.45             # 인공림 = 줄 맞춤 · 천연림 = 흩어짐
        x = (IX + 0.5 + (_hash01(IX, IY, 1) - 0.5) * 2 * j) * s
        y = (IY + 0.5 + (_hash01(IX, IY, 2) - 0.5) * 2 * j) * s
        m = in_poly(R, x, y)
        for hole in st['rings'][1:]:
            m &= ~in_poly(hole, x, y)
        if not m.any():
            continue
        m &= ok(x, y)
        if not m.any():
            continue
        IX, IY, x, y = IX[m], IY[m], x[m], y[m]
        h = hr[0] + (hr[1] - hr[0]) * _hash01(IX, IY, 3)
        if kind == 'mix':
            kk = np.where(_hash01(IX, IY, 4) < 0.5, 0, 3)
        else:
            kk = np.full(len(x), names.index(kind))
        w = np.array([_crown(names[q], hh, st['dm']) for q, hh in zip(kk, h)]) * (0.85 + 0.3 * _hash01(IX, IY, 5))
        E.append(x); N.append(y); H.append(h); W.append(np.minimum(w, s * 1.6)); K.append(kk)
    if not E:
        z = np.zeros(0)
        return z, z, z, z, z.astype(int)
    return np.concatenate(E), np.concatenate(N), np.concatenate(H), np.concatenate(W), np.concatenate(K).astype(int)


def _tree_templates():
    """모양마다 단위 나무 (밑동 0 · 키 1 · 수관 반지름 1) 꼭짓점 (m,3) · uv (m,2) — 세모마다 셋.

    나무 = 옆에서 본 나무 그림을 세 방향으로 엇갈려 세운 판 (어느 쪽에서 봐도 나무 꼴) + 수관 속 · 윗면을 채우는 잎 뭉치 판 (위 · 비스듬히 볼 때)."""
    rng = np.random.default_rng(11)

    def quad(P4, name, flip=False):
        u0, v0, u1, v1 = _cell(*TREE_CELL[name])
        if flip:
            u0, u1 = u1, u0
        T4 = [(u0, v1), (u1, v1), (u1, v0), (u0, v0)]     # 왼쪽 아래 · 오른쪽 아래 · 오른쪽 위 · 왼쪽 위
        return [P4[i] for i in (0, 1, 2, 0, 2, 3)], [T4[i] for i in (0, 1, 2, 0, 2, 3)]

    def cross(name, n=3):
        hw = 1.0 / TREE_SPAN[name]                        # 그림 한 칸의 반폭 (수관 반지름 = 1)
        P, T = [], []
        for k in range(n):
            a = math.pi * k / n + 0.3
            c, s = math.cos(a) * hw, math.sin(a) * hw
            p, t = quad([(-c, -s, 0.0), (c, s, 0.0), (c, s, 1.0), (-c, -s, 1.0)], name, flip=k % 2 == 1)
            P += p; T += t
        return P, T

    def card(cx, cy, cz, size, nrm, name, zs):
        """가운데 (cx, cy, cz) · 법선 nrm 인 네모 판 (한 변 2·size · 높이 쪽은 zs 배 — 키와 반지름 단위가 달라서)"""
        n = np.array(nrm, float); n /= np.linalg.norm(n)
        a = np.cross(n, (0, 0, 1.0)); a = a / np.linalg.norm(a) if np.linalg.norm(a) > 1e-6 else np.array((1.0, 0, 0))
        b = np.cross(n, a)
        q = [np.array((cx, cy, cz)) + (sa * a + sb * b) * size * np.array((1, 1, zs)) for sa, sb in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
        return quad([tuple(v) for v in q], name)

    def join(*parts):
        P = sum((p[0] for p in parts), []); T = sum((p[1] for p in parts), [])
        return np.array(P, np.float64), np.array(T, np.float32)

    def crown_cards(name, zc, zr, rr, n, size):
        out = []
        for k in range(n):
            a = 2 * math.pi * k / n + rng.uniform(-0.3, 0.3); e = rng.uniform(0.15, 0.9)
            nx, ny, nz = math.cos(a) * math.cos(e), math.sin(a) * math.cos(e), math.sin(e)
            out.append(card(nx * rr * 0.5, ny * rr * 0.5, zc + nz * zr * 0.55, size, (nx, ny, nz + 0.35), name, zr / max(rr, 1e-6) * 0.8))
        return out
    top = lambda z, size, name: card(0, 0, z, size, (0.05, 0.03, 1.0), name, 1.0)      # noqa: E731 — 위에서 볼 때 보이는 판
    out = {}                                              # 수종 → [꼴마다 (꼭짓점, uv)] · 세모: 침엽 8 · 활엽 12 · 대 6 (꼴이 늘어도 그대로)
    out['con'] = [join(cross('con_%d' % v, 2), top(0.9, 0.78, 'needle_%d' % (v % 2)), top(0.7, 1.05, 'needle_%d' % ((v + 1) % 2))) for v in range(3)]
    out['con2'] = [join(cross('con2_%d' % v, 2), top(0.72, 0.55, 'needle_%d' % (v % 2)), top(0.34, 1.0, 'needle_%d' % ((v + 1) % 2))) for v in range(3)]
    out['broad'] = [join(cross('broad_%d' % v, 2), top(0.9, 0.8, 'leaf_%d' % (v % 2)), top(0.72, 1.08, 'leaf_%d' % ((v + 1) % 2)),
                         *crown_cards('leaf_%d' % (v % 2), 0.62, 0.3, 0.9, 2, 0.6)) for v in range(3)]
    out['broad2'] = [join(cross('broad2_%d' % v, 2), top(0.9, 0.7, 'leaf_%d' % (v % 2)), top(0.66, 1.05, 'leaf_%d' % ((v + 1) % 2)),
                          *crown_cards('leaf_%d' % ((v + 1) % 2), 0.58, 0.36, 0.85, 2, 0.55)) for v in range(2)]
    out['bamboo'] = [join(cross('bamboo_0', 2), top(0.86, 0.8, 'leaf_0'))]
    return [out[k] for k in ('con', 'con2', 'broad', 'broad2', 'bamboo')]


def tree_mesh(E, N, Z, H, W, K, origin, chunk=30000):
    """나무들 → 조각 [(pos float32 (n,3), uv float32 (n,2))…] (조각마다 chunk 그루)"""
    T = _tree_templates()
    out = []
    order = np.argsort((np.floor(E / 256.0) * 100003 + np.floor(N / 256.0)).astype(np.int64), kind='stable')   # 가까운 것끼리 한 조각
    for s in range(0, len(order), chunk):
        idx = order[s:s + chunk]
        P, U = [], []
        for k in range(len(T)):
            mk = idx[K[idx] == k]
            if not len(mk):
                continue
            hx, hy = np.floor(E[mk] * 10).astype(np.int64), np.floor(N[mk] * 10).astype(np.int64)
            var = np.minimum((_hash01(hx, hy, 8) * len(T[k])).astype(int), len(T[k]) - 1)       # 그루마다 꼴 고름 (늘 같은 값)
            for v in range(len(T[k])):
                m = mk[var == v]
                if not len(m):
                    continue
                tp, tu = T[k][v]
                rot = _hash01(np.floor(E[m] * 10).astype(np.int64), np.floor(N[m] * 10).astype(np.int64), 9) * 2 * math.pi
                c, sn = np.cos(rot)[:, None], np.sin(rot)[:, None]
                r = (W[m] / 2)[:, None]
                x = (tp[None, :, 0] * c - tp[None, :, 1] * sn) * r + (E[m] - origin[0])[:, None]
                y = (tp[None, :, 0] * sn + tp[None, :, 1] * c) * r + (N[m] - origin[1])[:, None]
                z = tp[None, :, 2] * H[m][:, None] + (Z[m] - 0.3 - origin[2])[:, None]
                P.append(np.stack([x, y, z], -1).reshape(-1, 3)); U.append(np.broadcast_to(tu[None], (len(m),) + tu.shape).reshape(-1, 2))
        if P:
            out.append((np.concatenate(P).astype(np.float32), np.concatenate(U).astype(np.float32)))
    return out
