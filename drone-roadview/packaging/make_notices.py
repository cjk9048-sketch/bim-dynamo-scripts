# -*- coding: utf-8 -*-
"""오픈소스 고지 파일 만들기 — drone-roadview/THIRD_PARTY_LICENSES.txt (JACK 1215).

    cd packaging && python -X utf8 make_notices.py        (pyinstaller 로 한 번 묶은 뒤 · build/roadview/*.toc 를 읽음)

설치본에 실제로 묶인 파이썬 꾸러미를 빌드 기록에서 찾아 이름 · 판 · 라이선스 · 원문을 모으고,
직접 넣은 것 (FFmpeg · three.js · 질감) 과 실행 중 내려받는 엔진 · AI 모델을 손으로 적은 표와 함께 한 파일로 쓴다.
표준 원문 (GPL-3.0 · LGPL-2.1 · Apache-2.0) 은 packaging/licenses/ 에 둔 것을 붙인다.
"""
import collections
import hashlib
import importlib.metadata as md
import io
import os
import re
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
OUT = os.path.join(ROOT, 'THIRD_PARTY_LICENSES.txt')
LINE = '=' * 78


def app_version():
    s = io.open(os.path.join(ROOT, 'roadview', 'app.py'), encoding='utf-8').read()
    m = re.search(r"^APP_VERSION = '([^']+)'", s, re.M)
    return m.group(1) if m else '?'


def bundled_dists():
    mods = set()
    for f in ('PYZ-00.toc', 'COLLECT-00.toc', 'Analysis-00.toc'):
        p = os.path.join(HERE, 'build', 'roadview', f)
        if not os.path.exists(p):
            sys.exit('빌드 기록 없음 (%s) → pyinstaller 로 먼저 묶기' % p)
        s = io.open(p, encoding='utf-8', errors='replace').read()
        for m in re.finditer(r"\('([A-Za-z0-9_.\\/\-]+)',\s*'[^']*',\s*'(?:PYMODULE|EXTENSION|BINARY|DATA|PYSOURCE)'\)", s):
            mods.add(m.group(1).replace('\\\\', '/').replace('\\', '/').split('/')[0].split('.')[0])
    pd = md.packages_distributions()
    out = set()
    for t in mods:
        for d in pd.get(t) or []:
            out.add(d)
    return sorted(out, key=str.lower)


def dist_info(d):
    M = md.metadata(d)
    lic = (M.get('License-Expression') or '').strip()
    if not lic:
        cls = [c.split('::')[-1].strip() for c in (M.get_all('Classifier') or []) if c.startswith('License')]
        raw = (M.get('License') or '').strip().split('\n')[0].strip()
        lic = ' / '.join(cls) if cls else (raw if 0 < len(raw) < 50 else '원문 참고')
    texts = []
    for f in md.files(d) or []:
        if re.search(r'(?i)(licen[sc]e|copying|notice)', os.path.basename(str(f))) and not str(f).endswith(('.py', '.pyc')):
            try:
                t = f.locate().read_bytes().decode('utf-8', errors='replace')
            except Exception:                          # noqa: BLE001
                continue
            if t and t.strip():
                texts.append((str(f).replace('\\', '/'), t.replace('\r\n', '\n').strip()))
    return {'name': d, 'ver': md.version(d), 'lic': lic, 'url': (M.get('Home-page') or '').strip(), 'texts': texts}


# 손으로 적는 것: [이름, 판, 라이선스, 쓰임 · 받는 곳]
EXTRA_BUNDLED = [
    ['Python', sys.version.split()[0], 'PSF-2.0', '실행 환경 · https://www.python.org'],
    ['PyInstaller 부트로더', '', 'GPL-2.0-or-later (부트로더 예외 조항 — 묶인 프로그램에는 GPL 이 적용되지 않음)', '실행 파일 묶기 · https://pyinstaller.org'],
    ['OpenSSL', '3.x', 'Apache-2.0', 'https 통신 (Python 에 딸림)'],
    ['libffi', '', 'MIT', 'Python ctypes 에 딸림'],
    ['SQLite', '', 'Public Domain', 'Python sqlite3 에 딸림'],
    ['Microsoft Visual C++ 재배포 런타임 · WebView2 로더', '', 'Microsoft 재배포 조건', '실행에 필요한 시스템 부품'],
    ['FFmpeg (gyan.dev essentials 빌드)', '9.0.2', 'GPL-3.0-or-later (--enable-gpl --enable-version3 · x264 · x265 포함)',
     '360 영상 풀기 · 따로 된 실행 파일 (ffmpeg.exe) 을 명령줄로 부름 · 소스 = https://ffmpeg.org/download.html · 빌드 = https://www.gyan.dev/ffmpeg/builds/'],
    ['OpenCV 에 딸린 FFmpeg 라이브러리 (opencv_videoio_ffmpeg)', '', 'LGPL-2.1-or-later', '영상 읽기 · 고치지 않은 DLL'],
    ['PROJ 좌표 자료 (pyproj 에 딸림)', '', 'MIT', '좌표계 바꾸기'],
    ['three.js', 'r(묶음 판)', 'MIT', '처음 화면 드론 그림 · roadview/app_home/vendor/drone3d.js · https://threejs.org'],
    ['antimatter15/splat (그리기 방식 참고 · 옮겨 고친 코드)', '', 'MIT', '가우시안 보기 · viewer/map3d.js · https://github.com/antimatter15/splat'],
    ['ambientCG 질감 (Ground · Asphalt 류)', '', 'CC0 1.0 (권리 포기 · 출처 표시 의무 없음)', '부지정지 · 도로 질감 · viewer/textures · https://ambientcg.com'],
]
RUNTIME = [
    ['COLMAP', '4.2.1', 'BSD-3-Clause', '사진 맞추기 · 카메라 풀기 · https://github.com/colmap/colmap · 이 프로그램은 CPU 특징점 길 (VLFeat · BSD-2-Clause) 만 씀 — 그래픽카드 길 (SiftGPU · 비영리 전용) 은 부르지 않음'],
    ['OpenMVS', '2.4.0', 'AGPL-3.0', '점구름 · 면 · 질감 · https://github.com/cdcseacave/openMVS · 고치지 않은 실행 파일을 명령줄로 부름'],
    ['Brush', '0.3.0', 'Apache-2.0', '가우시안 스플래팅 학습 · https://github.com/ArthurBrussee/brush'],
    ['uv', '받는 때의 최신 판', 'MIT OR Apache-2.0', 'AI 엔진용 파이썬 환경 만들기 · https://github.com/astral-sh/uv'],
    ['PyTorch · torchvision', '받는 때의 최신 판', 'BSD-3-Clause', 'AI 부대공 인식'],
    ['Hugging Face Transformers', '받는 때의 최신 판', 'Apache-2.0', 'AI 부대공 인식'],
    ['Shapely · SciPy · opencv-python-headless', '받는 때의 최신 판', 'BSD-3-Clause · BSD-3-Clause · Apache-2.0', 'AI 부대공 인식'],
    ['Grounding DINO (base) 가중치', '', 'Apache-2.0', 'AI 부대공 인식 · https://huggingface.co/IDEA-Research/grounding-dino-base'],
    ['Segment Anything (SAM ViT-B) 가중치', '', 'Apache-2.0', 'AI 부대공 인식 · https://huggingface.co/facebook/sam-vit-base'],
    ['CLIP (ViT-L/14) 가중치', '', '코드 MIT · 모델 안내문에 사용 범위 권고 있음', 'AI 부대공 인식 · https://huggingface.co/openai/clip-vit-large-patch14'],
]
SERVICES = [
    ['브이월드 (VWorld) 지도 · 지적도', '국토교통부 공간정보 오픈플랫폼 이용약관 · 발급받은 키로 사용'],
    ['카카오 로드뷰', '카카오 지도 API 이용약관 · 발급받은 키로 사용'],
]


def table(rows, heads):
    out = []
    for r in rows:
        out.append('  ■ ' + r[0] + (('  ' + r[1]) if len(r) > 3 and r[1] else ''))
        if len(r) > 3:
            out.append('      라이선스: ' + r[2])
            out.append('      쓰임    : ' + r[3])
        else:
            out.append('      ' + r[1])
    return '\n'.join(out)


def main():
    infos = [dist_info(d) for d in bundled_dists()]
    L = []
    L += [LINE, 'DH 에어로사이트 %s — 오픈소스 고지 (Third-Party Notices)' % app_version(), '만든 날 %s' % time.strftime('%Y-%m-%d'), LINE, '',
          '이 프로그램은 아래의 공개 소프트웨어 · 자료를 포함하거나, 실행 중에 내려받아 사용합니다.',
          '각 항목의 저작권은 해당 권리자에게 있으며, 아래 적힌 라이선스 조건에 따라 사용합니다.',
          '라이선스 원문은 이 파일의 «4. 라이선스 원문» 에 있습니다.', '',
          'GPL · LGPL 로 배포되는 부품 (FFmpeg 등) 은 고치지 않은 그대로 넣었습니다.',
          '해당 소스 코드는 각 항목에 적힌 곳에서 받을 수 있습니다. (문의: 도화디지털디자인팀)', '']
    L += ['', LINE, '1. 설치 파일에 포함된 것', LINE, '', table(EXTRA_BUNDLED, None), '',
          '  ── 파이썬 꾸러미 (%d개 · 설치본에 실제로 묶인 것) ──' % len(infos), '']
    for i in infos:
        L.append('  ■ %s  %s' % (i['name'], i['ver']))
        L.append('      라이선스: ' + i['lic'] + (('   ' + i['url']) if i['url'] else ''))
    L += ['', '', LINE, '2. 설치 파일에는 없고, 처음 쓸 때 내려받아 쓰는 것', LINE, '',
          '  (이 프로그램이 다시 배포하는 것이 아니라 각 배포처에서 사용자 PC 로 직접 받습니다.)', '', table(RUNTIME, None)]
    L += ['', '', LINE, '3. 바깥 서비스', LINE, '', table(SERVICES, None)]
    L += ['', '', LINE, '4. 라이선스 원문', LINE]
    seen = collections.OrderedDict()                   # 같은 원문은 한 번만 (쓰는 꾸러미 이름을 모아 적음)
    for i in infos:
        for fn, t in i['texts']:
            k = hashlib.sha256(re.sub(r'\s+', ' ', t).encode('utf-8')).hexdigest()
            seen.setdefault(k, [[], t])[0].append('%s %s (%s)' % (i['name'], i['ver'], os.path.basename(fn)))
    for names, t in seen.values():
        L += ['', '-' * 78, ' · '.join(names), '-' * 78, t]
    py_lic = os.path.join(sys.base_prefix, 'LICENSE.txt')
    if os.path.exists(py_lic):
        L += ['', '-' * 78, 'Python %s (PSF License · 딸린 부품의 라이선스 포함)' % sys.version.split()[0], '-' * 78,
              io.open(py_lic, encoding='utf-8', errors='replace').read().replace('\r\n', '\n').strip()]
    three = io.open(os.path.join(ROOT, 'roadview', 'app_home', 'vendor', 'drone3d.js'), encoding='utf-8', errors='replace').read(400)
    m = re.search(r'Copyright [^\n*]*Three\.js Authors', three)
    MIT = ('Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), '
           'to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, '
           'and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:\n\n'
           'The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.\n\n'
           'THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, '
           'FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, '
           'WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.')
    L += ['', '-' * 78, 'three.js (MIT)', '-' * 78, 'MIT License\n\n' + (m.group(0) if m else 'Copyright Three.js Authors') + '\n\n' + MIT]
    L += ['', '-' * 78, 'antimatter15/splat (MIT)', '-' * 78, 'MIT License\n\nCopyright (c) 2023 Kevin Kwok\n\n' + MIT]
    for title, fn in (('GNU General Public License 3.0 — FFmpeg (gyan.dev 빌드)', 'GPL-3.0.txt'),
                      ('GNU Lesser General Public License 2.1 — OpenCV 에 딸린 FFmpeg 라이브러리', 'LGPL-2.1.txt'),
                      ('Apache License 2.0 — OpenSSL 과 Apache-2.0 로 표시된 항목', 'Apache-2.0.txt')):
        L += ['', '-' * 78, title, '-' * 78, io.open(os.path.join(HERE, 'licenses', fn), encoding='utf-8', errors='replace').read().replace('\r\n', '\n').strip()]
    body = '\n'.join(L) + '\n'
    io.open(OUT, 'w', encoding='utf-8', newline='\r\n').write(body)
    print('씀', OUT, '· %d KB · 파이썬 꾸러미 %d개 · 원문 %d가지' % (len(body.encode('utf-8')) // 1024, len(infos), len(seen)))
    miss = [i['name'] for i in infos if not i['texts']]
    if miss:
        print('원문 파일을 못 찾은 꾸러미:', ', '.join(miss))


if __name__ == '__main__':
    main()
