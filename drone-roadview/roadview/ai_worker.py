"""AI 부대공 인식 작업 — AI 환경(%LOCALAPPDATA%\\DH.Roadview\\ai\\venv)의 python 으로만 돈다 (ai_budae.py 가 부름).

    fetch  : 모델 내려받기 (RV_AI_MODELS\\<모델 이름> 에 파일 그대로 — HF 캐시는 링크를 만들다 D: 에서 권한 오류 · 1126 시험)
    run    : 정사 · 3D 면 · (360 사진) → 부대공 후보 (result_raw.json · 3D 화면 좌표 = 도면좌표 − origin)

차례 (run)
  1. 정사영상(결과물/정사영상.tif + tfw) → 작업 칸(기본 5 cm)으로 줄임 · 3D 면(data/tiles/*.bin) → 같은 칸 DSM (가장 높은 면)
  2. 정사를 겹치게 타일로 → Grounding DINO(글 → 상자) → SAM(상자 → 영역) → CLIP 으로 영역 종류 다시 확인 → 종류별 점수 칸
  2b. (JACK 1214 · 임시점용 영역이 있을 때) 띠 안 빈 칸 = 원본 드론 사진 조각 (--photos · ai_photo.py) 으로 2 m 마다 CLIP 판정
      → 사진이 없는 칸만 정사 2 m 조각으로 판정 · 확신 낮으면 안 채움
  3. 영역 다각형 (보도블록 · 아스팔트 · 콘크리트 · 비포장) · 영역 − 인식된 넓이 = «미확인» 넓이 항목 (사람이 종류를 고름)
  3b. 연석 후보 = 포장 가장자리 (DSM 높이 차 있으면 «높이 차 ○ cm» · 없으면 «경계 · 연석 여부 확인») → 원본 사진 조각으로 연석 보임 / 안 보임
  4. 연석 = 포장 영역 경계를 가로지르는 DSM 단면에서 6~35 cm 턱 → 선 (턱 자리로 옮김 · 위 모서리 높이)
  5. 석축 = DSM 급경사 띠 (56° 넘음 · 높이 ≥ 0.8 m · 길쭉) → 위 · 아래 선 + 높이 (건물 · 나무 · 차 영역은 뺌)
  6. 360 근거 (360 프로젝트가 있으면) = 후보마다 잘 보이는 사진을 골라 평면으로 잘라 CLIP 으로 재질 · 상태
"""
import argparse
import base64
import glob
import io
import json
import math
import os
import re
import sys
import time

T0 = time.time()


def say(pct, label, left=None):
    if left is None:                                  # 남은 초 = 지난 시간 × 남은 몫 (10 % 넘은 뒤)
        left = int((time.time() - T0) * (100 - pct) / pct) if 10 <= pct < 100 else -1
    print('@진행 %.1f %d %s' % (pct, left, label), flush=True)


def log(msg):
    print('%5.0f초 %s' % (time.time() - T0, msg), flush=True)


def model_dir(mid):
    """모델 폴더 (RV_AI_MODELS\\IDEA-Research__grounding-dino-base …) · 없으면 HF 이름 그대로 (캐시)."""
    d = os.path.join(os.environ.get('RV_AI_MODELS', ''), mid.replace('/', '__'))
    return d if os.environ.get('RV_AI_MODELS') and os.path.exists(os.path.join(d, 'config.json')) else mid


def fetch(models):
    from huggingface_hub import snapshot_download
    root = os.environ['RV_AI_MODELS']
    keys = list(models)
    for i, k in enumerate(keys):
        say(100.0 * i / len(keys), '모델 내려받기 · %s' % models[k])
        d = os.path.join(root, models[k].replace('/', '__'))
        snapshot_download(models[k], local_dir=d, allow_patterns=['*.json', '*.safetensors', '*.txt'])
        if not glob.glob(os.path.join(d, '*.safetensors')):          # safetensors 없는 모델만 .bin
            snapshot_download(models[k], local_dir=d, allow_patterns=['pytorch_model.bin'])
    say(100, '모델 준비 끝')


# ---------------------------------------------------------------- 종류
# Grounding DINO 글 (영어 · 위에서 본 정사) → 우리 종류. roof · veg · car · water = 부대공 아님 (연석 · 석축 거짓 걸러내기에만)
DET_PROMPTS = [('paving blocks', 'sidewalk'), ('sidewalk', 'sidewalk'), ('asphalt road', 'asphalt'), ('concrete pavement', 'concrete'),
               ('dirt road', 'unpaved'), ('retaining wall', 'wall'), ('stone wall', 'wall'), ('curb', 'curb'),
               ('parking lot', 'pave'), ('farm road', 'pave'), ('building', 'roof'), ('greenhouse', 'roof'), ('tree', 'veg'), ('grass', 'veg'),
               ('farm field', 'field'), ('car', 'car')]
ROAD_PROMPTS = [('road', 'pave'), ('path', 'pave')]   # 길만 따로 찾는 두 번째 글 (좁은 농로 · 골목)
AREA = ['sidewalk', 'asphalt', 'concrete', 'unpaved']
OTHER = ['wall', 'veg', 'field', 'roof', 'car', 'water']
KEYS = AREA + OTHER                                   # 점수 칸 순서
# CLIP 으로 영역 종류 다시 확인 (위에서 본 그림)
CLIP_TOP = {
    'sidewalk': ['an aerial photo of a sidewalk paved with interlocking paving blocks', 'top view of a brick paver walkway'],
    'asphalt': ['an aerial photo of an asphalt road', 'top view of dark asphalt pavement'],
    'concrete': ['an aerial photo of a concrete pavement', 'top view of a gray cement concrete road'],
    'unpaved': ['an aerial photo of a dirt road', 'top view of a gravel parking area'],
    'wall': ['an aerial photo of a stone retaining wall', 'top view of a masonry retaining wall'],
    'veg': ['an aerial photo of trees', 'top view of grass and bushes'],
    'field': ['an aerial photo of a plowed farm field', 'top view of an agricultural field with crop rows', 'an aerial photo of a snow covered farm field'],
    'roof': ['an aerial photo of a building roof', 'top view of a house roof', 'an aerial photo of a plastic greenhouse'],
    'car': ['an aerial photo of a car', 'top view of parked vehicles'],
    'water': ['an aerial photo of water'],
}
# 360 평면 조각 (옆에서 비스듬히 본 그림) → 재질 · 상태
CLIP_SIDE_MAT = {
    'sidewalk': ['a photo of a sidewalk with interlocking paving blocks'],
    'asphalt': ['a photo of an asphalt road surface'],
    'concrete': ['a photo of a concrete road surface'],
    'unpaved': ['a photo of a dirt road with soil and gravel'],
    'field': ['a photo of a plowed farm field'],
    'veg': ['a photo of grass, bushes and trees'],
}
MAT_NAME = {'sidewalk': '보도블록', 'asphalt': '아스팔트', 'concrete': '콘크리트', 'unpaved': '흙 · 자갈', 'field': '밭', 'veg': '풀 · 나무'}
MIN_CONF = 0.3                                        # 이보다 낮은 후보는 버림 (360 이 아니라고 본 것 등)
NEAR_M = 15.0                                         # 석축은 포장 영역에서 이 거리 안만 (관로는 길 밑 · 밭 한가운데 둑은 뺌)
MAT_EN = {'sidewalk': 'paving block sidewalk', 'asphalt': 'asphalt road', 'concrete': 'concrete pavement', 'unpaved': 'dirt road'}


def _state_table(what):
    return {'양호': ['a close-up photo of a %s in good condition' % what],
            '균열': ['a close-up photo of a cracked %s' % what],
            '파손': ['a close-up photo of a broken %s with potholes and patches' % what]}
CLIP_CURB = {'concrete': ['a photo of a concrete curb along a road'], 'granite': ['a photo of a granite stone curb along a road'],
             'none': ['a photo of a flat road with no curb']}
CURB_MAT = {'concrete': '콘크리트 연석', 'granite': '화강석 연석', 'none': '연석 안 보임'}
CLIP_WALL = {'stone': ['a photo of a stone masonry retaining wall'], 'concrete': ['a photo of a concrete retaining wall'],
             'block': ['a photo of a concrete block retaining wall'], 'slope': ['a photo of a grassy slope with no wall'],
             # 벽 아님 갈래 더함 (JACK 1127 «도랑에 흙더미인데 죄다 석축») — 흙더미 · 흙 둑 · 덤불
             'soil': ['a photo of a dirt mound in a drainage ditch', 'a photo of an earth bank of a ditch'],
             'bush': ['a photo of dry grass and bushes on a bank']}
WALL_MAT = {'stone': '석축 (돌쌓기)', 'concrete': '콘크리트 옹벽', 'block': '블록 옹벽', 'slope': '벽 안 보임 (비탈)',
            'soil': '벽 안 보임 (흙 둑 · 흙더미)', 'bush': '벽 안 보임 (풀 · 덤불)'}
WALL_REAL = ('stone', 'concrete', 'block')


# ---------------------------------------------------------------- 읽기
def read_ortho(project, cell):
    """정사 → (RGB uint8, 유효 bool, x0 왼쪽 끝, y1 위 끝, 원래 칸, 원본 RGBA 그림)."""
    import numpy as np
    from PIL import Image
    Image.MAX_IMAGE_PIXELS = None
    d = os.path.join(project, '결과물')
    im = Image.open(os.path.join(d, '정사영상.tif'))
    w = [float(x) for x in open(os.path.join(d, '정사영상.tfw')).read().split()]
    c0, xc, yc = w[0], w[4], w[5]
    x0, y1 = xc - c0 / 2, yc + c0 / 2
    W = max(1, int(round(im.size[0] * c0 / cell))); H = max(1, int(round(im.size[1] * c0 / cell)))
    rgba = im.convert('RGBA')
    sm = np.asarray(rgba.resize((W, H), Image.BILINEAR))
    return sm[..., :3].copy(), sm[..., 3] > 127, x0, y1, c0, rgba


ZONE_MARGIN = 3.0          # m, 임시점용 영역 둘레 여유 (화면에서 터파기 설정을 조금 넓혀도 보이게 · 결과는 이 안만)
ZONE_CTX = 20.0            # m, 정사를 잘라 읽는 둘레 (타일 그림이 주변을 보고 판단하게)


def zone_crop(path, rgb, valid, x0, y1, cell):
    """임시점용 영역 (json · 도면 좌표 다각형들) → 정사를 영역 + 20 m 로 자름 · 영역 + 3 m 칸 → (rgb, valid, x0, y1, zone bool, core bool).
    core = 여유 없는 임시점용 영역 그대로 (미확인 구간 · 연석 후보는 이 안만 — JACK 1214)."""
    import cv2
    import numpy as np
    polys = [p for p in json.load(open(path, encoding='utf-8')).get('polys', []) if isinstance(p, list) and len(p) >= 3]
    if not polys:
        raise RuntimeError('임시점용 영역 없음 → 관로를 먼저 불러오기')
    E = np.array([q[0] for p in polys for q in p], float); N = np.array([q[1] for p in polys for q in p], float)
    H, W = valid.shape
    c_lo = max(0, int(np.floor((E.min() - ZONE_CTX - x0) / cell))); c_hi = min(W, int(np.ceil((E.max() + ZONE_CTX - x0) / cell)))
    r_lo = max(0, int(np.floor((y1 - N.max() - ZONE_CTX) / cell))); r_hi = min(H, int(np.ceil((y1 - N.min() + ZONE_CTX) / cell)))
    if c_hi <= c_lo or r_hi <= r_lo:
        raise RuntimeError('임시점용 영역이 정사영상 밖 → 관로 자리 확인')
    rgb, valid = rgb[r_lo:r_hi, c_lo:c_hi].copy(), valid[r_lo:r_hi, c_lo:c_hi].copy()
    x0, y1 = x0 + c_lo * cell, y1 - r_lo * cell
    m = np.zeros(valid.shape, np.uint8)
    for p in polys:
        px = np.array([[(q[0] - x0) / cell, (y1 - q[1]) / cell] for q in p], np.float32)
        cv2.fillPoly(m, [np.round(px).astype(np.int32)], 1)
    zone = cv2.distanceTransform(1 - m, cv2.DIST_L2, 5) * cell <= ZONE_MARGIN
    if not (zone & valid).any():
        raise RuntimeError('임시점용 영역에 정사영상 없음 → 관로 자리 확인')
    log('임시점용 영역 %d 조각 · %.0f m² (+ 여유 %.0f m = %.0f m²) · 정사 %d×%d 로 자름' % (
        len(polys), float(m.sum()) * cell ** 2, ZONE_MARGIN, float(zone.sum()) * cell ** 2, valid.shape[1], valid.shape[0]))
    return rgb, valid, x0, y1, zone, m.astype(bool)


def poly_mask(polys, x0, y1, cell, shape):
    """도면 좌표 다각형들 → 작업 칸 bool (JACK 1214 · 사람이 이미 고른 넓이 = 미확인에서 뺌)."""
    import cv2
    import numpy as np
    m = np.zeros(shape, np.uint8)
    for p in polys or []:
        if isinstance(p, list) and len(p) >= 3:
            px = np.array([[(q[0] - x0) / cell, (y1 - q[1]) / cell] for q in p], np.float32)
            cv2.fillPoly(m, [np.round(px).astype(np.int32)], 1)
    return m.astype(bool)


def read_grid(path, x0, y1, cell, shape):
    """높이 GeoTIFF (+ tfw) → 작업 칸에 가장 가까운 값 (빈칸 NaN) · (칸, 원래 칸 크기) · 없으면 None."""
    import numpy as np
    from PIL import Image
    if not os.path.exists(path) or not os.path.exists(path[:-4] + '.tfw'):
        return None
    Image.MAX_IMAGE_PIXELS = None
    A = np.asarray(Image.open(path), np.float32)
    w = [float(x) for x in open(path[:-4] + '.tfw').read().split()]
    gc, gxc, gyc = w[0], w[4], w[5]
    H, W = shape
    xs = x0 + (np.arange(W) + 0.5) * cell; ys = y1 - (np.arange(H) + 0.5) * cell
    cc = np.round((xs - gxc) / gc).astype(int); rr = np.round((gyc - ys) / gc).astype(int)
    okc = (cc >= 0) & (cc < A.shape[1]); okr = (rr >= 0) & (rr < A.shape[0])
    Z = np.full((H, W), np.nan, np.float32)
    Z[np.ix_(okr, okc)] = A[np.ix_(rr[okr], cc[okc])]
    Z[Z <= -9998] = np.nan
    return Z, gc


def mesh_dsm(project, origin, x0, y1, cell, shape):
    """3D 면 조각(data/tiles/*.bin · 화면 좌표) → 작업 칸 DSM (화면 z · 칸마다 가장 높은 면) · 없으면 data/지면.tif."""
    import numpy as np
    H, W = shape
    dsm = np.full(H * W, -np.inf, np.float32)
    mj = os.path.join(project, 'data', 'mesh.json')
    n_tri = 0
    if os.path.exists(mj):
        meta = json.load(open(mj, encoding='utf-8'))
        o = meta.get('origin') or origin
        dz = np.array([o[0] - origin[0], o[1] - origin[1], o[2] - origin[2]], np.float32)   # 면 원점이 다르면 맞춤
        gx0, gy1 = x0 - origin[0], y1 - origin[1]
        for t in meta.get('tiles', []):
            nv = int(t['verts'])
            P = np.fromfile(os.path.join(project, 'data', t['bin']), np.float32, nv * 3).reshape(-1, 3, 3) + dz
            n_tri += len(P)
            L = np.max(np.linalg.norm(P - np.roll(P, 1, 1), axis=2), 1)
            ns = np.clip(np.ceil(L / (0.5 * cell)), 1, 40).astype(int)
            for n in np.unique(ns):
                T = P[ns == n]
                ij = np.array([(i, j) for i in range(n + 1) for j in range(n + 1 - i)], np.float32) / n
                b = np.c_[ij, 1 - ij.sum(1)]                                     # 무게 (k, 3)
                for s in range(0, len(T), 200000):
                    pts = np.einsum('kv,tvd->tkd', b, T[s:s + 200000]).reshape(-1, 3)
                    c = ((pts[:, 0] - gx0) / cell).astype(np.int64); r = ((gy1 - pts[:, 1]) / cell).astype(np.int64)
                    ok = (c >= 0) & (c < W) & (r >= 0) & (r < H)
                    np.maximum.at(dsm, r[ok] * W + c[ok], pts[ok, 2])
    dsm = dsm.reshape(H, W)
    dsm[~np.isfinite(dsm)] = np.nan
    src = '3D 면 %d 세모' % n_tri
    if n_tri == 0:                                   # 3D 면 없음 → 지면 (0.25~0.5 m · 연석은 못 찾음)
        g = read_grid(os.path.join(project, 'data', '지면.tif'), x0, y1, cell, shape)
        if g is not None:
            dsm = g[0] - origin[2]
            src = '지면.tif %.2f m (연석 턱은 못 봄)' % g[1]
    # 작은 빈칸 메움 (3번 · 이웃 평균)
    filled = np.isfinite(dsm)
    for _ in range(3):
        z = np.nan_to_num(dsm); acc = np.zeros_like(dsm); cnt = np.zeros_like(dsm)
        for dy in (-1, 0, 1):
            for dx in (-1, 0, 1):
                m = np.roll(np.roll(filled, dy, 0), dx, 1)
                acc += np.roll(np.roll(z, dy, 0), dx, 1) * m; cnt += m
        new = ~filled & (cnt > 2)
        if not new.any():
            break
        dsm[new] = acc[new] / cnt[new]; filled |= new
    return dsm, src


# ---------------------------------------------------------------- 모델
class Models:
    def __init__(self, ids):
        import torch
        from transformers import (AutoModelForZeroShotObjectDetection, AutoProcessor, CLIPModel, CLIPProcessor, SamModel,
                                  SamProcessor)
        self.torch = torch
        self.dev = 'cuda' if torch.cuda.is_available() else 'cpu'
        det, sam, clip = model_dir(ids['det']), model_dir(ids['sam']), model_dir(ids['clip'])
        self.det_p = AutoProcessor.from_pretrained(det)
        self.det = AutoModelForZeroShotObjectDetection.from_pretrained(det).to(self.dev).eval()
        self.sam_p = SamProcessor.from_pretrained(sam)
        self.sam = SamModel.from_pretrained(sam).to(self.dev).eval()
        self.clip_p = CLIPProcessor.from_pretrained(clip)
        self.clip = CLIPModel.from_pretrained(clip).to(self.dev).eval()
        self._txt = {}

    def detect(self, img, prompts, box_thr=0.22, text_thr=0.2):
        """그림(PIL) → [(상자 x0 y0 x1 y1, 점수, 글)]."""
        torch = self.torch
        text = ' . '.join(p for p, _ in prompts) + ' .'
        inp = self.det_p(images=img, text=text, return_tensors='pt').to(self.dev)
        with torch.no_grad():
            out = self.det(**inp)
        kw = dict(text_threshold=text_thr, target_sizes=[img.size[::-1]])
        try:
            r = self.det_p.post_process_grounded_object_detection(out, inp.input_ids, threshold=box_thr, **kw)[0]
        except TypeError:                                 # 옛 transformers (box_threshold)
            r = self.det_p.post_process_grounded_object_detection(out, inp.input_ids, box_threshold=box_thr, **kw)[0]
        labels = r.get('text_labels', r.get('labels'))
        return [(b.tolist(), float(s), str(l)) for b, s, l in zip(r['boxes'], r['scores'], labels)]

    def segment(self, img, boxes):
        """상자들 → 영역 (n, H, W) bool · SAM 점수."""
        torch = self.torch
        import numpy as np
        if not boxes:
            return np.zeros((0, img.size[1], img.size[0]), bool), []
        inp = self.sam_p(img, input_boxes=[boxes], return_tensors='pt').to(self.dev)
        with torch.no_grad():
            out = self.sam(**inp, multimask_output=False)
        m = self.sam_p.image_processor.post_process_masks(out.pred_masks.cpu(), inp['original_sizes'].cpu(),
                                                          inp['reshaped_input_sizes'].cpu())[0]
        return m[:, 0].numpy().astype(bool), out.iou_scores[0, :, 0].float().cpu().tolist()

    def segment_points(self, img, pts, batch=48):
        """점마다 SAM 영역 (점 하나 → 세 후보 중 점수 가장 높은 것) → [(영역 bool, 점수)]. 그림 특징은 한 번만."""
        torch = self.torch
        inp = self.sam_p(img, return_tensors='pt').to(self.dev)
        with torch.no_grad():
            emb = self.sam.get_image_embeddings(inp['pixel_values'])
        out = []
        for s in range(0, len(pts), batch):
            pi = self.sam_p(img, input_points=[[[list(map(float, p))] for p in pts[s:s + batch]]], return_tensors='pt').to(self.dev)
            with torch.no_grad():
                o = self.sam(image_embeddings=emb, input_points=pi['input_points'], multimask_output=True)
            m = self.sam_p.image_processor.post_process_masks(o.pred_masks.cpu(), pi['original_sizes'].cpu(),
                                                              pi['reshaped_input_sizes'].cpu())[0]           # (n, 3, H, W)
            sc = o.iou_scores[0].float().cpu()                                                                    # (n, 3)
            k = sc.argmax(1)
            for i in range(len(k)):
                out.append((m[i, k[i]].numpy().astype(bool), float(sc[i, k[i]])))
        return out

    def text_feats(self, table):
        """{종류: [글…]} → (열쇠 목록, 정규화된 글 특징 평균 (k, d))."""
        key = json.dumps(table, sort_keys=True)
        if key not in self._txt:
            torch = self.torch
            ks = list(table)
            feats = []
            for k in ks:
                inp = self.clip_p(text=table[k], return_tensors='pt', padding=True).to(self.dev)
                with torch.no_grad():
                    f = self.clip.get_text_features(**inp)
                f = f / f.norm(dim=-1, keepdim=True)
                f = f.mean(0)
                feats.append(f / f.norm())
            self._txt[key] = (ks, torch.stack(feats))
        return self._txt[key]

    def classify(self, imgs, table):
        """그림들 → [{종류: 확률}] (CLIP 영점 분류 · 그림은 네모로 채워 넣음)."""
        torch = self.torch
        if not imgs:
            return []
        ks, T = self.text_feats(table)
        res = []
        for s in range(0, len(imgs), 32):
            inp = self.clip_p(images=[_square(i) for i in imgs[s:s + 32]], return_tensors='pt').to(self.dev)
            with torch.no_grad():
                f = self.clip.get_image_features(**inp)
            f = f / f.norm(dim=-1, keepdim=True)
            p = (100.0 * f @ T.T).softmax(-1).float().cpu().numpy()
            res += [dict(zip(ks, map(float, row))) for row in p]
        return res


def _square(im):
    from PIL import Image
    w, h = im.size
    if w == h:
        return im
    s = max(w, h)
    bg = Image.new('RGB', (s, s), (124, 116, 104))
    bg.paste(im, ((s - w) // 2, (s - h) // 2))
    return bg


# ---------------------------------------------------------------- 2. 영역
def segment_ortho(M, rgb, valid, cell, tile=800, overlap=200, dbg=None, zone=None):
    """타일마다 상자 → 영역 → CLIP 확인 → (종류 칸, 신뢰도 칸) + 연석 · 석축 AI 칸.
    겹치면 큰 영역 먼저 칠하고 작은 영역이 위에 덮음 (1126 시험: 타일 전체 «밭» 영역이 길가 마당 «콘크리트» 를 덮었음).
    zone (bool 칸 · 임시점용 + 여유) = 그 영역에 걸친 타일만 봄 · 보충 점도 그 안만 (타일 그림은 통째 = 둘레를 보고 판단 · JACK 1127)."""
    import numpy as np
    from PIL import Image
    H, W = valid.shape
    acc = []                                              # (넓이, 종류 번호, 신뢰도, r, c, 조각 bool)
    cov = np.zeros((H, W), bool)                          # 어느 영역이든 칠한 곳 (보충 단계가 빈 곳 찾기)

    def paint(r0, c0, m, j, conf):
        ys, xs = np.nonzero(m)
        a, b, c, d = ys.min(), ys.max() + 1, xs.min(), xs.max() + 1
        acc.append((int(m.sum()), j, float(conf), r0 + a, c0 + c, m[a:b, c:d].copy()))
        cov[r0 + a:r0 + b, c0 + c:c0 + d] |= m[a:b, c:d]
    curb_ai = np.zeros((H, W), bool)
    wall_ai = np.zeros((H, W), np.float16)
    step = tile - overlap
    tiles = [(r, c) for r in range(0, max(1, H - overlap), step) for c in range(0, max(1, W - overlap), step)]
    nmask = 0
    for ti, (r0, c0) in enumerate(tiles):
        say(10 + 30.0 * ti / len(tiles), '영역 찾기 · 타일 %d / %d' % (ti + 1, len(tiles)))
        r1, c1 = min(H, r0 + tile), min(W, c0 + tile)
        if valid[r0:r1, c0:c1].mean() < 0.05 or (zone is not None and not zone[r0:r1, c0:c1].any()):
            continue
        sub = rgb[r0:r1, c0:c1].copy()
        sub[~valid[r0:r1, c0:c1]] = (124, 116, 104)
        img = Image.fromarray(sub)
        vt = int(valid[r0:r1, c0:c1].sum())
        dets = M.detect(img, DET_PROMPTS)
        # 길만 따로 한 번 더 (글이 많으면 좁은 농로 상자가 밀림 · 394장 시험) — 종류는 CLIP 이 포장 갈래 안에서 고름
        dets += [(b, s, 'road-only %s' % lab) for b, s, lab in M.detect(img, ROAD_PROMPTS, box_thr=0.2)]
        if not dets:
            continue
        masks, ious = M.segment(img, [d[0] for d in dets])
        crops, idx = [], []
        for k, ((b, s, lab), m) in enumerate(zip(dets, masks)):
            cls = _det_class(lab)
            m &= valid[r0:r1, c0:c1]
            if m.sum() < 200:                             # 0.5 m² 아래 (5 cm 칸)
                continue
            if cls == 'curb':                             # 연석 상자 = 근거만 (선은 DSM 으로)
                curb_ai[r0:r1, c0:c1] |= m
                continue
            crops.append(m); idx.append((k, cls, s, m, b, lab))
        probs = _mask_probs(M, sub, crops, cell)
        for (k, cls, s, m, b, lab), p in zip(idx, probs):
            if cls == 'wall':                             # 석축은 위에서 잘 안 보임 → 글 상자만 근거 칸에 (영역 경쟁에선 뺌)
                wr = wall_ai[r0:r1, c0:c1]
                np.maximum(wr, np.where(m, s, 0).astype(np.float16), out=wr)
            # 종류 = CLIP 확률 × 글 상자 갈래 무게 (같은 종류 1 · 같은 갈래 0.5 · 포장 갈래 상자에서만 «포장 아님» 0.25)
            #   포장 종류(보도 · 아스팔트 · 콘크리트 · 비포장)는 글 상자가 포장 갈래(도로 · 보도 · 주차장 …)일 때만 —
            #   1126 시험: 눈 덮인 밭 · 비닐하우스를 CLIP 이 «흙 · 자갈» 로 크게 봄 → 갈래가 다르면 포장 종류로 안 바꿈
            road = cls in AREA or cls == 'pave'
            pa = sum(p[kk] for kk in AREA)
            why = ''
            if road and pa >= 0.4:                        # 글 상자도 포장 · CLIP 도 포장 쪽 → 포장 종류 안에서만 고름 (마당: 차 · 지붕 섞여도)
                q = {kk: p[kk] * (1.0 if kk == cls or cls == 'pave' else 0.5) for kk in AREA}
                best = max(q, key=q.get)
                pb = p[best] / pa
                if m.sum() > 0.5 * vt:                    # 타일 절반 넘는 포장 = 타일 통째 영역 (394장 시험: 네모 조각) → 버림
                    why = '타일 통째'
            else:
                q = {kk: v * (1.0 if kk == cls else 0.5) for kk, v in p.items() if kk not in AREA and kk != 'wall'}
                best = max(q, key=q.get)
                pb = p[best]
                if pb < 0.5:                              # CLIP 도 확신 없음 → 안 칠함
                    why = '확신 낮음'
            if why:
                if dbg is not None:
                    dbg.append((r0, c0, b, lab + ' (버림 · %s)' % why, best, round(pb, 2), {kk: round(v, 2) for kk, v in p.items() if v > 0.05}))
                continue
            conf = min(1.0, 0.5 * s + 0.5 * pb * min(1.0, pa / 0.6 if best in AREA else 1.0) + (0.1 if best == cls else 0))
            paint(r0, c0, m, KEYS.index(best), conf)
            nmask += 1
            if dbg is not None:
                dbg.append((r0, c0, b, lab, best, round(conf, 2), {kk: round(v, 2) for kk, v in p.items() if v > 0.05}))
    # 보충: 글 상자가 못 덮은 곳 (1126 시험: 길가 마당 · 교차 도로) = SAM 점 격자 (2.5 m) → CLIP (더 엄하게)
    for ti, (r0, c0) in enumerate(tiles):
        say(40 + 15.0 * ti / len(tiles), '빈 곳 보충 · 타일 %d / %d' % (ti + 1, len(tiles)))
        r1, c1 = min(H, r0 + tile), min(W, c0 + tile)
        un = valid[r0:r1, c0:c1] & ~cov[r0:r1, c0:c1]
        if zone is not None:
            un &= zone[r0:r1, c0:c1]
        if un.mean() < 0.03:
            continue
        g = 50
        pts = [(x, y) for y in range(g // 2, r1 - r0, g) for x in range(g // 2, c1 - c0, g) if un[y, x]][:240]
        if not pts:
            continue
        sub = rgb[r0:r1, c0:c1].copy()
        sub[~valid[r0:r1, c0:c1]] = (124, 116, 104)
        img = Image.fromarray(sub)
        got = []
        for m, iou in sorted(M.segment_points(img, pts), key=lambda x: -x[1]):
            m &= valid[r0:r1, c0:c1]
            a = int(m.sum())
            if iou < 0.8 or a < 800 or (m & un).sum() < 0.5 * a:
                continue
            if any((m & q).sum() > 0.6 * min(a, int(q.sum())) for q in got):
                continue
            got.append(m)
        for m, p in zip(got, _mask_probs(M, sub, got, cell)):
            q = {k: v for k, v in p.items() if k != 'wall'}
            best = max(q, key=q.get)
            if p[best] < (0.7 if best in AREA else 0.6) or (best in AREA and m.sum() > 0.5 * un.size):
                if dbg is not None:
                    ys, xs = np.nonzero(m)
                    dbg.append((r0, c0, [int(xs.min()), int(ys.min()), int(xs.max()), int(ys.max())], 'sam-point-버림', best,
                                round(p[best], 2), {kk: round(v, 2) for kk, v in p.items() if v > 0.05}))
                continue
            if (m & un).any():
                paint(r0, c0, m & un, KEYS.index(best), 0.8 * p[best])
            nmask += 1
            if dbg is not None:
                ys, xs = np.nonzero(m)
                dbg.append((r0, c0, [int(xs.min()), int(ys.min()), int(xs.max()), int(ys.max())], 'sam-point', best, round(0.8 * p[best], 2),
                            {kk: round(v, 2) for kk, v in p.items() if v > 0.05}))
    lab = np.full((H, W), -1, np.int16)
    mx = np.zeros((H, W), np.float32)
    for area, j, conf, r, c, m in sorted(acc, key=lambda x: -x[0]):    # 큰 것 먼저 → 작은 것이 위에
        h, w = m.shape
        lab[r:r + h, c:c + w][m] = j
        mx[r:r + h, c:c + w][m] = conf
    return lab, mx, curb_ai, wall_ai, nmask, len(tiles)


def _mask_probs(M, sub, masks, cell, big_m2=60.0, car_m2=25.0):
    """영역마다 CLIP 확률 — 가린 바깥 그림 + (넓은 영역은) 안쪽 정사각 조각 셋까지 평균.
    1126 시험: 차 한 대가 선 마당 전체를 CLIP 이 «차» 0.85 로 봄 → 안쪽 조각 (바닥 결만) 을 함께 보고 · 25 m² 넘으면 «차» 아님."""
    import cv2
    import numpy as np
    from PIL import Image
    imgs, own = [], []
    for i, m in enumerate(masks):
        ys, xs = np.nonzero(m)
        a, b, c, d = ys.min(), ys.max() + 1, xs.min(), xs.max() + 1
        cr = sub[a:b, c:d].copy(); cr[~m[a:b, c:d]] = (124, 116, 104)
        imgs.append(Image.fromarray(cr)); own.append(i)
        if m.sum() * cell * cell >= big_m2:
            # 타일 끝 바깥은 영역 아님 (0 으로 둘러 거리 셈 — 안 두르면 끝에서 조각이 밖으로 나가 빈 그림)
            dt = cv2.distanceTransform(np.pad(m.astype(np.uint8), 1), cv2.DIST_L2, 5)[1:-1, 1:-1]
            for _ in range(3):
                r, cc = np.unravel_index(int(dt.argmax()), dt.shape)
                h = int(min(dt[r, cc] * 0.7, 3.0 / cell))     # 반 변 ≤ 3 m · 영역 안에 다 들어감 (정사각 구석까지)
                if h * cell < 1.0:
                    break
                imgs.append(Image.fromarray(sub[max(0, r - h):r + h, max(0, cc - h):cc + h].copy())); own.append(i)
                dt[max(0, r - 2 * h):r + 2 * h, max(0, cc - 2 * h):cc + 2 * h] = 0
    ps = M.classify(imgs, CLIP_TOP)
    out = []
    for i, m in enumerate(masks):
        mine = [p for p, o in zip(ps, own) if o == i]
        p = {k: sum(q[k] for q in mine) / len(mine) for k in mine[0]}
        if m.sum() * cell * cell > car_m2 and p.get('car', 0) > 0:      # 차보다 큰 영역은 차가 아님 → 나머지로 다시 나눔
            p['car'] = 0.0
            t = sum(p.values()) or 1.0
            p = {k: v / t for k, v in p.items()}
        out.append(p)
    return out


def _det_class(lab):
    lab = lab.lower()
    if lab.startswith('road-only'):
        return 'pave'
    for p, c in DET_PROMPTS:
        if p in lab:
            return c
    for p, c in DET_PROMPTS:
        if any(w in lab for w in p.split()):
            return c
    return 'veg'


def label_map(lab0, mx, valid, cell, thr=0.2):
    """칠한 종류 칸 → 종류 번호 칸 (-1 = 없음) · 작은 구멍 · 작은 조각 정리."""
    import cv2
    import numpy as np
    lab = np.where((mx >= thr) & valid, lab0, -1).astype(np.int16)
    k = max(1, int(round(0.3 / cell)))
    ker = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * k + 1, 2 * k + 1))
    out = np.full_like(lab, -1)
    for j in range(len(KEYS)):
        m = (lab == j).astype(np.uint8)
        if not m.any():
            continue
        m = cv2.morphologyEx(cv2.morphologyEx(m, cv2.MORPH_OPEN, ker), cv2.MORPH_CLOSE, ker)
        n, cc, st, _ = cv2.connectedComponentsWithStats(m, connectivity=8)
        keep = np.zeros(n, bool); keep[1:] = st[1:, cv2.CC_STAT_AREA] * cell * cell >= 2.0
        out[keep[cc] & (out < 0)] = j
    return out, mx


# ---------------------------------------------------------------- 3. 영역 다각형
def area_features(lab, mx, dsm, x0, y1, cell, origin):
    import cv2
    import numpy as np
    feats = []
    gx0, gy1 = x0 - origin[0], y1 - origin[1]
    # 거칠기 = 3D 면 높이에서 0.4 m 흐린 면을 뺀 값 (포장은 매끈 · 갈아엎은 밭은 고랑) — 안쪽(가장자리 0.5 m 뺌) 중앙값
    Z = np.nan_to_num(dsm, nan=float(np.nanmedian(dsm)) if np.isfinite(dsm).any() else 0.0).astype(np.float32)
    hp = np.abs(Z - cv2.GaussianBlur(Z, (0, 0), 0.4 / cell))
    ek = np.ones((2 * int(0.5 / cell) + 1,) * 2, np.uint8)
    for cls in AREA:
        j = KEYS.index(cls)
        m = (lab == j).astype(np.uint8)
        if not m.any():
            continue
        cs, hier = cv2.findContours(m, cv2.RETR_CCOMP, cv2.CHAIN_APPROX_NONE)
        for i, c in enumerate(cs):
            if hier[0][i][3] >= 0:                        # 구멍은 바깥 다각형 넓이에서 뺌
                continue
            outer = cv2.contourArea(c)
            holes = sum(cv2.contourArea(cs[h]) for h in range(len(cs)) if hier[0][h][3] == i)
            area = (outer - holes) * cell * cell
            if area < 2.0:
                continue
            ap = cv2.approxPolyDP(c, max(1.0, 0.15 / cell), True)[:, 0, :].astype(float)
            if len(ap) < 3:
                continue
            reg = np.zeros_like(m); cv2.drawContours(reg, cs, i, 1, -1)
            conf = float(mx[reg.astype(bool)].mean())
            inn = cv2.erode(reg, ek).astype(bool)
            rough = float(np.median(hp[inn if inn.sum() > 50 else reg.astype(bool)]))
            pts = _px_to_xyz(ap, dsm, gx0, gy1, cell)
            log('  %s %.0f m² · 신뢰도 %.2f · 거칠기 %.1f cm' % (cls, area, conf, 100 * rough))
            feats.append({'cls': cls, 'kind': 'area', 'pts': pts, 'height': None, 'conf': round(conf, 2), 'src': ['ortho', 'dsm'],
                          'attrs': {'state': '모름', 'material': MAT_NAME[cls], 'photo': None, 'area': round(area, 1)},
                          'status': 'ai', 'note': '', '_px': ap, '_rough': rough})
    return feats


def area_filter(feats, shape, cell, gap_m=3.0, thick_m=6.0, rough_m=0.025):
    """포장 영역 거르기 (394장 시험):
      거칠기 > 2.5 cm = 나무 · 덤불 · 가장자리 찌꺼기 (포장은 0.2~0.9 cm 로 잼)
      다른 포장과 3 m 넘게 떨어진 외딴 덩어리 + 뭉툭함 (두께 = 넓이 ÷ 둘레 절반 > 6 m) = 눈 덮인 밭 · 지붕
      (길 · 길가 마당은 길에 붙어 있고 · 농로는 가늘어서 남음). 버린 것 수를 돌려줌."""
    import cv2
    import numpy as np
    H, W = shape
    ids = np.zeros((H, W), np.int32)
    for i, f in enumerate(feats):
        cv2.fillPoly(ids, [np.round(f['_px']).astype(np.int32)], i + 1)
    k = int(round(gap_m / 2 / cell))
    n, cc = cv2.connectedComponents(cv2.dilate((ids > 0).astype(np.uint8), np.ones((2 * k + 1,) * 2, np.uint8)), connectivity=8)
    comp = np.zeros(len(feats), int)
    for i in range(len(feats)):
        ys, xs = np.nonzero(ids == i + 1)
        comp[i] = np.bincount(cc[ys, xs]).argmax() if len(ys) else -1
    out, drop = [], 0
    for i, f in enumerate(feats):
        per = cv2.arcLength(np.round(f['_px']).astype(np.float32)[:, None, :], True) * cell
        thick = f['attrs']['area'] / max(per / 2, 1e-6)
        alone = (comp == comp[i]).sum() == 1
        long_ = per / 2 >= 6.0 * thick                    # 길쭉함 (길이 ÷ 두께 ≥ 6 = 길) — 2차로 길은 두께 ≈ 폭 6~7 m (394장 시험)
        if f.get('_rough', 0) > rough_m or (alone and thick > thick_m and not long_):
            drop += 1
            log('  버림 %s %.0f m² · 거칠기 %.1f cm · 두께 %.1f m · %s' % (f['cls'], f['attrs']['area'], 100 * f.get('_rough', 0), thick,
                                                                 '외딴' if alone else '붙음'))
            continue
        out.append(f)
    return out, drop


# ---------------------------------------------------------------- 3b. 조각 판정 (JACK 1214)
def patch_fill(M, rgb, valid, lab, mx, core, dsm, cell, size_m=2.0, ctx_m=4.0, rough_m=0.025, skip=None):
    """임시점용 띠 안에서 포장 종류가 안 정해진 칸 → 2 m 조각마다 CLIP 으로 직접 판정해 채움 (lab · mx 를 고침).
    덩어리 찾기 (글 상자 → SAM) 에 기대지 않음 — 1214 실측: 아스팔트가 타일 끝에서 잘리고 옆 타일에선 상자가 안 잡혔음.
    판정 그림 = 조각 둘레 4 m (CLIP 이 결을 보게) · 확신이 낮으면 안 채움 (→ 미확인으로 남음).
    문턱: 포장 갈래 합 ≥ 0.6 · 고른 종류 ≥ 0.5 (옆에 같은 종류 포장이 붙어 있으면 0.5 · 0.4) · 거칠기 > 2.5 cm (나무) 는 안 봄 ·
    비포장은 이미 찾은 비포장 옆만 (맨흙 둑과 헷갈림).
    → (채운 넓이 m², 판정한 조각 수, 종류별 채운 조각 수)."""
    import cv2
    import numpy as np
    from PIL import Image
    H, W = lab.shape
    s = max(4, int(round(size_m / cell)))
    hc = int(round(ctx_m / cell / 2))
    ids = [KEYS.index(k) for k in AREA]
    paved = np.isin(lab, ids)
    need = core & valid & ~paved
    if skip is not None:                                  # 원본 사진이 «포장 아님» 으로 확신한 칸 (JACK 1214 · 더 선명한 쪽 판단 우선)
        need &= ~skip
    if not need.any():
        return 0.0, 0, {}
    Z = np.nan_to_num(dsm, nan=float(np.nanmedian(dsm)) if np.isfinite(dsm).any() else 0.0).astype(np.float32)
    hp = np.abs(Z - cv2.GaussianBlur(Z, (0, 0), 0.4 / cell))
    cand, imgs = [], []
    for r in range(0, H, s):
        for c in range(0, W, s):
            blk = need[r:r + s, c:c + s]
            if blk.mean() < 0.2:
                continue
            vb = valid[r:r + s, c:c + s]
            if float(np.median(hp[r:r + s, c:c + s][vb])) > rough_m:
                continue
            cr, cc = r + s // 2, c + s // 2
            a, b, e, f = max(0, cr - hc), min(H, cr + hc), max(0, cc - hc), min(W, cc + hc)
            sub = rgb[a:b, e:f].copy()
            sub[~valid[a:b, e:f]] = (124, 116, 104)
            cand.append((r, c))
            imgs.append(Image.fromarray(sub))
    probs = M.classify(imgs, CLIP_TOP)
    got, stat = 0, {}
    lab0 = lab.copy()                                     # 옆 판정은 원래 칸 기준 (채운 조각이 줄줄이 번지지 않게)
    for (r, c), p in zip(cand, probs):
        pa = sum(p[k] for k in AREA)
        best = max(AREA, key=lambda k: p[k])
        j = KEYS.index(best)
        a, b, e, f = max(0, r - s), min(H, r + 2 * s), max(0, c - s), min(W, c + 2 * s)
        side = bool((lab0[a:b, e:f] == j).any())
        if not ((pa >= 0.6 and p[best] >= 0.5) or (side and pa >= 0.5 and p[best] >= 0.4)):
            continue
        if best == 'unpaved' and not side:                # 흙 · 자갈은 맨흙 둑 · 마른 풀과 헷갈림 (1214 시험: 도랑 둑) → 이미 찾은 비포장 옆만 넓힘
            continue
        blk = need[r:r + s, c:c + s]
        lab[r:r + s, c:c + s][blk] = j
        mx[r:r + s, c:c + s][blk] = 0.8 * p[best]
        got += int(blk.sum())
        stat[best] = stat.get(best, 0) + 1
    return got * cell * cell, len(cand), stat


# ---------------------------------------------------------------- 3a. 원본 사진 조각 (JACK 1214 «원본 드론 사진으로 판단»)
# 조각 = ai_photo.py (프로그램 쪽) 가 원본 사진을 땅 네모 (북쪽 위 · 칸 3 cm) 로 펴서 자른 그림 · patches.json = 자리마다 (e0, n1) · 사진 이름 · 숙인 정도
CLIP_CURB_PH = {k: CLIP_CURB[k] + [{'concrete': 'an aerial photo of a concrete curb along the edge of an asphalt road',
                                    'granite': 'an aerial photo of a granite curb stone along a road',
                                    'none': 'an aerial photo of an asphalt road edge next to grass with no curb'}[k]] for k in CLIP_CURB}


class Patches:
    def __init__(self, path):
        import numpy as np
        d = json.load(open(path, encoding='utf-8'))
        self.dir = os.path.dirname(path)
        self.cell = float(d['cell'])
        self.size = float(d['size_m'])
        self.items = [it for it in d.get('items', []) if it.get('files')]
        self.xy = np.array([[it['E'], it['N']] for it in self.items]) if self.items else np.zeros((0, 2))
        self.info = {k: d.get(k) for k in ('gsd_med', 'n_photos', 'pitch', 'warn', 'dir')}
        self._img = {}

    def _get(self, f):
        import numpy as np
        from PIL import Image
        if f not in self._img:
            if len(self._img) > 64:
                self._img.pop(next(iter(self._img)))
            self._img[f] = np.asarray(Image.open(os.path.join(self.dir, f)).convert('RGB'))
        return self._img[f]

    def crop(self, E, N, half, kind='best'):
        """땅 자리 (E, N) 둘레 ±half m → (RGB 그림, 사진 이름) · 그 자리를 덮는 조각이 없거나 사진 밖 (검은 칸) 이 많으면 None.
        kind 'obl' = 비스듬한 사진이 있으면 그것 (없으면 가장 좋은 사진)."""
        import numpy as np
        if not len(self.xy):
            return None
        d = np.hypot(self.xy[:, 0] - E, self.xy[:, 1] - N)
        for k in np.argsort(d)[:3]:
            it = self.items[int(k)]
            if abs(E - it['E']) + half > self.size / 2 or abs(N - it['N']) + half > self.size / 2:
                continue
            fs = it['files']
            q = next((f for f in fs if f['kind'] == kind), fs[0])
            im = self._get(q['f'])
            e0, n1 = it['e0'] + q.get('de', 0.0), it['n1'] + q.get('dn', 0.0)     # 정사영상에 맞춘 자리 (ai_photo · 없으면 그대로)
            c = (E - e0) / self.cell; r = (n1 - N) / self.cell; h = half / self.cell
            a, b, e, f = int(round(r - h)), int(round(r + h)), int(round(c - h)), int(round(c + h))
            if a < 0 or e < 0 or b > im.shape[0] or f > im.shape[1] or b - a < 8:
                continue
            sub = im[a:b, e:f]
            if (sub.max(2) < 8).mean() > 0.1:                 # 사진 밖 (검은 칸)
                continue
            return sub, q['photo']
        return None


def photo_fill(M, PS, valid, lab, mx, core, x0, y1, cell, size_m=2.0, ctx_m=4.0):
    """원본 사진 조각으로 띠 안 빈 칸 판정 (patch_fill 과 같은 2 m 조각 · 문턱 · 비포장 규칙 — 그림만 원본 해상도).
    → (채운 넓이, 판정한 조각 수, 종류별 수, no bool 칸 (사진이 «포장 아님» 확신 = 정사로 안 채움), 채운 칸 → 사진 번호 칸, 사진 이름들)."""
    import numpy as np
    from PIL import Image
    H, W = lab.shape
    s = max(4, int(round(size_m / cell)))
    paved = np.isin(lab, [KEYS.index(k) for k in AREA])
    need = core & valid & ~paved
    cand, imgs, names = [], [], []
    for r in range(0, H, s):
        for c in range(0, W, s):
            blk = need[r:r + s, c:c + s]
            if blk.mean() < 0.2:
                continue
            E = x0 + (c + s / 2) * cell; N = y1 - (r + s / 2) * cell
            got = PS.crop(E, N, ctx_m / 2)
            if got is None:
                continue
            cand.append((r, c)); imgs.append(Image.fromarray(got[0])); names.append(got[1])
    probs = M.classify(imgs, CLIP_TOP)
    lab0 = lab.copy()
    got_px, stat, who = 0, {}, np.full((H, W), -1, np.int32)
    no = np.zeros((H, W), bool)                           # 사진이 «포장 아님» 으로 확신한 칸 (포장 갈래 합 ≤ 0.3) = 정사로도 안 채움
    for n_, ((r, c), p) in enumerate(zip(cand, probs)):
        pa = sum(p[k] for k in AREA)
        best = max(AREA, key=lambda k: p[k])
        j = KEYS.index(best)
        a, b, e, f = max(0, r - s), min(H, r + 2 * s), max(0, c - s), min(W, c + 2 * s)
        side = bool((lab0[a:b, e:f] == j).any())
        if pa <= 0.3:
            no[r:r + s, c:c + s] |= need[r:r + s, c:c + s]
        if not ((pa >= 0.6 and p[best] >= 0.5) or (side and pa >= 0.5 and p[best] >= 0.4)):
            continue
        if best == 'unpaved' and not side:
            continue
        blk = need[r:r + s, c:c + s]
        lab[r:r + s, c:c + s][blk] = j
        mx[r:r + s, c:c + s][blk] = 0.8 * p[best]
        who[r:r + s, c:c + s][blk] = n_
        got_px += int(blk.sum())
        stat[best] = stat.get(best, 0) + 1
    # 1214 시험: 원본 사진만 쓰면 정사보다 보수적 (옛 영역 채움 7.3 m² · 정사 12.6 m²) → 사진이 애매한 칸은 정사 판정에 맡기고, «포장 아님» 확신 칸만 막음
    return got_px * cell * cell, len(cand), stat, no, who, names


def _save_crop(project, stamp, i, img):
    """근거 그림 → data/ai_photo/<stamp>_<i>.jpg (화면 «사진» 단추 · 웹 공유에도) → 프로젝트 기준 경로."""
    from PIL import Image
    d = os.path.join(project, 'data', 'ai_photo')
    os.makedirs(d, exist_ok=True)
    fn = '%s_%d.jpg' % (stamp, i)
    im = Image.fromarray(img)
    if max(im.size) > 480:
        im = im.resize((480 * im.size[0] // max(im.size), 480 * im.size[1] // max(im.size)))
    elif max(im.size) < 240:                              # 작은 조각은 사람이 보기 좋게 2배 (1214: 3 m 조각 = 100 화소)
        im = im.resize((im.size[0] * 2, im.size[1] * 2), Image.BICUBIC)
    im.save(os.path.join(d, fn), quality=86)
    return 'data/ai_photo/' + fn


def photo_tag_areas(feats, who, names, PS, project, stamp, x0, y1, cell):
    """원본 사진으로 채운 칸이 든 넓이 항목 → src 'photo' · attrs.pname (가장 많이 쓴 사진) · attrs.pcrop (근거 그림 6 m)."""
    import cv2
    import numpy as np
    n = 0
    for i, f in enumerate(feats):
        if f['kind'] != 'area':
            continue
        reg = np.zeros(who.shape, np.uint8)
        cv2.fillPoly(reg, [np.round(f['_px']).astype(np.int32)], 1)
        w = who[(reg > 0) & (who >= 0)]
        if not len(w):
            continue
        k = int(np.bincount(w).argmax())
        ys, xs = np.nonzero((reg > 0) & (who == k))
        j = len(ys) // 2
        E, N = x0 + (xs[j] + 0.5) * cell, y1 - (ys[j] + 0.5) * cell
        f['src'] = f['src'] + ['photo']
        f['attrs']['pname'] = names[k]
        f['attrs']['photo_m2'] = round(float(len(w)) * cell * cell, 1)
        got = PS.crop(E, N, 3.0) or PS.crop(E, N, 2.0)
        if got is not None:
            f['attrs']['pcrop'] = _save_crop(project, stamp, i, got[0])
        f['note'] = (f['note'] + ' · 원본 사진으로 %.0f m² 판정' % f['attrs']['photo_m2']).strip(' ·')
        n += 1
    return n


def photo_curbs(M, PS, cands, project, stamp, x0, y1, cell, every_m=1.0, max_n=10):
    """연석 후보마다 원본 사진 (비스듬한 사진 먼저) 의 가장자리 둘레 1.6 m 조각 → CLIP (연석 콘크리트 · 화강석 · 없음).
    연석 보임 (≥ 0.6) → 신뢰도 +0.15 · 재질 · 안 보임 (≤ 0.35) + DSM 턱도 없음 → 버림 (두 근거 다 없음) · 그 사이 = 그대로 (사람 확인).
    → (본 후보 수, 연석 보임 수, 버린 수)."""
    import numpy as np
    from PIL import Image
    seen = drop = checked = 0
    keep = []
    for i, f in enumerate(cands):
        px = np.asarray(f['_px'], float)
        seg = np.hypot(*np.diff(px, axis=0).T) * cell
        cum = np.r_[0, np.cumsum(seg)]
        L = cum[-1]
        ts = np.linspace(0, L, max(2, min(max_n, int(L / every_m) + 1)))
        pts = []
        for t in ts:
            k = min(len(seg) - 1, max(0, int(np.searchsorted(cum, t, 'right')) - 1))
            u = (t - cum[k]) / (seg[k] or 1)
            pts.append(px[k] + (px[k + 1] - px[k]) * u)
        ims, nm = [], []
        for q in pts:
            got = PS.crop(x0 + (q[0] + 0.5) * cell, y1 - (q[1] + 0.5) * cell, 0.8, 'obl')
            if got is not None:
                ims.append(Image.fromarray(got[0])); nm.append(got[1])
        if not ims:
            keep.append(f)
            continue
        checked += 1
        pr = M.classify(ims, CLIP_CURB_PH)
        pc = float(np.mean([1 - p['none'] for p in pr]))
        mat = max(('concrete', 'granite'), key=lambda k: float(np.mean([p[k] for p in pr])))
        a = f['attrs']
        a['pcurb'] = round(pc, 2)
        a['pname'] = max(set(nm), key=nm.count)
        f['src'] = f['src'] + ['photo']
        mid = pts[len(pts) // 2]
        me, mn = x0 + (mid[0] + 0.5) * cell, y1 - (mid[1] + 0.5) * cell
        got = PS.crop(me, mn, 2.5, 'best') or PS.crop(me, mn, 1.5, 'best')   # 사람이 보는 근거 = 가장 선명한 사진 5 m
        if got is not None:
            a['pcrop'] = _save_crop(project, stamp, 1000000 + i, got[0])   # 넓이 항목 번호 (0 ~) 와 안 겹치게
        if pc >= 0.6:
            seen += 1
            f['conf'] = round(min(1.0, f['conf'] + 0.15), 2)
            a['material'] = CURB_MAT[mat]
            f['note'] += ' · 원본 사진: 연석 보임 (%s %.0f%%)' % (CURB_MAT[mat], 100 * pc)
        elif pc <= 0.35 and not f.get('height'):
            drop += 1
            log('  연석 후보 버림 (원본 사진 연석 안 보임 %.0f%% · DSM 턱 없음) %.1f m' % (100 * pc, a['length']))
            continue
        else:
            f['note'] += ' · 원본 사진: 연석 %s (%.0f%%)' % ('안 보임' if pc <= 0.35 else '애매', 100 * pc)
        keep.append(f)
    return keep, checked, seen, drop


# ---------------------------------------------------------------- 3c. 미확인 구간 (JACK 1214)
GUESS = {'veg': '풀 · 나무', 'field': '밭', 'roof': '건물', 'car': '차', 'water': '물', 'wall': '석축'}


SMALL_M2 = 0.5             # m², 이보다 작은 (또는 폭 20 cm 아래) 조각은 따로 안 띄우고 옆 항목에 붙임 (JACK 1216 «너무 작으면 어느 쪽에 편입») · 값은 내가 정함


# ---- 넓이 항목끼리 빈틈 · 겹침 없애기 (JACK 1216 «터파기 영역에서 비는 곳이 있어»)
def _parts(g):
    """다각형 조각들 (구멍 난 것은 구멍 가운데를 지나는 세로선으로 나눔 — 결과 항목은 바깥 고리만 담음)."""
    from shapely.geometry import Polygon, box
    out, todo = [], [q for q in getattr(g, 'geoms', [g]) if isinstance(q, Polygon) and q.area > 1e-9]
    while todo:
        q = todo.pop()
        if not q.interiors:
            out.append(q); continue
        ax, ay, bx, by = q.bounds; h = q.interiors[0].bounds; cx = (h[0] + h[2]) / 2
        for b in (box(ax - 1, ay - 1, cx, by + 1), box(cx, ay - 1, bx + 1, by + 1)):
            c = q.intersection(b)
            todo += [v for v in getattr(c, 'geoms', [c]) if isinstance(v, Polygon) and v.area > 1e-9]
    return out


def _union(polys):
    from shapely.geometry import Polygon
    from shapely.ops import unary_union
    return unary_union([Polygon(p).buffer(0) for p in polys if len(p) >= 3])


def _poly(f):
    from shapely.geometry import Polygon
    return Polygon([(q[0], q[1]) for q in f['pts']]).buffer(0)


def _as_feat(f, g, dsm, gx0, gy1, cell):
    """항목 f 를 모양 g 로 바꾼 새 항목 (높이 · 넓이 다시)."""
    import numpy as np
    ap = np.array([((x - gx0) / cell - 0.5, (gy1 - y) / cell - 0.5) for x, y in list(g.exterior.coords)[:-1]], float)
    return dict(f, pts=_px_to_xyz(ap, dsm, gx0, gy1, cell), _px=ap, attrs=dict(f['attrs'], area=round(g.area, 1)))


def cut_keep(feats, K, Z, dsm, gx0, gy1, cell, min_in=SMALL_M2, min_all=2.0):
    """새 넓이 항목에서 사람이 이미 고른 넓이 K 와 앞 항목을 뺌 → 남은 조각은 그대로 새 항목.
    전에는 확인한 것과 같은 자리면 새 항목을 통째로 버려, 확인한 것보다 넓게 찾은 땅이 빈칸으로 남았음 (실측 1.0 m²)."""
    out, done = [], K
    for f in feats:
        if f['kind'] != 'area':
            out.append(f); continue
        g0 = _poly(f); g = g0.difference(done)
        if g.area > g0.area - 1e-6:
            out.append(f); done = done.union(g0); continue
        for q in _parts(g.buffer(-0.05).buffer(0.05, join_style=2).intersection(g)):      # 폭 10 cm 아래 실오라기는 뺌 (fill_gaps 가 이웃에 붙임)
            if q.intersection(Z).area >= min_in or q.area >= min_all:
                out.append(_as_feat(f, q, dsm, gx0, gy1, cell)); done = done.union(q)
    return out


def fill_gaps(feats, K, Z, dsm, gx0, gy1, cell, kp=(), grow=None):
    """임시점용 Z 안에 아무 항목도 안 덮은 조각 → 큰 것은 따로 미확인 · 작은 것은 가장 길게 맞닿은 항목에 붙임.
    새 항목과 안 맞닿은 작은 것은 사람이 확인한 항목에 붙임: kp = [(번호, 모양)] · grow[번호] = 넓힌 고리 (ai_budae.merge 가 씀)."""
    idx = [i for i, f in enumerate(feats) if f['kind'] == 'area']
    G, done, KP = {}, K, [g for _, g in kp]
    for i in sorted(idx, key=lambda i: feats[i]['cls'] == 'unk'):                        # 미확인이 인식된 것 · 고른 것과 겹친 곳은 뺌
        g = _poly(feats[i])
        G[i] = g.difference(done) if g.intersects(done) else g
        done = done.union(G[i])
    before = {i: _poly(feats[i]) for i in idx}
    gap0 = Z.difference(done); n_new, extra = 0, []
    for q in sorted(_parts(gap0), key=lambda v: -v.area):
        if q.area < 1e-4:
            continue
        b = q.buffer(0.03)
        best = max(G, key=lambda i: G[i].intersection(b).area, default=None)
        if q.area >= SMALL_M2 and q.buffer(-0.1).area > 0.05:
            extra.append(_as_feat({'cls': 'unk', 'kind': 'area', 'height': None, 'conf': 0.0, 'src': ['zone'], 'status': 'ai', 'note': '인식 안 됨',
                                   'attrs': {'state': '모름', 'material': '', 'photo': None, 'guess': ''}}, q, dsm, gx0, gy1, cell)); n_new += 1
        elif best is not None and G[best].intersection(b).area > 1e-6:
            G[best] = G[best].union(q.buffer(0.005, join_style=2).difference(done.difference(G[best])))
        elif kp and grow is not None:
            j = max(range(len(kp)), key=lambda j: KP[j].intersection(b).area)
            u = KP[j].union(q.buffer(0.005, join_style=2))
            if KP[j].intersection(b).area > 1e-6 and u.geom_type == 'Polygon' and not u.interiors:
                KP[j] = u; grow[kp[j][0]] = _as_feat({'attrs': {}}, u, dsm, gx0, gy1, cell)['pts']
    out = []
    for i, f in enumerate(feats):
        if i not in G or G[i].symmetric_difference(before[i]).area < 1e-4:
            out.append(f); continue
        ps = [p for p in _parts(G[i]) if p.area > 0.02]
        out += [_as_feat(f, p.simplify(0.01), dsm, gx0, gy1, cell) for p in ps]
    out += extra
    left = Z.difference(_union([[(q[0], q[1]) for q in f['pts']] for f in out if f['kind'] == 'area']).union(K).union(_union([[(q[0], q[1]) for q in P] for P in (grow or {}).values()]))).area
    log('임시점용 빈틈 %.2f m² → %.2f m² (따로 미확인 %d개)' % (gap0.area, left, n_new))
    return out


def same_pave(feats, rgb, dsm, gx0, gy1, cell, max_m2=8.0, max_de=9.0):
    """미확인 조각이 맞닿은 포장과 같아 보이면 그 포장으로 (JACK 1216 스샷: 아스팔트 한가운데 세모들이 «미확인» — 타일 경계 · 그림자 · 전선 때문에 덜 잘린 자리).
    셋 다 맞아야 함: ① 8 m² 아래 ② 영역 경계를 뺀 둘레의 절반 넘게 한 종류 포장과 맞닿음 ③ 정사 색 가운데값이 그 포장의 이웃 1.5 m 띠와 비슷 (Lab 거리 9 아래) 이고 높이 거칠기도 포장만 함.
    하나라도 아니면 미확인 그대로 (길가 풀 · 흰 선 밖 흙은 색이 달라 남음). 끝으로 맞닿은 같은 종류의 새 항목을 하나로 합침."""
    import cv2
    import numpy as np
    from shapely.ops import unary_union
    H, W = dsm.shape
    lab = cv2.cvtColor(rgb, cv2.COLOR_RGB2LAB).astype(np.float32); lab[..., 0] *= 100 / 255.0
    Z = np.nan_to_num(dsm, nan=float(np.nanmedian(dsm)) if np.isfinite(dsm).any() else 0.0).astype(np.float32); hp = np.abs(Z - cv2.GaussianBlur(Z, (0, 0), 0.4 / cell))

    def mask(g):
        m = np.zeros((H, W), np.uint8)
        for q in _parts(g):
            cv2.fillPoly(m, [np.round([((x - gx0) / cell - 0.5, (gy1 - y) / cell - 0.5) for x, y in q.exterior.coords]).astype(np.int32)], 1)
        return m.astype(bool)
    P = [(i, _poly(f)) for i, f in enumerate(feats) if f['kind'] == 'area' and f['cls'] in AREA]
    n, m2 = 0, 0.0
    for i, f in enumerate(feats):
        if f['cls'] != 'unk' or f['kind'] != 'area' or f['attrs']['area'] > max_m2:
            continue
        g = _poly(f); b = g.buffer(0.05); tot = {}
        for j, p in P:
            if p.intersects(b):
                tot.setdefault(feats[j]['cls'], []).append((p.intersection(b.difference(g)).area / 0.05, p))
        L = {k: sum(v[0] for v in q) for k, q in tot.items()}
        if not L:
            continue
        k = max(L, key=L.get); near = unary_union([v[1] for v in tot[k]]).intersection(g.buffer(1.5)).difference(g)
        a, c = mask(g), mask(near)
        if L[k] < 0.5 * sum(L.values()) or L[k] < 0.25 * g.length or a.sum() < 20 or c.sum() < 50:
            continue
        de = float(np.linalg.norm(np.median(lab[a], 0) - np.median(lab[c], 0))); ra, rc = float(np.median(hp[a])), float(np.median(hp[c]))
        same = de < max_de and ra < max(0.025, 2.5 * rc)
        log('    미확인 %.1f m² ↔ %s · 맞닿음 %.0f%% · 색 차 %.1f · 거칠기 %.1f / %.1f cm → %s' % (g.area, k, 100 * L[k] / max(g.length, 1e-6), de, 100 * ra, 100 * rc, '같은 포장' if same else '그대로'))
        if same:
            feats[i] = dict(f, cls=k, conf=0.5, src=['ortho', 'dsm'], note='둘레 포장과 같음 (색 · 높이)', attrs=dict({q: v for q, v in f['attrs'].items() if q != 'guess'}, material=MAT_NAME[k]))
            n += 1; m2 += g.area
    out, done, polys = [], set(), {}                       # 맞닿은 같은 종류 새 항목 = 하나로 (조각 경계선이 안 보이게)
    from shapely.geometry import Polygon

    def pl(j):                                             # 다각형은 항목마다 한 번만 만듦
        if j not in polys:
            polys[j] = _poly(feats[j])
        return polys[j]
    for i, f in enumerate(feats):
        if i in done:
            continue
        if f['kind'] != 'area' or f['cls'] not in AREA:
            out.append(f); continue
        grp, g, go = [i], pl(i).buffer(0.02, join_style=2), True
        same = [j for j in range(len(feats)) if j != i and j not in done and feats[j]['kind'] == 'area' and feats[j]['cls'] == f['cls']]
        while go:
            go = False
            for j in [j for j in same if j not in grp]:
                p = pl(j)
                if p.intersects(g) and p.intersection(g).length > 0.5:
                    grp.append(j); g = g.union(p.buffer(0.02, join_style=2)); go = True
        done |= set(grp)
        if len(grp) == 1:
            out.append(f); continue
        if any(Polygon(h).area > 0.05 for q in _parts(g.buffer(-0.02, join_style=2)) for h in q.interiors):
            out += [feats[j] for j in grp]; continue     # 가운데 섬을 둘러싸면 합치지 않음 (바깥 테두리만 남아 섬 넓이를 두 번 셈)
        big = max(grp, key=lambda j: feats[j]['attrs']['area']); w = [feats[j]['attrs']['area'] for j in grp]
        conf = round(sum(feats[j]['conf'] * a for j, a in zip(grp, w)) / max(sum(w), 1e-6), 2)
        out += [_as_feat(dict(feats[big], conf=conf), q.simplify(0.01), dsm, gx0, gy1, cell) for q in _parts(g.buffer(-0.02, join_style=2)) if q.area > 0.02]
    log('미확인 → 둘레 포장 %d개 · %.1f m² · 합친 뒤 항목 %d → %d' % (n, m2, len(feats), len(out)))
    return out


def trim_cands(feats, K, min_m=2.0):
    """연석 후보 (포장 가장자리) 가운데 포장 «안» 을 지나는 구간을 뺌 (JACK 1216: 조각을 합치기 전 경계를 따라 지그재그 후보가 남았음).
    합친 포장의 가장자리에서 0.3 m 넘게 안쪽 = 가장자리 아님 · 남은 것이 2 m 아래면 버림. 높이 턱이 실제로 보인 후보 (height) 는 그대로."""
    from shapely.geometry import LineString
    from shapely.ops import unary_union
    U = unary_union([_poly(f).buffer(0.03) for f in feats if f['kind'] == 'area' and f['cls'] in AREA] + [K]).buffer(-0.3)
    out, n = [], 0
    for f in feats:
        if f['kind'] != 'line' or not f['attrs'].get('cand') or f.get('height'):
            out.append(f); continue
        L = LineString([(q[0], q[1]) for q in f['pts']]); r = L.difference(U)
        if r.length > L.length - 0.05:
            out.append(f); continue
        n += 1
        for g in getattr(r, 'geoms', [r]):
            if g.geom_type == 'LineString' and g.length >= min_m:
                pts = [[round(x, 3), round(y, 3), min(f['pts'], key=lambda q: (q[0] - x) ** 2 + (q[1] - y) ** 2)[2]] for x, y in g.coords]
                out.append(dict(f, pts=pts, attrs=dict(f['attrs'], length=round(_len(pts), 1))))
    log('연석 후보 다듬음: 포장 안을 지나던 %d개 → 항목 %d → %d' % (n, len(feats), len(out)))
    return out


def unknown_areas(core, valid, feats, keep, lab0, dsm, x0, y1, cell, origin, min_m2=SMALL_M2, photo_no=None):
    """임시점용 영역 − 인식된 넓이 항목 (포장 다각형) − 사람이 이미 고른 넓이 → 남은 덩어리 = «미확인» 넓이 항목.
    JACK 1214 «인식이 되든 안 되든 터파기에서 빠진 부분은 사용자가 쳐서 넣을 수 있게» — 0.5 m² 아래 조각은 뺌 (fill_gaps 가 이웃에 붙임).
    note = AI 가 그 자리를 무엇으로 봤는지 (포장 아닌 종류 · 정사 없음) — 사람이 고르는 데 도움."""
    import cv2
    import numpy as np
    H, W = core.shape
    gx0, gy1 = x0 - origin[0], y1 - origin[1]
    cov = np.zeros((H, W), np.uint8)
    for f in feats:
        if f['kind'] == 'area':
            cv2.fillPoly(cov, [np.round(f['_px']).astype(np.int32)], 1)
    un = (core & ~cov.astype(bool) & ~keep).astype(np.uint8)
    k = max(1, int(round(0.1 / cell)))                    # 다각형 틈 (한두 칸) 정리
    un = cv2.morphologyEx(un, cv2.MORPH_OPEN, np.ones((2 * k + 1,) * 2, np.uint8)) & core.astype(np.uint8)
    out = []
    cs, hier = cv2.findContours(un, cv2.RETR_CCOMP, cv2.CHAIN_APPROX_NONE)
    for i, c in enumerate(cs):
        if hier[0][i][3] >= 0:
            continue
        reg = np.zeros((H, W), np.uint8)
        cv2.drawContours(reg, cs, i, 1, -1)
        for h in range(len(cs)):
            if hier[0][h][3] == i:
                cv2.drawContours(reg, cs, h, 0, -1)
        rb = reg.astype(bool) & un.astype(bool)
        area = float(rb.sum()) * cell * cell
        if area < min_m2:
            continue
        ap = cv2.approxPolyDP(c, max(1.0, 0.1 / cell), True)[:, 0, :].astype(float)
        if len(ap) < 3:
            continue
        nv = float((~valid[rb]).mean())
        lv = lab0[rb & valid]
        g = ''
        if nv > 0.5:
            g = '정사 없음'
        elif photo_no is not None and photo_no[rb].mean() > 0.5:   # 원본 사진이 «포장 아님» 으로 확신 (JACK 1214)
            g = '포장 아님 (원본 사진)'
        elif len(lv):
            vals, cnt = np.unique(lv, return_counts=True)
            top = int(vals[int(cnt.argmax())])
            if top >= 0 and KEYS[top] in GUESS and cnt.max() >= 0.5 * len(lv):
                g = GUESS[KEYS[top]]
        pts = _px_to_xyz(ap, dsm, gx0, gy1, cell)
        out.append({'cls': 'unk', 'kind': 'area', 'pts': pts, 'height': None, 'conf': 0.0, 'src': ['zone'],
                    'attrs': {'state': '모름', 'material': '', 'photo': None, 'area': round(area, 1), 'guess': g},
                    'status': 'ai', 'note': '인식 안 됨' + (' · AI 추정 %s' % g if g else ''), '_px': ap})
    return out


def _px_to_xyz(ap, dsm, gx0, gy1, cell):
    import numpy as np
    H, W = dsm.shape
    out = []
    for c, r in ap:
        ci, ri = int(min(W - 1, max(0, c))), int(min(H - 1, max(0, r)))
        win = dsm[max(0, ri - 2):ri + 3, max(0, ci - 2):ci + 3]
        z = float(np.nanmedian(win)) if np.isfinite(win).any() else 0.0
        out.append([round(gx0 + (c + 0.5) * cell, 3), round(gy1 - (r + 0.5) * cell, 3), round(z, 3)])
    return out


def _bilinear(Z, r, c):
    import numpy as np
    H, W = Z.shape
    r = np.clip(r, 0, H - 1.001); c = np.clip(c, 0, W - 1.001)
    r0 = np.floor(r).astype(int); c0 = np.floor(c).astype(int); fr = r - r0; fc = c - c0
    return (Z[r0, c0] * (1 - fr) * (1 - fc) + Z[r0 + 1, c0] * fr * (1 - fc) + Z[r0, c0 + 1] * (1 - fr) * fc + Z[r0 + 1, c0 + 1] * fr * fc)


# ---------------------------------------------------------------- 4. 연석
def curb_lines(lab, mx, dsm, curb_ai, x0, y1, cell, origin, step_min=0.06, step_max=0.35):
    """포장 영역 경계 → 경계에 수직인 DSM 단면에서 턱 찾기 → 이어진 턱 = 연석 선."""
    import cv2
    import numpy as np
    H, W = lab.shape
    gx0, gy1 = x0 - origin[0], y1 - origin[1]
    bad = np.isin(lab, [KEYS.index('car'), KEYS.index('roof')])
    taken = np.zeros((H // 5 + 2, W // 5 + 2), bool)             # 이미 쓴 자리 (25 cm 칸) — 보도 · 차도 경계를 두 번 안 셈
    sp = max(1, int(round(0.25 / cell)))                          # 경계 표본 간격 25 cm
    t = np.arange(-0.8, 0.8001, 0.05) / cell                       # 단면 ±0.8 m (칸)
    feats = []
    curb_near = cv2.dilate(curb_ai.astype(np.uint8), np.ones((int(1.0 / cell) | 1,) * 2, np.uint8)).astype(bool)
    for cls in ['sidewalk', 'asphalt', 'concrete']:
        m = (lab == KEYS.index(cls)).astype(np.uint8)
        if not m.any():
            continue
        cs, _ = cv2.findContours(m, cv2.RETR_LIST, cv2.CHAIN_APPROX_NONE)
        for c in cs:
            c = c[:, 0, :].astype(float)
            if len(c) < 8 * sp:
                continue
            c = c[::sp]
            sm = np.stack([np.convolve(np.r_[c[-3:, k], c[:, k], c[:3, k]], np.ones(7) / 7, 'valid') for k in (0, 1)], 1)
            tg = np.roll(sm, -1, 0) - np.roll(sm, 1, 0)
            nrm = np.stack([tg[:, 1], -tg[:, 0]], 1); nrm /= np.linalg.norm(nrm, axis=1, keepdims=True) + 1e-9
            C = c[:, 0][:, None] + nrm[:, 0][:, None] * t[None, :]; R = c[:, 1][:, None] + nrm[:, 1][:, None] * t[None, :]
            Z = _bilinear(np.nan_to_num(dsm, nan=-999.0), R, C)
            okz = (Z > -900).all(1)
            g = np.abs(Z[:, 3:] - Z[:, :-3])                     # 15 cm 사이 높이 차
            k = g.argmax(1) + 1                                  # 턱 자리 (단면 번호)
            n_t = len(t)
            lo = np.zeros(len(c)); hi = np.zeros(len(c)); stp = np.zeros(len(c)); top_t = np.zeros(len(c))
            for i in range(len(c)):
                a = Z[i, max(0, k[i] - 8):max(1, k[i] - 2)]; b = Z[i, min(n_t - 1, k[i] + 4):min(n_t, k[i] + 10)]
                if len(a) < 2 or len(b) < 2:
                    continue
                za, zb = np.median(a), np.median(b)
                stp[i] = abs(zb - za); lo[i] = min(za, zb); hi[i] = max(za, zb)
                # 턱 자리 = 그 둘레 한 칸 높이 차의 무게 가운데 (선 = 연석 앞면 위 모서리 · 인공 시험: 맨 앞 창을 쓰면 12 cm 밀림)
                g1 = np.abs(np.diff(Z[i, max(0, k[i] - 3):min(n_t, k[i] + 5)]))
                tm = (t[max(0, k[i] - 3):][:len(g1)] + t[max(0, k[i] - 3) + 1:][:len(g1)]) / 2
                top_t[i] = float((g1 * tm).sum() / g1.sum()) if g1.sum() > 0 else t[k[i]]
                flat = max(np.ptp(a), np.ptp(b))
                if flat > 0.6 * stp[i]:                          # 양쪽이 평평하지 않음 (비탈 · 나무) → 턱 아님
                    stp[i] = 0
            hit = okz & (stp >= step_min) & (stp <= step_max) & (g.max(1) >= 0.5 * stp)
            # 턱 위치 (위 모서리) 칸 좌표
            pc = c[:, 0] + nrm[:, 0] * top_t; pr = c[:, 1] + nrm[:, 1] * top_t
            ri = np.clip(pr.astype(int), 0, H - 1); ci = np.clip(pc.astype(int), 0, W - 1)
            hit &= ~bad[ri, ci]
            for i in np.nonzero(hit)[0]:
                if taken[ri[i] // 5, ci[i] // 5]:
                    hit[i] = False
            # 이어진 구간 (틈 3표본 = 0.75 m 까지 이음)
            idx = np.nonzero(hit)[0]
            if len(idx) == 0:
                continue
            runs, cur = [], [idx[0]]
            for a, b in zip(idx[:-1], idx[1:]):
                if b - a <= 4:
                    cur.append(b)
                else:
                    runs.append(cur); cur = [b]
            runs.append(cur)
            if len(runs) > 1 and runs[0][0] == 0 and runs[-1][-1] == len(c) - 1:   # 닫힌 경계의 처음 · 끝 이음
                runs[0] = runs[-1] + runs[0]; runs.pop()
            for run in runs:
                run = np.array(run)
                L = len(run) * sp * cell
                if L < 2.0:
                    continue
                full = np.arange(run[0], run[-1] + 1) if run[-1] >= run[0] else np.r_[np.arange(run[0], len(c)), np.arange(0, run[-1] + 1)]
                frac = len(run) / max(1, len(full))
                at = {v: i for i, v in enumerate(full)}
                xp = np.array([at[v] for v in run], float)      # 구간 안 자리 (닫힌 경계 이음도 맞게)
                tt = np.interp(np.arange(len(full)), xp, top_t[run])
                tt = np.convolve(np.r_[[tt[0]] * 2, tt, [tt[-1]] * 2], np.ones(5) / 5, 'valid')     # 턱 자리 흔들림 줄임
                zt = np.interp(np.arange(len(full)), xp, hi[run])                                    # 연석 위 높이 (턱 위 평평한 면)
                px = np.stack([c[full, 0] + nrm[full, 0] * tt, c[full, 1] + nrm[full, 1] * tt], 1)
                ap = cv2.approxPolyDP(px.astype(np.float32)[:, None, :], max(0.5, 0.05 / cell), False)[:, 0, :].astype(float)
                if len(ap) < 2:
                    continue
                pts = _px_to_xyz(ap, dsm, gx0, gy1, cell)
                for p_, q in zip(pts, ap):                      # 높이 = 그 자리 연석 위 (단면에서 잰 높은 쪽)
                    p_[2] = round(float(zt[int(np.argmin(np.hypot(px[:, 0] - q[0], px[:, 1] - q[1])))]), 3)
                h = float(np.median(stp[run]))
                ai = float(curb_near[ri[run], ci[run]].mean())
                conf = min(1.0, 0.35 + 0.35 * frac + 0.2 * float(np.mean(mx[ri[run], ci[run]])) + 0.15 * ai)
                for i in full:
                    taken[max(0, ri[i] // 5 - 1):ri[i] // 5 + 2, max(0, ci[i] // 5 - 1):ci[i] // 5 + 2] = True
                feats.append({'cls': 'curb', 'kind': 'line', 'pts': pts, 'height': round(h, 2), 'conf': round(conf, 2),
                              'src': ['ortho', 'dsm'],
                              'attrs': {'state': '모름', 'material': '', 'photo': None, 'length': round(_len(pts), 1),
                                        'side': MAT_NAME.get(cls, cls)},
                              'status': 'ai', 'note': '%s 경계 턱%s' % (MAT_NAME.get(cls, cls), ' · AI 연석 상자 겹침' if ai > 0.3 else ''),
                              '_px': ap})
    return feats


def edge_curbs(feats, lab, dsm, vz, core, curbs, x0, y1, cell, origin, near_m=1.0, min_m=1.0):
    """연석 후보 (JACK 1214 «최대한 경계석까지»): 포장 (아스팔트 · 콘크리트) 다각형 가장자리 중
    임시점용 영역 (+ 1 m) 안을 지나고 바깥이 포장이 아닌 곳 (보도블록 포함 — 차도 · 보도 사이가 연석 자리) → «미확인» 선 항목.
    DSM 단면 (안쪽 · 바깥 0.25~0.9 m 가운데값) 에서 바깥이 6~35 cm 높으면 «연석 후보 · 높이 차» (신뢰도 0.5) · 아니면 «경계 · 연석 여부 확인» (0.3 = 문턱).
    턱 문턱을 낮추지 않음 — 3D 면 세모 한 변이 0.4 m 넘으면 턱이 비탈로 퍼짐 (1214 실측) → 낮은 확신 후보로만 올려 사람이 고름.
    빼는 곳: 결과 칸 (영역 + 3 m) 끝 (거기서 포장이 잘린 것은 경계가 아님) · 이미 찾은 연석 선 0.5 m 둘레."""
    import cv2
    import numpy as np
    H, W = lab.shape
    gx0, gy1 = x0 - origin[0], y1 - origin[1]
    pav = np.zeros((H, W), np.uint8)
    for f in feats:
        if f['kind'] == 'area' and f['cls'] in ('asphalt', 'concrete'):
            cv2.fillPoly(pav, [np.round(f['_px']).astype(np.int32)], 1)
    if not pav.any():
        return []
    other = np.isin(lab, [KEYS.index('asphalt'), KEYS.index('concrete')])
    nk = int(round(near_m / cell))
    near = cv2.dilate(core.astype(np.uint8), np.ones((2 * nk + 1,) * 2, np.uint8)).astype(bool)
    ek = int(round(0.5 / cell))
    inner = cv2.erode(vz.astype(np.uint8), np.ones((2 * ek + 1,) * 2, np.uint8)).astype(bool)   # 결과 칸 끝 0.5 m 뺌
    used = np.zeros((H, W), np.uint8)
    for f in curbs:
        cv2.polylines(used, [np.round(f['_px']).astype(np.int32)], False, 1, int(round(1.0 / cell)))
    used = used.astype(bool)
    Z = np.nan_to_num(dsm, nan=-999.0)
    sp = max(1, int(round(0.25 / cell)))
    tin = np.arange(0.25, 0.901, 0.05) / cell
    out = []
    cs, _ = cv2.findContours(pav, cv2.RETR_LIST, cv2.CHAIN_APPROX_NONE)
    for c in cs:
        c = c[:, 0, :].astype(float)
        if len(c) < 8 * sp:
            continue
        c = c[::sp]
        n = len(c)
        sm = np.stack([np.convolve(np.r_[c[-3:, k], c[:, k], c[:3, k]], np.ones(7) / 7, 'valid') for k in (0, 1)], 1)
        tg = np.roll(sm, -1, 0) - np.roll(sm, 1, 0)
        nrm = np.stack([tg[:, 1], -tg[:, 0]], 1)
        nrm /= np.linalg.norm(nrm, axis=1, keepdims=True) + 1e-9
        # 바깥 쪽으로 (0.4 m 앞이 포장이면 뒤집음)
        q = np.round(c + nrm * (0.4 / cell)).astype(int)
        qi = pav[np.clip(q[:, 1], 0, H - 1), np.clip(q[:, 0], 0, W - 1)] > 0
        nrm[qi] *= -1
        q = np.round(c + nrm * (0.4 / cell)).astype(int)
        qr, qc = np.clip(q[:, 1], 0, H - 1), np.clip(q[:, 0], 0, W - 1)
        ci_, cr_ = np.clip(c[:, 0].astype(int), 0, W - 1), np.clip(c[:, 1].astype(int), 0, H - 1)
        ok = near[cr_, ci_] & inner[qr, qc] & ~other[qr, qc] & ~used[cr_, ci_]
        # 단면: 바깥 (+) · 안쪽 (−) 0.25~0.9 m
        Ro = c[:, 1][:, None] + nrm[:, 1][:, None] * tin[None, :]; Co = c[:, 0][:, None] + nrm[:, 0][:, None] * tin[None, :]
        Ri = c[:, 1][:, None] - nrm[:, 1][:, None] * tin[None, :]; Ci = c[:, 0][:, None] - nrm[:, 0][:, None] * tin[None, :]
        zo, zi = _bilinear(Z, Ro, Co), _bilinear(Z, Ri, Ci)
        good = (zo > -900).all(1) & (zi > -900).all(1)
        step = np.where(good, np.median(zo, 1) - np.median(zi, 1), 0.0)
        top = np.where(good, np.median(zo, 1), np.nan)
        idx = np.nonzero(ok)[0]
        if len(idx) == 0:
            continue
        runs, cur = [], [idx[0]]
        for a, b in zip(idx[:-1], idx[1:]):
            if b - a <= 3:
                cur.append(b)
            else:
                runs.append(cur); cur = [b]
        runs.append(cur)
        if len(runs) > 1 and runs[0][0] == 0 and runs[-1][-1] == n - 1:
            runs[0] = runs[-1] + runs[0]; runs.pop()
        for run in runs:
            run = np.array(run)
            full = np.arange(run[0], run[-1] + 1) if run[-1] >= run[0] else np.r_[np.arange(run[0], n), np.arange(0, run[-1] + 1)]
            L = len(full) * sp * cell
            if L < min_m:
                continue
            st = step[full]
            raised = (st >= 0.06) & (st <= 0.35)
            frac = float(raised.mean())
            px = c[full]
            ap = cv2.approxPolyDP(px.astype(np.float32)[:, None, :], max(0.5, 0.05 / cell), False)[:, 0, :].astype(float)
            if len(ap) < 2:
                continue
            pts = _px_to_xyz(ap, dsm, gx0, gy1, cell)
            olab = lab[qr[full], qc[full]]
            if frac < 0.5 and (olab < 0).mean() > 0.5:      # 바깥이 인식 안 된 칸 (도로일 수 있음) + 턱 없음 → 경계라 할 근거 없음 (1214 시험: 교차로 안)
                continue
            if frac >= 0.5:
                h = float(np.median(st[raised]))
                for p_, q_ in zip(pts, ap):                  # 높이 = 바깥 (턱 위)
                    k_ = int(np.argmin(np.hypot(px[:, 0] - q_[0], px[:, 1] - q_[1])))
                    if np.isfinite(top[full][k_]):
                        p_[2] = round(float(top[full][k_]), 3)
                # «턱» 이 아니라 «높이 차» (1214 단면 실측: 3D 면에선 0.8 m 폭에 걸쳐 오름 → 연석 턱 · 풀 비탈 구분 못 함)
                conf, note = 0.5, '연석 후보 · 높이 차 약 %d cm' % round(100 * h)
            else:
                h, conf, note = None, 0.3, '경계 · 연석 여부 확인'
            side = MAT_NAME.get(KEYS[int(np.bincount(lab[cr_[full], ci_[full]][lab[cr_[full], ci_[full]] >= 0]).argmax())], '') \
                if (lab[cr_[full], ci_[full]] >= 0).any() else ''
            out.append({'cls': 'curb', 'kind': 'line', 'pts': pts, 'height': round(h, 2) if h else None, 'conf': conf,
                        'src': ['ortho', 'dsm'],
                        'attrs': {'state': '모름', 'material': '', 'photo': None, 'length': round(_len(pts), 1), 'side': side,
                                  'cand': True, 'raised': round(frac, 2)},
                        'status': 'ai', 'note': note + (' (%s 가장자리)' % side if side else ''), '_px': ap})
    return out


def _len(pts):
    return sum(math.hypot(b[0] - a[0], b[1] - a[1]) for a, b in zip(pts[:-1], pts[1:]))


# ---------------------------------------------------------------- 5. 석축
def wall_lines(lab, dsm, wall_ai, valid, x0, y1, cell, origin, dtm=None, near=None, min_h=0.8, max_h=8.0, slope=1.5):
    """DSM 급경사 띠 → 위 · 아래 선 (둘 다 cls wall · attrs.edge top/bottom · 수량은 top 만).
    dtm = 땅만 남긴 높이 칸 (있으면 거기서도 턱이 있어야 — 비닐하우스 · 건물 · 차 가장자리는 DTM 에선 평평)
    near = 포장 영역 둘레 (이 안에 걸친 것만 — 관로 공사 부대공)"""
    import cv2
    import numpy as np
    H, W = dsm.shape
    gx0, gy1 = x0 - origin[0], y1 - origin[1]
    Z = np.nan_to_num(dsm, nan=np.nanmedian(dsm)).astype(np.float32)
    Zs = cv2.GaussianBlur(Z, (0, 0), 0.1 / cell)
    gy, gx = np.gradient(Zs, cell)
    steep = (np.hypot(gx, gy) > slope) & np.isfinite(dsm)
    k = max(1, int(round(0.15 / cell)))
    steep = cv2.morphologyEx(steep.astype(np.uint8), cv2.MORPH_CLOSE, np.ones((2 * k + 1,) * 2, np.uint8))
    n, cc, st, _ = cv2.connectedComponentsWithStats(steep, connectivity=8)
    bad = np.isin(lab, [KEYS.index('veg'), KEYS.index('roof'), KEYS.index('car')])
    ek = int(round(0.5 / cell))                           # 결과물 끝(잘라낸 경계)에서 0.5 m 안쪽만 — 끝에서 DSM 이 뚝 떨어지는 것은 벽이 아님
    inner = cv2.erode(valid.astype(np.uint8), np.ones((2 * ek + 1,) * 2, np.uint8)).astype(bool)
    feats = []
    dk = max(1, int(round(0.25 / cell)))
    ker = np.ones((2 * dk + 1,) * 2, np.uint8)
    for j in range(1, n):
        if st[j, cv2.CC_STAT_AREA] * cell * cell < 0.5:
            continue
        x, y, w, h = st[j, :4]
        a0, b0 = max(0, y - 3 * dk), min(H, y + h + 3 * dk); c0, d0 = max(0, x - 3 * dk), min(W, x + w + 3 * dk)
        m = (cc[a0:b0, c0:d0] == j).astype(np.uint8)
        md = cv2.dilate(m, ker)
        if inner[a0:b0, c0:d0][md.astype(bool)].mean() < 0.7:     # 거의 끝에 붙은 띠만 버림 (경계를 지나는 진짜 벽은 남김)
            continue
        ring = md.astype(bool) & ~m.astype(bool)
        zr = Zs[a0:b0, c0:d0][ring]
        if len(zr) < 10:
            continue
        zhi, zlo = np.percentile(zr, 90), np.percentile(zr, 10)
        relief = zhi - zlo
        if relief < min_h or relief > max_h:
            continue
        # 길쭉함 = 두께(넓이 ÷ 둘레 절반) — 굽은 벽도 됨 (최소 사각형 폭은 굽으면 커짐 · 인공 시험) · 나무 · 덩어리는 두꺼움
        mc, _ = cv2.findContours(m, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_NONE)
        Lr = sum(cv2.arcLength(q, True) for q in mc) / 2 * cell
        Wr = float(m.sum()) * cell * cell / max(Lr, 1e-6)
        if Lr < 2.0 or Wr > max(0.8, 0.5 * relief) or Lr < 4.0 * Wr:
            continue
        badf = bad[a0:b0, c0:d0][md.astype(bool)].mean()
        if badf > 0.5:                                    # 나무 · 건물 · 차 가장자리
            continue
        if near is not None and not near[a0:b0, c0:d0][md.astype(bool)].any():
            continue
        cs, _ = cv2.findContours(md, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_NONE)
        cont = max(cs, key=len)[:, 0, :]
        zc = Zs[a0:b0, c0:d0][cont[:, 1], cont[:, 0]]
        top = zc > (zhi + zlo) / 2
        runs = _circ_runs(top)
        best = {}
        for v, ids in runs:
            L = len(ids) * cell
            if L >= 1.5 and L > best.get(v, (0, None))[0]:
                best[v] = (L, ids)
        if True not in best or False not in best:
            continue
        # 곧음 (JACK 1127 «도랑 흙더미가 죄다 석축»): 석축 = 길고 곧은 벽 → 위 선 길이 2.5 m 이상 · 양 끝 거리 ≥ 선 길이 절반 (흙더미 둘레 고리 · U 자 뺌)
        tl, bl = cont[best[True][1]].astype(float), cont[best[False][1]].astype(float)
        if best[True][0] < 2.5 or math.hypot(*(tl[-1] - tl[0])) * cell < 0.5 * best[True][0]:
            continue
        # 경사: 위 선 → 아래 선 수평 거리 (가운데값 · 띠를 0.25 m 씩 넓힌 것 포함) ≤ 0.75 × 높이 + 0.7 — 석축 1:0.3 ~ 1:0.5 · 흙 비탈 (1:1 보다 눕힘) 은 뺌
        ts_, bs_ = tl[::max(1, len(tl) // 200)], bl[::max(1, len(bl) // 200)]
        run = float(np.median(np.sqrt(((ts_[:, None, :] - bs_[None, :, :]) ** 2).sum(-1)).min(1))) * cell
        if run > 0.75 * relief + 0.7:
            continue
        if dtm is not None:                               # 땅 높이(DTM)에서도 위 · 아래 차가 있어야 땅의 턱 (394장 시험: 비닐하우스 가장자리)
            pt_ = cont[best[True][1]] + [c0, a0]; pb_ = cont[best[False][1]] + [c0, a0]
            zt_ = np.nanmedian(dtm[pt_[:, 1], pt_[:, 0]]) if np.isfinite(dtm[pt_[:, 1], pt_[:, 0]]).any() else np.nan
            zb_ = np.nanmedian(dtm[pb_[:, 1], pb_[:, 0]]) if np.isfinite(dtm[pb_[:, 1], pb_[:, 0]]).any() else np.nan
            if np.isfinite(zt_) and np.isfinite(zb_) and zt_ - zb_ < 0.4:
                continue
        aiw = float(wall_ai[a0:b0, c0:d0][md.astype(bool)].astype(np.float32).max())
        # 높이 차만으로는 약한 후보 (1127: 근거 없는 DSM 후보 22 / 27 이 도랑 흙더미) → AI 상자 (정사) · 360 이 석축이라고 봐야 문턱 (0.3) 넘음 · 2 m 넘는 높은 벽만 높이로도 남음
        conf = min(1.0, 0.22 + 0.05 * min(3.0, relief) + 0.5 * aiw - 0.3 * badf)
        pair = []
        for v, edge in ((True, 'top'), (False, 'bottom')):
            ids = best[v][1]
            px = cont[ids].astype(float) + [c0, a0]
            ap = cv2.approxPolyDP(px.astype(np.float32)[:, None, :], max(0.5, 0.08 / cell), False)[:, 0, :].astype(float)
            pts = _px_to_xyz(ap, Zs, gx0, gy1, cell)
            f = {'cls': 'wall', 'kind': 'line', 'pts': pts, 'height': round(float(relief), 2), 'conf': round(conf, 2),
                 'src': ['dsm'] + (['ortho'] if aiw > 0.2 else []),
                 'attrs': {'state': '모름', 'material': '', 'photo': None, 'edge': edge, 'length': round(_len(pts), 1), 'pair': 'w%d' % j},
                 'status': 'ai', 'note': '석축 %s 선%s' % ('위' if edge == 'top' else '아래', ' (수량은 위 선으로)' if edge == 'bottom' else ''),
                 '_px': ap, '_pair': j}
            pair.append(f)
        feats += pair
    return feats


def _circ_runs(v):
    """닫힌 줄의 같은 값 구간 [(값, 번호들)] (처음 · 끝 이음)."""
    import numpy as np
    n = len(v)
    if n == 0:
        return []
    if v.all() or (~v).all():
        return [(bool(v[0]), np.arange(n))]
    s = int(np.nonzero(v != np.roll(v, 1))[0][0])
    order = np.r_[np.arange(s, n), np.arange(0, s)]
    out, cur = [], [order[0]]
    for i in order[1:]:
        if v[i] == v[cur[-1]]:
            cur.append(i)
        else:
            out.append((bool(v[cur[0]]), np.array(cur))); cur = [i]
    out.append((bool(v[cur[0]]), np.array(cur)))
    return out


# ---------------------------------------------------------------- 6. 360 근거
class Pano360:
    """360 프로젝트 (data/project.js · data/pano/NNNN.js · data/calib.js) — 북쪽 정렬 등장방형 (viewer/app.js 머리말과 같은 식)."""

    def __init__(self, folder):
        import numpy as np
        self.folder = folder
        t = open(os.path.join(folder, 'data', 'project.js'), encoding='utf-8').read()
        d = json.loads(t[t.index('{'):t.rindex('}') + 1])
        self.E0, self.N0 = float(d['origin']['E']), float(d['origin']['N'])
        cal = {}
        cp = os.path.join(folder, 'data', 'calib.js')
        if os.path.exists(cp):
            ct = open(cp, encoding='utf-8').read()
            try:
                cal = json.loads(ct[ct.index('{'):ct.rindex('}') + 1]).get('videos', {})
            except ValueError:
                cal = {}
        self.shots = []
        for s in d.get('shots', []):
            c = cal.get(s.get('video'), {}) or {}
            self.shots.append({'id': s['id'], 'E': s['e'] + c.get('dx', 0) + self.E0, 'N': s['n'] + c.get('dy', 0) + self.N0,
                               'Z': s['z'] + c.get('dz', 0), 'R': _rot(c), 'file': s.get('file') or 'data/pano/%s.js' % s['id']})
        self.xy = np.array([[s['E'], s['N']] for s in self.shots]) if self.shots else np.zeros((0, 2))
        self._cache = {}

    def pick(self, E, N, best=14.0, rmin=4.0, rmax=40.0, k=2):
        """땅 점을 잘 보는 사진 (가까우면 선명 · 너무 가까우면 바로 아래라 옆면이 안 보임 → 14 m 쯤이 좋음)."""
        import numpy as np
        if not len(self.xy):
            return []
        d = np.hypot(self.xy[:, 0] - E, self.xy[:, 1] - N)
        ok = np.nonzero((d >= rmin) & (d <= rmax))[0]
        return [int(i) for i in ok[np.argsort(np.abs(d[ok] - best))][:k]]

    def image(self, i):
        import numpy as np
        from PIL import Image
        Image.MAX_IMAGE_PIXELS = None
        if i not in self._cache:
            if len(self._cache) > 6:
                self._cache.pop(next(iter(self._cache)))
            t = open(os.path.join(self.folder, self.shots[i]['file']), encoding='utf-8').read()
            m = re.search(r'base64,([A-Za-z0-9+/=]+)', t)
            self._cache[i] = np.asarray(Image.open(io.BytesIO(base64.b64decode(m.group(1)))).convert('RGB'))
        return self._cache[i]

    def view(self, i, E, N, Z, size=384, half_m=3.0):
        """사진 i 에서 땅 점 (E, N, Z) 쪽 평면 조각 (화각 = 점 둘레 ±half_m 가 들어오게 · 30~90°)."""
        import cv2
        import numpy as np
        from PIL import Image
        s = self.shots[i]
        w = np.array([E - s['E'], N - s['N'], Z - s['Z']], float)
        dist = np.linalg.norm(w)
        f = w / dist
        fov = math.degrees(2 * math.atan(half_m / max(1.0, dist)))
        fov = max(15.0, min(90.0, fov))
        up = np.array([0, 0, 1.0])
        r = np.cross(f, up); r /= np.linalg.norm(r) + 1e-12
        u = np.cross(r, f)
        tn = math.tan(math.radians(fov) / 2)
        g = (np.arange(size) + 0.5) / size * 2 - 1
        X, Y = np.meshgrid(g * tn, -g * tn)
        D = f[None, None, :] + X[..., None] * r[None, None, :] + Y[..., None] * u[None, None, :]
        D = D @ s['R']                                      # 사진 방향 p = Rᵀ·w (행 벡터라 D·R)
        D /= np.linalg.norm(D, axis=2, keepdims=True)
        lam = np.arctan2(D[..., 0], D[..., 1]); phi = np.arcsin(np.clip(D[..., 2], -1, 1))
        img = self.image(i)
        Hh, Ww = img.shape[:2]
        mx = ((lam + math.pi) / (2 * math.pi) * Ww - 0.5).astype(np.float32)
        my = ((math.pi / 2 - phi) / math.pi * Hh - 0.5).astype(np.float32)
        out = cv2.remap(img, mx, my, cv2.INTER_LINEAR, borderMode=cv2.BORDER_WRAP)
        return Image.fromarray(out), dist


def _rot(c):
    """R = Rz(dyaw)·Rx(dpitch)·Ry(droll) (app.js rot64 와 같음)."""
    import numpy as np
    a, b, g = (math.radians(c.get(k, 0.0)) for k in ('dyaw', 'dpitch', 'droll'))
    Rz = np.array([[math.cos(a), math.sin(a), 0], [-math.sin(a), math.cos(a), 0], [0, 0, 1]])
    Rx = np.array([[1, 0, 0], [0, math.cos(b), -math.sin(b)], [0, math.sin(b), math.cos(b)]])
    Ry = np.array([[math.cos(g), 0, math.sin(g)], [0, 1, 0], [-math.sin(g), 0, math.cos(g)]])
    return Rz @ Rx @ Ry


def evidence_360(M, P, feats, origin, dbg_dir=None):
    """후보마다 360 사진 조각 → CLIP 재질 · 상태 · (연석 · 석축은 있는지)."""
    import numpy as np
    n_used = 0
    for fi, f in enumerate(feats):
        if fi % 10 == 0:
            say(80 + 15.0 * fi / max(1, len(feats)), '360 사진 근거 · %d / %d' % (fi + 1, len(feats)))
        pts = np.array(f['pts'], float)
        if f['kind'] == 'area':                           # 넓은 영역 = 안쪽 점 여럿 중 사진에 가장 알맞은 곳
            cand = _inner_points(pts)
        else:
            mid = len(pts) // 2
            cand = [pts[mid]]
        best = None
        for q in cand:
            E, N, Z = q[0] + origin[0], q[1] + origin[1], q[2] + origin[2]
            ids = P.pick(E, N)
            if ids:
                d = math.hypot(P.shots[ids[0]]['E'] - E, P.shots[ids[0]]['N'] - N)
                if best is None or abs(d - 14) < best[0]:
                    best = (abs(d - 14), (E, N, Z), ids)
        if best is None:                                  # 40 m 안에 360 사진 없음 → 재질 · 상태 모름 (화면에서 사람이 확인)
            f['note'] = (f['note'] + ' · 360 사진 없음').strip(' ·')
            continue
        (E, N, Z), ids = best[1], best[2]
        views = []
        for i in ids:
            try:
                im, _ = P.view(i, E, N, Z, half_m=2.5 if f['cls'] != 'wall' else max(3.0, (f.get('height') or 2) * 1.5))
                views.append((i, im))
            except Exception as ex:                       # noqa: BLE001 — 사진 파일 깨짐 · 없음
                log('  360 사진 %s 못 읽음 (%s)' % (P.shots[i]['id'], ex))
        if not views:
            continue
        ims = [v[1] for v in views]
        a = f['attrs']
        if f['cls'] in AREA:
            pm = _avg(M.classify(ims, CLIP_SIDE_MAT))
            mat = max(pm, key=pm.get)
            if mat in AREA and mat != f['cls'] and pm[mat] >= 0.6:
                # 재질은 360 이 정함 (옆에서 가까이 본 결 · 1126 시험: 위에서 «콘크리트» 로 본 길가 마당 = 360 흙 · 자갈 0.90 이 맞음)
                f['note'] = (f['note'] + ' 정사는 %s 로 봄 → 360 으로 바꿈' % MAT_NAME[f['cls']]).strip()
                f['cls'] = mat
                f['conf'] = round(f['conf'] * 0.9, 2)
            elif mat != f['cls'] and pm[mat] > 0.6:       # 360 이 밭 · 풀로 봄 = 포장 아님
                f['conf'] = round(f['conf'] * 0.5, 2)
                f['note'] = (f['note'] + ' 360 은 %s 로 봄' % MAT_NAME[mat]).strip()
            elif mat == f['cls']:
                f['conf'] = round(min(1.0, f['conf'] + 0.1), 2)
            a['material'] = MAT_NAME[f['cls']] + (' (360: %s)' % MAT_NAME[mat] if mat != f['cls'] else '')
            ps = _avg(M.classify(ims, _state_table(MAT_EN[f['cls']])))
            st = max(ps, key=ps.get)
            a['state'] = st if ps[st] >= 0.45 else '모름'
            a['p360'] = {k: round(v, 2) for k, v in list(pm.items()) + [('state_' + k, v) for k, v in ps.items()]}
        elif f['cls'] == 'curb':
            pc = _avg(M.classify(ims, CLIP_CURB))
            ps = _avg(M.classify(ims, _state_table('curb stone')))
            m = max(pc, key=pc.get)
            a['material'] = CURB_MAT[m]
            f['conf'] = round(min(1.0, max(0.05, f['conf'] + 0.15 * (2 * pc[m] - 1))), 2) if m != 'none' else                 round(max(0.05, min(f['conf'] - 0.15, 0.25 if pc[m] >= 0.5 else 1.0)), 2)   # 360 에 연석이 안 보이면 버림
            st = max(ps, key=ps.get)
            a['state'] = st if ps[st] >= 0.5 else '모름'
            a['p360'] = {k: round(v, 2) for k, v in pc.items()}
        elif f['cls'] == 'wall':
            pw = _avg(M.classify(ims, CLIP_WALL))
            m = max(pw, key=pw.get)
            a['material'] = WALL_MAT[m]
            pr = sum(pw[k] for k in WALL_REAL)               # 벽 (돌 · 콘크리트 · 블록) 쪽 합 · 나머지 = 비탈 · 흙 둑 · 덤불
            if pr >= 0.5 and m in WALL_REAL:
                f['conf'] = round(min(1.0, f['conf'] + 0.1 + 0.3 * (pr - 0.5)), 2)
            else:                                         # 360 에 벽이 안 보임 → 버림 (문턱 아래)
                f['conf'] = round(max(0.05, min(f['conf'] - 0.15, 0.25)), 2)
                f['note'] = (f['note'] + ' · 360 은 %s' % WALL_MAT[m]).strip(' ·')
            a['p360'] = {k: round(v, 2) for k, v in pw.items()}
        a['photo'] = P.shots[views[0][0]]['id']
        if '360' not in f['src']:
            f['src'].append('360')
        n_used += 1
        if dbg_dir and n_used <= 60:
            ims[0].save(os.path.join(dbg_dir, '360_%s_%s_%s.jpg' % (f['cls'], fi, P.shots[views[0][0]]['id'])), quality=85)
    return n_used


def _avg(ps):
    ks = ps[0].keys()
    return {k: sum(p[k] for p in ps) / len(ps) for k in ks}


def _inner_points(pts, k=40, edge_m=1.0):
    """다각형 안쪽 점들 (가장자리에서 edge_m 넘게 들어간 격자점 · 최대 k 개 + 대표점) — 높이는 가까운 꼭짓점 높이.
    394장 시험: 굽은 긴 길은 꼭짓점 평균이 길 밖(밭)에 떨어져 360 이 밭을 보고 판정했음."""
    import numpy as np
    from shapely.geometry import Point, Polygon
    poly = Polygon(pts[:, :2]).buffer(0)
    if poly.is_empty:
        return [pts.mean(0)]
    x0, y0, x1, y1 = poly.bounds
    step = max(2.0, math.sqrt(poly.area / k))
    out = []
    for x in np.arange(x0 + step / 2, x1, step):
        for y in np.arange(y0 + step / 2, y1, step):
            q = Point(x, y)
            if poly.contains(q) and poly.exterior.distance(q) >= edge_m:
                out.append((x, y))
    rp = poly.representative_point()
    out = [(rp.x, rp.y)] + out[:k]
    z = lambda x, y: pts[int(np.argmin(np.hypot(pts[:, 0] - x, pts[:, 1] - y))), 2]   # noqa: E731
    return [np.array([x, y, z(x, y)]) for x, y in out]


# ---------------------------------------------------------------- 확인 그림
COLORS = {'sidewalk': (255, 170, 0), 'asphalt': (90, 90, 255), 'concrete': (0, 220, 220), 'unpaved': (180, 120, 60),
          'wall': (255, 0, 255), 'veg': (40, 160, 40), 'field': (200, 200, 60), 'roof': (120, 120, 120), 'car': (255, 255, 255), 'water': (0, 90, 200),
          'unk': (235, 235, 235)}                         # 미확인 구간 (JACK 1214)


def draw_check(path, rgb, lab, feats, cell):
    import cv2
    import numpy as np
    from PIL import Image, ImageDraw
    over = rgb.astype(np.float32).copy()
    for j, k in enumerate(KEYS):                          # 부대공 아닌 종류 = 옅게 (AI 영역 칸 그대로)
        m = lab == j
        if m.any() and k in ['veg', 'field', 'roof', 'car']:
            over[m] = over[m] * 0.75 + np.array(COLORS[k], np.float32) * 0.25
    for f in feats:                                       # 포장 = 남은 후보 다각형만 (거른 것 · 버린 것은 안 칠함)
        if f['kind'] == 'area':
            m = np.zeros(lab.shape, np.uint8)
            cv2.fillPoly(m, [np.round(f['_px']).astype(np.int32)], 1)
            m = m.astype(bool)
            over[m] = over[m] * 0.55 + np.array(COLORS[f['cls']], np.float32) * 0.45
    im = Image.fromarray(over.clip(0, 255).astype(np.uint8))
    s = 1 if max(im.size) <= 3000 else 0.5
    if s != 1:
        im = im.resize((int(im.size[0] * s), int(im.size[1] * s)))
    dr = ImageDraw.Draw(im)
    for f in feats:
        px = [(float(x) * s, float(y) * s) for x, y in f['_px']]
        if f['kind'] == 'area':
            dr.polygon(px, outline=COLORS[f['cls']])
        elif f['cls'] == 'curb':                          # 포장 가장자리 후보 = 주황 (턱 보임 = 굵게 · JACK 1214)
            dr.line(px, fill=(255, 140, 0) if f['attrs'].get('cand') else (255, 0, 0), width=3 if not f['attrs'].get('cand') or f.get('height') else 2)
        elif f['cls'] == 'wall':
            dr.line(px, fill=(255, 0, 255) if f['attrs'].get('edge') == 'top' else (0, 200, 255), width=4)
    # 범례
    y = 8
    for k, nm in [('sidewalk', '보도블록'), ('asphalt', '아스팔트'), ('concrete', '콘크리트'), ('unpaved', '비포장'), ('veg', '나무 · 풀'), ('field', '밭'),
                  ('roof', '건물'), ('car', '차')]:
        dr.rectangle([8, y, 26, y + 14], fill=COLORS[k]); dr.text((32, y), k, fill=(255, 255, 255)); y += 18
    dr.line([(8, y + 7), (26, y + 7)], fill=(255, 0, 0), width=3); dr.text((32, y), 'curb', fill=(255, 255, 255)); y += 18
    dr.line([(8, y + 7), (26, y + 7)], fill=(255, 0, 255), width=4); dr.text((32, y), 'wall top', fill=(255, 255, 255)); y += 18
    dr.line([(8, y + 7), (26, y + 7)], fill=(0, 200, 255), width=4); dr.text((32, y), 'wall bottom', fill=(255, 255, 255)); y += 18
    dr.line([(8, y + 7), (26, y + 7)], fill=(255, 140, 0), width=3); dr.text((32, y), 'curb cand', fill=(255, 255, 255)); y += 18
    dr.rectangle([8, y, 26, y + 14], fill=COLORS['unk']); dr.text((32, y), 'unknown', fill=(255, 255, 255))
    im.save(path)


# ---------------------------------------------------------------- 실행
def run(a):
    import cv2
    import numpy as np
    origin = [float(v) for v in a.origin.split(',')]
    models = json.loads(a.models)
    dbg = a.debug
    if dbg:
        os.makedirs(dbg, exist_ok=True)
    tm = {}
    say(1, 'AI 모델 읽기')
    t = time.time()
    M = Models(models)
    tm['모델 읽기'] = time.time() - t
    log('모델 읽음 · %s · %s' % (M.dev, M.torch.cuda.get_device_name(0) if M.dev == 'cuda' else 'CPU'))
    say(5, '정사 · 3D 면 읽기')
    t = time.time()
    rgb, valid, x0, y1, c0, _ = read_ortho(a.project, a.cell)
    zm = core = None
    if a.zone:                                            # 임시점용 영역만 (JACK 1127 «관로를 불러왔을 때 · 터파기 임시점용에 걸린 것만»)
        rgb, valid, x0, y1, zm, core = zone_crop(a.zone, rgb, valid, x0, y1, a.cell)
    dsm, dsm_src = mesh_dsm(a.project, origin, x0, y1, a.cell, valid.shape)
    tm['정사 · DSM'] = time.time() - t
    log('정사 %d×%d (원래 %.1f cm → %.1f cm) · DSM = %s · 빈칸 %.1f%%' % (
        valid.shape[1], valid.shape[0], 100 * c0, 100 * a.cell, dsm_src, 100 * float(np.isnan(dsm)[valid].mean())))
    t = time.time()
    dl = [] if dbg else None
    lab0, mx0, curb_ai, wall_ai, nmask, ntile = segment_ortho(M, rgb, valid, a.cell, dbg=dl, zone=zm)
    tm['영역 찾기'] = time.time() - t
    vz = valid & zm if zm is not None else valid          # 결과 = 영역 (+ 여유) 안만
    lab, mx = label_map(lab0, mx0, vz, a.cell)
    cover = {k: round(float((lab == j).sum()) * a.cell ** 2, 1) for j, k in enumerate(KEYS)}
    log('영역 %d개 (타일 %d) · 넓이 m² %s' % (nmask, ntile, cover))
    lab_ai = lab.copy()                                   # 조각 판정 전 (미확인 구간 «AI 추정» 글에 씀)
    fill = {'m2': 0.0, 'n': 0, 'by': {}}
    log('정사 AI 연석 상자 %.1f m² (근거 칸 · 선은 DSM 으로)' % (float(curb_ai.sum()) * a.cell ** 2))
    PS, judged, who, pnames = None, None, None, []      # judged = 원본 사진이 «포장 아님» 으로 확신한 칸 (정사로 안 채움)
    pho = {'used': False}
    stamp = time.strftime('%m%d%H%M%S')
    if core is not None and a.photos and os.path.exists(a.photos):   # 원본 사진 조각 먼저 (JACK 1214 · 정사보다 선명)
        say(55, '원본 사진 조각 판정')
        t = time.time()
        PS = Patches(a.photos)
        pm2, pn, pby, judged, who, pnames = photo_fill(M, PS, valid, lab, mx, core, x0, y1, a.cell)
        tm['원본 사진 판정'] = time.time() - t
        pho = {'used': True, 'patches': len(PS.items), 'judged': pn, 'fill_m2': round(pm2, 1), 'by': pby, 'no_m2': round(float((judged & core).sum()) * a.cell ** 2, 1)}
        pho.update(PS.info)
        log('원본 사진 조각 %d자리 · 판정 %d개 → 채움 %.1f m² %s · 포장 아님 확신 %.1f m²' % (len(PS.items), pn, pm2, pby, pho['no_m2']))
    if core is not None:                                  # 임시점용 띠 안 빈 칸 = 2 m 조각마다 CLIP (JACK 1214 · 타일 끝 잘림 보완)
        say(56, '빈 칸 조각 판정')
        t = time.time()
        fm2, fn, fby = patch_fill(M, rgb, valid, lab, mx, core, dsm, a.cell, skip=judged)
        fill = {'m2': round(fm2, 1), 'n': fn, 'by': fby}
        tm['조각 판정'] = time.time() - t
        log('조각 판정 %d개 → 채움 %.1f m² %s' % (fn, fm2, fby))
    say(58, '영역 다각형 · 연석 · 석축')
    t = time.time()
    feats = area_features(lab, mx, dsm, x0, y1, a.cell, origin)
    feats, nd = area_filter(feats, valid.shape, a.cell)
    log('포장 영역 %d개 (거침 · 외딴 뭉툭 %d개 버림)' % (len(feats), nd))
    if PS is not None and who is not None:
        pho['areas'] = photo_tag_areas(feats, who, pnames, PS, a.project, stamp, x0, y1, a.cell)
    cand = []
    if np.isfinite(dsm).any():
        curbs = curb_lines(lab, mx, dsm, curb_ai, x0, y1, a.cell, origin)
        if core is not None:                              # 포장 가장자리 = 연석 후보 (JACK 1214)
            cand = edge_curbs(feats, lab, dsm, vz, core, curbs, x0, y1, a.cell, origin)
            log('연석 후보 (포장 가장자리) %d개 · %.1f m · 높이 차 보임 %d개' % (len(cand), sum(f['attrs']['length'] for f in cand),
                                                         sum(1 for f in cand if f['height'])))
            if PS is not None and cand:                   # 원본 사진으로 연석 확인 (JACK 1214)
                t = time.time()
                cand, pc_n, pc_seen, pc_drop = photo_curbs(M, PS, cand, a.project, stamp, x0, y1, a.cell)
                tm['원본 사진 연석'] = time.time() - t
                pho.update(curb_checked=pc_n, curb_seen=pc_seen, curb_drop=pc_drop)
                log('원본 사진 연석 확인 %d개 → 보임 %d · 버림 %d' % (pc_n, pc_seen, pc_drop))
            curbs = curbs + cand
        dg = read_grid(os.path.join(a.project, '결과물', 'DTM.tif'), x0, y1, a.cell, valid.shape)
        paved = np.isin(lab, [KEYS.index(k) for k in AREA]).astype(np.uint8)
        near = (cv2.distanceTransform(1 - paved, cv2.DIST_L2, 5) * a.cell <= NEAR_M) if paved.any() else None
        log('석축 거르기: DTM %s · 포장 둘레 %s' % ('있음 (%.2f m)' % dg[1] if dg else '없음', '%d m' % NEAR_M if near is not None else '없음 (포장 못 찾음 → 전부)'))
        walls = wall_lines(lab, dsm, wall_ai, vz, x0, y1, a.cell, origin, dtm=dg[0] if dg else None, near=near)
    else:                                                 # 높이 자료 없음 → 영역만
        log('높이 자료(3D 면 · 지면.tif) 없음 → 연석 · 석축 선은 못 찾음')
        curbs, walls = [], []
    feats += curbs + walls
    tm['선 찾기'] = time.time() - t
    log('영역 다각형 %d · 연석 선 %d (%.0f m) · 석축 선 %d' % (len(feats) - len(curbs) - len(walls), len(curbs),
                                                     sum(f['attrs']['length'] for f in curbs), len(walls)))
    n360 = 0
    if a.p360:
        say(80, '360 사진 근거')
        t = time.time()
        try:
            P = Pano360(a.p360)
            inside = [s for s in P.shots if x0 - 40 < s['E'] < x0 + valid.shape[1] * a.cell + 40 and y1 - valid.shape[0] * a.cell - 40 < s['N'] < y1 + 40]
            log('360 사진 %d장 중 매핑 범위 (±40 m) %d장' % (len(P.shots), len(inside)))
            if inside:
                n360 = evidence_360(M, P, feats, origin, dbg)
        except Exception as ex:                           # noqa: BLE001 — 360 이 안 돼도 정사 · DSM 결과는 남김
            log('360 근거 실패 (%s) → 정사 · DSM 결과만' % ex)
        tm['360 근거'] = time.time() - t
        log('360 근거 붙인 후보 %d / %d' % (n360, len(feats)))
    pairs = {}
    for f in feats:                                       # 석축 위 · 아래 선은 같은 신뢰도 (하나만 남지 않게)
        if '_pair' in f:
            pairs.setdefault(f['_pair'], []).append(f)
    for fs in pairs.values():
        c = round(sum(f['conf'] for f in fs) / len(fs), 2)
        for f in fs:
            f['conf'] = c
    n_all = len(feats)
    feats = [f for f in feats if f['conf'] >= MIN_CONF]
    log('신뢰도 %.2f 아래 %d개 버림 → 후보 %d' % (MIN_CONF, n_all - len(feats), len(feats)))
    unk, grow = [], {}
    if core is not None:                                  # 미확인 구간 = 영역 − 인식된 넓이 − 사람이 고른 넓이 (JACK 1214 · 신뢰도 문턱과 무관)
        keep = np.zeros(valid.shape, bool)
        if a.keep and os.path.exists(a.keep):
            kj = json.load(open(a.keep, encoding='utf-8')); kp = kj.get('polys', [])
            keep = poly_mask(kp, x0, y1, a.cell, valid.shape)
        else:
            kj, kp = {}, []
        here = lambda P: _union([[(q[0] - origin[0], q[1] - origin[1]) for q in p] for p in P])     # noqa: E731
        KG, ZG = here(kp), here(json.load(open(a.zone, encoding='utf-8'))['polys'])
        gx0, gy1 = x0 - origin[0], y1 - origin[1]
        feats = cut_keep(feats, KG, ZG, dsm, gx0, gy1, a.cell)
        unk = unknown_areas(core, valid, feats, keep, lab_ai, dsm, x0, y1, a.cell, origin, photo_no=judged)
        log('미확인 구간 %d개 · %.1f m² (임시점용 %.1f m² · 사람이 고른 넓이 %.1f m² 뺌)' % (
            len(unk), sum(f['attrs']['area'] for f in unk), float(core.sum()) * a.cell ** 2, float((keep & core).sum()) * a.cell ** 2))
        oks = [(i, here([p])) for p, i in zip(kp, kj.get('ids', [])) if i]                 # 맞음으로 고른 것 (해당 없음 · 아님은 안 넓힘)
        feats = fill_gaps(feats + unk, KG, ZG, dsm, gx0, gy1, a.cell, kp=oks, grow=grow)
        feats = trim_cands(same_pave(feats, rgb, dsm, gx0, gy1, a.cell), KG)
        unk = [f for f in feats if f['cls'] == 'unk']
    if dbg:
        draw_check(os.path.join(dbg, '확인_정사.png'), rgb, lab, feats, a.cell)
        with open(os.path.join(dbg, 'dets.json'), 'w', encoding='utf-8') as fp:
            json.dump(dl, fp, ensure_ascii=False)
    for f in feats:
        f.pop('_px', None); f.pop('_pair', None); f.pop('_rough', None)
    gpu = {}
    if M.dev == 'cuda':
        gpu = {'name': M.torch.cuda.get_device_name(0), 'peak_gb': round(M.torch.cuda.max_memory_allocated() / 1e9, 2)}
    res = {'features': feats, 'keep_cut': core is not None, 'keep_grow': grow, 'run': {'sec': {k: round(v, 1) for k, v in tm.items()}, 'total_sec': round(time.time() - T0, 1),
                                      'device': M.dev, 'gpu': gpu, 'cell': a.cell, 'dsm': dsm_src, 'masks': nmask, 'tiles': ntile,
                                      'cover_m2': cover, 'n360': n360, 'models': models,
                                      'fill': fill, 'unk_n': len(unk), 'unk_m2': round(sum(f['attrs']['area'] for f in unk), 1),   # JACK 1214
                                      'photo': pho, 'ortho_cell': round(c0, 4),
                                      'curb_cand': [len([f for f in feats if f['attrs'].get('cand')]),
                                                    round(sum(f['attrs']['length'] for f in feats if f['attrs'].get('cand')), 1)]}}
    with open(a.out, 'w', encoding='utf-8') as fp:
        json.dump(res, fp, ensure_ascii=False)
    log('끝 · 후보 %d · 시간 %s · 그래픽 메모리 최대 %s GB' % (len(feats), res['run']['sec'], gpu.get('peak_gb', '-')))


def main(argv=None):
    ap = argparse.ArgumentParser()
    sub = ap.add_subparsers(dest='cmd')
    f = sub.add_parser('fetch')
    f.add_argument('--models', required=True)
    r = sub.add_parser('run')
    r.add_argument('--project', required=True)
    r.add_argument('--origin', required=True)
    r.add_argument('--out', required=True)
    r.add_argument('--cell', type=float, default=0.05)
    r.add_argument('--models', required=True)
    r.add_argument('--p360', default=None)
    r.add_argument('--debug', default=None)
    r.add_argument('--zone', default=None, help='임시점용 영역 json {polys: [[[E, N], …], …]} · 없으면 정사 전체')
    r.add_argument('--keep', default=None, help='사람이 이미 고른 넓이 json {polys: …} (도면 좌표 · 미확인에서 뺌 · JACK 1214)')
    r.add_argument('--photos', default=None, help='원본 사진 조각 목록 patches.json (ai_photo.py · JACK 1214) · 없으면 정사영상만')
    a = ap.parse_args(argv)
    try:
        sys.stdout.reconfigure(encoding='utf-8', errors='replace')
    except (AttributeError, ValueError):
        pass
    if a.cmd == 'fetch':
        fetch(json.loads(a.models))
        return 0
    if a.cmd == 'run':
        run(a)
        return 0
    return 2


if __name__ == '__main__':
    sys.exit(main())
