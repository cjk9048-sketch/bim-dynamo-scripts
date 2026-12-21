"""프로젝트 패키지 파일 (.aerosite) — 프로젝트 폴더(파일 수십~백여 개)를 파일 하나로 묶어 주고받기 (JACK 1214).

평소 작업은 폴더 그대로 · 주고받을 때만 파일 하나:
    pack(프로젝트 폴더, 파일.aerosite, pair=짝 폴더)   묶기 — 짝 (3D ↔ 360) 도 한 파일에
    unpack(파일.aerosite, 받을 부모 폴더)              풀기 → {'main': 폴더, 'pair': 폴더 | ''}
파일 = ZIP (압축 안 함 — 사진 · 3D 는 이미 압축된 자료라 줄지 않고 시간만 듦 · 4 GB 넘는 것도 됨).
    manifest.json  {app, format, ver, made, main: {dir, kind, title}, pair: {…} | null, work}
    <dir>/…        프로젝트 폴더 그대로
넣지 않는 것: 계산 중간 파일 (work · 사진 사본 포함 · with_work 면 넣음) · 임시 파일 · 실행 기록.
"""
import json
import os
import re
import time
import zipfile

EXT = '.aerosite'
FORMAT = 1
SKIP_DIRS = {'__pycache__', '_원본보관'}      # _원본보관 = [고친 그림 넣기] 의 원본 땅 그림 보관 (되돌리기용 · 묶음 · 공유에는 안 넣음)
SKIP_FILES = re.compile(r'(\.tmp$|^만들기_기록\.txt$|^에어로사이트_로그_.*\.txt$|^pano_index\.json$|^terrain\.json$|^\.tutorial_ver$|^tutorial\.json$)')


def kind_of(folder):
    if os.path.exists(os.path.join(folder, 'data', 'mapping.js')):
        return 'mapping'
    if os.path.exists(os.path.join(folder, 'data', 'project.js')):
        return '360'
    return ''


def _title(folder):
    for fn in ('mapping.js', 'project.js'):
        try:
            s = open(os.path.join(folder, 'data', fn), encoding='utf-8').read()
            t = json.loads(s.split('=', 1)[1].strip().rstrip(';')).get('title')
            if t:
                return str(t)
        except (OSError, ValueError, IndexError):
            pass
    return os.path.basename(os.path.normpath(folder))


def _files(folder, with_work):
    """(절대 경로, 폴더 안 상대 경로) — 중간 파일 · 임시 파일 뺌."""
    for root, dirs, files in os.walk(folder):
        rel = os.path.relpath(root, folder)
        top = rel == '.'
        dirs[:] = sorted(d for d in dirs if d not in SKIP_DIRS and not (top and d == 'work' and not with_work))
        for fn in sorted(files):
            if SKIP_FILES.search(fn):
                continue
            yield os.path.join(root, fn), (fn if top else os.path.join(rel, fn)).replace('\\', '/')


def size_of(folder, with_work=False):
    n = b = 0
    for p, _ in _files(folder, with_work):
        try:
            b += os.path.getsize(p); n += 1
        except OSError:
            pass
    return n, b


def pack(project, dst, pair=None, with_work=False, progress=None):
    """프로젝트 (+ 짝) → dst (.aerosite). 다 쓴 뒤에 이름을 바꿔 놓음 (쓰다 만 파일이 남지 않게). → {files, bytes}."""
    project = os.path.abspath(project)
    if not kind_of(project):
        raise ValueError('프로젝트 폴더가 아님')
    items = [('main', project)]
    if pair and os.path.isdir(pair) and kind_of(pair) and os.path.normcase(os.path.abspath(pair)) != os.path.normcase(project):
        items.append(('pair', os.path.abspath(pair)))
    names, man = {}, {'app': 'DH AeroSite', 'format': FORMAT, 'made': time.strftime('%Y-%m-%d %H:%M'), 'work': bool(with_work), 'pair': None}
    for key, folder in items:
        d = os.path.basename(os.path.normpath(folder))
        if d in names.values():                          # 3D 와 360 폴더 이름이 같으면 (다른 부모) 뒤에 꼬리
            d += '_3D' if kind_of(folder) == 'mapping' else '_360'
        names[key] = d
        man[key] = {'dir': d, 'kind': kind_of(folder), 'title': _title(folder)}
    total = sum(size_of(f, with_work)[1] for _, f in items) or 1
    tmp, done, n = dst + '.part', 0, 0
    try:
        with zipfile.ZipFile(tmp, 'w', zipfile.ZIP_STORED, allowZip64=True) as z:
            z.writestr('manifest.json', json.dumps(man, ensure_ascii=False, indent=1))
            for key, folder in items:
                for p, rel in _files(folder, with_work):
                    z.write(p, names[key] + '/' + rel)
                    n += 1; done += os.path.getsize(p)
                    if progress:
                        progress(done / total)
        os.replace(tmp, dst)
    finally:
        if os.path.exists(tmp):
            os.remove(tmp)
    return {'files': n, 'bytes': done}


def read_manifest(path):
    with zipfile.ZipFile(path) as z:
        m = json.loads(z.read('manifest.json').decode('utf-8'))
    if not isinstance(m, dict) or not isinstance(m.get('main'), dict) or not m['main'].get('dir'):
        raise ValueError('패키지 정보 없음')
    if int(m.get('format', 0)) > FORMAT:
        raise ValueError('새 판에서 만든 패키지 → 프로그램 최신 판 필요')
    return m


def _free(p):
    q, k = p, 2
    while os.path.exists(q):
        q, k = '%s_%d' % (p, k), k + 1
    return q


def unpack(path, parent, progress=None):
    """패키지 → parent\\<프로젝트 이름> (같은 이름이 있으면 _2 · _3 …) → {'main': 폴더, 'pair': 폴더 | '', 'manifest': …}.
    파일 안 경로가 프로젝트 폴더 밖을 가리키면 (.. · 절대 경로 · 드라이브) 그 패키지는 열지 않음."""
    m = read_manifest(path)
    os.makedirs(parent, exist_ok=True)
    dst = {}
    for key in ('main', 'pair'):
        if isinstance(m.get(key), dict) and m[key].get('dir'):
            d = str(m[key]['dir'])
            if not d or d in ('.', '..') or re.search(r'[\\/:*?"<>|]', d):
                raise ValueError('패키지 폴더 이름이 잘못됨')
            dst[d] = _free(os.path.join(parent, d))
    made = []
    try:
        with zipfile.ZipFile(path) as z:
            infos = [i for i in z.infolist() if not i.is_dir() and i.filename != 'manifest.json']
            total = sum(i.file_size for i in infos) or 1
            done = 0
            for i in infos:
                head, _, rel = i.filename.partition('/')
                parts = rel.split('/')
                if head not in dst or not rel or rel.startswith('/') or '\\' in rel or ':' in rel or any(q in ('', '.', '..') for q in parts):
                    raise ValueError('패키지 안 경로가 잘못됨 · ' + i.filename[:80])
                root = dst[head]
                if root not in made:
                    os.makedirs(root); made.append(root)
                out = os.path.join(root, *parts)
                os.makedirs(os.path.dirname(out), exist_ok=True)
                with z.open(i) as src, open(out, 'wb') as fp:
                    while True:
                        buf = src.read(1 << 20)
                        if not buf:
                            break
                        fp.write(buf)
                t = time.mktime(i.date_time + (0, 0, -1))
                os.utime(out, (t, t))
                done += i.file_size
                if progress:
                    progress(done / total)
    except Exception:
        import shutil
        for d in made:                                   # 풀다 만 폴더는 남기지 않음
            shutil.rmtree(d, ignore_errors=True)
        raise
    main = dst[str(m['main']['dir'])]
    if not kind_of(main):
        import shutil
        for d in made:
            shutil.rmtree(d, ignore_errors=True)
        raise ValueError('패키지에 프로젝트가 없음')
    pair = dst.get(str(m['pair']['dir'])) if isinstance(m.get('pair'), dict) else None
    return {'main': main, 'pair': pair if pair and os.path.isdir(pair) else '', 'manifest': m}
