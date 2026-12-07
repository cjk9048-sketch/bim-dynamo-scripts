"""HWP 5.0 본문 글 추출 (olefile). 사용: python -I hwp_text.py <hwp> <out.txt>"""
import sys, zlib, struct, olefile

def records(data):
    i = 0
    n = len(data)
    while i + 4 <= n:
        h = struct.unpack_from('<I', data, i)[0]
        tag = h & 0x3FF
        level = (h >> 10) & 0x3FF
        size = (h >> 20) & 0xFFF
        i += 4
        if size == 0xFFF:
            size = struct.unpack_from('<I', data, i)[0]
            i += 4
        yield tag, level, data[i:i + size]
        i += size

def para_text(payload):
    out = []
    i = 0
    n = len(payload)
    while i + 2 <= n:
        c = struct.unpack_from('<H', payload, i)[0]
        if c < 32:
            if c in (0, 10, 13):
                if c in (10, 13):
                    out.append('\n')
                i += 2
            elif c == 9:
                out.append('\t')
                i += 16
            elif c in (1, 2, 3, 11, 12, 14, 15, 16, 17, 18, 21, 22, 23):
                if c == 11:
                    out.append('[표/개체]')
                i += 16
            else:
                i += 2
        else:
            out.append(chr(c))
            i += 2
    return ''.join(out)

def main(path, outp):
    ole = olefile.OleFileIO(path)
    hdr = ole.openstream('FileHeader').read()
    flags = struct.unpack_from('<I', hdr, 36)[0]
    compressed = bool(flags & 1)
    secs = sorted([s for s in ole.listdir() if s[0] == 'BodyText'], key=lambda s: int(s[1].replace('Section', '')))
    lines = []
    for s in secs:
        raw = ole.openstream(s).read()
        data = zlib.decompress(raw, -15) if compressed else raw
        lines.append(f'===== {s[1]} =====')
        for tag, level, payload in records(data):
            if tag == 67:  # PARA_TEXT
                t = para_text(payload).rstrip('\n')
                lines.append(('  ' * min(level, 6)) + t)
            elif tag == 77:  # TABLE
                lines.append(('  ' * min(level, 6)) + '<<표 시작>>')
    with open(outp, 'w', encoding='utf-8') as f:
        f.write('\n'.join(lines))
    print('스트림:', [ '/'.join(x) for x in ole.listdir()][:40])
    print('압축:', compressed, '구역 수:', len(secs), '줄 수:', len(lines))

if __name__ == '__main__':
    main(sys.argv[1], sys.argv[2])
