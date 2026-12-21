# -*- coding: utf-8 -*-
"""건물 종류 판정 (JACK 1221 «AI 판정으로 건물 종류 판정 · 위성사진상의 집과 최대한 비슷하게») — AI 엔진 python 이 파일로 돌림 (앱에 import 안 함).

위에서 본 건물 그림 (위성지도에서 오린 것) 을 CLIP 영점 분류로 다섯 가지로 나눔:
    apt 아파트 · 고층 / house 경사 지붕 집 / flat 평지붕 건물 (상가 · 빌라 · 옥상) / factory 공장 · 창고 (금속 판 지붕) / green 비닐하우스 · 온실
모델 = ai_budae.MODELS['clip'] (이미 받아 둔 것 · 인터넷 안 씀).

    python ai_bldg.py --dir <그림 폴더 (000001.jpg …)> --out <결과.json> --clip <모델 이름>
결과: {"keys": ["apt", …], "kinds": {"000001": [종류마다 확률…], …}}
"""
import argparse
import json
import os
import sys
import time

TABLE = {
    'apt': ['an aerial top-down photo of a high-rise apartment block', 'a satellite image of a tall residential tower rooftop with elevator machine rooms'],
    'house': ['an aerial top-down photo of a small house with a pitched tiled roof', 'a satellite image of a detached house with a sloped gable roof and a ridge line',
              'a satellite image of a rural house with a colored sloped roof'],
    'flat': ['an aerial top-down photo of a building with a flat concrete rooftop', 'a satellite image of a low-rise commercial building with a flat roof and rooftop water tank',
             'a satellite image of a flat green waterproofed rooftop'],
    'factory': ['an aerial top-down photo of a factory or warehouse with a large corrugated metal roof', 'a satellite image of an industrial shed with a long metal sheet roof'],
    'green': ['an aerial top-down photo of a plastic greenhouse', 'a satellite image of a long vinyl tunnel greenhouse'],
}


def model_dir(mid):
    d = os.path.join(os.environ.get('RV_AI_MODELS', ''), mid.replace('/', '__'))
    return d if os.environ.get('RV_AI_MODELS') and os.path.exists(os.path.join(d, 'config.json')) else mid


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--dir', required=True)
    ap.add_argument('--out', required=True)
    ap.add_argument('--clip', required=True)
    a = ap.parse_args()
    t0 = time.time()
    import torch
    from PIL import Image
    from transformers import CLIPModel, CLIPProcessor
    dev = 'cuda' if torch.cuda.is_available() else 'cpu'
    mid = model_dir(a.clip)
    proc = CLIPProcessor.from_pretrained(mid)
    clip = CLIPModel.from_pretrained(mid).to(dev).eval()
    ks, T = list(TABLE), []
    for k in ks:
        inp = proc(text=TABLE[k], return_tensors='pt', padding=True).to(dev)
        with torch.no_grad():
            f = clip.get_text_features(**inp)
        f = (f / f.norm(dim=-1, keepdim=True)).mean(0)
        T.append(f / f.norm())
    T = torch.stack(T)
    names = sorted(n for n in os.listdir(a.dir) if n.lower().endswith('.jpg'))
    out = {}
    for s in range(0, len(names), 64):
        ims = []
        for n in names[s:s + 64]:
            im = Image.open(os.path.join(a.dir, n)).convert('RGB')
            w, h = im.size
            m = max(w, h)
            sq = Image.new('RGB', (m, m), (110, 110, 110))        # 네모로 (늘이지 않고 가운데)
            sq.paste(im, ((m - w) // 2, (m - h) // 2))
            ims.append(sq)
        inp = proc(images=ims, return_tensors='pt').to(dev)
        with torch.no_grad():
            f = clip.get_image_features(**inp)
        f = f / f.norm(dim=-1, keepdim=True)
        p = (100.0 * f @ T.T).softmax(-1).float().cpu().numpy()
        for n, row in zip(names[s:s + 64], p):
            out[os.path.splitext(n)[0]] = [round(float(v), 3) for v in row]      # 종류마다 확률 (ks 차례) — 고르는 일은 부른 쪽 (층수 · 넓이 규칙과 함께)
        print('@진행 %.0f -1 건물 종류 판정 %d / %d' % (100.0 * min(len(names), s + 64) / max(1, len(names)), min(len(names), s + 64), len(names)), flush=True)
    with open(a.out, 'w', encoding='utf-8') as fp:
        json.dump({'kinds': out, 'keys': ks, 'device': dev, 'sec': round(time.time() - t0, 1)}, fp)
    print('건물 종류 판정 %d동 · %s · %.1f초' % (len(out), dev, time.time() - t0), flush=True)
    return 0


if __name__ == '__main__':
    sys.exit(main())
