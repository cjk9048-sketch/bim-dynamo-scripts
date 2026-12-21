/* 3D 설계 = 지도 기반 3D 만들기 창 (JACK 1221 · 본선 발표 의견 «드론 3D 가 아니어도 설계 도구가 되게» · roadview/mapdesign.py)
 *   처음 화면 [3D 설계] → 이 창: ① 위치 (주소 · 지번 검색 → 지도 이동) ② 범위 (네모 · 다각형) ③ 자료 (사내 지형 DB + 위성지도) ④ 만들기
 *   → 끝나면 3D 매핑이 끝났을 때와 같은 설계 화면 (viewer/map3d) 이 열림.
 *   지도 = 매핑 화면과 같은 VWorld 그림 (끌기 = 옮기기 · 휠 = 확대) · 범위 = 위경도 다각형으로 프로그램에 넘김.
 */
(function () {
  'use strict';
  const $ = (id) => document.getElementById(id);
  const call = async (name, ...a) => { try { return await window.pywebview.api[name](...a); } catch (e) { return null; } };
  const esc = (t) => String(t == null ? '' : t).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
  const toast = (m) => { if (window.__rvToast) window.__rvToast(m); };
  const TILE_MAX = 19, ZOOM_MAX = 20, LSK = 'rv.dz';
  const S = { key: '', base: 'Satellite', z: 7, cx: 0, cy: 0, imgs: new Map(), poly: null, draft: [], mode: '', hov: null, pin: null, job: null, info: null, parent: '', miss: 0, hits: [] };
  // 3D 에 넣을 것 (JACK 1221 «3D 매핑 하단처럼 버튼과 옵션으로») — 카드 스위치 + 세부 옵션 · 다음에 열어도 그대로
  const OKEY = 'rv.dz.opts', O = { sat: true, roads: true, bldg: true, trees: true, furn: true, fBridge: '1', fSign: '1', fMark: '1', bldgAi: '1', satAi: '1', grass: '1', fPortal: '0', cell: '0', sigma: '20', zoom: '19', smooth: '20', margin: '6', crossfall: '2', floorH: '3.5', noFloor: '0', treeDen: '100' };
  try { const v = JSON.parse(localStorage.getItem(OKEY) || 'null'); if (v) Object.keys(O).forEach((k) => { if (typeof v[k] === typeof O[k]) O[k] = v[k]; }); } catch (e) { /* 저장소 없음 */ }
  const optSave = () => { try { localStorage.setItem(OKEY, JSON.stringify(O)); } catch (e) { /* 저장소 없음 */ } };
  function optPaint() {
    document.querySelectorAll('#dzCards .tcard').forEach((c) => {
      const k = c.dataset.sec, sw = c.querySelector('.sw[data-o]'), on = sw ? !!O[k] : true;
      c.classList.toggle('off', !on);
      if (sw) { sw.classList.toggle('on', on); sw.setAttribute('aria-checked', on ? 'true' : 'false'); }
      const st = c.querySelector('.mpst'); if (st && sw) st.textContent = on ? '켜짐' : '꺼짐 · 카드를 눌러 켜기';
      c.querySelectorAll('[data-k]').forEach((e) => { e.value = O[e.dataset.k]; });
    });
  }
  function popClose() { document.querySelectorAll('#dz .mpop.open').forEach((p) => p.classList.remove('open')); document.querySelectorAll('#dz .cmore.on').forEach((b) => b.classList.remove('on')); }
  function popOpen(card, btn) {
    const p = card.querySelector('.mpop'), was = p.classList.contains('open');
    popClose(); if (was) return;
    p.classList.add('open'); btn.classList.add('on');
    const r = card.getBoundingClientRect(), w = p.offsetWidth, h = p.offsetHeight;
    p.style.left = Math.max(8, Math.min(window.innerWidth - w - 8, r.left)) + 'px';
    p.style.top = Math.max(8, r.top - h - 8) + 'px';
  }
  function optInit() {
    $('dzCards').addEventListener('click', (e) => {
      const card = e.target.closest('.tcard'); if (!card || S.job) return;
      const more = e.target.closest('.cmore');
      if (more) { popOpen(card, more); return; }
      if (e.target.closest('.mpop')) return;
      const k = card.dataset.sec;
      if (card.querySelector('.sw[data-o]')) { O[k] = !O[k]; optSave(); optPaint(); paint(); }
    });
    $('dzCards').addEventListener('change', (e) => { const k = e.target.dataset && e.target.dataset.k; if (k) { O[k] = e.target.value; optSave(); paint(); } });
    document.addEventListener('pointerdown', (e) => { if (!e.target.closest('#dz .mpop, #dz .cmore')) popClose(); }, true);
    optPaint();
  }
  const wpx = (lat, lon, z) => { const s = 256 * Math.pow(2, z), r = lat * Math.PI / 180; return [(lon + 180) / 360 * s, (1 - Math.log(Math.tan(r) + 1 / Math.cos(r)) / Math.PI) / 2 * s]; };
  const ll = (x, y, z) => { const s = 256 * Math.pow(2, z); return [Math.atan(Math.sinh(Math.PI * (1 - 2 * y / s))) * 180 / Math.PI, x / s * 360 - 180]; };
  const mapEl = () => $('dzMap');
  const size = () => [mapEl().clientWidth, mapEl().clientHeight];
  const scr = (q) => { const [w, h] = size(), p = wpx(q[0], q[1], S.z); return [p[0] - S.cx + w / 2, p[1] - S.cy + h / 2]; };
  const unscr = (x, y) => { const [w, h] = size(); return ll(S.cx - w / 2 + x, S.cy - h / 2 + y, S.z); };

  // ---- 넓이 · 크기 (m · 가운데 위도 기준 어림 — 화면 안내용 · 정확한 값은 프로그램이 도면 좌표로 다시 셈)
  function metric(P) {
    if (!P || P.length < 3) return null;
    const la0 = P.reduce((a, q) => a + q[0], 0) / P.length, k = Math.cos(la0 * Math.PI / 180) * 111320;
    const X = P.map((q) => [(q[1] - P[0][1]) * k, (q[0] - P[0][0]) * 110574]);
    let a = 0; for (let i = 0; i < X.length; i++) { const p = X[i], q = X[(i + 1) % X.length]; a += p[0] * q[1] - q[0] * p[1]; }
    const xs = X.map((q) => q[0]), ys = X.map((q) => q[1]);
    return { area: Math.abs(a) / 2, w: Math.max(...xs) - Math.min(...xs), h: Math.max(...ys) - Math.min(...ys) };
  }
  const fmtLen = (m) => (m >= 1000 ? (m / 1000).toFixed(2) + ' km' : Math.round(m) + ' m');
  const fmtArea = (a) => (a >= 1e5 ? (a / 1e6).toFixed(2) + ' km²' : Math.round(a).toLocaleString() + ' m²');

  // ---- 지도
  function tiles() {
    const box = mapEl().querySelector('.tiles');
    if (!S.key) { box.textContent = ''; $('dzNoKey').classList.remove('hide'); return; }
    $('dzNoKey').classList.add('hide');
    const [w, h] = size(), z = Math.min(S.z, TILE_MAX), T = 256 * Math.pow(2, S.z - z), x0 = S.cx - w / 2, y0 = S.cy - h / 2, n = Math.pow(2, z), want = new Set();
    for (let ty = Math.floor(y0 / T); ty <= Math.floor((y0 + h) / T); ty++) for (let tx = Math.floor(x0 / T); tx <= Math.floor((x0 + w) / T); tx++) {
      if (ty < 0 || ty >= n) continue;
      const k = S.base + '/' + z + '/' + tx + '/' + ty; want.add(k);
      let im = S.imgs.get(k);
      if (!im) {
        im = document.createElement('img'); im.draggable = false; im.onerror = () => { im.style.visibility = 'hidden'; };
        im.src = 'https://api.vworld.kr/req/wmts/1.0.0/' + S.key + '/' + S.base + '/' + z + '/' + ty + '/' + (((tx % n) + n) % n) + (S.base === 'Base' ? '.png' : '.jpeg');
        S.imgs.set(k, im); box.appendChild(im);
      }
      im.style.left = (tx * T - x0) + 'px'; im.style.top = (ty * T - y0) + 'px'; im.style.width = im.style.height = T + 'px';
    }
    for (const [k, im] of S.imgs) if (!want.has(k)) { im.remove(); S.imgs.delete(k); }
  }
  function draw() {
    tiles();
    const f = (p) => p[0].toFixed(1) + ',' + p[1].toFixed(1);
    let s = '';
    if (S.route) s += S.route.lines.map((L) => '<polyline class="dzRt" points="' + L.map(scr).map(f).join(' ') + '"/>').join('');      // 가져온 노선
    if (S.poly) {
      const P = S.poly.map(scr);
      s += '<polygon class="dzR" points="' + P.map(f).join(' ') + '"/>' + P.map((p) => '<circle class="dzV" cx="' + p[0].toFixed(1) + '" cy="' + p[1].toFixed(1) + '" r="4"/>').join('');
    }
    if (S.draft.length) {
      const P = S.draft.map(scr).concat(S.hov ? [S.hov] : []);
      s += '<polyline class="dzD" points="' + P.map(f).join(' ') + '"/>' + (P.length > 2 ? '<line class="dzD2" x1="' + P[P.length - 1][0].toFixed(1) + '" y1="' + P[P.length - 1][1].toFixed(1) + '" x2="' + P[0][0].toFixed(1) + '" y2="' + P[0][1].toFixed(1) + '"/>' : '')
        + S.draft.map(scr).map((p, i) => '<circle class="dzV' + (i ? '' : ' first') + '" cx="' + p[0].toFixed(1) + '" cy="' + p[1].toFixed(1) + '" r="' + (i ? 4 : 6) + '"/>').join('');
    }
    if (S.pin) { const p = scr(S.pin); s += '<g class="dzPin" transform="translate(' + p[0].toFixed(1) + ' ' + p[1].toFixed(1) + ')"><path d="M0 0C-9-12-12-17-12-22a12 12 0 0 1 24 0c0 5-3 10-12 22z"/><circle cy="-22" r="4.5"/></g>'; }
    mapEl().querySelector('.ov').innerHTML = s;
  }
  function goTo(lat, lon, z) { const c = wpx(lat, lon, z); S.z = z; S.cx = c[0]; S.cy = c[1]; draw(); }
  function fitPoly() {
    if (!S.poly) return;
    const [w, h] = size(), la = S.poly.map((q) => q[0]), lo = S.poly.map((q) => q[1]);
    let z = 19; for (; z > 6; z--) { const a = wpx(Math.max(...la), Math.min(...lo), z), b = wpx(Math.min(...la), Math.max(...lo), z); if (b[0] - a[0] < w - 160 && b[1] - a[1] < h - 220) break; }
    goTo((Math.max(...la) + Math.min(...la)) / 2, (Math.max(...lo) + Math.min(...lo)) / 2, z);
  }

  // ---- 단계 · 아래 줄
  function state() {
    const m = metric(S.poly), I = S.info || {}, max = (I.max_km2 || 25) * 1e6, min = I.min_m || 60;
    let bad = '';
    if (m && m.area > max) bad = '범위 초과 · ' + (max / 1e6) + ' km² 까지';
    else if (m && Math.min(m.w, m.h) < min) bad = '범위 부족 · 한 변 ' + min + ' m 이상';
    return { m, bad, ok: !!m && !bad };
  }
  function paint() {
    const st = state(), m = st.m, run = !!S.job, I = S.info || {};
    $('dz').classList.toggle('running', run);
    $('dzRect').classList.toggle('on', S.mode === 'rect'); $('dzPoly').classList.toggle('on', S.mode === 'poly');
    mapEl().classList.toggle('draw', !!S.mode);
    $('dzClear').disabled = run || (!S.poly && !S.draft.length);
    ['dzRect', 'dzPoly', 'dzQ', 'dzGo', 'dzTitle', 'dzCrs', 'dzOutB'].forEach((id) => { $(id).disabled = run; });
    $('dzSize').textContent = m ? fmtLen(m.w) + ' × ' + fmtLen(m.h) + ' · ' + fmtArea(m.area) : '';
    $('dzSize').classList.toggle('bad', !!st.bad);
    const sec = m ? Math.max(10, Math.round(estSec(m))) : 0;
    if (!run) $('dzEstBig').textContent = m && !st.bad ? (sec < 90 ? '약 ' + sec + '초' : '약 ' + Math.round(sec / 60) + '분') : '–';
    if (!run) $('dzEstSub').innerHTML = st.bad ? '<b class="bad">' + esc(st.bad) + '</b>' : m ? esc(['지형', O.sat ? '위성지도' : '음영 지형', O.roads ? '도로 다듬기' : '', O.furn ? '도로 시설' : '', O.bldg ? '건물' : '', O.trees ? '나무' : ''].filter(Boolean).join(' · ')) + '<br>끝나면 설계 화면이 열림' : '지도에서 범위를 그리면 나옴';
    $('dzBuild').disabled = run || !st.ok;
    $('dzHint').textContent = S.mode === 'rect' ? '지도에서 끌어 사각형 그리기' : S.mode === 'poly' ? (S.draft.length ? '점 ' + S.draft.length + '개 · 두 번 누르기 · Enter = 닫기 · Backspace = 한 점 빼기' : '지도를 눌러 점 찍기') : S.poly ? '범위 다시 그리기 = [네모] · [다각형]' : '주소로 찾아간 뒤 [네모] 나 [다각형] 으로 범위 그리기';
    // 단계 띠: 위치 → 범위 → 만들기
    const done = { pos: !!S.pin || !!S.poly, area: st.ok, go: false };
    document.querySelectorAll('#dzSteps .mstep').forEach((b) => {
      const k = b.dataset.step; b.classList.toggle('done', !!done[k]); b.classList.toggle('cur', (k === 'pos' && !done.pos) || (k === 'area' && done.pos && !done.area) || (k === 'go' && done.area));
      b.querySelector('em').textContent = k === 'pos' ? (S.pinName || (done.pos ? '지도에서 고름' : '주소 · 지번')) : k === 'area' ? (m ? fmtArea(m.area) : '사각형 · 다각형 · 노선') : run ? '만드는 중' : '';
      b.querySelector('.wp').textContent = done[k] ? '✓' : { pos: '1', area: '2', go: '3' }[k];
    });
    $('dzDb').classList.toggle('hide', !I.ok || I.db !== false);
    $('dzOut').value = S.parent || ''; $('dzOut').title = S.parent || '';
  }
  // 예상 시간 = roadview/mapdesign.estimate 와 같은 식 (이 PC 에서 잰 빠르기 · AI 건물 맞춤 · AI 초해상화 포함 — JACK 1221 «초해상화가 오래 걸려 예상과 차이»)
  function estSec(m) {
    const I = S.info || {}, sp = I.speed || { base: 6, tile: 5, furn: 10, bldg_load: 14, bldg: 0.03, bldg_plain: 0.004, trees: 3, sr_load: 8, sr: 9, sr_cpu: 150 };
    const T = I.tile_m || 512, ai = I.ai !== false, cuda = I.cuda !== false;
    const nt = Math.max(1, (m.w / T + 0.6) * (m.h / T + 0.6) * Math.min(1, m.area / Math.max(1, m.w * m.h) + 0.15)), nb = m.area / 1e6 * 500;
    let s = sp.base + (O.roads ? 4 : 0) + nt * sp.tile * (O.sat ? 1 : 0.35) + 1;
    if (O.furn) s += sp.furn;
    if (O.bldg) s += (+O.bldgAi && ai) ? sp.bldg_load + nb * sp.bldg : 2 + nb * sp.bldg_plain;
    if (O.trees) s += sp.trees;
    if (O.sat && +O.satAi && ai) s += sp.sr_load + nt * (cuda ? sp.sr : sp.sr_cpu);
    return s;
  }
  function dropRoute() { S.route = null; $('dzBufBox').classList.add('hide'); $('dzRoute').classList.remove('on'); }
  // ★[JACK 1221 «노선으로 가져오기 — SHP 를 고르고 그 노선 기준으로 버퍼 거리를 주고 가져오기»] path 없으면 파일 창 · 버퍼 값을 바꾸면 같은 노선으로 다시
  async function route(path) {
    if (S.job) return;
    const r = await call('design_route', { path: path || '', buffer: Number($('dzBuf').value) || 50, crs: $('dzCrs').value });
    if (!r || !r.ok) { if (r && r.msg) toast(r.msg); return; }
    S.route = { path: r.path, lines: r.lines };
    setPoly(r.poly, true); fitPoly();
    $('dzBufBox').classList.remove('hide'); $('dzRoute').classList.add('on');
    toast(r.name + ' · ' + fmtLen(r.len_m) + (r.parts > 1 ? ' · 떨어진 ' + r.parts + '덩어리 중 가장 큰 것' : ''));
  }
  function setMode(m) { S.mode = S.mode === m ? '' : m; S.draft = []; S.hov = null; paint(); draw(); }
  function setPoly(P, keep) { if (!keep) dropRoute(); S.poly = P; S.draft = []; S.mode = ''; S.hov = null; paint(); draw(); }

  // ---- 검색
  async function search() {
    const q = $('dzQ').value.trim();
    if (q.length < 2) { hits([]); return; }
    $('dzHits').innerHTML = '<div class="dzH0">찾는 중</div>'; $('dzHits').classList.remove('hide');
    const r = await call('design_search', q);
    if (!r || !r.ok) { $('dzHits').innerHTML = '<div class="dzH0 bad">' + esc((r && r.msg) || '검색 안 됨') + '</div>'; return; }
    hits(r.items || [], q);
    if (r.items && r.items.length === 1) pick(0);
  }
  function hits(L, q) {
    S.hits = L;
    const box = $('dzHits');
    if (!L.length) { box.innerHTML = q ? '<div class="dzH0">찾은 곳 없음 · 도로명 · 지번 주소로 다시</div>' : ''; box.classList.toggle('hide', !q); return; }
    box.innerHTML = L.map((it, i) => '<button class="dzHit" data-i="' + i + '"><b>' + esc(it.title) + '</b><span>' + esc(it.sub || '') + '</span></button>').join('');
    box.classList.remove('hide');
  }
  function pick(i) {
    const it = S.hits[i]; if (!it) return;
    S.pin = [it.lat, it.lon]; S.pinName = it.title;
    goTo(it.lat, it.lon, /행정구역/.test(it.sub || '') ? 14 : 17);
    if (!$('dzTitle').value.trim()) $('dzTitle').value = it.title.replace(/[\\/:*?"<>|]/g, ' ').trim().slice(0, 30);
    $('dzHits').classList.add('hide'); paint();
  }

  // ---- 만들기
  async function build() {
    const st = state();
    if (!st.ok || S.job) return;
    const t = $('dzTitle');
    if (!t.value.trim()) { toast('프로젝트 이름 넣기'); t.focus(); t.classList.add('need'); setTimeout(() => t.classList.remove('need'), 3000); return; }
    $('dzBuild').disabled = true;
    const r = await call('start_design', { poly: S.poly, title: t.value.trim(), parent: S.parent, crs: $('dzCrs').value, tex: O.sat ? 'sat' : 'shade', roads: O.roads, bldg: O.bldg, trees: O.trees, furn: O.furn, opts: { sat_ai: +O.satAi, grass: +O.grass, f_portal: +O.fPortal, f_bridge: +O.fBridge, f_sign: +O.fSign, f_mark: +O.fMark, bldg_ai: +O.bldgAi, cell: +O.cell, sigma: +O.sigma, zoom: +O.zoom, smooth: +O.smooth, margin: +O.margin, crossfall: +O.crossfall / 100, floor_h: +O.floorH, no_floor: +O.noFloor, tree_den: +O.treeDen / 100 } });
    if (!r || !r.ok) { toast((r && r.msg) || '시작 못 함'); paint(); return; }
    S.job = r.job; S.out = r.out; S.miss = 0;
    try { localStorage.setItem(LSK, JSON.stringify({ parent: S.parent, crs: $('dzCrs').value })); } catch (e) { /* 저장소 없음 */ }
    $('dzBar').style.width = '0%'; $('dzRunLine').textContent = '준비'; paint(); poll();
  }
  async function poll() {
    if (!S.job) return;
    const j0 = await call('job', S.job);
    if (!j0 && ++S.miss < 5) { setTimeout(poll, 1200); return; }
    const j = j0 || { state: 'fail', line: '작업 상태를 못 읽음' };
    S.miss = 0;
    $('dzBar').style.width = (j.pct || 0) + '%';
    $('dzRunLine').textContent = j.state === 'run' ? (j.label || j.line || '만드는 중') : (j.line || '');
    if (j.state === 'run') {                               // 만드는 동안 = 남은 시간 · 끝나는 시각 (JACK 1221 «수행 시에는 예상 시간이 아예 안 떠»)
      const L = j.left;
      $('dzEstBig').textContent = L >= 0 ? (L < 50 ? '3D 모델 로드 중' : L < 90 ? '남은 1분' : '남은 ' + Math.ceil(L / 60) + '분') : '재는 중';
      $('dzEstSub').innerHTML = (L >= 0 && j.eta ? '<b>' + esc(j.eta) + '</b> 끝 예정 · ' : '') + '지난 ' + (j.elapsed >= 60 ? Math.floor(j.elapsed / 60) + '분 ' : '') + (j.elapsed % 60) + '초';
      $('dzRunEta').textContent = L >= 0 ? (L < 50 ? '3D 모델 로드 중' : '남은 약 ' + (L < 90 ? '1분' : Math.ceil(L / 60) + '분') + (j.eta ? ' · ' + j.eta + ' 끝' : '')) : '';
    }
    if (j.state === 'run') { setTimeout(poll, 600); return; }
    const out = j.out || S.out; S.job = null; paint();
    if (j.state === 'done') {
      $('dzEstSub').textContent = '끝 · 여는 중';
      const q = await call('open_project', out);
      if (q && !q.ok) toast(q.msg);
    } else {
      const why = (j.log || []).slice().reverse().find((l) => /못 만듦|없음|실패|오류/.test(l)) || j.line || '못 만듦';
      $('dzEstSub').innerHTML = '<b class="bad">' + esc(String(why).replace(/^\d\d:\d\d:\d\d\s*/, '').slice(0, 90)) + '</b>';
      toast('3D 설계 못 만듦');
    }
  }

  // ---- 열기 · 닫기 · 처음
  function open() {
    $('dz').classList.remove('hide');
    if (!S.cx) goTo(36.2, 127.8, 7); else draw();
    paint();
    call('design_info').then((r) => { if (!r) return; S.info = r; if (!S.parent) S.parent = r.parent || ''; paint(); });
    setTimeout(() => $('dzQ').focus(), 50);
  }
  function close() { $('dz').classList.add('hide'); }
  function init(info) {
    S.key = (info && info.vworld) || '';
    try { const v = JSON.parse(localStorage.getItem(LSK) || 'null'); if (v) { S.parent = v.parent || ''; if (v.crs) $('dzCrs').value = v.crs; } } catch (e) { /* 저장소 없음 */ }
    try { const b = localStorage.getItem('rv.map.base'); if (b === 'Base') S.base = 'Base'; } catch (e) { /* 저장소 없음 */ }
    const el = mapEl(); let dn = null;
    const xy = (e) => { const r = el.getBoundingClientRect(); return [e.clientX - r.left, e.clientY - r.top]; };
    el.addEventListener('pointerdown', (e) => {
      if (e.button === 1) e.preventDefault();
      const p = xy(e);
      dn = { x: e.clientX, y: e.clientY, cx: S.cx, cy: S.cy, p: p, rect: S.mode === 'rect' && e.button === 0 && !S.job, moved: false };
      el.setPointerCapture(e.pointerId);
    });
    el.addEventListener('mousedown', (e) => { if (e.button === 1) e.preventDefault(); });
    el.addEventListener('auxclick', (e) => e.preventDefault());
    el.addEventListener('pointermove', (e) => {
      const p = xy(e);
      if (!dn) { if (S.mode === 'poly' && S.draft.length) { S.hov = p; draw(); } return; }
      const dx = e.clientX - dn.x, dy = e.clientY - dn.y;
      if (Math.hypot(dx, dy) > 4) dn.moved = true;
      if (dn.rect) { const b = $('dzBox'); b.classList.remove('hide'); b.style.left = Math.min(p[0], dn.p[0]) + 'px'; b.style.top = Math.min(p[1], dn.p[1]) + 'px'; b.style.width = Math.abs(p[0] - dn.p[0]) + 'px'; b.style.height = Math.abs(p[1] - dn.p[1]) + 'px'; return; }
      S.cx = dn.cx - dx; S.cy = dn.cy - dy; draw();
    });
    el.addEventListener('pointerup', (e) => {
      const d = dn, p = xy(e); dn = null;
      if (!d) return;
      $('dzBox').classList.add('hide');
      if (d.rect) {
        if (Math.abs(p[0] - d.p[0]) > 6 && Math.abs(p[1] - d.p[1]) > 6) {
          const x0 = Math.min(p[0], d.p[0]), x1 = Math.max(p[0], d.p[0]), y0 = Math.min(p[1], d.p[1]), y1 = Math.max(p[1], d.p[1]);
          setPoly([unscr(x0, y1), unscr(x1, y1), unscr(x1, y0), unscr(x0, y0)]);
        }
        return;
      }
      if (S.mode === 'poly' && !d.moved && e.button === 0 && !S.job) {       // 점 찍기 (끌지 않고 누름) · 첫 점 가까이 = 닫기
        const f = S.draft.length > 2 ? scr(S.draft[0]) : null;
        if (f && Math.hypot(f[0] - p[0], f[1] - p[1]) < 10) { setPoly(S.draft.slice()); return; }
        const last = S.draft.length ? scr(S.draft[S.draft.length - 1]) : null;
        if (last && Math.hypot(last[0] - p[0], last[1] - p[1]) < 4) { if (S.draft.length > 2) setPoly(S.draft.slice()); return; }   // 두 번 누르기의 둘째
        S.draft.push(unscr(p[0], p[1])); S.hov = p; paint(); draw();
      }
    });
    el.addEventListener('dblclick', (e) => { e.preventDefault(); if (S.mode === 'poly' && S.draft.length > 2) setPoly(S.draft.slice()); });
    el.addEventListener('wheel', (e) => {
      e.preventDefault();
      const nz = Math.max(6, Math.min(ZOOM_MAX, S.z + (e.deltaY < 0 ? 1 : -1))); if (nz === S.z) return;
      const [mx, my] = xy(e), [w, h] = size(), f = Math.pow(2, nz - S.z);
      const wx = (S.cx - w / 2 + mx) * f, wy = (S.cy - h / 2 + my) * f; S.z = nz; S.cx = wx - mx + w / 2; S.cy = wy - my + h / 2; S.hov = null; draw();
    }, { passive: false });
    window.addEventListener('resize', () => { if (!$('dz').classList.contains('hide')) draw(); });
    document.addEventListener('keydown', (e) => {
      if ($('dz').classList.contains('hide')) return;
      const inp = /^(INPUT|SELECT|TEXTAREA)$/.test((e.target && e.target.tagName) || '');
      if (e.key === 'Escape') { if (!$('dzHits').classList.contains('hide')) $('dzHits').classList.add('hide'); else if (S.mode) setMode(S.mode); return; }
      if (inp || S.mode !== 'poly') return;
      if (e.key === 'Enter' && S.draft.length > 2) { e.preventDefault(); setPoly(S.draft.slice()); }
      if (e.key === 'Backspace' && S.draft.length) { e.preventDefault(); S.draft.pop(); paint(); draw(); }
    });
    optInit();
    $('dzBack').addEventListener('click', close);
    $('dzRect').addEventListener('click', () => setMode('rect'));
    $('dzPoly').addEventListener('click', () => setMode('poly'));
    $('dzRoute').addEventListener('click', () => route(''));
    $('dzBuf').addEventListener('change', () => { if (S.route) route(S.route.path); });
    $('dzBuf').addEventListener('keydown', (e) => { e.stopPropagation(); if (e.key === 'Enter') e.target.blur(); });
    $('dzClear').addEventListener('click', () => { dropRoute(); S.poly = null; S.draft = []; S.hov = null; paint(); draw(); });
    $('dzFit').addEventListener('click', fitPoly);
    $('dzQ').addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); search(); } });
    $('dzGo').addEventListener('click', search);
    $('dzHits').addEventListener('click', (e) => { const b = e.target.closest('.dzHit'); if (b) pick(+b.dataset.i); });
    $('dzBuild').addEventListener('click', build);
    $('dzStop').addEventListener('click', async () => { if (S.job) await call('stop_job', S.job); });
    $('dzOutB').addEventListener('click', async () => { const p = await call('pick_folder'); if (p) { S.parent = String(p); paint(); } });
    document.querySelectorAll('#dzBase button').forEach((b) => b.addEventListener('click', () => {
      S.base = b.dataset.base === 'Base' ? 'Base' : 'Satellite'; S.imgs.forEach((im) => im.remove()); S.imgs.clear();
      document.querySelectorAll('#dzBase button').forEach((x) => x.classList.toggle('on', x.dataset.base === S.base)); draw();
    }));
    document.querySelectorAll('#dzBase button').forEach((x) => x.classList.toggle('on', x.dataset.base === S.base));
    document.querySelectorAll('#dzSteps .mstep').forEach((b) => b.addEventListener('click', () => {
      if (b.dataset.step === 'pos') $('dzQ').focus(); else if (b.dataset.step === 'area' && !S.job) { if (!S.mode) setMode('rect'); } else if (b.dataset.step === 'go') $('dzTitle').focus();
    }));
  }
  window.RVDesign = { init, open, close, _S: S, _O: O, _t: { setPoly, metric, state, goTo, scr, unscr } };
})();
