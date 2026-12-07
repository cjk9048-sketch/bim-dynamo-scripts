# 관로 차단 수리해석 검토 도구 (EPANET 2.2 · 한글 검토서)

팔당취수장 저수지 4개소(1-a-001 · 1-a-002 · 2-a-001 · 2-a-002) 공급구역에서 1·2단계 복선 관로를 차단했을 때
정수장 유입점 8개소의 수압 · 유량 변화를 해석하고, 한글(HWP) 검토서 초안을 채우는 스크립트 모음.

## 검토 경우
| 구분 | 경우 | 차단 관로 |
|---|---|---|
| 1열 단수 | S1~S4 (①~④) | s2s-2055 · s2s-2056 · s1s-2062 · s1s-2875 |
| 동시 사고(연결관) | C1 (①) · C2 (②) | s2s-3691(2단계 연결관) · s1s-2740(1단계 연결관) |

- 차단 = inp 의 `[STATUS]` 에 `관로ID Closed` 추가
- 결과 기준: 수압 = 24시간 최저값, 유량 = 일평균값, 음압 문턱 -0.005m
- 분석 절점은 모든 경우 동일(유입점 8개소, 최종 절점 43개소, 공급구역 절점 1,093개)

## 폴더
- `HYD_WORK` : 작업 폴더(`run\` 경우별 inp · out, `out\` results.json · 그림 · 엑셀, `hwp\` 초안 사본). 없으면 이 폴더
- `HYD_SRC` : 원자료 폴더(수리 모델 · 02 엑셀 결과 · 초안 검토서). 없으면 `HYD_WORK\src`
- 수리 모델 · 결과 · 검토서는 저장소에 올리지 않음(공개 저장소)

## 차례
1. `run_scen.py` · `run_scen_c.py` — 경우별 inp 만들기 + runepanet 실행(32비트라 하나씩 차례대로)
2. `build_results.py` — .out 읽어 `out\results.json` (`epaout.py` 가 .out 해석)
3. `trace_zone.py` · `terminals.py` · `topo.py` · `route.py` — 공급구역 · 최종 절점 · 관로 경로
4. `fig_map.py` · `fig_schem.py` — 검토 구간 지도 · 모식도 그림
5. `content.py`(상세) · `content2.py`(간략 보고서형) — 문장 · 표 내용 json
6. `fill2_hwp.py 출력.hwp 쪽그림폴더` — 간략 보고서형으로 초안 사본 채우기(현행) · `fill_hwp.py` 는 상세판
7. `make_xlsx.py 출력.xlsx` — 결과 엑셀
8. 대조: `xcheck.py` · `xcheck_c.py` · `check_*.py` (02 엑셀 결과와 비교), `hwp_render.py` (쪽 그림)

## 한글 COM 주의(실측)
- 문단 여백 값은 짝수만(홀수는 약 5배로 잘못 들어감)
- 표 `ColWidth` 는 칸 안쪽 여백을 뺀 값
- 칸 합치기는 아래 · 오른쪽부터(칸 번호가 밀림)
- 쪽 그림(`CreatePageImage`)은 bmp, 먼저 `MoveDocBegin`
- 칸 테두리 · 배경은 `CellBorderFill` (초안 표 서식: 머리줄 배경 242,242,242 · 바깥 좌우 줄 없음 · 머리줄 아래 이중선)
