"""연결 점검 (JACK 1209 «위성지도나 기타 등등 API 들이 다른 배포본에서도 정상 작동하는지 테스트되어야 해»).

    rv_cli check [--out 폴더] [--deep]      (앱 처음 화면 «연결 점검» 단추)

이 PC 에서 프로그램이 쓰는 바깥 연결 · 딸린 프로그램을 하나씩 실제로 불러 보고 «됨 / 안 됨 · 까닭 · 할 일» 을 적는다.
결과 = %LOCALAPPDATA%\\DH.Roadview\\logs\\연결점검_<날짜_시각>.txt (--out 이면 그 폴더). 키 · 비밀번호는 찍지 않는다.
--deep = NAS 에 작은 파일을 실제로 올리고 · 웹으로 읽고 · 지움.
"""
from __future__ import annotations

import argparse
import json
import os
import socket
import ssl
import subprocess
import sys
import time
import urllib.error
import urllib.request

NO_WINDOW = 0x08000000 if os.name == 'nt' else 0
UA = {'User-Agent': 'Mozilla/5.0 DH-AeroSite-check'}


def _get(url, timeout=15, headers=None, nbytes=4096):
    """→ (상태, 내용 종류, 앞 바이트, 초) · 실패면 예외."""
    t = time.time()
    req = urllib.request.Request(url, headers=dict(UA, **(headers or {})))
    try:
        with urllib.request.urlopen(req, timeout=timeout, context=ssl.create_default_context()) as r:
            return r.status, r.headers.get_content_type(), r.read(nbytes), time.time() - t
    except urllib.error.HTTPError as e:
        return e.code, e.headers.get_content_type() if e.headers else '', e.read(nbytes), time.time() - t


def _share_site():
    """웹 공유 화면이 지도를 청할 때의 출처 (이 PC 의 NAS 웹 주소 · 없으면 보기용 주소)."""
    try:
        from . import share
        from urllib.parse import urlsplit
        u = urlsplit((share.load_config() or {}).get('Web', ''))
        if u.scheme and u.netloc:
            return '%s://%s/' % (u.scheme, u.netloc)
    except Exception:                                        # noqa: BLE001
        pass
    return 'https://example.com/'


def _why(ex):
    s = '%s: %s' % (type(ex).__name__, ex)
    if 'CERTIFICATE' in s.upper():
        return s[:160] + ' → 회사 보안 장비가 https 를 가로챔 (인증서) · 전산팀에 주소 허용 요청'
    if isinstance(ex, (socket.timeout, TimeoutError)) or 'timed out' in s:
        return s[:160] + ' → 응답 없음 (방화벽 · 인터넷)'
    if 'getaddrinfo' in s or 'Name or service' in s:
        return s[:160] + ' → 주소를 못 찾음 (인터넷 · DNS)'
    return s[:200]


# 항목 하나 = (이름, 쓰이는 곳, 함수) · 함수 → (상태 'ok' | 'warn' | 'bad', 글)
def c_vworld_key():
    from .keys import vworld_key, install_key_files
    k, src = vworld_key()
    if not k:
        return 'bad', '키 없음 (찾아본 곳: 내 키 %APPDATA%\\DH.Grading\\vworld.json · ' + ' · '.join(
            '%s %s' % (n, '있음' if os.path.exists(p) else '없음') for p, n in install_key_files()) + ') → 다시 설치'
    return 'ok', '키 있음 · 출처 = %s' % src


def c_vworld_tile():
    from .keys import vworld_key
    k = vworld_key()[0]
    if not k:
        return 'bad', '키가 없어 시험 못 함'
    out = []
    worst = 'ok'
    # 세종시청 둘레 한 장 (z 15) · 프로그램 화면 (출처 없음 = file://) 과 웹 공유 (출처 = NAS 주소) 두 가지로
    for name, hdr in (('프로그램 안', {}), ('웹 공유 화면', {'Referer': _share_site()})):
        for layer, ext in (('Satellite', 'jpeg'), ('Hybrid', 'png')):
            try:
                u = 'https://api.vworld.kr/req/wmts/1.0.0/%s/%s/15/12813/27970.%s' % (k, layer, ext)
                try:
                    st, ct, body, sec = _get(u, headers=hdr)
                except Exception:                            # noqa: BLE001 — 한 번은 다시 (가끔 늦음)
                    st, ct, body, sec = _get(u, headers=hdr, timeout=25)
                good = st == 200 and ct.startswith('image/') and len(body) > 200
                out.append('%s %s %s (%d · %s · %.1f초)' % (name, layer, '정상' if good else '실패', st, ct, sec))
                if not good:
                    worst = 'bad'
                    if b'INVALID' in body.upper() or b'KEY' in body.upper():
                        out.append('  → 키 거절 (%s)' % body[:120].decode('utf-8', 'replace').strip())
            except Exception as ex:                          # noqa: BLE001
                worst = 'bad'; out.append('%s %s 실패 · %s' % (name, layer, _why(ex)))
    return worst, ' / '.join(out)


def c_osm():
    try:
        st, ct, body, sec = _get('https://tile.openstreetmap.org/15/27970/12813.png', headers={'Referer': _share_site()})
        return ('ok' if st == 200 and ct.startswith('image/') else 'warn'), '응답 %d · %s · %.1f초' % (st, ct, sec)
    except Exception as ex:                                  # noqa: BLE001
        return 'warn', _why(ex)


def c_gisdb():
    from . import terrain
    g = terrain._keys()                                      # noqa: SLF001
    if not (g and g.get('host') and g.get('user')):
        return 'warn', '접속 정보 없음 → 360 땅 높이는 수치지도 DXF 나 이륙점 높이로'
    t = time.time()
    try:
        with socket.create_connection((g['host'], int(g.get('port', 5432))), timeout=8):
            pass
    except Exception as ex:                                  # noqa: BLE001
        return 'warn', '서버에 못 닿음 (회사 망 · VPN 밖이면 정상) · %s' % _why(ex)
    try:
        import pg8000.native
        con = pg8000.native.Connection(user=g['user'], password=g.get('password', ''), host=g['host'], port=int(g.get('port', 5432)),
                                       database=g.get('database', 'postgres'), timeout=15, ssl_context=None)
        try:
            n = con.run('SELECT ST_SRID(geom) FROM public.contour LIMIT 1')
        finally:
            con.close()
        return 'ok', '접속 정상 · 등고선 표 읽힘 (좌표계 %s) · %.1f초' % (n[0][0] if n else '?', time.time() - t)
    except Exception as ex:                                  # noqa: BLE001
        return 'bad', '서버는 닿는데 접속 실패 · %s' % type(ex).__name__


def c_dem_real():
    """실제 쓰는 길 그대로: 세종시 한 자리 2 km 네모의 등고선 받기."""
    from . import terrain
    if not terrain.db_available():
        return 'warn', '접속 정보 없음'
    try:
        t = time.time()
        cl = terrain.contours_from_db((229000.0, 437000.0, 231000.0, 439000.0), 5186)
        return ('ok' if cl else 'warn'), '등고선 %d줄 · %.1f초' % (len(cl), time.time() - t)
    except Exception as ex:                                  # noqa: BLE001
        return 'warn', str(ex)[:200]


def _url_head(url):
    try:
        req = urllib.request.Request(url, headers=dict(UA, Range='bytes=0-1023'))
        t = time.time()
        with urllib.request.urlopen(req, timeout=20, context=ssl.create_default_context()) as r:
            n = len(r.read(1024))
            return n > 0, '응답 %d · %.1f초' % (r.status, time.time() - t)
    except Exception as ex:                                  # noqa: BLE001
        return False, _why(ex)


def c_engine_map():
    from .mapping import find_engines, ENGINE_URLS, ENGINE_DIRS
    c, m = find_engines()
    if c:
        try:
            r = subprocess.run([c, 'help'], capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=60, creationflags=NO_WINDOW)
            line = next((l.strip() for l in (r.stdout + r.stderr).splitlines() if 'COLMAP' in l), '')
            run_ok = r.returncode in (0, 1) and bool(line)
        except Exception as ex:                              # noqa: BLE001
            run_ok, line = False, _why(ex)
        return ('ok' if run_ok else 'bad'), '설치됨 (%s) · 실행 %s · %s' % (os.path.dirname(os.path.dirname(c)), '정상' if run_ok else '실패 → 보안 프로그램 차단 · VC++ 재배포 패키지 확인', line[:120])
    res = [(n, _url_head(u)) for n, u in ENGINE_URLS.items()]
    good = all(ok for _, (ok, _) in res)
    return ('warn' if good else 'bad'), '아직 없음 (%s) · 처음 매핑 때 내려받음 · 내려받기 주소 %s' % (
        ENGINE_DIRS[0], ' / '.join('%s %s (%s)' % (n, '정상' if ok else '실패', why) for n, (ok, why) in res))


def c_engine_gs():
    from . import gsplat
    ok, why = gsplat.available()[:2] if isinstance(gsplat.available(), (tuple, list)) else (bool(gsplat.available()), '')
    if not ok:
        return 'warn', '쓸 수 없음 · %s' % why
    if gsplat.find_engine():
        return 'ok', why
    url = getattr(gsplat, 'ENGINE_URL', None) or next((v for k, v in vars(gsplat).items() if isinstance(v, str) and v.startswith('https://github.com') and v.endswith('.zip')), '')
    good, w2 = _url_head(url) if url else (False, '주소 모름')
    return ('warn' if good else 'bad'), '%s · 내려받기 주소 %s (%s)' % (why, '정상' if good else '실패', w2)


def c_engine_ai():
    from . import ai_budae
    good, why = _url_head(ai_budae.UV_URL)
    res = []
    for name, url in (('PyPI', 'https://pypi.org/simple/pip/'), ('PyTorch', 'https://download.pytorch.org/whl/'), ('Hugging Face', 'https://huggingface.co/api/models/IDEA-Research/grounding-dino-tiny')):
        try:
            st = _get(url, timeout=15, nbytes=256)[0]
            res.append('%s %s' % (name, '정상' if st < 400 else '실패 (%d)' % st)); good = good and st < 400
        except Exception as ex:                              # noqa: BLE001
            res.append('%s 실패 · %s' % (name, _why(ex))); good = False
    inst = ai_budae.AI_DIR.exists() and any(ai_budae.AI_DIR.iterdir())
    return ('ok' if inst and good else 'warn'), '%s · 내려받기 uv %s · %s' % ('설치 폴더 있음' if inst else '아직 없음 (처음 쓸 때 내려받음)', why, ' · '.join(res))


def c_ffmpeg():
    from .frames import find_ffmpeg
    try:
        f = find_ffmpeg(None)
    except Exception as ex:                                  # noqa: BLE001
        return 'bad', 'ffmpeg 없음 · %s → 다시 설치' % str(ex)[:120]
    try:
        r = subprocess.run([f, '-hide_banner', '-version'], capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=30, creationflags=NO_WINDOW)
        return ('ok' if r.returncode == 0 else 'bad'), '%s · %s' % (f, (r.stdout.splitlines() or ['실행 실패'])[0][:80])
    except Exception as ex:                                  # noqa: BLE001
        return 'bad', '%s · 실행 실패 · %s' % (f, _why(ex))


def c_webview():
    try:
        import winreg
        for root, key in ((winreg.HKEY_LOCAL_MACHINE, r'SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}'),
                          (winreg.HKEY_CURRENT_USER, r'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}'),
                          (winreg.HKEY_LOCAL_MACHINE, r'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}')):
            try:
                with winreg.OpenKey(root, key) as k:
                    v = str(winreg.QueryValueEx(k, 'pv')[0])
                    if v and v != '0.0.0.0':
                        return 'ok', 'WebView2 %s' % v
            except OSError:
                continue
    except ImportError:
        pass
    return 'bad', 'WebView2 런타임 없음 → 프로그램 창이 안 뜸 · Microsoft «WebView2 런타임» 설치'


def c_gpu():
    from . import trace
    s = trace._gpu_line()                                    # noqa: SLF001
    return ('warn' if ('없음' in s or '실패' in s) else 'ok'), s


def c_nas(deep=False):
    from . import share
    cfg = share.load_config()
    if cfg is None:
        return 'warn', '설정 없음 (이 PC 설정 · 설치본 공유 계정 둘 다) → 웹 공유 못 함 · 폴더로 내보내기는 가능'
    head = '%s · %s' % (cfg.get('_src'), cfg.get('Web'))
    try:
        if deep:
            ok, lines = share.probe(cfg)
            return ('ok' if ok else 'bad'), head + ' · ' + ' → '.join(lines)
        s = share.Session(cfg)
        s.logout()
        bad = share.check_web(cfg['Web'].rstrip('/') + '/')
        net = bad and '연결하지 못했습니다' in bad
        return ('bad' if net else 'ok'), head + ' · 로그인 정상 · 웹 주소 %s' % ('응답 없음 · ' + bad if net else '응답 있음')
    except share.NasError as e:
        return 'bad', head + ' · ' + str(e)
    except Exception as ex:                                  # noqa: BLE001
        return 'bad', head + ' · ' + _why(ex)


def c_write():
    out = []
    worst = 'ok'
    for name, d in (('설정 폴더', os.path.join(os.environ.get('APPDATA', ''), 'DH.Roadview')),
                    ('엔진 · 기록 폴더', os.path.join(os.environ.get('LOCALAPPDATA', ''), 'DH.Roadview')),
                    ('문서 폴더', os.path.join(os.path.expanduser('~'), 'Documents'))):
        try:
            os.makedirs(d, exist_ok=True)
            t = os.path.join(d, '.rv_check_%d.tmp' % os.getpid())
            open(t, 'w').close(); os.remove(t)
            import shutil
            out.append('%s 쓰기 정상 (여유 %.0f GB)' % (name, shutil.disk_usage(d).free / 2 ** 30))
        except OSError as ex:
            worst = 'bad'; out.append('%s 못 씀 · %s → 보안 프로그램(랜섬웨어 보호 폴더) 확인' % (name, ex))
    return worst, ' / '.join(out)


def c_proj():
    """실제 쓰는 길 그대로 (mapping.to_5186_h): 지오이드(EGM2008) 격자는 PROJ 가 인터넷(cdn.proj.org)에서 받아 PC 에 담아 둠."""
    try:
        import warnings
        import pyproj
        warnings.simplefilter('ignore')
        tr = pyproj.Transformer.from_crs('EPSG:4326', 'EPSG:5186', always_xy=True)
        x, y = tr.transform(127.0, 38.0)
        ok = abs(x - 200000) < 1 and abs(y - 600000) < 1
        pyproj.network.set_network_enabled(True)
        h = pyproj.Transformer.from_crs('EPSG:4979', 'EPSG:4326+3855', always_xy=True).transform(127.289, 36.48, 100.0)[2]
        geoid = h == h and abs(h) != float('inf') and 15 < (100.0 - h) < 35          # 세종 지오이드고 약 25 m
        msg = '좌표 바꾸기 %s · 지오이드(EGM2008) %s (타원체고 100 m → 표고 %.2f m)' % ('정상' if ok else '실패', '정상' if geoid else '실패', h)
        if not geoid:
            try:
                st = _get('https://cdn.proj.org/files.geojson', timeout=15, nbytes=64)[0]
                net = '응답 %d' % st
            except Exception as ex:                          # noqa: BLE001
                net = _why(ex)
            msg += ' → 표고가 약 25 m 틀려지거나 매핑이 «표고 변환 실패» 로 멈춤 · 지오이드 받는 곳 cdn.proj.org %s' % net
        return ('ok' if ok and geoid else 'bad'), msg
    except Exception as ex:                                  # noqa: BLE001
        return 'bad', _why(ex)


ITEMS = [
    ('프로그램 창 (WebView2)', '모든 화면', c_webview),
    ('폴더 쓰기', '설정 · 엔진 · 결과 저장', c_write),
    ('그래픽카드', '3D 매핑 속도 · 가우시안', c_gpu),
    ('위성지도 키 (VWorld)', '매핑 · 편집 · 보기 화면 지도', c_vworld_key),
    ('위성지도 받기 (api.vworld.kr)', '매핑 · 편집 · 보기 화면 지도 · 웹 공유 화면', c_vworld_tile),
    ('일반 지도 (OpenStreetMap)', '위성 키가 없을 때 바탕', c_osm),
    ('좌표 · 표고 계산', '모든 결과 좌표', c_proj),
    ('사내 지형 DB 접속', '360 로드뷰 땅 높이 · 매핑 DEM 견줌', c_gisdb),
    ('사내 지형 DB 등고선 받기', '360 로드뷰 땅 높이', c_dem_real),
    ('영상 풀기 (ffmpeg)', '360 로드뷰 만들기', c_ffmpeg),
    ('3D 매핑 엔진 (COLMAP · OpenMVS)', '3D 매핑', c_engine_map),
    ('가우시안 엔진 (Brush)', '실사 3D (가우시안 스플래팅)', c_engine_gs),
    ('AI 엔진 내려받기 길', 'AI 구조물 인식', c_engine_ai),
    ('웹 공유 (NAS)', '보기 화면 «웹 공유»', c_nas),
]
MARK = {'ok': '확인됨   ', 'warn': '점검 필요', 'bad': '오류     '}


def run(out_dir=None, deep=False, progress=print):
    """모든 항목 시험 → {'path', 'items': [{name, use, state, msg, sec}], 'bad', 'warn'}."""
    from . import trace
    d = out_dir or os.path.join(os.environ.get('LOCALAPPDATA', os.path.expanduser('~')), 'DH.Roadview', 'logs')
    os.makedirs(d, exist_ok=True)
    path = os.path.join(d, '연결점검_%s.txt' % time.strftime('%Y%m%d_%H%M%S'))
    tot, free, _ = trace.mem_gb()
    import platform
    lines = ['DH 에어로사이트 %s · 연결 점검 · %s' % (trace._version(), time.strftime('%Y-%m-%d %H:%M:%S')),          # noqa: SLF001
             'PC = %s · 윈도우 %s (%s) · %s · 코어 %s · 메모리 %.0f GB (여유 %.0f)' % (
                 platform.node(), platform.release(), platform.version(), trace._cpu_name(), os.cpu_count(), tot, free),   # noqa: SLF001
             '실행 = %s' % sys.executable,
             '프록시 = %s' % (json.dumps(urllib.request.getproxies(), ensure_ascii=False) or '없음'), '']
    items = []
    for name, use, fn in ITEMS:
        t = time.time()
        try:
            st, msg = fn(deep) if fn is c_nas else fn()
        except Exception as ex:                              # noqa: BLE001
            st, msg = 'bad', '점검 자체가 실패 · ' + _why(ex)
        it = {'name': name, 'use': use, 'state': st, 'msg': trace._mask(msg), 'sec': round(time.time() - t, 1)}   # noqa: SLF001
        items.append(it)
        row = '[%s] %s — %s  (%.1f초 · 쓰이는 곳: %s)' % (MARK[st], name, it['msg'], it['sec'], use)
        lines.append(row)
        progress(row)
    bad = sum(i['state'] == 'bad' for i in items); warn = sum(i['state'] == 'warn' for i in items)
    lines += ['', '결과: 오류 %d · 점검 필요 %d · 확인됨 %d' % (bad, warn, len(items) - bad - warn)]
    with open(path, 'w', encoding='utf-8') as f:
        f.write('\n'.join(lines) + '\n')
    progress('점검 기록 = %s' % path)
    return {'path': path, 'items': items, 'bad': bad, 'warn': warn}


def main(argv=None):
    for s in (sys.stdout, sys.stderr):
        try:
            s.reconfigure(encoding='utf-8', errors='replace')
        except Exception:                                    # noqa: BLE001
            pass
    ap = argparse.ArgumentParser(prog='roadview.check')
    ap.add_argument('--out', help='기록을 둘 폴더')
    ap.add_argument('--deep', action='store_true', help='NAS 에 실제로 올리고 지워 봄')
    a = ap.parse_args(argv)
    r = run(a.out, a.deep, lambda s: print(s, flush=True))
    return 1 if r['bad'] else 0


if __name__ == '__main__':
    sys.exit(main())
