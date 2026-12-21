# -*- coding: utf-8 -*-
"""다리 자리 땅 그림을 구글 Gemini 이미지 편집으로 채움 (JACK 1221 «위성사진 넣고 교량 지워 줘 했을 때 생성형 AI 는 잘 나오잖아 — 그런 퀄리티로 ·
로컬 AI 로 불가능하면 AI 계정 연동 기능을 추가해서라도») — 계정 (API 키) 연동 · 설정 창 «API 키» 의 Gemini 칸.

1221 견줌 (같은 다리): 로컬 Stable Diffusion 1.5 · SDXL 인페인팅 모두 다리 끝에서 들어오는 도로를 이어 그리거나 엉뚱한 구조물을 만듦 → 바깥 생성형 AI 로.
보내는 것 = 다리 둘레 땅 그림 조각 (256 m 네모 · 1024 화소) 과 «어디를 지울지» 흰 그림 · 글 지시. 받는 것 = 고친 그림 → **지울 자리 안만** 원본에 합침
(밖은 원본 그대로 · 밝기 · 색은 가장자리에서 맞춤). 키 · 그림은 구글 서버로만 감 (generativelanguage.googleapis.com). 키 값은 어디에도 찍지 않는다.

    REST: POST https://generativelanguage.googleapis.com/v1/models/<모델>:generateContent  (머리 x-goog-api-key)
"""
from __future__ import annotations

import base64
import io
import json
import urllib.error
import urllib.request

import numpy as np

MODELS = ('gemini-nano-banana-2.1', 'gemini-3.1-flash-image', 'gemini-2.5-flash-image')      # 앞에서부터 되는 것 (dh.keys.json «gemini_model» 로 바꿀 수 있음)
HOST = 'https://generativelanguage.googleapis.com/'
WIN, STEP = 1024, 768
PROMPT = ('The first image is a top-down aerial orthophoto (north up). The second image is a mask of the same size: WHITE marks an elevated highway bridge '
          '(viaduct) and its shadow that must be removed; BLACK must stay untouched. Edit the first image: completely remove the bridge, its piers, its cars and its shadow '
          'inside the white area, and realistically reconstruct the ground that would be underneath, continuing the surrounding farmland, fields, vegetation, streams, '
          'and any local roads or paths that pass under the bridge (keep those roads continuous, with the same width and lane markings as outside the mask). '
          'Do NOT continue the removed highway itself across the white area. Keep everything in the black area exactly unchanged. Keep the exact same framing, scale, '
          'perspective (strict top-down), lighting and color tone. No text, no borders. Return only the edited image.')


def _post(url, key, body, timeout=180):
    req = urllib.request.Request(url, data=json.dumps(body).encode('utf-8'), headers={'x-goog-api-key': key, 'Content-Type': 'application/json'})
    with urllib.request.urlopen(req, timeout=timeout) as r:
        return json.loads(r.read().decode('utf-8', 'replace'))


def check(key):
    """키가 되는지 (모델 목록을 물어 봄) → '' | 까닭 글"""
    try:
        req = urllib.request.Request(HOST + 'v1/models?pageSize=1', headers={'x-goog-api-key': key})
        with urllib.request.urlopen(req, timeout=20) as r:
            r.read()
        return ''
    except urllib.error.HTTPError as e:
        return 'Gemini 키 확인 안 됨 (서버 응답 %s)' % e.code
    except Exception as e:                               # noqa: BLE001
        return 'Gemini 연결 안 됨 (%s)' % type(e).__name__


def _png(a):
    from PIL import Image
    b = io.BytesIO()
    Image.fromarray(a).save(b, 'PNG')
    return base64.b64encode(b.getvalue()).decode('ascii')


def edit(key, rgb, mask, models=MODELS, prompt=PROMPT):
    """그림 (h, w, 3 RGB) + 지울 자리 (h, w · 255 = 지움) → (고친 그림 (h, w, 3) | None, 쓴 모델 | 까닭)"""
    from PIL import Image
    parts = [{'text': prompt}, {'inline_data': {'mime_type': 'image/png', 'data': _png(rgb)}},
             {'inline_data': {'mime_type': 'image/png', 'data': _png(np.repeat(mask[..., None], 3, 2))}}]
    why = ''
    for m in models:
        for cfg in ({'generationConfig': {'imageConfig': {'aspectRatio': '1:1'}}}, {}):
            try:
                d = _post(HOST + 'v1/models/%s:generateContent' % m, key, dict({'contents': [{'parts': parts}]}, **cfg))
            except urllib.error.HTTPError as e:
                why = '%s · 서버 응답 %s' % (m, e.code)
                if e.code in (401, 403):
                    return None, 'Gemini 키 거절 (%s)' % e.code
                if e.code == 429:
                    return None, 'Gemini 사용 한도 (429)'
                continue                                  # 400 = 그 설정 · 404 = 그 모델 없음 → 다음
            except Exception as e:                       # noqa: BLE001
                return None, 'Gemini 연결 안 됨 (%s)' % type(e).__name__
            for c in d.get('candidates') or []:
                for p in ((c.get('content') or {}).get('parts')) or []:
                    q = p.get('inlineData') or p.get('inline_data')
                    if q and q.get('data'):
                        im = Image.open(io.BytesIO(base64.b64decode(q['data']))).convert('RGB')
                        if im.size != (rgb.shape[1], rgb.shape[0]):
                            im = im.resize((rgb.shape[1], rgb.shape[0]), Image.LANCZOS)
                        return np.asarray(im), m
            why = '%s · 그림을 안 돌려줌' % m
    return None, why or 'Gemini 실패'


def fill(items, key, grow_px, close_px, wide_px, say=lambda s: None, emit=lambda p, s: None, models=None):
    """items = [{file, polys (화소), sc}] → (고친 조각 수, 보낸 조각 수, 쓴 모델) — 실패한 조각은 손대지 않음 (부르는 쪽이 로컬 AI 로)"""
    import cv2
    el = lambda px: cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * int(px) + 1, 2 * int(px) + 1))      # noqa: E731
    n = sent = 0
    used = ''
    left_items = []
    for k, it in enumerate(items):
        im = cv2.imdecode(np.fromfile(it['file'], np.uint8), cv2.IMREAD_COLOR)
        if im is None:
            continue
        H, W = im.shape[:2]
        mask = np.zeros((H, W), np.uint8)
        for p in it['polys']:
            cv2.fillConvexPoly(mask, np.array(p, np.int32), 255)
        mask = cv2.dilate(mask, el(grow_px))
        mask = cv2.morphologyEx(mask, cv2.MORPH_CLOSE, el(close_px))
        mask = cv2.dilate(mask, el(wide_px))
        gray = cv2.cvtColor(im, cv2.COLOR_BGR2GRAY).astype(np.float32)        # 다리 그림자 (둘레보다 훨씬 어두운 띠) 도 같이
        ring = (cv2.dilate(mask, el(30 * it['sc'])) > 0) & (mask == 0)
        if ring.sum() > 500:
            med = float(np.median(gray[ring]))
            dark = ((gray < 0.55 * med) & (cv2.dilate(mask, el(22 * it['sc'])) > 0)).astype(np.uint8) * 255
            dark = cv2.morphologyEx(dark, cv2.MORPH_OPEN, el(2 * it['sc']))
            nl, lab, st, _ = cv2.connectedComponentsWithStats(dark, 8)
            for c in range(1, nl):
                if st[c, cv2.CC_STAT_AREA] > (12 * it['sc']) ** 2 and (mask[lab == c] > 0).any():
                    mask[lab == c] = 255
        left = mask.copy()
        ok_all = True
        wins = [(y, x) for y in range(0, max(1, H - 256), STEP) for x in range(0, max(1, W - 256), STEP)]
        for wi, (y, x) in enumerate(wins):
            y1, x1 = min(H, y + WIN), min(W, x + WIN)
            y0, x0 = max(0, y1 - WIN), max(0, x1 - WIN)
            mk = left[y0:y1, x0:x1]
            if mk.max() == 0:
                continue
            sub = cv2.cvtColor(im[y0:y1, x0:x1], cv2.COLOR_BGR2RGB)
            emit(92.5 + 0.5 * (k + wi / max(1, len(wins))) / max(1, len(items)), 'Gemini 가 다리 자리 땅 그림을 그리는 중 %d / %d' % (k + 1, len(items)))
            r, info = edit(key, sub, mk, models or MODELS)
            sent += 1
            if r is None:
                say('  ⚠ Gemini 채우기 안 됨 (%s)' % info)
                ok_all = False
                if '키 거절' in info or '한도' in info or '연결' in info:
                    return n, sent, used, left_items + items[k:]
                continue
            used = info
            r = cv2.cvtColor(r, cv2.COLOR_RGB2BGR).astype(np.float32)
            # 밝기 · 색을 가장자리 (지울 자리 바로 밖) 에서 원본에 맞춤 — 생성형 편집은 전체 색조가 조금 달라지기도 함
            rg = (cv2.dilate(mk, el(10 * it['sc'])) > 0) & (mk == 0)
            if rg.sum() > 400:
                src = im[y0:y1, x0:x1].astype(np.float32)
                for ch in range(3):
                    a, b = r[..., ch][rg], src[..., ch][rg]
                    r[..., ch] = (r[..., ch] - a.mean()) * min(1.5, max(0.67, (b.std() + 1e-3) / (a.std() + 1e-3))) + b.mean()
            fm = cv2.GaussianBlur(mk, (0, 0), 3).astype(np.float32)[..., None] / 255.0
            im[y0:y1, x0:x1] = np.clip(im[y0:y1, x0:x1].astype(np.float32) * (1 - fm) + r * fm, 0, 255).astype(np.uint8)
            left[y0:y1, x0:x1] = 0
        if ok_all:
            okw, buf = cv2.imencode('.jpg', im, [cv2.IMWRITE_JPEG_QUALITY, 92])
            if okw:
                buf.tofile(it['file']); n += 1
        else:
            left_items.append(it)
    return n, sent, used, left_items
