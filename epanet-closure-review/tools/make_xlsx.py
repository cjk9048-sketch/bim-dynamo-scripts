"""결과 엑셀: 수리해석 결과_관로차단 검토.xlsx"""
import sys, json
from openpyxl import Workbook
from openpyxl.styles import Font, Alignment, PatternFill, Border, Side
from openpyxl.utils import get_column_letter

from workdir import SC
OUT = sys.argv[1]
R = json.load(open(SC + r'\out\results.json', encoding='utf-8'))
C = R['case']
CS = ['S1', 'S2', 'S3', 'S4', 'C1', 'C2']
CL = {'S1': '①2단계1열', 'S2': '②2단계2열', 'S3': '③1단계1열', 'S4': '④1단계2열', 'C1': '동시①2단계연결관', 'C2': '동시②1단계연결관'}

F = Font(name='맑은 고딕', size=10)
FB = Font(name='맑은 고딕', size=10, bold=True)
FT = Font(name='맑은 고딕', size=12, bold=True)
HEAD = PatternFill('solid', fgColor='D9E1F2')
SUB = PatternFill('solid', fgColor='EDEDED')
NEG = Font(name='맑은 고딕', size=10, color='C00000')
thin = Side(style='thin', color='808080')
BD = Border(left=thin, right=thin, top=thin, bottom=thin)
CEN = Alignment(horizontal='center', vertical='center', wrap_text=True)
LEFT = Alignment(horizontal='left', vertical='center', wrap_text=True)

wb = Workbook()


def sheet(title):
    ws = wb.create_sheet(title)
    ws.sheet_view.showGridLines = False
    return ws


def put(ws, r, c, v, font=F, fill=None, align=CEN, fmt=None, border=True):
    cell = ws.cell(r, c, v)
    cell.font = font
    cell.alignment = align
    if fill:
        cell.fill = fill
    if border:
        cell.border = BD
    if fmt:
        cell.number_format = fmt
    return cell


def widths(ws, ws_w):
    for i, w in enumerate(ws_w, 1):
        ws.column_dimensions[get_column_letter(i)].width = w

DP = '+0.00;[Red]-0.00;0.00'
DQ = '+#,##0;[Red]-#,##0;0'

# 1. 검토조건
ws = wb.active
ws.title = '검토조건'
ws.sheet_view.showGridLines = False
put(ws, 1, 1, '팔당1(취) 1·2단계 복선화 관로 차단 시 수리해석 검토조건', FT, border=False, align=LEFT)
rows = [
    ('해석 모델', '2030년 수도권광역_장래수요량.inp (2030년 장래수요량)'),
    ('해석 프로그램', 'EPANET 2.2.0 (US EPA), Hazen-Williams 공식, 유량단위 ㎥/일'),
    ('모의 방식', '24시간 연장모의(수리계산 간격 1시간). 수압 = 24시간 중 최저값, 유량 = 일평균'),
    ('공급원', '팔당1(취) 저수지 4개소 : 1-a-001, 1-a-002(1단계), 2-a-001, 2-a-002(2단계)'),
    ('검토 구간', '분기점(s1s-3439) ~ 합류점(s2s-2273) 1·2단계 복선 관로 4열'),
    ('차단 방법', '해당 관로 상태를 Closed로 설정(그 외 입력자료 변경 없음)'),
    ('검증', '현재 해석결과는 기존 「02 엑셀 결과\\현재.xlsx」(4시)와 압력 최대차 0.000m · 관로유량 최대차 0.13㎥/일로 일치. 차단 경우도 기존 1차~4차 cl · 1단계/2단계 CL 엑셀과 압력 최대차 0.03m 이내'),
]
for i, (k, v) in enumerate(rows, 3):
    put(ws, i, 1, k, FB, SUB)
    put(ws, i, 2, v, align=LEFT)
r0 = len(rows) + 5
for j, h in enumerate(['구 분', '경우', '차단 관로', '관경', '연장(m)', '비 고'], 1):
    put(ws, r0, j, h, FB, HEAD)
L = {l['id']: l for l in R['lines']}
LN = ' (분기점~합류점 열 전체 단수와 같음)'
spec = [('1열씩 단수', 'S1', 's2s-2055', '2단계 1열' + LN), ('1열씩 단수', 'S2', 's2s-2056', '2단계 2열' + LN),
        ('1열씩 단수', 'S3', 's1s-2062', '1단계 1열' + LN), ('1열씩 단수', 'S4', 's1s-2875', '1단계 2열' + LN),
        ('동시 사고', 'C1', 's2s-3691', '2단계 연결관(분기점~2단계 복선) 단수 → 2단계 1·2열 동시 단수와 같음'),
        ('동시 사고', 'C2', 's1s-2740', '1단계 연결관(분기점~1단계 복선) 단수 → 1단계 1·2열 동시 단수와 같음')]
seclen = {'s1s-2062': 2757, 's1s-2875': 2758, 's2s-2055': 2805, 's2s-2056': 2805}
for i, (g, k, ids, note) in enumerate(spec, r0 + 1):
    first = ids.split(',')[0].strip()
    put(ws, i, 1, g)
    put(ws, i, 2, C[k]['no'] + ' ' + C[k]['title'])
    put(ws, i, 3, ids)
    put(ws, i, 4, L[first]['diam'])
    put(ws, i, 5, seclen.get(first, L[first]['length']), fmt='#,##0')
    put(ws, i, 6, note, align=LEFT)
widths(ws, [16, 22, 20, 9, 10, 46])

# 2. 유입점 비교
ws = sheet('유입점 비교')
put(ws, 1, 1, '정수장 유입점 수압 · 유량 비교 (현재 대비)', FT, border=False, align=LEFT)
hdr = ['구 분', '유입점', '수압 절점', '유입 방식', '현재'] + [CL[k] for k in CS]
r = 3
put(ws, r, 1, '■ 수압(m) — 24시간 최저', FB, border=False, align=LEFT)
r += 1
for j, h in enumerate(hdr + ['최대 감소'], 1):
    put(ws, r, j, h, FB, HEAD)
for p in R['points']:
    r += 1
    put(ws, r, 1, p['stage']); put(ws, r, 2, p['name']); put(ws, r, 3, p['pnode']); put(ws, r, 4, p['how'])
    pb = p['vals']['base']['p']
    put(ws, r, 5, pb, fmt='0.00')
    for j, k in enumerate(CS, 6):
        put(ws, r, j, p['vals'][k]['p'], fmt='0.00')
    put(ws, r, 12, min(p['vals'][k]['p'] - pb for k in CS), fmt=DP)
r += 1
put(ws, r, 1, '※ 증감(차단 - 현재)', FB, border=False, align=LEFT)
r += 1
for j, h in enumerate(hdr[:4] + [''] + [CL[k] for k in CS], 1):
    put(ws, r, j, h, FB, HEAD)
for p in R['points']:
    r += 1
    put(ws, r, 1, p['stage']); put(ws, r, 2, p['name']); put(ws, r, 3, p['pnode']); put(ws, r, 4, p['how']); put(ws, r, 5, '')
    for j, k in enumerate(CS, 6):
        put(ws, r, j, p['vals'][k]['p'] - p['vals']['base']['p'], fmt=DP)
r += 2
put(ws, r, 1, '■ 유입유량(㎥/일) — 일평균', FB, border=False, align=LEFT)
r += 1
for j, h in enumerate(hdr + ['최대 감소'], 1):
    put(ws, r, j, h, FB, HEAD)
for p in R['points']:
    r += 1
    put(ws, r, 1, p['stage']); put(ws, r, 2, p['name']); put(ws, r, 3, ', '.join(p['flow_links']) or p['pnode']); put(ws, r, 4, p['how'])
    qb = p['vals']['base']['q']
    put(ws, r, 5, qb, fmt='#,##0')
    for j, k in enumerate(CS, 6):
        put(ws, r, j, p['vals'][k]['q'], fmt='#,##0')
    put(ws, r, 12, min(p['vals'][k]['q'] - qb for k in CS), fmt=DQ)
r += 1
put(ws, r, 2, '팔당1(취) 공급량'); put(ws, r, 3, 's1s-2913'); put(ws, r, 4, '저수지 4개소 합')
sup = {n: [l for l in R['lines'] if l['id'] == 's1s-2913'][0]['vals'][n]['q'] for n in ['base'] + CS}
put(ws, r, 5, sup['base'], fmt='#,##0')
for j, k in enumerate(CS, 6):
    put(ws, r, j, sup[k], fmt='#,##0')
put(ws, r, 12, min(sup[k] - sup['base'] for k in CS), fmt=DQ)
put(ws, r, 1, '공급원')
r += 1
put(ws, r, 1, '※ 유입유량 증감(차단 - 현재)', FB, border=False, align=LEFT)
r += 1
for j, h in enumerate(hdr[:4] + [''] + [CL[k] for k in CS], 1):
    put(ws, r, j, h, FB, HEAD)
for p in R['points']:
    r += 1
    put(ws, r, 1, p['stage']); put(ws, r, 2, p['name']); put(ws, r, 3, ', '.join(p['flow_links']) or p['pnode']); put(ws, r, 4, p['how']); put(ws, r, 5, '')
    for j, k in enumerate(CS, 6):
        put(ws, r, j, p['vals'][k]['q'] - p['vals']['base']['q'], fmt=DQ)
widths(ws, [8, 18, 24, 15, 11] + [12] * 6 + [11])

# 3. 최종절점 43
ws = sheet('최종절점 43개소')
put(ws, 1, 1, '팔당1(취) 저수지 4개소 물이 최종 공급되는 절점(수요 절점 · 유입 저수지 · 배수지) 43개소', FT, border=False, align=LEFT)
hdr = ['절점', '종류', '설명', '팔당 원수 비율(%)', '수압 현재(m)'] + ['Δ' + CL[k] for k in CS] + ['유량 현재(㎥/일)'] + ['Δ' + CL[k] for k in CS]
for j, h in enumerate(hdr, 1):
    put(ws, 3, j, h, FB, HEAD)
RDESC = {'s1h-c-002': '고양정수장 유입 저수지(FCV s1h-w-005 하류)', 'sis-c-001': '일산정수장 유입 저수지(sis-1782와 연결)',
         's1h-c-001': '파주정수장 유입 저수지(FCV s1h-w-001 하류)'}
for i, t in enumerate(R['terminals'], 4):
    put(ws, i, 1, t['id']); put(ws, i, 2, t['kind']); put(ws, i, 3, t['desc'] or RDESC.get(t['id'], ''), align=LEFT); put(ws, i, 4, t['frac'] * 100, fmt='0.0')
    pb, qb = t['vals']['base']['p'], t['vals']['base']['q']
    put(ws, i, 5, pb if t['kind'] != '저수지' else '-', fmt='0.00')
    for j, k in enumerate(CS, 6):
        put(ws, i, j, (t['vals'][k]['p'] - pb) if t['kind'] != '저수지' else '-', fmt=DP)
    put(ws, i, 12, qb, fmt='#,##0')
    for j, k in enumerate(CS, 13):
        put(ws, i, j, t['vals'][k]['q'] - qb, fmt=DQ)
put(ws, len(R['terminals']) + 5, 1, '※ 저수지는 수위 고정이므로 수압 대신 유입유량 변화로 표시. 배수지(s1h-T-001)는 4시 기준 유입량.', border=False, align=LEFT)
widths(ws, [22, 7, 40, 10, 10] + [11] * 6 + [13] + [11] * 6)
ws.freeze_panes = 'D4'

# 4. 관로
ws = sheet('관로')
put(ws, 1, 1, '검토 구간 주요 관로 유량 · 유속 · 단위손실수두 (일평균)', FT, border=False, align=LEFT)
hdr = ['관로', 'ID', '관경', '항목', '현재'] + [CL[k] for k in CS]
for j, h in enumerate(hdr, 1):
    put(ws, 3, j, h, FB, HEAD)
r = 3
for l in R['lines']:
    for item, key, fmt in [('유량(㎥/일)', 'q', '#,##0'), ('유속(m/s)', 'v', '0.00'), ('단위손실(m/km)', 'hl', '0.000')]:
        r += 1
        put(ws, r, 1, l['name']); put(ws, r, 2, l['id']); put(ws, r, 3, l['diam']); put(ws, r, 4, item)
        put(ws, r, 5, l['vals']['base'][key], fmt=fmt)
        for j, k in enumerate(CS, 6):
            put(ws, r, j, l['vals'][k][key], fmt=fmt)
r += 2
put(ws, r, 1, '검토구간 손실수두(분기점 s1s-3439 → 합류점 s2s-2273, m)', FB, border=False, align=LEFT)
r += 1
put(ws, r, 4, '손실수두(m)', FB, HEAD)
put(ws, r, 5, R['section_loss']['base'], fmt='0.00')
for j, k in enumerate(CS, 6):
    put(ws, r, j, R['section_loss'][k], fmt='0.00')
widths(ws, [14, 11, 8, 15, 12] + [12] * 6)

# 5. 저수지
ws = sheet('저수지 공급량')
put(ws, 1, 1, '팔당1(취) 저수지 4개소 공급량(㎥/일, 일평균)', FT, border=False, align=LEFT)
hdr = ['저수지', '현재'] + [CL[k] for k in CS]
for j, h in enumerate(hdr, 1):
    put(ws, 3, j, h, FB, HEAD)
for i, s in enumerate(['1-a-001', '1-a-002', '2-a-001', '2-a-002'], 4):
    put(ws, i, 1, s)
    put(ws, i, 2, R['reservoirs']['base'][s], fmt='#,##0')
    for j, k in enumerate(CS, 3):
        put(ws, i, j, R['reservoirs'][k][s], fmt='#,##0')
put(ws, 8, 1, '합 계', FB)
put(ws, 8, 2, R['supply']['base'], FB, fmt='#,##0')
for j, k in enumerate(CS, 3):
    put(ws, 8, j, R['supply'][k], FB, fmt='#,##0')
put(ws, 9, 1, '증 감', FB)
put(ws, 9, 2, '')
for j, k in enumerate(CS, 3):
    put(ws, 9, j, R['supply'][k] - R['supply']['base'], FB, fmt=DQ)
widths(ws, [12] + [13] * 7)

# 6. 밸브
ws = sheet('밸브')
put(ws, 1, 1, '공급구역 내 밸브 결과(유량 = 일평균 절대값, 상태 = 4시)', FT, border=False, align=LEFT)
hdr = ['밸브', '종류', '관경', '설정', '상류', '하류', '설명', '현재 유량', '현재 상태'] + sum([[CL[k] + ' 유량', CL[k] + ' 상태'] for k in CS], [])
for j, h in enumerate(hdr, 1):
    put(ws, 3, j, h, FB, HEAD)
for i, v in enumerate(R['valves'], 4):
    put(ws, i, 1, v['id']); put(ws, i, 2, v['vtype']); put(ws, i, 3, v['diam'], fmt='0'); put(ws, i, 4, v['setting'])
    put(ws, i, 5, v['n1']); put(ws, i, 6, v['n2']); put(ws, i, 7, v['desc'], align=LEFT)
    put(ws, i, 8, v['vals']['base']['q'], fmt='#,##0'); put(ws, i, 9, v['vals']['base']['st'])
    for j, k in enumerate(CS):
        put(ws, i, 10 + 2 * j, v['vals'][k]['q'], fmt='#,##0'); put(ws, i, 11 + 2 * j, v['vals'][k]['st'])
widths(ws, [12, 6, 7, 10, 14, 14, 20, 12, 10] + [12, 10] * 6)
ws.freeze_panes = 'B4'

# 7. 공급구역 절점
ws = sheet('공급구역 절점')
put(ws, 1, 1, f"팔당1(취) 공급구역 절점 {R['zone']['count']:,}개 수압(m, 24시간 최저)", FT, border=False, align=LEFT)
hdr = ['절점', '설명', '관저고(m)', '팔당 원수 비율(%)', '현재'] + [CL[k] for k in CS] + ['최대 감소']
for j, h in enumerate(hdr, 1):
    put(ws, 3, j, h, FB, HEAD)
for i, z in enumerate(R['zone']['nodes'], 4):
    put(ws, i, 1, z['id']); put(ws, i, 2, z['desc'], align=LEFT); put(ws, i, 3, z['elev'], fmt='0.00'); put(ws, i, 4, z['frac'] * 100, fmt='0.0')
    put(ws, i, 5, z['p']['base'], fmt='0.00')
    for j, k in enumerate(CS, 6):
        put(ws, i, j, z['p'][k], fmt='0.00')
    put(ws, i, 12, min(z['p'][k] - z['p']['base'] for k in CS), fmt=DP)
widths(ws, [20, 46, 10, 10, 9] + [11] * 6 + [10])
ws.freeze_panes = 'C4'
ws.auto_filter.ref = f"A3:L{len(R['zone']['nodes']) + 3}"

wb.save(OUT)
print('저장:', OUT)
