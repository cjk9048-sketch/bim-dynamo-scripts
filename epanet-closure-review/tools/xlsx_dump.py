"""엑셀 시트 구조 요약. 사용: python xlsx_dump.py <out.txt> <xlsx...>"""
import sys, openpyxl

out = open(sys.argv[1], 'w', encoding='utf-8')
for p in sys.argv[2:]:
    wb = openpyxl.load_workbook(p, read_only=True, data_only=True)
    out.write(f'##### {p}\n')
    for ws in wb.worksheets:
        out.write(f'=== 시트 [{ws.title}] 크기 {ws.max_row} x {ws.max_column}\n')
        for i, row in enumerate(ws.iter_rows(values_only=True)):
            if i >= 12:
                break
            out.write(' | '.join('' if v is None else str(v) for v in row[:25]) + '\n')
    wb.close()
out.close()
