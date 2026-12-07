"""HWP 표 구조(행 · 열 · 셀 글) 출력. 사용: python hwp_tables.py <hwp>"""
import sys, zlib, struct, olefile
from hwp_text import records, para_text

ole = olefile.OleFileIO(sys.argv[1])
raw = ole.openstream('BodyText/Section0').read()
data = zlib.decompress(raw, -15)
recs = list(records(data))
ti = 0
i = 0
while i < len(recs):
    tag, lv, pl = recs[i]
    if tag == 77:  # TABLE
        rows, cols = struct.unpack_from('<HH', pl, 4)
        ti += 1
        print(f'### 표 {ti}: {rows}행 x {cols}열 (수준 {lv})')
        # 이어지는 셀(LIST_HEADER=72, 같은 수준)
        j = i + 1
        cells = []
        cur = None
        while j < len(recs):
            t2, l2, p2 = recs[j]
            if t2 == 72 and l2 == lv:
                # LIST_HEADER: nparas(2) props(4) [+2] col row colspan rowspan width height
                npara = struct.unpack_from('<h', p2, 0)[0]
                c, r, cs, rs = struct.unpack_from('<HHHH', p2, 8)
                w, h = struct.unpack_from('<II', p2, 16)
                cur = dict(r=r, c=c, rs=rs, cs=cs, w=w, h=h, txt=[])
                cells.append(cur)
            elif l2 <= lv - 1 and t2 in (66, 67):  # 표 밖으로 나감
                break
            elif t2 == 67 and cur is not None:
                cur['txt'].append(para_text(p2).strip())
            elif t2 == 77 and l2 <= lv:
                break
            j += 1
        for c in cells[:80]:
            print(f"  ({c['r']},{c['c']}) 병합{c['rs']}x{c['cs']} 폭{c['w']} 높이{c['h']}: {' / '.join(x for x in c['txt'] if x)[:60]}")
    i += 1
