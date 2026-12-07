"""문서 끝 문단들의 쪽 · 글자 수 재기. 인자: hwp 경로(사본으로 엶)."""
import sys, shutil, os
from hwpkit import Hwp
sys.stdout.reconfigure(encoding='utf-8')
src = sys.argv[1]
cp = src[:-4] + '_probe.hwp'
shutil.copyfile(src, cp)
w = Hwp()
h = w.h
h.Open(cp, 'HWP', 'forceopen:true')
w.run('MoveDocEnd')
for i in range(6):
    pos = h.GetPos()
    ki = h.KeyIndicator()
    w.run('MoveParaBegin')
    a = h.GetPos()
    w.run('MoveParaEnd')
    b = h.GetPos()
    print('문단', pos[1], '쪽', ki[3] if len(ki) > 3 else ki, '길이', b[2] - a[2])
    w.run('MoveParaBegin')
    if not h.Run('MoveLeft'):
        break
print('쪽 수', h.PageCount)
h.Clear(1)
h.Quit()
os.remove(cp)
