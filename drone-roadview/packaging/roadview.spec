# -*- mode: python ; coding: utf-8 -*-
# 드론 로드뷰 설치본 — PyInstaller 6 (onedir)
#   cd packaging && pyinstaller --noconfirm roadview.spec
# 결과: dist\드론로드뷰\ (드론로드뷰.exe = 창 · rv_cli.exe = 뒤에서 일하는 명령)
import os
import shutil
import imageio_ffmpeg

ROOT = os.path.abspath(os.path.join(SPECPATH, '..'))
WORK = os.path.join(SPECPATH, 'build_tmp')
os.makedirs(os.path.join(WORK, 'ffmpeg'), exist_ok=True)
FF = os.path.join(WORK, 'ffmpeg', 'ffmpeg.exe')
shutil.copy2(imageio_ffmpeg.get_ffmpeg_exe(), FF)          # 이름을 ffmpeg.exe 로 (frames.find_ffmpeg 가 찾는 이름)

# 보기 화면은 «마지막으로 커밋된 것»을 넣는다 — 다른 일이 viewer/ 를 고치는 중이어도 설치본이 섞이지 않게 (1123)
import subprocess
# viewer/ 에 커밋 안 한 변경이 있으면 멈춤 — 설치본에 «옛 보기 화면 + 새 프로그램» 이 섞이는 것을 막음 (1215 검토 · 일부러 할 때만 RV_ALLOW_DIRTY_VIEWER=1)
_dirty = subprocess.run(['git', 'status', '--porcelain', '--', 'drone-roadview/viewer'], cwd=os.path.dirname(ROOT), capture_output=True, text=True).stdout.strip()
if _dirty and os.environ.get('RV_ALLOW_DIRTY_VIEWER') != '1':
    raise SystemExit('viewer/ 에 커밋 안 한 변경이 있음 → 커밋 먼저 (설치본은 마지막 커밋의 보기 화면을 넣음):\n' + _dirty)
SNAP = os.path.join(WORK, 'viewer')
os.makedirs(SNAP, exist_ok=True)
for fn in ('index.html', 'app.js', 'style.css', 'map3d.html', 'map3d.js', 'river.js', 'cost.js', 'lock.js', 'road.js', 'open3d.cmd',     # river.js = 하천 추진 · 횡단 셈 (1126) · cost.js = 개략공사비 셈 (1127) · 커밋돼 있어야 함
           'textures/gd_color.jpg', 'textures/gd_normal.jpg', 'textures/LICENSE.txt'):   # 부지정지 실사 질감 (ambientCG CC0 · 1127)
    data = subprocess.run(['git', 'show', 'HEAD:drone-roadview/viewer/' + fn], cwd=ROOT, capture_output=True, check=True).stdout
    os.makedirs(os.path.dirname(os.path.join(SNAP, fn)), exist_ok=True)
    open(os.path.join(SNAP, fn), 'wb').write(data)
datas = [
    (os.path.join(SNAP, 'index.html'), 'viewer'),
    (os.path.join(SNAP, 'app.js'), 'viewer'),
    (os.path.join(SNAP, 'style.css'), 'viewer'),
    (os.path.join(SNAP, 'map3d.html'), 'viewer'),
    (os.path.join(SNAP, 'map3d.js'), 'viewer'),
    (os.path.join(SNAP, 'river.js'), 'viewer'),
    (os.path.join(SNAP, 'cost.js'), 'viewer'),
    (os.path.join(SNAP, 'road.js'), 'viewer'),           # 부지정지 안 도로 작성 셈 (1214)
    (os.path.join(SNAP, 'lock.js'), 'viewer'),           # 웹 공유 비밀번호 잠금 문 (1214 · 잠가 올릴 때만 NAS 로 감)
    (os.path.join(SNAP, 'open3d.cmd'), 'viewer'),          # 결과 폴더의 «3D_보기.cmd» (프로그램 없는 PC 에서 3D 모델 열기 · 1209)
    (os.path.join(SNAP, 'textures'), os.path.join('viewer', 'textures')),
    (os.path.join(ROOT, 'roadview', 'app_home'), 'app_home'),
    (os.path.join(ROOT, 'roadview', 'rig_avata360.json'), 'roadview'),
    (os.path.join(ROOT, 'roadview', 'ai_worker.py'), 'roadview'),
    (os.path.join(ROOT, 'roadview', 'ai_bldg.py'), 'roadview'),
    (os.path.join(ROOT, 'roadview', 'ai_scene.py'), 'roadview'),
    (os.path.join(ROOT, 'roadview', 'ai_sr.py'), 'roadview'),
    (os.path.join(ROOT, 'roadview', 'ai_fill.py'), 'roadview'),        # 다리 아래 땅 그림 AI 채우기 (3D 설계)          # 위성지도 AI 초해상화 (3D 설계)       # AI 가 위성사진에서 건물 자리 · 색 · 종류 (3D 설계)        # AI 건물 종류 판정 (3D 설계 · 같은 방식)      # AI 부대공 인식 작업 (AI 엔진 python 이 파일로 돌림 · 앱에 import 안 함)
    (FF, 'ffmpeg'),
]
hidden = ['roadview.build', 'roadview.share', 'roadview.pipes_update', 'roadview.terrain', 'roadview.photos',
          'roadview.keys', 'roadview.media', 'roadview.mapping', 'roadview.ortho', 'roadview.photo_at', 'roadview.shp', 'roadview.pipeload', 'roadview.pipes', 'roadview.height',
          'roadview.cluster', 'roadview.gsplat', 'roadview.ai_budae', 'roadview.ai_photo', 'roadview.package', 'roadview.webpack', 'roadview.weblock', 'roadview.cadastral', 'roadview.mapdesign', 'roadview.roadsmooth', 'roadview.mapextras', 'roadview.roadfurn', 'roadview.bti', 'roadview.ai_gemini', 'roadview.mcp_server', 'openpyxl', 'roadview.trace', 'roadview.check', 'matplotlib.tri', 'pg8000', 'pg8000.native', 'ezdxf', 'pyproj', 'webview', 'clr', 'cv2']
excludes = ['tkinter', 'roadview.gui', 'IPython', 'pytest']

a = Analysis([os.path.join(ROOT, 'rv_app.py'), os.path.join(ROOT, 'rv_cli.py')],
             pathex=[ROOT], datas=datas, hiddenimports=hidden, excludes=excludes, noarchive=False)
# ffmpeg 는 위 (FF · 'ffmpeg/ffmpeg.exe') 한 벌만 — 꾸러미 안의 같은 것 (약 100 MB) 은 뺌 (1216 검토)
_dup = lambda t: t[0].replace('\\', '/').startswith('imageio_ffmpeg/binaries/') and t[0].lower().endswith('.exe')
a.datas = [t for t in a.datas if not _dup(t)]
a.binaries = [t for t in a.binaries if not _dup(t)]
pyz = PYZ(a.pure)

boot = [s for s in a.scripts if s[0] not in ('rv_app', 'rv_cli')]          # 시작 스크립트 (pyiboot · pyi_rth_*)

# 판 정보 (회사 · 제품 · 판) — 판 정보 없는 콘솔 exe 를 회사 보안 프로그램이 바로 지웠다 (1124 · 1.0.7 rv_cli.exe)
import re as _re
_ver = _re.search(r"APP_VERSION = '([\d.]+)'", open(os.path.join(ROOT, 'roadview', 'app.py'), encoding='utf-8').read()).group(1)
_v4 = tuple((list(map(int, _ver.split('.'))) + [0, 0, 0, 0])[:4])


def _verfile(name, desc):
    p = os.path.join(WORK, 'ver_%s.txt' % name)
    s = """VSVersionInfo(
  ffi=FixedFileInfo(filevers=%(v)r, prodvers=%(v)r, mask=0x3f, flags=0x0, OS=0x40004, fileType=0x1, subtype=0x0, date=(0, 0)),
  kids=[StringFileInfo([StringTable('041204B0', [
      StringStruct('CompanyName', 'DOHWA Digital Design Team'),
      StringStruct('FileDescription', %(d)r),
      StringStruct('FileVersion', %(s)r),
      StringStruct('InternalName', %(n)r),
      StringStruct('OriginalFilename', %(n)r + '.exe'),
      StringStruct('ProductName', 'DH Drone Roadview'),
      StringStruct('ProductVersion', %(s)r)])]),
    VarFileInfo([VarStruct('Translation', [0x0412, 1200])])])
""" % {'v': _v4, 's': _ver, 'd': desc, 'n': name}
    open(p, 'w', encoding='utf-8').write(s)
    return p


app_exe = EXE(pyz, boot + [s for s in a.scripts if s[0] == 'rv_app'], [], exclude_binaries=True,
              name='드론로드뷰', icon=os.path.join(SPECPATH, 'roadview.ico'), console=False, upx=False,
              version=_verfile('DroneRoadview', 'DH Drone Roadview'))
cli_exe = EXE(pyz, boot + [s for s in a.scripts if s[0] == 'rv_cli'], [], exclude_binaries=True,
              name='rv_cli', icon=os.path.join(SPECPATH, 'roadview.ico'), console=True, upx=False,
              version=_verfile('rv_cli', 'DH Drone Roadview worker (build / share)'))
coll = COLLECT(app_exe, cli_exe, a.binaries, a.datas, strip=False, upx=False, name='드론로드뷰')
