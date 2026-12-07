"""작업 폴더(run · out · hwp 하위 폴더가 있는 곳).
환경변수 HYD_WORK 가 있으면 그것, 없으면 tools 의 윗 폴더."""
import os

SC = os.environ.get('HYD_WORK') or os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
# 원자료 폴더(수리 모델 · 02 엑셀 결과 · 초안 검토서). 환경변수 HYD_SRC, 없으면 작업 폴더 아래 src
SRC = os.environ.get('HYD_SRC') or os.path.join(SC, 'src')
