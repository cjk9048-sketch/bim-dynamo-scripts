"""보강판 내용: 간략판(content2) + 요약 1줄 · 분석절점 1줄 · 3) 검토결과 종합(종합표 · 유속/손실수두 표 · 해석 2줄 · 엑셀 참조)."""
import json, sys
import content as K
import content2 as B
from workdir import SC

S, CC = K.CASES1, K.CASES2
ALLK = ['base'] + K.CASES
okall = all(K.ok(k) for k in ALLK)
VL = ['s1s-2062', 's1s-2875', 's2s-2055', 's2s-2056', 's1s-2740', 's2s-3691', 's1s-2913']
NM = dict(K.NAME, **{'s1s-2913': '공통관'})
assert set(K.LINES6) == set(VL[:6])


def vel_table():
    hd = ['관 로', '현 재'] + [f'{K.NO[k]}\n{K.closed(k)[0]}' if k in S else f'동시 {K.NO[k]}\n{K.closed(k)[0]}' for k in K.CASES]
    rows, hl = [hd], []
    for r, i in enumerate(VL):
        row = [f'{NM[i]}\n{i} · {K.dia(i)}']
        for k in ALLK:
            row.append('차단' if i in K.closed(k) else f'{K.lv(i, k):.2f}')
        rows.append(row)
    rows.append(['검토구간\n손실수두(m)'] + [f'{K.sl(k):.2f}' for k in ALLK])
    for c, k in enumerate(ALLK):   # 경우별 최대 유속(검토관로 6개 기준) 빨간 글씨
        vmax = max(K.lv(i, k) for i in K.LINES6)
        hl += [(1 + r, 1 + c) for r, i in enumerate(VL[:6]) if abs(K.lv(i, k) - vmax) < 1e-9]
    w0 = 37
    return dict(rows=rows, widths=[w0] + [(169 - w0) / len(ALLK)] * len(ALLK), merges=[], header=1, hl=hl)


st = K.summary_table()
gap = abs(K.lq('s2s-2055', 'base') - K.lq('s2s-2056', 'base')) < 1000 and abs(K.lq('s1s-2062', 'base') - K.lq('s1s-2875', 'base')) < 1000
d2 = round(K.lq('s2s-2055', 'base') / 1000)
d1 = round(K.lq('s1s-2062', 'base') / 1000)
assert gap and d2 == round(K.lq('s2s-2056', 'base') / 1000) and d1 == round(K.lq('s1s-2875', 'base') / 1000)
s_ = {k: K.sup(k) - K.sup('base') for k in K.CASES}
assert min(s_[k] for k in ('S1', 'S2')) < min(s_[k] for k in ('S3', 'S4'))  # 2단계 단수 영향이 더 큼

C3 = dict(B.C2)
if okall:
    C3['box'] = B.C2['box'] + ['• **공급구역 절점 1,093개 음압 없음**, FCV 설정유량(과천 · 파주) 공급 유지']
C3['cond'] = [s for s in B.C2['cond'] if '(결과정리)' not in s]
C3['cond'].insert(2, '• **(결과정리)** 수압 24시간 최저값 · 유량 일평균값')
C3['cond'].insert(3, f'• **(분석절점)** 유입점 8개소 · 최종 절점 43개소 · 공급구역 절점 {len(K.R["zone"]["nodes"]):,}개(전 경우 동일)')
C3.update(
    sum_head='**3) 검토결과 종합**',
    sum_t1='• 경우별 공급량 · 수압 변화 및 공급 가능 여부',
    sum_table=st,
    sum_note=('※ 각 경우는 현재 대비 증감(△ 감소, 반올림 전 값으로 계산), 단위 유량 ㎥/일 · 수압 m. 음압 절점은 공급구역 절점 '
              f'{len(K.R["zone"]["nodes"]):,}개(전 경우 동일)의 24시간 최저 수압 기준, 최대 유속은 검토관로 6개(복선 4열 · 연결관 2개) 중 최대값'),
    sum_t2='• 검토관로 유속(m/s) 및 검토구간 손실수두',
    vel_table=vel_table(),
    vel_note='※ 유속 · 손실수두 일평균, 손실수두는 분기점(s1s-3439) ~ 합류점(s2s-2273) 수두차, 0.00은 연결관 차단으로 통수 없음, 빨간 글씨는 경우별 최대 유속',
    sum_lines=[
        f'• 2단계 1열 단수(①②)가 1단계 1열 단수(③④)보다 영향이 큼(현재 열당 송수량 2단계 {d2}천㎥/일 > 1단계 {d1}천㎥/일)',
    ] + ([
        '• 동시 사고 시 공급 감소분은 전량 일산 · 고양정수장 유입량 감소로 나타나며 그 외 유입점은 현재 유량 유지',
    ] if all(K.sum_match(k) for k in K.CASES) else []) + [
        '※ 세부 결과(최종 절점 43개소 · 공급구역 절점 1,093개 · 관로 · 밸브)는 「수리해석 결과_관로차단 검토.xlsx」 참조',
    ],
)
json.dump(C3, open(SC + r'\out\content3.json', 'w', encoding='utf-8'), ensure_ascii=False, indent=1)

if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8')
    print(C3['box'][-1])
    print(C3['cond'])
    for t in ('sum_table', 'vel_table'):
        print('[%s] 강조 %s' % (t, C3[t].get('hl')))
        for r in C3[t]['rows']:
            print('   |', ' | '.join(x.replace('\n', ' ') for x in r))
    print(C3['sum_note'])
    print(C3['vel_note'])
    for s in C3['sum_lines']:
        print(s)
