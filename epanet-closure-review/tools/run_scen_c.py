"""동시 사고 검토용 연결관 단독 차단 C1 · C2 실행(run_scen.py 와 같은 방식, 하나씩 차례대로)."""
import sys, re, json
from epaout import run, Out

from workdir import SC
R = SC + r'\run'
SCEN = {
    'C1': ['s2s-3691'],
    'C2': ['s1s-2740'],
}
base = open(R + r'\base.inp', 'rb').read()
m = list(re.finditer(rb'^\[END\]', base, re.M))
assert m, '[END] 없음'
cut = m[-1].start()

# 동시 실행하면 runepanet 임시 파일이 겹쳐 결과가 섞임 → 하나씩 실행
b = Out(R + r'\base.out')
open_base = b.link[:, 4, :] > 2.0
for name, ids in SCEN.items():
    add = b'\r\n[STATUS]\r\n' + b''.join(f' {i}\tClosed\r\n'.encode() for i in ids) + b'\r\n'
    p = f'{R}\\{name}.inp'
    open(p, 'wb').write(base[:cut] + add + base[cut:])
    rc, txt = run(p, f'{R}\\{name}.rpt', f'{R}\\{name}.out')
    last = [l for l in txt.splitlines() if l.strip()][-1:]
    o = Out(f'{R}\\{name}.out')
    st = {i: (float(o.status(i).min()), float(o.status(i).max())) for i in ids}
    ok = all(v[1] <= 2.0 for v in st.values())
    # 차단 관로 외 열림/닫힘 상태가 base 와 달라진 관로(시간별)
    now_open = o.link[:, 4, :] > 2.0
    diff = sorted(set(o.link_ids[j] for j in range(o.nL) if (now_open[:, j] != open_base[:, j]).any()) - set(ids))
    print(name, ids, '종료코드', rc, last, '| 차단 관로 상태(최소,최대)', st, '검사', '통과' if ok else '실패',
          '| 경고 수', o.warn, '| 그 외 열림 상태가 base와 다른 관로', len(diff), diff[:30])
