import sys, openpyxl, numpy as np
from workdir import SC, SRC
from epaout import Out

o = Out(SC + r'\run\base.out')
print('절점', o.nN, '저수지+배수지', o.nT, '관로', o.nL, '펌프', o.nP, '기간 수', o.nper, '경고', o.warn)
print('보고 시각(시):', [t / 3600 for t in o.times][:5], '...')

for r in ['1-a-001', '1-a-002', '2-a-001', '2-a-002', 's1h-c-001', 'sis-c-001', 's1h-c-002']:
    d = o.demand(r)
    print(f'{r:10s} 유입유량 0시 {d[0]:12.1f}  최소 {d.min():12.1f}  최대 {d.max():12.1f}')
f = o.flow('s1s-2913')
print('s1s-2913 유량 0시', f[0], '최소', f.min(), '최대', f.max())

# 현재.xlsx 과 비교 (절점 압력, 관로 유량)
wb = openpyxl.load_workbook(SRC + r'\02 엑셀 결과\현재.xlsx', read_only=True, data_only=True)
ws = wb['절점']
rows = list(ws.iter_rows(values_only=True))
h = rows[0]
ci, cp = h.index('절점번호'), h.index('압력')
best = {}
diffs = {k: [] for k in range(o.nper)}
miss = 0
for r in rows[1:]:
    nid, p = r[ci], r[cp]
    if nid is None or p is None or nid not in o.nidx:
        miss += 1
        continue
    pp = o.node[:, 2, o.nidx[nid]]
    for k in range(o.nper):
        diffs[k].append(abs(pp[k] - float(p)))
print('엑셀 절점 비교: 못 찾음', miss)
for k in range(o.nper):
    a = np.array(diffs[k])
    print(f'  {o.times[k]/3600:4.0f}시  압력차 평균 {a.mean():8.3f}  최대 {a.max():8.3f}  0.01m 이내 비율 {np.mean(a<0.01):.3f}')
ws = wb['관로']
rows = list(ws.iter_rows(values_only=True))
h = rows[0]
ci, cq = h.index('관로'), h.index('유량')
fd = {k: [] for k in range(o.nper)}
for r in rows[1:]:
    lid, q = r[ci], r[cq]
    if lid is None or q is None or lid not in o.lidx:
        continue
    qq = o.link[:, 0, o.lidx[lid]]
    for k in range(o.nper):
        fd[k].append(abs(qq[k] - float(q)))
for k in [0, 1, 6, 12, 18, 24]:
    if k < o.nper:
        a = np.array(fd[k])
        print(f'  {o.times[k]/3600:4.0f}시  유량차 평균 {a.mean():10.2f}  최대 {a.max():10.2f}  1CMD 이내 비율 {np.mean(a<1):.3f}')
