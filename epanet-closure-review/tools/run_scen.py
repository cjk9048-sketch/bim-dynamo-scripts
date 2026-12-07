"""경우별 inp 만들기 + runepanet 병렬 실행."""
import sys, os, re, json
from concurrent.futures import ThreadPoolExecutor
from epaout import run

from workdir import SC
R = SC + r'\run'
SCEN = {
    'S1': ['s2s-2055'],
    'S2': ['s2s-2056'],
    'S3': ['s1s-2062'],
    'S4': ['s1s-2875'],
    'D1': ['s1s-2062', 's1s-2875'],
    'D2': ['s2s-2055', 's2s-2056'],
}
base = open(R + r'\base.inp', 'rb').read()
m = list(re.finditer(rb'^\[END\]', base, re.M))
assert m, '[END] 없음'
cut = m[-1].start()


def job(name):
    ids = SCEN[name]
    add = b'\r\n[STATUS]\r\n' + b''.join(f' {i}\tClosed\r\n'.encode() for i in ids) + b'\r\n'
    p = f'{R}\\{name}.inp'
    open(p, 'wb').write(base[:cut] + add + base[cut:])
    rc, txt = run(p, f'{R}\\{name}.rpt', f'{R}\\{name}.out')
    last = [l for l in txt.splitlines() if l.strip()][-1:]
    return name, rc, last

# 동시 실행하면 runepanet 임시 파일이 겹쳐 결과가 섞임 → 하나씩 실행
from epaout import Out
ALL = sorted(set(i for v in SCEN.values() for i in v))
for name in SCEN:
    name, rc, last = job(name)
    o = Out(f'{R}\\{name}.out')
    closed = [i for i in ALL if o.status(i).max() <= 2.0]
    ok = sorted(closed) == sorted(SCEN[name])
    print(name, SCEN[name], '종료코드', rc, last, '| 닫힌 관로', closed, '검사', '통과' if ok else '실패')
json.dump(SCEN, open(SC + r'\out\scen.json', 'w'), indent=1)
