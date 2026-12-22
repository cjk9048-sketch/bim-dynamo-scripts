# -*- coding: utf-8 -*-
"""다리 자리 «AI 보정 자료» 내보내기 · 고친 그림 넣기 (JACK 1221).

«교량 아래 그림 생성하는 거 퀄리티가 너무 떨어져서 안 되겠다 — 그 기능들 전부 없애. 생성형 AI 한테 자료를 넘길 수 있는 형태로 바꿔.
 초해상화된 자료 · 도로 경계 · 건물 경계를 반영해서 생성할 수 있게 자료를 준비해서 나가게 하고, 할 때마다 그렇게 (설명) 하지 않게 스킬도 저장해서 내보내 줘»

프로그램 안의 그림 생성 (LaMa · Stable Diffusion · Gemini API) 은 모두 걷어냄. 대신 3D 설계를 만들 때 다리마다:
    결과물/다리자리_AI보정/
        다리1_1_원본.png      땅 그림 조각 (초해상화가 있으면 그것 · 1 화소 = 0.125 m · 없으면 0.25 m)
        다리1_1_지울자리.png  흰색 = 지울 곳 (사진 속 다리)
        다리1_1_안내.png      원본 위에 선: 하늘색 = 지울 자리 · 노랑 = 도로 경계 (중심선 ± 폭/2) · 주황 점선 = 도로 중심선 · 빨강 = 건물 경계
        지시문.txt            생성형 AI 채팅 창 (Gemini · ChatGPT …) 에 붙여 넣을 글
        스킬/satellite-bridge-erase/SKILL.md   Claude 같은 AI 에 한 번 넣어 두는 스킬 (매번 설명하지 않게)
        자료.json             조각마다 자리 (고친 그림을 제자리에 넣을 때 씀)
사람이 생성형 AI 에 세 장을 올리고 → 받은 그림을 «다리1_1_결과.png» 로 같은 폴더에 저장 → 앱의 [고친 그림 넣기] (import_results) 가 지울 자리 안만 제자리에 합침.
"""
import json
import os
import time

import numpy as np

DIR = '다리자리_AI보정'
PIECE_PX = 2048            # 조각 한 변 (화소) — 채팅형 생성 AI 가 다루기 좋은 크기
OVERLAP_M = 24.0

PROMPT = '''[다리 지우기 — 위성사진 보정]

올린 그림 세 장 (같은 자리 · 같은 크기 · 위에서 똑바로 내려다본 위성사진):
 1. «…_원본.png»      고칠 사진
 2. «…_지울자리.png»  흰색 = 지울 곳 (사진에 찍힌 다리 상판과 그 그림자) · 검정 = 손대지 않을 곳
 3. «…_안내.png»      원본 위에 선을 그린 안내도 — 하늘색 = 지울 자리 테두리 · 노랑 실선 = 도로 경계 · 주황 점선 = 도로 중심선 · 빨강 = 건물 경계

할 일: 1번 사진에서 흰색 자리의 다리를 지우고, 다리가 없었다면 보였을 **다리 아래 땅** 을 사진처럼 그려 주세요.

반드시 지킬 것
 - 결과는 1번과 **같은 크기 · 같은 구도** 의 사진 한 장 (자르거나 돌리거나 늘리지 말 것 · 글자나 선을 넣지 말 것).
 - 흰색 자리 **밖은 한 화소도 바꾸지 말 것**.
 - 도로: 3번 안내도의 **노랑 선 사이에만** 도로를 그립니다. 폭 · 굽은 꼴은 노랑 선 그대로, 지운 자리 밖의 같은 도로와 색 · 차선이 자연스럽게 이어지게. 노랑 선이 없는 곳에는 도로 · 길을 새로 만들지 마세요.
 - 건물: 3번 안내도의 **빨강 테두리 안에만** 건물 (지붕) 이 있습니다. 빨강이 없는 곳에는 건물 · 구조물을 그려 넣지 마세요.
 - 다리가 올라타는 본선 (다리와 같은 방향으로 들어오는 큰길) 은 지운 자리 안으로 이어 그리지 마세요 — 그 길은 다리 위로 지나갑니다. 다리 끝에서 들어오는 두 차로를 서로 이어 붙이지도 마세요.
 - 나머지는 둘레와 같은 땅 (논 · 밭 · 풀 · 나무 · 하천 등) 으로, 밭 경계 · 두렁 무늬가 양쪽에서 이어지게.
 - 다리 그림자 · 교각 · 난간의 흔적을 남기지 마세요. 흐리게 뭉개지 말고 둘레와 같은 선명도로.
 - 3번 안내도의 선 (하늘 · 노랑 · 주황 · 빨강) 은 결과에 그리지 않습니다 (안내용).

결과 파일 이름: 원본 이름의 «_원본» 을 «_결과» 로 바꾼 것 (예: 다리1_1_결과.png).
'''

SKILL = '''---
name: satellite-bridge-erase
description: DH 에어로사이트가 내보낸 «다리자리_AI보정» 자료 (…_원본.png · …_지울자리.png · …_안내.png) 를 받으면, 위성사진에서 다리를 지우고 다리 아래 땅을 도로 경계 · 건물 경계에 맞춰 그려 «…_결과.png» 를 만든다. 사용자가 이 세 가지 그림을 올리거나 «다리 지워 줘» · «다리자리 AI 보정» 이라고 하면 쓴다.
---

# 위성사진 다리 지우기 (DH 에어로사이트 3D 설계)

## 무엇을 받는가
한 자리마다 같은 크기의 그림 세 장 (이름 앞부분이 같음 — 예: `다리1_1`):

| 파일 | 뜻 |
|---|---|
| `…_원본.png` | 고칠 위성사진 (위에서 똑바로 내려다봄 · 초해상화된 것) |
| `…_지울자리.png` | 흰색 = 지울 곳 (사진 속 다리 상판 · 그림자) · 검정 = 그대로 둘 곳 |
| `…_안내.png` | 원본 위의 안내 선 — 하늘색 = 지울 자리 · 노랑 실선 = 도로 경계 · 주황 점선 = 도로 중심선 · 빨강 = 건물 경계 |

여러 자리 (`다리1_1`, `다리1_2`, `다리2_1` …) 가 한꺼번에 오면 자리마다 따로 처리한다.

## 무엇을 돌려주는가
자리마다 사진 한 장 `…_결과.png` — 원본과 **같은 화소 크기 · 같은 구도**. 다리가 지워지고 그 아래 땅이 사진처럼 그려져 있다.

## 규칙 (어기면 프로그램에 다시 넣을 수 없음)
1. 크기 · 구도를 바꾸지 않는다 (자르기 · 돌리기 · 늘리기 · 여백 금지). 글자 · 선 · 테두리를 넣지 않는다.
2. 흰색 자리 밖은 바꾸지 않는다.
3. **도로는 노랑 선 사이에만.** 폭과 굽은 꼴은 노랑 선대로, 지운 자리 밖의 같은 도로와 포장 색 · 차선 (가장자리 흰 선 · 가운데 노란 선) 이 이어지게. 노랑 선이 없는 곳에 길을 만들지 않는다.
4. **건물은 빨강 테두리 안에만.** 그 밖에는 건물 · 구조물 · 비닐하우스를 지어내지 않는다.
5. 다리와 같은 방향으로 들어오는 본선은 지운 자리 안으로 이어 그리지 않는다 (그 길은 다리 위로 감). 다리 끝의 두 차로를 U 자로 잇지 않는다.
6. 나머지는 둘레 땅 (논 · 밭 · 풀 · 숲 · 하천) 을 이어 그린다. 밭 경계 · 두렁 · 이랑 무늬가 양쪽에서 맞물리게.
7. 다리 그림자 · 교각 · 난간의 흔적을 남기지 않는다. 둘레와 같은 선명도 · 색감 · 햇빛 방향.
8. 안내 선 (하늘 · 노랑 · 주황 · 빨강) 은 결과에 그리지 않는다.

## 하는 차례
1. 세 장이 같은 크기인지 확인한다 (다르면 사용자에게 알림).
2. 안내도에서 지울 자리 안을 지나는 도로 (노랑) 와 건물 (빨강) 을 먼저 읽는다 — «도로 몇 줄 · 건물 몇 동» 을 한 줄로 말한다.
3. 원본을 바탕으로 지울 자리만 다시 그린 사진을 만든다 (이미지 편집 · 인페인팅). 지시문 = 아래 «그림 편집 지시문».
4. 결과를 원본과 같은 화소 크기로 맞춰 `…_결과.png` 로 준다.
5. 스스로 확인한다: 지울 자리 밖이 원본과 같은가 · 노랑 선 밖에 도로가 생기지 않았는가 · 빨강 밖에 건물이 생기지 않았는가 · 다리 흔적이 남지 않았는가. 어긋나면 그 점을 지시문에 덧붙여 한 번 더 그린다.

## 그림 편집 지시문 (이미지 모델에 그대로)
> Edit the first image (a top-down satellite orthophoto). Remove the elevated bridge deck and its shadow inside the white area of the mask image, and paint the ground that lies beneath as a seamless, sharp, photorealistic continuation of the surroundings (farmland plots, field boundaries, grass, trees, streams). Draw roads ONLY between the yellow lines of the guide image, with the same width and curve, continuing the pavement colour and lane markings of the same road outside the mask. Draw buildings ONLY inside the red outlines of the guide image; do not invent any other building, structure or road. Do not continue the highway that enters along the bridge direction into the erased area, and do not join its two carriageways. Do not change anything outside the white mask. Keep exactly the same size, framing and viewpoint. Do not draw the guide lines, text or borders. Output one image.

## 프로그램에 다시 넣기
결과 파일을 받은 폴더 (`결과물/다리자리_AI보정`) 에 `…_결과.png` 이름으로 저장하면, DH 에어로사이트의 [고친 그림 넣기] 가 지울 자리 안만 제자리에 합친다 (가장자리는 부드럽게 · 밖은 원본 그대로).
'''


def _tiles(satf, data):
    """조각마다 (파일, 초해상화 파일 | None, e0, n0, 크기 m)"""
    L = []
    for (fn, e0, n0, ts) in satf.values():
        hi = fn[:-4] + '_hi.jpg'
        L.append({'file': fn, 'hi': hi if os.path.exists(hi) else None, 'e0': float(e0), 'n0': float(n0), 'ts': float(ts)})
    return L


def _crop(T, e0, n1, size_m, px, hi):
    """세계 네모 (왼쪽 e0 · 위 n1 · 한 변 size_m) 를 px 화소로 — 조각들에서 모아 붙임 → (그림 BGR, 채워진 곳)"""
    import cv2
    out = np.zeros((px, px, 3), np.uint8); have = np.zeros((px, px), np.uint8)
    k = px / size_m
    for t in T:
        if t['e0'] + t['ts'] <= e0 or t['e0'] >= e0 + size_m or t['n0'] + t['ts'] <= n1 - size_m or t['n0'] >= n1:
            continue
        f = t['hi'] if (hi and t['hi']) else t['file']
        g = cv2.imdecode(np.fromfile(f, np.uint8), cv2.IMREAD_COLOR)
        if g is None:
            continue
        s = g.shape[0] / t['ts']                              # 조각 화소 / m
        # 조각 안 화소 (x, y) ↔ 세계: E = e0t + x/s · N = n0t + ts − y/s  →  결과 화소 (u, v): u = (E − e0)·k · v = (n1 − N)·k
        M = np.array([[k / s, 0, (t['e0'] - e0) * k], [0, k / s, (n1 - t['n0'] - t['ts']) * k]], np.float32)
        w = cv2.warpAffine(g, M, (px, px), flags=cv2.INTER_AREA if k < s else cv2.INTER_CUBIC, borderMode=cv2.BORDER_CONSTANT)
        m = cv2.warpAffine(np.full(g.shape[:2], 255, np.uint8), M, (px, px), flags=cv2.INTER_NEAREST)
        out[m > 0] = w[m > 0]; have[m > 0] = 255
    return out, have


def export(out, satf, fills, roads=None, blds=None, say=lambda s: None, road_polys=None):
    """다리 자리 자료 묶음 → 결과물/다리자리_AI보정 · → 조각 수.  fills = {조각 파일: [상판 네모 (E, N) 넷…]} · roads = [(중심선 (n,2), 폭 m)…] · blds = [건물 바닥 고리 (n,2)…]"""
    import cv2
    quads = [np.asarray(q, float) for qs in (fills or {}).values() for q in qs]
    data = os.path.join(out, 'data')
    T = _tiles(satf, data)
    d0 = os.path.join(out, '결과물', DIR)
    if os.path.isdir(d0):                                 # 앞 판 자료 정리 (검토 M4): 옛 결과 그림은 «_앞판» 으로 옮김 (조각 이름 · 자리가 바뀌므로 그대로 두면 다른 자리에 붙음)
        import shutil
        old = [fn for fn in os.listdir(d0) if os.path.splitext(fn)[0].endswith('_결과')]
        if old:
            os.makedirs(os.path.join(d0, '_앞판'), exist_ok=True)
            for fn in old:
                try:
                    shutil.move(os.path.join(d0, fn), os.path.join(d0, '_앞판', fn))
                except OSError:
                    pass
        for fn in os.listdir(d0):
            if fn.endswith(('_원본.png', '_지울자리.png', '_안내.png')) or fn == '자료.json':
                try:
                    os.remove(os.path.join(d0, fn))
                except OSError:
                    pass
    if not quads or not T:
        return 0
    hi = any(t['hi'] for t in T)
    # 지울 자리 (1 m 격자): 상판 + 가장자리 6 m + 나란한 다리 사이 (18 m) 메움 → 덩어리 = 다리 하나 (쌍둥이 다리는 한 덩어리)
    A = np.vstack(quads)
    x0, y0, x1, y1 = A[:, 0].min() - 40, A[:, 1].min() - 40, A[:, 0].max() + 40, A[:, 1].max() + 40
    W, H = int(x1 - x0) + 1, int(y1 - y0) + 1
    g = np.zeros((H, W), np.uint8)
    for q in quads:
        cv2.fillConvexPoly(g, np.round(np.stack([q[:, 0] - x0, y1 - q[:, 1]], 1)).astype(np.int32), 255)
    el = lambda r: cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * int(r) + 1, 2 * int(r) + 1))      # noqa: E731
    g = cv2.dilate(cv2.morphologyEx(cv2.dilate(g, el(4)), cv2.MORPH_CLOSE, el(18)), el(2))
    nl, lab, st, _ = cv2.connectedComponentsWithStats(g, 8)
    d = os.path.join(out, '결과물', DIR)
    os.makedirs(os.path.join(d, '스킬', 'satellite-bridge-erase'), exist_ok=True)
    pieces = []
    for c in range(1, nl):
        if st[c, cv2.CC_STAT_AREA] < 150:
            continue
        bx, by, bw, bh = st[c, 0], st[c, 1], st[c, 2], st[c, 3]
        # ★[JACK 1221 «그렇게 기능을 바꿔» — 조각 수를 줄임] 다리 하나 = 한두 장: 화소 크기를 8 → 4 → 2 → 1 화소/m 가운데 «두 장 안에 들어가는 가장 선명한 것» 으로 고름
        for ppm in ((8.0, 4.0, 2.0, 1.0) if hi else (4.0, 2.0, 1.0)):
            size_m = PIECE_PX / ppm
            step = size_m - OVERLAP_M
            nx, ny = max(1, int(np.ceil((bw + 2 * 20 - OVERLAP_M) / step))), max(1, int(np.ceil((bh + 2 * 20 - OVERLAP_M) / step)))
            if nx * ny <= 2:
                break
        cx, cy = bx + bw / 2.0, by + bh / 2.0
        k_ = 0
        for iy in range(ny):
            for ix in range(nx):
                gx = cx - (nx * step + OVERLAP_M) / 2.0 + ix * step          # 격자 좌표 (m · 왼쪽 위)
                gy = cy - (ny * step + OVERLAP_M) / 2.0 + iy * step
                e0, n1 = x0 + gx, y1 - gy
                sub = (lab[max(0, int(gy)):int(gy + size_m), max(0, int(gx)):int(gx + size_m)] == c)
                if sub.sum() < 60:
                    continue
                k_ += 1
                name = '다리%d_%d' % (len({p['bridge'] for p in pieces} | {c}), k_)
                img, have = _crop(T, e0, n1, size_m, PIECE_PX, hi and ppm > 4.0)
                wp = lambda P: np.round(np.stack([(np.asarray(P, float)[:, 0] - e0) * ppm, (n1 - np.asarray(P, float)[:, 1]) * ppm], 1)).astype(np.int32)   # noqa: E731
                # 지울 자리 (조각 화소) = 1 m 격자를 키워 부드럽게
                M = np.array([[ppm, 0, (x0 - e0) * ppm], [0, ppm, (n1 - y1) * ppm]], np.float32)
                mk = cv2.warpAffine(((lab == c).astype(np.uint8) * 255), M, (PIECE_PX, PIECE_PX), flags=cv2.INTER_LINEAR)
                mk = ((cv2.GaussianBlur(mk, (0, 0), ppm * 0.8) > 127) & (have > 0)).astype(np.uint8) * 255
                guide = img.copy()
                ys_, xs_ = np.nonzero(mk)                     # 다리 방향 (지울 자리의 긴 쪽) — 다리와 나란히 지울 자리를 지나는 길 (= 다리가 올라탄 본선) 은 안내에서 뺌 («노랑 사이에만 도로» 와 어긋나지 않게)
                axm = None
                if len(xs_) > 200:
                    pp = np.stack([xs_, ys_], 1).astype(np.float32)[:: max(1, len(xs_) // 5000)]
                    e2, v2 = np.linalg.eigh(np.cov((pp - pp.mean(0)).T)); axm = v2[:, int(e2.argmax())]
                for P, w in (roads or []):                    # 도로 경계 (중심선 ± 폭/2) = 노랑 · 중심선 = 주황 점선
                    P = np.asarray(P, float)
                    if len(P) < 2 or P[:, 0].max() < e0 - 20 or P[:, 0].min() > e0 + size_m + 20 or P[:, 1].max() < n1 - size_m - 20 or P[:, 1].min() > n1 + 20:
                        continue
                    t_ = np.gradient(P, axis=0); t_ /= np.maximum(np.hypot(t_[:, 0], t_[:, 1]), 1e-9)[:, None]
                    if axm is not None:
                        q0 = wp(P); inb = (q0[:, 0] >= 0) & (q0[:, 0] < PIECE_PX) & (q0[:, 1] >= 0) & (q0[:, 1] < PIECE_PX)
                        inm = np.zeros(len(P), bool); inm[inb] = mk[q0[inb, 1], q0[inb, 0]] > 0
                        if inm.sum() >= 3 and float(np.abs(t_[inm, 0] * axm[0] - t_[inm, 1] * axm[1]).mean()) > 0.85:      # 화소 y 는 아래로
                            continue
                    nrm = np.stack([-t_[:, 1], t_[:, 0]], 1)
                    for sgn in ((1.0, -1.0) if not road_polys else ()):       # 수치지형도 도로경계가 있으면 경계는 그것으로 (아래) · 중심선만 그림
                        cv2.polylines(guide, [wp(P + nrm * sgn * float(w) / 2.0)], False, (0, 230, 255), 3, cv2.LINE_AA)
                    q = wp(P)
                    for i in range(0, len(q) - 1, 2):
                        cv2.line(guide, tuple(int(v) for v in q[i]), tuple(int(v) for v in q[i + 1]), (0, 140, 255), 2, cv2.LINE_AA)
                for R in (road_polys or []):                  # 수치지형도 도로경계 (JACK 1222) = 노랑 · 지울 자리 안에서 다리와 나란한 변 (= 다리가 올라탄 본선의 경계) 은 뺌
                    R = np.asarray(R, float)
                    if len(R) < 3 or R[:, 0].max() < e0 - 5 or R[:, 0].min() > e0 + size_m + 5 or R[:, 1].max() < n1 - size_m - 5 or R[:, 1].min() > n1 + 5:
                        continue
                    C_ = np.vstack([R, R[:1]]); sl = np.hypot(*np.diff(C_, axis=0).T); cs = np.concatenate([[0.0], np.cumsum(sl)])
                    if cs[-1] < 2.0:
                        continue
                    ss = np.arange(0.0, cs[-1], 2.0)
                    D_ = np.stack([np.interp(ss, cs, C_[:, 0]), np.interp(ss, cs, C_[:, 1])], 1)
                    t2 = np.gradient(D_, axis=0); t2 /= np.maximum(np.hypot(t2[:, 0], t2[:, 1]), 1e-9)[:, None]
                    q2 = wp(D_); okb = (q2[:, 0] >= 0) & (q2[:, 0] < PIECE_PX) & (q2[:, 1] >= 0) & (q2[:, 1] < PIECE_PX)
                    bad = np.zeros(len(D_), bool)
                    if axm is not None:
                        inm2 = np.zeros(len(D_), bool); inm2[okb] = mk[q2[okb, 1], q2[okb, 0]] > 0
                        bad = inm2 & (np.abs(t2[:, 0] * axm[0] - t2[:, 1] * axm[1]) > 0.85)
                    i2 = 0
                    while i2 < len(D_):
                        if bad[i2]:
                            i2 += 1; continue
                        j2 = i2
                        while j2 + 1 < len(D_) and not bad[j2 + 1]:
                            j2 += 1
                        if j2 > i2:
                            cv2.polylines(guide, [q2[i2:j2 + 1]], False, (0, 230, 255), 3, cv2.LINE_AA)
                        i2 = j2 + 1
                nb = 0
                for R in (blds or []):                        # 건물 경계 = 빨강
                    R = np.asarray(R, float)
                    if R[:, 0].max() < e0 or R[:, 0].min() > e0 + size_m or R[:, 1].max() < n1 - size_m or R[:, 1].min() > n1:
                        continue
                    cv2.polylines(guide, [wp(R)], True, (40, 40, 255), 3, cv2.LINE_AA); nb += 1
                cs, _h = cv2.findContours(mk, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
                cv2.drawContours(guide, cs, -1, (255, 220, 60), 3, cv2.LINE_AA)       # 지울 자리 = 하늘색
                for tag, im_ in (('원본', img), ('지울자리', mk), ('안내', guide)):
                    cv2.imencode('.png', im_)[1].tofile(os.path.join(d, '%s_%s.png' % (name, tag)))
                pieces.append({'name': name, 'bridge': int(c), 'e0': round(float(e0), 3), 'n1': round(float(n1), 3), 'size_m': size_m, 'px': PIECE_PX, 'ppm': ppm, 'buildings': nb})
    for p in pieces:
        p.pop('bridge', None)
    with open(os.path.join(d, '지시문.txt'), 'w', encoding='utf-8') as fp:
        fp.write(PROMPT)
    with open(os.path.join(d, '스킬', 'satellite-bridge-erase', 'SKILL.md'), 'w', encoding='utf-8') as fp:
        fp.write(SKILL)
    with open(os.path.join(d, '읽어보기.txt'), 'w', encoding='utf-8') as fp:
        fp.write('\n'.join([
            '다리 자리 AI 보정 자료 · %s' % time.strftime('%Y-%m-%d %H:%M'), '',
            '위성사진에 찍힌 다리를 생성형 AI 로 지우는 자료 (3D 에서는 다리를 모델로 세우므로, 땅 그림의 다리는 지워야 다리 밑이 자연스러움).', '',
            '[하는 법]',
            '1. 생성형 AI (Gemini · ChatGPT · Claude 등 그림을 고쳐 주는 것) 채팅 창에 한 자리의 그림 세 장 (…_원본 · …_지울자리 · …_안내) 을 올림',
            '2. «지시문.txt» 의 글을 붙여 넣음   (Claude 는 «스킬» 폴더를 스킬로 넣어 두면 그림만 올려도 됨)',
            '3. 받은 그림을 이 폴더에 «…_결과.png» 로 저장 (예: 다리1_1_결과.png)',
            '4. DH 에어로사이트 3D 화면 → 내보내기 → [고친 그림 넣기]', '',
            '[자료]',
            '조각 %d개 · 한 변 %d 화소 (다리 하나가 한두 장에 들어가게 · 조각마다 %s)' % (len(pieces), PIECE_PX, ' / '.join(sorted({'%.0f m' % q['size_m'] for q in pieces})) or '-'),
            '안내 그림의 선: 하늘색 = 지울 자리 · 노랑 = 도로 경계 (도로중심선 ± 폭/2) · 주황 점선 = 도로 중심선 · 빨강 = 건물 경계',
            '도로 · 건물 선은 지도 자료 (VWorld) 라 사진과 몇 m 어긋날 수 있음', '',
        ]) + '\n')
    with open(os.path.join(d, '자료.json'), 'w', encoding='utf-8') as fp:
        json.dump({'version': 1, 'hi': hi, 'pieces': pieces}, fp, ensure_ascii=False, indent=1)
    say('  다리 자리 AI 보정 자료 = 조각 %d개 (다리 하나 한두 장 · 도로 경계 · 건물 경계 안내 · 지시문 · 스킬) → 결과물\\%s' % (len(pieces), DIR))
    return len(pieces)


def status(out):
    """→ {have, dir, pieces, done: [결과 있는 조각], todo: […]}"""
    d = os.path.join(out, '결과물', DIR)
    try:
        J = json.load(open(os.path.join(d, '자료.json'), encoding='utf-8'))
    except Exception:                                    # noqa: BLE001
        return {'have': False, 'dir': d, 'pieces': 0, 'done': [], 'todo': []}
    names = [p['name'] for p in J['pieces']]
    done = [n for n in names if _result_of(d, n)]
    return {'have': True, 'dir': d, 'pieces': len(names), 'done': done, 'todo': [n for n in names if n not in done]}


def _result_of(d, name):
    for ext in ('.png', '.jpg', '.jpeg', '.webp'):
        f = os.path.join(d, name + '_결과' + ext)
        if os.path.exists(f):
            return f
    return None


def import_results(out, say=lambda s: None):
    """결과물/다리자리_AI보정 의 «…_결과.*» 를 땅 그림 조각에 합침 (지울 자리 안만 · 가장자리 2 m 부드럽게 · 색은 가장자리에서 맞춤) → (넣은 조각 수, 알림 글)
    원본 조각은 처음 넣을 때 data/tiles/_원본보관 에 한 번 보관 (되돌리기 = restore)."""
    import cv2
    import shutil
    d = os.path.join(out, '결과물', DIR)
    J = json.load(open(os.path.join(d, '자료.json'), encoding='utf-8'))
    M = json.loads(open(os.path.join(out, 'data', 'mesh.json'), encoding='utf-8').read())
    mp = json.loads(open(os.path.join(out, 'data', 'mapping.js'), encoding='utf-8').read().split('=', 1)[1].strip().rstrip(';'))
    # 조각 자리 = mesh 의 땅 조각 (bin 의 xy 범위 · 원점 더함)
    E0, N0 = mp['origin'][0], mp['origin'][1]
    T = []
    for t in M['tiles']:
        if t.get('kind'):
            continue
        b = np.fromfile(os.path.join(out, 'data', t['bin']), np.float32, count=t['verts'] * 3).reshape(-1, 3)
        uv = np.fromfile(os.path.join(out, 'data', t['bin']), np.float32)[t['verts'] * 3:].reshape(-1, 2)
        A = np.c_[b[:, 0], b[:, 1], np.ones(len(b))]
        cu = np.linalg.lstsq(A, uv[:, 0], rcond=None)[0]; cv = np.linalg.lstsq(A, uv[:, 1], rcond=None)[0]
        ts = 1.0 / abs(cu[0])                                 # u = (x − xl) / ts
        xl = -cu[2] / cu[0]; yt = -cv[2] / cv[1]              # v = (yt − y) / ts  (cv[1] < 0)
        T.append({'file': os.path.join(out, 'data', t['tex']), 'hi': os.path.join(out, 'data', t['tex_hi']) if t.get('tex_hi') else None,
                  'e0': E0 + xl, 'n0': N0 + yt - ts, 'ts': ts})
    keep = os.path.join(out, 'data', '_원본보관')
    n, miss, bad = 0, [], []
    for p in J['pieces']:
        f = _result_of(d, p['name'])
        if not f:
            miss.append(p['name']); continue
        r = cv2.imdecode(np.fromfile(f, np.uint8), cv2.IMREAD_COLOR)
        mk = cv2.imdecode(np.fromfile(os.path.join(d, p['name'] + '_지울자리.png'), np.uint8), cv2.IMREAD_GRAYSCALE)
        o = cv2.imdecode(np.fromfile(os.path.join(d, p['name'] + '_원본.png'), np.uint8), cv2.IMREAD_COLOR)
        if r is None or mk is None or o is None:
            bad.append(p['name']); continue
        px = p['px']
        ar = r.shape[1] / float(r.shape[0])
        if not (0.97 < ar < 1.03):
            bad.append(p['name'] + ' (네모가 아님 — 잘렸거나 여백이 붙음)'); continue
        if r.shape[0] != px:
            r = cv2.resize(r, (px, px), interpolation=cv2.INTER_CUBIC if r.shape[0] < px else cv2.INTER_AREA)
        ppm = px / p['size_m']
        ring = (cv2.dilate(mk, np.ones((int(6 * ppm) | 1, int(6 * ppm) | 1), np.uint8)) > 0) & (mk == 0)      # 지울 자리 바깥 6 m = 바뀌지 않았어야 할 곳 → 색 차이를 재서 맞춤
        if ring.sum() > 500:
            df = np.median(o[ring].astype(np.float32) - r[ring].astype(np.float32), 0)
            r = np.clip(r.astype(np.float32) + df, 0, 255).astype(np.uint8)
            off_ = float(np.abs(o[ring].astype(np.float32) - r[ring].astype(np.float32)).mean())
            ga, gb = o[ring].astype(np.float32).mean(1)[::7], r[ring].astype(np.float32).mean(1)[::7]      # 밝기 무늬가 같은 자리인가 (색만 맞춘 단색 · 다른 자리 그림은 무늬가 안 맞음)
            cc = float(np.corrcoef(ga, gb)[0, 1]) if (ga.std() > 1e-3 and gb.std() > 1e-3) else 0.0
            if off_ > 38.0 or not (cc > 0.55):                                   # 지울 자리 밖 (바뀌지 않았어야 할 곳) 이 원본과 크게 다름 = 다른 자리 그림 · 구도가 바뀐 그림 (검토 M4)
                bad.append(p['name'] + ' (원본과 다른 자리 · 구도 — 지울 자리 밖이 안 맞음)'); continue
        a = cv2.GaussianBlur(mk, (0, 0), 1.2 * ppm).astype(np.float32) / 255.0
        a = np.clip(a * 1.6, 0, 1) * (cv2.dilate(mk, np.ones((int(3 * ppm) | 1, int(3 * ppm) | 1), np.uint8)) > 0)
        fused = (o.astype(np.float32) * (1 - a[..., None]) + r.astype(np.float32) * a[..., None]).astype(np.uint8)
        amask = (a > 0.01).astype(np.uint8) * 255
        hit = False
        for t in T:                                           # 조각마다 (원래 그림 · 초해상화 그림) 그 자리에 덮음
            if t['e0'] + t['ts'] <= p['e0'] or t['e0'] >= p['e0'] + p['size_m'] or t['n0'] + t['ts'] <= p['n1'] - p['size_m'] or t['n0'] >= p['n1']:
                continue
            for f2 in (t['file'], t['hi']):
                if not f2 or not os.path.exists(f2):
                    continue
                g = cv2.imdecode(np.fromfile(f2, np.uint8), cv2.IMREAD_COLOR)
                if g is None:
                    continue
                os.makedirs(keep, exist_ok=True)
                kf = os.path.join(keep, os.path.basename(f2))
                if not os.path.exists(kf):
                    shutil.copyfile(f2, kf)
                s = g.shape[0] / t['ts']
                # 결과 화소 (u, v) → 조각 화소 (x, y): x = (p.e0 + u/ppm − t.e0)·s · y = (t.n0 + t.ts − (p.n1 − v/ppm))·s
                A2 = np.array([[s / ppm, 0, (p['e0'] - t['e0']) * s], [0, s / ppm, (t['n0'] + t['ts'] - p['n1']) * s]], np.float32)
                w = cv2.warpAffine(fused, A2, (g.shape[1], g.shape[0]), flags=cv2.INTER_AREA if s < ppm else cv2.INTER_CUBIC)
                m = cv2.warpAffine(amask, A2, (g.shape[1], g.shape[0]), flags=cv2.INTER_LINEAR).astype(np.float32)[..., None] / 255.0
                g2 = (g.astype(np.float32) * (1 - m) + w.astype(np.float32) * m).astype(np.uint8)
                ok, buf = cv2.imencode('.jpg', g2, [cv2.IMWRITE_JPEG_QUALITY, 92])
                if ok:
                    buf.tofile(f2); hit = True
        n += 1 if hit else 0
    msg = '고친 그림 %d개 넣음' % n + (' · 결과 없는 조각 %d개' % len(miss) if miss else '') + (' · 못 쓴 것: ' + ', '.join(bad[:3]) if bad else '')
    say('  ' + msg)
    return n, msg


def restore(out):
    """고친 그림 넣기 전 원본 조각으로 되돌림 → 되돌린 파일 수"""
    import shutil
    keep = os.path.join(out, 'data', '_원본보관')
    n = 0
    if os.path.isdir(keep):
        for fn in os.listdir(keep):
            shutil.copyfile(os.path.join(keep, fn), os.path.join(out, 'data', 'tiles', fn)); n += 1
    return n
