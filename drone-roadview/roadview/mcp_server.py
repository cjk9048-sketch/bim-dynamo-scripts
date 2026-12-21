# -*- coding: utf-8 -*-
"""DH 에어로사이트 «3D 설계» MCP 서버 (JACK 1221 «3D 설계 쪽에는 MCP 도 넣어 줘») — Claude 같은 AI 가 말로 3D 설계를 부림.

    rv_cli mcp            (설치본: rv_cli.exe mcp · 개발: python -m roadview.mcp_server)
    등록 (Claude Code):   claude mcp add dh-aerosite -- "<설치 폴더>\\rv_cli.exe" mcp

규격 = Model Context Protocol · stdio (한 줄에 JSON-RPC 한 개 · 표준출력에는 규격 글만 — 그래서 다른 출력은 모두 표준오류로 돌림).
패키지 없이 직접 구현 (도구 목록 · 부르기만 씀 — 설치본을 무겁게 하지 않으려고).
도구: 주소 검색 · 범위 잡기 (가운데 + 크기 / 다각형 / 노선 SHP + 버퍼) · 만들기 시작 · 진행 보기 · 멈추기 · 프로젝트 목록 · 정보 · 미리보기 그림.
만들기는 앱과 같은 일꾼 (rv_cli design) 을 띄움 → 결과는 앱 «최근 프로젝트» 에 그대로 뜸. 파일은 프로젝트 폴더 (기본 = 문서\\DH에어로사이트) 에만 씀.
"""
import base64
import json
import math
import os
import re
import subprocess
import sys
import threading
import time
from pathlib import Path

PROTO = ('2025-06-18', '2025-03-26', '2024-11-05')
FROZEN = getattr(sys, 'frozen', False)
CRS_OK = ('EPSG:5186', 'EPSG:5185', 'EPSG:5187', 'EPSG:5188', 'EPSG:5179')
JOBS = {}


def home():
    return Path.home() / 'Documents' / 'DH에어로사이트'


def _ver():
    try:
        here = Path(__file__).with_name('app.py')
        return re.search(r"APP_VERSION = '([\d.]+)'", here.read_text(encoding='utf-8')).group(1)
    except Exception:                                    # noqa: BLE001
        return '1.0'


def _name(s):
    return re.sub(r'[\\/:*?"<>|\x00-\x1f]', '', str(s or '')).strip().strip('.')[:40].strip()


def _range(a):
    """도구 인자 → (위경도 다각형, 설명). 셋 중 하나: polygon · route_shp (+ buffer_m) · center_lat/center_lon (+ width_m · height_m)"""
    from . import mapdesign as MD
    crs = a.get('crs') if a.get('crs') in CRS_OK else 'EPSG:5186'
    if a.get('polygon'):
        return [[float(q[0]), float(q[1])] for q in a['polygon']], crs, '다각형 %d점' % len(a['polygon'])
    if a.get('route_shp'):
        r = MD.route_range(str(a['route_shp']), float(a.get('buffer_m') or 50.0), crs)
        return r['poly'], crs, '노선 %.0f m · 버퍼 %.0f m%s' % (r['len_m'], float(a.get('buffer_m') or 50.0), (' · 떨어진 %d덩어리 중 가장 큰 것' % r['parts']) if r['parts'] > 1 else '')
    if a.get('center_lat') is not None and a.get('center_lon') is not None:
        la, lo = float(a['center_lat']), float(a['center_lon'])
        w, h = float(a.get('width_m') or 500.0), float(a.get('height_m') or a.get('width_m') or 500.0)
        dy, dx = h / 2 / 110574.0, w / 2 / (111320.0 * math.cos(math.radians(la)))
        return [[la - dy, lo - dx], [la - dy, lo + dx], [la + dy, lo + dx], [la + dy, lo - dx]], crs, '사각형 %.0f × %.0f m' % (w, h)
    raise ValueError('범위 없음 → polygon · route_shp · center_lat/center_lon 가운데 하나')


def _plan(a):
    from . import mapdesign as MD
    poly, crs, how = _range(a)
    X, area = MD.poly_to_crs(poly, crs)
    bad = None
    try:
        MD.check_range(X, area)
    except ValueError as ex:
        bad = str(ex)
    w, h = float(X[:, 0].max() - X[:, 0].min()), float(X[:, 1].max() - X[:, 1].min())
    est = None
    try:
        o = {'roads': a.get('roads', True), 'sat': True, 'furn': a.get('furn', True), 'bldg': a.get('bldg', True), 'bldg_ai': True, 'trees': a.get('trees', True), 'sat_ai': True}
        est = round(sum(MD.estimate(area, w, h, o)[0].values()))
    except Exception:                                    # noqa: BLE001
        pass
    return {'ok': bad is None, 'msg': bad or '', 'range': how, 'area_km2': round(area / 1e6, 4), 'width_m': round(w), 'height_m': round(h), 'crs': crs,
            'estimate_sec': est, 'polygon': [[round(q[0], 7), round(q[1], 7)] for q in poly]}


def _cli(args):
    if FROZEN:
        return [str(Path(sys.executable).with_name('rv_cli.exe')), 'design'] + args, None
    return [sys.executable, '-X', 'utf8', '-u', '-m', 'roadview.mapdesign'] + args, str(Path(__file__).resolve().parent.parent)


def _pump(j):
    for raw in iter(j['proc'].stdout.readline, b''):
        ln = raw.decode('utf-8', 'replace').rstrip()
        if ln.startswith('@진행'):
            q = ln.split(' ', 3)
            try:
                j['pct'], j['eta'], j['label'] = float(q[1]), float(q[2]), (q[3] if len(q) > 3 else '')
            except (ValueError, IndexError):
                pass
        elif ln:
            j['log'].append(ln)
            del j['log'][:-200]
    j['proc'].wait()
    j['code'] = j['proc'].returncode
    j['end'] = time.time()


def t_search(a):
    from . import mapdesign as MD
    return {'items': MD.search(str(a.get('query') or ''))}


def t_plan(a):
    return _plan(a)


def t_build(a):
    from . import mapdesign as MD
    title = _name(a.get('title'))
    if not title:
        raise ValueError('title (프로젝트 이름) 필요')
    p = _plan(a)
    if not p['ok']:
        raise ValueError(p['msg'])
    out = Path(str(a.get('folder') or '').strip() or home()) / ('설계_' + title)
    if any(j['out'] == str(out) and j.get('code') is None for j in JOBS.values()):
        raise ValueError('이 프로젝트를 만드는 작업이 이미 돌고 있음')
    if (out / 'data').exists():
        if not MD._is_map_project(str(out)):
            raise ValueError('같은 이름의 다른 프로젝트가 있음 → 이름 바꾸기')
        if not a.get('overwrite'):
            raise ValueError('같은 이름의 3D 설계가 이미 있음 → 다른 이름 · 또는 overwrite=true (다시 만들어 덮어씀)')
    (out / 'work').mkdir(parents=True, exist_ok=True)
    rf = out / 'work' / 'range.txt'
    rf.write_text(';'.join('%.8f,%.8f' % (q[0], q[1]) for q in p['polygon']), encoding='utf-8')
    args = ['--out', str(out), '--poly', str(rf), '--title', title, '--crs', p['crs'], '--tex', 'sat']
    for k in ('roads', 'bldg', 'trees', 'furn'):
        if a.get(k) is False:
            args.append('--no-' + k)
    if isinstance(a.get('options'), dict):
        args += ['--opts', json.dumps({k: float(v) for k, v in a['options'].items() if isinstance(v, (int, float)) and not isinstance(v, bool)})]
    cmd, cwd = _cli(args)
    pr = subprocess.Popen(cmd, cwd=cwd, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
    jid = 'j%d' % (len(JOBS) + 1)
    j = JOBS[jid] = {'id': jid, 'proc': pr, 'out': str(out), 'title': title, 'start': time.time(), 'pct': 0.0, 'eta': -1.0, 'label': '시작', 'log': [], 'code': None, 'end': None}
    threading.Thread(target=_pump, args=(j,), daemon=True).start()
    return {'job': jid, 'project': str(out), 'range': p['range'], 'area_km2': p['area_km2'], 'estimate_sec': p['estimate_sec'], 'next': 'aerosite_status 로 진행 보기 (끝나면 앱 «최근 프로젝트» 에 뜸)'}


def _job(a):
    jid = a.get('job') or (sorted(JOBS)[-1] if JOBS else None)
    if jid not in JOBS:
        raise ValueError('그런 작업 없음 (이 서버가 켜진 뒤 시작한 작업만 봄)')
    return JOBS[jid]


def t_status(a):
    j = _job(a)
    done = j['code'] is not None
    return {'job': j['id'], 'title': j['title'], 'project': j['out'], 'done': done, 'ok': (j['code'] == 0) if done else None, 'percent': 100.0 if (done and j['code'] == 0) else round(j['pct'], 1),
            'step': j['label'], 'eta_sec': None if (done or j['eta'] < 0) else round(j['eta']), 'elapsed_sec': round((j['end'] or time.time()) - j['start']),
            'log_tail': [re.sub(r'^\d\d:\d\d:\d\d\s+', '', s) for s in j['log'][-int(a.get('lines') or 12):]]}


def t_cancel(a):
    j = _job(a)
    if j['code'] is None:
        subprocess.run(['taskkill', '/PID', str(j['proc'].pid), '/T', '/F'], capture_output=True, creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
    return {'job': j['id'], 'stopped': True}


def _mapping(folder):
    t = (Path(folder) / 'data' / 'mapping.js').read_text(encoding='utf-8')
    return json.loads(t.split('=', 1)[1].strip().rstrip(';'))


def _find(a):
    v = str(a.get('project') or '').strip()
    if not v:
        raise ValueError('project (이름 또는 폴더) 필요')
    for c in (Path(v), Path(str(a.get('folder') or '') or home()) / v, Path(str(a.get('folder') or '') or home()) / ('설계_' + v)):
        if (c / 'data' / 'mapping.js').exists():
            return c
    raise ValueError('프로젝트 없음: ' + v)


def _brief(d):
    s = d.get('source') or {}
    f, b, t, r = s.get('furn') or {}, s.get('bldg') or {}, s.get('trees') or {}, s.get('roads') or {}
    return {'title': d.get('title'), 'made': d.get('made'), 'crs': d.get('crs'), 'area_km2': round((s.get('area_m2') or 0) / 1e6, 4), 'cell_m': s.get('cell'),
            'contour_interval_m': s.get('interval'), 'buildings': b.get('n', 0), 'trees': t.get('n', 0), 'bridges': f.get('bridges', 0), 'tunnels': f.get('tunnels', 0),
            'signs': f.get('signs', 0), 'road_smoothed_m': round(r.get('len') or 0), 'bridge_fill': f.get('fill_by'), 'sat_ai_tiles': s.get('tex_ai', 0)}


def t_projects(a):
    root = Path(str(a.get('folder') or '') or home())
    L = []
    if root.is_dir():
        for c in sorted(root.iterdir()):
            try:
                d = _mapping(c)
            except Exception:                            # noqa: BLE001
                continue
            if (d.get('source') or {}).get('kind') == 'map':
                x = _brief(d)
                x['project'] = str(c)
                L.append(x)
    return {'folder': str(root), 'projects': sorted(L, key=lambda x: x.get('made') or '', reverse=True)}


def t_info(a):
    c = _find(a)
    d = _mapping(c)
    x = _brief(d)
    x['project'] = str(c)
    x['bbox'] = d.get('bbox')
    x['bridge_names'] = ((d.get('source') or {}).get('furn') or {}).get('names')
    try:
        x['info_text'] = (c / '결과물' / '정보.txt').read_text(encoding='utf-8')
    except OSError:
        pass
    return x


def t_preview(a):
    c = _find(a)
    f = c / 'data' / '미리보기.png'
    if not f.exists():
        raise ValueError('미리보기 그림 없음')
    return {'_image': base64.b64encode(f.read_bytes()).decode('ascii'), '_mime': 'image/png', 'project': str(c)}


_RANGE = {
    'center_lat': {'type': 'number', 'description': '사각형 범위의 가운데 위도 (aerosite_search 결과의 lat)'},
    'center_lon': {'type': 'number', 'description': '사각형 범위의 가운데 경도'},
    'width_m': {'type': 'number', 'description': '사각형 가로 (m · 기본 500)'},
    'height_m': {'type': 'number', 'description': '사각형 세로 (m · 기본 = 가로)'},
    'polygon': {'type': 'array', 'items': {'type': 'array', 'items': {'type': 'number'}}, 'description': '다각형 범위 [[위도, 경도], …] (3점 이상)'},
    'route_shp': {'type': 'string', 'description': '노선 SHP (선) 파일 경로 — 노선 양옆 buffer_m 만큼이 범위'},
    'buffer_m': {'type': 'number', 'description': '노선 버퍼 거리 (m · 5~2000 · 기본 50)'},
    'crs': {'type': 'string', 'enum': list(CRS_OK), 'description': '도면 좌표계 (기본 EPSG:5186 중부원점)'},
}
TOOLS = [
    ('aerosite_search', '주소 · 지번 · 행정구역 · 장소 이름으로 위치 찾기 (VWorld) → 위도 · 경도 목록. 3D 설계 범위를 잡기 전에 씀.', t_search,
     {'query': {'type': 'string', 'description': '주소 · 지번 · 장소 (예: «○○시 ○○동 123» · «36.5, 127.26»)'}}, ['query']),
    ('aerosite_plan', '3D 설계 범위를 미리 확인 (만들지는 않음) → 넓이 · 가로세로 · 한도 안인지 · 예상 시간 (초). 범위는 사각형 (center_lat/center_lon + width_m/height_m) · 다각형 (polygon) · 노선 SHP + 버퍼 (route_shp + buffer_m) 가운데 하나.',
     t_plan, _RANGE, []),
    ('aerosite_build', '3D 설계 만들기 시작 (지도 자료로 3D 지형 + 위성지도 + 도로 다듬기 + 건물 + 나무 + 교량 · 터널). 몇 분~수십 분 걸리는 뒤 작업 → 바로 job 을 돌려줌 · 진행은 aerosite_status. 결과는 DH 에어로사이트 «최근 프로젝트» 에 뜸.',
     t_build, dict(_RANGE, **{
         'title': {'type': 'string', 'description': '프로젝트 이름 (폴더 = 설계_<이름>)'},
         'folder': {'type': 'string', 'description': '저장 위치 (기본 = 문서\\DH에어로사이트)'},
         'overwrite': {'type': 'boolean', 'description': '같은 이름의 3D 설계가 있으면 다시 만들어 덮어씀 (기본 false)'},
         'roads': {'type': 'boolean', 'description': '도로 다듬기 (기본 true)'}, 'bldg': {'type': 'boolean', 'description': '건물 (기본 true)'},
         'trees': {'type': 'boolean', 'description': '나무 · 풀 (기본 true)'}, 'furn': {'type': 'boolean', 'description': '교량 · 터널 · 표지판 · 노면 표시 (기본 true)'},
         'options': {'type': 'object', 'description': '세부 옵션 (숫자) — sat_ai (위성지도 AI 초해상화 1/0) · bldg_ai (건물 AI 맞춤 1/0) · floor_h (층고 m) · tree_den (나무 밀도 배수) · smooth (도로 다듬기 길이 m) · zoom (위성지도 단계 17~19)'}}), ['title']),
    ('aerosite_status', '만들기 작업 진행 보기 → 퍼센트 · 지금 단계 · 남은 시간 · 끝났는지 · 마지막 기록 줄. job 을 안 주면 가장 최근 작업.', t_status,
     {'job': {'type': 'string'}, 'lines': {'type': 'integer', 'description': '기록 줄 수 (기본 12)'}}, []),
    ('aerosite_cancel', '만들기 작업 멈추기.', t_cancel, {'job': {'type': 'string'}}, []),
    ('aerosite_projects', '만들어 둔 3D 설계 프로젝트 목록 (이름 · 만든 때 · 넓이 · 건물 · 교량 · 터널 수).', t_projects, {'folder': {'type': 'string', 'description': '찾을 폴더 (기본 = 문서\\DH에어로사이트)'}}, []),
    ('aerosite_project_info', '3D 설계 프로젝트 한 개의 자세한 정보 (자료 · 좌표 · 정확도 안내 · 교량 이름).', t_info, {'project': {'type': 'string', 'description': '프로젝트 이름 또는 폴더'}, 'folder': {'type': 'string'}}, ['project']),
    ('aerosite_preview', '3D 설계 프로젝트의 미리보기 그림 (위에서 본 겉 그림) 을 돌려줌 — 결과를 눈으로 확인할 때.', t_preview, {'project': {'type': 'string', 'description': '프로젝트 이름 또는 폴더'}, 'folder': {'type': 'string'}}, ['project']),
]
INSTR = ('DH 에어로사이트 «3D 설계»: 드론 없이 지도 자료 (수치지형도 등고선 · 위성지도 · 도로 · 건물 · 임상도) 로 3D 현장을 만든다. '
         '차례 = aerosite_search 로 위치 → aerosite_plan 으로 범위 · 예상 시간 확인 → aerosite_build → aerosite_status 로 끝날 때까지 확인 → aerosite_preview 로 결과 보기. '
         '범위 한도 = 한 변 60 m 이상 · 25 km² 이하. 지도 기반 개략 지형 (등고선 간격의 절반쯤 높이 오차) 이라 측량 · 정밀 수량용이 아님. 결과는 앱에서 열어 설계 도구로 이어 쓴다.')


# ---------------------------------------------------------------- 연결 설정 (홈 «설정 → AI 연결 (MCP)» · JACK 1221 «MCP 관련 설정은 홈 설정에서»)
NAME = 'dh-aerosite'


def command():
    """이 서버를 띄우는 명령 [실행 파일, 인자…]"""
    if FROZEN:
        return [str(Path(sys.executable).with_name('rv_cli.exe')), 'mcp']
    py = sys.executable
    if py.lower().endswith('pythonw.exe') and os.path.exists(py[:-len('pythonw.exe')] + 'python.exe'):
        py = py[:-len('pythonw.exe')] + 'python.exe'
    return [py, '-X', 'utf8', str(Path(__file__).resolve().parent.parent / 'rv_cli.py'), 'mcp']


def _desk():
    return Path(os.environ.get('APPDATA') or (Path.home() / 'AppData' / 'Roaming')) / 'Claude' / 'claude_desktop_config.json'


def _code_cli():
    import shutil
    return shutil.which('claude')


def _code_on():
    try:
        d = json.loads((Path.home() / '.claude.json').read_text(encoding='utf-8'))
        return NAME in (d.get('mcpServers') or {})
    except Exception:                                    # noqa: BLE001
        return False


def _desk_on():
    try:
        return NAME in (json.loads(_desk().read_text(encoding='utf-8')).get('mcpServers') or {})
    except Exception:                                    # noqa: BLE001
        return False


def setup_status():
    c = command()
    return {'cmd': ' '.join(('"%s"' % x) if ' ' in x else x for x in c), 'code': {'have': bool(_code_cli()), 'on': _code_on()},
            'desktop': {'have': _desk().parent.is_dir(), 'on': _desk_on()}}


def setup_set(target, on):
    """target = 'code' (Claude Code · 그쪽 명령으로 등록) | 'desktop' (Claude 데스크톱 · 설정 파일의 mcpServers 에 이 항목만 넣고 뺌 · 다른 항목은 그대로)"""
    c = command()
    nw = getattr(subprocess, 'CREATE_NO_WINDOW', 0)
    if target == 'code':
        cli = _code_cli()
        if not cli:
            return {'ok': False, 'msg': 'Claude Code 없음 → 설치 뒤 다시'}
        subprocess.run([cli, 'mcp', 'remove', '--scope', 'user', NAME], capture_output=True, timeout=60, creationflags=nw)
        if on:
            r = subprocess.run([cli, 'mcp', 'add', '--scope', 'user', NAME, '--'] + c, capture_output=True, timeout=60, creationflags=nw)
            if r.returncode != 0 or not _code_on():
                return {'ok': False, 'msg': '연결 못 함 (%s)' % ((r.stderr or r.stdout or b'').decode('utf-8', 'replace').strip()[:80] or '응답 없음')}
        return {'ok': True, 'msg': 'Claude Code 연결 → 새 대화부터 씀' if on else 'Claude Code 연결 해제'}
    if target == 'desktop':
        f = _desk()
        if not f.parent.is_dir():
            return {'ok': False, 'msg': 'Claude 데스크톱 없음 → 설치 뒤 다시'}
        try:
            d = json.loads(f.read_text(encoding='utf-8')) if f.exists() else {}
            if not isinstance(d, dict):
                raise ValueError('설정 파일 꼴이 다름')
            bak = f.with_name(f.name + '.dh백업')
            if f.exists() and not bak.exists():
                bak.write_bytes(f.read_bytes())               # 처음 손댈 때 한 번 원본 보관
            m = d.setdefault('mcpServers', {})
            if on:
                m[NAME] = {'command': c[0], 'args': c[1:]}
            else:
                m.pop(NAME, None)
            tmp = f.with_name(f.name + '.tmp')
            tmp.write_text(json.dumps(d, ensure_ascii=False, indent=2), encoding='utf-8')
            os.replace(tmp, f)
        except Exception as ex:                          # noqa: BLE001
            return {'ok': False, 'msg': '설정 파일 못 고침 (%s)' % (str(ex)[:60] or type(ex).__name__)}
        return {'ok': True, 'msg': 'Claude 데스크톱 연결 → Claude 를 껐다 켜면 씀' if on else 'Claude 데스크톱 연결 해제 → 껐다 켜면 반영'}
    return {'ok': False, 'msg': '대상 확인'}


def handle(req):
    m, pid = req.get('method'), req.get('id')
    if m == 'initialize':
        want = (req.get('params') or {}).get('protocolVersion')
        return {'protocolVersion': want if want in PROTO else PROTO[0], 'capabilities': {'tools': {}},
                'serverInfo': {'name': 'dh-aerosite', 'title': 'DH 에어로사이트 3D 설계', 'version': _ver()}, 'instructions': INSTR}
    if m == 'ping':
        return {}
    if m == 'tools/list':
        return {'tools': [{'name': n, 'description': d, 'inputSchema': {'type': 'object', 'properties': props, 'required': need}} for n, d, _, props, need in TOOLS]}
    if m == 'tools/call':
        p = req.get('params') or {}
        fn = {n: f for n, _, f, _, _ in TOOLS}.get(p.get('name'))
        if fn is None:
            raise KeyError('없는 도구: %s' % p.get('name'))
        try:
            r = fn(p.get('arguments') or {})
        except Exception as ex:                          # noqa: BLE001  도구 안 오류 = 결과로 알림 (AI 가 읽고 고쳐 부르게)
            return {'content': [{'type': 'text', 'text': '못 함: ' + (str(ex)[:300] or type(ex).__name__)}], 'isError': True}
        content = []
        if isinstance(r, dict) and r.get('_image'):
            content.append({'type': 'image', 'data': r.pop('_image'), 'mimeType': r.pop('_mime')})
        content.append({'type': 'text', 'text': json.dumps(r, ensure_ascii=False)})
        return {'content': content, 'isError': False}
    if pid is None:
        return None                                      # 알림 (notifications/…) = 답 없음
    raise KeyError('없는 방법: %s' % m)


def main(argv=None):
    out = sys.stdout.buffer
    sys.stdout = sys.stderr                              # 규격 글 말고는 표준출력에 아무것도 안 나가게 (다른 모듈의 print 포함)
    lock = threading.Lock()

    def send(o):
        with lock:
            out.write((json.dumps(o, ensure_ascii=False) + '\n').encode('utf-8'))
            out.flush()
    for raw in iter(sys.stdin.buffer.readline, b''):
        ln = raw.decode('utf-8', 'replace').strip()
        if not ln:
            continue
        try:
            req = json.loads(ln)
        except ValueError:
            send({'jsonrpc': '2.0', 'id': None, 'error': {'code': -32700, 'message': 'JSON 아님'}})
            continue
        if not isinstance(req, dict):
            continue
        try:
            res = handle(req)
            if req.get('id') is not None:
                send({'jsonrpc': '2.0', 'id': req['id'], 'result': res if res is not None else {}})
        except KeyError as ex:
            if req.get('id') is not None:
                send({'jsonrpc': '2.0', 'id': req['id'], 'error': {'code': -32601, 'message': str(ex).strip("'")}})
        except Exception as ex:                          # noqa: BLE001
            if req.get('id') is not None:
                send({'jsonrpc': '2.0', 'id': req['id'], 'error': {'code': -32603, 'message': str(ex)[:200] or type(ex).__name__}})
    for j in JOBS.values():                              # 서버가 닫혀도 만들던 것은 끝까지 가게 둠 (앱에서 결과를 봄)
        pass
    return 0


if __name__ == '__main__':
    sys.exit(main())
