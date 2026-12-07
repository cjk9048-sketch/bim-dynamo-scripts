import sys, openpyxl, re
from workdir import SRC

W = SRC + r'\02 엑셀 결과'
IDS = ['s2s-2055', 's2s-5724', 's2s-2056', 's2s-5621', 's1s-2062', 's1s-5533', 's1s-2875', 's1s-5598', 's2s-3691', 's1s-2740']


def links(fn):
    wb = openpyxl.load_workbook(f'{W}\\{fn}.xlsx', read_only=True, data_only=True)
    rows = list(wb['관로'].iter_rows(values_only=True))
    h = rows[0]
    d = {}
    for r in rows[1:]:
        if r[0] is None:
            continue
        d[r[0]] = dict(zip(h, r))
    return d

base = links('현재')
print('현재 관로 수', len(base))
for fn in ['1차cl 관로', '2차cl 관로', '3차cl 관로', '4차cl 관로', '1단계 CL', '2단계 CL']:
    d = links(fn)
    closed = [k for k, v in d.items() if str(v.get('상태', '')).lower().startswith('clos') or str(v.get('초기상태', '')).upper() == 'CLOSED']
    gone = [k for k in base if k not in d]
    zero = [k for k, v in d.items() if v.get('유량') is not None and abs(float(v['유량'])) < 1e-3 and k in base and abs(float(base[k]['유량'] or 0)) > 1]
    print(f'== {fn}: 관로 {len(d)}  닫힘 {closed[:10]}  빠진 관로 수 {len(gone)} 예 {gone[:8]}  유량0 된 관로 {zero[:10]}')
    print('   목록 관로 상태/유량:', {i: (d[i].get('상태'), round(float(d[i]['유량']), 1)) if i in d else '없음' for i in IDS})

print('현재 목록 관로:', {i: (base[i].get('상태'), base[i].get('관경'), round(float(base[i]['유량']), 1), base[i].get('상류절점'), base[i].get('하류절점'), base[i].get('설명')) if i in base else '없음' for i in IDS})
