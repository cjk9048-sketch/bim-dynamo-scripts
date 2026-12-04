"""uses 절의 Delphi 유닛 이름을 FPC/LCL 이름으로 바꾼다(한 번 돌리는 변환).

사용: python tools/fixuses.py src/epanet2w/*.pas src/components/*.pas
"""
import re
import sys

MAP = {
    'wintypes': 'Windows',
    'winprocs': 'Windows',
    'system.uitypes': 'System.UITypes',
    'system.types': 'Types',
    'system.imagelist': None,
    'system.ioutils': None,
    'vcl.toolwin': 'ToolWin',
    'vcl.htmlhelpviewer': None,
    'vcl.grids': 'Grids',
    'vcltee.chart': 'TAGraph',
    'vcltee.series': 'TASeries',
    'vcltee.teengine': 'TACustomSeries',
    'vcltee.teeprocs': 'TATypes',
    'vcltee.tecanvas': 'TAChartUtils',
    'vcltee.teegdiplus': None,
    'filectrl': None,
    'colorgrd': None,
    'consts': None,
    'dlgs': None,
    'tabs': None,
}

USES_RE = re.compile(r'^(uses\b)(.*?);', re.S | re.I | re.M)


def fix_block(body):
    # 주석 { } 이 섞인 경우는 건드리지 않음
    if '{' in body or '//' in body:
        return None
    names = [x.strip() for x in body.split(',')]
    out = []
    seen = set()
    for nm in names:
        if not nm:
            continue
        key = nm.lower()
        if key in MAP:
            nm = MAP[key]
            if nm is None:
                continue
        if nm.lower() in seen:
            continue
        seen.add(nm.lower())
        out.append(nm)
    # 원래처럼 여러 줄로
    lines = []
    cur = ' '
    for k, nm in enumerate(out):
        piece = nm + (',' if k < len(out) - 1 else '')
        if len(cur) + len(piece) + 1 > 72:
            lines.append(cur.rstrip())
            cur = '  '
        cur += ' ' + piece if cur.strip() else piece
    lines.append(cur.rstrip())
    return '\n'.join(lines)


def main():
    for fn in sys.argv[1:]:
        src = open(fn, encoding='latin-1').read()
        nl = '\r\n' if '\r\n' in src else '\n'
        src = src.replace('\r\n', '\n')

        def rep(m):
            body = m.group(2)
            new = fix_block(body)
            if new is None:
                return m.group(0)
            low = [x.strip().lower() for x in body.split(',')]
            if not any(x in MAP for x in low):
                return m.group(0)
            return m.group(1) + '\n  ' + new.strip() + ';'

        new = USES_RE.sub(rep, src)
        if new != src:
            open(fn, 'w', encoding='latin-1', newline='').write(new.replace('\n', nl))
            print('fixed', fn)


if __name__ == '__main__':
    main()
