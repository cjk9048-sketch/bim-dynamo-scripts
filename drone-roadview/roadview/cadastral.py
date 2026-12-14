"""지적도 (필지 경계 · 지번 · 국공유지 구분) 받기 — 3D 보기 화면에 입히는 자료 (JACK 1214 «부지정지 때 했던 것 참고 · 지적도 드레이프 · 국공유지 범례»).

부지정지 애드인 (DH.Grading VWorldCadastral · VWorldParcels) 과 같은 길:
  ① 필지 = VWorld 2D 데이터 API  LP_PA_CBND_BUBUN  (상자 한 번 ≤ 2 km² · 쪽마다 1,000)
  ② 소유 = 국가중점 WFS  getPossessionWFS  (pnu · posesn_se_code · 1,000 개가 차면 상자를 넷으로)
  ③ 구분이 빈 필지 (공유자 여럿) = 필지별  getPossessionAttr  (개수 · 시간 한도)
소유 구분: 02 = 국유지 · 04 시·도유지 · 05 군유지 = 공유지 · 01 · 03 · 06~09 = 사유지 · 섞이면 «일부 국공유» · 모르면 «자료 없음».
소유자 이름은 받지 않는다 (구분 코드만).
결과 = data/cadastral.js  (window.RV_CAD = {crs, origin, made, parcels: [{j 지번 글, o 구분, c 코드 이름, r 고리들 (원점 뺀 좌표)}], count, note}).
"""
import json
import math
import os
import time
import urllib.error
import urllib.parse
import urllib.request
from concurrent.futures import ThreadPoolExecutor

MAX_BOX = 1.9e6          # 데이터 API 한 번의 상자 넓이 한도 (문서 2 km²)
PAGE = 1000
WFS_MAX = 1000
MAX_PARCELS = 20000
LOOKUP_MAX = 400         # 필지별 소유 조회 한도 (개수)
LOOKUP_SEC = 40          # 필지별 소유 조회 한도 (전체 시간)
OWN_NAME = {'nat': '국유지', 'pub': '공유지 (시·도 · 군)', 'mix': '일부 국공유', 'pri': '사유지', 'unk': '소유 자료 없음'}
CODE_NAME = {'01': '개인', '02': '국유지', '03': '외국인·외국공공기관', '04': '시·도유지', '05': '군유지',
             '06': '법인', '07': '종중', '08': '종교단체', '09': '기타단체'}


class CadError(Exception):
    pass


def own_kind(codes):
    """소유 구분 코드들 (공유자마다) → 'nat' | 'pub' | 'mix' | 'pri' | 'unk'."""
    nat = pub = pri = False
    for c in codes:
        if c == '02':
            nat = True
        elif c in ('04', '05'):
            pub = True
        elif c in ('01', '03', '06', '07', '08', '09'):
            pri = True
    if (nat or pub) and pri:
        return 'mix'
    if nat and not pub:
        return 'nat'
    if pub or nat:
        return 'pub' if pub and not nat else 'nat' if nat and not pub else 'pub'   # 국유 + 공유 섞임 = 공유지 쪽 색 (둘 다 국공유)
    return 'pri' if pri else 'unk'


def _get(url, what, timeout=40):
    req = urllib.request.Request(url, headers={'User-Agent': 'Mozilla/5.0', 'Referer': 'https://dh.map/'})
    try:
        with urllib.request.urlopen(req, timeout=timeout) as r:
            return r.read().decode('utf-8', 'replace')
    except urllib.error.HTTPError as e:
        raise CadError('%s — 서버 응답 %s' % (what, e.code))
    except Exception as e:                               # noqa: BLE001
        raise CadError('%s — 연결 실패 (%s)' % (what, type(e).__name__))


def split_box(b, max_area=MAX_BOX):
    x0, y0, x1, y1 = b
    w, h = x1 - x0, y1 - y0
    nx = ny = 1
    while w / nx * (h / ny) > max_area:
        if w / nx >= h / ny:
            nx += 1
        else:
            ny += 1
    return [(x0 + w * i / nx, y0 + h * j / ny, x0 + w * (i + 1) / nx, y0 + h * (j + 1) / ny) for j in range(ny) for i in range(nx)]


def _btxt(b):
    return ','.join('%.3f' % v for v in b)


def _rings(geom):
    """GeoJSON 도형 → [[ [E, N], … ], …] (바깥 고리 · 구멍 다 · 다중 다각형은 이어 붙임)."""
    out = []
    if not isinstance(geom, dict):
        return out
    t, c = geom.get('type'), geom.get('coordinates') or []
    polys = c if t == 'MultiPolygon' else [c] if t == 'Polygon' else []
    for poly in polys:
        for ring in poly:
            q = [[float(p[0]), float(p[1])] for p in ring if isinstance(p, (list, tuple)) and len(p) >= 2]
            if len(q) >= 4:
                out.append(q)
    return out


def fetch(key, crs, box, log=lambda s: None):
    """box = (E0, N0, E1, N1) → {'parcels': [{pnu, jibun, rings, own, code}], 'note': …}. 실패 = CadError."""
    if not key:
        raise CadError('지도 키 없음 → 연결 점검에서 VWorld 키 확인')
    x0, y0, x1, y1 = [float(v) for v in box]
    if not (x1 > x0 and y1 > y0):
        raise CadError('범위 없음')
    k = urllib.parse.quote(key, safe='')

    def page(b, pg):
        url = ('https://api.vworld.kr/req/data?service=data&version=2.0&request=GetFeature&format=json'
               '&size=%d&page=%d&data=LP_PA_CBND_BUBUN&crs=%s&geomFilter=BOX(%s)&geometry=true&attribute=true&key=%s&domain=https://dh.map'
               % (PAGE, pg, crs, _btxt(b), k))
        try:
            d = json.loads(_get(url, '지적 자료'))
        except ValueError:
            raise CadError('지적 자료 오류 — 알 수 없는 답 (잠시 뒤 다시)')
        r = d.get('response') or {}
        st = r.get('status')
        if st == 'NOT_FOUND':
            return 0, 1, []
        if st != 'OK':
            err = (r.get('error') or {})
            txt = str(err.get('code') or '') + ' ' + str(err.get('text') or st or '')
            if 'KEY' in txt.upper():
                raise CadError('지도 키 오류 → 연결 점검에서 VWorld 키 확인')
            raise CadError('지적 자료 오류 — ' + txt.strip()[:80])
        pg_info = r.get('page') or {}
        feats = (((r.get('result') or {}).get('featureCollection') or {}).get('features')) or []
        return int((r.get('record') or {}).get('total') or len(feats)), int(pg_info.get('total') or 1), feats

    log('지적 받는 중')
    feats = []
    for b in split_box((x0, y0, x1, y1)):
        total, pages, f1 = page(b, 1)
        if total > MAX_PARCELS or len(feats) + total > MAX_PARCELS:   # 한도 = 상자를 다 합쳐서
            raise CadError('필지 %d개 · 한도 %d개 초과 → 범위 줄이기' % (total, MAX_PARCELS))
        feats += f1
        for pg in range(2, pages + 1):
            feats += page(b, pg)[2]
    seen = {}
    for f in feats:
        p = f.get('properties') or {}
        pnu = str(p.get('pnu') or '')
        if not pnu or pnu in seen:
            continue
        rg = _rings(f.get('geometry'))
        if rg:
            seen[pnu] = {'pnu': pnu, 'jibun': str(p.get('jibun') or '').strip(), 'rings': rg, 'codes': []}
    if not seen:
        return {'parcels': [], 'note': '이 범위에 필지 없음'}
    log('소유 구분 받는 중 (필지 %d)' % len(seen))

    cut = [0]

    def own(b, depth):
        url = ('https://api.vworld.kr/ned/wfs/getPossessionWFS?typename=dt_d160&bbox=%s,%s&srsName=%s&maxFeatures=%d&output=application/json'
               '&propertyname=pnu,posesn_se_code,cnrs_psn_co&key=%s&domain=https://dh.map' % (_btxt(b), crs, crs, WFS_MAX, k))
        try:
            d = json.loads(_get(url, '소유 정보'))
        except ValueError:
            raise CadError('소유 정보 오류 — 알 수 없는 답')
        fs = d.get('features')
        if fs is None:
            raise CadError('소유 정보 오류 — ' + str(d)[:80])
        if len(fs) >= WFS_MAX:
            if depth < 3:
                mx, my = (b[0] + b[2]) / 2, (b[1] + b[3]) / 2
                out = []
                for q in ((b[0], b[1], mx, my), (mx, b[1], b[2], my), (b[0], my, mx, b[3]), (mx, my, b[2], b[3])):
                    out += own(q, depth + 1)
                return out
            cut[0] += 1
        return fs

    rows = []
    for b in split_box((x0, y0, x1, y1), 1.0e6):
        rows += own(b, 0)
    for f in rows:
        p = f.get('properties') or {}
        pnu, code = str(p.get('pnu') or ''), str(p.get('posesn_se_code') or '').strip()
        if pnu in seen and code:
            seen[pnu]['codes'].append(code)

    # 구분이 빈 필지 (공유자 여럿 · WFS 가 빈칸으로 줌) → 필지별 조회 (소유자마다 구분 코드 · 이름은 안 받음)
    need = [v for v in seen.values() if not v['codes']]
    fail = 0
    t0 = time.time()

    def attr(v):
        if time.time() - t0 > LOOKUP_SEC:
            return None
        url = 'https://api.vworld.kr/ned/data/getPossessionAttr?pnu=%s&format=json&numOfRows=1000&pageNo=1&key=%s&domain=https://dh.map' % (v['pnu'], k)
        try:
            d = json.loads(_get(url, '공유 필지 소유', timeout=15))
        except (CadError, ValueError):
            return None
        fld = ((d.get('possessions') or {}).get('field'))
        if fld is None:
            return []
        if isinstance(fld, dict):
            fld = [fld]
        return [str(e.get('posesnSeCode') or '').strip() for e in fld if isinstance(e, dict) and e.get('posesnSeCode')]

    look = need[:LOOKUP_MAX]
    if look:
        log('공유 필지 소유 조회 중 (%d)' % len(look))
        with ThreadPoolExecutor(4) as ex:
            for v, codes in zip(look, ex.map(attr, look)):
                if codes is None:
                    fail += 1
                else:
                    v['codes'] = codes
    out = []
    for v in seen.values():
        codes = v['codes']
        kind = own_kind(codes)
        names = []
        for c in codes:
            n = CODE_NAME.get(c)
            if n and n not in names:
                names.append(n)
        out.append({'pnu': v['pnu'], 'jibun': v['jibun'], 'rings': v['rings'], 'own': kind, 'code': ' · '.join(names[:3])})
    notes = []
    if cut[0]:
        notes.append('소유 정보 일부 누락 (필지 밀집)')
    skipped = max(0, len(need) - len(look)) + fail
    if skipped:
        notes.append('소유 조회 못 한 공유 필지 %d' % skipped)
    return {'parcels': out, 'note': ' · '.join(notes)}


def write_js(out, crs, origin, got):
    """→ data/cadastral.js (원점을 뺀 좌표 · 0.01 m) · 필지 수."""
    E0, N0 = float(origin[0]), float(origin[1])
    P = []
    cnt = {}
    for v in got['parcels']:
        rings = [[[round(p[0] - E0, 2), round(p[1] - N0, 2)] for p in r] for r in v['rings']]
        P.append({'j': v['jibun'], 'o': v['own'], 'c': v['code'], 'r': rings})
        cnt[v['own']] = cnt.get(v['own'], 0) + 1
    d = {'version': 1, 'crs': crs, 'origin': [E0, N0], 'made': time.strftime('%Y-%m-%d %H:%M'), 'source': 'VWorld 지적 (LP_PA_CBND_BUBUN) · 토지소유정보',
         'count': cnt, 'note': got.get('note', ''), 'parcels': P}
    p = os.path.join(out, 'data', 'cadastral.js')
    tmp = p + '.tmp'
    with open(tmp, 'w', encoding='utf-8') as f:
        f.write('window.RV_CAD = ' + json.dumps(d, ensure_ascii=False, separators=(',', ':')) + ';\n')
    os.replace(tmp, p)
    return len(P)


def update(out, pad=30.0, log=lambda s: None):
    """3D 매핑 프로젝트 (data/mapping.js) 범위 + pad m → 지적 받아 data/cadastral.js. → (필지 수, 구분별 수, 알림). 실패 = CadError."""
    from .keys import vworld_key
    try:
        txt = open(os.path.join(out, 'data', 'mapping.js'), encoding='utf-8').read()
        M = json.loads(txt.split('=', 1)[1].strip().rstrip(';'))
        bb = [float(v) for v in M['bbox']]
        origin = M['origin']
        crs = str(M.get('crs') or 'EPSG:5186')
    except (OSError, ValueError, KeyError, IndexError, TypeError):
        raise CadError('3D 매핑 프로젝트 아님 (범위 모름)')
    if not all(math.isfinite(v) for v in bb) or len(bb) != 4:
        raise CadError('범위 모름')
    got = fetch(vworld_key()[0], crs, (bb[0] - pad, bb[1] - pad, bb[2] + pad, bb[3] + pad), log)
    n = write_js(out, crs, origin, got)
    cnt = {}
    for v in got['parcels']:
        cnt[v['own']] = cnt.get(v['own'], 0) + 1
    return n, cnt, got.get('note', '')


# ---------------------------------------------------------------- 편입용지 · 점용 목록 (엑셀) — JACK 1214 «검토에 xlsx 내보내기»
JIMOK = {'전': '전', '답': '답', '과': '과수원', '목': '목장용지', '임': '임야', '광': '광천지', '염': '염전', '대': '대', '장': '공장용지', '학': '학교용지',
         '차': '주차장', '주': '주유소용지', '창': '창고용지', '도': '도로', '철': '철도용지', '제': '제방', '천': '하천', '구': '구거', '유': '유지', '양': '양어장',
         '수': '수도용지', '공': '공원', '체': '체육용지', '원': '유원지', '종': '종교용지', '사': '사적지', '묘': '묘지', '잡': '잡종지'}
LAND_COLS = [('site', '부지정지'), ('road', '도로'), ('perm', '관로 영구점용'), ('temp', '터파기 임시점용')]


def split_jibun(j):
    """'189 답' · '산45임' → ('189', '답') · ('산45', '임야') — 끝 글자가 지목 부호가 아니면 지목 빈칸."""
    s = str(j or '').replace(' ', '')
    if s and s[-1] in JIMOK:
        return s[:-1], JIMOK[s[-1]]
    return s, ''


# 겹치는 곳은 한쪽에만 셈 (보기 화면 landCalc): 임시점용 = 터파기 띠에서 관 띠 (영구점용) 를 뺀 넓이 · 부지정지 = 도로와 겹친 곳을 뺀 넓이 → «계» 가 두 번 세지 않음
LAND_SETS = [('관로', '관로 편입용지 · 점용 목록', [('perm', '영구점용 (관로)'), ('temp', '임시점용 (터파기 · 영구 제외)')]),
             ('부지', '부지 편입용지 목록', [('site', '부지정지 (도로 제외)'), ('road', '도로')])]


def write_land_xlsx(path, payload):
    """payload = {title, made, crs, note, rows: [{jibun, own, code, area, site, road, perm, temp}]} → 엑셀.
    시트 = 관로 간지 · 관로 · 부지 간지 · 부지 (JACK 1214 «관로 · 부지 시트 따로 · 간지도 각각»). 목록 아래에 소유별 합계. → 적은 줄 수 (두 목록 합)."""
    from openpyxl import Workbook
    from openpyxl.styles import Alignment, Border, Font, PatternFill, Side
    from openpyxl.utils import get_column_letter
    rows = [r for r in (payload.get('rows') or []) if isinstance(r, dict)]
    num = lambda v: round(float(v), 2) if isinstance(v, (int, float)) and math.isfinite(v) and v > 0 else 0   # noqa: E731
    thin = Side(style='thin', color='999999')
    thick = Side(style='medium', color='333333')
    box = Border(left=thin, right=thin, top=thin, bottom=thin)
    head_fill = PatternFill('solid', fgColor='DDE6F0')
    sum_fill = PatternFill('solid', fgColor='F2F2F2')
    ctr = Alignment(horizontal='center', vertical='center', wrap_text=True)
    title = str(payload.get('title') or '프로젝트').lstrip('=+-@ ') or '프로젝트'    # 엑셀 수식으로 읽히지 않게
    made = str(payload.get('made') or time.strftime('%Y-%m-%d %H:%M'))
    wb = Workbook()
    wb.remove(wb.active)
    order = ['nat', 'pub', 'mix', 'pri', 'unk']
    total = 0
    for name, head, cols in LAND_SETS:
        # ---- 간지 (표지)
        cv = wb.create_sheet(name + ' 간지')
        for c in range(1, 9):
            cv.column_dimensions[get_column_letter(c)].width = 11
        cv.merge_cells('A12:H14'); cv['A12'] = head
        cv['A12'].font = Font(bold=True, size=28); cv['A12'].alignment = ctr
        cv.merge_cells('A17:H17'); cv['A17'] = title
        cv['A17'].font = Font(size=16); cv['A17'].alignment = ctr
        cv.merge_cells('A30:H30'); cv['A30'] = made[:10]
        cv['A30'].font = Font(size=13); cv['A30'].alignment = ctr
        for c in range(1, 9):                            # 제목 위아래 굵은 줄
            cv.cell(row=11, column=c).border = Border(bottom=thick)
            cv.cell(row=15, column=c).border = Border(top=thick)
        cv.page_setup.orientation = 'portrait'; cv.page_setup.paperSize = 9
        cv.print_options.horizontalCentered = True
        cv.sheet_view.showGridLines = False
        # ---- 목록
        ws = wb.create_sheet(name)
        sel = [r for r in rows if any(num(r.get(k)) > 0 for k, _ in cols)]
        ws['A1'] = title + ' — ' + head
        ws['A1'].font = Font(bold=True, size=14)
        ws['A2'] = '작성 %s · 좌표계 %s · 면적 = 3D 보기 화면의 그림과 필지 경계의 겹침 (개략 · m²) · 지적 · 소유 구분 = VWorld' % (made, str(payload.get('crs') or ''))
        ws['A2'].font = Font(size=9, color='666666')
        heads = ['번호', '지번', '지목', '소유 구분', '소유자 구분', '필지 면적\n(m²)'] + [n + '\n(m²)' for _, n in cols] + ['계\n(m²)', '비고']
        nc = len(heads)
        c0, c1 = 7, 6 + len(cols)                        # 면적 열 범위 · 계 = c1 + 1
        HR = 4
        for c, h in enumerate(heads, 1):
            cell = ws.cell(row=HR, column=c, value=h)
            cell.font = Font(bold=True); cell.fill = head_fill; cell.alignment = ctr; cell.border = box
        ws.row_dimensions[HR].height = 32
        r0 = HR + 1
        for i, r in enumerate(sel):
            jb, jm = split_jibun(r.get('jibun'))
            vals = [i + 1, jb, jm, OWN_NAME.get(str(r.get('own')), OWN_NAME['unk']), str(r.get('code') or ''), num(r.get('area'))] + [num(r.get(k)) for k, _ in cols]
            rr = r0 + i
            for c, v in enumerate(vals, 1):
                cell = ws.cell(row=rr, column=c, value=v)
                cell.border = box
                if c >= 6:
                    cell.number_format = '#,##0.00'
                elif c != 5:
                    cell.alignment = Alignment(horizontal='center')
            cs = ws.cell(row=rr, column=c1 + 1, value='=SUM(%s%d:%s%d)' % (get_column_letter(c0), rr, get_column_letter(c1), rr))
            cs.number_format = '#,##0.00'; cs.border = box
            ws.cell(row=rr, column=nc, value=str(r.get('memo') or '')).border = box
        last = r0 + len(sel) - 1
        tr = last + 1 if sel else r0
        for c in range(1, nc + 1):
            cell = ws.cell(row=tr, column=c)
            cell.fill = sum_fill; cell.border = box
            if c0 <= c <= c1 + 1 and sel:
                cell.value = '=SUM(%s%d:%s%d)' % (get_column_letter(c), r0, get_column_letter(c), last)
                cell.number_format = '#,##0.00'; cell.font = Font(bold=True)
        ws.cell(row=tr, column=1, value='계' if sel else '해당 필지 없음').font = Font(bold=True)
        # 소유별 합계 (목록 아래)
        sr = tr + 3
        ws.cell(row=sr - 1, column=1, value='소유별 합계').font = Font(bold=True)
        h2 = ['소유 구분', '', '필지 수'] + [n + ' (m²)' for _, n in cols] + ['계 (m²)']
        for c, h in enumerate(h2, 1):
            cell = ws.cell(row=sr, column=c, value=h)
            cell.font = Font(bold=True); cell.fill = head_fill; cell.alignment = ctr; cell.border = box
        ws.merge_cells(start_row=sr, start_column=1, end_row=sr, end_column=2)
        rr = sr + 1
        for k in order:
            grp = [r for r in sel if str(r.get('own')) == k or (k == 'unk' and str(r.get('own')) not in order)]
            if not grp:
                continue
            sums = [sum(num(r.get(col)) for r in grp) for col, _ in cols]
            for c, v in enumerate([OWN_NAME[k], '', len(grp)] + sums + [sum(sums)], 1):
                cell = ws.cell(row=rr, column=c, value=v)
                cell.border = box
                if c >= 4:
                    cell.number_format = '#,##0.00'
            ws.merge_cells(start_row=rr, start_column=1, end_row=rr, end_column=2)
            rr += 1
        if payload.get('note'):
            ws.cell(row=rr + 1, column=1, value='※ ' + str(payload['note'])).font = Font(size=9, color='666666')
        for c, w in enumerate([6, 14, 10, 18, 18, 12] + [15] * len(cols) + [13, 16], 1):
            ws.column_dimensions[get_column_letter(c)].width = w
        ws.freeze_panes = ws.cell(row=r0, column=1)
        ws.page_setup.orientation = 'landscape'; ws.page_setup.paperSize = 9; ws.page_setup.fitToWidth = 1; ws.page_setup.fitToHeight = 0
        ws.sheet_properties.pageSetUpPr.fitToPage = True
        ws.print_title_rows = '%d:%d' % (HR, HR)
        total += len(sel)
    wb.save(path)
    return total
