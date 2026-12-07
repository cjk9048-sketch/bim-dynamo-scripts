"""검토서 문장 · 표 내용 만들기 (civil-doc: 장표형 명사형 끝맺음, 「•」 → ① → 「-」, △ 감소).
1) 1열씩 단수 ①~④ = S1~S4, 2) 동시 사고 ① = C1(s2s-3691), ② = C2(s1s-2740).
C1 · C2 결과가 아직 없으면 배치 시험용으로 D2 · D1 값을 임시로 씀(PLACEHOLDER=True)."""
import json, sys

from workdir import SC
R = json.load(open(SC + r'\out\results.json', encoding='utf-8'))
PLACEHOLDER = not ('C1' in R['case'] and 'C2' in R['case'])
M = {'C1': 'D2', 'C2': 'D1'} if PLACEHOLDER else {}
P = {p['name']: p for p in R['points']}
L = {l['id']: l for l in R['lines']}
V = {v['id']: v for v in R['valves']}
ORDER5 = ['일산정수장 유입', '고양정수장 유입', '반월정 2단계 유입', '과천가압장 유입', '파주정수장 유입']
ORDER3 = ['고촌정수장 유입', '부평정수장 유입', '광암정수장 유입']
CASES1 = ['S1', 'S2', 'S3', 'S4']
CASES2 = ['C1', 'C2']
CASES = CASES1 + CASES2


def K(k): return M.get(k, k)
def fq(x): return f'{x:,.0f}'
def fp(x): return f'{x:.2f}'
def dq(d): return '-' if abs(d) < 0.5 else (f'△{abs(d):,.0f}' if d < 0 else f'+{d:,.0f}')
def dp(d): return '-' if abs(d) < 0.005 else (f'△{abs(d):.2f}' if d < 0 else f'+{d:.2f}')
def sup(k): return L['s1s-2913']['vals'][K(k)]['q']
def q(n, k): return P[n]['vals'][K(k)]['q']
def p(n, k): return P[n]['vals'][K(k)]['p']
def lq(i, k): return L[i]['vals'][K(k)]['q']
def lv(i, k): return L[i]['vals'][K(k)]['v']
def sl(k): return R['section_loss'][K(k)]
def pct(n, k): return (q(n, k) - q(n, 'base')) / q(n, 'base') * 100


def dpct(n, k):
    v = pct(n, k)
    return '-' if abs(v) < 0.05 else (f'△{abs(v):.1f}%' if v < 0 else f'+{v:.1f}%')


def dia(i):
    d = int(L[i]['diam'].replace('D', ''))
    return f'D{d:,}mm'


def closed(k):
    return {'C1': ['s2s-3691'], 'C2': ['s1s-2740']}[k] if k in CASES2 else R['case'][k]['closed']


# 점검(멈추지 않고 문장에 그대로 반영): FCV 설정유량 공급 여부, 음압 절점
# 분석 절점 = 현재 기준으로 정한 같은 목록(유입점 8 · 최종 절점 43 · 공급구역 1,093)을 모든 경우에 적용
FCV = {'s1h-w-001': '파주정수장', '2-w-004': '과천가압장', '2-w-005': '과천가압장', '2-w-006': '과천가압장', '2-w-007': '과천가압장'}
FCV_FAIL = {k: [(vid, FCV[vid], float(V[vid]['setting']), V[vid]['vals'][K(k)]['q']) for vid in FCV
                if V[vid]['vals'][K(k)]['st'] != '작동'] for k in ['base'] + CASES}
NEG_LIM = -0.005  # 소수 둘째 자리에서 0.00 미만


def neg_nodes(k):
    seen, out = set(), []
    for n in ORDER5 + ORDER3:
        if p(n, k) <= NEG_LIM:
            seen.add(P[n]['pnode'])
            out.append((P[n]['pnode'], n, p(n, k)))
    for t in R['terminals']:
        if t['kind'] == '절점' and t['id'] not in seen and t['vals'][K(k)]['p'] <= NEG_LIM:
            seen.add(t['id'])
            out.append((t['id'], t['desc'], t['vals'][K(k)]['p']))
    for z in R['zone']['nodes']:
        if z['id'] not in seen and z['p'][K(k)] <= NEG_LIM:
            seen.add(z['id'])
            out.append((z['id'], z['desc'], z['p'][K(k)]))
    return sorted(out, key=lambda x: x[2])


NEG = {k: neg_nodes(k) for k in ['base'] + CASES}
sys.path.insert(0, SC + r'\tools')
from epaout import Out  # noqa: E402
_o = Out(SC + r'\run\base.out')
TANKS = set(_o.node_ids[int(i)] for i in _o.tank_idx)
JZ = [z for z in R['zone']['nodes'] if z['id'] not in TANKS]
ZMIN = {k: min(z['p'][K(k)] for z in JZ) for k in ['base'] + CASES}
ZMIN_ID = {k: min(JZ, key=lambda z: z['p'][K(k)])['id'] for k in ['base'] + CASES}


def ok(k):
    return not NEG[k] and not FCV_FAIL[k]


def risk_lines(k):
    out = []
    if NEG[k]:
        i, d, v = NEG[k][0]
        out.append(f'공급구역 내 음압 절점 {len(NEG[k])}개소 발생(최저 {v:.2f}m, {i})')
    for vid, nm, st, qq in FCV_FAIL[k]:
        out.append(f'{nm} 유입 FCV({vid}) 공급량 {fq(qq)}㎥/일로 설정유량 {fq(st)}㎥/일 미달')
    return out

NAME = {'s1s-2062': '1단계 1열', 's1s-2875': '1단계 2열', 's2s-2055': '2단계 1열', 's2s-2056': '2단계 2열',
        's1s-2740': '1단계 연결관', 's2s-3691': '2단계 연결관'}
PARTNER = {'s2s-2055': 's2s-2056', 's2s-2056': 's2s-2055', 's1s-2062': 's1s-2875', 's1s-2875': 's1s-2062'}
NO = {'S1': '①', 'S2': '②', 'S3': '③', 'S4': '④', 'C1': '①', 'C2': '②'}
TITLE = {k: f'{NAME[closed(k)[0]]}({closed(k)[0]}, {dia(closed(k)[0])}) 차단 시' for k in CASES}


def b_common(k):
    out = []
    ds = sup(k) - sup('base')
    out.append(f'검토구간(분기점~합류점) 손실수두 {sl("base"):.2f}m → {sl(k):.2f}m로 증가하여 '
               f'팔당취수장 공급량 {fq(sup("base"))} → {fq(sup(k))}㎥/일({dq(ds)}㎥/일) 감소')
    a, b = '일산정수장 유입', '고양정수장 유입'
    out.append(f'일산정수장 유입 {fq(q(a, "base"))} → {fq(q(a, k))}㎥/일({dq(q(a, k) - q(a, "base"))}㎥/일, {dpct(a, k)}), '
               f'고양정수장 유입 {fq(q(b, "base"))} → {fq(q(b, k))}㎥/일({dq(q(b, k) - q(b, "base"))}㎥/일, {dpct(b, k)}) 감소')
    g = '과천가압장 유입'
    out.append(f'과천가압장 유입 수압 {fp(p(g, "base"))} → {fp(p(g, k))}m({dp(p(g, k) - p(g, "base"))}m) 저하, '
               f'광암정수장 {dp(p("광암정수장 유입", k) - p("광암정수장 유입", "base"))}m, '
               f'부평정수장 {dp(p("부평정수장 유입", k) - p("부평정수장 유입", "base"))}m, '
               f'고촌정수장 {dp(p("고촌정수장 유입", k) - p("고촌정수장 유입", "base"))}m 저하')
    ch = [n for n in ('반월정 2단계 유입', '파주정수장 유입')
          if abs(p(n, k) - p(n, 'base')) >= 0.005 or abs(q(n, k) - q(n, 'base')) >= 0.5]
    if not ch:
        out.append('반월정 2단계 · 파주정수장 유입은 과천가압장 · 일산가압장 하류에 위치하여 수압 · 유량 변화 없음')
    else:
        for n in ch:
            out.append(f'{n.replace(" 유입", "")} 유입 수압 {fp(p(n, "base"))} → {fp(p(n, k))}m({dp(p(n, k) - p(n, "base"))}m), '
                       f'유량 {fq(q(n, "base"))} → {fq(q(n, k))}㎥/일({dq(q(n, k) - q(n, "base"))}㎥/일)')
    return out


def bullets(k):
    c = closed(k)[0]
    if k in CASES1:
        pt = PARTNER[c]
        other = ['s1s-2062', 's1s-2875'] if c.startswith('s2s') else ['s2s-2055', 's2s-2056']
        ostage = '1단계' if c.startswith('s2s') else '2단계'
        first = [f'{NAME[pt]}({pt}) 유량 {fq(lq(pt, "base"))} → {fq(lq(pt, k))}㎥/일(유속 {lv(pt, "base"):.2f} → {lv(pt, k):.2f}m/s), '
                 f'{ostage} 1·2열 유량 열당 {fq(lq(other[0], "base"))} → {fq(lq(other[0], k))}㎥/일'
                 f'(유속 {lv(other[0], "base"):.2f} → {lv(other[0], k):.2f}m/s)로 증가하여 잔여 3열이 분담 송수']
        if ok(k):
            last = ['공급구역 절점 음압 없음 및 FCV 설정유량(과천가압장 370,000㎥/일, 파주정수장 242,000㎥/일) 공급 유지로 '
                    '용수공급 가능한 것으로 판단됨']
        else:
            last = risk_lines(k) + ['차단 시 음압 · 공급량 미달 구간에 대한 용수공급 대책 수립 필요']
    else:
        sout = '2단계' if c == 's2s-3691' else '1단계'
        ostage = '1단계' if sout == '2단계' else '2단계'
        other = ['s1s-2062', 's1s-2875'] if ostage == '1단계' else ['s2s-2055', 's2s-2056']
        conn = 's1s-2740' if ostage == '1단계' else 's2s-3691'
        first = [f'{sout} 1·2열 송수 중단, {ostage} 1·2열 유량 열당 {fq(lq(other[0], "base"))} → {fq(lq(other[0], k))}㎥/일'
                 f'(유속 {lv(other[0], "base"):.2f} → {lv(other[0], k):.2f}m/s)로 증가하여 전량 송수',
                 f'{ostage} 연결관({conn}, {dia(conn)}) 유량 {fq(lq(conn, "base"))} → {fq(lq(conn, k))}㎥/일, '
                 f'유속 {lv(conn, "base"):.2f} → {lv(conn, k):.2f}m/s로 증가']
        if ok(k):
            last = [f'공급구역 절점 음압 없음 및 FCV 설정유량 공급은 유지되나 일산정수장 유입량 {abs(pct("일산정수장 유입", k)):.1f}% 감소 및 '
                    f'{ostage} 연결관 유속 {lv(conn, k):.2f}m/s 발생으로 정수장 공급량 조정 및 연결관 유속 증가에 대한 관로 안정성 검토 필요']
        else:
            last = risk_lines(k) + [f'차단 시 음압 · 공급량 미달 구간에 대한 용수공급 대책 수립 및 {ostage} 연결관 유속 '
                                    f'{lv(conn, k):.2f}m/s 증가에 대한 관로 안정성 검토 필요']
    return first + b_common(k) + last


def case_table(k):
    rows = [['구 분', '유 입 점', '수압(m)', '', '', '유입유량(㎥/일)', '', ''],
            ['', '', '현 재', '차단 시', '증 감', '현 재', '차단 시', '증 감']]
    for i, n in enumerate(ORDER5 + ORDER3):
        g = '검토\n유입점' if i == 0 else ('기타\n정수장' if i == 5 else '')
        rows.append([g, n.replace(' 유입', ''),
                     fp(p(n, 'base')), fp(p(n, k)), dp(p(n, k) - p(n, 'base')),
                     fq(q(n, 'base')), fq(q(n, k)), dq(q(n, k) - q(n, 'base'))])
    rows.append(['공급원', '팔당취수장', '-', '-', '-', fq(sup('base')), fq(sup(k)), dq(sup(k) - sup('base'))])
    merges = [(7, 0, 3, 1), (2, 0, 5, 1), (0, 0, 2, 1), (0, 1, 2, 1), (0, 5, 1, 3), (0, 2, 1, 3)]
    return dict(rows=rows, widths=[20, 31, 19.5, 19.5, 19.5, 20, 20, 20], merges=merges, header=2)


def cond_table():
    rows = [['구 분', '경 우', '차단 관로', '관 경', '비 고']]
    for i, k in enumerate(CASES):
        c = closed(k)[0]
        rows.append([('1열씩 단수' if i == 0 else ('동시 사고' if i == 4 else '')), NO[k], c, dia(c), NAME[c]])
    rows[5][4] = '2단계 연결관(2단계 1·2열 단수)'
    rows[6][4] = '1단계 연결관(1단계 1·2열 단수)'
    return dict(rows=rows, widths=[28, 16, 32, 30, 63], merges=[(5, 0, 2, 1), (1, 0, 4, 1)], header=1)


COND_LINES = [
    '• 수리해석 조건',
    '- 해석모델 : 2030년 수도권광역_장래수요량(EPANET 2.2, Hazen-Williams 공식, 24시간 연장모의)',
    f'- 공 급 원 : 팔당취수장 저수지 4개소(1-a-001 · 1-a-002 · 2-a-001 · 2-a-002), 현재 공급량 {fq(sup("base"))}㎥/일',
    '- 검토관로 : 1·2단계 복선 4열(분기점 s1s-3439 ~ 합류점 s2s-2273, 1단계 D2,200mm×2열 L=2.76km, '
    '2단계 D2,400mm×2열 L=2.81km) 및 1·2단계 연결관(s1s-2740 D2,200mm, s2s-3691 D3,000mm)',
    '- 차단조건 : 검토 경우별 해당 관로 상태 폐쇄(Closed) 적용, 그 외 입력자료는 현재 모델과 동일',
    '- 결과정리 : 수압은 24시간 중 최저값, 유량은 일평균값 적용',
    f'- 분석절점 : 정수장 유입점 8개소, 최종 절점 {len(R["terminals"])}개소, 공급구역 절점 {len(R["zone"]["nodes"]):,}개'
    '(현재 기준으로 정하여 전 경우 동일 절점 적용)',
    '• 검토 경우',
]

T6_HEAD = ['유 입 점', '수압 절점', '유입유량\n(㎥/일)', '수두(m)', '수압(m)', '유입 방식']
HOW = {'일산정수장 유입': '자연유입\n(밸브 개방)', '고양정수장 유입': '자연유입\n(밸브 개방)', '반월정 2단계 유입': '수요량 고정',
       '과천가압장 유입': 'FCV\n370,000㎥/일', '파주정수장 유입': 'FCV\n242,000㎥/일'}
T6_ROWS = [[P[n]['pnode'], fq(q(n, 'base')), fp(P[n]['vals']['base']['h']), fp(p(n, 'base')), HOW[n]] for n in ORDER5]
T6_STAGE = ['1단계', '', '2단계', '', '1단계']
s1 = lq('s1s-2062', 'base') + lq('s1s-2875', 'base')
s2 = lq('s2s-2055', 'base') + lq('s2s-2056', 'base')
T6_NOTES = [
    '※ 수압은 24시간 연장모의 중 최저값, 유입유량은 일평균값이며 수두는 EL.(m) 기준임',
    f'※ 1·2단계 복선 4열은 합류점(s2s-2273)에서 합류하여 각 유입점에는 1단계 {s1 / (s1 + s2) * 100:.1f}%, '
    f'2단계 {s2 / (s1 + s2) * 100:.1f}% 비율로 혼합 공급됨',
    '※ 파주정수장 유입은 일산가압장에서 자양(취) 원수와 혼합되며 팔당취수장 원수 비율은 32.2%임',
]

LINES6 = ['s1s-2062', 's1s-2875', 's2s-2055', 's2s-2056', 's1s-2740', 's2s-3691']


def maxv(k):
    cand = {i: lv(i, k) for i in LINES6}
    i = max(cand, key=cand.get)
    return f'{cand[i]:.2f}\n({NAME[i]})'


def summary_table():
    rows = [['구 분', '차단 관로', '팔당취수장\n공급량', '일산정수장\n유입량', '고양정수장\n유입량', '과천가압장\n유입 수압',
             '음압\n절점', '최대 유속\n(m/s)', '공급\n가능 여부']]

    def negc(k):
        return '없음' if not NEG[k] else f'{len(NEG[k])}개소\n(최저 {NEG[k][0][2]:.2f}m)'
    rows.append(['현 재', '-', fq(sup('base')), fq(q('일산정수장 유입', 'base')), fq(q('고양정수장 유입', 'base')),
                 fp(p('과천가압장 유입', 'base')), negc('base'), maxv('base'), '-'])
    for k in CASES:
        judge = ('가능' if k in CASES1 else '조정 후\n가능') if ok(k) else ('음압 발생' if NEG[k] else '공급량 미달')
        rows.append([('1열 단수 ' if k in CASES1 else '동시 사고 ') + NO[k], closed(k)[0], dq(sup(k) - sup('base')),
                     dq(q('일산정수장 유입', k) - q('일산정수장 유입', 'base')), dq(q('고양정수장 유입', k) - q('고양정수장 유입', 'base')),
                     dp(p('과천가압장 유입', k) - p('과천가압장 유입', 'base')), negc(k), maxv(k), judge])
    return dict(rows=rows, widths=[21.5, 17, 19, 18, 18, 17, 12, 27, 19.5], merges=[], header=1)


SUM_NOTE = ('※ 현재는 해석값, 각 경우는 현재 대비 증감(△ 감소)이며 단위는 유량 ㎥/일, 수압 m임. '
            f'음압 절점은 공급구역 절점 {len(R["zone"]["nodes"]):,}개(전 경우 동일 절점)의 24시간 최저 수압 기준임')


def summary_lines():
    s = {k: sup(k) - sup('base') for k in CASES}
    g = '과천가압장 유입'
    dg = {k: p(g, k) - p(g, 'base') for k in CASES}
    big = min(CASES2, key=lambda k: s[k])
    small = [k for k in CASES2 if k != big][0]
    cb = 's1s-2740' if closed(big)[0] == 's2s-3691' else 's2s-3691'
    bad1 = [NO[k] for k in CASES1 if not ok(k)]
    bad2 = [NO[k] for k in CASES2 if not ok(k)]
    tail1 = '전 유입점 용수공급 가능' if not bad1 else f'{"·".join(bad1)} 경우 음압 · 공급량 미달 발생으로 공급 대책 필요'
    extra = []
    if bad2:
        extra.append(f'• 동시 사고 {"·".join(bad2)} 경우 '
                     + ', '.join(f'음압 절점 {len(NEG[k])}개소(최저 {NEG[k][0][2]:.2f}m)' if NEG[k] else 'FCV 설정유량 미달'
                                 for k in CASES2 if not ok(k))
                     + ' 발생으로 차단 공사 전 해당 구간 용수공급 대책 수립 필요')
    return [
        f'• 1열 단수(①~④) 시 잔여 3열이 분담 송수하여 팔당취수장 공급량은 {dq(max(s[k] for k in CASES1))}~'
        f'{dq(min(s[k] for k in CASES1))}㎥/일 감소하며, 과천가압장 유입 수압 저하는 최대 {abs(min(dg[k] for k in CASES1)):.2f}m로 '
        + tail1,
        '• 2단계 1열 단수(①·②)가 1단계 1열 단수(③·④)보다 영향이 크게 나타났으며, 2단계 관로의 현재 송수량'
        f'(열당 {fq(lq("s2s-2055", "base"))}㎥/일)이 1단계(열당 {fq(lq("s1s-2062", "base"))}㎥/일)보다 많은 데 따른 것으로 판단됨',
        f'• 동시 사고 시 팔당취수장 공급량은 {NAME[closed("C1")[0]]} 차단 {dq(s["C1"])}㎥/일, '
        f'{NAME[closed("C2")[0]]} 차단 {dq(s["C2"])}㎥/일 감소'
        + ('하며, 감소분은 전량 일산 · 고양정수장 유입량 감소로 나타남(그 외 유입점은 현재 유량 유지)'
           if all(sum_match(k) for k in CASES) else ''),
        f'• {NAME[closed(big)[0]]}({closed(big)[0]}) 차단 시 {NAME[cb]}({cb}) 유속 {lv(cb, big):.2f}m/s, 과천가압장 유입 수압 '
        f'{dp(dg[big])}m로 영향이 가장 크므로, 차단 공사 시 일산 · 고양정수장 공급량 조정 및 연결관 유속 증가에 대한 관로 안정성 검토 필요',
        '• 반월정 2단계 · 파주정수장 유입은 과천가압장 · 일산가압장 하류에 위치하여 전 경우 수압 · 유량 변화 없음',
    ] + extra + [
        '※ 세부 결과(최종 절점 43개소, 공급구역 절점 1,093개, 관로 · 밸브 · 저수지)는 별도 「수리해석 결과_관로차단 검토.xlsx」 참조',
    ]


def sum_match(k):
    """공급 감소량 = 일산 + 고양 감소량 (±2㎥/일)."""
    a = sup(k) - sup('base')
    b = (q('일산정수장 유입', k) - q('일산정수장 유입', 'base')) + (q('고양정수장 유입', k) - q('고양정수장 유입', 'base'))
    return abs(a - b) < 2


C = dict(placeholder=PLACEHOLDER, cases1=CASES1, cases2=CASES2, no=NO, titles=TITLE,
         bullets={k: bullets(k) for k in CASES}, tables={k: case_table(k) for k in CASES},
         cond_lines=COND_LINES, cond_table=cond_table(), t6_head=T6_HEAD, t6_rows=T6_ROWS, t6_stage=T6_STAGE, t6_notes=T6_NOTES,
         summary_table=summary_table(), summary_note=SUM_NOTE, summary_lines=summary_lines())
json.dump(C, open(SC + r'\out\content.json', 'w', encoding='utf-8'), ensure_ascii=False, indent=1)

if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8')
    print('임시값(D1·D2) 사용:', PLACEHOLDER, '| 공급구역 일반절점', len(JZ), '최저수압',
          {k: (round(v, 2), ZMIN_ID[k]) for k, v in ZMIN.items()})
    print('음압 절점 수', {k: len(v) for k, v in NEG.items()}, '| FCV 미달', {k: len(v) for k, v in FCV_FAIL.items()},
          '| 감소량 일치', {k: sum_match(k) for k in CASES})
    print('\n'.join(COND_LINES))
    for r in cond_table()['rows']:
        print('   |', ' | '.join(r))
    print('\n'.join(T6_NOTES))
    for k in CASES:
        print(f'\n{NO[k]} {TITLE[k]}')
        for b in bullets(k):
            print('  -', b)
    print('\n3) 검토결과 종합')
    for r in summary_table()['rows']:
        print('   |', ' | '.join(x.replace('\n', '/') for x in r))
    print('\n'.join(summary_lines()))
