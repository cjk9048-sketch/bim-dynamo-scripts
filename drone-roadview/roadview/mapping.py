"""경사촬영 사진 → 3D 매핑 (JACK 1125 · DJI Terra 대체 · 드론 로드뷰 안).

차례 (1125 80장 시험으로 정함 · AI\\drone-mapping\\README.md):
  COLMAP 4.2.1  특징점(GPU) → GPS 이웃 맞추기(GPU) → RTK 위치 카메라 풀기(pose_prior_mapper) → 왜곡 펴기
  OpenMVS 2.4.0 촘촘한 점구름 → 3D 면 (CPU — CUDA 판은 RTX 50 커널 없음)
  OpenMVS       질감 (1126 · 조각마다 · 원본 크기 사진 · 이음 고르기는 끄고 조각 색 맞춤 — 예전 «좌표 어긋남» 은 이음 고르기가
                면 자리를 까맣게 칠한 것) · 안 되는 조각만 COLMAP mesh_texturer
  → 도면 좌표 (EPSG:5186 + EGM2008 표고) → 3D 보기 자료 · 정사영상 · DSM (GeoTIFF + tfw + prj) · Civil 3D 지표면 (LandXML)

    python -m roadview.mapping 사진폴더 --out 결과폴더 [--quality fast|normal|fine] [--names 목록.txt]
"""
from __future__ import annotations

import argparse
import ctypes
import glob
import json
import math
import os
import re
import shutil
import sqlite3
import struct
import subprocess
import sys
import time
import warnings
from pathlib import Path

import numpy as np

from . import trace

NO_WINDOW = 0x08000000 if os.name == 'nt' else 0
CRS = 'EPSG:5186'
PIPELINE_VERSION = '4'      # 2 = 3D 면 세모 한도 · 3 = 사진 많으면 전역 카메라 풀기 · 4 = 조각 질감      # 차례 · 옵션을 바꾸면 올림 → 지난번 중간 자료를 다시 쓰지 않음
# 품질: 질감용 사진 크기 · 특징점 사진 크기 (점구름은 질감용의 절반 · normal = 1125 80장 시험 값)
QUALITY = {'fast': (1320, 2000), 'normal': (2640, 3200), 'fine': (5280, 4000)}
QUALITY_NAME = {'fast': '단순', 'normal': '보통', 'fine': '정밀'}   # JACK 1126: 빠르게 → 단순
# 3D 보기 면 세모 수 한도 (보기 전용 · 정사 · DSM · 지표면은 점구름 그대로라 정확도는 안 바뀜 — 설계서 10.4)
TARGET_FACES = {'fast': 1000000, 'normal': 3000000, 'fine': 6000000}
# 점구름 깊이 지도 폭(px) — 측량용(정사 · DSM · DTM · LAS) / 3D 만 (모양은 한 단계 덜 촘촘 · 질감은 QUALITY 폭 그대로)
# OpenMVS 는 640 px 아래로 안 줄임 (--min-resolution) → 빠르게는 둘이 같음
DENSE_PX_SURVEY = {'fast': 660, 'normal': 1320, 'fine': 2640}
DENSE_PX_MESH = {'fast': 660, 'normal': 660, 'fine': 1320}
# 화면 · 기록에 보이는 단계 이름 (stages.json 열쇠는 그대로) — «점구름» 이 LAS 를 만드는 줄로 보여 바꿈 (JACK 1126)
STAGE_LABEL = {'점구름 준비': '모양 계산 준비', '점구름': '모양 계산 (3D 만들기용)', '측량 점구름': '측량용 모양 계산',
               '3D 면': '3D 면 만들기', '질감': '질감 입히기', '결과물': '결과물 만들기', '가우시안': '가우시안 스플래팅'}
OUTPUTS = ['mesh', 'ortho', 'dsm', 'dtm', 'las', 'contour', 'gs']
OUTPUT_NAME = {'mesh': '3D 모델', 'ortho': '정사영상', 'dsm': 'DSM', 'dtm': 'DTM', 'las': '점구름(LAS)', 'contour': '등고선 DXF',
               'gs': '가우시안 스플래팅'}     # gs = gsplat.py (Brush · JACK 1126)
DTM_CELL = 0.5             # DTM 격자 m (기본 · 매핑 화면 DEM «크기(스케일)» = --dem-cell)
FEAT_MUL = {'high': 1.5, 'normal': 1.0, 'low': 0.5}       # 특징 포인트 밀도 = 특징점 사진 크기 배수 (QUALITY 둘째 값 ×)
ORTHO_RES_MUL = {'high': 1.0, 'mid': 2.0, 'low': 4.0}     # 정사 해상도 = 사진 GSD × (높음 100 % · 중간 50 % · 낮음 25 %)
FEAT_NAME = {'high': '높음', 'normal': '보통', 'low': '낮음'}
ORTHO_RES_NAME = {'auto': '자동', 'high': '높음', 'mid': '중간', 'low': '낮음'}
MAX_TEX = 4096             # 보기 조각 질감 tex 한 변 최대 (늘 읽음 · 1126 8192 → 4096 · 가까운 조각은 tex_hi 로 바꿔 읽음)
MAX_TEX_HI = 16384         # 고해상도 질감 tex_hi 한 변 최대 (대부분 그래픽 한도 · OpenMVS 질감은 8192 안)
# 질감 사진 폭(px) — 원본 크기 (M4E 5280 · 1126 Terra 견줌: 2640 은 흐림) · 질감 방식이 바뀌면 질감 단계만 다시 (stages params 'tex')
TEX_PX = {'fast': 2640, 'normal': 5280, 'fine': 5280}
TEX_METHOD = 'mvs2'        # mvs1 = 조각마다 OpenMVS TextureMesh (보는 사진만) + 조각 색 맞춤 · 안 되면 그 조각만 COLMAP mesh_texturer
                           # mvs2 (1126 이음매) = + 나디르 먼저 · 선명하게 하기 끔 · 이음 가까이 섞기 (옛 결과는 질감만 다시)
GLOBAL_MIN = 50            # 이 장수 이상이면 전역 카메라 풀기 (1125: 394장 26분 → 10분 · 80장 209 → 53초 · RTK 어긋남 같음)
ENGINE_DIRS = [Path(os.environ.get('LOCALAPPDATA', str(Path.home()))) / 'DH.Roadview' / 'engines', Path(r'D:\매핑시험\engines')]
if os.environ.get('RV_ENGINE_DIRS'):          # 시험 · 다른 PC 흉내 (처음 내려받기) — ; 로 나눈 폴더들
    ENGINE_DIRS = [Path(x) for x in os.environ['RV_ENGINE_DIRS'].split(';') if x]
# 좌표계 고르기 (설계서 4.2 · 6.5) — 기본 = 중부원점 (회사 도면 · 그레이딩 · 로드뷰와 같게)
CRS_CHOICES = {'EPSG:5186': '중부원점 (Korea 2000 / Central Belt 2010)', 'EPSG:5185': '서부원점 (West Belt 2010)',
               'EPSG:5187': '동부원점 (East Belt 2010)', 'EPSG:5188': '동해(울릉)원점 (East Sea Belt 2010)', 'EPSG:5179': 'UTM-K (Unified CS)'}


def set_crs(crs):
    global CRS
    if crs not in CRS_CHOICES:
        raise ValueError('좌표계 %s 는 고를 수 없음 (%s)' % (crs, ', '.join(CRS_CHOICES)))
    CRS = crs


# GCP 보정 (JACK 1215 · data/gcp.json · 누적 하나) — to_5186_h 끝에서 모든 결과물에 같이 걸림 (3D · 정사 · DSM · DTM · LAS · 가우시안)
#   E' = s·(cosθ·E − sinθ·N) + tx · N' = s·(sinθ·E + cosθ·N) + ty · H' = s·H + tz  (θ = rot_deg · 반시계 · 위에서 봄)
GCP_FIX = None


def read_gcp(out, crs=None):
    """<out>/data/gcp.json → 누적 보정 {s, rot_deg, t, …} 또는 None (없음 · 깨짐 · 다른 좌표계로 만든 보정)."""
    try:
        d = json.load(open(os.path.join(out, 'data', 'gcp.json'), encoding='utf-8'))
        s, r, t = float(d['s']), float(d['rot_deg']), [float(v) for v in d['t']]
    except Exception:                                        # noqa: BLE001 — 손으로 고친 파일 하나에 작업 전체가 멈추지 않게
        return None
    if len(t) != 3 or not (s > 0) or not all(math.isfinite(v) for v in [s, r] + t):
        return None
    if crs and d.get('crs') and d['crs'] != crs:
        return None
    d.update(s=s, rot_deg=r, t=t)
    return d


def set_gcp(out):
    """결과 폴더의 GCP 보정을 전역에 (지금 좌표계 CRS 와 다르게 만든 보정은 안 씀) → 보정 또는 None."""
    global GCP_FIX
    GCP_FIX = read_gcp(out, CRS) if out else None
    return GCP_FIX


def gcp_fwd(fix, E, N, H):
    """보정 적용 (float64 · 배열 · 숫자 둘 다)."""
    if not fix:
        return E, N, H
    th = math.radians(fix['rot_deg']); c, sn = math.cos(th), math.sin(th); s = fix['s']; t = fix['t']
    return s * (c * E - sn * N) + t[0], s * (sn * E + c * N) + t[1], s * H + t[2]


def gcp_inv(fix, E, N, H):
    """보정 거꾸로 (원본 사진 보기 · 보정 없애기)."""
    if not fix:
        return E, N, H
    th = math.radians(fix['rot_deg']); c, sn = math.cos(th), math.sin(th); s = fix['s']; t = fix['t']
    x, y = E - t[0], N - t[1]
    return (c * x + sn * y) / s, (-sn * x + c * y) / s, (H - t[2]) / s


def gcp_compose(a, b):
    """a 다음 b (누적 = b ∘ a) → {s, rot_deg, t}. None = 보정 없음."""
    a = a or {'s': 1.0, 'rot_deg': 0.0, 't': [0.0, 0.0, 0.0]}
    b = b or {'s': 1.0, 'rot_deg': 0.0, 't': [0.0, 0.0, 0.0]}
    tx, ty, tz = gcp_fwd(dict(b, t=[0.0, 0.0, 0.0]), a['t'][0], a['t'][1], a['t'][2])
    return {'s': a['s'] * b['s'], 'rot_deg': a['rot_deg'] + b['rot_deg'],
            't': [tx + b['t'][0], ty + b['t'][1], tz + b['t'][2]]}


def gcp_text(fix):
    """정보.txt 한 줄 (보정 없으면 None)."""
    if not fix:
        return None
    if fix.get('auto') and not fix.get('n'):
        return '높이 자동 맞춤: %+.1f m (%s · 대략값 · 설계 전에 GCP 보정)' % (fix['t'][2], fix['auto'].get('src') or '지형')
    f = lambda v: '-' if v is None else '%.3f m' % float(v)    # noqa: E731
    return 'GCP 보정: 점 %s개 · 어긋남 RMS %s → %s · 배율 %.6f · 돌림 %.4f° (%s · data/gcp.json — 모든 결과물이 이 보정 뒤 좌표)' % (
        fix.get('n', '?'), f(fix.get('rms0')), f(fix.get('rms1')), fix['s'], fix['rot_deg'], fix.get('made') or '?')


ENGINE_URLS = {
    'colmap': 'https://github.com/colmap/colmap/releases/download/4.2.1/colmap-x64-windows-cuda.zip',
    'openmvs': 'https://github.com/cdcseacave/openMVS/releases/download/v2.4.0/OpenMVS_Windows_x64.zip',
}


def log(msg, fp=None):
    line = time.strftime('%H:%M:%S ') + msg
    print(line, flush=True)
    if fp:
        fp.write(line + '\n'); fp.flush()


# ---------------------------------------------------------------- 엔진
def find_engines():
    """(colmap.exe, openmvs 폴더) · 없으면 (None, None)."""
    for d in ENGINE_DIRS:
        c = d / 'colmap' / 'bin' / 'colmap.exe'
        m = d / 'openmvs'
        if c.exists() and (m / 'DensifyPointCloud.exe').exists():
            return str(c), str(m)
    return None, None


def install_engines(progress=print):
    """처음 한 번 엔진 내려받기 (%LOCALAPPDATA%\\DH.Roadview\\engines) · zip 만 (7z 없이)."""
    import urllib.request
    import zipfile
    dst = ENGINE_DIRS[0]
    dst.mkdir(parents=True, exist_ok=True)
    for name, url in ENGINE_URLS.items():
        tgt = dst / name
        key = {'colmap': 'colmap.exe', 'openmvs': 'DensifyPointCloud.exe'}[name]
        done = (tgt / 'bin' / key) if name == 'colmap' else (tgt / key)
        if done.exists():                          # 실행 파일이 있어야 다 된 것 (풀다 끊긴 폴더는 다시 · 1125 검토)
            continue
        z = dst / (name + '.zip')
        tmp = dst / (name + '.tmp')
        shutil.rmtree(tmp, ignore_errors=True)
        progress('엔진 내려받기 · %s' % name)
        progress('  주소 = %s' % url)
        try:
            with urllib.request.urlopen(url, timeout=60) as r, open(z, 'wb') as fp:
                tot = int(r.headers.get('Content-Length') or 0); got = 0; tl = time.time()
                while True:
                    b = r.read(1 << 20)
                    if not b:
                        break
                    fp.write(b); got += len(b)
                    if time.time() - tl >= 5:                  # 5초마다 (1209: 다른 PC 에서 «멈춤» 으로 보임 · 수백 MB)
                        tl = time.time()
                        progress('  엔진 내려받는 중 · %s %d MB%s' % (name, got >> 20, (' / %d MB' % (tot >> 20)) if tot else ''))
        except Exception as ex:
            progress('엔진 내려받기 실패 · %s · %s: %s → 인터넷 · 회사 보안(github.com 막힘) 확인' % (name, type(ex).__name__, ex))
            raise
        progress('  내려받음 · %s %d MB' % (name, got >> 20))
        progress('엔진 풀기 · %s' % name)
        with zipfile.ZipFile(z) as zf:
            zf.extractall(tmp)
        z.unlink()
        # 실행 파일이 든 폴더를 끌어올림 (OpenMVS zip = vc17\x64\Release\*.exe · COLMAP zip = bin\colmap.exe 가 바로)
        hit = next(iter(tmp.rglob(key)), None)
        if hit is None:
            raise RuntimeError('엔진 zip 안에 %s 없음' % key)
        src = hit.parent.parent if name == 'colmap' else hit.parent     # colmap 은 bin 의 위
        shutil.rmtree(tgt, ignore_errors=True)
        shutil.move(str(src), str(tgt))            # 다 푼 뒤 한 번에 제자리로
        shutil.rmtree(tmp, ignore_errors=True)
    return find_engines()


# ---------------------------------------------------------------- 사진
_XMP_KEYS = ('GpsLatitude', 'GpsLongitude', 'AbsoluteAltitude', 'RelativeAltitude', 'GimbalYawDegree', 'GimbalPitchDegree', 'RtkFlag', 'RtkStdLon', 'RtkStdLat', 'RtkStdHgt')


def _rtk_std(v):
    """드론이 사진마다 적은 추정 오차 (표준편차 m) → [수평, 높이] · 없거나 이상하면 None (JACK 1217 사진 목록 정확도)."""
    a = [v.get(k) for k in ('RtkStdLon', 'RtkStdLat', 'RtkStdHgt')]
    if any(q is None or not math.isfinite(q) or q < 0 for q in a) or not any(a):
        return None
    return [round(math.hypot(a[0], a[1]), 4), round(a[2], 4)]


def _exif_gps(path):
    """일반 GPS (EXIF) → (위도, 경도, 높이 또는 None, 기종) · 없으면 None (DJI 위치 정보가 없는 드론 · 옛 기종 · JACK 1217)."""
    try:
        from PIL import Image
        with Image.open(path) as im:
            ex = im.getexif(); g = ex.get_ifd(0x8825); model = str(ex.get(272) or '').strip().strip('\0')
        dg = lambda v: float(v[0]) + float(v[1]) / 60.0 + float(v[2]) / 3600.0      # noqa: E731
        la, lo = dg(g[2]), dg(g[4])
        la = -la if str(g.get(1, 'N')).upper().startswith('S') else la
        lo = -lo if str(g.get(3, 'E')).upper().startswith('W') else lo
        if not (math.isfinite(la) and math.isfinite(lo)) or (abs(la) < 1e-9 and abs(lo) < 1e-9) or abs(la) > 90 or abs(lo) > 180:
            return None
        al = float(g[6]) if g.get(6) is not None else None
        if al is not None and g.get(5) in (1, b'\x01'):
            al = -al
        return la, lo, al, model
    except Exception:                                    # noqa: BLE001 — 위치 없음 · 깨진 EXIF
        return None


def gps_mode(photos):
    """사진 묶음의 위치 방식 → 'rtk' (반 넘게 RTK 고정) · 'gps' (일반 드론 · 고정 안 됨) — 사람이 고르지 않고 사진으로 알아챔 (JACK 1217)."""
    return 'rtk' if photos and 2 * sum(p.get('rtk') == 50 for p in photos) >= len(photos) else 'gps'


def prior_std(photos):
    """카메라 풀기에 주는 사진 위치의 믿는 정도 (표준편차 m) → (수평, 높이). RTK = 5 · 10 cm (지금까지 값) · 일반 = 사진에 적힌 추정 오차 · 없으면 2 m."""
    if gps_mode(photos) == 'rtk':
        return 0.05, 0.1
    L = [p['std'] for p in photos if p.get('std')]
    if 2 * len(L) >= len(photos) and L:
        return max(0.05, float(np.median([q[0] for q in L]))), max(0.1, float(np.median([q[1] for q in L])))
    return 2.0, 2.0


def alt_is_relative(photos):
    """«고도» 칸에 이륙 기준 높이가 든 사진들인지 (매빅 에어 2 + 드론디플로이 실측 497장 모두 · 1217) → 표고로 쓰면 현장 지반고만큼 통째로 틀림."""
    L = [abs(p['alt'] - p['rel']) < 0.5 for p in photos if p.get('alt') is not None and p.get('rel') is not None and p['rel'] > 10]
    return len(L) >= 3 and sum(L) >= 0.8 * len(L)


def terrain_dz(ws, s, R, t, epsg):
    """일반 드론 높이를 사내 지형 등고선에 대략 맞추는 값 (JACK 1217) → {dz, n, spread, src} · 못 구하면 {dz: None, why}.
    풀린 점 (sparse) 을 15 m 칸마다 낮은 쪽 (10 %) = 땅으로 보고, 등고선으로 만든 땅과의 차 가운데값. 등고선 간격만큼 (몇 m) 은 틀릴 수 있음 → GCP 전의 임시값."""
    X = []
    with open(os.path.join(ws, 'sparse_txt', 'points3D.txt'), encoding='utf-8') as f:
        for l in f:
            q = l.split() if not l.startswith('#') else ()
            if len(q) >= 14 and float(q[7]) < 2.0:       # 3장 넘게 보고 · 어긋남 작은 점만
                X.append((float(q[1]), float(q[2]), float(q[3])))
    if len(X) < 200:
        return {'dz': None, 'why': '땅 점 부족'}
    E, N, H = to_5186_h((s * (R @ np.array(X).T)).T + t)
    ok = np.isfinite(H)
    for v in (E, N):
        a, b = np.percentile(v[ok], [2, 98]); ok &= (v >= a) & (v <= b)
    E, N, H = E[ok], N[ok], H[ok]
    i, j = ((E - E.min()) // 15).astype(int), ((N - N.min()) // 15).astype(int)
    key = i * 100000 + j; od = np.argsort(key, kind='stable'); ks, st = np.unique(key[od], return_index=True)
    C = np.array([[E[g].mean(), N[g].mean(), np.percentile(H[g], 10)] for g in np.split(od, st[1:]) if len(g) >= 8])
    if len(C) < 6:
        return {'dz': None, 'why': '땅 점 부족'}
    from .terrain import Dem, contours_from_db
    L = []
    for m in (300, 1000, 2500):
        L = contours_from_db((C[:, 0].min() - m, C[:, 1].min() - m, C[:, 0].max() + m, C[:, 1].max() + m), epsg)
        if len(L) >= 3 and len({float(a[0, 2]) for a in L}) >= 2:
            break
    if not L:
        return {'dz': None, 'why': '둘레에 등고선 없음'}
    P = np.vstack(L)
    z = np.full(len(C), np.nan)
    if len(np.unique(P[:, 2])) >= 2 and len(P) >= 4:
        try:
            z = np.asarray(Dem(P)(C[:, 0], C[:, 1]), float)
        except Exception:                                # noqa: BLE001 — 한 줄에 놓인 점 등 → 가까운 등고선
            pass
    for k in np.flatnonzero(~np.isfinite(z)):
        z[k] = P[np.argmin((P[:, 0] - C[k, 0]) ** 2 + (P[:, 1] - C[k, 1]) ** 2), 2]
    d = z - C[:, 2]; md = float(np.median(d))
    return {'dz': round(md, 2), 'n': int(len(C)), 'spread': round(float(np.median(np.abs(d - md))) * 1.4826, 2), 'src': '사내 지형 등고선'}


def photo_info(path):
    """DJI 사진 XMP → {lat, lon, alt, rel, yaw, pitch, rtk} · 매핑 사진이 아니면 None (360 등장방형 · 위치 없음)."""
    raw = open(path, 'rb').read(200000)
    i = raw.find(b'<x:xmpmeta')
    s = raw[i:raw.find(b'</x:xmpmeta>', i)].decode('utf-8', 'replace') if i >= 0 else ''
    if 'GPano:ProjectionType' in s and 'equirectangular' in s:
        return None
    v = {}
    for k in _XMP_KEYS:
        m = re.search(r'drone-dji:%s="([^"]*)"' % k, s) or re.search(r'<drone-dji:%s>([^<]*)<' % k, s)
        if m:
            try:
                v[k] = float(m.group(1))
            except ValueError:
                pass
    ex_model = ''
    if 'GpsLatitude' not in v or 'GpsLongitude' not in v:    # DJI 위치 칸 없음 → 일반 GPS (EXIF)
        g = _exif_gps(path)
        if not g:
            return None
        v['GpsLatitude'], v['GpsLongitude'], ex_model = g[0], g[1], g[3]
        if g[2] is not None:
            v.setdefault('AbsoluteAltitude', g[2])
    # 카메라 구분 (설계서 4.3 · 5.2: 기체 이름이 아니라 실제 찍은 카메라마다 내부표정) — 광각 · 망원 · 크기
    src = re.search(r'drone-dji:ImageSource="([^"]*)"', s)
    fcal = re.search(r'drone-dji:CalibratedFocalLength="([^"]*)"', s)
    dew = re.search(r'drone-dji:DewarpData="([^"]*)"', s)
    model = re.search(rb'(M4E|M3E|M30T|M300|FC\d{4}|L2|P1|ZH20T|H20)', raw[:4096])
    try:
        from PIL import Image
        with Image.open(path) as im:
            w, h = im.size
            ex_model = ex_model or str(im.getexif().get(272) or '').strip().strip('\0')
    except Exception:
        w = h = 0
    return {'name': os.path.basename(path), 'lat': v['GpsLatitude'], 'lon': v['GpsLongitude'], 'alt': v.get('AbsoluteAltitude'),
            'rel': v.get('RelativeAltitude'), 'yaw': v.get('GimbalYawDegree', 0.0), 'pitch': v.get('GimbalPitchDegree', -90.0),
            'rtk': int(v.get('RtkFlag', 0)), 'std': _rtk_std(v), 'w': w, 'h': h, 'src': src.group(1) if src else '',
            'model': ex_model[:20] or (model.group(1).decode() if model else ''), 'fcal': float(fcal.group(1)) if fcal else None,
            'dewarp': dew.group(1) if dew else ''}


def camera_groups(photos):
    """{(기종, 카메라, 가로, 세로): [사진…]} — 많은 쪽부터."""
    g = {}
    for p in photos:
        g.setdefault((p.get('model', ''), p.get('src', ''), p.get('w', 0), p.get('h', 0)), []).append(p)
    return sorted(g.items(), key=lambda kv: -len(kv[1]))


def camera_params(p):
    """COLMAP OPENCV 처음 값 (fx, fy, cx, cy, k1, k2, p1, p2) = CalibratedFocalLength · 가운데 · 왜곡 0 (1125 80 · 394장 시험 값,
    묶음 조정에서 초점 · 왜곡을 다시 맞춤). 없으면 None (COLMAP 이 EXIF 초점거리로).
    DJI DewarpData(가운데 기준 cx · cy 와 왜곡) 는 뜻을 실물로 아직 확인 못 해 안 씀."""
    w, h = p.get('w') or 0, p.get('h') or 0
    if not (w and h and p.get('fcal')):
        return None
    return '%.3f,%.3f,%.1f,%.1f,0,0,0,0' % (p['fcal'], p['fcal'], w / 2, h / 2)


def scan_folder(folder, names=None):
    """폴더의 매핑 사진 목록 + 바라보는 땅 지점(평평한 땅 · 짐벌 방향) — 지도에 범위 고르기용.
    names = 이 이름들만 (매핑 화면 «사진 선택» · 대소문자 무시)."""
    out = []
    want = {n.lower() for n in names} if names is not None else None
    for f in sorted(glob.glob(os.path.join(folder, '*.JPG')) + glob.glob(os.path.join(folder, '*.jpg'))):
        if want is not None and os.path.basename(f).lower() not in want:
            continue
        try:
            p = photo_info(f)
        except OSError:
            p = None
        if not p:
            continue
        d = (p['rel'] or 50.0) / math.tan(math.radians(max(5.0, -(p['pitch'] or -90.0))))
        a = math.radians(p['yaw'] or 0.0)
        k = 111320.0 * math.cos(math.radians(p['lat']))
        p['look_lat'] = p['lat'] + d * math.cos(a) / 111320.0
        p['look_lon'] = p['lon'] + d * math.sin(a) / k
        out.append(p)
    seen = set(); uniq = []
    for p in out:                                  # 대소문자만 다른 같은 파일 (*.JPG · *.jpg)
        if p['name'].lower() not in seen:
            seen.add(p['name'].lower()); uniq.append(p)
    return uniq


# ---------------------------------------------------------------- 좌표 (모델 → ECEF → 5186 + EGM2008)
def _qrot(w, x, y, z):
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - w * z), 2 * (x * z + w * y)],
                     [2 * (x * y + w * z), 1 - 2 * (x * x + z * z), 2 * (y * z - w * x)],
                     [2 * (x * z - w * y), 2 * (y * z + w * x), 1 - 2 * (x * x + y * y)]])


def _sim_fit(X, P):
    """닮음 맞춤 (Umeyama): P ≈ s·R·X + t."""
    mx, mp = X.mean(0), P.mean(0)
    U, S, Vt = np.linalg.svd((P - mp).T @ (X - mx))
    D = np.eye(3); D[2, 2] = np.sign(np.linalg.det(U @ Vt))
    R = U @ D @ Vt; s = (S * np.diag(D)).sum() / ((X - mx) ** 2).sum()
    return s, R, mp - s * R @ mx


def robust_sim(X, P, tol=1.0, rounds=400):
    """엉뚱한 자리로 풀린 사진을 빼고 닮음 맞춤 → (s, R, t, 맞는 사진 bool, 사진마다 어긋남 m).
    1216 실측 680장: 이어진 점이 0개인 사진 한 장이 2.8 km 밖으로 풀림 → 모두 넣은 최소제곱은 배율 0.768 (현장 전체가 77 % 크기) · 빼면 1.00001.
    세 장씩 골라 맞춰 어긋남 가운데값이 가장 작은 것 (절반까지 틀려도 됨) → 4 × 가운데값 (최소 tol) 안의 사진만으로 다시."""
    n = len(X)
    err = lambda f: np.linalg.norm(P - (f[0] * (f[1] @ X.T).T + f[2]), axis=1)      # noqa: E731
    best = _sim_fit(X, P); bm = float(np.median(err(best)))
    if n < 4:
        return best + (np.ones(n, bool), err(best))
    rng = np.random.default_rng(0); size = float(np.median(np.linalg.norm(P - np.median(P, 0), axis=1)))
    for _ in range(rounds):
        i = rng.choice(n, 3, replace=False)
        a, b = P[i[1]] - P[i[0]], P[i[2]] - P[i[0]]
        if np.linalg.norm(np.cross(a, b)) < 0.05 * size * size:                       # 거의 한 줄 · 너무 가까운 세 장 = 못 씀
            continue
        f = _sim_fit(X[i], P[i]); m = float(np.median(err(f)))
        if np.isfinite(m) and m < bm:
            best, bm = f, m
    ok = np.ones(n, bool)
    for _ in range(10):
        e = err(best); new = e <= max(tol, 4.0 * float(np.median(e)))
        if new.sum() < max(3, n // 2):
            break
        same = (new == ok).all(); ok = new; best = _sim_fit(X[ok], P[ok])
        if same:
            break
    return best + (ok, err(best))


def model_to_ecef(ws, bad=None, tol=1.0):
    """(배율 s, 회전 R, 이동 t, 카메라 어긋남 RMS m, 쓴 사진 수): ECEF = s·R·X + t (풀린 카메라 중심 ↔ RTK 위치 닮음 맞춤).
    엉뚱한 자리로 풀린 사진은 빼고 맞춤 (robust_sim) · bad = 목록을 주면 [(이름, 어긋남 m)] 을 담음."""
    import pyproj
    cams = {}
    L = [l for l in open(os.path.join(ws, 'sparse_txt', 'images.txt'), encoding='utf-8') if not l.startswith('#')]
    for l in L[0::2]:
        p = l.split(None, 9)                       # 사진 이름에 빈칸이 있어도 (예: «DJI_0001 - 복사본.JPG»)
        if len(p) >= 10:
            cams[p[9].rstrip('\r\n')] = -_qrot(*map(float, p[1:5])).T @ np.array(list(map(float, p[5:8])))
    db = sqlite3.connect(os.path.join(ws, 'db.db'))
    names = {r[0]: r[1] for r in db.execute('select image_id, name from images')}
    tr = pyproj.Transformer.from_crs('EPSG:4979', 'EPSG:4978', always_xy=True)
    pri = {}
    for iid, pos in db.execute('select corr_data_id, position from pose_priors'):
        lat, lon, h = struct.unpack('<3d', pos)
        if not (math.isfinite(lat) and math.isfinite(lon) and math.isfinite(h)):
            continue                                 # 높이 없는 사진 = 위치 맞춤에서만 뺌
        pri[names[iid]] = np.array(tr.transform(lon, lat, h))
    db.close()
    ks = [k for k in cams if k in pri]
    X = np.array([cams[k] for k in ks]); P = np.array([pri[k] for k in ks])
    s, R, t, ok, e = robust_sim(X, P, tol=tol)
    if bad is not None:
        bad += [(ks[i], float(e[i])) for i in np.argsort(-e) if not ok[i]]
    return s, R, t, float(math.sqrt((e[ok] ** 2).mean())), int(ok.sum())


def drop_images_txt(ws, names):
    """sparse_txt/images.txt 에서 이 사진들을 뺌 (정사 재투영 · 땅 질감 · 사진 찾기가 엉뚱한 자리의 사진을 안 쓰게)."""
    p = os.path.join(ws, 'sparse_txt', 'images.txt'); names = set(names); skip = False
    with open(p, encoding='utf-8') as f, open(p + '.tmp', 'w', encoding='utf-8') as g:
        odd = False
        for l in f:
            if l.startswith('#'):
                g.write(l); continue
            if not odd:                                                               # 카메라 줄 (다음 줄 = 그 사진의 점)
                q = l.split(None, 9); skip = len(q) >= 10 and q[9].rstrip('\r\n') in names
            if not skip:
                g.write(l)
            odd = not odd
    os.replace(p + '.tmp', p)


def to_5186_h(ecef):
    """ECEF (n,3) → (E, N, 표고 EGM2008). 한 번에(4978 → 5186+3855) 하면 지오이드를 건너뛴다 (1125 실측 24.45 m)."""
    import pyproj
    warnings.simplefilter('ignore')
    pyproj.network.set_network_enabled(True)
    lon, lat, hel = pyproj.Transformer.from_crs('EPSG:4978', 'EPSG:4979', always_xy=True).transform(ecef[:, 0], ecef[:, 1], ecef[:, 2])
    E, N = pyproj.Transformer.from_crs('EPSG:4326', CRS, always_xy=True).transform(lon, lat)
    _, _, H = pyproj.Transformer.from_crs('EPSG:4979', 'EPSG:4326+3855', always_xy=True).transform(lon, lat, hel)
    H = np.asarray(H)
    if not np.isfinite(H).any():
        raise RuntimeError('표고 변환 실패 (EGM2008 지오이드 파일 · 인터넷 확인)')
    E, N = np.asarray(E, np.float64), np.asarray(N, np.float64)
    if GCP_FIX:                                        # GCP 보정 (set_gcp · data/gcp.json)
        return gcp_fwd(GCP_FIX, E, N, H.astype(np.float64))
    return E, N, H


# ---------------------------------------------------------------- 결과물
def read_openmvs_ply(path):
    """OpenMVS 점구름 (xyz · rgb · 법선 · 보는 사진 목록 · 무게 목록)."""
    b = open(path, 'rb').read()
    i = b.find(b'end_header'); h = b.index(b'\n', i) + 1
    head = b[:h].decode('latin1')
    n = int([l for l in head.splitlines() if l.startswith('element vertex')][0].split()[2])
    a = np.frombuffer(b, np.uint8, offset=h)
    off = np.empty(n, np.int64)
    mv = memoryview(b)[h:]
    o = 0
    for k in range(n):
        off[k] = o
        c1 = mv[o + 27]
        o += 29 + 4 * c1 + 4 * mv[o + 28 + 4 * c1]
    xyz = a[off[:, None] + np.arange(12)[None, :]].copy().view(np.float32).reshape(n, 3)
    rgb = a[off[:, None] + 12 + np.arange(3)[None, :]]
    return xyz, rgb


def _world(out, name, x0, y1, cell):
    import pyproj
    with open(os.path.join(out, name + '.tfw'), 'w') as fp:
        fp.write('%.4f\n0\n0\n%.4f\n%.4f\n%.4f\n' % (cell, -cell, x0 + cell / 2, y1 - cell / 2))
    with open(os.path.join(out, name + '.prj'), 'w') as fp:
        fp.write(pyproj.CRS(CRS).to_wkt(pyproj.enums.WktVersion.WKT1_ESRI))


def ortho_dsm(E, N, H, rgb, out, cell, write_ortho=True, write_dsm=True, preview=None):
    """가장 높은 점 = DSM · 그 점 색 = 정사. 작은 빈칸은 이웃으로 3번 메움. → (dsm, 채움, x0, y1).
    write_* = 결과물 파일 쓰기 · preview = 미리보기 PNG 경로 (정사를 쓰면 정사영상_미리보기.png 도)."""
    from PIL import Image
    x0 = math.floor(E.min() / cell) * cell; y1 = math.ceil(N.max() / cell) * cell
    W = int(math.ceil((E.max() - x0) / cell)) + 1; Hh = int(math.ceil((y1 - N.min()) / cell)) + 1
    cidx = ((y1 - N) / cell).astype(np.int64) * W + ((E - x0) / cell).astype(np.int64)
    order = np.lexsort((H, cidx))
    top = order[np.r_[cidx[order][1:] != cidx[order][:-1], True]]
    dsm = np.full(W * Hh, np.nan, np.float32); dsm[cidx[top]] = H[top]
    ort = np.zeros((W * Hh, 3), np.uint8); ort[cidx[top]] = rgb[top]
    dsm = dsm.reshape(Hh, W); ort = ort.reshape(Hh, W, 3)
    filled = np.isfinite(dsm)
    for _ in range(3):
        acc = np.zeros_like(dsm); cnt = np.zeros_like(dsm); accc = np.zeros(ort.shape, np.float32)
        dz = np.nan_to_num(dsm)
        for dy in (-1, 0, 1):
            for dx in (-1, 0, 1):
                m = np.roll(np.roll(filled, dy, 0), dx, 1)
                acc += np.roll(np.roll(dz, dy, 0), dx, 1) * m; cnt += m
                accc += np.roll(np.roll(ort, dy, 0), dx, 1).astype(np.float32) * m[..., None]
        new = ~filled & (cnt > 0)
        if not new.any():
            break
        dsm[new] = acc[new] / cnt[new]; ort[new] = (accc[new] / cnt[new][:, None]).astype(np.uint8)
        filled |= new
    alpha = (filled * 255).astype(np.uint8)
    if write_ortho:
        Image.fromarray(np.dstack([ort, alpha]), 'RGBA').save(os.path.join(out, '정사영상.tif'), compression='tiff_lzw')
        _world(out, '정사영상', x0, y1, cell)
    if write_dsm:
        Image.fromarray(np.where(filled, dsm, -9999).astype(np.float32), 'F').save(os.path.join(out, 'DSM.tif'))
        _world(out, 'DSM', x0, y1, cell)
    k = max(1, max(W, Hh) // 2048)
    for pv in ([os.path.join(out, '정사영상_미리보기.png')] if write_ortho else []) + ([preview] if preview else []):
        Image.fromarray(np.dstack([ort, alpha]), 'RGBA').resize((max(1, W // k), max(1, Hh // k))).save(pv)
    return dsm, filled, x0, y1


def landxml_from_dsm(dsm, filled, x0, y1, cell, out, step_m=1.0, name='DSM'):
    """DSM 을 step_m 격자로 솎아 세모 지표면 LandXML (Civil 3D 지표면 가져오기용 · 건물 · 나무 포함 = 표면 모델)."""
    k = max(1, int(round(step_m / cell)))
    Z = dsm[::k, ::k]; F = filled[::k, ::k]
    rows, cols = Z.shape
    ids = -np.ones(Z.shape, np.int64)
    ok = F & np.isfinite(Z)
    ids[ok] = np.arange(1, ok.sum() + 1)
    lines = ['<?xml version="1.0" encoding="UTF-8"?>',
             '<LandXML xmlns="http://www.landxml.org/schema/LandXML-1.2" version="1.2">',
             '<Units><Metric areaUnit="squareMeter" linearUnit="meter" volumeUnit="cubicMeter" temperatureUnit="celsius" pressureUnit="milliBars"/></Units>',
             '<Surfaces><Surface name="%s"><Definition surfType="TIN"><Pnts>' % name]
    rr, cc = np.nonzero(ok)
    for r, c in zip(rr, cc):          # LandXML 점 = 북 동 높이
        lines.append('<P id="%d">%.3f %.3f %.3f</P>' % (ids[r, c], y1 - (r * k + 0.5) * cell, x0 + (c * k + 0.5) * cell, Z[r, c]))
    lines.append('</Pnts><Faces>')
    a = ids[:-1, :-1]; b = ids[:-1, 1:]; c_ = ids[1:, :-1]; d = ids[1:, 1:]
    m1 = (a > 0) & (b > 0) & (c_ > 0); m2 = (b > 0) & (d > 0) & (c_ > 0)
    for p, q, r in zip(a[m1], c_[m1], b[m1]):
        lines.append('<F>%d %d %d</F>' % (p, q, r))
    for p, q, r in zip(b[m2], c_[m2], d[m2]):
        lines.append('<F>%d %d %d</F>' % (p, q, r))
    lines.append('</Faces></Definition></Surface></Surfaces></LandXML>')
    with open(os.path.join(out, '지표면_%s.xml' % name), 'w', encoding='utf-8') as fp:
        fp.write('\n'.join(lines))
    return int(ok.sum()), int(m1.sum() + m2.sum())


# ---------------------------------------------------------------- DTM (땅 분류 · 설계서 6.1)
def fill_pull_push(Z, mask):
    """빈칸(mask False) 메우기 — 거친 단계로 평균 내려가며(pull) 다시 올라오며 채움(push). 넓은 빈칸도 부드럽게."""
    import cv2
    if not mask.any():
        return Z.astype(np.float32)
    levels = [(np.where(mask, Z, 0).astype(np.float32), mask.astype(np.float32))]
    # 1×1 까지 줄여야 맨 위 칸 = 전체 평균 (2×N 에서 멈추면 빈 칸이 NaN 으로 남아 번짐 — 1125 검토: 비스듬한 회랑에서 나무 23 % 가 땅으로)
    while max(levels[-1][0].shape) > 1:
        v, w = levels[-1]
        h2, w2 = (v.shape[0] + 1) // 2, (v.shape[1] + 1) // 2
        vp = np.zeros((h2 * 2, w2 * 2), np.float32); wp = np.zeros_like(vp)
        vp[:v.shape[0], :v.shape[1]] = v; wp[:w.shape[0], :w.shape[1]] = w
        vs = vp.reshape(h2, 2, w2, 2).sum((1, 3)); ws_ = wp.reshape(h2, 2, w2, 2).sum((1, 3))
        levels.append((vs, ws_))
    est = None
    for v, w in reversed(levels):
        cur = np.where(w > 0, v / np.maximum(w, 1e-9), np.nan).astype(np.float32)
        if est is not None:                      # 정확히 2배로 키운 뒤 잘라 맞춤 (홀수 크기에서 반 칸 밀림 막기)
            up = cv2.resize(est, (est.shape[1] * 2, est.shape[0] * 2), interpolation=cv2.INTER_LINEAR)[:cur.shape[0], :cur.shape[1]]
            cur = np.where(np.isfinite(cur), cur, up)
        est = cur
    return np.where(mask, Z, est).astype(np.float32)


def dtm_from_points(E, N, H, cell=0.5, max_win_m=33.0, slope=0.25, dh0=0.3, dhmax=2.5, exclude=None):
    """점진형 형태학 필터(PMF · Zhang 2003): 칸마다 가장 낮은 점 → 창을 키우며 열림(opening) → 창 크기에 맞는 높이 차보다
    솟은 칸 = 땅 아님(건물 · 비닐하우스 · 나무). 땅 칸만 남겨 빈칸을 메운 것 = DTM. → (dtm, 땅, 자료 있음, x0, y1)."""
    import cv2
    x0 = math.floor(E.min() / cell) * cell; y1 = math.ceil(N.max() / cell) * cell
    W = int(math.ceil((E.max() - x0) / cell)) + 1; Hh = int(math.ceil((y1 - N.min()) / cell)) + 1
    idx = ((y1 - N) / cell).astype(np.int64) * W + ((E - x0) / cell).astype(np.int64)
    order = np.lexsort((H, idx))
    first = order[np.r_[True, idx[order][1:] != idx[order][:-1]]]
    zmin = np.full(W * Hh, np.nan, np.float32); zmin[idx[first]] = H[first]
    zmin = zmin.reshape(Hh, W)
    valid = np.isfinite(zmin)
    # 땅 밑 잡음 점(점구름 잡음)이 «땅» 으로 잡히지 않게: 이웃 가운데값보다 0.5 m 넘게 낮은 칸은 뺌 (1125 394장: DEM 보다 2 m 낮은 곳)
    Zf = fill_pull_push(np.nan_to_num(zmin), valid)
    med = cv2.medianBlur(Zf, 5)
    valid &= ~(zmin < med - 0.5)
    Z0 = fill_pull_push(np.nan_to_num(zmin), valid)
    surf = Z0.copy(); flag = np.zeros(Z0.shape, bool); w_prev = 1
    k = 1
    while True:
        w = 2 * (2 ** k) + 1                                   # 5, 9, 17, 33, 65 칸 (0.5 m 격자 = 최대 32.5 m)
        if w * cell > max_win_m + cell:                        # 넓은 성토 도로 · 둑(> 창)이 깎이지 않게 창 상한 (1125 검토)
            break
        opened = cv2.morphologyEx(surf, cv2.MORPH_OPEN, np.ones((w, w), np.uint8))
        dh = min(dhmax, dh0 + slope * (w - w_prev) * cell)
        flag |= (surf - opened) > dh
        surf = opened; w_prev = w; k += 1
    ground = valid & ~flag
    for pg in exclude or []:                                   # «땅 아님» 다각형 (결과물 다듬기 · JACK 1126) → 그 안은 둘레 땅으로 메움
        ground &= ~crop_grid(pg, x0, y1, cell, ground.shape)
    dtm = fill_pull_push(np.nan_to_num(Z0), ground)
    # 땅이 안 보인 곳(숲 · 건물 밑)은 둘레 땅에 맞춘 막 면(조화 보간)으로 매끄럽게 — 땅 칸은 고정 (1125: 메운 곳이 네모 덩어리)
    hole = ~ground
    if hole.any():
        for _ in range(400):
            sm = cv2.blur(dtm, (3, 3))
            dtm[hole] = sm[hole]
    return dtm, ground, cover_inside(np.isfinite(zmin), cell), x0, y1


def cover_inside(have, cell, close_m=15.0):
    """점 있는 칸 → «촬영 범위 안» 칸. 범위 안쪽 구멍(숲 · 물 · 그늘에서 점이 안 나온 곳)은 메운 땅 그대로 쓰고 범위 바깥만 비움
    (JACK 1214 «등고선이 조각남 → 일반 프로그램처럼»: 전에는 점 없는 칸을 모두 비워 숲에서 등고선 · DTM 이 끊김).
    ① 폭 2 × close_m 보다 좁은 틈 · 구멍 메움(닫기) ② 사방이 막힌 구멍은 크기와 상관없이 메움 ③ 가장자리 2칸 넉넉히."""
    import cv2
    h = have.astype(np.uint8)
    k = 2 * max(2, int(round(close_m / cell))) + 1
    p = k                                                      # 가장자리에서 닫기가 바깥을 «자료» 로 보지 않게 빈 띠를 두름
    h = cv2.copyMakeBorder(h, p, p, p, p, cv2.BORDER_CONSTANT, value=0)
    h = cv2.morphologyEx(h, cv2.MORPH_CLOSE, np.ones((k, k), np.uint8))
    ff = h.copy()
    cv2.floodFill(ff, None, (0, 0), 2)                         # 바깥에서 닿는 빈칸 = 2 · 못 닿는 빈칸 = 안쪽 구멍
    inside = (ff != 2).astype(np.uint8)
    inside = cv2.dilate(inside, np.ones((5, 5), np.uint8))
    return inside[p:-p, p:-p] > 0


def write_las(path, E, N, H, rgb, ground=None, chunk=4000000):
    """점구름 LAS 1.2 · 점 형식 2 (위치 + 색) · 1 mm 단위 · 좌표계 = GeoKey (수평 CRS · 수직 EGM2008 3855).
    ground = 땅 점 표시(bool) 가 있으면 분류 2 = 땅 · 1 = 안 나눔, 없으면 0."""
    import datetime
    n = len(E)
    epsg = int(CRS.split(':')[1])
    keys = [(1024, 0, 1, 1), (1025, 0, 1, 1), (3072, 0, 1, epsg), (3076, 0, 1, 9001), (4096, 0, 1, 3855), (4099, 0, 1, 9001)]
    gk = struct.pack('<4H', 1, 1, 0, len(keys)) + b''.join(struct.pack('<4H', *k) for k in keys)
    vlr = struct.pack('<H16sHH32s', 0, b'LASF_Projection', 34735, len(gk), b'GeoKeyDirectoryTag') + gk
    mn = [float(E.min()), float(N.min()), float(H.min())]; mx = [float(E.max()), float(N.max()), float(H.max())]
    sc = 0.001
    off = [math.floor(v) for v in mn]
    d = datetime.date.today()
    hdr = struct.pack('<4sHH16sBB32s32sHHHIIBHI5I3d3d6d', b'LASF', 0, 0, b'', 1, 2, b'DH.Roadview', b'DH.Roadview 3D mapping',
                      d.timetuple().tm_yday, d.year, 227, 227 + len(vlr), 1, 2, 26, n, n, 0, 0, 0, 0,
                      sc, sc, sc, off[0], off[1], off[2], mx[0], mn[0], mx[1], mn[1], mx[2], mn[2])
    dt = np.dtype([('x', '<i4'), ('y', '<i4'), ('z', '<i4'), ('i', '<u2'), ('rn', 'u1'), ('cls', 'u1'), ('sa', 'i1'),
                   ('ud', 'u1'), ('ps', '<u2'), ('r', '<u2'), ('g', '<u2'), ('b', '<u2')])
    with open(path, 'wb') as fp:
        fp.write(hdr); fp.write(vlr)
        for i in range(0, n, chunk):
            j = min(n, i + chunk)
            rec = np.zeros(j - i, dt)
            rec['x'] = np.round((E[i:j] - off[0]) / sc); rec['y'] = np.round((N[i:j] - off[1]) / sc); rec['z'] = np.round((H[i:j] - off[2]) / sc)
            rec['rn'] = 9                              # 반사 1 / 1
            rec['cls'] = 0 if ground is None else np.where(ground[i:j], 2, 1)
            c = rgb[i:j].astype(np.uint16) * 257
            rec['r'] = c[:, 0]; rec['g'] = c[:, 1]; rec['b'] = c[:, 2]
            fp.write(rec.tobytes())


def read_nonground(out):
    """data/nonground.json → «땅 아님» 다각형 목록 [[[E, N], …], …] (DTM 필터가 놓친 큰 건물 등 · JACK 1126)."""
    try:
        d = json.load(open(os.path.join(out, 'data', 'nonground.json'), encoding='utf-8'))
        out_ = []
        for pg in d.get('polygons') or []:
            q = [[float(p[0]), float(p[1])] for p in pg]
            if len(q) >= 3:
                out_.append(q)
        return out_
    except Exception:                                        # noqa: BLE001 — 손으로 고친 파일 하나에 작업 전체가 멈추지 않게
        return []


def read_crop(out):
    """data/crop.json → 잘라내기 다각형 [[E, N], …] (도면 좌표 · 3점 이상) 또는 None (JACK 1126 «경계가 지저분 → 그려서 잘라내기»)."""
    try:
        d = json.load(open(os.path.join(out, 'data', 'crop.json'), encoding='utf-8'))
        poly = [[float(p[0]), float(p[1])] for p in d.get('polygon') or []]
        return poly if len(poly) >= 3 else None
    except (OSError, ValueError, TypeError, IndexError):
        return None


def crop_points(E, N, poly, cell=0.1):
    """점마다 다각형 안인지 (다각형을 cell 격자에 칠해 찾음 · 수천만 점도 빠르게)."""
    import cv2
    P = np.asarray(poly, float)
    E = np.asarray(E); N = np.asarray(N)
    out = np.zeros(len(E), bool)
    if not len(E):
        return out
    # 격자는 다각형과 점 범위가 겹치는 곳만 (화면 밖 먼 꼭짓점이 있어도 격자가 커지지 않게 · 1126 검토)
    ex0, ex1, ny0, ny1 = max(P[:, 0].min(), float(E.min())), min(P[:, 0].max(), float(E.max())),         max(P[:, 1].min(), float(N.min())), min(P[:, 1].max(), float(N.max()))
    if ex0 > ex1 or ny0 > ny1:
        return out
    cell = max(cell, math.sqrt((ex1 - ex0 + 1) * (ny1 - ny0 + 1) / 4e8))   # 격자 4억 칸 안
    x0, y1 = ex0 - cell, ny1 + cell
    W = int(math.ceil((ex1 + cell - x0) / cell)) + 1; Hh = int(math.ceil((y1 - ny0 + cell) / cell)) + 1
    m = np.zeros((Hh, W), np.uint8)
    cv2.fillPoly(m, [np.round(np.c_[(P[:, 0] - x0) / cell, (y1 - P[:, 1]) / cell]).astype(np.int32)], 1)
    for i in range(0, len(E), 5_000_000):              # 나눠서 (색인 메모리)
        e, n = E[i:i + 5_000_000], N[i:i + 5_000_000]
        c = ((e - x0) / cell).astype(np.int32); r = ((y1 - n) / cell).astype(np.int32)
        ok = (r >= 0) & (r < Hh) & (c >= 0) & (c < W)
        o = np.zeros(len(e), bool); o[ok] = m[r[ok], c[ok]] > 0
        out[i:i + len(e)] = o
    return out


def _poly_in(E, N, P):
    """점마다 다각형 안인지 — 정확한 셈 (격자 아님 · 변마다 반직선 건너기)."""
    E = np.asarray(E, float); N = np.asarray(N, float)
    out = np.zeros(len(E), bool)
    n = len(P)
    for i in range(n):
        x1, y1 = P[i]; x2, y2 = P[(i + 1) % n]
        if y1 == y2:
            continue
        c = ((y1 > N) != (y2 > N)) & (E < (x2 - x1) * (N - y1) / (y2 - y1) + x1)
        out ^= c
    return out


def _ear_tris(P):
    """다각형 (반시계) → 세모들 (귀 자르기 · 오목해도 됨 · 꼭짓점 수십 개 정도)."""
    idx = list(range(len(P)))
    out = []
    cr = lambda a, b, c: (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])   # noqa: E731
    guard = 0
    while len(idx) > 3 and guard < 10000:
        guard += 1
        done = False
        for k in range(len(idx)):
            a, b, c = P[idx[k - 1]], P[idx[k]], P[idx[(k + 1) % len(idx)]]
            if cr(a, b, c) <= 1e-12:
                continue
            if any(cr(a, b, P[j]) >= 0 and cr(b, c, P[j]) >= 0 and cr(c, a, P[j]) >= 0
                   for j in idx if j not in (idx[k - 1], idx[k], idx[(k + 1) % len(idx)])):
                continue
            out.append((a, b, c)); idx.pop(k); done = True
            break
        if not done:                                     # 겹친 점 · 일직선 → 남은 것을 부채꼴로
            break
    for k in range(1, len(idx) - 1):
        out.append((P[idx[0]], P[idx[k]], P[idx[k + 1]]))
    return out


def _clip_convex(sub, tri):
    """볼록 다각형 sub ([[E, N, H, u, v], …]) 를 세모 tri (반시계) 안쪽만 남기게 자름 (Sutherland–Hodgman · 값은 선형 보간)."""
    for i in range(3):
        if not sub:
            return sub
        ax, ay = tri[i]; bx, by = tri[(i + 1) % 3]
        dx, dy = bx - ax, by - ay
        res = []
        prev = sub[-1]; dp = dx * (prev[1] - ay) - dy * (prev[0] - ax)
        for cur in sub:
            dc = dx * (cur[1] - ay) - dy * (cur[0] - ax)
            if (dp >= 0) != (dc >= 0):
                tt = dp / (dp - dc)
                res.append([prev[j] + (cur[j] - prev[j]) * tt for j in range(5)])
            if dc >= 0:
                res.append(cur)
            prev, dp = cur, dc
        sub = res
    return sub


def crop_clip(E, N, H, F, tc, TN, poly):
    """잘라내기 = 경계선을 따라 세모를 자름 (JACK 1214 «단면이 톱니처럼 잘림» — 전에는 세모 가운데가 안인 것만 통째로 남겨 경계가 들쭉날쭉).
    꼭짓점 셋이 다 안 = 그대로 · 다 밖 = 버림 · 걸친 세모 = 다각형으로 잘라 새 세모 (높이 · 질감 좌표는 선형 보간).
    E · N · H = 꼭짓점 · F = (nf, 3) · tc = (nf, 3, 2) · TN = (nf,) → (E, N, H, F, tc, TN) (새 꼭짓점은 뒤에 붙음)."""
    P0 = [(float(a), float(b)) for a, b in poly]
    P = []
    for q in P0:                                         # 이웃한 같은 점 · 닫는 점 (끝 = 첫 점) 은 뺌 (귀 자르기가 꼬이지 않게 · 1214 검토)
        if not P or abs(P[-1][0] - q[0]) + abs(P[-1][1] - q[1]) > 1e-6:
            P.append(q)
    if len(P) > 3 and abs(P[0][0] - P[-1][0]) + abs(P[0][1] - P[-1][1]) <= 1e-6:
        P.pop()
    if len(P) < 3:
        return E, N, H, F[:0], np.asarray(tc).reshape(len(F), 3, 2)[:0], np.asarray(TN)[:0]
    if sum(P[i][0] * P[(i + 1) % len(P)][1] - P[(i + 1) % len(P)][0] * P[i][1] for i in range(len(P))) < 0:
        P = P[::-1]                                      # 반시계로
    tc = np.asarray(tc).reshape(len(F), 3, 2)
    vin = _poly_in(E, N, P)
    cnt = vin[F].sum(1)
    full = cnt == 3
    mixed = (cnt > 0) & ~full
    # 꼭짓점이 다 밖이어도 다각형 모서리를 품은 세모 (모서리 자리의 작은 빈틈) → 걸친 것으로
    px = np.array([q[0] for q in P]); py = np.array([q[1] for q in P])
    out_ix = np.nonzero(cnt == 0)[0]
    if len(out_ix):
        fe, fn_ = E[F[out_ix]], N[F[out_ix]]
        near = np.zeros(len(out_ix), bool)
        for x, y in zip(px, py):
            near |= (fe.min(1) <= x) & (fe.max(1) >= x) & (fn_.min(1) <= y) & (fn_.max(1) >= y)
        mixed[out_ix[near]] = True
    pieces = _ear_tris(P)
    pb = [(min(q[0] for q in t), max(q[0] for q in t), min(q[1] for q in t), max(q[1] for q in t)) for t in pieces]
    nE, nN, nH, nF, nT, nK = [], [], [], [], [], []
    base = len(E)
    Ef, Nf, Hf = E[F[mixed]], N[F[mixed]], H[F[mixed]]
    Tm, Km = tc[mixed], np.asarray(TN)[mixed]
    for i in range(len(Ef)):
        sub0 = [[float(Ef[i, j]), float(Nf[i, j]), float(Hf[i, j]), float(Tm[i, j, 0]), float(Tm[i, j, 1])] for j in range(3)]
        if (sub0[1][0] - sub0[0][0]) * (sub0[2][1] - sub0[0][1]) - (sub0[1][1] - sub0[0][1]) * (sub0[2][0] - sub0[0][0]) < 0:
            flip = True
        else:
            flip = False
        x0, x1 = min(q[0] for q in sub0), max(q[0] for q in sub0); y0, y1 = min(q[1] for q in sub0), max(q[1] for q in sub0)
        for t, bb in zip(pieces, pb):
            if x1 < bb[0] or x0 > bb[1] or y1 < bb[2] or y0 > bb[3]:
                continue
            poly2 = _clip_convex(sub0, t)
            if len(poly2) < 3:
                continue
            for k in range(1, len(poly2) - 1):
                a, b2, c = poly2[0], poly2[k], poly2[k + 1]
                ar = (b2[0] - a[0]) * (c[1] - a[1]) - (b2[1] - a[1]) * (c[0] - a[0])
                if abs(ar) < 1e-8:                        # 넓이 없는 조각
                    continue
                tri = (a, b2, c) if (ar > 0) != flip else (a, c, b2)   # 원래 세모의 감는 방향 그대로
                v = base + len(nE)
                for q in tri:
                    nE.append(q[0]); nN.append(q[1]); nH.append(q[2])
                nF.append((v, v + 1, v + 2)); nT.append([[q[3], q[4]] for q in tri]); nK.append(Km[i])
    F2 = F[full]; T2 = tc[full]; K2 = np.asarray(TN)[full]
    if nF:
        E = np.concatenate([E, np.array(nE, E.dtype)]); N = np.concatenate([N, np.array(nN, N.dtype)]); H = np.concatenate([H, np.array(nH, H.dtype)])
        F2 = np.concatenate([F2, np.array(nF, F.dtype)]); T2 = np.concatenate([T2, np.array(nT, tc.dtype)]); K2 = np.concatenate([K2, np.array(nK, K2.dtype)])
    return E, N, H, F2, T2, K2


def crop_grid(poly, x0, y1, cell, shape):
    """격자(서쪽 끝 x0 · 북쪽 끝 y1 · cell · shape) 칸마다 다각형 안인지."""
    import cv2
    P = np.asarray(poly, float)
    m = np.zeros(shape, np.uint8)
    cv2.fillPoly(m, [np.round(np.c_[(P[:, 0] - x0) / cell - 0.5, (y1 - P[:, 1]) / cell - 0.5]).astype(np.int32)], 1)
    return m > 0


def write_contour_dxf(path, Z, mask, x0, y1, cell, minor=1.0, major=5.0, smooth_m=1.0, base=0.0, label_m=-1.0, clean=False, log=print):
    """땅(DTM) 격자 → 등고선 DXF (R12 · 한글 도면층 = ANSI_949): 등고선_주곡선 · 등고선_계곡선 (표고 = 높이값 · 2D 폴리선)
    + 등고선_표고 (계곡선 표고 글). 거친 칸 잡음은 smooth_m 가우시안으로 펴고 점은 2 cm 안으로 솎음. → (주곡선 수, 계곡선 수).
    매핑 화면 등고선 칸 (JACK 1126 Terra 꼴):
      base = 고도 기준면 (등고선 높이 = base + k × minor · 계곡선 = base + k × major)
      label_m = 고도 주석 간격 (계곡선 따라 이 거리마다 표고 글 · 0 = 글 없음 · 음수 = 1.0.17 까지 = 30 m 넘는 계곡선 가운데 하나)
      clean = 잘못된 등고선 제거 (짧은 열린 조각 < max(2 m, 3 × 간격) · 작은 닫힌 고리 둘레 < max(5 m, 8 × 간격) — 칸 잡음 · 풀 · 돌)."""
    import cv2
    import contourpy
    Zf = fill_pull_push(np.where(mask, Z, 0).astype(np.float32), mask)
    if smooth_m > 0:
        s = smooth_m / cell
        Zf = cv2.GaussianBlur(Zf, (0, 0), s)
    Zm = np.ma.masked_array(Zf, ~mask)
    ny, nx = Z.shape
    xs = x0 + (np.arange(nx) + 0.5) * cell; ys = y1 - (np.arange(ny) + 0.5) * cell
    gen = contourpy.contour_generator(xs, ys, Zm, line_type='Separate')
    zv = Zf[mask]
    if not len(zv):
        return 0, 0
    lo = base + math.ceil((float(zv.min()) - base) / minor - 1e-9) * minor
    hi = float(zv.max())
    L = []                                                        # DXF 줄 (코드 · 값)

    def ent(*kv):
        for k, v in zip(kv[::2], kv[1::2]):
            L.append('%d\n%s\n' % (k, v))

    def label(px, py, d, lv):                                     # 표고 글 (선 방향 · 거꾸로 서지 않게)
        ang = math.degrees(math.atan2(d[1], d[0]))
        ang = ang + 180 if ang > 90 or ang < -90 else ang
        ent(0, 'TEXT', 8, '등고선_표고', 10, '%.3f' % px, 20, '%.3f' % py, 30, '%.3f' % lv,
            40, '0.8', 1, ('%.0f' % lv) if abs(lv - round(lv)) < 1e-6 else ('%.1f' % lv), 50, '%.2f' % ang, 72, 1, 11,
            '%.3f' % px, 21, '%.3f' % py, 31, '%.3f' % lv)
    n_minor = n_major = n_drop = n_lab = 0
    min_open, min_ring = max(2.0, 3 * minor), max(5.0, 8 * minor)
    i = 0
    while True:
        lv = round(lo + i * minor, 6); i += 1                    # 기준면에서 곱으로 (더해 가면 소수 오차가 쌓임)
        if lv > hi + 1e-9:
            break
        is_major = abs((lv - base) / major - round((lv - base) / major)) < 1e-6
        lay = '등고선_계곡선' if is_major else '등고선_주곡선'
        for seg in gen.lines(lv):
            if len(seg) < 2:
                continue
            closed = len(seg) > 3 and np.hypot(*(seg[0] - seg[-1])) < cell * 0.5
            if clean and float(np.sum(np.hypot(*np.diff(seg, axis=0).T))) < (min_ring if closed else min_open):
                n_drop += 1
                continue
            ap = cv2.approxPolyDP(seg.astype(np.float32).reshape(-1, 1, 2), 0.02, False).reshape(-1, 2) if len(seg) > 2 else seg
            if len(ap) < 2:
                continue
            ent(0, 'POLYLINE', 8, lay, 66, 1, 10, '0.0', 20, '0.0', 30, '%.3f' % lv, 70, 1 if closed else 0)
            for x, y in ap[:-1] if closed else ap:
                ent(0, 'VERTEX', 8, lay, 10, '%.3f' % x, 20, '%.3f' % y, 30, '%.3f' % lv)
            ent(0, 'SEQEND', 8, lay)
            if is_major:
                n_major += 1
                ln = float(np.sum(np.hypot(*np.diff(ap, axis=0).T)))
                if label_m < 0:
                    if ln >= 30:                                  # 1.0.17 까지: 계곡선 가운데 표고 글 하나
                        k = len(ap) // 2
                        label(ap[k][0], ap[k][1], ap[min(k + 1, len(ap) - 1)] - ap[max(k - 1, 0)], lv); n_lab += 1
                elif label_m > 0 and ln >= min(30.0, label_m):    # 간격마다 (첫 글 = 반 간격) · 짧으면 가운데 하나
                    cs = np.r_[0.0, np.cumsum(np.hypot(*np.diff(ap, axis=0).T))]
                    for s_ in (np.arange(label_m / 2, ln, label_m) if ln >= label_m else [ln / 2]):
                        j = min(len(ap) - 2, max(0, int(np.searchsorted(cs, s_)) - 1))
                        f = (s_ - cs[j]) / max(1e-9, cs[j + 1] - cs[j])
                        p = ap[j] + f * (ap[j + 1] - ap[j])
                        label(p[0], p[1], ap[j + 1] - ap[j], lv); n_lab += 1
            else:
                n_minor += 1
    if clean:
        log('  등고선 정리: 짧은 조각 · 작은 고리 %d개 뺌 (열린 선 < %.1f m · 닫힌 고리 둘레 < %.1f m)' % (n_drop, min_open, min_ring))
    if label_m >= 0:
        log('  등고선 표고 글 %d개 (%s)' % (n_lab, '%g m 마다' % label_m if label_m > 0 else '없음'))
    head = ['0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1009\n9\n$DWGCODEPAGE\n3\nANSI_949\n',
            '9\n$EXTMIN\n10\n%.3f\n20\n%.3f\n30\n%.3f\n' % (xs[0], ys[-1], lo),
            '9\n$EXTMAX\n10\n%.3f\n20\n%.3f\n30\n%.3f\n' % (xs[-1], ys[0], hi), '0\nENDSEC\n',
            '0\nSECTION\n2\nTABLES\n0\nTABLE\n2\nLTYPE\n70\n1\n0\nLTYPE\n2\nCONTINUOUS\n70\n0\n3\nSolid line\n72\n65\n73\n0\n40\n0.0\n0\nENDTAB\n',
            '0\nTABLE\n2\nLAYER\n70\n3\n']
    for nm, col in (('등고선_주곡선', 8), ('등고선_계곡선', 1), ('등고선_표고', 7)):
        head.append('0\nLAYER\n2\n%s\n70\n0\n62\n%d\n6\nCONTINUOUS\n' % (nm, col))
    head.append('0\nENDTAB\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n')
    with open(path, 'w', encoding='cp949', errors='replace', newline='\r\n') as fp:
        fp.write(''.join(head)); fp.write(''.join(L)); fp.write('0\nENDSEC\n0\nEOF\n')
    return n_minor, n_major


def write_raster(out, name, Z, mask, x0, y1, cell):
    from PIL import Image
    Image.fromarray(np.where(mask, Z, -9999).astype(np.float32), 'F').save(os.path.join(out, name + '.tif'))
    _world(out, name, x0, y1, cell)


def grid_sampler(Z, mask, x0, y1, cell):
    def f(E, N):
        E = np.asarray(E, float); N = np.asarray(N, float)
        c = np.floor((E - x0) / cell).astype(int); r = np.floor((y1 - N) / cell).astype(int)
        ok = (r >= 0) & (r < Z.shape[0]) & (c >= 0) & (c < Z.shape[1])
        z = np.full(E.shape, np.nan)
        z[ok] = np.where(mask[r[ok], c[ok]], Z[r[ok], c[ok]], np.nan)
        return z
    return f


def compare_company_dem(E, N, Z, log=print):
    """사내 수치지도 DEM(등고선 · 표고점 5 m)과 견줌 → (가운데값, 사분위 25, 75, 곳 수) 또는 None (접속 없음)."""
    try:
        from . import terrain
        if not terrain.db_available():
            return None
        bbox = (np.min(E) - 200, np.min(N) - 200, np.max(E) + 200, np.max(N) + 200)
        cl = terrain.contours_from_db(bbox, int(CRS.split(':')[1])); sp = terrain.spot_heights_from_db(bbox, int(CRS.split(':')[1]))
        P = terrain.lines_to_points(cl, 2.0)
        if len(sp):
            P = np.vstack([P, sp])
        if len(P) < 3:
            return None
        dem = terrain.GridDem(P, cell=5.0, sigma=15.0)
        d = np.asarray(Z) - np.asarray(dem(E, N))
        d = d[np.isfinite(d)]
        if not len(d):
            return None
        return float(np.median(d)), float(np.percentile(d, 25)), float(np.percentile(d, 75)), int(len(d))
    except Exception as ex:                       # noqa: BLE001
        log('  사내 DEM 견줌 못 함: %s' % str(ex)[:120])
        return None


# ---------------------------------------------------------------- 조각 질감 (그래픽 한도 16384 안으로 · 조각마다 질감)
TILE_FACES = 400000


def split_mesh_tiles(mesh_ply, out_dir, max_faces=TILE_FACES):
    """OpenMVS 면 PLY (xyz float32 · 면 uint8 3 + uint32 ×3) → 세모 가운데 기준 격자 조각 PLY 들 → [(경로, 세모 수)]."""
    b = open(mesh_ply, 'rb').read()
    i = b.find(b'end_header'); h = b.index(b'\n', i) + 1
    head = [l.strip() for l in b[:h].decode('latin1').splitlines()]
    nv = int([l for l in head if l.startswith('element vertex')][0].split()[2])
    nf = int([l for l in head if l.startswith('element face')][0].split()[2])
    V = np.frombuffer(b, np.float32, nv * 3, h).reshape(nv, 3)
    Fb = np.frombuffer(b, np.uint8, nf * 13, h + nv * 12).reshape(nf, 13)
    if not (Fb[:, 0] == 3).all():
        raise RuntimeError('면 형식이 다름 (세모만)')
    F = Fb[:, 1:13].copy().view(np.uint32).reshape(nf, 3)
    C = V[F].mean(1)
    k = max(1, int(math.ceil(nf / max_faces)))
    w = float(C[:, 0].max() - C[:, 0].min()) or 1.0; hh = float(C[:, 1].max() - C[:, 1].min()) or 1.0
    nx = max(1, int(round(math.sqrt(k * w / hh)))); ny = max(1, int(math.ceil(k / nx)))
    ix = np.minimum(nx - 1, ((C[:, 0] - C[:, 0].min()) / w * nx).astype(int))
    iy = np.minimum(ny - 1, ((C[:, 1] - C[:, 1].min()) / hh * ny).astype(int))
    tid = iy * nx + ix
    os.makedirs(out_dir, exist_ok=True)
    tiles = []
    for t in range(nx * ny):
        sel = np.nonzero(tid == t)[0]
        if not len(sel):                               # 작은 조각도 버리지 않음 (3D 보기 구멍 · 면 전체가 작을 때 0 조각 막기)
            continue
        f = F[sel]
        u, inv = np.unique(f.reshape(-1), return_inverse=True)
        p = os.path.join(out_dir, 't%02d.ply' % len(tiles))
        with open(p, 'wb') as fp:
            fp.write(('ply\nformat binary_little_endian 1.0\nelement vertex %d\nproperty float x\nproperty float y\nproperty float z\n'
                      'element face %d\nproperty list uchar uint vertex_indices\nend_header\n' % (len(u), len(sel))).encode('ascii'))
            fp.write(V[u].astype(np.float32).tobytes())
            rec = np.empty((len(sel), 13), np.uint8); rec[:, 0] = 3
            rec[:, 1:13] = inv.reshape(-1, 3).astype(np.uint32).view(np.uint8).reshape(-1, 12)
            fp.write(rec.tobytes())
        tiles.append((p, int(len(sel))))
    return tiles


_PLY_TY = {'char': 'i1', 'int8': 'i1', 'uchar': 'u1', 'uint8': 'u1', 'short': 'i2', 'int16': 'i2', 'ushort': 'u2', 'uint16': 'u2',
           'int': 'i4', 'int32': 'i4', 'uint': 'u4', 'uint32': 'u4', 'float': 'f4', 'float32': 'f4', 'double': 'f8', 'float64': 'f8'}


def read_tex_ply(path):
    """질감 PLY (COLMAP mesh_texturer · OpenMVS TextureMesh · web.ply) → (꼭짓점 float64 n×3, 면 m×3, 질감 좌표 m×3×2 (그림 위 = 0),
    질감 번호 m (OpenMVS 는 질감이 여러 장일 수 있음 · texnumber), 질감 그림 경로들 (comment TextureFile 차례))."""
    b = open(path, 'rb').read()
    i = b.find(b'end_header'); h = b.index(b'\n', i) + 1
    elems = []; texs = []
    for l in b[:h].decode('latin1').splitlines():
        p = l.split()
        if p[:2] == ['comment', 'TextureFile'] and len(p) > 2:
            texs.append(os.path.join(os.path.dirname(path), ' '.join(p[2:])))
        elif p[:1] == ['element']:
            elems.append((p[1], int(p[2]), []))
        elif p[:1] == ['property']:
            elems[-1][2].append(p[1:])
    off = h; A = {}
    for name, n, props in elems:                       # 목록 길이는 첫 줄 것 (세모 3 · 질감점 6) · 아래에서 모두 같은지 확인
        dt = []; o = off
        for pr in props:
            if pr[0] == 'list':
                ct, it = np.dtype(_PLY_TY[pr[1]]), np.dtype(_PLY_TY[pr[2]])
                cnt = int(np.frombuffer(b, '<' + ct.str[1:], 1, o)[0])
                dt += [(pr[3] + '#', '<' + ct.str[1:]), (pr[3], '<' + it.str[1:], (cnt,))]
                o += ct.itemsize + cnt * it.itemsize
            else:
                dt.append((pr[1], '<' + _PLY_TY[pr[0]])); o += np.dtype(_PLY_TY[pr[0]]).itemsize
        a = np.frombuffer(b, np.dtype(dt), n, off)
        for nm in a.dtype.names:
            if nm.endswith('#') and n and not (a[nm] == a[nm][0]).all():
                raise RuntimeError('질감 면 형식이 다름 (%s 길이가 줄마다 다름)' % nm[:-1])
        A[name] = a; off += n * a.dtype.itemsize
    v, f = A['vertex'], A['face']
    V = np.stack([v['x'], v['y'], v['z']], 1).astype(np.float64)
    F = f['vertex_indices'].astype(np.int64)
    tc = f['texcoord'].reshape(-1, 3, 2).astype(np.float32)
    tc[..., 1] = 1.0 - tc[..., 1]                       # 그림 위쪽 = 0 (COLMAP · OpenMVS 둘 다 OBJ 꼴 · 1125 99.9 % · 1126 80장 확인)
    TN = f['texnumber'].astype(np.int64) if 'texnumber' in f.dtype.names else np.zeros(len(F), np.int64)
    if not texs:
        texs = [os.path.join(os.path.dirname(path), 'texture.png')]
    if len(F) and (TN.min() < 0 or TN.max() >= len(texs)):
        raise RuntimeError('질감 번호가 그림 수(%d)와 안 맞음' % len(texs))
    return V, F, tc, TN, texs


def write_tex_ply(path, V, F, tc, TN, names):
    """read_tex_ply 꼴 → 질감 PLY (질감 좌표는 OBJ 꼴로 되돌려 씀 · texnumber · comment TextureFile)."""
    nf = len(F)
    rec = np.zeros(nf, np.dtype([('n', 'u1'), ('f', '<i4', (3,)), ('m', 'u1'), ('t', '<f4', (6,)), ('k', '<i4')]))
    rec['n'] = 3; rec['f'] = F; rec['m'] = 6; rec['k'] = TN
    t2 = tc.astype(np.float32).copy(); t2[..., 1] = 1.0 - t2[..., 1]; rec['t'] = t2.reshape(nf, 6)
    with open(path, 'wb') as fp:
        fp.write(('ply\nformat binary_little_endian 1.0\n' + ''.join('comment TextureFile %s\n' % n for n in names) +
                  'element vertex %d\nproperty float x\nproperty float y\nproperty float z\nelement face %d\n'
                  'property list uchar int vertex_indices\nproperty list uchar float texcoord\nproperty int texnumber\nend_header\n'
                  % (len(V), nf)).encode('latin1'))
        fp.write(V.astype(np.float32).tobytes()); fp.write(rec.tobytes())


def tile_views(ws, ply, margin=0.1, nsamp=4000, cap=160):
    """조각 꼭짓점이 사진 안(가장자리 여유 margin)에 비치는 사진 이름들 — sparse_txt (왜곡 안 편 카메라 · 가림은 안 봄 → 넉넉히).
    많으면 비치는 점 수 ÷ 거리² (가깝고 많이 보는 사진) 차례로 cap 장까지 — TextureMesh 는 사진을 다 메모리에 들고 있음
    (5280 px 한 장 ≈ 61 MB · 394장 가운데 조각은 373장이 봄 → 23 GB · 1126)."""
    b = open(ply, 'rb').read()
    i = b.find(b'end_header'); h = b.index(b'\n', i) + 1
    nv = int([l for l in b[:h].decode('latin1').splitlines() if l.startswith('element vertex')][0].split()[2])
    V = np.frombuffer(b, np.float32, nv * 3, h).reshape(nv, 3).astype(np.float64)
    if nv > nsamp:
        V = V[np.linspace(0, nv - 1, nsamp).astype(np.int64)]
    cams = {}
    for l in open(os.path.join(ws, 'sparse_txt', 'cameras.txt'), encoding='utf-8'):
        p = l.split()
        if p and not l.startswith('#'):
            cams[p[0]] = (float(p[2]), float(p[3]), [float(x) for x in p[4:8]])
    L = [l for l in open(os.path.join(ws, 'sparse_txt', 'images.txt'), encoding='utf-8') if not l.startswith('#')]
    out = []
    for l in L[0::2]:
        p = l.split(None, 9)
        if len(p) < 10 or p[8] not in cams:
            continue
        X = V @ _qrot(*map(float, p[1:5])).T + np.array(list(map(float, p[5:8])))
        w, hh, (fx, fy, cx, cy) = cams[p[8]]          # 모든 카메라 모형의 앞 넷 = fx fy cx cy (SIMPLE 꼴은 f f cx cy 아님 → 아래 넉넉히)
        ok = X[:, 2] > 1e-6
        u = fx * X[ok, 0] / X[ok, 2] + cx; v = fy * X[ok, 1] / X[ok, 2] + cy
        ins = (u > -margin * w) & (u < (1 + margin) * w) & (v > -margin * hh) & (v < (1 + margin) * hh)
        if ins.any():
            out.append((ins.sum() / float(np.median(X[ok, 2][ins])) ** 2, p[9].rstrip('\r\n')))
    out.sort(key=lambda x: -x[0])
    return [n for _, n in out[:cap]]


def _read_face_ply(path):
    """split_mesh_tiles 조각 PLY (xyz float32 · 면 uint8 3 + uint32 ×3) → (꼭짓점 float32 n×3, 면 int64 m×3)."""
    b = open(path, 'rb').read()
    i = b.find(b'end_header'); h = b.index(b'\n', i) + 1
    head = [l.strip() for l in b[:h].decode('latin1').splitlines()]
    nv = int([l for l in head if l.startswith('element vertex')][0].split()[2])
    nf = int([l for l in head if l.startswith('element face')][0].split()[2])
    V = np.frombuffer(b, np.float32, nv * 3, h).reshape(nv, 3)
    Fb = np.frombuffer(b, np.uint8, nf * 13, h + nv * 12).reshape(nf, 13)
    return V, Fb[:, 1:13].copy().view(np.uint32).reshape(nf, 3).astype(np.int64)


def _write_face_ply(path, V, F):
    """면 일부만 PLY 로 (쓰는 꼭짓점만 · split_mesh_tiles 꼴)."""
    u, inv = np.unique(F.reshape(-1), return_inverse=True)
    with open(path, 'wb') as fp:
        fp.write(('ply\nformat binary_little_endian 1.0\nelement vertex %d\nproperty float x\nproperty float y\nproperty float z\n'
                  'element face %d\nproperty list uchar uint vertex_indices\nend_header\n' % (len(u), len(F))).encode('ascii'))
        fp.write(V[u].astype(np.float32).tobytes())
        rec = np.empty((len(F), 13), np.uint8); rec[:, 0] = 3
        rec[:, 1:13] = inv.reshape(-1, 3).astype(np.uint32).view(np.uint8).reshape(-1, 12)
        fp.write(rec.tobytes())


def _vert_map(V, Vq):
    """Vq 꼭짓점마다 값(float32)이 같은 V 번호 · 없으면 -1 (TextureMesh 가 내보낸 면을 원래 조각 꼭짓점 번호로 되돌림)."""
    _, inv = np.unique(np.concatenate([V.astype(np.float32), Vq.astype(np.float32)]), axis=0, return_inverse=True)
    inv = inv.reshape(-1)
    first = np.full(int(inv.max()) + 1, -1, np.int64)
    first[inv[:len(V)][::-1]] = np.arange(len(V))[::-1]
    return first[inv[len(V):]]


def nadir_faces(ws, V, F, names, nadir_deg=15.0, ground_deg=60.0):
    """나디르 먼저 질감 (1126 이음매 견줌): 땅 쪽 면 = 위를 보는 면(연직에서 ground_deg 안) 이면서 나디르 사진(광축이 연직 아래에서
    nadir_deg 안)에 비치는 면. → (땅 쪽 면 bool, 나디르 사진 이름 집합) · 나디르가 없거나 · 모두 나디르거나 · 땅 쪽 면이 거의 없으면 None.
    까닭: 경사 사진(M4E 스마트 경사 33°)은 땅을 비스듬히 봐 흐리고 밝기가 달라, 섞이면 조각마다 선명도 · 밝기가 달라 이음이 보임."""
    s, R, t, _, _ = model_to_ecef(ws)
    cams = {}
    for l in open(os.path.join(ws, 'sparse_txt', 'cameras.txt'), encoding='utf-8'):
        p = l.split()
        if p and not l.startswith('#'):
            cams[p[0]] = (float(p[2]), float(p[3]), [float(x) for x in p[4:8]])
    L = [l for l in open(os.path.join(ws, 'sparse_txt', 'images.txt'), encoding='utf-8') if not l.startswith('#')]
    pose = {}
    for l in L[0::2]:
        p = l.split(None, 9)
        if len(p) >= 10 and p[9].rstrip('\r\n') in names and p[8] in cams:
            pose[p[9].rstrip('\r\n')] = (_qrot(*map(float, p[1:5])), np.array(list(map(float, p[5:8]))), cams[p[8]])
    if not pose:
        return None
    X = s * (R @ np.mean([-Rc.T @ tc for Rc, tc, _ in pose.values()], 0)) + t
    up = R.T @ (X / np.linalg.norm(X))                  # 모형 좌표의 위 (지구 중심 → 사진 가운데 · 0.2° 안)
    nad = {n for n, (Rc, tc, _) in pose.items() if (Rc.T @ np.array([0, 0, 1.0])) @ -up > math.cos(math.radians(nadir_deg))}
    if not nad or len(nad) == len(pose):
        return None
    P = V[F].astype(np.float64)
    nrm = np.cross(P[:, 1] - P[:, 0], P[:, 2] - P[:, 0])
    cu = nrm @ up / np.maximum(np.linalg.norm(nrm, axis=1), 1e-12)
    if np.median(cu) < 0:                                # 면 감긴 방향이 아래로 (OpenMVS 판에 따라)
        cu = -cu
    cen = P.mean(1); seen = np.zeros(len(F), bool)
    for n in nad:                                        # 가운데가 나디르 사진 안에 비침 (가림은 TextureMesh 가 봄 → 못 칠한 면은 둘째 차례로)
        Rc, tc, (w, hh, (fx, fy, cx, cy)) = pose[n]
        Xc = cen @ Rc.T + tc
        ok = Xc[:, 2] > 1e-6; z = np.where(ok, Xc[:, 2], 1.0)
        u = fx * Xc[:, 0] / z + cx; v = fy * Xc[:, 1] / z + cy
        seen |= ok & (u > 0) & (u < w) & (v > 0) & (v < hh)
    g = (cu > math.cos(math.radians(ground_deg))) & seen
    return (g, nad) if g.sum() > 0.05 * len(F) else None


def texture_tile_mvs(colmap, mvs, ws, tex_ws, ply, d, logp):
    """조각 하나 → d/tex.ply + 질감 그림 (OpenMVS TextureMesh · 원본 크기 사진 · 그 조각을 보는 사진만 → 사진이 많아도 메모리 작게).
    이음 고르기(전역 · 지역)는 끔 — 2.4.0 은 켜면 면이 까맣게 칠해짐 (1126 80장 · 1126 47장 다시: 전역 99.9 % · 지역 83 % · 둘 다 92 % ·
    그래픽 카드로 해도 같음 · 대신 level_mvs_tile). 선명하게 하기도 끔 (--sharpness-weight 0 · 기본 0.5 는 조각마다 잡티 · 까만 점이 커져
    이음이 더 보임 · 47장 이음 차 16.5 → 14.0).
    나디르 먼저 (nadir_faces · 1126 JACK 확대 화면 이음매): 땅 쪽 면은 나디르 사진만으로 (n/) · 나머지(벽 · 나디르로 못 칠한 면)는
    모든 사진으로 (o/) 칠해 한 tex.ply 로 합침 — 47장 조각 4: 조각(patch) 15,326 → 3,321 · 이음 모서리 −68 % · 58 → 24초.
    나눠 칠하기가 안 되면 예전처럼 모든 사진 한 번에. → 실패 사유 (없으면 None)."""
    os.makedirs(d, exist_ok=True)
    img_dir = os.path.join(tex_ws, 'images')
    allnames = sorted(os.listdir(img_dir))
    try:
        names = set(tile_views(ws, ply))
    except (OSError, ValueError, IndexError, KeyError) as ex:
        names = set(allnames); log('  조각 사진 고르기 못 함 (%s) → 모든 사진' % ex)
    names &= set(allnames)
    if len(names) < 2:
        return '이 조각을 보는 사진 %d장' % len(names)
    try:                                               # 모형의 모든 사진 (폴더에 없는 사진도 빼야 TextureMesh 가 안 멈춤 · 1126)
        L = [l for l in open(os.path.join(ws, 'sparse_txt', 'images.txt'), encoding='utf-8') if not l.startswith('#')]
        model_names = {p[9].rstrip('\r\n') for p in (l.split(None, 9) for l in L[0::2]) if len(p) >= 10}
    except OSError:
        model_names = set()

    def scene(sd, keep, tag):                          # keep 사진만 든 OpenMVS 장면 sd/scene.mvs (사진 경로가 이 폴더 기준 → 여기서 칠함)
        os.makedirs(sd, exist_ok=True)
        with open(os.path.join(sd, 'drop.txt'), 'w', encoding='utf-8') as fp:
            fp.write(''.join(n + '\n' for n in sorted((model_names | set(allnames)) - keep)))
        sp = os.path.join(sd, 'sparse')
        shutil.rmtree(sp, ignore_errors=True); os.makedirs(sp)
        rc = run([colmap, 'image_deleter', '--input_path', os.path.join(tex_ws, 'sparse'), '--output_path', sp,
                  '--image_names_path', os.path.join(sd, 'drop.txt')], logp + '_a%s.log' % tag)
        if rc != 0:
            return 'image_deleter 종료코드 %d' % rc
        rc = run([os.path.join(mvs, 'InterfaceCOLMAP.exe'), '-i', '.', '-o', 'scene.mvs', '--image-folder', os.path.abspath(img_dir), '-w', '.'],
                 logp + '_b%s.log' % tag, cwd=sd)
        shutil.rmtree(sp, ignore_errors=True)
        if rc != 0 or not os.path.exists(os.path.join(sd, 'scene.mvs')):
            return 'InterfaceCOLMAP 종료코드 %d' % rc
        return None

    def tex(sd, mesh, tag, extra=()):
        rc = run([os.path.join(mvs, 'TextureMesh.exe'), 'scene.mvs', '-m', os.path.abspath(mesh), '-o', 'tex.mvs', '--export-type', 'ply',
                  '--max-texture-size', '8192', '--global-seam-leveling', '0', '--local-seam-leveling', '0', '--sharpness-weight', '0']
                 + list(extra) + mvs_cuda_opt(mvs) + ['-w', '.'], logp + '_c%s.log' % tag, cwd=sd)
        for f in ('scene.mvs', 'tex.mvs', 'drop.txt'):
            if os.path.exists(os.path.join(sd, f)):
                os.remove(os.path.join(sd, f))
        return None if rc == 0 and os.path.exists(os.path.join(sd, 'tex.ply')) else 'TextureMesh 종료코드 %d' % rc

    try:
        V, F = _read_face_ply(ply)
        split = nadir_faces(ws, V, F, names)
    except Exception as ex:                            # noqa: BLE001 — 자료 읽기 · 좌표 맞춤 → 한 번에 칠하기로
        split = None; log('  나디르 먼저 못 함 (%s) → 모든 사진 한 번에' % ex)
    if split is not None:
        try:                                           # 그림 파일 · 메모리 · 파일 잡힘 예외도 예전 방식으로 (매핑이 멈추지 않게 · 1126 검토)
            err = _texture_nadir_first(scene, tex, V, F, split, names, d)
        except Exception as ex:                        # noqa: BLE001
            err = str(ex)[:200] or type(ex).__name__
        if not err:
            return None
        log('  나디르 먼저 질감 안 됨 (%s) → 모든 사진 한 번에' % err)
        for sub in ('n', 'o'):
            shutil.rmtree(os.path.join(d, sub), ignore_errors=True)
        if os.path.exists(os.path.join(d, 'tex.ply')):
            os.remove(os.path.join(d, 'tex.ply'))
    err = scene(d, names, '') or tex(d, ply, '', ['--empty-color', str(0xFF00FF)])
    if not err:
        n = _fix_empty_tex_ply(os.path.join(d, 'tex.ply'))
        if n:
            log('  못 칠한 면 %d → 이웃 면 색으로 메움' % n)
    return err


EMPTY_BGR = [255, 0, 255]            # 못 칠한 면 표시 색 (자홍 · --empty-color 0xFF00FF) — 사진에 없는 색이라 찾기 쉬움


def _empty_faces(tc, TN, tx):
    """질감 좌표가 «못 칠한 면 표시 색» 자리를 가리키는 면 → bool 배열 (세모 안 세 점이 모두 그 색) · 질감 그림을 못 읽으면 None."""
    import cv2
    emp = np.ones(len(tc), bool)
    for k, x in enumerate(tx):
        mk = TN == k
        if not mk.any():
            continue
        im = cv2.imdecode(np.fromfile(x, np.uint8), cv2.IMREAD_COLOR)
        if im is None:
            return None
        hh, ww = im.shape[:2]
        for bw in ((1 / 3., 1 / 3., 1 / 3.), (0.6, 0.2, 0.2), (0.2, 0.2, 0.6)):
            uv = np.einsum('j,fjk->fk', np.array(bw, np.float32), tc[mk])
            c = im[np.clip((uv[:, 1] * hh).astype(int), 0, hh - 1), np.clip((uv[:, 0] * ww).astype(int), 0, ww - 1)]
            emp[mk] &= (c == EMPTY_BGR).all(1)
        del im
    return emp


def _fill_empty_faces(V, F, tc, TN, emp):
    """못 칠한 면 (어느 사진에도 안 찍힌 면 — 나무 아래 · 파고든 옆면) 을 이웃 면의 색으로 (JACK 1214 «3D 에 파랗게 깨진 조각»).
    엔진은 그런 면을 모두 «빈 면 색» 작은 조각 하나에 묶어 둠 (기본 = 파랑) → 면마다 가장 가까운 칠해진 면을 찾아
    (꼭짓점을 함께 쓰는 이웃부터 한 겹씩 번져 감 · 끝까지 못 닿은 외딴 조각은 무게중심이 가장 가까운 면) 그 면 가운데 색을 가리키게 함.
    → (tc, TN, 메운 면 수). 칠해진 면이 하나도 없으면 그대로."""
    emp = np.asarray(emp, bool)
    n_emp = int(emp.sum())
    if not n_emp or n_emp == len(F):
        return tc, TN, 0
    tf = np.nonzero(~emp)[0]
    donor_v = np.full(len(V), -1, np.int64)              # 꼭짓점 → 그 꼭짓점을 쓰는 칠해진 면 (번져 가며 채움)
    donor_v[F[tf].ravel()] = np.repeat(tf, 3)
    src = np.full(len(F), -1, np.int64)                  # 못 칠한 면 → 색을 빌릴 면
    todo = np.nonzero(emp)[0]
    for _ in range(500):
        if not len(todo):
            break
        best = donor_v[F[todo]].max(1)
        got = best >= 0
        if not got.any():
            break
        f_ok = todo[got]
        src[f_ok] = best[got]
        vv = F[f_ok].ravel(); dd = np.repeat(best[got], 3)
        m = donor_v[vv] < 0
        donor_v[vv[m]] = dd[m]
        todo = todo[~got]
    if len(todo):                                        # 칠해진 면과 이어지지 않은 외딴 조각 → 무게중심이 가장 가까운 칠해진 면
        pick = tf if len(tf) <= 200000 else tf[np.linspace(0, len(tf) - 1, 200000).astype(np.int64)]
        ct = V[F[pick]].mean(1).astype(np.float32)
        for i in range(0, len(todo), 256):
            q = V[F[todo[i:i + 256]]].mean(1).astype(np.float32)
            d2 = ((q[:, None, :] - ct[None, :, :]) ** 2).sum(2)
            src[todo[i:i + 256]] = pick[d2.argmin(1)]
    ff = np.nonzero(emp)[0]
    tc = tc.copy(); TN = TN.copy()
    tc[ff] = tc[src[ff]].mean(1)[:, None, :]             # 세 꼭짓점 모두 빌린 면의 가운데 점 = 그 색 한 가지로
    TN[ff] = TN[src[ff]]
    return tc, TN, n_emp


def _paint_out_empty(paths):
    """질감 그림에 남은 «못 칠한 면 표시 색» (조각 사이 틈 · 빈 면 조각 · 안 쓰는 바탕) 을 이웃 색으로 지움 → 지운 화소 수.
    면을 다 메운 뒤에 부름 — 틈의 표시 색이 조각 가장자리 화소에 걸려 멀리서 색 테로 비치지 않게 (예전 = 엔진 기본 주황 · 지금 = 자홍).
    둘레 색을 한 화소씩 8번 번지게 하고 (틈은 몇 화소 폭) 그래도 남은 넓은 바탕은 그림 가운데 색으로. 메모리를 아끼려 8비트 그대로 처리."""
    import cv2
    tot = 0
    k3 = np.ones((3, 3), np.uint8)
    for x in dict.fromkeys(paths):
        im = cv2.imdecode(np.fromfile(x, np.uint8), cv2.IMREAD_COLOR)
        if im is None:
            continue
        bad = (im == EMPTY_BGR).all(2)
        n = int(bad.sum())
        if not n:
            continue
        tot += n
        if n == bad.size:
            continue
        med = np.median(im[~bad][::max(1, (bad.size - n) // 200000)], 0).astype(np.uint8)
        for _ in range(8):
            if not bad.any():
                break
            src = im.copy(); src[bad] = 0
            grow = cv2.dilate(src, k3)                         # 둘레의 칠해진 화소 색 (채널마다 가장 밝은 이웃)
            near = cv2.dilate((~bad).astype(np.uint8), k3) > 0
            hit = bad & near
            im[hit] = grow[hit]; bad = bad & ~hit
        im[bad] = med
        ok, buf = cv2.imencode(os.path.splitext(x)[1] or '.png', im)
        if ok:
            buf.tofile(x)
    return tot


def _fix_empty_tex_ply(path):
    """질감 PLY 한 개에서 못 칠한 면을 이웃 색으로 (한 번에 칠하는 길 · texture_tile_mvs 끝) → 메운 면 수 (못 하면 0 · 그대로 둠)."""
    try:
        V, F, tc, TN, tx = read_tex_ply(path)
        emp = _empty_faces(tc, TN, tx)
        if emp is None:
            return 0
        if not emp.any():
            _paint_out_empty(tx)                         # 못 칠한 면이 없어도 틈의 표시 색은 지움
            return 0
        tc, TN, n = _fill_empty_faces(V, F, tc, TN, emp)
        if n:
            write_tex_ply(path, V, F, tc, TN, [os.path.relpath(x, os.path.dirname(path)).replace('\\', '/') for x in tx])
        _paint_out_empty(tx)
        return n
    except Exception as ex:                              # noqa: BLE001 — 메우기는 덤 (못 해도 질감은 그대로 씀)
        log('  못 칠한 면 메우기 못 함 (%s)' % (str(ex)[:120] or type(ex).__name__))
        return 0


def _texture_nadir_first(scene, tex, V, F, split, names, d):
    """texture_tile_mvs 의 나디르 먼저 두 차례 → d/tex.ply (질감 그림은 n/ · o/ 에 · 꼭짓점 = 원래 조각 그대로라 이음 짝을
    level_mvs_tile 이 찾음) → 실패 사유 (없으면 None)."""
    import cv2
    G, nad = split
    dn, do = os.path.join(d, 'n'), os.path.join(d, 'o')
    err = scene(dn, nad, '_n')
    if err:
        return err
    _write_face_ply(os.path.join(dn, 'g.ply'), V, F[G])
    # 못 칠한 면(가림 · 사진 밖)은 자홍(255, 0, 255)으로 칠하게 해 찾음 · 구멍 메우기(--close-holes)는 끔 (나눈 경계를 메우면 겹침)
    err = tex(dn, os.path.join(dn, 'g.ply'), '_n', ['--empty-color', str(0xFF00FF), '--close-holes', '0'])
    os.remove(os.path.join(dn, 'g.ply'))
    if err:
        return err
    V1, F1, tc1, TN1, tx1 = read_tex_ply(os.path.join(dn, 'tex.ply'))
    emp = _empty_faces(tc1, TN1, tx1)                    # 세모 안 세 점이 모두 자홍 = 못 칠한 면
    if emp is None:
        return '질감 그림 못 읽음'
    F1m = _vert_map(V, V1)[F1]
    if (F1m < 0).any():
        return '나디르 질감 꼭짓점을 원래 조각에서 못 찾음'
    Fo = np.concatenate([F[~G], F1m[emp]])
    parts = [(F1m[~emp], tc1[~emp], TN1[~emp], tx1)]
    emps = [np.zeros(int((~emp).sum()), bool)]           # 합친 뒤 못 칠한 면 (나머지 차례에서도 못 칠한 것) → 끝에서 이웃 색으로
    if len(Fo):
        err = scene(do, names, '_o')
        if err:
            return err
        _write_face_ply(os.path.join(do, 'o.ply'), V, Fo)
        err = tex(do, os.path.join(do, 'o.ply'), '_o', ['--empty-color', str(0xFF00FF), '--close-holes', '0'])
        os.remove(os.path.join(do, 'o.ply'))
        if err:
            return err
        V2, F2, tc2, TN2, tx2 = read_tex_ply(os.path.join(do, 'tex.ply'))
        F2m = _vert_map(V, V2)[F2]
        if (F2m < 0).any():
            return '나머지 질감 꼭짓점을 원래 조각에서 못 찾음'
        parts.append((F2m, tc2, TN2, tx2))
        e2 = _empty_faces(tc2, TN2, tx2)                 # 모든 사진으로도 못 칠한 면 (어느 사진에도 안 찍힘) — 예전엔 엔진 기본 «빈 면 색» (파랑) 그대로
        emps.append(e2 if e2 is not None else np.zeros(len(F2m), bool))
        os.remove(os.path.join(do, 'tex.ply'))
    os.remove(os.path.join(dn, 'tex.ply'))
    names_out, Fs, Ts, Ks = [], [], [], []
    for Fp, tcp, TNp, txp in parts:
        Fs.append(Fp); Ts.append(tcp); Ks.append(TNp + len(names_out))
        names_out += [os.path.relpath(x, d).replace('\\', '/') for x in txp]
    Fa, Ta, Ka = np.concatenate(Fs), np.concatenate(Ts), np.concatenate(Ks)
    n_fill = 0
    try:
        Ta, Ka, n_fill = _fill_empty_faces(V, Fa, Ta, Ka, np.concatenate(emps))
    except Exception as ex:                              # noqa: BLE001 — 메우기는 덤 (못 해도 질감은 그대로)
        log('  못 칠한 면 메우기 못 함 (%s)' % (str(ex)[:120] or type(ex).__name__))
    write_tex_ply(os.path.join(d, 'tex.ply'), V.astype(np.float64), Fa, Ta, Ka, names_out)
    try:
        _paint_out_empty([x for _, _, _, txp in parts for x in txp])
    except Exception as ex:                              # noqa: BLE001
        log('  질감 그림의 표시 색 지우기 못 함 (%s)' % (str(ex)[:120] or type(ex).__name__))
    log('  나디르 먼저 · 땅 쪽 면 %d (나디르 %d장 · 못 칠함 %d) · 나머지 %d (사진 %d장)%s' % (
        int(G.sum()), len(nad), int(emp.sum()), len(Fo), len(names), ' · 어느 사진에도 없는 면 %d → 이웃 면 색으로 메움' % n_fill if n_fill else ''))
    return None


def level_mvs_tile(d, quality=92, sigma=8.0):
    """OpenMVS 조각 질감 뒷손질 → d/web.ply + d/webN.jpg (tex.ply · tex*.png 는 지움) → 정보 dict.
    ① 조각(patch = 한 사진에서 떼어 온 세모 묶음)마다 RGB 더하기 값 하나로 이음 양쪽 색을 맞춤 (OpenMVS 이음 고르기 대신 ·
       가림 · 어긋남 표본은 Huber 로 약하게) ② 질감 그림에서 안 쓴 곳 잘라냄 (2의 거듭제곱 크기라 절반쯤 빔)
    ③ 빈 칸을 이웃 색으로 메움 (줄인 그림 · 먼 거리에서 주황 테가 비치지 않게)
    ④ (②보다 먼저) 이음 가까이 섞기 — ①로 못 맞춘 이음 차를 이음에서 sigma 텍셀 안쪽으로 부드럽게 (47장 조각 4 이음 세모 색 차 18.3 → 16.8)."""
    import cv2
    t0 = time.time()
    V, F, tc, TN, texs = read_tex_ply(os.path.join(d, 'tex.ply'))
    m = len(F)
    # 모서리를 함께 쓰는 세모 짝 → 같은 조각(같은 질감 · 모서리 두 끝 질감 좌표가 같음) 인지
    e = np.concatenate([F[:, [0, 1]], F[:, [1, 2]], F[:, [2, 0]]]); fi = np.tile(np.arange(m), 3)
    ej = np.repeat(np.array([[0, 1], [1, 2], [2, 0]]), m, axis=0)       # 세모 안 꼭짓점 자리
    sw = e[:, 0] > e[:, 1]
    e[sw] = e[sw][:, ::-1]; ej[sw] = ej[sw][:, ::-1]
    key = e[:, 0] * (int(F.max()) + 1) + e[:, 1]
    o = np.argsort(key, kind='stable'); k2 = key[o]
    s = np.nonzero(k2[1:] == k2[:-1])[0]
    f1, f2 = fi[o][s], fi[o][s + 1]
    j1, j2 = ej[o][s], ej[o][s + 1]
    ua1, ub1 = tc[f1, j1[:, 0]], tc[f1, j1[:, 1]]; ua2, ub2 = tc[f2, j2[:, 0]], tc[f2, j2[:, 1]]
    same = (TN[f1] == TN[f2]) & (np.abs(ua1 - ua2).max(1) < 1e-6) & (np.abs(ub1 - ub2).max(1) < 1e-6)
    lab = np.arange(m); p, q = f1[same], f2[same]
    while True:                                          # 이어진 묶음 번호 (작은 번호로 모으고 포인터 뛰기)
        lp, lq = lab[p], lab[q]; mn = np.minimum(lp, lq)
        if not ((lp != mn) | (lq != mn)).any():
            break
        np.minimum.at(lab, lp, mn); np.minimum.at(lab, lq, mn); lab = lab[lab]
    _, pid = np.unique(lab, return_inverse=True); npc = int(pid.max()) + 1 if m else 0
    ims = [cv2.imdecode(np.fromfile(x, np.uint8), cv2.IMREAD_COLOR) for x in texs]
    if any(x is None for x in ims):
        raise RuntimeError('질감 그림 못 읽음')
    # 이음 표본: 다른 조각끼리 붙은 모서리의 두 끝 + 가운데 · 양쪽 그림에서 3×3 평균
    sm = ~same & (pid[f1] != pid[f2])
    blur = [cv2.blur(x, (3, 3)).astype(np.float32) for x in ims]

    def samp(tn, uv):
        r = np.zeros((len(uv), 3), np.float32)
        for k, im in enumerate(blur):
            mk = tn == k
            hh, ww = im.shape[:2]
            r[mk] = im[np.clip((uv[mk, 1] * hh).astype(int), 0, hh - 1), np.clip((uv[mk, 0] * ww).astype(int), 0, ww - 1)]
        return r
    P1 = np.tile(pid[f1[sm]], 3); P2 = np.tile(pid[f2[sm]], 3)
    dlt = (samp(np.tile(TN[f1[sm]], 3), np.concatenate([ua1[sm], ub1[sm], (ua1[sm] + ub1[sm]) / 2])) -
           samp(np.tile(TN[f2[sm]], 3), np.concatenate([ua2[sm], ub2[sm], (ua2[sm] + ub2[sm]) / 2]))).astype(np.float64)
    # 조각마다 더하기 값 x: Σ w (x1 − x2 + d)² + 0.02·차수·x² 최소 → 대각 전처리 켤레 기울기 (Huber 다시 무게 2번)
    x = np.zeros((npc, 3)); w = np.ones(len(dlt))
    for _ in range(3 if len(dlt) else 0):
        deg = np.bincount(P1, w, npc) + np.bincount(P2, w, npc); dg = deg + 0.02 * np.maximum(deg, 1.0)

        def Ax(z):
            y = dg[:, None] * z
            for c in range(3):
                y[:, c] -= np.bincount(P1, w * z[P2, c], npc) + np.bincount(P2, w * z[P1, c], npc)
            return y
        b_ = np.stack([np.bincount(P2, w * dlt[:, c], npc) - np.bincount(P1, w * dlt[:, c], npc) for c in range(3)], 1)
        r = b_ - Ax(x); z = r / dg[:, None]; pp = z.copy(); rz = (r * z).sum(0)
        for _ in range(400):
            Ap = Ax(pp); al = rz / np.maximum((pp * Ap).sum(0), 1e-12)
            x += al * pp; r -= al * Ap
            if np.abs(r).max() < 1e-3:
                break
            z = r / dg[:, None]; rz2 = (r * z).sum(0); pp = z + rz2 / np.maximum(rz, 1e-12) * pp; rz = rz2
        w = 1.0 / np.maximum(1.0, np.abs(x[P1] - x[P2] + dlt).mean(1) / 12.0)
    # ④ 이음 가까이 섞기 (1126 · mvs-texturing 지역 이음 고르기 꼴): 이음 모서리를 텍셀마다 짚어 더하기 값 뒤에도 남은 차 r →
    #    이쪽 −r/2 · 저쪽 +r/2 (양쪽이 가운데 색에서 만남) · 조각 네모 안에서 가우스 σ 로 퍼뜨리고 이음에서 멀어질수록 0 (조각 안쪽은 그대로)
    sz = np.array([im.shape[1::-1] for im in ims], np.float64)
    i_s = np.nonzero(sm)[0]
    ln = np.maximum(np.linalg.norm((ub1[i_s] - ua1[i_s]) * sz[TN[f1[i_s]]], axis=1), np.linalg.norm((ub2[i_s] - ua2[i_s]) * sz[TN[f2[i_s]]], axis=1))
    ns = np.clip(np.ceil(ln).astype(np.int64) + 1, 2, 256)
    ei = np.repeat(i_s, ns)
    tt = ((np.arange(len(ei)) - np.repeat(np.cumsum(ns) - ns, ns)) / np.repeat(ns - 1, ns).astype(np.float64))[:, None].astype(np.float32)
    uv1 = ua1[ei] + tt * (ub1[ei] - ua1[ei]); uv2 = ua2[ei] + tt * (ub2[ei] - ua2[ei])
    rr = np.clip((samp(TN[f1[ei]], uv1) + x[pid[f1[ei]]] - samp(TN[f2[ei]], uv2) - x[pid[f2[ei]]]).astype(np.float32), -40.0, 40.0)
    loc = [(TN[f1[ei]], uv1, -0.5 * rr), (TN[f2[ei]], uv2, 0.5 * rr)]
    blur.clear()                                         # 큰 그림 메모리 풀기
    g0 = math.sqrt(2 * math.pi) * sigma                  # 텍셀마다 표본 하나인 곧은 이음 위 den = 1 / g0
    names = []; tc2 = tc.copy(); info = {'patches': npc, 'seams': int(sm.sum()), 'shift': round(float(np.abs(x).mean()), 1) if npc else 0.0,
                                         'local': round(float(np.abs(rr).mean()), 1) if len(rr) else 0.0}
    for k, im in enumerate(ims):
        hh, ww = im.shape[:2]
        fk = np.nonzero(TN == k)[0]
        if not len(fk):
            names.append(None); continue
        uvp = tc[fk] * [ww, hh]
        lo = np.floor(uvp.min(1)).astype(int) - 1; hi = np.ceil(uvp.max(1)).astype(int) + 2
        pk = pid[fk]; od = np.argsort(pk, kind='stable'); pks = pk[od]
        st = np.r_[0, np.nonzero(np.diff(pks))[0] + 1]
        x0 = np.maximum(np.minimum.reduceat(lo[od, 0], st), 0); y0 = np.maximum(np.minimum.reduceat(lo[od, 1], st), 0)
        x1 = np.maximum.reduceat(hi[od, 0], st); y1 = np.maximum.reduceat(hi[od, 1], st)
        imf = im.astype(np.float32)
        acc = np.zeros((hh, ww, 3), np.float32); cnt = np.zeros((hh, ww), np.float32)
        for kk, uv, cv in loc:
            mk = kk == k
            if mk.any():
                fl = (np.clip((uv[mk, 1] * hh).astype(np.int64), 0, hh - 1) * ww + np.clip((uv[mk, 0] * ww).astype(np.int64), 0, ww - 1))
                for c in range(3):
                    acc[..., c] += np.bincount(fl, cv[mk, c], hh * ww).reshape(hh, ww).astype(np.float32)
                cnt += np.bincount(fl, None, hh * ww).reshape(hh, ww).astype(np.float32)
        for P, a0, b0, a1, b1 in zip(pks[st], x0, y0, x1, y1):       # OpenMVS 는 조각 네모를 겹치지 않게 쌓음 (테두리 여유 안)
            imf[b0:b1, a0:a1] += x[P].astype(np.float32)
            cn = cnt[b0:b1, a0:a1]
            if cn.any():                                   # 이 조각 표본만 (네모 안에서 흐림 → 이웃 조각으로 안 샘)
                num = cv2.GaussianBlur(acc[b0:b1, a0:a1], (0, 0), sigma); den = cv2.GaussianBlur(cn, (0, 0), sigma)
                imf[b0:b1, a0:a1] += num * (np.minimum(1.0, den * g0) / np.maximum(den, 1e-6))[..., None]
        del acc, cnt
        used = np.zeros((hh, ww), np.uint8)
        cv2.fillPoly(used, list(np.round(uvp * 16).astype(np.int32)), 255, lineType=cv2.LINE_8, shift=4)
        used = cv2.dilate(used, np.ones((5, 5), np.uint8)) > 0
        ys, xs = np.nonzero(used.any(1))[0], np.nonzero(used.any(0))[0]
        cy0, cy1 = max(0, ys[0] - 4), min(hh, ys[-1] + 5); cx0, cx1 = max(0, xs[0] - 4), min(ww, xs[-1] + 5)
        imf = imf[cy0:cy1, cx0:cx1]; used = used[cy0:cy1, cx0:cx1]
        tc2[fk, :, 0] = (tc[fk, :, 0] * ww - cx0) / (cx1 - cx0); tc2[fk, :, 1] = (tc[fk, :, 1] * hh - cy0) / (cy1 - cy0)
        acc = imf * used[..., None]; wm = used.astype(np.float32)
        for sg in (2, 6, 18):                              # 빈 칸 메우기 (흐린 평균을 넓혀 가며)
            num = cv2.GaussianBlur(acc, (0, 0), sg); den = cv2.GaussianBlur(wm, (0, 0), sg)
            fill = (den > 1e-3) & ~used
            imf[fill] = num[fill] / den[fill][:, None]
            used = used | fill; wm = used.astype(np.float32); acc = imf * used[..., None]
        imf[~used] = 128
        nm = 'web%d.jpg' % k
        ok, buf = cv2.imencode('.jpg', np.clip(imf + 0.5, 0, 255).astype(np.uint8), [cv2.IMWRITE_JPEG_QUALITY, quality])
        if not ok:
            raise RuntimeError('질감 그림 저장 실패')
        buf.tofile(os.path.join(d, nm)); names.append(nm)
        info.setdefault('size', []).append([int(cx1 - cx0), int(cy1 - cy0)])
    keep = [k for k, n in enumerate(names) if n]          # 안 쓰인 질감은 빼고 번호 다시
    remap = np.full(len(names), -1, np.int64); remap[keep] = np.arange(len(keep))
    write_tex_ply(os.path.join(d, 'web.ply'), V, F, tc2, remap[TN], [names[k] for k in keep])
    for f in [os.path.join(d, 'tex.ply')] + texs:
        if os.path.exists(f):
            os.remove(f)
    info['sec'] = round(time.time() - t0, 1)
    return info


def read_textured_ply(td):
    """조각 질감 폴더 → read_tex_ply 꼴 — web.ply (OpenMVS + 뒷손질 · 1126) 없으면 mesh.ply (COLMAP · 그 앞 판)."""
    p = os.path.join(td, 'web.ply')
    return read_tex_ply(p if os.path.exists(p) else os.path.join(td, 'mesh.ply'))


def tex_ply_exists(td):
    return os.path.exists(os.path.join(td, 'web.ply')) or os.path.exists(os.path.join(td, 'mesh.ply'))


def tiles_to_web(tex_dirs, s, R, t, out, max_tex=MAX_TEX, origin=None, max_hi=MAX_TEX_HI, crop=None):
    """조각마다 질감 면 → data/tiles/tNN.bin (위치 float32×3 · 질감 float32×2, 세모마다 셋) + tNN.jpg · data/mesh.json.
    한 조각에 질감이 여러 장이면 장마다 보기 조각 하나. tex = 한 변 max_tex 이하 (늘 읽음) ·
    tex_hi = 원래 크기 (한 변 max_hi 이하 · tex 보다 클 때만 · 보기 화면이 가까운 조각만 바꿔 읽음) + texsize_hi."""
    from PIL import Image
    Image.MAX_IMAGE_PIXELS = None
    parts = [read_textured_ply(d) for d in tex_dirs]
    allE = []
    conv = []
    for V, fi, tc, tn, texs in parts:
        E, N, H = to_5186_h(s * (V @ R.T) + t)
        conv.append((E, N, H)); allE.append((np.median(E), np.median(N), np.percentile(H, 5), len(E)))
    w = np.array([a[3] for a in allE], float)
    o = [round(float(np.average([a[0] for a in allE], weights=w)), 1), round(float(np.average([a[1] for a in allE], weights=w)), 1),
         round(float(min(a[2] for a in allE)), 1)] if origin is None else [float(v) for v in origin]   # 원점이 정해져 있으면 그대로 (관로 자료와 맞게)
    tdir = os.path.join(out, 'tiles'); os.makedirs(tdir, exist_ok=True)
    for f in glob.glob(os.path.join(tdir, '*')):
        os.remove(f)
    tiles = []; mn = np.full(3, np.inf); mx = np.full(3, -np.inf); tris = 0
    fit = lambda im, cap: im if max(im.size) <= cap else im.resize(           # noqa: E731
        (max(1, int(im.size[0] * cap / max(im.size))), max(1, int(im.size[1] * cap / max(im.size)))), Image.LANCZOS)
    for (V, fi, tc, tn, texs), (E, N, H) in zip(parts, conv):
        if crop:                                          # 잘라내기 = 경계선을 따라 세모를 자름 (톱니 없이 · 1214)
            E, N, H, fi, tc, tn = crop_clip(E, N, H, fi, tc, tn, crop)
        vpos = np.stack([E - o[0], N - o[1], H - o[2]], 1).astype(np.float32)
        keep = np.ones(len(fi), bool)
        for q in np.unique(tn):
            sel = (tn == q) & keep; k = len(tiles)
            if not sel.any():
                continue
            pos = vpos[fi[sel].reshape(-1)]
            with open(os.path.join(tdir, 't%02d.bin' % k), 'wb') as fp:
                fp.write(pos.tobytes()); fp.write(tc[sel].reshape(-1, 2).astype(np.float32).tobytes())
            src = texs[q]
            im = Image.open(src).convert('RGB')
            ent = {'bin': 'tiles/t%02d.bin' % k, 'tex': 'tiles/t%02d.jpg' % k, 'verts': int(len(pos)), 'tris': int(sel.sum())}
            if max(im.size) > max_tex:                     # 고해상도 = 원래 그림 (jpg 면 다시 누르지 않고 복사)
                hi = fit(im, max_hi)
                if hi is im and src.lower().endswith('.jpg'):
                    shutil.copyfile(src, os.path.join(tdir, 't%02d_hi.jpg' % k))
                else:
                    hi.save(os.path.join(tdir, 't%02d_hi.jpg' % k), quality=90)
                ent.update(tex_hi='tiles/t%02d_hi.jpg' % k, texsize_hi=list(hi.size))
                del hi
            im = fit(im, max_tex)
            im.save(os.path.join(tdir, 't%02d.jpg' % k), quality=90)
            ent['texsize'] = list(im.size)
            tiles.append(ent)
            mn = np.minimum(mn, pos.min(0)); mx = np.maximum(mx, pos.max(0)); tris += int(sel.sum())
    for f in ('mesh.bin', 'tex.jpg'):                   # 옛 한 덩어리 자료는 지움
        if os.path.exists(os.path.join(out, f)):
            os.remove(os.path.join(out, f))
    if not tiles:                                       # 잘라내기 안쪽에 세모가 없음 → 무한대 대신 0 (보기 화면 JSON 이 깨지지 않게)
        mn = np.zeros(3); mx = np.zeros(3)
    meta = {'crs': CRS, 'height': 'EGM2008', 'origin': o, 'tris': int(tris), 'tiles': tiles, 'min': mn.tolist(), 'max': mx.tolist()}
    with open(os.path.join(out, 'mesh.json'), 'w') as fp:
        json.dump(meta, fp, indent=1)
    return meta


MESH_X = '3D_model'        # 3D 내보내기 파일 이름 (PLY · OBJ · MTL 안에서 서로 가리키는 이름은 영문 — 한글 경로를 못 읽는 프로그램이 있음)


def export_mesh(tex_dirs, s, R, t, outs, formats, crop=None):
    """질감 3D (work/tex_tiles 조각) → 결과물 좌표 (CRS · EGM2008 표고 · m · 원점 안 뺌) 한 덩어리 파일 (매핑 화면 3D 메시 «파일 형식»):
      ply = 3D_model.ply (이진 · 꼭짓점 double · 세모마다 질감 좌표 + texnumber · comment TextureFile — MeshLab · CloudCompare)
      obj = 3D_model.obj + 3D_model.mtl (질감 그림마다 재질 — Blender · 3ds Max · Civil 3D/InfraWorks 3D 모델 가져오기)
    질감 그림은 3D_model_tex 폴더에 그대로 복사 (다시 누르지 않음). 잘라내기(crop) = 경계선을 따라 세모를 자름. 옛 내보내기는 먼저 지움.
    → {'faces', 'verts', 'tex', 'files'} 또는 None (고른 형식 없음 · 세모 없음)."""
    tdir = os.path.join(outs, MESH_X + '_tex')
    shutil.rmtree(tdir, ignore_errors=True)
    for f in glob.glob(os.path.join(outs, MESH_X + '.*')):
        os.remove(f)
    formats = [f for f in formats if f in ('ply', 'obj')]
    if not formats or not tex_dirs:
        return None
    os.makedirs(tdir, exist_ok=True)                 # 다른 프로그램이 옛 질감을 잡고 있어 다 못 지워도 (1126 검토)
    Vs, Fs, Ts, Ks, names = [], [], [], [], []
    nv = 0
    for i, d in enumerate(tex_dirs):
        V, F, tc, TN, texs = read_textured_ply(d)
        E, N, H = to_5186_h(s * (V @ R.T) + t)
        if crop:                                          # 경계선을 따라 세모를 자름 (보기 화면과 같은 꼴)
            E, N, H, F, tc, TN = crop_clip(E, N, H, F, tc, TN, crop)
        if not len(F):
            continue
        remap = np.full(len(texs), -1, np.int64)
        for q in np.unique(TN):
            nm = 't%02d_%d%s' % (i, q, os.path.splitext(texs[q])[1].lower() or '.jpg')
            shutil.copyfile(texs[q], os.path.join(tdir, nm))
            remap[q] = len(names); names.append(nm)
        u, inv = np.unique(F.reshape(-1), return_inverse=True)     # 이 조각에서 쓰는 꼭짓점만
        Vs.append(np.stack([E[u], N[u], H[u]], 1)); Fs.append(inv.reshape(-1, 3) + nv); nv += len(u)
        Ts.append(tc.astype(np.float32)); Ks.append(remap[TN])
    if not Fs:
        shutil.rmtree(tdir, ignore_errors=True)
        return None
    V = np.concatenate(Vs); F = np.concatenate(Fs); tc = np.concatenate(Ts); K = np.concatenate(Ks)
    nf = len(F)
    files = []
    if 'ply' in formats:
        rec = np.zeros(nf, np.dtype([('n', 'u1'), ('f', '<i4', (3,)), ('m', 'u1'), ('t', '<f4', (6,)), ('k', '<i4')]))
        rec['n'] = 3; rec['f'] = F; rec['m'] = 6; rec['k'] = K
        t2 = tc.copy(); t2[..., 1] = 1.0 - t2[..., 1]; rec['t'] = t2.reshape(nf, 6)   # PLY 질감 좌표 = 아래가 0 (OBJ 꼴)
        with open(os.path.join(outs, MESH_X + '.ply'), 'wb') as fp:
            fp.write(('ply\nformat binary_little_endian 1.0\ncomment DH.Roadview 3D mapping, %s + EGM2008 height (m)\n' % CRS
                      + ''.join('comment TextureFile %s_tex/%s\n' % (MESH_X, n) for n in names)
                      + 'element vertex %d\nproperty double x\nproperty double y\nproperty double z\nelement face %d\n'
                      'property list uchar int vertex_indices\nproperty list uchar float texcoord\nproperty int texnumber\nend_header\n'
                      % (len(V), nf)).encode('ascii', 'replace'))
            fp.write(V.astype('<f8').tobytes()); fp.write(rec.tobytes())
        files.append(MESH_X + '.ply')
    if 'obj' in formats:
        with open(os.path.join(outs, MESH_X + '.mtl'), 'w', encoding='ascii', newline='\n') as fp:
            for k, n in enumerate(names):
                fp.write('newmtl m%d\nKa 1 1 1\nKd 1 1 1\nKs 0 0 0\nd 1\nillum 1\nmap_Kd %s_tex/%s\n\n' % (k, MESH_X, n))
        with open(os.path.join(outs, MESH_X + '.obj'), 'w', encoding='ascii', newline='\n') as fp:
            fp.write('# DH.Roadview 3D mapping, %s + EGM2008 height (m), X = East, Y = North, Z = up\nmtllib %s.mtl\n' % (CRS, MESH_X))
            np.savetxt(fp, V, fmt='v %.3f %.3f %.3f')
            vt = tc.reshape(-1, 2).astype(np.float64); vt[:, 1] = 1.0 - vt[:, 1]
            np.savetxt(fp, vt, fmt='vt %.5f %.5f')
            fi = F + 1; ti = np.arange(1, 3 * nf + 1).reshape(nf, 3)      # 질감 좌표는 세모 모서리마다 하나
            for k in np.unique(K):
                sel = np.nonzero(K == k)[0]
                fp.write('usemtl m%d\n' % k)
                np.savetxt(fp, np.c_[fi[sel, 0], ti[sel, 0], fi[sel, 1], ti[sel, 1], fi[sel, 2], ti[sel, 2]], fmt='f %d/%d %d/%d %d/%d')
        files += [MESH_X + '.obj', MESH_X + '.mtl']
    return {'faces': int(nf), 'verts': int(len(V)), 'tex': len(names), 'files': files}


# ---------------------------------------------------------------- 검사점 정확도 (설계서 6.4 · GCP 와 검사점은 따로)
def check_accuracy(out, items):
    """items = [{name, E, N, Z, mE, mN, mZ}] (m* = 3D 보기에서 찍은 자리 · 없으면 None) → 결과물/정확도_검사점.csv · .txt.
    표고는 DSM · DTM 에서도 읽어 같이 적음. → 요약 dict."""
    P = _read_js(os.path.join(out, 'data', 'mapping.js'), 'RV_MAPPING')
    d = os.path.join(out, '결과물')
    samp = {}
    for nm in ('DSM', 'DTM'):
        if os.path.exists(os.path.join(d, nm + '.tif')):
            samp[nm] = tif_sampler(d, nm)
    rows = []
    for it in items:
        E, N, Z = float(it['E']), float(it['N']), (float(it['Z']) if it.get('Z') not in (None, '') else None)
        r = {'name': it.get('name', ''), 'E': E, 'N': N, 'Z': Z}
        if it.get('mE') is not None:
            r.update(dE=float(it['mE']) - E, dN=float(it['mN']) - N, dZ=(float(it['mZ']) - Z) if Z is not None else None)
        for nm, f in samp.items():
            z = float(f([E], [N])[0])
            r['dZ_' + nm] = (z - Z) if (Z is not None and np.isfinite(z)) else None
        rows.append(r)

    def rmse(vals):
        v = [x for x in vals if x is not None]
        return (math.sqrt(sum(x * x for x in v) / len(v)), len(v)) if v else (None, 0)
    hz = rmse([math.hypot(r['dE'], r['dN']) if 'dE' in r else None for r in rows])
    vz = rmse([r.get('dZ') for r in rows])
    vs = {nm: rmse([r.get('dZ_' + nm) for r in rows]) for nm in samp}
    import csv
    with open(os.path.join(d, '정확도_검사점.csv'), 'w', newline='', encoding='utf-8-sig') as fp:
        w = csv.writer(fp)
        w.writerow(['이름', 'X(동)', 'Y(북)', '표고', 'dX', 'dY', 'd평면', 'dZ(찍은 곳)'] + ['dZ(%s)' % nm for nm in samp])
        f3 = lambda v: '' if v is None else '%.3f' % v      # noqa: E731
        for r in rows:
            w.writerow([r['name'], '%.3f' % r['E'], '%.3f' % r['N'], f3(r['Z']), f3(r.get('dE')), f3(r.get('dN')),
                        f3(math.hypot(r['dE'], r['dN']) if 'dE' in r else None), f3(r.get('dZ'))] + [f3(r.get('dZ_' + nm)) for nm in samp])
    f2 = lambda t: '-' if t[0] is None else '%.3f m (%d점)' % t      # noqa: E731
    lines = ['검사점 정확도 · %s · %s' % (P.get('title', ''), time.strftime('%Y-%m-%d %H:%M')), '',
             '좌표계 %s · 표고 %s · 검사점 %d개' % (P.get('crs', CRS), P.get('height', 'EGM2008'), len(rows)),
             '평면 RMSE (3D 보기에서 찍은 곳): %s' % f2(hz), '표고 RMSE (찍은 곳): %s' % f2(vz)]
    lines += ['표고 RMSE (%s 에서 읽음): %s' % (nm, f2(v)) for nm, v in vs.items()]
    lines += ['', '검사점은 매핑에 쓰지 않은 독립 점이어야 함 (GCP 잔차만으로 절대 정확도를 판단하지 않음 · 설계서 6.4)',
              'DSM 은 건물 · 나무 포함 표면이라 땅 위 검사점은 DTM 값을 볼 것']
    with open(os.path.join(d, '정확도_검사점.txt'), 'w', encoding='utf-8') as fp:
        fp.write('\n'.join(lines) + '\n')
    return {'n': len(rows), 'h': hz[0], 'v': vz[0], 'v_grid': {nm: v[0] for nm, v in vs.items()}, 'csv': os.path.join(d, '정확도_검사점.csv')}


def tif_sampler(d, name):
    from PIL import Image
    Image.MAX_IMAGE_PIXELS = None
    A = np.asarray(Image.open(os.path.join(d, name + '.tif')), np.float32)
    w = [float(x) for x in open(os.path.join(d, name + '.tfw')).read().split()]
    cell, xc, yc = w[0], w[4], w[5]

    def f(E, N):
        E = np.asarray(E, float); N = np.asarray(N, float)
        c = np.round((E - xc) / cell).astype(int); r = np.round((yc - N) / cell).astype(int)
        ok = (r >= 0) & (r < A.shape[0]) & (c >= 0) & (c < A.shape[1])
        z = np.full(E.shape, np.nan); z[ok] = A[r[ok], c[ok]]; z[z <= -9998] = np.nan
        return z
    return f


def textured_mesh_to_web(ws, s, R, t, out, td=None):
    """COLMAP mesh_texturer (mesh.ply + texture.png) → 보기 자료 data/mesh.bin · mesh.json · tex.jpg (원점 빼고 float32)."""
    from PIL import Image
    Image.MAX_IMAGE_PIXELS = None
    td = td or os.path.join(ws, 'tex_colmap')
    b = open(os.path.join(td, 'mesh.ply'), 'rb').read()
    i = b.find(b'end_header'); h = b.index(b'\n', i) + 1
    head = [l.strip() for l in b[:h].decode('latin1').splitlines()]
    nv = int([l for l in head if l.startswith('element vertex')][0].split()[2])
    nf = int([l for l in head if l.startswith('element face')][0].split()[2])
    V = np.frombuffer(b, np.float32, nv * 3, h).reshape(nv, 3).astype(np.float64)
    F = np.frombuffer(b, np.uint8, nf * 38, h + nv * 12).reshape(nf, 38)
    if not ((F[:, 0] == 3).all() and (F[:, 13] == 6).all()):
        raise RuntimeError('질감 면 형식이 다름 (세모 · 질감점 6개)')
    fi = F[:, 1:13].copy().view(np.int32).reshape(nf, 3)
    tc = F[:, 14:38].copy().view(np.float32).reshape(nf, 3, 2).copy()
    tc[..., 1] = 1.0 - tc[..., 1]                       # 그림 위쪽 = 0 (COLMAP = OBJ 꼴 · 1125 99.9 %)
    E, N, H = to_5186_h(s * (V @ R.T) + t)
    o = [round(float(np.median(E)), 1), round(float(np.median(N)), 1), round(float(np.percentile(H, 5)), 1)]
    vpos = np.stack([E - o[0], N - o[1], H - o[2]], 1).astype(np.float32)
    pos = vpos[fi.reshape(-1)]
    os.makedirs(out, exist_ok=True)
    with open(os.path.join(out, 'mesh.bin'), 'wb') as fp:
        fp.write(pos.tobytes()); fp.write(tc.reshape(-1, 2).astype(np.float32).tobytes())
    im = Image.open(os.path.join(td, 'texture.png')).convert('RGB')
    im.save(os.path.join(out, 'tex.jpg'), quality=90)
    meta = {'crs': CRS, 'height': 'EGM2008', 'origin': o, 'verts': int(len(pos)), 'tris': int(nf), 'indexed': False,
            'min': pos.min(0).tolist(), 'max': pos.max(0).tolist(), 'tex': list(im.size)}
    with open(os.path.join(out, 'mesh.json'), 'w') as fp:
        json.dump(meta, fp, indent=1)
    return meta


# ---------------------------------------------------------------- 관로 넣기 (매핑 프로젝트 · 땅 높이 = DSM)
def _read_js(path, var):
    s = open(path, encoding='utf-8').read()
    return json.loads(s.split('=', 1)[1].strip().rstrip(';'))


def ground_grid(out, cell=1.0):
    """관로 땅 높이용 매끈한 땅 (1 m · JACK 1126 «관로가 울퉁불퉁») → (Z, mask, x0, y1) 또는 None.
    결과물/DTM.tif 가 있으면 그것을 1 m 로, 없으면 data/지면.tif (옛 프로젝트 = 결과물/DSM.tif) 를 0.25 m 칸 최솟값으로 줄여
    점진형 형태학 필터로 땅만 (풀 · 연석 · 차 · 도랑 사면 꼭대기를 빼서 관이 출렁이지 않게)."""
    from PIL import Image
    Image.MAX_IMAGE_PIXELS = None
    src = None
    for d, nm in ((os.path.join(out, '결과물'), 'DTM'), (os.path.join(out, 'data'), '지면'), (os.path.join(out, '결과물'), 'DSM')):
        if os.path.exists(os.path.join(d, nm + '.tif')) and os.path.exists(os.path.join(d, nm + '.tfw')):
            src = (d, nm); break
    if not src:
        return None
    A = np.asarray(Image.open(os.path.join(src[0], src[1] + '.tif')), np.float32)
    w = [float(x) for x in open(os.path.join(src[0], src[1] + '.tfw')).read().split()]
    c0, xw, yn = w[0], w[4] - w[0] / 2, w[5] + w[0] / 2          # 칸 크기 · 서쪽 끝 · 북쪽 끝
    A = np.where(A <= -9998, np.nan, A)
    k = max(1, int(round((cell if src[1] == 'DTM' else 0.25) / c0)))
    if k > 1:                                                     # 칸 묶기 (DTM = 평균 · 표면 = 최솟값)
        h, wd = (A.shape[0] // k) * k, (A.shape[1] // k) * k
        B = A[:h, :wd].reshape(h // k, k, wd // k, k)
        with warnings.catch_warnings():
            warnings.simplefilter('ignore', RuntimeWarning)
            A = np.nanmean(B, axis=(1, 3)) if src[1] == 'DTM' else np.nanmin(B, axis=(1, 3))
        c0 *= k
    if src[1] == 'DTM':
        return A, np.isfinite(A), xw, yn, c0
    r, c = np.nonzero(np.isfinite(A))
    if len(r) < 10:
        return None
    E = xw + (c + 0.5) * c0; N = yn - (r + 0.5) * c0
    dtm, ground, cover, x0, y1 = dtm_from_points(E, N, A[r, c].astype(np.float64), cell=cell)
    return dtm, cover, x0, y1, cell


def write_dem_js(out, log=print):
    """data/dem.js = 360 보기와 같은 꼴 (window.RV_DEM · 타일 128 · 한 줄 겹침 · 남→북 · x0/y0 = 매핑 원점 기준 · 표고 절대값).
    보기 화면이 관 땅 높이(꼭짓점을 끌어도)를 여기서 읽음. → 칸 수 (못 만들면 0)."""
    import base64
    old = os.path.join(out, 'data', 'dem.js')
    if os.path.exists(old):                                         # 못 만들어도 옛 원점 기준 파일이 남지 않게 (1126 검토)
        os.remove(old)
    try:
        P = _read_js(os.path.join(out, 'data', 'mapping.js'), 'RV_MAPPING')
        G = ground_grid(out)
    except Exception as ex:                                         # noqa: BLE001
        log('  땅 높이(dem.js) 못 만듦 · %s' % ex); return 0
    if G is None:
        return 0
    Z, mask, x0, y1, cell = G
    Zs = np.where(mask, Z, np.nan).astype('<f4')[::-1]              # 행 = 남 → 북
    E0, N0 = float(P['origin'][0]), float(P['origin'][1])
    T = 128
    ny, nx = Zs.shape
    tiles = {}
    for iy in range((ny - 1) // T + 1):
        for ix in range((nx - 1) // T + 1):
            sub = np.full((T + 1, T + 1), np.nan, '<f4')
            blk = Zs[iy * T:iy * T + T + 1, ix * T:ix * T + T + 1]
            sub[:blk.shape[0], :blk.shape[1]] = blk
            if np.isfinite(sub).any():
                tiles['%d_%d' % (ix, iy)] = base64.b64encode(sub.tobytes()).decode('ascii')
    dj = {'cell': cell, 'tile': T, 'x0': round(x0 + cell / 2 - E0, 3), 'y0': round(y1 - ny * cell + cell / 2 - N0, 3), 'tiles': tiles,
          'kind': 'ground'}
    # 땅으로 잰 곳 · 메운 곳 (맨땅 보기 · 1126): DTM_땅칸.tif (1 = 땅 · 0 = 메움 · 255 = 없음) 을 같은 1 m 칸으로 → mtiles (uint8)
    try:
        fm = os.path.join(out, '결과물', 'DTM_땅칸.tif')
        if os.path.exists(os.path.join(out, '결과물', 'DTM.tif')) and os.path.exists(fm):
            from PIL import Image
            Image.MAX_IMAGE_PIXELS = None
            Mg = np.asarray(Image.open(fm), np.uint8)
            c0 = float(open(os.path.join(out, '결과물', 'DTM_땅칸.tfw')).read().split()[0])
            k = max(1, int(round(cell / c0)))
            h, w = (Mg.shape[0] // k) * k, (Mg.shape[1] // k) * k
            B = Mg[:h, :w].reshape(h // k, k, w // k, k)
            nv = (B != 255).sum(axis=(1, 3)); ng = (B == 1).sum(axis=(1, 3))
            M1 = np.where(nv == 0, 255, np.where(ng * 2 >= nv, 1, 0)).astype(np.uint8)
            if M1.shape == Zs.shape:
                Ms = M1[::-1]
                mt = {}
                for key in tiles:
                    ix, iy = map(int, key.split('_'))
                    sub = np.full((T + 1, T + 1), 255, np.uint8)
                    blk = Ms[iy * T:iy * T + T + 1, ix * T:ix * T + T + 1]
                    sub[:blk.shape[0], :blk.shape[1]] = blk
                    mt[key] = base64.b64encode(sub.tobytes()).decode('ascii')
                dj['mtiles'] = mt
    except Exception as ex:                                         # noqa: BLE001 — 표시는 없어도 됨
        log('  땅 칸 표시(mtiles) 못 만듦 · %s' % ex)
    with open(os.path.join(out, 'data', 'dem.js'), 'w', encoding='utf-8') as fp:
        fp.write('window.RV_DEM = ' + json.dumps(dj) + ';\n')
    return int(np.isfinite(Zs).sum())


def ground_sampler(out):
    """매끈한 땅 f(E, N) = 표고 (겹선형 · 빈칸 NaN) — ground_grid · 없으면 dsm_sampler."""
    G = ground_grid(out)
    if G is None:
        return dsm_sampler(out)
    Z, mask, x0, y1, cell = G
    Zm = np.where(mask, Z, np.nan)

    def f(E, N):
        E = np.asarray(E, float); N = np.asarray(N, float)
        fx = (E - x0) / cell - 0.5; fy = (y1 - N) / cell - 0.5
        c = np.floor(fx).astype(int); r = np.floor(fy).astype(int); tx = fx - c; ty = fy - r
        ok = (r >= 0) & (r + 1 < Zm.shape[0]) & (c >= 0) & (c + 1 < Zm.shape[1])
        z = np.full(E.shape, np.nan)
        rr, cc, ax, ay = r[ok], c[ok], tx[ok], ty[ok]
        z[ok] = (Zm[rr, cc] * (1 - ax) + Zm[rr, cc + 1] * ax) * (1 - ay) + (Zm[rr + 1, cc] * (1 - ax) + Zm[rr + 1, cc + 1] * ax) * ay
        return z
    return f


def smooth_along(pts, z, half=5.0):
    """관 줄을 따라 측점 ±half m 이동평균 (빈 값은 빼고 · 다 비면 그대로)."""
    P = np.asarray([[p[0], p[1]] for p in pts], float)
    s = np.r_[0.0, np.cumsum(np.hypot(*np.diff(P, axis=0).T))]
    z = np.asarray(z, float); ok = np.isfinite(z)
    if not ok.any():
        return z
    out = np.empty_like(z)
    for i in range(len(z)):
        m = ok & (np.abs(s - s[i]) <= half)
        out[i] = z[m].mean() if m.any() else np.nan
    return out


def dsm_sampler(out):
    """땅 높이 f(E 배열, N 배열) = 표고 (빈칸 NaN) — data/지면.tif (1.0.15 · 늘 만듦) · 없으면 결과물/DSM.tif."""
    if os.path.exists(os.path.join(out, 'data', '지면.tif')):
        return tif_sampler(os.path.join(out, 'data'), '지면')
    if not os.path.exists(os.path.join(out, '결과물', 'DSM.tif')) and os.path.exists(os.path.join(out, 'data', 'dem.js')):
        return demjs_sampler(out)                         # 3D 설계 (지도 기반) 프로젝트 = tif 없음 · 땅 높이는 dem.js 뿐 (1221: 관로 SHP 불러오기가 DSM.tif 없다고 실패)
    return tif_sampler(os.path.join(out, '결과물'), 'DSM')


def demjs_sampler(out):
    """data/dem.js (칸 조각 · 원점 기준) → f(E 배열, N 배열) = 표고 (겹선형 · 밖 NaN)"""
    import base64
    d = json.loads(open(os.path.join(out, 'data', 'dem.js'), encoding='utf-8').read().split('=', 1)[1].strip().rstrip(';'))
    m = json.loads(open(os.path.join(out, 'data', 'mapping.js'), encoding='utf-8').read().split('=', 1)[1].strip().rstrip(';'))
    E0, N0, H0 = (list(m.get('origin') or [0, 0, 0]) + [0, 0, 0])[:3]
    T, cell = int(d['tile']), float(d['cell'])
    keys = [tuple(int(v) for v in k.split('_')) for k in d['tiles']]
    nx, ny = max(k[0] for k in keys) + 1, max(k[1] for k in keys) + 1
    Z = np.full((ny * T + 1, nx * T + 1), np.nan, np.float32)
    for (ix, iy), k in zip(keys, d['tiles']):
        Z[iy * T:iy * T + T + 1, ix * T:ix * T + T + 1] = np.frombuffer(base64.b64decode(d['tiles'][k]), '<f4').reshape(T + 1, T + 1)
    x0, y0 = E0 + float(d['x0']), N0 + float(d['y0'])

    def f(E, N):
        E = np.asarray(E, float); N = np.asarray(N, float)
        fx = (E - x0) / cell; fy = (N - y0) / cell
        c = np.floor(fx).astype(int); r = np.floor(fy).astype(int); tx = fx - c; ty = fy - r
        ok = (r >= 0) & (r + 1 < Z.shape[0]) & (c >= 0) & (c + 1 < Z.shape[1])
        z = np.full(E.shape, np.nan)
        rr, cc, ax, ay = r[ok], c[ok], tx[ok], ty[ok]
        z[ok] = (Z[rr, cc] * (1 - ax) + Z[rr, cc + 1] * ax) * (1 - ay) + (Z[rr + 1, cc] * (1 - ax) + Z[rr + 1, cc + 1] * ax) * ay
        return z
    return f


def import_pipes(out, path, dia_field=None, label_field=None, depth=None, layers=None, default_dia=200.0, log=print):
    """관로 SHP · DXF → data/pipes.js (보기 화면과 같은 꼴 · 원점 = 매핑 원점) · 매핑 범위(+30 m) 밖은 자름. → (조각 수, 알림)."""
    from . import pipeload
    from .geo import Geo
    P = _read_js(os.path.join(out, 'data', 'mapping.js'), 'RV_MAPPING')
    set_crs(P.get('crs', 'EPSG:5186'))
    E0, N0 = float(P['origin'][0]), float(P['origin'][1])
    x0, y0, x1, y1 = P['bbox']
    pad = 30.0
    pats = [x.strip() for x in layers.split(',')] if layers else None
    lay, lines, note = pipeload.load(path, CRS, dia_field, label_field, pats, default_dia)
    n_raw = len(lines)
    lines = pipeload.densify(lines, 2.0)
    inside = lambda p: x0 - pad <= p[0] <= x1 + pad and y0 - pad <= p[1] <= y1 + pad   # noqa: E731
    cut = []
    for ln in lines:                                   # 범위 안 덩어리마다 한 줄 · 원래 꼭짓점(ctrl)은 잘린 줄에서도 남김
        cset = set(ln.get('ctrl') or range(len(ln['pts'])))   # (없애면 2 m 마다 손잡이 · 1126 관로 도구 도우미)
        run, idx = [], []

        def flush():
            if len(run) >= 2:
                c = [i for i, k in enumerate(idx) if k in cset]
                c = sorted(set([0, len(run) - 1] + c))
                cut.append(dict(ln, pts=list(run), ctrl=c))
        for k, p in enumerate(ln['pts']):
            if inside(p):
                run.append(p); idx.append(k)
            else:
                flush(); run, idx = [], []
        flush()
    if n_raw and not cut:                             # 모두 현장 밖 → 있던 관로를 빈 것으로 덮어쓰지 않고 알림
        raise ValueError(pipeload.far_msg([p for ln in lines for p in ln['pts']], (x0, y0, x1, y1)))
    g = ground_sampler(out)                           # 매끈한 땅 (DTM 1 m) — DSM 이면 풀 · 연석 · 도랑 사면에 관이 출렁임 (JACK 1126)
    if not os.path.exists(os.path.join(out, 'data', 'dem.js')):
        write_dem_js(out, log=log)                    # 보기 화면도 같은 땅 (꼭짓점을 끌어 옮길 때)
    geo = Geo(CRS)
    pl = []
    for ln in cut:
        pts = ln['pts']
        gz = g([p[0] for p in pts], [p[1] for p in pts])
        if np.isfinite(gz).any():                     # 빈칸은 이웃 값으로 · 줄을 따라 ±5 m 이동평균
            idx = np.arange(len(gz)); ok = np.isfinite(gz)
            gz = smooth_along(pts, np.interp(idx, idx[ok], gz[ok]), 5.0)
        pl.append(dict(layer=ln['layer'], label=ln['label'], dia=round(ln['dia'], 4), hasZ=bool(ln['hasZ']),
                       pts=[[round(p[0] - E0, 3), round(p[1] - N0, 3), (round(p[2], 3) if (ln['hasZ'] and p[2] is not None) else None)] for p in pts],
                       g=[round(float(v), 3) if np.isfinite(v) else None for v in gz],
                       ll=[[round(v, 8) for v in geo.en_to_ll(p[0], p[1])] for p in pts],
                       ctrl=ln.get('ctrl') or list(range(len(pts))), **({'attrs': ln['attrs']} if ln.get('attrs') else {})))
    def put(name, text):                              # 쓰는 중에 꺼져도 옛 파일이 남게
        p = os.path.join(out, 'data', name)
        with open(p + '.tmp', 'w', encoding='utf-8') as fp:
            fp.write(text)
        os.replace(p + '.tmp', p)
    put('pipes.js', 'window.RV_PIPES = ' + json.dumps({'layers': lay, 'lines': pl, 'origin': {'E': E0, 'N': N0},
                                                       'source': os.path.basename(path)}, ensure_ascii=False) + ';\n')
    if depth is not None:
        P['cover'] = float(depth)
        put('mapping.js', 'window.RV_MAPPING = ' + json.dumps(P, ensure_ascii=False, indent=1) + ';\n')
    msg = '관로 %d개 → 매핑 범위 안 조각 %d개%s' % (n_raw, len(pl), (' · ' + note) if note else '')
    log(msg)
    return len(pl), msg


# ---------------------------------------------------------------- 차례
class Eta:
    """단계 무게(실측 초)로 퍼센트 · 남은 초 → «@진행 퍼센트 남은초 글» (app.Job 이 읽음).
    무게 = 394장 보통 실측(1125) · 품질마다 무거운 단계는 배수 (80장 실측: 정밀 점구름 4.2배 · 면 4.3배 · 질감 3.7배 / 빠르게 0.2배 안팎).
    1126 JACK «정밀인데 남은 33분» — 예전 무게(보통 80장 비율)는 정밀 점구름을 4배 작게 봤음."""
    # 1216: 680장 보통 실측(금산정수장 · CPU 특징점/맞추기 · 모두 12787초)을 394장으로 줄인 값과 1125 실측의 가운데.
    #   680장 실측 초 = 특징점 534 · 맞추기 1247 · 카메라 풀기 994 · 왜곡 66 · 점구름 5142 · 면 1270 · 질감 1307 · 결과물 563 · 가우시안 1661
    #   특징점 · 맞추기는 CPU 방식으로 바뀌어 새 값만 씀 (예전 표는 맞추기를 작게 봐서 «남은 시간»이 맞추기 내내 제자리 — JACK 1215)
    W0 = {'특징점': 310, '맞추기': 725, '카메라 풀기': 740, '왜곡 펴기': 37, '점구름 준비': 1, '점구름': 2900, '측량 점구름': 2900,
          '3D 면': 1000, '질감': 1000, '결과물': 260,     # 면 · 질감은 사진 수보다 덜 늘어남 (394장 1290 · 1300 / 680장 → 394장 환산 736 · 757)
          '가우시안': 1130}                                # 가우시안 학습 초 (높음 · 80장) — 사진 수와 거의 무관 → gs_weight() 가 사진 수로 되나눔
    QF = {'fast': {'점구름': 0.22, '측량 점구름': 0.22, '3D 면': 0.11, '질감': 0.3, '결과물': 0.3},
          'normal': {},
          'fine': {'점구름': 4.2, '측량 점구름': 4.2, '3D 면': 4.3, '질감': 2.0, '결과물': 2.6}}

    def __init__(self, n, quality='normal'):
        self.t0 = time.time(); self.done = 0.0; self.n = n; self.q = quality
        self.work = 0.0                                  # 실제로 돌린 단계 무게 (다시 쓴 단계 빼고) — 빠르기 = 지난 시간 ÷ 이 값
        self.plan()

    def _rate(self):
        """무게 1 당 초 · 아직 돌린 단계가 없으면 무게표(394장 실측) × 사진 수 비율."""
        el = time.time() - self.t0
        return el / self.work if self.work > 1e-6 and el > 5 else max(0.05, self.n / 394.0)

    def _left(self, done_w):
        return max(0, int((self.total - done_w) * self._rate()))

    def plan(self, skip=(), scale=None):
        """안 할 단계는 무게 0 · 점구름 해상도에 따라 무게 줄임 (결과물 고르기 · 1.0.15) · 품질 배수."""
        self.W = dict(self.W0)
        for k, f in self.QF.get(self.q, {}).items():
            self.W[k] = self.W[k] * f
        for k in skip:
            self.W[k] = 0
        for k, f in (scale or {}).items():
            self.W[k] = self.W[k] * f
        self.total = float(sum(self.W.values()))

    def start(self, name):
        trace.write('── %s ── (지금까지 %d초)' % (STAGE_LABEL.get(name, name), time.time() - self.t0), '▶▶')
        el = time.time() - self.t0
        frac = min(1.0, self.done / max(1e-6, self.total))
        pct = max(getattr(self, 'last', 0.0), min(99.0, 100.0 * frac))     # 다시 계획해도 뒤로 안 감
        self.last = pct
        del el, frac
        _NOW.update(pct=pct, label=STAGE_LABEL.get(name, name))
        print('@진행 %.1f %d %s' % (pct, self._left(self.done), STAGE_LABEL.get(name, name)), flush=True)
        w = self.W.get(name, 0)                          # 이 단계 끝 퍼센트 · 어림 초 → 앱이 엔진 진행 글 없는 동안 막대를 시간으로 밀어 줌
        end = max(pct, min(99.0, 100.0 * min(1.0, (self.done + w) / max(1e-6, self.total))))
        print('@단계 %.1f %.1f %d' % (pct, end, max(1, int(w * self._rate()))), flush=True)

    def finish(self, name, reused=False):
        """reused = 지난번 것 다시 씀 (바로 끝남) → 빠르기 셈에서 뺌 (전에는 남은 시간이 너무 짧게 나왔음 · JACK 1126 «1.9시간 · 8분»)."""
        self.done += self.W.get(name, 1)
        if not reused:
            self.work += self.W.get(name, 1)

    def inside(self, name, frac, label):
        """단계 안 진행 (함께 처리처럼 한 단계가 길 때 · cluster.py) — 퍼센트 · 남은 시간이 그 단계 안에서도 앞으로."""
        el = time.time() - self.t0
        part = max(0.0, min(1.0, frac)) * self.W.get(name, 0)
        f = min(1.0, (self.done + part) / max(1e-6, self.total))
        pct = max(getattr(self, 'last', 0.0), min(99.0, 100.0 * f))
        self.last = pct
        worked = self.work + part
        rate = el / worked if worked > 1e-6 and el > 5 else self._rate()
        left = max(0, int((self.total - self.done - part) * rate))
        _NOW.update(pct=pct, label=label)
        print('@진행 %.1f %d %s' % (pct, left, label), flush=True)


def gs_weight(n, q):
    """가우시안 단계 무게의 배수 (W0['가우시안'] 에 곱함). 학습은 걸음 수가 정해져 있어 사진 수와 거의 무관 —
    80장 1130초 · 680장 1661초(변환 포함) 실측 → 장당 0.9초만 더함. 다른 단계 무게는 «사진 수 ÷ 394» 로 늘어나므로 그만큼 되나눔."""
    from . import gsplat
    sec = gsplat.QUALITY_SEC[q] / float(gsplat.QUALITY_SEC['high']) * (1130.0 + 0.9 * max(0, n - 80))
    return sec / 1130.0 * 394.0 / max(1, n)


_MVS_CUDA = {}


def mvs_cuda_opt(mvs):
    """['--cuda-device', '-2'] (CPU 로) · 이 옵션이 없는 판(일반 zip · CUDA 없는 판)이면 [] —
    없는 옵션을 주면 바로 종료코드 1 (1125 다른 PC 흉내 시험에서 잼)."""
    if mvs not in _MVS_CUDA:
        import tempfile
        d = tempfile.mkdtemp(prefix='rv_mvs_')
        try:
            r = subprocess.run([os.path.join(mvs, 'DensifyPointCloud.exe'), '--help'], cwd=d, capture_output=True, timeout=60,
                               creationflags=NO_WINDOW, text=True, encoding='utf-8', errors='replace')
            txt = (r.stdout or '') + (r.stderr or '') + ''.join(open(f, encoding='utf-8', errors='replace').read()
                                                              for f in glob.glob(os.path.join(d, '*.log')))
            _MVS_CUDA[mvs] = ['--cuda-device', '-2'] if 'cuda-device' in txt else []
        except Exception:                          # noqa: BLE001
            _MVS_CUDA[mvs] = []
        finally:
            shutil.rmtree(d, ignore_errors=True)
    return _MVS_CUDA[mvs]


_RX_IJ = re.compile(r'\[(\d+)/(\d+)\]')                 # COLMAP «Processed file [12/47]» · «Processing image [3/47]» · «Undistorting image [5/47]»
_RX_REG = re.compile(r'num_reg_frames=(\d+)')              # COLMAP 한 장씩 풀기 «Registering image #5 (num_reg_frames=46)»
_RX_BA = re.compile(r'bundle adjustment iteration (\d+) / (\d+)')
_RX_MVS_N = re.compile(r'Selecting images for dense reconstruction completed: (\d+) images')
_MESH_MARK = (('Delaunay tetrahedralization completed', 0.25), ('tetrahedras weighting completed', 0.45),
              ('graph-cut completed', 0.8), ('Mesh reconstruction completed', 0.85), ('Cleaned mesh', 0.92), ("' saved", 0.98))


def _tail(path, nbytes=262144):
    try:
        with open(path, 'rb') as f:
            f.seek(0, 2); n = f.tell(); f.seek(max(0, n - nbytes))
            return f.read().decode('utf-8', errors='replace')
    except OSError:
        return ''


def engine_frac(logpath, cwd, t0, n_img=0):
    """엔진 기록에서 이 단계 진행 0~1 (모르면 None) — 막대가 단계 끝에만 쑥 오르지 않게 (JACK 1126)."""
    txt = _tail(logpath)
    m = None
    for m in _RX_IJ.finditer(txt):
        pass
    if m and int(m.group(2)) > 0:
        return min(1.0, int(m.group(1)) / float(m.group(2)))
    m = None
    for m in _RX_REG.finditer(txt):
        pass
    if m and n_img > 0:
        return min(1.0, int(m.group(1)) / float(n_img))
    m = None
    for m in _RX_BA.finditer(txt):
        pass
    if m and int(m.group(2)) > 0:
        return 0.3 + 0.6 * int(m.group(1)) / float(m.group(2))
    if not cwd:
        return None
    logs = [f for f in glob.glob(os.path.join(cwd, '*.log')) if os.path.getmtime(f) >= t0 - 2 and
            os.path.basename(f).split('-')[0] in ('DensifyPointCloud', 'ReconstructMesh')]
    if not logs:
        return None
    f = max(logs, key=os.path.getmtime)
    t = _tail(f, 4 << 20)
    if os.path.basename(f).startswith('DensifyPointCloud'):
        mn = _RX_MVS_N.search(t)
        if not mn or int(mn.group(1)) <= 0:
            return None
        n, c = int(mn.group(1)), t.count('Depth-map for image')   # 깊이 지도 세 번 (처음 계산이 가장 김 · 1126 47장 실측 4분 · 1분 · 1분)
        if 'fused and filtered' in t:
            return 0.98
        if c <= n:
            return 0.65 * c / n
        if c <= 2 * n:
            return 0.65 + 0.15 * (c - n) / n
        return min(0.96, 0.8 + 0.16 * (c - 2 * n) / n)
    best = None
    for mark, v in _MESH_MARK:
        if mark in t:
            best = v
    return best


# ---------------------------------------------------------------- 엔진 지킴 (JACK 1215 «아무리 오래 걸리고 버벅이더라도 꼭 끝까지 · 매핑 중에도 PC 쓰게»)
# 엔진(자식 프로세스)을 띄우는 곳 = run() 하나. 가우시안(gsplat.py · Brush) · 함께 처리(cluster.py) 는 따로 띄워 이 지킴 밖.
# 한도 숫자는 모두 GUARD 한곳 (시험 viewer_test/check_guard.py 가 줄여 씀).
#
# 멈춤 = 아래가 «모두» 참인 채 30분 → 이 단계를 다시 (25분째 화면 기록에 미리 한 줄 · 그 사이 신호가 하나라도 오면 취소)
#   ① 엔진 나무(엔진 + 자식) CPU 누적 증가 < 3초   ② 디스크 읽기 · 쓰기 양 증가 없음 (GetProcessIoCounters · 느린 NAS · USB 읽기도 일로 봄)
#   ③ 엔진 기록 파일 그대로   ④ 작업 폴더 · 실행 폴더 결과 파일 그대로   ⑤ 메모리 · 디스크 지킴으로 우리가 세워 둔 상태가 아님
#   하나라도 움직이면 시계를 처음부터. CPU · 디스크가 조금이라도 움직이면 아무리 오래 걸려도 안 죽임
#   → 기록 · 결과 파일이 3시간 그대로면 3시간마다 «오래 걸리는 중 · 계속 진행» 한 줄만.
#   두 번 살핌 사이가 1분 넘게 비면 (PC 가 잠들었다 깸 · 이 프로그램이 멈춰 있었음) 멈춤 시계를 처음부터.
# 메모리 = 여유 < max(1.5 GB, 전체 4 %) 가 10초 이어지면
#   엔진 나무 < 전체 60 % (다른 프로그램 탓) → 엔진을 잠시 세움 · 여유 > max(3 GB, 8 %) 면 저절로 이어 감 (시간 제한 없이 기다림 · 안 죽임)
#   엔진 나무 ≥ 60 % (엔진 탓 · 기다려도 안 풀림) → 엔진을 끝내고 스레드를 한 단계 줄여 다시
# 디스크 = 작업 · 실행 폴더 디스크 여유 < 2 GB 가 10초 이어지면 잠시 세움 · 4 GB 넘으면 이어 감 (시간 제한 없음 · 안 죽임)
#
# 다시 시도 판정 표 — 스레드 단계 = 100 → 75 → 50 → 25 % → 1개 (올림 · 같은 값은 한 번) · 줄인 것은 이 run() 한 번에만 (다음 단계는 다시 100 %)
#   실패                                                         다시?   어떻게
#   엔진 0 종료                                                   -       끝 (성공)
#   메모리 — 지킴이 «엔진 탓» 으로 끝냄 · 종료 코드 0xC0000017 ·     예      바로 한 단계 줄여 다시 · 1개에서도 넘치면 실패 (RC_MEM)
#            0xC000012D · 기록에 bad_alloc 류 · 죽기 직전 여유 메모리 모자람
#   멈춤 (30분 신호 없음 · 지킴이 끝냄)                              예      같은 스레드로 한 번 더 → 또 실패면 한 단계 줄임 · 1개에서도 멈추면 실패 (RC_STALL)
#   그 밖의 비정상 종료 (0 아닌 코드 · 접근 위반 등)                   예      같은 스레드로 한 번 더 → 또 실패면 한 단계 줄임 · 1개에서도 실패면 그 코드로 실패
#     └ 엔진이 스스로 낸 오류 (코드 1~255) 가 스레드 수를 바꿔도 같은 글  아니오  사진 · 설정 문제로 보고 그만 (내 판단 · 몇 시간 헛돌지 않게)
#   못 띄움 (실행 파일 없음 · 보안 프로그램이 막음)                   아니오  OSError 그대로 (예전과 같음)
#   DLL 없음 · DLL 초기화 실패 · 짝 안 맞음 · CPU 가 못 읽는 명령      아니오  (0xC0000135 · 0xC0000142 · 0xC0000139 · 0xC000001D)
#   입력 없음 (사진 폴더 · 입력 파일이 없음 · USB · NAS 끊김)          아니오
#   디스크 가득 (여유 < 2 GB · 기록에 No space 류)                    아니오
#   옵션 잘못 (unrecognised option) — 처음 명령                       아니오  — 우리가 넣은 스레드 옵션 탓이면 그 옵션만 빼고 다시 (횟수 안 셈)
#   사용자가 [정지] (앱이 rv_cli 나무를 끝냄) · Ctrl+C                아니오  엔진 나무도 끝냄 · 다시 띄우기 전 5초 기다림 = [정지] 중 새 엔진이 남지 않게
GB = 2 ** 30
GUARD = {
    'gentle': True,          # PC 함께 쓰기 (--gentle): 엔진 = 보통보다 낮음 우선순위 + 논리 코어 비움 (9개 이상 2개 · 8개 이하 1개 · 64개 넘으면 우선순위만)
    'threads': 0,            # 스레드 100 % 값 (0 = 엔진이 쓸 수 있는 논리 코어 수)
    'poll': 2.0,             # 살피는 간격 초
    'stall': 30 * 60,        # 멈춤: 신호가 모두 없는 채 이만큼 → 이 단계를 다시
    'stall_warn': 25 * 60,   # 멈춤 판정 전 미리 알림
    'stall_cpu': 3.0,        # «CPU 거의 0» = 멈춤 시계가 도는 동안 나무 전체 CPU 누적 증가가 이 초 미만
    'files_every': 30.0,     # 결과 파일 훑는 간격 초 (폴더 맨 위 칸 + 하위 폴더 수정 시각만 · 가볍게)
    'slow_warn': 3 * 3600,   # CPU · 디스크는 움직이는데 기록 · 결과가 이만큼 그대로 → 경고 한 줄만 (이 간격마다)
    'jump': 60.0,            # 두 번 살핌 사이가 이보다 길면 = PC 가 잠들었다 깸 → 멈춤 시계 처음부터
    'mem_low_gb': 1.5, 'mem_low_frac': 0.04,     # 여유 메모리 < max(1.5 GB, 전체 4 %) = 모자람
    'mem_ok_gb': 3.0, 'mem_ok_frac': 0.08,       # 잠시 세운 뒤 여유 > max(3 GB, 8 %) = 이어 감
    'mem_engine_frac': 0.60,                     # 모자랄 때 엔진 나무가 전체의 이 비율 이상 = 엔진 탓
    # 1216 노트북(16 GB) 실측: 점구름 엔진 8.8 GB · 여유 1.3 GB 에서 «잠시 멈춤» 이 2시간 넘게 안 풀림 (여유를 쥔 것이 세워 둔 엔진 자신) ·
    #   특징점은 스레드마다 약 2.3 GB (20스레드 42 GB 실측 · 긴 변 3200 px) 인데 18 → 14 → 9 → 5 → 1 로 줄여 1개로 85분 → ① 시작 전에 여유 메모리로 스레드 수를 정함
    #   ② 세운 지 mem_wait 초가 지나도 여유가 안 생기면 이어 감 (윈도우 가상 메모리로 느려도 끝까지) ③ 스레드를 줄여도 메모리가 안 줄어드는 엔진은 끝내지 않음
    'mem_wait': 180.0, 'sift_gb': 0.75, 'sift_keep_gb': 1.0,   # sift_gb = first_octave 0 실측 (4스레드 2.9 GB · 80장) — 두 배 키운 그림 (-1) 은 2.3
    'thr_mem': ('feature_extractor',),
    'disk_low_gb': 2.0, 'disk_ok_gb': 4.0,       # 작업 · 실행 폴더 디스크 여유
    'low_sec': 10.0,         # 메모리 · 디스크 모자람이 이만큼 이어지면 손씀
    'retry_wait': 5.0,       # 다시 띄우기 전 기다림 초
}
RC_STALL, RC_MEM = 9001, 9002          # 지킴이 끝낸 실패 (COLMAP · OpenMVS 종료 코드 1 · 0xC… 와 안 겹치게)
BELOW_NORMAL = 0x00004000              # BELOW_NORMAL_PRIORITY_CLASS (엔진이 띄우는 자식도 물려받음)
_NO_RETRY_RC = {0xC0000135: 'DLL 없음', 0xC0000142: 'DLL 초기화 실패', 0xC0000139: '엔진 파일 짝 안 맞음', 0xC000001D: 'CPU 가 못 읽는 명령'}
_MEM_RC = (0xC0000017, 0xC000012D)     # STATUS_NO_MEMORY · STATUS_COMMITMENT_LIMIT
_RX_MEM = re.compile(r'bad_alloc|bad allocation|out of memory|not enough memory|insufficient memory|cannot allocate|failed to allocate|allocation fail', re.I)
_RX_DISKFULL = re.compile(r'no space left|not enough space|disk (is )?full|디스크 공간이 부족', re.I)
_RX_BADOPT = re.compile(r'unrecogni[sz]ed option|unknown option', re.I)
# 스레드 옵션: COLMAP 4.2.1 feature_extractor 는 공식 도움말(doc/cli.rst «--FeatureExtraction.num_threads arg (=-1)»)에서 확인.
#   matcher · mapper 는 같은 판 옵션 이름 규칙(FeatureMatching.use_gpu 를 이미 씀 · Mapper.*)으로 앎 — 실제 엔진으로는 못 돌려 봄.
#   엔진이 모른다고 하면 (unrecognised option) 옵션을 빼고 코어 수 · OMP_NUM_THREADS 로만 줄임 (run 이 스스로 고침).
#   global_mapper · image_undistorter · model_aligner · mesh_texturer · image_deleter = 옵션을 확인 못 함 → 코어 수 · OMP_NUM_THREADS 로만.
_COLMAP_THREADS = {'feature_extractor': '--FeatureExtraction.num_threads',
                   'spatial_matcher': '--FeatureMatching.num_threads', 'exhaustive_matcher': '--FeatureMatching.num_threads',
                   'sequential_matcher': '--FeatureMatching.num_threads', 'vocab_tree_matcher': '--FeatureMatching.num_threads',
                   'mapper': '--Mapper.num_threads', 'pose_prior_mapper': '--Mapper.num_threads'}
_MVS_THREADS = ('densifypointcloud', 'reconstructmesh', 'refinemesh', 'texturemesh')    # OpenMVS 공통 옵션 --max-threads (0 = 모두)
_MVS_EXE = _MVS_THREADS + ('interfacecolmap',)
_FP = None                             # 매핑_기록.txt (_main 이 엶) — 지킴 알림 줄도 여기에
_NOW = {'pct': 0.0, 'label': ''}       # 화면 «지금 하는 일» (Eta 가 마지막에 보낸 값) — 잠시 멈춤 · 다시 시도 글을 그 뒤에 붙임
_W = None


def _say(msg, show=None):
    """화면 기록 한 줄 (매핑_기록 · 전 과정 기록에도) · show = «지금 하는 일» 칸 뒤에 붙일 짧은 글 ('' = 원래대로 · None = 안 건드림)."""
    log(msg, _FP)
    if show is not None and _NOW['label']:
        print('@진행 %.1f -1 %s' % (_NOW['pct'], _NOW['label'] + (' · ' + show if show else '')), flush=True)


def _dur(sec):
    return '%d분' % (sec // 60) if sec >= 60 else '%d초' % sec


class _PE32(ctypes.Structure):
    _fields_ = [('dwSize', ctypes.c_ulong), ('cntUsage', ctypes.c_ulong), ('th32ProcessID', ctypes.c_ulong),
                ('th32DefaultHeapID', ctypes.c_size_t), ('th32ModuleID', ctypes.c_ulong), ('cntThreads', ctypes.c_ulong),
                ('th32ParentProcessID', ctypes.c_ulong), ('pcPriClassBase', ctypes.c_long), ('dwFlags', ctypes.c_ulong),
                ('szExeFile', ctypes.c_wchar * 260)]


class _IOC(ctypes.Structure):                # IO_COUNTERS (읽기 · 쓰기 · 그 밖 횟수 · 바이트)
    _fields_ = [(n, ctypes.c_ulonglong) for n in ('ro', 'wo', 'oo', 'rb', 'wb', 'ob')]


def _w():
    """윈도우 API (psutil 없이 ctypes) — kernel32 를 따로 불러 씀 (trace.py 의 windll.kernel32 인자 꼴과 안 섞이게)."""
    global _W
    if _W is None:
        k, nt, ps = ctypes.WinDLL('kernel32', use_last_error=True), ctypes.WinDLL('ntdll'), ctypes.WinDLL('psapi')
        VP, UL, ULL = ctypes.c_void_p, ctypes.c_ulong, ctypes.c_ulonglong
        k.OpenProcess.restype = VP
        k.OpenProcess.argtypes = [UL, ctypes.c_int, UL]
        k.CloseHandle.argtypes = [VP]
        k.GetProcessTimes.argtypes = [VP] + [ctypes.POINTER(ULL)] * 4
        k.GetProcessIoCounters.argtypes = [VP, ctypes.POINTER(_IOC)]
        k.CreateToolhelp32Snapshot.restype = VP
        k.CreateToolhelp32Snapshot.argtypes = [UL, UL]
        k.Process32FirstW.argtypes = [VP, ctypes.POINTER(_PE32)]
        k.Process32NextW.argtypes = [VP, ctypes.POINTER(_PE32)]
        k.TerminateProcess.argtypes = [VP, ctypes.c_uint]
        k.GetCurrentProcess.restype = VP
        k.GetProcessAffinityMask.argtypes = [VP, ctypes.POINTER(ctypes.c_size_t), ctypes.POINTER(ctypes.c_size_t)]
        k.SetProcessAffinityMask.argtypes = [VP, ctypes.c_size_t]
        k.SetPriorityClass.argtypes = [VP, UL]
        k.SetThreadExecutionState.restype = UL
        k.SetThreadExecutionState.argtypes = [UL]
        nt.NtSuspendProcess.argtypes = [VP]
        nt.NtResumeProcess.argtypes = [VP]
        ps.GetProcessMemoryInfo.argtypes = [VP, VP, UL]
        _W = (k, nt, ps)
    return _W


_PA = 0x1000 | 0x0800 | 0x0001           # PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_SUSPEND_RESUME | PROCESS_TERMINATE


def _ctime(h):
    ft = [ctypes.c_ulonglong() for _ in range(4)]
    return ft[0].value if _w()[0].GetProcessTimes(h, *[ctypes.byref(x) for x in ft]) else None


def _mem_status():
    """(전체, 여유) 물리 메모리 바이트 · 모르면 (0, 0). 시험에서 가짜로 바꿔 씀."""
    try:
        m = trace._MS(); m.dwLength = ctypes.sizeof(m)                      # noqa: SLF001 — 같은 꾸러미 구조체
        if ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(m)):
            return m.ullTotalPhys, m.ullAvailPhys
    except Exception:                                                        # noqa: BLE001
        pass
    return 0, 0


def _disk_free(p):
    """폴더가 놓인 디스크 여유 바이트 · 모르면 -1. 시험에서 가짜로 바꿔 씀."""
    g = trace.disk_free_gb(p or '')
    return g * GB if g >= 0 else -1


def _awake(on):
    """매핑이 도는 동안 윈도우 절전 · 최대 절전 막기 (ES_CONTINUOUS | ES_SYSTEM_REQUIRED · 화면 끄기는 그대로) · 끝나면 되돌림."""
    try:
        _w()[0].SetThreadExecutionState(0x80000000 | (0x00000001 if on else 0))
    except Exception:                                                        # noqa: BLE001
        pass


def _gentle_mask():
    """PC 함께 쓰기 코어 마스크 — 낮은 번호 논리 코어 2개 비움 (8개 이하 = 1개) · 못 하면 None (64개 넘는 PC = 우선순위만).
    낮은 번호를 비운 까닭 (내가 정한 것 · 잰 것 아님): 0번 코어에 윈도우 · 화면 일이 몰린다고 흔히 알려져 있어 사용자 쪽에 남김."""
    try:
        if (os.cpu_count() or 1) > 64:
            return None
        k = _w()[0]
        pm, sm = ctypes.c_size_t(), ctypes.c_size_t()
        if not k.GetProcessAffinityMask(k.GetCurrentProcess(), ctypes.byref(pm), ctypes.byref(sm)):
            return None
        bits = [i for i in range(64) if pm.value >> i & 1]
        keep = 2 if len(bits) > 8 else 1
        return sum(1 << i for i in bits[keep:]) if len(bits) > keep else None
    except Exception:                                                        # noqa: BLE001
        return None


def _cores(mask, n):
    """마스크(없으면 이 프로세스 마스크) 안 낮은 번호 코어 n 개 → 새 마스크 · 못 하면 None."""
    try:
        if mask is None:
            if (os.cpu_count() or 1) > 64:
                return None
            k = _w()[0]
            pm, sm = ctypes.c_size_t(), ctypes.c_size_t()
            if not k.GetProcessAffinityMask(k.GetCurrentProcess(), ctypes.byref(pm), ctypes.byref(sm)):
                return None
            mask = pm.value
        bits = [i for i in range(64) if mask >> i & 1]
        return sum(1 << i for i in bits[:max(1, int(n))]) if bits else None
    except Exception:                                                        # noqa: BLE001
        return None


def thread_levels(n0):
    """다시 시도 스레드 단계: 100 → 75 → 50 → 25 % → 1개 (올림 · 최소 1 · 같은 값은 한 번). 20 → [20, 15, 10, 5, 1]."""
    out = []
    for f in (1.0, 0.75, 0.5, 0.25):
        v = max(1, int(math.ceil(max(1, int(n0)) * f)))
        if not out or v < out[-1]:
            out.append(v)
    if out[-1] != 1:
        out.append(1)
    return out


def recon_dist(n, px, tot=None):
    """면 만들기 (ReconstructMesh) 의 점 사이 최소 거리 (화소) — 메모리에 맞춤 (JACK 1216 «이 노트북으로 Terra 는 1000장도»).
    실측 (깊이 지도 1320 px): 80장 = 1.5 px 7.6 GB · 2.5 px 4.6 GB · 3.5 px 2.8 GB / 680장 = 1.5 px 51 GB → 장당 약 0.095 GB · 4.5 px 는 앞 값의 흐름으로 어림.
    모양 차이 (80장 · 1.5 px 면과 견줌): 2.5 px 가운데값 0.3 cm (95 % 2.9) · 3.5 px 0.5 cm (95 % 4.3) → 엔진 기본 1.5 로 PC 메모리 7할 안에 들면 그대로.
    → (거리, 어림 GB). DSM · 정사 · 점구름은 이 단계와 상관없음."""
    tot = _mem_status()[0] if tot is None else tot
    base = 0.095 * n * (px / 1320.0) ** 2
    for d, k in ((1.5, 1.0), (2.5, 0.61), (3.5, 0.37), (4.5, 0.24)):
        if tot <= 0 or base * k <= 0.7 * tot / GB:
            return d, base * k
    return 4.5, base * 0.24


def sift_threads(cmd, n0):
    """특징점 뽑기가 여유 메모리 안에서 쓸 스레드 수 (다른 명령 = 그대로). 스레드마다 GUARD['sift_gb'] (긴 변 3200 px 실측) × 넓이 비율 · 윈도우 몫은 남김."""
    c = [str(x) for x in cmd]
    if 'feature_extractor' not in c[:2] or not GUARD.get('sift_gb'):
        return n0
    px = 3200.0
    for i, x in enumerate(c[:-1]):
        if x == '--FeatureExtraction.max_image_size':
            try:
                px = float(c[i + 1])
            except ValueError:
                pass
    avail = _mem_status()[1]
    if avail <= 0:
        return n0
    return max(1, min(n0, int((avail / GB - GUARD['sift_keep_gb']) / (GUARD['sift_gb'] * (px / 3200.0) ** 2))))


def threads_cmd(cmd, n):
    """엔진 명령에 스레드 수 n 을 넣은 새 명령 → (명령, 넣었는지). 이미 있는 같은 옵션은 값만 바꿈.
    모르는 명령 = 그대로 · False (run 이 쓸 코어 수 · OMP_NUM_THREADS 로 대신 줄임)."""
    c = [str(x) for x in cmd]
    exe = os.path.splitext(os.path.basename(c[0]))[0].lower() if c else ''
    opt = _COLMAP_THREADS.get(c[1]) if (exe == 'colmap' and len(c) > 1) else ('--max-threads' if exe in _MVS_THREADS else None)
    if not opt:
        return c, False
    for i, x in enumerate(c):
        if x == opt and i + 1 < len(c):
            c[i + 1] = str(int(n))
            return c, True
        if x.startswith(opt + '='):
            c[i] = '%s=%d' % (opt, int(n))
            return c, True
    return c + [opt, str(int(n))], True


def _missing_input(cmd, cwd):
    """명령의 입력 경로 가운데 없는 것 (사진 폴더 · 입력 파일 · 끊긴 USB · NAS) → 그 경로 · 다 있으면 None."""
    c = [str(x) for x in cmd]
    exe = os.path.splitext(os.path.basename(c[0]))[0].lower() if c else ''
    opts = ('--image_path', '--image_list_path', '--input_path', '--workspace_path') + (('-i', '-m', '--image-folder') if exe in _MVS_EXE else ())
    cand = [c[i + 1] for i in range(1, len(c) - 1) if c[i] in opts]
    if exe in _MVS_EXE and len(c) > 1 and c[1].lower().endswith('.mvs'):     # OpenMVS 첫 인자 = 입력 장면
        cand.append(c[1])
    for p in cand:
        q = p if os.path.isabs(p) else os.path.join(cwd or os.getcwd(), p)
        if not os.path.exists(q):
            return p
    return None


def _no_retry(cmd, rc, text, cwd, paths):
    """다시 해도 뜻이 없는 실패 → 까닭 글 · 아니면 None (판정 표)."""
    u = rc & 0xffffffff
    if u in _NO_RETRY_RC:
        return '%s (0x%08X)' % (_NO_RETRY_RC[u], u)
    miss = _missing_input(cmd, cwd)
    if miss:
        return '입력 없음 (%s)' % miss
    fr = [f for f in (_disk_free(p) for p in paths if p) if f >= 0]
    if (fr and min(fr) < GUARD['disk_low_gb'] * GB) or _RX_DISKFULL.search(text):
        return '디스크 가득' + (' (여유 %.1f GB)' % (min(fr) / GB) if fr else '')
    if _RX_BADOPT.search(text):
        return '엔진 옵션 잘못'
    return None


def _rc_text(rc):
    return ('코드 %d' % rc) if 0 <= rc < 0x10000 else '0x%08X' % (rc & 0xffffffff)


def _err_sig(text):
    """마지막 오류 글 (숫자는 # 로 · 끝의 메모리 표는 뺌) — 스레드 수를 바꿔도 같은 오류인지 견줌."""
    lines = [l.strip() for l in text.splitlines() if l.strip() and not l.startswith('====')]
    cut = next((i for i, l in enumerate(lines) if 'MEMORYINFO' in l), len(lines))
    return re.sub(r'\d+', '#', ' | '.join(lines[:cut][-2:]))[:300]


def _attempt_text(logpath, off, cwd, t0):
    """이번 시도에서 엔진이 남긴 글 (기록 파일의 이번 몫 + 실행 폴더에 새로 생긴 OpenMVS *.log 끝)."""
    txt = ''
    try:
        with open(logpath, 'rb') as f:
            f.seek(0, 2); n = f.tell(); f.seek(max(off, n - 262144))
            txt = f.read().decode('utf-8', errors='replace')
    except OSError:
        pass
    if cwd:
        try:
            own = [f for f in glob.glob(os.path.join(cwd, '*.log')) if os.path.getmtime(f) >= t0 - 2]
            if own:
                txt += '\n' + _tail(max(own, key=os.path.getmtime), 65536)
        except OSError:
            pass
    return txt


class _Tree:
    """엔진 + 그 자식들 (toolhelp 스냅샷 · 만든 시각이 부모보다 늦은 것만 — 끝난 부모의 번호를 물려받은 남의 프로그램을 건드리지 않게)."""

    def __init__(self, pr):
        self.pr = pr
        self.h = ctypes.c_void_p(int(pr._handle))                           # noqa: SLF001 — Popen 이 쥔 핸들 (모든 권한)
        self.ct = _ctime(self.h)
        self.cpu, self.io = {}, {}                                           # 번호마다 가장 큰 값 (끝난 자식 몫도 남김)
        self.sus = {}                                                        # 우리가 세운 프로세스 {번호: 만든 시각}

    def members(self):
        """[(번호, 핸들, 닫을지)] — 엔진이 첫째."""
        k = _w()[0]
        out, kids = [(self.pr.pid, self.h, False)], {}
        snap = k.CreateToolhelp32Snapshot(2, 0)                             # TH32CS_SNAPPROCESS
        if snap and snap != ctypes.c_void_p(-1).value:
            try:
                e = _PE32(); e.dwSize = ctypes.sizeof(_PE32)
                ok = k.Process32FirstW(snap, ctypes.byref(e))
                while ok:
                    kids.setdefault(e.th32ParentProcessID, []).append(e.th32ProcessID)
                    ok = k.Process32NextW(snap, ctypes.byref(e))
            finally:
                k.CloseHandle(snap)
        todo, seen = [(self.pr.pid, self.ct)], {self.pr.pid}
        while todo:
            ppid, pct = todo.pop()
            for pid in kids.get(ppid, ()):
                if pid in seen:
                    continue
                seen.add(pid)
                h = k.OpenProcess(_PA, False, pid)
                if not h:
                    continue
                h = ctypes.c_void_p(h)
                ct = _ctime(h)
                if ct is None or pct is None or ct < pct:
                    k.CloseHandle(h)
                    continue
                out.append((pid, h, True))
                todo.append((pid, ct))
        return out

    def _each(self, fn, rev=False):
        ms = self.members()
        try:
            for pid, h, _ in (reversed(ms) if rev else ms):
                fn(pid, h)
        finally:
            for _, h, own in ms:
                if own:
                    _w()[0].CloseHandle(h)

    def usage(self):
        """(CPU 초, 디스크 읽기 + 쓰기 바이트) 나무 합."""
        k = _w()[0]

        def f(pid, h):
            ft = [ctypes.c_ulonglong() for _ in range(4)]
            if k.GetProcessTimes(h, *[ctypes.byref(x) for x in ft]):
                self.cpu[pid] = max(self.cpu.get(pid, 0), ft[2].value + ft[3].value)
            io = _IOC()
            if k.GetProcessIoCounters(h, ctypes.byref(io)):
                self.io[pid] = max(self.io.get(pid, 0), io.rb + io.wb)
        self._each(f)
        return sum(self.cpu.values()) / 1e7, sum(self.io.values())

    def mem(self):
        """나무가 잡은 메모리 바이트 (프로세스마다 전용 할당 PagefileUsage 합)."""
        tot = [0]

        def f(pid, h):
            pm = trace._PMC(); pm.cb = ctypes.sizeof(pm)                     # noqa: SLF001
            if _w()[2].GetProcessMemoryInfo(h, ctypes.byref(pm), pm.cb):
                tot[0] += pm.PagefileUsage
        self._each(f)
        return tot[0]

    def suspend(self):
        """나무를 세움 (그 사이 새로 생긴 자식도 · 이미 세운 것은 한 번만)."""
        def f(pid, h):
            if pid not in self.sus and _w()[1].NtSuspendProcess(h) == 0:
                self.sus[pid] = _ctime(h)
        self._each(f)

    def resume(self):
        k, nt, _ = _w()
        for pid, ct in list(self.sus.items()):
            if pid == self.pr.pid:
                nt.NtResumeProcess(self.h)
                continue
            h = k.OpenProcess(_PA, False, pid)
            if h:
                h = ctypes.c_void_p(h)
                if _ctime(h) == ct:
                    nt.NtResumeProcess(h)
                k.CloseHandle(h)
        self.sus.clear()

    def kill(self, code=1):
        """나무를 끝냄 (자식부터)."""
        self._each(lambda pid, h: _w()[0].TerminateProcess(h, code), rev=True)


class _Guard:
    """엔진 한 번 도는 동안 GUARD['poll'] 초마다: 메모리 · 디스크 지킴 · 멈춤 감시 → None | 'stall' | 'mem'."""

    def __init__(self, pr, logpath, cwd, kill_ok=True):
        self.tree = _Tree(pr)
        self.kill_ok = kill_ok                       # 메모리가 넘치면 끝내고 스레드를 줄여 다시 할 엔진인가 (아니면 느려도 이어 감)
        self.push = False                            # 메모리 지킴을 그만두고 밀고 나감
        self.t_pause = 0.0
        self.paths = [p for p in dict.fromkeys([os.path.dirname(os.path.abspath(logpath)), cwd]) if p]
        now = time.time()
        self.t_poll = self.idle0 = self.t_fchange = self.t_slow = now
        self.cpu0 = self.io = self.fsig = None
        self.t_files = 0.0
        self.warned = False
        self.paused = set()                          # 'mem' · 'disk'
        self.low = {'mem': None, 'disk': None}       # 모자람이 시작된 시각
        self.last_low = 0.0                          # 여유 메모리가 모자랐던 마지막 시각 (엔진이 죽은 까닭 짐작)
        self.eng_gb = self.tot_gb = 0.0
        self.broken = False

    def _files(self):
        """작업 · 실행 폴더 맨 위 칸 (파일 크기 · 수정 시각 + 하위 폴더 수정 시각) 서명."""
        items = []
        for d in self.paths:
            try:
                with os.scandir(d) as it:
                    for e in it:
                        try:
                            st = e.stat()
                            items.append((e.name, d, st.st_size, st.st_mtime_ns))
                        except OSError:
                            pass
            except OSError:
                pass
        return hash(tuple(sorted(items)))

    def _pause(self, why, msg):
        first = not self.paused
        self.paused.add(why)
        if first:
            self.tree.suspend()
            trace.pause(True)
        _say(msg, show=msg.split(' (')[0])

    def _resume(self, why, msg):
        self.paused.discard(why)
        if not self.paused:
            self.tree.resume()
            trace.pause(False)
            _say(msg, show='')
        else:
            _say(msg)

    def step(self):
        g, now = GUARD, time.time()
        if now - self.t_poll > g['jump']:            # PC 가 잠들었다 깸 · 이 프로그램이 멈춰 있었음 → 멈춤 시계 처음부터
            trace.write('살핌 사이 %d초 빔 (PC 절전 · 멈춤이었던 듯) → 멈춤 시계 처음부터' % (now - self.t_poll), '♥ ')
            self.idle0, self.cpu0, self.warned, self.t_fchange, self.t_slow = now, None, False, now, now
        self.t_poll = now
        tot, avail = _mem_status()                   # ---- 메모리
        if tot > 0:
            if avail < max(g['mem_low_gb'] * GB, g['mem_low_frac'] * tot):
                self.last_low = now
                self.low['mem'] = self.low['mem'] or now
            else:
                self.low['mem'] = None
            if 'mem' in self.paused:
                if avail > max(g['mem_ok_gb'] * GB, g['mem_ok_frac'] * tot):
                    self._resume('mem', '메모리 여유 생김 → 이어 감 (여유 %.1f GB)' % (avail / GB))
                elif now - self.t_pause >= g['mem_wait']:
                    self.push = True
                    self._resume('mem', '메모리 여유가 안 생김 → 느려도 이어 감 (여유 %.1f GB · 다른 프로그램을 닫으면 빨라짐)' % (avail / GB))
            elif self.push:                          # 한 번 이어 가기로 했으면 다시 세우지 않음 · 스레드를 줄여 다시 할 수 있는 엔진은 넘침만 계속 봄
                if self.kill_ok and self.low['mem'] and now - self.low['mem'] >= g['low_sec']:
                    eng = self.tree.mem()
                    self.eng_gb, self.tot_gb = eng / GB, tot / GB
                    if eng >= g['mem_engine_frac'] * tot:
                        return 'mem'
            elif self.low['mem'] and now - self.low['mem'] >= g['low_sec']:
                eng = self.tree.mem()
                self.eng_gb, self.tot_gb = eng / GB, tot / GB
                if eng >= g['mem_engine_frac'] * tot:
                    if self.kill_ok:
                        return 'mem'
                    self.push = True                 # 세워도 · 다시 해도 같은 메모리를 씀 → 윈도우 가상 메모리로 끝까지
                    _say('메모리 빠듯 → 느려도 이어 감 (엔진 %.1f GB · PC %.0f GB · 다른 프로그램을 닫으면 빨라짐)' % (eng / GB, tot / GB), show='메모리 빠듯 · 느려도 이어 감')
                    return None
                self.t_pause = now
                self._pause('mem', '메모리 부족 → 잠시 멈춤 · 다른 프로그램을 닫으면 계속 (여유 %.1f GB · 엔진 %.1f GB · PC %.0f GB)' % (
                    avail / GB, eng / GB, tot / GB))
        fr = [f for f in (_disk_free(p) for p in self.paths) if f >= 0]    # ---- 디스크
        if fr:
            free = min(fr)
            self.low['disk'] = (self.low['disk'] or now) if free < g['disk_low_gb'] * GB else None
            if 'disk' in self.paused:
                if free > g['disk_ok_gb'] * GB:
                    self._resume('disk', '디스크 여유 생김 → 이어 감 (여유 %.1f GB)' % (free / GB))
            elif self.low['disk'] and now - self.low['disk'] >= g['low_sec']:
                self._pause('disk', '디스크 여유 부족 → 잠시 멈춤 · 자리를 비우면 계속 (여유 %.1f GB)' % (free / GB))
        if self.paused:                              # 우리가 세워 둔 동안은 멈춤으로 안 셈
            self.tree.suspend()                      # 그 사이 새로 생긴 자식도 세움
            self.idle0, self.cpu0, self.warned, self.t_fchange, self.t_slow = now, None, False, now, now
            return None
        cpu, io = self.tree.usage()                  # ---- 멈춤 감시
        if self.cpu0 is None:
            self.cpu0 = cpu
        moved = cpu - self.cpu0 >= g['stall_cpu'] or (self.io is not None and io > self.io)
        self.io = io
        if now - self.t_files >= g['files_every']:
            self.t_files = now
            s = self._files()
            if self.fsig is not None and s != self.fsig:
                moved = True
                self.t_fchange = now
            self.fsig = s
        if moved:
            if self.warned:
                _say('진행 신호 다시 옴 → 다시 시작 취소', show='')
            self.idle0, self.cpu0, self.warned = now, cpu, False
        idle = now - self.idle0
        if idle >= g['stall']:
            return 'stall'
        if idle >= g['stall_warn'] and not self.warned:
            self.warned = True
            _say('진행 신호 없음 %s · %s 뒤 이 단계를 다시 시작' % (_dur(idle), _dur(max(1, g['stall'] - g['stall_warn']))), show='진행 신호 없음')
        if now - self.t_fchange >= g['slow_warn'] and now - self.t_slow >= g['slow_warn']:
            self.t_slow = now
            _say('오래 걸리는 중 · 계속 진행 (기록 · 결과 %s째 그대로 · CPU · 디스크는 움직임)' % _dur(now - self.t_fchange))
        return None


def _run_once(cmd, logpath, cwd, prog, n_img, ename, again, env, amask, thr, kill_ok=True):
    """엔진 한 번 (지킴 포함) → {'kind': ok | crash | stall | mem, 'rc', 'sec', 'text', 'err', 'mem_sign', 'eng_gb', 'tot_gb'}."""
    t0 = time.time()
    g, kind, rc = None, None, None
    with open(logpath, 'a' if again else 'w', encoding='utf-8', errors='replace') as fp:
        if again:                                    # 다시 시도 = 같은 기록 파일에 이어 붙임
            fp.write('\n==== 다시 시도 %d · 스레드 %s · %s ====\n' % (again, thr, time.strftime('%H:%M:%S'))); fp.flush()
        off = fp.tell()
        flags = NO_WINDOW | (BELOW_NORMAL if GUARD['gentle'] else 0)
        if amask:
            try:
                _w()
                flags |= 0x00000004                  # CREATE_SUSPENDED — 코어 마스크를 건 뒤 출발 (곧바로 띄운 자식도 마스크를 물려받게)
            except Exception:                        # noqa: BLE001
                amask = None
        try:
            pr = subprocess.Popen(cmd, stdout=fp, stderr=subprocess.STDOUT, cwd=cwd, creationflags=flags, env=env)
        except OSError as ex:                        # 실행 파일 없음 · 보안 프로그램이 막음 등
            trace.write('엔진을 못 띄움 · %s · %s: %s' % (ename, type(ex).__name__, ex), '✖ ')
            raise
        if amask:
            h = ctypes.c_void_p(int(pr._handle))                             # noqa: SLF001
            try:
                _w()[0].SetProcessAffinityMask(h, amask)
            finally:
                _w()[1].NtResumeProcess(h)
        trace.watch(pr, ename, [logpath], cwd)
        if again:
            trace.write('엔진 다시 시작 · %s · 스레드 %s%s' % (ename, thr, ' · 코어 마스크 0x%X' % amask if amask else ''), '▶ ')
        try:
            g = _Guard(pr, logpath, cwd, kill_ok)
        except Exception as ex:                      # noqa: BLE001 — 지킴을 못 켜도 엔진은 예전처럼
            trace.write('엔진 지킴 못 켬 · %s: %s → 엔진만 돌림' % (type(ex).__name__, ex), '⚠ ')
        last = -1.0
        try:
            while True:
                try:
                    rc = pr.wait(timeout=GUARD['poll'])
                    break
                except subprocess.TimeoutExpired:
                    pass
                if g and not g.broken:
                    try:
                        kind = g.step()
                    except Exception as ex:          # noqa: BLE001 — 지킴이 고장 나도 엔진은 그대로 (지킴만 끔)
                        g.broken = True
                        trace.write('엔진 지킴 오류 · %s: %s → 지킴 끄고 엔진은 계속' % (type(ex).__name__, ex), '⚠ ')
                        try:
                            g.tree.resume()
                        except Exception:            # noqa: BLE001
                            pass
                    if kind:
                        break
                if prog and not (g and g.paused):
                    try:
                        fp.flush()
                        f = engine_frac(logpath, cwd, t0, n_img)
                        if f is not None and f > last + 0.004:
                            last = f
                            prog(f)
                    except Exception:                # noqa: BLE001 — 진행 읽기가 실패해도 엔진은 그대로
                        pass
        except BaseException:                        # Ctrl+C · 프로그램 끝 → 엔진이 홀로 남지 않게
            try:
                (g.tree.kill if g else (lambda c: pr.kill()))(1)
            except Exception:                        # noqa: BLE001
                pr.kill()
            trace.unwatch()
            raise
        if kind:                                     # 지킴이 끝냄 (멈춤 · 엔진 탓 메모리)
            trace.write('엔진 %s 감지 → 엔진 나무 끝냄 · %s' % ('멈춤' if kind == 'stall' else '메모리 넘침', ename), '⚠ ')
            try:
                g.tree.kill(1)
            except Exception:                        # noqa: BLE001
                pr.kill()
            try:
                rc = pr.wait(timeout=60)
            except subprocess.TimeoutExpired:
                rc = -1
        if g and g.tree.sus:                         # 엔진이 세워진 채 밖에서 끝남 → 남은 자식을 세운 채 두지 않음
            try:
                g.tree.resume()
            except Exception:                        # noqa: BLE001
                pass
        fp.flush()
    trace.unwatch()
    sec = time.time() - t0
    trace.engine_end(ename, rc, sec, [logpath], cwd, t0, ok=(rc == 0 and not kind))
    r = {'kind': kind or ('ok' if rc == 0 else 'crash'), 'rc': rc, 'sec': sec, 'text': '', 'err': '', 'mem_sign': False,
         'eng_gb': g.eng_gb if g else 0.0, 'tot_gb': g.tot_gb if g else 0.0}
    if r['kind'] != 'ok':
        r['text'] = _attempt_text(logpath, off, cwd, t0)
        r['err'] = _err_sig(r['text'])
        recent = g is not None and time.time() - g.last_low <= max(20.0, 5 * GUARD['poll'])
        r['mem_sign'] = (rc & 0xffffffff) in _MEM_RC or bool(_RX_MEM.search(r['text'])) or recent
        if r['mem_sign'] and g and not r['tot_gb']:
            r['tot_gb'] = _mem_status()[0] / GB
    return r


def run(cmd, logpath, cwd=None, prog=None, n_img=0):
    """엔진 돌리기 · prog(0~1) = 엔진 기록에서 읽은 단계 안 진행 (2초마다 · 바뀔 때만).
    엔진 지킴 (JACK 1215 · 위 판정 표): PC 함께 쓰기 · 멈춤 · 메모리 · 디스크 · 실패하면 다시 (스레드는 메모리 탓일 때만 줄임)."""
    ename = ' '.join(os.path.basename(str(x)) for x in cmd[:2] if not str(x).startswith('-'))
    trace.engine_start(ename, cmd, cwd)
    mask = _gentle_mask() if GUARD['gentle'] else None
    n0 = int(GUARD.get('threads') or 0) or (bin(mask).count('1') if mask else (os.cpu_count() or 1))
    full = n0
    n0 = min(n0, sift_threads(cmd, n0))              # 특징점 = 여유 메모리에 맞는 스레드부터 (16 GB 노트북 = 2~4개)
    capped = n0 < full
    if capped:
        _say('메모리에 맞춰 스레드 %d개로 시작 (여유 %.1f GB)' % (n0, _mem_status()[1] / GB), show='')
    lv_n = thread_levels(n0)
    total = len(lv_n)
    lv, again, thr_bad, hist, seen = 0, 0, False, [], {}
    paths = [os.path.dirname(os.path.abspath(logpath)), cwd]

    def done(rc, msg=None):
        if msg:
            _say(msg)
        if len(hist) > 1:                            # 무엇을 몇 번 어떤 설정으로 다시 했는지 (화면 «지금 하는 일» 은 원래대로)
            _say('  다시 시도 기록 · %s' % ' · '.join(hist), show='')
        return rc
    while True:
        n = lv_n[lv]
        c, put, env, amask = [str(x) for x in cmd], False, None, mask
        if lv > 0 or capped:
            if not thr_bad:
                c, put = threads_cmd(cmd, n)
            env = dict(os.environ, OMP_NUM_THREADS=str(n))
            if not put:                              # 스레드 옵션을 모르는 명령 = 쓸 코어 수 · OpenMP 스레드로 대신 줄임
                amask = _cores(mask, n)
        thr = ('%d개' % n) if lv else ('기본 (%d개)' % n)
        r = _run_once(c, logpath, cwd, prog, n_img, ename, len(hist), env, amask, thr, lv + 1 < total and (GUARD['thr_mem'] is None or any(k in ename for k in GUARD['thr_mem'])))
        kind, rc = r['kind'], r['rc']
        hist.append('%d차 스레드 %s → %s (%s)' % (len(hist) + 1, thr, {'ok': '성공', 'stall': '멈춤', 'mem': '메모리 넘침'}.get(kind, _rc_text(rc)), _dur(r['sec'])))
        if kind == 'ok':
            return done(rc)
        if kind == 'crash' and put and _RX_BADOPT.search(r['text']):
            thr_bad = True                           # 우리가 넣은 스레드 옵션을 이 엔진 판이 모름 → 옵션만 빼고 다시 (횟수 안 셈)
            trace.write('스레드 옵션을 엔진이 모름 → 옵션 빼고 코어 수 · OMP_NUM_THREADS 로만 줄여 다시', '⚠ ')
            continue
        if kind == 'crash':
            why = _no_retry(c, rc, r['text'], cwd, paths)
            if why:
                return done(rc, '엔진 실패 · %s → 다시 해도 같아 다시 시도 안 함' % why)
            if r['mem_sign']:
                kind = 'mem'
        if kind == 'mem':
            if lv + 1 >= total or (lv >= 1 and 'ReconstructMesh' in c[0]):   # 면 만들기 메모리 = 스레드 수와 상관없음 → 한 번만 더 (같은 실패를 되풀이하지 않게 · 1216 검토)
                return done(RC_MEM, '메모리 부족 (%sPC %.0f GB) → 처리 수준을 낮추거나 사진 수 줄이기' % (
                    ('엔진 %.1f GB · ' % r['eng_gb']) if r['eng_gb'] > 0 else '', r['tot_gb']))
            lv, again = lv + 1, 0
            _say('메모리 부족 → 스레드 %d → %d개로 다시 시도 (%d/%d)' % (n, lv_n[lv], lv + 1, total), show='메모리 부족 → 다시 시도')
        else:
            what = '엔진 멈춤' if kind == 'stall' else '엔진 비정상 종료 (%s)' % _rc_text(rc)
            if kind == 'crash' and 0 < rc < 256 and r['err']:
                s = seen.setdefault((rc, r['err']), set())
                s.add(n)
                if len(s) >= 2:
                    return done(rc, '엔진 실패 · 스레드를 줄여도 같은 오류 → 사진 · 설정 문제로 보임 · 다시 시도 그만')
            again += 1
            if again == 1:
                _say('%s → 같은 스레드 %d개로 다시 시도 (%d/%d)' % (what, n, lv + 1, total), show=what + ' → 다시 시도')
            elif lv + 1 < total:
                lv, again = lv + 1, 0
                _say('%s → 스레드 %d → %d개로 다시 시도 (%d/%d)' % (what, n, lv_n[lv], lv + 1, total), show=what + ' → 다시 시도')
            elif kind == 'stall':
                return done(RC_STALL, '엔진 멈춤 (%s간 진행 없음) → 스레드 1개까지 다시 시도해도 멈춤' % _dur(GUARD['stall']))
            else:
                return done(rc, '%s → 스레드 1개까지 다시 시도해도 실패' % what)
        time.sleep(GUARD['retry_wait'])


def _precheck(n, quality, out, fp):
    """시작 전 한 번: 사진 수 · 처리 수준 · PC 메모리 · 결과 디스크 여유를 기록 · 뻔히 모자라 보이면 경고 한 줄 (막지는 않음)."""
    tot, avail = _mem_status()
    free = _disk_free(out)
    log('  PC 확인 · 사진 %d장 · 처리 수준 %s · 메모리 %.0f GB (여유 %.1f GB) · 결과 디스크 여유 %s · PC 함께 쓰기 %s' % (
        n, QUALITY_NAME.get(quality, quality), tot / GB, avail / GB, ('%.0f GB' % (free / GB)) if free >= 0 else '모름',
        '켬' if GUARD['gentle'] else '끔'), fp)
    # 디스크 어림: 원본 크기 질감 사진 실측 394장 ≈ 5 GB (질감 단계 동안만 · 위 ensure_tex_images 주석) + 5 GB 여유 (localize_photos 와 같은 값).
    #   깊이 지도 · 면 · 결과물 몫은 잰 적이 없어 넣지 않음 → 이보다 적으면 «뻔히 모자람» 만 알림
    need = 5.0 * n / 394.0 + 5.0
    if 0 <= free < need * GB:
        log('  ⚠ 결과 디스크 여유 %.0f GB · 어림 필요 %.0f GB 이상 → 자리 비우기 권장 (모자라면 잠시 멈추고 기다림)' % (free / GB, need), fp)
    # 메모리 어림 (잰 값 아님 · 보수적으로 아주 적을 때만): 전체 8 GB 미만 · 또는 정밀 / 사진 300장 넘는데 16 GB 미만
    if 0 < tot and (tot < 8 * GB or (tot < 16 * GB and (quality == 'fine' or n > 300))):
        log('  ⚠ PC 메모리 %.0f GB · 이 작업엔 모자랄 수 있음 (어림) → 처리 수준을 낮추거나 사진 수 줄이기 권장' % (tot / GB), fp)
    if 0 < tot and avail < max(GUARD['mem_ok_gb'] * GB, GUARD['mem_ok_frac'] * tot):
        log('  ⚠ 지금 여유 메모리 %.1f GB · 다른 프로그램을 닫으면 빨라짐' % (avail / GB), fp)


def main(argv=None):
    """전 과정 기록(trace)으로 감싸 돌림 — 잡히지 않은 오류 · 종료 코드까지 사진 폴더의 기록 파일에.
    도는 동안 윈도우 절전 막기 (JACK 1215 · 창을 닫아도 도는 rv_cli 쪽 · 끝나면 되돌림)."""
    _awake(True)
    try:
        return trace.guard(_main, argv)
    finally:
        _awake(False)


def gather_photos(sources, dst, say):
    """여러 폴더에서 고른 사진을 한 폴더 (dst) 로 모음 (JACK 1217) — 엔진은 사진 폴더 하나만 받음. sources = [{path, name}] · name = 모은 폴더에서의 이름 (겹치면 화면이 _2 를 붙임).
    같은 디스크 = 같은 파일에 이름만 더함 (하드 링크 · 자리 안 씀) · 다른 디스크 = 복사 · 원본은 안 건드림 · 이번에 안 쓰는 지난번 것은 모은 폴더에서만 지움. → 모은 이름 목록 (못 읽으면 OSError)."""
    mark = os.path.join(dst, '_모은사진.txt')                 # 우리가 만든 폴더 표시 — 다른 파일이 든 폴더는 건드리지 않음
    if os.path.isdir(dst) and os.listdir(dst) and not os.path.exists(mark):
        raise OSError('이미 다른 파일이 든 폴더 · %s' % dst)
    if any(os.path.normcase(os.path.dirname(os.path.abspath(str(q['path'])))) == os.path.normcase(os.path.abspath(dst)) for q in sources):
        raise ValueError('모은 폴더 안의 사진은 다시 모을 수 없음 → 원래 폴더에서 고르기')
    os.makedirs(dst, exist_ok=True)
    with open(mark, 'w', encoding='utf-8') as f:
        f.write('여러 폴더에서 모은 매핑 사진 (원본은 각 폴더에 그대로)\n')
    want, todo, need = {}, [], 0
    for q in sources:
        n = os.path.basename(str(q['name'])); s = str(q['path'])
        if not n.lower().endswith(('.jpg', '.jpeg')) or n.lower() in want:
            raise ValueError('사진 이름이 이상함 · %s' % n)
        want[n.lower()] = n
        st = os.stat(s); d = os.path.join(dst, n)
        if os.path.exists(d):
            e = os.stat(d)
            if e.st_size == st.st_size and int(e.st_mtime) == int(st.st_mtime):
                continue
        todo.append((s, d, st.st_size))
    for f in os.listdir(dst):
        if f.lower() not in want and f.lower().endswith(('.jpg', '.jpeg', '.tmp')):
            os.remove(os.path.join(dst, f))
    t0 = tl = time.time(); link = 0
    for i, (s, d, sz) in enumerate(todo):
        tmp = d + '.tmp'
        if os.path.exists(tmp):
            os.remove(tmp)
        try:
            os.link(s, tmp); link += 1
        except OSError:
            if not need:                                 # 처음 복사할 때 한 번 자리 확인
                need = sum(q[2] for q in todo[i:])
                if need > shutil.disk_usage(dst).free - 5 * 2 ** 30:
                    raise OSError('사진을 모을 자리 부족 (필요 %.1f GB)' % (need / 2 ** 30))
            shutil.copy2(s, tmp)
        os.replace(tmp, d)
        if time.time() - tl >= 5 or i == len(todo) - 1:
            tl = time.time()
            print('@진행 %.1f -1 사진 모으기' % (1.0 * (i + 1) / len(todo)), flush=True)
    say('여러 폴더 사진 %d장 모음 → %s (새로 %d장 · 자리 안 쓴 것 %d장 · %.0f초)' % (len(want), dst, len(todo), link, time.time() - t0))
    return list(want.values())


def localize_photos(src, names, ws, say):
    """사진이 NAS · USB 에 있으면 PC 로 먼저 복사 (work/사진) → 엔진은 복사본을 읽음. 돌려주는 값 = 엔진이 읽을 폴더.
    JACK 1209: 다른 PC 에서 «NAS · USB 에서 바로 부르면 매핑이 멈춤» — 엔진이 단계마다 원본을 여러 번 읽는데 네트워크 · USB 는 느리고 끊김.
    결과 폴더도 NAS · USB 이거나 자리가 모자라면 복사하지 않고 알리기만. 이미 복사된 사진(크기 같음)은 다시 안 함."""
    kind, ktxt = trace.drive_kind(src)
    if kind not in ('net', 'usb'):
        return src
    okind, otxt = trace.drive_kind(ws)
    if okind in ('net', 'usb'):
        say('⚠ 사진 = %s · 결과 폴더도 %s → 느리거나 멈출 수 있음 · 사진과 결과 폴더를 PC 안 디스크로 옮겨 다시 하기 권장' % (ktxt, otxt))
        return src
    dst = os.path.join(ws, '사진')
    os.makedirs(dst, exist_ok=True)
    todo, total = [], 0
    for n in names:
        s, d = os.path.join(src, n), os.path.join(dst, n)
        try:
            sz = os.path.getsize(s)
        except OSError as ex:
            say('⚠ 사진을 못 읽음 · %s · %s → 원본 폴더 그대로 씀' % (n, ex))
            return src
        if not (os.path.exists(d) and os.path.getsize(d) == sz):
            todo.append((s, d, sz)); total += sz
    free = shutil.disk_usage(dst).free
    if total > free - 5 * 2 ** 30:
        say('⚠ 사진 = %s · PC 로 복사할 자리 부족 (필요 %.1f GB · 여유 %.1f GB) → 원본 폴더 그대로 씀 (느리거나 멈출 수 있음)' % (ktxt, total / 2 ** 30, free / 2 ** 30))
        return src
    if todo:
        say('사진 = %s → PC 로 먼저 복사 (%d장 · %.1f GB · %s)' % (ktxt, len(todo), total / 2 ** 30, dst))
        t0 = tl = time.time(); done = 0
        for i, (s, d, sz) in enumerate(todo):
            try:
                tmp = d + '.tmp'
                shutil.copyfile(s, tmp)
                os.replace(tmp, d)
            except OSError as ex:
                say('⚠ 사진 복사 실패 · %s · %s → 원본 폴더 그대로 씀 (연결이 끊겼는지 확인)' % (os.path.basename(s), ex))
                return src
            done += sz
            if time.time() - tl >= 5 or i == len(todo) - 1:
                tl = time.time()
                el = max(0.1, time.time() - t0)
                say('  사진 복사 %d / %d장 · %.1f GB · %.0f MB/초' % (i + 1, len(todo), done / 2 ** 30, done / 1048576.0 / el))
                print('@진행 %.1f -1 사진을 PC 로 복사' % (1.0 * (i + 1) / len(todo)), flush=True)
    else:
        say('사진 = %s → 지난번 PC 복사본 씀 (%s)' % (ktxt, dst))
    return dst


def _main(argv=None):
    ap = argparse.ArgumentParser(description='경사촬영 사진 → 3D 매핑')
    ap.add_argument('photos', help='사진 폴더')
    ap.add_argument('--sources', help='여러 폴더 사진 목록 JSON [{path, name}] → 사진 폴더 자리에 먼저 모음 (1217)')
    ap.add_argument('--out', required=True, help='결과 폴더')
    ap.add_argument('--quality', choices=list(QUALITY), default='normal')
    ap.add_argument('--names', help='쓸 사진 이름 목록 파일 (한 줄에 하나 · 없으면 폴더 전체)')
    ap.add_argument('--cell', type=float, default=0.0, help='정사 · DSM 격자 m (0 = 품질에 맞춰)')
    ap.add_argument('--title', help='제목')
    ap.add_argument('--keep-work', action='store_true', help='중간 자료(점 깊이 · 왜곡 편 사진) 남기기')
    ap.add_argument('--drop-work', action='store_true', help='끝난 뒤 중간 파일 폴더(work)를 통째로 삭제 · 용량 절감 · 결과물 다듬기 · 원본 사진 보기는 못 함 (JACK 1214)')
    ap.add_argument('--crs', default='EPSG:5186', choices=list(CRS_CHOICES), help='결과 좌표계 (기본 중부원점)')
    ap.add_argument('--mapper', choices=['auto', 'global', 'prior'], default='auto',
                    help='카메라 풀기: auto = %d장 이상이면 전역 · global · prior(한 장씩)' % GLOBAL_MIN)
    ap.add_argument('--outputs', default='mesh,ortho,dsm,dtm',
                    help='만들 결과물 (쉼표): mesh = 3D 모델 · ortho = 정사영상 · dsm = DSM + 지표면 · dtm = DTM + 지표면 · las = 점구름 · '
                         'contour = 등고선 · gs = 가우시안 스플래팅')
    ap.add_argument('--contour', type=float, default=1.0, help='등고선 주곡선 간격 m (계곡선 = 5배)')
    ap.add_argument('--reuse-only', action='store_true', help='결과물 다듬기: 앞 단계를 다시 쓸 수 없으면(사진 · 설정이 바뀜) 처음부터 돌지 말고 멈춤')
    ap.add_argument('--cluster', help='함께 처리 공유 폴더 (cluster.py · 옆 PC 도우미와 점구름 깊이 지도를 나눠 만듦 · 도우미가 없으면 혼자)')
    # 매핑 화면 세부 설정 (JACK 1126 Terra 꼴) — 기본값 = 1.0.17 까지 동작 그대로
    ap.add_argument('--feat', choices=list(FEAT_MUL), default='normal', help='특징 포인트 밀도 (특징점 사진 크기 × 1.5 / 1 / 0.5 · 바꾸면 처음부터)')
    ap.add_argument('--ortho-res', choices=['auto'] + list(ORTHO_RES_MUL), default='auto',
                    help='정사 해상도: auto = 품질에 맞춤 · high = 사진 GSD · mid = 2배 칸 · low = 4배 칸')
    ap.add_argument('--ortho-fill', type=int, choices=[0, 1], default=1, help='지능형 홀 채우기 (정사 안쪽 빈칸 = 둘레 높이로 메워 사진 색)')
    ap.add_argument('--mesh-ratio', type=float, default=100.0, help='3D 모델 축소 비율 %% (세모 한도 × 비율 · 3D 면 · 질감만 다시)')
    ap.add_argument('--mesh-formats', default='', help='3D 내보내기 (쉼표): ply · obj → 결과물/%s.*' % MESH_X)
    ap.add_argument('--las-density', type=int, choices=[100, 50, 25, 10], default=100, help='점구름 LAS 밀도 %% (고르게 솎음)')
    ap.add_argument('--las-classify', choices=['auto', '1', '0'], default='auto',
                    help='LAS 지면 포인트 분류: 1 = DTM 으로 땅 분류 (DEM 을 안 골라도) · auto = DTM 을 만들 때만')
    ap.add_argument('--dem-cell', type=float, choices=[0.25, 0.5, 1.0, 2.0], default=DTM_CELL, help='DEM(DTM) 칸 m (1:500 = 0.25 · 1:1000 = 0.5 …)')
    ap.add_argument('--contour-base', type=float, default=0.0, help='등고선 고도 기준면 m (등고선 = 기준면 + k × 간격)')
    ap.add_argument('--contour-label', type=float, default=-1.0, help='등고선 고도 주석 간격 m (계곡선 · 0 = 없음 · 음수 = 계곡선 가운데 하나)')
    ap.add_argument('--contour-clean', type=int, choices=[0, 1], default=0, help='잘못된 등고선 제거 (짧은 조각 · 작은 고리)')
    ap.add_argument('--tin-step', type=float, default=1.0, help='DSM 지표면(LandXML) 샘플 거리 m')
    ap.add_argument('--gs-quality', choices=['low', 'normal', 'high', 'ultra'], default=None,
                    help='가우시안 스플래팅 품질 (학습 걸음 · 사진 크기 · gsplat.QUALITY · 안 주면 지난 학습 품질 · 처음은 high)')
    ap.add_argument('--gs-dom', type=int, choices=[0, 1], default=None,
                    help='가우시안으로 위에서 본 정사영상 (결과물/가우시안_정사.tif · 안 주면 지난번 그대로 · 처음은 0)')
    ap.add_argument('--gentle', type=int, choices=[0, 1], default=1,
                    help='매핑 중 PC 함께 쓰기: 1 = 엔진 우선순위 보통보다 낮음 + 논리 코어 2개 비움 (8개 이하 1개) · 0 = PC 전부 (JACK 1215)')
    a = ap.parse_args(argv)
    global _FP
    GUARD['gentle'] = bool(a.gentle)
    if a.gentle:                                     # 이 프로그램도 낮춤 (결과물 단계 계산 · 가우시안 · 함께 처리처럼 run() 밖에서 띄우는 엔진도 물려받음)
        try:
            _w()[0].SetPriorityClass(_w()[0].GetCurrentProcess(), BELOW_NORMAL)
        except Exception:                            # noqa: BLE001
            pass
    try:
        sys.stdout.reconfigure(encoding='utf-8')
    except Exception:
        pass
    trace.start('매핑', os.path.abspath(a.photos), os.path.abspath(a.out), argv)
    if not (0.05 <= a.contour <= 100):
        print('등고선 간격은 0.05 ~ 100 m (%s)' % a.contour); return 2
    if not (1 <= a.mesh_ratio <= 100):
        print('3D 모델 축소 비율은 1 ~ 100 %% (%s)' % a.mesh_ratio); return 2
    if not (0.25 <= a.tin_step <= 50):
        print('샘플 거리는 0.25 ~ 50 m (%s)' % a.tin_step); return 2
    if not (-1000 <= a.contour_base <= 9000) or a.contour_label > 1000 or 0 < a.contour_label < 5:
        print('등고선 기준면 · 주석 간격 확인 (%s · %s)' % (a.contour_base, a.contour_label)); return 2
    mesh_fmt = [f for f in (x.strip().lower() for x in a.mesh_formats.split(',')) if f in ('ply', 'obj')]
    set_crs(a.crs)
    outs_sel = {x.strip() for x in a.outputs.split(',') if x.strip() in OUTPUTS}
    if not outs_sel:
        print('만들 결과물 없음 (--outputs %s)' % a.outputs); return 2
    try:
        sys.stdout.reconfigure(encoding='utf-8')
    except Exception:
        pass
    out = os.path.abspath(a.out); ws = os.path.join(out, 'work')
    os.makedirs(ws, exist_ok=True)
    from . import gsplat                             # 가우시안 품질을 안 넘긴 다시 돌리기(다듬기) = 지난 학습 품질 그대로 (다시 학습 안 함)
    a.gs_quality = a.gs_quality or gsplat.last_quality(ws) or 'high'
    a.gs_dom = gsplat.last_dom(ws) if a.gs_dom is None else a.gs_dom
    fp = open(os.path.join(out, '매핑_기록.txt'), 'a', encoding='utf-8')
    _FP = fp                                         # 엔진 지킴 알림 (잠시 멈춤 · 다시 시도) 도 매핑_기록에
    if (read_gcp(out) or {}).get('auto') and not read_gcp(out).get('n'):      # 지난번 «높이 자동 맞춤» 만 있음 → 이번에 다시 셈 (GCP 를 찍은 보정은 그대로)
        os.remove(os.path.join(out, 'data', 'gcp.json'))
    if set_gcp(out):                                 # GCP 보정 (data/gcp.json · 결과물 단계 to_5186_h 끝에서 걸림 · JACK 1215)
        log('GCP 보정 씀 · 점 %s개 · 배율 %.6f · 돌림 %.4f°' % (GCP_FIX.get('n', '?'), GCP_FIX['s'], GCP_FIX['rot_deg']), fp)
    colmap, mvs = find_engines()
    if not colmap:
        log('엔진 없음 → 내려받기 (%s)' % ENGINE_DIRS[0], fp)
        colmap, mvs = install_engines(lambda s: log(s, fp))
        if not colmap:
            log('엔진 설치 실패', fp); return 2
    trace.write('엔진 = %s · %s' % (colmap, mvs))
    trace.write('사진 폴더 파일 %d개 · 만들 결과물 %s · 좌표계 %s' % (
        len(os.listdir(a.photos)) if os.path.isdir(a.photos) else -1, ','.join(sorted(outs_sel)), a.crs))
    env_path = os.pathsep.join([os.path.dirname(colmap), os.path.join(os.path.dirname(os.path.dirname(colmap)), 'lib'), mvs])
    os.environ['PATH'] = env_path + os.pathsep + os.environ.get('PATH', '')
    if a.sources:
        try:
            gather_photos(json.load(open(a.sources, encoding='utf-8')), a.photos, lambda s_: log(s_, fp))
        except (OSError, ValueError, KeyError) as ex:
            log('사진 모으기 실패 · %s' % ex, fp); return 2
    photos = [p for p in scan_folder(a.photos)]
    if a.names:
        want = {l.strip().lower() for l in open(a.names, encoding='utf-8') if l.strip()}
        photos = [p for p in photos if p['name'].lower() in want]
    groups = camera_groups(photos)
    if groups and len(groups) > 1:                  # 카메라마다 내부표정이 달라 한 카메라로 (설계서 4.3 · 5.2)
        (gm, gs, gw, gh), main_ph = groups[0]
        log('  카메라 %s %s %d×%d 사진 %d장만 씀 · 다른 카메라 %d장 뺌 (%s)' % (
            gm or '?', gs or '?', gw, gh, len(main_ph), sum(len(v) for _, v in groups[1:]),
            ' · '.join('%s %s %d×%d %d장' % (k[0] or '?', k[1] or '?', k[2], k[3], len(v)) for k, v in groups[1:])), fp)
        photos = main_ph
    gmode = gps_mode(photos); pstd = prior_std(photos)      # 일반 드론 자동 인식 (JACK 1217)
    if gmode == 'gps' and photos:
        log('  일반 GPS 사진 (RTK 고정 %d / %d장) → 위치를 느슨하게 맞춤 (수평 %.2f m · 높이 %.2f m)%s' % (
            sum(p['rtk'] == 50 for p in photos), len(photos), pstd[0], pstd[1], ' · 사진 고도 = 이륙 기준 높이' if alt_is_relative(photos) else ''), fp)
    if len(photos) < 3:
        log('매핑 사진 부족 (%d장) → 위치(XMP) 있는 사진 3장 이상' % len(photos), fp); return 2
    names = [p['name'] for p in photos]
    a.photos_src = os.path.abspath(a.photos)        # 사용자가 고른 폴더 (기록 · 다듬기는 이 경로) · a.photos = 엔진이 읽을 폴더 (NAS · USB 면 PC 복사본 · 1209)
    a.photos = localize_photos(a.photos_src, names, ws, lambda s_: log(s_, fp))
    with open(os.path.join(ws, 'args.json'), 'w', encoding='utf-8') as f2:    # 결과물 다듬기(잘라내기 · DEM 더하기)에서 같은 설정으로 다시
        json.dump({'photos': a.photos_src, 'quality': a.quality, 'names': a.names, 'title': a.title, 'crs': a.crs,
                   'outputs': sorted(outs_sel), 'contour': a.contour, 'cell': a.cell,
                   # 세부 설정 (매핑 화면 Terra 꼴 · 결과물 다듬기 _map_args · _rerun 이 그대로 다시 씀)
                   'feat': a.feat, 'ortho_res': a.ortho_res, 'ortho_fill': a.ortho_fill, 'mesh_ratio': a.mesh_ratio, 'mesh_formats': mesh_fmt,
                   'las_density': a.las_density, 'las_classify': a.las_classify, 'dem_cell': a.dem_cell, 'contour_base': a.contour_base,
                   'contour_label': a.contour_label, 'contour_clean': a.contour_clean, 'tin_step': a.tin_step,
                   'gs_quality': getattr(a, 'gs_quality', None), 'gs_dom': getattr(a, 'gs_dom', None), 'gentle': a.gentle}, f2, ensure_ascii=False, indent=1)
    with open(os.path.join(ws, 'names.txt'), 'w', encoding='utf-8') as f2:
        f2.write('\n'.join(names) + '\n')
    cam = camera_params(photos[0])
    res_tex, res_feat = QUALITY[a.quality]
    res_feat = int(round(res_feat * FEAT_MUL[a.feat]))         # 특징 포인트 밀도 (보통 = 1.0.17 까지 값)
    faces = max(20000, int(TARGET_FACES[a.quality] * a.mesh_ratio / 100.0))   # 3D 모델 축소 비율 (100 % = 1.0.17 까지 값)
    cell = a.cell or {'fast': 0.1, 'normal': 0.05, 'fine': 0.03}[a.quality]
    log('시작 · 사진 %d장 · 품질 %s · RTK 고정 %d장 · 카메라 %s %s %d×%d' % (
        len(photos), QUALITY_NAME[a.quality], sum(p['rtk'] == 50 for p in photos),
        photos[0].get('model') or '?', photos[0].get('src') or '?', photos[0].get('w', 0), photos[0].get('h', 0)), fp)
    _precheck(len(photos), a.quality, out, fp)
    eta = Eta(len(photos), a.quality)
    want_pts0 = bool({'dsm', 'dtm', 'las', 'contour'} & outs_sel)     # 정사는 원본 사진 색 → 측량용 점구름이 없어도 됨 (1126)
    gs_w = gs_weight(len(photos), a.gs_quality)     # 가우시안 무게 = 품질별 실측 초 · 사진 수와 거의 무관 (1216)
    eta.plan(skip=(set() if 'mesh' in outs_sel else {'3D 면', '질감'}) | {'측량 점구름'} | (set() if 'gs' in outs_sel else {'가우시안'}),
             scale={'점구름': 1.0 if want_pts0 else (DENSE_PX_MESH[a.quality] / DENSE_PX_SURVEY[a.quality]) ** 2, '가우시안': gs_w})
    T0 = time.time()

    # 끝난 단계는 다시 쓰기 (설계서 원칙 6 · 10.5): 같은 사진 · 품질 · 카메라 값 · 차례 판일 때만
    import hashlib
    # '측량 점구름' = 3D 만 만든 프로젝트에 정사 · DSM 등을 더할 때만 (맨 끝: 3D 면 · 질감을 다시 해도 안 지움 · drop_from)
    ORDER = ['특징점', '맞추기', '카메라 풀기', '왜곡 펴기', '점구름 준비', '점구름', '3D 면', '질감', '측량 점구름']
    sigd = {'v': PIPELINE_VERSION, 'q': a.quality, 'names': sorted(n.lower() for n in names), 'cam': cam}
    if a.mapper != 'auto':                       # 카메라 풀기 방식을 굳이 고르면 서명에 (auto 는 옛 서명 그대로)
        sigd['mapper'] = a.mapper
    if a.feat != 'normal':                       # 특징 포인트 밀도가 바뀌면 처음부터 (보통은 옛 서명 그대로 · 다른 세부 설정은 서명에 안 넣음)
        sigd['feat'] = a.feat
    sig = hashlib.md5(json.dumps(sigd, ensure_ascii=False).encode('utf-8')).hexdigest()
    stf = os.path.join(ws, 'stages.json')
    try:
        stages = json.load(open(stf, encoding='utf-8'))
    except (OSError, ValueError):
        stages = {}
    fresh = stages.get('sig') != sig
    if fresh and a.reuse_only and stages.get('sig'):  # 결과물 다듬기인데 앞 단계를 못 씀 → 몇 시간 처음부터 돌지 않고 멈춤 (1126 검토)
        log('다듬기 멈춤: 사진 · 설정이 처음과 달라 앞 단계를 다시 쓸 수 없음 → 매핑 화면에서 새로 만들기', fp); return 6
    if fresh:                                        # 사진 · 품질이 바뀜 → 처음부터
        for p in ('db.db', 'sparse', 'sparse_txt', 'dense', 'dense_tex', 'tex_colmap'):
            q = os.path.join(ws, p)
            if os.path.isdir(q):
                shutil.rmtree(q, ignore_errors=True)
            elif os.path.exists(q):
                os.remove(q)
        stages = {'sig': sig, 'done': [], 'stale_outputs': True}    # 결과물을 새로 쓸 때까지 옛 결과물은 믿지 않음
    for p in ('sparse', 'sparse_txt', 'dense', 'tex_colmap'):
        os.makedirs(os.path.join(ws, p), exist_ok=True)

    def save_stages():                           # 임시 파일에 쓰고 바꿔 끼움 — 쓰는 도중 정전 · 강제 종료로 깨지면 다음 실행이 «처음부터» 로 보고 중간 자료를 지움 (1215)
        with open(stf + '.tmp', 'w', encoding='utf-8') as f4:
            json.dump(stages, f4, ensure_ascii=False)
            f4.flush()
            os.fsync(f4.fileno())
        os.replace(stf + '.tmp', stf)

    def drop_from(name):                         # name 과 뒤 단계는 다시 (측량 점구름은 점구름 · 그 앞이 바뀔 때만)
        i = ORDER.index(name); keep_srv = name != '측량 점구름' and i > ORDER.index('점구름')
        stages['done'] = [d for d in stages['done'] if ORDER.index(d) < i or (keep_srv and d == '측량 점구름')]

    def step(name, cmd, logname, cwd=None, check=None):
        if name in stages['done'] and (check is None or check()):
            log('%s · 지난번 것 씀' % STAGE_LABEL.get(name, name), fp)
            eta.finish(name, reused=True)
            return True
        drop_from(name)
        save_stages()
        eta.start(name)
        t = time.time()
        trace.write('단계 시작 · %s' % STAGE_LABEL.get(name, name), '▶▶')
        rc = run(cmd, os.path.join(ws, logname), cwd, prog=lambda f: eta.inside(name, f, STAGE_LABEL.get(name, name)), n_img=len(photos))
        good = rc == 0 and (check is None or check())
        log('%s %d초%s' % (STAGE_LABEL.get(name, name), time.time() - t, '' if good else ' · 실패 (종료코드 %d · %s)' % (rc, logname)), fp)
        if not good:                             # 엔진이 남긴 마지막 줄을 매핑 기록에 (1207: OpenMVS 는 화면에 안 쓰고 실행 폴더 *.log 에 씀
            #   → 5a_넘기기.log 는 늘 0바이트 · 다른 PC 에서 «work 폴더에 아무것도 없음» · 원인을 못 봄)
            if rc > 0x7fffffff or rc < 0:
                log('  엔진이 갑자기 죽음 (0x%08X%s)' % (rc & 0xffffffff, {0xC0000409: ' · 엔진 안 오류로 스스로 멈춤', 0xC0000135: ' · DLL 없음',
                    0xC000001D: ' · CPU 가 못 읽는 명령', 0xC0000005: ' · 메모리 접근 오류', 0xC0000017: ' · 메모리 부족'}.get(rc & 0xffffffff, '')), fp)
            own = [f for f in glob.glob(os.path.join(cwd, '*.log')) if os.path.getmtime(f) >= t - 2] if cwd else []
            src = max(own, key=os.path.getmtime) if own else os.path.join(ws, logname)
            tail = [l.rstrip() for l in _tail(src, 8192).splitlines() if l.strip()]
            cut = next((i for i, l in enumerate(tail) if 'MEMORYINFO' in l), len(tail))   # 끝의 메모리 표는 뺌
            log('  엔진 기록 = %s' % src, fp)
            for l in tail[:cut][-8:] or ['(엔진이 아무것도 안 남김)']:
                log('    ' + l[:300], fp)
        eta.finish(name)
        if good:
            stages['done'].append(name); save_stages()
        return good

    db = os.path.join(ws, 'db.db')
    dense = os.path.join(ws, 'dense')
    has = lambda *p: os.path.exists(os.path.join(ws, *p))       # noqa: E731
    feat = lambda g: ([colmap, 'feature_extractor', '--database_path', db, '--image_path', a.photos,        # noqa: E731
                       '--image_list_path', os.path.join(ws, 'names.txt'),
                       '--ImageReader.single_camera', '1', '--ImageReader.camera_model', 'OPENCV']
                      + (['--ImageReader.camera_params', cam] if cam else [])
                      # 사진을 두 배로 키워 찾던 단계 (first_octave -1 = 엔진 기본) 를 뺌 (JACK 1216 «노트북은 고쳐야 돼») — 같은 80장 실측:
                      #   473초 (2스레드 · 5.4 GB) → 46초 (4스레드 · 2.9 GB) · 사진당 특징점 13391 → 13350 · 맞춘 점 213만 → 210만
                      + ['--FeatureExtraction.max_image_size', str(res_feat), '--FeatureExtraction.use_gpu', g, '--SiftExtraction.first_octave', '0'])
    match = lambda g: [colmap, 'spatial_matcher', '--database_path', db, '--SpatialMatching.max_num_neighbors', '40',   # noqa: E731
                       '--SpatialMatching.max_distance', '300', '--FeatureMatching.use_gpu', g]
    # 특징점 · 맞추기 = CPU 로만 (JACK 1215): 그래픽카드 길은 COLMAP 안의 SiftGPU 를 쓰는데 그 허락이 «교육 · 연구 · 비영리» 뿐이라 설계 업무(영리)에 못 씀.
    #   CPU 길 = VLFeat (BSD) · 잰 값 (80장 · RTX 5070 Ti · 논리 코어 20): 28.8초 → 212초 (특징점 76 + 맞추기 136) · 특징점 · 맞춘 점은 더 많음.
    #   다시 그래픽카드로 바꾸지 말 것 — 빠르게 하려면 SiftGPU 를 안 쓰는 길 (ALIKED · LightGlue = CUDA 12 실행 파일 필요) 을 볼 것.
    ok = step('특징점', feat('0'), '1_특징점.log', check=lambda: has('db.db'))
    ok = ok and step('맞추기', match('0'), '2_맞추기.log')
    # 카메라 풀기: 사진이 많으면 전역(global_mapper · 394장 26분 → 10분 · RTK 어긋남 같음) → RTK 위치로 동 · 북 · 위(m) 맞춤
    #   (전역 결과는 배율 · 방향이 제멋대로라 뒤 단계가 미터 틀에서 돌게) · 실패하거나 90 % 못 붙이면 한 장씩(pose_prior_mapper)
    use_global = a.mapper == 'global' or (a.mapper == 'auto' and len(photos) >= GLOBAL_MIN)
    prior_cmd = [colmap, 'pose_prior_mapper', '--database_path', db, '--image_path', a.photos,
                 '--output_path', os.path.join(ws, 'sparse'), '--overwrite_priors_covariance', '1',
                 '--prior_position_std_x', '%g' % pstd[0], '--prior_position_std_y', '%g' % pstd[0], '--prior_position_std_z', '%g' % pstd[1],
                 '--use_robust_loss_on_prior_position', '1']
    sparse_ok = lambda: bool(glob.glob(os.path.join(ws, 'sparse', '*', 'images.bin')))     # noqa: E731
    if ok and use_global:
        raw = os.path.join(ws, 'sparse_global')
        aligned = os.path.join(ws, 'sparse', '0')
        if '카메라 풀기' in stages['done'] and sparse_ok():
            log('카메라 풀기 · 지난번 것 씀', fp); eta.finish('카메라 풀기', reused=True); ok = True
        else:
            drop_from('카메라 풀기'); save_stages()
            shutil.rmtree(raw, ignore_errors=True); os.makedirs(raw, exist_ok=True)
            eta.start('카메라 풀기'); t = time.time()
            rc = run([colmap, 'global_mapper', '--database_path', db, '--image_path', a.photos, '--output_path', raw],
                     os.path.join(ws, '3_카메라풀기_전역.log'), prog=lambda f: eta.inside('카메라 풀기', f, STAGE_LABEL.get('카메라 풀기', '카메라 풀기')))
            gm = sorted(glob.glob(os.path.join(raw, '*', 'images.bin')))
            rc2 = 1
            if rc == 0 and gm:
                shutil.rmtree(os.path.join(ws, 'sparse'), ignore_errors=True); os.makedirs(aligned, exist_ok=True)
                rc2 = run([colmap, 'model_aligner', '--input_path', os.path.dirname(max(gm, key=os.path.getsize)), '--output_path', aligned,
                           '--database_path', db, '--ref_is_gps', '1', '--alignment_type', 'enu', '--alignment_max_error', '3' if gmode == 'rtk' else '15'],
                          os.path.join(ws, '3b_미터맞춤.log'))
            nreg_g = 0
            if rc2 == 0 and sparse_ok():
                r = subprocess.run([colmap, 'model_analyzer', '--path', aligned], capture_output=True, text=True,
                                   encoding='utf-8', errors='replace', creationflags=NO_WINDOW)
                m = re.search(r'Registered images:\s*(\d+)', r.stdout + r.stderr)
                nreg_g = int(m.group(1)) if m else 0
            log('카메라 풀기 (전역) %d초 · 등록 %d / %d장' % (time.time() - t, nreg_g, len(photos)), fp)
            if nreg_g >= 0.9 * len(photos):
                ok = True
            else:
                log('  전역으로 부족 → 한 장씩 풀기로 다시', fp)
                shutil.rmtree(os.path.join(ws, 'sparse'), ignore_errors=True); os.makedirs(os.path.join(ws, 'sparse'), exist_ok=True)
                t = time.time()
                ok = run(prior_cmd, os.path.join(ws, '3_카메라풀기.log')) == 0 and sparse_ok()
                log('카메라 풀기 (한 장씩) %d초%s' % (time.time() - t, '' if ok else ' · 실패'), fp)
            eta.finish('카메라 풀기')
            if ok:
                stages['done'].append('카메라 풀기'); save_stages()
    else:
        if ok and not ('카메라 풀기' in stages['done'] and sparse_ok()):     # 남은 옛 덩어리(sparse/N)가 섞이지 않게
            shutil.rmtree(os.path.join(ws, 'sparse'), ignore_errors=True); os.makedirs(os.path.join(ws, 'sparse'), exist_ok=True)
        ok = ok and step('카메라 풀기', prior_cmd, '3_카메라풀기.log', check=sparse_ok)
    models = sorted(glob.glob(os.path.join(ws, 'sparse', '*', 'images.bin')))
    if not ok or not models:
        log('카메라 풀기 실패 → 사진 겹침 · 위치 확인', fp); return 3
    model = os.path.dirname(max(models, key=os.path.getsize))       # 가장 큰 덩어리
    to_txt = lambda m_: subprocess.run([colmap, 'model_converter', '--input_path', m_, '--output_path', os.path.join(ws, 'sparse_txt'),   # noqa: E731
                                        '--output_type', 'TXT'], capture_output=True, creationflags=NO_WINDOW)
    to_txt(model)
    bad = []
    s, R, t, rms, nreg = model_to_ecef(ws, bad, 1.0 if gmode == 'rtk' else 10.0)      # 일반 GPS = 몇 m 튀는 것은 사진이 나쁜 게 아님 → 그대로 씀
    if bad:                                          # 엉뚱한 자리로 풀린 사진 → 위치 맞춤 · 정사 · 질감에서 뺌 (1216)
        log('  위치가 안 맞는 사진 %d장 뺌: %s' % (len(bad), ' · '.join('%s (%.1f m)' % b for b in bad[:6]) + (' …' if len(bad) > 6 else '')), fp)
        if '왜곡 펴기' not in stages['done']:          # 아직 점구름 전 = 모델에서도 지움 (이미 만든 것을 다시 쓸 때는 그대로 둠)
            lf, clean = os.path.join(ws, '뺀사진.txt'), os.path.join(ws, 'sparse_clean')
            with open(lf, 'w', encoding='utf-8') as f5:
                f5.write('\n'.join(b[0] for b in bad) + '\n')
            shutil.rmtree(clean, ignore_errors=True); os.makedirs(clean, exist_ok=True)
            if run([colmap, 'image_deleter', '--input_path', model, '--output_path', clean, '--image_names_path', lf],
                   os.path.join(ws, '3c_사진빼기.log')) == 0 and os.path.exists(os.path.join(clean, 'images.bin')):
                model = clean; to_txt(model)
        drop_images_txt(ws, [b[0] for b in bad])
    log('  등록 %d / %d장 · %s 와 어긋남 %.3f m · 배율 %.5f' % (nreg, len(photos), 'RTK' if gmode == 'rtk' else 'GPS', rms, s), fp)
    if len(bad) > 0.1 * len(photos) or rms > (1.0 if gmode == 'rtk' else 10.0):
        log('  ※ 위치 맞춤이 좋지 않음 → 길이 · 넓이 · 수량을 쓰기 전에 검사점으로 확인 (사진 겹침 · RTK 상태 보기)', fp)
    gps = None
    if gmode == 'gps':                               # 일반 드론 (JACK 1217): 높이 = 사내 지형에 대략 맞춤 (GCP 를 찍은 보정이 있으면 그대로)
        gps = {'mode': 'gps', 'std': [round(v, 2) for v in pstd], 'alt_rel': alt_is_relative(photos), 'dz': None, 'why': ''}
        if GCP_FIX:
            gps.update({k: GCP_FIX['auto'].get(k) for k in ('dz', 'src', 'spread')} if GCP_FIX.get('auto') else {})
        else:
            try:
                q = terrain_dz(ws, s, R, t, int(CRS.split(':')[1]))
            except Exception as ex:                  # noqa: BLE001 — 회사 망 밖 · DB 안 됨 → 알리고 그대로
                q = {'dz': None, 'why': str(ex)[:80]}
            if q['dz'] is not None and (gps['alt_rel'] or abs(q['dz']) > 5.0):
                fix = {'version': 1, 's': 1.0, 'rot_deg': 0.0, 't': [0.0, 0.0, q['dz']], 'crs': CRS, 'made': time.strftime('%Y-%m-%d %H:%M'), 'n': 0, 'rms0': None, 'rms1': None, 'auto': q}
                os.makedirs(os.path.join(out, 'data'), exist_ok=True)
                with open(os.path.join(out, 'data', 'gcp.json'), 'w', encoding='utf-8') as f6:
                    json.dump(fix, f6, ensure_ascii=False, indent=1)
                set_gcp(out); gps.update(dz=q['dz'], src=q['src'], spread=q['spread'])
                log('  높이 자동 맞춤 %+.1f m · %s · 칸 %d곳 · 퍼짐 %.1f m → 대략값 · 설계 전에 GCP 보정' % (q['dz'], q['src'], q['n'], q['spread']), fp)
            elif q['dz'] is not None:
                gps.update(near=q['dz'])
                log('  높이 = 사진 고도 그대로 (사내 지형과 %+.1f m) → 설계 전에 GCP 보정' % q['dz'], fp)
            else:
                gps['why'] = q['why']
                log('  ⚠ 높이를 맞추지 못함 (%s)%s → GCP 보정 전에는 EL 을 쓰지 말 것' % (q['why'], ' · 사진 고도 = 이륙 기준' if gps['alt_rel'] else ''), fp)
    ok = step('왜곡 펴기', [colmap, 'image_undistorter', '--image_path', a.photos, '--input_path', model, '--output_path', dense,
                            '--output_type', 'COLMAP', '--max_image_size', str(res_tex)], '4_왜곡펴기.log',
              check=lambda: has('dense', 'sparse'))
    # 결과물 고르기 (JACK 1125 밤: «할 때마다 모든 걸 다 만들면 느림 · 3D 를 많이 씀 → 매핑은 빠르게»)
    #   3D 만 = 점구름을 덜 촘촘하게(모양 · 질감은 그대로 선명한 사진) · 정사 · DSM · DTM · LAS 를 고르면 측량용 해상도
    #   나중에 더 고르면 사진 맞추기 · 카메라 · (있으면) 점구름 · 3D 는 그대로 쓰고 모자란 것만
    want_mesh = 'mesh' in outs_sel
    want_pts = bool({'dsm', 'dtm', 'las', 'contour'} & outs_sel)       # 정사만이면 가벼운 점구름 (색은 원본 사진 · 높이만 씀 · 1126)
    px_srv, px_mesh = DENSE_PX_SURVEY[a.quality], DENSE_PX_MESH[a.quality]
    if 'params' not in stages:                   # 1.0.14 까지 만든 프로젝트 = 측량용 점구름 · 지금 세모 한도
        stages['params'] = {'dense': px_srv, 'faces': TARGET_FACES[a.quality]} if '점구름' in stages['done'] else {}
    prm = stages['params']
    if prm.get('faces') not in (None, faces):     # 세모 한도(품질 · 축소 비율)가 바뀜 → 3D 면 · 질감만 다시
        drop_from('3D 면')
    cloud_ok = lambda: has('dense', 'scene_cpu.ply')                                       # noqa: E731
    srv_ok = lambda: has('dense', 'scene_srv.ply')                                         # noqa: E731
    reuse = lambda n, chk: n in stages['done'] and chk()                                   # noqa: E731
    dense_px = prm['dense'] if (reuse('점구름', cloud_ok) and prm.get('dense')) else (px_srv if want_pts else px_mesh)
    need_srv = want_pts and dense_px < px_srv     # 3D 만 만들었던 프로젝트에 정사 · DSM 등을 더할 때만
    eta.plan(skip=(set() if want_mesh else {'3D 면', '질감'}) | (set() if need_srv else {'측량 점구름'}) | (set() if 'gs' in outs_sel else {'가우시안'}),
             scale={'점구름': (dense_px / px_srv) ** 2, '가우시안': gs_w})
    log('  만들 것: %s · 점구름 %d px%s' % (' · '.join(OUTPUT_NAME[k] for k in OUTPUTS if k in outs_sel), dense_px,
                                            ' + 측량용 %d px' % px_srv if need_srv else ''), fp)

    def ensure_images():                         # 지난번 끝에서 지운 왜곡 편 사진만 다시 (뒤 단계는 안 지움)
        im = os.path.join(dense, 'images')
        if not (os.path.isdir(im) and os.listdir(im)):
            log('  왜곡 편 사진 다시 만들기', fp)
            rc = run([colmap, 'image_undistorter', '--image_path', a.photos, '--input_path', model, '--output_path', dense,
                      '--output_type', 'COLMAP', '--max_image_size', str(res_tex)], os.path.join(ws, '4b_왜곡펴기_다시.log'))
            if rc != 0 or not (os.path.isdir(im) and len(os.listdir(im)) >= nreg):   # 반만 찬 폴더를 다음에 통과시키지 않게
                shutil.rmtree(im, ignore_errors=True)
                log('  왜곡 편 사진 다시 만들기 실패 (4b_왜곡펴기_다시.log)', fp)
                return False
        return True

    def densify(name, px, outname, chk):
        lvl = max(0, int(round(math.log2(max(1.0, res_tex / px)))))
        res_args = ['--resolution-level', str(lvl), '--max-resolution', str(res_tex)]
        fuse_only = []
        if not reuse(name, chk):
            if not ensure_images():
                return False
            for f in glob.glob(os.path.join(dense, '*.dmap')):   # 다른 해상도 깊이 지도를 다시 읽지 않게
                os.remove(f)
            if a.cluster:                        # 함께 처리 (cluster.py · JACK 1126): 깊이 지도를 옆 PC 들과 나눠 만들고 여기서는 합치기만
                from .cluster import densify_shared
                eta.start(name + ' · 함께 처리')
                try:
                    shared = densify_shared(a.cluster, mvs, dense, res_args, log=lambda m: log(m, fp),
                                            progress=lambda f, lb: eta.inside(name, f, lb))
                except Exception as ex:          # noqa: BLE001 — 공유 폴더 · 도우미 문제로 매핑이 멈추지 않게
                    log('  함께 처리 실패 (%s) → 혼자' % ex, fp)
                    shared = False
                if shared:
                    fuse_only = ['--geometric-iters', '0']     # 깊이 지도가 다 있음 → 합치기만 (꼴 · 자리는 혼자 처리와 같음)
                else:
                    for f in glob.glob(os.path.join(dense, '*.dmap')):
                        os.remove(f)
        cmd = [os.path.join(mvs, 'DensifyPointCloud.exe'), 'scene.mvs', '-o', outname] + res_args + mvs_cuda_opt(mvs)
        good = step(name, cmd + fuse_only + ['-w', '.'], '5_%s.log' % name.replace(' ', ''), cwd=dense, check=chk)
        if not good and fuse_only:               # 모은 깊이 지도로 합치기가 안 됨 → 혼자 처음부터 (결과는 늘 나오게)
            log('  함께 처리 합치기 실패 → 혼자 다시', fp)
            for f in glob.glob(os.path.join(dense, '*.dmap')):
                os.remove(f)
            good = step(name, cmd + ['-w', '.'], '5_%s.log' % name.replace(' ', ''), cwd=dense, check=chk)
        return good

    if ok and not reuse('점구름 준비', lambda: has('dense', 'scene.mvs')):
        ok = ensure_images()
    ok = ok and step('점구름 준비', [os.path.join(mvs, 'InterfaceCOLMAP.exe'), '-i', '.', '-o', 'scene.mvs', '--image-folder', 'images', '-w', '.'],
                     '5a_넘기기.log', cwd=dense, check=lambda: has('dense', 'scene.mvs'))
    if ok and not reuse('점구름', cloud_ok):
        prm['dense'] = dense_px
    ok = ok and densify('점구름', dense_px, 'scene_cpu.mvs', cloud_ok)
    if ok and need_srv:
        ok = densify('측량 점구름', px_srv, 'scene_srv.mvs', srv_ok)
    tex_dirs = []
    tex_root = os.path.join(ws, 'tex_tiles'); tl_json = os.path.join(tex_root, 'tiles.json')

    def tex_list():                              # tiles.json = 조각 폴더 이름만 (결과 폴더를 옮겨도 · 1125 검토)
        try:
            L = [os.path.join(tex_root, os.path.basename(str(d).rstrip('/\\'))) for d in json.load(open(tl_json, encoding='utf-8'))]
            return L if L and all(tex_ply_exists(d) for d in L) else None
        except (OSError, ValueError):
            return None
    tex_ws = dense if TEX_PX[a.quality] == res_tex else os.path.join(ws, 'dense_tex')

    def ensure_tex_images():                     # 질감용 원본 크기 왜곡 편 사진 (dense_tex · 질감 단계마다 새로 · 끝에 지움)
        if tex_ws == dense:
            return ensure_images()
        shutil.rmtree(tex_ws, ignore_errors=True)
        im = os.path.join(tex_ws, 'images')
        rc = run([colmap, 'image_undistorter', '--image_path', a.photos, '--input_path', model, '--output_path', tex_ws,
                  '--output_type', 'COLMAP', '--max_image_size', str(TEX_PX[a.quality])], os.path.join(ws, '7a_질감사진.log'))
        if rc != 0 or not (os.path.isdir(im) and len(os.listdir(im)) >= nreg):
            shutil.rmtree(tex_ws, ignore_errors=True)
            log('  질감 사진 만들기 실패 (7a_질감사진.log)', fp)
            return False
        return True
    if ok and want_mesh:
        prm['faces'] = faces
        if not reuse('3D 면', lambda: has('dense', 'scene_cpu_mesh.ply')):   # 정사만 만든 뒤 3D 를 더할 때 (사진 머리말을 읽음)
            ok = ensure_images()
        md, mg = recon_dist(len(photos), dense_px)
        if md > 1.5 and not reuse('3D 면', lambda: has('dense', 'scene_cpu_mesh.ply')):
            log('  면 만들기 · 메모리에 맞춰 점 간격 %.1f 화소 (어림 %.0f GB · PC %.0f GB)' % (md, mg, _mem_status()[0] / GB), fp)
        ok = ok and step('3D 면', [os.path.join(mvs, 'ReconstructMesh.exe'), 'scene_cpu.mvs', '-o', 'scene_cpu_mesh.mvs'] + mvs_cuda_opt(mvs) +
                  (['--min-point-distance', '%.1f' % md] if md > 1.5 else []) + ['--target-face-num', str(faces), '-w', '.'], '6_면.log', cwd=dense,
                  check=lambda: has('dense', 'scene_cpu_mesh.ply'))
        # 질감 = 조각마다 (한 장이면 32768 폭까지 커져 그래픽 한도 16384 로 줄어 흐려짐 · 1125 394장)
        #   1126 Terra 견줌 (COLMAP 2640 px = 흐림 · 방지턱 끝 · 길 가장자리 깨짐): 원본 크기 사진 (TEX_PX) + OpenMVS TextureMesh
        #   (조각을 보는 사진만 · 가림 검사 · 겉도는 사진 빼기) + 조각 색 맞춤 · 그 조각만 안 되면 COLMAP mesh_texturer (그 앞 판)
        #   질감 방식 · 사진 폭이 다르면 (1.0.15 까지 만든 프로젝트 포함) 질감만 다시
        tex_sig = '%s-%d' % (TEX_METHOD, TEX_PX[a.quality])
        if ok and reuse('질감', tex_list) and prm.get('tex') == tex_sig:
            log('질감 · 지난번 것 씀', fp); eta.finish('질감', reused=True); tex_dirs = tex_list()
        elif ok:
            drop_from('질감'); save_stages()
            eta.start('질감'); t2 = time.time()
            shutil.rmtree(tex_root, ignore_errors=True); os.makedirs(tex_root, exist_ok=True)
            tiles = split_mesh_tiles(os.path.join(dense, 'scene_cpu_mesh.ply'), os.path.join(ws, 'mesh_tiles'))
            mvs_ok = ensure_tex_images()
            n_mvs = 0; t_lv = 0.0
            for k, (p, nf) in enumerate(tiles):
                if k:
                    eta.inside('질감', k / float(len(tiles)), STAGE_LABEL.get('질감', '질감'))   # 조각마다 막대 (JACK 1126)
                d = os.path.join(tex_root, 't%02d' % k); os.makedirs(d, exist_ok=True)
                err = texture_tile_mvs(colmap, mvs, ws, tex_ws, p, d, os.path.join(ws, '7_질감_t%02d' % k)) if mvs_ok else '질감 사진 없음'
                if not err:
                    try:
                        t_lv += level_mvs_tile(d)['sec']
                    except Exception as ex:           # noqa: BLE001 — 메모리 · 그림 읽기 · 형식
                        err = '색 맞춤 %s' % ex
                if err:
                    log('  조각 %d OpenMVS 질감 안 됨 (%s) → COLMAP 질감' % (k, err), fp)
                    shutil.rmtree(d, ignore_errors=True); os.makedirs(d, exist_ok=True)
                    if not ensure_images():
                        ok = False; break
                    rc = run([colmap, 'mesh_texturer', '--workspace_path', dense, '--input_path', p, '--output_path', d], os.path.join(ws, '7_질감_t%02d.log' % k))
                    if rc != 0 or not os.path.exists(os.path.join(d, 'mesh.ply')):
                        ok = False; log('  조각 %d 질감 실패 (7_질감_t%02d.log)' % (k, k), fp); break
                else:
                    n_mvs += 1
                tex_dirs.append(d)
            if tex_ws != dense and not a.keep_work:   # 원본 크기 사진은 질감에만 씀 (394장 ≈ 5 GB) → 바로 지움
                shutil.rmtree(tex_ws, ignore_errors=True)
            if ok:
                json.dump([os.path.basename(d) for d in tex_dirs], open(tl_json, 'w', encoding='utf-8'))
                stages['done'].append('질감'); prm['tex'] = tex_sig
            save_stages()
            log('질감 %d초 · 조각 %d개 (OpenMVS %d · 사진 %d px · 색 맞춤 %d초)' % (time.time() - t2, len(tex_dirs), n_mvs, TEX_PX[a.quality], t_lv), fp)
            eta.finish('질감')
    save_stages()
    if not ok:
        log('매핑 실패 → 위 «엔진 기록» 줄 · 결과 폴더의 매핑_기록.txt 확인', fp); return 4
    eta.start('결과물')
    t1 = time.time()
    outs = os.path.join(out, '결과물'); os.makedirs(outs, exist_ok=True)
    data_dir = os.path.join(out, 'data'); os.makedirs(data_dir, exist_ok=True)
    try:
        P_old = _read_js(os.path.join(data_dir, 'mapping.js'), 'RV_MAPPING')
    except (OSError, ValueError, IndexError):
        P_old = {}
    # 옛 결과물이 지금 모델 · 좌표계와 다르면 지움 (검사점 보고서 · 정보는 둠) — 처음부터 다시 · 그 판이 결과물 전에 끊김
    #   (stages 의 stale_outputs) · 좌표계를 바꿈 (원점 · 관로 좌표도 옛 좌표계 → 관로는 다시 넣기) — 1125 검토
    crs_changed = P_old.get('crs') not in (None, CRS)
    gs_prev = os.path.exists(os.path.join(data_dir, 'gs', 'gs.json'))     # 가우시안을 안 골라도 잘라내기 · 좌표계가 바뀌면 지난 학습으로 다시 바꿈
    if fresh or stages.get('stale_outputs') or crs_changed:
        for f in glob.glob(os.path.join(outs, '*')):
            if os.path.basename(f).startswith(('정사영상', 'DSM', 'DTM', '지표면_', '점구름', MESH_X + '.', '가우시안')):
                os.remove(f)
        shutil.rmtree(os.path.join(data_dir, 'gs'), ignore_errors=True)
        shutil.rmtree(os.path.join(outs, MESH_X + '_tex'), ignore_errors=True)
        for f in ('mesh.json', 'mesh.bin', 'tex.jpg', '지면.tif', '지면.tfw', '지면.prj', '미리보기.png') + (('pipes.js', 'pipes_orig.js', 'obstacles.js') if crs_changed else ()) + ('dem.js',):
            if os.path.exists(os.path.join(data_dir, f)):
                os.remove(os.path.join(data_dir, f))
        shutil.rmtree(os.path.join(data_dir, 'tiles'), ignore_errors=True)
        if crs_changed:
            log('  좌표계 %s → %s · 옛 결과물 · 관로 지움 (관로는 다시 넣기)' % (P_old.get('crs'), CRS), fp)
            for nm in ('nonground', 'crop'):                 # 옛 좌표의 땅 아님 · 잘라내기는 옆으로 (엉뚱한 자리에 그려지지 않게 · 1126 검토)
                q = os.path.join(data_dir, nm + '.json')     #   파일에 좌표계가 적혀 있고 지금 것과 같으면 그대로 (매핑 화면이 새 좌표계로 쓴 범위)
                try:
                    same = json.load(open(q, encoding='utf-8')).get('crs') == CRS
                except (OSError, ValueError, AttributeError):
                    same = False
                if os.path.exists(q) and not same:
                    os.replace(q, os.path.join(data_dir, nm + '_옛좌표계.json'))
        P_old = {k: v for k, v in P_old.items() if k == 'cover' and not crs_changed}
    use_srv = need_srv or reuse('측량 점구름', srv_ok)     # 측량용 점구름이 있으면 늘 그것으로 (지면 · 미리보기도)
    xyz, rgb = read_openmvs_ply(os.path.join(dense, 'scene_srv.ply' if use_srv else 'scene_cpu.ply'))
    E, N, H = to_5186_h(s * (xyz.astype(np.float64) @ R.T) + t)
    good = np.isfinite(E) & np.isfinite(H)
    E, N, H, rgb = E[good], N[good], H[good], rgb[good]
    crop = read_crop(out)                            # 잘라내기 (data/crop.json · 결과물 다듬기 · JACK 1126)
    if crop:
        k = crop_points(E, N, crop)
        if k.sum() < 1000:                           # 범위 밖 · 너무 작음 → 파일을 쓰기 전에 멈추고 잘라내기를 치움 (다음 다듬기가 계속 실패하지 않게)
            bad = os.path.join(data_dir, 'crop.json')
            if os.path.exists(bad):
                os.replace(bad, os.path.join(data_dir, 'crop_못씀.json'))
            log('잘라내기 멈춤: 그린 안쪽에 자료가 없음 (점 %d) → 결과물 범위 안에 다시 그리기' % int(k.sum()), fp); return 5
        E, N, H, rgb = E[k], N[k], H[k], rgb[k]
        log('  잘라내기 다각형 %d점 · 점 %d 남김' % (len(crop), len(E)), fp)
    origin = P_old.get('origin') or [round(float(np.median(E)), 1), round(float(np.median(N)), 1), round(float(np.percentile(H, 5)), 1)]
    npt = ntri = None
    ortho_meta = None
    if 'ortho' in outs_sel or 'dsm' in outs_sel:
        dsm, filled, x0, y1 = ortho_dsm(E, N, H, rgb, outs, cell, write_ortho=False, write_dsm=False)
        if crop:                                     # 이웃 메움이 경계 밖으로 번지지 않게
            filled &= crop_grid(crop, x0, y1, cell, filled.shape)
        if 'dsm' in outs_sel:
            write_raster(outs, 'DSM', dsm, filled, x0, y1, cell)
        if 'ortho' in outs_sel:
            # 정사 = 원본 사진 재투영 (JACK 1126 «탁함 · Terra 는 확대해도 깨끗» · ortho.py) · 안 되면 옛 점구름 색 정사
            try:
                from .ortho import true_ortho
                oi = true_ortho(ws, a.photos, s, R, t, dsm, filled, x0, y1, cell, outs, a.quality, to_enh=to_5186_h, world=_world,
                                fill=fill_pull_push if a.ortho_fill else None, cell_out=a.cell,
                                res_mul=ORTHO_RES_MUL.get(a.ortho_res, 0.0), log=lambda m: log(m, fp))
                ortho_meta = {'method': 'photo', 'cell': oi['cell'], 'gsd': round(oi['gsd'], 4), 'res': a.ortho_res,
                              'fill': bool(a.ortho_fill), 'holes': int(oi.get('holes') or 0)}
                log('  정사영상 원본 사진 재투영 · 칸 %.1f cm · 사진 GSD %.1f cm · %d×%d · 사진 %d / %d장 · 빈칸 %.1f%% · %d초' % (
                    100 * oi['cell'], 100 * oi['gsd'], oi['size'][0], oi['size'][1], oi['used'], oi['photos'], 100 * oi['empty'], oi['sec']), fp)
            except Exception as ex:                  # noqa: BLE001 — 사진 폴더 없음 · 메모리 등
                log('  정사영상 원본 사진 재투영 실패 (%s) → 점구름 색 정사' % ex, fp)
                ortho_dsm(E, N, H, rgb, outs, cell, write_ortho=True, write_dsm=False)
                ortho_meta = {'method': 'points', 'cell': cell, 'why': str(ex)[:200]}
        if 'dsm' in outs_sel:
            npt, ntri = landxml_from_dsm(dsm, filled, x0, y1, cell, outs, step_m=a.tin_step)   # 포인트의 그리드 및 TIN · 샘플 거리
        del dsm, filled
    # 땅 높이 (관로 넣기 · 늘 만듦 · 0.25 m 로 가벼움) + 미리보기 그림 (처음 화면 썸네일 · 3D 없을 때 보기)
    gc = max(cell, 0.25)
    gz, gf, gx0, gy1 = ortho_dsm(E, N, H, rgb, data_dir, gc, write_ortho=False, write_dsm=False,
                                 preview=os.path.join(data_dir, '미리보기.png'))
    if crop:
        gf &= crop_grid(crop, gx0, gy1, gc, gf.shape)
    write_raster(data_dir, '지면', gz, gf, gx0, gy1, gc)
    dtm_info = None
    ground_cls = None
    n_ct = None
    dcell = a.dem_cell                               # DEM «크기(스케일)» (기본 0.5 m = 1.0.17 까지)
    # LAS 지면 포인트 분류: 1 = DEM 을 안 골라도 안에서 DTM 을 셈 · auto = DTM 을 만들 때만 (1.0.17 까지)
    las_cls = 'las' in outs_sel and (a.las_classify == '1' or (a.las_classify == 'auto' and 'dtm' in outs_sel))
    if 'dtm' in outs_sel or 'contour' in outs_sel or las_cls:
        # DTM (땅만 · 설계서 6.1) — 메운 곳(건물 · 비닐하우스 · 숲 밑)은 DTM_땅칸.tif 에 0 으로 따로 표시 · 등고선도 이 땅으로
        ngp = read_nonground(out)
        dtm, ground, cover, dx0, dy1 = dtm_from_points(E, N, H, cell=dcell, exclude=ngp)
        if ngp:
            log('  땅 아님 다각형 %d개 → 그 안은 둘레 땅으로 메움' % len(ngp), fp)
        if crop:
            cover &= crop_grid(crop, dx0, dy1, dcell, cover.shape)
        if 'contour' in outs_sel:                    # 등고선 DXF (주곡선 a.contour · 계곡선 5배 · 기준면 · 주석 · 정리 · JACK 1126)
            n_ct = write_contour_dxf(os.path.join(outs, '등고선.dxf'), dtm, cover, dx0, dy1, dcell,
                                     minor=a.contour, major=a.contour * 5, base=a.contour_base, label_m=a.contour_label,
                                     clean=bool(a.contour_clean), log=lambda m: log(m, fp))
            if not sum(n_ct) and os.path.exists(os.path.join(outs, '등고선.dxf')):
                os.remove(os.path.join(outs, '등고선.dxf'))    # 땅 칸이 없어 한 줄도 없음 → 잘리기 전 옛 파일이 남지 않게
            log('  등고선 DXF 주곡선 %g m · 계곡선 %g m · 기준면 %g m · 선 %d + %d' % (a.contour, a.contour * 5, a.contour_base, n_ct[0], n_ct[1]), fp)
    if 'dtm' in outs_sel:
        write_raster(outs, 'DTM', dtm, cover, dx0, dy1, dcell)
        from PIL import Image
        Image.fromarray(np.where(cover, ground.astype(np.uint8), 255).astype(np.uint8), 'L').save(os.path.join(outs, 'DTM_땅칸.tif'))
        _world(outs, 'DTM_땅칸', dx0, dy1, dcell)
        nptd, ntrid = landxml_from_dsm(dtm, cover, dx0, dy1, dcell, outs, step_m=1.0, name='DTM')
        ground_frac = float(ground.sum() / max(1, cover.sum()))
        sk = max(1, int(round(2.0 / dcell)))         # 사내 DEM 견줌 표본 = 약 2 m 마다
        rr, cc = np.nonzero(ground[::sk, ::sk] & cover[::sk, ::sk]); rr *= sk; cc *= sk
        dem_cmp = compare_company_dem(dx0 + (cc + 0.5) * dcell, dy1 - (rr + 0.5) * dcell, dtm[rr, cc], log=lambda m: log(m, fp)) if len(rr) else None
        log('  DTM %g m · 땅으로 잰 칸 %.0f%%%s' % (dcell, 100 * ground_frac, (' · 사내 DEM 과 가운데값 %.2f m (사분위 %.2f ~ %.2f)' % dem_cmp[:3]) if dem_cmp else ''), fp)
        dtm_info = (nptd, ntrid, ground_frac, dem_cmp)
    if las_cls:                                      # 점구름 분류: 땅으로 잰 칸에서 DTM 과 0.3 m 안 = 땅(2)
        r = np.clip(((dy1 - N) / dcell).astype(np.int64), 0, dtm.shape[0] - 1)
        c = np.clip(((E - dx0) / dcell).astype(np.int64), 0, dtm.shape[1] - 1)
        ground_cls = ground[r, c] & (np.abs(H - dtm[r, c]) < 0.3)
    if 'las' in outs_sel:
        st = {100: 1, 50: 2, 25: 4, 10: 10}[a.las_density]    # 밀도 = 고르게 솎음 (점 차례 = 깊이 지도 차례라 자리가 고루 섞임)
        gl = ground_cls[::st] if ground_cls is not None else None
        write_las(os.path.join(outs, '점구름.las'), E[::st], N[::st], H[::st], rgb[::st], gl)
        log('  점구름 LAS %d점%s%s' % (len(E[::st]), ' · 밀도 %d%%' % a.las_density if st > 1 else '',
                                     ' · 땅 분류 %.0f%%' % (100 * gl.mean()) if gl is not None and len(gl) else ''), fp)
    meta = None
    mesh_x = None
    if want_mesh:
        meta = tiles_to_web(tex_dirs, s, R, t, data_dir, max_tex=MAX_TEX, origin=origin, crop=crop)
        t4 = time.time()                             # 3D 파일 형식 (PLY · OBJ · 결과물 좌표) — 안 고르면 옛 내보내기를 지움
        try:
            mesh_x = export_mesh(tex_dirs, s, R, t, outs, mesh_fmt, crop=crop)
        except Exception as ex:                      # noqa: BLE001 — 파일을 잡은 프로그램 · 디스크 → 다른 결과물은 그대로 (1126 검토)
            mesh_x = None
            log('  3D 내보내기(PLY · OBJ) 실패 (%s) → 다른 결과물은 그대로 · 잡고 있는 프로그램을 닫고 다듬기로 다시' % str(ex)[:200], fp)
        if mesh_x:
            log('  3D 내보내기 %s · 세모 %d · 질감 %d장 · %.0f초' % (' · '.join(mesh_x['files']), mesh_x['faces'], mesh_x['tex'], time.time() - t4), fp)
    elif os.path.exists(os.path.join(data_dir, 'mesh.json')):   # 지난번에 만든 3D 는 그대로 둠
        try:
            meta = json.load(open(os.path.join(data_dir, 'mesh.json'), encoding='utf-8'))
        except (OSError, ValueError):
            meta = None
    gs_info = None
    if 'gs' in outs_sel or gs_prev:                  # 가우시안 스플래팅 (gsplat.py · Brush · JACK 1126) — 실패해도 다른 결과물은 그대로
        eta.start('가우시안')
        try:
            gs_info = gsplat.make(ws, out, s, R, t, meta['origin'] if meta else origin, quality=a.gs_quality, crop=crop, crs=CRS,
                                  to_enh=to_5186_h, crop_fn=crop_points, ensure_images=ensure_images, res_cap=res_tex,
                                  do_train='gs' in outs_sel, dom=bool(a.gs_dom), dom_cell=max(cell, 0.05), log=lambda m: log(m, fp),
                                  progress=lambda f, lb: eta.inside('가우시안', f, lb), fix=GCP_FIX)
        except Exception as ex:                      # noqa: BLE001 — 그래픽카드 · 엔진 내려받기 · 메모리
            log('  가우시안 스플래팅 실패 (%s) → 다른 결과물은 그대로' % str(ex)[:300], fp)
            try:                                     # 잘라내기 전 · 옛 가우시안이 지금 것처럼 남지 않게 (1126 검토)
                gsplat._drop_outputs(outs, os.path.join(data_dir, 'gs'))
            except Exception:                        # noqa: BLE001
                pass
        eta.finish('가우시안')
    have = {'mesh': bool(meta and meta.get('tris')), 'ortho': os.path.exists(os.path.join(outs, '정사영상.tif')),
            'dsm': os.path.exists(os.path.join(outs, 'DSM.tif')), 'dtm': os.path.exists(os.path.join(outs, 'DTM.tif')),
            'las': os.path.exists(os.path.join(outs, '점구름.las')), 'contour': os.path.exists(os.path.join(outs, '등고선.dxf')),
            'gs': os.path.exists(os.path.join(outs, '가우시안.ply')) and os.path.exists(os.path.join(data_dir, 'gs', 'gs.json'))}
    proj = {'version': 1, 'kind': 'mapping', 'title': a.title or P_old.get('title') or Path(out).name, 'crs': CRS, 'height': 'EGM2008',
            'origin': meta['origin'] if meta else origin, 'quality': a.quality, 'photos': len(photos), 'registered': nreg,
            'rtk_rms': round(rms, 3), 'cell': cell, 'bbox': [float(E.min()), float(N.min()), float(E.max()), float(N.max())],
            'outputs': [k for k in OUTPUTS if have[k]], 'dense_px': dense_px, 'made': time.strftime('%Y-%m-%d %H:%M')}
    for k in ('cover',):                         # 관로 넣기에서 정한 값은 남김
        if k in P_old:
            proj[k] = P_old[k]
    if crop:
        proj['crop'] = crop
    if GCP_FIX:                                  # GCP 보정 요약 (보기 화면 · data/gcp.json)
        proj['gcp'] = {k: GCP_FIX.get(k) for k in ('n', 'rms0', 'rms1', 'made')}
    if gps:                                      # 일반 드론 = 보기 화면에 «위치 · 높이 보정 필요» (GCP 를 찍으면 사라짐)
        proj['gps'] = gps
    if have['contour']:
        proj['contour'] = ({'minor': a.contour, 'major': a.contour * 5, 'base': a.contour_base, 'label': a.contour_label,
                            'clean': bool(a.contour_clean)} if 'contour' in outs_sel else P_old.get('contour'))
    if have['dtm']:                              # DEM 칸 (이번에 안 만들었으면 지난번 것) · 아래도 같음 (정보.txt)
        proj['dem_cell'] = dcell if 'dtm' in outs_sel else P_old.get('dem_cell', DTM_CELL)
    if have['dsm']:
        proj['tin_step'] = a.tin_step if 'dsm' in outs_sel else P_old.get('tin_step', 1.0)
    if have['las']:
        proj['las'] = ({'density': a.las_density, 'classify': ground_cls is not None} if 'las' in outs_sel
                       else P_old.get('las', {'density': 100, 'classify': None}))
    if have['mesh']:
        proj['mesh_x'] = (mesh_x['files'] if mesh_x else []) if want_mesh else P_old.get('mesh_x', [])
        proj['mesh_ratio'] = a.mesh_ratio if want_mesh else P_old.get('mesh_ratio', 100.0)
    if have['ortho'] and (ortho_meta or P_old.get('ortho')):     # 정사 방식 · 칸 (정보.txt) — 이번에 안 만들었으면 지난번 것
        proj['ortho'] = ortho_meta or P_old['ortho']
    if have['gs'] and (gs_info or P_old.get('gs')):              # 가우시안 품질 · 개수 (보기 화면 · 정보.txt)
        proj['gs'] = ({k: gs_info[k] for k in ('count', 'web', 'quality', 'steps', 'res', 'dom') if k in gs_info} if gs_info else P_old['gs'])
    with open(os.path.join(data_dir, 'mapping.js'), 'w', encoding='utf-8') as f3:
        f3.write('window.RV_MAPPING = ' + json.dumps(proj, ensure_ascii=False, indent=1) + ';\n')
    stages.pop('stale_outputs', None); save_stages()
    t3 = time.time(); nd = write_dem_js(out, log=lambda m: log(m, fp))   # 관로 땅 높이 (보기 화면 · 1126)
    log('  땅 높이 dem.js %d칸 · %.0f초' % (nd, time.time() - t3), fp)
    write_info(outs, proj, photos, a, cam, rms, s, npt, ntri, colmap, mvs, dtm_info=dtm_info,
               tiles=len(meta['tiles']) if meta and 'tiles' in meta else 0, px=(dense_px, px_srv if need_srv else 0))
    log('결과물 %d초 · 이번에 %s%s' % (time.time() - t1, ' · '.join(OUTPUT_NAME[k] for k in OUTPUTS if k in outs_sel),
                                      (' · 3D 세모 %d' % meta['tris']) if (meta and want_mesh) else ''), fp)
    eta.finish('결과물')
    if not a.keep_work:                              # 무거운 중간 자료 지우기 (점 깊이 · 왜곡 편 사진 · 점구름)
        for p in glob.glob(os.path.join(dense, '*.dmap')):
            os.remove(p)
        shutil.rmtree(os.path.join(dense, 'images'), ignore_errors=True)
        shutil.rmtree(os.path.join(dense, 'stereo'), ignore_errors=True)
    copy_viewer(out)
    if a.drop_work and not a.keep_work:              # 매핑 화면 «중간 파일 보관» 꺼짐 (JACK 1214)
        gb = sum(os.path.getsize(os.path.join(r, f)) for r, _, fs in os.walk(ws) for f in fs) / 1e9
        shutil.rmtree(ws, ignore_errors=True)
        log('  중간 파일 삭제 %.1f GB (보관 꺼짐) · 결과물 다듬기 · 원본 사진 보기는 다시 매핑해야 됨' % gb, fp)
    log('끝 · %d초 · %s' % (time.time() - T0, out), fp)
    print('@진행 100 0 끝', flush=True)
    return 0


def _openmvs_ver(dense):
    """OpenMVS 는 판을 화면이 아니라 실행 폴더의 *.log 첫 줄에 씀."""
    for f in sorted(glob.glob(os.path.join(dense, 'DensifyPointCloud-*.log')), key=os.path.getmtime, reverse=True)[:1]:
        m = re.search(r'OpenMVS x64 v[\d.]+', open(f, encoding='utf-8', errors='replace').read(400))
        if m:
            return m.group(0)
    return 'OpenMVS ?'


def write_info(outs, proj, photos, a, cam, rms, scale, npt, ntri, colmap, mvs, dtm_info=None, tiles=0, px=(0, 0)):
    """결과물/정보.txt — 좌표계 · 수직 기준 · 지오이드 · 엔진 판 · 처리 옵션 · 정확도 (설계서 6.5 · 10.3: 산출물마다 기준을 남김)."""
    def ver(cmd):
        try:
            r = subprocess.run(cmd, capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=30, creationflags=NO_WINDOW)
            m = re.search(r'(COLMAP [\d.]+|OpenMVS x64 v[\d.]+)', r.stdout + r.stderr)
            return m.group(1) if m else '?'
        except Exception:
            return '?'
    rtk = sum(p['rtk'] == 50 for p in photos); gps = proj.get('gps'); gname = 'GPS' if gps else 'RTK'
    lines = [
        '3D 매핑 결과물 정보 · %s' % proj['made'],
        '',
        '[좌표]',
        '수평: %s %s (정사영상 · DSM · DTM 의 .prj · .tfw · 지표면 LandXML 도 같은 좌표)' % (CRS, CRS_CHOICES.get(CRS, '')),
        '수직: 표고 = 타원체고 − 지오이드 (EGM2008 · PROJ). KNGeoid18(국토지리정보원) 과는 이 지역에서 보통 0.1~0.3 m 다를 수 있음',
        '원점(3D 보기 자료): E %.1f · N %.1f · H %.1f' % tuple(proj['origin']),
        '범위: E %.1f ~ %.1f · N %.1f ~ %.1f' % (proj['bbox'][0], proj['bbox'][2], proj['bbox'][1], proj['bbox'][3]),
        '',
        '[정확도]',
        '사진 %d장 중 등록 %d장 · RTK 고정해 %d장' % (proj['photos'], proj['registered'], rtk),
        '카메라 위치 ↔ %s 위치 어긋남 RMS %.3f m · 배율 %.5f (%s)' % (
            gname, rms, scale, '%s 로 맞춘 뒤 아래 GCP 보정' % gname if GCP_FIX and GCP_FIX.get('n') else 'GCP 없이 %s 로만 맞춤 · 검사점 검증은 따로 해야 함' % gname),
    ] + (['⚠ 일반 GPS 드론 사진 → 위치 · 높이가 몇 m 틀릴 수 있음 · 설계 전에 GCP 보정'] if gps and not (GCP_FIX or {}).get('n') else []) + ([gcp_text(GCP_FIX)] if GCP_FIX else []) + [
        '',
        '[결과물] (%s)' % ' · '.join(OUTPUT_NAME[k] for k in proj.get('outputs', [])),
    ]
    ex = lambda f: os.path.exists(os.path.join(outs, f))      # noqa: E731
    if ex('정사영상.tif'):
        om = proj.get('ortho') or {}
        if om.get('method') == 'photo':
            lines.append('정사영상.tif  RGBA · 원본 사진 재투영 (칸마다 가장 수직인 사진 · 가림 검사) · %.1f cm 격자 · 사진 GSD %.1f cm · 투명 = 자료 없음'
                         % (100 * om['cell'], 100 * om['gsd']))
            if 'res' in om:
                lines.append('              해상도 %s · 지능형 홀 채우기 %s%s' % (
                    ORTHO_RES_NAME.get(om['res'], om['res']), '켬' if om.get('fill') else '끔',
                    ' (안쪽 빈칸 %d곳 메움)' % om['holes'] if om.get('fill') and om.get('holes') else ''))
        else:
            lines.append('정사영상.tif  RGBA · 점구름 색 · %.2f m 격자 · 투명 = 자료 없음%s' % (
                om.get('cell', proj['cell']), ' (원본 사진 재투영 실패: %s)' % om['why'] if om.get('why') else ''))
    if ex('DSM.tif'):
        lines.append('DSM.tif       표고(m) float32 · %.2f m 격자 · -9999 = 자료 없음 · 건물 · 나무 포함한 표면 모델 (DTM 아님)' % proj['cell'])
    if ex('지표면_DSM.xml'):
        lines.append('지표면_DSM.xml  LandXML 세모 지표면 (DSM %g m 솎음 = 샘플 거리%s) — Civil 3D 지표면 가져오기용 · 표면 모델'
                     % (proj.get('tin_step', 1.0), ' · 점 %d · 세모 %d' % (npt, ntri) if npt else ''))
    if ex('DTM.tif'):
        dc = proj.get('dem_cell', DTM_CELL)
        lines.append('DTM.tif       표고(m) float32 · %g m 격자%s · 땅만 (점진형 형태학 필터 · 건물 · 비닐하우스 · 나무 뺌)%s'
                     % (dc, {0.25: ' (1:500)', 0.5: ' (1:1000)', 1.0: ' (1:2500)', 2.0: ' (1:5000)'}.get(float(dc), ''),
                        ' · 땅으로 잰 칸 %.0f %%' % (100 * dtm_info[2]) if dtm_info else ''))
        lines.append('DTM_땅칸.tif  1 = 땅으로 잰 칸 · 0 = 메운 칸(건물 밑 · 숲 밑 등 — 낮은 신뢰) · 255 = 자료 없음')
    if ex('지표면_DTM.xml'):
        lines.append('지표면_DTM.xml  LandXML 세모 지표면 (DTM 1 m%s) — Civil 3D 원지반용' % (' · 점 %d · 세모 %d' % dtm_info[:2] if dtm_info else ''))
    if dtm_info and dtm_info[3]:
        lines.append('DTM ↔ 사내 수치지도 DEM(5 m 등고선): 가운데값 %.2f m · 사분위 %.2f ~ %.2f m (땅 칸 %d곳 · DEM 이 거칠어 참고용)' % dtm_info[3])
    if ex('등고선.dxf'):
        ct = proj.get('contour') or {}
        lines.append('등고선.dxf    DXF R12 · 땅(DTM) 기준 · 주곡선 %s m (등고선_주곡선) · 계곡선 %s m (등고선_계곡선 · 표고 글 등고선_표고) · 폴리선 높이값 = 표고'
                     % (ct.get('minor', '?'), ct.get('major', '?')))
        lab = ct.get('label', -1)
        lines.append('              고도 기준면 %g m · 표고 글 %s · 잘못된 등고선 제거 %s' % (
            ct.get('base', 0.0), '계곡선 가운데' if lab is None or lab < 0 else ('없음' if lab == 0 else '%g m 마다' % lab),
            '켬' if ct.get('clean') else '끔'))
    if proj.get('crop'):
        lines.append('잘라내기: 다각형 %d점 안만 (data/crop.json · 결과물 다듬기에서 바꾸거나 없앰)' % len(proj['crop']))
    if ex('점구름.las'):
        lc = proj.get('las') or {}
        lines.append('점구름.las    LAS 1.2 · 위치 + 색 · 1 mm 단위 · 밀도 %d %% · %s · 좌표 %s + EGM2008' % (
            lc.get('density', 100), '분류 2 = 땅 · 1 = 그 밖 (DTM 으로 지면 포인트 분류)' if lc.get('classify') else '분류 안 함 (0)', CRS))
    if ex('가우시안.ply'):
        g = proj.get('gs') or {}
        lines.append('가우시안.ply  3D 가우시안 스플래팅 · 표준 3DGS PLY (SH 3차) · %s개 · 품질 %s (%s걸음 · 사진 %s px · Brush) · 좌표 %s + EGM2008 · '
                     'float 이라 원점을 뺌: E = x + %.1f · N = y + %.1f · H = z (머리말 comment 에도) — SuperSplat 등 보기 프로그램' % (
                         format(g.get('count', 0), ','), {'low': '낮음', 'normal': '보통', 'high': '높음', 'ultra': '매우 높음'}.get(g.get('quality'), '?'),
                         g.get('steps', '?'), g.get('res', '?'), CRS, proj['origin'][0], proj['origin'][1]))
    if ex('가우시안_정사.tif'):
        lines.append('가우시안_정사.tif  가우시안을 위에서 본 정사영상 (RGBA · .tfw · .prj) — 측량용은 정사영상.tif (원본 사진 재투영)')
    if tiles:
        lines.append('3D 보기: 조각 %d개 (조각마다 질감 · 보기 전용으로 세모를 줄임 — 측량 계산은 위 래스터 · 지표면)' % tiles)
    for f in proj.get('mesh_x') or []:
        if f.endswith('.ply') and ex(f):
            lines.append('%s  질감 3D 한 덩어리 · 이진 PLY (꼭짓점 double · 세모마다 질감 좌표 · %s_tex 그림) · 좌표 %s + EGM2008 (원점 안 뺌) — MeshLab · CloudCompare' % (f, MESH_X, CRS))
        elif f.endswith('.obj') and ex(f):
            lines.append('%s  질감 3D 한 덩어리 · OBJ + %s.mtl (%s_tex 그림) · 좌표 %s + EGM2008 (원점 안 뺌) — Blender · 3ds Max · Civil 3D/InfraWorks' % (f, MESH_X, MESH_X, CRS))
    lines += [
        '',
        '[처리]',
        '점구름 깊이 지도 %d px%s (3D 만이면 한 단계 덜 촘촘 · 정사 · DSM · DTM · LAS 는 측량용)' % (
            px[0], ' · 측량용 %d px 따로' % px[1] if px[1] else ''),
        '품질 %s · 질감 사진 %d px · 특징점 사진 %d px (특징 포인트 밀도 %s) · 카메라 %s %s %d×%d · 처음 내부표정 %s' % (
            QUALITY_NAME[a.quality], QUALITY[a.quality][0], int(round(QUALITY[a.quality][1] * FEAT_MUL[a.feat])), FEAT_NAME[a.feat],
            photos[0].get('model') or '?', photos[0].get('src') or '?', photos[0].get('w', 0), photos[0].get('h', 0), cam or 'EXIF'),
        '3D 세모 한도 %d (모델 축소 비율 %g %%)' % (max(20000, int(TARGET_FACES[a.quality] * proj.get('mesh_ratio', 100.0) / 100.0)),
                                                proj.get('mesh_ratio', 100.0)),
        '엔진: %s · %s (점구름 · 면) · 차례 판 %s' % (ver([colmap, '--version']), _openmvs_ver(os.path.join(os.path.dirname(outs), 'work', 'dense')), PIPELINE_VERSION),
        '사진 폴더: %s' % getattr(a, 'photos_src', os.path.abspath(a.photos)),
    ]
    with open(os.path.join(outs, '정보.txt'), 'w', encoding='utf-8') as fp:
        fp.write('\n'.join(lines) + '\n')


def write_basemap_js(out):
    """위성지도 키를 결과 폴더에 (data/basemap.js) — 웹으로 올린 3D 매핑 화면의 작은 지도도 위성으로 (JACK 1209 · 360 의 project.basemap 과 같음).
    키가 없으면 안 만듦 (있던 파일은 그대로) · 키는 기록에 안 찍음."""
    try:
        from .keys import vworld_key
        k = vworld_key()[0]
        if not k:
            return False
        p = os.path.join(out, 'data', 'basemap.js')
        txt = 'window.RV_BASEMAP = %s;\n' % json.dumps({'type': 'vworld', 'key': k})
        try:
            if open(p, encoding='utf-8').read() == txt:
                return True
        except OSError:
            pass
        os.makedirs(os.path.dirname(p), exist_ok=True)
        with open(p, 'w', encoding='utf-8') as f:
            f.write(txt)
        return True
    except Exception:                                    # noqa: BLE001
        return False


def copy_viewer(out):
    """3D 보기 화면 (viewer/map3d.html → index.html · map3d.js) 을 결과 폴더에."""
    write_basemap_js(out)
    base = Path(getattr(sys, '_MEIPASS', '')) / 'viewer' if getattr(sys, 'frozen', False) else Path(__file__).resolve().parent.parent / 'viewer'
    os.makedirs(os.path.join(out, 'viewer'), exist_ok=True)
    shutil.copy2(base / 'map3d.html', os.path.join(out, 'index.html'))
    shutil.copy2(base / 'map3d.js', os.path.join(out, 'viewer', 'map3d.js'))
    if (base / 'open3d.cmd').exists():               # 프로그램 없는 PC 에서 폴더째 받아 여는 파일 (index.html 을 브라우저로 바로 열면 자료 읽기가 막힘 · 1209)
        shutil.copy2(base / 'open3d.cmd', os.path.join(out, '3D_보기.cmd'))
    if (base / 'river.js').exists():                 # 하천 추진 · 횡단 (JACK 1126 · 없으면 그 카테고리만 숨음)
        shutil.copy2(base / 'river.js', os.path.join(out, 'viewer', 'river.js'))
    if (base / 'cost.js').exists():                  # 개략공사비 셈 (JACK 1127 · 없으면 수량만)
        shutil.copy2(base / 'cost.js', os.path.join(out, 'viewer', 'cost.js'))
    if (base / 'road.js').exists():                  # 부지정지 안 도로 작성 셈 (JACK 1214 · 없으면 도로 단추만 숨음)
        shutil.copy2(base / 'road.js', os.path.join(out, 'viewer', 'road.js'))
    for fn in ('gd_color.jpg', 'gd_normal.jpg', 'LICENSE.txt'):   # 부지정지 실사 질감 (JACK 1127 · 없으면 셰이더 결로)
        if (base / 'textures' / fn).exists():
            os.makedirs(os.path.join(out, 'viewer', 'textures'), exist_ok=True)
            shutil.copy2(base / 'textures' / fn, os.path.join(out, 'viewer', 'textures', fn))


if __name__ == '__main__':
    sys.exit(main())
