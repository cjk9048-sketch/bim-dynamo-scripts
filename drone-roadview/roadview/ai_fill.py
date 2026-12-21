# -*- coding: utf-8 -*-
"""땅 그림에서 다리 지우고 그 자리를 AI 가 그려 넣음 (JACK 1221 «포토샵처럼 교량 부분을 지워서 AI 이미지로 보정 · 전문 무료 AI 를 설치형으로») — AI 엔진 python 이 파일로 돌림.

모델 = Stable Diffusion 인페인팅 (stable-diffusion-v1-5/stable-diffusion-inpainting · CreativeML OpenRAIL-M · 무료 · 약 2 GB (fp16) · 처음 한 번 받음 · diffusers).
1221 견줌 (같은 다리): LaMa (지우기 전용) = 넓은 띠를 어둡게 뭉개고 줄무늬 · 양옆 되비추기 = 옆 건물이 뒤집혀 들어감 ·
  Stable Diffusion = 주변 논밭 무늬가 이어지고 다리 밑 아랫길도 이어 그림 (창 3개 약 5초 · 그래픽 메모리 2.8 GB).
지울 자리 = 다리 상판 네모들을 넓히고 (가장자리) 나란한 다리 사이를 메워 한 덩어리로 → 256 m 창 (1024 화소 → 512 로 줄여 그림) 을 겹쳐 가며 채움.
앞 창이 채운 곳은 다음 창이 «이미 있는 그림» 으로 보고 이어 그림 (창 사이 이음매 없음).

    python ai_fill.py --job <일감.json>
일감: {"items": [{"file": 조각 jpg, "polys": [[[x, y]…]…] (화소), "sc": 화소/m}], "grow": 화소, "close": 화소, "wide": 화소, "model": 모델}
"""
import argparse
import json
import sys
import time

import numpy as np

PROMPT = 'aerial top-down orthophoto of rural farmland, rice paddies, grass and trees, natural ground, seamless'
NEG = 'road, highway, bridge, asphalt, cars, lane markings, building, roof, text, blurry, shadow band'
WIN, STEP = 1024, 768
DET_P = 'sharp high resolution aerial top-down orthophoto, countryside, farmland fields, grass, trees, crisp natural detail, photorealistic'
DET_N = 'bridge, highway, cars, text, blurry, smooth, painting, building, roof, shadow band, artifacts'


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--job', required=True)
    a = ap.parse_args()
    J = json.load(open(a.job, encoding='utf-8'))
    import cv2
    import torch
    from PIL import Image
    from diffusers import StableDiffusionInpaintPipeline
    t0 = time.time()
    dev = 'cuda' if torch.cuda.is_available() else 'cpu'
    print('@진행 0 -1 그림 채우기 AI 준비 (처음이면 모델 받기 · 약 2 GB)', flush=True)
    kw = dict(torch_dtype=torch.float16, variant='fp16') if dev == 'cuda' else {}
    pipe = StableDiffusionInpaintPipeline.from_pretrained(J.get('model') or 'stable-diffusion-v1-5/stable-diffusion-inpainting', safety_checker=None, **kw).to(dev)
    pipe.set_progress_bar_config(disable=True)
    steps = 25 if dev == 'cuda' else 12
    el = lambda px: cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * int(px) + 1, 2 * int(px) + 1))      # noqa: E731
    # ★[JACK 1221 스샷 «여전히 이상해» — 재 보니: 조각마다 따로 채워 조각 경계에 어두운 판 · 다리 그림자 줄이 남음 · 아랫길 띠가 밭 가운데서 둥글게 끊김 · 흐림]
    #   ① 조각들을 한 장으로 이어 붙여 한 번에 채움 (경계 없음) ② 그림자 = 다리와 나란한 어두운 긴 띠까지 지움
    #   ③ 두 번 그림: 넓게 보고 큰 꼴 (256 m 창) → 제 화소로 잘게 다듬기 (128 m 창 · 강도 0.4 = 선명) ④ 아랫길은 포장된 길만 · 다듬기 전에 그려 사진처럼 녹임
    its = [it for it in J['items'] if it.get('polys')]
    sc = float(its[0]['sc'])
    T = J.get('tiles') or [{'file': it['file'], 'org': it.get('org') or [i * 100000.0, 0.0, 2048.0 / sc]} for i, it in enumerate(its)]
    E0 = min(t['org'][0] for t in T); N1 = max(t['org'][1] + t['org'][2] for t in T)
    off = {}
    for t in T:
        e0, n0, ts = t['org']
        off[t['file']] = (int(round((e0 - E0) * sc)), int(round((N1 - n0 - ts) * sc)), int(round(ts * sc)))
    W = max(o[0] + o[2] for o in off.values()); H = max(o[1] + o[2] for o in off.values())
    im = np.zeros((H, W, 3), np.uint8); have = np.zeros((H, W), np.uint8)
    for t in T:
        ox, oy, sz = off[t['file']]
        g = cv2.imdecode(np.fromfile(t['file'], np.uint8), cv2.IMREAD_COLOR)
        if g is None:
            continue
        if g.shape[0] != sz:
            g = cv2.resize(g, (sz, sz), interpolation=cv2.INTER_AREA)
        im[oy:oy + sz, ox:ox + sz] = g; have[oy:oy + sz, ox:ox + sz] = 255
    orig = im.copy()
    mask = np.zeros((H, W), np.uint8)
    roads = []
    for it in its:
        ox, oy, _ = off.get(it['file'], (0, 0, 0))
        for p in it['polys']:
            cv2.fillConvexPoly(mask, np.array(p, np.int32) + np.array((ox, oy), np.int32), 255)
        if not roads:
            roads = [(np.array(rd['pts'], float) + np.array((ox, oy), float), float(rd['w'])) for rd in it.get('roads') or [] if len(rd['pts']) >= 2]
    deck = mask.copy()
    mask = cv2.dilate(mask, el(J.get('grow') or 8))
    if J.get('close'):
        mask = cv2.morphologyEx(mask, cv2.MORPH_CLOSE, el(J['close']))
    if J.get('wide'):
        mask = cv2.dilate(mask, el(J['wide']))
    # 다리 방향 (상판 덩어리의 긴 쪽)
    ys, xs = np.nonzero(deck)
    P2 = np.stack([xs, ys], 1).astype(np.float32)[:: max(1, len(xs) // 6000)]
    ev, evec = np.linalg.eigh(np.cov((P2 - P2.mean(0)).T))
    axb = evec[:, int(ev.argmax())]
    # 그림자: 둘레보다 어두운 것 가운데 ⓐ 다리와 나란한 긴 띠 (35 m 넘고 길쭉) 는 통째로 ⓑ 지울 자리에 붙은 것은 12 m 안까지만
    gray = cv2.cvtColor(orig, cv2.COLOR_BGR2GRAY).astype(np.float32)
    ring = (cv2.dilate(mask, el(45 * sc)) > 0) & (mask == 0) & (have > 0)
    n_sh = 0
    if ring.sum() > 500:
        med = float(np.median(gray[ring]))
        dark = ((gray < 0.70 * med) & ring).astype(np.uint8) * 255
        dark = cv2.morphologyEx(dark, cv2.MORPH_OPEN, el(1.2 * sc))
        near12 = cv2.dilate(mask, el(12 * sc)) > 0; touch = cv2.dilate(mask, el(2 * sc)) > 0
        nl, lab, st, _ = cv2.connectedComponentsWithStats(dark, 8)
        add = np.zeros((H, W), np.uint8)
        for c in range(1, nl):
            if st[c, cv2.CC_STAT_AREA] < (3 * sc) ** 2:
                continue
            x_, y_, w_, h_ = st[c, 0], st[c, 1], st[c, 2], st[c, 3]
            sub = (lab[y_:y_ + h_, x_:x_ + w_] == c)
            pts = np.argwhere(sub)[:, ::-1].astype(np.float32)
            (_, _), (rw, rh), _ = cv2.minAreaRect(pts)
            lng, sht = max(rw, rh), max(1.0, min(rw, rh))
            par_ = False
            if lng > 35 * sc and lng / sht > 3.0 and sht < 30 * sc:
                e2, v2 = np.linalg.eigh(np.cov((pts - pts.mean(0)).T))
                par_ = abs(float(v2[:, int(e2.argmax())] @ axb)) > 0.92
            if par_:
                add[y_:y_ + h_, x_:x_ + w_][sub] = 255; n_sh += 1
            elif (sub & touch[y_:y_ + h_, x_:x_ + w_]).any():
                add[y_:y_ + h_, x_:x_ + w_][sub & near12[y_:y_ + h_, x_:x_ + w_]] = 255
        if add.any():
            mask |= cv2.dilate(add, el(2.5 * sc))
            mask = cv2.morphologyEx(mask, cv2.MORPH_CLOSE, el(4 * sc))
    mask[have == 0] = 0
    # 밑칠: 지운 자리를 다리 옆 (가로 방향) 땅 색으로 — 다리 방향의 도로를 이어 그리지 않게
    nv = np.array((-axb[1], axb[0]), np.float32)
    ys, xs = np.nonzero(mask)
    acc = np.zeros((len(xs), 3), np.float32); wsum = np.zeros(len(xs), np.float32)
    for sgn in (1.0, -1.0):
        px, py = xs.astype(np.float32), ys.astype(np.float32)
        dist = np.zeros(len(xs), np.float32); found = np.zeros(len(xs), bool)
        for _ in range(400):
            live = ~found
            if not live.any():
                break
            px[live] += nv[0] * sgn * 2.0; py[live] += nv[1] * sgn * 2.0; dist[live] += 2.0
            xi = np.clip(np.round(px).astype(int), 0, W - 1); yi = np.clip(np.round(py).astype(int), 0, H - 1)
            found |= live & (mask[yi, xi] == 0) & (have[yi, xi] > 0) & (px >= 0) & (px <= W - 1) & (py >= 0) & (py <= H - 1)
        rj = np.random.default_rng(3).uniform(3.0, 9.0 * sc, len(xs)).astype(np.float32)
        qx = np.clip(np.round(px + nv[0] * sgn * rj).astype(int), 0, W - 1); qy = np.clip(np.round(py + nv[1] * sgn * rj).astype(int), 0, H - 1)
        ok_ = found & (mask[qy, qx] == 0) & (have[qy, qx] > 0)
        wt = np.where(ok_, 1.0 / (dist + 4.0), 0.0)
        acc += orig[qy, qx].astype(np.float32) * wt[:, None]; wsum += wt
    good = wsum > 0
    im[ys[good], xs[good]] = (acc[good] / wsum[good, None]).astype(np.uint8)
    im = np.where((mask > 0)[..., None], cv2.GaussianBlur(im, (0, 0), 2.5), im)
    y_a, y_b = max(0, ys.min() - 600), min(H, ys.max() + 600); x_a, x_b = max(0, xs.min() - 600), min(W, xs.max() + 600)

    def run(win, step, small, prompt, neg, strength, grow_px, tag, p0, p1, seed):
        mk_all = cv2.dilate(mask, el(grow_px)) if grow_px else mask
        left = mk_all.copy()
        wl = [(y, x) for y in range(y_a, max(y_a + 1, y_b - win // 4), step) for x in range(x_a, max(x_a + 1, x_b - win // 4), step)]
        wl = [(y, x) for (y, x) in wl if left[y:y + win, x:x + win].any()]
        for wi, (y, x) in enumerate(wl):
            y1, x1 = min(H, y + win), min(W, x + win)
            y0, x0 = max(0, y1 - win), max(0, x1 - win)
            mk = left[y0:y1, x0:x1]
            if mk.max() == 0:
                continue
            sub = cv2.cvtColor(im[y0:y1, x0:x1], cv2.COLOR_BGR2RGB)
            hh, ww = sub.shape[:2]
            pi_ = Image.fromarray(sub); pm = Image.fromarray(mk)
            if (ww, hh) != (small, small):
                pi_ = pi_.resize((small, small), Image.LANCZOS); pm = pm.resize((small, small), Image.NEAREST)
            r = pipe(prompt=prompt, negative_prompt=neg, image=pi_, mask_image=pm, num_inference_steps=steps, guidance_scale=6.5, strength=strength,
                     generator=torch.Generator(dev).manual_seed(seed + wi)).images[0]
            if (ww, hh) != (small, small):
                r = r.resize((ww, hh), Image.LANCZOS)
            r = cv2.cvtColor(np.asarray(r), cv2.COLOR_RGB2BGR)
            fm = cv2.GaussianBlur(mk, (0, 0), 4).astype(np.float32)[..., None] / 255.0
            im[y0:y1, x0:x1] = (im[y0:y1, x0:x1].astype(np.float32) * (1 - fm) + r.astype(np.float32) * fm).astype(np.uint8)
            left[y0:y1, x0:x1] = 0                            # 채운 곳 = 다음 창에는 «있는 그림» (이어 그리게)
            print('@진행 %.0f -1 다리 자리 땅 그림을 AI 가 그리는 중 (%s %d / %d)' % (p0 + (p1 - p0) * (wi + 1) / len(wl), tag, wi + 1, len(wl)), flush=True)
        return len(wl)

    n1 = run(WIN, STEP, 512, PROMPT, NEG, 0.9, 0, '큰 꼴', 5, 40, 7)
    # 아랫길 = 포장된 길만 (지운 자리 밖의 그 길 색이 회색 계열일 때) · 그 색으로 · 끝은 지운 자리 가장자리까지 · 폭 6 m 넘을 때만 차선
    n_rd = 0
    hsv = cv2.cvtColor(orig, cv2.COLOR_BGR2HSV)
    far = cv2.dilate(mask, el(80 * sc)) > 0
    for P, wpx in roads:
        Pi = np.round(P).astype(np.int32)
        one = np.zeros((H, W), np.uint8)
        cv2.polylines(one, [Pi], False, 255, thickness=max(3, int(round(wpx))))
        if ((one > 0) & (mask > 0)).sum() < 12:
            continue
        core = np.zeros((H, W), np.uint8)
        cv2.polylines(core, [Pi], False, 255, thickness=max(2, int(round(wpx * 0.45))))
        sel = (core > 0) & (mask == 0) & far & (have > 0)
        if sel.sum() < 60:
            continue
        hs = hsv[sel]
        if not (np.median(hs[:, 1]) < 42 and 75 < np.median(hs[:, 2]) < 225):
            continue                                          # 흙길 · 농로 (포장 아님) = AI 가 그린 땅 그대로
        col = np.median(orig[sel], 0)
        SS = 2
        big = np.zeros((H * SS, W * SS, 4), np.uint8) if H * W * SS * SS < 60e6 else None
        if big is None:
            SS = 1; big = np.zeros((H, W, 4), np.uint8)
        Pb = (P * SS).astype(np.int32)
        cv2.polylines(big, [Pb], False, tuple(int(v) for v in col) + (255,), thickness=max(3, int(round(wpx * SS))), lineType=cv2.LINE_AA)
        ln = max(2, int(round(0.15 * sc * SS)))
        if wpx > 6.0 * sc:
            edge = np.zeros(big.shape[:2], np.uint8); inner = np.zeros(big.shape[:2], np.uint8)
            cv2.polylines(edge, [Pb], False, 255, thickness=max(3, int(round((wpx - 0.8 * sc) * SS))), lineType=cv2.LINE_AA)
            cv2.polylines(inner, [Pb], False, 255, thickness=max(1, int(round((wpx - 0.8 * sc) * SS)) - 2 * ln), lineType=cv2.LINE_AA)
            big[(edge > 0) & (inner == 0)] = (228, 228, 228, 255)
            cv2.polylines(big, [Pb], False, (70, 175, 205, 255), thickness=ln, lineType=cv2.LINE_AA)
        sm = cv2.resize(big, (W, H), interpolation=cv2.INTER_AREA) if SS > 1 else big
        a_ = (sm[..., 3:4].astype(np.float32) / 255.0) * (cv2.GaussianBlur(mask, (0, 0), 1.5).astype(np.float32)[..., None] / 255.0)
        tex = np.random.default_rng(5).normal(0, 3.0, (H, W, 1)).astype(np.float32)
        im = np.clip(im.astype(np.float32) * (1 - a_) + (sm[..., :3].astype(np.float32) + tex) * a_, 0, 255).astype(np.uint8)
        n_rd += 1
    n2 = run(512, 384, 512, DET_P, DET_N, 0.4, int(round(1.5 * sc)), '다듬기', 40, 97, 101)
    im = np.where((cv2.dilate(mask, el(3 * sc)) > 0)[..., None], im, orig)        # 지운 자리 밖은 원본 그대로
    n = 0
    for t in T:
        ox, oy, sz = off[t['file']]
        if not mask[oy:oy + sz, ox:ox + sz].any():
            continue
        g = im[oy:oy + sz, ox:ox + sz]
        g0 = cv2.imdecode(np.fromfile(t['file'], np.uint8), cv2.IMREAD_COLOR)
        if g0 is not None and g0.shape[0] != sz:
            g = cv2.resize(g, (g0.shape[1], g0.shape[0]), interpolation=cv2.INTER_LANCZOS4)
        ok, buf = cv2.imencode('.jpg', g, [cv2.IMWRITE_JPEG_QUALITY, 92])
        if ok:
            buf.tofile(t['file']); n += 1
    print('그림자 띠 %d · 아랫길 %d · 창 %d + %d' % (n_sh, n_rd, n1, n2), flush=True)
    print('다리 자리 땅 그림 AI 채우기 %d장 · %s · %.1f초' % (n, dev, time.time() - t0), flush=True)
    return 0


if __name__ == '__main__':
    sys.exit(main())
