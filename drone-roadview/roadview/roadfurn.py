# -*- coding: utf-8 -*-
"""3D 설계 (지도 기반) 의 도로 시설 (JACK 1221 «교량 · 터널도 반영 · 표지판도 만들고 · 바닥 표지 문구도 전부») — 교량 · 터널 갱구 · 표지판 · 노면 표시.

자료 (모두 API):
  자리 · 선형  VWorld 교통링크 (LT_L_MOCTLINK · rd_type_h 교량 · 고가도로 · 터널 · 지하도로) — roadsmooth.fetch 가 이미 받음
  제원         공공데이터포털 «전국 교량 및 터널 현황정보» (roadview/bti.py · 총폭 · 높이 · 상부구조) — 링크 끝점과 가까운 것을 짝지음
  표지판       공공데이터포털 «전국도로안전표지표준데이터» · «전국도로안내표지표준데이터» (위경도 · 종류 · 제한속도 · 설명)
  일방통행     공공데이터포털 «전국일방통행도로표준데이터» (시종점 위경도)
표지 · 일방통행 자료는 지자체가 올린 곳만 있음 (없는 곳이 많음).

모양은 규칙으로 (자료에 없음): 교량 = 양 끝 땅을 잇는 상판 + 난간 + 약 35 m 마다 교각 · 터널 = 양 끝 갱구 벽 + 반원 구멍 ·
표지판 = 기둥 + 판 (주의 세모 · 규제 동그라미 · 지시 파란 동그라미 · 보조 네모 · 안내 초록 판 + 글) ·
노면 표시 = 땅 그림 (위성지도 조각) 에 흰 글 · 화살표를 그려 넣음 (제한속도 숫자 · 보호구역 글 · 일방통행 화살표).
"""
from __future__ import annotations

import json
import math
import os
import time
import urllib.parse
import urllib.request

import numpy as np

ATLAS, CELL = 2048, 256
# 다리 질감 칸 (JACK 1222 «다리 텍스처가 너무 구려 · 질감 좀 실사처럼») — 칸 0 ~ 11 의 뜻은 그대로 · 그 뒤 12 ~ 23 에 보탬 (표지판 칸은 24 부터)
T_PIER, T_PIER_LOW, T_GIRD, T_SOFF, T_WALL, T_TOP, T_STEEL, T_STEEL_B, T_STONE, T_CPAVE, T_RAIL, T_JOINT = range(12, 24)
TEX_M = 2.4                                  # 질감 한 장 = 2.4 m (큰 면에 그림 한 장이 늘어나 흐려지지 않게 미터로 되풀이)
TEX_PV = 4.8                                 # 교각 · 교대 콘크리트 칸의 세로 한 장 (그림을 세로로 눌러 담아 둠 · 높은 기둥을 덜 자름)


def EMIT(pct, label):                    # 진행 줄 — mapdesign 이 바꿔 끼움 (Prog.emit)
    print('@진행 %.1f -1 %s' % (pct, label), flush=True)

STD = {'sign': 'tn_pubr_public_road_safety_mark_api', 'board': 'tn_pubr_public_road_drcbrd_examin_api', 'oneway': 'tn_pubr_public_one_way_street_api'}
FONT = r'C:\Windows\Fonts\malgunbd.ttf'


# ================================================================ 표준데이터 (전국 한 번 받아 PC 에 둠 · 90일)
def _num(v):
    try:
        return float(str(v).strip())
    except (TypeError, ValueError):
        return 0.0


def load_std(kind, say=lambda s: None):
    from . import bti
    f = os.path.join(bti._dir(), kind + '.json')
    old = None
    if os.path.exists(f):
        try:
            old = json.load(open(f, encoding='utf-8'))
            if time.time() - os.path.getmtime(f) < bti.MAX_AGE:
                return old
        except Exception:                                # noqa: BLE001
            old = None
    k = bti.key()
    if not k:
        return old or []
    got, page = [], 1
    try:
        while True:
            q = urllib.parse.urlencode(dict(serviceKey=k, type='json', numOfRows=1000, pageNo=page))
            r = urllib.request.urlopen(urllib.request.Request('https://api.data.go.kr/openapi/' + STD[kind] + '?' + q, headers={'User-Agent': 'Mozilla/5.0'}), timeout=90)
            b = json.loads(r.read().decode('utf-8', 'replace')).get('body') or {}
            rows = (b.get('items') or {}).get('item') or [] if isinstance(b.get('items'), dict) else (b.get('items') or [])
            total = int(b.get('totalCount') or 0)
            for it in rows:
                if kind == 'oneway':
                    got.append({'s': [_num(it.get('startLatitude')), _num(it.get('startLongitude'))], 'e': [_num(it.get('endLatitude')), _num(it.get('endLongitude'))], 'name': str(it.get('roadNm') or '')})
                elif kind == 'sign':
                    got.append({'p': [_num(it.get('latitude')), _num(it.get('longitude'))], 'se': str(it.get('sflblSe') or '').strip(), 'v': str(it.get('lmttVe') or '').strip(),
                                'dc': str(it.get('sflblDc') or '').strip()[:40]})
                else:
                    txt = [str(it.get(k2) or '').strip() for k2 in ('drcbrd1ToNm', 'drcbrd2ToNm', 'drcbrd3ToNm', 'drcbrd1Info', 'drcbrd1NearNmfpc1')]
                    got.append({'p': [_num(it.get('latitude')), _num(it.get('longitude'))], 't': [t for t in txt if t][:3], 'road': str(it.get('roadRouteNm') or '').strip()})
            if not rows or page * 1000 >= total:
                break
            page += 1
            if page % 20 == 0:
                say('  표지 자료 받는 중 %d / %d' % (len(got), total))
    except Exception:                                    # noqa: BLE001
        return old or []
    try:
        with open(f + '.tmp', 'w', encoding='utf-8') as fp:
            json.dump(got, fp, ensure_ascii=False)
        os.replace(f + '.tmp', f)
    except OSError:
        pass
    return got


def _in(p, bb, m=0.0005):
    return bb[0] - m <= p[0] <= bb[2] + m and bb[1] - m <= p[1] <= bb[3] + m


# ================================================================ 그림 한 장 (PNG · 투명)
def _font(px):
    from PIL import ImageFont
    try:
        return ImageFont.truetype(FONT, px)
    except Exception:                                    # noqa: BLE001
        return ImageFont.load_default()


def _pn(rng, n, sig, m=None):
    """이음매 없이 되풀이되는 잡음 (흰 잡음을 주파수 쪽에서 가우스 sig 화소로 흐림) · 세로 m (없으면 n) × 가로 n · 표준편차 1"""
    m = n if m is None else m
    fy, fx = np.fft.fftfreq(m), np.fft.fftfreq(n)
    g = np.exp(-2.0 * (math.pi * sig) ** 2 * (fy[:, None] ** 2 + fx[None, :] ** 2))
    a = np.real(np.fft.ifft2(np.fft.fft2(rng.normal(size=(m, n))) * g))
    return a / (a.std() + 1e-9)


def _concrete(rng, base, form=True, ties=True, streak=12.0, blot=7.0, low=False, tall=1):
    """콘크리트 한 장 (가로 2.4 m × 세로 2.4·tall m) → (그림, 땅 쪽 그림 | None) — 거푸집 판 (가로 1.2 · 세로 2.4 m) 이음 줄 · 판마다 색 차이 · 폼타이 구멍 · 물 흐른 얼룩 (위 → 아래) · 알갱이
    low = 같은 그림 + 아래로 갈수록 이끼 · 때 (기둥 · 교대의 땅 쪽 한 줄 · 위 가장자리는 보통 그림과 이어짐)
    tall = 2 → 세로 4.8 m 를 그려 칸 (정사각) 에 눌러 담음 (교각처럼 높은 면을 덜 잘라 세모 수를 줄임 · 칸에 붙일 때 세로로 두 배 늘어나 제 비율)"""
    N = CELL
    Ny = N * tall
    y, x = np.mgrid[0:Ny, 0:N]
    lum = blot * _pn(rng, N, 22, Ny) + 3.5 * _pn(rng, N, 5, Ny) + 2.2 * rng.normal(size=(Ny, N))
    if form:
        tone = rng.uniform(-6, 6, (tall, 2))
        band = ((y - N // 2) // N) % tall             # 판마다 색 (가로 이음 사이 = 세로 2.4 m 마다 다른 판 · 위아래로 이어짐)
        lum += np.where((x >= 64) & (x < 192), tone[band, 0], tone[band, 1])
        for jx in (64, 192):                          # 세로 이음 (칸 가장자리는 잘려 나가므로 안쪽에)
            lum[:, jx - 1:jx + 1] -= 16; lum[:, jx + 1:jx + 2] += 5
        for jy in range(N // 2, Ny, N):               # 가로 이음 (2.4 m 마다)
            lum[jy - 1:jy + 1, :] -= 14; lum[jy + 1:jy + 2, :] += 4
    m1 = _pn(rng, N, 14, Ny)
    for _ in range(int(rng.integers(5, 9))):         # 물 흐른 얼룩 = 세로로 어두운 줄 (세기가 위아래로 바뀜 · 위아래 이어 붙음)
        xk, wk, ak = rng.uniform(0, N), rng.uniform(1.5, 6.0), rng.uniform(0.4, 1.0) * streak
        dx = (x - xk + N / 2) % N - N / 2
        lum -= ak * np.exp(-0.5 * (dx / wk) ** 2) * (0.55 + 0.45 * np.tanh(m1[:, int(xk) % N]))[:, None]
    if ties:                                         # 폼타이 구멍 (0.6 m 간격)
        for tx in (32, 96, 160, 224):
            for ty in range(64, Ny, 128):
                r = np.hypot(x - tx, y - ty)
                lum += np.where(r < 3.2, -38.0, np.where(r < 5.0, 7.0, 0.0))
    rgb = np.array(base, float)[None, None, :] + lum[..., None]
    lo = None
    if low:
        g = np.clip((y / Ny - (0.3 if tall == 1 else 0.55)) / (0.7 if tall == 1 else 0.45), 0, 1) ** 1.6
        b = 0.5 + 0.5 * np.tanh(1.2 * _pn(rng, N, 9, Ny))
        k = (g * (0.45 + 0.55 * b))[..., None] * 0.5
        lo = rgb * (1 - k) + np.array((56, 64, 42), float) * k
    if tall > 1:                                     # 세로를 눌러 정사각 칸으로 (정수배라 되풀이 이음매 그대로)
        import cv2
        rgb = cv2.resize(rgb.astype(np.float32), (N, N), interpolation=cv2.INTER_AREA).astype(float)
        lo = None if lo is None else cv2.resize(lo.astype(np.float32), (N, N), interpolation=cv2.INTER_AREA).astype(float)
    return rgb, lo


def _steel(rng, base):
    """칠한 강판 한 장 (2.4 m): 얼룩진 도장 · 세로 보강재 (1.2 m) · 볼트 이음판 · 녹물 자국"""
    N = CELL
    y, x = np.mgrid[0:N, 0:N]
    lum = 3.0 * _pn(rng, N, 18) + 1.5 * _pn(rng, N, 3) + 1.0 * rng.normal(size=(N, N))
    rgb = np.array(base, float)[None, None, :] + lum[..., None]
    for sx in (64, 192):                             # 보강재 = 밝은 띠 + 오른쪽 그늘
        rgb[:, sx - 2:sx + 2] += 16; rgb[:, sx + 2:sx + 4] -= 18
    rgb[:, 110:146] += 5; rgb[:, 109:111] -= 12; rgb[:, 145:147] -= 12      # 이음판
    rust = np.zeros((N, N))
    for bx in (116, 124, 132, 140):
        for by in range(6, N, 10):
            r = np.hypot(x - bx, y - by); r2 = np.hypot(x - bx - 1.2, y - by - 1.2)
            rgb += (np.where(r < 1.7, 30.0, 0.0) - np.where((r2 < 1.9) & (r >= 1.7), 18.0, 0.0))[..., None]
    for _ in range(4):                               # 녹물 = 볼트에서 아래로
        bx, by, ln = float(rng.choice((116, 124, 132, 140))), float(rng.integers(0, N)), rng.uniform(30, 80)
        dy = (y - by) % N
        rust = np.maximum(rust, np.exp(-0.5 * ((x - bx) / 2.0) ** 2) * np.where(dy < ln, 1 - dy / ln, 0.0))
    k = (0.45 * rust)[..., None]
    return rgb * (1 - k) + np.array((122, 70, 38), float) * k


def _stone(rng):
    """석축 한 장 (2.4 m): 6 켜 · 켜마다 길이 다른 돌 (어긋 쌓기) · 돌마다 색 · 줄눈 · 모서리 밝고 어두움"""
    N = CELL
    rgb = np.ones((N, N, 3)) * np.array((90, 88, 82), float)
    ed = [int(round(r * N / 6.0)) for r in range(7)]
    for r in range(6):
        y0, y1 = ed[r], ed[r + 1]
        ws, tot = [], 0.0
        while tot < N:
            v = rng.uniform(48, 96); ws.append(v); tot += v
        b = np.concatenate([[0.0], np.cumsum(np.array(ws) * N / tot)]) + rng.uniform(0, N)
        yy = np.arange(y0, y1, dtype=float)
        dt, db = (yy - y0)[:, None], (y1 - 1 - yy)[:, None]
        for k in range(len(ws)):
            xs = np.arange(int(math.floor(b[k])), int(math.ceil(b[k + 1])), dtype=float)
            dl, dr = (xs - b[k])[None, :], (b[k + 1] - 1 - xs)[None, :]
            col = np.array((150, 144, 134), float) + rng.uniform(-24, 20) + rng.uniform(-8, 8, 3)
            sh = 14 * np.clip(1 - dt / 5, 0, 1) - 18 * np.clip(1 - db / 5, 0, 1) + 8 * np.clip(1 - dl / 5, 0, 1) - 10 * np.clip(1 - dr / 5, 0, 1)
            inn = (np.minimum(dl, dr) >= 1.5) & (dt >= 1.5) & (db >= 1.5)
            blk = np.where(inn[..., None], col[None, None, :] + sh[..., None], np.array((90, 88, 82), float))
            rgb[y0:y1][:, xs.astype(int) % N] = blk
    return rgb + (4.0 * _pn(rng, N, 6) + 2.5 * rng.normal(size=(N, N)))[..., None]


def _asphalt(rng, base, wheels):
    """아스팔트 한 장: 골재 알갱이 (밝은 · 어두운 점) · 큰 얼룩 · 바퀴 자국 (가로 자리 = 폭 비율 · 조금 밝음)"""
    N = CELL
    x = np.arange(N)
    lum = 4.0 * _pn(rng, N, 26) + 2.5 * _pn(rng, N, 3) + 2.0 * rng.normal(size=(N, N))
    sp = rng.random((N, N))
    lum += np.where(sp < 0.05, rng.uniform(14, 34, (N, N)), 0.0) - np.where(sp > 0.97, 10.0, 0.0)
    for c in wheels:
        lum += 7.0 * np.exp(-0.5 * ((x - c * N) / 9.0) ** 2)[None, :]
    return np.array(base, float)[None, None, :] + lum[..., None]


def _u8(a):
    return np.clip(a, 0, 255).astype(np.uint8)


class Atlas:
    """칸 0 아스팔트 · 1 콘크리트 · 2 어두운 구멍 · 3 기둥 · 4 주의 · 5 규제 · 6 지시 · 7 보조 · 8 · 9 · 10 아스팔트 (차선) · 11 강재 ·
    12 ~ 23 다리 질감 (T_PIER …) · 그 뒤 (24 ~) = 제한속도 판 · 안내판 (쓰는 것만 그려 넣음)"""

    def __init__(self):
        from PIL import Image, ImageDraw
        self.im = Image.new('RGBA', (ATLAS, ATLAS), (128, 128, 128, 0))
        self.d = ImageDraw.Draw(self.im)
        self.n = T_JOINT + 1
        self.memo = {}
        rng = np.random.default_rng(3)

        def fill(i, col, noise=5, arr=None):
            x, y = (i % 8) * CELL, (i // 8) * CELL
            a = _u8(arr) if arr is not None else np.clip(np.ones((CELL, CELL, 3)) * np.array(col, float) + rng.normal(0, noise, (CELL, CELL, 1)), 0, 255).astype(np.uint8)
            self.im.paste(Image.fromarray(a), (x, y))
            return x, y
        x, y = fill(0, None, arr=_asphalt(rng, (62, 64, 68), (0.15, 0.37, 0.63, 0.85)))      # 아스팔트 + 가운데 노란 줄 · 가장자리 흰 줄
        self.d.rectangle((x + CELL // 2 - 3, y, x + CELL // 2 + 3, y + CELL), fill=(214, 180, 60, 255))
        self.d.rectangle((x + 10, y, x + 14, y + CELL), fill=(228, 228, 228, 255)); self.d.rectangle((x + CELL - 14, y, x + CELL - 10, y + CELL), fill=(228, 228, 228, 255))
        fill(1, (168, 168, 164)); fill(2, (16, 17, 20), 2); fill(3, (120, 124, 128), 3)
        fill(10, None, arr=_asphalt(rng, (70, 72, 76), (0.3, 0.7)))      # 줄 없는 아스팔트 (농로 · 마을길의 작은 다리)
        fill(11, (98, 114, 130), 4)                        # 강재 (강판형교 · 난간 · 강교각)
        x, y = fill(8, None, arr=_asphalt(rng, (62, 64, 68), (0.15, 0.37, 0.63, 0.85)))      # 한 방향 2차로 (고속도로 상 · 하행 분리): 가장자리 흰 실선 + 가운데 흰 점선
        self.d.rectangle((x + 14, y, x + 18, y + CELL), fill=(228, 228, 228, 255)); self.d.rectangle((x + CELL - 18, y, x + CELL - 14, y + CELL), fill=(228, 228, 228, 255))
        self.d.rectangle((x + CELL // 2 - 2, y, x + CELL // 2 + 2, y + CELL // 2), fill=(228, 228, 228, 255))
        x, y = fill(9, None, arr=_asphalt(rng, (62, 64, 68), (0.08, 0.19, 0.31, 0.42, 0.58, 0.69, 0.81, 0.92)))      # 왕복 4차로: 노란 중앙선 둘 + 양쪽 흰 점선 + 가장자리 흰 실선
        self.d.rectangle((x + CELL // 2 - 5, y, x + CELL // 2 - 2, y + CELL), fill=(214, 180, 60, 255)); self.d.rectangle((x + CELL // 2 + 2, y, x + CELL // 2 + 5, y + CELL), fill=(214, 180, 60, 255))
        for q in (0.27, 0.73):
            self.d.rectangle((x + int(CELL * q) - 2, y, x + int(CELL * q) + 2, y + CELL // 2), fill=(228, 228, 228, 255))
        self.d.rectangle((x + 8, y, x + 11, y + CELL), fill=(228, 228, 228, 255)); self.d.rectangle((x + CELL - 11, y, x + CELL - 8, y + CELL), fill=(228, 228, 228, 255))
        c = CELL
        for i, kind in ((4, 'warn'), (5, 'rule'), (6, 'must'), (7, 'aux')):
            x, y = (i % 8) * c, (i // 8) * c
            if kind == 'warn':
                self.d.polygon([(x + c / 2, y + 14), (x + c - 12, y + c - 22), (x + 12, y + c - 22)], fill=(214, 40, 40, 255))
                self.d.polygon([(x + c / 2, y + 52), (x + c - 46, y + c - 42), (x + 46, y + c - 42)], fill=(248, 208, 40, 255))
                self.d.text((x + c / 2, y + c * 0.62), '!', font=_font(96), fill=(20, 20, 20, 255), anchor='mm')
            elif kind == 'rule':
                self.d.ellipse((x + 12, y + 12, x + c - 12, y + c - 12), fill=(214, 40, 40, 255)); self.d.ellipse((x + 44, y + 44, x + c - 44, y + c - 44), fill=(250, 250, 250, 255))
            elif kind == 'must':
                self.d.ellipse((x + 12, y + 12, x + c - 12, y + c - 12), fill=(30, 90, 190, 255))
                self.d.polygon([(x + c / 2, y + 50), (x + c - 70, y + 130), (x + c / 2 + 22, y + 130), (x + c / 2 + 22, y + c - 50), (x + c / 2 - 22, y + c - 50), (x + c / 2 - 22, y + 130), (x + 70, y + 130)], fill=(250, 250, 250, 255))
            else:
                self.d.rectangle((x + 16, y + 70, x + c - 16, y + c - 70), fill=(250, 250, 250, 255), outline=(30, 30, 30, 255), width=6)
        for i in (0, 8, 9, 10):                            # 차선 칠도 닳아 보이게 (얼룩 곱함)
            x, y = (i % 8) * CELL, (i // 8) * CELL
            a = np.asarray(self.im.crop((x, y, x + CELL, y + CELL))).astype(float)
            a[..., :3] *= (1.0 + 0.05 * _pn(rng, CELL, 2.0))[..., None]
            self.im.paste(Image.fromarray(_u8(a)), (x, y))
        # ---- 다리 질감 (모두 2.4 m 한 장 · 위아래 · 좌우로 이어 붙음 · 면 밝기를 그림에 구움: 윗면 밝게 · 옆면 중간 · 밑면 어둡게)
        pier, pier_lo = _concrete(rng, (172, 170, 164), form=True, ties=True, streak=10.0, blot=4.0, low=True, tall=2)      # 교각 · 교대 = 새 콘크리트 (거푸집 · 폼타이) · 세로 4.8 m 한 장 (TEX_PV)
        gird, _ = _concrete(rng, (150, 148, 141), form=False, ties=False, streak=11.0, blot=3.5)          # 거더 · 바닥판 옆 = 오래된 콘크리트 (얼룩 많음)
        soff, _ = _concrete(rng, (112, 111, 107), form=False, ties=False, streak=0.0, blot=3.0)           # 밑면 = 어두움 · 무늬 없음 (넓은 밑면에 가로로 한 장을 늘려 씀 — 세모 수 줄임)
        wall, _ = _concrete(rng, (186, 185, 180), form=False, ties=False, streak=8.0, blot=3.0)           # 방호벽 = 밝은 새 콘크리트 + 수축 이음
        wall[:, 127:129] -= 14
        top, _ = _concrete(rng, (200, 199, 194), form=False, ties=False, streak=0.0, blot=2.5)            # 윗면 = 가장 밝음
        cpav, _ = _concrete(rng, (176, 174, 166), form=False, ties=False, streak=0.0, blot=2.5)           # 콘크리트 교면 = 가로 홈 (타이닝) + 줄눈
        cpav[::3] -= 4; cpav[127:129] -= 20
        stl = _steel(rng, (96, 112, 128))
        rail = np.array((174, 178, 182), float)[None, None, :] + (3.0 * _pn(rng, CELL, 10) + 1.0 * rng.normal(size=(CELL, CELL)))[..., None]
        jnt = np.array((46, 48, 52), float)[None, None, :] + (2.0 * rng.normal(size=(CELL, CELL)))[..., None]
        jnt[30:44] = (150, 152, 156); jnt[212:226] = (150, 152, 156); jnt[118:138] = (22, 22, 24)    # 신축이음 = 강재 테 둘 + 가운데 고무
        for i, a in ((T_PIER, pier), (T_PIER_LOW, pier_lo), (T_GIRD, gird), (T_SOFF, soff), (T_WALL, wall), (T_TOP, top), (T_STEEL, stl), (T_STEEL_B, stl * 0.62),
                     (T_STONE, _stone(rng)), (T_CPAVE, cpav), (T_RAIL, rail), (T_JOINT, jnt)):
            fill(i, None, arr=a)

    def cell(self, i, w=1):
        """칸 번호 → (u0, v0, u1, v1) · w = 가로로 몇 칸"""
        x, y = (i % 8) * CELL, (i // 8) * CELL
        return ((x + 3.0) / ATLAS, (y + 3.0) / ATLAS, (x + w * CELL - 3.0) / ATLAS, (y + CELL - 3.0) / ATLAS)

    def speed(self, v):
        k = ('v', v)
        if k not in self.memo and self.n < 62:
            i = self.n; self.n += 1
            x, y = (i % 8) * CELL, (i // 8) * CELL
            self.d.ellipse((x + 12, y + 12, x + CELL - 12, y + CELL - 12), fill=(214, 40, 40, 255)); self.d.ellipse((x + 40, y + 40, x + CELL - 40, y + CELL - 40), fill=(250, 250, 250, 255))
            self.d.text((x + CELL / 2, y + CELL / 2), str(v), font=_font(104 if len(str(v)) < 3 else 80), fill=(20, 20, 20, 255), anchor='mm')
            self.memo[k] = i
        return self.memo.get(k, 5)

    def board(self, lines):
        k = ('b',) + tuple(lines)
        if k not in self.memo:
            if self.n % 8 == 7:
                self.n += 1
            if self.n >= 62:
                return None
            i = self.n; self.n += 2
            x, y = (i % 8) * CELL, (i // 8) * CELL
            self.d.rounded_rectangle((x + 4, y + 30, x + 2 * CELL - 4, y + CELL - 30), 14, fill=(20, 110, 70, 255), outline=(250, 250, 250, 255), width=5)
            n = len(lines)
            for j, t in enumerate(lines):
                self.d.text((x + CELL, y + CELL / 2 + (j - (n - 1) / 2.0) * 56), t[:9], font=_font(46 if n > 1 else 60), fill=(250, 250, 250, 255), anchor='mm')
            self.memo[k] = i
        return self.memo[k]

    def save(self, path):
        self.im.save(path, optimize=True)
        return [ATLAS, ATLAS]


# ================================================================ 세모 모으기
class Mesh:
    def __init__(self, origin):
        self.o = np.array(origin, float); self.P = []; self.U = []

    def quad(self, p, uv):
        """p = 꼭짓점 넷 (x, y, z) · uv = (u0, v0, u1, v1) 칸 — p0 p1 아래 · p2 p3 위"""
        u0, v0, u1, v1 = uv
        t = [(u0, v1), (u1, v1), (u1, v0), (u0, v0)]
        for i in (0, 1, 2, 0, 2, 3):
            self.P.append(p[i]); self.U.append(t[i])

    def tri(self, p, uv):
        u0, v0, u1, v1 = uv
        for q in p:
            self.P.append(q); self.U.append(((u0 + u1) / 2, (v0 + v1) / 2))

    def box(self, c, ux, uy, hx, hy, z0, z1, uv):
        """가운데 c (x, y) · 축 ux uy · 반길이 hx hy · 높이 z0 ~ z1 인 기둥 (옆면 넷)"""
        k = [c + ux * a * hx + uy * b * hy for a, b in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
        for i in range(4):
            a, b = k[i], k[(i + 1) % 4]
            self.quad([(a[0], a[1], z0), (b[0], b[1], z0), (b[0], b[1], z1), (a[0], a[1], z1)], uv)

    def tq(self, p, uv, lu, lv, pu=TEX_M, pv=TEX_M, ou=0.0, ov=0.0, low=None):
        """질감을 미터로 되풀이하는 네모 — p = quad() 와 같은 꼭짓점 넷 (p0 p1 아래 · p2 p3 위) · lu lv = 가로 (p0→p1) · 세로 (p0→p3) 길이 m
        pu pv = 그림 한 장의 크기 m · ou ov = p0 자리의 질감 좌표 m (띠를 이어 붙여도 이음매가 안 생기게) · low = 맨 아래 줄 (ov 기준 높이 < pv · 땅 쪽) 에 쓸 칸
        → 그림 경계마다 잘라 조각마다 칸 안의 그만큼만 씀 (그림 한 장이 큰 면에 늘어나 흐려지지 않게)"""
        if lu < 1e-6 or lv < 1e-6:
            return
        p0, p1, p2, p3 = (np.asarray(q, float) for q in p)

        def P(s, r):
            q = (1 - r) * ((1 - s) * p0 + s * p1) + r * ((1 - s) * p3 + s * p2)
            return (float(q[0]), float(q[1]), float(q[2]))

        def cuts(o, l, per):                         # 그림 경계 — 끝에서 0.2 % 안의 경계는 버림 (반올림 오차로 실 같은 조각이 생기지 않게 · 칸 안쪽 여유 3 화소 안이라 번지지 않음)
            a, b = o / per, (o + l) / per
            return [a] + [float(k) for k in range(int(math.floor(a)) + 1, int(math.ceil(b))) if k - a > 2e-3 and b - k > 2e-3] + [b]
        cu, cv = cuts(ou, lu, pu), cuts(ov, lv, pv)
        for i in range(len(cu) - 1):
            a0, a1 = cu[i], cu[i + 1]
            if a1 - a0 < 1e-5:
                continue
            k = math.floor((a0 + a1) / 2.0)
            s0, s1 = (a0 * pu - ou) / lu, (a1 * pu - ou) / lu
            for j in range(len(cv) - 1):
                b0, b1 = cv[j], cv[j + 1]
                if b1 - b0 < 1e-5:
                    continue
                m = math.floor((b0 + b1) / 2.0)
                r0, r1 = (b0 * pv - ov) / lv, (b1 * pv - ov) / lv
                u0, v0, u1, v1 = low if (low is not None and m <= 0) else uv
                U0, U1 = u0 + (u1 - u0) * (a0 - k), u0 + (u1 - u0) * (a1 - k)
                V0, V1 = v1 - (v1 - v0) * (b0 - m), v1 - (v1 - v0) * (b1 - m)
                q = [P(s0, r0), P(s1, r0), P(s1, r1), P(s0, r1)]
                tu = [(U0, V0), (U1, V0), (U1, V1), (U0, V1)]
                for n in (0, 1, 2, 0, 2, 3):
                    self.P.append(q[n]); self.U.append(tu[n])

    def tbox(self, c, ux, uy, hx, hy, z0, z1, uv, low=None, zref=None, top=None, bot=None, hy1=None, pv=TEX_M, fit=False):
        """box() 와 같은 기둥 (옆면 넷) · 질감은 미터로 되풀이 (둘레를 따라 이어짐) · hy1 = 윗면의 반폭 (다르면 밑이 좁은 사다리꼴 — 코핑)
        top · bot = 윗면 · 밑면 칸 (없으면 안 그림) · low = 땅 쪽 한 줄 칸 (zref = 땅 높이)"""
        c = np.asarray(c, float); hy1 = hy if hy1 is None else hy1
        kb = [c + ux * a * hx + uy * b * hy for a, b in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
        kt = [c + ux * a * hx + uy * b * hy1 for a, b in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
        ov = z0 - (zref if zref is not None else z0)
        per = 0.0
        for i in range(4):
            a0, b0, a1, b1 = kb[i], kb[(i + 1) % 4], kt[i], kt[(i + 1) % 4]
            ln = float(np.hypot(*(b0 - a0)))
            if fit:                                  # 면마다 그림 한 장 (늘림 · 작은 덩어리 — 세모 수 줄임)
                self.tq([(a0[0], a0[1], z0), (b0[0], b0[1], z0), (b1[0], b1[1], z1), (a1[0], a1[1], z1)], low or uv, 1.0, 1.0, pu=1.0, pv=1.0)
            else:
                self.tq([(a0[0], a0[1], z0), (b0[0], b0[1], z0), (b1[0], b1[1], z1), (a1[0], a1[1], z1)], uv, ln, z1 - z0, pv=pv, ou=per, ov=ov, low=low)
            per += ln
        if top is not None:
            self.tq([(q[0], q[1], z1) for q in kt], top, 1.0 if fit else 2 * hx, 1.0 if fit else 2 * hy1, pu=1.0 if fit else TEX_M, pv=1.0 if fit else TEX_M)
        if bot is not None:
            self.tq([(q[0], q[1], z0) for q in kb], bot, 1.0 if fit else 2 * hx, 1.0 if fit else 2 * hy, pu=1.0 if fit else TEX_M, pv=1.0 if fit else TEX_M)

    def prism(self, c, r, z0, z1, uv, n=12, low=None, zref=None, top=None, pv=TEX_M):
        """둥근 기둥 = n 각 기둥 (옆면) · 질감은 둘레를 따라 미터로 · top = 윗면 칸 (없으면 안 그림)"""
        c = np.asarray(c, float)
        a = np.linspace(0.0, 2 * math.pi, n + 1)
        k = [c + r * np.array((math.cos(v), math.sin(v))) for v in a]
        sd = 2 * r * math.sin(math.pi / n)
        ov = z0 - (zref if zref is not None else z0)
        for i in range(n):
            self.tq([(k[i][0], k[i][1], z0), (k[i + 1][0], k[i + 1][1], z0), (k[i + 1][0], k[i + 1][1], z1), (k[i][0], k[i][1], z1)], uv, sd, z1 - z0, pv=pv, ou=i * sd, ov=ov, low=low)
        if top is not None:                          # 윗면 = 가운데에서 부채꼴
            u0, v0, u1, v1 = top
            uvc = lambda q: (u0 + (u1 - u0) * (0.5 + 0.5 * (q[0] - c[0]) / max(r, 1e-9)), v0 + (v1 - v0) * (0.5 - 0.5 * (q[1] - c[1]) / max(r, 1e-9)))      # noqa: E731
            for i in range(n):
                for q in (c, k[i], k[i + 1]):
                    self.P.append((float(q[0]), float(q[1]), float(z1))); self.U.append(uvc(q))

    def out(self):
        if not self.P:
            return None
        return (np.array(self.P, float) - self.o).astype(np.float32), np.array(self.U, np.float32)


def chains(links, types):
    """링크 조각들을 같은 종류끼리 끝점으로 이어 구조물 하나씩으로 → [(종류, (n,2) 선)]"""
    left = [(t, np.asarray(l, float)) for l, t in zip(links, types) if len(l) >= 2]
    out = []
    while left:
        t, P = left.pop()
        grew = True
        while grew:
            grew = False
            for j, (t2, Q) in enumerate(left):
                if t2 != t:
                    continue
                for A, B in ((P, Q), (P, Q[::-1]), (Q, P), (Q[::-1], P)):
                    if np.hypot(*(A[-1] - B[0])) < 1.5:
                        P = np.vstack([A, B[1:]]); left.pop(j); grew = True
                        break
                if grew:
                    break
        out.append((t, P))
    return out


def _resample(P, step):
    d = np.hypot(*np.diff(P, axis=0).T)
    L = float(d.sum())
    s = np.concatenate([[0.0], np.cumsum(d)])
    n = max(2, int(math.ceil(L / step)) + 1)
    t = np.linspace(0.0, L, n)
    return np.stack([np.interp(t, s, P[:, 0]), np.interp(t, s, P[:, 1])], 1), t, L


def _match(items, a, b, to_xy):
    """링크 끝점 (a, b · 도면 좌표) 과 가장 가까운 제원 (시종점 어느 차례든) — 멀면 None"""
    best, bd = None, 160.0
    for it in items:
        if '_xy' not in it:
            it['_xy'] = [to_xy(p) if p else None for p in (it['s'], it['e'])]
        s, e = it['_xy']
        if s is None and e is None:
            continue
        cand = []
        if s is not None and e is not None:
            cand = [np.hypot(*(s - a)) + np.hypot(*(e - b)), np.hypot(*(s - b)) + np.hypot(*(e - a))]
        else:
            q = s if s is not None else e
            cand = [2 * min(np.hypot(*(q - a)), np.hypot(*(q - b)))]
        d = min(cand)
        if d < bd:
            best, bd = it, d
    return best


def plan_bridges(centers, links, types, ground, spots, crs, bbox, say=lambda s: None, prof=None):
    """다리 자리 · 범위 · 높이를 정함 → [{path (n,2 · 5 m 간격), z (n) | None, w | None, src 'link' | 'bti'}]

    ★[JACK 1221 영상 «다리가 지 마음대로 여기저기 · 도로가 불쑥 · 다리 아래 사진이 안 지워짐» · 그 현장을 재 봄]
      · «넓은 도로가 꺼지는 곳 = 다리» 로 찾던 것은 비탈 · 터널 위를 다리로 잘못 봄 (4곳 모두 틀림) → 없앰. 다리 = 자료에 있는 것만 (교통링크 · 교량 제원 좌표).
      · 링크의 다리 길이가 실제보다 짧음 (실제 430 m 인데 링크 409 m · 끝이 비탈 중간) → 다리 높이를 끝점 땅으로 잡으면 처짐.
      · 수치지도 표고점은 **도로 위 높이** 를 찍어 둠 (그 현장: 102.7 → 95.1 로 매끈 · 아래 땅은 70 ~ 75) → 그 점들로 도로 종단을 잡아
        다리 높이 = 종단 · 다리 범위 = 종단이 땅보다 2 m 넘게 높은 구간까지 늘림 (실제 교대 자리)."""
    import pyproj
    from . import bti
    tf = pyproj.Transformer.from_crs('EPSG:4326', crs, always_xy=True)
    tb = pyproj.Transformer.from_crs(crs, 'EPSG:4326', always_xy=True)
    lon, lat = tb.transform([bbox[0], bbox[2], bbox[2], bbox[0]], [bbox[1], bbox[1], bbox[3], bbox[3]])
    R = [(_resample(c['pts'], 5.0)[0], c['w'], ci) for ci, c in enumerate(centers) if len(c['pts']) >= 2]
    prof = prof if prof is not None else road_profiles(centers, links, types, spots, say)
    S = np.asarray(spots, float).reshape(-1, 3) if spots is not None and len(spots) else np.zeros((0, 3))
    tun = [_resample(np.asarray(l, float), 5.0)[0] for l, ty in zip(links, types) if ty in ('터널', '지하도로') and len(l) >= 2]
    if len(S) and tun:                                        # 터널 위 (산 위) 에 찍힌 표고점은 도로 높이가 아님 → 뺌
        T = np.vstack(tun)
        S = S[np.array([np.hypot(T[:, 0] - x, T[:, 1] - y).min() > 40.0 for x, y, _ in S])]
    cand = [(P, 'link') for ty, P in chains(links, types) if ty in ('교량', '고가도로')]
    have = [_resample(P, 5.0)[0] for P, _ in cand]
    for it in bti.near('bridge', min(lat), min(lon), max(lat), max(lon), say):       # 링크에 없는 다리 = 제원 좌표로 (좌표가 연장과 맞을 때만)
        if not it['s'] or not it['e'] or it['len'] < 12:
            continue
        a = np.array(tf.transform(it['s'][1], it['s'][0]), float); b2 = np.array(tf.transform(it['e'][1], it['e'][0]), float)
        d = float(np.hypot(*(b2 - a)))
        if not (0.5 * it['len'] <= d <= 1.6 * it['len'] + 20):
            continue
        mid = (a + b2) / 2
        if any(np.hypot(D[:, 0] - mid[0], D[:, 1] - mid[1]).min() < 60 for D in have):
            continue
        cand.append((np.array([a, b2]), 'bti')); have.append(_resample(np.array([a, b2]), 5.0)[0])
    out = []
    for P, src in cand:
        Ql = _resample(P, 5.0)[0]
        best, bf = None, 0.6
        for Qc, w, ci in R:                                   # 이 다리가 올라탄 도로 중심선
            dmin = np.array([np.hypot(Qc[:, 0] - x, Qc[:, 1] - y).min() for x, y in Ql[::2]])
            fr = float((dmin < 10).mean())
            if fr > bf:
                best, bf = (Qc, w, ci), fr
        rec = {'path': Ql, 'z': None, 'w': None, 'src': src}
        pf = prof.get(best[2]) if best is not None else None
        if pf is not None:
            Qc, zr, lo, hi = pf['Q'], pf['z'], pf['lo'], pf['hi']
            g = ground(Qc[:, 0], Qc[:, 1])
            i0 = int(np.hypot(Qc[:, 0] - Ql[0, 0], Qc[:, 1] - Ql[0, 1]).argmin()); i1 = int(np.hypot(Qc[:, 0] - Ql[-1, 0], Qc[:, 1] - Ql[-1, 1]).argmin())
            i0, i1 = min(i0, i1), max(i0, i1)
            if hi - lo >= 4 and i1 > lo and i0 < hi and float(np.nanmax(zr[i0:i1 + 1] - g[i0:i1 + 1])) > 2.5:
                while i0 > max(0, lo) and zr[i0 - 1] - g[i0 - 1] > 2.0:
                    i0 -= 1
                while i1 < min(len(Qc) - 1, hi) and zr[i1 + 1] - g[i1 + 1] > 2.0:
                    i1 += 1
                rec = {'path': Qc[i0:i1 + 1], 'z': zr[i0:i1 + 1].copy(), 'w': pf['w'] - 3.0, 'src': src}
        out.append(rec)
    return out


def road_profiles(centers, links, types, spots, say=lambda s: None, ground=None):
    """도로 종단 (도로 위 높이) 을 수치지도 표고점으로 잡음 → {중심선 번호: {Q (n,2 · 5 m), z (n), lo, hi, w, portals [(i, 밖 쪽 ±1)]}}

    ★[JACK 1221 스샷 «시점 · 종점이 기존 도로랑 잘 연결되지 않음 · 터널이 안 만들어짐»] 다리만 종단에 맞추고 앞뒤 도로 · 터널 쪽은 등고선 땅 그대로라 턱이 졌음
      → 같은 종단으로 앞뒤 도로를 깎고 쌓고 (grade_profiles) · 종단이 산을 만나는 터널 끝에 갱구 (build).
    표고점: 도로 둘레 30 m (상 · 하행 나란한 고속도로) · 터널 위 산의 점 · 이웃과 기울기 8 % 넘게 튀는 점은 뺌. 점 사이는 곧게 · 밖은 끝 기울기로 (최대 6 %) 터널 입구 · 500 m 까지."""
    S = np.asarray(spots, float).reshape(-1, 3) if spots is not None and len(spots) else np.zeros((0, 3))
    tun = [_resample(np.asarray(l, float), 5.0)[0] for l, ty in zip(links, types) if ty in ('터널', '지하도로') and len(l) >= 2]
    T = np.vstack(tun) if tun else np.zeros((0, 2))
    if len(S) and len(T):
        S = S[np.array([np.hypot(T[:, 0] - x, T[:, 1] - y).min() > 40.0 for x, y, _ in S])]
    out = {}
    if len(S) < 2:
        return out
    for ci, c in enumerate(centers):
        if len(c['pts']) < 2 or c['w'] < 9.0:               # 넓은 도로만 (좁은 길은 둘레 땅 점이 섞임)
            continue
        Qc = _resample(c['pts'], 5.0)[0]
        if len(Qc) < 8:
            continue
        st = np.arange(len(Qc)) * 5.0
        idx, zs = [], []
        for x, y, z in S:
            dd = np.hypot(Qc[:, 0] - x, Qc[:, 1] - y)
            j = int(dd.argmin())
            if dd[j] <= 30 and 0 < j < len(Qc) - 1:
                idx.append(j); zs.append(z)
        if len(idx) < 2:
            continue
        o = np.argsort(idx); si, sz = st[np.array(idx)[o]], np.array(zs)[o]
        keepm = np.ones(len(si), bool)
        for _ in range(4):
            ii = np.where(keepm)[0]
            if len(ii) < 3:
                break
            med = np.median(sz[ii])
            gr = np.abs(np.diff(sz[ii])) / np.maximum(np.diff(si[ii]), 5.0)
            badj = np.where(gr > 0.08)[0]
            if not len(badj):
                break
            j = badj[0]
            keepm[ii[j] if abs(sz[ii[j]] - med) > abs(sz[ii[j + 1]] - med) else ii[j + 1]] = False
        si, sz = si[keepm], sz[keepm]
        if len(si) < 2 or si[-1] - si[0] < 40:
            continue
        zr = np.interp(st, si, sz)
        g0 = float(np.clip((sz[1] - sz[0]) / max(si[1] - si[0], 5.0), -0.06, 0.06)); g1_ = float(np.clip((sz[-1] - sz[-2]) / max(si[-1] - si[-2], 5.0), -0.06, 0.06))
        zr = np.where(st < si[0], sz[0] + g0 * (st - si[0]), zr); zr = np.where(st > si[-1], sz[-1] + g1_ * (st - si[-1]), zr)
        intun = np.array([np.hypot(T[:, 0] - x, T[:, 1] - y).min() < 12.0 for x, y in Qc]) if len(T) else np.zeros(len(Qc), bool)
        lo, hi = int(si[0] // 5), int(si[-1] // 5)
        portals = []
        # ★[JACK 1221 스샷 «터널이 말도 안 되게 이상하게»] 자료의 터널 시작점은 실제 입구보다 100 m 넘게 앞이기도 함 (갱구가 도로 한가운데 간판처럼 섬)
        #   → 터널 구간으로 들어가서도 «땅이 도로보다 8 m 넘게 높아지는 자리» (도로가 실제로 산속으로 들어가는 곳) 까지 깎아 가고, 거기에 갱구. 300 m 안에 없으면 갱구 없음.
        gz = ground(Qc[:, 0], Qc[:, 1]) if ground is not None else None
        for sg in (-1, 1):
            i = lo if sg < 0 else hi
            k = 0
            while 0 < i < len(Qc) - 1 and not intun[i + sg] and k < 100 and not (gz is not None and np.isfinite(gz[i + sg]) and gz[i + sg] - zr[i + sg] > 10.0):
                i += sg; k += 1                                # 터널 표시가 없는데 땅이 도로보다 10 m 넘게 높아지면 거기까지 (늘린 종단을 못 믿음 · 골짜기 = 다리 쪽은 계속 감)
            if 0 < i < len(Qc) - 1 and intun[i + sg] and gz is not None:
                k = 0
                while 0 < i < len(Qc) - 1 and k < 60 and not (np.isfinite(gz[i]) and gz[i] - zr[i] >= 10.0):
                    i += sg; k += 1
                if 0 < i < len(Qc) - 1 and np.isfinite(gz[i]) and gz[i] - zr[i] >= 10.0:
                    portals.append((i, sg))
            if sg < 0:
                lo = i
            else:
                hi = i
        out[ci] = {'Q': Qc, 'z': zr, 'lo': lo, 'hi': hi, 'w': c['w'], 'portals': portals}
    return out


def max_grade(w):
    """도로 폭 → 최대 종단경사 (JACK 1222 «도로 종단 먼저 방식으로 좁은 길까지» · 추천값 그대로): 넓은 길 (고속도로 · 4차로) 5 % · 2차로 8 % · 농로 · 마을길 12 %"""
    return 0.05 if w >= 14.0 else 0.08 if w >= 9.0 else 0.12


def fine_profiles(centers, prof, zfun, spots, road_polys, bridges, tunnels, pins=None):
    """도로망 종단 — 표고점 종단이 없는 길 전부의 종단을 «교차로 높이부터» 정함 → ({중심선 번호: {Q (1 m), z, lo, hi, w, portals: []}}, 통계) · grade_profiles 로 땅을 거기에 맞춤

    ★[JACK 1222 «도로 종단 먼저 방식으로 좁은 길까지» · 스샷 «길들이 다듬어지지 않아 울퉁불퉁하고 푹 꺼진 게 많아 — 소하천 다리도 시종점이 주저앉아 이상하게»]
      자리마다 덧칠 (홈 메우기 · 다리 끝 올림) 하던 것은 길끼리 따로 놀아 둔덕을 만듦 → 도로망을 한 번에:
        ① 길마다 바탕 = 지금 땅을 중심선 따라 읽음 (5 m) · 다리 구간은 양 끝을 곧게 (작은 다리 = 높은 둑 높이로 평평) · 꺼진 곳 닫기 (앞뒤 15 m)
        ② 교차로 = 길 끝들이 6 m 안에 모인 자리 (+ 그 자리를 지나는 다른 길) → 높이 하나: 표고점 종단이 있는 넓은 길이 지나면 그 높이 · 아니면 모인 길들 바탕의 가운데 값
        ③ 길마다 = 양 끝 · 가운데 교차 자리를 교차로 높이에 맞추고, 도로 위 표고점 (도로경계 면 안 · 폭/2 + 1.5 m 안 · 5 m 넘게 다르면 안 믿음) 을 보탬 → 차이를 사이에 곧게 나눔
        ④ 최대 경사 (max_grade) 넘는 곳 = 깎기 · 쌓기 반씩 · 고치는 양은 지형 오차 ±2.5 m 안 · 꺾임을 둥글게 · 양 끝은 교차로 높이 그대로
      터널에 닿는 길 · 표고점 종단이 있는 넓은 길 (prof) 은 건드리지 않음. 결과는 1 m 마다 (땅에 깔 때 계단이 안 지게)."""
    from .mapdesign import in_poly
    prof = prof or {}
    out, stat = {}, {'roads': 0, 'spots': 0, 'len': 0.0, 'nodes': 0}
    S = np.asarray(spots, float).reshape(-1, 3) if spots is not None and len(spots) else np.zeros((0, 3))
    if len(S) and road_polys:                                 # 도로 위 표고점만
        onr = np.zeros(len(S), bool)
        for R_ in road_polys:
            R_ = np.asarray(R_, float)
            if len(R_) < 3:
                continue
            m = (~onr) & (S[:, 0] >= R_[:, 0].min()) & (S[:, 0] <= R_[:, 0].max()) & (S[:, 1] >= R_[:, 1].min()) & (S[:, 1] <= R_[:, 1].max())
            if m.any():
                onr[m] = in_poly(R_, S[m, 0], S[m, 1])
        S = S[onr]
    else:
        S = np.zeros((0, 3))
    T = np.vstack([_resample(np.asarray(t_, float), 5.0)[0] for t_ in tunnels if len(t_) >= 2]) if tunnels else np.zeros((0, 2))
    BR = [(_resample(np.asarray(b_, float), 3.0)[0], bool(sm_)) for b_, sm_ in bridges if len(b_) >= 2]
    PF = [(pf['Q'][pf['lo']:pf['hi'] + 1], pf['z'][pf['lo']:pf['hi'] + 1]) for pf in prof.values() if pf['hi'] > pf['lo']]
    L = {}                                                    # 다룰 길: ci → {Q, z0, zb (다리 곧게), zc (닫기), span, spans, n}
    for ci, c in enumerate(centers):
        if ci in prof or len(c['pts']) < 2:
            continue
        Qc = _resample(c['pts'], 5.0)[0]
        n = len(Qc)
        if n < 3:
            continue
        if len(T) and np.hypot(Qc[:, None, 0] - T[None, :, 0], Qc[:, None, 1] - T[None, :, 1]).min() < 12.0:
            continue
        z0 = np.asarray(zfun(Qc[:, 0], Qc[:, 1]), float)
        if not np.isfinite(z0).all():
            continue
        zb = z0.copy(); span = np.zeros(n, bool); spans = []
        for Bp, sm_ in BR:
            ii = np.nonzero(np.hypot(Qc[:, None, 0] - Bp[None, :, 0], Qc[:, None, 1] - Bp[None, :, 1]).min(1) < 5.0)[0]
            if len(ii) < 1:
                continue
            i0, i1 = max(0, int(ii[0]) - 1), min(n - 1, int(ii[-1]) + 1)
            if i1 > i0:
                spans.append((i0, i1, sm_))
        for i0, i1, sm_ in spans:
            zb[i0:i1 + 1] = np.linspace(zb[i0], zb[i1], i1 - i0 + 1); span[i0:i1 + 1] = True       # 다리 구간 = 양 끝 도로 높이를 곧게 (1222: 높은 쪽으로 평평하게 하면 낮은 쪽이 도로에서 뜸)
        K = min(3, max(1, (n - 1) // 2))
        pd_ = np.pad(zb, K, mode='edge'); dl_ = np.array([pd_[i:i + 2 * K + 1].max() for i in range(n)])
        pd_ = np.pad(dl_, K, mode='edge'); zc = np.array([pd_[i:i + 2 * K + 1].min() for i in range(n)])
        L[ci] = {'Q': Qc, 'z0': z0, 'zb': zb, 'zc': zc, 'span': span, 'spans': spans, 'n': n}
    if not L:
        return out, stat
    # 교차로: 끝점 모으기 (6 m)
    EP = [(ci, e, d['Q'][e]) for ci, d in L.items() for e in (0, d['n'] - 1)]
    XY = np.array([q for _, _, q in EP], float)
    lab = -np.ones(len(EP), int); nn = 0
    for i in range(len(EP)):
        if lab[i] >= 0:
            continue
        lab[i] = nn; stack = [i]
        while stack:
            j = stack.pop()
            for k in np.nonzero((lab < 0) & (np.hypot(XY[:, 0] - XY[j, 0], XY[:, 1] - XY[j, 1]) < 6.0))[0]:
                lab[k] = nn; stack.append(int(k))
        nn += 1
    A = {ci: {} for ci in L}                                  # 길마다 기준점 {자리: 목표 높이}
    PA = {ci: {} for ci in L}                                 # 고정점이 붙은 교차로 (다리 끝이 교차로 12 m 안) = 그 교차로를 지나는 길 모두 그 높이로 (만나는 길 전체가 따라옴)
    for g_ in range(nn):
        mem = [EP[i] for i in np.nonzero(lab == g_)[0]]
        c0 = np.mean([q for _, _, q in mem], 0)
        zs = [L[ci]['zc'][e] for ci, e, _ in mem]; mids = []
        for cj, d in L.items():                               # 이 자리를 지나는 다른 길 (가운데)
            if any(cj == ci for ci, _, _ in mem):
                continue
            dd = np.hypot(d['Q'][:, 0] - c0[0], d['Q'][:, 1] - c0[1]); j = int(dd.argmin())
            if dd[j] < 6.0 and 0 < j < d['n'] - 1:
                mids.append((cj, j)); zs.append(d['zc'][j])
        zn = None
        for Qp, zp in PF:                                     # 표고점 종단이 있는 넓은 길이 지나면 그 높이
            dd = np.hypot(Qp[:, 0] - c0[0], Qp[:, 1] - c0[1]); j = int(dd.argmin())
            if dd[j] < 9.0:
                zn = float(zp[j]); break
        if zn is None:
            if len(zs) < 2:
                continue                                      # 혼자 끝나는 길 끝 = 그대로
            zn = float(np.median(zs))
        pz = [float(p_[2]) for p_ in (pins or []) if float(np.hypot(c0[0] - p_[0], c0[1] - p_[1])) < 12.0]
        if pz:
            zn = float(np.mean(pz))
        stat['nodes'] += 1
        for ci, e, _ in mem:
            A[ci][e] = zn
            if pz:
                PA[ci][e] = zn
        for cj, j in mids:
            A[cj][j] = zn
            if pz:
                PA[cj][j] = zn
    best = {}                                                 # 표고점 → 가장 가까운 길 하나
    for x, y, z in S:
        bd, bc, bi = 1e9, None, 0
        for ci, d in L.items():
            dd = np.hypot(d['Q'][:, 0] - x, d['Q'][:, 1] - y); j = int(dd.argmin())
            if dd[j] < bd:
                bd, bc, bi = float(dd[j]), ci, j
        if bc is not None and bd <= float(centers[bc]['w']) / 2 + 1.5:
            best.setdefault(bc, []).append((bi, float(z)))
    for ci, d in L.items():
        n, zc, zb, span = d['n'], d['zc'], d['zb'], d['span']
        st = np.arange(n) * 5.0
        D = {0: 0.0, n - 1: 0.0}
        for i_, zn in A[ci].items():
            D[i_] = float(np.clip(zn - zc[i_], -2.5, 2.5))
        ns = 0
        for bi, z in best.get(ci, []):
            if abs(z - zc[bi]) <= 5.0 and not span[bi] and bi not in A[ci]:
                D[bi] = float(z - zc[bi]); ns += 1
        ks = sorted(D)
        zt = zc + np.interp(st, st[ks], [D[k_] for k_ in ks])
        e0v, e1v = float(zt[0]), float(zt[-1])
        g = max_grade(float(centers[ci]['w']))
        Dm = np.abs(st[:, None] - st[None, :])
        zt = (np.min(zt[None, :] + g * Dm, 1) + np.max(zt[None, :] - g * Dm, 1)) / 2.0      # 위 · 아래 한계의 가운데 = 경사 g 안
        zt = np.clip(zt, zb - 2.5, zb + 2.5)                  # 고치는 양 = 지형 오차 (±2.5 m) 안으로만 (안 묶으면 원래 가파른 산길을 누르느라 20 m 넘게 깎고 쌓음)
        zt[0], zt[-1] = e0v, e1v                              # 양 끝 = 교차로 높이 그대로
        for _ in range(4 if n >= 5 else 0):
            zt[1:-1] = (zt[:-2] + 2 * zt[1:-1] + zt[2:]) / 4.0
        pk = dict(PA[ci])                                     # 고정점 (JACK 1222 다리 끝점을 사람이 정함): 그 자리는 그 높이 · 길 전체가 경사 안에서 따라옴 (그 자리만 뾰족하지 않게)
        for px_, py_, pz_ in (pins or []):
            dd = np.hypot(d['Q'][:, 0] - px_, d['Q'][:, 1] - py_); j = int(dd.argmin())
            if dd[j] < 8.0:
                pk[j] = float(pz_)
        if pk:
            for _ in range(3):
                ks2 = sorted(set([0, n - 1]) | set(pk))
                zt = zt + np.interp(st, st[ks2], [pk[k_] - zt[k_] if k_ in pk else 0.0 for k_ in ks2])
                zt = (np.min(zt[None, :] + g * Dm, 1) + np.max(zt[None, :] - g * Dm, 1)) / 2.0
            for k_, v_ in pk.items():
                zt[k_] = v_
            for _ in range(2 if n >= 5 else 0):
                zs_ = zt.copy(); zs_[1:-1] = (zt[:-2] + 2 * zt[1:-1] + zt[2:]) / 4.0
                for k_, v_ in pk.items():
                    zs_[k_] = v_
                zt = zs_
        for i0, i1, sm_ in d['spans']:                        # 다리 구간 = 양 끝을 다시 곧게 (작은 다리 = 평평 · 고정점이 있으면 그 두 높이를 곧게)
            haspin = any(i0 <= k_ <= i1 for k_ in pk)
            za, ze = zt[i0], zt[i1]
            if haspin:
                ka = [k_ for k_ in sorted(pk) if i0 <= k_ <= i1]
                za, ze = pk[ka[0]] if abs(ka[0] - i0) <= 2 else za, pk[ka[-1]] if abs(ka[-1] - i1) <= 2 else ze
            zt[i0:i1 + 1] = np.linspace(za, ze, i1 - i0 + 1)
        Q1 = _resample(d['Q'], 1.0)[0]                        # 1 m 마다 (땅에 깔 때 계단이 안 지게)
        s1 = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(Q1, axis=0).T))])
        z1 = np.interp(s1, st * (s1[-1] / max(st[-1], 1e-9)), zt)
        out[ci] = {'Q': Q1, 'z': z1, 'lo': 0, 'hi': len(Q1) - 1, 'w': float(centers[ci]['w']), 'portals': [], 'pinned': bool(pk)}
        stat['roads'] += 1; stat['spots'] += ns; stat['len'] += float(st[-1])
    return out, stat


def membrane(Z, gx0, gy0, cell, profs, road_polys, bridge_paths, tunnel_paths, lim=2.5):
    """도로경계 면 안을 «팽팽한 막» 으로 고름 → (새 Z, 고른 넓이 ㎡, 그중 0.1 m 넘게 바뀐 넓이 ㎡, 가장 크게 바뀐 m)
    ★[JACK 1222 «도로 (길) 경계가 있는데 왜 다듬기가 안 된 부분이 · 13 % 문제 모두 해결»] 다듬기는 중심선 ± 폭/2 띠로만 들어가 교차로 · 넓어지는 곳 · 중심선 없는 길이 빠짐.
      전에 «가장 가까운 종단 높이를 그대로» 깔아 본 것은 길과 길의 경계에 턱이 생겨 버림 (턱 5.0 → 5.3 %). 이번에는:
        고정 = 종단이 있는 중심선 자리 (그 높이) · 풀 곳 = 도로경계 면 안의 나머지 칸 → 면 안에서만 이웃 평균을 되풀이 (면 밖 땅은 안 섞임) = 길 사이가 계단 없이 이어짐.
        중심선이 없는 면 = 고정이 없으므로 면 안에서 고르게만 (큰 기울기는 남고 울퉁불퉁만 빠짐).
      다리 (8 m) · 터널 (20 m) 곁은 그대로 · 한 칸을 lim (지형 오차 2.5 m) 넘게는 안 고침 · 면 밖 3 m 는 완만히 이음."""
    import cv2
    from .mapextras import raster_polys
    ny, nx = Z.shape
    PM = raster_polys([np.asarray(R_, float) for R_ in (road_polys or []) if len(R_) >= 3], gx0, gy0, cell, Z.shape)
    if not PM.any():
        return Z, 0.0, 0.0, 0.0

    def near(paths, r):
        bm = np.ones(Z.shape, np.uint8)
        for B_ in paths or []:
            B_ = _resample(np.asarray(B_, float), max(1.0, cell))[0]
            ix = np.round((B_[:, 0] - gx0) / cell).astype(int); iy = np.round((B_[:, 1] - gy0) / cell).astype(int)
            okb = (ix >= 0) & (ix < nx) & (iy >= 0) & (iy < ny)
            bm[iy[okb], ix[okb]] = 0
        return cv2.distanceTransform(bm, cv2.DIST_L2, 5) * cell <= r if (bm == 0).any() else np.zeros(Z.shape, bool)
    PM &= ~near(bridge_paths, 8.0) & ~near(tunnel_paths, 20.0)
    FX = np.zeros(Z.shape, bool); ZF = Z.astype(np.float32).copy()
    for pf in profs:                                          # 고정 = 종단 자리 (1 m 마다 · 5 m 간격 종단은 사이도)
        Q, zr = pf['Q'], pf['z']
        for i in range(pf['lo'], pf['hi']):
            d_ = float(np.hypot(*(Q[i + 1] - Q[i])))
            for k in range(0, max(1, int(d_ / cell)) + 1):
                t_ = min(1.0, k * cell / max(d_, 1e-9)); q_ = Q[i] + (Q[i + 1] - Q[i]) * t_
                ix, iy = int(round((q_[0] - gx0) / cell)), int(round((q_[1] - gy0) / cell))
                if 0 <= ix < nx and 0 <= iy < ny and PM[iy, ix]:
                    FX[iy, ix] = True; ZF[iy, ix] = zr[i] + (zr[i + 1] - zr[i]) * t_
    free = PM & ~FX
    if not free.any():
        return Z, 0.0, 0.0, 0.0
    # ★[JACK 1222 스샷 «도로가 아직도 안에가 찌그러지는 게 보여» · 재 본 자리: 합류부 빗금 위 지그재그 주름] 원인 = 중심선을 한 칸짜리 줄로 고정 → 비스듬한 선은 계단 꼴 칸이라
    #   그 계단을 따라 주름 · 합류하는 두 길의 높이가 다르면 그 사이가 접힘. → ① 가까운 (6 m) 고정 칸끼리 높이를 먼저 고르게 ② 풀고 난 뒤 면 전체를 (고정 칸도) 몇 번 더 고름
    kf = int(round(6.0 / cell)) | 1
    Wf = FX.astype(np.float32)
    for _ in range(3):
        nf = cv2.blur(ZF * Wf, (kf, kf), borderType=cv2.BORDER_REPLICATE); df = cv2.blur(Wf, (kf, kf), borderType=cv2.BORDER_REPLICATE)
        ZF = np.where(FX, nf / np.maximum(df, 1e-6), ZF).astype(np.float32)
    W = PM.astype(np.float32); U = ZF.copy()
    k = 3
    for it in range(400):                                     # 면 안에서만 이웃 평균 (면 밖 칸은 무게 0) · 고정 칸은 그대로
        num = cv2.blur(U * W, (k, k), borderType=cv2.BORDER_REPLICATE); den = cv2.blur(W, (k, k), borderType=cv2.BORDER_REPLICATE)
        Un = np.where(den > 1e-6, num / np.maximum(den, 1e-6), U)
        U = np.where(free, Un, U)
    for it in range(max(4, int(round(8.0 / cell)))):          # 마무리: 고정 칸까지 함께 (줄 따라 남은 주름을 폄 · 큰 높이는 안 바뀜)
        num = cv2.blur(U * W, (k, k), borderType=cv2.BORDER_REPLICATE); den = cv2.blur(W, (k, k), borderType=cv2.BORDER_REPLICATE)
        U = np.where(PM & (den > 1e-6), num / np.maximum(den, 1e-6), U)
    U = np.where(PM, np.clip(U, Z - lim, Z + lim), Z).astype(np.float64)
    out = np.where(PM, U, Z)
    # 면 밖 3 m = 막을 바깥으로 늘인 값과 원래 땅을 완만히 섞음 (면 가장자리에 턱이 안 지게)
    dout = cv2.distanceTransform((~PM).astype(np.uint8), cv2.DIST_L2, 5) * cell
    ring = (~PM) & (dout <= 3.0)
    if ring.any():
        kk = int(round(6.0 / cell)) | 1
        num = cv2.blur((U * PM).astype(np.float32), (kk, kk)); den = cv2.blur(PM.astype(np.float32), (kk, kk))
        ext = np.where(den > 1e-3, num / np.maximum(den, 1e-3), Z)
        w_ = np.clip(1.0 - dout / 3.0, 0, 1)
        blend = w_ * ext + (1 - w_) * Z
        out = np.where(ring & (den > 1e-3), np.clip(blend, Z - lim, Z + lim), out)
    dif = np.abs(out - Z)
    return out, float(PM.sum() * cell * cell), float((dif[PM] > 0.1).sum() * cell * cell), float(dif.max())


def lay_polys(Z, gx0, gy0, cell, profs, road_polys, bridge_paths, maxd=15.0):
    """도로경계 면 전체를 도로 종단 높이로 깖 → (새 Z, 깐 넓이 ㎡ · 그중 띠 밖이던 넓이 ㎡)
    ★[JACK 1222 «도로 (길) 경계가 있는데 왜 다듬기가 안 된 부분이 있는지» · 재 본 현장: 다듬기가 중심선 ± 폭/2 띠로만 들어가 도로 면의 13 % (교차로 · 넓어지는 곳) 가 빠짐 · 자료 폭은 실제보다 3 m 넓음]
      면 안의 칸마다 가장 가까운 종단 자리 (maxd m 안) 의 높이 — 다리 곁 (6 m) 은 뺌 (상판 밑 땅은 그대로) · 종단이 없는 면 (중심선 없는 길) 은 그대로."""
    import cv2
    from .mapextras import raster_polys
    ny, nx = Z.shape
    PM = raster_polys([np.asarray(R_, float) for R_ in (road_polys or []) if len(R_) >= 3], gx0, gy0, cell, Z.shape)
    if not PM.any():
        return Z, 0.0, 0.0
    src = np.ones(Z.shape, np.uint8); zs = np.full(Z.shape, np.nan, np.float32)
    for pf in profs:
        Q, zr = pf['Q'], pf['z']
        for i in range(pf['lo'], pf['hi'] + 1):
            ix, iy = int(round((Q[i][0] - gx0) / cell)), int(round((Q[i][1] - gy0) / cell))
            if 0 <= ix < nx and 0 <= iy < ny:
                src[iy, ix] = 0; zs[iy, ix] = zr[i]
        for i in range(pf['lo'], pf['hi']):                   # 5 m 간격 종단 = 사이도 찍음
            d_ = float(np.hypot(*(Q[i + 1] - Q[i])))
            for k in range(1, int(d_ / cell)):
                t_ = k * cell / d_; q_ = Q[i] + (Q[i + 1] - Q[i]) * t_
                ix, iy = int(round((q_[0] - gx0) / cell)), int(round((q_[1] - gy0) / cell))
                if 0 <= ix < nx and 0 <= iy < ny and src[iy, ix]:
                    src[iy, ix] = 0; zs[iy, ix] = zr[i] + (zr[i + 1] - zr[i]) * t_
    if not (src == 0).any():
        return Z, 0.0, 0.0
    dist, lab = cv2.distanceTransformWithLabels(src, cv2.DIST_L2, 5, labelType=cv2.DIST_LABEL_PIXEL)
    ys0, xs0 = np.nonzero(src == 0)
    lut = np.full(int(lab.max()) + 1, np.nan, np.float32); lut[lab[ys0, xs0]] = zs[ys0, xs0]
    zn = lut[lab]
    m = PM & (dist * cell <= maxd) & np.isfinite(zn)
    m &= np.abs(np.where(np.isfinite(zn), zn, Z) - Z) <= 1.5     # 1.5 m 넘게 다르면 다른 높이의 길 (고속도로 옆 측도 · 입체 교차) 로 보고 그대로
    if bridge_paths:
        bm = np.ones(Z.shape, np.uint8)
        for B_ in bridge_paths:
            B_ = _resample(np.asarray(B_, float), max(1.0, cell))[0]
            ix = np.round((B_[:, 0] - gx0) / cell).astype(int); iy = np.round((B_[:, 1] - gy0) / cell).astype(int)
            okb = (ix >= 0) & (ix < nx) & (iy >= 0) & (iy < ny)
            bm[iy[okb], ix[okb]] = 0
        m &= cv2.distanceTransform(bm, cv2.DIST_L2, 5) * cell > 6.0
    was = np.abs(Z - np.where(m, zn, Z)) > 0.05
    out = np.where(m, zn, Z)
    return out, float(m.sum() * cell * cell), float(was.sum() * cell * cell)


def grade_profiles(Z, gx0, gy0, cell, prof, bridge_paths, slope=1.5):
    """도로 종단대로 땅을 깎고 쌓음 (절토 · 성토 · 비탈 1:1.5) — 다리 구간은 빼고 터널 입구까지 → (새 Z, 깎은 · 쌓은 가장 큰 높이, 고친 길이 m)"""
    ny, nx = Z.shape
    Z0 = Z
    CUT = np.full(Z.shape, np.inf); FIL = np.full(Z.shape, -np.inf); RD = np.full(Z.shape, np.nan); RDd = np.full(Z.shape, np.inf)
    B = np.vstack([np.asarray(q, float) for q in bridge_paths]) if bridge_paths else np.zeros((0, 2))
    mx, ln = 0.0, 0.0
    for pf in prof.values():
        Q, zr, hw = pf['Q'], pf['z'], pf['w'] / 2.0
        gates = []                                            # 갱구 면 (자리 · 터널 안쪽 방향) — 그 뒤쪽 땅은 안 깎음 (산이 터널 통을 덮게 · 1221: 통이 산 밖으로 삐져나옴)
        for pi, sg in pf.get('portals') or []:
            j = min(len(Q) - 1, max(0, pi - sg * 2))
            d_ = Q[pi] - Q[j]; d_ = d_ / (np.hypot(*d_) or 1.0)
            gates.append((Q[pi], d_))
        for i in range(pf['lo'], pf['hi'] + 1):
            x, y = Q[i]
            if len(B) and np.hypot(B[:, 0] - x, B[:, 1] - y).min() < 4.0:
                continue                                      # 다리 구간 = 땅은 그대로 (상판이 뜸)
            fx, fy = (x - gx0) / cell, (y - gy0) / cell
            if not (1 <= fx < nx - 2 and 1 <= fy < ny - 2):
                continue
            g = float(Z0[int(round(fy)), int(round(fx))])
            dz = g - zr[i]
            if dz > 13.0 or dz < -30.0:
                continue                                      # 깎기 13 m 넘음 = 터널 속 (갱구는 덮개 8 m 에서 섬) · 쌓기 30 m 넘음 = 자료가 안 맞음
            R = hw + min(45.0, slope * abs(dz)) + cell
            ix0, ix1 = max(0, int((x - R - gx0) / cell)), min(nx - 1, int((x + R - gx0) / cell) + 1)
            iy0, iy1 = max(0, int((y - R - gy0) / cell)), min(ny - 1, int((y + R - gy0) / cell) + 1)
            X = gx0 + np.arange(ix0, ix1 + 1) * cell; Y = gy0 + np.arange(iy0, iy1 + 1) * cell
            d = np.hypot(X[None, :] - x, Y[:, None] - y)
            for gp, gd in gates:                              # 갱구 면 뒤 (터널 안쪽) 칸은 건드리지 않음
                if abs(x - gp[0]) + abs(y - gp[1]) < 160.0:
                    d = np.where((X[None, :] - gp[0]) * gd[0] + (Y[:, None] - gp[1]) * gd[1] > 0.5, 1e9, d)
            sl = (slice(iy0, iy1 + 1), slice(ix0, ix1 + 1))
            out_ = np.maximum(0.0, d - hw) / slope
            if dz >= 0:
                CUT[sl] = np.minimum(CUT[sl], np.where(d <= R, zr[i] + out_, np.inf))
            else:
                FIL[sl] = np.maximum(FIL[sl], np.where(d <= R, zr[i] - out_, -np.inf))
            m = (d <= hw) & (d < RDd[sl])
            RD[sl] = np.where(m, zr[i], RD[sl]); RDd[sl] = np.where(m, d, RDd[sl])
            mx = max(mx, abs(dz)); ln += 5.0
    out = np.maximum(np.minimum(Z0, CUT), FIL)
    ok = np.isfinite(RD)
    out[ok] = RD[ok]
    return out, mx, ln


def build(links, types, centers, ground, inside, origin, crs, bbox, opts=None, say=lambda s: None, satf=None, planned=None, prof=None):
    """→ (세모 (pos, uv) | None, 그림 (Atlas), 노면 표시 [(E, N, 방향 rad, 글 | '→', 크기 m)], 정보, 상판 윗면 {땅 그림 파일: (pos, uv)})
    satf 가 있으면 교량 상판 윗면에 그 자리 위성사진을 입힘 (JACK 1221 스샷: 민무늬 상판이 사진 속 다리와 따로 놂 → 사진을 그대로 들어 올림)."""
    import pyproj
    o = dict(bridge=1, sign=1, mark=1, portal=0)             # 터널 갱구 = 기본 끔 (링크 끝이 실제 갱구 자리가 아니라 엉뚱한 데 섬 · 1221 스샷)
    decks, fills = {}, {}
    phot = list((satf or {}).values())

    def photo_uv(pts):
        """네 점 (x, y) 이 든 땅 그림 조각 → (파일, uv 넷) · 없으면 None"""
        cx, cy = sum(q[0] for q in pts) / 4.0, sum(q[1] for q in pts) / 4.0
        for fn, e0, n0, ts in phot:
            if e0 <= cx < e0 + ts and n0 <= cy < n0 + ts:
                return fn, [(min(1.0, max(0.0, (q[0] - e0) / ts)), min(1.0, max(0.0, (n0 + ts - q[1]) / ts))) for q in pts]
        return None
    o.update(opts or {})
    # 수치지형도 (JACK 1222 «도로경계 · 터널도 써 줘»): 도로경계 면 = 교각이 서면 안 되는 자리를 실제 도로 폭으로 · 터널 면 = 갱구 폭 · 높이 (제원 짝이 없을 때)
    RPOLY = [(np.asarray(R_, float), float(np.min(R_[:, 0])), float(np.min(R_[:, 1])), float(np.max(R_[:, 0])), float(np.max(R_[:, 1]))) for R_ in (o.get('road_polys') or []) if len(R_) >= 3]
    MTUN = [t_ for t_ in (o.get('map_tunnels') or []) if len(t_.get('ring', ())) >= 3]

    MBR = [np.asarray(r_, float) for m_ in (o.get('map_bridges') or []) for r_ in (m_.get('rings') or []) if len(r_) >= 4]

    LANES0 = o.get('lanes0') or {}                           # 처음 만들 때 사진에서 읽어 둔 차선 (다리를 다시 구울 때는 사진이 없으므로 이것을 씀)
    PIM = {}

    def photo_lanes(Q, nrm, w):
        """작은 다리의 차선을 위성사진에서 읽음 (JACK 1222 «소규모 다리들은 정보가 없잖아 — 차선은 원래 위성지도 이미지를 참고해서») → 'two' | 'one' | 'plain' | 'none' | None (사진 없음)
        상판 자리의 사진을 다리 따라 0.5 m · 가로 0.25 m 로 읽어: 가운데 (±0.7 m) 에 노란 줄 = 왕복 2차로 (two) · 흰 점선 = 한 방향 (one) · 줄 없음 = 밝으면 콘크리트 (none) · 어두우면 아스팔트 (plain)"""
        if not phot:
            return None
        from PIL import Image
        Q5 = _resample(Q, 0.5)[0]
        if len(Q5) < 4:
            return None
        t_ = np.gradient(Q5, axis=0); t_ = t_ / np.maximum(np.hypot(t_[:, 0], t_[:, 1]), 1e-9)[:, None]; n_ = np.stack([-t_[:, 1], t_[:, 0]], 1)
        offs = np.arange(-w / 2 + 0.3, w / 2 - 0.29, 0.25)
        if len(offs) < 3:
            return None
        PX = Q5[2:-2, None, 0] + n_[2:-2, None, 0] * offs[None, :]; PY = Q5[2:-2, None, 1] + n_[2:-2, None, 1] * offs[None, :]
        C = np.full(PX.shape + (3,), np.nan, np.float32)
        for fn, e0, n0, ts in phot:
            m = (PX >= e0) & (PX < e0 + ts) & (PY >= n0) & (PY < n0 + ts) & np.isnan(C[..., 0])
            if not m.any():
                continue
            if fn not in PIM:
                if len(PIM) > 4:
                    PIM.clear()
                try:
                    PIM[fn] = np.asarray(Image.open(fn).convert('RGB'))
                except Exception:                            # noqa: BLE001
                    continue
            im = PIM[fn]; sc = im.shape[0] / ts
            ix = np.clip(((PX[m] - e0) * sc).astype(int), 0, im.shape[1] - 1); iy = np.clip(((n0 + ts - PY[m]) * sc).astype(int), 0, im.shape[0] - 1)
            C[m] = im[iy, ix]
        ok = np.isfinite(C[..., 0])
        if ok.mean() < 0.6:
            return None
        r, g, b = C[..., 0], C[..., 1], C[..., 2]
        base = np.nanmedian(C.reshape(-1, 3), 0)               # 포장 바탕색
        mid = np.abs(offs) <= 0.7
        rb = np.where(ok, r - b, np.nan)                                       # 누런빛 = 붉음 − 푸름 · 사진마다 색조가 달라 (재 본 사진: 전체가 푸르스름) 줄마다 가운데 값과 견줌
        yel = ok & (rb - np.nanmedian(rb, 1)[:, None] > 7.0)                   # 노란 줄 = 그 가로줄의 다른 곳보다 9 넘게 누름 (재 본 값: 중앙선 +14 · 줄 없는 콘크리트 +4)
        wht = ok & (np.minimum(np.minimum(r, g), b) > base.mean() + 38)        # 흰 줄
        ym = float(yel[:, mid].any(1).mean()); wm = float(wht[:, mid].any(1).mean())
        if ym > 0.35:
            return 'two'
        if 0.18 < wm < 0.8 and w >= 5.0:
            return 'one'
        return 'none' if float(base.mean()) > 128 else 'plain'

    def fit_deck(Q, nrm, w):
        """상판을 사진 (= 수치지형도 교량 면 · 없으면 도로경계 면) 에 맞춤 → (옮긴 Q, 폭, 맞췄는가)
        ★[JACK 1222 스샷 «교량의 폭도 위성사진에 맞춰서 · 폭이 안 맞아»] 전에는 중심선 + 폭 + 여유 3 m → 사진 속 도로보다 넓고 옆으로 어긋남.
        자리마다 다리와 직각으로 ±20 m 를 0.25 m 씩 재서 면 안에 든 구간의 가운데 · 길이를 읽고, 폭 = 가운데 값 · 자리 = 매끈하게 한 가운데 줄."""
        from .mapdesign import in_poly as _inp
        offs = np.arange(-20.0, 20.01, 0.25)
        for rings, lim in ((MBR, 60.0), ([r_[0] for r_ in RPOLY], 40.0)):
            best, bn = None, 0
            for R_ in rings:
                if R_[:, 0].max() < Q[:, 0].min() - 5 or R_[:, 0].min() > Q[:, 0].max() + 5 or R_[:, 1].max() < Q[:, 1].min() - 5 or R_[:, 1].min() > Q[:, 1].max() + 5:
                    continue
                c_ = int(_inp(R_, Q[:, 0], Q[:, 1]).sum())
                if c_ > bn:
                    best, bn = R_, c_
            if best is None or bn < max(2, len(Q) // 3):
                continue
            PX = Q[:, None, 0] + nrm[:, None, 0] * offs[None, :]; PY = Q[:, None, 1] + nrm[:, None, 1] * offs[None, :]
            IN = _inp(best, PX.ravel(), PY.ravel()).reshape(PX.shape)
            wd, ct, ok = np.zeros(len(Q)), np.zeros(len(Q)), np.zeros(len(Q), bool)
            k0 = len(offs) // 2
            for i in range(len(Q)):
                if not IN[i, k0]:
                    continue
                a = k0
                while a > 0 and IN[i, a - 1]:
                    a -= 1
                b = k0
                while b < len(offs) - 1 and IN[i, b + 1]:
                    b += 1
                if 0 < a and b < len(offs) - 1:               # 양쪽 끝이 다 잡힌 자리만
                    wd[i], ct[i], ok[i] = offs[b] - offs[a] + 0.25, (offs[a] + offs[b]) / 2, True
            if ok.sum() < max(2, len(Q) // 3):
                continue
            w2 = float(np.median(wd[ok]))
            if not (2.5 <= w2 <= lim) or abs(float(np.median(ct[ok]))) > 8.0:
                continue
            ct2 = np.interp(np.arange(len(Q)), np.nonzero(ok)[0], ct[ok])
            if len(Q) >= 7:
                ct2 = np.convolve(np.pad(ct2, 3, mode='edge'), np.ones(7) / 7.0, mode='valid')
            return Q + nrm * ct2[:, None], w2, True
        return Q, w, False

    def _mtun(c):                                            # 이 점에서 40 m 안의 수치지형도 터널 (가장 가까운 것) → {w, h, name} | None
        best, bd = None, 40.0
        for t_ in MTUN:
            R_ = np.asarray(t_['ring'], float); A_, B_ = R_, np.roll(R_, -1, 0)
            d_ = B_ - A_; l2 = np.maximum((d_ ** 2).sum(1), 1e-9)
            u_ = np.clip(((c[0] - A_[:, 0]) * d_[:, 0] + (c[1] - A_[:, 1]) * d_[:, 1]) / l2, 0, 1)
            dd = float(np.hypot(A_[:, 0] + u_ * d_[:, 0] - c[0], A_[:, 1] + u_ * d_[:, 1] - c[1]).min())
            if dd < bd:
                best, bd = t_, dd
        return best
    tf = pyproj.Transformer.from_crs('EPSG:4326', crs, always_xy=True)
    tb = pyproj.Transformer.from_crs(crs, 'EPSG:4326', always_xy=True)
    lon, lat = tb.transform([bbox[0], bbox[2], bbox[2], bbox[0]], [bbox[1], bbox[1], bbox[3], bbox[3]])
    bb = (min(lat), min(lon), max(lat), max(lon))

    def to_xy(p):
        x, y = tf.transform(p[1], p[0])
        return np.array((x, y), float)
    A, M = Atlas(), Mesh(origin)
    info = {'bridges': 0, 'tunnels': 0, 'signs': 0, 'boards': 0, 'marks': 0, 'matched': 0, 'names': []}
    asph, conc, dark, pole = A.cell(0), A.cell(1), A.cell(2), A.cell(3)

    def g1(x, y):
        z = ground(np.array([x]), np.array([y]))[0]
        return float(z) if np.isfinite(z) else None
    # 중심선 점 (표지 방향 · 노면 표시 자리) — 5 m 마다 (x, y, 접선 각)
    CP = []
    for c in centers:
        if len(c['pts']) < 2:
            continue
        P, _, L = _resample(c['pts'], 5.0)
        t = np.gradient(P, axis=0)
        CP.append(np.column_stack([P, np.arctan2(t[:, 1], t[:, 0]), np.full(len(P), c['w'])]))
    CP = np.vstack(CP) if CP else np.zeros((0, 4))

    def road_at(x, y, far=25.0):
        if not len(CP):
            return None
        d = np.hypot(CP[:, 0] - x, CP[:, 1] - y)
        j = int(d.argmin())
        return CP[j] if d[j] <= far else None
    def roadside(p):
        """표지 자리 → (기둥 자리, 길 방향 각, 길 가운데 쪽 단위벡터) — 자료 좌표가 도로 안 (가운데 포함) 이면 가까운 쪽 길가 밖 0.8 m 로 옮김
        (JACK 1221 «기둥도 만들어 잘 배치 · 도로 중앙에 위치하지 않게») · 길이 멀면 그 자리 그대로"""
        ra = road_at(*p)
        if ra is None:
            return p, 0.0, np.array((0.0, 1.0))
        ang = float(ra[2])
        tn, nn = np.array((math.cos(ang), math.sin(ang))), np.array((-math.sin(ang), math.cos(ang)))
        d = p - ra[:2]
        lat, along = float(d @ nn), float(d @ tn)
        side = 1.0 if lat > 0.3 else -1.0                  # 가운데에 찍힌 것 = 달리는 쪽 오른편 길가
        need = ra[3] / 2 + 0.8
        if abs(lat) < need:
            p = ra[:2] + tn * along + nn * side * need
        return p, ang, -nn * side
    if o['bridge'] and links:
        from . import bti
        BR = bti.near('bridge', bb[0], bb[1], bb[2], bb[3], say)
        TN = bti.near('tunnel', bb[0], bb[1], bb[2], bb[3], say)
        used, done_pts = set(), []

        def end_z(p, d):
            """다리 끝 높이 = 끝점과 그 바깥 15 m 안에서 가장 높은 땅 (끝점 좌표가 비탈 중간에 찍혀도 다리가 처지지 않게)"""
            z3, z6 = g1(*(p + d * 3.0)), g1(*(p + d * 6.0))
            if z3 is not None and z6 is not None and abs(z3 - z6) < 0.5:
                return z3                                  # 끝 밖 도로가 고르게 다듬어져 있음 (도로망 종단) = 그 높이 그대로 (1222: 15 m 안 가장 높은 땅을 쓰면 상판이 도로에서 2 m 뜸)
            zs = [g1(*(p + d * k)) for k in (0.0, 5.0, 10.0, 15.0)]
            zs = [z for z in zs if z is not None]
            return max(zs) if zs else None

        EDIT = o.get('bridge_edit') or {}                    # 다리마다 고친 값 (JACK 1222 «다리는 MCP 로 고쳐지게» · roadview/bridge_edit.py) {id: {lanes, w, dz, hidden, piers}}
        info['decks_meta'] = []
        nseq = [0]

        def deck(Q, t, L, tan, nrm, ins, w, za=None, zb=None, zprof=None, twin=False, pad=3.0, name='', small=False, fix_id=None):
            """선 Q (5 m 간격 · 그릴 때는 짧은 다리 1 m + 절점 · 손 교각 자리를 끼워 넣음) 를 따라 상판 · 난간 · 교각 → 만들었으면 True"""
            if fix_id:                                         # 사람이 새로 넣은 다리 = 제 번호 (자료 다리의 차례 번호를 밀지 않음)
                bid = str(fix_id)
            else:
                bid = 'b%d' % nseq[0]; nseq[0] += 1           # 차례 = 같은 입력이면 늘 같음 (고친 값은 차례를 안 바꿈)
            ov = EDIT.get(bid) or {}
            name = str(ov.get('name') or name or '')
            Q0a, Q0b = Q[0].copy(), Q[-1].copy()               # 처음 (자료) 끝점
            en = ov.get('ends') or {}
            ea, eb = en.get('a') or [None, None, None], en.get('b') or [None, None, None]
            Q, w, fit_ = fit_deck(Q, nrm, w)                   # 사진 속 다리 (수치지형도 교량 면) 에 폭 · 자리를 맞춤
            if fit_:
                pad = 0.0
            if ov.get('w'):
                w = float(ov['w']); pad = 0.0                 # 사람이 정한 폭 = 그 값 그대로 그림 (여유를 더하지 않음)
            # ---- 높이: 처음 다리 (늘리기 전) 의 시점 0 → 종점 1 을 따라가는 높이 함수 (밖은 끝 기울기로 곧게)
            if zprof is not None:
                zp = np.asarray(zprof, float); up = np.linspace(0, 1, len(zp)); base = 0.0
            else:
                za = end_z(Q[0], -tan[0]) if za is None else za
                zb = end_z(Q[-1], tan[-1]) if zb is None else zb
                if za is None or zb is None:
                    return False
                zp = np.array([za, zb], float); up = np.array([0.0, 1.0]); base = 0.15       # 상판 윗면 = 양 끝 땅을 곧게 이음 + 0.15
            L0 = float(L)

            def z_u(u):
                u = np.asarray(u, float)
                s0 = (zp[1] - zp[0]) / max(up[1] - up[0], 1e-9); s1 = (zp[-1] - zp[-2]) / max(up[-1] - up[-2], 1e-9)
                return np.where(u < 0, zp[0] + s0 * u, np.where(u > 1, zp[-1] + s1 * (u - 1), np.interp(u, up, zp))) + base
            # ---- 미세보정 (JACK 1222 «마름모 절점을 조정하면 다리가 늘어나고 줄어들게»): 시점 · 종점을 다리 방향으로 늘림 (+) · 줄임 (−)
            Q_id = Q                                           # 번호 매기기에 쓰는 자리 = 늘리기 전 선 (늘려도 이웃 다리 번호가 안 밀림 · 검토 1222)
            ex = ov.get('ext') or {}
            xa, xb = float(ex.get('a') or 0.0), float(ex.get('b') or 0.0)
            if abs(xa) > 0.01 or abs(xb) > 0.01:
                from .bridge_edit import retrim as _retrim
                Q, t, L, tan, nrm, ins = frame(_retrim(Q, xa, xb))
            L = float(L)
            dz0 = float(ov.get('dz') or 0.0)
            zb0 = z_u((np.array([0.0, L]) - xa) / max(L0, 1e-9)) + dz0
            da_ = (float(ea[2]) - float(zb0[0])) if ea[2] is not None else 0.0      # 끝점 높이를 사람이 정함 = 그 두 높이를 곧게 (준 쪽만 바뀜)
            db_ = (float(eb[2]) - float(zb0[1])) if eb[2] is not None else 0.0
            ze0, ze1 = float(zb0[0]) + da_, float(zb0[1]) + db_
            pn = sorted([float(q_[0]), float(q_[1])] for q_ in (ov.get('prof') or []) if isinstance(q_, (list, tuple)) and len(q_) >= 2 and 0.5 < float(q_[0]) < L - 0.5)

            def zfun(tt):
                """다리 시작에서 잰 거리 tt (m) → 상판 윗면 높이 — 종단 절점 (JACK 1222 «종단상에서 절점 추가해서 다리의 구배들을 조절») 이 있으면 시점 → 절점들 → 종점을 곧게 이음"""
                tt = np.asarray(tt, float)
                if pn:
                    return np.interp(tt, [0.0] + [q_[0] for q_ in pn] + [L], [ze0] + [q_[1] for q_ in pn] + [ze1])
                return z_u((tt - xa) / max(L0, 1e-9)) + dz0 + da_ + (db_ - da_) * (tt / max(L, 1e-9))
            man = ov.get('piers') if isinstance(ov.get('piers'), list) else None      # 사람 (AI) 이 정한 교각 자리 [s…] = 그대로 세움 (피하기 · 높이 검사 안 함)
            # ★[1222 절점 버그 «절점을 두면 상판 선이 절점을 안 지나감»] 원인 = 선을 5 m 마다만 잡아 그 사이 절점에서 꺾이지 못함.
            #   그리는 선 = 5 m 선 (교각 자리 찾기에 그대로 씀) + 절점 · 손으로 놓은 교각 자리 + 짧은 다리 (60 m 안) 는 1 m 마다
            Qc, tc, tanc, nrmc = Q, t, tan, nrm
            must = np.unique(np.round(np.concatenate([np.asarray(tc, float), [q_[0] for q_ in pn], [float(v_) for v_ in (man or []) if 0.0 < float(v_) < L]]), 3))
            if L <= 60.0:
                g_ = np.linspace(0.0, L, max(2, int(math.ceil(L)) + 1))
                g_ = g_[np.abs(g_[:, None] - must[None, :]).min(1) > 0.3]
                t = np.sort(np.concatenate([must, g_]))
            else:
                t = must
            Q = np.stack([np.interp(t, tc, Qc[:, 0]), np.interp(t, tc, Qc[:, 1])], 1)
            tan = np.stack([np.interp(t, tc, tanc[:, 0]), np.interp(t, tc, tanc[:, 1])], 1)
            tan = tan / np.maximum(np.hypot(tan[:, 0], tan[:, 1]), 1e-9)[:, None]
            nrm = np.stack([-tan[:, 1], tan[:, 0]], 1)
            ins = np.asarray(inside(Q[:, 0], Q[:, 1]), bool)
            zt = zfun(t)
            # ---- 단면 (JACK 1222 «대표 단면 몇 가지 · 부위별 재질과 치수 · 모양»): 상판 (포장 + 바닥판) · 측면 (방호벽 · 난간) · 몸체 (거더) · 교각 (기둥 · 코핑 · 기초) · 교대
            sv = dict(ov.get('sec') or {})
            typ = sv.get('type') if sv.get('type') in ('slab', 'girder', 'box', 'rahmen', 'steel') else ('slab' if (small and L < 25) else 'girder')
            D0 = {'slab': (0.7, 0.0, 1, 0.0), 'rahmen': (0.8, 0.0, 1, 0.0), 'girder': (0.25, 1.0 if L < 30 else 1.5, max(2, int(round(w / 2.5))), 0.6),
                  'steel': (0.25, 1.2 if L < 30 else 1.6, max(2, int(round(w / 3.0))), 0.4), 'box': (0.3, 1.6 if L < 30 else 2.0, 1, round(0.55 * w, 2))}[typ]
            num = lambda k, d, lo, hi: float(np.clip(float(sv[k]), lo, hi)) if isinstance(sv.get(k), (int, float)) and not isinstance(sv.get(k), bool) else d      # noqa: E731
            pick = lambda k, ch, d: sv.get(k) if sv.get(k) in ch else d      # noqa: E731
            mt = dict(sv.get('mat') or {})
            lanes = ov.get('lanes') or ((photo_lanes(Q, nrm, w) or LANES0.get(bid) or ('plain' if w < 5.5 else 'two')) if small else ('one' if twin else ('four' if w >= 14 else 'two')))
            light = bool(small and w < 6.0)                    # 작은 농로 다리 (폭 6 m 안) = 난간이 기본
            # 형식별 기본 (JACK 1222 «다리 종류에 따라 재질은 알맞은 것으로 미리») — 준 칸 말고는 이 값
            pave = mt.get('pave') if mt.get('pave') in ('asphalt', 'concrete') else mt.get('deck') if mt.get('deck') in ('asphalt', 'concrete') else ('concrete' if lanes == 'none' else 'asphalt')
            rail = pick('rail', ('wall', 'rail', 'both', 'none'), 'rail' if (typ == 'steel' or light) else 'wall')
            pier = pick('pier', ('T', 'wall', 'column'), 'wall' if typ in ('slab', 'rahmen') else 'T')
            sec = {'type': typ, 'deck_t': num('deck_t', D0[0], 0.2, 2.0), 'girder_h': num('girder_h', D0[1], 0.0, 5.0), 'girder_n': int(num('girder_n', D0[2], 1, 12)), 'girder_w': num('girder_w', D0[3], 0.2, 8.0) if D0[3] else 0.0,
                   'pave_t': num('pave_t', 0.0 if pave == 'concrete' else 0.08, 0.0, 0.2), 'curb_w': num('curb_w', 0.0, 0.0, 2.0),
                   'rail': rail, 'rail_h': num('rail_h', 1.1 if rail == 'both' else 0.9, 0.3, 3.0),
                   'pier': pier, 'pier_shape': pick('pier_shape', ('round', 'rect'), 'rect' if pier == 'wall' else 'round'), 'pier_w': num('pier_w', 1.8, 0.4, 6.0), 'pier_t': num('pier_t', 1.0 if pier == 'wall' else 1.2, 0.3, 4.0),
                   'pier_n': int(num('pier_n', 2 if w > 16 else 1, 1, 4)), 'cap_h': num('cap_h', {'T': 1.2, 'column': 1.0, 'wall': 0.0}[pier], 0.0, 3.0), 'cap_t': num('cap_t', 1.6, 0.5, 4.0),
                   'foot_h': num('foot_h', 0.3, 0.0, 2.0), 'span': num('span', 35.0, 5.0, 100.0), 'wing': num('wing', round(min(6.0, 0.2 * L), 2), 0.0, 12.0), 'abut_t': num('abut_t', 0.6, 0.4, 3.0),
                   'mat': {'pave': pave, 'deck': pave, 'side': mt.get('side') if mt.get('side') in ('concrete', 'steel') else ('steel' if rail in ('rail', 'both') else 'concrete'),
                           'body': mt.get('body') if mt.get('body') in ('concrete', 'steel') else ('steel' if typ == 'steel' else 'concrete'), 'pier': mt.get('pier') if mt.get('pier') in ('concrete', 'steel') else 'concrete',
                           'abut': mt.get('abut') if mt.get('abut') in ('concrete', 'stone') else 'concrete'}}
            if typ in ('slab', 'rahmen'):
                sec['girder_h'] = 0.0
            dsl = sec['pave_t'] + sec['deck_t']                # 상판 윗면 → 바닥판 밑
            dep = dsl + sec['girder_h']                        # 상판 윗면 → 구조물 밑
            if pave == 'concrete':
                deck_tex, lane_tex = A.cell(T_CPAVE), False
            else:
                deck_tex, lane_tex = {'one': A.cell(8), 'four': A.cell(9), 'two': asph, 'plain': A.cell(10)}.get(lanes, A.cell(10)), True
            gz_ = [g1(*q_) for q_ in Q]
            mrec = {'id': bid, 'name': name, 'len': round(float(L), 1), 'w': round(float(w + pad), 2), 'lanes': lanes, 'dz': float(ov.get('dz') or 0.0), 'hidden': bool(ov.get('hidden')), 'small': bool(small),
                    'z0': round(float(zt[0]), 2), 'z1': round(float(zt[-1]), 2), 'a': [round(float(Q[0][0]), 2), round(float(Q[0][1]), 2)], 'b': [round(float(Q[-1][0]), 2), round(float(Q[-1][1]), 2)],
                    'ra': ([float(ea[0]), float(ea[1])] if ea[0] is not None else None), 'rb': ([float(eb[0]), float(eb[1])] if eb[0] is not None else None), 'piers': [],
                    'path': [[round(float(q_[0]), 2), round(float(q_[1]), 2)] for q_ in Q[:: max(1, len(Q) // 40)]] + [[round(float(Q[-1][0]), 2), round(float(Q[-1][1]), 2)]],
                    'clear': (lambda vv_: round(float(max(vv_)), 2) if vv_ else None)([zt[k_] - dep - gz_[k_] for k_ in range(len(Q)) if gz_[k_] is not None and (len(Q) < 4 or 0.15 * t[-1] < t[k_] < 0.85 * t[-1])]), 'added': bool(fix_id),
                    'sec': sec, 'ext': {'a': round(xa, 2), 'b': round(xb, 2)}, 'prof': [[round(q_[0], 2), round(q_[1], 2)] for q_ in pn],
                    'zs': [[round(float(t[k_]), 2), round(float(zt[k_]), 2)] for k_ in range(len(Q))], 'gs': [[round(float(t[k_]), 2), (round(float(gz_[k_]), 2) if gz_[k_] is not None else None)] for k_ in range(len(Q))]}
            info['decks_meta'].append(mrec)
            if mrec['hidden']:                                 # 숨김 = 그물 없이 자리만 (번호는 그대로)
                if not fix_id:
                    done_pts.append(Q_id)
                return True
            w = w + pad                                        # 선과 사진이 조금 어긋나도 사진 속 다리가 다 들어오게 (수치지형도 면에 맞춘 다리 = 0)
            Lp, Rp = Q + nrm * w / 2, Q - nrm * w / 2
            hw_ = w / 2.0
            c_top, c_wall, c_rail, c_soff = A.cell(T_TOP), A.cell(T_WALL), A.cell(T_RAIL), A.cell(T_SOFF)
            c_steel, c_steelb = A.cell(T_STEEL), A.cell(T_STEEL_B)

            dsn = float(np.median(np.diff(t))) if len(t) > 1 else TEX_M
            kA = max(1, int(round(TEX_M / dsn)))                # 길이 방향 그림 한 장 = 칸 kA 개 (≈ 2.4 m · 긴 다리 = 한 칸 5 m) — 그림 좌표 = 칸 번호 / kA
            kL = max(1, int(round(8.0 / dsn)))                  # 차선 그림 한 장 = 칸 kL 개 (≈ 8 m · 점선 4 m)
            # ★[1222 검토 «꼭짓점 5배»] 미터로 재면 선 점의 반올림 오차가 쌓여 그림 경계가 칸 경계에서 어긋나 거의 모든 칸이 두 조각으로 잘렸음 → 칸 번호로 (경계가 늘 칸 경계)

            def at_s(s):
                """다리 시작에서 s (m) → (자리, 접선, 법선, 상판 높이, 그 자리가 범위 안인가)"""
                j = int(np.clip(np.searchsorted(t, s) - 1, 0, len(t) - 2)); f = (s - t[j]) / max(float(t[j + 1] - t[j]), 1e-9)
                return Q[j] + (Q[j + 1] - Q[j]) * f, tan[j], nrm[j], float(zt[j] + (zt[j + 1] - zt[j]) * f), bool(ins[j] or ins[j + 1])

            def strip(o0, o1, d0, d1, tex, faces='tbse', top=None, bot=None):
                """다리를 따라가는 띠: 가로 o0 ~ o1 (중심선에서 m · 왼쪽 +) · 세로 = 상판 윗면에서 d0 (위) ~ d1 (아래) m 아래 · faces: t 윗면 · b 밑면 · s 옆면 (안 · 밖 둘 다) · e 양 끝 마구리
                질감 = 미터로 되풀이 (2.4 m 마다 한 장 · 다리를 따라 이어짐) · top · bot = 윗면 · 밑면 칸 (없으면 tex)
                ★[JACK 1222 «다리의 양쪽 마감이 안 돼서 안이 텅 비게 보이니깐 마감도 수행해»] 그린 구간의 처음 · 끝 (다리 끝 · 범위 끝) 마다 마구리 면 = 닫힌 덩어리"""
                P_ = lambda j, off, d: (Q[j][0] + nrm[j][0] * off, Q[j][1] + nrm[j][1] * off, zt[j] - d)      # noqa: E731
                on = [bool(ins[i] or ins[i + 1]) for i in range(len(Q) - 1)]
                pw_ = max(TEX_M, o1 - o0)                      # 윗면 · 밑면 가로 = 한 장 (넓으면 늘림 · 넓은 밑면 칸은 무늬 없음)
                for i in range(len(Q) - 1):
                    if not on[i]:
                        continue
                    ds = float(t[i + 1] - t[i])
                    if 'e' in faces:
                        for j_, cut in ((i, i == 0 or not on[i - 1]), (i + 1, i == len(Q) - 2 or not on[i + 1])):
                            if cut:
                                M.tq([P_(j_, o0, d1), P_(j_, o1, d1), P_(j_, o1, d0), P_(j_, o0, d0)], tex, o1 - o0, d1 - d0, ou=o0, ov=-d1)
                    if 't' in faces:
                        M.tq([P_(i, o0, d0), P_(i, o1, d0), P_(i + 1, o1, d0), P_(i + 1, o0, d0)], top or tex, o1 - o0, 1.0 / kA, pu=pw_, pv=1.0, ov=i / kA)
                    if 'b' in faces:
                        M.tq([P_(i, o0, d1), P_(i, o1, d1), P_(i + 1, o1, d1), P_(i + 1, o0, d1)], bot or tex, o1 - o0, 1.0 / kA, pu=pw_, pv=1.0, ov=i / kA)
                    if 's' in faces:
                        for off in (o0, o1):
                            M.tq([P_(i, off, d1), P_(i + 1, off, d1), P_(i + 1, off, d0), P_(i, off, d0)], tex, 1.0 / kA, d1 - d0, pu=1.0, ou=i / kA, ov=-d1)
            for i in range(len(Q) - 1):                        # 상판 윗면 = 그린 포장 (차선 그림 · 다리를 따라 8 m 마다 되풀이) · 땅 그림에서 지울 자리 (사진 속 다리)
                if not (ins[i] or ins[i + 1]):
                    continue
                a0, a1, b0, b1 = Rp[i], Lp[i], Rp[i + 1], Lp[i + 1]
                top4 = [(a0[0], a0[1], zt[i]), (a1[0], a1[1], zt[i]), (b1[0], b1[1], zt[i + 1]), (b0[0], b0[1], zt[i + 1])]
                pu = photo_uv(top4)
                if pu:
                    fills.setdefault(pu[0], []).append([(q[0], q[1]) for q in top4])
                if lane_tex:                                   # 차선 = 가로는 폭 전체가 그림 한 장 (줄 자리) · 세로는 8 m 마다
                    M.tq(top4, deck_tex, w, 1.0 / kL, pu=w, pv=1.0, ov=i / kL)
                else:
                    M.tq(top4, deck_tex, w, 1.0 / kA, pu=w, pv=1.0, ov=i / kA)
            if not small and L >= 15:                          # 신축이음 = 양 끝 가로 줄
                for s0_ in (0.25, L - 0.55):
                    pa_, _, na_, za_, ia_ = at_s(s0_); pb_, _, nb_, zb_, _ = at_s(s0_ + 0.3)
                    if ia_:
                        M.quad([tuple(pa_ - na_ * hw_) + (za_ + 0.02,), tuple(pa_ + na_ * hw_) + (za_ + 0.02,), tuple(pb_ + nb_ * hw_) + (zb_ + 0.02,), tuple(pb_ - nb_ * hw_) + (zb_ + 0.02,)], A.cell(T_JOINT))
            stl = sec['mat']['body'] == 'steel'
            gtx, btx = (c_steel, c_steelb) if stl else (A.cell(T_GIRD), c_soff)
            strip(-hw_, hw_, 0.0, dsl, gtx if typ in ('slab', 'rahmen') else A.cell(T_GIRD), 'bse', bot=btx if typ in ('slab', 'rahmen') else c_soff)      # 포장 + 바닥판 (옆 · 밑 · 마구리 · 윗면 = 아래 포장 면)
            ghw = 0.0                                          # 거더 맨 바깥 면의 반폭 (가운데에서) — 코핑이 이만큼 + 0.15 를 덮음 (거더가 허공에 뜨지 않게)
            if sec['girder_h'] > 0.01:                         # 몸체 = 거더
                if typ == 'box':
                    bw_ = min(sec['girder_w'], w - 0.6) / 2.0
                    ghw = bw_
                    strip(-bw_, bw_, dsl, dep, gtx, 'bse', bot=btx)
                else:
                    gn, gw = sec['girder_n'], min(sec['girder_w'], max(0.2, (w - 0.4) / max(1, sec['girder_n']) * 0.8))
                    ghw = (hw_ - 0.5) if gn > 1 else gw / 2
                    for c_ in (np.linspace(-(hw_ - 0.5 - gw / 2), hw_ - 0.5 - gw / 2, gn) if gn > 1 else [0.0]):
                        c_ = float(c_)
                        if typ == 'steel' and stl:             # 강판형 = I 꼴 (복부판 + 아래 플랜지) — 납작한 상자로 안 보이게
                            strip(c_ - 0.1, c_ + 0.1, dsl, dep - 0.06, gtx, 'se')
                            strip(c_ - gw / 2, c_ + gw / 2, dep - 0.06, dep, gtx, 'tbse', bot=btx)
                        else:
                            strip(c_ - gw / 2, c_ + gw / 2, dsl, dep, gtx, 'bse', bot=btx)
            bar_w = 0.0                                        # 가장자리에서 방호벽 · 난간이 차지하는 폭 (연석은 그 안쪽)
            if sec['rail'] in ('wall', 'both'):                # 측면 = 방호벽 (both = 낮은 벽 0.5 m 위에 난간)
                hwall = sec['rail_h'] if sec['rail'] == 'wall' else 0.5
                wtx = c_steel if (sec['rail'] == 'wall' and sec['mat']['side'] == 'steel') else c_wall
                for sg in (1.0, -1.0):
                    o_ = sorted((sg * hw_, sg * (hw_ - 0.35)))
                    strip(o_[0], o_[1], -hwall, 0.0, wtx, 'tse', top=c_top if wtx is c_wall else None)      # 바깥 · 안쪽 (차도 쪽) 면 · 윗면 · 마구리
                bar_w = 0.35
            if sec['rail'] in ('rail', 'both'):                # 측면 = 난간 (기둥 2 m 마다 + 가로대 2 ~ 3줄 · 가는 상자)
                both = sec['rail'] == 'both'
                z0r = 0.5 if both else 0.0
                z1r = max(sec['rail_h'], z0r + 0.3)
                rtx = c_rail if sec['mat']['side'] == 'steel' else c_wall
                oc = hw_ - (0.17 if both else 0.1)
                hr = z1r - z0r
                lv_ = [z1r - 0.04] + ([z0r + hr * 0.62, z0r + hr * 0.3] if hr >= 0.7 else [z0r + hr * 0.5])
                for sg in (1.0, -1.0):
                    o_ = sorted((sg * (oc - 0.035), sg * (oc + 0.035)))
                    for zc in lv_:
                        strip(o_[0], o_[1], -(zc + 0.035), -(zc - 0.035), rtx, 'tbse')
                for s_ in sorted(set([0.15, L - 0.15] + [float(v_) for v_ in np.arange(2.0, L - 0.5, 2.0)])):
                    p_, tn_, nn_, z_, ii_ = at_s(s_)
                    if ii_:
                        for sg in (1.0, -1.0):
                            M.tbox(p_ + nn_ * sg * oc, tn_, nn_, 0.045, 0.045, z_ + z0r, z_ + z1r, rtx, top=rtx)
                bar_w = max(bar_w, 0.2)
            if sec['curb_w'] > 0.01:                           # 연석 (보도 턱 · 높이 0.25 m) = 방호벽 · 난간 안쪽
                for sg in (1.0, -1.0):
                    o_ = sorted((sg * (hw_ - bar_w), sg * max(0.0, hw_ - bar_w - sec['curb_w'])))
                    strip(o_[0], o_[1], -0.25, 0.0, c_wall, 'tse', top=c_top)
            nsp = max(1, int(math.ceil(L / sec['span'])))      # 교각 = 간격 (기본 35 m) 마다 (자료에 자리 없음)
            ptx, plow = (c_steel, None) if sec['mat']['pier'] == 'steel' else (A.cell(T_PIER), A.cell(T_PIER_LOW))
            ppv = TEX_M if ptx is c_steel else TEX_PV          # 교각 콘크리트 칸 = 세로 4.8 m 한 장
            ctx = ptx if ptx is c_steel else A.cell(T_GIRD)    # 코핑 = 무늬 없는 콘크리트 (면마다 한 장으로 늘려 씀)
            for k in (range(len(man)) if man is not None else range(1, 1 if (small and L < 30 and not sv.get('span')) else nsp)):
                if man is not None:                            # 손으로 놓은 자리 = 그 s 그대로 (그 자리는 그리는 선에 끼워 넣어 둠)
                    s_ = float(man[k])
                    if not 0.5 < s_ < L - 0.5:
                        continue
                    j = int(np.argmin(np.abs(t - s_)))
                else:                                          # 자동 = 5 m 선 위에서 자리 찾기 (아랫길 피하기 포함) → 그리는 선의 같은 자리
                    i = int(round(k * (len(Qc) - 1) / nsp))
                    if not sv.get('span'):                    # 간격을 사람이 정했으면 고르게 그대로 (아랫길 피하기는 사람이 교각을 옮겨서)
                        i = clear_at(i, tanc, len(Qc), Qc, [nrmc[i] * o_ for o_ in ((-w * 0.22, 0.0, w * 0.22) if w > 16 else (0.0,))])
                    if i is None:
                        continue                              # 아랫길을 피할 자리가 없음 = 이 교각은 뺌
                    j = int(np.argmin(np.abs(t - float(tc[i]))))
                zg = gz_[j]
                if zg is None or not ins[j] or zt[j] - dep - zg < (0.5 if (man is not None or sv.get('span')) else 2.0):      # 사람이 자리 · 간격을 정했으면 낮은 다리에도 세움
                    continue
                dd_ = np.hypot(CP[:, 0] - Q[j][0], CP[:, 1] - Q[j][1]) if len(CP) else None
                zb2 = float(zt[j] - dep)
                mrec['piers'].append({'s': round(float(t[j]), 2), 'E': round(float(Q[j][0]), 2), 'N': round(float(Q[j][1]), 2), 'g': round(float(zg), 2), 'top': round(zb2, 2),
                                      'on_road': bool(dd_ is not None and ((dd_ < CP[:, 3] / 2 + 1.0) & CPG).any())})      # 아랫길 (땅 위 도로 경계) 위에 섰는지
                c0, ux, uy = Q[j], tan[j], nrm[j]
                pw_, pt_, pn_, ch, ct = sec['pier_w'], sec['pier_t'], sec['pier_n'], sec['cap_h'], sec['cap_t']
                zc1 = zb2 - ch                                 # 기둥 머리 (코핑 밑)
                if sec['pier'] == 'wall':                      # 벽식 = 다리 폭만큼 넓은 벽 한 장
                    cols, chx, chy = [(0.0, pt_ / 2, max(0.5, hw_ - 0.6))], ct / 2, hw_ - 0.3
                else:                                          # T형 = 넓은 코핑 아래 기둥 · 기둥식 = 다리 폭 보 아래 기둥 여럿
                    if sec['pier'] == 'T':
                        offs_ = np.linspace(-w * 0.22, w * 0.22, pn_) if pn_ > 1 else [0.0]; chy = max(0.5, (w - 2.0) * 0.42)
                    else:
                        offs_ = np.linspace(-(hw_ - 0.6 - pw_ / 2), hw_ - 0.6 - pw_ / 2, pn_) if pn_ > 1 else [0.0]; chy = max(0.5, hw_ - 0.6)
                    rx = pw_ / 2 if sec['pier_shape'] == 'round' else pt_ / 2
                    cols, chx = [(float(o_), rx, pw_ / 2) for o_ in offs_], ct / 2
                chy = max(chy, ghw + 0.15)                     # ★[JACK 1222 스샷 «거더가 허공에 떠 보임»] 코핑 윗너비 = 맨 바깥 거더 바깥 면 + 양쪽 0.15 m 까지는 (T형 · 기둥식 · 벽식 모두)
                if zc1 <= zg + 0.3:                            # 낮은 다리 = 코핑 없이 기둥만
                    zc1, ch = zb2, 0.0
                fz = zg + sec['foot_h'] if sec['foot_h'] > 0.01 else zg - 0.5
                if sec['foot_h'] > 0.01:                       # 기초 (확대기초) = 기둥 밑 넓은 판
                    fx = max(c_[1] for c_ in cols) + 0.8
                    fy = max(abs(c_[0]) + c_[2] for c_ in cols) + 0.8
                    M.tbox(c0, ux, uy, fx, fy, zg - 0.6, fz, plow or ptx, top=plow or ptx, zref=zg, pv=ppv, fit=True)
                for off, rx_, ry_ in cols:
                    cc = c0 + uy * off
                    if sec['pier'] != 'wall' and sec['pier_shape'] == 'round':
                        M.prism(cc, rx_, fz - 0.05, zc1, ptx, low=plow, zref=zg, top=None if ch > 0.01 else ptx, pv=ppv)      # 윗면 = 코핑이 없을 때만 (있으면 코핑이 덮음)
                    else:
                        M.tbox(cc, ux, uy, rx_, ry_, fz - 0.05, zc1, ptx, low=plow, zref=zg, top=None if ch > 0.01 else ptx, pv=ppv)
                if ch > 0.01:                                  # 코핑 (기둥 머리 보) — T형은 밑이 좁은 사다리꼴
                    hyb = min(chy, max(max(abs(c_[0]) + c_[2] for c_ in cols) + 0.3, chy * 0.5)) if sec['pier'] == 'T' else chy
                    M.tbox(c0, ux, uy, chx, hyb, zc1, zb2, ctx, hy1=chy, top=ctx, bot=c_soff if ptx is not c_steel else c_steelb, fit=True)
            atx, alow = (A.cell(T_STONE), None) if sec['mat']['abut'] == 'stone' else (A.cell(T_PIER), A.cell(T_PIER_LOW))
            apv = TEX_M if alow is None else TEX_PV
            wl = sec['wing']
            wt = 0.4                                           # 날개벽 두께 (상판 가장자리에서 안쪽으로)

            def wok(i):                                        # 이 구간에 날개벽을 세우는가
                if wl < 0.01 or not (ins[i] or ins[i + 1]):
                    return False
                if min(float(t[i + 1]), float(L - t[i])) > wl:   # 양 끝 wing m (교대 자리) 만 — 낮은 다리 전체를 막으면 하천을 막은 댐처럼 보임 (JACK 1222 스샷)
                    return False
                ga, gb = gz_[i], gz_[i + 1]
                return not (ga is None or gb is None or (zt[i] - dep - ga) > 3.5 or (zt[i + 1] - dep - gb) > 3.5)
            won = [wok(i) for i in range(len(Q) - 1)]
            for i in range(len(Q) - 1):                        # 교대 날개벽: 상판 밑이 땅에서 3.5 m 안인 구간 = 옆을 땅까지 막음 (다리 끝 밑이 들여다보이지 않게 · 1221 스샷)
                if not won[i]:                                 # ★[JACK 1222 «마감»] 판 한 장 → 두께 있는 덩어리 (바깥 · 안쪽 면 · 윗면 · 끝 면)
                    continue
                ga, gb = gz_[i], gz_[i + 1]
                ds = float(t[i + 1] - t[i])
                for sg in (1.0, -1.0):                         # 왼쪽 (Lp) · 오른쪽 (Rp)
                    e0o, e1o = Q[i] + nrm[i] * sg * hw_, Q[i + 1] + nrm[i + 1] * sg * hw_
                    e0i, e1i = Q[i] + nrm[i] * sg * (hw_ - wt), Q[i + 1] + nrm[i + 1] * sg * (hw_ - wt)
                    zs0, zs1 = float(zt[i] - dep), float(zt[i + 1] - dep)
                    lv = max(0.05, zs0 - (ga - 1.0))
                    for e0, e1 in ((e0o, e1o), (e0i, e1i)):
                        M.tq([(e0[0], e0[1], ga - 1.0), (e1[0], e1[1], gb - 1.0), (e1[0], e1[1], zs1), (e0[0], e0[1], zs0)], atx, 1.0 / kA, lv, pu=1.0, pv=apv, ou=i / kA, ov=-1.0, low=alow)
                    M.tq([(e0o[0], e0o[1], zs0), (e0i[0], e0i[1], zs0), (e1i[0], e1i[1], zs1), (e1o[0], e1o[1], zs1)], atx, wt, 1.0 / kA, pv=1.0, ov=i / kA)      # 윗면
                    for j_, cut in ((i, i == 0 or not won[i - 1]), (i + 1, i == len(Q) - 2 or not won[i + 1])):
                        if cut:                                # 끝 면
                            eo, ei = Q[j_] + nrm[j_] * sg * hw_, Q[j_] + nrm[j_] * sg * (hw_ - wt)
                            zg_, zs_ = (ga if j_ == i else gb) - 1.0, float(zt[j_] - dep)
                            M.tq([(eo[0], eo[1], zg_), (ei[0], ei[1], zg_), (ei[0], ei[1], zs_), (eo[0], eo[1], zs_)], atx, wt, max(0.05, zs_ - zg_), pv=apv, ov=-1.0, low=alow)
            at_ = sec['abut_t']
            for i, sg in ((0, -1.0), (len(Q) - 1, 1.0)):       # 교대 = 양 끝을 땅까지 막는 벽 (끝이 허공에서 끊겨 보이지 않게) · 두께 abut_t
                zg = g1(*(Q[i] + tan[i] * sg * 1.0))
                if zg is not None and ins[i] and zt[i] - zg > 0.4:
                    M.tbox(Q[i] + tan[i] * sg * at_ / 2, tan[i], nrm[i], at_ / 2, w / 2, zg - 1.0, float(zt[i]), atx, low=alow, zref=zg, top=c_top, pv=apv)      # 윗면까지 (위에서 속이 안 보이게)
            if not fix_id:
                done_pts.append(Q_id)
            return True

        # ★[JACK 1221 «우리 프로그램은 도로 경계 안에 교량 교각이 배치되지 않도록 해»] 땅 위 도로 = 다리 자신 · 다른 다리 (계획된 다리 길에서 9 m 안의 중심선) 를 뺀 중심선 전부
        CPG = np.ones(len(CP), bool)
        own = [np.asarray(pb_['path'], float) for pb_ in (planned or [])] + [np.asarray(P_, float) for P_, ty_ in zip(links, types) if ty_ in ('교량', '고가도로') and len(P_) >= 2]
        for P_ in own:                                       # 다리 길 (계획된 다리 + 자료 · 하천 건넘으로 더한 교량 링크 전부) 곁의 중심선 = 그 다리 자신 → 땅 위 도로가 아님 (검토 H2: 자기 중심선에 막혀 교각이 안 섬)
            Pq = _resample(P_, 5.0)[0]
            for k0 in range(0, len(CP), 4000):
                dd_ = np.hypot(CP[k0:k0 + 4000, None, 0] - Pq[None, :, 0], CP[k0:k0 + 4000, None, 1] - Pq[None, :, 1]).min(1)
                CPG[k0:k0 + 4000] &= dd_ > np.maximum(9.0, CP[k0:k0 + 4000, 3] / 2 + 3.0)

        def clear_at(i, tan, n, Qd, offs=None):
            """교각 자리 i 가 다른 길 (다리 밑을 가로지르는 아랫길) 위면 앞뒤로 5 m 씩 (20 m 까지) 옮겨 봄 → 자리 번호 | None
            ★[JACK 1221 스샷 «교각이 하부도로 중간에 만들어졌어»] 같은 방향으로 가는 길 (이 다리 자신 · 나란한 반대 차로) 은 안 봄."""
            def blocked(j):
                if not len(CP):
                    return False
                for o_ in (offs or [np.zeros(2)]):            # 기둥 자리마다
                    q = Qd[j] + o_
                    d = np.hypot(CP[:, 0] - q[0], CP[:, 1] - q[1])
                    near = (d < CP[:, 3] / 2 + 1.0) & CPG          # 도로 경계 (중심선 ± 폭/2 · 폭에는 길어깨 포함) 안 + 1 m
                    if near.any():
                        return True                           # 땅 위 도로 경계 안 — 방향과 상관없이 (나란한 길도)
                    if RPOLY and ((d < 15.0) & CPG).any():    # 수치지형도 도로경계 면 안 + 땅 위 길 중심선이 15 m 안 = 그 길 위 (중심선 폭보다 넓은 길 · 교차로)
                        from .mapdesign import in_poly as _inp
                        for R_, e0_, n0_, e1_, n1_ in RPOLY:
                            if e0_ <= q[0] <= e1_ and n0_ <= q[1] <= n1_ and bool(_inp(R_, np.array([q[0]]), np.array([q[1]]))[0]):
                                return True
                return False
            for off in (0, 1, -1, 2, -2, 3, -3, 4, -4, 5, -5, 6, -6, 7, -7, 8, -8):
                j = i + off
                if 1 <= j < n - 1 and not blocked(j):
                    return j
            return None                                   # 40 m 안에 빈 자리 없음 = 그 교각은 안 세움 (도로 위에 세우느니)

        def frame(P):
            Q, t, L = _resample(P, 5.0)
            tan = np.gradient(Q, axis=0); tl = np.hypot(tan[:, 0], tan[:, 1]); tl[tl < 1e-9] = 1
            tan = tan / tl[:, None]
            return Q, t, L, tan, np.stack([-tan[:, 1], tan[:, 0]], 1), inside(Q[:, 0], Q[:, 1])

        def taken(p, r=14.0):
            return any(np.hypot(D[:, 0] - p[0], D[:, 1] - p[1]).min() < r for D in done_pts)
        for pb in (planned or []):                           # 먼저: 범위 · 높이를 정해 둔 다리 (plan_bridges)
            Q, t, L, tan, nrm, ins = frame(pb['path'])
            if L < 6 or not ins.any():
                continue
            if pb.get('small'):                              # 수치지형도의 작은 다리 (JACK 1222): 폭 = 수치지도 값 · 높이 = 양 끝 땅 그대로 (도로와 같은 높이 · 교각 없음)
                if deck(Q, t, L, tan, nrm, ins, max(2.5, float(pb['w'])), zprof=np.asarray(pb['z'], float) + 0.15, pad=(0.0 if pb.get('id') else 1.0), name=str(pb.get('name') or ''), small=True, fix_id=pb.get('id')):
                    info['bridges'] += 1; info['small'] = info.get('small', 0) + 1
                continue
            it = _match(BR, Q[0], Q[-1], to_xy)
            ra = road_at(*Q[len(Q) // 2], far=30.0)
            w = it['w'] if it and 3 <= it['w'] <= 60 else (pb['w'] if pb.get('w') else (ra[3] - 3.0 if ra is not None else 10.0))
            mid = Q[len(Q) // 2]                               # 나란한 다리가 곁 (60 m 안) 에 또 있으면 상 · 하행 분리 = 한 방향 차로 그림
            twin = any(q is not pb and np.hypot(q['path'][:, 0] - mid[0], q['path'][:, 1] - mid[1]).min() < 60 for q in (planned or []))
            if deck(Q, t, L, tan, nrm, ins, max(4.0, w), zprof=pb['z'], twin=twin, name=(it['name'] if it else '')):
                info['bridges'] += 1
                if it:
                    used.add(id(it)); info['matched'] += 1; info['names'].append(it['name'])
        for typ, P in chains(links, types):
            Q, t, L = _resample(P, 5.0)
            if L < 6:
                continue
            if typ in ('교량', '고가도로') and taken(Q[len(Q) // 2]):
                continue                                      # 이미 세운 다리 (늘린 범위 안)
            ins = inside(Q[:, 0], Q[:, 1])
            if not ins.any():
                continue
            tan = np.gradient(Q, axis=0); tl = np.hypot(tan[:, 0], tan[:, 1]); tl[tl < 1e-9] = 1
            tan = tan / tl[:, None]; nrm = np.stack([-tan[:, 1], tan[:, 0]], 1)
            if typ in ('교량', '고가도로'):
                it = _match(BR, Q[0], Q[-1], to_xy)
                ra = road_at(*Q[len(Q) // 2], far=30.0)
                w = it['w'] if it and 3 <= it['w'] <= 60 else (ra[3] if ra is not None else 10.0)
                if deck(Q, t, L, tan, nrm, ins, w, name=(it['name'] if it else '')):
                    info['bridges'] += 1
                    if it:
                        used.add(id(it)); info['matched'] += 1; info['names'].append(it['name'])
            elif o['portal']:                                 # 터널 · 지하도로 = 양 끝 갱구
                it = _match(TN, Q[0], Q[-1], to_xy)
                mt = None if it else _mtun(Q[len(Q) // 2])      # 제원 짝이 없으면 수치지형도 터널의 폭 · 높이
                w = it['w'] if it and 4 <= it['w'] <= 40 else (mt['w'] if mt and 4 <= mt['w'] <= 40 else 10.0)
                h = it['h'] if it and 3.5 <= it['h'] <= 12 else (mt['h'] if mt and 3.5 <= mt['h'] <= 12 else 6.5)
                made = False
                for i, sgn in ((0, -1.0), (len(Q) - 1, 1.0)):   # sgn = 갱구 밖 쪽 (선의 바깥)
                    if not ins[i]:
                        continue
                    c, ax, nn = Q[i], tan[i] * sgn, nrm[i]
                    zg = g1(*(c + ax * 2))
                    if zg is None:
                        continue
                    hw = w / 2 + 2.0
                    f = [c - nn * hw, c + nn * hw]
                    M.quad([(f[0][0], f[0][1], zg - 0.5), (f[1][0], f[1][1], zg - 0.5), (f[1][0], f[1][1], zg + h + 2.5), (f[0][0], f[0][1], zg + h + 2.5)], conc)
                    cf = c + ax * 0.08                         # 구멍 = 벽 바로 앞에 (네모 + 반원)
                    r = w / 2
                    hs = max(0.5, h - r)
                    arc = [(-r, 0.0), (r, 0.0), (r, hs)] + [(r * math.cos(a), hs + r * math.sin(a)) for a in np.linspace(0, math.pi, 9)[1:-1]] + [(-r, hs)]
                    pts = [(cf[0] + nn[0] * x, cf[1] + nn[1] * x, zg + z) for x, z in arc]
                    cen = (cf[0], cf[1], zg + hs * 0.5)
                    for j in range(len(pts)):
                        M.tri([cen, pts[j], pts[(j + 1) % len(pts)]], dark)
                    made = True
                if made:
                    info['tunnels'] += 1
                    if it:
                        info['matched'] += 1; info['names'].append(it['name'])
    if o['bridge'] and prof:                                  # 터널 갱구 = 도로 종단이 산을 만나는 자리 (터널 링크가 시작되는 곳) · 바닥 = 종단 높이
        from . import bti as _bti
        TN2 = _bti.near('tunnel', bb[0], bb[1], bb[2], bb[3], say)
        for pf in prof.values():
            Qp = pf['Q']
            for i, sg in pf['portals']:
                c = Qp[i]
                if not bool(inside(np.array([c[0]]), np.array([c[1]]))[0]):
                    continue
                j = min(len(Qp) - 1, max(0, i - sg * 2))
                ax = Qp[i] - Qp[j]; ax = ax / (np.hypot(*ax) or 1.0)       # 터널 안쪽을 보는 방향
                nn = np.array((-ax[1], ax[0]))
                it = _match(TN2, c, c, to_xy)
                mt = None if it else _mtun(c + ax * 15.0) or _mtun(c)
                w = it['w'] if it and 4 <= it['w'] <= 40 else (mt['w'] if mt and 4 <= mt['w'] <= 40 else max(8.0, pf['w'] - 3.0))
                h = it['h'] if it and 3.5 <= it['h'] <= 12 else (mt['h'] if mt and 3.5 <= mt['h'] <= 12 else 6.5)
                if mt:
                    info['map_tunnels'] = info.get('map_tunnels', 0) + 1
                zg = float(pf['z'][i])
                # ★[JACK 1221 스샷 «터널은 납작한 판만 수직으로 세워져 있는데 정말 구멍이 뚫린 것처럼 입구가 모델링되어야 해»]
                #   벽에 아치 구멍을 실제로 뚫고 (구멍 둘레만 벽) · 그 안으로 터널 통 (옆벽 · 천장 · 바닥 · 막힌 끝) 이 산속으로 40 m 이어짐
                r = w / 2
                hs = max(0.6, h - r)                             # 곧은 옆벽 높이 (그 위 반원)
                prof2 = [(-r, 0.0), (-r, hs)] + [(-r * math.cos(a_), hs + r * math.sin(a_)) for a_ in np.linspace(0, math.pi, 13)[1:-1]] + [(r, hs), (r, 0.0)]
                hw = r + 3.0; Ht = h + 3.5

                def P3(x, zz, sdep):                             # 가로 x · 높이 zz · 안쪽 깊이 sdep → 세계 좌표
                    return (c[0] + nn[0] * x + ax[0] * sdep, c[1] + nn[1] * x + ax[1] * sdep, zg + zz)

                def outer(x, zz):                                # 구멍 둘레 점에서 벽 테두리 쪽 점
                    if zz <= hs + 1e-6:
                        return (-hw if x < 0 else hw, zz)
                    dx, dz = x, zz - hs
                    t = min((hw / abs(dx)) if abs(dx) > 1e-6 else 1e9, ((Ht - hs) / dz) if dz > 1e-6 else 1e9)
                    return (dx * t, hs + dz * t)
                # 땅은 높이 격자라 산 속을 비울 수 없음 (구멍 뒤로 깎인 흙벽이 보임 · 1221 시험) → 벽을 흙벽 앞 (1.2 m) 에 세우고,
                # 구멍은 실제로 뚫되 그 안쪽 1 m 를 «두께 (콘크리트 테) + 어두운 속» 으로 막음 = 깊이가 있는 입구로 보임
                F, Bk = -2.2, -1.2                                # 벽 앞면 · 어두운 속 (터널 안쪽이 + · 깎인 흙벽보다 앞에)
                for q in range(len(prof2) - 1):                  # 앞벽 (구멍 둘레에서 테두리까지) — 구멍 자리는 비어 있음
                    a0, a1 = prof2[q], prof2[q + 1]
                    o0, o1 = outer(*a0), outer(*a1)
                    M.quad([P3(a0[0], a0[1], F), P3(a1[0], a1[1], F), P3(o1[0], o1[1], F), P3(o0[0], o0[1], F)], conc)
                    M.quad([P3(a0[0], a0[1], F), P3(a0[0], a0[1], Bk), P3(a1[0], a1[1], Bk), P3(a1[0], a1[1], F)], pole)      # 구멍 안쪽 테 (벽 두께)
                M.quad([P3(-hw, -0.5, F), P3(-r, -0.5, F), P3(-r, 0.0, F), P3(-hw, 0.0, F)], conc)      # 벽 아래 자락
                M.quad([P3(r, -0.5, F), P3(hw, -0.5, F), P3(hw, 0.0, F), P3(r, 0.0, F)], conc)
                M.quad([P3(-hw, Ht, F), P3(hw, Ht, F), P3(hw, Ht, 0.6), P3(-hw, Ht, 0.6)], conc)           # 벽 머리 (두께)
                for sx in (-hw, hw):                             # 벽 옆 (두께)
                    M.quad([P3(sx, -0.5, F), P3(sx, -0.5, 0.6), P3(sx, Ht, 0.6), P3(sx, Ht, F)], conc)
                cen3 = P3(0.0, hs * 0.6, Bk)
                for q in range(len(prof2) - 1):                  # 어두운 속
                    M.tri([cen3, P3(prof2[q][0], prof2[q][1], Bk), P3(prof2[q + 1][0], prof2[q + 1][1], Bk)], dark)
                M.tri([cen3, P3(prof2[-1][0], 0.0, Bk), P3(prof2[0][0], 0.0, Bk)], dark)
                M.quad([P3(-r, 0.03, F - 6.0), P3(r, 0.03, F - 6.0), P3(r, 0.03, Bk), P3(-r, 0.03, Bk)], A.cell(8) if w < 12 else asph)   # 입구 앞 · 안 바닥 포장
                info['tunnels'] += 1
                if it:
                    info['names'].append(it['name'])
    marks = []
    if o['sign'] or o['mark']:
        S = [s for s in load_std('sign', say) if _in(s['p'], bb)]
        B = [s for s in load_std('board', say) if _in(s['p'], bb)]
        for s in S[:3000]:
            p = to_xy(s['p'])
            if not bool(inside(np.array([p[0]]), np.array([p[1]]))[0]):
                continue
            zg = g1(*p)
            if zg is None:
                continue
            ra = road_at(*p)
            p, ang, inw = roadside(p)                          # 기둥 = 길가 · 판 = 길 가로 방향으로 섬 (달리는 쪽에서 보임)
            zg = g1(*p) or zg
            nn = np.array((-math.sin(ang), math.cos(ang)))
            v = s['v'] if s['v'].isdigit() and 10 <= int(s['v']) <= 120 else ''
            if o['sign']:
                ci = A.speed(int(v)) if v else {'1': 4, '2': 5, '3': 6}.get(s['se'], 7)
                M.box(p, np.array((1.0, 0)), np.array((0, 1.0)), 0.06, 0.06, zg - 0.3, zg + 2.3, pole)      # 기둥 (지름 약 12 cm · 판 아래까지)
                tn = np.array((math.cos(ang), math.sin(ang)))
                for off in (-0.07, 0.07):                      # 판 = 기둥 앞뒤로 한 장씩 (어느 쪽에서 와도 보임) · 0.9 m
                    a, b2 = p - nn * 0.45 + tn * off, p + nn * 0.45 + tn * off
                    M.quad([(a[0], a[1], zg + 2.2), (b2[0], b2[1], zg + 2.2), (b2[0], b2[1], zg + 3.1), (a[0], a[1], zg + 3.1)], A.cell(ci))
                info['signs'] += 1
            if o['mark'] and ra is not None:
                txt = v or ('어린이보호구역' if '어린이' in s['dc'] else '노인보호구역' if '노인' in s['dc'] else '')
                if txt:
                    c0 = ra[:2] - nn * min(ra[3] / 4, 2.5)      # 오른쪽 차로 쪽
                    marks.append((float(c0[0]), float(c0[1]), float(ang), txt, 2.2))
        if o['sign']:
            for s in B[:400]:
                p = to_xy(s['p'])
                if not bool(inside(np.array([p[0]]), np.array([p[1]]))[0]):
                    continue
                zg = g1(*p)
                lines = s['t'] or ([s['road']] if s['road'] else [])
                ci = A.board(lines) if lines else None
                if zg is None or ci is None:
                    continue
                p, ang, inw = roadside(p)
                zg = g1(*p) or zg
                M.box(p, np.array((1.0, 0)), np.array((0, 1.0)), 0.14, 0.14, zg - 0.3, zg + 7.3, pole)      # 굵은 기둥 (길가)
                e = p + inw * 4.6                              # 길 가운데 쪽으로 내민 팔 + 판 (4.4 × 2.2 m · 차 위 5 m)
                M.box((p + e) / 2, inw, np.array((-inw[1], inw[0])), 2.3, 0.08, zg + 6.0, zg + 6.2, pole)
                a, b2 = p + inw * 0.3, p + inw * 4.7
                if inw @ np.array((-math.sin(ang), math.cos(ang))) < 0:
                    a, b2 = b2, a                              # 글이 뒤집히지 않게 (왼쪽 → 오른쪽)
                M.quad([(a[0], a[1], zg + 5.0), (b2[0], b2[1], zg + 5.0), (b2[0], b2[1], zg + 7.2), (a[0], a[1], zg + 7.2)], A.cell(ci, 2))
                info['boards'] += 1
        if o['mark']:
            for w1 in load_std('oneway', say):
                if not (_in(w1['s'], bb) or _in(w1['e'], bb)):
                    continue
                a, b2 = to_xy(w1['s']), to_xy(w1['e'])
                L = float(np.hypot(*(b2 - a)))
                if not 15 < L < 3000:
                    continue
                d0 = math.atan2(b2[1] - a[1], b2[0] - a[0])
                for k in range(int(L // 40) + 1):
                    q = a + (b2 - a) * ((k * 40.0 + 12) / L)
                    ra = road_at(*q, far=15.0)
                    if ra is None:
                        continue
                    ang = ra[2] if math.cos(ra[2] - d0) >= 0 else ra[2] + math.pi      # 가는 쪽으로
                    marks.append((float(ra[0]), float(ra[1]), float(ang), '→', 2.4))
    info['marks'] = len(marks)
    info['fills'] = fills
    # ★[JACK 1221 «다리 때문에 밑의 도로가 잘린 경우 AI 가 잘 이어서 그려 줘야 해 — 그게 제일 중요»] 다리 밑을 지나는 아랫길 (다리 자신 · 나란한 차로는 빼고) 을 채우기 일감에 실어 보냄
    under = []
    if fills:                                            # 도로 중심선 전부 (폭과 함께) — 어느 것이 다리 밑을 지나는지 · 다리와 나란한지는 AI 보정 자료 (aipack) 의 안내 그림에 도로 경계로 그려짐
        for c in centers:
            try:
                if len(c['pts']) >= 2:
                    under.append((_resample(c['pts'], 4.0)[0], max(3.0, float(c['w']) - 3.0)))
            except Exception:                            # noqa: BLE001
                pass
    info['under'] = under
    return M.out(), A, marks, info, {fn: dm.out() for fn, dm in decks.items()}


def paint_marks(satf, marks, inside=None):
    """노면 표시를 땅 그림 (위성 조각 jpg) 에 그려 넣음 — satf = {(iy, ix): (파일, e0, n0, 한 변 m)} · marks = [(E, N, 방향, 글, 글자 폭 m)] → 그린 개수"""
    from PIL import Image, ImageDraw
    if not marks or not satf:
        return 0
    byf, n = {}, 0
    for E, N, ang, txt, sz in marks:
        for (fn, e0, n0, ts) in satf.values():
            if e0 <= E < e0 + ts and n0 <= N < n0 + ts:
                byf.setdefault(fn, []).append((E, N, ang, txt, sz, e0, n0, ts))
                break
    for fn, L in byf.items():
        im = Image.open(fn).convert('RGB')
        s = im.size[0] / L[0][7]                              # 화소 / m
        for E, N, ang, txt, sz, e0, n0, ts in L:
            if txt == '→':                                    # 화살표 (위 = 가는 쪽)
                w, h = int(1.6 * s) + 2, int(6.0 * s) + 2
                t = Image.new('RGBA', (w, h), (0, 0, 0, 0)); d = ImageDraw.Draw(t)
                d.polygon([(w / 2, 0), (w - 1, h * 0.4), (w * 0.66, h * 0.4), (w * 0.66, h - 1), (w * 0.34, h - 1), (w * 0.34, h * 0.4), (0, h * 0.4)], fill=(245, 245, 245, 235))
            else:
                px = max(10, int(sz * s))
                f = _font(px)
                tw = int(f.getlength(txt)) + 6
                t = Image.new('RGBA', (tw, px + 10), (0, 0, 0, 0)); d = ImageDraw.Draw(t)
                d.text((3, 2), txt, font=f, fill=(245, 245, 245, 235))
                if tw > 3.2 * s:                              # 차로 폭 (약 3 m) 에 맞게 줄이고, 달리는 쪽으로 길게 (노면 글씨 꼴)
                    t = t.resize((max(8, int(3.2 * s)), t.size[1]), Image.BILINEAR)
                t = t.resize((t.size[0], int(t.size[1] * 2.6)), Image.BILINEAR)
            t = t.rotate(math.degrees(ang) - 90.0, expand=True, resample=Image.BICUBIC)
            x, y = int((E - e0) * s - t.size[0] / 2), int((n0 + ts - N) * s - t.size[1] / 2)
            im.paste(t, (x, y), t)
            n += 1
        im.save(fn, quality=88)
    return n
