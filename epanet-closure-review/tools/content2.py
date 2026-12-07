"""간략 보고서형(온산공단 기술지원 결과 형식) 내용 만들기. ** = 굵게, ^^ = 빨간 굵게."""
import json, re, sys
import content as K  # 값 · 표기 함수(같은 results.json)

SC = K.SC
assert not K.PLACEHOLDER
S, CC = K.CASES1, K.CASES2
P5, P3 = K.ORDER5, K.ORDER3
fq, fp, dq, dp = K.fq, K.fp, K.dq, K.dp


def pct_sup(k):
    return (K.sup(k) - K.sup('base')) / K.sup('base') * 100


ALL = P5 + P3
FLOW_CHG = [n for n in ALL if any(abs(K.q(n, k) - K.q(n, 'base')) >= 0.5 for k in S + CC)]
FLOW_FIX = [n for n in ALL if n not in FLOW_CHG]
assert FLOW_CHG == ['일산정수장 유입', '고양정수장 유입'], FLOW_CHG


def big_table(cases):
    hd = ['구 분', '유 입 점', '현 재'] + [f'{K.NO[k]} {K.closed(k)[0]}' if k in S else f'동시 {K.NO[k]} {K.closed(k)[0]}' for k in cases]
    nc = len(cases)
    w0 = [14, 31, 19]
    wk = (169 - sum(w0)) / nc
    sep = ' ' if wk >= 40 else '\n'   # 칸이 넓으면 증감을 한 줄에

    def cell(v, d, fmt, dfmt, eps):
        return fmt(v) if abs(d) < eps else f'{fmt(v)}{sep}({dfmt(d)})'

    rows = [hd]
    hl = []
    for i, n in enumerate(ALL):
        r = ['수압\n(m)' if i == 0 else '', n.replace(' 유입', ''), fp(K.p(n, 'base'))]
        for k in cases:
            d = K.p(n, k) - K.p(n, 'base')
            r.append(cell(K.p(n, k), d, fp, dp, 0.005))
        rows.append(r)
    flows = [('팔당취수장(공급)', lambda k: K.sup(k))] + [(n.replace(' 유입', ''), (lambda nn: (lambda k: K.q(nn, k)))(n))
                                                     for n in FLOW_CHG]
    for j, (lab, f) in enumerate(flows):
        r = ['유량\n(㎥/일)' if j == 0 else '', lab, fq(f('base'))]
        for k in cases:
            r.append(cell(f(k), f(k) - f('base'), fq, dq, 0.5))
        rows.append(r)
    # 경우마다 수압 저하가 가장 큰 칸 · 유량 감소가 가장 큰 유입점 칸 강조
    for ci, k in enumerate(cases):
        drops = [round(K.p(n, k) - K.p(n, 'base'), 2) for n in P5 + P3]
        m = min(drops)
        hl += [(1 + i, 3 + ci) for i, v in enumerate(drops) if v == m and m < 0]
    npres = len(ALL)
    merges = [(1 + npres, 0, len(flows), 1), (1, 0, npres, 1)]
    widths = w0 + [wk] * nc
    return dict(rows=rows, widths=widths, merges=merges, header=1, hl=hl)


def one_liner(k):
    c = K.closed(k)[0]
    ds = K.sup(k) - K.sup('base')
    g = '과천가압장 유입'
    dg = K.p(g, k) - K.p(g, 'base')
    if k in S:
        tail = '**용수공급 가능**' if K.ok(k) else '^^음압 · 공급량 미달 발생^^'
        return f' **{K.NAME[c]}({c}) 차단** : 팔당취수장 공급량 {dq(ds)}㎥/일, 과천가압장 수압 {dp(dg)}m ⇨ {tail}'
    ostage = '1단계' if c == 's2s-3691' else '2단계'
    conn = 's1s-2740' if c == 's2s-3691' else 's2s-3691'
    tail = '**공급량 조정 필요**' if K.ok(k) else '^^음압 · 공급량 미달 발생^^'
    return (f' **{K.NAME[c]}({c}) 차단** : {ostage} 1·2열 전량 송수({ostage} 연결관 유속 ^^{K.lv(conn, k):.2f}m/s^^), '
            f'공급량 {dq(ds)}㎥/일 ⇨ {tail}')


s_rng = (min(abs(pct_sup(k)) for k in S), max(abs(pct_sup(k)) for k in S))
il = '일산정수장 유입'
c_il = max(abs(K.pct(il, k)) for k in CC)
kbig = max(CC, key=lambda k: abs(K.pct(il, k)))
conn_big = 's1s-2740' if K.closed(kbig)[0] == 's2s-3691' else 's2s-3691'
v_big = K.lv(conn_big, kbig)
okS = all(K.ok(k) for k in S)
okC = all(K.ok(k) for k in CC)
NOTE = ('※ 괄호는 현재 대비 증감(△ 감소, 반올림 전 값으로 계산), 빨간 글씨는 경우별 수압 저하 최대 지점임. '
        + ' · '.join(n.replace('정수장 유입', '').replace('가압장 유입', '가압장').replace(' 유입', '') for n in FLOW_FIX)
        + ' 유입유량은 전 경우 변화 없음(수요량 고정 · FCV 유량제어)')


def t6_pnode(s):
    if '과천가압장' in s:
        return '2단계\n과천가압장\n유입압력'
    return s


def t6_how(s):
    return re.sub(r'FCV\n([\d,]+)㎥/일', lambda m: f'FCV\n{int(m.group(1).replace(",", "")) // 1000}천㎥/일', s)

C2 = dict(
    box=[
        f'• **1열 단수(①~④)** 시 잔여 3열 분담 송수로 팔당취수장 공급량 △{s_rng[0]:.1f}~{s_rng[1]:.1f}% 감소, '
        + ('**전 유입점 용수공급 가능**' if okS else '^^음압 · 공급량 미달 발생^^'),
        f'• **연결관 차단(동시 사고)** 시 ' + ('음압은 없으나 ' if okC else '^^음압 발생^^, ')
        + f'일산정수장 유입량 최대 △{c_il:.1f}% 감소, {K.NAME[conn_big]} 유속 {v_big:.2f}m/s 발생 '
        '⇨ **공급량 조정 및 관로 안정성 검토 필요**',
    ],
    cond=[
        '• **(해석모델)** 2030년 수도권광역_장래수요량(EPANET 2.2)',
        f'• **(공 급 원)** 팔당취수장 저수지 4개소, 공급량 {fq(K.sup("base"))}㎥/일',
        '• **(결과정리)** 수압 24시간 최저값 · 유량 일평균값(유입점 8개소, 전 경우 동일 절점)',
        '• **(검토경우)** 1열 단수 ①~④ 4개 경우, 동시 사고(연결관 차단) ①② 2개 경우',
    ],
    t6_head=K.T6_HEAD,
    t6_rows=[[t6_pnode(r[0].replace('유입압력', '\n유입압력') if r[0].endswith('유입압력') and r[0] != '유입압력' else r[0])]
             + r[1:4] + [t6_how(r[4])] for r in K.T6_ROWS],
    t6_stage=K.T6_STAGE,
    t6_note=('※ 수두 EL.(m) 기준, 각 유입점은 1단계 43.4% · 2단계 56.6% 혼합 공급'
             '(파주정수장은 일산가압장에서 자양(취) 원수와 혼합, 팔당 원수 32.2%)'),
    one={k: one_liner(k) for k in S + CC},
    no=K.NO, cases1=S, cases2=CC,
    table1=big_table(S), table2=big_table(CC), note=NOTE,
    res1='• **(검토결과)** 잔여 3열 분담 송수로 공급구역 음압 없이 **전 유입점 용수공급 가능**'
    if okS else '• **(검토결과)** ^^음압 · 공급량 미달 발생^^으로 공급 대책 필요',
    res2=(f'• **(검토결과)** 공급구역 음압은 없으나 일산정수장 유입량 최대 △{c_il:.1f}% 감소 및 {K.NAME[conn_big]} 유속 '
          f'{v_big:.2f}m/s 발생으로 **정수장 공급량 조정 및 연결관 안정성 검토 필요**')
    if okC else '• **(검토결과)** ^^음압 발생^^으로 차단 공사 전 용수공급 대책 수립 필요',
)
json.dump(C2, open(SC + r'\out\content2.json', 'w', encoding='utf-8'), ensure_ascii=False, indent=1)

if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8')
    for s in C2['box'] + C2['cond']:
        print(s)
    for k in S + CC:
        print(K.NO[k], C2['one'][k])
    for t in ('table1', 'table2'):
        print('[%s] 강조칸 %s' % (t, C2[t]['hl']))
        for r in C2[t]['rows']:
            print('   |', ' | '.join(x.replace('\n', ' ') for x in r))
    print(C2['note'])
    print(C2['res1'])
    print(C2['res2'])
    print(C2['t6_rows'])
