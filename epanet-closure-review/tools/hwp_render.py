"""한글 파일 쪽 그림 만들기. 인자: 원본 경로, 출력 폴더 (원본은 사본으로 열기)."""
import sys, os, shutil, glob
from hwpkit import Hwp
from PIL import Image
src, outd = sys.argv[1], sys.argv[2]
os.makedirs(outd, exist_ok=True)
cp = os.path.join(outd, 'copy.hwp')
shutil.copyfile(src, cp)
w = Hwp()
h = w.h
h.Open(cp, 'HWP', 'forceopen:true')
w.run('MoveDocBegin')
n = w.page_images(outd)
h.Clear(1)
h.Quit()
for p in sorted(glob.glob(os.path.join(outd, '*.bmp'))):
    Image.open(p).convert('RGB').save(p[:-4] + '.png')
print('쪽 수', n)
