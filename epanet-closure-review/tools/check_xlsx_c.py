"""out\\result.xlsx 를 다시 열어 시트 · 열 머리 · 값을 results.json 과 대조."""
import os, json, openpyxl

from workdir import SC
B = json.load(open(os.path.join(SC, 'out', 'results.json'), encoding='utf-8'))
wb = openpyxl.load_workbook(os.path.join(SC, 'out', 'result.xlsx'))
print('시트', wb.sheetnames)
CS = ['S1', 'S2', 'S3', 'S4', 'C1', 'C2']
for ws in wb:
    for r in range(1, 6):
        v = [c.value for c in ws[r] if c.value is not None]
        if len(v) > 3:
            print(f'[{ws.title}] {r}행 머리', v)
            break
ws = wb['검토조건']
for row in ws.iter_rows(min_row=12, max_row=20, values_only=True):
    if any(row):
        print('  검토조건', row)
bad = 0
n = 0
# 유입점 수압 표(5행~12행) · 유량 표
ws = wb['유입점 비교']
rows = list(ws.iter_rows(values_only=True))
hp = [i for i, r in enumerate(rows) if r[0] == '구 분'][0]
for k, p in enumerate(B['points']):
    r = rows[hp + 1 + k]
    exp = [p['vals']['base']['p']] + [p['vals'][c]['p'] for c in CS]
    for a, b in zip(r[4:11], exp):
        n += 1
        bad += abs(a - b) > 1e-9
    n += 1
    bad += abs(r[11] - min(p['vals'][c]['p'] - p['vals']['base']['p'] for c in CS)) > 1e-9
hq = [i for i, r in enumerate(rows) if r[0] == '구 분'][2]
for k, p in enumerate(B['points']):
    r = rows[hq + 1 + k]
    exp = [p['vals']['base']['q']] + [p['vals'][c]['q'] for c in CS]
    for a, b in zip(r[4:11], exp):
        n += 1
        bad += abs(a - b) > 1e-9
# 최종절점
ws = wb['최종절점 43개소']
rows = list(ws.iter_rows(min_row=4, max_row=3 + len(B['terminals']), values_only=True))
for r, t in zip(rows, B['terminals']):
    assert r[0] == t['id']
    for j, c in enumerate(CS):
        if t['kind'] != '저수지':
            n += 1
            bad += abs(r[5 + j] - (t['vals'][c]['p'] - t['vals']['base']['p'])) > 1e-9
        n += 1
        bad += abs(r[12 + j] - (t['vals'][c]['q'] - t['vals']['base']['q'])) > 1e-9
# 관로 · 손실수두
ws = wb['관로']
rows = list(ws.iter_rows(min_row=4, values_only=True))
k = 0
for l in B['lines']:
    for key in ['q', 'v', 'hl']:
        r = rows[k]
        k += 1
        for j, c in enumerate(['base'] + CS):
            n += 1
            bad += abs(r[4 + j] - l['vals'][c][key]) > 1e-9
sl = [r for r in rows if r[3] == '손실수두(m)'][0]
for j, c in enumerate(['base'] + CS):
    n += 1
    bad += abs(sl[4 + j] - B['section_loss'][c]) > 1e-9
# 저수지
ws = wb['저수지 공급량']
rows = list(ws.iter_rows(min_row=4, max_row=8, values_only=True))
for r in rows[:4]:
    for j, c in enumerate(['base'] + CS):
        n += 1
        bad += abs(r[1 + j] - B['reservoirs'][c][r[0]]) > 1e-9
for j, c in enumerate(['base'] + CS):
    n += 1
    bad += abs(rows[4][1 + j] - B['supply'][c]) > 1e-9
# 밸브
ws = wb['밸브']
rows = list(ws.iter_rows(min_row=4, max_row=3 + len(B['valves']), values_only=True))
for r, v in zip(rows, B['valves']):
    assert r[0] == v['id']
    for j, c in enumerate(CS):
        n += 2
        bad += abs(r[9 + 2 * j] - v['vals'][c]['q']) > 1e-9
        bad += r[10 + 2 * j] != v['vals'][c]['st']
# 공급구역
ws = wb['공급구역 절점']
rows = list(ws.iter_rows(min_row=4, max_row=3 + len(B['zone']['nodes']), values_only=True))
for r, z in zip(rows, B['zone']['nodes']):
    assert r[0] == z['id']
    for j, c in enumerate(['base'] + CS):
        n += 1
        bad += abs(r[4 + j] - z['p'][c]) > 1e-9
print('대조한 값', n, '불일치', bad, '| 공급구역 행', len(rows), '자동필터', ws.auto_filter.ref)
