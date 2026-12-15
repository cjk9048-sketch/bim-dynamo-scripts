"""AI 부대공 · 원본 드론 사진 조각 (JACK 1214 «정사영상만이 아니라 원본 사진으로 판단»).

프로그램 쪽 파이썬에서 돎 (ai_budae.run 이 엔진을 띄우기 전에 부름) — 매핑 카메라 자료 (work/sparse_txt · db.db) 와
원본 사진 폴더가 있어야 함. 엔진 (ai_worker · AI 환경 파이썬) 은 여기서 쓴 조각 그림 + 목록 json 만 읽음.

  자리 = 임시점용 띠 가운데 선을 따라 2 m 마다 (조각 하나 = 땅 8 m 네모 · 띠 폭 전체 + 둘레)
  사진 = 그 자리를 본 사진 중 점수 가장 좋은 것 (photo_at.photos_at 과 같은 점수) + 가장 비스듬히 본 것 하나 (턱 옆면)
  조각 = 땅 네모 (북쪽 위 · 칸 3 cm ≈ 원본 화소) 로 펴서 자름 — 땅 높이 (data/지면.tif) 를 따라 9 × 9 마디를 사진에 투영 → 사이는 선형
         → 엔진은 조각 화소 ↔ 땅 좌표를 (e0, n1, cell) 만으로 셈 (정사영상과 같은 꼴 · 해상도만 원본)
  맞춤 = 조각마다 정사영상과 상관으로 자리 차이 (de, dn) 를 재어 남김 (엔진 칸이 정사 기준 · 상관 ≥ 0.6 · 1.5 m 안만)
  알림 = 원본 한 화소 (카메라 거리 ÷ 초점 화소) 가 3 cm 넘음 · 사진 숙인 각이 모두 −75° 아래 (수직 촬영) → «연석 판정 신뢰 낮음»
"""
from __future__ import annotations

import json
import math
import os
import time

import numpy as np

STEP_M = 2.0            # 띠 가운데 선 위 자리 간격
SIZE_M = 8.0            # 조각 한 변 (땅)
CELL_M = 0.03           # 조각 칸 (≈ 원본 화소 · 110 m 촬영 2.9 cm)
NODES = 9               # 투영 마디 (한 변)
GSD_WARN = 0.03         # 원본 한 화소가 이보다 크면 알림
PITCH_WARN = -75.0      # 숙인 각이 모두 이 아래 (더 수직) 면 알림


def _ground(project, origin_z):
    """data/지면.tif (+ tfw · 표고) → (E, N) → 표고 함수 · 없으면 원점 높이."""
    from PIL import Image
    p = os.path.join(project, 'data', '지면.tif')
    try:
        Image.MAX_IMAGE_PIXELS = None
        A = np.asarray(Image.open(p), np.float32)
        w = [float(x) for x in open(p[:-4] + '.tfw').read().split()]
    except (OSError, ValueError):
        return lambda E, N: np.full(np.shape(E), origin_z, float)
    gc, gxc, gyc = w[0], w[4], w[5]
    A = np.where(A <= -9998, np.nan, A)
    med = float(np.nanmedian(A)) if np.isfinite(A).any() else origin_z
    A = np.nan_to_num(A, nan=med)

    def f(E, N):
        c = np.clip((np.asarray(E, float) - gxc) / gc, 0, A.shape[1] - 1.001)
        r = np.clip((gyc - np.asarray(N, float)) / gc, 0, A.shape[0] - 1.001)
        c0, r0 = np.floor(c).astype(int), np.floor(r).astype(int)
        fc, fr = c - c0, r - r0
        return (A[r0, c0] * (1 - fr) * (1 - fc) + A[r0 + 1, c0] * fr * (1 - fc) + A[r0, c0 + 1] * (1 - fr) * fc + A[r0 + 1, c0 + 1] * fr * fc)
    return f


class _ToModel:
    """(E, N, 표고) 여럿 → 모델 좌표 · ECEF · 위쪽 벡터 (변환기는 한 번만 만듦 · photo_at.enh_to_ecef 와 같은 식)."""

    def __init__(self, m):
        import pyproj
        pyproj.network.set_network_enabled(True)
        self.m = m
        self.t1 = pyproj.Transformer.from_crs(m['crs'], 'EPSG:4326', always_xy=True)
        self.t2 = pyproj.Transformer.from_crs('EPSG:4326+3855', 'EPSG:4979', always_xy=True)
        self.t3 = pyproj.Transformer.from_crs('EPSG:4979', 'EPSG:4978', always_xy=True)

    def __call__(self, E, N, H):
        from .mapping import gcp_inv
        E, N, H = gcp_inv(self.m.get('gcp'), np.asarray(E, float), np.asarray(N, float), np.asarray(H, float))   # GCP 보정 뒤 → 보정 전 (JACK 1215)
        lon, lat = self.t1.transform(np.asarray(E, float), np.asarray(N, float))
        _, _, hel = self.t2.transform(lon, lat, np.asarray(H, float))
        if not np.isfinite(hel).all():
            raise RuntimeError('표고 변환 실패 (EGM2008 지오이드 파일 · 인터넷 확인)')
        x, y, z = self.t3.transform(lon, lat, hel)
        P = np.stack([x, y, z], -1)
        X = (P - self.m['t']) @ self.m['R'] / self.m['s']
        la, lo = np.radians(lat), np.radians(lon)
        up = np.stack([np.cos(la) * np.cos(lo), np.cos(la) * np.sin(lo), np.sin(la)], -1)
        return X, P, up


def _proj(m, i, X):
    """사진 i 에 모델 점들 X (…, 3) 투영 → u, v, r2, ok."""
    from .ortho import _project
    c = int(m['cid'][i])
    xc = X @ m['Rq'][i].T + m['Tq'][i]
    return _project(xc[..., 0], xc[..., 1], xc[..., 2], m['cams'][c], m['r2m'][c], 4)


def _ortho_matcher(project):
    """정사영상 (결과물/정사영상.tif) 에 조각 자리 맞춤 → f(조각 회색 그림, e0, n1, size, cell) → (de, dn, 상관) · 정사 없으면 None.
    엔진 칸은 정사영상 기준 — 1214 실측: 원본 사진 조각 ↔ 정사 어긋남 가운데값 0.15 m (비스듬한 사진 0.26 m · 한 자리 0.8 m)."""
    import cv2
    from PIL import Image
    p = os.path.join(project, '결과물', '정사영상.tif')
    try:
        Image.MAX_IMAGE_PIXELS = None
        im = Image.open(p)
        w = [float(x) for x in open(p[:-4] + '.tfw').read().split()]
    except (OSError, ValueError):
        return None
    c0, xl, yt = w[0], w[4] - w[0] / 2, w[5] + w[0] / 2

    def f(g, e0, n1, size, cell):
        L = int(round((e0 - xl) / c0)); T = int(round((yt - n1) / c0)); n = int(round(size / c0))
        if L < 0 or T < 0 or L + n > im.size[0] or T + n > im.size[1]:
            return 0.0, 0.0, 0.0
        o = np.asarray(im.crop((L, T, L + n, T + n)).convert('L'), np.float32)
        if (o < 3).mean() > 0.2:
            return 0.0, 0.0, 0.0
        o = cv2.resize(o, (g.shape[1], g.shape[0]), interpolation=cv2.INTER_LINEAR)
        m = g.shape[0] // 4
        r = cv2.matchTemplate(o, g[m:-m, m:-m].astype(np.float32), cv2.TM_CCOEFF_NORMED)
        _, cc, _, loc = cv2.minMaxLoc(r)
        return (loc[0] - m) * cell, -(loc[1] - m) * cell, float(cc)
    return f


def _centers(polys, step):
    """임시점용 다각형 → 띠 가운데 선 위 자리 [(E, N)] (네모 = 짧은 두 변 가운데를 잇는 선 · 그 밖 다각형 = 무게중심)."""
    out = []
    for p in polys:
        q = np.asarray(p, float)[:, :2]
        if len(q) == 4:
            a, b = (q[0] + q[3]) / 2, (q[1] + q[2]) / 2
            L = float(np.hypot(*(b - a)))
            n = max(1, int(math.ceil(L / step)))
            out += [tuple(a + (b - a) * (k + 0.5) / n) for k in range(n)]
        elif len(q) >= 3:
            out.append(tuple(q.mean(0)))
    return out


def make_patches(project, zone_path, out_dir, step=STEP_M, size=SIZE_M, cell=CELL_M, say=None):
    """→ {ok, json, n, …} · 못 쓰면 {ok: False, msg} (멈추지 않음 — 엔진은 정사영상으로)."""
    import cv2
    from . import photo_at
    t0 = time.time()
    pdir = photo_at.photos_dir(project)
    if not pdir:
        return {'ok': False, 'msg': '원본 사진 폴더 없음'}
    try:
        m = photo_at._model(project)
    except FileNotFoundError:
        return {'ok': False, 'msg': '카메라 자료 없음 (work 폴더)'}
    polys = [p for p in json.load(open(zone_path, encoding='utf-8')).get('polys', []) if isinstance(p, list) and len(p) >= 3]
    C = _centers(polys, step)
    if not C:
        return {'ok': False, 'msg': '임시점용 영역 없음'}
    try:
        org = json.loads(open(os.path.join(project, 'data', 'mapping.js'), encoding='utf-8').read().split('=', 1)[1].strip().rstrip(';'))['origin']
    except (OSError, ValueError, KeyError, IndexError):
        org = [0, 0, 0]
    gz = _ground(project, float(org[2]) if len(org) > 2 else 0.0)
    tm = _ToModel(m)
    E = np.array([c[0] for c in C]); N = np.array([c[1] for c in C]); H = gz(E, N)
    X, P, up = tm(E, N, H)
    nph = len(m['names'])
    fx = np.array([m['cams'][int(c)][2] for c in m['cid']])
    # 자리마다 사진 점수 (photo_at.photos_at 과 같은 식) · 조각 네 귀도 사진 안이어야
    h2 = size / 2
    cornE = E[:, None] + np.array([-h2, h2, h2, -h2]); cornN = N[:, None] + np.array([h2, h2, -h2, -h2])
    Xc, _, _ = tm(cornE.ravel(), cornN.ravel(), gz(cornE.ravel(), cornN.ravel()))
    Xc = Xc.reshape(len(C), 4, 3)
    pick = []
    for k in range(len(C)):
        d = m['Ce'] - P[k]
        vert = d @ up[k]
        horiz = np.linalg.norm(d - vert[:, None] * up[k], axis=1)
        cosz = np.clip(-(m['Ae'] @ up[k]), -1, 1)
        cand = []
        for i in range(nph):
            if vert[i] <= 0.5:
                continue
            u, v, r2, ok = _proj(m, i, X[k])
            if not ok:
                continue
            uc, vc, _, okc = _proj(m, i, Xc[k])
            if not np.all(okc):
                continue
            rc = math.sqrt(float(r2) / m['r2m'][int(m['cid'][i])])
            slope = horiz[i] / vert[i]
            score = slope + 0.5 * rc + 0.5 * math.sqrt(max(0.0, 1 - cosz[i] ** 2)) / max(cosz[i], 0.05)
            cand.append((score, i, slope, float(np.linalg.norm(d[i]))))
        cand.sort()
        cand = [c for c in cand if os.path.exists(os.path.join(pdir, m['names'][c[1]]))]
        if not cand:
            pick.append([])
            continue
        best = cand[0]
        obl = max((c for c in cand[1:] if c[2] <= 1.0), key=lambda c: c[2], default=None)
        sel = [(best, 'best')] + ([(obl, 'obl')] if obl and obl[2] >= best[2] + 0.15 else [])
        pick.append(sel)
    # 사진마다 한 번 읽어 그 사진을 쓰는 조각을 모두 자름
    os.makedirs(out_dir, exist_ok=True)
    for fn in os.listdir(out_dir):
        if fn.endswith('.png'):
            os.remove(os.path.join(out_dir, fn))
    by = {}
    for k, sel in enumerate(pick):
        for (sc, i, slope, dist), kind in sel:
            by.setdefault(i, []).append((k, kind, slope, dist))
    npx = int(round(size / cell))
    g = np.linspace(-h2, h2, NODES)
    items = [{'E': round(float(E[k]), 3), 'N': round(float(N[k]), 3), 'H': round(float(H[k]), 3), 'e0': round(float(E[k] - h2), 3),
              'n1': round(float(N[k] + h2), 3), 'files': []} for k in range(len(C))]
    used = sorted(by)
    om = _ortho_matcher(project)
    shifts = []
    for j, i in enumerate(used):
        if say:
            say(100.0 * j / max(1, len(used)), '원본 사진 조각 · 사진 %d / %d' % (j + 1, len(used)))
        nm = m['names'][i]
        img = cv2.imdecode(np.fromfile(os.path.join(pdir, nm), np.uint8), cv2.IMREAD_COLOR | cv2.IMREAD_IGNORE_ORIENTATION)
        if img is None:
            continue
        for k, kind, slope, dist in by[i]:
            GE, GN = np.meshgrid(E[k] + g, N[k] - g)                    # 위 = 북쪽
            Xg, _, _ = tm(GE.ravel(), GN.ravel(), gz(GE.ravel(), GN.ravel()))
            u, v, _, _ = _proj(m, i, Xg.reshape(NODES, NODES, 3))
            mu = cv2.resize(u.astype(np.float32), (npx, npx), interpolation=cv2.INTER_LINEAR)
            mv = cv2.resize(v.astype(np.float32), (npx, npx), interpolation=cv2.INTER_LINEAR)
            # resize 는 끝 마디를 가장자리 화소 가운데에 두지 않음 → 마디 사이 선형이면 칸 가운데 기준 오차 < 반 칸 (1.5 cm) — 그대로 씀
            pt = cv2.remap(img, mu, mv, cv2.INTER_LINEAR, borderMode=cv2.BORDER_CONSTANT, borderValue=(0, 0, 0))
            f = 'p%03d_%s.png' % (k, 'a' if kind == 'best' else 'b')
            cv2.imencode('.png', pt)[1].tofile(os.path.join(out_dir, f))
            q = {'f': f, 'photo': nm, 'kind': kind, 'slope': round(float(slope), 3), 'gsd': round(dist / float(fx[i]), 4)}
            if om is not None:                           # 정사영상에 맞춤 (상관 ≥ 0.6 · 1.5 m 안만 · 아니면 그대로)
                de, dn, cc = om(cv2.cvtColor(pt, cv2.COLOR_BGR2GRAY), items[k]['e0'], items[k]['n1'], size, cell)
                if cc >= 0.6 and math.hypot(de, dn) <= 1.5:
                    q.update(de=round(de, 3), dn=round(dn, 3), cc=round(cc, 2))
                    shifts.append(math.hypot(de, dn))
            items[k]['files'].append(q)
    for it in items:
        it['files'].sort(key=lambda q: q['kind'] != 'best')
    # 촬영 조건 (원본 한 화소 · 숙인 각)
    gsd = [q['gsd'] for it in items for q in it['files'] if q['kind'] == 'best']
    pitches = []
    try:
        from .mapping import photo_info
        for i in used:
            pi = photo_info(os.path.join(pdir, m['names'][i]))
            if pi and pi.get('pitch') is not None:
                pitches.append(float(pi['pitch']))
    except Exception:                                   # noqa: BLE001 — 숙인 각을 못 읽어도 조각은 씀
        pass
    warn = []
    gm = float(np.median(gsd)) if gsd else 0.0
    vert_only = bool(pitches) and max(pitches) < PITCH_WARN
    if gm > GSD_WARN or vert_only:
        why = []
        if vert_only:
            why.append('수직 촬영 (숙인 각 %.0f° ~ %.0f°)' % (min(pitches), max(pitches)))
        if gm > GSD_WARN:
            why.append('고도 (원본 한 화소 %.1f cm)' % (100 * gm))
        warn.append('연석 판정 신뢰 낮음 · ' + ' · '.join(why))
    n_ok = sum(1 for it in items if it['files'])
    info = {'cell': cell, 'size_m': size, 'step_m': step, 'items': items, 'gsd_med': round(gm, 4), 'n_photos': len(used),
            'pitch': [round(min(pitches), 1), round(max(pitches), 1)] if pitches else None, 'warn': warn, 'sec': round(time.time() - t0, 1),
            'dir': os.path.basename(pdir), 'shift_med': round(float(np.median(shifts)), 3) if shifts else None, 'shift_n': len(shifts)}
    jp = os.path.join(out_dir, 'patches.json')
    with open(jp, 'w', encoding='utf-8') as fp:
        json.dump(info, fp, ensure_ascii=False)
    if not n_ok:
        return {'ok': False, 'msg': '임시점용 자리를 본 원본 사진 없음'}
    return {'ok': True, 'json': jp, 'n': n_ok, 'n_all': len(items), 'n_photos': len(used), 'gsd_med': gm, 'pitch': info['pitch'],
            'warn': warn, 'sec': info['sec'], 'shift_med': info['shift_med'], 'shift_n': len(shifts)}
