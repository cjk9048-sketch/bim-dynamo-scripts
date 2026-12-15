# -*- coding: utf-8 -*-
"""엑셀 수식의 고정 범위를 열 전체로 바꾸는 도구.

자료 시트(이름이 _DBF 로 끝남)를 가리키는 $Z$2:$Z$265 꼴 범위를 $Z:$Z 로 바꾼다.
끝 줄이 고정돼 있으면 자료가 늘 때 새 줄이 집계에서 빠지고, 줄을 다 지우면 #REF! 가 난다.

사용: python full_column_refs.py 원본.xlsx 결과.xlsx 시트이름 [시트이름 ...]

- 시트 XML 의 수식 글자만 고치므로 서식 · 값 · 다른 시트는 그대로다.
- 저장된 값은 다시 계산하지 않는다. 결과 파일을 엑셀에서 열어 재계산(Ctrl+Alt+F9)해 확인한다.
- 자료 시트의 보조 열(수식 열)은 늘려 주지 않는다. 새 줄에는 직접 채워야 집계된다.
- SUMIFS · SUM · COUNT 에 쓴다. 머리글까지 범위에 들어가므로 SUMPRODUCT 같은 배열 수식에는 쓰지 않는다.
"""
import os
import re
import sys
import zipfile
import xml.etree.ElementTree as ET

NS = {'m': 'http://schemas.openxmlformats.org/spreadsheetml/2006/main'}
RID = '{http://schemas.openxmlformats.org/officeDocument/2006/relationships}id'
FORMULA = re.compile(r'(<f(?:\s[^>]*)?>)([^<]*)(</f>)')
RANGE = re.compile(r"(_DBF'?!)\$([A-Z]{1,3})\$\d+:\$\2\$\d+", re.I)


def sheet_parts(z):
    """시트 이름 → zip 안의 XML 경로."""
    rels = {r.get('Id'): r.get('Target') for r in ET.fromstring(z.read('xl/_rels/workbook.xml.rels'))}
    out = {}
    for s in ET.fromstring(z.read('xl/workbook.xml')).findall('m:sheets/m:sheet', NS):
        t = rels[s.get(RID)]
        out[s.get('name')] = t.lstrip('/') if t.startswith('/') else 'xl/' + t
    return out


def fix_xml(xml):
    """(고친 XML, 고친 수식 수, 고친 범위 수)."""
    count = [0, 0]

    def one(m):
        text, n = RANGE.subn(r'\1$\2:$\2', m[2])
        count[0] += n > 0
        count[1] += n
        return m[1] + text + m[3]

    return FORMULA.sub(one, xml), count[0], count[1]


def main(src, dst, sheets):
    if os.path.exists(dst):
        sys.exit('결과 파일이 이미 있습니다: ' + dst)
    with zipfile.ZipFile(src) as zi:
        parts = sheet_parts(zi)
        missing = [s for s in sheets if s not in parts]
        if missing:
            sys.exit('없는 시트: ' + ', '.join(missing))
        target = {parts[s]: s for s in sheets}
        with zipfile.ZipFile(dst, 'w', zipfile.ZIP_DEFLATED) as zo:
            for item in zi.infolist():
                data = zi.read(item)
                if item.filename in target:
                    xml, cells, refs = fix_xml(data.decode('utf-8'))
                    print(f'{target[item.filename]}: 수식 {cells}개 · 범위 {refs}곳 고침')
                    data = xml.encode('utf-8')
                zo.writestr(item, data)


if __name__ == '__main__':
    if len(sys.argv) < 4:
        sys.exit(__doc__)
    main(sys.argv[1], sys.argv[2], sys.argv[3:])
