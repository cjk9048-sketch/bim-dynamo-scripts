"""기존 엑셀 결과(02 엑셀 결과) ↔ 이번 해석(4시) 전수 대조."""
import sys, openpyxl
import numpy as np
from epaout import Out
from workdir import SC, SRC
W = SRC + r'\02 엑셀 결과'
PAIRS = [('현재', 'base'), ('1차cl 관로', 'S1'), ('2차cl 관로', 'S2'), ('3차cl 관로', 'S3'), ('4차cl 관로', 'S4'),
         ('2단계 CL', 'D1'), ('1단계 CL', 'D2')]
K = 4
for fn, sc in PAIRS:
    o = Out(f'{SC}\\run\\{sc}.out')
    wb = openpyxl.load_workbook(f'{W}\\{fn}.xlsx', read_only=True, data_only=True)
    res = []
    for sh, idcol, valcol, getter, idx in [('절점', '절점번호', '압력', lambda i: o.node[K, 2, i], o.nidx),
                                           ('관로', '관로', '유량', lambda i: o.link[K, 0, i], o.lidx)]:
        rows = list(wb[sh].iter_rows(values_only=True))
        h = rows[0]
        ci, cv = h.index(idcol), h.index(valcol)
        d = []
        for r in rows[1:]:
            if r[ci] is None or r[cv] is None or r[ci] not in idx:
                continue
            d.append(abs(float(getter(idx[r[ci]])) - float(r[cv])))
        d = np.array(d)
        res.append(f'{sh} {len(d)}개 최대차 {d.max():.3f} 평균차 {d.mean():.4f}')
    rows = list(wb['저수지'].iter_rows(values_only=True))
    h = rows[0]
    rd = []
    for r in rows[1:]:
        if r[0] and r[0] in o.nidx and r[h.index('유입유량(CMD)')] is not None:
            rd.append(abs(o.node[K, 0, o.nidx[r[0]]] - float(r[h.index('유입유량(CMD)')])))
    res.append(f'저수지 {len(rd)}개 최대차 {max(rd):.2f} ㎥/일')
    print(f'{fn:10s} ↔ {sc:4s}: ' + ' | '.join(res))
