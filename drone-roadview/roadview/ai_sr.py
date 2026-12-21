# -*- coding: utf-8 -*-
"""위성지도 AI 초해상화 (JACK 1221 «위성지도를 업스케일할 수 없나 · AI 로 보정 · AI 초해상화가 필요해») — AI 엔진 python 이 파일로 돌림.

모델 = Real-ESRGAN x4plus (RRDBNet · 코드 · 가중치 BSD-3-Clause · github.com/xinntao/Real-ESRGAN) — 1221 견줌: Swin2SR 보다 풀 · 지붕 질감이 살고 5배 넘게 빠름
(이 PC 그래픽카드로 2048² 조각 한 장 약 5초). 가중치 (67 MB) 는 처음 한 번 받아 AI 폴더에 둠. 망 구조는 아래에 직접 적음 (패키지 추가 없음).
조각 그림 (2048² · 약 0.25 m/화소) 을 4배로 키운 뒤 2배 크기 (4096²) 로 줄여 «가까이 볼 때 그림» (tex_hi) 으로 둠.
보기용 보정 — 테두리 · 질감을 그럴듯하게 살리는 것이지 없던 정보를 재는 것이 아님 (측정 · 판독용 아님).

    python ai_sr.py --job <일감.json>      일감: {"files": [[원본 jpg, 결과 jpg]…], "scale": 2}
"""
import argparse
import json
import os
import sys
import time

import numpy as np

BLK, OVL = 512, 16
URL = 'https://github.com/xinntao/Real-ESRGAN/releases/download/v0.1.0/RealESRGAN_x4plus.pth'


def weights():
    d = os.path.join(os.environ.get('RV_AI_MODELS') or os.path.join(os.path.expanduser('~'), '.cache'), 'realesrgan')
    f = os.path.join(d, 'RealESRGAN_x4plus.pth')
    if not (os.path.exists(f) and os.path.getsize(f) > 60e6):
        import urllib.request
        os.makedirs(d, exist_ok=True)
        print('@진행 0 -1 초해상화 모델 받는 중 (처음 한 번 · 67 MB)', flush=True)
        urllib.request.urlretrieve(URL, f + '.tmp')
        os.replace(f + '.tmp', f)
    return f


def net():
    import torch
    import torch.nn as nn
    import torch.nn.functional as F

    class RDB(nn.Module):
        def __init__(s, nf=64, gc=32):
            super().__init__()
            s.conv1 = nn.Conv2d(nf, gc, 3, 1, 1); s.conv2 = nn.Conv2d(nf + gc, gc, 3, 1, 1); s.conv3 = nn.Conv2d(nf + 2 * gc, gc, 3, 1, 1)
            s.conv4 = nn.Conv2d(nf + 3 * gc, gc, 3, 1, 1); s.conv5 = nn.Conv2d(nf + 4 * gc, nf, 3, 1, 1); s.l = nn.LeakyReLU(0.2, True)

        def forward(s, x):
            x1 = s.l(s.conv1(x)); x2 = s.l(s.conv2(torch.cat((x, x1), 1))); x3 = s.l(s.conv3(torch.cat((x, x1, x2), 1)))
            x4 = s.l(s.conv4(torch.cat((x, x1, x2, x3), 1)))
            return s.conv5(torch.cat((x, x1, x2, x3, x4), 1)) * 0.2 + x

    class RRDB(nn.Module):
        def __init__(s):
            super().__init__(); s.rdb1 = RDB(); s.rdb2 = RDB(); s.rdb3 = RDB()

        def forward(s, x):
            return s.rdb3(s.rdb2(s.rdb1(x))) * 0.2 + x

    class Net(nn.Module):
        def __init__(s, nb=23):
            super().__init__()
            s.conv_first = nn.Conv2d(3, 64, 3, 1, 1); s.body = nn.Sequential(*[RRDB() for _ in range(nb)]); s.conv_body = nn.Conv2d(64, 64, 3, 1, 1)
            s.conv_up1 = nn.Conv2d(64, 64, 3, 1, 1); s.conv_up2 = nn.Conv2d(64, 64, 3, 1, 1); s.conv_hr = nn.Conv2d(64, 64, 3, 1, 1); s.conv_last = nn.Conv2d(64, 3, 3, 1, 1)
            s.l = nn.LeakyReLU(0.2, True)

        def forward(s, x):
            f = s.conv_first(x); f = f + s.conv_body(s.body(f))
            f = s.l(s.conv_up1(F.interpolate(f, scale_factor=2, mode='nearest'))); f = s.l(s.conv_up2(F.interpolate(f, scale_factor=2, mode='nearest')))
            return s.conv_last(s.l(s.conv_hr(f)))
    sd = torch.load(weights(), map_location='cpu')
    m = Net()
    m.load_state_dict(sd.get('params_ema', sd.get('params', sd)), strict=True)
    return m


URL_SW = 'https://github.com/JingyunLiang/SwinIR/releases/download/v0.0/003_realSR_BSRGAN_DFOWMFC_s64w8_SwinIR-L_x4_GAN.pth'


def net_best():
    """★[JACK 1221 «전반적으로 로컬 AI 성능이 올라가야 해 — 시간보다 성능이 좋은 AI 로»] SwinIR-L (실사진용 4배 · 트랜스포머 · github.com/JingyunLiang/SwinIR).
    1221 견줌 (같은 조각 · 논 · 도로 · 숲): Real-ESRGAN 은 논밭에 없던 그물 무늬를 만들어 냄 · SwinIR-L 은 그런 무늬 없이 차선 · 밭 경계가 깨끗 ·
    SD x4 (생성형) 는 숲은 좋으나 도로 면이 얼룩짐. 시간은 약 8배 (2048² 조각 한 장 약 40초). 읽기는 spandrel (없으면 한 번 넣음) · 안 되면 None → Real-ESRGAN."""
    import subprocess
    try:
        try:
            import spandrel                              # noqa: F401
        except ImportError:
            ai = os.path.dirname(os.path.dirname(os.path.dirname(sys.executable)))      # …\ai\venv\Scripts\python.exe → …\ai
            uv = os.path.join(ai, 'uv', 'uv.exe')
            print('@진행 0 -1 초해상화 도구 넣는 중 (처음 한 번)', flush=True)
            subprocess.run([uv, 'pip', 'install', '--python', sys.executable, '--torch-backend', 'auto', '--no-deps', 'spandrel', 'einops', 'torchvision'],
                           capture_output=True, creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
        from spandrel import ModelLoader
        d = os.path.join(os.environ.get('RV_AI_MODELS') or os.path.join(os.path.expanduser('~'), '.cache'), 'swinir')
        f = os.path.join(d, 'SwinIR-L_x4_GAN.pth')
        if not (os.path.exists(f) and os.path.getsize(f) > 100e6):
            import urllib.request
            os.makedirs(d, exist_ok=True)
            print('@진행 0 -1 초해상화 모델 받는 중 (처음 한 번 · 136 MB)', flush=True)
            urllib.request.urlretrieve(URL_SW, f + '.tmp')
            os.replace(f + '.tmp', f)
        return ModelLoader().load_from_file(f)
    except Exception as ex:                              # noqa: BLE001
        print('초해상화 큰 모델 못 씀 → Real-ESRGAN (%s)' % (str(ex)[:80] or type(ex).__name__), flush=True)
        return None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--job', required=True)
    a = ap.parse_args()
    J = json.load(open(a.job, encoding='utf-8'))
    import torch
    from PIL import Image
    dev = 'cuda' if torch.cuda.is_available() else 'cpu'
    big = net_best() if (dev == 'cuda' and not J.get('fast')) else None      # 그래픽카드 없으면 너무 느림 → Real-ESRGAN
    half = big is None and dev == 'cuda'
    m = (big if big is not None else net()).to(dev).eval()
    if half:
        m = m.half()
    blk, ovl = BLK, OVL
    if big is not None:
        gb = torch.cuda.get_device_properties(0).total_memory / 1e9
        blk, ovl = (512 if gb >= 10 else 256), 24        # 저사양 (6 GB) = 작은 칸으로
    up = 4
    out_scale = int(J.get('scale') or 2)
    t0, n = time.time(), len(J['files'])
    for fi, (src, dst) in enumerate(J['files']):
        im = np.asarray(Image.open(src).convert('RGB'))
        H, W = im.shape[:2]
        O = np.zeros((H * up, W * up, 3), np.uint8)
        ys = list(range(0, H, blk)); xs = list(range(0, W, blk))
        for bi, y in enumerate(ys):
            for x in xs:
                y0, x0, y1, x1 = max(0, y - ovl), max(0, x - ovl), min(H, y + blk + ovl), min(W, x + blk + ovl)
                t = im[y0:y1, x0:x1].astype(np.float32) / 255.0
                ten = torch.from_numpy(t.transpose(2, 0, 1))[None].to(dev)
                if half:
                    ten = ten.half()
                with torch.no_grad():
                    r = m(ten)[0].float().clamp(0, 1).cpu().numpy().transpose(1, 2, 0)
                r = (r * 255 + 0.5).astype(np.uint8)
                ty, tx = (y - y0) * up, (x - x0) * up
                hh, ww = min(blk, H - y) * up, min(blk, W - x) * up
                O[y * up:y * up + hh, x * up:x * up + ww] = r[ty:ty + hh, tx:tx + ww]
            print('@진행 %.0f -1 위성지도 AI 초해상화 %d / %d' % (100.0 * (fi + (bi + 1) / len(ys)) / n, fi + 1, n), flush=True)
        q = Image.fromarray(O)
        if out_scale != up:
            q = q.resize((W * out_scale, H * out_scale), Image.LANCZOS)
        q.save(dst, quality=90)
    print('위성지도 AI 초해상화 %d장 · %s · %s · %.1f초' % (n, 'SwinIR-L' if big is not None else 'Real-ESRGAN', dev, time.time() - t0), flush=True)
    return 0


if __name__ == '__main__':
    sys.exit(main())
