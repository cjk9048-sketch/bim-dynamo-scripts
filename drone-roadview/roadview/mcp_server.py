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


def _jobs_file():
    return home() / '.mcp_jobs.json'


def _jobs_load():
    try:
        d = json.loads(_jobs_file().read_text(encoding='utf-8'))
        return d if isinstance(d, dict) else {}
    except Exception:                                    # noqa: BLE001
        return {}


def _jobs_save(d):
    try:
        home().mkdir(parents=True, exist_ok=True)
        keep = dict(sorted(d.items(), key=lambda kv: kv[1].get('start', 0))[-30:])
        _jobs_file().write_text(json.dumps(keep, ensure_ascii=False), encoding='utf-8')
    except OSError:
        pass


def _alive(pid, start=None):
    """그 PID 가 **우리 일꾼** 으로 살아 있는가 — 이름이 rv_cli / python 이고 (PID 는 끝난 뒤 다른 프로그램에 다시 쓰임 · 검토 M1) 시작한 지 12시간 안"""
    if start is not None and time.time() - float(start) > 12 * 3600:
        return False
    try:
        r = subprocess.run(['tasklist', '/FI', 'PID eq %d' % int(pid), '/NH', '/FO', 'CSV'], capture_output=True, timeout=15, creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
        for ln in (r.stdout or b'').decode('cp949', 'replace').splitlines():
            q = [x.strip('"') for x in ln.split('","')]
            if len(q) >= 2 and q[1].strip('"') == str(int(pid)):
                return q[0].strip('"').lower().startswith(('rv_cli', 'python'))
    except Exception:                                    # noqa: BLE001
        pass
    return False


def _read_log(j):
    """일꾼 기록 파일 → (퍼센트, 남은 초, 단계 글, 기록 줄들, 끝 줄이 있는가)"""
    pct, eta, label, lines, fin = 0.0, -1.0, '시작', [], False
    try:
        for ln in Path(j['log']).read_text(encoding='utf-8', errors='replace').splitlines():
            if ln.startswith('@진행'):
                q = ln.split(' ', 3)
                try:
                    pct, eta, label = float(q[1]), float(q[2]), (q[3] if len(q) > 3 else '')
                except (ValueError, IndexError):
                    pass
            elif ln.strip():
                lines.append(ln)
                fin = fin or (' 끝 · 세모 ' in ln)
    except OSError:
        pass
    return pct, eta, label, lines[-200:], fin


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
    if any(j['out'] == str(out) and _alive(j['pid'], j.get('start')) for j in _jobs_load().values()):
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
    logf = out / 'work' / 'mcp_log.txt'
    with open(logf, 'wb') as fp:                         # 일꾼 출력 = 파일 (이 서버가 닫혀도 — 대화 한 번이 끝나도 — 만들기는 끝까지 감)
        pr = subprocess.Popen(cmd, cwd=cwd, stdin=subprocess.DEVNULL, stdout=fp, stderr=subprocess.STDOUT,
                              creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0) | getattr(subprocess, 'CREATE_NEW_PROCESS_GROUP', 0))
    jid = 'j%d_%d' % (int(time.time()), pr.pid)
    JOBS[jid] = pr
    d = _jobs_load()
    d[jid] = {'id': jid, 'pid': pr.pid, 'out': str(out), 'title': title, 'start': time.time(), 'log': str(logf)}
    _jobs_save(d)
    return {'job': jid, 'project': str(out), 'range': p['range'], 'area_km2': p['area_km2'], 'estimate_sec': p['estimate_sec'], 'next': 'aerosite_status 로 진행 보기 (끝나면 앱 «최근 프로젝트» 에 뜸)'}


def _job(a):
    d = _jobs_load()
    jid = a.get('job') or (sorted(d, key=lambda k: d[k].get('start', 0))[-1] if d else None)
    if jid not in d:
        raise ValueError('그런 작업 없음')
    return d[jid]


def t_status(a):
    j = _job(a)
    pct, eta, label, lines, fin = _read_log(j)
    pr = JOBS.get(j['id'])
    running = (pr.poll() is None) if pr is not None else _alive(j['pid'], j.get('start'))
    done = not running
    ok = fin if done else None
    return {'job': j['id'], 'title': j['title'], 'project': j['out'], 'done': done, 'ok': ok, 'percent': 100.0 if (done and fin) else round(pct, 1),
            'step': label, 'eta_sec': None if (done or eta < 0) else round(eta), 'elapsed_sec': round(time.time() - j['start']) if running else None,
            'log_tail': [re.sub(r'^\d\d:\d\d:\d\d\s+', '', x) for x in lines[-int(a.get('lines') or 12):]]}


def t_cancel(a):
    j = _job(a)
    if _alive(j['pid'], j.get('start')):
        subprocess.run(['taskkill', '/PID', str(j['pid']), '/T', '/F'], capture_output=True, creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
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
            'signs': f.get('signs', 0), 'road_smoothed_m': round(r.get('len') or 0), 'sat_ai_tiles': s.get('tex_ai', 0)}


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


def t_design(a):
    """열린 3D 설계 화면에 명령 (관 그리기 · 구경 바꾸기 · 밸브실 · 수량 · 화면 이동) — 앱이 만든 «다리 폴더» 로 요청 파일을 넣고 답 파일을 기다림 (앱이 화면의 window.__dhMcp 를 부름)"""
    d = os.environ.get('DH_MCP_BRIDGE') or ''
    if not d or not os.path.isdir(d):
        raise ValueError('열린 3D 화면에 닿는 길 없음 → DH 에어로사이트의 3D 화면 [MCP] 창에서 대화할 때만 됨')
    cmd = str(a.get('cmd') or '').strip()
    if not cmd:
        raise ValueError('cmd 필요 (처음이면 cmd="help")')
    req = dict(a.get('args') or {}) if isinstance(a.get('args'), dict) else {}
    req['cmd'] = cmd
    rid = '%d_%d' % (int(time.time() * 1000), os.getpid())
    tmp = os.path.join(d, 'req_%s.tmp' % rid)
    with open(tmp, 'w', encoding='utf-8') as fp:
        json.dump(req, fp, ensure_ascii=False)
    os.replace(tmp, os.path.join(d, 'req_%s.json' % rid))
    res = os.path.join(d, 'res_%s.json' % rid)
    t0 = time.time()
    while time.time() - t0 < 40:
        if os.path.exists(res):
            try:
                r = json.loads(open(res, encoding='utf-8').read())
            finally:
                try:
                    os.remove(res)
                except OSError:
                    pass
            if isinstance(r, dict) and r.get('ok') is False:
                raise ValueError(str(r.get('msg') or '못 함'))
            return r.get('data') if isinstance(r, dict) and 'data' in r else r
        time.sleep(0.08)
    try:                                                 # 아직 화면이 안 집어 간 요청은 거둠 (나중에 실행돼 두 번 그려지지 않게 · 검토 M3)
        os.remove(os.path.join(d, 'req_%s.json' % rid))
        raise ValueError('화면이 답하지 않음 (40초) — 이 명령은 실행되지 않았음 · 3D 설계 화면이 열려 있는지 확인')
    except OSError:
        raise ValueError('화면이 답하지 않음 (40초) — 명령은 화면에 넘어갔으나 답을 못 받음 · 다시 부르기 전에 pipes.list 등으로 실제 상태를 확인할 것')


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
    ('aerosite_design', '지금 DH 에어로사이트에 **열려 있는 3D 설계 화면** 에서 설계 일을 함: 관 목록 · 관 그리기 · 관 구경/관종 바꾸기 · 관 지우기 · 밸브실 넣기 · 수량 · 땅 높이 · 화면 이동 · 되돌리기 · 저장. '
     'cmd 에 명령 이름, args 에 그 명령의 인자 (객체). **처음에는 cmd="help" 로 명령 목록과 인자를 읽을 것.** 좌표는 도면 좌표 E, N (m). 고친 것은 화면에서 Ctrl+Z 로 되돌릴 수 있고, 저장은 cmd="save" 를 부를 때만 됨 (사용자가 저장하라고 할 때만).',
     t_design, {'cmd': {'type': 'string', 'description': '명령 이름 (help · info · pipes.list · pipe.get · pipe.add · pipe.setDia · pipe.setMat · pipe.delete · valves.list · valve.add · valve.delete · view.goto · ground · qty · profile.open · profile.get · profile.setNode · profile.avoid · bridges.list · bridge.set · bridge.pier.move · undo · redo · save … — 전체는 help)'},
                'args': {'type': 'object', 'description': '명령 인자 (help 로 확인)'}}, ['cmd']),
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
INSTR = ('DH 에어로사이트. **주된 일 = 지금 열려 있는 3D 설계 화면에서 사용자가 말로 시키는 설계 (aerosite_design — 관 그리기 · 구경 바꾸기 · 밸브실 · 수량)**: 먼저 cmd="help" 와 cmd="info" 로 명령과 현장을 파악하고, 관을 그리거나 고치기 전에 pipes.list 로 지금 상태를 본 뒤 한다. 고친 뒤에는 무엇을 어떻게 바꿨는지 숫자로 알린다. 도로 가장자리 · 차선을 따라 그리라는 말 = roads.near (그 점 근처 도로 · 폭 · 가장자리) · roads.edge (가장자리를 따라가는 점 목록) 로 자리를 읽어 pipe.add 에 넣는다 — 땅 높이로 어림하지 않는다. 사용자가 «이 관» · «종단에 켜져 있는 관» · «지금 고른 것» 이라고 하면 되묻지 말고 current 로 읽어서 한다 (관 명령은 src 를 안 주면 그 관). 종단 = profile.open (종단 창) · profile.get (절점 · 지장물 이격) · «지장물 피해서 종단 수정» = profile.avoid 하나로 하고 고친 구간과 남은 지장물을 알린다. 다리 = bridges.list 로 번호 · 교각 자리 (on_road = 아랫길 위) · 차선을 보고 bridge.set (차선 · 폭 · 높이 · 숨김) · bridge.pier.move / add / delete · bridge.set 의 sec (단면 형식 slab · girder · box · rahmen · steel · 부위별 치수 · 재질 · 기둥 간격 span) · bridge.ext (시점 · 종점을 늘림 · 줄임) · bridge.prof (종단 절점) 로 고친다 (bridge.reset = 처음대로 · 다리는 되돌리기 Ctrl+Z 대상이 아님). 도로 · 부지 · 밸브실 · 터파기도 help 의 명령으로 고친다. 저장 (save) 은 사용자가 말할 때만. 지우기 · 여러 개를 한꺼번에 바꾸기는 하기 전에 무엇이 바뀌는지 말하고 진행한다. '
         '그 밖에 «3D 설계» 를 새로 만드는 도구도 있음: 드론 없이 지도 자료 (수치지형도 등고선 · 위성지도 · 도로 · 건물 · 임상도) 로 3D 현장을 만든다. '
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


def _gem():
    return Path.home() / '.gemini' / 'settings.json'


def _cli_of(name):
    import shutil
    return shutil.which(name)


def _json_on(f):
    try:
        return NAME in (json.loads(f.read_text(encoding='utf-8')).get('mcpServers') or {})
    except Exception:                                    # noqa: BLE001
        return False


def _codex_on():
    try:
        return ('[mcp_servers.%s]' % NAME) in (Path.home() / '.codex' / 'config.toml').read_text(encoding='utf-8', errors='ignore')
    except OSError:
        return False


def setup_status():
    """AI 마다 (셋 중 하나를 골라 연결 · JACK 1221) 붙일 수 있는 프로그램 · 깔려 있는지 · 연결돼 있는지"""
    c = command()
    return {'cmd': ' '.join(('"%s"' % x) if ' ' in x else x for x in c),
            'code': {'have': bool(_code_cli()), 'on': _code_on()}, 'desktop': {'have': _desk().parent.is_dir(), 'on': _desk_on()},
            'codex': {'have': bool(_cli_of('codex')), 'on': _codex_on()},
            'gemini': {'have': bool(_cli_of('gemini')) or _gem().parent.is_dir(), 'on': _json_on(_gem())}}


def _json_set(f, on, c):
    """설정 파일 (JSON) 의 mcpServers 에 이 항목만 넣고 뺌 · 다른 항목은 그대로 · 처음 손댈 때 원본 한 번 보관"""
    d = json.loads(f.read_text(encoding='utf-8')) if f.exists() else {}
    if not isinstance(d, dict):
        raise ValueError('설정 파일 꼴이 다름')
    bak = f.with_name(f.name + '.dh백업')
    if f.exists() and not bak.exists():
        bak.write_bytes(f.read_bytes())
    m = d.setdefault('mcpServers', {})
    if on:
        m[NAME] = {'command': c[0], 'args': c[1:]}
    else:
        m.pop(NAME, None)
    tmp = f.with_name(f.name + '.tmp')
    tmp.write_text(json.dumps(d, ensure_ascii=False, indent=2), encoding='utf-8')
    os.replace(tmp, f)


def setup_set(target, on):
    """target = 'code' (Claude Code) · 'desktop' (Claude 데스크톱) · 'codex' (ChatGPT 쪽 Codex) · 'gemini' (Gemini CLI)
    code · codex = 그쪽 명령 (mcp add / remove) 으로 · desktop · gemini = 설정 파일의 mcpServers 에 이 항목만 넣고 뺌"""
    c = command()
    nw = getattr(subprocess, 'CREATE_NO_WINDOW', 0)
    if target in ('code', 'codex'):
        label = 'Claude Code' if target == 'code' else 'Codex'
        cli = _code_cli() if target == 'code' else _cli_of('codex')
        is_on = _code_on if target == 'code' else _codex_on
        sc = ['--scope', 'user'] if target == 'code' else []
        if not cli:
            return {'ok': False, 'msg': label + ' 없음 → 설치 뒤 다시'}
        subprocess.run([cli, 'mcp', 'remove'] + sc + [NAME], capture_output=True, timeout=60, stdin=subprocess.DEVNULL, creationflags=nw)
        if on:
            r = subprocess.run([cli, 'mcp', 'add'] + sc + [NAME, '--'] + c, capture_output=True, timeout=60, stdin=subprocess.DEVNULL, creationflags=nw)
            if r.returncode != 0 or not is_on():
                return {'ok': False, 'msg': '연결 못 함 (%s)' % ((r.stderr or r.stdout or b'').decode('utf-8', 'replace').strip()[:80] or '응답 없음')}
        return {'ok': True, 'msg': (label + ' 연결 → 새 대화부터 씀') if on else (label + ' 연결 해제')}
    if target in ('desktop', 'gemini'):
        label = 'Claude 데스크톱' if target == 'desktop' else 'Gemini CLI'
        f = _desk() if target == 'desktop' else _gem()
        if not (f.parent.is_dir() or (target == 'gemini' and _cli_of('gemini'))):
            return {'ok': False, 'msg': label + ' 없음 → 설치 뒤 다시'}
        try:
            f.parent.mkdir(parents=True, exist_ok=True)
            _json_set(f, on, c)
        except Exception as ex:                          # noqa: BLE001
            return {'ok': False, 'msg': '설정 파일 못 고침 (%s)' % (str(ex)[:60] or type(ex).__name__)}
        return {'ok': True, 'msg': (label + ' 연결 → 껐다 켜면 씀') if on else (label + ' 연결 해제 → 껐다 켜면 반영')}
    return {'ok': False, 'msg': '대상 확인'}


# ---------------------------------------------------------------- 대화 (3D 화면 아래 «MCP» 창 · JACK 1221 «둘 다» = 대화 칸 + AI 고르기)
# 이 PC 의 Claude Code 를 한 번 묻고 답하는 방식 (claude -p) 으로 부름 → 그 사람의 Claude 구독으로 돎 (추가 요금 없음 · API 키 안 씀).
# 쓸 수 있는 도구는 이 서버 (3D 설계) 것뿐 — 파일 고치기 · 명령 실행 같은 Claude Code 기본 도구는 끔 (--tools "") · 다른 MCP 서버도 안 붙임 (--strict-mcp-config).
CHATS = {}


def chat_start(prompt, ai='code', session='', project='', bridge=''):
    """→ {ok, id} · 답은 chat_poll(id) 로"""
    prompt = str(prompt or '').strip()
    if not prompt:
        return {'ok': False, 'msg': '글 넣기'}
    if ai != 'code':
        return {'ok': False, 'msg': '이 창의 대화는 Claude Code 만 → 다른 AI 는 그 프로그램에서 (연결은 됨)'}
    cli = _code_cli()
    if not cli:
        return {'ok': False, 'msg': 'Claude Code 없음 → 설치 · 로그인 뒤 다시'}
    import tempfile
    import uuid
    c = command()
    wd = Path(tempfile.gettempdir()) / 'dh_aerosite_chat'
    wd.mkdir(parents=True, exist_ok=True)
    for old in wd.glob('mcp_*.json'):                    # 하루 넘은 설정 파일 정리
        try:
            if time.time() - old.stat().st_mtime > 86400:
                old.unlink()
        except OSError:
            pass
    uid = uuid.uuid4().hex[:10]
    cfg = wd / ('mcp_%s.json' % uid)                     # 대화마다 따로 (앱을 둘 띄워도 다른 창의 화면에 붙지 않게)
    cfg.write_text(json.dumps({'mcpServers': {NAME: dict({'command': c[0], 'args': c[1:]}, **({'env': {'DH_MCP_BRIDGE': str(bridge)}} if bridge else {}))}}, ensure_ascii=False), encoding='utf-8')
    stg = wd / 'settings.json'
    stg.write_text(json.dumps({'disableAllHooks': True}), encoding='utf-8')      # 사용자 훅은 이 대화에 싣지 않음
    sysp = INSTR + ' 답은 한글 존댓말로 짧게. 비개발자 (상하수도 엔지니어) 에게 쉬운 말로. 도구로 확인하지 않은 것은 사실처럼 말하지 말 것.'
    if project:                                          # 경로는 명령줄이 아니라 입력 글로 (명령줄에서는 %변수% 가 펼쳐지고 따옴표가 어긋나면 위험 · 검토)
        prompt = '[지금 열어 둔 프로젝트 폴더: %s]\n\n%s' % (str(project).replace('\n', ' '), prompt)
    # 도구 = 이 서버 것만: 기본 도구 끔 (--tools "") · 다른 MCP 서버 안 붙임 (--strict-mcp-config) · 허락 안 한 도구는 묻지 않고 거절 (--permission-mode dontAsk — 사용자 설정이 «모두 허용» 이어도)
    cmd = [cli, '-p', '--output-format', 'json', '--mcp-config', str(cfg), '--strict-mcp-config', '--tools', '', '--allowedTools', 'mcp__' + NAME,
           '--permission-mode', 'dontAsk', '--settings', str(stg), '--append-system-prompt', sysp]
    if session:
        cmd += ['--resume', str(session)]
    try:
        pr = subprocess.Popen(cmd, cwd=str(wd), stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
    except OSError as ex:
        return {'ok': False, 'msg': 'Claude Code 못 띄움 (%s)' % (getattr(ex, 'strerror', '') or type(ex).__name__)}
    cid = 'c' + uid
    for k_ in [k for k, v in CHATS.items() if v['done'] and time.time() - v['start'] > 3600]:
        CHATS.pop(k_, None)
    st = CHATS[cid] = {'proc': pr, 'out': b'', 'err': b'', 'done': False, 'start': time.time()}

    def work():
        try:
            st['out'], st['err'] = pr.communicate(prompt.encode('utf-8'), timeout=900)
        except subprocess.TimeoutExpired:
            pr.kill()
            st['err'] = '시간 넘음 (15분)'.encode('utf-8')
        st['done'] = True
    threading.Thread(target=work, daemon=True).start()
    return {'ok': True, 'id': cid}


def chat_poll(cid):
    st = CHATS.get(cid)
    if not st:
        return {'done': True, 'ok': False, 'text': '그런 대화 없음'}
    if not st['done']:
        return {'done': False, 'sec': round(time.time() - st['start'])}
    raw = st['out'].decode('utf-8', 'replace').strip()
    try:
        try:
            d = json.loads(raw)
        except ValueError:
            d = json.loads(raw[raw.index('{'):])
        if isinstance(d, list):
            d = [x for x in d if isinstance(x, dict) and x.get('type') == 'result'][-1]
        return {'done': True, 'ok': not d.get('is_error'), 'text': str(d.get('result') or '').strip() or '(답 없음)', 'session': d.get('session_id') or ''}
    except Exception:                                    # noqa: BLE001
        err = st['err'].decode('utf-8', 'replace').strip() if isinstance(st['err'], bytes) else str(st['err'])
        return {'done': True, 'ok': False, 'text': (raw or err or '답 없음')[:400]}


def _tree(pid):
    """PID 의 자손 (PID 목록 · 부모 → 자식 차례) — Toolhelp 스냅숏"""
    import ctypes
    from ctypes import wintypes

    class PE(ctypes.Structure):
        _fields_ = [('dwSize', wintypes.DWORD), ('cntUsage', wintypes.DWORD), ('th32ProcessID', wintypes.DWORD), ('th32DefaultHeapID', ctypes.c_void_p),
                    ('th32ModuleID', wintypes.DWORD), ('cntThreads', wintypes.DWORD), ('th32ParentProcessID', wintypes.DWORD), ('pcPriClassBase', ctypes.c_long),
                    ('dwFlags', wintypes.DWORD), ('szExeFile', ctypes.c_wchar * 260)]
    k32 = ctypes.WinDLL('kernel32', use_last_error=True)
    k32.CreateToolhelp32Snapshot.restype = wintypes.HANDLE
    h = k32.CreateToolhelp32Snapshot(0x2, 0)
    kids = {}
    e = PE(); e.dwSize = ctypes.sizeof(PE)
    ok = k32.Process32FirstW(wintypes.HANDLE(h), ctypes.byref(e))
    while ok:
        kids.setdefault(int(e.th32ParentProcessID), []).append(int(e.th32ProcessID))
        ok = k32.Process32NextW(wintypes.HANDLE(h), ctypes.byref(e))
    k32.CloseHandle(wintypes.HANDLE(h))
    return kids


def chat_stop(cid):
    """대화 멈춤 — 그 대화가 띄운 **만들기 일꾼은 살려 둠** (검토 M6: 나무째 죽이면 만들던 3D 도 죽음)"""
    st = CHATS.get(cid)
    if st and not st['done']:
        try:
            kids = _tree(st['proc'].pid)
            keep = {int(j['pid']) for j in _jobs_load().values()}
            todo, kill = [st['proc'].pid], []
            while todo:
                p_ = todo.pop()
                if p_ in keep:
                    continue                             # 일꾼과 그 자식은 그대로
                kill.append(p_)
                todo += kids.get(p_, [])
            for p_ in reversed(kill):
                subprocess.run(['taskkill', '/PID', str(p_), '/F'], capture_output=True, creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
        except Exception:                                # noqa: BLE001
            pass
    return {'ok': True}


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
    return 0


if __name__ == '__main__':
    sys.exit(main())
