# -*- coding: utf-8 -*-
"""교량 · 터널 제원 (JACK 1221 «교량 · 터널도 3D 로 · 공공자료는 API 로») — 공공데이터포털 «국토교통부_전국 교량 및 터널 현황정보» (apis.data.go.kr/1613000/btiData).

API 는 자리로 묻지 못함 (기준연도 · 도로종류 · 기관으로만) → 전국 목록을 한 번 받아 PC 에 두고 (교량 약 4만 · 터널 약 4천 · 20초쯤 · 90일마다 새로) 범위로 거름.
    교량 getBrdgList · 터널 getTunlList · 쓰는 칸: 이름 · 시종점 위경도 · 연장 · 총폭 · 높이 · 차로수 · 상부구조 · 도로방향
키 = dh.keys.json «datago» (또는 설정에서 넣은 키) · 값은 어디에도 찍지 않는다.
"""
from __future__ import annotations

import json
import os
import time
import urllib.parse
import urllib.request

BASE = 'https://apis.data.go.kr/1613000/btiData/'
OPS = {'bridge': 'getBrdgList', 'tunnel': 'getTunlList'}
KEEP = ('facilName', 'sLatitude', 'sLongitude', 'eLatitude', 'eLongitude', 'length', 'totWidth', 'height', 'lineNum', 'superstNm', 'updown', 'roadNm', 'tunlType')
MAX_AGE = 90 * 86400


def key():
    from . import keys
    k = keys.own_key('datago')            # 설정 창에서 넣은 것 먼저
    if k:
        return k
    for p, _ in keys.install_key_files():
        try:
            v = (json.load(open(p, encoding='utf-8-sig')).get('datago') or '').strip()
            if v:
                return v
        except Exception:                                # noqa: BLE001
            pass
    return ''


def _dir():
    d = os.path.join(os.environ.get('LOCALAPPDATA') or os.path.expanduser('~'), 'DH.Roadview', 'bti')
    os.makedirs(d, exist_ok=True)
    return d


def _num(v):
    try:
        return float(str(v).strip())
    except (TypeError, ValueError):
        return 0.0


def load(kind, say=lambda s: None):
    """전국 목록 (PC 에 둔 것 · 없거나 오래됐으면 받음) → [{name, s (위도, 경도) | None, e, len, w, h, lanes, form}]. 키 없음 · 못 받음 = [] (둔 것이 있으면 그것)."""
    f = os.path.join(_dir(), kind + '.json')
    old = None
    if os.path.exists(f):
        try:
            old = json.load(open(f, encoding='utf-8'))
            if time.time() - os.path.getmtime(f) < MAX_AGE and old.get('items'):
                return old['items']
        except Exception:                                # noqa: BLE001
            old = None
    k = key()
    if not k:
        return (old or {}).get('items') or []
    items = None
    y0 = time.localtime().tm_year
    for year in (y0, y0 - 1, y0 - 2, y0 - 3):            # 가장 새 기준연도
        try:
            got, page, total = [], 1, None
            while True:
                q = urllib.parse.urlencode(dict(serviceKey=k, responseType='json', numOfRows=5000, pageNo=page, hyear=year))
                r = urllib.request.urlopen(urllib.request.Request(BASE + OPS[kind] + '?' + q, headers={'User-Agent': 'Mozilla/5.0'}), timeout=90)
                b = (json.loads(r.read().decode('utf-8', 'replace')).get('response') or {}).get('body') or {}
                rows = b.get('items') or []
                total = int(b.get('totalCount') or 0)
                got += rows
                if not rows or len(got) >= total:
                    break
                page += 1
                say('  %s 목록 받는 중 %d / %d' % ('교량' if kind == 'bridge' else '터널', len(got), total))
            if got:
                items = got
                break
        except Exception:                                # noqa: BLE001 — 그 연도 없음 · 연결 안 됨 → 앞 연도
            continue
    if not items:
        return (old or {}).get('items') or []
    out = []
    for it in items:
        s = (_num(it.get('sLatitude')), _num(it.get('sLongitude')))
        e = (_num(it.get('eLatitude')), _num(it.get('eLongitude')))
        ok = lambda p: 32 < p[0] < 39.5 and 123 < p[1] < 132.5        # noqa: E731
        out.append({'name': str(it.get('facilName') or '').strip(), 's': s if ok(s) else None, 'e': e if ok(e) else None, 'len': _num(it.get('length')),
                    'w': _num(it.get('totWidth')), 'h': _num(it.get('height')), 'lanes': int(_num(it.get('lineNum'))), 'form': str(it.get('superstNm') or it.get('tunlType') or '').strip()})
    try:
        with open(f + '.tmp', 'w', encoding='utf-8') as fp:
            json.dump({'year': year, 'items': out}, fp, ensure_ascii=False)
        os.replace(f + '.tmp', f)
    except OSError:
        pass
    return out


def near(kind, lat0, lon0, lat1, lon1, say=lambda s: None):
    """범위 (여유 0.003° ≈ 300 m) 에 시작 · 끝 어느 쪽이든 든 것"""
    m = 0.003
    out = []
    for it in load(kind, say):
        for p in (it['s'], it['e']):
            if p and lat0 - m <= p[0] <= lat1 + m and lon0 - m <= p[1] <= lon1 + m:
                out.append(it)
                break
    return out
