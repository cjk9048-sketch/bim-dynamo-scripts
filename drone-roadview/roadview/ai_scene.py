# -*- coding: utf-8 -*-
"""위성사진을 AI 가 직접 보고 건물을 맞춤 (JACK 1221 «로컬형 AI 가 적극적으로 개입해서 최대한 실사와 비슷하게») — AI 엔진 python 이 파일로 돌림.

건물 자료 (VWorld 건물 바닥 다각형) 와 위성사진은 몇 m 씩 어긋나 있음 → 건물마다:
  ① SAM 에 «이 둘레에서 건물 지붕» 을 물어 사진 속 실제 지붕 영역을 얻고
  ② 자료의 바닥 다각형을 ±6 m 안에서 옮겨 가며 그 영역과 가장 잘 겹치는 자리를 찾음 (겹침 IoU)
  ③ 그 자리의 그림으로 CLIP 종류 판정 (아파트 · 경사 지붕 집 · 평지붕 · 공장 · 비닐하우스) · 지붕 색 (영역 안 중간값)
모양은 자료 다각형 그대로 (깨끗함) · 자리만 사진에 맞춤. 겹침이 낮으면 «못 맞춤» 으로 돌려줌 (부른 쪽이 옛 방식으로).

    python ai_scene.py --job <일감.json>
일감: {"tiles": [{"file", "e0", "n0", "size"}], "blds": [{"i", "ring": [[E, N]…]}], "sam": 모델, "clip": 모델, "out": 결과.json}
결과: {"keys": [종류…], "b": {"<i>": {"dx", "dy", "iou", "p": [종류 확률…], "col": [r, g, b]}}}
"""
import argparse
import json
import os
import sys
import time

import numpy as np

TABLE = {
    'apt': ['an aerial top-down photo of a high-rise apartment block', 'a satellite image of a tall residential tower rooftop with elevator machine rooms'],
    'house': ['an aerial top-down photo of a small house with a pitched tiled roof', 'a satellite image of a detached house with a sloped gable roof and a ridge line',
              'a satellite image of a rural house with a colored sloped roof'],
    'flat': ['an aerial top-down photo of a building with a flat concrete rooftop', 'a satellite image of a low-rise commercial building with a flat roof and rooftop water tank',
             'a satellite image of a flat green waterproofed rooftop'],
    'factory': ['an aerial top-down photo of a factory or warehouse with a large corrugated metal roof', 'a satellite image of an industrial shed with a long metal sheet roof'],
    'green': ['an aerial top-down photo of a plastic greenhouse', 'a satellite image of a long vinyl tunnel greenhouse'],
}
WIN, STRIDE = 1024, 768
SEARCH_M, STEP_PX = 6.0, 2


def model_dir(mid):
    d = os.path.join(os.environ.get('RV_AI_MODELS', ''), mid.replace('/', '__'))
    return d if os.environ.get('RV_AI_MODELS') and os.path.exists(os.path.join(d, 'config.json')) else mid


def best_shift(F, M, rng):
    """바닥 모양 F 를 ±rng 화소 안에서 옮겨 영역 M 과 가장 잘 겹치는 자리 → (dx, dy, IoU) · 화소 (오른쪽 · 아래가 +)"""
    fa, ma = int(F.sum()), int(M.sum())
    if fa == 0 or ma == 0:
        return 0, 0, 0.0
    h, w = F.shape
    best = (0, 0, 0.0)
    for dy in range(-rng, rng + 1, STEP_PX):
        ys, yd = (slice(0, h - dy), slice(dy, h)) if dy >= 0 else (slice(-dy, h), slice(0, h + dy))
        for dx in range(-rng, rng + 1, STEP_PX):
            xs, xd = (slice(0, w - dx), slice(dx, w)) if dx >= 0 else (slice(-dx, w), slice(0, w + dx))
            inter = int(np.count_nonzero(F[ys, xs] & M[yd, xd]))
            fin = int(np.count_nonzero(F[ys, xs]))             # 밖으로 밀려난 몫은 뺌
            iou = inter / float(fin + ma - inter + 1e-9)
            if iou > best[2] + 1e-6 or (abs(iou - best[2]) <= 1e-6 and dx * dx + dy * dy < best[0] ** 2 + best[1] ** 2):
                best = (dx, dy, iou)
    return best


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--job', required=True)
    a = ap.parse_args()
    J = json.load(open(a.job, encoding='utf-8'))
    t0 = time.time()
    import cv2
    import torch
    from PIL import Image
    from transformers import CLIPModel, CLIPProcessor, SamModel, SamProcessor
    dev = 'cuda' if torch.cuda.is_available() else 'cpu'
    sam_p = SamProcessor.from_pretrained(model_dir(J['sam'])); sam = SamModel.from_pretrained(model_dir(J['sam'])).to(dev).eval()
    clip_p = CLIPProcessor.from_pretrained(model_dir(J['clip'])); clip = CLIPModel.from_pretrained(model_dir(J['clip'])).to(dev).eval()
    ks, T = list(TABLE), []
    for k in ks:
        inp = clip_p(text=TABLE[k], return_tensors='pt', padding=True).to(dev)
        with torch.no_grad():
            f = clip.get_text_features(**inp)
        f = (f / f.norm(dim=-1, keepdim=True)).mean(0)
        T.append(f / f.norm())
    T = torch.stack(T)
    # 건물 → 조각 (가운데가 든 조각)
    tiles = J['tiles']
    by = {}
    for b in J['blds']:
        R = np.array(b['ring'], float)
        cx, cy = R[:, 0].mean(), R[:, 1].mean()
        for ti, t in enumerate(tiles):
            if t['e0'] <= cx < t['e0'] + t['size'] and t['n0'] <= cy < t['n0'] + t['size']:
                by.setdefault(ti, []).append((b['i'], R))
                break
    out, done, total = {}, 0, sum(len(v) for v in by.values())
    crops, crop_ids = [], []
    for ti, L in by.items():
        t = tiles[ti]
        im = np.asarray(Image.open(t['file']).convert('RGB'))
        S = im.shape[0]
        s = S / float(t['size'])                              # 화소 / m
        pad = int(round((SEARCH_M + 2.0) * s))
        wins = {}
        for i, R in L:                                        # 화소 좌표 (북 = 위)
            P = np.stack([(R[:, 0] - t['e0']) * s, (t['n0'] + t['size'] - R[:, 1]) * s], 1)
            x0, y0, x1, y1 = P[:, 0].min() - pad, P[:, 1].min() - pad, P[:, 0].max() + pad, P[:, 1].max() + pad
            if max(x1 - x0, y1 - y0) > WIN - 8:               # 창보다 큰 건물 = 조각 전체를 줄여서
                key = ('all', 0, 0)
            else:
                cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
                wx = int(min(max(0, S - WIN), max(0, round((cx - WIN / 2) / STRIDE) * STRIDE)))
                wy = int(min(max(0, S - WIN), max(0, round((cy - WIN / 2) / STRIDE) * STRIDE)))
                key = ('win', wx, wy)
            wins.setdefault(key, []).append((i, P))
        for (kind, wx, wy), items in wins.items():
            if kind == 'all':
                k = WIN / float(S); sub = cv2.resize(im, (WIN, WIN), interpolation=cv2.INTER_AREA)
            else:
                k = 1.0; sub = im[wy:wy + WIN, wx:wx + WIN]
            H, W = sub.shape[:2]
            pil = Image.fromarray(sub)
            inp = sam_p(pil, return_tensors='pt').to(dev)
            with torch.no_grad():
                emb = sam.get_image_embeddings(inp['pixel_values'])
            for s0 in range(0, len(items), 48):
                part = items[s0:s0 + 48]
                polys, boxes = [], []
                for i, P in part:
                    Q = (P - (wx, wy)) * k
                    m = (SEARCH_M * 0.6) * s * k                  # 상자 = 바닥 둘레 + 여유 (어긋난 지붕이 들어오게)
                    boxes.append([float(max(0, Q[:, 0].min() - m)), float(max(0, Q[:, 1].min() - m)), float(min(W - 1, Q[:, 0].max() + m)), float(min(H - 1, Q[:, 1].max() + m))])
                    polys.append(Q)
                bi = sam_p(pil, input_boxes=[boxes], return_tensors='pt').to(dev)
                with torch.no_grad():
                    o = sam(image_embeddings=emb, input_boxes=bi['input_boxes'], multimask_output=True)
                masks = sam_p.image_processor.post_process_masks(o.pred_masks.cpu(), bi['original_sizes'].cpu(), bi['reshaped_input_sizes'].cpu())[0].numpy()
                sc = o.iou_scores[0].float().cpu().numpy()
                rng = int(round(SEARCH_M * s * k))
                for n, (i, P) in enumerate(part):
                    Q = polys[n]
                    x0, y0 = int(max(0, Q[:, 0].min() - rng - 4)), int(max(0, Q[:, 1].min() - rng - 4))
                    x1, y1 = int(min(W, Q[:, 0].max() + rng + 5)), int(min(H, Q[:, 1].max() + rng + 5))
                    if x1 - x0 < 6 or y1 - y0 < 6:
                        continue
                    F = np.zeros((y1 - y0, x1 - x0), np.uint8)
                    cv2.fillPoly(F, [np.round(Q - (x0, y0)).astype(np.int32)], 1)
                    F = F.astype(bool)
                    best = (0, 0, 0.0, None)
                    for c in range(masks.shape[1]):               # 세 후보 (작은 · 중간 · 큰 영역) 가운데 바닥 모양과 가장 잘 맞는 것
                        Mk = masks[n, c, y0:y1, x0:x1].astype(bool)
                        dx, dy, iou = best_shift(F, Mk, rng)
                        if iou > best[2]:
                            best = (dx, dy, iou, Mk)
                    dx, dy, iou, Mk = best
                    rec = {'dx': round(dx / (s * k), 2), 'dy': round(-dy / (s * k), 2), 'iou': round(float(iou), 3)}     # m · 동 · 북이 +
                    # 맞춘 자리의 그림 (원래 해상도) → 색 · 종류
                    Pn = P + np.array((dx, dy)) / k
                    bx0, by0 = int(max(0, Pn[:, 0].min() - 4)), int(max(0, Pn[:, 1].min() - 4))
                    bx1, by1 = int(min(S, Pn[:, 0].max() + 5)), int(min(S, Pn[:, 1].max() + 5))
                    if bx1 - bx0 >= 4 and by1 - by0 >= 4:
                        cr = im[by0:by1, bx0:bx1]
                        G = np.zeros(cr.shape[:2], np.uint8)
                        cv2.fillPoly(G, [np.round(Pn - (bx0, by0)).astype(np.int32)], 1)
                        px = cr[G.astype(bool)]
                        if len(px) >= 4:
                            rec['col'] = [int(v) for v in np.median(px, 0)]
                        crops.append(Image.fromarray(cr)); crop_ids.append(i)
                    out[str(i)] = rec
                done += len(part)
                print('@진행 %.0f -1 AI 가 건물 자리 맞추는 중 %d / %d' % (80.0 * done / max(1, total), done, total), flush=True)
    for s0 in range(0, len(crops), 64):
        ims = []
        for q in crops[s0:s0 + 64]:
            w, h = q.size
            m = max(w, h)
            sq = Image.new('RGB', (m, m), (110, 110, 110)); sq.paste(q, ((m - w) // 2, (m - h) // 2))
            ims.append(sq)
        inp = clip_p(images=ims, return_tensors='pt').to(dev)
        with torch.no_grad():
            f = clip.get_image_features(**inp)
        f = f / f.norm(dim=-1, keepdim=True)
        p = (100.0 * f @ T.T).softmax(-1).float().cpu().numpy()
        for i, row in zip(crop_ids[s0:s0 + 64], p):
            out[str(i)]['p'] = [round(float(v), 3) for v in row]
        print('@진행 %.0f -1 AI 건물 종류 판정' % (80 + 20.0 * min(len(crops), s0 + 64) / max(1, len(crops))), flush=True)
    with open(J['out'], 'w', encoding='utf-8') as fp:
        json.dump({'keys': ks, 'b': out, 'device': dev, 'sec': round(time.time() - t0, 1)}, fp)
    io = [v['iou'] for v in out.values()]
    print('AI 건물 맞춤 %d동 · 겹침 0.5 이상 %d동 · %s · %.1f초' % (len(out), sum(1 for v in io if v >= 0.5), dev, time.time() - t0), flush=True)
    return 0


if __name__ == '__main__':
    sys.exit(main())
