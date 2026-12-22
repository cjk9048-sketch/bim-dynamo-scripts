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
import time
import urllib.parse
import urllib.request
from concurrent.futures import ThreadPoolExecutor

import numpy as np

from .cadastral import CadError, _btxt, _get, split_box

FLOOR_H = 3.5


def EMIT(pct, label):                    # 진행 줄 — mapdesign 이 «걸리는 시간에 맞춘 막대 · 남은 시간» 으로 바꿔 끼움 (Prog.emit)
    print('@진행 %.1f -1 %s' % (pct, label), flush=True)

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
TREE_VARS = {'con': 3, 'con2': 3, 'broad': 3, 'broad2': 2, 'bamboo': 1, 'leaf': 2, 'needle': 1, 'grass': 1}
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
    # ---- 풀 (JACK 1221 «임상도에 없는데 위성에 녹지인 곳은 풀로») — 아래에서 부채꼴로 뻗은 잎 줄기
    im, d = cell('grass_0', (72, 100, 54))
    for _ in range(900):
        x0 = 256 + rng.normal(0, 120)
        ang = rng.normal(0, 0.5); L = rng.uniform(120, 440)
        g = rng.uniform(0.5, 1.05)                         # 차분한 풀색 (땅 그림보다 튀지 않게)
        col = tuple(int(min(255, v * g)) for v in hue((74, 104, 54), 0.1)) + (255,)
        pts = [(x0 + math.sin(ang) * L * t + math.sin(ang * 2.5) * 30 * t * t, 508 - math.cos(ang) * L * t) for t in np.linspace(0, 1, 7)]
        d.line(pts, fill=col, width=int(rng.uniform(4, 9)))
    TREE_SPAN['grass_0'] = 0.9
    put('grass_0', im)
    # ---- 위에서 본 수관 (활엽 · 침엽) — 수관 윗면을 채우는 판
    for v in range(2):
        base = hue((80, 124, 50), 0.07)
        im, d = cell('leaf_%d' % v, base)
        P = []
        for _ in range(16):
            a, q = rng.uniform(0, 2 * math.pi), math.sqrt(rng.random()) * 0.6
            P += clump(256 + math.cos(a) * q * 230, 256 + math.sin(a) * q * 230, 80, 80, 300, 0.8 + 0.2 * rng.random())
        dabs(d, P, base, 0.45, 1.28)
        put('leaf_%d' % v, im)
        if v:
            continue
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


def bldg_photo_fit(R, pix):
    """외곽선 R (n,2) 이 위성사진 속 지붕과 맞는 정도 (클수록 맞음) · 못 재면 None.
    = 바로 바깥 띠 (0 ~ 1.5 m) 색이 안쪽 지붕 색 (가운데값) 과 다른 정도 − 안쪽 (1 m 들여) 색의 흩어짐.
    지붕을 딱 감싼 외곽선 = 안은 고르고 바깥은 다름 → 큼 · 마당 · 옆 건물 · 땅에 걸친 외곽선 = 안이 섞이고 바깥과 비슷 → 작음.
    (JACK 1222 계측: 안팎 1.2 m 한 점 색 차이 · 변 위 밝기 기울기는 마당 · 그늘 경계에 걸린 옛 기록을 더 높게 쳐서 틀림 — scratchpad bldg 표)"""
    from PIL import Image, ImageDraw, ImageFilter
    R = np.asarray(R, float)
    e0, n0, e1, n1 = R[:, 0].min() - 4, R[:, 1].min() - 4, R[:, 0].max() + 4, R[:, 1].max() + 4
    ppm = 4.0 if max(e1 - e0, n1 - n0) < 120 else 2.0
    w, h = int((e1 - e0) * ppm), int((n1 - n0) * ppm)
    if pix is None or w < 9 or h < 9:
        return None
    im = pix(e0, n0, e1, n1, w, h)
    if im is None:
        return None
    im = np.asarray(im, np.float32)
    m = Image.new('L', (w, h), 0)
    ImageDraw.Draw(m).polygon([((x - e0) * ppm, (n1 - y) * ppm) for x, y in R], fill=255)
    r_in, r_out = max(1, int(round(1.0 * ppm))), max(1, int(round(1.5 * ppm)))
    P0 = np.asarray(m) > 0
    I = np.asarray(m.filter(ImageFilter.MinFilter(2 * r_in + 1))) > 0
    if I.sum() < 20:
        I = P0
    if I.sum() < 8:
        return None
    band = (np.asarray(m.filter(ImageFilter.MaxFilter(2 * r_out + 1))) > 0) & ~P0
    if band.sum() < 8:
        return None
    med = np.median(im[I], 0)
    sd_in = float(np.sqrt(((im[I] - med) ** 2).sum(-1)).mean())
    d_out = float(np.sqrt(((im[band] - med) ** 2).sum(-1)).mean())
    return d_out - sd_in


def dedupe_buildings(B, pix=None, over=0.3, info=None):
    """같은 건물이 두 번 든 것 (건물 자료에 옛 · 새 기록이 함께 있음 — 하나가 옮겨지거나 돌아간 채 겹쳐 보임 · JACK 1222 스샷) 을 하나만 남김 → (남긴 목록, 뺀 수)
    두 건물이 작은 쪽 넓이의 over (30 %) 넘게 겹치면 겹친 짝. 짝마다:
      · 넓이가 비슷함 (작은 쪽 / 큰 쪽 ≥ 0.5) = 같은 건물의 두 기록 → **위성사진과 더 맞는 쪽** (bldg_photo_fit) 을 남김.
        셋 이상 얽혀도 사진 점수 높은 것부터 차례로 남기고 이미 남긴 것과 겹친 짝은 뺌. 점수 차가 작으면 (8 아래 · 또는 15 % 아래) 그래도 점수 높은 쪽 · info['ambig'] 로 셈.
      · 작은 것이 큰 것에 걸침 (넓이 비 < 0.5) = 큰 건물의 한 조각 (지붕 위 · 증축부 · 옛 일부 기록) → 큰 쪽이 남아 있으면 작은 것을 뺌
        (3D 에서 큰 건물 속에 묻히거나 비뚤게 삐져나옴 · 작은 조각 점수가 높게 나와도 큰 건물 전체 외곽선이 맞는 경우가 많음 — 계측 묶음 G19 · G7 · G13).
        먼저 같은 크기 짝을 정리하고 (그때 빠진 큰 기록 안의 조각은 살림 — 가 현장 G0 #5) 그다음에 조각을 봄.
    pix = 사진 읽기 f(e0, n0, e1, n1, w, h) · 없으면 점수 = 넓이 (같으면 층수 많은 쪽).
    info (dict · 선택) ← groups (겹친 묶음 수) · ambig (애매 판정 수) · dropped.  못 셈 (도형 오류 · shapely 없음) = 그대로."""
    if info is not None:
        info.update(groups=0, ambig=0, dropped=0)
    try:
        from shapely.geometry import Polygon
    except Exception:                                    # noqa: BLE001
        return B, 0
    G = []
    for q in B:
        try:
            g = Polygon(np.asarray(q['ring'], float)).buffer(0)
            G.append(g if g.area > 1.0 else None)
        except Exception:                                # noqa: BLE001
            G.append(None)
    ok = [i for i in range(len(B)) if G[i] is not None]
    if len(ok) < 2:
        return B, 0
    bx = np.array([G[i].bounds for i in ok])             # 경계 네모로 먼저 거름 (shapely 판과 상관없이)
    dup, part = [], []                                    # dup = (i, j) 같은 건물 두 기록 · part = (작은, 큰)
    for a_, i in enumerate(ok):
        hit = np.nonzero((bx[a_ + 1:, 0] < bx[a_, 2]) & (bx[a_ + 1:, 2] > bx[a_, 0]) & (bx[a_ + 1:, 1] < bx[a_, 3]) & (bx[a_ + 1:, 3] > bx[a_, 1]))[0]
        for b_ in hit:
            j = ok[a_ + 1 + int(b_)]
            try:
                x = G[i].intersection(G[j]).area
            except Exception:                            # noqa: BLE001
                continue
            s, l = (i, j) if G[i].area <= G[j].area else (j, i)
            if x <= over * G[s].area:
                continue
            if G[s].area < 0.5 * G[l].area:               # 넓이가 절반도 안 되는 것이 30 % 넘게 걸침 = 큰 건물의 조각 (계측 G13: 31 m² 조각이 점수 0.1 차로 121 m² 본체를 이김)
                part.append((s, l))
            else:
                dup.append((i, j))
    if not dup and not part:
        return B, 0
    par = {}

    def root(i):
        while par.get(i, i) != i:
            i = par[i]
        return i
    for i, j in dup + part:
        par[root(i)] = root(j)
    memo = {}

    def score(i):
        if i not in memo:
            v = None
            if pix is not None:
                try:
                    v = bldg_photo_fit(B[i]['ring'], pix)
                except Exception:                        # noqa: BLE001
                    v = None
            memo[i] = (v if v is not None else -1e3, G[i].area, int(B[i].get('floors') or 0)) if pix is not None else (G[i].area, int(B[i].get('floors') or 0), 0)
        return memo[i]
    drop, ambig = set(), 0
    nb = {}
    for i, j in dup:
        nb.setdefault(i, []).append(j); nb.setdefault(j, []).append(i)
    kept = set()
    for i in sorted(nb, key=lambda i: score(i), reverse=True):     # 사진 점수 높은 것부터
        win = [j for j in nb[i] if j in kept]
        if not win:
            kept.add(i); continue
        drop.add(i)
        if pix is not None:
            a, b = score(win[0])[0], score(i)[0]
            if a - b < max(8.0, 0.15 * abs(a)):
                ambig += 1
    for s, l in part:                                     # 큰 건물 안의 조각 = 큰 쪽이 남아 있으면 뺌
        if l not in drop:
            drop.add(s)
    if info is not None:
        info.update(groups=len({root(i) for p in dup + part for i in p}), ambig=ambig, dropped=len(drop))
    return [q for i, q in enumerate(B) if i not in drop], len(drop)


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
        def ruv(x, y):                                    # 지붕 사진 (BuildingSkins 가 오려 둔 조각) 에서 이 자리
            e0, n0, e1, n1, a0, b0, a1, b1 = sk['roof']
            return (a0 + (a1 - a0) * min(1.0, max(0.0, (x - e0) / (e1 - e0))), b0 + (b1 - b0) * min(1.0, max(0.0, (n1 - y) / (n1 - n0))))
        kind = sk.get('kind') if sk else None
        ob = obb(R) if kind in ('house', 'factory', 'green') else None
        if ob and ob[4] >= 0.95 and ob[3] >= 1.5:         # **네모인** 집 · 공장 · 하우스만 박공 지붕 (JACK 1221 스샷: ㄱ자 · 다각형 건물에 네모 지붕이 얹혀 튀어나옴 — 0.8 → 0.95 · 그 밖은 바닥 꼴대로 평지붕)
            c0, u, ha, hb, _ = ob
            v = np.array((-u[1], u[0]))
            rise = min({'house': 0.42, 'factory': 0.16, 'green': 0.5}[kind] * hb, {'house': 2.6, 'factory': 2.2, 'green': 2.4}[kind])
            ov = 0.35 if kind == 'house' else 0.15       # 처마 내밂
            e = [c0 + u * sa * (ha + ov) + v * sb * (hb + ov) for sa, sb in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
            r0, r1 = c0 - u * (ha + ov), c0 + u * (ha + ov)
            zt, ze = top + rise, top - ov * rise / max(hb, 1e-6)
            quads = [((e[0], ze), (e[1], ze), (r1, zt), (r0, zt)), ((e[2], ze), (e[3], ze), (r0, zt), (r1, zt))]
            a0, b0, a1, b1 = sk['roofc']
            au = a0 + (a1 - a0) * min(1.0, max(0.2, 2 * ha / 24.0))                 # 골 무늬가 긴 건물에서 늘어지지 않게 (24 m = 한 칸)
            quv = [(a0, b1), (au, b1), (au, b0), (a0, b0)]                           # 처마 = 아래 · 용마루 = 위
            for q in quads:
                for t in (0, 1, 2, 0, 2, 3):
                    pos.append((q[t][0][0], q[t][0][1], q[t][1]))
                    uv.append(ruv(q[t][0][0], q[t][0][1]) if 'roof' in sk else quv[t])      # AI 가 맞춘 건물 = 그 자리 사진 (위에서 본 그대로 얹힘)
            wu0, wv0, wu1, wv1 = sk['wall']
            for sa in (-1, 1):                            # 박공 벽 (세모)
                g = [c0 + u * sa * ha - v * hb, c0 + u * sa * ha + v * hb, c0 + u * sa * ha]
                for pt, zz in ((g[0], top), (g[1], top), (g[2], top + rise)):
                    pos.append((pt[0], pt[1], zz)); uv.append((wu0 + (wu1 - wu0) * 0.05, wv0 + (wv1 - wv0) * 0.02))
            top_flat = False
        else:
            top_flat = True
        u0, v0, u1, v1 = _cell(rc, rr)
        mn, sz = R.min(0), np.maximum(R.max(0) - R.min(0), 1e-6)
        for i, j, k in (earclip(R) if top_flat else []):
            for t in (i, j, k):
                pos.append((R[t, 0], R[t, 1], top))
                if sk and 'roof' in sk:                   # AI 가 맞춘 건물 = 그 자리 사진
                    uv.append(ruv(R[t, 0], R[t, 1]))
                    continue
                if sk:                                    # 못 맞춘 건물 = 읽은 지붕 색 (민 무늬)
                    u0, v0, u1, v1 = sk['roofc_flat']
                uv.append((u0 + (u1 - u0) * (R[t, 0] - mn[0]) / max(sz), v0 + (v1 - v0) * (R[t, 1] - mn[1]) / max(sz)))
        foot.append((R, z0, top - z0))
    out = {}
    for pg, (pos, uv) in pages.items():
        if pos:
            out[pg] = ((np.array(pos, np.float64) - np.array(origin, np.float64)).astype(np.float32), np.array(uv, np.float32))
    return out, foot


KINDS = ('apt', 'house', 'flat', 'factory', 'green')
KIND_KO = {'apt': '아파트 · 고층', 'house': '경사 지붕 집', 'flat': '평지붕 건물', 'factory': '공장 · 창고', 'green': '비닐하우스'}
# 벽 색 = 지붕 색을 종류마다 다른 바탕색 쪽으로 섞음 (위에서 찍은 그림이라 벽은 안 보임 → 종류에 어울리는 색으로 어림 · 지붕 색 몫, 바탕색)
WALL_MIX = {'apt': (0.22, (224, 222, 216)), 'house': (0.32, (228, 221, 206)), 'flat': (0.5, (208, 203, 194)), 'factory': (0.78, (198, 200, 202)), 'green': (0.9, (214, 220, 222))}


def obb(R):
    """다각형을 감싸는 가장 작은 기운 네모 → (가운데, 긴 쪽 단위벡터, 긴 반길이, 짧은 반길이, 채움 비율)"""
    best = None
    for i in range(len(R)):
        d = R[(i + 1) % len(R)] - R[i]
        L = float(np.hypot(*d))
        if L < 0.3:
            continue
        u = d / L; v = np.array((-u[1], u[0]))
        a, b = R @ u, R @ v
        w, h = a.max() - a.min(), b.max() - b.min()
        if best is None or w * h < best[0]:
            best = (w * h, u, v, (a.max() + a.min()) / 2, (b.max() + b.min()) / 2, w / 2, h / 2)
    if best is None:
        return None
    area, u, v, ca, cb, ha, hb = best
    pa = 0.5 * abs(float(np.sum(R[:, 0] * np.roll(R[:, 1], -1) - np.roll(R[:, 0], -1) * R[:, 1])))
    c = u * ca + v * cb
    if hb > ha:
        u, v, ha, hb = v, -u, hb, ha
    return c, u, ha, hb, pa / max(area, 1e-9)


def guess_kinds(blds, cols):
    """AI 엔진이 없을 때 — 층수 · 넓이 · 꼴 · 색으로 어림 (정확도 낮음)"""
    out = {}
    for i, b in enumerate(blds):
        R = b['ring']
        area = 0.5 * abs(float(np.sum(R[:, 0] * np.roll(R[:, 1], -1) - np.roll(R[:, 0], -1) * R[:, 1])))
        o = obb(R)
        c = cols.get(i, np.array((128, 128, 128.0)))
        sat = float(c.max() - c.min())
        if b['floors'] >= 6:
            k = 'apt'
        elif area > 600 and b['floors'] <= 2:
            k = 'factory'
        elif b['floors'] <= 2 and area < 220 and sat > 28 and o and o[4] > 0.8:
            k = 'house'                                   # 작고 색 있는 네모 = 색 지붕 집
        else:
            k = 'flat'
        out[i] = (k, 0.0)
    return out


def ai_scene(blds, satf, work, say=lambda s: None, timeout=1800):
    """AI 가 위성사진을 보고 건물마다 자리 · 색 · 종류를 정함 (roadview/ai_scene.py · SAM + CLIP · 이 PC 안에서만) → {i: {dx, dy, iou, col, kind, conf}}. 엔진 없음 · 실패 = None.

    satf = {(iy, ix): (조각 그림 파일, e0, n0, 한 변 m)} · dx dy = 자료의 바닥 다각형을 사진 속 지붕에 맞추려면 옮길 거리 (m · 동 · 북 +) · iou = 겹침 (0.5 넘으면 맞춘 것)"""
    import shutil
    import subprocess
    try:
        from . import ai_budae as AB
        if not AB.status().get('ready'):
            return None
        d = os.path.join(work, 'bldg_ai')
        shutil.rmtree(d, ignore_errors=True)
        os.makedirs(d)
        job, outf = os.path.join(d, 'job.json'), os.path.join(d, 'out.json')
        with open(job, 'w', encoding='utf-8') as fp:
            json.dump({'tiles': [{'file': f, 'e0': float(e0), 'n0': float(n0), 'size': float(ts)} for (f, e0, n0, ts) in satf.values()],
                       'blds': [{'i': i, 'ring': [[float(x), float(y)] for x, y in b['ring']]} for i, b in enumerate(blds)],
                       'sam': os.environ.get('RV_AI_SAM') or AB.MODELS['sam'], 'clip': os.environ.get('RV_AI_CLIP') or AB.MODELS['clip'], 'out': outf}, fp)      # env = 개발 (모델 견주기)
        env = AB._env(); env['HF_HUB_OFFLINE'] = '1'
        pr = subprocess.Popen([str(AB._py()), str(AB._base() / 'ai_scene.py'), '--job', job], stdout=subprocess.PIPE, stderr=subprocess.STDOUT, env=env,
                              creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
        last, t0 = '', time.time()
        for raw in iter(pr.stdout.readline, b''):
            ln = raw.decode('utf-8', 'replace').rstrip()
            if ln.startswith('@진행'):
                q = ln.split(' ', 3)
                EMIT(93.0 + 2.5 * float(q[1]) / 100.0, q[3] if len(q) > 3 else 'AI')
            elif ln:
                last = ln
            if time.time() - t0 > timeout:
                pr.kill()
                break
        pr.wait()
        if pr.returncode != 0 or not os.path.exists(outf):
            say('  ⚠ AI 건물 맞춤 실패 → 어림 (%s)' % last[:80])
            return None
        r = json.load(open(outf, encoding='utf-8'))
        say('  ' + last)
        out = {}
        for k, v in r['b'].items():                       # 종류 = 확률 높은 차례로 보되 층수 · 넓이 · 꼴에 안 맞는 것은 건너뜀 (위에서 본 그림만으로는 높이 · 크기를 모름)
            i = int(k)
            R = blds[i]['ring']; fl = blds[i]['floors']
            area = 0.5 * abs(float(np.sum(R[:, 0] * np.roll(R[:, 1], -1) - np.roll(R[:, 0], -1) * R[:, 1])))
            ob = obb(R)
            long_ = ob[2] / max(ob[3], 0.1) if ob else 1.0
            kind, conf = 'flat', 0.0
            for pp, kd in sorted(zip(v.get('p') or [], r['keys']), reverse=True):
                if kd == 'apt' and fl < 5:
                    continue
                if kd == 'green' and not (fl <= 1 and area >= 80 and long_ >= 2.5 and pp >= 0.5):
                    continue
                if kd == 'factory' and not (fl <= 3 and area >= 80):
                    continue
                if kd == 'house' and fl > 2:
                    continue
                kind, conf = kd, float(pp)
                break
            out[i] = {'dx': float(v.get('dx', 0)), 'dy': float(v.get('dy', 0)), 'iou': float(v.get('iou', 0)), 'col': v.get('col'), 'kind': kind, 'conf': conf}
        shutil.rmtree(d, ignore_errors=True)
        return out
    except Exception as ex:                              # noqa: BLE001
        say('  ⚠ AI 건물 맞춤 못 함 → 어림 (%s)' % (str(ex)[:60] or type(ex).__name__))
        return None


def roof_color(im):
    """건물 둘레 위성 그림 → 지붕 색 (JACK 1221 «지붕 색상을 인식해서 같은 색으로 칠해야»).

    화소 색을 4 무리로 묶고 (k-평균), 풀 · 나무 (어두운 녹색) · 그림자 (아주 어두움) 무리는 빼고, 가운데 쪽에 많은 큰 무리의 색을 고름."""
    h, w = im.shape[:2]
    st = max(1, int(max(h, w) / 64))
    A = im[::st, ::st].astype(np.float32)
    hh, ww = A.shape[:2]
    yy, xx = np.mgrid[0:hh, 0:ww]
    cen = 1.0 - np.clip(np.hypot((xx - ww / 2) / (ww / 2 + 1e-6), (yy - hh / 2) / (hh / 2 + 1e-6)), 0, 1) * 0.75       # 가운데 화소에 무게
    X, Wt = A.reshape(-1, 3), cen.reshape(-1)
    K = min(4, len(X))
    C = X[np.linspace(0, len(X) - 1, K).astype(int)].copy()
    for _ in range(10):
        lab = np.argmin(((X[:, None] - C[None]) ** 2).sum(-1), 1)
        for k in range(K):
            if (lab == k).any():
                C[k] = X[lab == k].mean(0)
    best, bs = None, -1.0
    for k in range(K):
        m = lab == k
        if not m.any():
            continue
        r, g, b = C[k]
        br = (r + g + b) / 3.0
        veg = g > r * 1.06 and g > b * 1.06 and br < 125           # 풀 · 나무 (밝은 녹색 옥상 방수는 남김)
        sc = float(Wt[m].sum()) * (0.12 if veg else 1.0) * (0.15 if br < 52 else 1.0)
        if sc > bs:
            best, bs = C[k], sc
    return np.asarray(best if best is not None else X.mean(0), float)


class BuildingSkins:
    """건물 겉 그림을 위성지도에서 (JACK 1221 «위성지도상의 건물 색상 고려해서 · AI 로 건물 종류 판정 · 위성사진상의 집과 최대한 비슷하게»).

    지붕 = 건물 둘레 위성지도에서 지붕 색을 읽어 (roof_color) 그 색의 깨끗한 무늬로 칠함 — 오려 붙이면 건물 자료와 사진이 어긋나 풀 · 그림자가 묻음 (JACK 1221 스샷) ·
    벽 = 종류 (아파트 · 집 · 평지붕 건물 · 공장 · 비닐하우스) 마다 다른 무늬 + 그 건물 지붕 색에 맞춘 색 — 비슷한 것끼리 32가지로 묶음.
    그림 한 쪽 (PAGE²): 위 1024 줄 = 벽 무늬 (32가지 × 밝은 면 · 그늘 면) · 그 아래 = 지붕 무늬 (색 16 × 기와 · 골 판 · 민)."""
    PAGE, WALL_H, NPAL, COLS, ROOF_N, ROOF_PX = 2048, 1024, 32, 16, 16, 128
    ROOF_PHOTO = False                                    # 지붕에 사진 조각을 입힐지 (끔 — 그래픽으로)

    def __init__(self, blds, sample, res=0.25, max_px=420):
        """sample(e0, n0, e1, n1, w, h) → (h, w, 3) uint8 위성 그림 (북 = 위) 또는 None"""
        self.pages, self.skin, self.crops, self.cols, self.kinds, self.photo = [], {}, {}, {}, {}, set()
        for i, b in enumerate(blds):
            R = b['ring']
            if b.get('photo'):                            # AI 가 사진 속 지붕 자리를 찾은 건물 = 그 자리 사진을 지붕에 그대로 (tex = 사진이 놓인 쪽으로 옮길 거리)
                tx, ty = b.get('tex', (0.0, 0.0))
                e0, n0, e1, n1 = R[:, 0].min() + tx - 0.4, R[:, 1].min() + ty - 0.4, R[:, 0].max() + tx + 0.4, R[:, 1].max() + ty + 0.4
                k = min(1.0, max_px / max((e1 - e0) / res, (n1 - n0) / res))
                w, h = max(4, int((e1 - e0) / res * k)), max(4, int((n1 - n0) / res * k))
                im = sample(e0, n0, e1, n1, w, h)
                if im is not None:
                    self.crops[i] = (im, (e0 - tx, n0 - ty, e1 - tx, n1 - ty))      # 상자는 건물 좌표로 (지붕 꼭짓점 E, N 으로 바로 입힘)
                    self.cols[i] = np.array(b['col'], float) if b.get('col') else roof_color(im)
                    self.photo.add(i)
                    continue
            e0, n0, e1, n1 = R[:, 0].min() - 3.0, R[:, 1].min() - 3.0, R[:, 0].max() + 3.0, R[:, 1].max() + 3.0   # 못 맞춘 건물 = 넉넉히 보고 지붕 색만 찾음 (칠함)
            k = min(1.0, max_px / max((e1 - e0) / res, (n1 - n0) / res))
            w, h = max(4, int((e1 - e0) / res * k)), max(4, int((n1 - n0) / res * k))
            im = sample(e0, n0, e1, n1, w, h)
            if im is None:
                continue
            self.crops[i] = (im, (e0, n0, e1, n1))
            self.cols[i] = roof_color(im)

    @staticmethod
    def _wall_cell(kind, base, cw, ch, rng, var=0):
        """벽 무늬 한 칸 (가로 4칸 × 8층) — 종류마다 다름 · var = 같은 종류 안의 꼴 (JACK 1222 «옆면 창문이 너무 일관적 — 다양한 텍스처로»)
        공장 = 골판 + 띠 / 높은 띠창 / 큰 문 · 집 · 건물 = 격자 창 / 띠창 / 좁고 긴 창 둘 / 드문드문 · 창마다 밝기 · 가림막 · 틀이 조금씩 다름"""
        base = np.asarray(base, np.float32)
        cell = np.ones((ch, cw, 3), np.float32) * base + rng.normal(0, 3.0, (ch, cw, 1))
        fh, bw = ch / WALL_FLOORS, cw / WALL_BAYS
        tint = (np.array((70, 92, 112.0)), np.array((58, 70, 84.0)), np.array((92, 110, 118.0)), np.array((84, 88, 96.0)))[var % 4]      # 유리 색 (푸름 · 어두움 · 밝음 · 잿빛)
        glass = tint * 0.72 + base * 0.16

        def pane(y0, y1, x0, x1, frame=True):
            if y1 - y0 < 2 or x1 - x0 < 2:
                return
            g = glass * (0.8 + 0.4 * rng.random())
            r = rng.random()
            if r < 0.14:                                  # 가림막 (밝은 천)
                g = base * 0.55 + np.array((205, 200, 188.0)) * 0.45
            elif r < 0.24:                                # 어두운 방
                g = glass * 0.62
            cell[y0:y1, x0:x1] = g
            if r >= 0.24 and rng.random() < 0.35:         # 반쯤 내린 가림막
                cell[y0:y0 + max(1, (y1 - y0) // 3), x0:x1] = base * 0.5 + np.array((200, 196, 186.0)) * 0.5
            if frame:
                cell[y0, x0:x1] = base * 0.78; cell[y1 - 1, x0:x1] = base * 1.08
                cell[y0:y1, x0] = base * 0.8; cell[y0:y1, x1 - 1] = base * 0.8

        if kind in ('factory', 'green'):                  # 판 벽
            step = (4, 6, 3)[var % 3] if kind == 'factory' else 8
            for x in range(0, cw, step):
                cell[:, x] *= 0.9 if kind == 'factory' else 0.95
            if kind == 'green':
                return cell * 0.9 + 26
            for f in range(WALL_FLOORS):
                y = int(f * fh)
                if var % 3 == 1:                          # 높은 띠창 (층 위쪽 좁은 창 줄)
                    for bb in range(WALL_BAYS):
                        pane(y + int(fh * 0.14), y + int(fh * 0.36), int(bb * bw + bw * 0.12), int(bb * bw + bw * 0.88))
                elif var % 3 == 2 and f % 2 == 1:         # 한 층 걸러 색 띠
                    cell[y:y + max(2, int(fh * 0.3))] = base * 0.8 + np.array((40, 60, 90.0)) * 0.2
                else:
                    cell[y:y + max(2, int(fh * 0.12))] = base * 0.72
            return cell
        style = var % (3 if kind == 'house' else 4)
        for f in range(WALL_FLOORS):
            y0, y1 = int(f * fh + fh * 0.22), int(f * fh + fh * 0.72)
            if kind == 'apt':
                for bb in range(WALL_BAYS):
                    x0, x1 = int(bb * bw + bw * 0.1), int(bb * bw + bw * 0.9)
                    if style == 1 and bb % 2 == 1:        # 넓은 창 + 좁은 창 번갈아
                        x0, x1 = int(bb * bw + bw * 0.3), int(bb * bw + bw * 0.7)
                    pane(y0, y1, x0, x1, frame=style != 2)
                    cell[y0:y1, (x0 + x1) // 2] = base * 0.85
                    if style != 3:                        # 난간 줄
                        cell[y1 - 1:y1 + max(1, int(fh * 0.08)), int(bb * bw):int((bb + 1) * bw)] = base * (0.7 if style != 2 else 0.6)
            elif style == 1 and kind == 'flat':           # 띠창 (층마다 길게)
                pane(y0 + 1, y1 - 1, int(cw * 0.05), int(cw * 0.95))
                for bb in range(1, WALL_BAYS):
                    cell[y0 + 1:y1 - 1, int(bb * bw) - 1:int(bb * bw) + 1] = base * 0.75
            else:
                for bb in range(WALL_BAYS):
                    if kind == 'house' and (bb + (f if style == 2 else 0)) % 2 == 1:      # 집 = 창이 드문드문 (꼴 2 = 층마다 엇갈림)
                        continue
                    if style == 3 and rng.random() < 0.3:  # 드문드문 빈 칸
                        continue
                    m = 0.2 if kind == 'flat' else 0.26
                    x0, x1 = int(bb * bw + bw * m), int(bb * bw + bw * (1 - m))
                    if style == 2 and kind == 'flat':     # 좁고 긴 창 둘
                        w3 = max(2, int(bw * 0.2))
                        pane(y0 - 1, y1 + 1, int(bb * bw + bw * 0.16), int(bb * bw + bw * 0.16) + w3)
                        pane(y0 - 1, y1 + 1, int(bb * bw + bw * 0.62), int(bb * bw + bw * 0.62) + w3)
                    elif style == 1 and kind == 'house':  # 집 = 작은 정사각 창
                        pane(y0, y0 + max(3, int(fh * 0.34)), int(bb * bw + bw * 0.3), int(bb * bw + bw * 0.7))
                    else:
                        pane(y0, y1, x0, x1)
                        if rng.random() < 0.5:            # 창 가운데 살
                            cell[y0:y1, (x0 + x1) // 2] = base * 0.8
            cell[int(f * fh)] = base * (0.8 if style != 3 else 0.88)
        return cell

    def pack(self, blds, kinds=None):
        """kinds = {i: (종류, 확신)} (AI · 없으면 어림) → 그림 쪽을 만들고 건물마다 자리를 정함"""
        if not self.crops:
            return
        ids = list(self.crops)
        self.kinds = {i: (kinds or {}).get(i, ('flat', 0.0)) for i in ids}
        for i in ids:                                     # 층수가 높으면 무조건 아파트 · 고층 꼴 (위에서 본 그림만으로는 높이를 모름)
            if blds[i]['floors'] >= 6 and self.kinds[i][0] in ('house', 'flat', 'green'):
                self.kinds[i] = ('apt', self.kinds[i][1])
            elif blds[i]['floors'] >= 3 and self.kinds[i][0] in ('house', 'green'):
                self.kinds[i] = ('flat', self.kinds[i][1])
        W = np.zeros((len(ids), 3))
        for n, i in enumerate(ids):
            a, tone = WALL_MIX[self.kinds[i][0]]
            W[n] = np.clip(self.cols[i] * a + np.array(tone, float) * (1 - a), 70, 238)
        # 종류마다 색 묶기 (k-평균) — 칸 수는 건물 수 비율로
        present = [k for k in KINDS if any(self.kinds[i][0] == k for i in ids)]
        share = {k: sum(1 for i in ids if self.kinds[i][0] == k) for k in present}
        nk = {k: max(1, min(share[k], int(round(self.NPAL * share[k] / float(len(ids)))))) for k in present}
        while sum(nk.values()) > self.NPAL:
            nk[max(nk, key=nk.get)] -= 1
        P = self.PAGE
        cw, ch = P // self.COLS, self.WALL_H // 4
        rng = np.random.default_rng(5)
        head = np.zeros((self.WALL_H, P, 3), np.float32)
        slot, cellof = 0, {}
        for k in present:
            idx = [n for n, i in enumerate(ids) if self.kinds[i][0] == k]
            Wk = W[idx]
            K = nk[k]
            cen = Wk[np.linspace(0, len(idx) - 1, K).astype(int)].copy()
            for _ in range(8):
                lab = np.argmin(((Wk[:, None] - cen[None]) ** 2).sum(-1), 1)
                for q in range(K):
                    if (lab == q).any():
                        cen[q] = Wk[lab == q].mean(0)
            lab = np.argmin(((Wk[:, None] - cen[None]) ** 2).sum(-1), 1)
            for q in range(K):
                c, r = (slot + q) % self.COLS, (slot + q) // self.COLS
                cell = self._wall_cell(k, cen[q], cw, ch, rng, var=slot + q)
                head[r * 2 * ch:r * 2 * ch + ch, c * cw:(c + 1) * cw] = cell
                head[r * 2 * ch + ch:(r + 1) * 2 * ch, c * cw:(c + 1) * cw] = cell * 0.66
            for n, q in zip(idx, lab):
                cellof[ids[n]] = slot + int(q)
            slot += K
        head = np.clip(head, 0, 255).astype(np.uint8)

        def wall(s, dark):
            c, r = s % self.COLS, s // self.COLS
            y = r * 2 * ch + (ch if dark else 0)
            return ((c * cw + 2.0) / P, (y + 2.0) / P, ((c + 1) * cw - 2.0) / P, (y + ch - 2.0) / P)

        # 지붕 = 읽은 색으로 칠한 깨끗한 무늬 (기와 줄 · 골 진 판 · 민 콘크리트) — 색 16가지 × 무늬 3
        RC = np.array([self.cols[i] for i in ids], float)
        KR = min(self.ROOF_N, len(ids))
        rcen = RC[np.linspace(0, len(ids) - 1, KR).astype(int)].copy()
        for _ in range(10):
            rl = np.argmin(((RC[:, None] - rcen[None]) ** 2).sum(-1), 1)
            for q in range(KR):
                if (rl == q).any():
                    rcen[q] = RC[rl == q].mean(0)
        rl = np.argmin(((RC[:, None] - rcen[None]) ** 2).sum(-1), 1)
        A = np.full((P, P, 3), 128, np.uint8); A[:self.WALL_H] = head
        rp = self.ROOF_PX
        for q in range(KR):
            base = rcen[q].astype(np.float32)
            for pat in range(3):                          # 0 기와 (용마루와 나란한 줄) · 1 골 진 판 (물매 따라 골) · 2 민 지붕
                cell = np.ones((rp, rp, 3), np.float32) * base + rng.normal(0, 2.5, (rp, rp, 1))
                if pat == 0:
                    for y in range(0, rp, 8):
                        cell[y] *= 0.78; cell[(y + 1) % rp] *= 0.9; cell[(y + 4) % rp] *= 1.05
                elif pat == 1:
                    for x in range(0, rp, 6):
                        cell[:, x] *= 0.82; cell[:, (x + 3) % rp] *= 1.06
                else:
                    cell += rng.normal(0, 4.0, (rp // 8, rp // 8, 1)).repeat(8, 0).repeat(8, 1)
                y0 = self.WALL_H + pat * rp
                A[y0:y0 + rp, q * rp:(q + 1) * rp] = np.clip(cell, 0, 255).astype(np.uint8)
        self.pages.append(A)
        headA = A.copy()
        PAT = {'house': 0, 'factory': 1, 'green': 1, 'flat': 2, 'apt': 2}

        def roofc(q, pat):
            y0 = self.WALL_H + pat * rp
            return ((q * rp + 3.0) / P, (y0 + 3.0) / P, ((q + 1) * rp - 3.0) / P, (y0 + rp - 3.0) / P)
        for n, i in enumerate(ids):
            kd = self.kinds[i][0]
            self.skin[i] = {'page': 0, 'wall': wall(cellof[i], False), 'walld': wall(cellof[i], True), 'kind': kd,
                            'roofc': roofc(int(rl[n]), PAT[kd]), 'roofc_flat': roofc(int(rl[n]), 2), 'color': [int(v) for v in self.cols[i]]}
        # AI 가 자리를 맞춘 건물의 지붕 사진 조각을 그 아래 선반에 (쪽이 차면 새 쪽 · 벽 · 지붕 무늬는 쪽마다 같이)
        y_top = self.WALL_H + 3 * rp + 2
        cur = [y_top, 2, 0]
        # ★[JACK 1221 «지붕에 위성지도를 그대로 입히지 말고 그래픽으로 · 지붕은 원래 색상으로»] 사진 조각은 안 입힘 — AI 가 맞춘 자리 · 읽은 색만 쓰고 지붕은 그 색의 무늬로
        for i in ([] if not self.ROOF_PHOTO else sorted(self.photo, key=lambda q: -self.crops[q][0].shape[0])):
            im, box = self.crops[i]
            h, w = im.shape[:2]
            if cur[1] + w + 2 > P:
                cur[0] += cur[2] + 2; cur[1] = 2; cur[2] = 0
            if cur[0] + h + 2 > P:
                self.pages.append(headA.copy()); cur = [y_top, 2, 0]
            y, x = cur[0], cur[1]
            self.pages[-1][y:y + h, x:x + w] = im
            cur[1] += w + 2; cur[2] = max(cur[2], h)
            self.skin[i]['page'] = len(self.pages) - 1
            self.skin[i]['roof'] = box + ((x + 0.5) / P, (y + 0.5) / P, (x + w - 0.5) / P, (y + h - 0.5) / P)

    def __call__(self, i):
        return self.skin.get(i)


def ai_sr(files, work, say=lambda s: None, timeout=3600):
    """위성 조각 그림들을 AI 로 선명하게 (roadview/ai_sr.py · Real-ESRGAN 4배 → 2배 크기로 저장) — files = [(원본, 결과)] → 된 개수. 엔진 없음 · 실패 = 0."""
    import subprocess
    try:
        from . import ai_budae as AB
        if not files or not AB.status().get('ready'):
            return 0
        job = os.path.join(work, 'sr_job.json')
        with open(job, 'w', encoding='utf-8') as fp:
            json.dump({'files': [[a, b] for a, b in files], 'scale': 2}, fp)
        pr = subprocess.Popen([str(AB._py()), str(AB._base() / 'ai_sr.py'), '--job', job], stdout=subprocess.PIPE, stderr=subprocess.STDOUT, env=AB._env(),   # 모델은 처음 한 번 받음 (67 MB)
                              creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
        last, t0 = '', time.time()
        for raw in iter(pr.stdout.readline, b''):
            ln = raw.decode('utf-8', 'replace').rstrip()
            if ln.startswith('@진행'):
                q = ln.split(' ', 3)
                EMIT(97.0 + 2.5 * float(q[1]) / 100.0, q[3] if len(q) > 3 else 'AI')
            elif ln:
                last = ln
            if time.time() - t0 > timeout:
                pr.kill()
                break
        pr.wait()
        n = sum(1 for _, b in files if os.path.exists(b))
        say('  ' + (last if pr.returncode == 0 else '⚠ 위성지도 AI 선명화 실패 (%s)' % last[:80]))
        return n if pr.returncode == 0 else 0
    except Exception as ex:                              # noqa: BLE001
        say('  ⚠ 위성지도 AI 선명화 못 함 (%s)' % (str(ex)[:60] or type(ex).__name__))
        return 0


class TilePix:
    """땅 그림 (위성 조각) 에서 자리마다 색 읽기 — satf = {(iy, ix): (파일, e0, n0, 한 변 m)}"""

    def __init__(self, satf):
        self.t = list(satf.values()); self.mem = {}

    def __call__(self, E, N):
        from PIL import Image
        E, N = np.asarray(E, float), np.asarray(N, float)
        out = np.zeros(E.shape + (3,), np.uint8)
        for fn, e0, n0, ts in self.t:
            m = (E >= e0) & (E < e0 + ts) & (N >= n0) & (N < n0 + ts)
            if not m.any():
                continue
            if fn not in self.mem:
                if len(self.mem) > 8:
                    self.mem.clear()
                self.mem[fn] = np.asarray(Image.open(fn).convert('RGB'))
            A = self.mem[fn]; s = A.shape[0] / ts
            out[m] = A[np.clip(((n0 + ts - N[m]) * s).astype(int), 0, A.shape[0] - 1), np.clip(((E[m] - e0) * s).astype(int), 0, A.shape[1] - 1)]
        return out


def is_veg(rgb):
    """화소 색이 풀 · 나무인가 (녹색이 가장 셈) → bool"""
    r, g, b = rgb[..., 0].astype(float), rgb[..., 1].astype(float), rgb[..., 2].astype(float)
    return (g > r * 1.03) & (g > b * 1.03) & (g > 28)


def is_paved(rgb):
    """화소 색이 분명한 포장 · 건물 (회색 · 밝음 · 녹색 기 없음) 인가 — 나무를 심으면 안 되는 자리"""
    r, g, b = rgb[..., 0].astype(float), rgb[..., 1].astype(float), rgb[..., 2].astype(float)
    mx, mn = np.maximum(np.maximum(r, g), b), np.minimum(np.minimum(r, g), b)
    return (mx - mn < 26) & (mx > 78) & ~(g > r * 1.03)


def scatter_grass(box, ok, pix, step=2.5):
    """범위 안 «사진이 녹지» 인 자리에 풀 (ok = 심어도 되는 자리 · 임상도 숲 · 건물 · 도로 밖) → (E, N, 키, 폭)"""
    ix = np.arange(int(math.floor(box[0] / step)), int(math.ceil(box[2] / step)) + 1); iy = np.arange(int(math.floor(box[1] / step)), int(math.ceil(box[3] / step)) + 1)
    IX, IY = np.meshgrid(ix, iy)
    IX, IY = IX.ravel(), IY.ravel()
    x = (IX + 0.5 + (_hash01(IX, IY, 21) - 0.5) * 0.9) * step
    y = (IY + 0.5 + (_hash01(IX, IY, 22) - 0.5) * 0.9) * step
    m = ok(x, y)
    if m.any():
        m[m] &= is_veg(pix(x[m], y[m]))
    IX, IY, x, y = IX[m], IY[m], x[m], y[m]
    return x, y, 0.25 + 0.45 * _hash01(IX, IY, 23), 1.1 + 0.9 * _hash01(IX, IY, 24)      # 키 0.25 ~ 0.7 m · 폭 1.1 ~ 2 m (낮게)


def fetch_rivers(key, crs, box):
    """하천 면 (VWorld 하천망 LT_C_WKMSTRM · 이름 riv_nm) → [(바깥 고리 (n,2), 이름)…] — JACK 1221 «하천이 있는데 도로까지 전부 평평해 — API 에서 하천 경계도 가져와 하천도 고려해서 3D 지표면»"""
    import json as _json
    import urllib.request
    out, pg = [], 1
    while pg <= 20:
        u = ('https://api.vworld.kr/req/data?service=data&request=GetFeature&format=json&size=1000&page=%d&data=LT_C_WKMSTRM&crs=%s&geomFilter=BOX(%s)'
             '&geometry=true&attribute=true&key=%s&domain=https://dh.map' % (pg, crs, ','.join('%.1f' % v for v in box), key))
        r = (_json.loads(urllib.request.urlopen(urllib.request.Request(u, headers={'User-Agent': 'Mozilla/5.0'}), timeout=25).read().decode('utf-8')).get('response') or {})
        if r.get('status') != 'OK':
            if r.get('status') != 'NOT_FOUND':               # 키 오류 등 = «자료 없음» 으로 덮지 않고 알림
                raise RuntimeError('하천 자료 오류 — %s' % str((r.get('error') or {}).get('text') or r.get('status'))[:60])
            break
        for f in ((r.get('result') or {}).get('featureCollection') or {}).get('features') or []:
            g = f.get('geometry') or {}
            polys = g.get('coordinates') or []
            if g.get('type') == 'Polygon':
                polys = [polys]
            for poly in polys:
                if poly and len(poly[0]) >= 4:
                    R = np.array([(float(v[0]), float(v[1])) for v in poly[0]], float)
                    out.append((R[:-1] if np.allclose(R[0], R[-1]) else R, str((f.get('properties') or {}).get('riv_nm') or '')))
        if pg >= int((r.get('page') or {}).get('total') or 1):
            break
        pg += 1
    return out


def fetch_waterlots(key, crs, box):
    """작은 물길 = 지적도에서 지목이 구거 (구) · 하천 (천) 인 필지의 바깥 고리 → [(고리 (n,2), '구' | '천')…]
    JACK 1222 «작은 다리나 하천 둑에 있는 다리들이 안 만들어졌어» — 하천망 자료 (LT_C_WKMSTRM) 에는 큰 하천만 있음 (재 본 현장: 하천망 1면 · 지적 구거 32필지 · 하천 7필지)"""
    import json as _json
    import urllib.parse
    from . import cadastral as C
    k = urllib.parse.quote(key or '', safe='')
    out, seen = [], set()
    for bb in C.split_box(tuple(float(v) for v in box)):
        pg = 1
        while pg <= 30:
            u = ('https://api.vworld.kr/req/data?service=data&version=2.0&request=GetFeature&format=json&size=%d&page=%d&data=LP_PA_CBND_BUBUN&crs=%s&geomFilter=BOX(%s)'
                 '&geometry=true&attribute=true&key=%s&domain=https://dh.map' % (C.PAGE, pg, crs, C._btxt(bb), k))
            r = (_json.loads(C._get(u, '지적 자료')).get('response') or {})
            if r.get('status') != 'OK':
                if r.get('status') != 'NOT_FOUND':
                    raise RuntimeError('지적 자료 오류 — %s' % str((r.get('error') or {}).get('text') or r.get('status'))[:60])
                break
            for f in ((r.get('result') or {}).get('featureCollection') or {}).get('features') or []:
                pr = f.get('properties') or {}
                jb = str(pr.get('jibun') or '').strip()
                if not jb or jb[-1] not in '구천':
                    continue
                pnu = str(pr.get('pnu') or jb)
                if pnu in seen:
                    continue
                seen.add(pnu)
                g = f.get('geometry') or {}
                polys = g.get('coordinates') or []
                if g.get('type') == 'Polygon':
                    polys = [polys]
                for poly in polys:                       # 바깥 고리만 (구멍은 안 씀)
                    if poly and len(poly[0]) >= 4:
                        R = np.array([(float(v[0]), float(v[1])) for v in poly[0]], float)
                        out.append((R[:-1] if np.allclose(R[0], R[-1]) else R, jb[-1]))
            if pg >= int((r.get('page') or {}).get('total') or 1):
                break
            pg += 1
    return out


def close_mask(M, cell, r=9.0):
    """끊긴 물길 잇기: 도로 밑은 지목이 «도» 라 물길 필지가 도로 양쪽에서 끊김 → 반지름 r m 닫기 (벌어진 틈 2r 까지 메움 · 바깥 모양은 그대로)"""
    import cv2
    k = max(1, int(round(r / cell)))
    return cv2.morphologyEx(M.astype(np.uint8), cv2.MORPH_CLOSE, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * k + 1, 2 * k + 1))).astype(bool)


def carve_rivers(Z, gx0, gy0, cell, rings, depth=2.5, mask=None, skip=None):
    """하천 면 안의 땅을 물길 꼴로 낮춤: 둑 (가장 가까운 하천 밖 땅) 높이에서 안쪽으로 1:2 비탈로 내려가 깊이 depth 까지 → (새 Z, 낮춘 넓이 ㎡, 가장 깊이 m)
    등고선 5 m 간격 지형은 폭 좁은 하천을 평평하게 뭉갬 → 자료의 하천 면으로 물길을 새김 (깊이는 어림 — 측량값 아님)"""
    import cv2
    M = raster_polys(rings, gx0, gy0, cell, Z.shape) if mask is None else mask.copy()      # mask = 칸을 바로 줌 (지적 물길) · skip = 이미 새긴 칸 (다시 안 깎고 둑 높이에도 안 씀)
    if skip is not None:
        M &= ~skip
    if not M.any():
        return Z, 0.0, 0.0
    dist = cv2.distanceTransform(M.astype(np.uint8), cv2.DIST_L2, 5)          # 하천 안 칸에서 둑까지 (칸)
    land = ~M if skip is None else ~(M | skip)
    w0 = land.astype(np.float32); z0 = np.where(land, Z, 0.0).astype(np.float32)
    bank = np.full(Z.shape, np.nan, np.float32)
    sg = max(1.5, 5.0 / cell)
    for _ in range(8):                                    # 둑 높이 = 하천 밖 땅의 가중 평균 (좁은 하천은 가까운 둑 · 넓으면 반경을 키워 가며)
        ws = cv2.GaussianBlur(w0, (0, 0), sg); zs = cv2.GaussianBlur(z0, (0, 0), sg)
        ok = np.isnan(bank) & (ws > 0.05)
        bank[ok] = zs[ok] / ws[ok]
        if not np.isnan(bank[M]).any():
            break
        sg *= 2.0
    bank = np.where(np.isnan(bank), Z, bank)
    d = np.minimum(depth, dist * cell / 2.0)
    Zn = np.where(M, np.minimum(Z, bank - d), Z)
    low = (Z - Zn)[M]
    return Zn, float(M.sum() * cell * cell), float(low.max()) if len(low) else 0.0


def stream_channels(streams, bridges, tol=1.5):
    """다리를 기준으로 물길을 잡음 → [{Q (n,2 · 1 m 마다), W (n · 폭 m), D (n · 둑에서 바닥까지 m), at [(자리, 다리 가운데 [E, N])]}]
    ★[JACK 1222 스샷 «실제 로드뷰에서는 하천이라 아래로 깊은데 우리는 땅하고 다리가 붙었어 — 고칠 방법» → «1번 2번 같이 만들어 줘»]
      재 본 것: 하천망 면 (LT_C_WKMSTRM) 은 길이 17 m 다리 자리에서 폭 53.5 m 로 넓고 옆으로 치우쳐, 물길이 다리에서 벗어난 자리에 새겨짐 · 수치지형도 하천중심선은 다리에서 0.7 ~ 4 m.
      → 물길의 «길» = 수치지형도 하천중심선 (이어지는 선끼리 묶음) · «폭» = 그 물길을 건너는 다리의 길이 − 3 m (3 ~ 30 m · 60 m 넘는 긴 다리는 골짜기를 건너는 것이라 폭으로 안 씀) ·
        «깊이» = 폭 ÷ 4 (1.2 ~ 3.0 m · 자료에 깊이가 없어 어림 — 다리 편집의 «형하고» 로 사람이 고침). 다리 사이는 곧게 잇고 · 다리 밖은 가까운 다리 값 그대로 · 물길 끝 20 m 는 0.8 m 로 얕아짐.
    bridges = [(다리 선 (n,2), 길이 m)…] · 다리가 하나도 안 걸리는 물길은 안 돌려줌 (얕은 도랑으로 남음)."""
    from .roadfurn import _resample
    segs = [np.asarray(q, float) for q in (streams or []) if len(q) >= 2]
    if not segs or not bridges:
        return []
    ends = np.array([p_ for q in segs for p_ in (q[0], q[-1])], float)
    deg = lambda p_: int((np.hypot(ends[:, 0] - p_[0], ends[:, 1] - p_[1]) < tol).sum())      # noqa: E731
    used = [False] * len(segs); chains = []
    for i in range(len(segs)):
        if used[i]:
            continue
        used[i] = True; P = segs[i]
        for head in (False, True):                        # 끝 · 머리 쪽으로 이어 붙임 (그 이음점에 선 끝이 둘뿐일 때 = 갈라지지 않는 곳)
            while True:
                e_ = P[0] if head else P[-1]
                if deg(e_) != 2:
                    break
                nx_ = None
                for j in range(len(segs)):
                    if used[j]:
                        continue
                    if np.hypot(*(segs[j][0] - e_)) < tol:
                        nx_ = (j, segs[j]); break
                    if np.hypot(*(segs[j][-1] - e_)) < tol:
                        nx_ = (j, segs[j][::-1]); break
                if nx_ is None:
                    break
                used[nx_[0]] = True
                P = np.vstack([nx_[1][::-1], P[1:]]) if head else np.vstack([P, nx_[1][1:]])
        chains.append(P)
    out = []
    for P in chains:
        Q = _resample(P, 1.0)[0]
        if len(Q) < 8:
            continue
        an = []; ends_ = []
        for B, Lb in bridges:
            B = np.asarray(B, float); mid = B[len(B) // 2]
            if len(B) < 2:
                continue
            # 물길이 그 다리 밑을 «실제로 건너야» 함 (재 본 것 1222: 가운데에서 10 m 안이면 받던 때는 합류점 곁에서 끝나는 다른 물길 둘이 같은 다리에 걸려 접속 도로를 깎음 → 상판이 둑보다 1 ~ 2 m 낮게 앉음)
            Bp = _resample(np.vstack([B[0] - (B[1] - B[0]) / max(float(np.hypot(*(B[1] - B[0]))), 1e-9) * 3.0, B, B[-1] + (B[-1] - B[-2]) / max(float(np.hypot(*(B[-1] - B[-2]))), 1e-9) * 3.0]), 1.0)[0]
            if (Bp[:, 0].max() < Q[:, 0].min() - 2) or (Bp[:, 0].min() > Q[:, 0].max() + 2) or (Bp[:, 1].max() < Q[:, 1].min() - 2) or (Bp[:, 1].min() > Q[:, 1].max() + 2):
                continue
            dd_ = np.hypot(Q[:, None, 0] - Bp[None, :, 0], Q[:, None, 1] - Bp[None, :, 1])
            k = int(dd_.min(1).argmin())
            if dd_[k].min() < 1.0:
                an.append((k, float(np.clip(Lb - 3.0, 3.0, 30.0)) if Lb <= 60.0 else None, [float(mid[0]), float(mid[1])]))
                if Lb <= 60.0:
                    ends_.append((k, Bp[1].tolist(), Bp[-2].tolist()))      # 다리 양 끝 2 m 밖 = 그 자리의 진짜 둑 (도로)
        if not an:
            continue
        known = [w_ for _, w_, _ in an if w_ is not None]
        if not known:                                          # 긴 고가 (60 m 넘음) 만 지나는 물길 = 폭을 알 길이 없음 → 얕은 도랑으로 둠
            continue
        w0 = float(np.median(known))
        an = sorted((k, w_ if w_ is not None else w0, m_) for k, w_, m_ in an)
        ks = [k for k, _, _ in an]; st = np.arange(len(Q), dtype=float)
        W = np.interp(st, ks, [w_ for _, w_, _ in an]); D = np.clip(W / 4.0, 1.2, 3.0)
        ta = np.clip(st / 20.0, 0, 1) if deg(P[0]) <= 1 else np.ones(len(Q)); tb = np.clip((st[-1] - st) / 20.0, 0, 1) if deg(P[-1]) <= 1 else np.ones(len(Q))
        tp = np.minimum(ta, tb)                                                    # 물길이 «끊기는» 끝 20 m 만 얕은 도랑 (0.8 m) 으로 (다른 물길과 만나는 끝 = 깊이 그대로)
        D = 0.8 + (D - 0.8) * tp
        out.append({'Q': Q, 'W': W, 'D': D, 'at': [(k, m_) for k, _, m_ in an], 'ends': ends_})
    return out


def carve_channels(Z, gx0, gy0, cell, chans, keep_out=None):
    """물길 (stream_channels) 을 땅에 새김: 바닥 = 양쪽 둑 중 낮은 쪽 − 깊이 · 바닥 폭 = 폭 − 2 × 깊이 × 1.5 (1 m 는 넘게) · 둑까지 1:1.5 비탈 → (새 Z, 새긴 칸 bool) · chans 에 bed (바닥 EL) 를 적음"""
    import cv2
    ny, nx = Z.shape
    Z = Z.copy(); CH = np.zeros(Z.shape, bool)

    def zat(E, N):
        fx, fy = (np.asarray(E, float) - gx0) / cell, (np.asarray(N, float) - gy0) / cell
        ix = np.clip(np.floor(fx).astype(int), 0, nx - 2); iy = np.clip(np.floor(fy).astype(int), 0, ny - 2)
        tx, ty = np.clip(fx - ix, 0, 1), np.clip(fy - iy, 0, 1)
        return (Z[iy, ix] * (1 - tx) + Z[iy, ix + 1] * tx) * (1 - ty) + (Z[iy + 1, ix] * (1 - tx) + Z[iy + 1, ix + 1] * tx) * ty
    for c in chans:
        Q, W, D = c['Q'], c['W'], c['D']
        t_ = np.gradient(Q, axis=0); t_ = t_ / np.maximum(np.hypot(t_[:, 0], t_[:, 1]), 1e-9)[:, None]; n_ = np.stack([-t_[:, 1], t_[:, 0]], 1)
        off = (W / 2 + 2.0)[:, None]
        bank = np.minimum(zat(Q[:, 0] + n_[:, 0] * off[:, 0], Q[:, 1] + n_[:, 1] * off[:, 0]), zat(Q[:, 0] - n_[:, 0] * off[:, 0], Q[:, 1] - n_[:, 1] * off[:, 0]))
        kk = min(15, max(1, (len(Q) // 2) * 2 - 1)) | 1
        bank = np.convolve(np.pad(bank, kk // 2, mode='edge'), np.ones(kk) / kk, mode='valid')
        bed = bank - D
        for k_, ea_, eb_ in c.get('ends') or []:              # 다리 자리 = 바닥이 «다리 양 끝 도로 높이 − 깊이» 보다 더 내려가지 않게 (재 본 것 1222: 합류점 곁 다리 밑만 3 m 더 파임 — 물길과 직각인 쪽이 다른 골짜기라 둑을 낮게 읽음)
            lim_ = float(min(zat(ea_[0], ea_[1]), zat(eb_[0], eb_[1]))) - float(D[k_])
            ii_ = np.arange(len(bed)); w_ = np.clip(1.0 - (np.abs(ii_ - k_) - 6.0) / 12.0, 0, 1)
            bed = np.where(w_ > 0, np.maximum(bed, lim_ - (1.0 - w_) * 6.0), bed)
        # 바닥이 물길을 따라 오르내리지 않게 (재 본 것 1222: 67.3 → 66.2 → 67.7 · 둑 높이의 잔물결이 그대로 옮겨 옴): 낮은 끝 쪽으로 내려가기만 · 더 깎는 양은 1.5 m 까지
        if len(bed) > 10:
            rv_ = float(np.nanmean(bed[:5])) < float(np.nanmean(bed[-5:]))      # 앞쪽이 낮음 = 하류가 앞
            b2 = bed[::-1] if rv_ else bed
            b2 = np.maximum(np.minimum.accumulate(b2), b2 - 1.5)
            bed = b2[::-1] if rv_ else b2
        c['bed'] = bed
        ix = np.round((Q[:, 0] - gx0) / cell).astype(int); iy = np.round((Q[:, 1] - gy0) / cell).astype(int)
        ok = (ix >= 0) & (ix < nx) & (iy >= 0) & (iy < ny)
        if not ok.any():
            continue
        src = np.ones(Z.shape, np.uint8); src[iy[ok], ix[ok]] = 0
        dist, lab = cv2.distanceTransformWithLabels(src, cv2.DIST_L2, 5, labelType=cv2.DIST_LABEL_PIXEL)
        lut = np.zeros(int(lab.max()) + 1, np.int32); lut[lab[iy[ok], ix[ok]]] = np.nonzero(ok)[0]
        k = lut[lab]; dm = dist * cell
        hb = np.maximum(1.0, W[k] / 2 - D[k] * 1.5)
        zt = bed[k] + np.maximum(0.0, dm - hb) / 1.5
        m = (dm <= W[k] / 2 + 0.5) & (zt < Z)
        if keep_out is not None:
            m &= ~keep_out
        Z = np.where(m, zt, Z); CH |= m
    return Z, CH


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
    out['con'] = [join(cross('con_%d' % v, 2), top(0.9, 0.78, 'needle_0'), top(0.7, 1.05, 'needle_0')) for v in range(3)]
    out['con2'] = [join(cross('con2_%d' % v, 2), top(0.72, 0.55, 'needle_0'), top(0.34, 1.0, 'needle_0')) for v in range(3)]
    out['broad'] = [join(cross('broad_%d' % v, 2), top(0.9, 0.8, 'leaf_%d' % (v % 2)), top(0.72, 1.08, 'leaf_%d' % ((v + 1) % 2)),
                         *crown_cards('leaf_%d' % (v % 2), 0.62, 0.3, 0.9, 2, 0.6)) for v in range(3)]
    out['broad2'] = [join(cross('broad2_%d' % v, 2), top(0.9, 0.7, 'leaf_%d' % (v % 2)), top(0.66, 1.05, 'leaf_%d' % ((v + 1) % 2)),
                          *crown_cards('leaf_%d' % ((v + 1) % 2), 0.58, 0.36, 0.85, 2, 0.55)) for v in range(2)]
    out['bamboo'] = [join(cross('bamboo_0', 2), top(0.86, 0.8, 'leaf_0'))]
    out['grass'] = [join(cross('grass_0', 2))]            # 풀 = 엇갈린 판 둘 (세모 4)
    return [out[k] for k in ('con', 'con2', 'broad', 'broad2', 'bamboo', 'grass')]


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
