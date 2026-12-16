"""전국 촬영 지도 시험 (JACK 1214) — 등록부 (share.py) + 처음 화면 «전국 촬영 지도» (home.js).

    python -X utf8 viewer_test\\check_sites.py [--no-ui]

등록부 (가짜 Session = 메모리 안 폴더 · 진짜 NAS 안 씀): 웹 공유 → 등록 → 목록 → 다시 올리기(최신화 = url · updated 바뀜) → 깨진 json 섞임
  → 360 프로젝트 = 등록 안 함 → 위치 모름 = 건너뜀 · 공유는 성공 → 등록 올리기 실패 = 공유는 성공 → 연결 안 됨 = 마지막 목록 → 공유 지우기 = 등록도 지움
  → site_open 이 설정 웹 주소 밖은 거절.
화면 (pywebview 작은 창 · 가짜 목록): 단추 → 팝업 · 점 개수 · 묶음 → 확대 → 풀림 · 검색 · 카드 · [3D 보기] · × · Esc · 빈 목록 · 연결 안 됨 글.
좌표 · 주소는 모두 지어낸 값.
"""
import json
import os
import shutil
import sys
import tempfile
import time
import webbrowser

sys.path.insert(0, os.path.abspath(os.path.join(os.path.dirname(__file__), '..')))
from roadview import share  # noqa: E402
from roadview import app as A  # noqa: E402
from roadview.geo import Geo  # noqa: E402

FAIL = []
CFG = {'Dsm': 'https://nas.example.test:5001', 'Web': 'https://web.example.test/3d', 'Folder': '/web/3d', 'User': 'tester', 'Pass': 'o1:AAAA', '_src': '시험'}
OPENED = []


def ok(name, cond, val=None):
    if not cond:
        FAIL.append(name)
    print(('통과 ' if cond else '실패 ') + name + ('' if val is None else ' · ' + json.dumps(val, ensure_ascii=False, default=str)[:300]))
    sys.stdout.flush()


# ---------------------------------------------------------------- 가짜 NAS (메모리 안 폴더)
class FakeNas:
    files = {}               # 원격 경로 → bytes
    down = False             # True = 연결 안 됨
    fail_sites = False       # True = _sites 올리기만 실패


class FakeSession:
    def __init__(self, cfg):
        if FakeNas.down:
            raise share.NasError('NAS에 연결하지 못했습니다(시험)')
        self.cfg = cfg

    def logout(self):
        pass

    def upload(self, folder, name, data):
        if FakeNas.fail_sites and folder.endswith('/_sites'):
            raise share.NasError('올리기 — 그 폴더에 쓸 권한이 없습니다(코드 409)', 409)
        FakeNas.files[folder.rstrip('/') + '/' + name] = bytes(data)

    def delete(self, remote):
        self.delete_many([remote])

    def delete_many(self, remotes):
        for r in remotes:
            hit = [k for k in FakeNas.files if k == r or k.startswith(r.rstrip('/') + '/')]
            if not hit:
                raise share.NasError('지우기 — 파일 · 폴더가 없습니다(코드 408)', 408)
            for k in hit:
                del FakeNas.files[k]

    def list_folder(self, folder):
        pre = folder.rstrip('/') + '/'
        names = sorted({k[len(pre):] for k in FakeNas.files if k.startswith(pre) and '/' not in k[len(pre):]})
        if not names:
            raise share.NasError('목록 읽기 — 파일 · 폴더가 없습니다(코드 408)', 408)
        return [(n, pre + n) for n in names]

    def download(self, remote):
        if remote not in FakeNas.files:
            raise share.NasError('받기 — 파일 · 폴더가 없습니다(코드 408)', 408)
        return FakeNas.files[remote]


def sites_files():
    return sorted(k for k in FakeNas.files if k.startswith('/web/3d/_sites/'))


def make_3d(root, title, lat, lon, origin=True, photos_dir=None):
    d = os.path.join(root, title)
    os.makedirs(os.path.join(d, 'data'))
    os.makedirs(os.path.join(d, 'viewer'))
    open(os.path.join(d, 'index.html'), 'w', encoding='utf-8').write('<!doctype html><script src="viewer/map3d.js"></script>')
    open(os.path.join(d, 'viewer', 'map3d.js'), 'w', encoding='utf-8').write('// 시험')
    E, N = Geo('EPSG:5186').ll_to_en(lat, lon)
    M = {'version': 1, 'kind': 'mapping', 'title': title, 'crs': 'EPSG:5186', 'photos': 123, 'bbox': [E - 100, N - 50, E + 100, N + 50]}
    if origin:
        M['origin'] = [round(E, 1), round(N, 1), 50.0]
    if photos_dir:
        M['photos_dir'] = photos_dir
    open(os.path.join(d, 'data', 'mapping.js'), 'w', encoding='utf-8').write('window.RV_MAPPING = ' + json.dumps(M, ensure_ascii=False) + ';\n')
    return d


def backend(tmp):
    share.Session = FakeSession
    share.MANIFEST_PATH = os.path.join(tmp, 'roadview_share.json')
    share.SITES_CACHE = os.path.join(tmp, 'sites_cache.json')
    share.check_web = lambda url: None
    share.load_config = lambda: dict(CFG)
    webbrowser.open = lambda u, *a, **k: OPENED.append(u) or True

    # 촬영일 = 사진 EXIF (지어낸 사진 한 장)
    from PIL import Image
    pd = os.path.join(tmp, '사진')
    os.makedirs(pd)
    ex = Image.Exif()
    ex[0x0132] = '2026:11:03 10:20:30'
    Image.new('RGB', (8, 8)).save(os.path.join(pd, 'DJI_0001.JPG'), exif=ex)

    p3 = make_3d(tmp, '시험현장A', 36.5, 127.3, photos_dir=pd)
    rc = share.do_upload(CFG, p3, None, False)
    sf = sites_files()
    ok('웹 공유 성공 + 등록 파일 하나 (_sites/s_<짐작 못 할 이름>.bin · rv 이름이 파일 이름에 없음)', rc == 0 and len(sf) == 1 and sf[0].endswith('.bin') and 'rv_' not in sf[0].rsplit('/', 1)[1], sf)
    raw0 = FakeNas.files[sf[0]]
    ok('등록 파일 = 암호문 (웹으로 받아도 이름 · 위치 안 보임 · 1214 검토)', b'lat' not in raw0 and '시험현장A'.encode('utf-8') not in raw0 and b'https://' not in raw0)
    reg = share._site_open(CFG, FakeNas.files[sf[0]])
    rn = share.load_manifest()[os.path.abspath(p3)]['name']
    print('등록 json 실제 모양 · ' + json.dumps(reg, ensure_ascii=False))
    ok('등록 칸 = v · name · lat · lon · url · date · updated · photos · area_m2 · kind · dept · owner · locked · range',
       set(reg) == {'v', 'name', 'lat', 'lon', 'url', 'date', 'updated', 'photos', 'area_m2', 'kind', 'dept', 'owner', 'locked', 'range'}, sorted(reg))
    rg = reg.get('range') or []
    ok('촬영 범위 = 매핑 범위 네모 4점 (위도 · 경도 · 가로 200 m · 세로 100 m)', len(rg) == 4 and all(len(q) == 2 and 33 < q[0] < 39 and 124 < q[1] < 132 for q in rg)
       and 150 < abs(rg[1][1] - rg[0][1]) * 88000 < 250 and 80 < abs(rg[2][0] - rg[1][0]) * 111000 < 120, rg)
    ok('깨진 촬영 범위 = 버림 · 옛 등록(칸 없음) = None', share._clean_range([[1, 2], [3, 'x'], [5, 6]]) is None and share._clean_range(None) is None
       and share._clean_range([[37, 127], [37.1, 127], [37.1, 127.1]]) == [[37.0, 127.0], [37.1, 127.0], [37.1, 127.1]])
    ok('지금 do_upload = 부서 · 담당자 빈칸 · 잠금 false', reg['dept'] == '' and reg['owner'] == '' and reg['locked'] is False)
    ok('등록 값 (이름 · 위치 · 주소 · 촬영일 · 사진 · 넓이 · 3d)', reg['name'] == '시험현장A' and abs(reg['lat'] - 36.5) < 1e-4 and abs(reg['lon'] - 127.3) < 1e-4
       and reg['url'] == share.load_manifest()[os.path.abspath(p3)]['url'] and reg['url'].startswith(CFG['Web'] + '/' + rn + '/index.html?v=')
       and reg['date'] == '2026-11-03' and reg['photos'] == 123 and reg['area_m2'] == 20000 and reg['kind'] == '3d' and reg['v'] == 1, reg)
    txt = json.dumps(share._site_open(CFG, FakeNas.files[sf[0]]), ensure_ascii=False)
    leaks = [w for w in (os.environ.get('COMPUTERNAME'), os.environ.get('USERNAME'), tmp, tmp.replace('\\', '/'), '사진') if w and w in txt]
    ok('PC 이름 · 사용자 이름 · 로컬 경로 없음', not leaks, leaks)

    L = share.list_sites(CFG)
    ok('목록 = 1건 (이름 · 주소 · id)', len(L) == 1 and L[0]['name'] == '시험현장A' and L[0]['url'] == reg['url'] and L[0]['id'] == share._site_file(CFG, rn)[:-4], L)
    ok('마지막 목록 보관 (sites_cache.json)', os.path.exists(share.SITES_CACHE) and share.load_sites_cache()[0] == L)

    time.sleep(1.2)
    rc = share.do_upload(CFG, p3, None, False)
    reg2 = share._site_open(CFG, FakeNas.files[sf[0]])
    ok('다시 올리기 = 같은 파일 최신화 (url · updated 바뀜 · 한 건 그대로)', rc == 0 and sites_files() == sf and reg2['url'] != reg['url'] and reg2['updated'] != reg['updated'],
       [reg['url'][-14:], reg2['url'][-14:], reg['updated'], reg2['updated']])

    # 부서 · 담당자 · 잠금 = 등록 함수 인자 (웹 공유 팝업은 뒤에 do_upload 에서 넘김) · 비밀번호는 어디에도 없음
    ok('등록 함수 인자 부서 · 담당자 · 잠금', share.register_site(CFG, p3, rn, reg2['url'], ' 상수도부 ', '시험담당', True))
    reg3 = share._site_open(CFG, FakeNas.files[sf[0]])
    ok('등록 json 부서 · 담당자 · 잠금 (앞뒤 공백 뺌) · 비밀번호 칸 없음', reg3['dept'] == '상수도부' and reg3['owner'] == '시험담당' and reg3['locked'] is True
       and not any(k in reg3 for k in ('password', 'pass', 'pw', 'Pass')), reg3)
    L = share.list_sites(CFG)
    ok('목록에 부서 · 담당자 · 잠금', len(L) == 1 and L[0]['dept'] == '상수도부' and L[0]['owner'] == '시험담당' and L[0]['locked'] is True, L)
    ok('잠금 칸이 true 가 아니면 잠금 아님 (깨진 값)', share._clean_site(dict(reg3, locked='yes'), rn)['locked'] is False
       and share._clean_site({k: v for k, v in reg3.items() if k not in ('dept', 'owner', 'locked')}, rn)['dept'] == '')

    # 360 로드뷰 프로젝트 = 등록 안 함
    p360 = os.path.join(tmp, '로드뷰360')
    os.makedirs(os.path.join(p360, 'data'))
    open(os.path.join(p360, 'index.html'), 'w', encoding='utf-8').write('<!doctype html>')
    open(os.path.join(p360, 'data', 'project.js'), 'w', encoding='utf-8').write('window.RV_PROJECT = {};')
    rc = share.do_upload(CFG, p360, None, False)
    ok('360 프로젝트 = 공유는 됨 · 등록 안 함', rc == 0 and sites_files() == sf, sites_files())

    # 위치 모름 (mapping.js 에 원점 없음) = 건너뜀 · 공유는 성공
    pno = make_3d(tmp, '원점없음', 35.0, 128.0, origin=False)
    rc = share.do_upload(CFG, pno, None, False)
    ok('위치 모름 = 등록 건너뜀 · 공유는 성공', rc == 0 and sites_files() == sf)

    # 등록 올리기 실패 = 공유는 성공 (경고 한 줄)
    pf = make_3d(tmp, '등록실패', 35.5, 128.5)
    FakeNas.fail_sites = True
    rc = share.do_upload(CFG, pf, None, False)
    FakeNas.fail_sites = False
    ok('등록 올리기 실패 = 공유는 성공', rc == 0 and sites_files() == sf and share.load_manifest()[os.path.abspath(pf)]['url'])

    # 깨진 json 섞임 → 나머지는 나옴
    BADS = {'/web/3d/_sites/s_' + '0' * 32 + '.bin': b'{not json',                                             # 암호문이 아님
            '/web/3d/_sites/s_' + '1' * 32 + '.bin': share._site_seal(CFG, {'v': 1, 'name': 'x', 'url': 'https://web.example.test/3d/rv_nolat02/index.html'}),   # 위치 없음
            '/web/3d/_sites/s_' + '2' * 32 + '.bin': share._site_seal(CFG, {'v': 1, 'name': 'x', 'lat': 36, 'lon': 127, 'url': 'http://web.example.test/x'}),   # http
            '/web/3d/_sites/evil.json': json.dumps({'v': 1, 'name': 'x', 'lat': 36, 'lon': 127, 'url': 'https://web.example.test/3d/x'}).encode(),              # 남이 넣은 평문
            '/web/3d/_sites/rv_old.json': json.dumps({'v': 1, 'name': 'x', 'lat': 36, 'lon': 127, 'url': 'https://web.example.test/3d/x'}).encode()}
    n_ok = len(share._clean_site and [k for k in sites_files() if k not in BADS])
    FakeNas.files.update(BADS)
    L = share.list_sites(CFG)
    ok('깨진 것 · 위치 없음 · http 주소 · 남이 넣은 평문 섞임 → 바른 등록만 나옴', len(L) == n_ok and all(x['name'] != 'x' for x in L), [x['name'] for x in L])
    for k in BADS:
        FakeNas.files.pop(k)

    # 연결 안 됨 = 마지막 목록
    api = A.Api()
    FakeNas.down = True
    r = api.sites_list()
    FakeNas.down = False
    ok('연결 안 됨 = 마지막 목록 (cached · 글)', r['ok'] is False and r['cached'] is True and len(r['items']) == 1 and r['msg'] == 'NAS 연결 안 됨 · 마지막 목록 표시', r)
    r = api.sites_list()
    ok('연결 됨 = {ok, items, cached:false}', r['ok'] is True and r['cached'] is False and len(r['items']) == 1, r)

    # 공유 지우기 = 등록도 지움 · 폴더 없음 = 빈 목록
    rc = share.do_remove(CFG, p3)
    ok('공유 지우기 = 등록 파일 · rv 폴더 같이 지움', rc == 0 and not sites_files() and not any(k.startswith('/web/3d/' + rn + '/') for k in FakeNas.files), sites_files())
    ok('_sites 폴더 없음 = 빈 목록', share.list_sites(CFG) == [])
    rc = share.do_remove(CFG, pf)
    ok('등록 없는 공유 지우기 = 오류 아님', rc == 0)

    # 두 PC (JACK 1216): 이 PC = 내 설정 폴더 · 다른 PC = 설치본 공유 폴더 → 서로 보임
    SH = dict(CFG, Folder='/guest/x', Web='https://web.example.test/x'); SH.pop('_src')
    keep = share._shared_cfg
    share._shared_cfg = lambda c: None if c.get('Folder') == SH['Folder'] else dict(SH)
    far = lambda: sorted(k for k in FakeNas.files if k.startswith('/guest/x/_sites/'))          # noqa: E731
    pa, pb = make_3d(tmp, '이PC것', 36.1, 127.1), make_3d(tmp, '노트북것', 36.2, 127.2)
    share._shared_cfg, hold = (lambda c: None), share._shared_cfg                              # 예전 판으로 올린 것
    share.do_upload(CFG, pa, None, False); share.do_upload(SH, pb, None, False)
    ok('예전 판 = 서로 안 보임', [x['name'] for x in share.list_sites(SH)] == ['노트북것'])
    share._shared_cfg = hold
    ok('이 PC 목록 = 둘 다', [x['name'] for x in share.list_sites(CFG)] == ['노트북것', '이PC것'])
    LB = share.list_sites(SH)
    ok('다른 PC 목록 = 둘 다 (이 PC 가 채워 넣음)', [x['name'] for x in LB] == ['노트북것', '이PC것'] and len(far()) == 2, far())
    share.load_config = lambda: dict(SH); u = [x['url'] for x in LB if x['name'] == '이PC것'][0]; n = len(OPENED)
    ok('다른 PC 에서 이 PC 것 [3D 보기] = 열림 · 목록에 없는 주소 = 거절', api.site_open(u)['ok'] and len(OPENED) == n + 1 and not api.site_open(u + 'x')['ok'] and not api.site_open('https://web.example.test/3d/rv_zz/index.html')['ok'])
    share.load_config = lambda: dict(CFG)
    share.do_remove(CFG, pa); ok('공유 지우기 = 양쪽 등록 지움', len(far()) == 1 and [x['name'] for x in share.list_sites(CFG)] == ['노트북것'], far())
    pc = make_3d(tmp, '새것', 36.3, 127.3); share.do_upload(CFG, pc, None, False); ok('새로 올리기 = 양쪽 등록', len(far()) == 2); share.do_remove(CFG, pc); share.do_remove(SH, pb)
    share._shared_cfg = keep; OPENED.clear()

    # site_open = 설정 웹 주소 (https) 로 시작하는 주소만
    good = CFG['Web'] + '/rv_abc/index.html?v=261214120000'
    r1 = api.site_open(good)
    bad = ['https://evil.example.test/3d/rv_abc/index.html', 'http://web.example.test/3d/rv_abc/index.html', 'https://web.example.test/3dx/rv_abc/index.html',
           'https://web.example.test/3d.evil.test/x', 'javascript:alert(1)', 'file:///C:/Windows/notepad.exe', CFG['Web'] + '/', '', None,
           CFG['Web'] + '/rv_abc/index.html" onload="x']
    rb = [api.site_open(u)['ok'] for u in bad]
    ok('site_open: 웹 주소 안 = 엶 · 그 밖 = 거절', r1['ok'] and OPENED == [good] and not any(rb), [r1, rb, OPENED])

    # ---- 가벼운 조각 + 비밀번호 잠금 올리기 (JACK 1214 · webpack.py · weblock.py)
    import struct
    from roadview import weblock, webpack
    pl = make_3d(tmp, '잠금현장', 36.1, 127.9)
    os.makedirs(os.path.join(pl, 'data', 'tiles'))
    os.makedirs(os.path.join(pl, 'data', 'gs'))
    tri = [0, 0, 0, 1, 0, 0, 0, 1, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0]          # 세모 둘 (꼭짓점 둘 겹침)
    uv = [0, 0, 1, 0, 0, 1, 1, 0, 1, 1, 0, 1]
    open(os.path.join(pl, 'data', 'tiles', 't00.bin'), 'wb').write(struct.pack('<18f', *tri) + struct.pack('<12f', *uv))
    open(os.path.join(pl, 'data', 'tiles', 't00.jpg'), 'wb').write(b'JPGDATA-plain')
    open(os.path.join(pl, 'data', 'mesh.json'), 'w', encoding='utf-8').write(json.dumps({'tris': 2, 'tiles': [{'bin': 'tiles/t00.bin', 'tex': 'tiles/t00.jpg', 'verts': 6, 'tris': 2}]}))
    open(os.path.join(pl, 'data', 'gs', 'gs.json'), 'w').write('{}')
    open(os.path.join(pl, 'data', 'gs', 'splats.bin'), 'wb').write(b'S' * 64)
    rnl = lambda: share.load_manifest()[os.path.abspath(pl)]['name']
    rem = lambda: {k[len('/web/3d/' + rnl() + '/'):]: v for k, v in FakeNas.files.items() if k.startswith('/web/3d/' + rnl() + '/')}
    rc = share.do_upload(CFG, pl, None, False)                               # ① 잠금 없이 (옛 방식 · 명령줄)
    R = rem()
    ok('가벼운 조각: t00.binz 로 올라감 · t00.bin 은 안 올라감 · mesh.json 에 pack', rc == 0 and 'data/tiles/t00.binz' in R and 'data/tiles/t00.bin' not in R
       and json.loads(R['data/mesh.json'])['tiles'][0].get('pack') == 'q1', sorted(R))
    pos, uv2 = webpack.unpack_tile(R['data/tiles/t00.binz'])
    ok('가벼운 조각 되풀기 = 원래 값', [round(float(x), 3) for x in pos.ravel()] == [float(x) for x in tri] and [round(float(x), 3) for x in uv2.ravel()] == [float(x) for x in uv])
    ok('가우시안 = 기본 포함', 'data/gs/splats.bin' in R)
    ok('PC 의 프로젝트 파일 그대로 (t00.bin · mesh.json)', os.path.getsize(os.path.join(pl, 'data', 'tiles', 't00.bin')) == 120
       and 'pack' not in open(os.path.join(pl, 'data', 'mesh.json'), encoding='utf-8').read())
    rc = share.do_upload(CFG, pl, None, False, '시험부서', '시험담당', 'pw-하나', True)   # ② 잠가서
    R = rem(); ent = share.load_manifest()[os.path.abspath(pl)]
    key = weblock.open_lock(ent['lock'], 'pw-하나')
    ok('잠금: 자료 파일 = 암호문 · 풀면 원래 내용', rc == 0 and key and R['data/tiles/t00.jpg'] != b'JPGDATA-plain' and weblock.unseal(key, R['data/tiles/t00.jpg'], 'data/tiles/t00.jpg') == b'JPGDATA-plain'
       and b'RV_MAPPING' not in R['data/mapping.js'] and b'RV_MAPPING' in weblock.unseal(key, R['data/mapping.js'], 'data/mapping.js'))
    idx = R['index.html'].decode('utf-8')
    ok('잠금: 웹 페이지 = 잠금 문 + 부서 · 담당자 · 잠금 문 파일 올라감 · 비밀번호 글자 없음',
       'window.DH_LOCK=' in idx and '시험부서' in idx and '시험담당' in idx and 'viewer/lock.js' in R and 'pw-하나' not in idx, sorted(R))
    ok('잠금: 보기 프로그램(viewer/) 은 암호화 안 함', R['viewer/map3d.js'] == '// 시험'.encode('utf-8'))
    ok('잠금: 기록에 비밀번호 없음 (salt · check 만)', 'pw-하나' not in json.dumps(ent, ensure_ascii=False) and set(ent['lock']) == {'salt', 'iters', 'check'}, sorted(ent))
    regs = [share._site_open(CFG, v) for k, v in FakeNas.files.items() if k.startswith('/web/3d/_sites/') and k.endswith(share._site_file(CFG, rnl()))]
    ok('잠금: 등록부 = 부서 · 담당자 · locked true · 비밀번호 칸 없음', len(regs) == 1 and regs[0]['dept'] == '시험부서' and regs[0]['owner'] == '시험담당' and regs[0]['locked'] is True
       and 'pw-하나' not in json.dumps(regs[0], ensure_ascii=False), regs)
    before = dict(R)
    rc = share.do_upload(CFG, pl, None, False, '시험부서', '시험담당', 'pw-하나', True)   # ③ 같은 비밀번호로 다시
    R = rem()
    ok('같은 비밀번호로 다시 = 자료 파일 그대로 (다시 안 올림)', rc == 0 and all(R[k] == before[k] for k in before if k.startswith('data/')))
    rc = share.do_upload(CFG, pl, None, False, '시험부서', '시험담당', 'pw-둘', False)    # ④ 다른 비밀번호 + 가우시안 뺌
    R = rem(); ent2 = share.load_manifest()[os.path.abspath(pl)]
    k2 = weblock.open_lock(ent2['lock'], 'pw-둘')
    ok('다른 비밀번호 = 새 열쇠로 전부 다시 · 옛 비밀번호 안 통함', rc == 0 and k2 and weblock.open_lock(ent2['lock'], 'pw-하나') is None
       and weblock.unseal(k2, R['data/tiles/t00.jpg'], 'data/tiles/t00.jpg') == b'JPGDATA-plain' and R['data/tiles/t00.jpg'] != before['data/tiles/t00.jpg'])
    ok('가우시안 뺌 = NAS 에서도 지워짐', not any(k.startswith('data/gs/') for k in R), sorted(R))
    rc = share.do_upload(CFG, pl, None, False)                               # ⑤ 잠근 것을 비밀번호 없이
    ok('잠근 공유본을 비밀번호 없이 올리기 = 거절 (섞이지 않게)', rc == 2 and rem()['data/tiles/t00.jpg'] == R['data/tiles/t00.jpg'])
    return good


# ---------------------------------------------------------------- 화면 (pywebview 작은 창 · 가짜 목록)
ITEMS = [
    {'id': 'rv_a', 'name': '서울시험', 'lat': 37.55, 'lon': 126.98, 'url': CFG['Web'] + '/rv_a/index.html?v=1', 'date': '2026-11-03', 'updated': '2026-12-01 10:00:00', 'photos': 123, 'area_m2': 20000, 'kind': '3d',
     'dept': '상수도부', 'owner': '시험담당', 'locked': True},
    {'id': 'rv_b', 'name': '부산시험', 'lat': 35.15, 'lon': 129.05, 'url': CFG['Web'] + '/rv_b/index.html?v=1', 'date': None, 'updated': '2026-12-02 10:00:00', 'photos': 40, 'area_m2': None, 'kind': '3d'},
    {'id': 'rv_c', 'name': '제주시험', 'lat': 33.45, 'lon': 126.55, 'url': CFG['Web'] + '/rv_c/index.html?v=1', 'date': '2026-10-01', 'updated': '2026-12-03 10:00:00', 'photos': 77, 'area_m2': 500, 'kind': '3d',
     'range': [[33.4490, 126.5490], [33.4490, 126.5520], [33.4512, 126.5520], [33.4512, 126.5490]]},
    {'id': 'rv_d', 'name': '대전시험', 'lat': 36.33, 'lon': 127.40, 'url': 'https://evil.example.test/3d/rv_d/index.html', 'date': None, 'updated': None, 'photos': None, 'area_m2': None, 'kind': '3d'},
    {'id': 'rv_e1', 'name': '대구시험1', 'lat': 35.85, 'lon': 128.60, 'url': CFG['Web'] + '/rv_e1/index.html?v=1', 'date': None, 'updated': '2026-12-04 10:00:00', 'photos': 10, 'area_m2': None, 'kind': '3d'},
    {'id': 'rv_e2', 'name': '대구시험2', 'lat': 35.86, 'lon': 128.62, 'url': CFG['Web'] + '/rv_e2/index.html?v=1', 'date': None, 'updated': '2026-12-05 10:00:00', 'photos': 11, 'area_m2': None, 'kind': '3d'},
]


class UiApi(A.Api):
    mode = 'list'

    def sites_list(self):
        if self.mode == 'empty':
            return {'ok': True, 'items': [], 'cached': False, 'msg': ''}
        if self.mode == 'down':
            return {'ok': False, 'items': ITEMS[:2], 'cached': True, 'saved': '2026-12-10 09:00', 'msg': 'NAS 연결 안 됨 · 마지막 목록 표시', 'why': '시험'}
        return {'ok': True, 'items': ITEMS, 'cached': False, 'msg': ''}


def ui(w, api):
    J = w.evaluate_js
    jv = lambda e: json.loads(J('JSON.stringify(%s)' % e))      # noqa: E731

    def wait(expr, t=20, step=0.25):
        t0 = time.time()
        while time.time() - t0 < t:
            try:
                if J(expr):
                    return True
            except Exception:
                pass
            time.sleep(step)
        return False
    try:
        ok('처음 화면 읽음', wait('!!window.RVSites && !!window.RVMap', 30))
        J('''window.__t = { q: (s) => document.querySelector(s), n: (s) => document.querySelectorAll(s).length,
          vis: (s) => { const e = document.querySelector(s); return !!e && e.getClientRects().length > 0 && getComputedStyle(e).visibility !== 'hidden'; },   // position:fixed 도 (offsetParent 는 늘 null)
          tap: (s) => { const e = typeof s === 'string' ? document.querySelector(s) : s, m = document.getElementById('stMap'), b = e.getBoundingClientRect();
            const o = { bubbles: true, clientX: b.left + b.width / 2, clientY: b.top + b.height / 2, pointerId: 7, button: 0 };
            e.dispatchEvent(new PointerEvent('pointerdown', o)); m.dispatchEvent(new PointerEvent('pointerup', o)); return true; } };''')
        ok('단추 «전국 촬영 지도» (왼쪽 메뉴) · 기존 큰 카드 · 최근 프로젝트 그대로', J('__t.vis("#bSites") && !!document.getElementById("bSites").closest("#side") && !!document.getElementById("bCheck").closest("#side") && !!document.getElementById("bOpen").closest("#side") && !!document.getElementById("bOpenPkg").closest("#side")') and J('document.getElementById("bSites").textContent.trim()') == '촬영 이력' and J('document.querySelector("#st .stHead b").textContent') == '촬영 이력'
           and J('(() => { const a = document.getElementById("bSites").getBoundingClientRect(), b = document.getElementById("bSet").getBoundingClientRect(); return a.bottom <= b.top && b.top - a.bottom < 12; })()')
           and J('__t.vis("#bMapping") && __t.vis("#bCreate") && !!document.getElementById("grid") && !!document.querySelector("#side #setBox #bCheck") && __t.vis("#bOpen")'))
        ok('팝업 처음엔 숨김', not J('__t.vis("#st")'))
        J('RVMap.open()')
        cover = jv('[...document.querySelectorAll(".mstep .st")].map(e => { const c = getComputedStyle(e), b = e.getBoundingClientRect(); return [c.position, Math.round(b.width), Math.round(b.height)]; })')
        ok('매핑 화면 단계 글이 화면을 안 덮음 (지도 창 모양과 이름 겹침 · 1215)', len(cover) == 4 and all(p == 'static' and w < 300 and h < 80 for p, w, h in cover), cover)
        J('RVMap.close()')
        J('document.getElementById("bSites").click()')
        ok('단추 → 팝업 · 목록 받음', J('__t.vis("#st")') and wait('!RVSites._S.busy && RVSites._S.items.length === 6', 10))
        cnt = jv('({ dot: __t.n("#stMap .ov .sdot"), grp: __t.n("#stMap .ov .sgrp"), grpN: [...document.querySelectorAll("#stMap .ov .sgrp text")].map(e => e.textContent), '
                 'lab: [...document.querySelectorAll("#stMap .ov > text")].map(e => e.textContent), cnt: document.getElementById("stCnt").textContent, z: RVSites._S.z })')
        ok('점 4 + 묶음 1 (가까운 두 점 = «2») · 이름 글 · 건수 6건', cnt['dot'] == 4 and cnt['grp'] == 1 and cnt['grpN'] == ['2'] and cnt['cnt'] == '6건'
           and {'서울시험', '부산시험', '제주시험', '대전시험'} <= set(cnt['lab']), cnt)
        inside = jv('''(() => { const m = document.getElementById("stMap").getBoundingClientRect();
            return [...document.querySelectorAll("#stMap .ov circle")].every(c => { const b = c.getBoundingClientRect(); return b.left >= m.left && b.right <= m.right && b.top >= m.top && b.bottom <= m.bottom; }); })()''')
        ok('처음 범위 = 남한 전체 (점이 모두 지도 안)', inside and 6 <= cnt['z'] <= 9, cnt['z'])
        ok('지도 = 3D 매핑 화면과 같은 타일 · 위성/일반 단추', J('__t.vis("#stBase")') and (J('__t.n("#stMap .tiles img")') > 0 if J('!!RVSites._S.key') else J('__t.vis("#stNote")')),
           J('__t.n("#stMap .tiles img")'))
        z0 = cnt['z']
        for _ in range(6):
            if not J('__t.n("#stMap .ov .sgrp")'):
                break
            J('__t.tap("#stMap .ov .sgrp circle")')
        z1 = J('RVSites._S.z')
        ok('묶음 누르면 확대 → 풀림 (대구시험1 · 대구시험2 따로)', not J('__t.n("#stMap .ov .sgrp")') and z1 > z0
           and set(jv('[...document.querySelectorAll("#stMap .ov .sdot title")].map(e => e.textContent)')) >= {'대구시험1', '대구시험2'}, [z0, z1])
        J('RVSites.close(); document.getElementById("bSites").click();')
        ok('다시 열면 처음 범위', wait('!RVSites._S.busy', 10) and J('RVSites._S.z') == z0)

        # 카드 · [3D 보기]
        J('__t.tap([...document.querySelectorAll("#stMap .ov .sdot")].find(g => g.querySelector("title").textContent === "서울시험").querySelector("circle"))')
        card = J('document.getElementById("stCard").textContent')
        ok('점 누르면 카드 (이름 · 촬영일 · 사진 수 · 최신화 · [3D 보기])', J('__t.vis("#stCard")') and all(s in card for s in ('서울시험', '촬영일', '2026.11.03', '사진 수', '123장', '최신화', '2026.12.01', '3D 보기'))
           and J('__t.q("#stMap .ov .sdot.on title").textContent') == '서울시험', card)
        ok('카드 «부서 · 담당자» 줄 · 잠금 = 자물쇠 + «비밀번호 필요»', J('__t.q("#stCard .swho").textContent') == '상수도부 · 시험담당'
           and J('__t.vis("#stCard .slock svg")') and J('__t.q("#stCard .slock").textContent') == '비밀번호 필요', card)
        cb = jv('(() => { const m = document.getElementById("stMap").getBoundingClientRect(), c = document.getElementById("stCard").getBoundingClientRect(); return [c.left >= m.left, c.right <= m.right, c.top >= m.top, c.bottom <= m.bottom]; })()')
        ok('카드 = 지도 안', all(cb), cb)
        J('document.querySelector("#stCard .sgo").click()')
        ok('[3D 보기] = 기본 브라우저로 그 주소', _wait_py(lambda: OPENED[-1:] == [ITEMS[0]['url']]), OPENED[-2:])
        J('__t.tap([...document.querySelectorAll("#stMap .ov .sdot")].find(g => g.querySelector("title").textContent === "대전시험").querySelector("circle"))')
        n0 = len(OPENED)
        J('document.querySelector("#stCard .sgo").click()')
        ok('설정 웹 주소 밖 = 안 엶 · 알림', wait('document.getElementById("toast").textContent.indexOf("열 수 없는 주소") >= 0', 5) and len(OPENED) == n0,
           J('document.getElementById("toast").textContent'))
        ok('빈 칸 촬영일 = «–»', '–' in J('document.getElementById("stCard").textContent'))
        ok('부서 · 담당자 비면 줄 숨김 · 안 잠긴 것 = 자물쇠 없음', not J('__t.n("#stCard .swho")') and not J('__t.n("#stCard .slock")'))
        J('''(() => { const m = document.getElementById("stMap"), b = m.getBoundingClientRect(), o = { bubbles: true, clientX: b.left + 5, clientY: b.bottom - 5, pointerId: 7, button: 0 };
              m.dispatchEvent(new PointerEvent("pointerdown", o)); m.dispatchEvent(new PointerEvent("pointerup", o)); })()''')
        ok('빈 곳 누르면 카드 닫힘', not J('__t.vis("#stCard")'))

        # 촬영 범위 (JACK 1215 «점을 누르면 촬영 범위가 노란색 점선») · 범위 없는 옛 등록 = 선 없음 · 확대 안 함
        J('__t.tap([...document.querySelectorAll("#stMap .ov .sdot")].find(g => g.querySelector("title").textContent === "부산시험").querySelector("circle"))')
        ok('범위 없는 등록 = 점선 없음 · 확대 그대로', J('__t.n("#stMap .ov .srng")') == 0 and J('RVSites._S.z') == z0 and J('__t.vis("#stCard")'))
        J('__t.tap([...document.querySelectorAll("#stMap .ov .sdot")].find(g => g.querySelector("title").textContent === "제주시험").querySelector("circle"))')
        rg = jv('''(() => { const e = document.querySelector("#stMap .ov .srng"); if (!e) return null; const c = getComputedStyle(e), b = e.getBoundingClientRect(), m = document.getElementById("stMap").getBoundingClientRect(),
            k = document.getElementById("stCard").getBoundingClientRect(), mb = document.getElementById("stBase").getBoundingClientRect();
            return { n: e.points.numberOfItems, stroke: c.stroke, dash: c.strokeDasharray, w: b.width, h: b.height, inside: b.left >= m.left && b.right <= m.right && b.top >= m.top && b.bottom <= m.bottom,
              clear: k.left >= b.right || k.right <= b.left || k.top >= b.bottom || k.bottom <= b.top, fill: c.fill, fixed: k.bottom <= mb.top && Math.abs(k.right - mb.right) < 2, z: RVSites._S.z, on: document.querySelector("#stMap .ov .sdot.on title").textContent }; })()''')
        ok('점 누르면 촬영 범위 = 노란 점선 다각형 (4점)', bool(rg) and rg['n'] == 4 and rg['stroke'] == 'rgb(255, 214, 10)' and rg['dash'] not in ('none', '') and rg['fill'].startswith('rgba(255, 255, 255'), rg)
        ok('카드 = 지도 종류 단추 바로 위 고정', bool(rg) and rg['fixed'], rg)
        ok('범위가 보이게 확대 · 지도 안 · 카드가 범위를 안 가림', bool(rg) and rg['z'] > z0 and rg['w'] >= 90 and rg['inside'] and rg['clear'] and rg['on'] == '제주시험' and J('__t.vis("#stCard")'), rg)
        J('''(() => { const m = document.getElementById("stMap"), b = m.getBoundingClientRect(), o = { bubbles: true, clientX: b.left + 5, clientY: b.bottom - 5, pointerId: 7, button: 0 };
              m.dispatchEvent(new PointerEvent("pointerdown", o)); m.dispatchEvent(new PointerEvent("pointerup", o)); })()''')
        ok('빈 곳 누르면 점선도 지움', J('__t.n("#stMap .ov .srng")') == 0 and not J('__t.vis("#stCard")'))
        J('RVSites.close(); document.getElementById("bSites").click();')
        wait('!RVSites._S.busy', 10)

        # 검색
        J('(() => { const q = document.getElementById("stQ"); q.value = "부산"; q.dispatchEvent(new Event("input")); })()')
        ok('검색 = 이름으로 거름 · 건수 1 / 6', J('document.getElementById("stCnt").textContent') == '1 / 6건' and J('__t.n("#stMap .ov .sdot")') == 1 and J('__t.n("#stMap .ov .sgrp")') == 0,
           J('document.getElementById("stCnt").textContent'))
        for word in ('상수도', '시험담당'):
            J('(() => { const q = document.getElementById("stQ"); q.value = %s; q.dispatchEvent(new Event("input")); })()' % json.dumps(word))
            ok('검색 = 부서 · 담당자에서도 «%s» → 서울시험 1건' % word, J('document.getElementById("stCnt").textContent') == '1 / 6건'
               and jv('[...document.querySelectorAll("#stMap .ov .sdot title")].map(e => e.textContent)') == ['서울시험'])
        J('(() => { const q = document.getElementById("stQ"); q.value = "없는이름"; q.dispatchEvent(new Event("input")); })()')
        ok('검색 결과 없음', J('document.getElementById("stEmpty").textContent') == '검색 결과 없음' and J('__t.vis("#stEmpty")'))
        J('(() => { const q = document.getElementById("stQ"); q.value = ""; q.dispatchEvent(new Event("input")); })()')
        ok('검색 지우면 6건', J('document.getElementById("stCnt").textContent') == '6건' and not J('__t.vis("#stEmpty")'))

        # 닫기 (× · Esc)
        J('document.getElementById("stX").click()')
        ok('× 닫기', not J('__t.vis("#st")'))
        J('document.getElementById("bSites").click()')
        wait('!RVSites._S.busy', 10)
        J('document.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }))')
        ok('Esc 닫기', not J('__t.vis("#st")'))

        # 빈 목록 · 연결 안 됨
        api.mode = 'empty'
        J('document.getElementById("bSites").click()')
        ok('빈 목록 = «등록된 현장 없음» · 0건', wait('!RVSites._S.busy', 10) and J('document.getElementById("stEmpty").textContent') == '등록된 현장 없음' and J('__t.vis("#stEmpty")')
           and J('document.getElementById("stCnt").textContent') == '0건' and J('__t.n("#stMap .ov circle")') == 0)
        J('RVSites.close()')
        api.mode = 'down'
        J('document.getElementById("bSites").click()')
        ok('연결 안 됨 = «NAS 연결 안 됨 · 마지막 목록 표시» + 마지막 목록 점', wait('!RVSites._S.busy', 10) and 'NAS 연결 안 됨 · 마지막 목록 표시' in J('document.getElementById("stMsg").textContent')
           and J('document.getElementById("stMsg").classList.contains("warn")') and J('__t.n("#stMap .ov .sdot")') == 2, J('document.getElementById("stMsg").textContent'))
        J('RVSites.close()')
        words = jv('''(() => { const s = document.getElementById("st"); let t = s.textContent; s.querySelectorAll("[title],[placeholder]").forEach(e => { t += " " + (e.title || "") + " " + (e.placeholder || ""); });
            return ["어요", "습니다", "해요", "세요"].filter(w => t.indexOf(w) >= 0); })()''')
        ok('화면 글 = 짧은 명사형 (어요 · 습니다 없음)', words == [], words)
    finally:
        w.destroy()


def _wait_py(f, t=5):
    t0 = time.time()
    while time.time() - t0 < t:
        if f():
            return True
        time.sleep(0.1)
    return False


def main():
    tmp = tempfile.mkdtemp(prefix='rv_sites_')
    try:
        backend(tmp)
        if '--no-ui' not in sys.argv:
            import webview
            api = UiApi()
            w = webview.create_window('시험', A.HOME_HTML.resolve().as_uri(), js_api=api, width=1400, height=900, minimized=True)
            api._window = w
            webview.start(ui, (w, api), gui='edgechromium', private_mode=True)
    finally:
        shutil.rmtree(tmp, ignore_errors=True)
    print('== %d 실패' % len(FAIL), FAIL)
    return 1 if FAIL else 0


if __name__ == '__main__':
    sys.exit(main())
