"""패키지 파일 (.aerosite) 시험: 묶기 → 풀기 → 파일이 그대로인지 · 중간 파일 빼기 · 나쁜 경로 거절 (JACK 1214).

    python -X utf8 viewer_test\\check_package.py 프로젝트폴더 [짝폴더] 작업폴더
"""
import hashlib
import json
import os
import sys
import time
import zipfile

sys.path.insert(0, os.path.abspath(os.path.join(os.path.dirname(__file__), '..')))
from roadview import package as P  # noqa: E402

A = [os.path.abspath(x) for x in sys.argv[1:]]
PROJ, PAIR, TMP = (A[0], A[1], A[2]) if len(A) > 2 else (A[0], None, A[1])
FAIL = []


def ok(name, cond, val=None):
    if not cond:
        FAIL.append(name)
    print(('통과 ' if cond else '실패 ') + name + ('' if val is None else ' · ' + json.dumps(val, ensure_ascii=False, default=str)[:240]))


def tree(folder, with_work=False):
    out = {}
    for p, rel in P._files(folder, with_work):
        h = hashlib.md5()
        with open(p, 'rb') as fp:
            for b in iter(lambda: fp.read(1 << 20), b''):
                h.update(b)
        out[rel] = h.hexdigest()
    return out


os.makedirs(TMP, exist_ok=True)
pk = os.path.join(TMP, '시험' + P.EXT)
os.makedirs(os.path.join(PROJ, 'work'), exist_ok=True)                 # 중간 파일이 빠지는지 보려고 표시 파일 하나
mark = os.path.join(PROJ, 'work', '_패키지시험_표시.txt')
made_mark = not os.path.exists(mark)
open(mark, 'w').write('x')
try:
    t = time.time(); r = P.pack(PROJ, pk, pair=PAIR); t_pack = time.time() - t
    n0, b0 = P.size_of(PROJ); n1, b1 = P.size_of(PAIR) if PAIR else (0, 0)
    ok('묶기: 파일 수 · 크기 = 폴더와 같음', r['files'] == n0 + n1 and r['bytes'] == b0 + b1, [r, round(t_pack, 1)])
    ok('파일 하나 · 크기 ≈ 폴더', os.path.isfile(pk) and not os.path.exists(pk + '.part') and abs(os.path.getsize(pk) - r['bytes']) < 0.02 * r['bytes'] + 1e6,
       round(os.path.getsize(pk) / 1e6, 1))
    m = P.read_manifest(pk)
    ok('정보: 종류 · 짝', m['main']['kind'] == P.kind_of(PROJ) and (bool(m['pair']) == bool(PAIR)), m)
    with zipfile.ZipFile(pk) as z:
        names = z.namelist()
    ok('중간 파일 (work) 안 들어감', not any('/work/' in n for n in names))
    t = time.time(); u = P.unpack(pk, os.path.join(TMP, '받음')); t_un = time.time() - t
    ok('풀기: 프로젝트 폴더', P.kind_of(u['main']) == P.kind_of(PROJ) and os.path.exists(os.path.join(u['main'], 'index.html')), [u['main'], round(t_un, 1)])
    ok('풀기: 파일 내용이 그대로 (main)', tree(u['main']) == tree(PROJ))
    if PAIR:
        ok('풀기: 짝도 그대로', bool(u['pair']) and tree(u['pair']) == tree(PAIR), u['pair'])
    u2 = P.unpack(pk, os.path.join(TMP, '받음'))
    ok('같은 이름이 있으면 _2', u2['main'] != u['main'] and u2['main'].endswith('_2'), u2['main'])
    r2 = P.pack(PROJ, os.path.join(TMP, '시험_중간포함' + P.EXT), with_work=True)
    with zipfile.ZipFile(os.path.join(TMP, '시험_중간포함' + P.EXT)) as z:
        ok('중간 파일 포함 선택 → work 들어감', any('/work/' in n for n in z.namelist()) and r2['files'] > n0, r2)
    # 나쁜 패키지: 폴더 밖 경로 · 정보 없음 · ZIP 아님
    bad = os.path.join(TMP, '나쁨' + P.EXT)
    for label, entry in (('.. 경로', m['main']['dir'] + '/../../밖.txt'), ('모르는 폴더', '딴폴더/a.txt'), ('드라이브 경로', m['main']['dir'] + '/C:/a.txt')):
        with zipfile.ZipFile(bad, 'w') as z:
            z.writestr('manifest.json', json.dumps({'format': 1, 'main': m['main'], 'pair': None}))
            z.writestr(m['main']['dir'] + '/index.html', 'x'); z.writestr(entry, 'x')
        before = set(os.listdir(os.path.join(TMP, '받음')))
        try:
            P.unpack(bad, os.path.join(TMP, '받음')); res = '열림'
        except ValueError as ex:
            res = str(ex)
        ok('나쁜 패키지 거절 (%s) · 풀다 만 폴더 안 남음' % label, res != '열림' and set(os.listdir(os.path.join(TMP, '받음'))) == before
           and not os.path.exists(os.path.join(TMP, '밖.txt')), res)
    open(bad, 'w').write('zip 아님')
    try:
        P.unpack(bad, os.path.join(TMP, '받음')); res = '열림'
    except (ValueError, zipfile.BadZipFile, KeyError) as ex:
        res = type(ex).__name__
    ok('ZIP 아닌 파일 거절', res != '열림', res)
finally:
    if made_mark:
        os.remove(mark)
        if not os.listdir(os.path.join(PROJ, 'work')):
            os.rmdir(os.path.join(PROJ, 'work'))
print('== %d 실패' % len(FAIL), FAIL)
sys.exit(1 if FAIL else 0)
