"""두 폴더의 같은 이름 PNG 를 픽셀로 견준다(원본 ↔ 이식판).

사용: python -X utf8 tools/imgdiff.py <원본 폴더> <이식판 폴더> <출력 폴더>
     (CROP_TOP=31 을 주면 MDI 자식 창의 제목 막대를 빼고 견줌)
각 그림마다: 크기 · 다른 픽셀 수 · 다른 곳을 둘러싼 상자, 그리고
<이름>_cmp.png (왼쪽 원본 · 가운데 이식판 · 오른쪽 차이(빨강, 구조 차이는 파랑)) 를 만든다.
«구조 차이» = 둘레 1px 안에 비슷한 색이 없는 픽셀 수(안티앨리어싱 차이는 빠짐).
"""
import glob
import os
import sys

from PIL import Image, ImageChops


def compare(a_path, b_path, out_path):
    a = Image.open(a_path).convert('RGB')
    b = Image.open(b_path).convert('RGB')
    # 창 제목 막대(활성/비활성 색이 다름)를 빼고 견줄 때: 환경 변수 CROP_TOP=픽셀
    top = int(os.environ.get('CROP_TOP', '0'))
    if top:
        a = a.crop((0, top, a.width, a.height))
        b = b.crop((0, top, b.width, b.height))
    w, h = max(a.width, b.width), max(a.height, b.height)
    pa = Image.new('RGB', (w, h), (255, 0, 255))
    pb = Image.new('RGB', (w, h), (255, 0, 255))
    pa.paste(a, (0, 0))
    pb.paste(b, (0, 0))
    d = ImageChops.difference(pa, pb).convert('L').point(
        lambda v: 255 if v else 0)
    n = sum(1 for v in d.getdata() if v)
    box = d.getbbox()
    red = Image.new('RGB', (w, h), (255, 255, 255))
    red.paste((255, 0, 0), mask=d)
    # 구조 차이: 한쪽 픽셀 둘레 1px 안에 색이 비슷한(채널 차 합 < 96) 픽셀이
    # 다른 쪽에 없는 것(안티앨리어싱 · 반 픽셀 어긋남은 세지 않음)
    import numpy as np
    A = np.asarray(pa, dtype=np.int16)
    B = np.asarray(pb, dtype=np.int16)

    def lonely(P, Q):
        best = np.full(P.shape[:2], 9999, dtype=np.int16)
        Qp = np.pad(Q, ((1, 1), (1, 1), (0, 0)), mode='edge')
        for dy in (0, 1, 2):
            for dx in (0, 1, 2):
                S = Qp[dy:dy + P.shape[0], dx:dx + P.shape[1]]
                best = np.minimum(best, np.abs(P - S).sum(axis=2))
        return best >= 96
    m = lonely(A, B) | lonely(B, A)
    global STRUCT
    STRUCT = int(m.sum())
    red.paste((0, 0, 255), mask=Image.fromarray((m * 255).astype('uint8')))
    cmp_img = Image.new('RGB', (w * 3 + 8, h), (0, 0, 0))
    cmp_img.paste(pa, (0, 0))
    cmp_img.paste(pb, (w + 4, 0))
    cmp_img.paste(red, (2 * w + 8, 0))
    cmp_img.save(out_path)
    return a.size, b.size, n, box


def main():
    da, db, out = sys.argv[1:4]
    os.makedirs(out, exist_ok=True)
    for pa in sorted(glob.glob(os.path.join(da, '*.png'))):
        name = os.path.basename(pa)
        pb = os.path.join(db, name)
        if not os.path.exists(pb):
            print('%-16s 이식판 없음' % name)
            continue
        sa, sb, n, box = compare(
            pa, pb, os.path.join(out, name[:-4] + '_cmp.png'))
        print('%-16s 원본 %s 이식판 %s 다른 픽셀 %6d 구조 차이 %6d 상자 %s'
              % (name, sa, sb, n, STRUCT, box))


if __name__ == '__main__':
    main()
