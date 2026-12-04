"""원본 Delphi 폼(.dfm) 42개 -> src 의 .lfm 으로 다시 만든다.

사용: python tools/convert_forms.py <원본 Delphi_GUI 폴더>
  예) python tools/convert_forms.py "C:/Users/user/Desktop/AI/참고자료/EPANET2.2-2.2.0/Delphi_GUI"

필요: bin/tools/dfm2txt.exe (tools/dfm2txt.pas 를 fpc 로 빌드)
주의: src 의 .lfm 을 덮어쓴다. 손으로 고칠 것은 아래 LFM_FIXES 에 넣는다.
"""
import glob
import os
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.normpath(os.path.join(HERE, '..'))
sys.path.insert(0, HERE)
import txt2lfm  # noqa: E402

NL = '\n'

# 폼별 사후 수정 (파일, 찾을 글, 바꿀 글)
LFM_FIXES = [
    # LCL TControlBar 는 띠(손잡이 포함) 폭을 조금 더 크게 잡아 지도 도구
    # 막대를 둘째 줄로 내린다. 원본처럼 한 줄에 두도록 시작 위치만 민다.
    ('Fmain.lfm',
     '    object MapToolBar: TToolBar' + NL + '      Left = 326' + NL,
     '    object MapToolBar: TToolBar' + NL + '      Left = 340' + NL),
]


def main():
    orig = sys.argv[1]
    exe = os.path.join(ROOT, 'bin', 'tools', 'dfm2txt.exe')
    n = 0
    with tempfile.TemporaryDirectory() as tmp:
        for sub in ('epanet2w', 'components'):
            for dfm in sorted(glob.glob(os.path.join(orig, sub, '*.dfm'))):
                base = os.path.splitext(os.path.basename(dfm))[0]
                txt = os.path.join(tmp, base + '.txt')
                subprocess.check_call([exe, dfm, txt])
                with open(txt, encoding='latin-1') as f:
                    lines = f.read().splitlines()
                text = NL.join(txt2lfm.convert(lines)) + NL
                for fn, a, b in LFM_FIXES:
                    if fn == base + '.lfm':
                        assert text.count(a) == 1, (fn, a)
                        text = text.replace(a, b)
                dst = os.path.join(ROOT, 'src', sub, base + '.lfm')
                with open(dst, 'w', encoding='latin-1', newline='\r\n') as f:
                    f.write(text)
                n += 1
    print('converted', n)


if __name__ == '__main__':
    main()
