/* 드론 로드뷰 — 3D 매핑 보기 (JACK 1125 · Terra 대체) + 지하 시설물 (JACK 1126 · 360 보기 viewer/app.js 에서 옮김)
 * 자료: data/mapping.js (RV_MAPPING · 원점 · 범위) · data/mesh.json + 조각 (세모마다 꼭짓점 셋: 위치 float32×3 · 질감 float32×2, 원점 기준 m)
 *       data/pipes.js (RV_PIPES · 360 보기와 같은 꼴) · data/obstacles.js (RV_OBST) · data/calib.js (RV_CALIB.trench = 터파기 설정) ·
 *       data/dem.js (RV_DEM · 땅만 1 m · x0/y0 = 매핑 원점 기준 · 표고 절대값)
 * 좌표: 세계 = 매핑 원점 기준 (x = 동, y = 북, z = 표고 − 원점 표고 · EPSG:5186 + EGM2008).
 *       관로 자료 = RV_PIPES.origin 기준 (e, n) · 표고 절대 (z, g) → 세계 = (e + TX, n + TY, z + TZ).
 * 관 중심 = z (있으면) 또는 땅 − 평균매설깊이 − 관경/2. 땅 g = 관 줄을 따라 1 m 마다 땅 높이 (dem.js · 없으면 파일 g) 를 ±5 m 이동평균
 * (3D 모델 = DSM 이라 풀 · 연석 · 도랑 사면에 관이 출렁임 · JACK 1126).
 * 터파기 구덩이: 3D 모델을 그린 뒤 구덩이 기둥 (지표 띠 ±wv · 바닥 아래 ~ 땅 위 3 m) 을 스텐실 z-fail 로 그려 «모델 면이 기둥 안» 인 화소 = 1 →
 * 그 자리 깊이를 지움 → 안쪽 면 · 관을 스텐실 1 안에서만. 모델 면이 매끈한 땅보다 높은 곳은 벽을 땅 위 WALL_UP 까지 늘려 빈틈이 없게.
 */
(function () {
  'use strict';
  const D2R = Math.PI / 180, R2D = 180 / Math.PI;
  const NEAR = 0.05;                 // m, 화면 투영 자르기 (고르기 · 이름표)
  const OB_DIA = 0.15, OB_ALPHA = 0.45, XR_ALPHA = 0.55;
  const CF_RED = '#ef4444', AREA_TMP = '#ff9a1f';
  const WALL_UP = 0.5;               // m, 구덩이 벽 · 끝벽을 매끈한 땅 위로 더 (모델 높이 지도가 없을 때) · 있으면 그 자리 모델 면 − 땅 + 0.1 (0 ~ 3)
  const VOL_UP = 3, VOL_DN = 0.5;    // m, 구덩이 기둥: 땅 위 · 바닥 아래
  const G_STEP = 1, G_HALF = 5;      // m, 관 땅 높이: 1 m 마다 · ±5 m 이동평균
  const SHORE_T = ['panel', 'hpile', 'sheet'];
  // 가시설 세부 (JACK 1127 «세부조종은 그 목록에서 · 폭이나 기타 등등» · 목록 줄 누르면 그 줄 안에 펼침):
  //   w = 흙막이 안쪽 폭 m (없으면 관경 + 여유 × 2 = 터파기 바닥 폭) · emb = 근입 m (터파기 바닥 아래 · 토류벽 · 시트파일) · pitch = H-파일 간격 m (토류벽)
  const SHORE_EMB = { panel: 0, hpile: 1.5, sheet: 3.0 }, SHORE_PITCH = 1.8, SHORE_LIM = { w: [0.3, 12], emb: [0, 20], pitch: [0.6, 4] };
  const shoreOpt = (q) => { const o = {}; for (const k of ['w', 'emb', 'pitch']) if (q && isNum(q[k]) && +q[k] >= SHORE_LIM[k][0] && +q[k] <= SHORE_LIM[k][1]) o[k] = Math.round(+q[k] * 100) / 100; return o; };
  const shEmb = (q) => (q && isNum(q.emb) ? +q.emb : SHORE_EMB[q && q.t] || 0);
  const SHORE_NAME = { panel: '조립식 간이흙막이', hpile: '토류벽 흙막이', sheet: '시트파일' };
  const SHORE_COL = { panel: '#f2b33d', hpile: '#b07a45', sheet: '#9aa6b4' };
  const RV = window.RVRiver || null;                // 하천 추진 · 횡단 셈 (viewer/river.js · 없으면 그 카테고리만 숨김)
  const RVC = window.RVCost || null;                // 개략공사비 셈 (viewer/cost.js · 없으면 수량만)
  const MAT_T = ['ci', 'steel', 'plastic'];
  const MAT_NAME = { ci: '주철관', steel: '강관', plastic: '비금속관' }, MAT_SHORT = { ci: '주철', steel: '강관', plastic: '비금속' };
  const MAT_RGB = { ci: [0.25, 0.25, 0.26], steel: [0, 0.898, 1], plastic: [0.93, 0.93, 0.91] };
  function guessMat(text) {
    const u = String(text || '').toUpperCase();
    if (/비금속|폴리|PVC|HDPE|GRP|(?<![A-Z])PE(?![A-Z])/.test(u)) return 'plastic';
    if (/강관|STEEL|STPW|STS|(?<![A-Z])SP(?![A-Z])/.test(u)) return 'steel';
    return 'ci';
  }
  const $ = (id) => document.getElementById(id);
  const clamp = (v, a, b) => (v < a ? a : v > b ? b : v);
  const isNum = (v) => v !== null && v !== undefined && v !== '' && Number.isFinite(Number(v));
  const num = (v, d) => (isNum(v) ? Number(v) : d);
  const round = (v, k) => { const m = Math.pow(10, k); return Math.round(v * m) / m; };
  const colorCtx = document.createElement('canvas').getContext('2d');
  function hexRgb(c) {
    colorCtx.fillStyle = '#00e5ff';
    colorCtx.fillStyle = c;
    const s = String(colorCtx.fillStyle);
    if (s[0] === '#') return [1, 3, 5].map((i) => parseInt(s.substr(i, 2), 16) / 255);
    const m = s.match(/[\d.]+/g) || [0, 229, 255];
    return [0, 1, 2].map((i) => Number(m[i]) / 255);
  }
  let toastTimer = 0;
  function toast(text, onClick, btn) {
    const t = $('toast');
    t.textContent = text;
    t.onclick = btn ? null : onClick || null;
    if (btn && onClick) {
      const b = document.createElement('button');
      b.type = 'button'; b.textContent = btn;
      b.addEventListener('click', (e) => { e.stopPropagation(); t.classList.remove('show'); onClick(); });
      t.appendChild(b);
    }
    t.classList.toggle('click', !!onClick && !btn);
    t.classList.add('show');
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => t.classList.remove('show'), btn ? 10000 : onClick ? 6000 : 3000);
  }
  function lsGet(k) { try { const v = localStorage.getItem(k); return v ? JSON.parse(v) : null; } catch (e) { return null; } }
  function lsSet(k, v) { try { localStorage.setItem(k, JSON.stringify(v)); } catch (e) { /* 저장 못 해도 계속 */ } }
  function copyText(text) {
    const ta = document.createElement('textarea');
    ta.value = text; ta.style.position = 'fixed'; ta.style.opacity = '0';
    document.body.appendChild(ta); ta.select();
    try { document.execCommand('copy'); toast('복사됨 · ' + text); } catch (e) { toast(text); }
    ta.remove();
  }
  // ---------------------------------------------------------------- 저장 (JACK 1127 «작업 끝나고 [저장] 해야 저장 · 튜토리얼은 [저장] = 일반 프로젝트로» · 360 app.js 와 같은 틀)
  // 프로그램 안: 저장 API (SV_HOLD) 를 감싸 바로 쓰지 않고 «저장 대기» 에 마지막 값만 모음 → 윗줄 [저장] · Ctrl+S 때 진짜로 씀 (→ mark_saved = 최근 목록 맨 위).
  // 프로그램이 프로젝트 파일을 읽거나 새로 쓰는 일 (SV_FIRST) 전에는 모은 것을 먼저 씀 · [처음] · 창 × (app.py → __rvClose) = 저장 안 한 것이 있으면 묻기.
  // 튜토리얼 (project_info().tutorial) = [저장] 이 save_as (이름 · 위치 → 일반 프로젝트 · 짝도 같이) · 브라우저 (웹 공유) = 저장 단추 없음 (지금처럼).
  const SV_HOLD = ['save_pipes', 'save_grade', 'save_calib', 'ai_save', 'save_obst_points', 'save_valves'];
  const SV_FIRST = ['import_pipes', 'export_pipes_shp', 'import_obstacles', 'remove_obstacles', 'trim_shots', 'ai_run', 'add_outputs', 'crop_apply', 'crop_clear', 'nonground_set', 'export_web', 'export_folder', 'export_package'];
  const SV_READ = ['export_pipes_shp', 'export_web', 'export_folder', 'export_package'];   // 읽기만 (튜토리얼 «고친 것» 표시 안 함)
  const SV_NAME = { save_pipes: '관로', save_grade: '부지정지', save_calib: '설정', ai_save: 'AI 확인', save_obst_points: '지장물', save_valves: '밸브실' };
  const SV = { raw: null, px: null, q: new Map(), busy: null, saving: null, info: null, touched: false, ready: [], clean: [], ask: null };
  const RAW = () => (window.pywebview && window.pywebview.api) || null;
  const HOST = () => {
    const h = RAW();
    if (!h) return null;
    if (SV.raw !== h) {
      SV.raw = h;
      SV.px = new Proxy(h, { get(t, k) {
        const f = t[k];
        if (typeof f !== 'function') return f;
        if (SV_HOLD.includes(k)) return (...a) => { SV.q.set(k === 'ai_save' ? k + '|' + a[0] : k, { k: k, a: a }); svTouch(); return Promise.resolve({ ok: true, held: true }); };
        if (SV_FIRST.includes(k)) return (...a) => svWrite().then(() => { if (!SV_READ.includes(k)) svTouch(); return f(...a); });
        return f;
      } });
    }
    return SV.px;
  };
  // 기기 (JACK 1214 · 판정 = map3d.html 머리 script): 'mob' 스마트폰 보기 전용 · 'tab' 태블릿 (PC 꼴 + 큰 단추 · 길게 누르기 = 메뉴) · '' PC (지금 그대로) · 프로그램 안 = 늘 PC
  const DEV = RAW() ? '' : (window.RV_DEV || '');
  if (!DEV) document.documentElement.classList.remove('mob', 'tab');
  // 세로로 든 휴대폰 · 태블릿 = 화면 폭이 좁아 현장 좌우가 잘림 → 처음 시점을 그만큼 멀리 (JACK 1216 «모바일 최종 검토»)
  const devFit = () => { const w = innerWidth - (DEV === 'tab' ? 300 : 0); return DEV && w < innerHeight ? Math.min(2, Math.max(1, innerHeight / Math.max(1, w) * 0.72)) : 1; };
  function devGo(v) { try { const u = new URL(location.href); u.searchParams.set('view', v); location.href = u.href; } catch (e) { location.search = '?view=' + v; } }
  window.addEventListener('pywebviewready', () => { document.documentElement.classList.remove('pcForced'); if (DEV) devGo('pc'); });
  // 레이어 (관로 · 지장물 · 이름표) · 투시 = 자주 누름 → 보기 탭에서 빼서 3D 화면 오른쪽 위에 작게 (JACK 1216) · 스마트폰 = 아래 [레이어] 칸 그대로
  if (DEV !== 'mob') {
    const g = (id) => document.getElementById(id), bar = document.createElement('div'), row = g('lyRow'), x = g('bXray');
    if (row && x) {
      bar.id = 'lyBar'; bar.setAttribute('role', 'toolbar'); bar.setAttribute('aria-label', '레이어');
      [...row.querySelectorAll('.tg')].forEach((b) => bar.appendChild(b));
      const ln = document.createElement('i'); ln.className = 'ln'; bar.appendChild(ln);
      x.className = x.className.replace(/\bfb\b/, 'tg'); bar.appendChild(x);
      row.hidden = true; row.style.display = 'none';
      document.body.appendChild(bar); document.body.classList.add('lyOn');
    }
  }
  // 일반 드론 사진 (RTK 없음 · JACK 1217) = 위치 · 높이가 몇 m 틀릴 수 있음 → GCP 로 보정하기 전까지 늘 보이는 딱지 · 누르면 [GCP 보정]
  function gpsTag() {
    const g = P.gps;
    if (!g || g.mode !== 'gps' || (P.gcp && P.gcp.n > 0) || document.getElementById('gpsTag')) return;
    const b = document.createElement('button'), no = g.dz == null && g.near == null;
    b.id = 'gpsTag'; b.type = 'button';
    b.innerHTML = '<b></b><span></span>';
    b.firstChild.textContent = '일반 GPS · 위치 · 높이 보정 필요';
    b.lastChild.textContent = no ? (g.alt_rel ? '높이 = 이륙 기준 → EL 쓰지 말 것' : '높이 확인 안 됨 → EL 쓰지 말 것') : g.dz != null ? '높이 = 지형에 대략 맞춤 (몇 m 오차)' : '높이 = 사진 고도 (몇 m 오차)';
    b.classList.toggle('bad', no);
    b.title = '설계 · 수량 전에 [GCP 보정] (좌표를 아는 점 3곳 이상)';
    b.addEventListener('click', () => { const c = document.getElementById('bCheck'); if (c && RAW() && document.getElementById('ck').style.display === 'none') c.click(); else toast('검토 탭 → [GCP 보정]'); });
    document.body.appendChild(b);
  }
  setTimeout(gpsTag, 0);
  // 3D 설계 = 지도 기반 프로젝트 (JACK 1221 · roadview/mapdesign.py · P.source.kind 'map'): 드론 사진이 없음 → 딱지 · 사진이 있어야 하는 기능 숨김
  const MAPSRC = () => (P.source && P.source.kind === 'map' ? P.source : null);
  function srcTag() {
    const s = MAPSRC();
    if (!s || document.getElementById('gpsTag')) return;
    const b = document.createElement('div'), iv = Number(s.interval) > 0 ? Number(s.interval) : 0;
    b.id = 'gpsTag'; b.className = 'src';
    b.innerHTML = '<b></b><span></span>';
    b.firstChild.textContent = '지도 기반 지형 · 개략';
    const ex = [s.roads && s.roads.roads ? '도로 다듬음' : '', s.bldg && s.bldg.n ? '건물 ' + s.bldg.n + '동 (층수 어림)' : '', s.trees && s.trees.n ? '나무 = 임상도' : ''].filter(Boolean).join(' · ');
    b.lastChild.textContent = (iv ? '등고선 ' + iv + ' m 간격 → 높이 약 ±' + (Math.round(iv * 5) / 10) + ' m' : '높이 오차 큼') + (ex ? ' · ' + ex : '');
    b.title = '드론 측량이 아닌 ' + (s.terrain_name || '지도 자료') + ' 로 만든 지형 · 수량 · EL 은 개략 검토용';
    document.body.appendChild(b);
    ['ai'].forEach((k) => { const c = document.querySelector('#side .cat[data-cat=' + k + ']'); if (c) c.hidden = true; });   // AI 구조물 인식 = 사진 · 정사영상이 있어야 함
    ['tbFix', 'ngRow'].forEach((id) => { const e = document.getElementById(id); if (e) { e.hidden = true; e.style.display = 'none'; } });
    { const e = document.getElementById('tbState'); if (e && e.parentNode) e.parentNode.style.display = 'none'; }   // 결과물 다듬기 = 드론 매핑 중간 파일이 있어야 함
    document.body.classList.add('mapsrc');
    try { document.title = '3D 설계 · DH 에어로사이트'; } catch (e) { /* 그대로 */ }
  }
  setTimeout(srcTag, 0);
  const svTut = () => !!(SV.info && SV.info.tutorial);
  const svDirty = () => SV.q.size > 0 || (svTut() && SV.touched);
  const svSsKey = () => 'rv_sv:' + location.pathname;
  function svTouch() {
    SV.touched = true;
    if (SV.info) { try { sessionStorage.setItem(svSsKey(), JSON.stringify({ opened: SV.info.opened, touched: true })); } catch (e) { /* 없어도 됨 */ } }
    svUI();
  }
  function svUI() {
    const b = document.getElementById('bSave');
    if (!b) return;
    const d = svDirty(), busy = !!SV.saving;
    b.classList.toggle('dirty', d);
    b.disabled = busy;
    b.querySelector('span').textContent = busy ? '저장 중' : '저장';
    b.title = (svTut() ? '일반 프로젝트로 저장' : d ? '저장 (Ctrl+S)' : '저장할 것 없음') + (svTut() ? ' (Ctrl+S)' : '');
  }
  // 모은 것을 진짜 API 로 차례대로 씀 → true = 다 씀 (못 쓴 것은 다시 대기) · 다 쓰면 이 브라우저 기억 (SV.clean) 지움 · 최근 목록 (mark_saved)
  function svWrite() {
    if (SV.busy) return SV.busy.then(() => svWrite());
    if (!SV.q.size || !SV.raw) return Promise.resolve(true);
    const jobs = [...SV.q.entries()];
    SV.q.clear();
    let ok = true;
    SV.busy = jobs.reduce((p, [key, j]) => p.then(() => Promise.resolve().then(() => SV.raw[j.k](...j.a)).then((r) => !!r && r.ok !== false, () => false).then((good) => {
      if (good) return;
      ok = false;
      if (!SV.q.has(key)) SV.q.set(key, j);
      toast((SV_NAME[j.k] || '') + ' 저장 안 됨');
    })), Promise.resolve()).then(() => {
      SV.busy = null;
      if (ok) {
        SV.clean.forEach((f) => { try { f(); } catch (e) { /* 계속 */ } });
        if (!svTut() && typeof SV.raw.mark_saved === 'function') Promise.resolve().then(() => SV.raw.mark_saved()).catch(() => {});
        window.dispatchEvent(new Event('rv:saved'));
      }
      svUI();
      return ok;
    });
    return SV.busy;
  }
  // [저장] · Ctrl+S: 고치던 것 (0.8 초 모음) 을 대기로 → 씀 → 튜토리얼이면 «일반 프로젝트로 저장» · o.open = false → 저장 뒤 그 프로젝트를 안 엶 (나갈 때)
  function svSave(o) {
    if (!RAW()) return Promise.resolve(false);
    if (SV.saving) return SV.saving;
    SV.saving = Promise.resolve().then(() => beforeHome()).catch(() => {}).then(() => svWrite()).then((ok) => {
      if (!ok) return false;
      if (svTut()) { SV.saving = null; svUI(); return svSaveAs(o || {}); }
      toast('저장됨');
      return true;
    }).then((v) => { SV.saving = null; svUI(); return v; }, () => { SV.saving = null; svUI(); return false; });
    svUI();
    return SV.saving;
  }
  function svSaveAs(o) {
    const I = SV.info || {};
    let parent = String(I.parent || '');
    return svDlg({ head: '일반 프로젝트로 저장', msg: '튜토리얼은 저장해야 남음', as: { name: String(I.name || ''), dir: parent }, ok: '저장', pick: (set) => {
      Promise.resolve().then(() => RAW().pick_folder()).then((p) => { if (p) { parent = String(p); set(parent); } }, () => {});
    } }).then((a) => {
      if (a.v !== 'ok') return false;
      toast('저장 중…');
      return Promise.resolve().then(() => RAW().save_as({ name: a.name, parent: parent, open: o.open !== false })).then((r) => {
        if (!r || r.ok === false) { toast('저장 못 함' + (r && r.msg ? ' · ' + r.msg : '')); return false; }
        SV.touched = false;
        try { sessionStorage.removeItem(svSsKey()); } catch (e) { /* 없어도 됨 */ }
        toast('저장됨 · ' + r.path);
        svUI();
        return true;
      }, (e) => { toast('저장 못 함 · ' + String((e && e.message) || e).slice(0, 80)); return false; });
    });
  }
  function svDrop() {                       // 저장 안 함 = 모은 것 버림 · 이 브라우저 기억도 (다음에 열면 파일 그대로)
    SV.q.clear(); SV.touched = false;
    try { sessionStorage.removeItem(svSsKey()); } catch (e) { /* 없어도 됨 */ }
    SV.clean.forEach((f) => { try { f(); } catch (e) { /* 계속 */ } });
    svUI();
  }
  // 나가기 전 ([처음] · 창 ×): 저장 안 한 것 → 묻기 → true = 나가도 됨
  function svLeave() {
    if (!RAW()) return Promise.resolve(true);
    return Promise.resolve().then(() => beforeHome()).catch(() => {}).then(() => SV.busy).then(() => {
      if (!svDirty()) return true;
      return svDlg({ head: '저장 안 한 변경', msg: svTut() ? '튜토리얼 · 저장하면 일반 프로젝트로' : '저장 안 하면 고친 것 버림', no: '저장 안 함', ok: '저장' })
        .then((a) => (a.v === 'ok' ? svSave({ open: false }) : a.v === 'no' ? (svDrop(), true) : false));
    });
  }
  // 작은 창 (#svBack): o = {head, msg, as: {name, dir}, pick (위치 바꾸기), no (가운데 단추 글), ok} → {v: 'ok' | 'no' | 'cancel', name}
  function svDlg(o) {
    if (SV.ask) return Promise.resolve({ v: 'busy' });   // 이미 묻는 중 (Ctrl+S · × 를 또 누름) = 그 창 그대로
    const back = document.getElementById('svBack');
    if (!back) return Promise.resolve({ v: 'cancel' });
    const el = (id) => document.getElementById(id);
    el('svHead').textContent = o.head || '';
    el('svMsg').textContent = o.msg || '';
    el('svAs').hidden = !o.as;
    el('svNo').hidden = !o.no; el('svNo').textContent = o.no || '';
    el('svOk').textContent = o.ok || '저장';
    if (o.as) { el('svName').value = o.as.name; el('svDir').textContent = o.as.dir; el('svDir').title = o.as.dir; }
    back.hidden = false;
    SV.ask = new Promise((res) => {
      const done = (v) => {
        back.hidden = true; SV.ask = null;
        window.removeEventListener('keydown', key, true);
        res({ v: v, name: el('svName').value.trim() });
      };
      const key = (e) => {
        if (e.key === 'Escape') { e.preventDefault(); e.stopImmediatePropagation(); done('cancel'); }
        else if (e.key === 'Enter' && !e.isComposing && e.target.tagName !== 'BUTTON') { e.preventDefault(); e.stopImmediatePropagation(); done('ok'); }
      };
      window.addEventListener('keydown', key, true);
      el('svOk').onclick = () => done('ok');
      el('svNo').onclick = () => done('no');
      el('svX').onclick = () => done('cancel');
      back.onclick = (e) => { if (e.target === back) done('cancel'); };
      el('svPick').hidden = !o.pick;
      el('svPick').onclick = () => { if (o.pick) o.pick((d) => { el('svDir').textContent = d; el('svDir').title = d; }); };
    });
    setTimeout(() => { const f = o.as ? el('svName') : el('svOk'); if (f) { f.focus(); if (o.as) f.select(); } }, 0);
    return SV.ask;
  }
  // 프로그램 연결 뒤: 튜토리얼인지 · 이번에 연 튜토리얼에서 고친 적 있는지 (sessionStorage · 결과물 다시 만들기로 화면을 다시 열어도) · 이 브라우저 기억 정리 (SV.ready)
  function svInit() {
    const h = RAW();
    if (!h || SV.info) return;
    SV.info = {};
    Promise.resolve().then(() => (typeof h.project_info === 'function' ? h.project_info() : null)).then((I) => {
      SV.info = I && typeof I === 'object' ? I : {};
      try { const s = JSON.parse(sessionStorage.getItem(svSsKey()) || 'null'); if (s && s.touched && s.opened === SV.info.opened) SV.touched = true; } catch (e) { /* 없어도 됨 */ }
      svUI();
    }, () => { svUI(); });
    SV.ready.forEach((f) => { try { f(); } catch (e) { /* 계속 */ } });
  }
  window.__rvClose = () => {               // app.py 창 × → 'wait' (물은 뒤 close_app) · 저장 안 한 것 없으면 바로 close_app
    svLeave().then((go) => { if (go) { const h = RAW(); if (h && typeof h.close_app === 'function') h.close_app(); } });
    return 'wait';
  };
  window.addEventListener('keydown', (e) => {
    if ((e.ctrlKey || e.metaKey) && !e.altKey && (e.code === 'KeyS' || e.key === 's' || e.key === 'S')) {
      if (!RAW()) return;
      e.preventDefault(); e.stopPropagation();
      svSave();
    }
  }, true);
  window.addEventListener('pywebviewready', svInit);
  setTimeout(svInit, 0);
  function hostCall(name, arg) {
    const h = HOST();
    if (!h || typeof h[name] !== 'function') return Promise.reject(new Error('프로그램 연결 없음'));
    return Promise.resolve().then(() => (arg === undefined ? h[name]() : h[name](arg)));
  }
  async function call(n, ...a) { const h = HOST(); if (!h || !h[n]) { toast('프로그램 안에서만'); return null; } try { return await h[n](...a); } catch (e) { toast('오류 · ' + String(e.message || e).slice(0, 100)); return null; } }
  const errText = (e) => String((e && e.message) || e || '오류');
  // 프로그램 안에서만 쓰는 단추 · 카테고리 ([data-host]) = 브라우저 (웹 공유) 에선 숨김
  function hostShow() {
    const h = !!HOST();
    document.querySelectorAll('[data-host]').forEach((e) => { e.hidden = !h; });
    document.body.classList.toggle('host', h);
    // 지적도 단추 (JACK 1215 «지적도 단추 없어»): 프로그램 연결 (HOST) 이 화면보다 늦게 붙으면 처음 검사 때 숨겨진 채 남았음 → 연결될 때 다시 봄
    try { const bc = $('bCad'); if (bc) bc.hidden = !CAD.P.length && !(h && typeof HOST().cad_fetch === 'function'); } catch (e) { /* 아직 준비 전 (아래에서 다시 봄) */ }
    // 그림 저장 = 프로그램 → 내보내기 탭 결과물 · 브라우저 → 보기 (결과물 · 웹 공유가 없어 내보내기 탭이 숨으므로 · JACK 1214)
    const vs = $('vShot'), vg = h ? $('tbBtns') : document.querySelector('#side .cat[data-cat=view] .fgrid');
    if (vs && vg && vs.parentNode !== vg) vg.appendChild(vs);
    tabAvail();
  }

  // ---------------------------------------------------------------- 오른쪽 옵션 칸 = 접는 카테고리 (JACK 1126 «윗줄 단추 → 옆 옵션 창 · 접이식 카테고리»)
  // #side > section.cat[data-cat] > .catH (머리줄 = 펴고 접기) + .catB (몸 · hidden = 접힘) · 펴고 접힌 상태 = 이 PC 에 기억 (rv_map3d:cats)
  // 몸이 예전 칸 그대로인 것: 결과물 (몸 = trimBox · 머리줄 = bTrim) · 가시설 (몸 = shBox · 머리줄 = tgShore) → 예전 «칸 열림» 검사 (tbBox.hidden …) 그대로.
  // hook(on) = 펴고 접을 때 그 카테고리가 할 일 (결과물 = 잘림 상태 읽기 · 가시설 = 찍던 것 취소 …) · 새 카테고리 (하천 추진 · 횡단 등) 는 html 만 넣으면 됨.
  const CAT_KEY = 'rv_map3d:cats', CAT_DEF = { view: true, pipe: true, trench: true };
  const CAT = {};
  const catSaved = {};   // 열 때마다 «보기» 만 펼침 (JACK 1127) · 기억한 펼침 상태는 읽지 않음 (사용자가 연 뒤 펴고 접는 건 그대로)
  function sideShow(on) {
    $('side').hidden = !on;
    $('tgSide').classList.toggle('on', !!on);
    document.body.classList.toggle('sideOn', !!on);
  }
  const catIs = (name) => !!CAT[name] && !CAT[name].body.hidden;
  function catUI(c, on) {
    c.body.hidden = !on;
    c.head.setAttribute('aria-expanded', String(on));
    c.sec.classList.toggle('open', on);
  }
  function catSet(name, on) {
    const c = CAT[name];
    if (!c) return;
    on = !!on;
    catUI(c, on);
    if (on) tabGo(TAB_OF[name] || 'see');                                // 코드가 편 카테고리 → 그 탭으로 (JACK 1214)
    catSaved[name] = on;
    lsSet(CAT_KEY, catSaved);
    if (on && $('side').hidden) sideShow(true);
    if (c.hook) c.hook(on);
  }
  document.querySelectorAll('#side .cat').forEach((sec) => {
    const name = sec.dataset.cat, head = sec.querySelector('.catH'), body = sec.querySelector('.catB');
    if (!name || !head || !body) return;
    const c = CAT[name] = { sec: sec, head: head, body: body, hook: null };
    catUI(c, name === 'view');
    head.setAttribute('aria-controls', body.id || (body.id = 'cb_' + name));
    head.addEventListener('click', () => { const on = body.hidden; catSet(name, on); if (on) sec.scrollIntoView({ block: 'nearest' }); });   // 편 것이 칸 아래면 보이게
  });
  // 위 탭 4개 (JACK 1214 «가» 안 · 계획_메뉴정리.md): 지도 칸 아래 [보기] [설계] [검토] [내보내기] · 고른 탭의 카테고리만 보임 (.cat.tabOff · 스마트폰 html.mob 은 CSS 가 무시)
  // 처음 = 보기 (기억 안 함) · 코드가 카테고리를 펴면 (catSet · reveal) 그 카테고리의 탭으로 넘어감 · 볼 것 없는 탭 = 숨김 (브라우저 = 내보내기 · 3D 없는 프로젝트 = 내보내기만)
  const TAB_OF = { view: 'see', meas: 'see', pipe: 'design', trench: 'design', shore: 'design', river: 'design', grade: 'design',
    ai: 'review', qty: 'review', cf: 'review', chk: 'review', land: 'review', out: 'export', aipk: 'export', web: 'export' };
  const TAB = { cur: 'see' }, tabBtns = [...document.querySelectorAll('#sideTabs [data-tab]')];
  function tabGo(t) {
    if (!t) return;
    TAB.cur = t;
    tabBtns.forEach((b) => { const on = b.dataset.tab === t; b.classList.toggle('on', on); b.setAttribute('aria-selected', String(on)); });
    Object.keys(CAT).forEach((k) => CAT[k].sec.classList.toggle('tabOff', (TAB_OF[k] || 'see') !== t));
  }
  // 칸을 «보여 주기» (JACK 1214 검토): 접혀 있으면 펴고 (catSet 이 탭도 넘김) · 이미 펴져 있으면 그 탭으로 넘기고 옆 칸을 엶
  function catOpen(name) {
    if (!catIs(name)) { catSet(name, true); return; }
    if (TAB_OF[name] && TAB.cur !== TAB_OF[name]) tabGo(TAB_OF[name]);
    if ($('side').hidden) sideShow(true);
  }
  function tabAvail() {                                                  // 볼 것 없는 탭 숨김 · 고른 탭이 숨으면 앞 탭으로
    const flat = document.body.classList.contains('flat'), has = {};
    Object.keys(CAT).forEach((k) => { const s = CAT[k].sec; if (!s.hidden && !(flat && !s.hasAttribute('data-flat'))) has[TAB_OF[k] || 'see'] = true; });
    tabBtns.forEach((b) => { b.hidden = !has[b.dataset.tab]; });
    if (!has[TAB.cur]) { const b = tabBtns.find((x) => !x.hidden); if (b) tabGo(b.dataset.tab); }
  }
  // 단추 · 머리줄 id → 그 카테고리의 탭으로 (시험 · 칸 밖 단추 = 그대로) · 돌려줌 = 지금 탭
  function tabOf(id) { const el = typeof id === 'string' ? $(id) : id, sec = el && el.closest && el.closest('#side .cat'); if (sec) tabGo(TAB_OF[sec.dataset.cat] || 'see'); return TAB.cur; }
  const tabBadge = (t, n) => { const e = $('tabN_' + t); if (e) e.textContent = n > 0 ? String(n) : ''; };
  tabBtns.forEach((b) => b.addEventListener('click', () => {
    tabGo(b.dataset.tab);
    const sd = $('side'), y = $('sideTabs').offsetTop - 10;                // 굴려 내려가 있었으면 탭 줄 바로 아래부터 보이게
    if (sd.scrollTop > y) sd.scrollTop = Math.max(0, y);
  }));
  tabGo('see');
  // 단추 id → 그 카테고리를 펴고 오른쪽 칸을 띄워 보이게 굴림 (오른쪽 메뉴 · 시험)
  function reveal(id) {
    const el = $(id), sec = el && el.closest('#side .cat');
    if (!sec) return false;
    tabGo(TAB_OF[sec.dataset.cat] || 'see');                             // 다른 탭 것이면 그 탭으로 (JACK 1214)
    if (!catIs(sec.dataset.cat) && el !== CAT[sec.dataset.cat].head) catSet(sec.dataset.cat, true);
    if ($('side').hidden) sideShow(true);
    el.scrollIntoView({ block: 'nearest' });
    // 편 카테고리 안 내용(목록 · 표)이 다음 순간에 채워지면 위가 늘어나 단추가 칸 아래로 밀림 → 그린 뒤 한 번 더 (1126)
    requestAnimationFrame(() => el.scrollIntoView({ block: 'nearest' }));
    setTimeout(() => el.scrollIntoView({ block: 'nearest' }), 150);
    return true;
  }
  $('tgSide').addEventListener('click', () => sideShow($('side').hidden));
  // 조작법 (윗줄 ? · 밖 누르기 · Esc = 닫기)
  const helpPop = $('helpPop');
  function helpShow(on) { helpPop.hidden = !on; $('bHelp').classList.toggle('on', !!on); }
  $('bHelp').addEventListener('click', () => helpShow(helpPop.hidden));
  window.addEventListener('pointerdown', (e) => { if (!helpPop.hidden && !helpPop.contains(e.target) && !$('bHelp').contains(e.target)) helpShow(false); }, true);
  window.addEventListener('keydown', (e) => { if (e.key === 'Escape' && !helpPop.hidden) { helpShow(false); e.stopImmediatePropagation(); } }, true);
  window.addEventListener('pywebviewready', () => { hostShow(); tbRefresh(); webGet(); });
  hostShow();

  const P = window.RV_MAPPING || {};
  const ORG = Array.isArray(P.origin) ? P.origin.map(Number) : [0, 0, 0];
  const H0 = ORG[2] || 0, TZ = -H0;
  $('title').textContent = P.title || (P.source && P.source.kind === 'map' ? '3D 설계' : '3D 매핑');
  let beforeHome = () => Promise.resolve();
  $('bHome').addEventListener('click', () => { svLeave().then((go) => { if (go) call('go_home'); }); });   // 저장 안 한 것 → 묻기 (JACK 1127)
  $('bSave').addEventListener('click', () => svSave());

  // ---------------------------------------------------------------- 결과물 (JACK 1126 · 프로그램 안에서만): 폴더 · 잘라내기 · DEM 만들기 · 땅 아님 + 웹 공유 (따로 카테고리)
  // 프로그램 일 (crop_apply · crop_clear · add_outputs · export_web) → {ok, job} → job(id) 을 0.5 초마다 → 진행 막대 (일 종류의 카테고리 안).
  // 잘라내기 · DEM = 결과물을 다시 만듦 → 끝나면 다시 엶 · 웹 공유 = 끝나면 주소 + [주소 복사] · [열기]. 3D 없는 프로젝트도 됨 (잘라내기 빼고).
  // ng = «땅 아님» 그리기 시작 (3D 화면만 · 아래에서 채움) · ngGet = 땅 아님 목록 다시 읽기
  const TB = { id: null, kind: '', crop: null, flush: () => Promise.resolve(), cut: null, onCrop: () => {}, ng: null, ngGet: () => Promise.resolve() };
  const tbBox = $('trimBox'), tbProg = $('tbProg');
  const ngHost = () => { const h = HOST(); return !!h && typeof h.nonground_set === 'function'; };
  function tbShow(on) { catSet('out', on); }                            // 결과물 카테고리 펴기 · 접기 (몸 = trimBox)
  CAT.out.hook = (on) => {
    $('tbCut').hidden = !TB.cut;
    const noNg = !TB.ng || !ngHost();
    $('ngRow').hidden = noNg; $('ngDraw').hidden = noNg;
    $('tbDem').querySelector('span').textContent = (Array.isArray(P.outputs) && P.outputs.includes('dtm')) ? 'DEM 다시 만들기' : 'DEM 만들기';
    if (on && HOST()) { tbCropGet(); if (TB.ng) TB.ngGet(); workGet(); }
    TB.onCrop();
  };
  // 중간 파일 삭제 (JACK 1214): 크기를 보여 주고 · 두 번 눌러야 삭제 (되돌릴 수 없음) · 없으면 단추 숨김
  const WK = { gb: 0, arm: 0, busy: false };
  function workPaint() { const b = $('tbWork'); if (!b) return; b.hidden = !(WK.gb > 0);
    b.querySelector('span').textContent = WK.busy ? '삭제하는 중' : WK.arm ? '삭제 확인 (' + WK.gb + ' GB)' : '중간 파일 삭제 (' + WK.gb + ' GB)'; }
  function workGet() { const h = HOST(); if (!h || typeof h.work_info !== 'function') return;
    Promise.resolve(h.work_info()).then((r) => { WK.gb = r && r.ok && r.exists ? Math.max(0.01, num(r.gb, 0)) : 0; workPaint(); }, () => {}); }
  if ($('tbWork')) $('tbWork').addEventListener('click', () => {
    if (WK.busy) return;
    if (TB.id != null) { toast('다른 일 하는 중'); return; }
    if (!WK.arm) { WK.arm = setTimeout(() => { WK.arm = 0; workPaint(); }, 5000); workPaint(); toast('한 번 더 누르면 삭제 · 삭제 후 결과물 추가 · 자르기 · DEM 생성 · 원본 사진 보기 불가'); return; }
    clearTimeout(WK.arm); WK.arm = 0; WK.busy = true; workPaint();
    Promise.resolve(HOST().work_delete()).then((r) => { WK.busy = false;
      if (r && r.ok) { toast('중간 파일 삭제 · ' + r.gb + ' GB'); WK.gb = 0; workPaint(); } else { toast(String((r && r.msg) || '삭제 실패')); workGet(); }
    }, (e) => { WK.busy = false; toast(errText(e)); workGet(); });
  });
  function tbRefresh() { if (HOST() && catIs('out')) CAT.out.hook(true); }   // 기억된 «펴짐» · 프로그램 연결 뒤 상태 다시 읽기
  function tbCropGet() {
    return call('crop_get').then((r) => {
      const pg = r && Array.isArray(r.polygon) && r.polygon.length >= 3 ? r.polygon.map((q) => [Number(q[0]), Number(q[1])]) : null;
      TB.crop = pg;
      let a = 0;
      if (pg) for (let i = 0, j = pg.length - 1; i < pg.length; j = i++) a += (pg[j][0] + pg[i][0]) * (pg[j][1] - pg[i][1]);
      $('tbState').textContent = pg ? '잘림 · 점 ' + pg.length + '개 · ' + Math.abs(a / 2).toLocaleString('ko-KR', { maximumFractionDigits: 0 }) + ' m²' : '잘린 곳 없음';
      $('tbClear').hidden = !pg;
      TB.onCrop();
      return pg;
    });
  }
  function tbJobUI(st, pct, line) {
    tbProg.hidden = false;
    $('tbBar').style.width = clamp(num(pct, 0), 0, 100) + '%';
    $('tbLine').textContent = line || '';
    tbProg.classList.toggle('fail', st === 'fail');
    tbProg.classList.toggle('done', st === 'done');
    tbProg.dataset.st = st;
    const busy = st === 'run';
    ['tbCut', 'tbDem', 'tbWeb', 'tbClear', 'ngDraw', 'ngClear'].forEach((id) => { $(id).disabled = busy; });
  }
  // kind = 'crop' · 'clear' · 'dem' · 'web' · 'ng' (땅 아님) · start = 프로그램 일 시작 (→ {ok, job}) · 진행 막대 = 웹 공유 카테고리 또는 결과물 카테고리
  function tbJob(kind, start) {
    if (TB.id != null) { toast('다른 일 하는 중'); return; }
    const web = kind === 'web', cat = web ? 'web' : 'out';
    catOpen(cat);
    if (web) { $('tbUrlRow').before(tbProg); $('tbUrlRow').hidden = true; } else tbBox.appendChild(tbProg);
    TB.kind = kind;
    tbJobUI('run', 0, '준비');
    TB.flush().then(start).then((r) => {
      if (!r || r.ok === false || r.job == null) { tbJobUI('fail', 0, (r && r.msg) || '못 함'); return; }
      TB.id = r.job;
      tbPoll();
    }, (e) => tbJobUI('fail', 0, errText(e)));
  }
  function tbPoll() {
    setTimeout(() => {
      call('job', TB.id).then((r) => {
        if (!r) { TB.id = null; tbJobUI('fail', 0, '연결 끊김'); return; }
        if (r.state === 'done') {
          TB.id = null;
          if (TB.kind === 'web') {
            tbJobUI('done', 100, r.line || '끝');
            if (r.url) { WEB.dirty = 0; webSet(String(r.url), 0); webGet(); }
          } else {
            tbJobUI('done', 100, '다 만듦 · 다시 여는 중');
            // 다시 열면 모은 것이 사라짐 → 만드는 동안 고친 것도 먼저 씀 (결과물은 이미 새로 썼음 · JACK 1127)
            setTimeout(() => { svWrite().then(() => location.reload(), () => location.reload()); }, 700);
          }
        } else if (r.state === 'fail') { TB.id = null; tbJobUI('fail', r.pct, r.line || '못 함'); }
        else { tbJobUI('run', r.pct, r.line); tbPoll(); }
      });
    }, 500);
  }
  $('bFiles').addEventListener('click', () => call('open_results'));
  $('tbCut').addEventListener('click', () => { if (TB.cut) TB.cut(null); });
  $('tbDem').addEventListener('click', () => tbJob('dem', () => call('add_outputs', ['dtm'])));
  // 패키지 저장 (JACK 1214): 프로젝트 (+ 360 짝) → 파일 하나 (.aerosite) · 다른 PC 에서 처음 화면 «패키지 열기»
  if ($('tbPkg')) $('tbPkg').addEventListener('click', () => {
    const b = $('tbPkg'); if (b.disabled) return;
    if (TB.id != null) { toast('다른 일 하는 중'); return; }
    const done = () => { b.disabled = false; b.querySelector('span').textContent = '패키지로 내보내기'; };
    b.disabled = true; b.querySelector('span').textContent = '내보내는 중';
    TB.flush().then(() => call('export_package')).then((r) => {
      done();
      if (!r) return;                                                   // 취소
      if (r.ok) toast('패키지로 내보냄 · ' + r.gb + ' GB' + (r.pair ? ' · 360 포함' : '') + ' · ' + r.path);
      else toast(String(r.msg || '저장 실패'));
    }, (e) => { done(); toast(errText(e)); });
  });
  $('tbClear').addEventListener('click', () => toast('잘라내기 없애고 결과물 다시 만들기', () => tbJob('clear', () => call('crop_clear')), '없애기'));

  // ---------------------------------------------------------------- 웹 공유 (JACK 1126 «웹 공유 따로» · NAS · 프로그램 안에서만): 올리기 · 주소 복사 · 열기 · 상태
  // 상태 = 프로그램의 올린 기록 (list_shares · 열쇠 = 프로젝트 폴더) 에서 이 폴더를 찾음 · 없으면 «올리기 전»
  function projDir() {
    try {
      if (location.protocol !== 'file:') return '';
      let p = decodeURIComponent(location.pathname).replace(/\/[^/]*$/, '');
      if (/^\/[A-Za-z]:/.test(p)) p = p.slice(1);
      return (location.host ? '//' + location.host : '') + p;
    } catch (e) { return ''; }
  }
  const normPath = (s) => String(s || '').replace(/[\\/]+/g, '/').replace(/\/$/, '').toLowerCase();
  // ---------------------------------------------------------------- QR 코드 (JACK 1215 «주소와 QR코드가 같이» · 바깥 자료 없이 여기서 만듦)
  // 바이트 꼴 · 오류 정정 M · 1 ~ 10 판 (213 바이트까지 — 웹 공유 주소는 80 자 안팎) · 가림 무늬 8 가지 중 벌점 낮은 것 · 돌려줌 = 칸 배열 (true = 검정) 또는 null (너무 김)
  function qrMatrix(text) {
    const B = Array.from(new TextEncoder().encode(String(text)));
    // 판마다 [오류 정정 낱말 수 (묶음마다), 묶음 [개수, 자료 낱말] …] · 맞춤 무늬 자리
    const EC = [null, [10, [1, 16]], [16, [1, 28]], [26, [1, 44]], [18, [2, 32]], [24, [2, 43]], [16, [4, 27]], [18, [4, 31]], [22, [2, 38], [2, 39]], [22, [3, 36], [2, 37]], [26, [4, 43], [1, 44]]];
    const AL = [null, [], [6, 18], [6, 22], [6, 26], [6, 30], [6, 34], [6, 22, 38], [6, 24, 42], [6, 26, 46], [6, 28, 50]];
    let ver = 0, cap = 0;
    for (let v = 1; v <= 10; v++) {
      cap = EC[v].slice(1).reduce((a, g) => a + g[0] * g[1], 0);
      if (B.length <= cap - (v < 10 ? 2 : 3)) { ver = v; break; }
    }
    if (!ver) return null;
    // 자료 비트: 꼴 0100 · 글자 수 (8 또는 16 비트) · 바이트 · 끝 0000 · 채움 EC 11
    const bits = [];
    const put = (x, n) => { for (let i = n - 1; i >= 0; i--) bits.push((x >> i) & 1); };
    put(4, 4); put(B.length, ver < 10 ? 8 : 16); B.forEach((b) => put(b, 8));
    for (let i = 0; i < 4 && bits.length < cap * 8; i++) bits.push(0);
    while (bits.length % 8) bits.push(0);
    const data = [];
    for (let i = 0; i < bits.length; i += 8) data.push(bits.slice(i, i + 8).reduce((a, b) => a * 2 + b, 0));
    for (let k = 0; data.length < cap; k++) data.push(k % 2 ? 0x11 : 0xEC);
    // 리드-솔로몬 (GF(256) · 0x11D)
    const EXP = new Uint8Array(512), LOG = new Uint8Array(256);
    for (let i = 0, x = 1; i < 255; i++) { EXP[i] = x; LOG[x] = i; x <<= 1; if (x & 256) x ^= 0x11D; }
    for (let i = 255; i < 512; i++) EXP[i] = EXP[i - 255];
    const mul = (a, b) => (a && b ? EXP[LOG[a] + LOG[b]] : 0);
    const nec = EC[ver][0];
    let gen = [1];
    for (let i = 0; i < nec; i++) { const g2 = new Array(gen.length + 1).fill(0); gen.forEach((c, j) => { g2[j] ^= c; g2[j + 1] ^= mul(c, EXP[i]); }); gen = g2; }
    const rs = (d) => { const r = new Array(nec).fill(0); d.forEach((b) => { const f = b ^ r.shift(); r.push(0); if (f) for (let j = 0; j < nec; j++) r[j] ^= mul(gen[j + 1], f); }); return r; };
    const blocks = [];
    let at = 0;
    EC[ver].slice(1).forEach(([cnt, n]) => { for (let i = 0; i < cnt; i++) { const d = data.slice(at, at + n); at += n; blocks.push([d, rs(d)]); } });
    const cw = [];
    for (let i = 0, mx = Math.max(...blocks.map((b) => b[0].length)); i < mx; i++) blocks.forEach((b) => { if (i < b[0].length) cw.push(b[0][i]); });
    for (let i = 0; i < nec; i++) blocks.forEach((b) => cw.push(b[1][i]));
    // 칸 놓기: 기능 무늬 (찾기 · 띠 · 맞춤 · 꼴 정보 자리) 먼저 · 나머지에 자료를 지그재그로
    const n = 17 + 4 * ver, M = [], F = [];
    for (let i = 0; i < n; i++) { M.push(new Array(n).fill(false)); F.push(new Array(n).fill(false)); }
    const set = (r, c, v) => { if (r >= 0 && c >= 0 && r < n && c < n) { M[r][c] = !!v; F[r][c] = true; } };
    const finder = (r0, c0) => { for (let r = -1; r <= 7; r++) for (let c = -1; c <= 7; c++) set(r0 + r, c0 + c, r >= 0 && r <= 6 && c >= 0 && c <= 6 && (r === 0 || r === 6 || c === 0 || c === 6 || (r >= 2 && r <= 4 && c >= 2 && c <= 4))); };
    finder(0, 0); finder(0, n - 7); finder(n - 7, 0);
    for (let i = 8; i < n - 8; i++) { set(6, i, i % 2 === 0); set(i, 6, i % 2 === 0); }
    AL[ver].forEach((r) => AL[ver].forEach((c) => {
      if ((r === 6 && c === 6) || (r === 6 && c === n - 7) || (r === n - 7 && c === 6)) return;
      for (let dr = -2; dr <= 2; dr++) for (let dc = -2; dc <= 2; dc++) set(r + dr, c + dc, Math.max(Math.abs(dr), Math.abs(dc)) !== 1);
    }));
    for (let i = 0; i < 9; i++) { if (!F[8][i]) set(8, i, 0); if (!F[i][8]) set(i, 8, 0); }      // 꼴 정보 자리 (값은 나중)
    for (let i = 0; i < 8; i++) { set(8, n - 1 - i, 0); set(n - 1 - i, 8, 0); }
    set(n - 8, 8, 1);                                                                               // 늘 검은 칸
    if (ver >= 7) {                                                                                 // 판 정보 (18 비트 · BCH 0x1F25)
      let v = ver << 12;
      for (let i = 17; i >= 12; i--) if ((v >> i) & 1) v ^= 0x1F25 << (i - 12);
      const info = (ver << 12) | v;
      for (let i = 0; i < 18; i++) { const b = (info >> i) & 1, r = Math.floor(i / 3), c = n - 11 + (i % 3); set(r, c, b); set(c, r, b); }
    }
    const allBits = [];
    cw.forEach((b) => { for (let i = 7; i >= 0; i--) allBits.push((b >> i) & 1); });
    let bi = 0;
    for (let c = n - 1, up = true; c > 0; c -= 2, up = !up) {
      if (c === 6) c--;
      for (let k = 0; k < n; k++) {
        const r = up ? n - 1 - k : k;
        for (let dc = 0; dc < 2; dc++) { const cc = c - dc; if (!F[r][cc]) { M[r][cc] = bi < allBits.length ? !!allBits[bi] : false; bi++; } }
      }
    }
    // 가림 무늬 고르기 (벌점: 같은 색 줄 · 2×2 덩어리 · 검정 비율) → 꼴 정보 (M = 00 · BCH 0x537 · XOR 0x5412)
    const MASK = [(r, c) => (r + c) % 2 === 0, (r) => r % 2 === 0, (r, c) => c % 3 === 0, (r, c) => (r + c) % 3 === 0, (r, c) => (Math.floor(r / 2) + Math.floor(c / 3)) % 2 === 0,
      (r, c) => (r * c) % 2 + (r * c) % 3 === 0, (r, c) => ((r * c) % 2 + (r * c) % 3) % 2 === 0, (r, c) => ((r + c) % 2 + (r * c) % 3) % 2 === 0];
    const build = (mk) => {
      const Q = M.map((row, r) => row.map((v, c) => (F[r][c] ? v : v !== MASK[mk](r, c))));
      let f = mk << 10;                                              // 오류 정정 M = 00
      for (let i = 14; i >= 10; i--) if ((f >> i) & 1) f ^= 0x537 << (i - 10);
      const fm = ((mk << 10) | f) ^ 0x5412;
      for (let i = 0; i < 15; i++) {
        const b = !!((fm >> i) & 1);
        if (i < 6) Q[i][8] = b; else if (i < 8) Q[i + 1][8] = b; else Q[n - 15 + i][8] = b;      // 세로: 위 → 아래
        if (i < 8) Q[8][n - 1 - i] = b; else if (i < 9) Q[8][7] = b; else Q[8][14 - i] = b;      // 가로: 오른쪽 → 왼쪽
      }
      return Q;
    };
    const score = (Q) => {
      let p = 0, dark = 0;
      for (let a = 0; a < n; a++) {
        for (const line of [Q[a], Q.map((row) => row[a])]) {
          let run = 1;
          for (let i = 1; i <= n; i++) { if (i < n && line[i] === line[i - 1]) run++; else { if (run >= 5) p += run - 2; run = 1; } }
        }
      }
      for (let r = 0; r < n; r++) for (let c = 0; c < n; c++) { if (Q[r][c]) dark++; if (r + 1 < n && c + 1 < n && Q[r][c] === Q[r][c + 1] && Q[r][c] === Q[r + 1][c] && Q[r][c] === Q[r + 1][c + 1]) p += 3; }
      return p + Math.floor(Math.abs(dark * 100 / (n * n) - 50) / 5) * 10;
    };
    let best = null, bs = Infinity;
    for (let mk = 0; mk < 8; mk++) { const Q = build(mk), s2 = score(Q); if (s2 < bs) { bs = s2; best = Q; } }
    return best;
  }
  function qrDraw(cv, text, px) {                                  // 칸 배열 → 캔버스 (흰 바탕 · 둘레 4 칸 여백) · 못 만들면 false
    const m = text ? qrMatrix(text) : null;
    if (!m) { cv.width = cv.height = 1; return false; }
    const n = m.length, q = 4, k = Math.max(1, Math.ceil(px * Math.min(2, devicePixelRatio || 1) / (n + 2 * q))), sz = (n + 2 * q) * k, c = cv.getContext('2d');
    const dp = Math.min(2, devicePixelRatio || 1);
    cv.width = cv.height = sz; cv.style.width = cv.style.height = (sz / dp) + 'px';   // 칸 하나가 화면 점 정수 개 (어긋난 배율 = 칸 폭이 섞여 판독이 어려움 · 1215 검토)
    c.fillStyle = '#fff'; c.fillRect(0, 0, sz, sz); c.fillStyle = '#000';
    for (let r = 0; r < n; r++) for (let x = 0; x < n; x++) if (m[r][x]) c.fillRect((x + q) * k, (r + q) * k, k, k);
    return true;
  }
  // 단추 이름 (JACK 1215): «공유 업로드» · 올린 뒤 PC 에서 바뀐 파일이 있으면 «공유 업데이트» + 깜박임 (WEB.dirty = share_pending 이 센 수)
  const WEB = { dirty: 0, n: 0 };
  function webLabel() {
    const u = $('tbUrl').value, up = !!u && WEB.dirty > 0, b = $('tbWeb'), st = $('webState');
    b.querySelector('span').textContent = up ? '공유 업데이트' : '공유 업로드';
    b.classList.toggle('upd', up);
    b.title = up ? '올린 뒤 바뀐 파일 ' + WEB.dirty + '개 · 웹 공유본 갱신' : '웹 주소로 올리기 (NAS · 바뀐 파일만)';
    st.textContent = u ? (up ? '수정됨 · 바뀐 파일 ' + WEB.dirty + '개' : '올림' + (WEB.n ? ' · 파일 ' + WEB.n + '개' : '')) : '올리기 전';
    st.classList.toggle('on', !!u && !up); st.classList.toggle('upd', up);
    $('webTag').textContent = u ? (up ? '수정됨' : '올림') : '';
    $('webTag').classList.toggle('warn', up);
  }
  function webSet(url, n) {
    const u = String(url || '');
    $('tbUrl').value = u;
    $('tbUrlRow').hidden = !u;
    $('tbCopy').disabled = !u; $('tbOpen').disabled = !u;
    WEB.n = n || 0; if (!u) WEB.dirty = 0;
    $('tbQr').hidden = !(u && qrDraw($('tbQrC'), u, 132));               // 주소 아래 QR (누르면 크게)
    if (!u) qrClose();
    webLabel();
  }
  function webDirty() {                                              // 올린 기록과 PC 파일을 견줌 (프로그램 · NAS 안 씀)
    const h = HOST(), me = projDir();
    if (!h || typeof h.share_pending !== 'function' || !me || !$('tbUrl').value || TB.id != null) return Promise.resolve();
    return Promise.resolve().then(() => h.share_pending(me)).then((r) => { if (r && r.ok !== false && TB.id == null) { WEB.dirty = r.shared ? num(r.n, 0) : 0; webLabel(); } }, () => {});
  }
  function qrClose() { $('qrPop').hidden = true; }
  function qrOpen() {
    const u = $('tbUrl').value;
    if (!u) return;
    const px = Math.round(Math.max(220, Math.min(460, Math.min(innerWidth, innerHeight) * 0.6)));
    if (!qrDraw($('qrBig'), u, px)) return;
    $('qrUrl').textContent = u;
    $('qrPop').hidden = false;
  }
  function webGet() {
    const h = HOST(), me = normPath(projDir());
    if (!h || typeof h.list_shares !== 'function' || !me || TB.id != null) return Promise.resolve(null);
    return Promise.resolve().then(() => h.list_shares()).then((L) => {
      const hit = (Array.isArray(L) ? L : []).find((x) => x && normPath(x.path) === me);
      if (hit && hit.url) { webSet(hit.url, hit.files); webDirty(); } else if (!$('tbUrl').value) webSet('', 0);
      return hit || null;
    }, () => null);
  }
  CAT.web.hook = (on) => { if (on) webGet(); };
  // 올리기 = 팝업 (JACK 1214): 부서 · 담당자 (전국 촬영 지도 · 비밀번호 칸에 보임) · 비밀번호 (웹에서 볼 때 침 · 보관하지 않음) · 실사 3D 포함
  const wmMsg = (t) => { $('wmMsg').textContent = t || ''; };
  // 팝업 바탕 · 열기 · 닫기 = 여기 (앞쪽) 에 둠: 3D 를 안 만든 프로젝트는 아래에서 일찍 끝나는데 웹 공유 팝업은 그때도 써야 함
  //   (뒤쪽에 두면 선언 전에 불려 ReferenceError · 다른 AI 검토 1215). 새 관 창을 그냥 닫을 때 할 일은 dlgOnClose 로 나중에 이음.
  const dlgBack = $('dlgBack');
  let dlgOnClose = null;
  function dlgShow(id) { dlgBack.hidden = false; ['pipeDlg', 'obstDlg', 'npDlg', 'webDlg', 'gcpDlg'].forEach((k) => { if ($(k)) $(k).hidden = k !== id; }); }
  function dlgClose() { dlgBack.hidden = true; if (dlgOnClose) dlgOnClose(); }
  dlgBack.addEventListener('click', (e) => { if (e.target === dlgBack) dlgClose(); });
  dlgBack.querySelectorAll('.dlgX').forEach((b) => b.addEventListener('click', dlgClose));
  $('tbWeb').addEventListener('click', () => {
    if (TB.id != null) { toast('다른 일 하는 중'); return; }
    const h = HOST();
    if (!h || typeof h.share_form !== 'function') { tbJob('web', () => call('export_web')); return; }   // 옛 프로그램 = 팝업 없이
    Promise.resolve().then(() => h.share_form()).then((r) => {
      if (!r || r.ok === false) { toast((r && r.msg) || '웹 공유 준비 실패'); return; }
      $('wmDept').value = r.dept || ''; $('wmOwner').value = r.owner || ''; $('wmPw').value = ''; $('wmPw2').value = '';
      $('wmGsRow').hidden = !r.gs; $('wmGs').checked = r.gs_on !== false;
      $('wmNote').textContent = r.locked ? '지난번과 같은 비밀번호 = 바뀐 파일만 · 다른 비밀번호 = 전체 다시 올림' : (r.shared ? '비밀번호 적용 → 전체 다시 올림' : '');
      wmMsg('');
      dlgShow('webDlg');
      (r.dept ? (r.owner ? $('wmPw') : $('wmOwner')) : $('wmDept')).focus();
    }, (e) => toast(errText(e)));
  });
  $('wmForm').addEventListener('submit', (ev) => {
    ev.preventDefault();
    const dept = $('wmDept').value.trim(), owner = $('wmOwner').value.trim(), pw = $('wmPw').value;
    if (!dept) { wmMsg('부서 입력 필요'); $('wmDept').focus(); return; }
    if (!owner) { wmMsg('담당자 입력 필요'); $('wmOwner').focus(); return; }
    if (pw.length < 8 || /^\d+$/.test(pw)) { wmMsg('비밀번호 8자 이상 · 숫자만은 불가'); $('wmPw').focus(); return; }
    if (pw !== $('wmPw2').value) { wmMsg('비밀번호 확인 불일치'); $('wmPw2').focus(); return; }
    const opts = { dept, owner, pw, gs: $('wmGsRow').hidden ? true : $('wmGs').checked };
    $('wmPw').value = ''; $('wmPw2').value = '';
    dlgClose();
    tbJob('web', () => call('export_web', opts));
  });
  $('tbUrl').addEventListener('focus', () => $('tbUrl').select());
  $('tbCopy').addEventListener('click', () => {
    const u = $('tbUrl').value;
    if (u) hostCall('copy_text', u).then((r) => { if (r && r.ok !== false) toast('주소 복사됨'); else copyText(u); }, () => copyText(u));
  });
  $('tbOpen').addEventListener('click', () => { const u = $('tbUrl').value; if (u) hostCall('open_url', u).catch(() => copyText(u)); });
  $('tbQr').addEventListener('click', qrOpen);
  $('qrCopy').addEventListener('click', () => $('tbCopy').click());           // 팝업 안 [주소 복사] (메신저에 붙여 넣기)
  $('qrImg').addEventListener('click', () => {                                // [QR 복사] = 그림으로 (JACK 1215 «단추 두 개» — 글자와 그림은 한 번에 못 붙임)
    let png = '';
    try { png = $('qrBig').toDataURL('image/png'); } catch (e) { png = ''; }
    if (!png) { toast('QR 복사 실패'); return; }
    hostCall('copy_image', png).then((r) => toast(r && r.ok !== false ? 'QR 그림 복사됨' : 'QR 복사 실패'), () => toast('QR 복사 실패 · 프로그램 업데이트 필요'));
  });
  $('qrPop').addEventListener('pointerdown', (e) => { if (!e.target.closest('.qrBox')) qrClose(); });   // 팝업 밖 아무 데나 = 닫기
  window.addEventListener('keydown', (e) => { if (e.key === 'Escape' && !$('qrPop').hidden) qrClose(); });
  setInterval(() => { if (!document.hidden) webDirty(); }, 15000);           // 저장으로 파일이 바뀌면 단추가 «공유 업데이트» 로
  webGet();

  // 3D 를 안 만든 프로젝트 (결과물 고르기 · 1.0.15) → 위에서 본 미리보기 그림 + 만든 것 · 오른쪽 칸 = 결과물 · 웹 공유만 (body.flat · css)
  if (Array.isArray(P.outputs) && !P.outputs.includes('mesh') && !P.outputs.includes('gs')) {     // 가우시안만 = 3D 화면 (아래 loadMesh)
    const NM = { ortho: '정사영상', dsm: 'DSM', dtm: 'DTM', las: '점구름 LAS', contour: '등고선' };
    document.body.classList.add('flat');
    ['bPipes', 'hObst', 'tgEdit', 'tgQty', 'bXray', 'bCheck', 'bDtm', 'bTop', 'vView', 'vWalk', 'c', 'ov', 'load', 'vShot', 'bShpOut'].forEach((id) => { $(id).style.display = 'none'; });   // 그림 저장 · SHP 내보내기 = 결과물 칸으로 옮김 → 3D 없으면 숨김 (JACK 1214)
    tabAvail();                                                          // 탭 = 내보내기만 (JACK 1214)
    const f = document.createElement('div'); f.id = 'flat';
    f.innerHTML = '<img src="data/미리보기.png" alt=""><div class="fl">3D 모델 없음 · 만든 것: ' + P.outputs.map((k) => NM[k] || k).join(' · ') + '</div>';
    if (window.dhSrc) { const im = f.querySelector('img'); im.removeAttribute('src'); window.dhSrc('data/미리보기.png').then((u) => { im.src = u; }, () => {}); }   // 잠가 올린 공유본 = 풀어서
    document.body.appendChild(f);
    if (P.rtk_rms > (P.gps ? 10 : 1)) setTimeout(() => toast('위치 맞춤 이상 (어긋남 ' + P.rtk_rms.toFixed(1) + ' m) → 길이 · 수량 쓰지 말 것 · 매핑 다시'), 1500);   // 1216 실측: 95.7 m = 현장이 77 % 크기
    $('info').textContent = '사진 ' + (P.registered || '?') + '/' + (P.photos || '?') + '장 · ' + (P.gps ? 'GPS' : 'RTK') + ' 어긋남 ' + (P.rtk_rms != null ? P.rtk_rms.toFixed(2) + ' m' : '-') + ' · ' + (P.crs || 'EPSG:5186') + ' + ' + (P.height || 'EGM2008');
    tbRefresh();
    window.addEventListener('keydown', (e) => { if (e.key === 'Escape' && !dlgBack.hidden) dlgClose(); });   // 3D 없는 화면 = 아래 단축키 묶음이 없어 여기서
    window.__map3d = { flat: true, reveal: reveal, catSet: catSet, catIs: catIs, tabOf: tabOf, tab: () => TAB.cur };
    window.__dhMcp = () => JSON.stringify({ ok: false, msg: '3D 모델 없는 프로젝트 · 설계 명령 없음' });   // AI 명령 창구 (3D 화면 끝 참고)
    return;
  }
  const cv = $('c'), ovc = $('ov'), ov = ovc.getContext('2d');
  const gl = cv.getContext('webgl2', { antialias: true, preserveDrawingBuffer: true, stencil: true });
  if (!gl) { $('load').textContent = 'WebGL2 없음'; return; }
  const fext = gl.getExtension('EXT_color_buffer_float');
  cv.addEventListener('webglcontextlost', (e) => {                    // 그래픽 메모리 부족 등으로 끊기면 알리고 다시 엶 (1126 검토)
    e.preventDefault(); const t = $('toast'); if (t) { t.textContent = '그래픽 메모리 부족 · 다시 여는 중'; t.classList.add('show'); }
    setTimeout(() => location.reload(), 1500);
  });
  const maxTex = gl.getParameter(gl.MAX_TEXTURE_SIZE) || 4096;

  // ---------------------------------------------------------------- 셰이더
  function prog(vs, fs) {
    const sh = (t, s) => { const o = gl.createShader(t); gl.shaderSource(o, '#version 300 es\nprecision highp float;\n' + s); gl.compileShader(o);
      if (!gl.getShaderParameter(o, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(o)); return o; };
    const p = gl.createProgram(); gl.attachShader(p, sh(gl.VERTEX_SHADER, vs)); gl.attachShader(p, sh(gl.FRAGMENT_SHADER, fs));
    gl.bindAttribLocation(p, 0, 'aP'); gl.bindAttribLocation(p, 1, 'aT'); gl.bindAttribLocation(p, 2, 'aN');
    gl.linkProgram(p); if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(p));
    const u = {}; for (let i = 0, n = gl.getProgramParameter(p, gl.ACTIVE_UNIFORMS); i < n; i++) { const a = gl.getActiveUniform(p, i); u[a.name] = gl.getUniformLocation(p, a.name); }
    return { p, u };
  }
  // 부지정지 (JACK 1127): 정지 범위 (평탄면 + 사면 세모 합 · 위에서 본) 안 모델 면은 버림 → 원래 땅 · 나무 · 건물이 빠지고 정지 면 그물이 보임 (MESH · 맨땅 셰이더 둘 다)
  //   범위 = 부호 거리 질감 gz (칸 가운데 값 · 안 = + · gr = 범위 · gn = 칸 수) 를 네 칸 이중선형 → > 0 이면 버림 = 칸보다 매끈한 경계 (톱니 없음)
  const GD_U = 'uniform sampler2D gz; uniform vec4 gr; uniform vec2 gn; uniform float gOn;\n';
  const GD_CUT = '  if (gOn > 0.5) { vec2 gp = (w.xy - gr.xy) / gr.zw * gn - 0.5, gf = fract(gp); ivec2 gi = ivec2(floor(gp));\n' +   // 셰이더 끝에 (미분 셈 뒤)
    '    if (gi.x >= 0 && gi.y >= 0 && gi.x < int(gn.x) - 1 && gi.y < int(gn.y) - 1 && mix(mix(texelFetch(gz, gi, 0).r, texelFetch(gz, gi + ivec2(1, 0), 0).r, gf.x),\n' +
    '      mix(texelFetch(gz, gi + ivec2(0, 1), 0).r, texelFetch(gz, gi + ivec2(1, 1), 0).r, gf.x), gf.y) > 0.0) discard; }\n';
  // 모델: 질감 + 땅 위 그림 (터파기 영역 · 관 띠 · 자른 선 = 위에서 본 그림 두 장 · 가까이 dl · 전체 dg · 미리 곱한 알파)
  const MESH = prog('in vec3 aP; in vec2 aT; uniform mat4 M; out vec2 t; out vec3 w; void main(){ t = aT; w = aP; gl_Position = M * vec4(aP, 1.0); }',
    'in vec2 t; in vec3 w; uniform sampler2D tex, dg, dl; uniform vec4 rg, rl; uniform float dOn; out vec4 o;\n' + GD_U +
    'void main(){ vec4 c4 = texture(tex, t); if (c4.a < 0.3) discard; vec3 c = c4.rgb;\n' +   // 투명한 곳 = 안 그림 (나무 잎 사이 · JPG 질감은 늘 1)
    '  if (dOn > 0.5) {\n' +
    '    vec2 ug = (w.xy - rg.xy) / rg.zw, ul = (w.xy - rl.xy) / rl.zw; vec4 a = texture(dg, ug), b = texture(dl, ul);\n' +
    '    bool il = all(greaterThanEqual(ul, vec2(0.0))) && all(lessThanEqual(ul, vec2(1.0)));\n' +
    '    bool ig = all(greaterThanEqual(ug, vec2(0.0))) && all(lessThanEqual(ug, vec2(1.0)));\n' +
    '    vec4 d = il ? b : ig ? a : vec4(0.0); c = c * (1.0 - d.a) + d.rgb; }\n' +
    GD_CUT + '  o = vec4(c, 1.0); }');
  const FLAT = prog('in vec3 aP; uniform mat4 M; void main(){ gl_Position = M * vec4(aP, 1.0); }',
    'uniform vec4 col; out vec4 o; void main(){ o = col; }');
  const PICK = prog('in vec3 aP; uniform mat4 M; out vec3 w; void main(){ w = aP; gl_Position = M * vec4(aP, 1.0); }',
    'in vec3 w; uniform float id; out vec4 o; void main(){ o = vec4(w, id); }');
  // 화면 전체 세모 (깊이 = 가장 멀리): 구덩이 자리 깊이 지우기
  const FULL = prog('void main(){ vec2 p = vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2)); gl_Position = vec4(p * 2.0 - 1.0, 1.0, 1.0); }',
    'out vec4 o; void main(){ o = vec4(0.0); }');
  const emptyVao = gl.createVertexArray();

  // 관 · 터파기 (360 보기의 PFS · TFS 를 그대로 · 꼭짓점 셰이더만 3D 시점 · 투영: v_rel = 세계 − 눈)
  const PVS = '#version 300 es\n' +
    'in vec3 a_pos; in vec3 a_nrm; in vec3 a_col; in vec4 a_aux;\n' +
    'uniform mat4 u_vp; uniform vec3 u_off;\n' +
    'out vec3 v_rel, v_nrm, v_col; out vec4 v_aux;\n' +
    'invariant gl_Position;\n' +
    'void main(){ vec3 rel = a_pos + u_off; v_rel = rel; v_nrm = a_nrm; v_col = a_col; v_aux = a_aux; gl_Position = u_vp * vec4(rel, 1.0); }\n';
  const SUN_GL = 'const vec3 SUN = vec3(-0.36682, 0.44833, 0.81514);\n';
  const PFS = '#version 300 es\n' +
    'precision highp float;\n' +
    'in vec3 v_rel, v_nrm, v_col; out vec4 o;\n' +
    'uniform vec3 u_f, u_r; uniform vec2 u_fade; uniform float u_alpha;\n' + SUN_GL +
    'void main(){\n' +
    '  float a = u_alpha * clamp(1.0 - (length(v_rel.xy) - u_fade.x) / (u_fade.y - u_fade.x), 0.0, 1.0);\n' +
    '  if (a < 0.004) discard;\n' +
    '  vec3 N = normalize(v_nrm), V = normalize(-v_rel);\n' +
    '  float sky = 0.5 + 0.5 * N.z;\n' +
    '  float dif = max(dot(N, SUN), 0.0);\n' +
    '  float fill = max(dot(N, normalize(V + vec3(0.0, 0.0, 0.6))), 0.0);\n' +
    '  float sp = pow(max(dot(N, normalize(SUN + V)), 0.0), 36.0);\n' +
    '  float rim = pow(1.0 - abs(dot(N, V)), 3.0);\n' +
    '  vec3 c = v_col * (0.10 + 0.30 * sky + 0.45 * dif + 0.22 * fill) + 0.32 * sp + 0.10 * rim * mix(v_col, vec3(1.0), 0.5);\n' +
    '  o = vec4(min(c, vec3(1.0)), a);\n' +
    '}\n';
  const TFS = '#version 300 es\n' +
    'precision highp float; precision highp int;\n' +
    'in vec3 v_rel, v_nrm, v_col; in vec4 v_aux; out vec4 o;\n' +
    'uniform vec2 u_fade; uniform float u_alpha, u_above; uniform vec3 u_cam;\n' + SUN_GL +
    'float FW;\n' +
    'uint hu(uvec3 v){ v = v * 1664525u + 1013904223u; v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;\n' +
    '  v ^= v >> 16u; v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y; return v.x ^ v.y ^ v.z; }\n' +
    'float hf(ivec3 c){ return float(hu(uvec3(c)) & 0xffffffu) / 16777215.0; }\n' +
    'float vn(vec3 x){ vec3 fl = floor(x), f = x - fl; ivec3 i = ivec3(fl); f = f * f * (3.0 - 2.0 * f);\n' +
    '  float a = mix(hf(i), hf(i + ivec3(1, 0, 0)), f.x), b = mix(hf(i + ivec3(0, 1, 0)), hf(i + ivec3(1, 1, 0)), f.x);\n' +
    '  float c = mix(hf(i + ivec3(0, 0, 1)), hf(i + ivec3(1, 0, 1)), f.x), d = mix(hf(i + ivec3(0, 1, 1)), hf(i + ivec3(1, 1, 1)), f.x);\n' +
    '  return mix(mix(a, b, f.y), mix(c, d, f.y), f.z); }\n' +
    'float fk(float l){ return clamp(l / FW * 0.5 - 0.5, 0.0, 1.0); }\n' +
    'float nz(vec3 W, float l, float s){ float k = fk(l); return k > 0.0 ? mix(0.5, vn(W / l + s), k) : 0.5; }\n' +
    'float nz3(vec3 W, vec3 l, float s){ float k = fk(min(min(l.x, l.y), l.z)); return k > 0.0 ? mix(0.5, vn(W / l + s), k) : 0.5; }\n' +
    'vec3 wall(vec3 W, vec3 N, vec3 b){\n' +
    '  float c1 = nz(W, 0.22, 3.1), c2 = nz(W, 0.07, 7.7), g1 = nz(W, 0.022, 1.3), g2 = nz(W, 0.008, 5.9);\n' +
    '  float t = 1.0 + 0.6 * (c1 * 0.55 + c2 * 0.45 - 0.5) + 0.3 * (g1 - 0.5) + 0.22 * (g2 - 0.5);\n' +
    '  float hl = length(N.xy);\n' +
    '  if (hl > 0.2) {\n' +
    '    float u = dot(W.xy, vec2(-N.y, N.x) / hl), ps = floor(u / 0.64), off = hf(ivec3(int(ps), int(floor(W.z / 0.8)), 17));\n' +
    '    float q = u / 0.16 + off * 4.0 + 0.3 * sin(W.z * 3.1 + off * 6.283);\n' +
    '    float gr = abs(fract(q) - 0.5) * 2.0, aw = max(0.3, 1.5 * FW / 0.16);\n' +
    '    float k = (1.0 - smoothstep(0.03, 0.07, FW)) * smoothstep(0.3, 0.5, vn(vec3(ps * 1.7 + off, W.z * 2.0, 3.0)));\n' +
    '    t *= 1.0 - k * (0.36 * (1.0 - smoothstep(0.0, aw, gr)) - 0.1 * smoothstep(0.55, 0.95, gr));\n' +
    '  }\n' +
    '  vec3 c = mix(b * t, vec3(0.5, 0.48, 0.45) * (0.8 + 0.4 * g2), smoothstep(0.8, 0.86, nz(W, 0.05, 17.0)) * 0.6);\n' +
    '  return c * (1.0 - 0.3 * (1.0 - smoothstep(0.06, 0.1, nz(W, 0.016, 23.0)))); }\n' +
    'vec3 flr(vec3 W, vec3 b){\n' +
    '  float m1 = nz(W, 0.4, 8.8), m2 = nz(W, 0.012, 2.2), m3 = nz(W, 0.005, 4.4);\n' +
    '  vec3 c = b * (1.0 + 0.1 * (m1 - 0.5) + 0.12 * (m2 - 0.5) + 0.1 * (m3 - 0.5));\n' +
    '  return mix(c, vec3(0.6, 0.57, 0.52) * (0.85 + 0.3 * m3), smoothstep(0.86, 0.9, nz(W, 0.03, 13.0)) * 0.5); }\n' +
    'vec3 conc(vec3 W, vec3 b){\n' +
    '  float m1 = nz(W, 0.7, 3.1), m2 = nz(W, 0.04, 5.2), m3 = nz(W, 0.007, 7.7);\n' +
    '  vec3 c = b * (0.95 + 0.14 * (m1 - 0.5) + 0.12 * (m2 - 0.5) + 0.1 * (m3 - 0.5));\n' +
    '  c *= 1.0 - 0.16 * smoothstep(0.8, 0.86, nz(W, 0.018, 9.9));\n' +                     // 곰보 (작은 기포 자국)
    '  float f = fract(W.z / 0.6);\n' +                                                      // 거푸집 줄눈 (0.6 m 마다 가는 가로 줄)
    '  return c * (1.0 - 0.12 * (1.0 - smoothstep(0.0, max(0.012, 1.5 * FW / 0.6), min(f, 1.0 - f)))); }\n' +
    'vec3 asph(vec3 W, vec3 b){\n' +
    '  vec3 c = b * (1.15 + 0.34 * (nz(W, 0.018, 1.7) - 0.5) + 0.26 * (nz(W, 0.008, 3.9) - 0.5) + 0.1 * (nz(W, 0.12, 2.9) - 0.5));\n' +
    '  c = mix(c, b * 1.55, smoothstep(0.7, 0.76, nz(W, 0.03, 5.3)) * 0.6);\n' +
    '  return mix(c, b * 0.6, smoothstep(0.74, 0.8, nz(W, 0.022, 7.1)) * 0.5); }\n' +
    'vec3 steel(vec3 W, vec3 b, float r){\n' +
    '  vec3 c = b * (1.0 + 0.1 * (nz(W, 0.05, 1.9) - 0.5) + 0.08 * (nz3(W, vec3(0.6, 0.6, 0.03), 3.3) - 0.5));\n' +
    '  float rs = smoothstep(0.5, 0.72, nz(W, 0.3, 6.1) * 0.6 + nz(W, 0.06, 2.4) * 0.4) * r;\n' +
    '  float st = smoothstep(0.55, 0.8, nz3(W, vec3(0.05, 0.05, 1.2), 9.4)) * r;\n' +
    '  return mix(c, vec3(0.4, 0.22, 0.11) * (0.75 + 0.5 * nz(W, 0.02, 8.3)), clamp(rs + 0.5 * st, 0.0, 0.85)); }\n' +
    // 13 = 칠한 강판 (JACK 1215 «텍스처 해상도 높여»): 고운 칠 결 (2 mm · 5 mm) + 넓은 얼룩 + 세로 물 자국 + 드문 녹 점 · 14 = 복합패널: 섬유 결 (가로로 긴 잔 줄) + 밝은 잔 알갱이
    'vec3 paint(vec3 W, vec3 b){\n' +
    '  vec3 c = b * (1.0 + 0.07 * (nz(W, 0.002, 2.7) - 0.5) + 0.07 * (nz(W, 0.005, 6.3) - 0.5) + 0.1 * (nz(W, 0.3, 1.1) - 0.5) + 0.08 * (nz3(W, vec3(0.02, 0.02, 0.7), 4.9) - 0.5));\n' +
    '  c = mix(c, b * 1.35, smoothstep(0.83, 0.9, nz(W, 0.012, 11.0)) * 0.25);\n' +
    '  return mix(c, vec3(0.42, 0.24, 0.12) * (0.8 + 0.4 * nz(W, 0.004, 8.3)), smoothstep(0.8, 0.86, nz(W, 0.035, 15.7)) * smoothstep(0.55, 0.75, nz(W, 0.5, 3.3)) * 0.55); }\n' +
    'vec3 frp(vec3 W, vec3 b){\n' +
    '  vec3 c = b * (1.0 + 0.2 * (nz3(W, vec3(0.03, 0.03, 0.0025), 5.1) - 0.5) + 0.14 * (nz(W, 0.003, 9.2) - 0.5) + 0.12 * (nz(W, 0.35, 2.2) - 0.5));\n' +
    '  return mix(c, b * 1.7 + 0.04, smoothstep(0.8, 0.86, nz(W, 0.006, 13.3)) * 0.3); }\n' +
    'vec3 wood(vec3 W, vec3 b){\n' +
    '  float f = fract(W.z / 0.2), tn = 0.84 + 0.3 * hf(ivec3(int(floor(W.z / 0.2)), int(b.g * 4096.0), 5));\n' +
    '  vec3 c = b * tn * (0.86 + 0.28 * nz3(W, vec3(0.9, 0.9, 0.02), 4.1));\n' +
    '  c *= 1.0 - 0.35 * smoothstep(0.86, 0.9, nz(W, 0.05, 12.0));\n' +
    '  float gap = 1.0 - smoothstep(0.0, max(0.05, 1.2 * FW / 0.2), min(f, 1.0 - f));\n' +
    '  return c * (1.0 - 0.6 * gap * (1.0 - smoothstep(0.02, 0.05, FW))); }\n' +
    // 터파기 합집합 (JACK 1127 «분기관 터파기 표면이 공제 안 되고 다 보여»): 다른 조각 부피 (마디마다 사다리꼴 단면 · 바닥 위 · 위 끝 없음) 안 = 버림.
    // 칸 u_cg = [첫 기록, 개수] (두 조각 이상 닿는 칸만) · 기록 4 텍셀 = [A, B] [바닥 a b · 꺾임 a b] [바닥 폭 a b · 위 폭 a b] [조각, 처음 둥긂, 끝 둥긂]
    // ew = 마구리 (끝을 1 cm 더 봄 · 끝과 끝이 맞닿은 관) · 같은 높이 바닥 = 조각 번호 큰 쪽을 버림 (겹쳐 깜박이지 않게)
    'uniform highp isampler2D u_cg; uniform highp sampler2D u_cr; uniform vec4 u_cb; uniform ivec2 u_cn; uniform float u_nocut;\n' +
    'bool cutIn(vec3 W, int pid, bool ew){\n' +
    '  ivec2 c = ivec2(floor((W.xy - u_cb.xy) * u_cb.z));\n' +
    '  if (c.x < 0 || c.y < 0 || c.x >= u_cn.x || c.y >= u_cn.y) return false;\n' +
    '  ivec2 r = texelFetch(u_cg, c, 0).xy;\n' +
    '  for (int i = 0; i < r.y; i++) {\n' +
    '    int k = r.x + i; ivec2 b = ivec2((k & 255) * 4, k >> 8);\n' +
    '    vec4 f = texelFetch(u_cr, b + ivec2(3, 0), 0); int q = int(f.x + 0.5);\n' +
    '    if (q == pid) continue;\n' +
    // 밸브실 구덩이 기록 (f.w = 1 · JACK 1215 «맨홀과 관로 터파기가 합쳐지는 곳에 가로지르는 벽» · 개수 한도 없음 = 칸 목록에 실음):
    //   [중심 x y · 가로 축 x y] [굴착 바닥 · 땅 · 가로 바닥 반폭 · 위 반폭] [세로 바닥 반폭 · 위 반폭] — 네모 각뿔대 안 = 버림 (조각 번호 없는 가시설 면도)
    '    if (f.w > 0.5) {\n' +
    '      vec4 pa = texelFetch(u_cr, b, 0), pz = texelFetch(u_cr, b + ivec2(1, 0), 0), pw = texelFetch(u_cr, b + ivec2(2, 0), 0);\n' +
    '      if (W.z <= pz.x + 0.003 || W.z > pz.y + 2.0) continue;\n' +
    '      vec2 pd = W.xy - pa.xy; float ph = clamp((W.z - pz.x) / max(pz.y - pz.x, 1e-4), 0.0, 4.0);\n' +
    '      if (abs(dot(pd, pa.zw)) < mix(pz.z, pz.w, ph) - 0.003 && abs(dot(pd, vec2(pa.w, -pa.z))) < mix(pw.x, pw.y, ph) - 0.003) return true;\n' +
    '      continue;\n' +
    '    }\n' +
    '    if (pid < 0 || (ew && pid >= 262144)) continue;\n' +     // 밸브실 가시설 부재 (띠장 · 버팀대 = 16 표시) 는 관로 터파기에 안 잘림 (JACK 1215 «가시설이 깨짐»: 띠장이 관로 터파기 부피에 걸려 톱니처럼 잘렸음)
    
    '    vec4 s = texelFetch(u_cr, b, 0); vec2 d = s.zw - s.xy;\n' +
    '    float il = inversesqrt(max(dot(d, d), 1e-8)), t = dot(W.xy - s.xy, d) * il * il, e = (ew ? -0.01 : 0.003) * il;\n' +
    '    if ((f.y < 0.5 && t < e) || (f.z < 0.5 && t > 1.0 - e)) continue;\n' +
    '    float tc = clamp(t, 0.0, 1.0);\n' +
    '    vec4 z = texelFetch(u_cr, b + ivec2(1, 0), 0), w = texelFetch(u_cr, b + ivec2(2, 0), 0);\n' +
    '    float tz = clamp(t, -2.0, 3.0), zs = mix(z.x, z.y, tz), zm = mix(z.z, z.w, tz), wv = mix(w.z, w.w, tc);\n' +     // 마디 끝 둥근 곳 = 그 마디 경사를 이어서 (끝 높이로 보면 경사진 관에서 옆 마디 바닥이 지워져 구멍 · JACK 1216)
    '    if (W.z <= zs + (q < pid ? -0.003 : 0.003)) continue;\n' +
    '    float hw = W.z >= zm ? wv : mix(mix(w.x, w.y, tc), wv, (W.z - zs) / max(zm - zs, 1e-4));\n' +
    '    if (length(W.xy - s.xy - d * tc) < hw - 0.003) return true;\n' +
    '  }\n' +
    '  return false; }\n' +
    'void main(){\n' +
    '  vec3 W = v_rel + u_cam;\n' +
    '  FW = max(length(dFdx(W)), length(dFdy(W))) + 1e-5;\n' +
    '  if (dot(v_nrm, v_rel) > 0.0) discard;\n' +
    '  if (u_above > 0.5 && W.z < v_aux.w - 0.003) discard;\n' +
    '  float a = clamp(1.0 - (length(v_rel.xy) - u_fade.x) / (u_fade.y - u_fade.x), 0.0, 1.0);\n' +
    '  if (a < 0.004) discard;\n' +
    '  int mi = int(v_aux.x + 0.5), m = mi & 15, pid = (mi >> 5) - 1;\n' +            // 덧값 x = 재질 + 16 (마구리) + 32 × (조각 + 1)
    '  if (u_nocut < 0.5 && cutIn(W, pid, (mi & 16) != 0)) discard;\n' +
    '  vec3 N = normalize(v_nrm), c = v_col;\n' +
    '  if (m == 1) c = asph(W, v_col);\n' +
    '  else if (m == 2) c = wall(W, N, v_col);\n' +
    '  else if (m == 3) c = flr(W, v_col);\n' +
    '  else if (m == 4) c = conc(W, v_col);\n' +
    '  else if (m == 8) c = steel(W, v_col, 0.12);\n' +
    '  else if (m == 9) c = wood(W, v_col);\n' +
    '  else if (m == 10) c = steel(W, v_col, 0.45);\n' +
    '  else if (m == 11) c = steel(W, v_col, 0.7);\n' +
    '  else if (m == 12) c = steel(W, v_col, 0.15);\n' +
    '  else if (m == 13) c = paint(W, v_col);\n' +
    '  else if (m == 14) c = frp(W, v_col);\n' +
    '  float li = m == 0 || m == 7 ? 1.0 : 0.52 + 0.5 * max(dot(N, SUN), 0.0);\n' +
    '  float sh = 1.0;\n' +
    '  if (v_aux.z < 50.0) sh = (1.0 - 0.5 * (1.0 - smoothstep(0.8, 2.2, abs(v_aux.w)))) * (1.0 - 0.3 * (1.0 - smoothstep(1.0, 1.8, abs(v_aux.z))));\n' +
    '  vec3 col = c * li * v_aux.y * sh;\n' +
    '  if (m >= 8 && m != 9) col += (m == 11 ? 0.1 : 0.2) * v_aux.y * pow(max(dot(N, normalize(SUN - normalize(v_rel))), 0.0), 28.0);\n' +
    '  o = vec4(col, a * u_alpha);\n' +
    '}\n';
  const VOLF = '#version 300 es\nprecision highp float;\nout vec4 o;\nvoid main(){ o = vec4(1.0); }\n';
  function progRaw(vs, fs) {
    const sh = (t, s) => { const o = gl.createShader(t); gl.shaderSource(o, s); gl.compileShader(o);
      if (!gl.getShaderParameter(o, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(o) || 'shader'); return o; };
    const p = gl.createProgram(); gl.attachShader(p, sh(gl.VERTEX_SHADER, vs)); gl.attachShader(p, sh(gl.FRAGMENT_SHADER, fs));
    ['a_pos', 'a_nrm', 'a_col', 'a_aux'].forEach((n, i) => gl.bindAttribLocation(p, i, n));
    gl.linkProgram(p); if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(p) || 'link');
    const u = {}; for (let i = 0, n = gl.getProgramParameter(p, gl.ACTIVE_UNIFORMS); i < n; i++) { const a = gl.getActiveUniform(p, i); u[a.name] = gl.getUniformLocation(p, a.name); }
    return { p, u };
  }
  let TP = null, TT = null, TV = null; // 관 · 터파기 면 · 구덩이 기둥 (스텐실)
  try { TP = progRaw(PVS, PFS); TT = progRaw(PVS, TFS); TV = progRaw(PVS, VOLF); } catch (e) { TP = TT = TV = null; window.__ugErr = String(e); }

  // ---------------------------------------------------------------- 카메라 (궤도 · z 위)
  const V = { az: 25, el: 38, d: 200, tgt: [0, 0, 0], fov: 50 };
  const sub = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]], dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
  const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
  const norm = (a) => { const l = Math.hypot(a[0], a[1], a[2]) || 1; return [a[0] / l, a[1] / l, a[2] / l]; };
  function mul(A, B) { const C = new Array(16).fill(0); for (let i = 0; i < 4; i++) for (let j = 0; j < 4; j++) for (let k = 0; k < 4; k++) C[j * 4 + i] += A[k * 4 + i] * B[j * 4 + k]; return C; }
  function eye() { const a = V.az * Math.PI / 180, e = V.el * Math.PI / 180; return [V.tgt[0] + V.d * Math.cos(e) * Math.sin(a), V.tgt[1] - V.d * Math.cos(e) * Math.cos(a), V.tgt[2] + V.d * Math.sin(e)]; }
  // 시점: M = 투영·보기 (세계) · VPr = 투영·돌림 (눈 기준 좌표 · 관 그물) · f r u = 앞 · 오른쪽 · 위 · EP = 눈 (관로 좌표)
  function view(W, H, w, h) {
    const E = eye(), f = norm(sub(V.tgt, E)), r = norm(cross(f, [0, 0, 1])), u = cross(r, f);
    const vr = [r[0], u[0], -f[0], 0, r[1], u[1], -f[1], 0, r[2], u[2], -f[2], 0, 0, 0, 0, 1];
    const vt = vr.slice(0, 12).concat([-dot(r, E), -dot(u, E), dot(f, E), 1]);
    const n = Math.max(0.05, V.d * 0.005), fa = Math.max(2000, V.d * 30), fy = 1 / Math.tan(V.fov * Math.PI / 360), as = W / H;
    const pm = [fy / as, 0, 0, 0, 0, fy, 0, 0, 0, 0, (fa + n) / (n - fa), -1, 0, 0, 2 * fa * n / (n - fa), 0];
    return { E, f, r, u, M: mul(pm, vt), VPr: mul(pm, vr), tanV: 1 / fy, tanH: as / fy, w: w || W, h: h || H, W, H, EP: [E[0] - TX, E[1] - TY, E[2] - TZ] };
  }
  let VW = null;                       // 지금 시점 (고르기 · 겹쳐 그리기)
  function vwNow() {
    const dpr = Math.min(2, devicePixelRatio || 1), w = Math.max(1, cv.clientWidth), h = Math.max(1, cv.clientHeight);
    VW = view(Math.round(w * dpr), Math.round(h * dpr), w, h);
    return VW;
  }

  // ---------------------------------------------------------------- 자료 · 모델
  let mesh = null;
  function buf(attrs) {
    const vao = gl.createVertexArray(); gl.bindVertexArray(vao);
    for (const [loc, data, size, stride, off] of attrs) {
      const b = gl.createBuffer(); gl.bindBuffer(gl.ARRAY_BUFFER, b); gl.bufferData(gl.ARRAY_BUFFER, data, gl.STATIC_DRAW);
      gl.enableVertexAttribArray(loc); gl.vertexAttribPointer(loc, size, gl.FLOAT, false, stride || 0, off || 0);
    }
    gl.bindVertexArray(null); return vao;
  }
  function texUp(src, alpha) {                                           // alpha = 투명 있는 그림 (3D 설계의 나무 잎 · PNG) — 그 밖은 RGB 그대로
    const t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t);
    gl.texImage2D(gl.TEXTURE_2D, 0, alpha ? gl.RGBA : gl.RGB, alpha ? gl.RGBA : gl.RGB, gl.UNSIGNED_BYTE, src);
    if (gl.getError() === gl.OUT_OF_MEMORY) { gl.deleteTexture(t); throw new Error('그래픽 메모리 모자람'); }
    gl.generateMipmap(gl.TEXTURE_2D);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    return t;
  }
  // 웹 공유용 가벼운 조각 풀기 (JACK 1214 «NAS 용량») — gzip 안: 'DHQ1' · 꼭짓점 수 · 세모 꼭짓점 수 · 자리 최소 · 눈금 · 그림 최소 · 눈금 · u16 자리 · u16 그림 좌표 · 번호
  // → 화면이 쓰는 꼴 (자리 float32 n×3 + 그림 좌표 float32 n×2) 그대로 돌려줌 (roadview/webpack.py 의 unpack_tile 과 같은 셈)
  async function unpackQ1(gz, n) {
    if (typeof DecompressionStream !== 'function') throw new Error('브라우저 업데이트 필요 (압축 풀기 미지원)');   // iOS 16.3 이하 · 옛 Firefox
    const raw = await new Response(new Blob([gz]).stream().pipeThrough(new DecompressionStream('gzip'))).arrayBuffer(), dv = new DataView(raw);
    if (dv.getUint32(0, true) !== 0x31514844) throw new Error('3D 조각 꼴 다름');
    const nu = dv.getUint32(4, true), nn = dv.getUint32(8, true), f = new Float32Array(raw.slice(12, 52));
    if (nn !== n) throw new Error('3D 조각 크기 다름');
    let o = 52;
    const q = new Uint16Array(raw.slice(o, o + nu * 6)); o += nu * 6;
    const quv = new Uint16Array(raw.slice(o, o + nu * 4)); o += nu * 4;
    const idx = nu <= 65536 ? new Uint16Array(raw.slice(o, o + n * 2)) : new Uint32Array(raw.slice(o, o + n * 4));
    const out = new ArrayBuffer(n * 20), pos = new Float32Array(out, 0, n * 3), uv = new Float32Array(out, n * 12, n * 2);
    for (let i = 0; i < n; i++) {
      const k = idx[i];
      pos[i * 3] = f[0] + q[k * 3] * f[3]; pos[i * 3 + 1] = f[1] + q[k * 3 + 1] * f[4]; pos[i * 3 + 2] = f[2] + q[k * 3 + 2] * f[5];
      uv[i * 2] = f[6] + quv[k * 2] * f[8]; uv[i * 2 + 1] = f[7] + quv[k * 2 + 1] * f[9];
    }
    return out;
  }
  async function texOf(url) {
    const img = new Image(), u = window.dhSrc ? await window.dhSrc(url) : url;   // dhSrc = 잠가 올린 웹 공유본 (lock.js 가 풀어 줌)
    img.src = u;
    try { await img.decode(); } finally { if (u !== url && /^blob:/.test(u)) URL.revokeObjectURL(u); }   // 푼 그림 주소 = 읽고 나면 놓아 줌 (메모리)
    let src = img;
    if (img.width > maxTex || img.height > maxTex) {                // 그래픽 한도보다 크면 줄여서
      const k = maxTex / Math.max(img.width, img.height), c2 = document.createElement('canvas');
      c2.width = Math.floor(img.width * k); c2.height = Math.floor(img.height * k); c2.getContext('2d').drawImage(img, 0, 0, c2.width, c2.height); src = c2;
    }
    return { t: texUp(src, /\.png(\?|$)/i.test(url)), size: [img.width, img.height], up: [src.width, src.height] };
  }
  async function loadMesh() {
    if (Array.isArray(P.outputs) && !P.outputs.includes('mesh') && GS.ok) {      // 가우시안만 만든 프로젝트: 모델 그물 없이 (깊이 · 고르기 = 맨땅 그물)
      await gsLoad();
      const g = GS.meta, mn = g.min, mxp = g.max;
      mesh = { meta: { min: mn, max: mxp, tris: 0 }, parts: [], done: true };
      V.tgt = [(mn[0] + mxp[0]) / 2, (mn[1] + mxp[1]) / 2, mn[2] + (mxp[2] - mn[2]) * 0.3];
      V.d = Math.hypot(mxp[0] - mn[0], mxp[1] - mn[1]) * 0.85 * devFit();
      $('bGs').hidden = true;                                           // 끌 수 없음 (맨땅 보기로만 바꿈)
      if (!DT.on) gsSet(true);                                           // 되살린 맨땅 보기를 풀지 않게 (1126 검토)
      window.__mesh = { tris: 0, tiles: 0, gsOnly: true };
      return;
    }
    const meta = await (await fetch('data/mesh.json')).json();
    // 조각(tiles) — 조각마다 질감 (1.0.15 · 그래픽 한도 16384 안) · 옛 자료는 한 덩어리(mesh.bin · tex.jpg)
    // tex_hi · texsize_hi (있으면) = 고해상도 질감: 가까이 · 화면에 큰 조각만 바꿔 읽음 (LOD)
    const list = meta.tiles || [{ bin: 'mesh.bin', tex: 'tex.jpg', verts: meta.verts }];
    const parts = [];
    for (let i = 0; i < list.length; i++) {
      $('load').textContent = '불러오는 중… ' + (i + 1) + ' / ' + list.length;
      const L = list[i], n = L.verts;
      let b = await (await fetch('data/' + L.bin)).arrayBuffer();
      if (L.pack === 'q1') b = await unpackQ1(b, n);                // 웹 공유용 가벼운 조각 (roadview/webpack.py)
      const tx = await texOf('data/' + L.tex), pos = new Float32Array(b, 0, n * 3);
      const lo = [Infinity, Infinity, Infinity], hi = [-Infinity, -Infinity, -Infinity];
      for (let k = 0; k < n * 3; k += 3) for (let a = 0; a < 3; a++) { const v = pos[k + a]; if (v < lo[a]) lo[a] = v; if (v > hi[a]) hi[a] = v; }
      for (let k = 2; k < n * 3; k += 3 * 97) DS.zs.push(pos[k]);                 // DSM 색 범위 (높이 표본)
      parts.push({ n, vao: buf([[0, pos, 3], [1, new Float32Array(b, n * 12, n * 2), 2]]), tex: tx.t, size: tx.size, up: tx.up, lo: tx, hi: null, loUrl: 'data/' + L.tex,   // loUrl = 다시 읽기 (다리 자리 AI 보정 · texReload)
        hiUrl: L.tex_hi ? 'data/' + L.tex_hi : null, hiSize: Array.isArray(L.texsize_hi) ? L.texsize_hi : null, hiFail: false, bb: [lo, hi], score: 0, kind: L.kind || '' });
      redraw();
      if (i === 0) {
        const mn = meta.min, mxp = meta.max;
        V.tgt = [(mn[0] + mxp[0]) / 2, (mn[1] + mxp[1]) / 2, mn[2] + (mxp[2] - mn[2]) * 0.3];
        V.d = Math.hypot(mxp[0] - mn[0], mxp[1] - mn[1]) * 0.85 * devFit();
        mesh = { meta, parts };
      }
    }
    mesh = { meta, parts, all: parts, done: true };
    mxInit();
    $('bDsm').hidden = !DSP || !parts.length;                           // DSM 보기 = 3D 모델이 있을 때만
    try { if (!DT.on && !GS.on && sessionStorage.getItem(DS_KEY) === '1') dsSet(true); } catch (e) { /* 저장소 못 씀 */ }
    window.__mesh = { tris: meta.tris, tiles: parts.length, tex: parts.map((p) => p.size), up: parts.map((p) => p.up) };
  }

  // 3D 설계 (지도 기반) 의 건물 · 나무 조각 켜고 끄기 (JACK 1221 · mesh.json tiles[].kind 'bldg' | 'tree' · roadview/mapextras.py)
  const MX_HIDE = { bldg: false, tree: false, furn: false }, MX_KEY = 'rv.mx.' + (location.pathname || '');
  function mxApply() { if (mesh && mesh.all) { mesh.parts = mesh.all.filter((p) => !MX_HIDE[p.kind]); redraw(); } }
  function mxInit() {
    try { const v = JSON.parse(localStorage.getItem(MX_KEY) || 'null'); if (v) { MX_HIDE.bldg = !!v.bldg; MX_HIDE.tree = !!v.tree; MX_HIDE.furn = !!v.furn; } } catch (e) { /* 저장소 못 씀 */ }
    [['tgBldg', 'bldg'], ['tgTree', 'tree'], ['tgFurn', 'furn']].forEach(([id, k]) => {
      const b = $(id); if (!b) return;
      b.hidden = !mesh.all.some((p) => p.kind === k);
      b.classList.toggle('on', !MX_HIDE[k]);
      b.onclick = () => { MX_HIDE[k] = !MX_HIDE[k]; b.classList.toggle('on', !MX_HIDE[k]); mxApply(); try { localStorage.setItem(MX_KEY, JSON.stringify(MX_HIDE)); } catch (e) { /* 저장소 못 씀 */ } };
    });
    mxApply();
  }

  // ---------------------------------------------------------------- 질감 고해상도 (LOD): 가까이 · 화면에 큰 조각만 tex_hi · 멀어지면 내림
  const LOD = { max: 3, budget: 320e6, busy: false, t: 0, timer: 0, loads: 0, drops: 0, fails: 0 };
  const hiCap = () => Math.min(maxTex, 16384);
  async function texHi(url, sz) {
    const cap = hiCap(), blob = await (await fetch(url)).blob();
    let opt = {};
    if (sz && Math.max(sz[0], sz[1]) > cap) { const k = cap / Math.max(sz[0], sz[1]); opt = { resizeWidth: Math.floor(sz[0] * k), resizeHeight: Math.floor(sz[1] * k), resizeQuality: 'high' }; }
    let bmp = await createImageBitmap(blob, opt);
    if (Math.max(bmp.width, bmp.height) > cap) {                    // 크기를 몰랐던 큰 그림 → 줄여서 (실패해도 첫 그림은 닫음 · 1126 검토)
      const k = cap / Math.max(bmp.width, bmp.height);
      try { const b2 = await createImageBitmap(bmp, { resizeWidth: Math.floor(bmp.width * k), resizeHeight: Math.floor(bmp.height * k), resizeQuality: 'high' }); bmp.close(); bmp = b2; } catch (e) { bmp.close(); throw e; }
    }
    try { return { t: texUp(bmp), size: sz || [bmp.width, bmp.height], up: [bmp.width, bmp.height] }; } finally { bmp.close(); }
  }
  function lodSoon() { clearTimeout(LOD.timer); LOD.timer = setTimeout(lodTick, 300); }
  function lodTick() {
    if (!mesh || !VW || LOD.busy || DT.on || DS.on || GS.on) return;           // 맨땅 · 가우시안 보기 = 질감 안 그림
    // 실패한 조각은 30초 뒤 다시 (세 번까지 · 그래픽 메모리가 잠깐 모자랐던 것까지 영영 흐리지 않게 · 1126 검토)
    const ps = mesh.parts.filter((p) => p.hiUrl && !(p.hiFailN >= 3) && !(p.hiFailT && performance.now() - p.hiFailT < 30000));
    if (!ps.length) return;
    for (const p of ps) p.score = lodScore(p);
    const need = (p) => Math.max(p.lo.up[0], p.lo.up[1]) * 0.8;
    const want = ps.filter((p) => p.score > need(p)).sort((a, b) => b.score - a.score).slice(0, LOD.max);
    let texels = 0;
    for (const p of ps) {
      if (!p.hi) continue;
      if (want.indexOf(p) < 0 && (p.score < need(p) * 0.75 || ps.filter((q) => q.hi).length > LOD.max)) {    // 내림
        gl.deleteTexture(p.hi.t); p.hi = null; p.tex = p.lo.t; p.size = p.lo.size; p.up = p.lo.up; LOD.drops++; redraw();
      } else texels += p.hi.up[0] * p.hi.up[1];
    }
    const nx = want.find((p) => !p.hi);
    if (!nx) return;
    const est = nx.hiSize ? Math.min(1, hiCap() / Math.max(nx.hiSize[0], nx.hiSize[1])) ** 2 * nx.hiSize[0] * nx.hiSize[1] : hiCap() * hiCap();
    if (texels + est > LOD.budget) return;
    LOD.busy = true;
    const hu = nx.hiUrl;
    texHi(hu, nx.hiSize).then((tx) => {
      nx.score = lodScore(nx);                                         // 읽는 동안 멀어졌으면 붙이지 않음 (지금 시점으로 다시 잼)
      if (nx.hiUrl === hu && nx.score > need(nx) * 0.75) { nx.hi = tx; nx.tex = tx.t; nx.size = tx.size; nx.up = tx.up; LOD.loads++; redraw(); } else gl.deleteTexture(tx.t);   // 읽는 동안 그림 파일이 바뀜 (texReload) = 버림
    }, () => { nx.hiFailN = (nx.hiFailN || 0) + 1; nx.hiFailT = performance.now(); LOD.fails++; }).then(() => { LOD.busy = false; lodSoon(); });
  }
  function lodScore(p) {                                               // 화면에 차지하는 크기 (장치 화소 · 대략) · 안 보이면 0
    if (!VW) return 0;
    const kpx = (VW.H / 2) / VW.tanV, E = VW.E;
    const c = [0, 1, 2].map((a) => (p.bb[0][a] + p.bb[1][a]) / 2), rad = Math.hypot(...[0, 1, 2].map((a) => p.bb[1][a] - p.bb[0][a])) / 2;
    const dv = sub(c, E), dist = Math.max(0.5, Math.hypot(dv[0], dv[1], dv[2]) - rad), fz = dot(dv, VW.f);
    let vis = fz > -rad;
    if (vis && fz > rad) { const x = dot(dv, VW.r) / fz / VW.tanH, y = dot(dv, VW.u) / fz / VW.tanV, m = 1 + rad / fz / VW.tanV; vis = Math.abs(x) < m + 0.2 && Math.abs(y) < m + 0.2; }
    return vis ? 2 * rad / dist * kpx : 0;
  }

  // ---------------------------------------------------------------- 다리 자리 AI 보정 (JACK 1221 · 프로그램 roadview/aipack.py): 내보내기 탭 칸 = [자료 폴더] [고친 그림 넣기] [원본으로]
  //   자료 (결과물\다리자리_AI보정) 가 있고 프로그램 안일 때만 보임 · 머리줄 딱지 = «조각 N · 고친 것 M» (탭 · 칸을 열 때마다 aipack_info 다시)
  //   넣기 · 되돌리기 뒤 = 땅 조각 (kind 없음) 질감 tex · tex_hi 를 캐시 무시 (?t=) 로 다시 읽음 → 바로 보임 · 못 읽으면 저장 안 한 것 없을 때 다시 열기 / 있으면 알림
  const AIPK = { busy: false, info: null };
  const aipkHost = () => { const h = HOST(); return !!h && typeof h.aipack_info === 'function'; };
  function aipkPaint() {
    const c = CAT.aipk, I = AIPK.info;
    if (!c) return;
    const show = !!(I && I.have) && aipkHost();
    if (c.sec.hidden !== !show) { c.sec.hidden = !show; tabAvail(); }
    if (!show) return;
    $('aipkTag').textContent = '조각 ' + num(I.pieces, 0) + ' · 고친 것 ' + (Array.isArray(I.done) ? I.done.length : 0);
    ['aipkOpen', 'aipkImp', 'aipkRes'].forEach((id) => { $(id).disabled = AIPK.busy; });
  }
  function aipkGet() {
    if (!aipkHost()) { AIPK.info = null; aipkPaint(); return Promise.resolve(); }
    return Promise.resolve().then(() => HOST().aipack_info()).then((r) => { AIPK.info = r && typeof r === 'object' ? r : null; aipkPaint(); }, () => { AIPK.info = null; aipkPaint(); });
  }
  async function texReload() {                                           // 땅 조각 질감 다시 읽기 → 읽은 조각 수
    if (!mesh || !mesh.all) return 0;
    const t = Date.now();
    let n = 0;
    for (const p of mesh.all) {
      if (p.kind || !p.loUrl) continue;                                  // 건물 · 나무 · 도로 시설 = 그대로
      const tx = await texOf(p.loUrl.split('?')[0] + '?t=' + t), old = p.lo;
      if (p.hi) { gl.deleteTexture(p.hi.t); p.hi = null; }
      p.lo = tx; p.tex = tx.t; p.size = tx.size; p.up = tx.up;
      if (old && old.t) gl.deleteTexture(old.t);
      if (p.hiUrl) { p.hiUrl = p.hiUrl.split('?')[0] + '?t=' + t; p.hiFailN = 0; p.hiFailT = 0; }
      n++;
    }
    redraw(); lodSoon();
    return n;
  }
  function aipkRun(name) {                                               // aipack_import · aipack_restore
    if (AIPK.busy || !aipkHost()) return Promise.resolve();
    AIPK.busy = true; aipkPaint();
    toast(name === 'aipack_import' ? '고친 그림 넣는 중…' : '원본으로 되돌리는 중…');
    return Promise.resolve().then(() => HOST()[name]()).then(async (r) => {
      if (!r || !r.ok) { toast(String((r && r.msg) || '못 함')); return; }
      let n = -1;
      try { n = await texReload(); } catch (e) { n = -1; }
      if (n >= 0) { toast(String(r.msg || '됨')); return; }
      if (!unsavedNow()) { toast(String(r.msg || '됨') + ' · 다시 여는 중'); setTimeout(() => location.reload(), 900); }   // 판정 = AI 명령 info.unsaved 와 같음 (0.8 초 저장 예약 포함)
      else toast(String(r.msg || '됨') + ' · 저장 뒤 다시 열면 보임');
    }, (e) => toast(errText(e))).then(() => { AIPK.busy = false; return aipkGet(); });
  }
  if (CAT.aipk) {
    CAT.aipk.hook = (on) => { if (on) aipkGet(); };
    $('aipkOpen').addEventListener('click', () => {
      if (!aipkHost()) return;
      Promise.resolve().then(() => HOST().aipack_open()).then((r) => { if (!r || !r.ok) toast(String((r && r.msg) || '폴더 못 엶')); }, (e) => toast(errText(e)));
    });
    $('aipkImp').addEventListener('click', () => aipkRun('aipack_import'));
    $('aipkRes').addEventListener('click', () => aipkRun('aipack_restore'));
    { const tb = $('tab_export'); if (tb) tb.addEventListener('click', aipkGet); }   // 내보내기 탭을 열 때마다 상태 다시
    window.addEventListener('pywebviewready', aipkGet);
    setTimeout(aipkGet, 0);
  }

  // ---------------------------------------------------------------- 땅 높이 (data/dem.js · 없어도 됨 · 360 보기와 같은 꼴 · x0/y0 = 매핑 원점 기준)
  function demInit(d) {
    if (!d || !(num(d.cell, 0) > 0) || !(num(d.tile, 0) >= 1) || !isNum(d.x0) || !isNum(d.y0) || !d.tiles || typeof d.tiles !== 'object') return null;
    return { cell: Number(d.cell), tile: Math.round(Number(d.tile)), x0: Number(d.x0), y0: Number(d.y0), tiles: d.tiles, got: new Map() };
  }
  let DEM = demInit(window.RV_DEM);
  function demTile(ix, iy) {
    const k = ix + '_' + iy;
    if (DEM.got.has(k)) return DEM.got.get(k);
    const s = DEM.tiles[k], n = (DEM.tile + 1) * (DEM.tile + 1);
    let a = null;
    if (typeof s === 'string') {
      try {
        const bin = atob(s);
        if (bin.length >= n * 4) {
          const dv = new DataView(new ArrayBuffer(n * 4));
          for (let i = 0; i < n * 4; i++) dv.setUint8(i, bin.charCodeAt(i));
          a = new Float32Array(n);
          for (let i = 0; i < n; i++) a[i] = dv.getFloat32(i * 4, true);
        }
      } catch (e) { a = null; }
    }
    DEM.got.set(k, a);
    return a;
  }
  // 세계 (x, y) 의 땅 표고 (절대 · 겹선형). 자료 밖 · 빈 칸이면 NaN.
  function demAt(e, n) {
    if (!DEM) return NaN;
    const T = DEM.tile, fx = (e - DEM.x0) / DEM.cell, fy = (n - DEM.y0) / DEM.cell;
    if (!(fx >= 0 && fy >= 0)) return NaN;
    const ix = Math.floor(fx / T), iy = Math.floor(fy / T);
    const a = demTile(ix, iy);
    if (!a) return NaN;
    const c = fx - ix * T, r = fy - iy * T;
    const c0 = Math.min(Math.floor(c), T - 1), r0 = Math.min(Math.floor(r), T - 1);
    const tx = c - c0, ty = r - r0, W = T + 1, i = r0 * W + c0;
    const z = (a[i] * (1 - tx) + a[i + 1] * tx) * (1 - ty) + (a[i + W] * (1 - tx) + a[i + W + 1] * tx) * ty;
    return Number.isFinite(z) ? z : NaN;
  }

  // ---------------------------------------------------------------- 맨땅 보기 (JACK 1126 · DTM): RV_DEM 격자 → 땅 그물 (타일마다 · 빈칸 빼고)
  // 높이 색 (낮음 → 높음 띠) · 해 그림자 · 등고선 (P.contour.minor · 없으면 1 m · 5배마다 굵게) · 메운 칸 = 옅은 색 + 빗금.
  // mtiles (있으면 · 같은 타일 열쇠 · (tile+1)² uint8): 1 = 땅으로 잰 칸 · 0 = 메운 칸 (건물 밑 · 숲 밑 · 땅 아님) · 255 = 자료 없음.
  const DT_KEY = 'rv_map3d:dtm:' + location.pathname;                 // 프로젝트(폴더)마다 따로 (1126 검토)
  const CT = (function () {
    const c = P.contour || {}, mi = num(c.minor, 0) > 0 ? Number(c.minor) : 1, ma = num(c.major, 0) > mi ? Number(c.major) : mi * 5;
    return { minor: mi, every: Math.max(1, Math.round(ma / mi)) };
  })();
  const DT = { on: false, parts: null, mt: false, zr: [0, 1], el: [0, 1], tris: 0, mtOn: true, ctOn: true };
  // DSM 보기 (JACK 1216 «DTM 보다 DSM 이 더 중요»): 3D 모델 면 = 표면 (건물 · 수목 포함) 이라 같은 세모를 높이 색 · 해 그림자 · 등고선으로 칠함 (새 자료 없음 · 옛 프로젝트도 됨)
  const DS_KEY = 'rv_map3d:dsm:' + location.pathname, DS = { on: false, zs: [], zr: null, el: null };
  let DSP = null;
  let DTP = null;                                                      // 못 만들면 맨땅 단추만 숨김 (다른 보기는 그대로)
  try {
    const DT_FS = 'in vec3 w; in vec3 nv; in float mk; uniform sampler2D dg, dl; uniform vec4 rg, rl; uniform vec2 zr; uniform float dOn, h0, ci, cj, mtOn; out vec4 o;\n' + GD_U +
    'vec3 ramp(float t){ vec3 a = vec3(0.17, 0.42, 0.32), b = vec3(0.42, 0.62, 0.36), c = vec3(0.85, 0.80, 0.50), d = vec3(0.72, 0.50, 0.30), e = vec3(0.93, 0.91, 0.88);\n' +
    '  float s = t * 4.0; return s < 1.0 ? mix(a, b, s) : s < 2.0 ? mix(b, c, s - 1.0) : s < 3.0 ? mix(c, d, s - 2.0) : mix(d, e, s - 3.0); }\n' +
    'void main(){\n' +
    '  vec3 c = ramp(clamp((w.z - zr.x) / max(zr.y - zr.x, 0.01), 0.0, 1.0));\n' +
    '  float hp = (w.x - w.y) * 0.5, hw = fwidth(hp);\n' +                  // 메운 칸: 옅게 + 2 m 빗금 (멀면 빗금 없이 옅게만 · 미분은 갈래 밖에서)
    '  if (mtOn > 0.5 && mk < 0.5) {\n' +
    '    float st = smoothstep(0.3 - hw, 0.3 + hw, abs(fract(hp) - 0.5)) * (1.0 - smoothstep(0.2, 0.45, hw));\n' +
    '    c = mix(mix(c, vec3(0.9, 0.88, 0.86), 0.6), vec3(0.42, 0.36, 0.4), st * 0.65); }\n' +
    '  c *= 0.38 + 0.72 * max(dot(normalize(nv), vec3(-0.5, 0.5, 0.70711)), 0.0);\n' +   // 해 = 북서 45°
    '  float f = (w.z + h0) / max(ci, 1e-3), fw = max(fwidth(f), 1e-5), g = f / cj, gw = fw / cj;\n' +
    '  if (ci > 0.0) {\n' +
    '    float lm = (1.0 - smoothstep(0.6, 1.4, abs(fract(f + 0.5) - 0.5) / fw)) * (1.0 - smoothstep(0.3, 0.6, fw));\n' +
    '    float lM = (1.0 - smoothstep(1.0, 2.0, abs(fract(g + 0.5) - 0.5) / gw)) * (1.0 - smoothstep(0.3, 0.6, gw));\n' +
    '    c = mix(c, vec3(0.2, 0.13, 0.08), max(lm * 0.45, lM * 0.8)); }\n' +
    '  if (dOn > 0.5) {\n' +
    '    vec2 ug = (w.xy - rg.xy) / rg.zw, ul = (w.xy - rl.xy) / rl.zw; vec4 a = texture(dg, ug), b = texture(dl, ul);\n' +
    '    bool il = all(greaterThanEqual(ul, vec2(0.0))) && all(lessThanEqual(ul, vec2(1.0)));\n' +
    '    bool ig = all(greaterThanEqual(ug, vec2(0.0))) && all(lessThanEqual(ug, vec2(1.0)));\n' +
    '    vec4 d = il ? b : ig ? a : vec4(0.0); c = c * (1.0 - d.a) + d.rgb; }\n' +
    GD_CUT + '  o = vec4(c, 1.0); }';
    DTP = prog('in vec3 aP; in vec2 aT; in vec3 aN; uniform mat4 M; out vec3 w; out vec3 nv; out float mk;\n' +
    'void main(){ w = aP; nv = aN; mk = aT.x; gl_Position = M * vec4(aP, 1.0); }',
    DT_FS);
    DSP = prog('in vec3 aP; uniform mat4 M; out vec3 w;\nvoid main(){ w = aP; gl_Position = M * vec4(aP, 1.0); }',
      DT_FS.replace('in vec3 nv; in float mk; ', '').replace('void main(){\n', 'void main(){ vec3 nv = normalize(cross(dFdx(w), dFdy(w))); if (nv.z < 0.0) nv = -nv; float mk = 1.0;\n')
        .replace('max(lm * 0.45, lM * 0.8)', 'max(lm * 0.45, lM * 0.8) * smoothstep(0.35, 0.75, nv.z)'));   // 벽 · 나무 옆면엔 등고선 안 그림
  } catch (e) { DTP = null; window.__dtErr = String(e); }
  function dsSet(on) {
    on = !!on && !!DSP && !!mesh && mesh.parts.length > 0;
    if (on && DT.on) dtSet(false);
    if (on && GS.on) gsSet(false);
    DS.on = on;
    if (on) {
      const z = DS.zs.slice().sort((a, b) => a - b), q = (t) => (z.length ? z[Math.min(z.length - 1, Math.floor(z.length * t))] : 0);
      DS.zr = [q(0.02), Math.max(q(0.98), q(0.02) + 0.5)]; DS.el = DS.zr.map((v) => v + H0);
      $('dtMt').hidden = true;
      $('dtTx').textContent = 'DSM (건물 · 수목 포함) · EL ' + DS.el[0].toFixed(1) + ' ~ ' + DS.el[1].toFixed(1) + ' · 등고선 ' + String(+CT.minor.toFixed(2)) + ' m';
    }
    if (on || !DT.on) $('dtLeg').hidden = !on;
    try { sessionStorage.setItem(DS_KEY, on ? '1' : '0'); } catch (e) { /* 저장 못 해도 계속 */ }
    setOn($('bDsm'), on);
    $('bDsm').title = on ? '모델 보기 (텍스처 3D)' : '수치표면모델 (DSM) 보기 · 건물 · 수목 포함 지표면';
    redraw();
  }
  function dtMask(k) {
    const m = window.RV_DEM && window.RV_DEM.mtiles, s = m && m[k], n = (DEM.tile + 1) * (DEM.tile + 1);
    if (typeof s !== 'string') return null;
    try {
      const b = atob(s);
      if (b.length < n) return null;
      const a = new Uint8Array(n);
      for (let i = 0; i < n; i++) a[i] = b.charCodeAt(i);
      return a;
    } catch (e) { return null; }
  }
  // 격자 마디 (gx, gy) 표고 (타일 경계 = 한 줄 겹침 → 옆 타일도 봄)
  function dtNode(gx, gy) {
    const T = DEM.tile, W = T + 1, ix = Math.floor(gx / T), iy = Math.floor(gy / T), c = gx - ix * T, r = gy - iy * T;
    const at = (a, b, cc, rr) => { if (a < 0 || b < 0) return NaN; const A = demTile(a, b); return A ? A[rr * W + cc] : NaN; };
    let z = at(ix, iy, c, r);
    if (!Number.isFinite(z) && c === 0) z = at(ix - 1, iy, T, r);
    if (!Number.isFinite(z) && r === 0) z = at(ix, iy - 1, c, T);
    if (!Number.isFinite(z) && c === 0 && r === 0) z = at(ix - 1, iy - 1, T, T);
    return Number.isFinite(z) ? z : NaN;
  }
  // 그물: 마디마다 꼭짓점 (자리 · 메운 칸 표시 · 법선 = 이웃 마디 차분 · 그림자만 높이 2배) · 네 마디 다 있으면 세모 둘 · 셋이면 하나
  function dtBuild() {
    if (DT.parts || !DEM) return DT.parts || [];
    const T = DEM.tile, W = T + 1, cell = DEM.cell, ZF = 2, parts = [], zs = [];
    let tris = 0, mt = 0;
    for (const k of Object.keys(DEM.tiles)) {
      const ij = k.split('_').map(Number);
      if (ij.length !== 2 || !ij.every(Number.isInteger)) continue;
      const ix = ij[0], iy = ij[1], a = demTile(ix, iy);
      if (!a) continue;
      const m = dtMask(k), gx0 = ix * T, gy0 = iy * T;
      if (m) mt++;
      const zl = (c, r) => (c >= 0 && c <= T && r >= 0 && r <= T ? a[r * W + c] : dtNode(gx0 + c, gy0 + r));
      const dif = (z0, z, z1) => (Number.isFinite(z0) && Number.isFinite(z1) ? (z1 - z0) / 2 : Number.isFinite(z1) ? z1 - z : Number.isFinite(z0) ? z - z0 : 0);
      const vb = new Float32Array(W * W * 8), ok = new Uint8Array(W * W);
      for (let r = 0; r <= T; r++) {
        for (let c = 0; c <= T; c++) {
          const i = r * W + c, z = a[i];
          if (!Number.isFinite(z)) continue;
          ok[i] = 1;
          if ((i & 7) === 0) zs.push(z);
          const nx = -dif(zl(c - 1, r), z, zl(c + 1, r)) / cell * ZF, ny = -dif(zl(c, r - 1), z, zl(c, r + 1)) / cell * ZF, nl = Math.hypot(nx, ny, 1), o = i * 8;
          vb[o] = DEM.x0 + (gx0 + c) * cell; vb[o + 1] = DEM.y0 + (gy0 + r) * cell; vb[o + 2] = z - H0;
          vb[o + 3] = m && m[i] === 0 ? 0 : 1;
          vb[o + 5] = nx / nl; vb[o + 6] = ny / nl; vb[o + 7] = 1 / nl;
        }
      }
      const ib = [];
      for (let r = 0; r < T; r++) {
        for (let c = 0; c < T; c++) {
          const i00 = r * W + c, i10 = i00 + 1, i01 = i00 + W, i11 = i01 + 1, q = ok[i00] + ok[i10] + ok[i01] + ok[i11];
          if (q === 4) ib.push(i00, i10, i11, i00, i11, i01);
          else if (q === 3) for (const v of [i00, i10, i11, i01]) if (ok[v]) ib.push(v);
        }
      }
      if (!ib.length) continue;
      const I = W * W <= 65535 ? new Uint16Array(ib) : new Uint32Array(ib);
      const vao = gl.createVertexArray(); gl.bindVertexArray(vao);
      const vbo = gl.createBuffer(); gl.bindBuffer(gl.ARRAY_BUFFER, vbo); gl.bufferData(gl.ARRAY_BUFFER, vb, gl.STATIC_DRAW);
      gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 3, gl.FLOAT, false, 32, 0);
      gl.enableVertexAttribArray(1); gl.vertexAttribPointer(1, 2, gl.FLOAT, false, 32, 12);
      gl.enableVertexAttribArray(2); gl.vertexAttribPointer(2, 3, gl.FLOAT, false, 32, 20);
      const ibo = gl.createBuffer(); gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, ibo); gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, I, gl.STATIC_DRAW);
      gl.bindVertexArray(null);
      parts.push({ key: k, vao: vao, n: I.length, it: I.BYTES_PER_ELEMENT === 2 ? gl.UNSIGNED_SHORT : gl.UNSIGNED_INT });
      tris += I.length / 3;
    }
    zs.sort((p, q) => p - q);
    const lo = zs.length ? zs[Math.floor(zs.length * 0.02)] : H0, hi = zs.length ? zs[Math.min(zs.length - 1, Math.floor(zs.length * 0.98))] : H0 + 1;
    DT.el = [lo, Math.max(hi, lo + 0.5)]; DT.zr = [DT.el[0] - H0, DT.el[1] - H0];
    DT.parts = parts; DT.tris = tris; DT.mt = mt > 0;
    return parts;
  }
  function dtDraw(M) {
    gl.uniform2f(DTP.u.zr, DT.zr[0], DT.zr[1]); gl.uniform1f(DTP.u.h0, H0);
    gl.uniform1f(DTP.u.ci, DT.ctOn ? CT.minor : 0); gl.uniform1f(DTP.u.cj, CT.every); gl.uniform1f(DTP.u.mtOn, DT.mtOn ? 1 : 0);
    for (const p of DT.parts) { gl.bindVertexArray(p.vao); gl.drawElements(gl.TRIANGLES, p.n, p.it, 0); }
  }
  // 켜고 끄기 (윗줄 [맨땅] · 오른쪽 메뉴) · 이 창에서는 다시 열어도 그대로 (땅 아님 적용 뒤 맨땅으로 돌아옴)
  function dtSet(on) {
    on = !!on && !!DEM && !!DTP;
    if (on && !dtBuild().length) { toast('땅 높이 자료 없음'); on = false; }
    if (on && GS.on) gsSet(false);                                      // 가우시안 보기와 하나만
    if (on && DS.on) dsSet(false);
    DT.on = on;
    try { sessionStorage.setItem(DT_KEY, on ? '1' : '0'); } catch (e) { /* 저장 못 해도 계속 */ }
    setOn($('bDtm'), on);
    $('bDtm').title = on ? '모델 보기 (텍스처 3D)' : '수치지형모델 (DTM) 보기 · 수목 · 건물 제외 지반';
    $('dtLeg').hidden = !on;
    if (on) {
      const f1 = (v) => v.toFixed(1), ci = String(+CT.minor.toFixed(2));
      $('dtMt').hidden = !DT.mt;
      $('dtTx').textContent = (DT.mt ? '· ' : '') + 'EL ' + f1(DT.el[0]) + ' ~ ' + f1(DT.el[1]) + ' · 등고선 ' + ci + ' m';
      TB.ngGet();
    }
    if (!on && mesh && !mesh.parts.length && GS.ok && !GS.on) gsSet(true);   // 가우시안만 만든 프로젝트 = 맨땅을 끄면 가우시안
    redraw();
  }

  // ---------------------------------------------------------------- 가우시안 보기 (JACK 1126 · 가우시안 스플래팅 · data/gs/gs.json + splats.bin)
  // 그리기는 antimatter15/splat 의 WebGL2 방식을 옮겨 고침 (MIT License · Copyright (c) 2023 Kevin Kwok · https://github.com/antimatter15/splat):
  //   자료 텍스처 RGBA32UI (가우시안마다 2 텍셀: 위치 float×3 · 3D 공분산 반정밀 6개 · 색 RGBA8) · 화면 타원 → 사각형 4점 (인스턴스) ·
  //   조각 exp(−r²) · 정렬 = 눈과 깊이 16 bit 계수 정렬 (Worker · 시점이 바뀌면 다시 · 뒤 → 앞) · 미리 곱한 알파로 섞기.
  // 고친 것: 이 화면의 시점 (오른쪽 r · 위 u · 앞 f · 원점 기준 세계) · 화소 0.3 저역 통과 · 깊이 = 모델 (없으면 맨땅) 그물을 먼저 깊이만 그림
  //   → 관 · 터파기 · 재기 · 고르기 · 땅 위 그림은 모델 그물 위에서 그대로 (가우시안 = 보이는 색만).
  // splats.bin = 가우시안마다 32 B (위치 float32×3 · 크기 float32×3 m · 색 RGBA8 · 회전 uint8×4 (w x y z · ×128 + 128)) · gsplat.py write_web
  const GS_KEY = 'rv_map3d:gs:' + location.pathname;
  const GS = { on: false, ok: Array.isArray(P.outputs) && P.outputs.includes('gs'), meta: null, n: 0, tex: null, vao: null, ibuf: null,
    ready: false, loading: null, wk: null, key: '', want: '', busy: false, sorted: 0, sorts: 0, err: '', prog: null };
  try {                                                                 // progRaw 자리: a_pos (0) = 사각형 귀퉁이 · a_nrm (1) = 가우시안 번호 (정렬 차례 · 인스턴스)
    GS.prog = progRaw('#version 300 es\nprecision highp float; precision highp int;\n' +
      'uniform highp usampler2D u_tex; uniform vec3 u_eye, u_r, u_u, u_f; uniform vec2 u_tan, u_vp; uniform float u_near;\n' +
      'in vec2 a_pos; in int a_nrm; out vec4 vC; out vec2 vP;\n' +
      'void main(){\n' +
      '  ivec2 tc = ivec2((uint(a_nrm) & 0x3ffu) << 1, uint(a_nrm) >> 10);\n' +
      '  uvec4 cen = texelFetch(u_tex, tc, 0);\n' +
      '  vec3 d = uintBitsToFloat(cen.xyz) - u_eye, c = vec3(dot(d, u_r), dot(d, u_u), dot(d, u_f));\n' +
      '  gl_Position = vec4(0.0, 0.0, 2.0, 1.0);\n' +
      '  if (c.z < u_near) return;\n' +
      '  vec2 nd = vec2(c.x / (c.z * u_tan.x), c.y / (c.z * u_tan.y));\n' +
      '  if (abs(nd.x) > 1.3 || abs(nd.y) > 1.3) return;\n' +
      '  uvec4 cv = texelFetch(u_tex, tc + ivec2(1, 0), 0);\n' +
      '  vec2 a1 = unpackHalf2x16(cv.x), a2 = unpackHalf2x16(cv.y), a3 = unpackHalf2x16(cv.z);\n' +
      '  mat3 S = mat3(a1.x, a1.y, a2.x, a1.y, a2.y, a3.x, a2.x, a3.x, a3.y);\n' +
      '  vec2 fp = 0.5 * u_vp / u_tan;\n' +
      '  mat3 J = mat3(fp.x / c.z, 0.0, 0.0, 0.0, fp.y / c.z, 0.0, -fp.x * c.x / (c.z * c.z), -fp.y * c.y / (c.z * c.z), 0.0);\n' +
      '  mat3 T = J * transpose(mat3(u_r, u_u, u_f));\n' +
      '  mat3 C = T * S * transpose(T);\n' +
      '  float a = C[0][0] + 0.3, b = C[0][1], e = C[1][1] + 0.3;\n' +
      '  float mid = 0.5 * (a + e), rd = length(vec2(0.5 * (a - e), b)), l1 = mid + rd, l2 = mid - rd;\n' +
      '  if (l2 <= 0.0) return;\n' +
      '  vec2 dv = vec2(b, l1 - a); dv = dot(dv, dv) > 1e-12 ? normalize(dv) : (a >= e ? vec2(1.0, 0.0) : vec2(0.0, 1.0));\n' +
      '  vec2 mj = min(sqrt(2.0 * l1), 1024.0) * dv, mn = min(sqrt(2.0 * l2), 1024.0) * vec2(dv.y, -dv.x);\n' +
      '  vC = vec4(float(cv.w & 0xffu), float((cv.w >> 8) & 0xffu), float((cv.w >> 16) & 0xffu), float(cv.w >> 24)) / 255.0;\n' +
      '  vP = a_pos;\n' +
      '  gl_Position = vec4(nd + (a_pos.x * mj + a_pos.y * mn) * 2.0 / u_vp, 0.0, 1.0);\n' +
      '}\n',
      '#version 300 es\nprecision highp float;\nin vec4 vC; in vec2 vP; out vec4 o;\n' +
      'void main(){ float A = -dot(vP, vP); if (A < -4.0) discard; float B = exp(A) * vC.a; if (B < 0.004) discard; o = vec4(B * vC.rgb, B); }\n');
  } catch (e) { GS.prog = null; GS.err = String(e); }
  // 가우시안 위 땅 그림 (터파기 영역 · 관 띠 · 자른 선): 모델 그물에 그 그림만 (미리 곱한 알파) · 깊이 = 같은 그물
  let DCO = null;
  try {
    DCO = prog('in vec3 aP; uniform mat4 M; out vec2 w; void main(){ w = aP.xy; gl_Position = M * vec4(aP, 1.0); }',
      'in vec2 w; uniform sampler2D dg, dl; uniform vec4 rg, rl; out vec4 o;\n' +
      'void main(){ vec2 ug = (w - rg.xy) / rg.zw, ul = (w - rl.xy) / rl.zw; vec4 a = texture(dg, ug), b = texture(dl, ul);\n' +
      '  bool il = all(greaterThanEqual(ul, vec2(0.0))) && all(lessThanEqual(ul, vec2(1.0)));\n' +
      '  bool ig = all(greaterThanEqual(ug, vec2(0.0))) && all(lessThanEqual(ug, vec2(1.0)));\n' +
      '  vec4 d = il ? b : ig ? a : vec4(0.0); if (d.a < 0.004) discard; o = d; }');
  } catch (e) { DCO = null; }
  // 정렬 · 자료 텍스처 (Worker 안 · 안 되면 이 창에서): gsCore(post) → 받은 글 처리 함수
  function gsCore(post) {
    let pos = null, n = 0;
    const f1 = new Float32Array(1), i1 = new Int32Array(f1.buffer);
    function half(v) {                                                  // float → 반정밀 (antimatter15 floatToHalf)
      f1[0] = v; const f = i1[0], sign = (f >> 31) & 0x0001, exp = (f >> 23) & 0x00ff;
      let frac = f & 0x007fffff, ne;
      if (exp === 0) ne = 0;
      else if (exp < 113) { ne = 0; frac |= 0x00800000; frac = frac >> (113 - exp); if (frac & 0x01000000) { ne = 1; frac = 0; } }
      else if (exp < 142) ne = exp - 112;
      else { ne = 31; frac = 0; }
      return (sign << 15) | (ne << 10) | (frac >> 13);
    }
    const pack = (a, b) => (half(a) | (half(b) << 16)) >>> 0;
    function build(buf, cnt) {
      const fb = new Float32Array(buf), ub = new Uint8Array(buf), tw = 2048, th = Math.max(1, Math.ceil(2 * cnt / tw));
      const td = new Uint32Array(tw * th * 4), tf = new Float32Array(td.buffer), tc = new Uint8Array(td.buffer);
      pos = new Float32Array(cnt * 3); n = cnt;
      for (let i = 0; i < cnt; i++) {
        const x = fb[8 * i], y = fb[8 * i + 1], z = fb[8 * i + 2];
        tf[8 * i] = x; tf[8 * i + 1] = y; tf[8 * i + 2] = z; pos[3 * i] = x; pos[3 * i + 1] = y; pos[3 * i + 2] = z;
        for (let k = 0; k < 4; k++) tc[4 * (8 * i + 7) + k] = ub[32 * i + 24 + k];
        const sx = fb[8 * i + 3], sy = fb[8 * i + 4], sz = fb[8 * i + 5];
        const w = (ub[32 * i + 28] - 128) / 128, qx = (ub[32 * i + 29] - 128) / 128, qy = (ub[32 * i + 30] - 128) / 128, qz = (ub[32 * i + 31] - 128) / 128;
        const M = [1 - 2 * (qy * qy + qz * qz), 2 * (qx * qy + w * qz), 2 * (qx * qz - w * qy),
          2 * (qx * qy - w * qz), 1 - 2 * (qx * qx + qz * qz), 2 * (qy * qz + w * qx),
          2 * (qx * qz + w * qy), 2 * (qy * qz - w * qx), 1 - 2 * (qx * qx + qy * qy)];
        for (let k = 0; k < 3; k++) { M[k] *= sx; M[3 + k] *= sy; M[6 + k] *= sz; }     // 줄 k = 회전 축 k × 크기 k
        const s00 = M[0] * M[0] + M[3] * M[3] + M[6] * M[6], s01 = M[0] * M[1] + M[3] * M[4] + M[6] * M[7], s02 = M[0] * M[2] + M[3] * M[5] + M[6] * M[8];
        const s11 = M[1] * M[1] + M[4] * M[4] + M[7] * M[7], s12 = M[1] * M[2] + M[4] * M[5] + M[7] * M[8], s22 = M[2] * M[2] + M[5] * M[5] + M[8] * M[8];
        td[8 * i + 4] = pack(s00, s01); td[8 * i + 5] = pack(s02, s11); td[8 * i + 6] = pack(s12, s22);
      }
      return { td: td, tw: tw, th: th };
    }
    let dep = null, cnt16 = null;
    function sort(e, f) {                                               // 뒤 → 앞 (먼 것부터) · 16 bit 계수 정렬
      if (!dep || dep.length !== n) { dep = new Int32Array(n); cnt16 = new Uint32Array(65536); }
      let lo = Infinity, hi = -Infinity;
      for (let i = 0; i < n; i++) {
        const d = (pos[3 * i] - e[0]) * f[0] + (pos[3 * i + 1] - e[1]) * f[1] + (pos[3 * i + 2] - e[2]) * f[2];
        const q = (d * 1024) | 0; dep[i] = q; if (q < lo) lo = q; if (q > hi) hi = q;
      }
      const k = 65535 / Math.max(1, hi - lo);
      cnt16.fill(0);
      for (let i = 0; i < n; i++) { const b = 65535 - (((dep[i] - lo) * k) | 0); dep[i] = b; cnt16[b]++; }
      for (let i = 1; i < 65536; i++) cnt16[i] += cnt16[i - 1];
      const idx = new Uint32Array(n);
      for (let i = n - 1; i >= 0; i--) idx[--cnt16[dep[i]]] = i;
      return idx;
    }
    return function (m) {
      if (m.buf) { const r = build(m.buf, m.n); post({ tex: r.td, tw: r.tw, th: r.th }, [r.td.buffer]); }
      else if (m.e) { const idx = sort(m.e, m.f); post({ idx: idx, key: m.key }, [idx.buffer]); }
    };
  }
  function gsMsg(d) {
    if (d.tex) {
      const t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t);
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA32UI, d.tw, d.th, 0, gl.RGBA_INTEGER, gl.UNSIGNED_INT, d.tex);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
      if (gl.getError() === gl.OUT_OF_MEMORY) { gl.deleteTexture(t); gsFail('그래픽 메모리 모자람'); return; }
      GS.tex = t;
      GS.vao = gl.createVertexArray(); gl.bindVertexArray(GS.vao);
      const qb = gl.createBuffer(); gl.bindBuffer(gl.ARRAY_BUFFER, qb); gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-2, -2, 2, -2, 2, 2, -2, 2]), gl.STATIC_DRAW);
      gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
      GS.ibuf = gl.createBuffer(); gl.bindBuffer(gl.ARRAY_BUFFER, GS.ibuf); gl.bufferData(gl.ARRAY_BUFFER, 4, gl.DYNAMIC_DRAW);
      gl.enableVertexAttribArray(1); gl.vertexAttribIPointer(1, 1, gl.INT, 0, 0); gl.vertexAttribDivisor(1, 1);
      gl.bindVertexArray(null);
      GS.ready = true; GS.busy = false; GS.key = '';
      if (typeof Worker !== 'undefined' && GS.wk instanceof Worker) GS.wk.onerror = (e) => { e.preventDefault(); gsFail('Worker · ' + (e.message || '')); };   // 받은 자료 (수백 MB) 를 놓아줌
      if (GS.res) { GS.res(); GS.res = null; }
      redraw();
    } else if (d.idx) {
      gl.bindBuffer(gl.ARRAY_BUFFER, GS.ibuf); gl.bufferData(gl.ARRAY_BUFFER, new Int32Array(d.idx.buffer), gl.DYNAMIC_DRAW);
      GS.sorted = d.idx.length; GS.sorts++; GS.key = d.key; GS.busy = false;
      redraw();
    }
  }
  function gsFail(msg) {
    GS.err = msg; GS.loading = null; GS.busy = false;
    if (GS.rej) { GS.rej(new Error(msg)); GS.rej = null; }
    if (GS.on) gsSet(false);
    toast('가우시안 못 불러옴 · ' + msg);
  }
  function gsLoad() {
    if (GS.loading) return GS.loading;
    GS.loading = new Promise((res, rej) => { GS.res = res; GS.rej = rej; });
    $('load').style.display = ''; $('load').textContent = '가우시안 불러오는 중…';
    (async () => {
      const meta = await (await fetch('data/gs/gs.json')).json();
      const r = await fetch('data/gs/' + (meta.file || 'splats.bin'));
      if (!r.ok) throw new Error('splats.bin ' + r.status);
      const all = await r.arrayBuffer(), cap = 1024 * Math.min(maxTex, 16384), n = Math.min(Math.floor(all.byteLength / 32), cap);   // 텍스처 줄 한도 (1024개 / 줄)
      if (!n) throw new Error('자료 없음');
      const buf = n * 32 < all.byteLength ? all.slice(0, n * 32) : all;          // 파일 = 중요한 것부터 → 한도면 앞에서부터
      if (n < all.byteLength / 32) toast('가우시안 ' + n.toLocaleString() + '개만 (그래픽 한도)');
      GS.meta = meta; GS.n = n;
      const local = () => {                                             // Worker 를 못 쓰는 곳 (보안 설정) → 이 창에서 (정렬 동안 잠깐 멈춤)
        const h = gsCore((m) => setTimeout(() => gsMsg(m), 0));
        GS.wk = { postMessage: (m) => h(m) };
        GS.wk.postMessage({ buf: buf, n: n });
      };
      GS.busy = true;
      try {
        const url = URL.createObjectURL(new Blob(['const h = (' + gsCore.toString() + ')((m, t) => postMessage(m, t)); onmessage = (e) => h(e.data);'], { type: 'text/javascript' }));
        GS.wk = new Worker(url);
        GS.wk.onmessage = (e) => gsMsg(e.data);
        GS.wk.onerror = (e) => { e.preventDefault(); if (GS.ready) gsFail('Worker · ' + (e.message || '')); else { GS.wk.terminate(); local(); } };
        GS.wk.postMessage({ buf: buf, n: n });                          // 복사로 넘김 (Worker 가 안 뜨면 이 창에서 같은 자료로)
      } catch (e) { local(); }
    })().catch((e) => gsFail(errText(e))).finally(() => { if (mesh || !GS.on) $('load').style.display = 'none'; });
    return GS.loading;
  }
  // 정렬을 다시 할지 (눈 · 앞 방향이 조금이라도 바뀌면 · 정렬 하나가 도는 동안은 다음 하나만 기다림)
  function gsSortSoon(vw) {
    const k = vw.E.map((v) => v.toFixed(2)).join(',') + '|' + vw.f.map((v) => v.toFixed(3)).join(',');
    GS.want = k;
    if (GS.busy || k === GS.key) return;
    GS.busy = true;
    GS.wk.postMessage({ e: vw.E, f: vw.f, key: k });
  }
  function gsDraw(vw) {
    if (!GS.ready || !GS.sorted) { gsSortSoon(vw); return false; }
    gl.useProgram(GS.prog.p);
    gl.activeTexture(gl.TEXTURE3); gl.bindTexture(gl.TEXTURE_2D, GS.tex); gl.uniform1i(GS.prog.u.u_tex, 3); gl.activeTexture(gl.TEXTURE0);
    gl.uniform3fv(GS.prog.u.u_eye, vw.E); gl.uniform3fv(GS.prog.u.u_r, vw.r); gl.uniform3fv(GS.prog.u.u_u, vw.u); gl.uniform3fv(GS.prog.u.u_f, vw.f);
    gl.uniform2f(GS.prog.u.u_tan, vw.tanH, vw.tanV); gl.uniform2f(GS.prog.u.u_vp, vw.W, vw.H); gl.uniform1f(GS.prog.u.u_near, Math.max(0.05, V.d * 0.005));
    gl.disable(gl.DEPTH_TEST); gl.depthMask(false);
    gl.enable(gl.BLEND); gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
    gl.bindVertexArray(GS.vao);
    gl.drawArraysInstanced(gl.TRIANGLE_FAN, 0, 4, GS.sorted);
    gl.bindVertexArray(null);
    gl.disable(gl.BLEND); gl.depthMask(true); gl.enable(gl.DEPTH_TEST);
    gsSortSoon(vw);                                                     // 지금 시점이 정렬한 시점과 다르면 다시 (정렬이 오면 다시 그림)
    return true;
  }
  // 깊이 · 고르기 그물: 모델 (없으면 맨땅)
  const gsSurfDT = () => !!DT.parts && !!mesh && !mesh.parts.length;
  function gsSet(on) {
    on = !!on && GS.ok && !!GS.prog;
    GS.on = on;
    if (on && DT.on) dtSet(false);                                      // 맨땅 보기와 하나만
    if (on && DS.on) dsSet(false);
    try { sessionStorage.setItem(GS_KEY, on ? '1' : '0'); } catch (e) { /* 저장 못 해도 계속 */ }
    setOn($('bGs'), on);
    $('bGs').title = on ? '모델 보기 (질감 3D)' : '가우시안 보기 (가우시안 스플래팅)';
    if (on) { if (DEM && DTP && mesh && !mesh.parts.length) dtBuild(); gsLoad().then(() => redraw(), () => {}); }
    redraw();
  }

  // ---------------------------------------------------------------- 관로 자료 (360 보기와 같음)
  let PO = { E: ORG[0], N: ORG[1] }, TX = 0, TY = 0;
  function poSet(D) {
    const o = D && D.origin;
    PO = o && isNum(o.E) && isNum(o.N) ? { E: Number(o.E), N: Number(o.N) } : { E: ORG[0], N: ORG[1] };
    TX = PO.E - ORG[0]; TY = PO.N - ORG[1];
  }
  poSet(window.RV_PIPES);
  const demP = (e, n) => demAt(e + TX, n + TY);       // 관로 좌표 (e, n) 의 땅
  // dem.js 가 없을 때 땅: 파일에 있던 관 땅 높이 (40 m 칸 · 가까운 6 개 거리 가중 · 360 의 사진 땅 높이처럼)
  const ED_R = 40, ED_K = 6, gCell = new Map();
  function gSampBuild() {
    gCell.clear();
    const add = (D) => (D && Array.isArray(D.lines) ? D.lines : []).forEach((l) => {
      if (!l || !Array.isArray(l.pts) || !Array.isArray(l.g)) return;
      l.pts.forEach((q, k) => {
        if (!Array.isArray(q) || !isNum(q[0]) || !isNum(q[1]) || !isNum(l.g[k])) return;
        const c = Math.floor(q[0] / ED_R) + ',' + Math.floor(q[1] / ED_R);
        if (!gCell.has(c)) gCell.set(c, []);
        gCell.get(c).push([Number(q[0]), Number(q[1]), Number(l.g[k])]);
      });
    });
    add(window.RV_PIPES);
  }
  gSampBuild();
  // 땅 높이 (관로 좌표): dem.js → 없으면 파일 땅 높이 거리 가중 → 없으면 NaN
  function groundAt(e, n) {
    const z = demP(e, n);
    if (Number.isFinite(z)) return z;
    const cx = Math.floor(e / ED_R), cy = Math.floor(n / ED_R), near = [];
    for (let a = -1; a <= 1; a++) for (let b = -1; b <= 1; b++) for (const s of gCell.get((cx + a) + ',' + (cy + b)) || []) { const d = Math.hypot(s[0] - e, s[1] - n); if (d <= ED_R) near.push([d, s[2]]); }
    if (!near.length) return NaN;
    near.sort((p, q) => p[0] - q[0]);
    let sw = 0, sz = 0;
    near.slice(0, ED_K).forEach(([d, g]) => { const w = 1 / Math.pow(Math.max(d, 1), 2); sw += w; sz += w * g; });
    return sz / sw;
  }
  // 관 줄 땅 높이 (JACK 1126 «관로가 울퉁불퉁»): 측점 1 m 마다 땅 (dem.js · 없으면 gIn 을 측점 따라 선형) → ±5 m 이동평균 → 꼭짓점마다.
  function smoothG(p, cum, gIn) {
    const cnt = cum.length, len = cum[cnt - 1], out = new Float64Array(cnt).fill(NaN);
    const gs = [], gv = [];
    for (let k = 0; k < cnt; k++) if (Number.isFinite(gIn[k])) { gs.push(cum[k]); gv.push(gIn[k]); }
    let fj = 0;
    const fileAt = (s) => {
      if (!gs.length) return NaN;
      if (s <= gs[0]) return gv[0];
      if (s >= gs[gs.length - 1]) return gv[gv.length - 1];
      while (fj > 0 && gs[fj] > s) fj--;
      while (fj + 2 < gs.length && gs[fj + 1] < s) fj++;
      const l = gs[fj + 1] - gs[fj];
      return l > 0 ? gv[fj] + (gv[fj + 1] - gv[fj]) * (s - gs[fj]) / l : gv[fj];
    };
    if (!(len > 1e-6)) { for (let k = 0; k < cnt; k++) { const z = demP(p[k * 3], p[k * 3 + 1]); out[k] = Number.isFinite(z) ? z : gIn[k]; } return out; }
    const n = Math.max(1, Math.ceil(len / G_STEP)), ds = len / n, R = new Float64Array(n + 1).fill(NaN);
    let j = 0, dem = 0;
    for (let i = 0; DEM && i <= n; i++) {
      const s = i * ds;
      while (j + 2 < cnt && cum[j + 1] < s) j++;
      const l = cum[j + 1] - cum[j], t = l > 0 ? clamp((s - cum[j]) / l, 0, 1) : 0;
      R[i] = demP(p[j * 3] + (p[j * 3 + 3] - p[j * 3]) * t, p[j * 3 + 1] + (p[j * 3 + 4] - p[j * 3 + 1]) * t);
      if (Number.isFinite(R[i])) dem++;
    }
    if (!dem) for (let i = 0; i <= n; i++) R[i] = fileAt(i * ds);   // dem.js 가 이 줄에 없음 → 파일 g (DSM) 를 같은 식으로
    // dem.js 밖 · 빈 칸은 이동평균 뒤 가까운 값 (DSM 을 섞지 않음 · 프로그램 import_pipes 와 같음)
    const h = Math.max(1, Math.round(G_HALF / ds)), cs = new Float64Array(n + 2), cn = new Float64Array(n + 2), S2 = new Float64Array(n + 1);
    for (let i = 0; i <= n; i++) { const ok = Number.isFinite(R[i]); cs[i + 1] = cs[i] + (ok ? R[i] : 0); cn[i + 1] = cn[i] + (ok ? 1 : 0); }
    let any = false;
    for (let i = 0; i <= n; i++) { const a = Math.max(0, i - h), b = Math.min(n, i + h), c = cn[b + 1] - cn[a]; S2[i] = c > 0 ? (cs[b + 1] - cs[a]) / c : NaN; any = any || c > 0; }
    if (!any) return out;
    for (let i = 1; i <= n; i++) if (!Number.isFinite(S2[i]) && Number.isFinite(S2[i - 1])) S2[i] = S2[i - 1];   // 빈 곳 = 가까운 값
    for (let i = n - 1; i >= 0; i--) if (!Number.isFinite(S2[i]) && Number.isFinite(S2[i + 1])) S2[i] = S2[i + 1];
    for (let k = 0; k < cnt; k++) {
      const f = cum[k] / ds, i0 = Math.min(n - 1, Math.max(0, Math.floor(f))), t = clamp(f - i0, 0, 1);
      out[k] = S2[i0] * (1 - t) + S2[i0 + 1] * t;
    }
    return out;
  }
  let pipeLayers = [];
  function buildLines(PIPES) {
    PIPES = PIPES || {};
    pipeLayers = (Array.isArray(PIPES.layers) ? PIPES.layers : [])
      .map((l) => ({ name: String((l && l.name) || ''), color: String((l && l.color) || '#00e5ff') }));
    const out = [];
    (Array.isArray(PIPES.lines) ? PIPES.lines : []).forEach((l, i) => { const L = buildLine(l, i); if (L) out.push(L); });
    return out;
  }
  const ptOk = (q) => Array.isArray(q) && isNum(q[0]) && isNum(q[1]);
  function ctrlOf(l) {
    const Pp = l && Array.isArray(l.pts) ? l.pts : [], all = [];
    Pp.forEach((q, k) => { if (ptOk(q)) all.push(k); });
    if (!Array.isArray(l.ctrl)) return all;
    const c = [...new Set(l.ctrl.filter((k) => Number.isInteger(k) && k >= 0 && k < Pp.length && ptOk(Pp[k])))].sort((a, b) => a - b);
    if (c.length < 2 || !all.length) return all;
    if (c[0] !== all[0]) c.unshift(all[0]);
    if (c[c.length - 1] !== all[all.length - 1]) c.push(all[all.length - 1]);
    return c;
  }
  function buildLine(l, src) {
    if (!l || !Array.isArray(l.pts)) return null;
    const hasZ = l.hasZ === true;
    const gIn = Array.isArray(l.g) && l.g.length === l.pts.length ? l.g : null;
    const p = [], g = [], at = new Int32Array(l.pts.length).fill(-1);
    l.pts.forEach((q, k) => {
      if (!ptOk(q)) return;
      at[k] = p.length / 3;
      p.push(Number(q[0]), Number(q[1]), hasZ ? num(q[2], NaN) : NaN);
      g.push(gIn ? num(gIn[k], NaN) : NaN);
    });
    if (p.length < 6) return null;
    const lay = pipeLayers[num(l.layer, 0) | 0] || { name: '', color: '#00e5ff' };
    let e0 = Infinity, e1 = -Infinity, n0 = Infinity, n1 = -Infinity;
    for (let k = 0; k < p.length; k += 3) {
      e0 = Math.min(e0, p[k]); e1 = Math.max(e1, p[k]);
      n0 = Math.min(n0, p[k + 1]); n1 = Math.max(n1, p[k + 1]);
    }
    const diaKnown = isNum(l.dia) && Number(l.dia) > 0;
    const dia = diaKnown ? Number(l.dia) : 0.2;
    const base = String(l.label || lay.name || '');
    const dTxt0 = 'D' + Math.round(dia * 1000);
    const kind = String(lay.name || '');
    const label = !diaKnown ? base : !base || base === dTxt0 ? dTxt0 : base.indexOf(dTxt0 + ' ') === 0 ? base : dTxt0 + ' · ' + base;
    const bi = [0];
    for (let k = 3; k < p.length; k += 3) {
      const j = bi[bi.length - 1] * 3;
      if (Math.hypot(p[k] - p[j], p[k + 1] - p[j + 1]) > 1e-6) bi.push(k / 3);
    }
    const rgb = hexRgb(lay.color), rgbHi = rgb.map((v) => v + (1 - v) * 0.4);
    const layName = Number.isInteger(l.layer) && l.layer >= 0 && l.layer < pipeLayers.length ? pipeLayers[l.layer].name : '';
    const mat = MAT_T.indexOf(l.mat) >= 0 ? l.mat : guessMat(String(l.label || '') + ' ' + layName);
    const cum = new Float64Array(p.length / 3);
    for (let k = 3; k < p.length; k += 3) cum[k / 3] = cum[k / 3 - 1] + Math.hypot(p[k] - p[k - 3], p[k + 1] - p[k - 2]);
    const len = cum[cum.length - 1];
    const shore = (Array.isArray(l.shore) ? l.shore : []).map((q, i) => (q && isNum(q.a) && isNum(q.b) && SHORE_T.indexOf(q.t) >= 0
      ? Object.assign({ a: clamp(Math.min(+q.a, +q.b), 0, len), b: clamp(Math.max(+q.a, +q.b), 0, len), t: q.t, i: i }, shoreOpt(q)) : null))
      .filter((q) => q && q.b - q.a > 1e-3).sort((x, y) => x.a - y.a);
    const river = RV ? (Array.isArray(l.river) ? l.river : []).map((q, i) => { const c = RV.clean(q, len); return c ? Object.assign(c, { i: i }) : null; })   // i = 파일 줄 차례 (고치기)
      .filter((q) => q).sort((x, y) => x.a - y.a) : [];
    const gs = smoothG(p, cum, g);                                   // 매끈한 땅 (보기 · 터파기 · 수량)
    return {
      src: src, color: lay.color, rgb: rgb, rgbHi: rgbHi, colorHi: 'rgb(' + rgbHi.map((v) => Math.round(v * 255)).join(',') + ')',
      label: label, base: base, kind: kind, diaKnown: diaKnown, dia: dia, hasZ: hasZ, pts: Float64Array.from(p), g: gs, gRaw: Float64Array.from(g), bi: bi,
      ctrl: ctrlOf(l).map((k) => at[k]).filter((k) => k >= 0), e0, e1, n0, n1, cum: cum, len: len, shore: shore, mat: mat, river: river,
    };
  }
  function shoreAt(L, s) {
    for (const q of L.shore) if (s > q.a && s < q.b) return q;
    return null;
  }
  let lines = buildLines(window.RV_PIPES);

  // ---------------------------------------------------------------- 상태
  const Q = new URLSearchParams(location.search);
  const MODES = ['area', 'trench'];
  const qMode = String(Q.get('mode') || '').toLowerCase();
  const mode0 = ['trench', 'depth', 'open', 'sec'].indexOf(qMode) >= 0 ? 'trench' : 'area';
  const S = { pipes: true, mode: mode0, depth: mode0 === 'trench', cover: Math.max(0, num(P.cover, num(P.depth, 1.2))), hnd: [], vtx: [] };
  const ED = { on: false, sel: -1, hi: -1, hov: -1, down: null, want: null, undo: [], redo: [], dirty: new Set(), orig: new Map(), origSig: '', origEdited: false, shpBusy: false, Lof: null, Lsel: -2, L: null };
  let pipeGen = 0, selGen = 0;
  const KEY0 = String(P.title || 'project') + ':3d';
  const TR_DEF = { tp: 0.2, n: 0.3, margin: 0.3, bed: 0.1, prot: 0.3, on: true };
  const TR_LIM = { tp: [0, 3], n: [0, 3], margin: [0, 3], bed: [0, 1], prot: [0, 3] };
  const TR_KEY = 'rv_trench:' + KEY0;
  function trClean(o, base) {
    o = o || {};
    const t = {};
    Object.keys(TR_LIM).forEach((k) => { t[k] = isNum(o[k]) ? round(clamp(Number(o[k]), TR_LIM[k][0], TR_LIM[k][1]), 3) : base[k]; });
    t.on = typeof o.on === 'boolean' ? o.on : base.on;
    return t;
  }
  let TR = trClean(lsGet(TR_KEY), trClean(window.RV_CALIB && window.RV_CALIB.trench, TR_DEF));
  let trOff = Q.get('trench') === '0';
  const trOn = () => TR.on && !trOff;
  const trDefault = () => Object.keys(TR_LIM).every((k) => TR[k] === TR_DEF[k]);
  const SHOW_KEY = 'rv_ui:show:' + KEY0;                                // 프로젝트마다 (전에는 이 PC 공통 → 한 현장에서 끄면 다른 현장도 처음부터 안 보였음 · JACK 1216)
  const SHOW = (function () { const v = lsGet(SHOW_KEY) || {}; return { lbl: v.lbl !== false, tmp: v.tmp !== false, perm: v.perm !== false }; })();
  const SH = { arm: null, a: null, sig: '', open: '' };   // open = 세부를 펼친 줄 (관 번호:기록 번호)
  let xray = true, dirty = true;
  const redraw = () => { dirty = true; };

  // ---------------------------------------------------------------- 설정 저장 (360 과 같은 길: save_calib · calib.js 의 trench · 이 브라우저)
  let hostCalT = 0;
  function calibText() {
    const C = window.RV_CALIB && typeof window.RV_CALIB === 'object' ? JSON.parse(JSON.stringify(window.RV_CALIB)) : {};
    C.trench = { tp: TR.tp, n: TR.n, margin: TR.margin, bed: TR.bed, prot: TR.prot, on: TR.on };
    window.RV_CALIB = JSON.parse(JSON.stringify(C));
    return 'window.RV_CALIB = ' + JSON.stringify(C, null, 2) + ';\n';
  }
  function hostCalSoon() { if (!HOST()) return; clearTimeout(hostCalT); hostCalT = setTimeout(hostCalFlush, 800); }
  function hostCalFlush() {
    clearTimeout(hostCalT); hostCalT = 0;
    return hostCall('save_calib', calibText()).then((r) => { if (!r || r.ok === false) toast('설정 저장 안 됨'); return r; }, () => { toast('설정 저장 안 됨'); return null; });
  }
  beforeHome = () => (hostCalT ? hostCalFlush() : Promise.resolve());
  window.addEventListener('pagehide', () => { if (hostCalT) hostCalFlush(); });
  // 프로그램 안 = 파일 (calib.js) 이 기준: 옛 판이 이 브라우저에 남긴 터파기 설정은 지우고 파일 값으로 (튜토리얼을 다시 열면 처음 값 · JACK 1127)
  SV.ready.push(() => {
    if (lsGet(TR_KEY) == null) return;
    try { localStorage.removeItem(TR_KEY); } catch (e) { /* 없어도 됨 */ }
    TR = trClean(window.RV_CALIB && window.RV_CALIB.trench, TR_DEF);
    secUI(); ugUI(); redraw();
    if (HX.on) HX.snap.cfg = HX_K.cfg.get();
  });

  // ---------------------------------------------------------------- 그물 그릇 (꼭짓점 VF 개: 자리 3 + 법선 3 + 색 3 + 덧값 4)
  const VF = 13;
  const meshNew = () => ({ vao: null, vbo: null, ibo: null, n: 0, no: 0, ns: 0, key: '', o: [0, 0, 0] });
  function meshInit(m) {
    m.key = ''; m.n = 0; m.no = 0; m.ns = 0;
    m.vao = gl.createVertexArray();
    gl.bindVertexArray(m.vao);
    m.vbo = gl.createBuffer();
    gl.bindBuffer(gl.ARRAY_BUFFER, m.vbo);
    for (let i = 0; i < 4; i++) { gl.enableVertexAttribArray(i); gl.vertexAttribPointer(i, i < 3 ? 3 : 4, gl.FLOAT, false, VF * 4, i * 12); }
    m.ibo = gl.createBuffer();
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, m.ibo);
    gl.bindVertexArray(null);
    return m;
  }
  function meshPut(m, key, build) {
    if (key === m.key) return;
    m.key = key;
    const b = build();
    gl.bindVertexArray(m.vao);
    gl.bindBuffer(gl.ARRAY_BUFFER, m.vbo);
    gl.bufferData(gl.ARRAY_BUFFER, b.v, gl.DYNAMIC_DRAW);
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, b.i, gl.DYNAMIC_DRAW);
    gl.bindVertexArray(null);
    m.n = b.i.length; m.no = b.no || 0; m.ns = b.ns || 0; m.o = b.o; m.fit = b.fit || null;
  }
  const tubeM = [meshInit(meshNew()), meshInit(meshNew())], pitM = [meshInit(meshNew()), meshInit(meshNew())], volM = [meshInit(meshNew()), meshInit(meshNew())], obM = meshInit(meshNew());
  const rvM = meshInit(meshNew());     // 하천 추진 · 횡단 그물
  let rvHide = false;                  // 스마트폰 레이어 «하천» 끔 (JACK 1214)
  const MO = [0, 0, H0];                // 관 · 구덩이 그물 원점 (관로 좌표 · 표고 절대)
  const NO_MESH = { o: MO, v: new Float32Array(0), i: new Uint32Array(0), no: 0, ns: 0 };

  // ---------------------------------------------------------------- 관 (360 보기와 같은 그물: 관종 색 · 6 m 이음 · 곡관)
  const TUBE_SIDES = 20;
  // 관로 땅 높이: 부지정지 범위 안 (평탄면 · 사면) 이면 정지면 높이 — 부지 위에 그린 관은 정지면 기준으로 묻히고 터파기도 정지면에서 팜 (JACK 1214)
  let GD_READY = false;
  // 부지정지 상태 열쇠 — 관로 땅 높이가 정지면을 따르므로, 땅 높이로 셈해 기억해 두는 것 (터파기 단면 · 수량 · 간섭 · 땅 위 그림) 은 이 열쇠가 바뀌면 다시 셈
  const gdKey = () => (GD_READY ? 'g' + GD.gen + (GD.show ? 's' : 'h') : '');
  function gAt(L, k) { if (GD_READY) { const gz = gdHAt(L.pts[k * 3], L.pts[k * 3 + 1]); if (Number.isFinite(gz)) return gz; } const g = L.g[k]; if (Number.isFinite(g)) return g; const q = groundAt(L.pts[k * 3], L.pts[k * 3 + 1]); return Number.isFinite(q) ? q : H0; }
  // 관 이음 = 관 중심 맞춤 (JACK 1216 «토피 때문에 상단 맞춤이어서 이상 → 관 중심 맞춤 · 토피는 그 깊이 기준으로 나타내면 됨»):
  //   끝이 다른 관에 닿은 관은 그 자리 상대 관의 중심 깊이를 따름 — 관 중간에 닿음 = 분기 (mid) · 끝끼리 = 먼저 그린 관을 따름.
  //   저장하지 않고 매번 셈 → 본관 깊이 · 평균매설깊이를 바꾸면 붙은 관도 같이 움직임. 깊이를 직접 정한 관 (hasZ) 은 그 값 그대로.
  const PLK = { of: null, m: null };
  function pipeLink(L) {                                                 // → [처음, 끝] = null | { Q, k, t (k ~ k+1 사이), mid }
    if (PLK.of !== lines) { PLK.of = lines; PLK.m = new Map(); }
    let R = PLK.m.get(L);
    if (R) return R;
    R = [null, null];
    if (!L.box && L.pts.length >= 6) {
      const c = L.pts.length / 3, TOL = 0.03;
      [0, c - 1].forEach((k, i) => {
        const e = L.pts[k * 3], n = L.pts[k * 3 + 1];
        let mid = null, end = null;
        for (const Q of lines) {
          if (Q === L || Q.src === L.src || Q.box || e < Q.e0 - TOL || e > Q.e1 + TOL || n < Q.n0 - TOL || n > Q.n1 + TOL) continue;
          const m = Q.pts.length / 3;
          let bd = TOL, hit = null;
          for (let j = 0; j + 1 < m; j++) {
            const ax = Q.pts[j * 3], ay = Q.pts[j * 3 + 1], dx = Q.pts[j * 3 + 3] - ax, dy = Q.pts[j * 3 + 4] - ay, l2 = dx * dx + dy * dy;
            if (!(l2 > 1e-12)) continue;
            const t = clamp(((e - ax) * dx + (n - ay) * dy) / l2, 0, 1), d = Math.hypot(ax + dx * t - e, ay + dy * t - n);
            if (d < bd) { bd = d; hit = { Q: Q, k: j, t: t, s: Q.cum[j] + Math.sqrt(l2) * t }; }
          }
          if (!hit) continue;
          hit.mid = hit.s > 0.05 && hit.s < Q.len - 0.05;
          if (hit.mid) { if (!mid || Q.dia > mid.Q.dia) mid = hit; } else if (Q.src < L.src && (!end || Q.src < end.Q.src)) end = hit;
        }
        R[i] = mid || end;
      });
    }
    PLK.m.set(L, R);
    return R;
  }
  const PLK_IN = new Set();                                              // 서로 물린 관 (고리) 에서 끝없이 돌지 않게
  function linkDep(L, i) {                                               // 그 끝이 닿은 자리 → { z (상대 관 중심), k (여기까지 수평), d (그 점의 땅 − z) } · 안 닿았으면 null
    const q = pipeLink(L)[i];
    if (!q || PLK_IN.has(L)) return null;
    const ky = S.cover + '|' + gdKey() + '|' + HM.ver + (DT.on ? 'd' : '');   // 한 번 센 깊이는 기억 — 안 하면 줄줄이 이어진 관마다 셈이 두 배 (16개에 멈춤 · 1216 검토)
    if (LDM.of !== lines || LDM.k !== ky) { LDM.of = lines; LDM.k = ky; LDM.m = new Map(); }
    let m2 = LDM.m.get(L);
    if (!m2) { m2 = [undefined, undefined]; LDM.m.set(L, m2); }
    if (m2[i] !== undefined) return m2[i];
    return (m2[i] = linkDepOf(L, i, q));
  }
  const LDM = { of: null, k: '', m: null };
  function linkDepOf(L, i, q) {
    PLK_IN.add(L);
    try {
      const z0 = zcAt(q.Q, q.k), z1 = zcAt(q.Q, q.k + 1), z = z0 + (z1 - z0) * q.t, c = L.pts.length / 3 - 1, n = L.ctrl.length;
      if (!Number.isFinite(z)) return null;
      let k = i ? c : 0;                                                 // 분기 = 직각으로 나온 짧은 마디는 수평 (분기관이 수평 · 땅을 따라 기울면 터파기 바닥이 본관과 어긋나 구멍이 남았음)
      if (q.mid && n > 2) { const k1 = L.ctrl[i ? n - 2 : 1]; if (Math.abs(L.cum[k1] - L.cum[k]) < 3.3) k = k1; }
      const d = gAt(L, k) - z;
      return Number.isFinite(d) ? { z: z, k: k, d: d } : null;
    } finally { PLK_IN.delete(L); }
  }
  function depAt(L, k) {                                                 // 깊이를 안 정한 관의 중심 깊이
    const A = linkDep(L, 0), B = linkDep(L, 1), d0 = S.cover + L.dia / 2;
    if (A && k <= A.k) return gAt(L, k) - A.z;
    if (B && k >= B.k) return gAt(L, k) - B.z;
    const a = A ? A.d : null, b = B ? B.d : null;
    if (a == null && b == null) return d0;
    if (a == null || b == null) return a == null ? b : a;
    return a + (b - a) * (L.len > 0 ? L.cum[k] / L.len : 0);
  }
  function zcAt(L, k) { const z = L.pts[k * 3 + 2]; return L.hasZ && Number.isFinite(z) ? z : gAt(L, k) - depAt(L, k); }
  // 분기 = 본관에서 직각으로 나온 뒤 꺾임 (JACK 1216 «사선으로 그렸어도 ㅗ ㅓ ㅜ ㅏ 로 들어가고 거기부터 사선»): J (본관 위) → P (다음 점) 사이에 넣을 점 [e, n] · 필요 없으면 null
  function teeStub(Q, J, P, dia) {
    let bd = 0.1, t = null;
    for (let j = 0; j + 1 < Q.pts.length / 3; j++) {
      const ax = Q.pts[j * 3], ay = Q.pts[j * 3 + 1], dx = Q.pts[j * 3 + 3] - ax, dy = Q.pts[j * 3 + 4] - ay, l = Math.hypot(dx, dy);
      if (!(l > 1e-6)) continue;
      const u = clamp(((J[0] - ax) * dx + (J[1] - ay) * dy) / (l * l), 0, 1), d = Math.hypot(ax + dx * u - J[0], ay + dy * u - J[1]);
      if (d < bd - 1e-6) { bd = d; t = [dx / l, dy / l]; }
    }
    if (!t) return null;
    const dx = P[0] - J[0], dy = P[1] - J[1], l = Math.hypot(dx, dy), sg = -t[1] * dx + t[0] * dy < 0 ? -1 : 1, n = [-t[1] * sg, t[0] * sg], dp = dx * n[0] + dy * n[1];
    if (!(l > 0.5) || Math.abs(dx * t[0] + dy * t[1]) / l < Math.sin(3 / R2D) || dp < 0.3) return null;   // 이미 직각 · 너무 짧음 · 본관과 거의 나란함
    const Ls = Math.min(clamp(Q.dia / 2 + 2 * dia + 0.4, 0.8, 3), dp * 0.6);
    return [J[0] + n[0] * Ls, J[1] + n[1] * Ls];
  }
  // 그린 점들 (P = [e, n, z] · sn = 붙은 자리) 의 처음 · 끝 분기에 직각 점을 넣음 → 넣은 수
  function teeStubs(P, sn, dia, src) {
    let c = 0;
    const of = (q) => (q && q.kind === 'mid' && q.src !== src ? lines.find((L) => L.src === q.src) : null), b = of(sn[sn.length - 1]), a = of(sn[0]);
    if (b && P.length > 1) { const q = teeStub(b, P[P.length - 1], P[P.length - 2], dia); if (q) { P.splice(P.length - 1, 0, [q[0], q[1], P[P.length - 1][2]]); c++; } }
    if (a && P.length > 1) { const q = teeStub(a, P[0], P[1], dia); if (q) { P.splice(1, 0, [q[0], q[1], P[0][2]]); c++; } }
    return c;
  }
  const edSel = () => (ED.on ? ED.sel : -1);
  function tubesPut(sel, base) {
    meshPut(tubeM[0], base + '|' + pipeGen + '|' + sel, () => buildTubes((L) => L.src !== sel, false));
    meshPut(tubeM[1], sel < 0 ? '' : base + '|' + pipeGen + '|' + selGen + '|' + sel, () => (sel < 0 ? NO_MESH : buildTubes((L) => L.src === sel, true)));
  }
  // 지장물 그물 = 관 · 암거 (네모 단면) + 점 (맨홀 세운 원통 · 밸브실 상자 · 전주 · 소화전 땅 위 기둥) · 투시 · 구덩이 그리기는 관과 같은 길
  const OBM = { box: 0, pts: 0 };
  function obPut() {
    meshPut(obM, 'o|' + obGen + '|' + S.cover, () => {
      const r = buildTubes(() => true, false, obst, obZ);
      OBM.pts = 0;
      if (!obPts.length) return r;
      const VB = Array.from(r.v), IB = Array.from(r.i), o = r.o, i0 = IB.length;
      for (const q of obPts) {
        const x = q.e - o[0], y = q.n - o[1], g = q.g - o[2];
        if (q.shape === 'pole') solidPrism(VB, IB, q.rgb, x, y, g - 0.5, g + q.height, q.dia / 2, q.dia / 2, 16, 0);
        else vaultMesh(VB, IB, x, y, g, q.shape, { dia: q.dia, w: q.w, l: q.l, h: q.depth }, q.rgb);
      }
      OBM.pts = (IB.length - i0) / 3; OBM.gen = obGen;
      return { o: o, v: Float32Array.from(VB), i: Uint32Array.from(IB), fit: r.fit };
    });
  }
  // 밸브실 · 맨홀 모형 (지장물 · 신설관 밸브실 같이 씀 · JACK 1214): (x, y) = 그물 원점 기준 · g = 땅 높이 · shape 'round' | 'rect' ·
  // dim = { dia (원형 지름) | w, l (사각 가로 · 세로), h (땅 아래 높이) } · rgb = [0~1 ×3] → VB · IB 에 세모 더함 · 돌려줌 = 더한 세모 수
  // 몸통 = 땅 − h → 땅 − 3 cm (땅속 · 투시에서 보임) · 뚜껑 = 지름 0.65 m 어두운 원판 + 밝은 테두리 (땅 위 4 cm · 투시 끔에도 보임)
  const VAULT_LID = 0.65, LID_RGB = [0.15, 0.16, 0.18], RIM_RGB = [0.58, 0.6, 0.63];
  // 맨홀 뚜껑 모형 (JACK 1215 · JACK 이 Revit 으로 만든 «DH_상수맨홀» 을 FBX → 여기 · 틀 바깥지름 0.95 m · 높이 0.255 m · 무늬 있는 주철 뚜껑)
  //   자료 = 꼭짓점 Int16 (× 0.475 / 32767 m) + 세모 번호 Uint16 (base64) · 처음 쓸 때 한 번 풂 · 신설관 밸브실에만 씀 (지장물 맨홀 = 수가 많아 단순 원판 그대로)
  const LID3D_R = 0.475, LID3D_H = 0.25, LID3D_V = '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', LID3D_I = 'RgBHABAADwBHAEgARQBGABEAEAARAEYATgAOAEoASgBFAE0ATgBPAA4ATQBFABEASQBKAA4ADwAQAEcASgBNAE4AEQASAEwAUgASABMATAASAEsASwASAFMATQARAEwAUwBQAEsAFABYABMAEwBZAFEAUQBSABMAUwASAFIADwBIAEkADQBQAFQADwBJAA4AVABVAA0ADgBPAFAAVQBWAA0AVgBaAA0ADAANAFoAWwAMAFoAWQBaAFYADgBQAA0AUQBZAFYAXABXAF8AFABfAFcAFABXAFgAEwBYAFkAXwBgAFwAYAAMAFwAYgALAGEADABgAGEAZgALAGIAXAAMAFsACwAMAGEAXgBfABQAUABTAFQAZQBmAGIAFQBlAF0AZQBiAF0AFQBdAF4AZwBoAAsACwBmAGcAaABsAAoAbQAKAGwAbABoAGsAbQBuAAoACwBoAAoAFQAWAGUAZABlABYAawBjABYAZAAWAGMAaABjAGsAFwBrABYAcQBpABcAagAXAGkAbgBpAHEAGABxABcAcgBuAHEAawAXAGoAcgAKAG4AFAAVAF4ACQByAHMAGABvAHAAeAAJAHQAcwB0AAkAeQAIAHgACAB5AHoAeAB0AHcAeAAIAAkAdwB0AG8ACQAKAHIAGgB2AHcAGAAZAHcAGgB3ABkAGgAbAHYAbwAYAHcAHQAeAHUAdQAeAB8AHAB2ABsAdQAcAB0AdQB2ABwAewB6AHUAcQAYAHAANgADAC0AMgAtAAQAAwAEAC0APQACAAMAAwA4AD0AAQACAEMAAwA2ADcANwA4AAMANgAtAC4APQA+AAIABQCUAAQAlACVAAQAjwCTAAUAlAAFAJMAkwCPAJAAjgCPAAUAMQAEAJUAlgAwADEAKgAvADAAMACWACkAlQCWADEAMQAyAAQAMwA9ADgAAgBCAEMAOgBCADkAQgACADkAOQACAD4AQAAAAD8AAQBEAD8AOgBBAEIAQABBACwAQQA6ACwAAABAACwAPwAAAAEAKgA1AC4ANQA2AC4ANQAqACsALwAqAC4AKwA0ADUAKwAsADsAKwA8ADMAMwA8AD0AOwA8ACsANAArADMAOwAsADoARAABAEMAKgAwACkAfAB9AAgABwAIAH0ACAB7AHwAewB1AIAAgQCCAAcAgwAHAIIAhgCBAH4AgQB9AH4AJgCGAH4AJgCFAIYABwB9AIEAIACAAB8AgAB1AB8AgAAgACEAgAAhACIAIgB/AIAAfgAkACUAJgB+ACUAfwAjACQAfgB/ACQAIgAjAH8ACAB6AHsAiQCNAAYAjQAFAAYAhwCIAAYAiQAGAIgAigCNAIkAgwCHAAYAkwCQAJgAjgAFAI0AmACQACgAlwCYACkAKQCYACgAKQCWAJcAhwCEAIwAhACHAIMAJwCMAIQAJgAnAIQAjAAnAIsAKACRAJIAKACKACcAiwAnAIoAkgCKACgAKACQAJEAigCSAI0AhQAmAIQABwCDAAYAmwCdAJoAoACaAJ0AnQCbAJwAnQCeAKAAnwCgAJ4AmgCgAJkAqgCrAKcApgCnAKsAqACpAKcAqgCnAKkApgCkAKUAogCjAKQAoQCiAKsApACrAKIApgCrAKQArwCsAK0ArgCvAK0AsACsAK8AtAC2ALcAtwC4ALkAuQCxALcAsQCyALQAswC0ALIAtwCxALQAtgC0ALUAvgDAAMEAvwDAAL4AugC+AMUAxQC+AMEAwgDDAMEAxQDBAMMAwwDEAMUAuwC9AL4AvAC9ALsAugC7AL4AxgDHAMwAywDMAMcAyADJAMoAxwDIAMsAygDLAMgAzgDRAM0AzwDQAM4A0QDOANAA2gDYANkA0wDaANIA2gDVANgA1gDXANUA2ADVANcA0wDUANUA2gDTANUA4QDfAOAA3wDhAOIA4gDdAN8A3QDiANwA3ADiANsA3gDfAN0A6gDjAOkA5gDpAOMA5ADlAOMA5gDnAOgA4wDlAOYA6QDmAOgA6wDsAPIA8QDyAOwA7QDuAOwA8QDvAPAA7ADuAPEA7wDxAO4ALAEtAVIBKwEsAVIBKgErAVMBKQEqAVQBUgFTASsBUQFSAS0BUAEvATABLgEvAVABLgFQAVEBMQFPATABMAFPAVABUQEtAS4BTgFPATIBJwEoAVUBJwFVASYBJAElAVcBJQEmAVYBJAFYASMBVAEqAVMBKAFUAVUBJQFWAVcBWAFZASIBWAEkAVcBVgEmAVUBKAEpAVQBMgEzAU4BTwExATIBTAFNATUBMwE0AU4BNAFNAU4BSwFMATcBNQE2AUwBTQE0ATUBTAE2ATcBOwE5AToBSwE3ATgBOAE5AUsBOQFKAUsBEQFJAUoBEgFJAREBOQE7AREBEwFHAUgBSAESARMBFAFHARMBSQESAUgBPAERATsBEAE8AT0BPgEOAT0BPgE/AQwBPQEOAQ8BEAE9AQ8BPAEQAREBSgE5AREBIwFYASIBWgFbAR8BIgFZASEBIAEhAVkBHQFbAVwBIAFZAVoBHAFcAUMBFAEVAUcBRgEWARcBRAFFARgBFgFGARUBQwFEARoBRgEXAUUBHwEgAVoBWwEdAR4BXAEcAR0BGwFDARoBGwEcAUMBRAEZARoBFwEYAUUBGAEZAUQB/gABAQIBAgEDAf4AAAEBAf8AHwFbAR4BDAENAT4BCwEMAT8BCQEKAfoACgELAT8BCgFAAUEBQQFCAfcA9QD2APMA8wD2AEIB8wD0APUAQQH4AAoBQAEKAT8B+wAIAQkBDQEOAT4BBwH8AAYBBgH8AAUBAwH9AP4A/wABAf4AAwEEAf0ABQH9AAQBBQH8AP0A9wBCAfYA+ABBAfcABwH7APwA+gAKAfkA+wAJAfoA+AD5AAoB+wAHAQgBRwEVAUYBZAFhAWMBYgFjAWEBYQFfAWABXgFfAWQBYQFkAV8BZAFdAV4BhwGFAYYBhQGIAYQBhwGIAYUBhAGJAYMBigGBAYIBfwGAAYwBgQGLAYABigGCAYMBfgF/AY0BiQGEAYgBiwGBAYoBjAGAAYsBiQGKAYMBjgF9AY0BfwGMAY0BfAGOAY8BjwFlAWkBZQFmAWgBjgF8AX0BfgGNAX0BeAFtAXcBegFrAXkBbAF4AXkBdgF3AW4BcwF0AXABcgFzAXEBbwF0AXUBcQFzAXABbgF1AXYBbwFwAXQBagF8AWkBaAFmAWcBaQFlAWgBagF7AXwBaQF8AY8BbQF4AWwBbgF3AW0BewFqAWsBegF7AWsBbAF5AWsBbgFvAXUBkgGXAZEBkAGRAZcBlwGUAZYBlwGSAZQBkwGUAZIBlgGUAZUBpgGkAaUBoQGmAacBpAGmAaEBoQGjAaQBoQGnAaABpwGoAakBoAGnAaoBqwGYAZkBpwGpAaoBnQGeAZ8BnwGgAaoBnAGdAZ8BmwGqAasBqwGaAZsBnAGqAZsBnAGfAaoBmQGaAasBogGjAaEBrQGwAawBrgGvAa0BsAGtAa8BuAG6AbsBuQG6AbgBtgG4AbsBsgG8AbEBuwG8AbIBsgGzAbsBuAG2AbcBtgGzAbUBtAG1AbMBtgG7AbMBvwHAAb0BvQG+Ab8BxwHIAcEBwwHEAcYBxQHGAcQBwgHDAcEBxgHBAcMBxwHBAcYByQHRAdIBygHMAckBzgHJAcwBywHMAcoByQHQAdEBzwHQAc4ByQHOAdABzgHMAc0B1QHTAdQB0wHVAdYB3AHeAdcB1wHYAdkB2QHaAdcB1wHaAdwB2wHcAdoB3gHcAd0B3wHgAeEB4wHfAeIB4QHiAd8B6AHkAeUB5wHoAeYB5QHmAegB7AHtAekB6wHsAeoB6QHqAewB8gH1Ae8B7gHvAfUB9QHzAfQB9QHyAfMB8gHwAfEB7wHwAfIB/QH2AfcB+gH9AfgB9wH4Af0B+wH8AfoB/QH6AfwB+AH5AfoBAwIBAgIC/gEDAgQCAwIAAgEC/wEAAv4BAwL+AQACBAIFAv4BDQIKAgwCCwIMAgoCCgIIAgkCBwIIAg0CCgINAggCDQIGAgcCDgIPAhACEgIOAhECEAIRAg4CFgITAhQCFAIVAhYCGwIYAhkCGQIaAhsCGAIbAhcCHAIdAh4CHgIfAiACHgIgAhwCJgIkAiUCJgInAiMCJAImAiMCIQIiAicCIwInAiICJwIoAiECKwIsAi4CLAItAi4CLgIqAisCLwIxAi4CMQIqAi4CMAIxAi8CKQIqAjECOAI8AjICMgIzAjQCNAI1AjYCOAIyAjQCOQI6AjsCNgI3AjgCOQI7AjgCNAI2AjgCPAI4AjsCTQJJAkwCSwJMAkoCTQJIAkkCTAJJAkoCRwJIAk0CRgJOAk8CTQJOAkcCRwJOAkYCTwJQAkUCUAJRAkQCRQJQAkQCRgJPAkUCVgI+Aj8CVQI/AkACVQJWAj8CPQI+AlYCQQJVAkACUgJDAkQCUwJDAlICUQJSAkQCVAJBAkICQgJTAlQCVAJVAkECQwJTAkICWwJYAlkCWQJaAlsCWAJbAlcCYwJcAl0CYwJdAmACXgJgAl0CYQJiAmACYwJgAmICXgJfAmACfgJ8An0CewJ8An4CgQKCAoMCfwJ5An4CeQJ/AngCegJ+AnkCdwKAAoMCgQKDAoACgAJ3AngCgAJ4An8CgwJ2AncCewJ+AnoChwKKAoQChAKFAocCiAKJAocCigKHAokChwKFAoYCiwKEAooCiwJ0AnUCiwJ1AnYCjAJ0AosCcwKMAo0CjgJyAo0CdAKMAnMChAKLAnYCdgKDAoQCZwJoApgCaAJpApcCawJsApUCaQJqApcCagJrApYCZgJnApkCmgJkAmUCZgKZApoClwJqApYCmAJoApcCZwKYApkCZQJmApoClgJrApUCcgKOAnECcAJxAo8CcQKOAo8CjwKQAnACbwJwApACkAKRAm8CcwKNAnICbQJuApIClQJsApQClAJsAm0CkgJuApECbQKSApMCbQKTApQCbwKRAm4CsQKyArMCtAKwArMCsQKzArACrwKwArQCtAKtAq4CrwK0Aq4CtwKqAqsCrAKtArYCtQKtArQCqwKsArYCtgKtArUCtwKrArYCvgK/ArwCugKnAqgCuQKoAqkCuAK5AqkCugKoArkCugK7AqcCqgK3ArgCqQKqArgCvgK8Ar0CyQKcAp0CngKfAscCxgKgAqECoALGAp8CyAKdAp4CyALJAp0CngLHAsgCxwKfAsYCoQLFAsYCmwKcAskCxALFAqECpAKlAsICwgKlArsCuwKlAqYCpwK7AqYCwgK7ArwCowKkAsMCwwLEAqICoQKiAsQCpALCAsMCwALBAsICwgK/AsACogKjAsMCvAK/AsICPgM1A+EC4ALhAjUD4QI9Az4DNQM+Az8DPAM9A+ECNwMwA+AC3wLgAjAD4AI2AzcDNwM4AzADNQM2A+ACMAM4Ay8D4gJDA+ECPAPhAkMD4gJCA0MDQwNEAzwDQQNCA+IC6gI4AzkD6gI6Az8DOQM6A+oC6QI/A0AD6gIvAzgDOgM1Az8DPwPpAuoC6gLrAi8D3QLeAikD3QIpAyoD3wIpA94CKgPcAt0CKgMrA9sC2QLaAisD2wIrA9oCJQMrAywD3AIqA9sC3wIxAzID6wIzAzQDLgMzA+sCLwPrAjQDMwMpAzID7AItAy4DLAMtA+wC6wLsAi4DJQMsA+wCMwMuAykDKQPfAjID2QIrA9gCMAMxA98CWANQA+QCUQPkAlAD5AJXA1gD5QJXA+QCUgNHA+MCSAPjAkcDUgPkAlEDUwNQA1gDTQNHA1ID4wLkAlIDXQNeA+UCVgPlAl4DXANdAxAA5QIQAF0DXAMQAA8AWQNVA1YDVQNZA+YCWgPmAlkDWwMPAFoDWQNWA14DVgNXA+UCWwNcAw8AVQPmAlQDSgNBA0kD4gLjAkkDSgNGA0ED4wJIA0kD6QI7A0QDRQNGA+gCRANFA+kC6AJGA0oD6QJAAzsDRAM7AzwDRQPoAukCTgNPA+cCDwDmAloDTwNQA1MDUwPnAk8DUwNUA+YC5wJNA04DTAPoAksDSgNLA+gC5gLnAlMDTANNA+cC6AJMA+cCTQNMA0cDSQNBA+ICJgPWAtcCKwMlAyYD1wLYAiYDJgPVAtYC0gLTAigD1ALVAicD1AInA9MCJgMnA9UCKAPRAtIC0wInAygD7AIjAyQD7QIjA+wCIwMfAygD0QIgAyEDHgMfA+0CIwPtAh8DHQMeA+0CKAMfAyADIAPRAigDIQMiA9EC2AIrAyYDFwPQAiID0QIiA9ACIgMcAxcDHQMcAyIDFwMYA9ACGAMZA9ACzwLQAhkDGQMRA88CzwIRAxIDEQMZAxYDzwITA84C7gIbAxwDFgMaA+4CGwPuAhoDFgMZAxoDFgPuAu8CHQPuAhwDzwISAxMDEwMQAwsDzgILAwwDFQMWA+8CCwPOAhMDDAPNAs4C7QLuAh0D7wIQAxQDEAMTAxQDDwPvAvACEAPvAg8DFQPvAhQDCgMFAw0DzQINAwUDDgMKAw0DDgMPA/ACBgPNAgUDCgMOA/ACCAMJA/ACCgPwAgkD/gLxAvIC8ALxAggDCAPxAgEDAAPxAv8C9wLyAgEA/gL/AvEC/wL+AgQD/gLyAv0CAQPxAgADBwMIAwEDzAIHAwIDzQIGA8wCAgMDA8wC/gL5AgQDzAIGAwcDBwMBAwIDBAPLAgMDzAIDA8sC+gLLAvkCBAP5AssCygLLAvoC+AL7AvwC9gL3AgEA8gL3AvgC+wL4AvMC8gL4AvwC9ALKAvMC+wLzAsoC9QIAAPQCygL0AgAA9QIBAAAAygL6AvsC9gIBAPUC8gL8Av0CDQPNAgwDJAMlA+wCmQBgA5oAYAOZAF8DYgNkA2UDZQNhA2IDYwNkA2IDZwNoA2kDaQNmA2cDbQNuA2oDagNrA2wDbQNqA2wDcgNwA3EDdQNyA3MDcgNvA3ADdgNvA3UDcgN1A28DcwN0A3UDewN8A30DeAN7A34DfQN+A3sDeQN6A3gDewN4A3oDfgN3A3gDhAN/A4ADgQOCA4QDgwOEA4IDgAOBA4QDiwOJA4oDiwOMA4gDiQOLA4gDhQOHA4wDiAOMA4cDhwOFA4YDjQOSA5QDkwOUA5IDkgOQA5EDjwOQA40DkgONA5ADjQOOA48DmgOeA58DnwOVA5YDlwOfA5YDlwOaA58DmwOcA50DngOaA5sDmAOZA5oDlwOYA5oDnQOeA5sDoQOiA6gDpQOjA6QDowOlA6IDqQOgA6EDpgOoA6UDqAOiA6UDpwOoA6YDqQOhA6gDqgOrA7EDrgOxA6sDrAOtA6sDrgOvA7ADqwOtA64DsQOuA7ADsgOzA7kDuAO5A7MDtAO1A7MDuAO2A7cDswO1A7gDtgO4A7UDvgO/A8ADwAPBA7oDugO7A8ADwAO7A70DvAO9A7sDwAO9A74DxgPEA8UDxgPCA8MDxAPGA8MDyAPJA88DyQPKA8wDzwPHA8gDzAPOA88DzgPMA80DzAPKA8sDzwPJA8wD0wPRA9ID1APRA9MD1APVA9AD0QPUA9AD2QPWA9gD1wPYA9YD1gPcA90D2wPcA9kD1gPZA9wD2QPaA9sD4gPjA+ED3gPhA+MD5APlA+MD3gPfA+AD4wPlA94D4QPeA+AD6wPmA+gD5wPoA+YD5gPrA+0D7QPrA+wD6wPpA+oD6APpA+sD8QPyA+4D7wPwA/ED7gPvA/ED9AP2A/MD+QPzA/YD9gP0A/UD9gP3A/kD+AP5A/cD8wP5A/oD/gP7A/wD/AP9A/4DAgQABAEEBQQCBAMEAgT/AwAEBgT/AwUEAgQFBP8DAwQEBAUEDgQLBA0EDAQNBAsECwQJBAoECAQJBA4ECwQOBAkEDgQHBAgEFQQWBBcEFwQPBBUEEgQTBBUEFAQVBBMEEAQRBBIEEgQPBBAEFQQPBBIEGAQZBBoEGwQcBBoEGAQaBBwEIgQgBCEEHwQgBCIEHQQfBCMEIgQjBB8EHwQdBB4EJwQoBCYEJQQrBCQEJQQmBCgEKQQrBCgEJQQoBCsEKgQrBCkEJAQrBCwEMQQvBDAEMQQtBC8ELgQvBC0EMwQ2BDIENgQzBDQENgQ0BDUEQQQ3BD4EPQQ+BDcEPwRABD4EQQQ+BEAEPQQ7BDwEOQQ6BDsEOAQ5BDcEOwQ3BDkEPQQ3BDsEUARJBEoEUQRJBFAETwRQBEoEUgRIBFEESQRRBEgETARLAkoCSwRMBE0ESwROBE8ETARKAk0ESwRNBE4ETwRKBEsERwRIBFIEUwRGBFIERwRSBEYERQRGBFMERARFBFQEUwRUBEUEVQREBFQEQwRVBFYEQwRWBFcEVwQ+AkIEQgQ+Aj0CQwRXBEIEQwREBFUEWgRcBF0EXQReBFgCWAJXAl0EVwJYBFoEWQRaBFgEXQRXAloEXARaBFsEXwRgBF0CXQJcAl8EdQR2BHQEeASEBHcEdASEBIUEhgR0BIUEdwSEBHQEiARzBHQEcQRyBIkEcARxBIoEigRxBIkEhwR0BIYEiQRzBIgEhwSIBHQEcwSJBHIEfAR9BH4EfgR8AnsCfwR8An4EewR+BHsCewR8BH4EegR7BHsCeAR5BIEEdgR3BHQEgwR4BIIEgAR6BHsCeASBBIIEgASBBHoEgQR5BHoEeASDBIQEbwSLBIwEigSLBHAEbgSMBI0EjQSOBG0EbASPBJAEbASOBI8EbwRwBIsEkQRnBJAEjQRtBG4EbARtBI4EagRsBJAEaARqBJAEbARqBGsEaQRqBGgEbgRvBIwEZwRoBJAEYwRnBJEEZQRnBGMEkgRjBJEEYwSSBJMElARlAmEEYgSTBJQEYwSTBGIEZwRlBGYEYwRkBGUEZQJkAmEEYgSUBGEEqgSrBL8EqwStBL0ErwStBK4ErAStBKsEvQStBK8EqQSqBMAEqQTABMEEwgSoBMEEqATCBKcEwwSnBMIEvgSrBL0EwASqBL8EvgS/BKsEqASpBMEEsAS9BK8EswS0BLIEuASzArICuAS2BLcEtgS4BLICsASxBLIEtAS1BLoEtAS8BLAEvAS9BLAEtASwBLIEvAS0BLsEuQS2BLICtAS6BLsEuQS6BLYEugS1BLYExASmBMMEpwTDBKYEpQTEBMUExQTGBKQExwTIBKIEowTGBMcEpQSmBMQEpATGBKMEnwSgBKEEyQSiBMgEogSjBMcEmwSiBMkEoQSiBJsEoQSeBJ8EpQTFBKQEygSaBMkElwSaBMoElwSZBJoEmgSbBMkEywSXBMoElwTLBMwEzQScApUElgTMBM0ElwTMBJYEnQSeBJwEoQScBJ4EmASZBJcEnAKbApUElgTNBJUEnAShBJsELADeBAAAKgDcBCsA3QQsACsA2wQqACkA2QQoACcAJgAlAN8EJwAmANgEKQAoANoE4AQmAN8E2gTbBCkAKwDcBN0E3AQqANsE3QTeBCwA1wTgBNYE2ATZBCcAJgDXBNgE4AThBNYE2QTaBCgAJgDgBNcE1AQXABYA4wQZABgAFwDUBBgA0wQWABUAEgARAM8E0QQUABMA0AQTABIAFQAUANIEzgQRABAA4wQYAOIE4gTWBOEE4gTVBNYEGADVBOIE1ATVBBgA0wTUBBYA0gTTBBUA0gQUANEE0ATRBBMAzwTQBBIAEQDOBM8E5QLOBBAA4wLxBOQC8gTlAuQC8ATjAuIC7gThAuAC3wLeAvME4ALfAu0E4gLhAu8E9ATfAvME7wTwBOIC5ALxBPIE8QTjAvAE8gTOBOUC7AT0BOsE7QTuBOAC3wLsBO0E9AT1BOsE7gTvBOEC3wL0BOwE6QTQAs8C9wTSAtEC0ALpBNEC6ATPAs4CywLKAuQE5gTNAswC5QTMAssCzgLNAucE3gTKAgAA9wTRAvYE9gTrBPUE9gTqBOsE0QLqBPYE6QTqBNEC6ATpBM8C5wToBM4C5wTNAuYE5QTmBMwC5ATlBMsCygLeBOQEzgT4BM8E+QTQBM8EzwT4BPkE+gTRBNAE0QT7BNIE+wTRBPoE+gTQBPkE0gT8BNME/ATSBPsE0wT9BNQE/QTTBPwE/gT/BNUE/gTVBNQE1gTVBP8E1gT/BAAF/gTUBP0E2wQGBdwEBQXbBNoE2wQFBQYFBgUHBdwECAXeBN0E3AQHBd0E3QQHBQgFAQUCBdcE1wTWBAEFAgXYBNcEAAUBBdYEBAXaBNkE2gQEBQUF2AQDBdkEAwXYBAIF2QQDBQQF7gTtBBMFEwUUBe4E7gQUBe8E7QQSBRMFEQXrBBAF6wQRBewEEQUSBewE7AQSBe0E+ATyBBcF+ATOBPIE8gTxBBcF7wQVBfAEFQXvBBQFFwXxBBYFFQUWBfAEFgXxBPAE6wTqBA8FDgUPBeoE6gTpBA4F6QToBA0FDAXoBOcE6AQMBQ0F6QQNBQ4F5wQLBQwFCwXnBOYECgULBeYE5gTlBAoF5QTkBAkF5AQIBQkFCAXkBN4E5QQJBQoFDwUQBesEBwUnBQgFJgUHBQYFBgUFBSUFIwUEBQMFAwUCBSIFBQUEBSQFAgUBBSEFJQUmBQYFJgUnBQcFJwUoBQgFJAUlBQUFIwUkBQQFAwUiBSMFAgUhBSIFIQUBBSAFAQUABSAFHgX+BP0EHwX/BP4EHQX9BPwE+gT5BBoFGwX7BPoEHAX8BPsEGQX5BPgEAAUfBSAFAAX/BB8FHwX+BB4FHQUeBf0E/AQcBR0FHAX7BBsFGgUbBfoEGQUaBfkE+AQYBRkFFwU3BfgENgUXBRYFFgUVBTUFMwUUBRMFEwUSBTIFFQUUBTQFEgURBTEFNQU2BRYFNgU3BRcFNwUYBfgEEgUxBTIFMwU0BRQFEwUyBTMFNAU1BRUFMAUxBREFEQUQBTAFLgUOBQ0FLwUPBQ4FLQUNBQwFCgUJBSoFKwULBQoFLAUMBQsFKQUJBQgFEAUvBTAFEAUPBS8FLwUOBS4FLQUuBQ0FDAUsBS0FLAULBSsFKgUrBQoFKQUqBQkFCAUoBSkFXwVeBV0FZQVqBUUFWgUoBaAFUgWJBYoFoQVcBUoFHwWSBZUFgAV/BU4FXgVGBV0FgAVOBYEFVAWaBZIFjAVoBVEFVQV8BXsFogVbBVkFhgWEBU4FWgWhBVgFXgVLBWAFVQWZBZsFSAVJBVgFZwVoBU8FdwVXBXUFJQVRBWQFggWEBUMFcAVuBTsFYAVGBV4FagVlBVEFfQVNBRoFgQWCBYMFTwWABYEFiQWIBVAFWAVHBZ4FigUhBY0FVgV5BXsFQQWPBY4FGQVbBaIFlgWSBR8FWAWhBV8FbwVZBToFmgWYBT8FnAV7BR0FUwWTBSAFUAWLBYoFZAVjBSUFGAU4BVsFbAV9BRoFmgWUBZEFcwV0BVcFWgVYBUkFGQWiBWwFkAVABY4FQAWQBZEFWQVbBTgFeAV5BVYFlwU/BZgFTQVuBXAFcQVNBXAFdAV1BVcFOwVuBW0FWQU5BZ8FiQVBBaQFaAVpBU8FdwUcBZ0FUAWGBYcFOAU5BVkFJgVLBWsFaQWABU8FkwWQBY8FKAVaBUkFdQV4BVYFWwUZBaMFoQUnBVwFJgVrBVwFXQVHBV8FawVLBV4FWAVfBUcFXwVKBWsFYQVgBUsFZQVgBWEFSwUmBWMFZQVhBVEFZQViBWAFYgVGBWAFSwVjBWQFSwVkBWEFTwWDBWcFYgVlBUUFZwVEBWYFZgVFBWoFUQUlBYwFaAVnBWoFIwWABWkFaAUkBWkFaAVqBVEFZgVqBWcFXwVrBV4FawVKBVwFfQVsBUwFbwU6BW0FTQV9BW4FbgV9BW8FbgVvBW0FbwVMBaIFcwVyBTwFcwVXBXEFcgVzBXAFVwWdBXEFcAU7BXIFcwU8BXQFcAVzBXEFdQV2BT0FdQVWBXcFdQV0BXYFeAV1BT0FdAU8BXYFdwVWBZwFGwVxBZ0FeQV6BT4FPgWZBXkFeAV6BXkFewV5BVUFeAU9BXoFcQV+BU0FdwWcBRwFfAVVBR4FfAUdBXsFbwV9BUwFfgVxBRsFfgUaBU0FIgWHBX8FfwWABSMFhAWBBU4FhAWCBYEFgQWDBU8FggVEBYMFZwWDBUQFhQWGBYgFiAWGBVAFhwWGBU4FhQVDBYQFhQWEBYYFfwWHBU4FUQVhBWQFUAWKBYkFhQWIBUIFjwWJBVIFiQVCBYgFIgWLBYcFigWNBVIFUAWHBYsFiwUhBYoFJAVoBYwFIAVSBY0FiQWPBUEFkwWPBVIFjwWQBY4FkQWQBVMFkgWRBVMFVAWYBZoFkgVTBZUFkgWWBVQFIAWTBVIFkAWTBVMFUwUgBZUFlAVABZEFmQU+BZcFmwWWBR4FmwWYBVQFmAWbBZkFmAWZBZcFeQWZBVUFlAWaBT8FmgWRBZIFlgWbBVQFHgVVBZsFewWcBVYFdwWdBVcFJwWhBVoFSAVYBZ4FOgVZBZ8FoAUnBVoFXwWhBUoFbwWiBVkFogVMBWwFGAVbBaMFpAVCBYkFyAXHBcYF6gXrBewFwwUYBQkG0QXSBbgFxQUKBjcF0AXRBbgF6QXoBbcFvwXiBeQF0gXpBbgF8gWsBQ0G7wXtBbcFvgUCBgQGCwbEBcIFygXNBboFwwUKBsEFxwW0BckFAwb9BfoFOQU4BcEFvAX8BTAF3gXhBb8FwgXEBUkF6wXtBa4FtgXXBdkFyQWxBccF0wXOBboFuQXvBfAFuQX0BfMFuAXpBeoF8gXxBbkF0QX1BTQF8wUxBfYF4AXABd4FrAX4BfcFGAXDBTgF+wX/Bb0F2AXCBaUFKQXEBQsGAwYBBqoFBQbkBS0FvQUDBvsFuwXyBfMFLwX7Bf4FKQULBtUF1QXmBSoFvgXlBeQF3AXdBcAFwQUKBsgFxAUoBUkFwQWyBQcGqwX5BfoFNQW6Bc0F4QXiBb8FAAaqBQEG2QXXBaYF2gW2BdkF3QXeBcAFpgXXBdYFwgVIBQgGzQXMBTUFzgXTBbAF6AXpBTMF5gW2BSoFSQVIBcIFNgW0BdQFwwXBBTgF/AX5BfgFCgbFBbMF4AUsBQYGxAUpBQwGxwWxBcYF1AXFBTYFxgWyBcgF1AW0BccFwQXIBbIFyAWzBdQFygXJBbQFzgXJBcoFtAU2BcwFzgXKBboFzgXLBckFywWxBckFtAXMBc0FtAXNBcoFuAXsBdAFywXOBbAF0AWvBc8FzwWwBdMF9QXRBboF0QXQBdMFMwXpBdIF0QU0BdIF0QXTBboFzwXTBdAFyAXUBccF1AWzBcUF5gXVBbUF2AWlBdYFtgXmBdcF1wXmBdgF1wXYBdYF2AW1BQsG3AXbBacF3AXABdoF2wXcBdkFwAUGBtoF2QWmBdsF3AWnBd0F2QXcBdoF3gXfBagF3gW/BeAF3gXdBd8F4QXeBagF3QWnBd8F4AW/BQUGKwXaBQYG4gXjBakFqQUCBuIF4QXjBeIF5AXiBb4F4QWoBeMF2gXnBbYF4AUFBiwF5QW+BS4F5QUtBeQF2AXmBbUF5wXaBSsF5wUqBbYF8AXoBTIF6gXpBbcF7QXqBbcF7QXrBeoF6gXsBbgF6wWvBewF0AXsBa8F7gXvBfEF8QXvBbkF8AXvBbcF7gWuBe0F7gXtBe8F6AXwBbcFugU1BfUFuQXzBfIF7gXxBa0F+AXyBbsF8gWtBfEFMgX0BfAF8wX2BbsFuQXwBfQF9AUxBfMF+QWrBfcFMAW7BfYF8gX4BawF/AX4BbsF+AX5BfcF+gX5BbwF+wX6BbwFvQUBBgMG+wW8Bf4FAgapBQAGMAX8BbsF+QX8BbwFvAUwBf4F/QWrBfoF/wX7BS8FLgUEBv8FBAYBBr0FAQYEBgIGAQYCBgAG4gUCBr4F/QUDBqoFAwb6BfsF/wUEBr0FLgW+BQQG5AUFBr8F4AUGBsAFNwUKBsMFBwY5BcEFCAalBcIFCQY3BcMFyAUKBrMF2AULBsIFCwa1BdUFKAXEBQwGDQatBfIFOgUPBjsFDgY6BTkFDgYPBjoFOwUQBjwFDwYQBjsFPAUQBhEGEQY9BTwFPQURBhIGPgU9BRIGEgYTBj4FEwYUBj8FQAU/BRQGFAYVBkAFEwY/BT4FRQUaBkYFGQZFBUQFRQUZBhoGGgYbBkYFHAZIBUcFRgUbBkcFRwUbBhwGFQYWBkEFQgVBBRYGFgYXBkIFFQZBBUAFGAZEBUMFRAUYBhkGFwZDBUIFQwUXBhgGrwWuBSYGJgauBSUGrwUmBicGrQWsBSQGJAYlBq0FrAUjBiQGrQUlBq4FDgayBSkGDgY5BbIFsgWxBSkGsAUnBigGJwawBa8FKQaxBSgGKAaxBbAFqwWqBSIGIgYjBqsFqgUhBiIGqwUjBqwFIQapBSAGqQUhBqoFIAaoBR8GqAUgBqkFHwanBR4GpwUfBqgFpgUdBh4GHganBaYFpQUcBh0GSAUcBqUFpQUdBqYFGwY3BhwGGgY2BhsGNAYZBhgGGAYXBjMGGgYZBjUGFgYyBhcGGgY1BjYGNgY3BhsGMgYzBhcGNAYYBjMGNAY1BhkGMQYyBhYGFgYVBjEGLgYTBhIGEAYPBisGLAYRBhAGLQYSBhEGKgYPBg4GFAYvBjAGFAYTBi8GLgYvBhMGFAYwBhUGEgYtBi4GEQYsBi0GKwYsBhAGDwYqBisGFQYwBjEGKQYqBg4GKAZDBikGQQYnBiYGJgYlBkAGKAYnBkIGJAY/BiUGKAZCBkMGQwYqBikGPwZABiUGQQYmBkAGQQZCBicGPgY/BiQGJAYjBj4GIgY9BiMGIQY8BiIGHgYdBjgGNwYdBhwGIAY7BiEGOgY7BiAGPAYhBjsGIgY8Bj0GHwY5BjoGHwYeBjkGOQYeBjgGHQY3BjgGOgYgBh8GIwY9Bj4GNgZOBjcGNQZNBjYGSwY0BjMGNQY0BkwGSwYzBjIGNQZMBk0GTQZOBjYGMgZKBksGSwZMBjQGSgYxBkkGMgYxBkoGRwYvBi4GLQZHBi4GRQYsBisGLQYsBkYGRAYrBioGSQYwBkgGMAZJBjEGMAYvBkgGLwZHBkgGLQZGBkcGRQZGBiwGKwZEBkUGQwZEBioGQgZXBkMGVQZBBkAGQgZBBlYGVQZABj8GQgZWBlcGVwZEBkMGPwZUBlUGVQZWBkEGVAY+BlMGPwY+BlQGUQY8BjsGOgZRBjsGTwY5BjgGOgY5BlAGTgY4BjcGUwY9BlIGPQZTBj4GPQY8BlIGPAZRBlIGOgZQBlEGTwZQBjkGOAZOBk8GTQZhBk4GYgZJBlsGXQZMBl8GWgZHBmAGZAZEBlgGXQZNBkwGYQZeBk4GSwZKBlwGTQZdBmEGSQZiBkoGSwZcBl8GSwZfBkwGYgZcBkoGSAZaBmMGRgZZBmAGWQZGBkUGYwZbBkkGSQZIBmMGRwZaBkgGRwZGBmAGRAZkBkUGZAZZBkUGVQZoBmoGaAZVBlQGUwZsBlQGVwZtBkQGVgZpBlcGagZWBlUGaQZWBmoGWAZEBm0GbAZTBmcGVwZpBm0GUAZlBmsGZQZQBk8GbgZnBlMGUwZSBm4GUQZmBlIGUQZQBmsGbwZOBl4GUgZmBm4GTgZvBk8GbAZoBlQGbwZlBk8GZgZRBmsGXwZcBnAGYAZwBloGXQZfBnAGXgZhBnAGXQZwBmEGcAZjBloGYgZwBlwGcAZiBlsGWQZkBnAGYwZwBlsGWAZwBmQGWQZwBmAGcAZqBmgGaQZwBm0GaQZqBnAGWAZtBnAGcAZuBmYGbAZwBmgGbgZwBmcGcAZsBmcGZQZvBnAGZQZwBmsGXgZwBm8GawZwBmYGdgZyBnMGdQZzBnQGdQZ2BnMGcQZyBnYGeAZ6BnsGdwZ7BnwGewZ3BngGeQZ6BngGggZ+Bn8GgQZ/BoAGfwaBBoIGfQZ+BoIGhAaGBocGgwaHBogGhwaDBoQGhQaGBoQGiwaMBo0GigaNBo4GjgaJBooGiwaNBooGkQaSBpMGkAaTBpQGlAaPBpAGkQaTBpAGlgaaBpUGmQaaBpYGmAaZBpcGlgaXBpkGnwadBp4GnAadBp8GmwacBqAGnwagBpwGpQajBqQGogajBqUGpgahBqIGpQamBqIGqwapBqoGqAapBqsGrAanBqgGqwasBqgGsQavBrAGrgavBrEGsQayBq4GrQauBrIGtAa4BrMGtwa4BrQGtAa1BrcGtga3BrUGuga+BrkGvQa+BroGuga7Br0GvAa9BrsGwgbABsEGwwbABsIGwwbEBr8GwAbDBr8GygbFBsYGyQbKBscGygbGBscGyQbHBsgGzAbNBs4GywbMBs8GzAbOBs8GywbPBtAG1gbRBtIG1QbWBtMG1gbSBtMG1QbTBtQG2AbZBtoG1wbYBtsG2AbaBtsG1wbbBtwG3gbfBuAG3QbeBuEG3gbgBuEG3QbhBuIG6AbjBucG5gbnBuQG5wbjBuQG5gbkBuUG7gbpBu0G7AbtBuoG7QbpBuoG7AbqBusG9AbvBvMG8gbzBvAG8wbvBvAG8gbwBvEG9wb5BvYG9Qb2BvoG9wb4BvkG9gb5BvoG/Qb/BvwG+wb8BgAH/Qb+Bv8G/Ab/BgAHAgcGBwEHBQcGBwIHBAcFBwMHAgcDBwUHCAcMBwcHCwcMBwgHCgcLBwkHCAcJBwsHDgcSBw0HEQcSBw4HDwcQBxEHDgcPBxEHFAcYBxMHFwcYBxQHFQcWBxcHFAcVBxcHGgceBxkHHQceBxoHGgcbBx0HHAcdBxsHIAckBx8HIwckByAHIAchByMHIgcjByEHJgcqByUHKQcqByYHKQcmBycHKAcpBycHLgcsBy0HLwcsBy4HLwcwBysHLAcvBysHNQcxBzIHNAcyBzMHNAc1BzIHNgcxBzUHOwc3BzgHOgc4BzkHOgc7BzgHPAc3BzsHQQc9Bz4HQAc+Bz8HQAdBBz4HQgc9B0EHRwdDB0QHRgdEB0UHRgdHB0QHSAdDB0cHOQlACVIHQQlSB0AJRQk5CToJOAk5CVIHUgc3CTgJRQlACTkJUwc3CVIHQglRB0EJQwlRB0IJVAk8CT0JOwlFCToJPglUCT0JUwlUCT4JUQdSB0EJNAkuCVMHNwlTBy4JMwk0CVMHUwcyCTMJEgk2CTIJNQkuCTQJVAcyCVMHNwkvCT8JMQk+CT8JLwkwCT8JLAk1CTYJNQktCS4JMAkxCT8JUwk+CTEJLwk3CS4JNQksCS0JRAlICUMJUAdDCUgJRwlICUQJRAk7CUYJRgk7CTwJRAlFCTsJTQlGCTwJRwlECUYJSQlgCVAHYQlQB2AJWAlfCUkJTQlVCUwJSwlVCU4JSwlMCVUJSQlQB0gJUAdRB0MJUglTCScJVAlNCTwJJgknCVMJJQkmCSoJJgkxCSoJJAkqCRUJoQlRCSgJUwkxCSYJlQlOCU8JTQlUCVUJUAmVCU8JUQlSCScJUQmhCVAJUAmhCZ0JSQlfCWAJJwkoCVEJNgkSCRMJNgkTCSwJEwkUCSsJEAkRCVQHEglUBxEJCwkQCVQHKwksCRMJMglUBxIJJAkVCRYJHAkWCRcJKwkUCRUJGAkcCRcJEAkLCQwJVQcKCQsJCAkJCVUHCglVBwkJBwkICVUHDQkZCQwJVAdVBwsJGwkYCQ4JGwk3CjgKNwobCQ4JDgkZCQ0JNwoOCQ8JDgkYCRkJDwlwCjcKDAkZCRAJGAkbCRwJDwltCm4KIwkWCRwJJAklCSoJKgkrCRUJHgkfCa0JHwkgCa0JKQkiCR0JHAkdCSMJKQkeCa4JHQkeCSkJKAkpCaQJowmkCa4JKQmuCaQJsAmiCaMJpQkoCaQJrQmuCR4JowmuCa8JGgk4CiEJGgkbCTgKOQq2CSEJIAkhCbYJtgm3CSAJsQmnCe8JqAmpCacJpwmpCe4JsAmxCe8JtwmsCa0JrwmwCaMJ7wmiCbAJFgkjCSQJHQkiCSMJOAo5CiEJTgmVCZYJZQlsCU8HbQlPB2wJZAllCU8HYglQB2EJTwdiCWQJYgleCWQJawlsCWUJTwdQB2IJawlnCW4JbQluCU4HnAdnCWgJZglnCWsJZQlmCWsJnQduCWcJTgdPB20JWQleCV8JYwleCVkJWAlZCV8JWgljCVkJWwljCVoJZAleCWMJbwlpCWoJaAlpCW8JdglvCWoJfQlqCVsJfQlcCXwJWwlcCX0JfQl2CWoJWwlqCWMJfgl2CX0JewldCZgJaAlwCZwHSQlKCVgJngefB04HTQdOB58HnQeeB04HaAlvCXAJmwecB3AJnAedB2cJTQefB6AHlgdNB6AHlgegB5kHmQeUB5UHlAeZB5oHlgdMB00HcAmaB5sHmgdwCXEJcglzCY4HcQlyCY4Hfgl0CXUJhQlzCXQJdQl2CX4JjweUB3EJmgdxCZQHkweUB48HjQeOB3MJkweQB5EHkAeTB48HhQmNB3MJcQmOB48HhAl0CX4JTgduCZ0HhQl0CYQJVglLCZYJSwlOCZYJXQlWCZYJlAmVCVAJXQmWCZcJSglLCVYJmAldCZcJWAlKCVcJkgmZCZoJSglWCVcJkQmSCZsJmgmbCZIJ8gmRCZsJ8AmiCe8JoAkoCaUJpgnwCaUJqgnuCakJ7gnvCacJqwnuCaoJoAmlCfEJpgmiCfAJ8gmcCZQJnQmUCVAJmwmcCfIJ8QnyCZQJ8AnxCaUJnwmgCfEJnwnxCZ4JlAmeCfEJnQmeCZQJKAmgCaEJ8wmRCfIJewlcCV0Jegl7CZgJkgmTCZkJmAmZCXoJegmTCXkJmQmTCXoJjQeFCYYJdwl4CYIJhAl3CYMJfwmACe4Hkwl4CXkJXAl7CXwJkwmNCXgJ9QmNCY4J9AmOCY8J9AmQCfMJ8wmQCZEJjwmQCfQJ9QmOCfQJdwmCCYMJeAmNCYIJ9gmBCYIJ9gmCCfUJ9gn3CYAJ7geACfcJ9gmACYEJjQn1CYIJjQeGCYcJdwmECX4JmQeVB5YHtwmtCSAJBQlrCg8JVgcGCQcJZwpoCgUJaQoFCWgKZQpnCgUJVgcFCQYJBQlqCmsKbAptCg8JbgpvCg8JagoFCWkKawpsCg8JZQpWB2QKBQlWB2UKZwplCmYKYQpjCmAKVgdgCmMKVgdjCmQKXwpgClYHPgo8Cj0KYgpjCmEKVwdfClYHDwlvCnAKVQdWBwcJOwo+CjoKtQm2CTkKOgo/Cv0IPgo/CjoKOgq0CTkKtAm1CTkKQApBCj8KuQmrCawJtwm4CawJ7Qm5CboJuAm5CawJugmyCe0Jqwm5Ce0JuwmyCf8IQQoECT8KBAn9CD8KQgoECUEKBAlCCkMKBAlDCkQKswn/CLIJvwm7Cf8I/gj/CLMJswn9CP4IAAkBCeoIAAm/Cf8ItAn9CLMJ/Qi0CToK6wgACeoIOwo8Cj4KAwkECUUKXApeCloKXApdCl4KWwpcCloKXgpXB1oKVwdZCloKWAdZClcHXwpXB14KRgoDCUUKRgpHCgMJSApJCgMJAwlJCkoKRApFCgQJWApZClgHVgpXClgKWApQClYKVQpWClAKVApVClAKWAdQClgKTwpQClgHUQpSClMKVApQClMKUwpQClEKTgpPClkH+wj8CE4KWQdPClgH+whOClkHAgnqCAEJ8ggCCUwKTAoDCUsKAwlKCksKAgkDCUwK6QjqCAIJAwlHCkgK8wjoCOkI5wjzCNcI8gjzCOkI8QjyCE0K8ghMCk0K8AhOCvwI6QgCCfII7wj1CO4ITQpOCvAI8Aj8CPkI+whZB/oI9Aj5CFkH+ghZB/kI+Qj0CO8I+Aj0CFkH7wjwCPkI7wj0CPUIWgfSCPcI9wjSCPYI0ghaB9EI+AhaB/cIWgfQCNEIWQdaB/gITQrwCPEI7gj1CO0IAAnrCL8Juwm8CbIJvAnsCe0JvQnsCbwJvwnrCL4J7Am9Cb4JvgnrCOsJ6wnsCb4JwQnqCesJwgnqCcEJwAnBCesJ5AjACesJ3QjACeQIwgnDCeoJ6wjkCOsJwwnpCeoJ5QjcCOQI3QjkCNwI5gjcCOUI2AjmCOcI5wjoCPMI5gjjCNwI1wjYCOcI3wjDCcQJwAndCMQJ6QnDCd8I3gjfCMQJ4giyCOEIsgjgCOEI2AjjCOYI3QjeCMQJ4gixCLII7AjXCPMIywnoCekJywnMCegJygnLCekJ4AjJCd8IyQnKCd8I4AiyCLMI6QnfCMoJxQnnCcwJ6AnMCecJ5wnFCb8IxwnICbMIyAnJCbMIswi0CMcJuQi2CIcIrwiwCK0Itgi3CIcIhgiHCLcIugi1CLYIsAixCK0Iuwi9CLQIxAi7CLwIugi7CLQItgi5CLoIhwiICLkIiAi8CLkIiwiMCIoItQi6CLQI4AizCMkJ7QnuCasJrQixCKwI7AjWCNcI1QjWCOwI1QjtCPYI7Qj1CPYI7AjtCNUI0wjVCPYI2gjiCOMI4wjYCNkIrAjaCNsI2QjaCOMIqgjUCM0IrAjiCNoI2wjUCKoIzwjUCNMI1AjVCNMIzwjMCNQIzAjNCNQIWwfLCMwIWgdbB8wIzwhaB8wIzgipCM0IqgjNCKkIxQipCM4IywhbB8oIWwfOCMoIWwfJCMUIxQjOCFsHxgipCMUIXAfJCFsH0AhaB88I2wiqCKsI9gjSCNMIrQicCK8IsQjiCKwIgwiFCIYIgwiGCLgIuAivCJ0IrQiuCJwIgwi4CIIIhAiFCIMIggiACIEIfgh/CJ0IggidCH8InQifCH4IfgifCKUInQivCJwIoAikCJ8IuAidCIIItwi4CIYInwidCJ4IpwioCMYIxwinCMYIXAfHCMgIxwhcB5oIyQhcB8gImginCMcIqQjGCKgIrgibCJwIpwiaCK4IXAeZCJoImwiuCJoIXQeZCFwHmAiZCF0HrAjbCKsIvQjHCbQIvAntCbIJ9wntB+4HkQeAB5gHmAeTB5EHiweDB5IHkQeSB38HfweSB4QHfweAB5EHiweMB4MHmAeBB0wHggdMB4EHmAeAB4EHhAeSB4MHmAdMB5cHTAeWB5cH8AeMB4cJgweMB4oH8AeHCX8JiQntB4gJfwnuB+8H9wn4CYgJigeMB/AHiAntB/cJigfwB/EH6wfsB4kJ7QeJCewH6weKCRMKiQmKCesHiAfxBxUK8Ad/Ce8H8QeJB4oHjAeNB4cJhAd+B38HSweCB34HSwd+B3oHegd+B4QHhAeFB3oHeQeFBx0KHAqFB4YHHQqFBxwKewd8B0sHdQdLB3wHegeFB30HfQd5B3wHdQd8B3kHIAp5Bx0KhQd5B30HdQdKB0sHSwd6B3sHSwdMB4IH8QeIB4kHhwccCoYHhwcbChwKFgqHB4gHFAoVCvIHiAcVChYK8QfyBxUKIQp4ByAKIAodCh8KeAchCiIKFgoXChsKHwodCh4KIAp4B3kHEwryB+sHEQoSCukH8gcTChQKiwmMCfgJiAn4CYwJ5geKCYsJ4QmLCfgJ5gfhCdsJiwnhCeYH5QfmB9sJ4gnaCdsJ4gnjCdkJ1gnYCeMJ2QnjCdgJ2wncCeUH2gniCdkJ1gnjCeQJzgnlCc0J5gnNCeUJzwnlCc4JwAjmCb8I5gnnCb8IzQnmCcAI1QnACMEI3wngCeQJ1gnkCeAJ5QnPCd8J3wnPCdAJ1QnNCcAI0QnfCdAJ5AnlCd8J2AnWCdcJEgoTCucH5gfnB4oJ6AcSCucH4gnbCeEJ3QnlB9wJEgroB+kH5AcKCuMH5QfdCeQHCQrkB90J3gnfB90J3QnfBwkKCQoKCuQH6gfjBwoK3wnRCd0H1gfSCdMJ1AnVB9YH0wnUCdYH1QfUCcIIwgjDCNEH1AnVCcII0QfVB8II3QfRCdIJ3gfeCd0H3AfdB9IJ1QfSB9QH1gfcB9IJ1QfRB9IH1wfcB9YH0QfDCNAH3gnfCd0H5wcTCooJwwgVCBYIxgm/CMUJIgojCncHSgd2B3cHJAp3ByMKIgp3B3gHdwckCiUKJQonCncHJQomCicKdwcnCkoHSgcnCigKSgcoCikKKwopCioKKQosCkoHSgd1B3YHGQoaChsKhwcWChsKGAoZChsK6QfqBw4K6QcOChEKDQoOCuoHCwoNCuoHKQorCiwKDwoQCg4KCwoMCg0KEQoOChAKCwrqBwoKLAotCkoHFwoYChsKSQctCi4KMAouCi8KLgowCjEKMQoyCkkHSQcuCjEKNApJBzMKMgozCkkHNQpJBzQKZAc1CjYKSQc1CmQH+QlkBzYKSQdKBy0K/wkACnEHcQcACm4HcQf+Cf8J+glkB/kJ+wlkB/oJcgf9Cf4J/QlyB/wJ+wn8CXIHcQdyB/4JZAf7CXIHcgdzB2QHAwoECm0HCArgBwcKCQrfB+AH4QenBwcK3AfXB9sH4AcICgkKBAoFCm0HbQeoB2wHBwqnBwYKqAcGCqcH4QcHCuAHbgcDCm0HbQcFCgYKAwpuBwIK4gfXB9gHsgfYB9kH0gfTB9QH2gfTB7sHswfYB7IH2geyB9kHpQfhB+IH2wfXB+IHswelB+IHsQeyB7wHpAezB7QHpQemB+EHpAelB7MHpAe0B7UH2AezB+IHpgenB+EH3wfeCd4HAAoBCm4HAgpuBwEKbgdwB3EHbgdvB3AHbwdlB3AHYwd0B2UHYwdlB2YHaQdnB2gHBgqoB20HYgdpB2oHZwdpB2MHYwdmB2cHYwdpB2IHYwdzB3QHZQd0B3AHYwdkB3MHtQejB6QHYQerB6wHqwdhB6oHrQdhB6wHoQdrB2wHYgdrB6EHYgejB6oHqgejB7UHowdiB6IHoQeiB2IHYQdiB6oHYgdqB2sHqQehB2wHqAepB2wHrgdhB60Hywe7B9MHvQi+CMYJxgnHCb0IvwjGCb4IxAgRCMMIeQjECHcIeQh6CMQIvAiICMQIBgh8CH0Iegh7CHwISQh9CGoIZwhoCH0Iagh9CGkIaQh9CGgIEQjECBAIdwiICIkIeAh5CHcIdwjECIgIigiMCIkIZQhbCFwIZAhlCFwIjQh3CIkIXAhdCGQIZQhmCH0IbghvCHUIbQhuCEYIXQhjCGQIfQhmCGcIfAgLCHoIeggLCAwICQh8CAgICgh8CAkICwh8CAoIeggQCMQIEgjDCBEIDggPCHoIDwgQCHoIDAgNCHoIBwgICHwIBgh9CEkIaghHCEkIawhsCEYIaghrCEcIRwhrCEYISQgFCAYIBwh8CAYISggCCAMISQgDCAQISQhHCEgISggDCEkIdQhECEYIAQgCCEoIBQhJCAQIbQhGCGwIDgh6CA0IwwgSCBMIRghuCHUIVghXCHYIWAh2CFcIjwh2CI4IjQiJCIwIjgh3CI0IVgh2CJAIjgh2CHcIdghbCH0IdghYCFkIUwhUCMcHUwhLCFIIWQhaCHYIkAh2CI8IfgilCJEIpQifCKQIfwiACIIIVQiRCMcHkAiRCFUIVQhWCJAIVAhVCMcHlwiYCF0HoQikCKAIxweRCKYIogiXCF0HpgiRCKUIfQhbCGUIYghdCF4ISwhQCFEIXwhhCF4IXghhCGIIcQhzCHQIcghzCHEIdAhwCHEIXwhgCGEIdghaCFsITQhOCE8ITAhNCE8IxwejCMYHowjHB6YISwhTCMcHTAhQCEsIUAhMCE8IcAh0CHUIoQiVCKMIlQjGB6MIlQiiCJQIoQiiCJUIRAh1CMcHdQhvCHAIdQhLCMcHpAihCKMIxgeVCJYISwhRCFIIYghjCF0IlAiiCF0HSghDCP0HxAi9CLsIwQjCCNUJFQjDCBQIGQjDCBgIFwgYCMMIFAjDCBMIzwcaCBsIzwcbCBwIHggfCDQIHwggCDMIHQjPBxwIGQgaCMMIKAgjCCQIJwgkCCUIJQgmCCcIJAgnCCgIKAgpCCMIIQgiCDAIIggqCDAIKQgqCCMILggrCCwIKwguCC8ILwgqCCsIIAghCDEIIggjCCoINggdCB4INwg4CM8HNgg3CM8HzwfDCBoINggeCDUIHgg0CDUI0wfSB8sH2ge8B7IHYAevB7AHYAewB7EHrwdgB64HFwjDCBYIyAfNB84HMwggCDIINAgfCDMIKggvCDAIIQgwCDEIMgggCDEIOQg6CM4HOAg5CM4Hzgc8CD0IPAjOBzsIOgg7CM4HPgjOBz0Izwc4CM4HvAe2B7EHNgjPBx0IwwjPB9AH/Qf+B/8H/Qf/BwAIAAhKCP0H/Af9B0MILQguCCwI+Qf6B0MIQwj6B/sHQwj7B/wH+Af5B0MIyAdDCEQIlgjFB8YHXgeTCJQIRQhGCEQIQwj1B/YHQwj0B/UHkwheB5II8wf0B0MIXgfEB5IIQwjIB/MHlgiSCMQHQwj2B/cHQwj3B/gHXQdeB5QIAAgBCEoIPwhACM4HQQjOB0AIzgdBCEIIxwfIB0QIPgg/CM4HQgjIB84HsQe2B2AHtwdgB7YHywfMB7kHzQfIB8wHywe6B7sHuQe6B8sHtwdfB2AHzAfIB8kHwAfJB8oHvwfAB8IHwgfAB8oHxQeWCMQHXgdfB8IHwwdeB8IHwQfJB8AHuAe5B8EHzAfJB8EHvQe4B8EHXwe+B78HvgdfB70HuAe9B18HwgdfB78HXwe3B7gHwQe5B8wHxAdeB8MH8wfIB0IIYAdhB64H2ge7B7wHhwqICnUKhwp1CoYKhgp3CoUKdgqGCnUKhQp4CoQKcQpyCooKiQqKCnIKcwqJCnIKdAqJCnMKiQp0CogKdAp1CogKeQqDCoQKggp6CoEKgQp8CoAKfQp+Cn8KgAp9Cn8KgAp8Cn0KhQp3CngKdwqGCnYKgQp6CnsKegqCCnkKeQqECngKgQp7CnwKgwp5CoIKkwqUCpUKkwqVCpYKjwqRCpMKkgqTCpEKlgqcCpMKmAqZCpcKlgqXCpoKmQqaCpcKmwqWCpoKnAqWCpsKkAqRCo8KjQqOCo8KiwqNCo8KkwqgCosKjAqNCosKogqLCqAKngqfCp0KnAqdCqAKnwqgCp0KnAqgCpMKoAqhCqIKiwqPCpMKswq0CqwKtgq4CrUKuAq0CrUKrAqyCrMKsAqxCqwKrwqwCqwKrAqtCq4KrwqsCq4KsgqsCrEKtAq4CqwKuwq8CqkKuwqqCroKuAq2CrcKvQqoCrwKrAq4CrkKpgq9Cr4KuQq6CqsKvwqlCr4KpAq/CsAKugqqCqsKrAq5CqsKqQq8CqgKvQqmCqcKpwqoCr0KvgqlCqYKqgq7CqkKpArACqMKwArBCqMKwgrOCsEKowrBCs4KvwqkCqUKzQrOCswKxArCCsMKxArFCsIKxgrCCsUKwgrGCs4KygrLCs4KzgrJCsoKzgrHCsgKyArJCs4KxwrOCsYKzgrLCswK3wrgCuQK4QriCuQK4QrkCuAK3grfCuQK3QrkCtwK2wrcCtgK2ArZCtoK2wrYCtoK3QreCuQK3ArkCtgK5wroCtUK5wrWCuYK5AriCuMK6QrUCugK2ArkCuUK0grpCuoK5QrmCtcK6wrRCuoK0ArrCuwK5grWCtcK2ArlCtcK1QroCtQK6QrSCtMK0wrUCukK6grRCtIK1grnCtUK0ArsCs8K7ArtCs8K7gr6Cu0KzwrtCvoK6wrQCtEK+Qr6CvgK8AruCu8K8ArxCu4K8gruCvEK8grzCu4K7gr2CvoK7gr1CvYK8wr0Cu4K9Ar1Cu4K9wr6CvYK9wr4CvoKcQYuAC0ALQByBnEGLQAyAHIGcgYyAHMGcwYxAHQGMQBzBjIAdAYxADAAMAB1BnQGLwB1BjAAdgZ1Bi8ALwAuAHEGdgYvAHEGNQB4BncGNAB4BjUANAAzAHgGeQZ4BjMAeQYzADgAOAB6BnkGegY4AHsGewY4ADcANwA2AHwGNwB8BnsGfAY2ADUANQB3BnwGfQY6ADkAOQB+Bn0GfgY5AH8GfwY5AD4APgA9AIAGPgCABn8GgAY9ADwAPACBBoAGPACCBoEGOwCCBjwAOwA6AIIGfQaCBjoAQQCEBoMGQACEBkEAQAA/AIQGhQaEBj8AhQY/AEQARACGBoUGhgZEAIcGhwZEAEMAQwBCAIgGQwCIBocGiAZCAEEAQQCDBogG9QKKBokG9AKKBvUC9ALzAooGiwaKBvMCiwbzAvgC+AKMBosGjAb4Ao0GjQb4AvcC9wL2Ao4G9wKOBo0Gjgb2AvUC9QKJBo4G+wKQBo8G+gKQBvsC+gL5ApAGkQaQBvkCkQb5Av4C/gKSBpEGkgb+ApMGkwb+Av0C/QL8ApQG/QKUBpMGlAb8AvsC+wKPBpQGlQYBA5YGlgYBAwADAAP/ApcGAAOXBpYGlwb/AgQDBAOYBpcGBAOZBpgGAwOZBgQDAwMCA5kGmgaZBgIDmgYCAwEDAQOVBpoGBwOcBpsGBgOcBgcDBgMFA5wGnQacBgUDnQYFAwoDCgOeBp0GngYKA58GnwYKAwkDCQMIA6AGCQOgBp8GoAYIAwcDBwObBqAGDQOiBqEGDAOiBg0DDAMLA6IGowaiBgsDowYLAxADEAOkBqMGpAYQA6UGpQYQAw8DDwMOA6YGDwOmBqUGpgYOAw0DDQOhBqYGEwOoBqcGEgOoBhMDEQOpBhIDqAYSA6kGqQYRAxYDFgOqBqkGqgYWA6sGqwYWAxUDFQMUA6wGFQOsBqsGrAYUAxMDEwOnBqwGGQOuBq0GGAOuBhkDFwOvBhgDrgYYA68GrwYXAxwDHAOwBq8GsAYcA7EGsQYcAxsDGwMaA7IGGwOyBrEGsgYaAxkDGQOtBrIGswYfA7QGtAYfAx4DHgMdA7UGHgO1BrQGtQYdAyIDIgO2BrUGIgO3BrYGIQO3BiIDIAO4BiEDtwYhA7gGuAYgAx8DHwOzBrgGuQYlA7oGugYlAyQDJAMjA7sGJAO7BroGuwYjAygDKAO8BrsGKAO9BrwGJwO9BigDJgO+BicDvQYnA74GvgYmAyUDJQO5Br4GKwPABr8GKgPABisDKQPBBioDwAYqA8EGwQYpAy4DLgPCBsEGwgYuA8MGwwYuAy0DLQMsA8QGLQPEBsMGxAYsAysDKwO/BsQGxQYwAy8DLwPGBsUGxgYvA8cGxwYvAzQDNAMzA8gGNAPIBscGyAYzAzIDMgPJBsgGMgPKBskGMQPKBjIDMAPFBjEDygYxA8UGNwPMBssGNgPMBjcDNQPNBjYDzAY2A80GzQY1AzoDOgPOBs0GzgY6A88GzwY6AzkDOQM4A9AGOQPQBs8G0AY4AzcDNwPLBtAG0QY8AzsDOwPSBtEG0gY7A9MG0wY7A0ADQAM/A9QGQAPUBtMG1AY/Az4DPgPVBtQGPgPWBtUGPQPWBj4DPAPRBj0D1gY9A9EGQwPYBtcGQgPYBkMDQQPZBkID2AZCA9kG2QZBA0YDRgPaBtkG2gZGA9sG2wZGA0UDRQNEA9wGRQPcBtsG3AZEA0MDQwPXBtwGSQPeBt0GSAPeBkkDRwPfBkgD3gZIA98G3wZHA0wDTAPgBt8G4AZMA+EG4QZMA0sDSgPiBuEGSgPhBksD4gZKA0kDSQPdBuIG4wZPA+QG5AZPA04DTQPlBuQGTQPkBk4D5QZNA1IDUgPmBuUGUgPnBuYGUQPnBlIDUAPoBlED5wZRA+gG6AZQA08DTwPjBugG6QZVA+oG6gZVA1QDVANTA+sGVAPrBuoG6wZTA1gDWAPsBusGWAPtBuwGVwPtBlgDVgPuBlcD7QZXA+4G7gZWA1UDVQPpBu4G7wZbA/AG8AZbA1oDWgNZA/EGWgPxBvAG8QZZA14DXgPyBvEGXgPzBvIGXQPzBl4DXAP0Bl0D8wZdA/QG9AZcA1sDWwPvBvQGRgD1BkcA9gb1BkYARQD3BkYA9gZGAPcG9wZFAEoASgD4BvcG+AZKAPkG+QZKAEkASQBIAPoGSQD6BvkG+gZIAEcARwD1BvoGTAD7Bk0A/Ab7BkwASwD9BkwA/AZMAP0G/QZLAFAAUAD+Bv0G/gZQAP8G/wZQAE8ATwBOAAAHTwAAB/8GAAdOAE0ATQD7BgAHUgABB1MAAgcBB1IAUQADB1IAAgdSAAMHAwdRAFYAVgAEBwMHBAdWAAUHBQdWAFUAVQBUAAYHVQAGBwUHBgdUAFMAUwABBwYHWQAIBwcHWAAIB1kAVwAJB1gACAdYAAkHCQdXAFwAXAAKBwkHCgdcAAsHCwdcAFsAWwBaAAwHWwAMBwsHDAdaAFkAWQAHBwwHXwAOBw0HXgAOB18AXQAPB14ADgdeAA8HDwddAGIAYgAQBw8HEAdiABEHEQdiAGEAYQBgABIHYQASBxEHEgdgAF8AXwANBxIHZQAUBxMHZAAUB2UAYwAVB2QAFAdkABUHFQdjAGgAaAAWBxUHFgdoABcHFwdoAGcAZwBmABgHZwAYBxcHGAdmAGUAZQATBxgHawAaBxkHagAaB2sAaQAbB2oAGgdqABsHGwdpAG4AbgAcBxsHHAduAB0HHQduAG0AbQBsAB4HbQAeBx0HHgdsAGsAawAZBx4HcQAgBx8HcAAgB3EAbwAhB3AAIAdwACEHIQdvAHQAdAAiByEHIgd0ACMHIwd0AHMAcwByACQHcwAkByMHJAdyAHEAcQAfByQHdwAmByUHdgAmB3cAdQAnB3YAJgd2ACcHJwd1AHoAegAoBycHKAd6ACkHKQd6AHkAeQB4ACoHeQAqBykHKgd4AHcAdwAlByoHKwd9ACwHLAd9AHwAfAB7AC0HfAAtBywHLQd7AIAAgAAuBy0HgAAvBy4HfwAvB4AAfgAwB38ALwd/ADAHMAd+AH0AfQArBzAHMQeDADIHMgeDAIIAggCBADMHggAzBzIHMweBAIYAhgA0BzMHhgA1BzQHhQA1B4YAhQCEADUHNgc1B4QANgeEAIMAgwAxBzYHNweJADgHOAeJAIgAiACHADkHiAA5BzgHOQeHAIwAjAA6BzkHjAA7BzoHiwA7B4wAiwCKADsHPAc7B4oAPAeKAIkAiQA3BzwHPQePAD4HPgePAI4AjgCNAD8HjgA/Bz4HPweNAJIAkgBABz8HkgBBB0AHkQBBB5IAkQCQAEEHQgdBB5AAQgeQAI8AjwA9B0IHQweVAEQHRAeVAJQAlACTAEUHlABFB0QHRQeTAJgAmABGB0UHmABHB0YHlwBHB5gAlwCWAEcHSAdHB5YASAeWAJUAlQBDB0gH8gJKB/sKFAsPAFcHEQsSC+kC/QpLB/4KAAv/Ck0H5gJWBw0LTgcCCwELCQsKC+sCCwsMC+oCTAcECwML5wJVBw8LBQtPBwYLDwtUBxALSwfxAgQLVgfmAhMLSgfyAv4KEQvoAlQHSQcBAPwKBwvtAggLTgfuAgYLCwvpAlMHAgtNB+8CCQvqAlIHTAfwAgALUAcIC+wCDQtVBw4LBwsIC1AHFQtQB+wCCgsJC1IH/woAC/AC/AryAvsKDAsLC1MH5wIOC1UHAwsEC/EC6AIQC1QH/Qr+CvICVAcSCxELAQsCC+8CBQsGC+4CFAsTC+YC/Ar7CkkHUQfrAgoLAwvwAkwHFQvsAhYL/wrvAk0H6gIMC1IH/QrxAksHEgtTB+kCBQvtAk8HEAvnAg8LDgvmAg0LAQvuAk4HEwsUC1cHBwtPB+0CFgvrAlEHFQsWC1EHDgBYBxcLMAsBAEkHBABiBy0LGQtZBxoLHAsbC1sHBQBhBycLXAceCx0LHwsgCw0AIwskC14HWgcgCx8LAwBjBysLIQtdByILKwtiBywLWQcNACALZAcCAC8LWAcOABoLLQthBy4LVwcPABgLIwsJACQLXAcKACILIwtdBwkAHgtbBwsAHwsMAFoHWgcMABwLXgckCwgAJwtgBygLGwscCwwAMQsHADILJQsGAGAHGAsOABcLGQsaCw4ABgAoC2AHAwAqC2MHAgBkBykLBAAsC2IHIQsiCwoABQAuC2EHBwAmC18HHQseCwsAMAsvCwIAGAsXC1cHYAcmCyULHQsKAFwHGQsNAFkHKAsFACcLXwcyCwcAIQsJAF0HLgsEAC0LKQtjByoLLAsDACsLKgsCACkLJQsmCwcALwswC0kHGwsLAFsHMgteBzELXgcIADELZQejAGYHZgejAKIAogChAGcHogBnB2YHZwehAKsAqwBoB2cHaAerAKoAqgBpB2gHaQeqAGoHageqAKkAqQCoAGsHqQBrB2oHaweoAKcApwBsB2sHbAenAKYApgBtB2wHbQemAKUApQBuB20HbgelAKQApABvB24HbwekAKMAowBlB28HcAetAKwArABxB3AHcQesALAAsAByB3EHcgewAHMHcwewAK8ArwCuAHQHrwB0B3MHdAeuAK0ArQBwB3QHdQdjA3YHdgdjA2IDYgNhA3cHYgN3B3YHdwdhA2UDZQN4B3cHeAdlA2QDZAN5B3gHeQdkA2MDYwN1B3kHegdoA3sHewdoA2cDZwNmA3wHZwN8B3sHfAdmA2kDaQN9B3wHfQdpA2gDaAN6B30HfgdrA2oDagN/B34HfwdqA24DbgOAB38HgAduA20DbQOBB4AHgQdtA4IHggdtA2wDbANrA34HbAN+B4IHgwdwA28DbwOEB4MHhAdvA3YDdgOFB4QHhQd2A3UDdQOGB4UHhgd1A3QDdAOHB4YHhwd0A3MDcwOIB4cHiAdzA3IDcgOJB4gHiQdyA3EDcQOKB4kHigdxA3ADcAODB4oHiwd4A3cDdwOMB4sHjAd3A34DfgONB4wHjQd+A30DfQOOB40Hjgd9A3wDfAOPB44Hjwd8A3sDewOQB48HkAd7A3oDegORB5AHkQd6A3kDeQOSB5EHkgd5A3gDeAOLB5IHkweAA38DfwOUB5MHlAd/A4QDhAOVB5QHlQeEA4MDgwOWB5UHlgeDA5cHlweDA4IDggOBA5gHggOYB5cHmAeBA4ADgAOTB5gHmQeGA4UDhQOaB5kHmgeFA4wDjAObB5oHmweMA4sDiwOcB5sHnAeLA4oDigOdB5wHnQeKA4kDiQOeB50HngeJA58HnweJA4gDiAOHA6AHiAOgB58HoAeHA4YDhgOZB6AHoQezAKIHogezALIAsgCxAKMHsgCjB6IHowexALkAuQCkB6MHpAe5ALgAuAClB6QHpQe4ALcAtwCmB6UHpge3ALYAtgCnB6YHpwe2ALUAtQCoB6cHqAe1ALQAtACpB6gHqQe0ALMAswChB6kHqge8AKsHqwe8ALsAuwC6AKwHuwCsB6sHrAe6AMUAxQCtB6wHrQfFAMQAxACuB60HrgfEAK8HrwfEAMMAwwDCALAHwwCwB68HsAfCAMEAwQCxB7AHsQfBAMAAwACyB7EHsgfAAL8AvwCzB7IHswe/AL4AvgC0B7MHtAe+AL0AvQC1B7QHtQe9ALwAvACqB7UHtgfIALcHtwfIAMcAxwDGALgHxwC4B7cHuAfGAMwAzAC5B7gHuQfMAMsAywC6B7kHugfLAMoAygC7B7oHuwfKAMkAyQC8B7sHvAfJAMgAyAC2B7wHvQfPAL4HvgfPAM4AzgDNAL8HzgC/B74HvwfNANEA0QDAB78HwAfRANAA0ADBB8AHwQfQAM8AzwC9B8EHwgfUAMMHwwfUANMA0wDSAMQH0wDEB8MHxAfSANoA2gDFB8QHxQfaANkA2QDGB8UHxgfZANgA2ADHB8YHxwfYANcA1wDIB8cHyAfXANYA1gDJB8gHyQfWANUA1QDKB8kHygfVANQA1ADCB8oHywfcANsA2wDMB8sHzAfbAOIA4gDNB8wHzQfiAOEA4QDOB80HzgfhAOAA4ADPB84HzwfgAN8A3wDQB88H0AffAN4A3gDRB9AH0QfeAN0A3QDSB9EH0gfdANwA3ADLB9IH0wfkAOMA4wDUB9MH1AfjAOoA6gDVB9QH1QfqAOkA6QDWB9UH1gfpAOgA6ADXB9YH1wfoAOcA5wDYB9cH2AfnAOYA5gDZB9gH2QfmAOUA5QDaB9kH2gflAOQA5ADTB9oH2wfsAOsA6wDcB9sH3AfrAPIA8gDdB9wH3QfyAPEA8QDeB90H3gfxAPAA8ADfB94H3wfwAO8A7wDgB98H4AfvAO4A7gDhB+AH4QfuAO0A7QDiB+EH4gftAOwA7ADbB+IH4wedAJwAnADkB+MH5AecAJsAmwDlB+QH5gflB5oAmwCaAOUHYAPmB5oA5gdgA18DXwPnB+YH6AfnB5kAXwOZAOcHoADoB5kA6AegAJ8AnwDpB+gH6QefAJ4AngDqB+kH6geeAJ0AnQDjB+oH6weOA40DjQPsB+sH7AeNA5QDlAPtB+wH7QeUA5MDkwPuB+0H7geTA5IDkgPvB+4H7weSA5EDkQPwB+8H8AeRA5ADkAPxB/AH8QeQA48DjwPyB/EH8gePA44DjgPrB/IH8wf0APMA8wD0B/MH9AfzAEIBQgH1B/QH9QdCAUEBQQH2B/UH9gdBAUABQAH3B/YH9wdAAT8BPwH4B/cH+Ac/AT4BPgH5B/gH+Qc+AT0BPQH6B/kH+gc9ATwBPAH7B/oH+wc8ATsBOwH8B/sH/Ac7AToBOgH9B/wH/Qc6ATkBOQH+B/0H/gc5ATgBOAH/B/4H/wc4ATcBNwEACP8HAAg3ATYBNgEBCAAIAQg2ATUBNQECCAEIAgg1ATQBNAEDCAIIAwg0ATMBMwEECAMIBAgzATIBMgEFCAQIBQgyATEBMQEGCAUIBggxATABMAEHCAYIBwgwAS8BLwEICAcICAgvAS4BLgEJCAgICQguAS0BLQEKCAkICggtASwBLAELCAoICwgsASsBKwEMCAsIDAgrASoBKgENCAwIDQgqASkBKQEOCA0IDggpASgBKAEPCA4IDwgoAScBJwEQCA8IEAgnASYBJgERCBAIEQgmASUBJQESCBEIEgglASQBJAETCBIIEwgkASMBIwEUCBMIFAgjASIBIgEVCBQIFQgiASEBIQEWCBUIFgghASABIAEXCBYIFwggAR8BHwEYCBcIGAgfAR4BHgEZCBgIGQgeAR0BHQEaCBkIGggdARwBHAEbCBoIGwgcARsBGwEcCBsIHAgbARoBGgEdCBwIHQgaARkBGQEeCB0IHggZARgBGAEfCB4IHwgYARcBFwEgCB8IIAgXARYBFgEhCCAIIQgWARUBFQEiCCEIIggVARQBFAEjCCIIIwgUARMBEwEkCCMIJAgTARIBEgElCCQIJQgSAREBEQEmCCUIJggRARABEAEnCCYIJwgQAQ8BDwEoCCcIKAgPAQ4BDgEpCCgIKQgOAQ0BDQEqCCkIKggNAQwBDAErCCoIKwgMAQsBCwEsCCsILAgLAQoBCgEtCCwILQgKAQkBCQEuCC0ILggJAQgBCAEvCC4ILwgIAQcBBwEwCC8IMAgHAQYBBgExCDAIMQgGAQUBBQEyCDEIMggFAQQBBAEzCDIIMwgEAQMBAwE0CDMINAgDAQIBAgE1CDQINQgCAQEBAQE2CDUINggBAQABAAE3CDYINwgAAf8A/wA4CDcIOAj/AP4A/gA5CDgIOQj+AP0A/QA6CDkIOgj9APwA/AA7CDoIOwj8APsA+wA8CDsIPAj7APoA+gA9CDwIPQj6APkA+QA+CD0IPgj5APgA+AA/CD4IPwj4APcA9wBACD8IQAj3APYA9gBBCEAIQQj2APUA9QBCCEEIQgj1APQA9ADzB0IITwFyClABTgFzCk8BdQpNAUwBTAFLAXYKTgFNAXQKSgF3CksBTwFzCnIKcgpxClABdgp1CkwBdApNAXUKdApzCk4Bdwp2CksBSgF4CncKSAFHAXkKSQFIAXgKfApFAUQBewpGAUUBRgF7CkcBQwF9CkQBeQp4CkgBegp5CkcBewpFAXwKfQp8CkQBegpHAXsKfQpDAX4KSQF4CkoBXAF/CkMBWwGAClwBggpaAVkBWQFYAYMKWwFaAYEKVwGEClgBXAGACn8Kfwp+CkMBgwqCClkBgQpaAYIKgQqAClsBhAqDClgBVwGFCoQKVQFUAYYKVgFVAYUKiQpSAVEBiApTAVIBUwGIClQBUAGKClEBhgqFClUBhwqGClQBiApSAYkKigqJClEBhwpUAYgKigpQAXEKVgGFClcBQwheAV0BXQFECEMIRAhdAWQBZAFFCEQIRQhkAWMBYwFGCEUIRghjAWIBYgFHCEYIRwhiAWEBYQFICEcISAhhAWABYAFJCEgISQhgAV8BXwFKCEkISghfAV4BXgFDCEoISwhmAWUBZQFMCEsITAhlAY8BjwFNCEwITQiPAY4BjgFOCE0ITgiOAY0BjQFPCE4ITwiNAYwBjAFQCE8IUAiMAYsBiwFRCFAIUQiLAYoBigFSCFEIUgiKAYkBiQFTCFIIUwiJAYgBiAFUCFMIVAiIAYcBhwFVCFQIVQiHAYYBhgFWCFUIVgiGAYUBhQFXCFYIVwiFAYQBhAFYCFcIWAiEAYMBgwFZCFgIWQiDAYIBggFaCFkIWgiCAYEBgQFbCFoIWwiBAYABgAFcCFsIXAiAAX8BfwFdCFwIXQh/AX4BfgFeCF0IXgh+AX0BfQFfCF4IXwh9AXwBfAFgCF8IYAh8AXsBewFhCGAIYQh7AXoBegFiCGEIYgh6AXkBeQFjCGIIYwh5AXgBeAFkCGMIZAh4AXcBdwFlCGQIZQh3AXYBdgFmCGUIZgh2AXUBdQFnCGYIZwh1AXQBdAFoCGcIaAh0AXMBcwFpCGgIaQhzAXIBcgFqCGkIaghyAXEBcQFrCGoIawhxAXABcAFsCGsIbAhwAW8BbwFtCGwIbQhvAW4BbgFuCG0IbghuAW0BbQFvCG4IbwhtAWwBbAFwCG8IcAhsAWsBawFxCHAIcQhrAWoBagFyCHEIcghqAWkBaQFzCHIIcwhpAWgBaAF0CHMIdAhoAWcBZwF1CHQIdQhnAWYBZgFLCHUIdgiRAZABkAF3CHYIdwiQAZcBlwF4CHcIeAiXAZYBlgF5CHgIeQiWAZUBlQF6CHkIegiVAZQBlAF7CHoIewiUAZMBkwF8CHsIfAiTAZIBkgF9CHwIfQiSAZEBkQF2CH0IfgiZAZgBmAF/CH4IfwiYAasBqwGACH8IgAirAaoBqgGBCIAIgQiqAakBqQGCCIEIggipAagBqAGDCIIIgwioAacBpwGECIMIhAinAaYBpgGFCIQIhQimAaUBpQGGCIUIhgilAaQBpAGHCIYIhwikAaMBowGICIcIiAijAaIBogGJCIgIiQiiAaEBoQGKCIkIigihAaABoAGLCIoIiwigAZ8BnwGMCIsIjAifAZ4BngGNCIwIjQieAZ0BnQGOCI0IjgidAZwBnAGPCI4IjwicAZsBmwGQCI8IkAibAZoBmgGRCJAIkQiaAZkBmQF+CJEIkgiuAZMIkwiuAa0BrQGsAZQIrQGUCJMIlAisAbABsAGVCJQIlQiwAa8BrwGWCJUIlgivAa4BrgGSCJYIlwizAZgImAizAbIBsgGxAZkIsgGZCJgImQixAbwBvAGaCJkImgi8AbsBuwGbCJoImwi7AboBugGcCJsInAi6AbkBuQGdCJwInQi5AbgBuAGeCJ0Ingi4AbcBtwGfCJ4Inwi3AbYBtgGgCJ8IoAi2AbUBtQGhCKAIoQi1AbQBtAGiCKEIogi0AbMBswGXCKIIowi+Ab0BvQGkCKMIpAi9AcABwAGlCKQIpQjAAb8BvwGmCKUIpgi/Ab4BvgGjCKYIpwjCAcEBwQGoCKcIqAjBAcgByAGpCKgIqQjIAccBxwGqCKkIqgjHAcYBxgGrCKoIqwjGAcUBxQGsCKsIrAjFAcQBxAGtCKwIrQjEAcMBwwGuCK0IrgjDAcIBwgGnCK4IrwjKAckByQGwCK8IsAjJAdIB0gGxCLAIsQjSAdEB0QGyCLEIsgjRAdAB0AGzCLIIswjQAc8BzwG0CLMItAjPAc4BzgG1CLQItQjOAc0BzQG2CLUItgjNAcwBzAG3CLYItwjMAcsBywG4CLcIuAjLAcoBygGvCLgIuQjUAdMB0wG6CLkIugjTAdYB1gG7CLoIuwjWAdUB1QG8CLsIvAjVAdQB1AG5CLwIvQjYAdcB1wG+CL0IvgjXAd4B3gG/CL4IvwjeAd0B3QHACL8IwAjdAdwB3AHBCMAIwQjcAdsB2wHCCMEIwgjbAdoB2gHDCMIIwwjaAdkB2QHECMMIxAjZAdgB2AG9CMQIxQjgAd8B3wHGCMUIxgjfAeMB4wHHCMYIxwjjAeIB4gHICMcIyAjiAckIyQjiAeEB4QHgAcUI4QHFCMkIygjmAcsIywjmAeUB5QHkAcwI5QHMCMsIzAjkAegB6AHNCMwIzQjoAecB5wHOCM0IzgjnAeYB5gHKCM4IzwjrAdAI0AjrAeoB6gHpAdEI6gHRCNAI0QjpAe0B7QHSCNEI0gjtAewB7AHTCNII0wjsAesB6wHPCNMI1AjvAe4B7gHVCNQI1QjuAfUB9QHWCNUI1gj1AfQB9AHXCNYI1wj0AfMB8wHYCNcI2AjzAfIB8gHZCNgI2QjyAfEB8QHaCNkI2gjxAfAB8AHbCNoI2wjwAe8B7wHUCNsI3Aj3AfYB9gHdCNwI3Qj2Af0B/QHeCN0I3gj9AfwB/AHfCN4I3wj8AfsB+wHgCN8I4Aj7AfoB+gHhCOAI4Qj6AfkB+QHiCOEI4gj5AfgB+AHjCOII4wj4AfcB9wHcCOMI5Aj/Af4B/gHlCOQI5Qj+AQUCBQLmCOUI5ggFAgQCBALnCOYI5wgEAgMCAwLoCOcI6AgDAgICAgLpCOgI6QgCAgECAQLqCOkI6ggBAgACAALrCOoI6wgAAv8B/wHkCOsI7AgHAgYCBgLtCOwI7QgGAg0CDQLuCO0I7ggNAgwCDALvCO4I7wgMAgsCCwLwCO8I8AgLAgoCCgLxCPAI8QgKAgkCCQLyCPEI8ggJAggCCALzCPII8wgIAgcCBwLsCPMI9AgPAg4CDgL1CPQI9QgOAhICEgL2CPUI9ggSAhECEQL3CPYI9wgRAvgI+AgRAhACEAIPAvQIEAL0CPgI+QgVAvoI+ggVAhQCFAITAvsIFAL7CPoI+wgTAhYCFgL8CPsI/AgWAhUCFQL5CPwI/gj9CFwCXwRcAv0IYwL+CFwC/ghjAmICYgL/CP4I/whiAmECYQIACf8IAAlhAmACYAIBCQAJAQlgAl8CXwICCQEJAglfAl4CXgIDCQIJBAkDCV0CXgJdAgMJYAQECV0CBAlgBF8EXwT9CAQJBQmXAwYJBgmXA5YDlgOVAwcJlgMHCQYJBwmVA58DnwMICQcJCAmfA54DngMJCQgJCQmeAwoJCgmeA50DnQOcAwsJnQMLCQoJCwmcA5sDmwMMCQsJDAmbA5oDmgMNCQwJDQmaA5kDmQMOCQ0JDgmZA5gDmAMPCQ4JDwmYA5cDlwMFCQ8JEAmiAxEJEQmiA6EDoQOgAxIJoQMSCREJEgmgA6kDqQMTCRIJEwmpA6gDqAMUCRMJFAmoA6cDpwMVCRQJFQmnA6YDpgMWCRUJFgmmA6UDpQMXCRYJFwmlA6QDpAMYCRcJGAmkA6MDowMZCRgJGQmjA6IDogMQCRkJGgmrA6oDqgMbCRoJGwmqA7EDsQMcCRsJHAmxA7ADsAMdCRwJHQmwA68DrwMeCR0JHgmvA64DrgMfCR4JHwmuA60DrQMgCR8JIAmtA6wDrAMhCSAJIQmsA6sDqwMaCSEJIgmzA7IDsgMjCSIJIwmyA7kDuQMkCSMJJAm5A7gDuAMlCSQJJQm4A7cDtwMmCSUJJgm3A7YDtgMnCSYJJwm2A7UDtQMoCScJKAm1A7QDtAMpCSgJKQm0A7MDswMiCSkJKgm7A7oDugMrCSoJKwm6A8EDwQMsCSsJLAnBA8ADwAMtCSwJLQnAA78DvwMuCS0JLgm/A74DvgMvCS4JLwm+A70DvQMwCS8JMAm9A7wDvAMxCTAJMQm8A7sDuwMqCTEJMgnEAzMJMwnEA8MDwwPCAzQJwwM0CTMJNAnCA8YDxgM1CTQJNQnGA8UDxQM2CTUJNgnFA8QDxAMyCTYJNwnJAzgJOAnJA8gDyAPHAzkJyAM5CTgJOQnHA88DzwM6CTkJOgnPA84DzgM7CToJOwnOA80DzQM8CTsJPAnNA8wDzAM9CTwJPQnMA8sDywM+CT0JPgnLA8oDygM/CT4JPwnKA8kDyQM3CT8JQAnSA0EJQQnSA9ED0QPQA0IJ0QNCCUEJQgnQA9UD1QNDCUIJQwnVA9QD1ANECUMJRAnUA9MD0wNFCUQJRQnTA9ID0gNACUUJRgnXA9YD1gNHCUYJRwnWA90D3QNICUcJSAndA9wD3ANJCUgJSQncA9sD2wNKCUkJSgnbA9oD2gNLCUoJSwnaA9kD2QNMCUsJTAnZA9gD2ANNCUwJTQnYA9cD1wNGCU0JTgnfA94D3gNPCU4JTwneA+UD5QNQCU8JUAnlA+QD5ANRCVAJUQnkA+MD4wNSCVEJUgnjA+ID4gNTCVIJUwniA+ED4QNUCVMJVAnhA+AD4ANVCVQJVQngA98D3wNOCVUJVgnnA+YD5gNXCVYJVwnmA+0D7QNYCVcJWAntA+wD7ANZCVgJWQnsA+sD6wNaCVkJWgnrA+oD6gNbCVoJWwnqA+kD6QNcCVsJXAnpA+gD6ANdCVwJXQnoA+cD5wNWCV0JXgnvA+4D7gNfCV4JXwnuA/ID8gNgCV8JYAnyA2EJYQnyA/ED8QPwA2IJ8QNiCWEJYgnwA+8D7wNeCWIJYwn0A/MD8wNkCWMJZAnzA/oD+gNlCWQJZQn6A/kD+QNmCWUJZgn5A/gD+ANnCWYJZwn4A/cD9wNoCWcJaAn3A/YD9gNpCWgJaQn2A/UD9QNqCWkJagn1A/QD9ANjCWoJawn8A/sD+wNsCWsJbAn7A20JbQn7A/4D/gP9A24J/gNuCW0Jbgn9A/wD/ANrCW4JbwkABP8D/wNwCW8JcAn/AwYEBgRxCXAJcQkGBAUEBQRyCXEJcgkFBAQEBARzCXIJcwkEBAMEAwR0CXMJdAkDBAIEAgR1CXQJdQkCBAEEAQR2CXUJdgkBBAAEAARvCXYJdwkIBAcEBwR4CXcJeAkHBA4EDgR5CXgJeQkOBA0EDQR6CXkJegkNBAwEDAR7CXoJewkMBAsECwR8CXsJfAkLBAoECgR9CXwJfQkKBAkECQR+CX0JfgkJBAgECAR3CX4JfwkQBA8EDwSACX8JDwSBCYAJFwSBCQ8EFgSCCRcEgQkXBIIJggkWBBUEFQSDCYIJgwkVBBQEFASECYMJhAkUBBMEEwSFCYQJhQkTBBIEEgSGCYUJhgkSBBEEEQSHCYYJhwkRBBAEEAR/CYcJiAkZBBgEGASJCYgJiQkYBBwEHASKCYkJigkcBBsEGwSLCYoJGwSMCYsJGgSMCRsEGQSICRoEjAkaBIgJjQkeBB0EHQSOCY0JHQSPCY4JjwkdBCMEIwSQCY8JIgSRCZAJkQkiBCEEIwQiBJAJkQkhBCAEIASSCZEJkgkgBB8EHwSTCZIJkwkfBB4EHgSNCZMJlAklBCQEJASVCZQJlQkkBCwELASWCZUJlgksBCsEKwSXCZYJlwkrBCoEKgSYCZcJmAkqBCkEKQSZCZgJmQkpBCgEKASaCZkJmgkoBCcEJwSbCZoJJwScCZsJJgScCScEJQSUCSYEnAkmBJQJnQkuBC0ELQSeCZ0JLQSfCZ4JMQSfCS0EMASgCTEEnwkxBKAJoAkwBC8ELwShCaAJoQkvBC4ELgSdCaEJogkzBDIEMgSjCaIJowkyBDYENgSkCaMJpAk2BDUENQSlCaQJNQSmCaUJNASmCTUEMwSiCTQEpgk0BKIJpwk4BDcENwSoCacJqAk3BEEEQQSpCagJQQSqCakJQASqCUEEPwSrCUAEqglABKsJqwk/BD4EPgSsCasJrAk+BD0EPQStCawJrQk9BDwEPASuCa0Jrgk8BDsEOwSvCa4Jrwk7BDoEOgSwCa8JOgSxCbAJOQSxCToEOASnCTkEsQk5BKcJsglaAlkCWQKzCbIJtAmzCVgCWQJYArMJXgS0CVgCtAleBF0EXQS1CbQJtQldBFwEXAS2CbUJtglcBFsEWwS3CbYJtwlbBFoEWgS4CbcJuAlaBFkEWQS5CbgJVwK6CVgEuQlYBLoJuQlZBFgEWwKyCboJsglbAloCVwJbAroJuwkYAhcCFwK8CbsJFwK9CbwJGwK9CRcCGgK+CRsCvQkbAr4JvgkaAhkCGQK/Cb4JvwkZAhgCGAK7Cb8JwAkdAhwCHALBCcAJHALCCcEJIALCCRwCHwLDCSACwgkgAsMJwwkfAh4CHgLECcMJxAkeAh0CHQLACcQJxQkiAiECIQLGCcUJxgkhAigCKALHCcYJxwkoAicCJwLICccJyAknAiYCJgLJCcgJyQkmAiUCJQLKCckJygklAiQCJALLCcoJJALMCcsJIwLMCSQCIgLFCSMCzAkjAsUJKwLOCc0JKgLOCSsCKQLPCSoCzgkqAs8JzwkpAjECMQLQCc8J0AkxAjACMALRCdAJ0QkwAi8CLwLSCdEJ0gkvAi4CLgLTCdIJ0wkuAi0CLQLUCdMJ1AktAiwCLALVCdQJ1QksAisCKwLNCdUJ1gkzAjICMgLXCdYJ1wkyAjwCPALYCdcJPALZCdgJOwLZCTwCOgLaCTsC2Qk7AtoJ2gk6AjkCOQLbCdoJ2wk5AjgCOALcCdsJ3Ak4AjcCNwLdCdwJ3Qk3AjYCNgLeCd0J3gk2AjUCNQLfCd4JNQLgCd8JNALgCTUCMwLWCTQC4Ak0AtYJVgLiCT0CVQLjCVYC5QlUAlMCVQJUAuQJ5glTAlICVgLjCeIJ4gnhCT0C5gnlCVMC5AlUAuUJ5AnjCVUC5wnmCVICUgJRAucJUALoCVECTwLpCVAC6wlOAk0CTwJOAuoJ7AlNAkwCTwLqCekJ6QnoCVAC7QnsCUwC6wlNAuwJ6wnqCU4CSwLtCUwCUQLoCecJTATuCUsCSwTvCUwE8QlKBEkESwRKBPAJ8glJBEgETATvCe4J7gntCUsC8gnxCUkE8AlKBPEJ8AnvCUsE8wnyCUgESARHBPMJRgT0CUcERQT1CUYERQREBPYJRARDBPcJRQT2CfUJ9Qn0CUYEQgT4CfcJQgQ9AvgJPQLhCfgJ9wn2CUQE9wlDBEIERwT0CfMJiwo+AowKjApXBI0KjwqOClUEVgSOCo0KkAqPClQEVwRWBI0KjAo+AlcEUgSRClMEkApUBFMEVASPClUEjgpWBFUEkApTBJEKkgpRBJMKkwpQBJQKlgqVCk4ETwSVCpQKlwqWCk0EUQRQBJMKkgpSBFEElgpOBE0ETgSVCk8ElApQBE8ElwpNBEoCkQpSBJIKlwpKApgKmApJApkKmwqaCkcCSAKaCpkKnAqbCkYCSQJIApkKmApKAkkCRAKdCkUCnApGAkUCRgKbCkcCmgpIAkcCnApFAp0KngpDAp8KnwpCAqAKogqhCkACQQKhCqAKiwqiCj8CQwJCAp8KngpEAkMCogpAAj8CQAKhCkECoApCAkECiwo/Aj4CnQpEAp4KPQviBOEEPAs9C+EEMwvhBOAE4QQzCzQLNQvhBDQLOws8C+EE4QQ5CzoLOAs5C+EENQs2C+EENwvhBDYLOAvhBDcL4QQ6CzsL4ATfBDMLMwsjADQLNws2CyAAHwA3CyAAIgA1CzQLIQA2CzULJADfBCUAJAAzC98EIQA1CyIAJAAjADMLIwAiADQLIQAgADYLHwA4CzcLOQseADoLOgsdADsL4wTiBD0LHAA8CzsLPAsbAD0L4wQ9CxoAHwAeADkLHgAdADoLHQAcADsLHAAbADwLPQsbABoAGgAZAOMEOAsfADkLQQtCC/UEQgtDC/UE9QRDC0QLRQtGC/UE9QREC0ULQQv1BEALPgs/C/UE9AQ+C/UE9QRHC0gLSAv2BPUERwv1BEYLPwtAC/UE9ATzBD4LPgvcAj8LQQtAC9oC2AJCC9kC2wJACz8LQgtBC9kC3QLzBN4C3QI+C/ME2wI/C9wC3QLcAj4LQAvbAtoC2gLZAkEL2AJDC0ILRAvXAkULRQvWAkYL9wT2BEgL1QJHC0YLRwvUAkgL9wRIC9MC2ALXAkQL1wLWAkUL1gLVAkYL1QLUAkcLSAvUAtMC0wLSAvcEQwvYAkQLlQL6CZYClAL7CZUC/QmTApIClAKTAvwJ/gmSApEClQL7CfoJ+gn5CZYCkwL9CfwJ/An7CZQCkgL+Cf0JkQL/Cf4JjwIACpACjgIBCo8CjAIDCo0CjQICCo4CiwIECowCjwIBCgAKAAr/CZACjQIDCgIKAgoBCo4CjAIECgMKkAL/CZECBAqLAooCigIFCgQKBQqKAokCiQIGCgUKBgqJAogCiAIHCgYKBwqIAocChwIICgcKCAqHAoYChgIJCggKCQqGAoUChQIKCgkKCgqFAoQChAILCgoKCwqEAoMCgwIMCgsKDAqDAoICggINCgwKDQqCAoECgQIOCg0KDgqBAoACgAIPCg4KDwqAAhAKEAqAAn8CfwJ+AhEKfwIRChAKEQp+An0CfQISChEKEwoSCnwCfQJ8AhIKfwQTCnwCEwp/BH4EfgQUChMKFAp+BH0EfQQVChQKFQp9BHwEfAQWChUKFgp8BHsEewQXChYKFwp7BHoEegQYChcKGAp6BBkKGQp6BHkEeQR4BBoKeQQaChkKGgp4BHcEdwQbChoKGwp3BHYEdgQcChsKHAp2BHUEdQQdChwKHQp1BHQEdAQeCh0KHwp0BHMEcwRyBCAKcQQhCnIEHgp0BB8KcgQhCiAKIAofCnMEIQpxBCIKcQRwBCIKIwpwBG8EbwRuBCQKbQQlCm4EIwpvBCQKbQQmCiUKJQokCm4EJgptBGwEcAQjCiIKJgpsBGsEawQnCiYKJwprBCgKKAprBGoEagRpBCkKagQpCigKKQppBGgEaAQqCikKKgpoBGcEZwQrCioKKwpnBGYEZgQsCisKLApmBC0KLQpmBGUEZQRkBC4KZQQuCi0KLgpkBGMEYwQvCi4KMApjBGIEYgRhBDEKZAIyCmEELwpjBDAKMQowCmIEMgoxCmEEZAIzCjIKNAqaApkCNQqZApgCNgqYApcCMwqaAjQKNQo0CpkCNgo1CpgCmgIzCmQCNgqXApYClgL5CTYKpAqjCmkCaAKlCqQKpQpnAqYKaAKkCmkCZwJmAqYKpQpoAmcCZQKnCmYCpwqmCmYCqQqoCpQEkwSqCqkKqgqSBKsKlASoCmUCkwSSBKoKqQqUBJMEkQSrCpIEpwplAqgKqwqRBJAEkASsCqsKrAqQBK0KrQqPBK4KsAqvCo0EjgSvCq4KsQqwCowEjwSOBK4KrQqQBI8EigSyCosEsQqMBIsEjASwCo0ErwqOBI0EsQqLBLIKswqJBLQKtAqIBLUKtwq2CoYEhwS2CrUKuAq3CoUEiQSIBLQKswqKBIkEhQS3CoYEhgS2CocEtQqIBIcEhQSEBLgKsgqKBLMKuAqEBIMEgwS5CrgKugq5CoMEggS7CroKuwqBBLwKggS6CoMEgQSABLwKuwqCBIEEewK9CoAEvQq8CoAEvwq+CnoCeQLACr8KwAp4AsEKegK+CnsCegJ5Ar8KwAp5AngCeAJ3AsEKvQp7Ar4KwQp3AnYCdgLCCsEKwgp2AsMKwwp1AsQKxgrFCnMCdALFCsQKxwrGCnICdQJ0AsQKwwp2AnUCcALICnECxwpyAnECcgLGCnMCxQp0AnMCxwpxAsgKyQpvAsoKygpuAssKzQrMCmwCbQLMCssKzgrNCmsCbwJuAsoKyQpwAm8CzgprAmoCbALMCm0CywpuAm0CbAJrAs0KyApwAskKzgpqAmkCaQKjCs4KNwqgBJ8EnwQ4CjcKOAqfBJ4EngQ5CjgKOQqeBJ0EnQQ6CjkKOgqdBJwEnAQ7CjoKOwqcBJsEmwQ8CjsKPAqbBJoEmgQ9CjwKPQqaBJkEmQQ+Cj0KPgqZBJgEmAQ/Cj4KPwqYBJcElwRACj8KQQqXBJYElgSVBEIKmwJDCpUEQAqXBEEKQgpBCpYEQwpCCpUEmwJECkMKRQrJAsgCRgrIAscCRwrHAsYCRArJAkUKRgpFCsgCRwpGCscCyQJECpsCRwrGAsUCxQJICkcKSArFAkkKSQrFAsQCxALDAkoKxAJKCkkKSgrDAsICwgJLCkoKSwrCAsECwQJMCksKTArBAsACwAJNCkwKTQrAAr8CvwJOCk0KTgq/Ak8KTwq/Ar4CvgK9AlAKvgJQCk8KUAq9ArwCvAJRClAKUQq8ArsCuwJSClEKUwq7AroCVAq6ArkCuwJTClIKUwq6AlQKuQJVClQKVgq4ArcCVwq3ArYCuAJWClUKVgq3AlcKuAJVCrkCVwq2ArUCtQJYClcKtQK0AlgKWQpYCrQCtAKzAlkKswK4BFoKtwRaCrgEswJaClkKWgq3BLYEtgRbCloKWwq2BFwKXAq2BLUEtQS0BF0KtQRdClwKXQq0BLMEswReCl0KXgqzBF8KXwqzBLIEsQRgCl8KsQRfCrIEYAqxBLAEsARhCmAKYQqwBK8ErwRiCmEKYgqvBK4ErgRjCmIKYwquBGQKZAquBK0ErARlCmQKrARkCq0EZQqsBKsEqwRmCmUKZwqrBKoEaQqpBKgEqgSpBGgKqASnBGoKZgqrBGcKqQRpCmgKaApnCqoEaQqoBGoKpwRrCmoKbAqmBKUEbgqkBKMEpQSkBG0KowSiBG8KawqmBGwKpARuCm0KbQpsCqUEbgqjBG8KpgRrCqcEbwqiBKEEoQRwCm8KcAqhBKAEoAQ3CnAK0ArPCqACnwLRCtAK0QqeAtIKnwLQCqACngKdAtIK0QqfAp4CnALTCp0C0wrSCp0C1QrUCs0EzATWCtUK1grLBNcKzQTUCpwCzATLBNYK1QrNBMwEygTXCssE0wqcAtQK1wrKBMkEyQTYCtcK2ArJBNkK2QrIBNoK3ArbCsYExwTbCtoK3QrcCsUEyATHBNoK2QrJBMgEwwTeCsQE3QrFBMQExQTcCsYE2wrHBMYE3QrEBN4K3wrCBOAK4ArBBOEK4wriCr8EwATiCuEK5ArjCr4EwgTBBOAK3wrDBMIEvgTjCr8EvwTiCsAE4QrBBMAEvgS9BOQK3grDBN8K5Aq9BLwEvATlCuQK5grlCrwEuwTnCuYK5wq6BOgKuwTmCrwEugS5BOgK5wq7BLoEsgLpCrkE6QroCrkE6wrqCrECsALsCusK7AqvAu0KsQLqCrICsQKwAusK7AqwAq8CrwKuAu0K6QqyAuoK7QquAq0CrQLuCu0K7gqtAu8K7wqsAvAK8grxCqoCqwLxCvAK8wryCqkCrAKrAvAK7wqtAqwCpwL0CqgC8wqpAqgCqQLyCqoC8QqrAqoC8wqoAvQK9QqmAvYK9gqlAvcK+Qr4CqMCpAL4CvcK+gr5CqICpgKlAvYK9QqnAqYC+gqiAqECowL4CqQC9wqlAqQCowKiAvkK9AqnAvUK+gqhAqACoALPCvoKUAtNC08LTAtSC0sLSQtSC04LUgtKC0sLTgtPC1ELTAtPC1ILUQtPC00LSQtKC1ILTAtQC08LUgtPC04LTgtVC0kLTgtNC1QLVAtQC0wLSQtVC1MLUAtUC00LVAtVC04LTAtVC1QLSwtTC1ULTAtLC1ULWwtLC0oLVwtZC1sLVwtYC1kLWgtXC1sLSgtJC1oLWgtbC0oLVwtaC1YLSwtbC1kLXwtJC1MLXAtdC18LXAtWC10LXgtcC18LUwtLC14LXgtfC1MLXAteC1gLSQtfC10LVwtWC2QLZQthC2QLZQtkC2ILYQtlC2ALZQtiC2ALYgtkC1YLYQtjC2QLVwtkC2MLWAtXC2MLZwtWC1wLYAtiC2YLYAtmC2ELYQtnC1gLYgtnC2YLYgtWC2cLWAtnC1wLZgtnC2ELaAtuC20LbwtrC2wLaQtuC2gLbwtuC2kLagtrC28LbQtvC2wLagtvC2kLbwttC24LaAttC3ELcgtoC3ELcwtxC20LbAtwC3MLaQtyC3ELcwtpC3ELaQtzC2oLcwtwC2oLbAtzC20LeAt5C3ULdwt0C3ULdQt5C3cLdgt4C3ULeAtrC3kLawt4C2wLeQtqC3cLagt5C2sLfAt9C3oLewt2C3oLegt9C3sLdAt8C3oLfAtwC30LcAt8C2oLfQtsC3sLbAt9C3ALgwuCC34LdQt0C4ELgguAC3YLfgt/C4MLgQuCC3ULfwuAC4MLfguCC4ELgwuAC4ILdgt1C4ILegt2C4QLhguFC4ALfguFC4YLhQt+C3QLhAuFC3oLgAt/C4YLgAuFC4QLdAt6C4ULfwt+C4YLhwuIC40LjQuIC4kLiQuKC4sLjAuNC4sLiwuNC4kLkAuRC48LkwuRC5ILlAuOC48LkwuPC5ELjwuTC5QLhwuOC5QLlAuIC4cLiAuUC5MLkwuJC4gLiQuTC4oLiguTC5ILkguRC4sLkguLC4oLiwuRC5ALkAuMC4sLjAuQC48LjwuNC4wLjQuPC44LjguHC40LlQuWC5sLmwuWC5cLlwuYC5kLmgubC5kLmQubC5cLngufC50LoQufC6ALogucC50LoQudC58LnQuhC6ILlQucC6ILoguWC5ULlguiC6ELoQuXC5YLlwuhC5gLmAuhC6ALoAufC5kLoAuZC5gLmQufC54LnguaC5kLmgueC50LnQubC5oLmwudC5wLnAuVC5sLowukC6kLqQukC6ULpQumC6cLqAupC6cLpwupC6ULrAutC6sLrwutC64LsAuqC6sLrwurC60LqwuvC7ALowuqC7ALsAukC6MLpAuwC68LrwulC6QLpQuvC6YLpguvC64LrgutC6cLrgunC6YLpwutC6wLrAuoC6cLqAusC6sLqwupC6gLqQurC6oLqgujC6kLsQuyC7cLtwuyC7MLswu0C7ULtgu3C7ULtQu3C7MLugu7C7kLvQu7C7wLvgu4C7kLvQu5C7sLuQu9C74LsQu4C74LvguyC7ELsgu+C70LvQuzC7ILswu9C7QLtAu9C7wLvAu7C7ULvAu1C7QLtQu7C7oLugu2C7ULtgu6C7kLuQu3C7YLtwu5C7gLuAuxC7cLvwvAC8ULxQvAC8ELwQvCC8MLxAvFC8MLwwvFC8ELyAvJC8cLywvJC8oLzAvGC8cLywvHC8kLxwvLC8wLvwvGC8wLzAvAC78LwAvMC8sLywvBC8ALwQvLC8ILwgvLC8oLygvJC8MLygvDC8ILwwvJC8gLyAvEC8MLxAvIC8cLxwvFC8QLxQvHC8YLxgu/C8ULzQvOC9ML0wvOC88LzwvQC9EL0gvTC9EL0QvTC88L1gvXC9UL2QvXC9gL2gvUC9UL2QvVC9cL1QvZC9oLzQvUC9oL2gvOC80LzgvaC9kL2QvPC84LzwvZC9AL0AvZC9gL2AvXC9EL2AvRC9AL0QvXC9YL1gvSC9EL0gvWC9UL1QvTC9IL0wvVC9QL1AvNC9ML6gvuC+8L7gvrC+0L8AvpC+8L8wv0C+UL5gvyC/ML8QvyC+cL8QvoC/AL5Av0C/UL6QvqC+8L6wvsC+0L6gvrC+4L5AvlC/QL5wvoC/EL5gvnC/IL5QvmC/ML6QvwC+gL9Qv2C+QL4wv2C/cL4gv3C/gL+QvhC/gL3wv6C/sL/Av9C90L/AveC/sL4Av5C/oL3Av9C/4L4gvjC/cL4AvhC/kL4gv4C+EL3gvfC/sL3AvdC/0L2wvcC/4L3gv8C90L4Av6C98L9gvjC+QLDQwPDBAMDwwODP4LEQwMDBAMCAwUDBUMCgwSDBMMFAwJDBMMEQwSDAsMCAwVDBYMDAwNDBAMDgzbC/4LDQwODA8MCAwJDBQMCgwLDBIMCAwWDAcMCQwKDBMMDAwRDAsMFgwXDAcMBgwXDBgMBQwYDBkMGgwEDBkMAgwbDBwMHQweDAAMHQwBDBwMAwwaDBsM/wseDO0LBQwGDBgMAwwEDBoMBQwZDAQMAQwCDBwM/wsADB4M7Av/C+0LAQwdDAAMAwwbDAIMFwwGDAcMTQxiDOsLVgw8DCsMYww0DE0MKAxSDCcMIwwkDEAMPQxuDDUMVgxqDDYMRQzoC+cLPAwqDCsMRwzqC+kL5QvkC1wMQwxoDFsM5gvlC0MM5gtbDOcLQQxkDF0M6QvoC1UMVwxADCQMMQxKDHAM3QtaDN4LTAxNDDQMUAwwDHAM3wtYDOALPQwvDFAMUQw7DCkMaAxDDGcMVAwtDC4MKwwsDFYMLQxUDD4MZAw/DFIM4QvgC0kMPAxnDFEMNQxVDEUMKQwqDFEMWAxGDG0MOwxmDGUMJgxIDCUMQQzhC0kMSgwyDEwM4wviC10M5AvjC0IMYAxIDD8MLgwvDD0MWgw6DGkMJgw/DEgMLAwtDD4M4gvhC0EMXwzcC14M3gtGDN8LTgxTDB8MIQxxDCAMVAw9DDUMWgxGDN4LPgxqDFYMJAwlDFcMUgw/DCcMJgwnDD8MXAxDDOULQgxlDGYMZwwzDFEMKQw7DCgMUAw0DG8MHwxLDE4MTwxTDF4MIwxZDCIMRAxpDDoMQgxmDFwMYwxHDG8MQAxsDFkMIgxEDCEMRAwiDFkMRQznC1sMUgw7DGUMRQxqDGsMQgzjC10MOQxsDEYMRgxsDG0MRwzpC1UMRwxuDG8MPwxkDGAMSAxhDFcMWAxJDOALYAxhDEgMcQxEDE4MSgxMDHAMTQxMDDIMTAw0DFAMYgzsC+sL6wvqC2MMcQxODEsMOgxODEQM3AvbC08MTgw6DFMMLwwwDFAMPAxRDCoMUQwzDGYMOwxSDCgMUgw3DGQMXgxTDDoMTwwfDFMMPQxUDC4MVAw1DGsMRQxVDOgLVQw1DG4MPgxWDCwMVgw2DGgMSAxXDCUMQAxXDDgMRgxYDN8LSQxYDDgMQAxZDCMMWQw5DGkMWgzdC18MRgxaDDkMQwxbDOYLWww2DGoMQgxcDOQLXAwzDGcMQQxdDOILXQw3DGUMXwxeDDoMTwxeDNwLWgxfDDoM3AtfDN0LQQxJDGAMYQxJDDgMSQxhDGAMVwxhDDgMTQwyDGIM6wtjDE0MRwxjDOoLXQxkDDcMYAxkDEEMXQxlDEIMUgxlDDcMUQxmDDsMXAxmDDMMaAxnDDwMXAxnDEMMVgxoDDwMaAw2DFsMWQxpDEQMWgxpDDkMawxqDD4MWwxqDEUMVAxrDD4MRQxrDDUMWQxsDDkMbQxADDgMQAxtDGwMWAxtDDgMbwxuDD0MVQxuDEcMUAxvDD0Mbww0DGMMUAxwDEwMMQxwDDAMIAxxDEsMRAxxDCEMmgyvDA4MoQyMDIQMsAyDDJoMAAynDAEMowyLDHwMjAy7DIQMDAwLDKIMCQwIDJIMlgwNDAwMlAwLDAoMCAwHDKkMkgy1DKgMeQyfDHgMCQyoDAoMkAyxDKoMhQyjDLcMpAyPDHUMIAxLDL0MdwyODJcMmQyaDIMMnQyBDL0MnAygDKsMjAyADJ0MdAx1DI8MtQySDLQMoQx+DH8MfAx9DKMMfgyhDI0MBAwDDJgMhAyiDJQMiwy0DJ4MngyKDHoMegx7DJ4MpQyVDLoMigyzDLIMdwyXDHYMkAwEDJgMiwx7DHwMBgwFDKoMBwwGDJEMrQyXDI4MSwwfDJkMmwygDDIMBQwEDJAMfwyADIwMfQx+DI0MrAz/C6sMAQyVDAIMiQy2DKcMAgylDAMMcgy+DDEMpwyVDAEMtAyCDJ4MdQx2DKQMnwyODHgMdwx4DI4MkQyyDLMMkQwGDKoMqQySDAgMegyKDHkMnQyDDLwMMgxKDJsMkQyzDKkMdAymDHMMkwy2DIkMsAyWDLwMjQy3DKMMjwy5DKYMcwyTDHIMkwxzDKYMlAwKDKgMnwyKDLIMlAy3DLgMsQyODJ8MiAy5DJUMlQy5DLoMlgwMDKIMlgy7DLwMjgyxDK0MlwyuDKQMpQyYDAMMrQyuDJcMvgyTDJsMSwyZDL0MmgyZDB8MmQyDDJ0MrwzbCw4MDgwNDLAMvgybDEoMiQybDJMM/wvsC5wMmwyJDKAMgAyBDJ0MiwyeDHsMngyCDLMMigyfDHkMnwyGDLEMqwygDIkMnAwyDKAMjAyhDH8MoQyEDLgMlAyiDAsMogyEDLsMjQyjDH0MowyFDLUMlwykDHYMjwykDIcMlQylDAIMmAylDIcMjwymDHQMpgyIDLYMpwwADKwMlQynDIgMkgyoDAkMqAyFDLcMkQypDAcMqQyCDLQMkAyqDAUMqgyGDLIMrAyrDIkMnAyrDP8LpwysDIkM/wusDAAMkAyYDK0MrgyYDIcMmAyuDK0MpAyuDIcMmgwfDK8MDgywDJoMlgywDA0MqgyxDIYMrQyxDJAMqgyyDJEMnwyyDIYMngyzDIoMqQyzDIIMtQy0DIsMqQy0DJIMowy1DIsMtQyFDKgMpgy2DJMMpwy2DIgMuAy3DI0MqAy3DJQMoQy4DI0MlAy4DIQMpgy5DIgMugyPDIcMjwy6DLkMpQy6DIcMvAy7DIwMogy7DJYMnQy8DIwMvAyDDLAMnQy9DJkMIAy9DIEMMQy+DEoMkwy+DHIM8AzaDC8M+wziDNcM5wwwDNoM+QzjDM0MLgzwDC8M2AzrDP4MLAzzDC0M0Qz8DOgMKwwqDPUM2Az+DPsM+gzZDN8M3AwsDCsM4Az7DPIM2wwuDC0M2gzSDOEMKAzfDCkM2gzhDPwM2gwwDC8MzAzNDOMM/AzRDOcMzgzPDOEM3gzkDNYM9QzcDCsM+QzNDM4MygzLDOwM9AzLDMwM7AzUDO8M3wzlDCkM0wz0DOMM8wzbDC0MyQzKDO8MJwwmDN0M7wzZDMkM2wzjDNIM9gwoDCcM8wzcDNMM9gzdDNUMMAzmDDEM8AzbDNIMJQz3DCYMJAwjDPIMIgzgDCMM8QzFDMYM+AzDDMQMIQwgDOkM6gzpDL8M2Qz6DO4M2AwiDCEM5AzeDNcM9wzeDNYMJQwkDN4MyQzZDMgM6gzrDNgMxgzHDO0MxQzxDOQMIgzYDOAM7gztDMcMKgwpDOUM+AziDMMM5AzEDMUM4gz+DMIMwQzrDP0M7AzcDNQM4wzbDNMM1gzxDP8M0gz5DOEMwgzDDOIMyAzuDMcM8gzeDCQM1AzlDNkM9gzfDCgM9wzdDCYM+AzkDNcM2QzlDN8M9QzlDNQMMAznDOYM0QzmDOcM/AzPDOgMzwzQDOgMwQz9DMAM6QzqDCEMIQzqDNgMvwzrDOoMwQzCDP4M9AzsDMsM3AzsDNMM/wztDNUM7Qz/DPEM2QzuDMgM7QzuDNUM7AzvDMoM2QzvDNQM2wzwDC4M2gzwDNIM7QzxDMYM5AzxDNYM4AzyDCMM3gzyDNcM3AzzDCwM2wzzDNMM4wz0DMwM7Az0DNMM5Qz1DCoM3Az1DNQM3Qz2DCcM3wz2DNUM3gz3DCUM3Qz3DNYM5Az4DMQM4gz4DNcM4Qz5DM4M4wz5DNIM3wzVDPoM7gz6DNUM8gz7DNcM2Az7DOAM2gz8DOcMzwz8DOEM6wy/DP0M/gziDPsMwQz+DOsM1QzdDP8M1gz/DN0MIw2BDBcNdgx1DBwNgAx/DCsNJw0IDQkNMw0CDQMNFw2ADCsNfgx9DC4NGg0iDXwMLg0YDX4MDQ0ODR4Newx6DDANGg17DDANCw0MDSANewwaDXwMMQ0ZDXkMfgwYDX8MgQwjDekMvwwjDTcNcwwdDXQMHg03DRcNgQyADBcNJw0RDSkNIA0YDRANDA0NDTQNCw0vDQoNIA0QDS8NEw0sDTsNMg0bDXcMLw0WDQoNFg0QDSINFg0JDQoNOg0RDScNBw0IDSkNEg0qDTUNeQx4DDENegx5DBkNdwx2DDINeAx3DBsNBg0HDSoNGw0SDTENdQx0DC0NLA0EDQUNcwwVDR0NJQ0mDRUNcgwxDOYMJQ3mDNEMfQx8DCINFQ1zDHIMDw00DR4NHA0TDTINIQ0cDRQNKg0oDQYNBg0oDQUNBA0sDSENvww3DSQNHQ02DS0NBw0pDSoNFQ05DTYNMw0fDQINIQ0DDQQNHw05DQENAA0mDTgNNA0gDQwNFQ0mDTkNKw0YDQ8NNg0fDRQNAQ0CDR8NFw0PDR4NGA0gDQ8NEQ0wDRkNHA0hDRMNLQ0cDXUMMw0hDRQNFg0iDRoNLg0iDRAN6QwjDb8M6QwgDIEMNw0ODSQNDg3ADCQNAA04DdAM5gwlDXIMcgwlDRUN0QwmDSUNAA0BDTkNCQ0WDScNOg0nDRYNOw0oDRINKA07DSwNJw0pDQgNEQ0ZDTUNNQ0qDSkNKg0SDSgNGA0rDX8MFw0rDQ8NKA0sDQUNIQ0sDRMNHQ0tDXQMHA0tDRQNIg0uDX0MGA0uDRANIA0vDQsNFg0vDRANGQ0wDXoMGg0wDRENGw0xDXgMGQ0xDRINHA0yDXYMGw0yDRMNIQ0zDQMNHw0zDRQNHg00DQ0NIA00DQ8NEQ01DSkNEg01DRkNLQ02DRQNFQ02DR0NFw03DSMNDg03DR4NJg3RDDgNOQ0fDTYNAA05DSYNFg0aDToNEQ06DRoNEg0bDTsNEw07DRsNTw1eDc8MWg3BDGANXQ3PDF4NpQ2mDT4NzgxsDWkNXw1gDcEMiw1yDcwMWQ2gDZ8NeQ1HDXgNfQ1GDXwNfg1SDYwNdg3LDI0Nng1ADZ0Nbg3NDI4NYw1kDV4Njw1+DckMTw3PDGENZw1eDWYNVA1vDW4NZg1eDWQNag1LDWgNaQ1hDc4MUw13DXYNbQ1qDVANUg17DXoNdQ1zDVENeQ13DVMNVQ1/DX4NcQ1vDVQNYg1MDWMNfQ17DVINUQ1zDXINgQ1/DVUNaA1LDWINVg2IDYkNaA1pDWoNqw2XDcUMcQ1JDXANdQ1IDXQNlw1YDawNrQ2fDcMMbQ1KDWsNqg1gDV8Nhg2HDVwNog0/DaENow3CDK4Nlg1CDZQNWw2vDZ8NkQ1DDZANqQ2qDTwNXA2DDYINlQ1WDZENWw2cDZsNlg2TDVgNXA2EDYMNWA2TDZINWg2kDaMNmg2YDVcNng2cDVsNog2gDVkNiA2GDccMRQ2ADYENpg2kDVoNPA2qDcAMPg2mDacNVw2YDZcN0AxdDWcNig3IDIUNTw1oDWMNmg1BDZkNZA1jDUwNXg1PDWMNZg1NDU4NZg1lDU0NZA1MDWUNZQ1mDWQNZw1mDU4N0AxnDU4NXg1nDV0NYw1oDWINaA1PDWkNYQ1pDU8NaQ1sDVANaQ1QDWoNbg1tDVANbQ1rDWoNaw1LDWoNbg1sDc0Mbw1KDW0NbA1uDVANzAxyDY4Nbg1vDW0Ncg1xDVQNcQ1wDW8NcA1KDW8Ncw1JDXENcg1UDY4Nywx2DYsNcg1zDXENdg11DVENdQ10DXMNdA1JDXMNdw1IDXUNdg1RDYsNygx6DY0Ndg13DXUNeg15DVMNeQ14DXcNeA1IDXcNew1HDXkNeg1TDY0Ndg2NDVMNeg17DXkNfg19DVINfQ18DXsNfA1HDXsNfw1GDX0Neg2MDVINyAyCDY8Nfg1/DX0Ngg2BDVUNgQ2ADX8NgA1GDX8Ngw1FDYENgg1VDY8NhQ2GDYoNgg2DDYENhg2IDYcNXA2HDYQNhA1FDYMNxwyGDYUNig2GDVwNkA2VDZENhA2HDUQNxgySDYkNVg2HDYgNiA3HDIkNXA2CDYoNyAyKDYINcg2LDVENjA16DcoMyQx+DYwNbg2ODVQNfg2PDVUNkg2RDVYNhw2VDUQNkw1DDZENiQ2SDVYNnw2tDVkNkg2TDZENRA2VDZANlg2UDZMNlA1DDZMNhw1WDZUNlw2WDVgNmA1CDZYNkg2sDVgNxAybDasNlw2YDZYNmw2aDVcNmg2ZDZgNmQ1CDZgNnA1BDZoNmw1XDasNmw2cDZoNnw2eDVsNng2dDZwNnQ1BDZwNoA1ADZ4Nmw2vDVsNwgyjDa0Nnw2gDZ4Now2iDVkNog2hDaANoQ1ADaANpA0/DaINow1ZDa0Nrg3BDFoNow2kDaINWg1gDaYNpg2lDaQNpQ0/DaQNpw2mDWANqQ2nDWANqA2nDakNqQ09DagNqA0+DacNqQ08DT0NYA2qDakNwAyqDV8Nlw2rDVcNrA2SDcYMxQyXDawNow2uDVoNrw2bDcQMwwyfDa8N0Q3cDQ0NxQ3VDdQN3A3RDb8NvQ3eDd0N2w3cDcANwA0ODdsN2A0LDd8NDA4ODs4NxA3qDesN1w27DdYN4w3gDcIN5w3iDcMNzA0EDgUO6w3mDcQN5A3DDeMNxQ3sDdgN8w3IDfINDA7ODQsOyA30DfUNwA0JDs4N3Q3ADdwN8Q3yDcgN/w3LDf4N0g3dDdMN1w3VDcUNwQ3aDdkN/Q3+DcsNyg36DfsN6A3pDcQNTg0PDtAM5A3lDcMNyg37DfwNBA7hDcINyw0BDgIOBw7tDcYN4g3jDcMN8g3vDccN6A3EDecN5g3nDcQN9g3xDcgN/g33DckNxA3pDeoN0A0PDhAOwQ3ZDdgNyA31DfYNAA3KDfkN0w28DdINAg79DcsNCA7MDQcODw7QDc8NAw4EDswNCA4DDswNzg0ODg4N9Q3uDcYN8w30DcgNzA0GDgcOCw6+DQoOAQ7wDccN/w0ADssN+w34DckN+A37DbENzw3QDQANyg2wDfoNyg0ADdAN0A0QDhIOwAzNDQ4O1A3TDb8NBQ4GDswNDA3UDdENyw0ADgEOvQ3dDdIN1Q28DdMN0Q3UDb8N7w3yDQQN1A3VDdMN2A3XDcUN1w3WDdUN1g28DdUN2Q27DdcN1A3sDcUN2A3fDcEN2A3ZDdcNDg3ADc4NwQ3qDdoN2g27DdkNDQ3cDdsN3Q3cDb8N3Q2/DdMN3Q3eDcAN4A3jDQgNCQ7eDb4N6w3fDQoNBw0FDuANuA3kDeEN4w3iDQgN5A3jDcIN4Q3kDcIN4g3nDQkN5Q3kDbgNuQ3oDeUNCQ3nDeYN6A3nDcMN5Q3oDcMN2g3qDboN6Q3oDbkNug3qDekN6w3qDcEN3w3rDcEN6w0KDeYN7A3UDQwNCw3YDewN9g3tDQUNtg0IDu4NAg7vDQMNtA3zDfANBA3yDfEN8w3yDccN8A3zDccN7g31DbUN9A3zDbQNtQ31DfQN9g31DcYN7Q32DcYN9g0FDfEN/A35DcoN/A33DQENsg3/DfgN0A0SDsoNsQ37DfoN/A37DckN9w38DckN/A0BDfkN9w3+DQIN/g39DQIN/w3+DckN+A3/DckN8A0BDrMNAA7/DbINsw0BDgAOAg4BDscN7w0CDscNAg4DDf0N4Q0EDrcNtw0EDgMOBQ4EDsIN4A0FDsIN7Q0HDgYNBg4FDgcNBg0HDgYOCA4HDsYN7g0IDsYNCA62DQMO3g0JDsANPA0MDj0NCQ4LDs4Nvg0LDgkOCg49DQwOCg4MDgsOzQ0ODQ4ODA48DQ0ODA4NDg4OwAwODg0O0AwPDs8NEA4PDk4NTg1NDRAOEA5NDREOEg4RDrANEQ4SDhAOyg0SDrANTA0kDk0NIw5MDUsNSw1KDSIOHg5HDUYNHw5IDUcNSg1JDSEORg1FDR0OIA5JDUgNIg4jDksNIw4kDkwNJA4lDk0NIQ5JDSAOHg4fDkcNRg0dDh4OIQ4iDkoNSA0fDiAORQ0cDh0OGg5EDUMNHA5FDRsOGw5FDUQNGQ5DDUINPw0+DRUOFw5BDUANFg5ADT8NQg1BDRgOFA4+DT0NGw5EDRoOGg5DDRkOGA4ZDkINQQ0XDhgOFw5ADRYOFQ4WDj8NFA4VDj4NPQ0TDhQONQ6+Db0NNg49Db4NNA69DbwNuQ24DTAOMg67DboNMQ66DbkNvA27DTMOLw64DbcNEw49DTYONg6+DTUONA41Dr0NvA0zDjQOMw67DTIOMQ4yDroNMA4xDrkNuA0vDjAOtw0uDi8OLA62DbUNLg63DS0OLQ63DbYNKw61DbQNsQ2wDScOKQ6zDbINKA6yDbENtA2zDSoOJg6wDU0NLQ62DSwOLA61DSsOKg4rDrQNsw0pDioOKQ6yDSgOJw4oDrENJg4nDrANTQ0lDiYOVQ4jDmoOfg5eDnwOeg5VDn8Oew58DoAOIw4iDmoOgw5qDlIOaA57DoIOXQ6ADlEObA4gDh8OdA5cDhYOHg4dDm4OcA6HDk8OPQ4+DmcOWQ4fDh4OWg5mDngOYA5SDiEOiQ5fDogOVg6EDm4OVA5MDmsOJA4jDlUObg5ZDh4OSg5iDoEOIg4hDlIOSA5JDlQOSA5rDkcOiA5QDnIOHQ4cDlYORw5rDlMOGg4ZDloObQ5EDkUOhQ5vDlgOQw5EDlgORg5HDlMOYQ5GDlMOQg5DDm8OZQ5BDlcObw5XDkIOcw5fDjwOGg5wDhsOZA4cDhsOYg55DoEOVA5/DkwOcg4YDhcOZg5aDhkObg6EDk4OcA5aDocOdA4WDhUOYA4hDiAOEw5oDoIOFA5dDhUObA5ZDk0OdA5dDlEOag6DDkwOiA5yDlwObQ5YDkQOXg45DjoOZw4+DlsOQg5XDkEORQ5GDmEOWw4/DnEOWw4+Dj8OOw48Dl8OcQ4/DkAOUg5gDnYOfQ5VDnoOXw5RDnUOdQ5eDjoOOw51DjoOVg5kDncOQA5BDmUOcw48Dj0OeQ56Dn8OfA5eDoAOFw4WDlwOhQ5ODm8OHA5kDlYOZg4ZDhgOhg5ZDoUObA5gDiAOdg6KDosOUw6DDnYOYQ6LDm0OcA5kDhsOSw55DmIOJA59DiUOdw6MDo0OVw6EDncOZQ6NDnEOcg5mDhgOeA6ODo8OWw6HDngOZw6PDnMOUg5qDiIONw57DmgOOQ5+DjgOVQ5qDkwOVA5rDkgOaw5MDoMOWQ5sDh8ObA5NDooOYQ5tDkUObQ5NDoYOVg5uDh0Obg5ODoUOWA5vDkMObw5ODoQOWg5wDhoOcA5PDowOZQ5xDkAOcQ5PDocOXA5yDhcOcg5QDo4OZw5zDj0Ocw5QDogOXQ50DhUOdA5RDokOXw51DjsOXg51DlEOig52DmAOYQ5TDnYOjA53DmQOZQ5XDncOjg54DmYOZw5bDngOeQ5LDnoOgQ5UDkkOSw5jDnoOVQ59DiQOew43DnwOgg5dDhQONw5pDnwOXg5+DjkOeg5jDn0OJQ59DmMOfA5pDn4OOA5+DmkOTA5/DlUOeQ5/DlQOUQ6ADl4Oew6ADl0OVA6BDnkOSg6BDkkOXQ6CDnsOEw6CDhQOdg6DDlIOaw6DDlMOdw6EDlYObw6EDlcOhg6FDlgObg6FDlkObQ6GDlgOWQ6GDk0OeA6HDloOcQ6HDlsOiQ6IDlwOcw6IDl8OdA6JDlwOXw6JDlEObA6KDmAOiw6KDk0ObQ6LDk0Odg6LDmEOcA6MDmQOjQ6MDk8OcQ6NDk8Odw6NDmUOcg6ODmYOjw6ODlAOcw6PDlAOeA6PDmcOug6nDrcOLg4tDq0OMw4yDqgOMQ4wDqoONA4zDr8Ozw6nDroOlw6YDrAOzw61DqcOMg4xDsEOqQ6eDp8OnA6dDqwOvA6aDqsOLw4uDsMOqg4wDrsOLA4rDq4O1Q7BDqoOKQ4oDrEO1g6/DqgOuA6fDqAOzQ63DrgOaQ7NDs4OuQ66DrYOwA6sDp0Oqg67DssOzg7NDrgOwQ7VDqIOxQ6tDi0OnQ6eDsAOnA7CDpsOrA6iDsIOlA6VDr4OvQ4rDioOwg6rDpsO2g6wDtkOmg6bDqsO1g6hDr8OmA6ZDsQOmQ6aDrwOxQ4tDiwOvg6VDq8OJg6yDicOkg6TDrQOxw4qDikOvQ6uDisOtQ41DjQOrg7YDsUOyQ4oDicOoQ7ADqkOJQ5jDtQOwQ6oDjIO3g61Dt0OyQ6yDqYO1w6sDtYO2w7HDrEOuw4wDi8Osw6QDpEOrg69DswOsA6kDsYOlw7GDpYOxg6vDpYOyQ6xDigO2Q6jDsMOlg6vDpUOxA6wDpgOYw7QDtQOkw6UDsgOtA6mDsoOkg7KDpEO0A7RDtMOsg7TDqYOsw6RDsoO0g6zDtEO0Q6zDtMO3A60DtsOyA60DpMOww6tDtkO2w6lDscOxQ7YDqQOvw61DjQOqQ7dDqEOtg63DjcOuQ42DroOtw6nDrgO3g6nDrUOuA7eDt8ONg65DhMOug63DrYOzw42DjUOww67Di8Oyw7gDuEOqw7VDssOvA7hDsQOxw69DioOzA7iDuMOrw7YDswOvg7jDsgOqA6/DjMOSw7QDmMOkA7SDkoOvw6hDt0OqQ7ADp4OwA6hDtYOqg7BDjEOwQ6iDtcOrA7CDpwOwg6iDtUOrQ7DDi4Oww6jDuAOvA7EDpkOxA6jDtkOrg7FDiwOxQ6kDtoOsA7GDpcOxg6kDtgOsQ7HDikOxw6lDuIOvg7IDpQOyA6lDtsOsg7JDicOyQ6mDtwOtA7KDpIOsw7KDqYO4A7LDrsOvA6rDssO4g7MDr0Ovg6vDswOzg44DmkONw63Ds0OaQ43Ds0OuA6gDs4OOA7ODqAONg7PDroONQ61Ds8O0A5LDtEO1A6yDiYOSw5iDtEOsw7SDpAO0Q5iDtIOSg7SDmIOpg7TDrMO0A7TDrIOsg7UDtAOJQ7UDiYOyw7VDqoOwg7VDqsO1w7WDqgOwA7WDqwOwQ7XDqgOrA7XDqIOzA7YDq4Oxg7YDq8O2g7ZDq0OxA7ZDrAOxQ7aDq0OsA7aDqQO3A7bDrEOyA7bDrQOyQ7cDrEOtA7cDqYO3Q6pDt4Ovw7dDrUO3w7eDqkOuA6nDt4OqQ6fDt8Onw64Dt8Oww7gDrsO4Q7gDqMOxA7hDqMOyw7hDrwOxw7iDr0O4w7iDqUOyA7jDqUOzA7jDr4O5g45DuUO5A7lDjgOJg86DuYOOg4mDycPOg45DuYOOA7lDjkOJQ8mD+YOIg8jD+cOJA/nDiMPIQ8iD+cO5g7nDiQP5w4gDyEPJA8lD+YOHw8gD+cOOg4oDykPOg4pDyoPOw46DisPKg8rDzoOEw87DiwPKw8sDzsOOg4nDygP6A4fD+cOFA8VDzwOPA4WDxcPPA4VDxYPFA87DhMPPA4XDxgPOw4UDzwOHg8fD+gOHA8dD+gOHg/oDh0PGw8cD+gO6A48DhkPGw/oDhoP6A4ZDxoPPA4YDxkP6Q48DugO6g49DukOPA7pDj0O6g7rDj4OPg49DuoO6w7sDj8O7A7tDkAOQA4/DuwOPg7rDj8ODg8PD0AOEA9ADg8PDQ8OD0AOEQ8SD0EOEQ9ADhAPQQ5ADhEPQA4MDw0PCw/tDgoPDA/tDgsP7Q4IDwkPBw8ID+4O7g4ID+0OCg/tDgkP+Q5BDhIP7Q4MD0AOBg8HD+4OLQ9HDkYPSA5HDi4PRQ9GD0cOSA4vDzAPRw4tDy4PSA4uDy8PMA8xD0gORg5FD0cORA9FD0YO9A46DzsPRg5BD0IPRg5CD0MPQw9ED0YOMg9IDjEPSQ5IDvYOSA4zD/YO9w74DkoO9w5JDvYOSg5JDvcOMg8zD0gONA/2DjMPNA81D/YO9Q42DzcPOQ/1DjgPNw84D/UO9Q41DzYP9g41D/UOOg/1DjkP9Q46D/QO+g5BDvkOQg76DvsO/Q5CDvwO+w78DkIOQg79Dv4O/g7/DkIOQQ76DkIO7g4DDwQPBA8FD+4OBQ8GD+4O7w4DD+4O/w4AD+8O7w4BDwIP7w4ADwEPAg8DD+8O7w5CDv8OQA9GDvQOQQ9GDkAPPw9AD/QO9A48Dz0PPw/0Dj4PPQ8+D/QO9A47DzwP8w70DkYO8Q5DDvAO8A5CDu8O8Q5EDkMOQw5CDvAO8g7zDkUORg5FDvMO8g5EDvEORQ5EDvIOVQ+cDlQPUw9UD5sOmQ5SD5oOmg5TD5sOmQ5RD1IPUg9TD5oOmw5UD5wOnQ+eD1YPnw9WD54PnA+dD1YPVg+gD6EPoA9WD58PoQ+dDlYPnQ5VD1YPnQ6cDlUPUQ+ZDnoPew9RD3oPfw+AD1APUQ99D34Pfg9/D1APew98D1EPmQ54D3kPdg93D5kOeA+ZDncPeg+ZDnkPmQ6YDnUPdQ+YDnQPdA+YDo0Pdg+ZDnUPfQ9RD3wPUQ9+D1APlw+YD1cPmQ9XD5gPlg+XD1cPVw+ZD5oPWA+WD1cPmg+bD1cPlQ+WD1gPoA5ZDzgOWQ/kDjgOoA5YD1kPnw6TD5QPkw+fDpIPWA+gDp8OWA+fDpQPlA+VD1gPVg9XD5sPnQ6iD6MPpQ+dDqQPpA+dDqMPog+dDqEPng6OD48Pnw6QD5EPkA+fDo8Png6mD6cPng6PD58Opg+dDqUPpw+OD54Okg+fDpEPnQ6mD54Omw+cD1YPgQ+CD1APgw9QD4IPgw+ED08PTw+FD4YPTw+ED4UPUA+DD08Plw6LD4wPmA6XDowPlw6HD4gPlw6JD4oPiQ+XDogPlw6KD4sPhw9PD4YPUA+AD4EPTg+XDpYOhw+XDk8PTw+XDk4Plg6VDk0PlA5MD5UOTQ+VDkwPTg+WDk0Pkw5LD5QOTA+UDksPYQ9KD2APYA9KD5MOSg9LD5MOYw9KD2IPYQ9iD0oPSg9jD2QPZA9lD0oPXA+TDlsPkw5dD14PZQ9mD0oPkw5fD2APXw+TDl4Pkg5aD1sPkg6RDnIPcw9aD5IOWw+TDpIOkg5yD3MPkQ5wD3EPkQ5xD3IPbw9wD5EOXQ+TDlwPaw9sD0gPaQ9JD2gPZw9oD0kPSQ9pD2oPag9rD0kPSQ9mD2cPSQ9rD0gPkQ5tD24Pbg9vD5EOSA+RDpAOkQ5ID20PkA5KDkcPRw9KDvgOSA+QDkcPSA9sD20PZg9JD0oPjA+ND5gOuA/1DvQO9Q65D/YOug/3DvYO9A7zDrcP8Q7wDrQP8g7xDrUP8A7vDrQP8w7yDrYP7w7uDrMPug+7D/cO9g65D7oPuw+8D/gOuw/4DvcOtg/yDrUPtQ/xDrQPuQ/1DrgPuA/0DrcPtw/zDrYP7w6zD7QP7g6yD7MPsQ/tDuwOrw/rDuoO7A7rDrAP6Q6uD+oOrA/oDucO5g7lDqoP5g6rD+cOrQ/pDugOqQ/lDuQOsQ+yD+0Orw+wD+sOrg+vD+oOsQ/sDrAPrA+tD+gOqw+sD+cOqQ+qD+UOqA+pD+QOqw/mDqoPrg/pDq0P7Q6yD+4OzQ9YD1cPWQ/PD+QOWQ9YD84PVg/MD1cPyw9VD1QPUg/JD1MPVA9TD8oPVg9VD8wPyA9SD1EPzQ9XD8wPqA/kDs8Pzw9ZD84Pzg9YD80PVA/KD8sPyw/MD1UPUw/JD8oPyQ9SD8gPyA9RD8cPUA/GD8cPxw9RD1APxQ9PD04Pww9ND0wPTg9ND8QPSw/CD0wPwA9KD0kPSA9HD74PSA+/D0kPwQ9LD0oPvQ9HD/gOxQ/GD08Pww/ED00Pwg/DD0wPxQ9OD8QPwA/BD0oPvw/AD0kPvQ++D0cPvA+9D/gOvw9ID74Pwg9LD8EPTw/GD1AP0g8PEKoPqQ/RD6oP0g8OEA8QDRAOENIPDxAQEKoPqQ+oD9APqg8QEBEQqw8TEBQQExCrDxIQqw8UEBUQEhCrD6oPFRAWEKsPqg8REBIQqw8WEP0PCxAMENIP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KxEqEa0RKBEnEaoRqxEpESgRJhGpEScRqBEmEcEQqBGpESYRsBEtEa8RuRGYEbgRuRG6EZkRmRGYEbkRuhG7EZoRvBGbEbsRmhG7EZsRmRG6EZoRvRGcEbwRmxG8EZwRvhGdEb0RnBG9EZ0RvxGfEZ4RvhG/EZ4RnxG/EcARoBGfEcARnRG+EZ4RxhGmEcURxBHFEaURphGlEcURxhGnEaYRxxHIEagRxxGnEcYRqBGnEccRwRGiEaERoRHAEcERwRHCEaIRoRGgEcARwxHEEaQRpRGkEcQRwxGjEcIRohHCEaMRpBGjEcMRsxHSEdMRsxHTEbQR1BG0EdMRsxGyEdIRsBHQEbER0RGxEdAR0RGyEbER0hGyEdERtxHXEZgR1xG4EZgRtxHWEdcR1RG1EdQRtBHUEbURthHWEbcR1RG2EbUR1RHWEbYRrxHPEdARzxGvEa4RrhHOEc8RrRHNEc4RzBHNEawRrRGsEc0RrhGtEc4RrBGrEcwRyxHMEasRyxGrEaoRqhHKEcsRqRHJEcoRqRGoEckRyBHJEagRqhGpEcoR0BGwEa8R5RHmEcUR5xHGEeYR5RHEEeQRwRHhEeIR4hHjEcIR5BHDEeMRwBHhEcER6BHHEecRxxHGEecR6BHIEccRwhHjEcMRxRHmEcYRxBHlEcURwxHkEcQRwhHBEeIRwBHgEeER3hHfEb8R3RHeEb4R3RG9EdwR2hHbEbsRuhHZEdoR3BG8EdsR2BHZEbkR3xHAEb8R3RG+Eb0RvhHeEb8R2xG8EbsR2RG6EbkR2BG5EbgRuhHaEbsRvBHcEb0R4BHAEd8R9RH2EdUR9xHWEfYR9RHUEfQR0RHxEfIR8hHzEdIR9BHTEfMR0RHwEfER2BHXEfcR1xHWEfcR2BG4EdcR0hHzEdMR1RH2EdYR1BH1EdUR0xH0EdQR0hHREfIR0RHQEfAR7hHvEc8R7RHuEc4R7RHNEewR6hHrEcsRyhHpEeoR7BHMEesR6BHpEckR7xHQEc8R7RHOEc0RzhHuEc8R6xHMEcsR6RHKEckR6BHJEcgRyhHqEcsRzBHsEc0R8BHQEe8R/QvYEf4L/Qv8C9kR2RHYEf0L/Av7C9oR+gvbEfsL2hH7C9sR2RH8C9oR+QvcEfoL2xH6C9wR+AvdEfkL3BH5C90R9wveEfgL3RH4C94R9gvfEfcL3hH3C98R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';
  let LID3D = null;
  function lid3d() {
    if (LID3D) return LID3D;
    const bin = (t) => { const b = atob(t), a = new Uint8Array(b.length); for (let i = 0; i < b.length; i++) a[i] = b.charCodeAt(i); return a.buffer; };
    const q = new Int16Array(bin(LID3D_V)), ix = new Uint16Array(bin(LID3D_I)), k = LID3D_R / 32767, n = ix.length / 3;
    const P = new Float32Array(n * 9), N = new Float32Array(n * 3);
    for (let t = 0; t < n; t++) {
      for (let c = 0; c < 3; c++) { const v = ix[t * 3 + c] * 3; P[t * 9 + c * 3] = q[v] * k; P[t * 9 + c * 3 + 1] = q[v + 1] * k; P[t * 9 + c * 3 + 2] = q[v + 2] * k; }
      const a = t * 9, nr = cross3([P[a + 3] - P[a], P[a + 4] - P[a + 1], P[a + 5] - P[a + 2]], [P[a + 6] - P[a], P[a + 7] - P[a + 1], P[a + 8] - P[a + 2]]), l = Math.hypot(nr[0], nr[1], nr[2]) || 1;
      N[t * 3] = nr[0] / l; N[t * 3 + 1] = nr[1] / l; N[t * 3 + 2] = nr[2] / l;
    }
    LID3D = { P: P, N: N, n: n };
    return LID3D;
  }
  // (x, y) 에 뚜껑 윗면이 zTop 이 되게 · k = 크기 배수 · 재질 = 쇠 (TT 셰이더 12)
  function lidMesh(VB, IB, x, y, zTop, k, col) {
    const M = lid3d();
    for (let t = 0; t < M.n; t++) {
      const b = VB.length / VF, a = t * 9, nx = M.N[t * 3], ny = M.N[t * 3 + 1], nz = M.N[t * 3 + 2];
      // 꾸밈 (JACK 1215 «맨홀 좀 꾸밀 수 없나»): 세모 가운데 높이 · 반지름으로 색 — 돋은 무늬 = 밝은 주철 · 팬 곳 = 어둡게 · 가운데 = 파란 상수 표시 · 틀 = 중간
      const mz = (M.P[a + 2] + M.P[a + 5] + M.P[a + 8]) / 3, mr = Math.hypot((M.P[a] + M.P[a + 3] + M.P[a + 6]) / 3, (M.P[a + 1] + M.P[a + 4] + M.P[a + 7]) / 3);
      const q = nz > 0.8 && mz > 0.2485 ? (mr < 0.085 ? [0.13, 0.4, 0.78] : mr > 0.3 && mr < 0.345 ? [0.62, 0.52, 0.2] : [0.5, 0.51, 0.54]) : nz > 0.8 && mz > 0.243 ? [0.13, 0.14, 0.16] : mr > 0.36 ? [col[0] * 0.9, col[1] * 0.9, col[2] * 0.9] : col;
      for (let c = 0; c < 3; c++) VB.push(x + M.P[a + c * 3] * k, y + M.P[a + c * 3 + 1] * k, zTop + (M.P[a + c * 3 + 2] - LID3D_H) * k, nx, ny, nz, q[0], q[1], q[2], 12, 1, 99, 99);
      IB.push(b, b + 1, b + 2);
    }
  }
  function vaultMesh(VB, IB, x, y, g, shape, dim, rgb, noLid) {
    const i0 = IB.length, h = Math.max(0.1, Number(dim.h) || 1.5);
    let rMin;
    if (shape === 'rect') { const w = Math.max(0.2, Number(dim.w) || 1.5), l = Math.max(0.2, Number(dim.l) || 1.5); rMin = Math.min(w, l) / 2; solidPrism(VB, IB, rgb, x, y, g - h, g - 0.03, w / 2, l / 2, 4, Math.PI / 4); } else { const d = Math.max(0.2, Number(dim.dia) || 0.9); rMin = d / 2; solidPrism(VB, IB, rgb, x, y, g - h, g - 0.03, d / 2, d / 2, 16, 0); }
    if (noLid) return (IB.length - i0) / 3;
    const r = Math.min(VAULT_LID / 2, rMin * 0.9);
    solidPrism(VB, IB, RIM_RGB, x, y, g - 0.03, g + 0.025, r + 0.06, r + 0.06, 24, 0);
    solidPrism(VB, IB, LID_RGB, x, y, g - 0.03, g + 0.04, r, r, 24, 0);
    return (IB.length - i0) / 3;
  }
  // 그물 조각: 네 점 둘레 (a b c d) · 바깥 법선 n 쪽이 앞면이 되게 감는 방향을 맞춤
  function obQuad(VB, IB, col, a, b, c, d, n) {
    const i = VB.length / VF, vt = (p) => VB.push(p[0], p[1], p[2], n[0], n[1], n[2], col[0], col[1], col[2], 0, 1, 99, 99);
    vt(a); vt(b); vt(c); vt(d);
    const cr = cross3([b[0] - a[0], b[1] - a[1], b[2] - a[2]], [c[0] - a[0], c[1] - a[1], c[2] - a[2]]);
    if (dot3(cr, n) >= 0) IB.push(i, i + 1, i + 2, i, i + 2, i + 3); else IB.push(i, i + 2, i + 1, i, i + 3, i + 2);
  }
  // 세운 각기둥 (반지름 rx · ry 타원 · ns 면 · 시작 각 a0): 맨홀 · 전주 = 16 면 원통 · 밸브실 = 4 면 (45° 돌려 가로 · 세로 나란히)
  function solidPrism(VB, IB, col, x, y, z0, z1, rx, ry, ns, a0) {
    const k = ns === 4 ? Math.SQRT2 : 1, P = [];
    for (let s = 0; s < ns; s++) { const a = a0 + s / ns * 2 * Math.PI; P.push([x + Math.cos(a) * rx * k, y + Math.sin(a) * ry * k]); }
    for (let s = 0; s < ns; s++) {
      const p = P[s], q = P[(s + 1) % ns], nx = q[1] - p[1], ny = -(q[0] - p[0]), l = Math.hypot(nx, ny) || 1;
      obQuad(VB, IB, col, [p[0], p[1], z0], [q[0], q[1], z0], [q[0], q[1], z1], [p[0], p[1], z1], [nx / l, ny / l, 0]);
    }
    for (const [z, nz] of [[z1, 1], [z0, -1]]) {                        // 위 · 아래 뚜껑 (부채꼴)
      const i = VB.length / VF;
      VB.push(x, y, z, 0, 0, nz, col[0], col[1], col[2], 0, 1, 99, 99);
      P.forEach((p) => VB.push(p[0], p[1], z, 0, 0, nz, col[0], col[1], col[2], 0, 1, 99, 99));
      for (let s = 0; s < ns; s++) { const a = i + 1 + s, b = i + 1 + (s + 1) % ns; if (nz > 0) IB.push(i, a, b); else IB.push(i, b, a); }
    }
  }
  // 암거 (네모 단면을 선을 따라 밀어냄 · 벽 수직 · 꼭짓점 이음 = 두 수평 법선의 이등분 · 길이 1/cos · 련 사이 칸막이는 겉에 안 보여 생략)
  function addBox(c, W, H, col, VB, IB) {
    const m = c.length / 3;
    if (m < 2) return;
    const nx = [], ny = [], sx = [], sy = [], i0 = IB.length;
    for (let j = 0; j + 1 < m; j++) { const dx = c[j * 3 + 3] - c[j * 3], dy = c[j * 3 + 4] - c[j * 3 + 1], l = Math.hypot(dx, dy) || 1; nx.push(-dy / l); ny.push(dx / l); }
    for (let j = 0; j < m; j++) {
      const a = Math.max(0, j - 1), b = Math.min(m - 2, j);
      let qx = nx[a] + nx[b], qy = ny[a] + ny[b];
      const ql = Math.hypot(qx, qy);
      if (ql < 1e-6) { qx = nx[b]; qy = ny[b]; } else { qx /= ql; qy /= ql; const k = 1 / Math.max(qx * nx[b] + qy * ny[b], 0.3); qx *= k; qy *= k; }
      sx.push(qx); sy.push(qy);
    }
    const hw = W / 2, hh = H / 2;
    const cor = (j, u, v) => [c[j * 3] + sx[j] * hw * u, c[j * 3 + 1] + sy[j] * hw * u, c[j * 3 + 2] + hh * v];   // u = ±1 왼 · 오 · v = ±1 위 · 아래
    for (let j = 0; j + 1 < m; j++) {
      obQuad(VB, IB, col, cor(j, 1, 1), cor(j + 1, 1, 1), cor(j + 1, -1, 1), cor(j, -1, 1), [0, 0, 1]);
      obQuad(VB, IB, col, cor(j, 1, -1), cor(j + 1, 1, -1), cor(j + 1, -1, -1), cor(j, -1, -1), [0, 0, -1]);
      obQuad(VB, IB, col, cor(j, 1, -1), cor(j + 1, 1, -1), cor(j + 1, 1, 1), cor(j, 1, 1), [nx[j], ny[j], 0]);
      obQuad(VB, IB, col, cor(j, -1, -1), cor(j + 1, -1, -1), cor(j + 1, -1, 1), cor(j, -1, 1), [-nx[j], -ny[j], 0]);
    }
    const t0 = unit3([c[3] - c[0], c[4] - c[1], c[5] - c[2]]), e = (m - 1) * 3, t1 = unit3([c[e] - c[e - 3], c[e + 1] - c[e - 2], c[e + 2] - c[e - 1]]);
    obQuad(VB, IB, col, cor(0, 1, 1), cor(0, -1, 1), cor(0, -1, -1), cor(0, 1, -1), [-t0[0], -t0[1], -t0[2]]);
    obQuad(VB, IB, col, cor(m - 1, 1, 1), cor(m - 1, -1, 1), cor(m - 1, -1, -1), cor(m - 1, 1, -1), t1);
    OBM.box += (IB.length - i0) / 3;
  }
  function buildTubes(use, hi, list, zf) {
    const o = MO.slice(), VB = [], IB = [], fit = { joints: [], bends: [] };
    zf = zf || zcAt;
    if (list === obst) OBM.box = 0;
    for (const L of list || lines) {
      if (!use(L)) continue;
      const Pp = L.pts, cnt = Pp.length / 3, r = L.dia / 2, mat = L.mat;
      let run = [], rs = [];
      const flush = () => {
        if (run.length >= 6) {
          if (L.box) addBox(run, L.box.W, L.box.H, L.rgb, VB, IB);       // 지장물 암거 = 네모 단면
          else if (mat) pipeRun(run, rs, r, mat, hi, o, VB, IB, fit);
          else addTube(run, r, hi ? L.rgbHi : L.rgb, VB, IB);
        }
        run = []; rs = [];
      };
      const pushP = (X, Y, Z, s) => {
        const x = X - o[0], y = Y - o[1], z = Z - o[2], n = run.length;
        if (n && Math.abs(run[n - 3] - x) + Math.abs(run[n - 2] - y) + Math.abs(run[n - 1] - z) < 1e-6) return;
        run.push(x, y, z);
        rs.push(s);
      };
      const push = (k) => pushP(Pp[k * 3], Pp[k * 3 + 1], zf(L, k), L.cum ? L.cum[k] : 0);
      // 편락관 자리 미리 찾기 (JACK 1215 «이어 그리기로 구경 바꿨는데 관 중심이 달라지고 깨짐»): 가는 관을 편락관 길이만큼 줄여 그림 —
      //   예전엔 가는 관이 이음 점부터 그려져, 두 관 중심 높이가 다르면 (토피가 같으면 가는 관 중심이 더 높음 · 땅 높이 기준이 다르면 더) 가는 관 끝이 편락관 밖으로 삐져나왔음
      const redAt = (k, k2) => {
        const e = Pp[k * 3], n = Pp[k * 3 + 1], z = zf(L, k);
        let big = null, bz = 0;
        for (const Q of lines) {
          if (Q === L || !(Q.dia > L.dia + 1e-4) || Q.box) continue;
          const qn = Q.pts.length / 3;
          for (const qk of [0, qn - 1]) if (Math.hypot(Q.pts[qk * 3] - e, Q.pts[qk * 3 + 1] - n) < 0.03 && (!big || Q.dia > big.dia)) { big = Q; bz = zf(Q, qk); }
        }
        if (!big || !Number.isFinite(bz) || Math.abs(bz - z) > Math.max(0.8, (big.dia + L.dia) * 0.75 + 0.3)) return null;   // 높이가 크게 다르면 (입체 교차) 이음 아님
        const dx = Pp[k2 * 3] - e, dy = Pp[k2 * 3 + 1] - n, dz = zf(L, k2) - z, sl = Math.hypot(dx, dy, dz);
        if (!(sl > 0.05)) return null;
        return { e, n, z, big, bz, dx, dy, dz, sl, Lr: Math.min(clamp(2.5 * (big.dia - L.dia) + 0.15, 0.2, 1.2), 0.45 * sl) };
      };
      const redOk = !list && mat && cnt >= 2 && !L.box, rd0 = redOk ? redAt(0, 1) : null, rd1 = redOk ? redAt(cnt - 1, cnt - 2) : null;
      const pushR = (rd, k, sg) => pushP(rd.e + rd.dx / rd.sl * rd.Lr, rd.n + rd.dy / rd.sl * rd.Lr, rd.z + rd.dz / rd.sl * rd.Lr, (L.cum ? L.cum[k] : 0) + sg * rd.Lr);
      const rz = !list && L.river && L.river.length ? rvPipeZ(L) : null;     // 하천 구간 = 그 깊이로 수평 (구간 끝 = 수직구 · 둑에서 꺾여 내려감)
      if (rz && rz.length) for (const q of rvPath(L, rz, zf)) pushP(q[0], q[1], q[2], q[3]);
      else {
        for (let k = 0; k + 1 < cnt; k++) {
          if (!run.length) { if (k === 0 && rd0) pushR(rd0, 0, 1); else push(k); }
          if (k + 2 === cnt && rd1) pushR(rd1, cnt - 1, -1); else push(k + 1);
        }
      }
      flush();
      // 편락관 (JACK 1215 «구경이 달라지면 편락관»): 이 관 끝이 더 굵은 관 끝과 맞닿음 → 굵은 관 중심에서 이 관 중심으로 좁아지는 원뿔대 (가는 쪽 관이 한 번만 그림)
      if (!list && mat && cnt >= 2 && !L.box) {
        for (const rd of [rd0, rd1]) {
          if (!rd) continue;
          const { e, n, z, big, bz, dx, dy, dz, sl, Lr } = rd;
          const P0 = [e - o[0], n - o[1], bz - o[2]], P1 = [e + dx / sl * Lr - o[0], n + dy / sl * Lr - o[1], z + dz / sl * Lr - o[2]];
          const ax = [P1[0] - P0[0], P1[1] - P0[1], P1[2] - P0[2]], al = Math.hypot(ax[0], ax[1], ax[2]);
          if (!(al > 1e-4)) continue;
          // 굵은 쪽 고리 = 굵은 관 축에 직각 · 가는 쪽 고리 = 가는 관 축에 직각 (JACK 1215 «편락관 깨짐»: 예전엔 두 고리 다 원뿔 축에 직각이라 관이 꺾이거나 높이가 다르면 굵은 관 마구리와 어긋나 쐐기 모양 틈이 보였음)
          const bn = big.pts.length / 3, bk = Math.hypot(big.pts[0] - e, big.pts[1] - n) < 0.03 ? 0 : bn - 1, bk2 = bk === 0 ? 1 : bn - 2;
          const tt = [dx / sl, dy / sl, dz / sl];
          let tb = bn >= 2 ? unit3([e - big.pts[bk2 * 3], n - big.pts[bk2 * 3 + 1], bz - zf(big, bk2)]) : tt;
          if (!(dot3(tb, tt) > 0.3)) tb = unit3([ax[0] / al, ax[1] / al, ax[2] / al]);          // 크게 꺾인 자리 = 원뿔 축으로 (비틀림 막음)
          const tintOf = (m) => (k) => (MAT_RGB[m] || MAT_RGB[mat]).map((v, i) => { const q = clamp(v * k, 0, 1); return hi ? q + (HI_TINT[i] - q) * 0.35 : q; });
          const bm = big.mat && MAT_RGB[big.mat] ? big.mat : mat, col = tintOf(mat)(mat === 'ci' ? 1.08 : mat === 'steel' ? 0.9 : 0.95);   // 이형관 색 = 곡관과 같게
          const R0 = big.dia / 2 * 1.03, R1 = r * 1.05, NS = TUBE_SIDES, vb0 = VB.length / VF, axn = [ax[0] / al, ax[1] / al, ax[2] / al], kk = (R0 - R1) / al;
          for (const [cen, t, rr] of [[P0, tb, R0], [P1, tt, R1]]) {
            let A = cross3(t, [0, 0, 1]);
            if (Math.hypot(A[0], A[1], A[2]) < 1e-6) A = cross3(t, [1, 0, 0]);
            A = unit3(A);
            const B = cross3(t, A);
            for (let s = 0; s < NS; s++) {
              const a = s / NS * 2 * Math.PI, d = [Math.cos(a) * A[0] + Math.sin(a) * B[0], Math.cos(a) * A[1] + Math.sin(a) * B[1], Math.cos(a) * A[2] + Math.sin(a) * B[2]], nr = unit3([d[0] + axn[0] * kk, d[1] + axn[1] * kk, d[2] + axn[2] * kk]);
              VB.push(cen[0] + d[0] * rr, cen[1] + d[1] * rr, cen[2] + d[2] * rr, nr[0], nr[1], nr[2], col[0], col[1], col[2], 0, 1, 99, 99);
            }
          }
          for (let s = 0; s < NS; s++) { const s1 = (s + 1) % NS; IB.push(vb0 + s, vb0 + s1, vb0 + NS + s1, vb0 + s, vb0 + NS + s1, vb0 + NS + s); }
          // 접합 (JACK 1215 «편락관도 접합부분 모델링»): 양 끝에 곡관과 같은 이음 (주철 = 소켓 · 강관 = 플랜지 · 그 밖 = 띠) — 굵은 쪽은 굵은 관 재질 · 가는 쪽은 이 관 재질
          fitEnd(P0, [-tb[0], -tb[1], -tb[2]], big.dia / 2, bm, tintOf(bm), VB, IB);
          fitEnd(P1, tt, r, mat, tintOf(mat), VB, IB);
          (fit.reducers = fit.reducers || []).push([e, n, z, big.dia, L.dia]);
        }
      }
      // 분기관 (JACK 1216 «관이 분기되면 분기관 넣어»): 본관 몸통 (본관 축) + 가지 몸통 (가지 축) + 세 끝 접합 (곡관 · 편락관과 같은 이음) — 가지 관이 한 번만 그림
      if (!list && mat && cnt >= 2 && !L.box) {
        pipeLink(L).forEach((q, i) => {
          if (!q || !q.mid) return;
          const Q = q.Q, k = i ? cnt - 1 : 0, k2 = i ? cnt - 2 : 1, za = zf(Q, q.k), zb = zf(Q, q.k + 1), zj = za + (zb - za) * q.t;
          if (!(Math.abs(zf(L, k) - zj) < 0.1)) return;                  // 높이가 다름 (깊이를 따로 정함) = 닿은 것 아님
          const qm = Q.mat && MAT_RGB[Q.mat] ? Q.mat : mat, J = [Pp[k * 3] - o[0], Pp[k * 3 + 1] - o[1], zj - o[2]], rq = Q.dia / 2;
          const ta = unit3([Q.pts[q.k * 3 + 3] - Q.pts[q.k * 3], Q.pts[q.k * 3 + 4] - Q.pts[q.k * 3 + 1], zb - za]);
          const bv = [Pp[k2 * 3] - Pp[k * 3], Pp[k2 * 3 + 1] - Pp[k * 3 + 1], zf(L, k2) - zj], bl = Math.hypot(bv[0], bv[1], bv[2]), tb = unit3(bv);
          if (!(bl > 0.05)) return;
          const tintOf = (m) => (u) => MAT_RGB[m].map((v, c) => { const w = clamp(v * u, 0, 1); return hi ? w + (HI_TINT[c] - w) * 0.35 : w; }), shade = (m) => tintOf(m)(m === 'ci' ? 1.08 : m === 'steel' ? 0.9 : 0.95);
          let half = r * 1.15 + 0.12;                                    // 본관 몸통 반 길이 · 본관 끝 · 꺾인 점을 넘지 않게
          for (const c of Q.ctrl) {
            const m = Q.pts.length / 3 - 1, u = (a, b) => unit3([Q.pts[b * 3] - Q.pts[a * 3], Q.pts[b * 3 + 1] - Q.pts[a * 3 + 1], 0]);
            if (c > 0 && c < m && dot3(u(c - 1, c), u(c, c + 1)) > 0.9986) continue;
            half = Math.min(half, Math.abs(Q.cum[c] - q.s) * 0.9);
          }
          const at = (t, d) => [J[0] + t[0] * d, J[1] + t[1] * d, J[2] + t[2] * d];
          if (half > 0.08) {
            frustum(J, ta, -half, half, rq * 1.07, rq * 1.07, shade(qm), VB, IB, false, false);
            fitEnd(at(ta, -half), [-ta[0], -ta[1], -ta[2]], rq, qm, tintOf(qm), VB, IB);
            fitEnd(at(ta, half), ta, rq, qm, tintOf(qm), VB, IB);
          }
          const Lb = Math.min(rq + 0.1 + L.dia * 0.35, bl * 0.8);
          frustum(J, tb, 0, Lb, r * 1.07, r * 1.07, shade(mat), VB, IB, false, false);
          fitEnd(at(tb, Lb), tb, r, mat, tintOf(mat), VB, IB);
          (fit.tees = fit.tees || []).push([Pp[k * 3], Pp[k * 3 + 1], zj, Q.dia, L.dia]);
        });
      }
    }
    return { o: o, v: Float32Array.from(VB), i: Uint32Array.from(IB), fit: fit };
  }
  const FIT_R = Infinity;     // 360 은 사진에서 120 m 안만 · 3D 는 모두
  const PIPE_LEN = 6;
  const BEND_DEG = 2;
  const HI_TINT = [1, 0.86, 0.3];
  function pipeRun(c, rs, r, mat, hi, o, VB, IB, fit) {
    const tint = (k) => MAT_RGB[mat].map((v, i) => { const q = clamp(v * k, 0, 1); return hi ? q + (HI_TINT[i] - q) * 0.35 : q; });
    const body = tint(1), m = c.length / 3;
    const C = (j) => [c[j * 3], c[j * 3 + 1], c[j * 3 + 2]];
    const near = (p) => Math.hypot(p[0], p[1], p[2]) < FIT_R;
    const dirs = [];
    for (let j = 0; j + 1 < m; j++) { const a = C(j), b = C(j + 1); dirs.push(unit3([b[0] - a[0], b[1] - a[1], b[2] - a[2]])); }
    const len = (j) => { const a = C(j), b = C(j + 1); return Math.hypot(b[0] - a[0], b[1] - a[1], b[2] - a[2]); };
    const bend = new Map();
    for (let j = 1; j + 1 < m; j++) {
      const t1 = dirs[j - 1], t2 = dirs[j], ang = Math.acos(clamp(dot3(t1, t2), -1, 1)) * R2D;
      if (ang <= BEND_DEG || ang > 120 || !near(C(j))) continue;
      const Lf = Math.min(Math.max(0.25, 1.1 * 2 * r), 0.45 * len(j - 1), 0.45 * len(j));
      if (Lf < 0.05) continue;
      const Vv = C(j), A = Vv.map((v, i) => v - t1[i] * Lf), B = Vv.map((v, i) => v + t2[i] * Lf);
      const ns = clamp(Math.ceil(ang / 8), 3, 12), arc = [];
      for (let q = 0; q <= ns; q++) {
        const u = q / ns, a = (1 - u) * (1 - u), b = 2 * (1 - u) * u, d = u * u;
        arc.push([A[0] * a + Vv[0] * b + B[0] * d, A[1] * a + Vv[1] * b + B[1] * d, A[2] * a + Vv[2] * b + B[2] * d]);
      }
      bend.set(j, { A: A, B: B, t1: t1, t2: t2, arc: arc, Lf: Lf });
      fit.bends.push([Vv[0] + o[0], Vv[1] + o[1], Vv[2] + o[2], ang]);
    }
    const pts = [];
    for (let j = 0; j < m; j++) {
      const bd = bend.get(j);
      if (bd) bd.arc.forEach((p) => pts.push(p[0], p[1], p[2])); else pts.push(...C(j));
    }
    addTube(pts, r, body, VB, IB);
    const sMin = rs[0], sMax = rs[m - 1];
    for (let s = Math.ceil((Math.min(sMin, sMax) + 1e-6) / PIPE_LEN) * PIPE_LEN; s < Math.max(sMin, sMax) - 1e-6; s += PIPE_LEN) {
      let j = 0;
      while (j + 2 < m && !((rs[j] - s) * (rs[j + 1] - s) <= 0)) j++;
      const ds = rs[j + 1] - rs[j];
      if (!(Math.abs(ds) > 1e-9)) continue;
      const u = (s - rs[j]) / ds, a = C(j), b = C(j + 1), p = [a[0] + (b[0] - a[0]) * u, a[1] + (b[1] - a[1]) * u, a[2] + (b[2] - a[2]) * u];
      if (!near(p)) continue;
      const da = u * len(j), db = (1 - u) * len(j);
      const ba = bend.get(j), bb = bend.get(j + 1);
      if ((ba ? da < ba.Lf + 0.4 : j === 0 && da < 0.3) || (bb ? db < bb.Lf + 0.4 : j + 2 === m && db < 0.3)) continue;
      joint(p, dirs[j], r, mat, tint, VB, IB);
      fit.joints.push([p[0] + o[0], p[1] + o[1], p[2] + o[2], s]);
    }
    for (const bd of bend.values()) {
      const pa = bd.A.map((v, i) => v - bd.t1[i] * 0.004), pb = bd.B.map((v, i) => v + bd.t2[i] * 0.004);
      const path = [pa].concat(bd.arc, [pb]), flat = [];
      path.forEach((p) => flat.push(p[0], p[1], p[2]));
      addTube(flat, r * (mat === 'plastic' ? 1.08 : 1.06), tint(mat === 'ci' ? 1.08 : mat === 'steel' ? 0.9 : 0.95), VB, IB);
      fitEnd(bd.A, bd.t1.map((v) => -v), r, mat, tint, VB, IB);
      fitEnd(bd.B, bd.t2, r, mat, tint, VB, IB);
    }
  }
  function frustum(Pp, t, u0, u1, r0, r1, col, VB, IB, cap0, cap1, ri) {
    const N = TUBE_SIDES;
    let A = cross3(t, [0, 0, 1]);
    if (Math.hypot(A[0], A[1], A[2]) < 1e-6) A = cross3(t, [1, 0, 0]);
    A = unit3(A);
    const B = cross3(t, A), k = (r0 - r1) / Math.max(u1 - u0, 1e-6);
    const vert = (p, n) => { VB.push(p[0], p[1], p[2], n[0], n[1], n[2], col[0], col[1], col[2], 0, 1, 99, 99); };
    const ring = (u, rr) => { const out = []; for (let s = 0; s < N; s++) { const a = s / N * 2 * Math.PI, d = [Math.cos(a) * A[0] + Math.sin(a) * B[0], Math.cos(a) * A[1] + Math.sin(a) * B[1], Math.cos(a) * A[2] + Math.sin(a) * B[2]]; out.push([Pp[0] + t[0] * u + d[0] * rr, Pp[1] + t[1] * u + d[1] * rr, Pp[2] + t[2] * u + d[2] * rr, d]); } return out; };
    const R0 = ring(u0, r0), R1 = ring(u1, r1), b = VB.length / VF;
    for (const R of [R0, R1]) R.forEach((q) => vert(q, unit3([q[3][0] + t[0] * k, q[3][1] + t[1] * k, q[3][2] + t[2] * k])));
    for (let s = 0; s < N; s++) { const s1 = (s + 1) % N; IB.push(b + s, b + s1, b + N + s1, b + s, b + N + s1, b + N + s); }
    const annulus = (R, u, rIn, sg) => {
      const I = ring(u, Number.isFinite(rIn) ? rIn : 0), n = [t[0] * sg, t[1] * sg, t[2] * sg], c = VB.length / VF;
      R.forEach((q) => vert(q, n)); I.forEach((q) => vert(q, n));
      for (let s = 0; s < N; s++) { const s1 = (s + 1) % N; if (sg > 0) IB.push(c + s, c + s1, c + N + s1, c + s, c + N + s1, c + N + s); else IB.push(c + s, c + N + s1, c + s1, c + s, c + N + s, c + N + s1); }
    };
    if (cap0) annulus(R0, u0, ri, -1);
    if (cap1) annulus(R1, u1, ri, 1);
  }
  function joint(p, t, r, mat, tint, VB, IB) {
    if (mat === 'ci') {
      const Lb = 0.08 + 0.25 * 2 * r, rb = 1.18 * r, col = tint(1.3);
      frustum(p, t, 0, Lb, rb, rb, col, VB, IB, true, false, r * 0.999);
      frustum(p, t, Lb, Lb + 0.4 * Lb, rb, r * 1.002, col, VB, IB, false, false);
    } else if (mat === 'steel') {
      frustum(p, t, -0.03, 0.03, r * 1.045, r * 1.045, tint(0.7), VB, IB, true, true, r * 0.999);
    } else {
      frustum(p, t, -0.02, 0.02, r * 1.09, r * 1.09, tint(0.86), VB, IB, true, true, r * 0.999);
    }
  }
  function fitEnd(p, t, r, mat, tint, VB, IB) {
    if (mat === 'ci') {
      const Lb = 0.08 + 0.25 * 2 * r, rb = 1.18 * r, col = tint(1.3);
      frustum(p, t, -0.3 * Lb, 0, r * 1.06, rb, col, VB, IB, false, false);
      frustum(p, t, 0, Lb, rb, rb, col, VB, IB, false, true, r * 0.999);
    } else if (mat === 'steel') {
      const tf = Math.max(0.02, 0.08 * 2 * r);
      frustum(p, t, -tf / 2, tf / 2, r * 1.45, r * 1.45, tint(0.7), VB, IB, true, true, r * 0.999);
    } else {
      frustum(p, t, -0.025, 0.025, r * 1.12, r * 1.12, tint(0.86), VB, IB, true, true, r * 0.999);
    }
  }
  const dot3 = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
  const cross3 = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
  const unit3 = (a) => { const l = Math.hypot(a[0], a[1], a[2]) || 1; return [a[0] / l, a[1] / l, a[2] / l]; };
  function addTube(c, r, col, VB, IB) {
    const m = c.length / 3 - 1, N = TUBE_SIDES;
    const C = (j) => [c[j * 3], c[j * 3 + 1], c[j * 3 + 2]];
    const t = [];
    for (let i = 0; i < m; i++) t.push(unit3([c[i * 3 + 3] - c[i * 3], c[i * 3 + 4] - c[i * 3 + 1], c[i * 3 + 5] - c[i * 3 + 2]]));
    for (let j = 1; j < m; j++) {
      if (dot3(t[j - 1], t[j]) < -0.6) {
        addTube(c.slice(0, (j + 1) * 3), r, col, VB, IB);
        addTube(c.slice(j * 3), r, col, VB, IB);
        return;
      }
    }
    let A = cross3(t[0], [0, 0, 1]);
    if (Math.hypot(A[0], A[1], A[2]) < 1e-6) A = cross3(t[0], [1, 0, 0]);
    A = unit3(A);
    let B = cross3(t[0], A);
    const dirs = (A2, B2) => {
      const d = [];
      for (let s = 0; s < N; s++) {
        const a = s / N * 2 * Math.PI, ca = Math.cos(a), sa = Math.sin(a);
        d.push([ca * A2[0] + sa * B2[0], ca * A2[1] + sa * B2[1], ca * A2[2] + sa * B2[2]]);
      }
      return d;
    };
    const vert = (p, n) => { VB.push(p[0], p[1], p[2], n[0], n[1], n[2], col[0], col[1], col[2], 0, 1, 99, 99); };
    const cap = (cen, ring, n, flip) => {
      const b = VB.length / VF;
      vert(cen, n);
      ring.forEach((p) => vert(p, n));
      for (let s = 0; s < N; s++) {
        const s1 = (s + 1) % N;
        if (flip) IB.push(b, b + 1 + s1, b + 1 + s); else IB.push(b, b + 1 + s, b + 1 + s1);
      }
    };
    let d = dirs(A, B);
    const c0 = C(0);
    let ring = d.map((q) => [c0[0] + r * q[0], c0[1] + r * q[1], c0[2] + r * q[2]]);
    cap(c0, ring, [-t[0][0], -t[0][1], -t[0][2]], true);
    for (let i = 0; i < m; i++) {
      const cj = C(i + 1);
      let next, nA = A, nB = B;
      if (i + 1 < m) {
        const T = unit3([t[i][0] + t[i + 1][0], t[i][1] + t[i + 1][1], t[i][2] + t[i + 1][2]]);
        const kt = dot3(t[i], T);
        next = d.map((q) => {
          const s = -r * dot3(q, T) / kt;
          return [cj[0] + r * q[0] + s * t[i][0], cj[1] + r * q[1] + s * t[i][1], cj[2] + r * q[2] + s * t[i][2]];
        });
        const ax = cross3(t[i], t[i + 1]), sn = Math.hypot(ax[0], ax[1], ax[2]), cs = dot3(t[i], t[i + 1]);
        if (sn > 1e-9) {
          const k = [ax[0] / sn, ax[1] / sn, ax[2] / sn];
          const rot = (v) => {
            const kv = cross3(k, v), kd = dot3(k, v) * (1 - cs);
            return [v[0] * cs + kv[0] * sn + k[0] * kd, v[1] * cs + kv[1] * sn + k[1] * kd, v[2] * cs + kv[2] * sn + k[2] * kd];
          };
          nA = rot(A); nB = rot(B);
        }
      } else {
        next = d.map((q) => [cj[0] + r * q[0], cj[1] + r * q[1], cj[2] + r * q[2]]);
      }
      const b = VB.length / VF;
      ring.forEach((p, s) => vert(p, d[s]));
      next.forEach((p, s) => vert(p, d[s]));
      for (let s = 0; s < N; s++) {
        const s1 = (s + 1) % N;
        IB.push(b + s, b + s1, b + N + s1, b + s, b + N + s1, b + N + s);
      }
      ring = next;
      A = nA; B = nB;
      d = dirs(A, B);
    }
    cap(C(m), ring, t[m - 1], false);
  }
  function distPtSeg(px, py, ax, ay, bx, by) {
    const dx = bx - ax, dy = by - ay, L = dx * dx + dy * dy;
    const t = L > 0 ? clamp(((px - ax) * dx + (py - ay) * dy) / L, 0, 1) : 0;
    return Math.hypot(px - ax - t * dx, py - ay - t * dy);
  }

  // ---------------------------------------------------------------- 터파기 구덩이 (360 보기와 같은 식 · 관중심 터파기 · 회사 SAC 기준)
  const TR_TOL = 0.05;
  const TR_PAV = [0.40, 0.40, 0.42], TR_SOIL = [0.47, 0.33, 0.21], TR_FLOOR = [0.80, 0.72, 0.56];
  const LAY_CSS = { pav: '#45484f', fill: '#7d5634', prot: '#f0dfae', bed: '#d8b56a' };
  function sectAt(D, g, zc, ex, n, wo) {   // wo = 가시설 안 반폭 (목록에서 폭을 고친 구간 · 없으면 관경/2 + 여유)
    n = n === undefined ? TR.n : n;
    const zs = Math.min(zc - D / 2, g - 0.01), zb = zs - TR.bed, wb = wo > 0 ? wo : D / 2 + TR.margin + (ex || 0), zt = g - TR.tp;
    const wv = wb + n * Math.max(0, zt - zb);
    return zt > zs ? { zs, zb, wb, zt, wv, zm: zt, ws: wb + n * (zs - zb), n } : { zs, zb, wb, zt, wv, zm: zs, ws: wv, n };
  }
  const protTop = (x, zc, D) => Math.max(x.zs, Math.min(zc + D / 2 + TR.prot, x.zt));
  function layerPolys(X, zlo) {
    const n = X.n === undefined ? TR.n : X.n;
    const wAt = (z) => (z >= X.zt ? X.wv : X.wb + n * Math.max(0, z - X.zb));
    const band = (z0, z1) => {
      z0 = Math.max(z0, zlo);
      if (!(z1 > z0 + 1e-4)) return null;
      const r = [[wAt(z0), z0]];
      if (z0 < X.zt && X.zt < z1) r.push([wAt(X.zt), X.zt]);
      r.push([wAt(z1), z1]);
      return r.concat(r.slice().reverse().map((q) => [-q[0], q[1]]));
    };
    return [['pav', band(Math.max(X.zt, X.zb), X.g)], ['fill', band(Math.max(X.zp, X.zb), X.zt)],
      ['prot', band(X.zs, X.zp)], ['bed', band(X.zb, Math.min(X.zs, X.zt))]].filter((q) => q[1]);
  }
  const TR_UP = [0, 0, 1], TR_AUX0 = [0, 1, 99, 99];
  const TR_MAT = new Map([[TR_PAV, 1], [TR_SOIL, 2], [TR_FLOOR, 3]]);
  const SUN_SH = [0.45, -0.55];
  let trChains = null, trChainsOf = null, trSec = null, trSecKey = '';
  const TR_PID = new Map();             // 조각 (이은 줄 관 번호들 # 토막) → 번호 (다시 만들어도 같은 번호 · 그대로 둔 그물과 셰이더 목록이 맞게)
  const trPid = (k) => { let v = TR_PID.get(k); if (v === undefined) { v = TR_PID.size; TR_PID.set(k, v); } return v; };
  const trGL = () => S.pipes && S.depth && trOn() && !!TT && lines.length > 0;
  function trChainsGet() {
    if (trChains && trChainsOf === lines) return trChains;
    trChainsOf = lines;
    const ends = [];
    lines.forEach((L, i) => {
      if (L.bi.length < 2) return;
      const Pp = L.pts, b = L.bi, z = b.length - 1;
      for (const [s, v, w] of [[0, b[0], b[1]], [1, b[z], b[z - 1]]]) {
        const dx = Pp[w * 3] - Pp[v * 3], dy = Pp[w * 3 + 1] - Pp[v * 3 + 1], dl = Math.hypot(dx, dy) || 1;
        ends.push({ i: i, s: s, e: Pp[v * 3], n: Pp[v * 3 + 1], dx: dx / dl, dy: dy / dl });
      }
    });
    const grid = new Map(), gk = (x, y) => x + ',' + y, cellOf = (p) => [Math.floor(p.e / TR_TOL), Math.floor(p.n / TR_TOL)];
    ends.forEach((p, k) => { const c = gk(...cellOf(p)); if (!grid.has(c)) grid.set(c, []); grid.get(c).push(k); });
    const par = ends.map((p, k) => k);
    const root = (k) => { while (par[k] !== k) { par[k] = par[par[k]]; k = par[k]; } return k; };
    ends.forEach((p, k) => {
      const [cx, cy] = cellOf(p);
      for (let a = -1; a <= 1; a++) {
        for (let b = -1; b <= 1; b++) {
          for (const j of grid.get(gk(cx + a, cy + b)) || []) {
            if (j !== k && Math.hypot(ends[j].e - p.e, ends[j].n - p.n) <= TR_TOL) par[root(j)] = root(k);
          }
        }
      }
    });
    const groups = new Map();
    ends.forEach((p, k) => { const r = root(k); if (!groups.has(r)) groups.set(r, []); groups.get(r).push(k); });
    const link = new Int32Array(ends.length).fill(-1);
    for (const g of groups.values()) {
      const free = g.slice();
      while (free.length >= 2) {
        let best = null, bc = Infinity;
        for (let x = 0; x < free.length; x++) {
          for (let y = x + 1; y < free.length; y++) {
            const p = ends[free[x]], q = ends[free[y]], A = lines[p.i], B = lines[q.i];
            if (p.i === q.i || Math.abs(A.dia - B.dia) > 1e-3 || A.hasZ !== B.hasZ) continue;
            const c = p.dx * q.dx + p.dy * q.dy;
            if (c < bc) { bc = c; best = [x, y]; }
          }
        }
        if (!best || (g.length > 2 && bc > -0.7071)) break;
        const a = free[best[0]], b = free[best[1]];
        link[a] = b; link[b] = a;
        free.splice(best[1], 1);
        free.splice(best[0], 1);
      }
    }
    const used = new Uint8Array(ends.length >> 1), raw = [];
    const walk = (k) => {
      const nd = [], k0 = [];
      while (k >= 0 && !used[k >> 1]) {
        used[k >> 1] = 1;
        const p = ends[k], L = lines[p.i], b = p.s ? L.bi.slice().reverse() : L.bi;
        for (let j = nd.length ? 1 : 0; j < b.length; j++) { nd.push(L, b[j]); k0.push(j ? b[j - 1] : -1); }
        k = link[k ^ 1];
      }
      nd.k0 = k0;
      return nd;
    };
    for (let k = 0; k < ends.length; k++) if (link[k] < 0 && !used[k >> 1]) raw.push(walk(k));
    for (let k = 0; k < ends.length; k++) if (!used[k >> 1]) raw.push(walk(k));
    const chains = raw.filter((nd) => nd.length >= 4).map((nd) => {
      const m = nd.length / 2, Pp = new Float64Array(m * 2);
      let e0 = Infinity, e1 = -Infinity, n0 = Infinity, n1 = -Infinity;
      for (let j = 0; j < m; j++) {
        const L = nd[j * 2], k = nd[j * 2 + 1];
        Pp[j * 2] = L.pts[k * 3]; Pp[j * 2 + 1] = L.pts[k * 3 + 1];
        e0 = Math.min(e0, Pp[j * 2]); e1 = Math.max(e1, Pp[j * 2]); n0 = Math.min(n0, Pp[j * 2 + 1]); n1 = Math.max(n1, Pp[j * 2 + 1]);
      }
      const ids = [...new Set(nd.filter((x, j) => !(j & 1)).map((L) => L.src))];
      return { nd: nd, k0: nd.k0, m: m, P: Pp, D: nd[0].dia, ids: ids, e0, e1, n0, n1, ext: [true, true], wall: [true, true], jn: [null, null] };
    });
    const dPoly = (x, y, c) => {
      let d = Infinity;
      for (let j = 0; j + 1 < c.m; j++) d = Math.min(d, distPtSeg(x, y, c.P[j * 2], c.P[j * 2 + 1], c.P[j * 2 + 2], c.P[j * 2 + 3]));
      return d;
    };
    for (const c of chains) {
      for (const sd of [0, 1]) {
        const j = sd ? c.m - 1 : 0, x = c.P[j * 2], y = c.P[j * 2 + 1];
        let touch = false, wider = true;
        for (const o of chains) {
          if (x < o.e0 - TR_TOL || x > o.e1 + TR_TOL || y < o.n0 - TR_TOL || y > o.n1 + TR_TOL) continue;
          if (o === c) {
            const jj = sd ? 0 : c.m - 1;
            if (c.m > 2 && Math.hypot(c.P[jj * 2] - x, c.P[jj * 2 + 1] - y) <= TR_TOL) { touch = true; wider = false; }
            continue;
          }
          if (dPoly(x, y, o) <= TR_TOL) { touch = true; if (o.D >= c.D - 1e-3) wider = false; }
          for (const os of [0, 1]) { const oj = os ? o.m - 1 : 0; if (!c.jn[sd] && Math.hypot(o.P[oj * 2] - x, o.P[oj * 2 + 1] - y) <= TR_TOL) c.jn[sd] = { o: o, s: os }; }   // 끝끼리 맞닿음 (관경이 다른 이음)
        }
        c.ext[sd] = !touch;
        c.wall[sd] = !touch || wider;
      }
    }
    trChains = chains;
    return chains;
  }
  function trSecGet() {
    const ch = trChainsGet();
    const key = [TR.tp, TR.n, TR.margin, TR.bed, TR.prot, S.cover, DEM ? '' : HM.ver, gdKey()].join('|');
    if (trSec && trSecKey === key && trSec.of === ch) return trSec;
    trSecKey = key;
    const out = [], ext = Math.max(TR.margin, 0.05);
    for (const c of ch) {
      const m = c.m, Pp = c.P, D = c.D;
      const tx = new Float64Array(m - 1), ty = new Float64Array(m - 1);
      for (let j = 0; j + 1 < m; j++) {
        const dx = Pp[j * 2 + 2] - Pp[j * 2], dy = Pp[j * 2 + 3] - Pp[j * 2 + 1], l = Math.hypot(dx, dy) || 1;
        tx[j] = dx / l; ty[j] = dy / l;
      }
      const lxj = new Float64Array(m), lyj = new Float64Array(m), gj = new Float64Array(m), zj = new Float64Array(m);
      for (let j = 0; j < m; j++) {
        const a = Math.max(0, j - 1), b = Math.min(m - 2, j);
        let qx = -ty[a] - ty[b], qy = tx[a] + tx[b];
        const ql = Math.hypot(qx, qy);
        if (ql < 1e-6) { qx = -ty[b]; qy = tx[b]; } else {
          qx /= ql; qy /= ql;
          const k = 1 / Math.max(-qx * ty[b] + qy * tx[b], 0.3);
          qx *= k; qy *= k;
        }
        lxj[j] = qx; lyj[j] = qy;
        const L = c.nd[j * 2], k = c.nd[j * 2 + 1];
        gj[j] = gAt(L, k); zj[j] = zcAt(L, k);
      }
      // 하천 구간 (river.js): 추진 = 터파기 없음 (띠를 끊음 · 끊긴 끝 = 끝벽) · 횡단 (개착) = 관 깊이를 하천 깊이로 (구간 끝 = 단차)
      let Vv, pc;
      const pieces = [], fresh = () => { Vv = { PE: [], PN: [], LX: [], LY: [], TX: [], TY: [], G: [], ZC: [], ST: [], SR: [], SW: [] }; pc = []; };
      fresh();
      // SR = 관 번호 (점 v−1 → v 칸이 어느 관 것인지 · AI 부대공 «이 관» 수량)
      const put = (q, dx, dy, st, sr, sw) => {   // sw = 가시설 안 반폭 (폭 고친 구간 · 아니면 0)
        Vv.PE.push(q[0]); Vv.PN.push(q[1]); Vv.LX.push(q[2]); Vv.LY.push(q[3]); Vv.G.push(q[4]); Vv.ZC.push(q[5]);
        Vv.TX.push(dx); Vv.TY.push(dy); Vv.ST.push(st); Vv.SR.push(sr); Vv.SW.push(sw || 0);
      };
      const cut = (tail) => { if (Vv.PE.length >= 2) pieces.push({ Vv: Vv, pc: pc, head: !pieces.length && !cut.any, tail: tail }); cut.any = true; fresh(); };
      cut.any = false;
      const withZ = (q, rz) => (rz == null ? q : [q[0], q[1], q[2], q[3], q[4], rz]);
      let last = null;
      for (let j = 1; j < m; j++) {
        const L = c.nd[j * 2], sa = L.cum[c.k0[j]], sb = L.cum[c.nd[j * 2 + 1]], dx = tx[j - 1], dy = ty[j - 1];
        const rp = L.river && L.river.length ? rvPlans(L) : [];
        const ts = [0, 1];
        if ((L.shore.length || rp.length) && Math.abs(sb - sa) > 1e-9) {
          const lo = Math.min(sa, sb), hi = Math.max(sa, sb);
          for (const q of L.shore.concat(rp)) for (const s of [q.a, q.b, q.ta, q.tb]) if (Number.isFinite(s) && s > lo + 1e-6 && s < hi - 1e-6) ts.push((s - sa) / (sb - sa));
          ts.sort((x, y) => x - y);
        }
        const at = (t) => (t <= 0 ? [Pp[j * 2 - 2], Pp[j * 2 - 1], lxj[j - 1], lyj[j - 1], gj[j - 1], zj[j - 1]]
          : t >= 1 ? [Pp[j * 2], Pp[j * 2 + 1], lxj[j], lyj[j], gj[j], zj[j]]
            : [Pp[j * 2 - 2] + (Pp[j * 2] - Pp[j * 2 - 2]) * t, Pp[j * 2 - 1] + (Pp[j * 2 + 1] - Pp[j * 2 - 1]) * t, -dy, dx,
              gj[j - 1] + (gj[j] - gj[j - 1]) * t, zj[j - 1] + (zj[j] - zj[j - 1]) * t]);
        for (let i = 0; i + 1 < ts.length; i++) {
          const t0 = ts[i], t1 = ts[i + 1];
          if (t1 - t0 < 1e-9) continue;
          const sm = sa + (sb - sa) * (t0 + t1) / 2, rq = rp.length ? rvAt(rp, sm) : null;
          if (rq && rq.k === 'jack') { cut(false); last = null; continue; }      // 추진 · 수직구 자리 = 터파기 없음 (끊긴 끝 = 수직구 바깥 벽 앞 마구리)
          const rz = rq && Number.isFinite(rq.zc) ? rq.zc : null;
          const q = L.shore.length ? shoreAt(L, sm) : null, st = q ? q.t : '', sw = q && q.w ? q.w / 2 : 0, key = st + '|' + sw + (rz == null ? '' : '|' + rz);
          if (!last) put(withZ(at(t0), rz), dx, dy, st, L.src, sw);
          else if (last.key !== key) put(withZ(last.raw, rz), dx, dy, st, L.src, sw);
          const raw = at(t1), e = withZ(raw, rz);
          put(e, dx, dy, st, L.src, sw);
          last = { raw: raw, key: key };
          if (q) pc.push({ va: Vv.PE.length - 2, ls0: sa + (sb - sa) * t0, ls1: sa + (sb - sa) * t1, a: q.a, b: q.b, t: st, emb: shEmb(q), pitch: q.pitch || SHORE_PITCH });
        }
      }
      cut(true);
      for (const pz of pieces) {
        const W = pz.Vv, n = W.PE.length, F = () => new Float64Array(n);
        const E = Float64Array.from(W.PE), N = Float64Array.from(W.PN), ZM = F(), ZS = F(), WV = F(), WS = F(), WB = F();
        for (let v = 0; v < n; v++) {
          const x = sectAt(D, W.G[v], W.ZC[v], 0, W.ST[v] ? 0 : undefined, W.SW[v]);
          ZS[v] = x.zs; WV[v] = x.wv; ZM[v] = x.zm; WS[v] = x.ws; WB[v] = x.wb;
        }
        const ex0 = pz.head && c.ext[0], ex1 = pz.tail && c.ext[1];
        if (ex0) { E[0] -= W.TX[0] * ext; N[0] -= W.TY[0] * ext; }
        if (ex1) { E[n - 1] += W.TX[n - 1] * ext; N[n - 1] += W.TY[n - 1] * ext; }
        const pad = ext + 10;
        out.push({ c, m: n, D: D, E, N, LX: W.LX, LY: W.LY, TX: W.TX, TY: W.TY, G: W.G, ST: W.ST, SR: W.SR, wall: [pz.head ? c.wall[0] : true, pz.tail ? c.wall[1] : true], head: pz.head, tail: pz.tail, jn: [false, false],
          ZM, ZS, WV, WS, WB, pc: pz.pc, e0: c.e0 - pad, e1: c.e1 + pad, n0: c.n0 - pad, n1: c.n1 + pad,
          pid: trPid(c.ids.join(',') + '#' + pieces.indexOf(pz)), ex: [ex0 ? ext : 0, ex1 ? ext : 0] });   // pid = 합집합 조각 번호 (그물 · 셰이더 같은 값) · ex = 그림만 더 판 끝
      }
    }
    // 관경이 다른 관이 끝끼리 맞닿은 자리 (JACK 1215 «구경 변경 부분 터파기 · 점용 영역 깨짐»): 예전엔 두 터파기가 각자 관 끝에서 반듯이 끊겨
    //   꺾인 자리에 쐐기 틈 + 가로벽이 남았음 → 서로 상대 반폭 × tan(꺾인 각 / 2) + 3 cm 만큼 더 파서 겹치게 (그림만 · ex 에 더함) → 합집합이 안쪽 벽을 지움
    for (const T of out) {
      for (const sd of [0, 1]) {
        const jn = (sd ? T.tail : T.head) && T.c.jn[sd];
        if (!jn) continue;
        const O = out.find((x) => x.c === jn.o && (jn.s ? x.tail : x.head));
        if (!O) continue;
        const a = sd ? T.m - 1 : 0, b = jn.s ? O.m - 1 : 0, sg = sd ? 1 : -1, og = jn.s ? -1 : 1;
        const cs = clamp(T.TX[a] * sg * O.TX[b] * og + T.TY[a] * sg * O.TY[b] * og, -1, 1);
        const len = Math.min(O.WV[b] * Math.min(1, Math.sqrt((1 - cs) / (1 + cs + 1e-9))) + 0.03, 3);
        T.E[a] += T.TX[a] * sg * len; T.N[a] += T.TY[a] * sg * len; T.ex[sd] += len; T.wall[sd] = true; T.jn[sd] = true;
      }
    }
    out.of = ch;
    trSec = out;
    return out;
  }
  function trStaticSig(sel) {
    let s = '';
    for (const c of trChainsGet()) {
      if (c.ids.indexOf(sel) < 0) s += c.ids.join(',') + ':' + (+c.ext[0]) + (+c.ext[1]) + (+c.wall[0]) + (+c.wall[1]) + ';';
    }
    return s;
  }
  const SH_PANEL = [0.56, 0.6, 0.64], SH_YEL = [0.88, 0.66, 0.13], SH_HP = [0.34, 0.34, 0.35], SH_SHEET = [0.36, 0.35, 0.33], SH_WOOD = [0.52, 0.37, 0.22];
  const BOX_F = [[0, 1, 2, 3], [4, 5, 6, 7], [0, 1, 5, 4], [1, 2, 6, 5], [2, 3, 7, 6], [3, 0, 4, 7]];
  const SHORE_IN = { panel: 0.1, hpile: 0.03, sheet: 0.16 };
  const waleFits = (wb, D, t) => t !== 'panel' && wb - SHORE_IN[t] - 0.2 >= D / 2 + 0.15;
  function strutZ(g, zs, D) {
    const lo = zs + D + 0.25, z1 = Math.max(g - 0.6, lo), out = [];
    if (z1 > g - 0.15) return out;
    out.push(z1);
    if (g - zs > 2.5) { const z2 = Math.max(lo, zs + 0.9); if (z1 - z2 >= 0.8) out.push(z2); }
    return out;
  }
  // 3D 모델 높이 지도 (위에서 본 가장 높은 면 · 관로 범위 · 모델을 다 읽은 뒤 한 번): 구덩이 벽을 그 자리 모델 면까지만 올림
  const HM = { ver: 0, z: null, x0: 0, y0: 0, cell: 1, n: 0 };
  function hmSync() {
    if (!mesh || !mesh.done || !fext) return;
    let bb = dcBox(true);
    if (!bb) return;
    if (HM.z && HM.of === mesh && bb[0] + 15 >= HM.x0 && bb[1] + 15 >= HM.y0 && bb[2] - 15 <= HM.x0 + HM.n * HM.cell && bb[3] - 15 <= HM.y0 + HM.n * HM.cell) return;
    HM.of = mesh;
    bb = [bb[0] - 30, bb[1] - 30, bb[2] + 30, bb[3] + 30];        // 끌어 옮겨도 자주 다시 안 만들게
    const W = bb[2] - bb[0], cell = Math.max(0.25, W / 1536), n = Math.ceil(W / cell), S2 = n * cell;
    const zlo = mesh.meta.min[2] - 5, zhi = mesh.meta.max[2] + 5, zr = zhi - zlo, cx = (bb[0] + bb[2]) / 2, cy = (bb[1] + bb[3]) / 2;
    const fb = gl.createFramebuffer(), tx = gl.createTexture(), dp = gl.createRenderbuffer();
    gl.bindTexture(gl.TEXTURE_2D, tx); gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA32F, n, n, 0, gl.RGBA, gl.FLOAT, null);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
    gl.bindRenderbuffer(gl.RENDERBUFFER, dp); gl.renderbufferStorage(gl.RENDERBUFFER, gl.DEPTH_COMPONENT24, n, n);
    gl.bindFramebuffer(gl.FRAMEBUFFER, fb); gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, tx, 0);
    gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.RENDERBUFFER, dp);
    gl.viewport(0, 0, n, n);
    gl.colorMask(true, true, true, true); gl.depthMask(true);
    gl.clearBufferfv(gl.COLOR, 0, [0, 0, 0, -1]); gl.clear(gl.DEPTH_BUFFER_BIT);
    gl.enable(gl.DEPTH_TEST); gl.depthFunc(gl.LESS); gl.disable(gl.BLEND); gl.disable(gl.STENCIL_TEST); gl.disable(gl.CULL_FACE);
    const M = [2 / S2, 0, 0, 0, 0, 2 / S2, 0, 0, 0, 0, -2 / zr, 0, -cx * 2 / S2, -cy * 2 / S2, (zlo + zhi) / zr, 1];   // 위에서 · 높은 면이 앞
    gl.useProgram(PICK.p); gl.uniformMatrix4fv(PICK.u.M, false, M); gl.uniform1f(PICK.u.id, 0);
    for (const p of mesh.parts) { gl.bindVertexArray(p.vao); gl.drawArrays(gl.TRIANGLES, 0, p.n); }
    const px = new Float32Array(n * n * 4);
    gl.readPixels(0, 0, n, n, gl.RGBA, gl.FLOAT, px);
    gl.bindFramebuffer(gl.FRAMEBUFFER, null); gl.bindVertexArray(null);
    gl.deleteFramebuffer(fb); gl.deleteTexture(tx); gl.deleteRenderbuffer(dp);
    const z = new Float32Array(n * n);
    for (let i = 0; i < n * n; i++) z[i] = px[i * 4 + 3] < 0 ? NaN : px[i * 4 + 2];
    Object.assign(HM, { z: z, x0: cx - S2 / 2, y0: cy - S2 / 2, cell: cell, n: n });
    HM.ver++;
  }
  function hmMax(x, y, r) {                    // 세계 (x, y) 둘레 r m 안 모델 면 가장 높은 곳 (세계 z · 없으면 NaN)
    if (!HM.z) return NaN;
    const c = HM.cell, n = HM.n;
    const i0 = Math.max(0, Math.floor((x - r - HM.x0) / c)), i1 = Math.min(n - 1, Math.floor((x + r - HM.x0) / c));
    const j0 = Math.max(0, Math.floor((y - r - HM.y0) / c)), j1 = Math.min(n - 1, Math.floor((y + r - HM.y0) / c));
    let m = -Infinity;
    for (let j = j0; j <= j1; j++) for (let i = i0; i <= i1; i++) { const v = HM.z[j * n + i]; if (v > m) m = v; }
    return m > -Infinity ? m : NaN;
  }
  // 벽 꼭대기를 땅 g 위로 올릴 만큼 (관로 좌표 · 그 자리 모델 면 − g + 0.1 · 0 ~ 3 m · 높이 지도 없으면 WALL_UP)
  function wallUp(e, n, g) {
    if (GD_READY && Number.isFinite(gdHAt(e, n))) return 0.1;            // 부지정지 범위 안: 보이는 면 = 정지면 (= g) → 벽을 더 올리지 않음
    if (DT.on) { const z = demP(e, n); return Number.isFinite(z) ? clamp(z - g + 0.1, 0, 3) : WALL_UP; }   // 맨땅 보기: 보이는 면 = 땅 그물
    const m = hmMax(e + TX, n + TY, 0.35);
    return Number.isFinite(m) ? clamp(m - TZ - g + 0.1, 0, 3) : WALL_UP;
  }
  const upAt = (T, j, w) => wallUp(T.E[j] + T.LX[j] * w, T.N[j] + T.LY[j] * w, T.G[j]);
  // 구덩이 그물 (360 pitMesh · 벽 · 끝벽은 그 자리 3D 모델 면까지 더 = 모델 면이 매끈한 땅보다 높은 곳에서 벽 윗부분이 비지 않게)
  function pitMesh(o) {
    const VB = [], OI = [], II = [], SI = [];
    let tag = 0;                                // 안쪽 면 재질 덧값 = 32 × (조각 + 1) · 마구리 + 16 (셰이더 합집합 · 가시설은 안 자름)
    const vtx = (p, nr, c, x) => { VB.push(p[0], p[1], p[2], nr[0], nr[1], nr[2], c[0], c[1], c[2], x[0], x[1], x[2], x[3]); };
    const pt = (T, j, w, z) => [T.E[j] + T.LX[j] * w - o[0], T.N[j] + T.LY[j] * w - o[1], z - o[2]];
    const dk = (T, j, z) => 1 - 0.35 * clamp((T.G[j] - z) / Math.max(T.G[j] - T.ZS[j], 1e-3), 0, 1);
    const face = (ps, hint, base, sh, to, lat, mat) => {
      let nr;
      if (ps.length === 4) {
        const d1 = [ps[2][0] - ps[0][0], ps[2][1] - ps[0][1], ps[2][2] - ps[0][2]];
        const d2 = [ps[3][0] - ps[1][0], ps[3][1] - ps[1][1], ps[3][2] - ps[1][2]];
        nr = cross3(d1, d2);
      } else {
        nr = [0, 0, 0];
        for (let i = 0; i < ps.length; i++) {
          const a = ps[i], b = ps[(i + 1) % ps.length];
          nr[0] += (a[1] - b[1]) * (a[2] + b[2]); nr[1] += (a[2] - b[2]) * (a[0] + b[0]); nr[2] += (a[0] - b[0]) * (a[1] + b[1]);
        }
      }
      const l = Math.hypot(nr[0], nr[1], nr[2]);
      if (l < 1e-9) return;
      const sg = dot3(nr, hint) < 0 ? -1 / l : 1 / l;
      nr = [nr[0] * sg, nr[1] * sg, nr[2] * sg];
      const b = VB.length / VF, out = to || II, mt = (mat || TR_MAT.get(base) || 7) + (out === II ? tag : 0);
      ps.forEach((p, i) => { vtx(p, nr, base, [mt, sh[i], lat ? lat[i][0] : 99, lat ? lat[i][1] : 99]); });
      for (let i = 1; i + 1 < ps.length; i++) out.push(b, b + i, b + i + 1);
    };
    const seg = (T, a, b) => {
      const zl = Math.abs(T.E[b] - T.E[a]) + Math.abs(T.N[b] - T.N[a]) < 1e-9;
      const sd = T.WV[a] > T.WV[b] ? -1 : 1, step = zl ? [sd * T.TX[b], sd * T.TY[b], 0] : null;
      if (!zl) {
        const ob = VB.length / VF;
        [pt(T, a, T.WV[a], T.G[a]), pt(T, b, T.WV[b], T.G[b]), pt(T, b, -T.WV[b], T.G[b]), pt(T, a, -T.WV[a], T.G[a])].forEach((p) => vtx(p, TR_UP, TR_UP, TR_AUX0));
        OI.push(ob, ob + 1, ob + 2, ob, ob + 2, ob + 3);
      }
      for (const sg of [1, -1]) {
        const hint = step || [-sg * T.LX[a], -sg * T.LY[a], 0];
        const ta = pt(T, a, sg * T.WV[a], T.G[a]), tb = pt(T, b, sg * T.WV[b], T.G[b]);
        const ua = pt(T, a, sg * T.WV[a], T.G[a] + upAt(T, a, sg * T.WV[a])), ub = pt(T, b, sg * T.WV[b], T.G[b] + upAt(T, b, sg * T.WV[b]));
        const ma = pt(T, a, sg * T.WV[a], T.ZM[a]), mb = pt(T, b, sg * T.WV[b], T.ZM[b]);
        const ba = pt(T, a, sg * T.WS[a], T.ZS[a]), bb = pt(T, b, sg * T.WS[b], T.ZS[b]);
        face([ua, ub, tb, ta], hint, TR_PAV, [1, 1, 1, 1]);
        face([ta, tb, mb, ma], hint, TR_PAV, [dk(T, a, T.G[a]), dk(T, b, T.G[b]), dk(T, b, T.ZM[b]), dk(T, a, T.ZM[a])]);
        face([ma, mb, bb, ba], hint, TR_SOIL, [dk(T, a, T.ZM[a]), dk(T, b, T.ZM[b]), dk(T, b, T.ZS[b]), dk(T, a, T.ZS[a])]);
      }
      if (zl) return;
      const lat = (j) => { const w = T.WS[j], i = w - Math.min(0.12, 0.3 * w); return [w, i, -i, -w]; };
      const la = lat(a), lb = lat(b), ao = [0.7, 0.82, 0.82, 0.7], r = Math.max(T.D / 2, 0.01);
      const sl = (j) => (SUN_SH[0] * T.LX[j] + SUN_SH[1] * T.LY[j]) / (Math.hypot(T.LX[j], T.LY[j]) || 1);
      const qa = (w) => [w / r, w / r - sl(a)], qb = (w) => [w / r, w / r - sl(b)];
      for (let q = 0; q < 3; q++) {
        face([pt(T, a, la[q], T.ZS[a]), pt(T, b, lb[q], T.ZS[b]), pt(T, b, lb[q + 1], T.ZS[b]), pt(T, a, la[q + 1], T.ZS[a])],
          TR_UP, TR_FLOOR, [ao[q], ao[q], ao[q + 1], ao[q + 1]], null, [qa(la[q]), qb(lb[q]), qb(lb[q + 1]), qa(la[q + 1])]);
      }
    };
    const endWall = (T, j, hint) => {
      const Pw = (w, z) => pt(T, j, w, z);
      if (tag) tag += 16;
      face([Pw(T.WV[j], T.G[j] + upAt(T, j, T.WV[j])), Pw(T.WV[j], T.G[j]), Pw(-T.WV[j], T.G[j]), Pw(-T.WV[j], T.G[j] + upAt(T, j, -T.WV[j]))], hint, TR_PAV, [1, 1, 1, 1]);
      face([Pw(T.WV[j], T.G[j]), Pw(T.WV[j], T.ZM[j]), Pw(-T.WV[j], T.ZM[j]), Pw(-T.WV[j], T.G[j])], hint, TR_PAV,
        [dk(T, j, T.G[j]), dk(T, j, T.ZM[j]), dk(T, j, T.ZM[j]), dk(T, j, T.G[j])]);
      face([Pw(T.WV[j], T.ZM[j]), Pw(T.WS[j], T.ZS[j]), Pw(-T.WS[j], T.ZS[j]), Pw(-T.WV[j], T.ZM[j])], hint, TR_SOIL,
        [dk(T, j, T.ZM[j]), dk(T, j, T.ZS[j]), dk(T, j, T.ZS[j]), dk(T, j, T.ZM[j])]);
      if (tag) tag -= 16;
    };
    const shore = (T, j, p) => {
      const ax = T.E[j], ay = T.N[j], dx = T.E[j + 1] - ax, dy = T.N[j + 1] - ay, len = Math.hypot(dx, dy);
      if (len < 1e-6 || Math.abs(p.ls1 - p.ls0) < 1e-6) return;
      const nx = -dy / len, ny = dx / len, lo = Math.min(p.ls0, p.ls1), hi = Math.max(p.ls0, p.ls1), D = T.D;
      const fOf = (s) => (s - p.ls0) / (p.ls1 - p.ls0), du = (m) => m / len;
      const lin = (A, f) => A[j] + (A[j + 1] - A[j]) * f, gf = (f) => lin(T.G, f), zsf = (f) => lin(T.ZS, f);
      const zv = (v, f) => (typeof v === 'function' ? v(f) : v);
      const P3 = (q) => { const w = q[1] * (lin(T.WB, q[0]) - q[2]); return [ax + dx * q[0] + nx * w - o[0], ay + dy * q[0] + ny * w - o[1], q[3] - o[2]]; };
      const box = (cs, col, mat) => {
        const ps = cs.map(P3);
        const gz = cs.map((q) => gf(q[0]));
        const sh = cs.map((q, i) => (q[3] >= gz[i] ? 1 : 1 - 0.32 * clamp((gz[i] - q[3]) / Math.max(gz[i] - zsf(q[0]), 1e-3), 0, 1)));
        const cen = [0, 1, 2].map((k) => ps.reduce((s, q) => s + q[k], 0) / 8);
        for (const F of BOX_F) {
          const fp = F.map((i) => ps[i]), fc = [0, 1, 2].map((k) => fp.reduce((s, q) => s + q[k], 0) / 4 - cen[k]);
          face(fp, fc, col, F.map((i) => sh[i]), SI, F.map((i) => [99, gz[i]]), mat);
        }
      };
      const wbox = (f0, f1, sg, d0, d1, z0, z1, col, mat) => box([
        [f0, sg, d0, zv(z0, f0)], [f1, sg, d0, zv(z0, f1)], [f1, sg, d1, zv(z0, f1)], [f0, sg, d1, zv(z0, f0)],
        [f0, sg, d0, zv(z1, f0)], [f1, sg, d0, zv(z1, f1)], [f1, sg, d1, zv(z1, f1)], [f0, sg, d1, zv(z1, f0)]], col, mat);
      const xbox = (f0, f1, d, z0, z1, col, mat) => box([
        [f0, 1, d, z0], [f1, 1, d, z0], [f1, -1, d, z0], [f0, -1, d, z0],
        [f0, 1, d, z1], [f1, 1, d, z1], [f1, -1, d, z1], [f0, -1, d, z1]], col, mat);
      const inS = (s, last) => s >= lo - 1e-6 && (s < hi - 1e-6 || (last && s <= hi + 1e-6));
      const rnd = (k) => { const x = Math.sin(k * 12.9898 + p.a * 78.233) * 43758.5453; return x - Math.floor(x); };
      const wf = waleFits(Math.min(T.WB[j], T.WB[j + 1]), D, p.t), din = SHORE_IN[p.t];
      const levels = (f) => strutZ(gf(f), zsf(f), D);
      if (wf) for (const z of levels(fOf((lo + hi) / 2))) for (const sg of [1, -1]) wbox(fOf(lo), fOf(hi), sg, din, din + 0.2, z - 0.1, z + 0.1, SH_HP, 10);
      const strut = (s, w, col, mat) => {
        const f = fOf(s), d = wf ? din + 0.2 : din;
        for (const z of levels(f)) {
          xbox(f - du(w / 2), f + du(w / 2), d, z - w / 2, z + w / 2, col, mat);
          if (!wf) for (const sg of [1, -1]) wbox(f - du(0.15), f + du(0.15), sg, d, d + 0.025, z - 0.15, z + 0.15, col, mat);
        }
      };
      if (p.t === 'panel') {
        const M = 2.5, TH = SHORE_IN.panel, top = (f) => gf(f) + 0.1;
        for (let k = Math.floor((lo - p.a) / M + 1e-9); p.a + k * M < hi - 1e-6; k++) {
          const m0 = p.a + k * M, m1 = Math.min(m0 + M, p.b), s0 = Math.max(m0, lo), s1 = Math.min(m1, hi);
          if (s1 - s0 < 1e-4) continue;
          const j0 = Math.abs(s0 - m0) < 1e-6, j1 = Math.abs(s1 - m1) < 1e-6;
          const f0 = fOf(s0 + (j0 ? 0.012 : 0)), f1 = fOf(s1 - (j1 ? 0.012 : 0));
          const deep = Math.max(gf(f0) - zsf(f0), gf(f1) - zsf(f1)) > 2.7, mid = (f) => zsf(f) + 2.4;
          for (const sg of [1, -1]) {
            if (deep) { wbox(f0, f1, sg, 0, TH, zsf, mid, SH_PANEL, 8); wbox(f0, f1, sg, 0, TH, (f) => mid(f) + 0.03, top, SH_PANEL, 8); } else wbox(f0, f1, sg, 0, TH, zsf, top, SH_PANEL, 8);
            const r0 = fOf(s0 + (j0 ? 0.09 : 0)), r1 = fOf(s1 - (j1 ? 0.09 : 0));
            for (let z = 0.45; z + 0.07 < Math.min(gf(f0) - zsf(f0), gf(f1) - zsf(f1)); z += 0.6) {
              wbox(r0, r1, sg, TH, TH + 0.035, (f) => zsf(f) + z, (f) => zsf(f) + z + 0.07, SH_PANEL, 8);
            }
            if (j0) wbox(f0, fOf(s0 + 0.07), sg, 0, TH + 0.045, zsf, top, SH_PANEL, 8);
            if (j1) wbox(fOf(s1 - 0.07), f1, sg, 0, TH + 0.045, zsf, top, SH_PANEL, 8);
          }
          const sc = (m0 + m1) / 2;
          if (inS(sc, false)) strut(sc, 0.12, SH_YEL, 12);
        }
      } else if (p.t === 'hpile') {
        const nP = Math.max(1, Math.round((p.b - p.a) / (p.pitch || SHORE_PITCH))), sp = (p.b - p.a) / nP, fw = du(0.15);
        for (let k = 0; k <= nP; k++) {
          const s = p.a + k * sp;
          if (!inS(s, k === nP)) continue;
          const f = fOf(s), z0 = zsf(f) - (p.emb || 0), z1 = gf(f) + 0.2;   // 근입 = 바닥 아래
          for (const sg of [1, -1]) {
            wbox(f - fw, f + fw, sg, 0.01, 0.03, z0, z1, SH_HP, 10);
            wbox(f - fw, f + fw, sg, -0.27, -0.25, z0, z1, SH_HP, 10);
            wbox(f - du(0.0075), f + du(0.0075), sg, -0.25, 0.01, z0, z1, SH_HP, 10);
          }
        }
        for (let k = 0; k < nP; k++) {
          const b0 = Math.max(p.a + k * sp + 0.11, lo), b1 = Math.min(p.a + (k + 1) * sp - 0.11, hi);
          if (b1 - b0 < 1e-3) continue;
          for (const sg of [1, -1]) {
            const t = 0.9 + 0.2 * rnd(k * 2 + (sg > 0 ? 1 : 0));
            wbox(fOf(b0), fOf(b1), sg, -0.07, 0.01, zsf, gf, [SH_WOOD[0] * t, SH_WOOD[1] * t, SH_WOOD[2] * t], 9);
          }
        }
        for (let k = 1; k <= Math.max(1, nP - 1); k += 2) {
          const s = nP === 1 ? (p.a + p.b) / 2 : p.a + k * sp;
          if (inS(s, false)) strut(s, 0.2, SH_HP, 10);
        }
      } else {
        const PT = 0.8, T2 = 0.006, d0 = 0.01, d1 = SHORE_IN.sheet, prof = [[0, d0], [0.25, d0], [0.4, d1], [0.65, d1], [0.8, d0]];
        for (let k = Math.floor((lo - p.a) / PT + 1e-9); p.a + k * PT < hi - 1e-6; k++) {
          for (let i = 0; i + 1 < prof.length; i++) {
            const u0 = p.a + k * PT + prof[i][0], u1 = p.a + k * PT + prof[i + 1][0], c0 = Math.max(u0, lo, p.a), c1 = Math.min(u1, hi, p.b);
            if (c1 - c0 < 1e-4) continue;
            const dAt = (u) => prof[i][1] + (prof[i + 1][1] - prof[i][1]) * (u - u0) / (u1 - u0), e0 = dAt(c0), e1 = dAt(c1);
            const f0 = fOf(c0), f1 = fOf(c1), z0 = (f) => zsf(f) - (p.emb || 0), z1 = (f) => gf(f) + 0.3;   // 근입 = 바닥 아래
            for (const sg of [1, -1]) {
              box([[f0, sg, e0 - T2, z0(f0)], [f1, sg, e1 - T2, z0(f1)], [f1, sg, e1 + T2, z0(f1)], [f0, sg, e0 + T2, z0(f0)],
                [f0, sg, e0 - T2, z1(f0)], [f1, sg, e1 - T2, z1(f1)], [f1, sg, e1 + T2, z1(f1)], [f0, sg, e0 + T2, z1(f0)]], SH_SHEET, 11);
              const tq = [[f0, sg, 0, gf(f0)], [f1, sg, 0, gf(f1)], [f1, sg, e1 - T2, gf(f1)], [f0, sg, e0 - T2, gf(f0)]];
              face(tq.map(P3), TR_UP, TR_PAV, [1, 1, 1, 1], SI, tq.map((q) => [99, q[3]]));
            }
          }
        }
        const nS = Math.max(1, Math.round((p.b - p.a) / 3.2));
        for (let k = 0; k < nS; k++) {
          const s = p.a + (k + 0.5) * (p.b - p.a) / nS;
          if (inS(s, false)) strut(s, 0.2, SH_HP, 10);
        }
      }
    };
    return {
      seg, endWall, shore, tag: (v) => { tag = v; },
      done: () => ({ o: o, v: Float32Array.from(VB), i: Uint32Array.from(OI.concat(II, SI)), no: OI.length, ns: SI.length }),
    };
  }
  // 끝 마구리 = 늘 그림 (다른 관에 닿은 끝도): 다른 터파기 부피 안에 든 부분은 셰이더가 버림 → 분기 · 맞닿은 끝은 뚫리고 더 깊은 쪽 벽만 남음
  function buildTrench(use) {
    const o = MO.slice(), B = pitMesh(o);
    for (const T of trSecGet()) {
      if (!use(T.c)) continue;
      const m = T.m;
      B.tag(32 * (T.pid + 1));
      for (let j = 0; j + 1 < m; j++) {
        B.seg(T, j, j + 1);
        if (j === 0) B.endWall(T, 0, unit3([T.E[1] - T.E[0], T.N[1] - T.N[0], 0]));
        if (j === m - 2) B.endWall(T, m - 1, unit3([T.E[m - 2] - T.E[m - 1], T.N[m - 2] - T.N[m - 1], 0]));
      }
      B.tag(0);
      for (const p of T.pc) B.shore(T, p.va, p);
    }
    return B.done();
  }
  // 구덩이 기둥 (스텐실 z-fail): 마디마다 지표 띠 (±wv) 네모를 바닥 아래 VOL_DN ~ 땅 위 VOL_UP 로 세운 닫힌 기둥 (바깥 법선 · 반시계)
  function volMesh(use) {
    const o = MO.slice(), VB = [], IB = [];
    const vtx = (q, z) => { VB.push(q[0] - o[0], q[1] - o[1], z - o[2], 0, 0, 1, 0, 0, 0, 0, 0, 0, 0); return VB.length / VF - 1; };
    for (const T of trSecGet()) {
      if (!use(T.c)) continue;
      for (let j = 0; j + 1 < T.m; j++) {
        if (Math.abs(T.E[j + 1] - T.E[j]) + Math.abs(T.N[j + 1] - T.N[j]) < 1e-9) continue;
        const c = (k, w) => [T.E[k] + T.LX[k] * w, T.N[k] + T.LY[k] * w];
        const q = [c(j, T.WV[j]), c(j + 1, T.WV[j + 1]), c(j + 1, -T.WV[j + 1]), c(j, -T.WV[j])];
        let ar = 0;
        for (let i = 0; i < 4; i++) { const a = q[i], b = q[(i + 1) % 4]; ar += a[0] * b[1] - b[0] * a[1]; }
        if (Math.abs(ar) < 1e-6) continue;
        if (ar < 0) q.reverse();
        const cr = q.map((b, i) => { const a = q[(i + 3) % 4], d = q[(i + 1) % 4]; return (b[0] - a[0]) * (d[1] - b[1]) - (b[1] - a[1]) * (d[0] - b[0]); });
        const neg = cr.filter((v) => v < 0).length;
        if (neg > 1) continue;                                   // 꼬인 네모 (급한 굽이의 짧은 마디) 는 뺌
        const r = neg ? cr.findIndex((v) => v < 0) : 0;           // 오목하면 그 꼭짓점에서 나눔
        const zlo = Math.min(T.ZS[j], T.ZS[j + 1]) - TR.bed - VOL_DN, zhi = Math.max(T.G[j], T.G[j + 1]) + VOL_UP;
        const b = q.map((p) => vtx(p, zlo)), t = q.map((p) => vtx(p, zhi)), I = (i) => (r + i) % 4;
        IB.push(t[I(0)], t[I(1)], t[I(2)], t[I(0)], t[I(2)], t[I(3)]);
        IB.push(b[I(0)], b[I(2)], b[I(1)], b[I(0)], b[I(3)], b[I(2)]);
        for (let i = 0; i < 4; i++) { const i1 = (i + 1) % 4; IB.push(b[i], b[i1], t[i1], b[i], t[i1], t[i]); }
      }
    }
    // 하천 추진 수직구 = 모델 면에 구멍 (JACK 1127 «추진구가 안 파여 있어») · 토류판 · 라이너 바깥 면 기둥 (바닥 0.5 m 아래 ~ 땅 위 VOL_UP)
    if (RV) {
      for (const L of lines) {
        if (!L.river || !L.river.length || !use({ ids: [L.src] })) continue;
        for (const pl of rvPlans(L)) {
          if (pl.k !== 'jack' || !pl.shafts) continue;
          for (const sh of pl.shafts) {
            const q = [];
            if (sh.shape === 'rect') {
              const hl = sh.l / 2 + 0.08, hw = sh.w / 2 + 0.08, nx = -sh.ty, ny = sh.tx;
              for (const [u, v] of [[-hl, -hw], [hl, -hw], [hl, hw], [-hl, hw]]) q.push([sh.x + sh.tx * u + nx * v, sh.y + sh.ty * u + ny * v]);
            } else {
              const r = sh.w / 2 + 0.05;
              for (let i = 0; i < 36; i++) { const a = i / 36 * 2 * Math.PI; q.push([sh.x + r * Math.cos(a), sh.y + r * Math.sin(a)]); }
            }
            let ar = 0;
            for (let i = 0; i < q.length; i++) { const a = q[i], b = q[(i + 1) % q.length]; ar += a[0] * b[1] - b[0] * a[1]; }
            if (ar < 0) q.reverse();
            const zlo = sh.zb - 0.5, zhi = Math.max(sh.g, num(sh.g, 0)) + VOL_UP, n = q.length;
            const b = q.map((p) => vtx(p, zlo)), t = q.map((p) => vtx(p, zhi));
            for (let i = 1; i + 1 < n; i++) { IB.push(t[0], t[i], t[i + 1]); IB.push(b[0], b[i + 1], b[i]); }
            for (let i = 0; i < n; i++) { const i1 = (i + 1) % n; IB.push(b[i], b[i1], t[i1], b[i], t[i1], t[i]); }
          }
        }
      }
    }
    vcVol(use, vtx, IB);                                         // 신설관 밸브실 구덩이 = 모델 면에 구멍
    return { o: o, v: Float32Array.from(VB), i: Uint32Array.from(IB) };
  }
  function pitPut(base, sel) {
    const tb = base + '|' + [TR.tp, TR.n, TR.margin, TR.bed, TR.prot].join(',') + '|' + pipeGen + '|' + sel + '|' + (VC.list.length ? vcVer() : '');   // vcVer = 밸브실 구덩이 (없으면 빈 글)
    const k0 = tb + '|' + (sel >= 0 ? trStaticSig(sel) : ''), k1 = sel < 0 ? '' : tb + '|' + selGen;
    meshPut(pitM[0], k0, () => buildTrench((c) => c.ids.indexOf(sel) < 0));
    meshPut(pitM[1], k1, () => (sel < 0 ? NO_MESH : buildTrench((c) => c.ids.indexOf(sel) >= 0)));
    meshPut(volM[0], k0, () => volMesh((c) => c.ids.indexOf(sel) < 0));
    meshPut(volM[1], k1, () => (sel < 0 ? NO_MESH : volMesh((c) => c.ids.indexOf(sel) >= 0)));
    cutSync();
    return volM.some((m) => m.n > 0);                       // 터파기 면이 없어도 수직구 구멍만 있을 수 있음 (1127)
  }
  // 터파기 합집합 (JACK 1127 «분기관 그릴 시 터파기 표면이 공제 안 되고 다 보여»): 셰이더 cutIn 이 읽는 칸 목록 · 마디 기록 (질감 단위 7 · 8)
  //   칸 (1 m 이상 · 한 변 1000 칸 안) 마다 그 칸에 닿는 마디 (위 폭 반지름) · 두 조각 이상 닿는 칸만 적음 (나머지 = 0 개 → 셈 없이 지나감)
  //   마디 끝 둥긂 = 조각 안쪽 꺾임 (바깥 모서리 틈 없게) · 조각 처음 · 끝 = 반듯이 자름 (분기 끝이 본관 건너편 벽을 자르지 않게)
  const CUT = { on: true, of: null, tg: null, tr: null, cb: [0, 0, 1, 0], cn: [0, 0], n: 0, ms: 0 };
  function cutUp(grid, nx, ny, rec) {
    if (!CUT.tg) { CUT.tg = gl.createTexture(); CUT.tr = gl.createTexture(); }
    const rows = Math.max(1, Math.ceil(rec.length / 4096)), R = new Float32Array(rows * 4096);
    R.set(rec);
    gl.activeTexture(gl.TEXTURE7);
    gl.bindTexture(gl.TEXTURE_2D, CUT.tg);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RG32I, nx, ny, 0, gl.RG_INTEGER, gl.INT, grid);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
    gl.bindTexture(gl.TEXTURE_2D, CUT.tr);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA32F, 1024, rows, 0, gl.RGBA, gl.FLOAT, R);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
    gl.bindTexture(gl.TEXTURE_2D, null);
    gl.activeTexture(gl.TEXTURE0);
  }
  function cutSync() {
    const sec = trSecGet(), vv = vcVer();
    if (CUT.of === sec && CUT.vv === vv) return;
    const t0 = performance.now();
    CUT.of = sec; CUT.vv = vv;
    const sg = [];
    let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
    for (const T of sec) {
      for (let j = 0; j + 1 < T.m; j++) {
        if (Math.abs(T.E[j + 1] - T.E[j]) + Math.abs(T.N[j + 1] - T.N[j]) < 1e-9) continue;
        const r = Math.max(T.WV[j], T.WV[j + 1]);
        sg.push([T, j, r]);
        x0 = Math.min(x0, T.E[j] - r, T.E[j + 1] - r); x1 = Math.max(x1, T.E[j] + r, T.E[j + 1] + r);
        y0 = Math.min(y0, T.N[j] - r, T.N[j + 1] - r); y1 = Math.max(y1, T.N[j] + r, T.N[j + 1] + r);
      }
    }
    const cs = Math.max(1, Math.max(x1 - x0, y1 - y0) / 1000), nx = Math.max(1, Math.ceil((x1 - x0) / cs)), ny = Math.max(1, Math.ceil((y1 - y0) / cs));
    const cells = new Map();
    sg.forEach(([T, j, r], k) => {
      const ax = T.E[j], ay = T.N[j], bx = T.E[j + 1], by = T.N[j + 1], rr = r + cs * 0.7072;
      const i0 = Math.max(0, Math.floor((Math.min(ax, bx) - r - x0) / cs)), i1 = Math.min(nx - 1, Math.floor((Math.max(ax, bx) + r - x0) / cs));
      const j0 = Math.max(0, Math.floor((Math.min(ay, by) - r - y0) / cs)), j1 = Math.min(ny - 1, Math.floor((Math.max(ay, by) + r - y0) / cs));
      for (let iy = j0; iy <= j1; iy++) {
        for (let ix = i0; ix <= i1; ix++) {
          if (distPtSeg(x0 + (ix + 0.5) * cs, y0 + (iy + 0.5) * cs, ax, ay, bx, by) > rr) continue;
          const key = iy * nx + ix, a = cells.get(key);
          if (a) a.push(k); else cells.set(key, [k]);
        }
      }
    });
    const grid = new Int32Array(nx * ny * 2), rec = [], pits = new Map();
    if (sg.length) VC.geo.forEach((G, gi) => {                         // 밸브실 구덩이가 닿는 칸 (관로 조각이 있는 칸만 · 구덩이 벽 ↔ 관로 터파기 서로 버림)
      if (!G) return;
      const r = Math.hypot(G.a1, G.b1) + cs;
      const i0 = Math.max(0, Math.floor((G.e - r - x0) / cs)), i1 = Math.min(nx - 1, Math.floor((G.e + r - x0) / cs));
      const j0 = Math.max(0, Math.floor((G.n - r - y0) / cs)), j1 = Math.min(ny - 1, Math.floor((G.n + r - y0) / cs));
      for (let iy = j0; iy <= j1; iy++) for (let ix = i0; ix <= i1; ix++) { const key = iy * nx + ix; if (!cells.has(key)) continue; const q = pits.get(key); if (q) q.push(gi); else pits.set(key, [gi]); }
    });
    for (const [key, a] of cells) {
      const p0 = sg[a[0]][0], pl = pits.get(key) || [];
      if (!pl.length && a.every((k) => sg[k][0] === p0)) continue;     // 한 조각만 닿고 구덩이도 없는 칸 = 자를 것 없음
      grid[key * 2] = rec.length / 16; grid[key * 2 + 1] = a.length + pl.length;
      for (const gi of pl) { const G = VC.geo[gi]; rec.push(G.e, G.n, G.ax[0], G.ax[1], G.zx, G.g, G.a0, G.a1, G.b0, G.b1, 0, 0, VC_PID0 + gi, 0, 0, 1); }
      for (const k of a) {
        const [T, j] = sg[k];
        rec.push(T.E[j], T.N[j], T.E[j + 1], T.N[j + 1], T.ZS[j], T.ZS[j + 1], T.ZM[j], T.ZM[j + 1],
          T.WS[j], T.WS[j + 1], T.WV[j], T.WV[j + 1], T.pid, j > 0 ? 1 : 0, j + 2 < T.m ? 1 : 0, 0);
      }
    }
    CUT.n = rec.length / 16; CUT.pits = new Set([].concat(...pits.values())).size;   // 합집합에 실린 구덩이 수 (시험)
    if (CUT.n) { cutUp(grid, nx, ny, rec); CUT.cb = [x0, y0, 1 / cs, 0]; CUT.cn = [nx, ny]; } else CUT.cn = [0, 0];
    CUT.ms = performance.now() - t0;
  }

  // ---------------------------------------------------------------- 지장물 (data/obstacles.js · 고치지 않음 · 터파기 없음 · 360 과 같음)
  // 새 꼴 (JACK 1214): groups = 넣은 묶음 [{id, code, name(표시 글), file, geom, color, n}] · lines[].group · tag · box {w, h, n, t} ·
  // points [{group, tag, x, y, g, shape round|rect|pole, dia | w, l, depth | height}] · 색 · 표시 글 = 프로그램 표 (pipes_update.OBST_KINDS) 가 써 넣은 값
  let obst = [], obPts = [], obGroups = [], obGen = 0, obOn = lsGet('rv_ui:obst:' + KEY0) !== false;
  const OB_HIDE = 'rv_ui:obhide:' + KEY0;                                        // 끈 묶음 (이 PC 기억 · 그리기 · 이름표 · 간섭에서 빠짐)
  const obHide = new Set((Array.isArray(lsGet(OB_HIDE)) ? lsGet(OB_HIDE) : []).map(String));
  const obShow = () => obOn && (obst.length > 0 || obPts.length > 0);
  const obZ = (L, k) => L.pts[k * 3 + 2];
  const okHex = (c) => typeof c === 'string' && /^#[0-9a-f]{6}$/i.test(c);
  const obPos = (v, d) => (isNum(v) && Number(v) > 0 ? Number(v) : d);
  function obGrpMap(O) { return new Map((Array.isArray(O.groups) ? O.groups : []).filter((g) => g && g.id != null).map((g) => [String(g.id), g])); }
  function obOff(O) { const ok = O.origin && isNum(O.origin.E) && isNum(O.origin.N); return ok ? [Number(O.origin.E) - PO.E, Number(O.origin.N) - PO.N] : [0, 0]; }
  function buildObst(O) {
    O = O || {};
    const lays = (Array.isArray(O.layers) ? O.layers : []).map((l) => ({ name: String((l && l.name) || ''), color: String((l && l.color) || '#9aa3b2') }));
    const dd = isNum(O.defaultDepth) && Number(O.defaultDepth) >= 0 ? Number(O.defaultDepth) : 1.0;
    const [ox, oy] = obOff(O), grp = obGrpMap(O), cntG = {};
    const out = [];
    (Array.isArray(O.lines) ? O.lines : []).forEach((l) => {
      if (!l || !Array.isArray(l.pts)) return;
      const G = l.group != null ? grp.get(String(l.group)) : null, gk = l.group != null ? String(l.group) : '';
      const li = cntG[gk] = (cntG[gk] == null ? -1 : cntG[gk]) + 1;     // 묶음 안 줄 번호 (점의 on.line · 프로그램과 같은 셈)
      if (G && obHide.has(String(G.id))) return;
      const lay = lays[num(l.layer, 0) | 0] || { name: '', color: '#9aa3b2' };
      const color = G && okHex(G.color) ? G.color : lay.color;
      const b = l.box && isNum(l.box.w) && isNum(l.box.h) ? l.box : null;   // 암거: 바깥 폭 W = w × 련 + 벽 · 높이 H = h + 2 벽
      const bx = b ? (() => { const n = clamp(Math.round(obPos(b.n, 1)), 1, 4), t = obPos(b.t, 0.3), w = obPos(b.w, 2), h = obPos(b.h, 2); return { w, h, n, t, W: w * n + t * (n + 1), H: h + 2 * t }; })() : null;
      const diaK = isNum(l.dia) && Number(l.dia) > 0, dia = bx ? Math.max(bx.W, bx.H) : diaK ? Number(l.dia) : OB_DIA;
      const dep = isNum(l.depth) && Number(l.depth) >= 0 ? Number(l.depth) : dd;
      const hz = bx ? bx.H / 2 : dia / 2;                                // 깊이 = 지표 → 윗면 (관 · 암거 같음)
      const gIn = Array.isArray(l.g) && l.g.length === l.pts.length ? l.g : null;
      const p = [], g = [];
      l.pts.forEach((q, k) => {
        if (!ptOk(q)) return;
        const e = Number(q[0]) + ox, n = Number(q[1]) + oy, dz = demP(e, n), gk = Number.isFinite(dz) ? dz : gIn && isNum(gIn[k]) ? Number(gIn[k]) : groundAt(e, n);
        const gg = Number.isFinite(gk) ? gk : H0;
        p.push(e, n, gg - dep - hz);
        g.push(gg);
      });
      if (p.length < 6) return;
      let e0 = Infinity, e1 = -Infinity, n0 = Infinity, n1 = -Infinity;
      for (let k = 0; k < p.length; k += 3) { e0 = Math.min(e0, p[k]); e1 = Math.max(e1, p[k]); n0 = Math.min(n0, p[k + 1]); n1 = Math.max(n1, p[k + 1]); }
      const bi = [0];
      for (let k = 3; k < p.length; k += 3) { const j = bi[bi.length - 1] * 3; if (Math.hypot(p[k] - p[j], p[k + 1] - p[j + 1]) > 1e-6) bi.push(k / 3); }
      const rgb = hexRgb(color), kind = String(l.tag || l.kind || l.label || (G && G.name) || lay.name || '지장물');
      out.push({
        color: color, rgb: rgb, dark: 'rgb(' + rgb.map((v) => Math.round(v * 255 * 0.45)).join(',') + ')', tag: kind, group: G ? String(G.id) : '', code: String(l.code || ''),
        kind: kind, text: bx ? kind + ' ' + round(bx.w, 2) + '×' + round(bx.h, 2) + (bx.n > 1 ? ' ' + bx.n + '련' : '') : diaK ? kind + ' · D' + Math.round(dia * 1000) : kind,
        dia: dia, hw: bx ? bx.W / 2 : Math.max(dia, OB_DIA) / 2, box: bx, li: li,
        pts: Float64Array.from(p), g: Float64Array.from(g), bi: bi, e0, e1, n0, n1,
      });
    });
    return out;
  }
  function buildObPts(O) {
    O = O || {};
    const [ox, oy] = obOff(O), grp = obGrpMap(O), out = [];
    (Array.isArray(O.points) ? O.points : []).forEach((q, i) => {
      if (!q || !isNum(q.x) || !isNum(q.y)) return;
      const G = q.group != null ? grp.get(String(q.group)) : null;
      if (G && obHide.has(String(G.id))) return;
      const e = Number(q.x) + ox, n = Number(q.y) + oy, dz = demP(e, n), gk = Number.isFinite(dz) ? dz : isNum(q.g) ? Number(q.g) : groundAt(e, n);
      const color = G && okHex(G.color) ? G.color : '#c084fc';
      out.push({ e, n, g: Number.isFinite(gk) ? gk : H0, shape: q.shape === 'rect' || q.shape === 'pole' ? q.shape : 'round', color, rgb: hexRgb(color),
        dia: obPos(q.dia, 1), w: obPos(q.w, 1.5), l: obPos(q.l, 1.5), depth: obPos(q.depth, 1.5), height: obPos(q.height, 1), tag: String(q.tag || (G && G.name) || ''),
        src: i, code: String(q.code || ''), on: !!q.on, group: G ? String(G.id) : '' });
    });
    return out;
  }
  function obSet(O) {
    O = O || {};
    const cnt = (id) => (Array.isArray(O.lines) ? O.lines : []).filter((q) => q && String(q.group) === id).length + (Array.isArray(O.points) ? O.points : []).filter((q) => q && String(q.group) === id).length;
    obGroups = [...obGrpMap(O).values()].map((g) => ({ id: String(g.id), name: String(g.name || g.code || '지장물'), color: okHex(g.color) ? g.color : '#9aa3b2',
      file: String(g.file || (String(g.id).indexOf('pick_') === 0 ? '직접 찍기' : '')), n: cnt(String(g.id)), geom: g.geom === 'point' ? 'point' : 'line', kind: String(g.kind || ''), sub: String(g.subName || '') }));
    obst = buildObst(O);
    obPts = buildObPts(O);
    obGen++;
    $('tgObst').hidden = !(obst.length || obPts.length || obGroups.length);
    setOn($('tgObst'), obOn);
    obListUI();
    obPickUI();
    if (OP.i >= 0 && !(obRaw() && obRaw()[OP.i])) obPopClose();
    redraw();
  }
  // 넣은 묶음 목록 (관로 칸 · 묶음마다 켜고 끄기 · × 지우기 = 프로그램만 · 두 번 눌러 지움)
  function obListUI() {
    const box = $('obList');
    if (!box) return;
    box.textContent = '';
    box.hidden = !obGroups.length;
    obGroups.forEach((g) => {
      const row = document.createElement('div');
      row.className = 'obRow';
      const b = document.createElement('button');
      b.type = 'button'; b.className = 'tg' + (obHide.has(g.id) ? '' : ' on'); b.dataset.g = g.id; b.title = (g.kind || g.name) + (g.sub ? ' · ' + g.sub : '') + ' · 켜고 끄기';
      const dot = document.createElement('i'); dot.className = 'obDot'; dot.style.background = g.color;
      b.append(dot, g.name);
      b.addEventListener('click', () => { if (obHide.has(g.id)) obHide.delete(g.id); else obHide.add(g.id); lsSet(OB_HIDE, [...obHide]); obSet(window.RV_OBST); });
      const s = document.createElement('span');
      s.className = 'obF'; s.textContent = (g.file ? g.file + ' · ' : '') + g.n + '개'; s.title = g.file;
      row.append(b, s);
      if (HOST()) {
        const x = document.createElement('button');
        x.type = 'button'; x.className = 'obX'; x.textContent = '×'; x.title = '묶음 지우기';
        x.addEventListener('click', () => obDel(g, x));
        row.appendChild(x);
      }
      box.appendChild(row);
    });
  }
  function obDel(g, x) {
    if (x.dataset.arm !== '1') {
      x.dataset.arm = '1'; x.textContent = '지우기'; x.classList.add('arm');
      setTimeout(() => { if (x.isConnected) { x.dataset.arm = ''; x.textContent = '×'; x.classList.remove('arm'); } }, 3000);
      return;
    }
    hostCall('remove_obstacles', g.id).then((r) => {
      if (!r || !r.ok) { toast((r && r.msg) || '못 지움'); return null; }
      obHide.delete(g.id); lsSet(OB_HIDE, [...obHide]);
      return loadScript('data/obstacles.js', 'RV_OBST').then(() => { obFresh(); hxNote('ob'); obSet(window.RV_OBST); toast('지장물 묶음 지움 · ' + g.name); });
    }).catch((e) => toast(errText(e)));
  }
  // ---- 점 지장물 고치기 · 찍기 (JACK 1214): 두 번 누르기 (터치 = 두 번 탭) → 작은 창 (꼴 원형 / 사각 · 지름 | 가로 · 세로 · 높이 · [삭제]) · 값 바꾸면 바로 모형 ·
  //      [찍기] = 지장물 관 중심선 (화면 12 px 안) 위에만 · 프로그램 = [저장] 때 points 만 씀 (save_obst_points) · 브라우저 = 바꿔도 저장 안 됨 · 스마트폰 = 보기만
  const OP = { i: -1, arm: false, code: '', tap: null };
  const obRaw = () => (window.RV_OBST && Array.isArray(window.RV_OBST.points) ? window.RV_OBST.points : null);
  function obText() {
    const O = window.RV_OBST || {};
    if (HX.obFull) return 'window.RV_OBST = ' + JSON.stringify(Object.assign({}, O, { full: true })) + ';\n';   // 묶음 불러오기 · 지우기를 되돌린 뒤 = 줄까지 통째로
    return 'window.RV_OBST = ' + JSON.stringify({ points: O.points || [], groups: (O.groups || []).filter((g) => g && String(g.id).indexOf('pick_') === 0) }) + ';\n';
  }
  function obFresh() { HX.obFull = false; SV.q.delete('save_obst_points'); }   // 파일을 새로 읽음 = 화면과 같음 → 그 사이 대기하던 옛 내용으로 덮지 않게
  window.addEventListener('rv:saved', () => { HX.obFull = false; });
  function obSave() { hxNote('ob'); obSet(window.RV_OBST); if (HOST()) hostCall('save_obst_points', obText()).catch(() => {}); }
  function obPtAt(x, y) {                                               // 화면 (x, y) 14 px 안 가장 가까운 점 지장물 → obPts 번호
    let best = -1, bd = 14;
    obPts.forEach((q, i) => { const s = toScr(q.e, q.n, q.g); if (!s) return; const d = Math.hypot(s[0] - x, s[1] - y); if (d < bd) { bd = d; best = i; } });
    return best;
  }
  function obPopClose() { OP.i = -1; $('obPop').hidden = true; }
  function obPopOpen(i, x, y) {
    const q = obPts[i];
    if (!q || DEV === 'mob') return;
    OP.i = q.src;
    obPopUI();
    const r = cv.getBoundingClientRect(), pop = $('obPop');
    pop.style.left = clamp(r.left + x + 18, 8, innerWidth - 260) + 'px';
    pop.style.top = clamp(r.top + y - 40, 8, innerHeight - 240) + 'px';
  }
  function obPopUI() {
    const P = obRaw(), p = P && P[OP.i], box = $('obPopBody');
    if (!p) { obPopClose(); return; }
    $('obPop').hidden = false;
    $('obPopName').textContent = String(p.tag || p.label || '지장물');
    box.textContent = '';
    const pole = p.shape === 'pole';
    if (!pole) {
      const seg = document.createElement('div'); seg.className = 'obSeg';
      [['round', '원형'], ['rect', '사각']].forEach(([k, t]) => {
        const b = document.createElement('button'); b.type = 'button'; b.dataset.k = k; b.textContent = t; b.className = p.shape === k ? 'on' : '';
        b.addEventListener('click', () => {
          if (p.shape === k) return;
          if (k === 'rect') { p.w = obPos(p.w, obPos(p.dia, 1.5)); p.l = obPos(p.l, obPos(p.dia, 1.5)); } else p.dia = obPos(p.dia, Math.max(obPos(p.w, 1), obPos(p.l, 1)));
          p.shape = k; obSave(); obPopUI();
        });
        seg.appendChild(b);
      });
      box.appendChild(seg);
    }
    const grid = document.createElement('div'); grid.className = 'obGrid';
    const row = (id, name, k, step, lim, dflt) => {
      if (!isNum(p[k])) p[k] = dflt;
      gdNumRow(grid, id, name, step, 'm', name, Number(p[k]), (v) => { if (!(v > 0)) return; p[k] = round(clamp(v, lim[0], lim[1]), 3); obSave(); }, lim, true, () => p[k]);
    };
    if (pole) { row('opDia', '지름', 'dia', 0.05, [0.05, 5], 0.3); row('opH', '높이', 'height', 0.5, [0.2, 30], 10); }
    else if (p.shape === 'rect') { row('opW', '가로', 'w', 0.1, [0.2, 20], 1.5); row('opL', '세로', 'l', 0.1, [0.2, 20], 1.5); row('opH', '높이', 'depth', 0.1, [0.1, 20], 1.8); }
    else { row('opDia', '지름', 'dia', 0.1, [0.2, 20], 0.9); row('opH', '높이', 'depth', 0.1, [0.1, 20], 2.0); }
    box.appendChild(grid);
    const del = document.createElement('button'); del.type = 'button'; del.id = 'opDel'; del.className = 'obDel'; del.textContent = '삭제';
    del.addEventListener('click', () => { P.splice(OP.i, 1); obPopClose(); obSave(); toast('지장물 지움'); });
    box.appendChild(del);
  }
  $('obPopX').addEventListener('click', obPopClose);
  function obPickUI() {
    const O = window.RV_OBST, K = (O && Array.isArray(O.kinds) ? O.kinds : []).filter((k) => k && k.geom === 'point' && k.tag != null), sel = $('obPickKind');
    $('obPickRow').hidden = !(obst.length && K.length && DEV !== 'mob');
    const sig = K.map((k) => k.code).join(',');
    if (sel.dataset.sig !== sig) {
      sel.dataset.sig = sig; sel.textContent = '';
      K.forEach((k) => { const o = document.createElement('option'); o.value = String(k.code); o.textContent = String(k.name); sel.appendChild(o); });
      if (K.some((k) => k.code === 'valve')) sel.value = 'valve';
    }
    if ($('obPickRow').hidden && OP.arm) obArm(false);
  }
  function obArm(on) {
    if (on) { if (WLK.on || WLK.arm) wkStop(); }
    OP.arm = !!on && !!obst.length;
    OP.code = $('obPickKind').value;
    setOn($('obPickGo'), OP.arm);
    cv.classList.toggle('obArm', OP.arm);
    if (OP.arm) toast('지장물 관 위를 누르기 · Esc = 끝');
  }
  $('obPickGo').addEventListener('click', () => obArm(!OP.arm));
  $('obPickKind').addEventListener('change', () => { OP.code = $('obPickKind').value; });
  function obPickTap(x, y) {                                            // 찍기: 지장물 관 중심선 (땅 높이) 12 px 안에 붙임
    let best = null;
    for (const L of obst) {
      const P = L.pts, n = P.length / 3;
      for (let k = 0; k + 1 < n; k++) {
        const r = segPick(camc(P[k * 3], P[k * 3 + 1], L.g[k]), camc(P[k * 3 + 3], P[k * 3 + 4], L.g[k + 1]), x, y);
        if (r && r.d <= 12 && (!best || r.d < best.d)) best = { d: r.d, L: L, k: k, t: r.t };
      }
    }
    if (!best) { toast('지장물 관 위만'); return false; }
    const O = window.RV_OBST, K = (O.kinds || []).find((q) => q && q.code === OP.code);
    if (!K || !K.pt) return false;
    const L = best.L, P = L.pts, k = best.k, t = best.t, [ox, oy] = obOff(O);
    const e = P[k * 3] + (P[k * 3 + 3] - P[k * 3]) * t, n = P[k * 3 + 1] + (P[k * 3 + 4] - P[k * 3 + 1]) * t, g = L.g[k] + (L.g[k + 1] - L.g[k]) * t;
    const gid = 'pick_' + K.code, tag = String(K.tag || K.name);
    if (obHide.delete(gid)) lsSet(OB_HIDE, [...obHide]);                // 끈 묶음에 새로 찍음 = 보이게
    O.groups = Array.isArray(O.groups) ? O.groups : [];
    O.points = Array.isArray(O.points) ? O.points : [];
    if (!O.groups.some((q) => q && String(q.id) === gid)) O.groups.push({ id: gid, code: K.code, name: tag, kind: K.name, file: '', geom: 'point', color: K.color, n: 0, pt: K.pt });
    O.points.push(Object.assign({ group: gid, code: K.code, tag: tag, label: tag, x: round(e - ox, 3), y: round(n - oy, 3), g: round(g, 3), on: { group: L.group, line: L.li } }, K.pt));
    obSave();
    return true;
  }
  function obDblTap(x, y) {                                             // 터치 두 번 탭 = 점 지장물 창
    const now = performance.now(), t = OP.tap;
    OP.tap = { x: x, y: y, t: now };
    if (!t || now - t.t > 350 || Math.hypot(x - t.x, y - t.y) > 25 || !obShow()) return false;
    const i = obPtAt(x, y);
    if (i < 0) return false;
    OP.tap = null; obPopOpen(i, x, y);
    return true;
  }

  // ---------------------------------------------------------------- 땅 위 그림 (위에서 본 그림을 3D 모델에 덮음 · 가까이 = 화면 가운데 둘레 · 전체 = 관로 범위)
  const DC = { N: Math.min(2048, maxTex), g: null, l: null, gk: '', lk: '', paints: 0 };
  function dcMake() {
    const c = document.createElement('canvas'); c.width = c.height = DC.N;
    const t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4));
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    // 누운 시점에서 먼 선이 뭉개지지 않게 (JACK 1215 «지적 경계가 시점이 누우면 멀리 보이는 건 깨져 보임»): 비스듬히 볼 때 쓰는 선명 거르기 (있을 때만)
    const af = gl.getExtension('EXT_texture_filter_anisotropic');
    if (af) gl.texParameterf(gl.TEXTURE_2D, af.TEXTURE_MAX_ANISOTROPY_EXT, Math.min(8, gl.getParameter(af.MAX_TEXTURE_MAX_ANISOTROPY_EXT) || 1));
    return { c, x: c.getContext('2d'), t, r: [0, 0, 1, 1], on: false };
  }
  function dcBox(all) {
    let e0 = Infinity, e1 = -Infinity, n0 = Infinity, n1 = -Infinity;
    for (const L of S.pipes || all ? lines : []) { e0 = Math.min(e0, L.e0); e1 = Math.max(e1, L.e1); n0 = Math.min(n0, L.n0); n1 = Math.max(n1, L.n1); }
    if (obShow() || all) for (const L of obst) { e0 = Math.min(e0, L.e0); e1 = Math.max(e1, L.e1); n0 = Math.min(n0, L.n0); n1 = Math.max(n1, L.n1); }
    if (obShow() || all) for (const q of obPts) { e0 = Math.min(e0, q.e - 3); e1 = Math.max(e1, q.e + 3); n0 = Math.min(n0, q.n - 3); n1 = Math.max(n1, q.n + 3); }
    const ab = aiBox();                                                  // AI 부대공 후보 (보이는 것 · 세계 좌표 → 관로 좌표)
    if (ab) { e0 = Math.min(e0, ab[0] - TX); e1 = Math.max(e1, ab[2] - TX); n0 = Math.min(n0, ab[1] - TY); n1 = Math.max(n1, ab[3] - TY); }
    if (CAD.on && CAD.box) { e0 = Math.min(e0, CAD.box[0] - TX); e1 = Math.max(e1, CAD.box[2] - TX); n0 = Math.min(n0, CAD.box[1] - TY); n1 = Math.max(n1, CAD.box[3] - TY); }   // 지적도 (세계 좌표 → 관로 좌표)
    if (!(e1 >= e0)) return null;
    const cx = (e0 + e1) / 2 + TX, cy = (n0 + n1) / 2 + TY, h = Math.max(e1 - e0, n1 - n0) / 2 + 20;
    return [cx - h, cy - h, cx + h, cy + h];
  }
  function dcKey() {
    const obAz = obShow() && !xray ? Math.round((((V.az % 360) + 360) % 360) / 45) % 8 : '';   // 지장물 글 = 화면 쪽으로 읽히게 (45° 마다 다시 그림)
    return [S.mode, S.pipes, SHOW.tmp, SHOW.perm, TR.tp, TR.n, TR.margin, TR.bed, TR.prot, trOn(), S.cover, pipeGen, selGen, edSel(), obGen, obOn, xray, lines.length, TX, TY, aiKey(), gdKey(), obAz, cadKey(), vcKey()].join('|');
  }
  function decalSync() {
    if (!DC.g) { DC.g = dcMake(); DC.l = dcMake(); }
    const bb = dcBox();
    if (!bb) { DC.g.on = DC.l.on = false; DC.gk = DC.lk = ''; return; }   // 열쇠도 비움 — 안 비우면 끈 뒤 다시 켜도 «이미 그림» 으로 보고 안 그려 확대해야 나왔음 (JACK 1216 «껐다 켜도 안 나타나»)
    // 관측뷰 (걷기 · V.d = 1) = 화면 축척이 뜻이 없음 → 선 굵기 5 cm 기준 · 가까운 그림 범위 80 m (예전 12 m — 그 밖은 굵고 흐린 전체 그림이라 경계가 깨져 보였음)
    const key = dcKey(), mpp = WLK.on ? 0.05 : 2 * V.d * Math.tan(V.fov * D2R / 2) / Math.max(1, cv.clientHeight);
    const gq = Math.round(Math.log2(Math.max(mpp, 1e-3)) * 2), px = Math.pow(2, gq / 2);
    const gk = key + '|' + gq + '|' + bb.join(',');
    if (gk !== DC.gk) { DC.gk = gk; dcPaint(DC.g, bb, px); }
    const half = WLK.on ? 80 : clamp(V.d * 1.1, 12, 400), hq = Math.pow(1.25, Math.round(Math.log(half) / Math.log(1.25))), step = hq * 0.25;
    const cx = Math.round(V.tgt[0] / step) * step, cy = Math.round(V.tgt[1] / step) * step;
    const lb = [cx - hq, cy - hq, cx + hq, cy + hq], lk = gk + '|' + hq.toFixed(3) + '|' + cx.toFixed(2) + ',' + cy.toFixed(2);
    if (lk !== DC.lk) {
      DC.lk = lk;
      if (lb[2] < bb[0] || lb[0] > bb[2] || lb[3] < bb[1] || lb[1] > bb[3]) DC.l.on = false; else dcPaint(DC.l, lb, px);
    }
  }
  function dcPaint(d, b, px) {
    const c = d.x, N = DC.N, W = b[2] - b[0], H = b[3] - b[1];
    c.setTransform(1, 0, 0, 1, 0, 0); c.clearRect(0, 0, N, N);
    c.setTransform(N / W, 0, 0, -N / H, -b[0] * N / W, b[3] * N / H);
    c.globalAlpha = 1; c.setLineDash([]);
    d.on = dcContent(c, Math.max(px, W / N * 0.8));
    d.r = [b[0], b[3], W, -H];
    DC.paints++;
    if (!d.on) return;
    gl.bindTexture(gl.TEXTURE_2D, d.t);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, true);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, d.c);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
    gl.generateMipmap(gl.TEXTURE_2D);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
  }
  // 띠 다각형 (왼쪽 앞으로 → 오른쪽 거꾸로 · 꼭짓점 이음 = 두 법선의 이등분 · 길이 1/cos · 360 띠와 같음)
  function bandPoly(Pp, bi, hw, ex) {
    const m = bi.length - 1;
    if (m < 1) return null;
    const nx = new Float64Array(m), ny = new Float64Array(m), L = [], R = [];
    for (let j = 0; j < m; j++) {
      const dx = Pp[bi[j + 1] * 3] - Pp[bi[j] * 3], dy = Pp[bi[j + 1] * 3 + 1] - Pp[bi[j] * 3 + 1], l = Math.hypot(dx, dy) || 1;
      nx[j] = -dy / l; ny[j] = dx / l;
    }
    for (let j = 0; j <= m; j++) {
      const a = Math.max(0, j - 1), b = Math.min(m - 1, j);
      let qx = nx[a] + nx[b], qy = ny[a] + ny[b];
      const ql = Math.hypot(qx, qy);
      if (ql < 1e-6) { qx = nx[b]; qy = ny[b]; } else { qx /= ql; qy /= ql; const k = 1 / Math.max(qx * nx[b] + qy * ny[b], 0.3); qx *= k; qy *= k; }
      let e = Pp[bi[j] * 3] + TX, n = Pp[bi[j] * 3 + 1] + TY;
      if (ex && j === 0) { e -= ny[0] * ex[0]; n += nx[0] * ex[0]; } else if (ex && j === m) { e += ny[m - 1] * ex[1]; n -= nx[m - 1] * ex[1]; }   // 끝 늘림 (관 방향)
      L.push([e + qx * hw, n + qy * hw]); R.push([e - qx * hw, n - qy * hw]);
    }
    return L.concat(R.reverse());
  }
  // 관 끝이 다른 관 끝과 맞닿은 자리 → 그 끝을 얼마나 늘릴지 (상대 반지름 × tan(꺾인 각 / 2)) · 영구점용 띠가 꺾인 이음에서 벌어지지 않게 (JACK 1215)
  const PJ = { of: null, m: null };
  function permJoins() {
    if (PJ.of === lines) return PJ.m;
    PJ.of = lines;
    const m = PJ.m = new Map(), g = new Map(), ends = [], key = (x, y) => x + ',' + y;
    lines.forEach((L) => {
      if (L.bi.length < 2) return;
      const b = L.bi, z = b.length - 1;
      for (const [sd, v, w] of [[0, b[0], b[1]], [1, b[z], b[z - 1]]]) {
        const dx = L.pts[v * 3] - L.pts[w * 3], dy = L.pts[v * 3 + 1] - L.pts[w * 3 + 1], l = Math.hypot(dx, dy) || 1;
        ends.push({ L: L, s: sd, e: L.pts[v * 3], n: L.pts[v * 3 + 1], dx: dx / l, dy: dy / l });       // dx · dy = 끝에서 바깥으로
      }
    });
    ends.forEach((p) => { const k = key(Math.floor(p.e / TR_TOL), Math.floor(p.n / TR_TOL)); if (!g.has(k)) g.set(k, []); g.get(k).push(p); });
    for (const p of ends) {
      const cx = Math.floor(p.e / TR_TOL), cy = Math.floor(p.n / TR_TOL);
      let best = 0;
      for (let a = -1; a <= 1; a++) for (let b = -1; b <= 1; b++) for (const q of g.get(key(cx + a, cy + b)) || []) {
        if (q.L === p.L || Math.hypot(q.e - p.e, q.n - p.n) > TR_TOL) continue;
        const cs = clamp(-(p.dx * q.dx + p.dy * q.dy), -1, 1);          // 1 = 곧게 이어짐
        best = Math.max(best, q.L.dia / 2 * Math.min(1, Math.sqrt((1 - cs) / (1 + cs + 1e-9))));
      }
      if (best > 1e-4) { if (!m.has(p.L)) m.set(p.L, [0, 0]); m.get(p.L)[p.s] = best; }
    }
    return m;
  }
  // 그리기 (세계 좌표 · px = 화면 한 화소 m)
  function dcContent(c, px) {
    const X = (e) => e + TX, Y = (n) => n + TY;
    const ring = (q) => { c.moveTo(q[0][0], q[0][1]); for (let i = 1; i < q.length; i++) c.lineTo(q[i][0], q[i][1]); c.closePath(); };
    const area = (q) => { let a = 0; for (let i = 0; i < q.length; i++) { const p = q[i], r = q[(i + 1) % q.length]; a += p[0] * r[1] - r[0] * p[1]; } return a; };
    const linePath = (L, P2) => { c.moveTo(X(P2[L.bi[0] * 3]), Y(P2[L.bi[0] * 3 + 1])); for (let j = 1; j < L.bi.length; j++) c.lineTo(X(P2[L.bi[j] * 3]), Y(P2[L.bi[j] * 3 + 1])); };
    let any = false;
    const sel = edSel();
    DC.ob = { txt: 0, seg: 0, pts: 0 };                                  // 지장물 땅 위 글 · 선 조각 · 점 (시험용 · 마지막 그림)
    if (cadPaint(c, px)) any = true;                                     // 지적도 = 늘 맨 아래 (JACK 1215 «관로 영역이나 사용자가 만든 것을 덮으면 안 돼 · 항상 맨 아래»)
    if (S.pipes && lines.length) {
      const T3 = trSecGet(), top = (T, j, sg) => [X(T.E[j] + T.LX[j] * T.WV[j] * sg), Y(T.N[j] + T.LY[j] * T.WV[j] * sg)];
      const inP = (p, q) => { let w = false; for (let i = 0, j = q.length - 1; i < q.length; j = i++) { const a = q[i], b = q[j]; if ((a[1] > p[1]) !== (b[1] > p[1]) && p[0] < (b[0] - a[0]) * (p[1] - a[1]) / (b[1] - a[1]) + a[0]) w = !w; } return w; };
      const cut = (a, b, polys) => {                               // 선분 a-b 에서 polys 안쪽을 뺀 조각들
        const ts = [0, 1], dx = b[0] - a[0], dy = b[1] - a[1];
        for (const q of polys) for (let i = 0; i < q.length; i++) {
          const p0 = q[i], p1 = q[(i + 1) % q.length], ex = p1[0] - p0[0], ey = p1[1] - p0[1], den = dx * ey - dy * ex;
          if (Math.abs(den) < 1e-12) continue;
          const t = ((p0[0] - a[0]) * ey - (p0[1] - a[1]) * ex) / den, u = ((p0[0] - a[0]) * dy - (p0[1] - a[1]) * dx) / den;
          if (t > 1e-9 && t < 1 - 1e-9 && u >= -1e-9 && u <= 1 + 1e-9) ts.push(t);
        }
        ts.sort((x, y) => x - y);
        const out = [];
        for (let i = 0; i + 1 < ts.length; i++) {
          if (ts[i + 1] - ts[i] < 1e-9) continue;
          const tm = (ts[i] + ts[i + 1]) / 2, m = [a[0] + dx * tm, a[1] + dy * tm];
          if (polys.some((q) => inP(m, q))) continue;
          const A = [a[0] + dx * ts[i], a[1] + dy * ts[i]], B = [a[0] + dx * ts[i + 1], a[1] + dy * ts[i + 1]], last = out[out.length - 1];
          if (last && Math.abs(last[1][0] - A[0]) + Math.abs(last[1][1] - A[1]) < 1e-9) last[1] = B; else out.push([A, B]);
        }
        return out;
      };
      let edges = [];
      const jq = [];                                                    // 관경이 다른 관과 맞닿은 끝 네모 (서로 안쪽 선을 지움 → 범위선이 하나로 · JACK 1215)
      for (const T of T3) {
        for (let j = 0; j + 1 < T.m; j++) {
          const L1 = top(T, j, 1), R1 = top(T, j, -1), L2 = top(T, j + 1, 1), R2 = top(T, j + 1, -1);
          const E2 = [[L1, L2], [R1, R2]];
          if (j === 0 && T.wall[0]) E2.push([L1, R1]);
          if (j === T.m - 2 && T.wall[1]) E2.push([L2, R2]);
          if ((j === 0 && T.jn[0]) || (j === T.m - 2 && T.jn[1])) { E2.forEach((e) => { e.T = T; }); const q = [L1, L2, R2, R1]; q.T = T; jq.push(q); }
          for (const e of E2) edges.push(e);
        }
      }
      if (jq.length) {
        const e2 = [];
        for (const e of edges) { const ps = e.T ? jq.filter((q) => q.T.c !== e.T.c) : []; if (ps.length) e2.push(...cut(e[0], e[1], ps)); else e2.push(e); }
        edges = e2;
      }
      const edgePath = () => { c.beginPath(); for (const [a, b] of edges) { c.moveTo(a[0], a[1]); c.lineTo(b[0], b[1]); } };
      if (!S.depth) {
        // 영역: 임시점용 = 지표의 터파기 테두리 (옅은 주황 + 주황 점선) · 영구점용 = 관 바깥지름 띠 (관로 색)
        if (SHOW.tmp) {
          const quads = [];                                           // 관로 터파기 윗변 네모들 (밸브실 범위선과 합칠 때 씀)
          c.beginPath();
          for (const T of T3) {
            for (let j = 0; j + 1 < T.m; j++) {
              if (Math.abs(T.E[j + 1] - T.E[j]) + Math.abs(T.N[j + 1] - T.N[j]) < 1e-9) continue;
              const q = [top(T, j, 1), top(T, j + 1, 1), top(T, j + 1, -1), top(T, j, -1)];
              if (area(q) < 0) q.reverse();
              ring(q);
              quads.push(q);
            }
          }
          const feet = rvFeet().concat(vcFeet()).map((f) => f.P.map((p) => [X(p[0]), Y(p[1])]));   // 추진 수직구 바닥 자리 = 터파기 영역 (JACK 1127) · 밸브실 굴착 윗변
          feet.forEach((q) => { if (area(q) < 0) q.reverse(); ring(q); });
          c.globalAlpha = 0.16; c.fillStyle = AREA_TMP; c.fill('nonzero');
          // 범위선 합치기 (JACK 1215 «밸브실 터파기 범위와 관로 터파기 범위가 따로 보임 → 합성»): 관로 테두리는 밸브실 · 수직구 자리 안쪽을 지우고, 그 자리 테두리는 관로 네모 · 다른 자리 안쪽을 지움
          const bb = (q) => { let a = Infinity, b = Infinity, d = -Infinity, f = -Infinity; for (const p of q) { a = Math.min(a, p[0]); b = Math.min(b, p[1]); d = Math.max(d, p[0]); f = Math.max(f, p[1]); } return [a, b, d, f]; };
          const hit = (x, y) => x[0] <= y[2] && y[0] <= x[2] && x[1] <= y[3] && y[1] <= x[3];
          const fB = feet.map(bb), qB = feet.length ? quads.map(bb) : [];
          const ed2 = [];
          for (const [a, b] of edges) {
            if (!feet.length) { ed2.push([a, b]); continue; }
            const eb = [Math.min(a[0], b[0]), Math.min(a[1], b[1]), Math.max(a[0], b[0]), Math.max(a[1], b[1])], ps = feet.filter((q, i) => hit(eb, fB[i]));
            if (ps.length) ed2.push(...cut(a, b, ps)); else ed2.push([a, b]);
          }
          feet.forEach((q, fi) => {
            const near = quads.filter((z, i) => hit(fB[fi], qB[i])).concat(feet.filter((z, i) => i !== fi && hit(fB[fi], fB[i])));
            for (let i = 0; i < q.length; i++) { const a = q[i], b = q[(i + 1) % q.length]; if (near.length) ed2.push(...cut(a, b, near)); else ed2.push([a, b]); }
          });
          c.beginPath(); for (const [a, b] of ed2) { c.moveTo(a[0], a[1]); c.lineTo(b[0], b[1]); }
          c.lineCap = 'butt'; c.setLineDash([7 * px, 5 * px]); c.globalAlpha = 0.95;
          c.strokeStyle = 'rgba(8, 10, 14, 0.55)'; c.lineWidth = 3.4 * px; c.stroke();
          c.strokeStyle = AREA_TMP; c.lineWidth = 1.8 * px; c.stroke();
          c.setLineDash([]); c.globalAlpha = 1;
          any = true;
        }
        if (SHOW.perm) {
          for (const L of lines.slice().sort((a, b) => (a.src === sel) - (b.src === sel))) {
            const pg = bandPoly(L.pts, L.bi, Math.max(L.dia / 2, px), permJoins().get(L));
            if (!pg) continue;
            const hl = L.src === sel;
            c.beginPath(); ring(pg);
            c.globalAlpha = hl ? 0.95 : 0.85; c.fillStyle = hl ? L.colorHi : L.color; c.fill();
            c.save(); c.clip();
            c.globalAlpha = 1; c.strokeStyle = hl ? '#ffffff' : 'rgba(0, 0, 0, 0.45)'; c.lineWidth = 2 * px; c.lineJoin = 'miter'; c.stroke();
            c.restore();
            any = true;
          }
          c.globalAlpha = 1;
        }
      } else {
        // 터파기: 구덩이가 있으면 자른 선 (가는 어두운 선) · 없으면 땅 위 옅은 점선 · 고른 관 = 땅 위 흰 선
        if (trGL()) {
          edgePath();
          c.lineCap = 'round'; c.lineJoin = 'round'; c.strokeStyle = 'rgba(14, 11, 8, 0.6)'; c.lineWidth = 1.3 * px; c.stroke();
          any = true;
        } else {
          c.setLineDash([6 * px, 6 * px]); c.lineWidth = 1.5 * px; c.globalAlpha = 0.6;
          for (const L of lines) { if (L.src === sel) continue; c.beginPath(); linePath(L, L.pts); c.strokeStyle = L.color; c.stroke(); any = true; }
          c.setLineDash([]); c.globalAlpha = 1;
        }
        const SL = sel >= 0 ? lines.find((q) => q.src === sel) : null;
        if (SL) {
          c.beginPath(); linePath(SL, SL.pts);
          c.lineCap = 'round'; c.lineJoin = 'round';
          c.strokeStyle = 'rgba(8, 10, 14, 0.8)'; c.lineWidth = 4 * px; c.stroke();
          c.strokeStyle = '#ffffff'; c.lineWidth = 2 * px; c.stroke();
          any = true;
        }
      }
    }
    // 지장물의 땅 위 노선 표시 = 투시를 껐을 때만 (JACK 1214: 투시 = 땅속 관이 보이므로 위의 선은 숨김 · 투시 끔 = 땅 위 선으로 자리 표시)
    // JACK 1214: 캐드 선 종류 꼴 = 종류 색 선 + 일정 간격 글 «GAS ── GAS ──» (글 자리 선 끊음 · 글 바탕 투명) · 점 = 꼴 테두리 + 글
    if (obShow() && !xray && obPaint(c, px, ring)) any = true;
    if (vcPaint(c, px)) any = true;                                      // 신설관 밸브실 (바깥 테두리 · 맨홀 뚜껑)
    if (aiPaint(c, px)) any = true;                                      // AI 부대공 후보 (땅에 붙여 · 맨 위)
    return any;
  }
  // 지장물 땅 위 표시 (세계 좌표 그림 · px = 화면 한 화소 m) → 그렸으면 true · 센 값 = DC.ob (시험용)
  function obPaint(c, px, ring) {
    const T0 = c.getTransform(), kx = T0.a;                            // 세계 m → 그림 화소 (y 는 뒤집힘)
    const az = Math.round((((V.az % 360) + 360) % 360) / 45) % 8 * 45 * D2R, rx = Math.cos(az), ry = Math.sin(az);   // 화면 오른쪽 (땅 위 · 45° 단위)
    const fsC = 14 * px * kx, FONT = '700 ' + fsC.toFixed(2) + 'px Malgun Gothic, Segoe UI, sans-serif';
    const cnt = DC.ob;
    const text = (x, y, ang, s, col, align) => {                        // 세계 (x, y) · 세계 각 ang (화면 오른쪽으로 읽히게 뒤집음)
      if (Math.cos(ang) * rx + Math.sin(ang) * ry < 0) ang += Math.PI;
      c.save();
      c.setTransform(1, 0, 0, 1, T0.a * x + T0.c * y + T0.e, T0.b * x + T0.d * y + T0.f);
      c.rotate(-ang);
      c.font = FONT; c.textAlign = align || 'center'; c.textBaseline = 'middle'; c.lineJoin = 'round';
      c.lineWidth = Math.max(2, fsC * 0.24); c.strokeStyle = 'rgba(8, 10, 14, 0.72)'; c.strokeText(s, 0, 0);
      c.fillStyle = col; c.fillText(s, 0, 0);
      c.restore();
      cnt.txt++;
    };
    c.font = FONT;
    for (const L of obst) {
      const P = L.pts, bi = L.bi, m = bi.length;
      if (m < 2) continue;
      const X = new Float64Array(m), Y = new Float64Array(m), Sc = new Float64Array(m);
      for (let j = 0; j < m; j++) {
        X[j] = P[bi[j] * 3] + TX; Y[j] = P[bi[j] * 3 + 1] + TY;
        if (j) Sc[j] = Sc[j - 1] + Math.hypot(X[j] - X[j - 1], Y[j] - Y[j - 1]);
      }
      const Lt = Sc[m - 1], s = L.tag, tw = c.measureText(s).width / kx, half = tw / 2 + 3 * px;
      const Sp = Math.max(16, tw + 60 * px);                            // 글 사이 땅 위 길이 (확대해도 너무 촘촘 · 드문드문하지 않게)
      const at = [];
      if (Lt >= Sp) { const k = Math.floor(Lt / Sp), a0 = (Lt - (k - 1) * Sp) / 2; for (let i = 0; i < k; i++) at.push(a0 + i * Sp); } else if (Lt > tw + 6 * px) at.push(Lt / 2);
      const seg = (a) => { let j = 1; while (j < m - 1 && Sc[j] < a) j++; return j; };
      const ptAt = (a) => { const j = seg(a), d = Sc[j] - Sc[j - 1], t = d > 0 ? clamp((a - Sc[j - 1]) / d, 0, 1) : 0; return [X[j - 1] + (X[j] - X[j - 1]) * t, Y[j - 1] + (Y[j] - Y[j - 1]) * t, j]; };
      const piece = (a, b) => {                                         // 줄의 a → b (평면 길이) 를 길로
        if (b - a < 1e-6) return;
        const p0 = ptAt(a), p1 = ptAt(b);
        c.moveTo(p0[0], p0[1]);
        for (let j = p0[2]; j < p1[2]; j++) c.lineTo(X[j], Y[j]);
        c.lineTo(p1[0], p1[1]);
        cnt.seg++;
      };
      if (L.box && L.box.W / 2 > 2 * px) {                              // 암거: 바깥 테두리 (실제 폭)
        const pg = bandPoly(P, bi, L.box.W / 2);
        if (pg) { c.beginPath(); ring(pg); c.globalAlpha = 0.18; c.fillStyle = L.color; c.fill(); c.globalAlpha = 0.9; c.strokeStyle = L.color; c.lineWidth = 1.4 * px; c.stroke(); c.globalAlpha = 1; }
      }
      c.beginPath();
      let a = 0;
      for (const q of at) { piece(a, Math.max(a, q - half)); a = Math.min(Lt, q + half); }
      piece(a, Lt);
      c.lineCap = 'butt'; c.lineJoin = 'round'; c.setLineDash([]);
      c.strokeStyle = 'rgba(8, 10, 14, 0.55)'; c.lineWidth = 3.6 * px; c.stroke();
      c.strokeStyle = L.color; c.lineWidth = 1.8 * px; c.stroke();
      for (const q of at) { const p = ptAt(q), j = p[2]; text(p[0], p[1], Math.atan2(Y[j] - Y[j - 1], X[j] - X[j - 1]), s, L.color); }
    }
    for (const q of obPts) {                                            // 점: 맨홀 동그라미 · 밸브실 네모 · 전주 · 소화전 = 채운 작은 원
      const x = q.e + TX, y = q.n + TY;
      let r;
      c.beginPath();
      if (q.shape === 'rect') { const w = Math.max(q.w, 4 * px), l = Math.max(q.l, 4 * px); r = Math.hypot(w, l) / 2; c.rect(x - w / 2, y - l / 2, w, l); } else { r = Math.max((q.shape === 'pole' ? q.dia : q.dia) / 2, (q.shape === 'pole' ? 3 : 2.5) * px); c.arc(x, y, r, 0, 2 * Math.PI); }
      if (q.shape === 'pole') { c.fillStyle = q.color; c.fill(); c.strokeStyle = 'rgba(8, 10, 14, 0.7)'; c.lineWidth = 1.2 * px; c.stroke(); } else {
        c.strokeStyle = 'rgba(8, 10, 14, 0.55)'; c.lineWidth = 3.6 * px; c.stroke();
        c.strokeStyle = q.color; c.lineWidth = 1.8 * px; c.stroke();
      }
      if (q.shape !== 'pole') {                                         // 맨홀 뚜껑 (땅 위 · 어두운 원판 + 테두리)
        const rl = Math.max(Math.min(VAULT_LID / 2, (q.shape === 'rect' ? Math.min(q.w, q.l) : q.dia) / 2 * 0.9), 2 * px);
        c.beginPath(); c.arc(x, y, rl, 0, 2 * Math.PI); c.fillStyle = 'rgb(38, 41, 46)'; c.fill(); c.strokeStyle = 'rgb(148, 153, 160)'; c.lineWidth = Math.max(0.05, px); c.stroke();
      }
      if (q.tag) { const ang = az, gx = x + Math.cos(ang) * (r + 4 * px), gy = y + Math.sin(ang) * (r + 4 * px); text(gx, gy, ang, q.tag, q.color, 'left'); }
      cnt.pts++;
    }
    return cnt.seg + cnt.txt + cnt.pts > 0;
  }

  // ---------------------------------------------------------------- 그리기
  function tubeDraw(list, alpha, xr) {
    const ms = list.filter((m) => m.n);
    if (!ms.length || !TP) return;
    gl.useProgram(TP.p);
    gl.uniformMatrix4fv(TP.u.u_vp, false, VW.VPr);
    gl.uniform2f(TP.u.u_fade, 1e9, 2e9);
    gl.uniform1f(TP.u.u_alpha, alpha);
    gl.enable(gl.DEPTH_TEST);
    if (xr) {                                   // 땅 너머 (모델 뒤) 만 · 반투명 · 앞면만
      gl.depthFunc(gl.GREATER); gl.depthMask(false);
      gl.enable(gl.BLEND); gl.blendFuncSeparate(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA, gl.ZERO, gl.ONE);
      gl.enable(gl.CULL_FACE); gl.cullFace(gl.BACK);
    } else { gl.depthFunc(gl.LESS); gl.depthMask(true); gl.disable(gl.BLEND); }
    for (const m of ms) {
      gl.bindVertexArray(m.vao);
      gl.uniform3f(TP.u.u_off, m.o[0] - VW.EP[0], m.o[1] - VW.EP[1], m.o[2] - VW.EP[2]);
      gl.drawElements(gl.TRIANGLES, m.n, gl.UNSIGNED_INT, 0);
    }
    gl.depthFunc(gl.LESS); gl.depthMask(true); gl.disable(gl.BLEND); gl.disable(gl.CULL_FACE);
  }
  function tUse(alpha) {
    gl.useProgram(TT.p);
    gl.uniformMatrix4fv(TT.u.u_vp, false, VW.VPr);
    gl.uniform2f(TT.u.u_fade, 1e9, 2e9);
    gl.uniform1f(TT.u.u_alpha, alpha);
    gl.uniform1f(TT.u.u_above, 0);
    gl.uniform3f(TT.u.u_cam, VW.EP[0], VW.EP[1], VW.EP[2]);           // 결 = 세계 좌표 (관로 좌표)
    if (!CUT.tg) cutUp(new Int32Array(2), 1, 1, []);                  // 터파기 합집합 목록 (없으면 빈 것 · 정수 질감이 단위 0 을 보지 않게)
    gl.activeTexture(gl.TEXTURE7); gl.bindTexture(gl.TEXTURE_2D, CUT.tg);
    gl.activeTexture(gl.TEXTURE8); gl.bindTexture(gl.TEXTURE_2D, CUT.tr);
    gl.activeTexture(gl.TEXTURE0);
    gl.uniform1i(TT.u.u_cg, 7); gl.uniform1i(TT.u.u_cr, 8); gl.uniform4fv(TT.u.u_cb, CUT.cb);
    gl.uniform2i(TT.u.u_cn, CUT.on ? CUT.cn[0] : 0, CUT.on ? CUT.cn[1] : 0);
    gl.uniform1f(TT.u.u_nocut, 0);
  }
  const tOff = (prg, m) => { gl.bindVertexArray(m.vao); gl.uniform3f(prg.u.u_off, m.o[0] - VW.EP[0], m.o[1] - VW.EP[1], m.o[2] - VW.EP[2]); };
  // 구덩이: 1) 기둥 → 스텐실 (모델 면이 기둥 안 = ≠ 0) 2) 그 자리 = 1 · 깊이 지움 3) 안쪽 면 · 가시설 (스텐실 1 · 깊이 씀)
  function pitDraw() {
    const vs = volM.filter((m) => m.n), ps = pitM.concat(vcPitPut()).filter((m) => m.n > m.no);   // + 밸브실 구덩이 안쪽 면
    if (!vs.length) return false;
    gl.enable(gl.STENCIL_TEST); gl.stencilMask(0xff);
    gl.useProgram(TV.p); gl.uniformMatrix4fv(TV.u.u_vp, false, VW.VPr);
    gl.colorMask(false, false, false, false); gl.depthMask(false);
    gl.enable(gl.DEPTH_TEST); gl.depthFunc(gl.LESS); gl.disable(gl.CULL_FACE);
    gl.stencilFunc(gl.ALWAYS, 0, 0xff);
    gl.stencilOpSeparate(gl.BACK, gl.KEEP, gl.INCR_WRAP, gl.KEEP);
    gl.stencilOpSeparate(gl.FRONT, gl.KEEP, gl.DECR_WRAP, gl.KEEP);
    vs.forEach((m) => { tOff(TV, m); gl.drawElements(gl.TRIANGLES, m.n, gl.UNSIGNED_INT, 0); });
    gl.useProgram(FULL.p); gl.bindVertexArray(emptyVao);
    gl.depthMask(true); gl.depthFunc(gl.ALWAYS);
    gl.stencilFunc(gl.LEQUAL, 1, 0xff); gl.stencilOp(gl.KEEP, gl.KEEP, gl.REPLACE);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    gl.colorMask(true, true, true, true); gl.depthFunc(gl.LESS);
    gl.stencilFunc(gl.EQUAL, 1, 0xff); gl.stencilOp(gl.KEEP, gl.KEEP, gl.KEEP);
    tUse(1); gl.disable(gl.BLEND);
    ps.forEach((m) => { tOff(TT, m); gl.drawElements(gl.TRIANGLES, m.n - m.no, gl.UNSIGNED_INT, m.no * 4); });
    return true;
  }
  function shoreAbove() {                     // 가시설이 땅 위로 나온 곳 (구멍 밖 · 지표 아래는 버림 · 모델과 깊이 견줌)
    const sm = pitM.filter((m) => m.ns);
    if (!sm.length) return;
    tUse(1); gl.uniform1f(TT.u.u_above, 1);
    gl.stencilFunc(gl.NOTEQUAL, 1, 0xff);
    sm.forEach((m) => { tOff(TT, m); gl.drawElements(gl.TRIANGLES, m.ns, gl.UNSIGNED_INT, (m.n - m.ns) * 4); });
    gl.uniform1f(TT.u.u_above, 0);
  }
  // 하천 추진 · 횡단 그물 (river.js build3d 면 → 터파기 면과 같은 결 · 땅 위 = 불투명 · 땅 속 = 투시 켜졌을 때 반투명)
  const RV_MAT = { wood: [SH_WOOD, 9], steel: [SH_HP, 10], hpile: [SH_HP, 10], liner: [[0.56, 0.6, 0.63], 11], conc: [[0.66, 0.66, 0.63], 3],
    case: [[0.42, 0.45, 0.5], 12], bag: [[0.86, 0.85, 0.8], 3], sheet: [SH_SHEET, 11] };
  function rvBuild() {
    const o = MO.slice(), VB = [], IB = [];
    const face = (ps, hint, kind) => {
      const m = RV_MAT[kind] || [[0.7, 0.7, 0.7], 7], q = ps.map((p) => [p[0] - o[0], p[1] - o[1], p[2] - o[2]]);
      let nr = ps.length === 4 ? cross3([q[2][0] - q[0][0], q[2][1] - q[0][1], q[2][2] - q[0][2]], [q[3][0] - q[1][0], q[3][1] - q[1][1], q[3][2] - q[1][2]])
        : cross3([q[1][0] - q[0][0], q[1][1] - q[0][1], q[1][2] - q[0][2]], [q[2][0] - q[0][0], q[2][1] - q[0][1], q[2][2] - q[0][2]]);
      const l = Math.hypot(nr[0], nr[1], nr[2]);
      if (l < 1e-12) return;
      const sg = dot3(nr, hint) < 0 ? -1 / l : 1 / l;
      nr = [nr[0] * sg, nr[1] * sg, nr[2] * sg];
      const b = VB.length / VF;
      q.forEach((p) => VB.push(p[0], p[1], p[2], nr[0], nr[1], nr[2], m[0][0], m[0][1], m[0][2], m[1], 1, 99, 99));
      for (let i = 1; i + 1 < q.length; i++) IB.push(b, b + i, b + i + 1);
    };
    if (RV) for (const L of lines) for (const pl of rvPlans(L)) RV.build3d(pl, face);
    return { o: o, v: Float32Array.from(VB), i: Uint32Array.from(IB) };
  }
  function rvDraw() {
    if (!RV || !TT || !S.pipes || rvHide) return;
    meshPut(rvM, 'r|' + pipeGen + '|' + selGen + '|' + (DEM ? '' : HM.ver), rvBuild);
    if (!rvM.n) return;
    tUse(1); gl.uniform1f(TT.u.u_nocut, 1);                             // 하천 추진 · 횡단 구조물 = 밸브실 구덩이 자르기에 안 걸리게 (1215 검토)
    gl.disable(gl.STENCIL_TEST); gl.enable(gl.DEPTH_TEST); gl.depthFunc(gl.LESS); gl.depthMask(true); gl.disable(gl.BLEND);
    tOff(TT, rvM);
    gl.drawElements(gl.TRIANGLES, rvM.n, gl.UNSIGNED_INT, 0);
    if (xray) {
      gl.uniform1f(TT.u.u_alpha, XR_ALPHA);
      gl.depthFunc(gl.GREATER); gl.depthMask(false);
      gl.enable(gl.BLEND); gl.blendFuncSeparate(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA, gl.ZERO, gl.ONE);
      gl.drawElements(gl.TRIANGLES, rvM.n, gl.UNSIGNED_INT, 0);
      gl.depthFunc(gl.LESS); gl.depthMask(true); gl.disable(gl.BLEND);
    }
  }
  function ug3d() {
    if (!TP) return;
    const sel = edSel(), base = S.cover + '|' + HM.ver + '|' + (DT.on ? 'd' : 'm') + '|' + gdKey();   // 부지정지가 바뀌면 관 · 구덩이도 다시
    if (S.pipes) tubesPut(sel, base);
    if (obShow()) obPut();
    const tubes = S.pipes ? tubeM.filter((m) => m.n) : [], obs = obShow() && obM.n ? [obM] : [];
    const pit = trGL() && pitPut(base, sel) && pitDraw();
    if (pit) tubeDraw(obs.concat(tubes), 1, false);        // 구멍 안 = 불투명 (벽 · 바닥과 깊이 견줌)
    if (pit) gl.stencilFunc(gl.NOTEQUAL, 1, 0xff);         // 아래는 구멍 밖
    tubeDraw(obs.concat(tubes), 1, false);                 // 모델 위로 드러난 곳
    // 투시 (땅 너머 반투명): 구덩이가 있으면 관은 구멍 안만 (360 과 같음 · 구멍 가장자리 너머 관이 길 위에 놓인 듯 보이지 않게) · 지장물은 늘
    if (xray && !pit) tubeDraw(tubes, XR_ALPHA, true);
    if (xray || pit) tubeDraw(obs, OB_ALPHA, true);
    if (pit) { shoreAbove(); gl.disable(gl.STENCIL_TEST); }
    rvDraw();                                              // 하천 추진 · 횡단 (수직구 · 케이싱 · 가물막이)
    vcDraw(!!pit);                                         // 신설관 밸브실 (몸통 · 뚜껑)
    window.__pipes = { lines: lines.length, tris: (tubeM[0].n + tubeM[1].n) / 3, pit: !!pit, river: rvM.n / 3 };
  }
  function draw() {
    const dpr = Math.min(2, devicePixelRatio || 1), w = Math.max(1, cv.clientWidth), h = Math.max(1, cv.clientHeight), W = Math.round(w * dpr), H = Math.round(h * dpr);
    if (cv.width !== W || cv.height !== H) { cv.width = W; cv.height = H; }
    if (ovc.width !== W || ovc.height !== H) { ovc.width = W; ovc.height = H; }
    if ((S.pipes && (S.depth || (!DEM && rvAny()))) || VC.list.length) hmSync();   // + 밸브실이 있으면 (뚜껑을 보이는 모델 면에 놓음 · JACK 1215)   // 구덩이 벽 높이 · dem.js 없을 때 하천 하상 (처음 · 관로 범위가 바뀔 때만)
    gdSync();                                                            // 부지정지 그물 · 높이 질감 (바뀌었을 때만 · 모델 면 높이 그리기가 있어 화면 그리기 앞에서)
    gl.viewport(0, 0, W, H);
    gl.colorMask(true, true, true, true); gl.depthMask(true); gl.stencilMask(0xff);
    gl.clearColor(0.106, 0.122, 0.149, 1); gl.clearStencil(0); gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT | gl.STENCIL_BUFFER_BIT);
    ov.setTransform(1, 0, 0, 1, 0, 0); ov.clearRect(0, 0, W, H);
    if (WLK.on) {                                                        // 관측뷰 = 하늘 (JACK 1215 «관측뷰일 때는 하늘 표현») · 가로 띠 48 줄을 올려본 각에 따라 칠함 (지평선 = 뿌연 흰빛 → 위 = 파랑 · 지평선 아래 = 옅은 안개)
      const NB = 48, tf = Math.tan(V.fov * Math.PI / 360), hz = [0.80, 0.87, 0.94], zn = [0.25, 0.50, 0.86], lo = [0.62, 0.68, 0.72];
      gl.enable(gl.SCISSOR_TEST);
      for (let k = 0; k < NB; k++) {
        const y0 = Math.round(k * H / NB), y1 = Math.round((k + 1) * H / NB), yn = ((y0 + y1) / 2 / H) * 2 - 1, el = WLK.pitch + Math.atan(yn * tf) * 180 / Math.PI;
        const t = el >= 0 ? Math.pow(clamp(el / 55, 0, 1), 0.65) : clamp(-el / 12, 0, 1), c0 = hz, c1 = el >= 0 ? zn : lo;
        gl.scissor(0, y0, W, Math.max(1, y1 - y0));
        gl.clearColor(c0[0] + (c1[0] - c0[0]) * t, c0[1] + (c1[1] - c0[1]) * t, c0[2] + (c1[2] - c0[2]) * t, 1); gl.clear(gl.COLOR_BUFFER_BIT);
      }
      gl.disable(gl.SCISSOR_TEST);
    }
    if (!mesh) return;
    VW = view(W, H, w, h);
    const M = VW.M;
    decalSync();
    gl.enable(gl.DEPTH_TEST); gl.depthFunc(gl.LESS); gl.disable(gl.BLEND);
    const gsOn = GS.on && GS.ready && !!GS.prog;                       // 가우시안 보기: 그물은 깊이만 → 가우시안 → 땅 위 그림 → 관 · 터파기
    const dtm = (DT.on || (gsOn && gsSurfDT())) && !!DT.parts, dsm = DS.on && !dtm && !gsOn && !!DS.zr, SP = dtm ? DTP : dsm ? DSP : MESH;   // 맨땅 보기 = 질감 모델 대신 땅 그물 (땅 위 그림은 같이)
    gl.useProgram(SP.p); gl.uniformMatrix4fv(SP.u.M, false, M);
    if (!dtm && !dsm) gl.uniform1i(MESH.u.tex, 0);
    if (dsm) { gl.uniform2f(DSP.u.zr, DS.zr[0], DS.zr[1]); gl.uniform1f(DSP.u.h0, H0); gl.uniform1f(DSP.u.ci, CT.minor); gl.uniform1f(DSP.u.cj, CT.every); gl.uniform1f(DSP.u.mtOn, 0); }
    gl.uniform1i(SP.u.dg, 1); gl.uniform1i(SP.u.dl, 2);
    const dOn = DC.g && (DC.g.on || DC.l.on);
    gl.uniform1f(SP.u.dOn, dOn ? 1 : 0);
    if (DC.g) {
      const OFF = [1e9, 1e9, 1, 1];                       // 그림 없음 = 늘 범위 밖
      gl.activeTexture(gl.TEXTURE1); gl.bindTexture(gl.TEXTURE_2D, DC.g.t); gl.uniform4fv(SP.u.rg, DC.g.on ? DC.g.r : OFF);
      gl.activeTexture(gl.TEXTURE2); gl.bindTexture(gl.TEXTURE_2D, DC.l.t); gl.uniform4fv(SP.u.rl, DC.l.on ? DC.l.r : OFF);
    }
    gdBind(SP);                                                          // 부지정지: 정지 면 위 모델 면 버리기 (높이 질감 · 단위 4)
    gl.activeTexture(gl.TEXTURE0);
    if (gsOn) gl.colorMask(false, false, false, false);
    if (dtm) dtDraw(M);
    else for (const p of mesh.parts) { gl.bindTexture(gl.TEXTURE_2D, p.tex); gl.bindVertexArray(p.vao); gl.drawArrays(gl.TRIANGLES, 0, p.n); }
    if (gsOn) {
      gl.colorMask(true, true, true, true);
      gsDraw(VW);
      if (dOn && DCO && DC.g) {                                       // 땅 위 그림 (터파기 영역 · 관 띠) = 같은 그물 깊이에 덧칠
        gl.useProgram(DCO.p); gl.uniformMatrix4fv(DCO.u.M, false, M); gl.uniform1i(DCO.u.dg, 1); gl.uniform1i(DCO.u.dl, 2);
        gl.uniform4fv(DCO.u.rg, DC.g.on ? DC.g.r : [1e9, 1e9, 1, 1]); gl.uniform4fv(DCO.u.rl, DC.l.on ? DC.l.r : [1e9, 1e9, 1, 1]);
        gl.depthFunc(gl.LEQUAL); gl.depthMask(false); gl.enable(gl.BLEND); gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
        if (dtm) for (const p of DT.parts) { gl.bindVertexArray(p.vao); gl.drawElements(gl.TRIANGLES, p.n, p.it, 0); }
        else for (const p of mesh.parts) { gl.bindVertexArray(p.vao); gl.drawArrays(gl.TRIANGLES, 0, p.n); }
        gl.disable(gl.BLEND); gl.depthMask(true); gl.depthFunc(gl.LESS);
      }
    }
    gdDraw();                                                            // 부지정지 정지 면 (평탄면 · 사면 · 소단 · 셰이더 결)
    ug3d();
    aiDraw();                                                          // AI 석축 높이 면 (반투명)
    gl.bindVertexArray(null);
    drawChecks(M);
    overlay();
    lodSoon();
    window.__drawn = (window.__drawn || 0) + 1;
  }
  function loop() {
    if (WLK.on) wkStep();                                                 // 관측뷰 (걷기) : 이동 · 중력
    if (ED.want) edApply();
    if (FLASH.L.length) dirty = true;
    if (dirty) { dirty = false; draw(); pfSync(); }
    cfCheck();
    cfUI();
    if (QT.on) qtyUI();
    shUI();
    rvUI();
    vcUI();
    aiUI();
    gdUI();
    if (ED.on) {
      $('edChip').dataset.sel = String(ED.sel);
      const rz = ED.sel >= 0 && window.RV_PIPES && Array.isArray(window.RV_PIPES.lines) ? window.RV_PIPES.lines[ED.sel] : null, z0b = $('edZ0'), hz = !(rz && rz.hasZ === true);
      if (z0b.hidden !== hz) z0b.hidden = hz;                            // [토피로 되돌리기] = 고른 관에 높이가 있을 때만
    }
    requestAnimationFrame(loop);
  }

  // ---------------------------------------------------------------- 화면 ↔ 관로 좌표 (360 의 camc · scr 와 같은 약속: x 오른쪽 · y 위 · z 앞)
  function camc(e, n, z) {
    const rel = [e + TX - VW.E[0], n + TY - VW.E[1], z + TZ - VW.E[2]];
    return [dot(rel, VW.r), dot(rel, VW.u), dot(rel, VW.f)];
  }
  function scr(q) { return [VW.w / 2 + q[0] / q[2] * (VW.w / 2) / VW.tanH, VW.h / 2 - q[1] / q[2] * (VW.h / 2) / VW.tanV]; }
  const toScr = (e, n, z) => { const q = camc(e, n, z); return q[2] > NEAR ? scr(q) : null; };
  function segPick(a, b, x, y) {
    if (a[2] < NEAR && b[2] < NEAR) return null;
    let ta = 0, tb = 1;
    if (a[2] < NEAR) ta = (NEAR - a[2]) / (b[2] - a[2]); else if (b[2] < NEAR) tb = (NEAR - a[2]) / (b[2] - a[2]);
    const at = (t) => [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t];
    const qa = at(ta), qb = at(tb), sa = scr(qa), sb = scr(qb);
    const dx = sb[0] - sa[0], dy = sb[1] - sa[1], l2 = dx * dx + dy * dy;
    const s = l2 > 0 ? clamp(((x - sa[0]) * dx + (y - sa[1]) * dy) / l2, 0, 1) : 0;
    const u = s / qb[2] / ((1 - s) / qa[2] + s / qb[2]);
    return { d: Math.hypot(x - sa[0] - s * dx, y - sa[1] - s * dy), t: ta + (tb - ta) * u, q: [sa[0] + s * dx, sa[1] + s * dy] };
  }
  // 관 L 에서 화면 (x, y) 에 가장 가까운 곳 { k, t, d (px), de (관 가장자리에서 px) } · 땅 위 선 + (터파기 · 투시) 관 중심
  function viewPick(L, x, y) {
    const Pp = L.pts, cnt = Pp.length / 3, kx = (VW.w / 2) / VW.tanH;
    const zf = S.depth || xray ? [gAt, zcAt] : [gAt];
    let best = null;
    for (let k = 0; k + 1 < cnt; k++) {
      for (const f of zf) {
        const a = camc(Pp[k * 3], Pp[k * 3 + 1], f(L, k)), b = camc(Pp[k * 3 + 3], Pp[k * 3 + 4], f(L, k + 1));
        const r = segPick(a, b, x, y);
        if (!r) continue;
        const z = a[2] + (b[2] - a[2]) * r.t, de = r.d - (z > NEAR ? L.dia / 2 * kx / z : 0);
        if (!best || de < best.de) best = { k: k, t: r.t, d: r.d, de: de };
      }
    }
    return best;
  }
  const PICK_DE = DEV ? 14 : 6;                                          // 스마트폰 · 태블릿 = 손가락 → 넓게 (JACK 1214)
  const pickOf = (view, L, x, y) => viewPick(L, x, y);
  function lineAt(view, x, y) {
    let best = -1, bd = PICK_DE;
    for (const L of lines) { const r = viewPick(L, x, y); if (r && r.de <= bd) { bd = r.de; best = L.src; } }
    return best;
  }
  function inPoly(p, x, y) {
    let inside = false;
    for (let a = 0, b = p.length - 2; a < p.length; b = a, a += 2) {
      if ((p[a + 1] > y) !== (p[b + 1] > y) && x < (p[b] - p[a]) * (y - p[a + 1]) / (p[b + 1] - p[a + 1]) + p[a]) inside = !inside;
    }
    return inside;
  }
  function handleAt(view, x, y) {
    const L = edLine();
    if (!L) return -1;
    let best = -1, bd = Infinity;
    for (const hd of S.hnd) { const d = Math.hypot(x - hd.sx, y - hd.sy); if ((d < 10 || inPoly(hd.poly, x, y)) && d < bd) { bd = d; best = hd.i; } }
    return best;
  }
  function vtxAt(view, x, y) {
    if (!ED.on) return null;
    let best = null, bd = Infinity;
    for (const hd of S.vtx) { const d = Math.hypot(x - hd.sx, y - hd.sy); if ((d < 9 || inPoly(hd.poly, x, y)) && d < bd) { bd = d; best = { src: hd.src, i: hd.i }; } }
    return best;
  }
  function pickPoint(L, pk) {
    const Pp = L.pts, k = pk.k, t = pk.t, za = Pp[k * 3 + 2], zb = Pp[k * 3 + 5];
    return [Pp[k * 3] + (Pp[k * 3 + 3] - Pp[k * 3]) * t, Pp[k * 3 + 1] + (Pp[k * 3 + 4] - Pp[k * 3 + 1]) * t,
      L.hasZ && Number.isFinite(za) && Number.isFinite(zb) ? za + (zb - za) * t : null, gAt(L, k) + (gAt(L, k + 1) - gAt(L, k)) * t];
  }
  // 고르기 그물 (3D 모델만 · 세계 위치 · 시점이 같으면 다시 안 그림 → 끄는 동안 1 화소만 읽음)
  const PB = { fb: null, tex: null, dep: null, W: 0, H: 0, key: '', renders: 0 };
  function pickAt(x, y) {
    if (!mesh || !fext) return null;
    const dpr = Math.min(2, devicePixelRatio || 1), W = cv.width, H = cv.height;
    if (!PB.fb || PB.W !== W || PB.H !== H) {
      if (PB.fb) { gl.deleteFramebuffer(PB.fb); gl.deleteTexture(PB.tex); gl.deleteRenderbuffer(PB.dep); }
      PB.fb = gl.createFramebuffer(); PB.tex = gl.createTexture(); PB.dep = gl.createRenderbuffer(); PB.W = W; PB.H = H; PB.key = '';
      gl.bindTexture(gl.TEXTURE_2D, PB.tex); gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA32F, W, H, 0, gl.RGBA, gl.FLOAT, null);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
      gl.bindRenderbuffer(gl.RENDERBUFFER, PB.dep); gl.renderbufferStorage(gl.RENDERBUFFER, gl.DEPTH_COMPONENT24, W, H);
      gl.bindFramebuffer(gl.FRAMEBUFFER, PB.fb); gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, PB.tex, 0);
      gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.RENDERBUFFER, PB.dep);
    }
    gl.bindFramebuffer(gl.FRAMEBUFFER, PB.fb);
    const dtm = (DT.on || gsSurfDT()) && !!DT.parts, M = view(W, H).M, key = M.join(',') + '|' + mesh.parts.length + '|' + (dtm ? 'd' : 'm');   // 가우시안만 = 맨땅 그물에서
    if (key !== PB.key) {
      PB.key = key; PB.renders++;
      gl.viewport(0, 0, W, H);
      gl.colorMask(true, true, true, true); gl.depthMask(true);
      gl.clearBufferfv(gl.COLOR, 0, [0, 0, 0, -1]); gl.clear(gl.DEPTH_BUFFER_BIT); gl.enable(gl.DEPTH_TEST); gl.depthFunc(gl.LESS); gl.disable(gl.BLEND); gl.disable(gl.STENCIL_TEST);
      gl.useProgram(PICK.p); gl.uniformMatrix4fv(PICK.u.M, false, M); gl.uniform1f(PICK.u.id, 0);
      if (dtm) for (const p of DT.parts) { gl.bindVertexArray(p.vao); gl.drawElements(gl.TRIANGLES, p.n, p.it, 0); }    // 맨땅 보기 = 땅 그물에서 고름
      else for (const p of mesh.parts) { gl.bindVertexArray(p.vao); gl.drawArrays(gl.TRIANGLES, 0, p.n); }
    }
    const px = new Float32Array(4);
    gl.readPixels(clamp(Math.round(x * dpr), 0, W - 1), clamp(Math.round(H - y * dpr), 0, H - 1), 1, 1, gl.RGBA, gl.FLOAT, px);
    gl.bindFramebuffer(gl.FRAMEBUFFER, null); gl.bindVertexArray(null);
    return px[3] < 0 ? null : { p: [px[0], px[1], px[2]] };
  }
  // 화면 점 → 땅 [e, n, z] (관로 좌표): 3D 모델 면 · 하늘이면 z0 높이 면과 만남
  // 화면 한 점 → 땅 위 자리 (관로 좌표). plane = 3D 모델 면을 건너뛰고 «매끈한 땅 높이 수평면» 과 만나는 점을 땅 높이로 두세 번 다시 맞춤
  // (꼭짓점 끌기 · 통째로 옮기기: 모델 면(차 · 나무 · 연석)을 집으면 손잡이가 커서에서 튐 · 360 과 같은 수평면 방식 · 1126 검토)
  function groundHit(x, y, z0, plane) {
    if (!plane) {
      const h = pickAt(x, y);
      if (h) return [h.p[0] - TX, h.p[1] - TY, h.p[2] - TZ];
    }
    const vw = vwNow(), nx = (x - vw.w / 2) / (vw.w / 2), ny = (vw.h / 2 - y) / (vw.h / 2);
    const d = unit3([0, 1, 2].map((i) => vw.f[i] + nx * vw.tanH * vw.r[i] + ny * vw.tanV * vw.u[i]));
    const E = vw.EP;
    if (Math.abs(d[2]) < 1e-6) return null;
    let z = Number.isFinite(z0) ? z0 : H0;
    for (let it = 0; it < 3; it++) {
      const t = (z - E[2]) / d[2];
      if (!(t > 0)) return null;
      const p = [E[0] + t * d[0], E[1] + t * d[1], z];
      if (!plane || it === 2) return p;
      const g = groundAt(p[0], p[1]);
      if (!Number.isFinite(g) || Math.abs(g - z) < 0.01) return p;
      z = g;
    }
    return null;
  }
  // 불러온 것 (관로 좌표 상자 [e0, n0, e1, n1]) 이 화면에 꽉 차게 (JACK 1216 «SHP 로 관로든 지장물이든 불렀으면 부른 위치로 줌인 · 어디로 왔는지 모르겠어»)
  //   짧으면 전체 · 길면 (100 m 넘음) 현장 가운데에 가장 가까운 자리를 가까이 · 들어온 것을 5초 굵게 깜박 (L = 관 · 지장물 줄 {pts, g, e0 …} 또는 점 {e, n, g})
  const FLASH = { L: [], t: 0 };
  function goFit(b, L) {
    if (!b || !b.every(Number.isFinite)) return;
    if (WLK.on || WLK.arm) wkStop();
    const sz = Math.max(b[2] - b[0], b[3] - b[1]);
    let e = (b[0] + b[2]) / 2, n = (b[1] + b[3]) / 2;
    if (sz > 100 && L && L.length && mesh) {
      const cx = (mesh.meta.min[0] + mesh.meta.max[0]) / 2 - TX, cy = (mesh.meta.min[1] + mesh.meta.max[1]) / 2 - TY;
      let bd = Infinity;
      for (const q of L) { const P = q.pts || [q.e, q.n, 0]; for (let k = 0; k < P.length; k += 3) { const d = Math.hypot(P[k] - cx, P[k + 1] - cy); if (d < bd) { bd = d; e = P[k]; n = P[k + 1]; } } }
    }
    const g = groundAt(e, n);
    V.tgt = [e + TX, n + TY, (Number.isFinite(g) ? g : H0) + TZ];
    V.d = clamp(sz * 1.4, 25, 110) * Math.min(1.4, devFit());
    if (V.el < 35) V.el = 45;
    FLASH.L = L || []; FLASH.t = performance.now() + 5000;
    redraw();
  }
  function flashOv() {
    const left = FLASH.t - performance.now();
    if (!FLASH.L.length || left <= 0) { FLASH.L = []; return; }
    const a = 0.35 + 0.6 * Math.abs(Math.cos(left / 260));
    ov.save(); ov.lineCap = 'round'; ov.lineJoin = 'round'; ov.globalAlpha = a;
    for (const q of FLASH.L) {
      if (!q.pts) { const c = toScr(q.e, q.n, q.g); if (c) { ov.beginPath(); ov.arc(c[0], c[1], 12, 0, 6.2832); ov.strokeStyle = '#22d3ee'; ov.lineWidth = 4; ov.stroke(); } continue; }
      ov.beginPath();
      for (let k = 0; k + 1 < q.pts.length / 3; k++) {
        const u = toScr(q.pts[k * 3], q.pts[k * 3 + 1], q.g[k]), w = toScr(q.pts[k * 3 + 3], q.pts[k * 3 + 4], q.g[k + 1]);
        if (u && w) { ov.moveTo(u[0], u[1]); ov.lineTo(w[0], w[1]); }
      }
      ov.strokeStyle = PIN_DARK; ov.lineWidth = 9; ov.stroke(); ov.strokeStyle = '#22d3ee'; ov.lineWidth = 5; ov.stroke();
    }
    ov.restore();
  }
  const boxOf = (L) => L.reduce((m, q) => [Math.min(m[0], q.e0), Math.min(m[1], q.n0), Math.max(m[2], q.e1), Math.max(m[3], q.n1)], [Infinity, Infinity, -Infinity, -Infinity]);
  function goTo(e, n, g) {
    V.tgt = [e + TX, n + TY, (Number.isFinite(g) ? g : H0) + TZ];
    V.d = Math.min(V.d, 30);
    redraw();
  }

  // ---------------------------------------------------------------- 겹쳐 그리기 (화면 위: 이름표 · 손잡이 · 가시설 시작점 · 간섭 고리)
  const PIN = '#facc15', PIN2 = '#22d3ee', PIN_DARK = 'rgba(8, 10, 14, 0.9)';
  function roundRect(c, x, y, w, h, r) {
    c.beginPath();
    if (c.roundRect) { c.roundRect(x, y, w, h, r); return; }
    c.moveTo(x + r, y); c.arcTo(x + w, y, x + w, y + h, r); c.arcTo(x + w, y + h, x, y + h, r); c.arcTo(x, y + h, x, y, r); c.arcTo(x, y, x + w, y, r); c.closePath();
  }
  const circ = (sx, sy, r) => { const p = []; for (let q = 0; q < 16; q++) { const t = q / 16 * 2 * Math.PI; p.push(sx + r * Math.cos(t), sy + r * Math.sin(t)); } return p; };
  function overlay() {
    const dpr = VW.W / VW.w, w = VW.w, h = VW.h, cx = w / 2, cy = h / 2;
    ov.setTransform(dpr, 0, 0, dpr, 0, 0);
    S.hnd = []; S.vtx = []; ZG.on = false;
    objOv();                                                             // 고른 가시설 · 하천 객체 파란 덧그림
    vcGuideOv();                                                         // 밸브실 찍는 중 = 관 위 가이드점
    // ---- 이름표 (관로 · 지장물): 화면 가운데에서 가장 가까운 관 위 점 · «관경 · 토피»
    const labels = [];
    const near = (L, zf, cand) => {
      const Pp = L.pts, cnt = Pp.length / 3;
      let best = Infinity, out = null;
      for (let k = 0; k + 1 < cnt; k++) {
        const a = camc(Pp[k * 3], Pp[k * 3 + 1], zf(L, k)), b = camc(Pp[k * 3 + 3], Pp[k * 3 + 4], zf(L, k + 1));
        const r = segPick(a, b, cx, cy);
        if (!r) continue;
        const qx = r.q[0], qy = r.q[1], qd = Math.hypot(qx - cx, qy - cy);
        if (qd < best && qx > 10 && qx < w - 10 && qy > 10 && qy < h - 10) { best = qd; out = { x: qx, y: qy, k: k, t: r.t }; }
      }
      return out && cand(out);
    };
    if (SHOW.lbl && S.pipes) {
      for (const L of lines) {
        if (!L.label) continue;
        const r = near(L, S.depth || xray ? zcAt : gAt, (o) => {
          const g = gAt(L, o.k) + (gAt(L, o.k + 1) - gAt(L, o.k)) * o.t, z = zcAt(L, o.k) + (zcAt(L, o.k + 1) - zcAt(L, o.k)) * o.t;
          return { x: o.x, y: o.y, text: L.label + ' · 토피 ' + (g - z - L.dia / 2).toFixed(1) + ' m', color: L.color };
        });
        if (r) labels.push(r);
      }
    }
    if (SHOW.lbl && obShow()) {                                          // 지장물 이름표 = 지장물 레이어를 따름 ([관로] 를 꺼도 남음 · JACK 1216)
      for (const L of obst) { const r = near(L, S.depth || xray ? obZ : (Lq, k) => Lq.g[k], (o) => ({ x: o.x, y: o.y, text: L.text, color: L.color, ob: true })); if (r) labels.push(r); }
    }
    if (labels.length) {
      ov.font = '600 12px Malgun Gothic, Segoe UI, sans-serif'; ov.textAlign = 'left'; ov.textBaseline = 'middle';
      for (const lb of labels) {
        const tw = ov.measureText(lb.text).width, pw = tw + 22, ph = 22;
        const bx = clamp(lb.x - pw / 2, 4, w - pw - 4), by = clamp(lb.ob ? lb.y + 12 : lb.y - ph - 12, 4, h - ph - 4);
        roundRect(ov, bx, by, pw, ph, 11); ov.fillStyle = 'rgba(12, 14, 20, 0.85)'; ov.fill();
        ov.beginPath();
        if (lb.ob) { ov.arc(bx + 11, by + ph / 2, 3.2, 0, 2 * Math.PI); ov.strokeStyle = lb.color; ov.lineWidth = 2; ov.stroke(); } else { ov.arc(bx + 11, by + ph / 2, 4, 0, 2 * Math.PI); ov.fillStyle = lb.color; ov.fill(); }
        ov.fillStyle = '#fff'; ov.fillText(lb.text, bx + 19, by + ph / 2 + 0.5);
      }
    }
    aiLabel(w, h);                                                       // AI 부대공 고른 후보 이름표
    // ---- 지장물 간섭 자리: 빨간 고리 (간섭 카테고리를 폈을 때만 · 자리 = 관과 지장물이 가장 가까운 두 점의 가운데 · 높이까지 · JACK 1127)
    S.cfr = [];
    if (S.pipes && obShow() && catIs('cf')) {
      for (const sp of CF.list) {
        const s = toScr(sp.e, sp.n, sp.z);
        if (!s) continue;
        S.cfr.push([s[0], s[1]]);
        ov.beginPath(); ov.arc(s[0], s[1], 9, 0, 2 * Math.PI);
        ov.strokeStyle = 'rgba(8, 10, 14, 0.85)'; ov.lineWidth = 5; ov.stroke();
        ov.strokeStyle = CF_RED; ov.lineWidth = 2.6; ov.stroke();
      }
    }
    // ---- 관로 고치기: 다른 관 원래 꼭짓점 (작은 청록 원 · 끌면 그 관을 고르고 옮김) · 고른 관 손잡이 (고른 점 노랑 · 마우스 올린 것 크게)
    if (ED.on && S.pipes) {
      for (const L of lines) {
        if (L.src === ED.sel) continue;
        L.ctrl.forEach((k, i) => {
          const s = toScr(L.pts[k * 3], L.pts[k * 3 + 1], gAt(L, k));
          if (!s || s[0] < -20 || s[1] < -20 || s[0] > w + 20 || s[1] > h + 20) return;
          S.vtx.push({ sx: s[0], sy: s[1], poly: circ(s[0], s[1], 4.5), src: L.src, i: i });
        });
      }
      ov.beginPath();
      for (const hd of S.vtx) { ov.moveTo(hd.sx + 4.5, hd.sy); ov.arc(hd.sx, hd.sy, 4.5, 0, 2 * Math.PI); }
      ov.fillStyle = PIN2; ov.fill(); ov.strokeStyle = PIN_DARK; ov.lineWidth = 1.5; ov.stroke();
      const EL = edLine();
      if (EL) {
        EL.ctrl.forEach((k, i) => {
          const s = toScr(EL.pts[k * 3], EL.pts[k * 3 + 1], gAt(EL, k));
          if (!s || s[0] < -20 || s[1] < -20 || s[0] > w + 20 || s[1] > h + 20) return;
          const r = i === ED.hov ? 8 : 6;
          S.hnd.push({ i: i, sx: s[0], sy: s[1], poly: circ(s[0], s[1], r), r: r });
        });
        for (const hd of S.hnd) {
          ov.beginPath(); ov.arc(hd.sx, hd.sy, hd.r, 0, 2 * Math.PI);
          ov.fillStyle = hd.i === ED.hi ? PIN : PIN2; ov.fill();
          ov.strokeStyle = PIN_DARK; ov.lineWidth = hd.i === ED.hov ? 2.5 : 1.5; ov.stroke();
        }
        if (ED.snap && ED.down) { ov.beginPath(); ov.arc(ED.snap.x, ED.snap.y, 11, 0, 2 * Math.PI); ov.strokeStyle = 'rgba(8, 10, 14, 0.8)'; ov.lineWidth = 4.5; ov.stroke(); ov.strokeStyle = '#22d3ee'; ov.lineWidth = 2.2; ov.stroke(); }   // 달라붙은 끝점 고리
        if (!ED.cut && ED.hi >= 0 && ED.hi < EL.ctrl.length) zgDraw(EL);   // 고른 점 = 관 중심에 위아래 화살표 (높이)
      }
    }
    // ---- 가시설 시작점 (찍는 중): 노란 고리
    if (SH.a) {
      const s = toScr(SH.a.e, SH.a.n, SH.a.g);
      if (s) {
        ov.beginPath(); ov.arc(s[0], s[1], 6, 0, 2 * Math.PI);
        ov.lineWidth = 4; ov.strokeStyle = PIN_DARK; ov.stroke();
        ov.lineWidth = 2.2; ov.strokeStyle = PIN; ov.stroke();
      }
    }
    pfOv();
    flashOv();                                    // 방금 불러온 것 깜박
    ptOv();                                       // 속성표에서 고른 관 (노란 덧그림)
    mkOv();                                       // 마커 (번호 핀)
    gdOverlay(w, h);                              // 부지정지 테두리 · 고른 부지 이름표
    msOverlay();                                  // 재기 · 새 관 · 잘라내기 · 원본 사진 자리 (오른쪽 메뉴)
  }

  // ---------------------------------------------------------------- 지하 시설물 칸: 표현 (영역 · 터파기) · [단면] · 표시 항목 · 평균매설깊이
  function setOn(el, on) { el.classList.toggle('on', !!on); }
  function setPipes(on) {
    S.pipes = !!on;
    if (!S.pipes && ED.on) edMode(false);
    setOn($('tgPipes'), S.pipes);
    $('ugMode').classList.toggle('off', !S.pipes);
    if (!S.pipes) cardHide();
    redraw();
    requestAnimationFrame(() => requestAnimationFrame(redraw));         // 켠 뒤 한 장 더 (JACK 1215 «다시 눌러도 안 켜지고 줌 해야 보임» — 재현 못 함 · 그물 · 땅 위 그림이 한 장 늦을 때 대비)
    setTimeout(redraw, 250);
  }
  $('tgPipes').addEventListener('click', () => setPipes(!S.pipes));
  const MODE_BTN = { area: 'mSurf', trench: 'mDepth' };
  function setMode(m) {
    if (MODES.indexOf(m) < 0) m = 'area';
    S.mode = m;
    S.depth = m === 'trench';
    if (!S.pipes) setPipes(true);                                        // 터파기 영역 · 터파기 = 관로도 켬
    cardHide();
    modeUI();
    redraw();
  }
  function modeUI() {
    Object.keys(MODE_BTN).forEach((k) => setOn($(MODE_BTN[k]), S.mode === k));
    document.body.dataset.mode = S.mode;
    $('ugShow').hidden = S.mode !== 'trench';
    $('ugLegend').hidden = S.mode !== 'area';
  }
  Object.keys(MODE_BTN).forEach((k) => $(MODE_BTN[k]).addEventListener('click', () => setMode(k)));
  function showSet(k, on) { SHOW[k] = !!on; lsSet(SHOW_KEY, SHOW); ugUI(); redraw(); }
  function ugUI() {
    setOn($('tgPit'), trOn());
    setOn($('tgLbl'), SHOW.lbl);
    setOn($('lgTmp'), SHOW.tmp);
    setOn($('lgPerm'), SHOW.perm);
    const d = trDefault();
    ['ugTag', 'secTag'].forEach((id) => { const t = $(id); t.textContent = d ? '가시화 기본값' : '직접 입력'; t.classList.toggle('user', !d); });
  }
  $('tgPit').addEventListener('click', () => trSet({ on: !trOn() }));
  $('tgLbl').addEventListener('click', () => showSet('lbl', !SHOW.lbl));
  $('lgTmp').addEventListener('click', () => showSet('tmp', !SHOW.tmp));
  $('lgPerm').addEventListener('click', () => showSet('perm', !SHOW.perm));
  const coverEl = $('cover');
  coverEl.value = String(round(S.cover, 2));
  coverEl.addEventListener('input', () => { if (isNum(coverEl.value)) setCover(Number(coverEl.value), coverEl); });
  coverEl.addEventListener('change', () => { coverEl.value = String(round(S.cover, 2)); });
  function setCover(v, from) {
    hxNote('cfg');
    S.cover = clamp(v, 0, 20);
    if (from !== coverEl) coverEl.value = String(round(S.cover, 2));
    secUI();
    redraw();
  }
  // 오른쪽 칸 폭 끌어 바꾸기 (JACK 1126 «오른쪽 옵션 창을 좌우로 크기 조정») — 칸 왼쪽 가장자리 손잡이 · 이 PC 에 기억 · 두 번 누르면 처음 폭
  (function sideGripInit() {
    const side = $('side'), KEY = 'rv_map3d:sideW', MIN = 260, root = document.documentElement;
    if (!side || !window.ResizeObserver) return;
    const maxW = () => Math.max(MIN, Math.round(window.innerWidth * 0.6));
    const apply = (w) => root.style.setProperty('--sideW', Math.round(Math.max(MIN, Math.min(w, maxW()))) + 'px');
    const sv = Number(lsGet(KEY)); if (sv > 0) apply(sv);               // 저장소가 막힌 브라우저에서도 화면이 멈추지 않게 (1126 검토)
    const g = document.createElement('div'); g.id = 'sideGrip'; g.title = '끌어서 폭 바꾸기 · 두 번 누르면 처음 폭';
    document.body.appendChild(g);
    const place = () => {                                           // 손잡이 = 칸 왼쪽 가장자리 (칸이 숨거나 좁은 화면 배치면 숨김)
      const r = side.getBoundingClientRect();
      g.hidden = side.hidden || r.width < 1 || window.innerWidth <= 860;
      if (!g.hidden) { g.style.left = (r.left - 5) + 'px'; g.style.top = r.top + 'px'; g.style.height = r.height + 'px'; }
    };
    new ResizeObserver(place).observe(side);
    new MutationObserver(place).observe(side, { attributes: true, attributeFilter: ['hidden'] });
    window.addEventListener('resize', () => { const c = parseFloat(root.style.getPropertyValue('--sideW')); if (c > maxW()) apply(maxW()); place(); });
    let dn = null;
    g.addEventListener('pointerdown', (e) => { if (e.button !== 0) return; dn = { x: e.clientX, w: side.getBoundingClientRect().width }; g.setPointerCapture(e.pointerId); g.classList.add('on'); e.preventDefault(); });
    g.addEventListener('pointermove', (e) => { if (!dn) return; apply(dn.w + (dn.x - e.clientX)); place(); });
    const up = () => { if (!dn) return; dn = null; g.classList.remove('on'); lsSet(KEY, Math.round(side.getBoundingClientRect().width)); };
    g.addEventListener('pointerup', up); g.addEventListener('pointercancel', up);
    g.addEventListener('dblclick', () => { root.style.removeProperty('--sideW'); try { localStorage.removeItem(KEY); } catch (e) { /* 없어도 됨 */ } place(); });
    place();
  })();

  // 위성 지도 칸 (맨 위 · JACK 1127 «360 처럼 맨 위에 위성지도창 · 매핑 범위 박스 + 지금 보는 곳») — 타일 · 키 · 확대 · 끌기는 360 (app.js 지도) 꼴 그대로
  // 좌표: 매핑 (EPSG:5186 등 · mapping.js crs) 격자 (E, N) → TM 역변환 → 위경도 → 웹 메르카토르 · 프로그램 API 없이 브라우저에서도 그려짐.
  // 그리는 것: 매핑 범위 (bbox) = 테두리 + 옅은 채움 · 지금 3D 화면이 보는 곳 = 카메라 중심 점 + 보이는 땅 범위 사각 (돌리면 따라 움직임) · 지도 누르기 = 3D 화면 중심을 그 자리로.
  (function mapPaneInit() {
    const pane = $('mapPane'), mc = $('map'), mx = mc && mc.getContext('2d'), TILE = 256, KEY_LS = 'rv_vworld_key', HKEY = 'rv_map3d:mapH', HMIN = 120;
    if (!pane || !mx) return;
    // ---- 격자 → 위경도 (TM 역변환 · GRS80 · cm 급) : [중앙경선, 기준위도, 축척, 가짜동, 가짜북]
    const TM = { 'EPSG:5186': [127, 38, 1, 200000, 600000], 'EPSG:5185': [125, 38, 1, 200000, 600000], 'EPSG:5187': [129, 38, 1, 200000, 600000], 'EPSG:5188': [131, 38, 1, 200000, 600000],
      'EPSG:5183': [125, 38, 1, 200000, 500000], 'EPSG:5184': [127, 38, 1, 200000, 500000], 'EPSG:5181': [127, 38, 1, 200000, 500000], 'EPSG:5179': [127.5, 38, 0.9996, 1000000, 2000000],
      'EPSG:5178': [127.5, 38, 0.9996, 1000000, 2000000], 'EPSG:32652': [129, 0, 0.9996, 500000, 0], 'EPSG:32651': [123, 0, 0.9996, 500000, 0] };
    const crs = String(P.crs || 'EPSG:5186').toUpperCase(), T = TM[crs] || TM['EPSG:5186'];
    const A = 6378137, F = 1 / 298.257222101, E2 = 2 * F - F * F, EP2 = E2 / (1 - E2);
    const arc = (ph) => A * ((1 - E2 / 4 - 3 * E2 * E2 / 64 - 5 * E2 * E2 * E2 / 256) * ph - (3 * E2 / 8 + 3 * E2 * E2 / 32 + 45 * E2 * E2 * E2 / 1024) * Math.sin(2 * ph)
      + (15 * E2 * E2 / 256 + 45 * E2 * E2 * E2 / 1024) * Math.sin(4 * ph) - (35 * E2 * E2 * E2 / 3072) * Math.sin(6 * ph));
    const M0 = arc(T[1] * D2R), E1 = (1 - Math.sqrt(1 - E2)) / (1 + Math.sqrt(1 - E2));
    function en2ll(e, n) {
      const mu = (M0 + (n - T[4]) / T[2]) / (A * (1 - E2 / 4 - 3 * E2 * E2 / 64 - 5 * E2 * E2 * E2 / 256));
      const p1 = mu + (3 * E1 / 2 - 27 * E1 ** 3 / 32) * Math.sin(2 * mu) + (21 * E1 * E1 / 16 - 55 * E1 ** 4 / 32) * Math.sin(4 * mu) + (151 * E1 ** 3 / 96) * Math.sin(6 * mu) + (1097 * E1 ** 4 / 512) * Math.sin(8 * mu);
      const s = Math.sin(p1), c = Math.cos(p1), C1 = EP2 * c * c, T1 = Math.tan(p1) ** 2, N1 = A / Math.sqrt(1 - E2 * s * s), R1 = A * (1 - E2) / Math.pow(1 - E2 * s * s, 1.5), D = (e - T[3]) / (N1 * T[2]);
      const lat = p1 - (N1 * Math.tan(p1) / R1) * (D * D / 2 - (5 + 3 * T1 + 10 * C1 - 4 * C1 * C1 - 9 * EP2) * D ** 4 / 24 + (61 + 90 * T1 + 298 * C1 + 45 * T1 * T1 - 252 * EP2 - 3 * C1 * C1) * D ** 6 / 720);
      const lon = T[0] * D2R + (D - (1 + 2 * T1 + C1) * D ** 3 / 6 + (5 - 2 * C1 + 28 * T1 - 3 * C1 * C1 + 8 * EP2 + 24 * T1 * T1) * D ** 5 / 120) / c;
      return [lon * R2D, lat * R2D];
    }
    const lon2x = (lon) => (lon + 180) / 360;
    const lat2y = (lat) => { const s = Math.sin(Math.max(-85.0511, Math.min(85.0511, lat)) * D2R); return 0.5 - Math.log((1 + s) / (1 - s)) / (4 * Math.PI); };
    const en2m = (e, n) => { const l = en2ll(e, n); return [lon2x(l[0]), lat2y(l[1])]; };
    // 지도 (정규화 메르카토르) → 격자: 원점 둘레 선형 + 뉴턴 세 번 (누르기 → 3D 중심)
    function m2en(X, Y) {
      let e = ORG[0], n = ORG[1];
      for (let i = 0; i < 3; i++) {
        const a = en2m(e, n), b = en2m(e + 1, n), c = en2m(e, n + 1), dx = X - a[0], dy = Y - a[1];
        const j11 = b[0] - a[0], j21 = b[1] - a[1], j12 = c[0] - a[0], j22 = c[1] - a[1], det = j11 * j22 - j12 * j21;
        if (!det) break;
        e += (dx * j22 - dy * j12) / det; n += (dy * j11 - dx * j21) / det;
      }
      return [e, n];
    }
    // ---- 지도 상태 · 바탕 (360 과 같은 길: 이 PC 의 VWorld 키 → 없으면 OSM · file:// 이면 빈 바탕)
    const Mp = { cx: 0.5, cy: 0.5, z: 3, w: 0, h: 0, dpr: 1, fitted: false };
    const lsK = () => { try { return (localStorage.getItem(KEY_LS) || '').trim(); } catch (e) { return ''; } };
    const FILE = location.protocol === 'file:';
    const vworldBase = (key) => { const k = encodeURIComponent(key); return { layers: [{ id: 'vs', vw: true, tpl: 'https://api.vworld.kr/req/wmts/1.0.0/' + k + '/Satellite/{z}/{y}/{x}.jpeg', min: 6, max: 19 }], attrib: '© VWorld', vworld: true }; };
    const osmBase = () => (FILE ? { layers: [], attrib: '', blank: true } : { layers: [{ id: 'o', tpl: 'https://tile.openstreetmap.org/{z}/{x}/{y}.png', min: 0, max: 19 }], attrib: '© OpenStreetMap', link: 'https://www.openstreetmap.org/copyright' });
    // 결과 폴더에 든 키 (data/basemap.js · JACK 1209 «웹으로 올린 3D 매핑도 위성지도» · 360 의 project.basemap 과 같은 뜻)
    const projK = () => { const b = window.RV_BASEMAP; return (b && b.type === 'vworld' && b.key) ? String(b.key).trim() : ''; };
    const pickBase = () => { const k = lsK() || projK(); return k ? vworldBase(k) : osmBase(); };
    let BASE = pickBase(), vwStat = { ok: 0, bad: 0 };
    const tiles = new Map();
    let dirtyM = true;
    const mapDirty = () => { dirtyM = true; };
    function updAttrib() {
      $('mapNote').classList.toggle('show', !!BASE.blank);
      const a = $('attrib'); a.textContent = '';
      if (!BASE.attrib) return;
      if (BASE.link) { const l = document.createElement('a'); l.href = BASE.link; l.target = '_blank'; l.rel = 'noopener'; l.textContent = BASE.attrib; a.appendChild(l); } else a.textContent = BASE.attrib;
    }
    function setBase(b) {
      BASE = b; tiles.forEach((t) => { if (!t.ok) t.img.src = ''; }); tiles.clear(); vwStat = { ok: 0, bad: 0 };
      updAttrib(); $('keyBtn').classList.toggle('on', !!BASE.vworld); mapDirty();
    }
    // 이 PC 기억에 키가 없으면 프로그램 키 (360 프로젝트 만들 때 넣는 것과 같은 키 · app_info.vworld · JACK 1127 «360 은 나오는데 매핑은 안 나와 · 같은 키»)
    const hostKey = () => {
      const h = HOST();
      if (BASE.vworld || !h || typeof h.app_info !== 'function') return;
      Promise.resolve(h.app_info()).then((r) => { const k = r && String(r.vworld || '').trim(); if (k && !BASE.vworld && !lsK()) setBase(vworldBase(k)); }).catch(() => {});
    };
    hostKey();
    window.addEventListener('pywebviewready', hostKey);
    function tileGet(L, z, x, y, create) {
      const key = L.id + '/' + z + '/' + x + '/' + y;
      let t = tiles.get(key);
      if (t) { tiles.delete(key); tiles.set(key, t); return t; }
      if (!create) return null;
      t = { ok: false, img: new Image() };
      const st = vwStat;
      t.img.decoding = 'async';
      t.img.onload = () => { t.ok = true; if (L.vw && st === vwStat) st.ok++; mapDirty(); };
      t.img.onerror = () => { if (L.vw && st === vwStat) { st.bad++; if (!st.ok && st.bad >= 4) { setBase(osmBase()); toast('지도 키 확인'); } } };
      t.img.src = L.tpl.replace(/\{z\}/g, z).replace(/\{x\}/g, x).replace(/\{y\}/g, y);
      tiles.set(key, t);
      while (tiles.size > 300) { const old = tiles.keys().next().value, ot = tiles.get(old); tiles.delete(old); if (ot && !ot.ok) ot.img.src = ''; }
      return t;
    }
    function drawLayer(L) {
      if (Mp.z < L.min - 2) return;
      const zi = Math.max(L.min, Math.min(L.max, Math.round(Mp.z))), n = 1 << zi, sc = Math.pow(2, Mp.z - zi), ts = TILE * sc;
      const wx = Mp.cx * n * TILE, wy = Mp.cy * n * TILE;
      const x0 = Math.floor((wx - Mp.w / 2 / sc) / TILE) - 1, x1 = Math.floor((wx + Mp.w / 2 / sc) / TILE) + 1;
      const y0 = Math.max(0, Math.floor((wy - Mp.h / 2 / sc) / TILE) - 1), y1 = Math.min(n - 1, Math.floor((wy + Mp.h / 2 / sc) / TILE) + 1);
      if ((x1 - x0 + 1) * (y1 - y0 + 1) > 300) return;
      for (let ty = y0; ty <= y1; ty++) for (let tx = x0; tx <= x1; tx++) {
        const sx = (tx * TILE - wx) * sc + Mp.w / 2, sy = (ty * TILE - wy) * sc + Mp.h / 2, xx = ((tx % n) + n) % n, t = tileGet(L, zi, xx, ty, true);
        if (t.ok) { mx.drawImage(t.img, sx, sy, ts + 0.5, ts + 0.5); continue; }
        for (let k = 1; k <= 6 && zi - k >= L.min; k++) {                 // 아직 없으면 윗단계 타일을 늘려 그림
          const p = tileGet(L, zi - k, xx >> k, ty >> k, false);
          if (p && p.ok) { const sub = TILE / (1 << k); mx.drawImage(p.img, (xx - ((xx >> k) << k)) * sub, (ty - ((ty >> k) << k)) * sub, sub, sub, sx, sy, ts + 0.5, ts + 0.5); break; }
        }
      }
    }
    const mk = () => TILE * Math.pow(2, Mp.z);
    const m2s = (X, Y) => { const k = mk(); return [(X - Mp.cx) * k + Mp.w / 2, (Y - Mp.cy) * k + Mp.h / 2]; };
    const s2m = (x, y) => { const k = mk(); return [(x - Mp.w / 2) / k + Mp.cx, (y - Mp.h / 2) / k + Mp.cy]; };
    // ---- 매핑 범위 · 지금 보는 곳 (격자 좌표 → 지도 칸 px)
    const bb = Array.isArray(P.bbox) && P.bbox.length === 4 && P.bbox.every(Number.isFinite) ? P.bbox.map(Number) : [ORG[0] - 100, ORG[1] - 100, ORG[0] + 100, ORG[1] + 100];
    const enS = (e, n) => { const m = en2m(e, n); return m2s(m[0], m[1]); };
    const boxEN = () => [[bb[0], bb[1]], [bb[2], bb[1]], [bb[2], bb[3]], [bb[0], bb[3]]];
    function viewEN() {                                                  // 3D 화면 가운데 + 보이는 땅 (중심 높이 면 · 하늘이 걸리면 카메라에서 먼 거리 R 로 자름)
      const w = Math.max(1, cv.clientWidth), h = Math.max(1, cv.clientHeight), k = 0.04, vw = vwNow(), R = Math.max(500, V.d * 4), z = V.tgt[2];
      const q = [[w * k, h * k], [w * (1 - k), h * k], [w * (1 - k), h * (1 - k)], [w * k, h * (1 - k)]].map((s) => {
        const nx = (s[0] - w / 2) / (w / 2), ny = (h / 2 - s[1]) / (h / 2), d = [0, 1, 2].map((i) => vw.f[i] + nx * vw.tanH * vw.r[i] + ny * vw.tanV * vw.u[i]);
        const hz = Math.hypot(d[0], d[1]) || 1e-9;
        let t = d[2] < -1e-9 ? (z - vw.E[2]) / d[2] : Infinity;
        if (!(t > 0) || t * hz > R) t = R / hz;                          // 하늘 쪽 · 너무 먼 곳
        return [vw.E[0] + t * d[0] + ORG[0], vw.E[1] + t * d[1] + ORG[1]];
      });
      return { c: [V.tgt[0] + ORG[0], V.tgt[1] + ORG[1]], q: q };
    }
    function fitBox() {
      const cs = boxEN().map((p) => en2m(p[0], p[1])), xs = cs.map((c) => c[0]), ys = cs.map((c) => c[1]);
      const x0 = Math.min(...xs), x1 = Math.max(...xs), y0 = Math.min(...ys), y1 = Math.max(...ys);
      Mp.cx = (x0 + x1) / 2; Mp.cy = (y0 + y1) / 2;
      const span = Math.max((x1 - x0) / Math.max(40, Mp.w - 60), (y1 - y0) / Math.max(40, Mp.h - 60), 1e-9);
      Mp.z = Math.max(1, Math.min(19, Math.log2(1 / (span * TILE))));
    }
    function sizeMap() {
      const dpr = Math.min(window.devicePixelRatio || 1, 2), r = mc.getBoundingClientRect(), w = Math.round(r.width * dpr), h = Math.round(r.height * dpr);
      if (w < 2 || h < 2) { Mp.w = 0; return; }
      if (mc.width !== w || mc.height !== h) { mc.width = w; mc.height = h; }
      Mp.w = w / dpr; Mp.h = h / dpr; Mp.dpr = dpr;
      if (!Mp.fitted) { Mp.fitted = true; fitBox(); }
      mapDirty();
    }
    const poly = (pts, fill, stroke, lw, dash) => {
      mx.beginPath(); pts.forEach((p, i) => { if (i) mx.lineTo(p[0], p[1]); else mx.moveTo(p[0], p[1]); }); mx.closePath();
      if (fill) { mx.fillStyle = fill; mx.fill(); }
      mx.lineWidth = lw; mx.strokeStyle = stroke; mx.setLineDash(dash || []); mx.stroke(); mx.setLineDash([]);
    };
    const MS = { box: null, view: null, c: null };                       // 시험 · 마지막에 그린 px
    function drawMap() {
      if (!(Mp.w > 0)) return;
      mx.setTransform(Mp.dpr, 0, 0, Mp.dpr, 0, 0);
      mx.fillStyle = '#1a1a1a'; mx.fillRect(0, 0, Mp.w, Mp.h);
      BASE.layers.forEach(drawLayer);
      MS.box = boxEN().map((p) => enS(p[0], p[1]));
      poly(MS.box, 'rgba(47, 129, 247, .14)', '#2f81f7', 2);
      const vw = viewEN();
      MS.c = enS(vw.c[0], vw.c[1]);
      MS.view = vw.q ? vw.q.map((p) => enS(p[0], p[1])) : null;
      if (MS.view) poly(MS.view, 'rgba(250, 204, 21, .10)', '#facc15', 1.5, [5, 3]);
      mx.beginPath(); mx.arc(MS.c[0], MS.c[1], 4.5, 0, Math.PI * 2); mx.fillStyle = '#facc15'; mx.fill(); mx.lineWidth = 1.5; mx.strokeStyle = '#1a1a1a'; mx.stroke();
    }
    // ---- 끌기 · 확대 · 누르기 (= 3D 화면 중심을 그 자리로)
    let dn = null;
    mc.addEventListener('pointerdown', (e) => { if (e.button !== 0) return; dn = { x: e.clientX, y: e.clientY, cx: Mp.cx, cy: Mp.cy, mv: false }; mc.setPointerCapture(e.pointerId); });
    mc.addEventListener('pointermove', (e) => {
      if (!dn) return;
      const dx = e.clientX - dn.x, dy = e.clientY - dn.y;
      if (!dn.mv && Math.hypot(dx, dy) < 4) return;
      dn.mv = true; mc.classList.add('grabbing');
      const k = mk(); Mp.cx = dn.cx - dx / k; Mp.cy = dn.cy - dy / k; mapDirty();
    });
    const up = (e) => {
      if (!dn) return;
      const d = dn; dn = null; mc.classList.remove('grabbing');
      if (d.mv || e.type === 'pointercancel') return;
      const r = mc.getBoundingClientRect(), m = s2m(e.clientX - r.left, e.clientY - r.top), en = m2en(m[0], m[1]);
      // 누른 자리의 땅 높이로 (옛 중심 높이를 쓰면 비스듬히 볼 때 화면 가운데 땅이 누른 자리에서 밀려 보임 · JACK 1127 «누른 부분이 화면 중앙으로 와야»)
      const g = groundAt(en[0] - PO.E, en[1] - PO.N);
      V.tgt = [en[0] - ORG[0], en[1] - ORG[1], Number.isFinite(g) ? g + TZ : V.tgt[2]]; redraw(); mapDirty();
    };
    mc.addEventListener('pointerup', up); mc.addEventListener('pointercancel', up);
    function zoomAt(f, sx, sy) {
      const nz = Math.max(1, Math.min(21, Mp.z + f)), before = s2m(sx, sy);
      Mp.z = nz; const after = s2m(sx, sy);
      Mp.cx += before[0] - after[0]; Mp.cy += before[1] - after[1]; mapDirty();
    }
    mc.addEventListener('wheel', (e) => { e.preventDefault(); const r = mc.getBoundingClientRect(); zoomAt(e.deltaY < 0 ? 0.5 : -0.5, e.clientX - r.left, e.clientY - r.top); }, { passive: false });
    $('zIn').addEventListener('click', () => zoomAt(1, Mp.w / 2, Mp.h / 2));
    $('zOut').addEventListener('click', () => zoomAt(-1, Mp.w / 2, Mp.h / 2));
    $('zFit').addEventListener('click', () => { fitBox(); mapDirty(); });
    // ---- 지도 키 (360 과 같은 localStorage 키)
    const keyBox = $('keyBox'), keyIn = $('keyIn');
    const keyOpen = (on) => { keyBox.classList.toggle('show', on); if (on) { keyIn.value = lsK(); keyIn.focus(); keyIn.select(); } };
    function keyApply() {
      const k = keyIn.value.trim();
      try { if (k) localStorage.setItem(KEY_LS, k); else localStorage.removeItem(KEY_LS); } catch (e) { /* 저장 못 해도 계속 */ }
      keyOpen(false); setBase(pickBase()); toast(k ? '지도 키 저장' : '지도 키 지움');
    }
    $('keyBtn').addEventListener('click', () => keyOpen(!keyBox.classList.contains('show')));
    $('keyOk').addEventListener('click', keyApply);
    $('keyClear').addEventListener('click', () => { keyIn.value = ''; keyApply(); });
    keyIn.addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); keyApply(); } else if (e.key === 'Escape') keyOpen(false); });
    document.addEventListener('pointerdown', (e) => { if (keyBox.classList.contains('show') && !keyBox.contains(e.target) && e.target !== $('keyBtn')) keyOpen(false); });
    updAttrib(); $('keyBtn').classList.toggle('on', !!BASE.vworld);
    // ---- 높이 손잡이 (지도 ↔ 카테고리 · 최소 120 px · 최대 옵션 칸 높이 75 % · 기억 · 두 번 누르면 처음)
    const side = $('side'), root = document.documentElement, g = document.createElement('div');
    g.id = 'mapGrip'; g.title = '끌어서 지도 높이 바꾸기 · 두 번 누르면 처음 높이'; side.appendChild(g);
    const narrow = () => window.innerWidth <= 860 && DEV !== 'tab';   // 태블릿 = 세로로 들어도 PC 꼴 (JACK 1214)
    const hMax = () => Math.max(HMIN, Math.round(side.clientHeight * 0.75));
    let H = Number(lsGet(HKEY)) || 0;
    function applyH() { if (H > 0 && !narrow()) root.style.setProperty('--mapH', Math.max(HMIN, Math.min(H, hMax())) + 'px'); else root.style.removeProperty('--mapH'); }
    function placeG() {
      g.hidden = side.hidden || narrow();
      if (!g.hidden) { g.style.left = '10px'; g.style.right = '10px'; g.style.top = (pane.offsetTop + pane.offsetHeight) + 'px'; }
    }
    let gd = null;
    g.addEventListener('pointerdown', (e) => { if (e.button !== 0) return; gd = { y: e.clientY, h: pane.getBoundingClientRect().height }; g.setPointerCapture(e.pointerId); g.classList.add('on'); e.preventDefault(); });
    g.addEventListener('pointermove', (e) => { if (!gd) return; H = Math.round(Math.max(HMIN, Math.min(gd.h + (e.clientY - gd.y), hMax()))); applyH(); placeG(); sizeMap(); });
    const gup = () => { if (!gd) return; gd = null; g.classList.remove('on'); lsSet(HKEY, H); };
    g.addEventListener('pointerup', gup); g.addEventListener('pointercancel', gup);
    g.addEventListener('dblclick', () => { H = 0; try { localStorage.removeItem(HKEY); } catch (e) { /* 없어도 됨 */ } applyH(); placeG(); sizeMap(); });
    window.addEventListener('resize', () => { applyH(); placeG(); sizeMap(); });
    new MutationObserver(() => { placeG(); sizeMap(); }).observe(side, { attributes: true, attributeFilter: ['hidden'] });
    if (window.ResizeObserver) { new ResizeObserver(() => { placeG(); sizeMap(); }).observe(pane); new ResizeObserver(placeG).observe(side); }
    // ---- 한 프레임마다: 3D 보는 곳이 바뀌면 다시 그림
    let sig = '';
    (function tick() {
      const s = [V.tgt[0].toFixed(2), V.tgt[1].toFixed(2), V.tgt[2].toFixed(1), V.az.toFixed(1), V.el.toFixed(1), V.d.toFixed(1), cv.clientWidth, cv.clientHeight].join();
      if (s !== sig) { sig = s; dirtyM = true; }
      if (dirtyM && Mp.w > 0) { dirtyM = false; drawMap(); }
      requestAnimationFrame(tick);
    })();
    window.__map3dMap = { ll: en2ll, m2en: m2en, crs: crs, bbox: bb, scr: enS,   // 시험
      cg: () => { const e = V.tgt[0] + ORG[0] - PO.E, n = V.tgt[1] + ORG[1] - PO.N, g = groundAt(e, n), s = Number.isFinite(g) ? toScr(e, n, g) : null;   // 중심 자리 땅 → 화면 px · 화면 가운데
        return s ? [s[0], s[1], cv.clientWidth / 2, cv.clientHeight / 2, g] : null; },
      st: () => ({ w: Mp.w, h: Mp.h, z: Mp.z, base: BASE.vworld ? 'vworld' : BASE.blank ? 'blank' : 'osm', box: MS.box, view: MS.view, c: MS.c, H: H, tiles: tiles.size }) };
    applyH(); placeG(); sizeMap();
  })();

  // 가시설 · 하천 객체 고르기 (JACK 1127 «객체를 누르면 옵션창 그 줄이 열리고 파란 테두리 · Del 로 바로 지우기 · 되돌리기 = Ctrl+Z»)
  // 누르기: 그 구간 (관 따라 a ~ b) 에서 화면 10 px 안 · 겹치면 가까운 것 → 카테고리 펴고 (오른쪽 칸 숨었으면 띄움) 줄 열기 · 3D 에도 파란 덧그림.
  // 빈 곳 누르기 · Esc = 풀림 · 관 고치기 · 그리기 · 가시설 찍는 중에는 그쪽이 먼저. Delete · Backspace = 확인 없이 지움 (shEdit · rvDel = edCommit 기록 → Ctrl+Z · Ctrl+Y).
  const OBJ = { k: '', src: -1, i: -1 };                                // k = 'sh' (가시설) · 'rv' (하천)
  const objList = (L, k) => (k === 'sh' ? L.shore : L.river) || [];
  function objPath(L, q) {
    const n = Math.min(160, Math.max(2, Math.ceil((q.b - q.a) / 2) + 1)), out = [];
    for (let j = 0; j < n; j++) out.push(pickPoint(L, lineAtS(L, q.a + (q.b - q.a) * j / (n - 1))));
    return out;
  }
  // 가시설 = 양쪽 벽 선 (지표 · 벽 가운데 높이) 으로 고름 → 관 중심 (지표 위) 을 누르면 지금처럼 관 정보 · 그 자리 단면 (1127)
  function objWalls(L, q) {
    const n = Math.min(160, Math.max(2, Math.ceil((q.b - q.a) / 2) + 1)), out = [[], [], [], []];
    for (let j = 0; j < n; j++) {
      const pk = lineAtS(L, q.a + (q.b - q.a) * j / (n - 1)), c = secAt(L, pk.k, pk.t), w = c.X.wb, zm = (c.g + c.X.zb) / 2;
      [[1, c.g], [-1, c.g], [1, zm], [-1, zm]].forEach(([sg, z], m) => out[m].push([c.e + c.nx * w * sg, c.n + c.ny * w * sg, null, z]));
    }
    return out;
  }
  function objAt(x, y) {
    let best = null, bd = 10;
    for (const L of lines) {
      for (const k of ['sh', 'rv']) {
        objList(L, k).forEach((q) => {
          for (const P of (k === 'sh' ? objWalls(L, q) : [objPath(L, q)])) for (const zi of [3, 2]) {   // 땅 위 · 관 중심 · 가시설 = 벽 선
            for (let j = 0; j + 1 < P.length; j++) {
              if (!Number.isFinite(P[j][zi]) || !Number.isFinite(P[j + 1][zi])) continue;
              const r = segPick(camc(P[j][0], P[j][1], P[j][zi]), camc(P[j + 1][0], P[j + 1][1], P[j + 1][zi]), x, y);
              if (r && r.d <= bd) { bd = r.d; best = { k: k, src: L.src, i: q.i, L: L, q: q }; }
            }
          }
        });
      }
    }
    return best;
  }
  function objClear() {
    if (!OBJ.k) return;
    if (OBJ.k === 'sh') { SH.open = ''; SH.sig = ''; shUI(); } else { RVS.cur = null; RVS.sig = ''; rvUI(); }
    OBJ.k = ''; OBJ.src = -1; OBJ.i = -1;
    redraw();
  }
  function objSelect(h) {
    if (OBJ.k && (OBJ.k !== h.k || OBJ.src !== h.src || OBJ.i !== h.i)) objClear();
    OBJ.k = h.k; OBJ.src = h.src; OBJ.i = h.i;
    if (h.k === 'sh') {
      catSet('shore', true);
      SH.open = h.src + ':' + h.i; SH.sig = ''; shUI();
      const el = document.querySelector('#shList .shRow.sel'); if (el) el.scrollIntoView({ block: 'nearest' });
    } else {
      catSet('river', true);
      RVS.cur = { src: h.src, a: h.q.a, b: h.q.b }; RVS.sig = ''; rvUI();
      const el = document.querySelector('#rvList .shRow.sel'); if (el) el.scrollIntoView({ block: 'nearest' });
    }
    redraw();
  }
  function objTap(x, y) {                                                // → true = 객체를 눌렀음 (뒤 누르기 처리 안 함)
    const h = objAt(x, y);
    if (h) { cardHide(); objSelect(h); return true; }
    objClear();
    return false;
  }
  function objDelete() {
    const L = lines.find((l) => l.src === OBJ.src), q = L && objList(L, OBJ.k).find((r) => r.i === OBJ.i);
    const k = OBJ.k;
    OBJ.k = ''; OBJ.src = -1; OBJ.i = -1;
    if (!L || !q) return;
    if (k === 'sh') { SH.open = ''; shEdit(L.src, (list) => list.filter((r, j) => j !== q.i)); } else rvDel(L, q);
    redraw();
    toast((k === 'sh' ? '가시설' : '하천 구간') + ' 지움 · Ctrl+Z 되돌리기');
  }
  function objOv() {                                                     // 고른 객체 = 파란 덧그림 (땅 위 구간 따라)
    if (!OBJ.k) return;
    const L = lines.find((l) => l.src === OBJ.src), q = L && objList(L, OBJ.k).find((r) => r.i === OBJ.i);
    if (!L || !q) { OBJ.k = ''; return; }
    const pts = objPath(L, q).map((p) => toScr(p[0], p[1], p[3])).filter((s) => s);
    if (pts.length < 2) return;
    ov.save(); ov.lineCap = 'round'; ov.lineJoin = 'round';
    ov.beginPath(); pts.forEach((s, j) => (j ? ov.lineTo(s[0], s[1]) : ov.moveTo(s[0], s[1])));
    ov.strokeStyle = 'rgba(8, 10, 14, 0.85)'; ov.lineWidth = 8; ov.stroke();
    ov.strokeStyle = '#4a93f9'; ov.lineWidth = 4; ov.stroke();
    ov.restore();
  }
  window.addEventListener('keydown', (e) => {
    if (!OBJ.k || e.ctrlKey || e.metaKey || e.altKey) return;
    const tg = (e.target && e.target.tagName) || '';
    if (/^(INPUT|SELECT|TEXTAREA)$/.test(tg) || (e.target && e.target.isContentEditable)) return;
    if (ED.on || MS.kind || SH.arm) return;
    if (e.key === 'Delete' || e.key === 'Backspace') { e.preventDefault(); objDelete(); } else if (e.key === 'Escape') objClear();
  });

  // ---------------------------------------------------------------- 터파기 설정 창 (360 과 같음)
  const secDlg = $('secDlg'), secDia = $('secDia'), secOn = $('secOn'), secSvg = $('secSvg');
  const SEC_UI = [['cover', '평균매설깊이', 'm', 0.1], ['tp', '포장 직각 두께', 'm', 0.05], ['n', '기울기 1:n', '', 0.1],
    ['margin', '관 양옆 여유폭', 'm', 0.05], ['bed', '모래 기초', 'm', 0.05], ['prot', '보호층 (관 위)', 'm', 0.05]];
  const secIn = {};
  const secVal = (k) => (k === 'cover' ? S.cover : TR[k]);
  function trSet(patch) {
    hxNote('cfg');
    TR = trClean(Object.assign({}, TR, patch), TR);
    trOff = false;
    if (!HOST()) lsSet(TR_KEY, TR);                                    // 프로그램 안 = 파일만 ([저장] · 저장 안 함이 맞게 · JACK 1127)
    hostCalSoon();
    secUI();
    ugUI();
    redraw();
  }
  function secSetVal(k, v, from) { if (k === 'cover') setCover(v, from); else trSet({ [k]: v }); }
  function secOptions() {
    const cur = secDia.value;
    const ds = [...new Set(lines.map((L) => Math.round(L.dia * 1000)))].sort((a, b) => b - a);
    if (!ds.length) ds.push(300);
    secDia.textContent = '';
    ds.forEach((d) => { const o = document.createElement('option'); o.value = String(d); o.textContent = 'D' + d; secDia.appendChild(o); });
    secDia.value = ds.indexOf(Number(cur)) >= 0 ? cur : String(ds[0]);
  }
  function secUI() {
    if (secDlg.hidden) return;
    SEC_UI.forEach(([k]) => { if (document.activeElement !== secIn[k]) secIn[k].value = String(round(secVal(k), 3)); });
    secOn.checked = trOn();
    secDlg.classList.toggle('off', !trOn());
    secDraw();
  }
  let secCtx = null;
  function secShow(on, ctx) {
    secDlg.hidden = !on;
    setOn($('tgSec'), on);
    secCtx = on && ctx ? ctx : null;
    if (on && RV && !$('rvDlg').hidden) rvShow(false);                  // 같은 자리 창 (하천 종단) 은 닫음
    if (on) { secOptions(); if (secCtx) { const L = lines.find((q) => q.src === secCtx.src); if (L) secDia.value = String(Math.round(L.dia * 1000)); } secUI(); }
  }
  function secDraw() {
    const L = secCtx && lines.find((q) => q.src === secCtx.src), C = L && secCtx.k < L.pts.length / 3 - 1 ? secAt(L, secCtx.k, secCtx.t) : null;
    secDlg.dataset.at = C ? String(round(C.s, 2)) : '';
    if (C) { secPic(secSvg, { D: C.D, col: L.color, zc: C.zc - C.g, el: C.g, W: 380, shore: C.shore, sw: C.sw }); return; }
    const mm = Number(secDia.value) || 300, D = mm / 1000;
    const L0 = lines.find((q) => Math.round(q.dia * 1000) === mm);
    secPic(secSvg, { D: D, col: L0 ? L0.color : '#00e5ff', zc: -S.cover - D / 2, el: null, W: 380 });
  }
  function secPic(svg, o) {
    const D = o.D, mm = Math.round(D * 1000), t = TR, zc = o.zc, top = zc + D / 2, c = -top, W = o.W || 380, el = o.el, sh = o.shore || null;
    const x = sectAt(D, 0, zc, 0, sh ? 0 : undefined, o.sw || 0), pb = zc - D / 2, zb = x.zb, wb = x.wb, zt = x.zt, wv = x.wv, zm = Math.max(zt, zb);
    const X = Object.assign({}, x, { g: 0, zc: zc, D: D, zp: protTop(x, zc, D) });
    const wAt = (z) => (z >= zt ? wv : wb + x.n * Math.max(0, z - zb));
    const pl = 72, pr = el != null ? 104 : 80, pt0 = 40, pbot = 38, half = wv + 0.45, zl = zb - 0.25;
    const sc = Math.min((W - pl - pr) / (2 * half), (300 - pt0 - pbot) / -zl);
    // 그림 칸 높이 = 늘 300 (JACK 1214 «창이 그림에 따라 크기가 바뀌어 불편» → 창 크기 고정 · 그림을 칸에 맞춰 가운데에)
    const H = 300, ptop = pt0 + Math.max(0, (H - (pt0 + pbot - zl * sc)) / 2);
    svg.setAttribute('viewBox', '0 0 ' + W + ' ' + H);
    const cx = pl + (W - pl - pr) / 2, Xs = (v) => cx + v * sc, Y = (z) => ptop - z * sc;
    const n1 = (v) => v.toFixed(1), f2b = (v) => v.toFixed(2);
    const Pt = (pts) => pts.map(([a, z]) => n1(Xs(a)) + ',' + n1(Y(z))).join(' ');
    const txt = (a, b, s, an) => '<text x="' + n1(a) + '" y="' + n1(b) + '" text-anchor="' + (an || 'middle') + '" fill="#e9e9e9" stroke="#141414" stroke-width="3" paint-order="stroke" font-size="11" font-weight="600">' + s + '</text>';
    const ln = (x1, y1, x2, y2, st, da) => '<line x1="' + n1(x1) + '" y1="' + n1(y1) + '" x2="' + n1(x2) + '" y2="' + n1(y2) + '" stroke="' + (st || '#8b8b8b') + '" stroke-width="1"' + (da ? ' stroke-dasharray="' + da + '"' : '') + '/>';
    const dimH = (x1, x2, y, s, dy) => ln(x1, y, x2, y) + ln(x1, y - 4, x1, y + 4) + ln(x2, y - 4, x2, y + 4) + txt((x1 + x2) / 2, y + dy, s);
    const dimV = (a, y1, y2, s, an, dx) => ln(a, y1, a, y2) + ln(a - 4, y1, a + 4, y1) + ln(a - 4, y2, a + 4, y2) + txt(a + dx, (y1 + y2) / 2 + 4, s, an);
    const side = (z) => (z > zm ? [[wb, zb], [wv, zm], [wv, z]] : [[wb, zb], [wAt(z), z]]);
    const mirror = (pts) => pts.slice().reverse().map(([a, z]) => [-a, z]);
    const pitR = side(0);
    let s = '';
    s += '<rect x="' + n1(Xs(-half)) + '" y="' + n1(Y(0)) + '" width="' + n1(2 * half * sc) + '" height="' + n1(-zl * sc) + '" fill="#5a4330" stroke="none"/>';
    if (t.tp > 0) s += '<rect x="' + n1(Xs(-half)) + '" y="' + n1(Y(0)) + '" width="' + n1(2 * half * sc) + '" height="' + n1(t.tp * sc) + '" fill="#5c6068" stroke="none"/>';
    for (const [k, pg] of layerPolys(X, zb)) s += '<polygon points="' + Pt(pg) + '" fill="' + LAY_CSS[k] + '" stroke="none"/>';
    s += '<circle cx="' + n1(Xs(0)) + '" cy="' + n1(Y(zc)) + '" r="' + n1(D / 2 * sc) + '" fill="' + o.col + '" fill-opacity="0.9" stroke="#ffffff" stroke-width="1.2"/>';
    s += '<path d="M' + n1(Xs(-half)) + ' ' + n1(Y(0)) + 'H' + n1(Xs(-wv)) + 'M' + n1(Xs(wv)) + ' ' + n1(Y(0)) + 'H' + n1(Xs(half)) + '" fill="none" stroke="#c9d0dc" stroke-width="2"/>';
    s += '<polyline points="' + Pt(mirror(pitR).concat(pitR)) + '" fill="none" stroke="#fff4dc" stroke-width="1.5"/>';
    if (sh) {
      const R = (a0, a1, z0, z1, f) => '<rect class="sh" x="' + n1(Xs(Math.min(a0, a1))) + '" y="' + n1(Y(Math.max(z0, z1))) + '" width="' + n1(Math.abs(a1 - a0) * sc) +
        '" height="' + n1(Math.abs(z1 - z0) * sc) + '" fill="' + f + '" stroke="#141414" stroke-width="0.6"/>';
      const din = SHORE_IN[sh], wf = waleFits(wb, D, sh), lv = strutZ(0, x.zs, D), th = sh === 'panel' ? 0.12 : 0.2, d = wf ? din + 0.2 : din;
      for (const sg of [1, -1]) {
        const at = (dd) => sg * (wb - dd);
        if (sh === 'panel') s += R(at(0), at(din), x.zs, 0.1, '#8f99a3');
        else if (sh === 'hpile') s += R(at(-0.27), at(0.03), zb - 0.2, 0.2, '#4b4f55') + R(at(-0.07), at(0.01), x.zs, 0, '#9a6b3f');
        else s += R(at(0.01), at(din), zb - 0.2, 0.3, '#3b3f45');
        if (wf) for (const z of lv) s += R(at(din), at(din + 0.2), z - 0.1, z + 0.1, '#6b7077');
      }
      for (const z of lv) s += R(-(wb - d), wb - d, z - th / 2, z + th / 2, sh === 'panel' ? '#e0a526' : '#6b7077');
    }
    s += dimH(Xs(-wv), Xs(wv), Y(0) - 16, '폭 ' + f2b(2 * wv), -6);
    s += dimV(14, Y(0), Y(zb), '깊이 ' + f2b(-zb), 'start', 6);
    if (t.tp > 0) s += dimV(Xs(-wv) - 10, Y(0), Y(-t.tp), '포장 ' + f2b(t.tp), 'end', -6);
    if (X.zp > top + 1e-6) s += dimV(Xs(-wAt(X.zp)) - 10, Y(X.zp), Y(top), '보호 ' + f2b(X.zp - top), 'end', -6);
    if (t.bed > 0) s += dimV(Xs(-wAt(pb)) - 10, Y(zb), Y(pb), '기초 ' + f2b(t.bed), 'end', -6);
    if (c > 0) s += dimV(Xs(wv) + (el != null ? 14 : 26), Y(0), Y(-c), '토피 ' + f2b(c), 'start', 6);
    s += ln(Xs(D / 2), Y(zc), Xs(D / 2), Y(zb) + 18, '#5d5d5d') + dimH(Xs(D / 2), Xs(wb), Y(zb) + 14, '여유 ' + f2b(t.margin), 14);
    if (zm > zb + 1e-6 && x.n > 0) s += txt(Xs(wAt((zm + zb) / 2)) - 6, Y((zm + zb) / 2) + 4, '1:' + round(x.n, 3), 'end');
    s += D / 2 * sc > 16 ? txt(Xs(0), Y(zc) + 4, 'D' + mm) : txt(Xs(D / 2) + 6, Y(zc) + 4, 'D' + mm, 'start');
    if (el != null) {
      const tags = [['지반', 0, wv], ['상단', top, 0], ['중심', zc, D / 2], ['하단', pb, 0], ['바닥', zb, wb]];
      let last = -Infinity;
      for (const [name, z, at] of tags) {
        const y0 = Y(z), y = Math.max(y0, last + 12);
        last = y;
        s += '<polyline points="' + n1(Xs(at)) + ',' + n1(y0) + ' ' + n1(W - 80) + ',' + n1(y0) + ' ' + n1(W - 74) + ',' + n1(y) + '" fill="none" stroke="#8b8b8b" stroke-width="1" stroke-dasharray="2 2"/>';
        s += '<text x="' + (W - 4) + '" y="' + n1(y + 4) + '" text-anchor="end" fill="#e9e9e9" font-size="10.5" font-weight="600"><tspan fill="#8b8b8b">' + name + ' </tspan>' + f2b(el + z) + '</text>';
      }
    }
    svg.innerHTML = s;
  }
  function holdRepeat(btn, fn) {
    let t1 = 0, t2 = 0;
    const stop = () => { clearTimeout(t1); clearInterval(t2); };
    btn.addEventListener('pointerdown', (e) => {
      if (e.pointerType === 'mouse' && e.button !== 0) return;
      e.preventDefault();
      fn(); stop();
      t1 = setTimeout(() => { t2 = setInterval(fn, 70); }, 420);
    });
    ['pointerup', 'pointerleave', 'pointercancel'].forEach((ev) => btn.addEventListener(ev, stop));
    btn.addEventListener('click', (e) => { if (e.detail === 0) fn(); });
  }
  (function buildSec() {
    const box = $('secRows');
    SEC_UI.forEach(([k, name, unit, step]) => {
      const lab = document.createElement('span'); lab.className = 'cl'; lab.textContent = name;
      const minus = document.createElement('button'); minus.className = 'cb'; minus.type = 'button'; minus.textContent = '−';
      const inp = document.createElement('input'); inp.type = 'number'; inp.step = String(step); inp.min = '0'; inp.inputMode = 'decimal'; inp.id = 'sec_' + k;
      const plus = document.createElement('button'); plus.className = 'cb'; plus.type = 'button'; plus.textContent = '+';
      const un = document.createElement('span'); un.className = 'cu'; un.textContent = unit;
      box.append(lab, minus, inp, plus, un);
      secIn[k] = inp;
      const bump = (d) => secSetVal(k, round(secVal(k) + d * step, 3));
      holdRepeat(minus, () => bump(-1));
      holdRepeat(plus, () => bump(1));
      inp.addEventListener('input', () => { if (isNum(inp.value)) secSetVal(k, Number(inp.value), inp); });
      inp.addEventListener('change', secUI);
    });
    secDia.addEventListener('change', () => { secCtx = null; secDraw(); });
    secOn.addEventListener('change', () => trSet({ on: secOn.checked }));
    $('secDef').addEventListener('click', () => { trSet(Object.assign({}, TR_DEF)); toast('가시화 기본값'); });
    $('bTrDef').addEventListener('click', () => { trSet(Object.assign({}, TR_DEF)); toast('가시화 기본값'); });   // 터파기 · 점용 카테고리
    $('secClose').addEventListener('click', () => secShow(false));
    $('secX').addEventListener('click', () => secShow(false));
    $('tgSec').addEventListener('click', () => secShow(secDlg.hidden));
  })();

  // ---------------------------------------------------------------- 관 누르기: 관 정보 · 그 자리 단면 (360 과 같은 글)
  function gQ(L, k) { return gAt(L, k); }
  function zcQ(L, k) { const z = L.pts[k * 3 + 2]; return L.hasZ && Number.isFinite(z) ? z : gQ(L, k) - depAt(L, k); }
  function secAt(L, k, t) {
    const Pp = L.pts, ga = gQ(L, k), gb = gQ(L, k + 1), za = zcQ(L, k), zb = zcQ(L, k + 1);
    const g = ga + (gb - ga) * t, zc = za + (zb - za) * t, D = L.dia;
    let s = 0;
    for (let j = 0; j < k; j++) s += Math.hypot(Pp[j * 3 + 3] - Pp[j * 3], Pp[j * 3 + 4] - Pp[j * 3 + 1]);
    const dx = Pp[k * 3 + 3] - Pp[k * 3], dy = Pp[k * 3 + 4] - Pp[k * 3 + 1], dl = Math.hypot(dx, dy) || 1;
    s += t * dl;
    const sq = shoreAt(L, s), x = sectAt(D, g, zc, 0, sq ? 0 : undefined, sq && sq.w ? sq.w / 2 : 0), zp = protTop(x, zc, D), top = zc + D / 2;
    return {
      L: L, k: k, t: t, s: s, e: Pp[k * 3] + dx * t, n: Pp[k * 3 + 1] + dy * t, nx: -dy / dl, ny: dx / dl, color: L.color,
      g: g, zc: zc, top: top, bot: zc - D / 2, cover: g - top, D: D, depth: g - x.zb, wtop: 2 * x.wv, wbot: 2 * x.wb,
      bed: TR.bed, prot: Math.max(0, zp - top), X: Object.assign({}, x, { g: g, zc: zc, D: D, zp: zp }), shore: sq ? sq.t : null, sw: sq && sq.w ? sq.w / 2 : 0,
    };
  }
  const f2 = (v) => v.toFixed(2);
  function kvRows(box, rows, pre) {
    box.textContent = '';
    for (const r of rows) {
      const k = document.createElement('span'), v = document.createElement('span');
      k.className = 'k'; v.className = 'v';
      k.textContent = r[1];
      if (r[0]) { v.id = pre + r[0]; v.dataset.v = String(r[2]); }
      v.textContent = r[3];
      box.append(k, v);
    }
  }
  const elTxt = (v) => 'EL ' + f2(v), mTxt = (v) => f2(v) + ' m', dTxt = (D) => 'D' + Math.round(D * 1000);
  const PC = { src: -1, e: 0, n: 0, k: 0, t: 0 };
  function cardHide() { $('pipeCard').hidden = true; PC.src = -1; }
  function cardShow(L, pk, at) {
    const C = secAt(L, pk.k, pk.t), card = $('pipeCard');
    Object.assign(PC, { src: L.src, e: C.e, n: C.n, k: pk.k, t: pk.t });
    $('pcName').textContent = L.base || L.label || dTxt(L.dia);
    kvRows($('pcRows'), [
      ['dia', '관경', L.dia, dTxt(L.dia) + (L.diaKnown ? '' : ' ?')],
      ['cover', '토피', C.cover, mTxt(C.cover)],
      ['zc', '관 중심고', C.zc, elTxt(C.zc)],
      ['g', '지반고', C.g, elTxt(C.g)],
    ].concat(L.hasZ ? [] : [['', '관 표고', '', '평균매설깊이']]), 'pc_');
    const k = document.createElement('span'), v = document.createElement('span');
    k.className = 'k'; k.textContent = '관종';
    v.className = 'v pcMat'; v.id = 'pc_mat'; v.dataset.v = L.mat;
    MAT_T.forEach((m) => {
      const b = document.createElement('button');
      b.type = 'button'; b.dataset.m = m; b.textContent = MAT_SHORT[m]; b.title = MAT_NAME[m]; b.setAttribute('aria-label', MAT_NAME[m]);
      setOn(b, L.mat === m);
      b.addEventListener('click', () => matSet(L.src, m));
      v.appendChild(b);
    });
    $('pcRows').insertBefore(v, $('pcRows').children[2]);
    $('pcRows').insertBefore(k, v);
    const dv = $('pc_dia');                                              // 관경 = 누르면 고치는 칸 (JACK 1221 · 스마트폰 보기 전용은 뺌)
    if (dv && DEV !== 'mob') {
      dv.classList.add('pcDia'); dv.title = '관경 고치기 (mm)'; dv.tabIndex = 0;
      dv.addEventListener('click', (e) => { if (e.target === dv) pcDiaEdit(L.src); });
      dv.addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target === dv) { e.preventDefault(); pcDiaEdit(L.src); } });   // 안의 숫자 칸 Enter 가 올라와 다시 열지 않게
    }
    Object.assign(card.dataset, { src: L.src, e: C.e, n: C.n });
    card.hidden = false;
    const w = cv.clientWidth, h = cv.clientHeight;
    card.style.left = clamp(at[0] + 16, 8, Math.max(8, w - card.offsetWidth - 8)) + 'px';
    card.style.top = clamp(at[1] - card.offsetHeight / 2, 64, Math.max(64, h - card.offsetHeight - 8)) + 'px';
  }
  function matSet(src, m, batch) {                                       // batch = 여러 관 한 번에 (기록만 모음 → 부른 쪽이 edCommitN = 되돌리기 한 칸 · AI 명령)
    const raw = window.RV_PIPES && Array.isArray(window.RV_PIPES.lines) ? window.RV_PIPES.lines[src] : null;
    if (!raw || MAT_T.indexOf(m) < 0) return false;
    const before = JSON.stringify(raw);
    raw.mat = m;
    const after = JSON.stringify(raw);
    if (after === before) return false;
    edPut(src);
    if (batch) batch.push({ src: src, before: before, after: after }); else edCommit(src, before, after);
    const v = $('pc_mat');
    if (v && PC.src === src) { v.dataset.v = m; v.querySelectorAll('button').forEach((b) => setOn(b, b.dataset.m === m)); }
    return true;
  }
  // 관경 바꾸기 (JACK 1221 «관을 누르면 구경을 바로 · 속성표에서 고치면 3D 굵기에도»): 관종 고르기 (matSet) 와 같은 길 = edPut (그물 · 터파기 다시) → edCommit (되돌리기 · 저장)
  //   관경 묶음 레이어 (SHP 불러오기의 «D300» 꼴 · «관경 없음») 에 있던 관 = 새 관경 묶음으로 옮김 (없으면 만듦 · 색 = 프로그램 pipeload 와 같은 차례) ·
  //   이름이 옛 관경 글 (D300 · D300-1 …) 로 시작하면 그 글만 새 관경으로 · 관종을 따로 안 정한 관 = 보이던 관종을 적어 둠 (이름 · 묶음이 바뀌어도 그대로)
  const DIA_PAL = ['#00e5ff', '#ffd400', '#ff4fd8', '#7CFF4F', '#ff8a3d', '#b28cff', '#ff5a5a', '#4fa3ff', '#00ffa6', '#ffa6e1'];
  function diaSet(src, mm, batch) {                                      // batch = matSet 과 같음 (기록만 모음 · 알림 없음)
    const Pp = window.RV_PIPES, raw = Pp && Array.isArray(Pp.lines) ? Pp.lines[src] : null, L = lines.find((q) => q.src === src);
    if (!raw || !L) return false;
    mm = Math.round(Number(mm));
    if (!(mm >= 20 && mm <= 5000)) { toast('관경 20 ~ 5000 mm'); return false; }
    const old = Math.round(L.dia * 1000);
    if (old === mm) return false;
    const before = JSON.stringify(raw);
    raw.dia = round(mm / 1000, 4);
    if (MAT_T.indexOf(raw.mat) < 0) raw.mat = L.mat;
    const lays = Array.isArray(Pp.layers) ? Pp.layers : (Pp.layers = []), ln = Number.isInteger(raw.layer) && lays[raw.layer] ? String(lays[raw.layer].name || '') : '';
    if (/^D\d+$/.test(ln) || ln === '관경 없음') {
      const nm = 'D' + mm;
      let li = lays.findIndex((l) => l && l.name === nm);
      if (li < 0) {
        const used = new Set(lays.map((l) => String((l && l.color) || '').toLowerCase()));
        lays.push({ name: nm, color: DIA_PAL.find((c) => !used.has(c.toLowerCase())) || DIA_PAL[lays.length % DIA_PAL.length] });
        li = lays.length - 1;
        pipeLayers = lays.map((l) => ({ name: String((l && l.name) || ''), color: String((l && l.color) || '#00e5ff') }));   // buildLines 와 같은 꼴 (edPut → buildLine 이 씀)
      }
      raw.layer = li;
    }
    const lb = String(raw.label || ''), m = /^D(\d+)(?!\d)/.exec(lb);
    if (m && Number(m[1]) === old) raw.label = 'D' + mm + lb.slice(m[0].length);
    edPut(src);
    if (batch) batch.push({ src: src, before: before, after: JSON.stringify(raw) }); else edCommit(src, before, JSON.stringify(raw));
    if (PC.src === src && !$('pipeCard').hidden) pcRefresh();
    infoUpd();
    if (!batch) toast('관경 D' + old + ' → D' + mm);
    return true;
  }
  function pcRefresh() {                                                 // 관 카드 값 다시 (자리 그대로)
    const card = $('pipeCard'), L = lines.find((q) => q.src === PC.src);
    if (!L) { cardHide(); return; }
    const x = card.style.left, y = card.style.top;
    cardShow(L, { k: PC.k, t: PC.t }, [0, 0]);
    card.style.left = x; card.style.top = y;
  }
  function pcDiaEdit(src) {                                              // 관 카드 관경 → 숫자 칸 (Enter · 칸 나가기 = 넣기 · Esc = 그대로)
    const v = $('pc_dia'), L = lines.find((q) => q.src === src);
    if (!v || !L || v.querySelector('input')) return;
    const inp = document.createElement('input');
    inp.type = 'text'; inp.inputMode = 'numeric'; inp.className = 'pcDiaIn'; inp.value = String(Math.round(L.dia * 1000)); inp.setAttribute('aria-label', '관경 mm'); inp.spellcheck = false;
    const un = document.createElement('i'); un.textContent = 'mm';
    v.textContent = ''; v.append(inp, un);
    inp.focus(); inp.select();
    let done = false;
    const end = (ok) => {
      if (done) return;
      done = true;
      const t = inp.value.replace(/[^\d.]/g, '');
      if (!(ok && isNum(t) && diaSet(src, Number(t))) && $('pc_dia') === v) pcRefresh();   // 안 바뀜 = 카드 글 되돌림
    };
    inp.addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); e.stopPropagation(); end(true); } else if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); end(false); } });
    inp.addEventListener('blur', () => end(true));
  }
  $('pcX').addEventListener('click', cardHide);
  $('pcSec').addEventListener('click', () => secShow(true, { src: PC.src, k: PC.k, t: PC.t }));
  function pipeTap(view, x, y) {
    if (!S.pipes || !lines.length) return false;
    const src = lineAt(view, x, y);
    if (src < 0) return false;
    const L = lines.find((q) => q.src === src), pk = L && pickOf(view, L, x, y);
    if (!pk) return false;
    cardShow(L, pk, [x, y]);
    ptFromView(src);                                                     // 속성표가 열려 있으면 그 줄
    return true;
  }
  function ugEsc() { if (!$('pipeCard').hidden) { cardHide(); return true; } return false; }
  modeUI();
  ugUI();

  // ---------------------------------------------------------------- 창: [관로 넣기] · [지장물 넣기] (360 과 같음)
  dlgOnClose = () => { if (MS.kind === 'pipe') msClear(); };             // 새 관 창을 넣지 않고 닫으면 그리던 것도 버림 (팝업 함수는 앞쪽 «웹 공유» 위에)
  const PM = { pick: null, busy: false };
  function pmMsg(t) { $('pmMsg').textContent = t || ''; }
  function pmBusy(on, text) {
    PM.busy = on;
    $('pmPick').disabled = on;
    $('pmGo').disabled = on || !PM.pick;
    $('pmGo').textContent = on && text ? text : '넣기';
    $('pipeDlg').classList.toggle('busy', on);
  }
  function pmFill(sel, fields, pick) {
    sel.textContent = '';
    const add = (v, t) => { const o = document.createElement('option'); o.value = v; o.textContent = t; sel.appendChild(o); };
    add('', '(없음)');
    fields.forEach((f) => add(f, f));
    sel.value = pick != null && fields.indexOf(String(pick)) >= 0 ? String(pick) : '';
  }
  function pmDiaEx() {
    const p = PM.pick, f = p && (Array.isArray(p.fields) ? p.fields : []).find((q) => q && String(q.name) === $('pmDia').value);
    const s = f && Array.isArray(f.samples) ? f.samples.filter((v) => v !== null && v !== undefined && String(v).trim() !== '').slice(0, 3) : [];
    $('pmDiaEx').textContent = s.length ? '예: ' + s.join(', ') : '';
  }
  function pmShow(fresh) {
    const p = PM.pick, shp = !!p && p.kind === 'shp', dxf = !!p && p.kind === 'dxf';
    $('pmFile').textContent = p ? String(p.name || p.path) + ' · ' + String(p.kind || '').toUpperCase() : '';
    $('pmShp').hidden = !shp;
    $('pmDxf').hidden = !dxf;
    if (shp && fresh) {
      const fields = (Array.isArray(p.fields) ? p.fields : []).filter((f) => f && f.name != null).map((f) => String(f.name));
      pmFill($('pmDia'), fields, p.guess_dia);
      pmFill($('pmLabel'), fields, null);
      pmDiaEx();
    }
    $('pmNote').textContent = p && p.note ? String(p.note) : '';
    $('pmGo').disabled = !p || PM.busy;
  }
  $('pmDia').addEventListener('change', pmDiaEx);
  $('bPipes').addEventListener('click', () => { pmMsg(''); $('pmDepth').value = String(round(S.cover, 2)); pmShow(); dlgShow('pipeDlg'); });
  $('pmPick').addEventListener('click', () => {
    if (PM.busy) return;
    pmMsg(''); pmBusy(true);
    hostCall('pick_pipes').then((r) => {
      pmBusy(false);
      if (!r || !r.path) return;
      const ok = r.kind === 'shp' || r.kind === 'dxf';
      PM.pick = ok ? r : null;
      pmShow(true);
      if (!ok) pmMsg('못 읽음 · ' + String(r.name || r.path) + (r.error ? ' · ' + String(r.error).slice(0, 80) : ''));
    }, (e) => { pmBusy(false); pmMsg(errText(e)); });
  });
  $('pmGo').addEventListener('click', () => {
    const p = PM.pick;
    if (!p || PM.busy) return;
    const dv = $('pmDepth').value, depth = isNum(dv) ? clamp(Number(dv), 0, 20) : S.cover;
    const shp = p.kind === 'shp';
    const arg = { path: p.path, dia_field: shp ? $('pmDia').value || null : null, label_field: shp ? $('pmLabel').value || null : null,
      depth: depth, layers: shp ? null : $('pmLayers').value.trim() || null };
    pmMsg(''); pmBusy(true, '넣는 중');
    const was = JSON.stringify(window.RV_PIPES || null);
    hxBase(); hxHold(true);
    pipesFlush().then(() => hostCall('import_pipes', arg)).then((r) => {
      if (!r || !r.ok) { pmBusy(false); pmMsg((r && r.msg) || '못 넣음'); return null; }
      return reloadPipes().then((n) => {
        hxPush({ pipes: { before: was, after: JSON.stringify(window.RV_PIPES) } });
        pmBusy(false); setCover(depth); setPipes(true); if (!SHOW.tmp) showSet('tmp', true); if (!SHOW.perm) showSet('perm', true); dlgClose(); goFit(boxOf(lines), lines);
        toast('관로 ' + (isNum(r.lines) ? Number(r.lines) : n) + '개');
      });
    }).catch((e) => { pmBusy(false); pmMsg(errText(e)); }).then(() => hxHold(false));
  });
  function loadScript(src, name) {
    const old = window[name];
    return new Promise((resolve, reject) => {
      window[name] = undefined;
      const sc = document.createElement('script');
      sc.onload = () => { sc.remove(); resolve(window[name]); };
      sc.onerror = () => { sc.remove(); window[name] = old; reject(new Error(src + ' 못 읽음')); };
      sc.src = src + '?v=' + Date.now();
      document.head.appendChild(sc);
    });
  }
  // data/pipes.js 다시 읽기 (프로그램이 [관로 넣기] 로 새로 쓴 뒤 · 땅 높이 dem.js 도 처음 만들어졌을 수 있음)
  function reloadPipes() {
    return (DEM ? Promise.resolve() : loadScript('data/dem.js', 'RV_DEM').then((d) => { DEM = demInit(d); const b = $('bDtm'); if (b) b.hidden = !DEM || !DTP; }, () => {}))
      .then(() => loadScript('data/pipes.js', 'RV_PIPES'))
      .then(() => {
        poSet(window.RV_PIPES);
        gSampBuild();
        edReset();
        lines = buildLines(window.RV_PIPES);
        pipeGen++;
        vcRelink();                                                    // 밸브실: 자리가 달라진 관 → 가까운 관에 다시 붙임 · 없으면 «관 확인»
        obSet(window.RV_OBST);                                         // 땅 높이(dem.js)가 새로 생겼으면 지장물 높이도 다시 (1126 검토)
        if (!secDlg.hidden) { secOptions(); secUI(); }
        cardHide();
        infoUpd();
        redraw();
        return lines.length;
      });
  }
  // 지장물 넣기 (프로그램만 · JACK 1214): 파일 고르기 → 선 / 점 SHP 구분 · 종류 = 목록 (프로그램 표 kinds) → 종류별 칸 → 넣기 = 묶음 더하기
  const OM = { pick: null, busy: false };
  function omMsg(t) { $('omMsg').textContent = t || ''; }
  function omBusy(on, text) { OM.busy = on; $('omPick').disabled = on; $('omGo').disabled = on || !OM.pick; $('omGo').textContent = on && text ? text : '넣기'; }
  const omKind = () => { const p = OM.pick; return (p && Array.isArray(p.kinds) ? p.kinds : []).find((k) => k && k.code === $('omKind').value) || null; };
  const omNum = (id, d) => { const v = $(id).value; return isNum(v) && Number(v) > 0 ? Number(v) : d; };
  const OM_PT = [['dia', 'omPDia'], ['w', 'omPW'], ['l', 'omPL'], ['depth', 'omPDep'], ['height', 'omPH']];
  function omRows(fresh) {                                              // 종류에 따라 칸 보이기 · 새로 고르면 표의 기본값 채움
    const p = OM.pick, k = omKind(), line = !!p && p.geom !== 'point';
    $('omNameRow').hidden = !(k && k.tag == null);
    $('omSubRow').hidden = !(k && Array.isArray(k.subs));
    $('omBox').hidden = !(k && k.box);
    $('omPt').hidden = !(k && k.pt);
    $('omDiaRow').hidden = $('omDiaDefRow').hidden = !line || !!(k && k.box);
    $('omDepDefRow').hidden = !line;                                    // 점 = 꼴 칸의 깊이
    $('omDepRow').hidden = !!(k && k.pt && k.pt.shape === 'pole');      // 전주 · 소화전 = 땅 위
    if (k && Array.isArray(k.subs) && (fresh || !$('omSub').options.length)) {
      $('omSub').textContent = '';
      k.subs.forEach((s) => { const o = document.createElement('option'); o.value = String(s.code); o.textContent = String(s.name); $('omSub').appendChild(o); });
    }
    if (k && fresh) {
      if (isNum(k.dia)) $('omDiaDef').value = String(k.dia);
      if (k.box) { $('omBW').value = String(k.box.w); $('omBH').value = String(k.box.h); $('omBN').value = String(k.box.n); $('omBT').value = String(k.box.t); }
      OM_PT.forEach(([f, id]) => { const has = !!(k.pt && isNum(k.pt[f])); $(id).closest('label').hidden = !has; if (has) $(id).value = String(k.pt[f]); });
    }
    omBoxSvg();
  }
  // 암거 단면 미리보기 (땅 선 · 토피 · 바깥 · 칸 · 치수 · 값 바꾸면 바로)
  function omBoxSvg() {
    const s = $('omBoxSvg');
    if (!s || $('omBox').hidden) return;
    const w = omNum('omBW', 2), h = omNum('omBH', 2), n = clamp(Math.round(omNum('omBN', 1)), 1, 4), t = omNum('omBT', 0.3), d = isNum($('omDepth').value) ? clamp(Number($('omDepth').value), 0, 20) : 1;
    const W = w * n + t * (n + 1), H = h + 2 * t, VW = 300, VH = 150, top = 26, padX = 64, padB = 24;
    const k = Math.min((VW - 2 * padX) / W, (VH - top - padB) / Math.max(d + H, 0.1)), x0 = VW / 2 - W * k / 2, y0 = top + d * k, f = (v) => round(v, 2).toFixed(2);
    let g = '<line x1="10" y1="' + top + '" x2="' + (VW - 10) + '" y2="' + top + '" stroke="#8b949e" stroke-width="1.5"/>';
    for (let x = 14; x < VW - 10; x += 12) g += '<line x1="' + x + '" y1="' + top + '" x2="' + (x - 6) + '" y2="' + (top + 6) + '" stroke="#8b949e" stroke-width=".8"/>';
    g += '<rect x="' + x0.toFixed(1) + '" y="' + y0.toFixed(1) + '" width="' + (W * k).toFixed(1) + '" height="' + (H * k).toFixed(1) + '" fill="#3a4250" stroke="#94a3b8" stroke-width="1.5"/>';
    for (let i = 0; i < n; i++) g += '<rect class="cell" x="' + (x0 + (t + i * (w + t)) * k).toFixed(1) + '" y="' + (y0 + t * k).toFixed(1) + '" width="' + (w * k).toFixed(1) + '" height="' + (h * k).toFixed(1) + '" fill="#141414" stroke="#94a3b8" stroke-width=".8"/>';
    const T = (x, y, a, txt) => '<text x="' + x.toFixed(1) + '" y="' + y.toFixed(1) + '" text-anchor="' + a + '" fill="#c9d1d9" font-size="11">' + txt + '</text>';
    if (d > 0) g += '<line x1="' + (x0 - 10) + '" y1="' + top + '" x2="' + (x0 - 10) + '" y2="' + y0.toFixed(1) + '" stroke="#2f81f7" stroke-width="1"/>' + T(x0 - 14, (top + y0) / 2 + 4, 'end', '토피 ' + f(d));
    g += T(VW / 2, y0 + H * k + 15, 'middle', '폭 ' + f(W) + (n > 1 ? ' (' + n + '련)' : '')) + T(x0 + W * k + 6, y0 + H * k / 2 + 4, 'start', '높이 ' + f(H));
    s.innerHTML = g;
  }
  function omShow(fresh) {
    const p = OM.pick;
    $('omFile').textContent = p ? String(p.name || p.path) : '';
    $('omGeom').textContent = p ? (p.geom === 'point' ? '점 SHP' : '선 SHP') + (isNum(p.n) ? ' · ' + Number(p.n) + '개' : '') : '';
    $('omShp').hidden = !p;
    if (p && fresh) {
      const fields = (Array.isArray(p.fields) ? p.fields : []).filter((f) => f && f.name != null).map((f) => String(f.name));
      const nf = Array.isArray(p.numeric_fields) && p.numeric_fields.length ? p.numeric_fields.map(String).filter((f) => fields.includes(f)) : fields;
      pmFill($('omDia'), nf, p.guess_dia); pmFill($('omDep'), nf, p.guess_depth);
      $('omKind').textContent = '';
      (Array.isArray(p.kinds) ? p.kinds : []).forEach((k) => { const o = document.createElement('option'); o.value = String(k.code); o.textContent = String(k.name); $('omKind').appendChild(o); });
      $('omName').value = '';
    }
    if (p) omRows(fresh);
    $('omNote').textContent = p && p.note ? String(p.note) : '';
    $('omGo').disabled = !p || OM.busy;
  }
  $('omKind').addEventListener('change', () => { omMsg(''); omRows(true); });
  ['omBW', 'omBH', 'omBN', 'omBT', 'omDepth'].forEach((id) => $(id).addEventListener('input', omBoxSvg));
  $('hObst').addEventListener('click', () => {
    omMsg('');
    const O = window.RV_OBST;
    $('omDepth').value = String(round(O && isNum(O.defaultDepth) ? Number(O.defaultDepth) : 1.0, 2));
    omShow(); dlgShow('obstDlg');
  });
  $('omPick').addEventListener('click', () => {
    if (OM.busy) return;
    omMsg(''); omBusy(true);
    hostCall('pick_obstacles').then((r) => {
      omBusy(false);
      if (!r || (!r.path && !r.error)) return;
      const ok = r.kind === 'shp' && !r.error;
      OM.pick = ok ? r : null;
      omShow(true);
      if (!ok) omMsg('못 읽음 · ' + String(r.name || r.path || '') + (r.error ? ' · ' + String(r.error).slice(0, 80) : ''));
    }, (e) => { omBusy(false); omMsg(errText(e)); });
  });
  $('omGo').addEventListener('click', () => {
    const p = OM.pick, k = omKind();
    if (!p || OM.busy || !k) return;
    const dv = $('omDepth').value, dd = $('omDiaDef').value, line = p.geom !== 'point', nm = $('omName').value.trim();
    if (k.tag == null && !nm) { omMsg('이름 필요'); $('omName').focus(); return; }
    const pt = k.pt ? OM_PT.reduce((o, [f, id]) => { if (isNum(k.pt[f])) o[f] = omNum(id, Number(k.pt[f])); return o; }, {}) : null;
    const arg = { path: p.path, geom: line ? 'line' : 'point', code: k.code, name: k.tag == null ? nm.slice(0, 12) : null, sub: Array.isArray(k.subs) ? $('omSub').value : null,
      dia_field: line && !k.box ? $('omDia').value || null : null, depth_field: $('omDepRow').hidden ? null : $('omDep').value || null,
      default_dia: line && !k.box && isNum(dd) && Number(dd) > 0 ? clamp(Number(dd), 10, 5000) : null,
      default_depth: isNum(dv) ? clamp(Number(dv), 0, 20) : 1.0,
      box: k.box ? { w: omNum('omBW', k.box.w), h: omNum('omBH', k.box.h), n: clamp(Math.round(omNum('omBN', k.box.n)), 1, 4), t: omNum('omBT', k.box.t) } : null, pt: pt };
    omMsg(''); omBusy(true, '넣는 중');
    hostCall('import_obstacles', arg).then((r) => {
      if (!r || !r.ok) { omBusy(false); omMsg((r && r.msg) || '못 넣음'); return null; }
      return loadScript('data/obstacles.js', 'RV_OBST').then(() => {
        const gi = new Set(((window.RV_OBST && window.RV_OBST.groups) || []).filter((g) => g && g.file === p.name && g.code === k.code).map((g) => String(g.id)));
        gi.forEach((id) => obHide.delete(id)); lsSet(OB_HIDE, [...obHide]);                          // 전에 끈 묶음을 다시 불러옴 = 보이게
        obFresh(); hxNote('ob'); obSet(window.RV_OBST);
        { const A = obst.filter((q) => gi.has(q.group)), B = obPts.filter((q) => gi.has(q.group)); goFit(boxOf(A.concat(B.map((q) => ({ e0: q.e, e1: q.e, n0: q.n, n1: q.n })))), A.concat(B)); }
        omBusy(false); obOn = true; lsSet('rv_ui:obst:' + KEY0, true); setOn($('tgObst'), true); dlgClose();
        toast('지장물 ' + (isNum(r.lines) ? Number(r.lines) : obst.length) + '개');
      });
    }).catch((e) => { omBusy(false); omMsg(errText(e)); });
  });
  $('tgObst').addEventListener('click', () => { obOn = !obOn; lsSet('rv_ui:obst:' + KEY0, obOn); setOn($('tgObst'), obOn); redraw(); });

  // ---------------------------------------------------------------- 관로 고치기 (360 과 같음 · 꼭짓점 손잡이를 3D 모델 위로 끌기)
  const ED_STEP = 5;
  const PIPE_KEY = 'rv_pipes:' + KEY0;
  function ctrlPts(l) { return ctrlOf(l).map((k) => { const q = l.pts[k]; return [Number(q[0]), Number(q[1]), isNum(q[2]) ? Number(q[2]) : null]; }); }
  function edRebuild(l, cp) {
    const hasZ = l.hasZ === true, r3 = (v) => round(v, 3);
    const c = cp.map((q) => [r3(q[0]), r3(q[1]), hasZ && isNum(q[2]) ? r3(Number(q[2])) : null]);
    const pts = [c[0].slice()], ctrl = [0];
    for (let i = 1; i < c.length; i++) {
      const a = c[i - 1], b = c[i], m = Math.max(1, Math.ceil(Math.hypot(b[0] - a[0], b[1] - a[1]) / ED_STEP));
      for (let k = 1; k < m; k++) {
        const t = k / m;
        pts.push([r3(a[0] + t * (b[0] - a[0])), r3(a[1] + t * (b[1] - a[1])), a[2] !== null && b[2] !== null ? r3(a[2] + t * (b[2] - a[2])) : null]);
      }
      pts.push(b.slice());
      ctrl.push(pts.length - 1);
    }
    l.pts = pts;
    l.ctrl = ctrl;
    l.g = pts.map((q) => { const g = groundAt(q[0], q[1]); return Number.isFinite(g) ? round(g, 3) : null; });   // 보기 화면이 이 값을 ±5 m 로 다시 매끈하게
    delete l.ll;
    if (Array.isArray(l.shore)) {
      let len = 0;
      for (let i = 1; i < pts.length; i++) len += Math.hypot(pts[i][0] - pts[i - 1][0], pts[i][1] - pts[i - 1][1]);
      l.shore = l.shore.filter((q) => q && isNum(q.a) && isNum(q.b)).map((q) => Object.assign({ a: round(clamp(Math.min(+q.a, +q.b), 0, len), 2), b: round(clamp(Math.max(+q.a, +q.b), 0, len), 2), t: q.t }, shoreOpt(q)))
        .filter((q) => q.b - q.a >= 0.01);
      if (!l.shore.length) delete l.shore;
    }
    if (Array.isArray(l.river) && RV) {                                 // 하천 구간도 새 관 길이 안으로 (너무 짧아지면 뺌)
      let len = 0;
      for (let i = 1; i < pts.length; i++) len += Math.hypot(pts[i][0] - pts[i - 1][0], pts[i][1] - pts[i - 1][1]);
      l.river = l.river.map((q) => RV.clean(q, len)).filter((q) => q);
      if (!l.river.length) delete l.river;
    }
  }
  function edLine() {
    if (!ED.on || ED.sel < 0) return null;
    if (ED.Lof !== lines || ED.Lsel !== ED.sel) { ED.Lof = lines; ED.Lsel = ED.sel; ED.L = lines.find((L) => L.src === ED.sel) || null; }
    return ED.L;
  }
  const edRaw = () => window.RV_PIPES.lines[ED.sel];
  function edPut(src) {
    const L = buildLine(window.RV_PIPES.lines[src], src);
    const nl = lines.slice(), i = nl.findIndex((q) => q.src === src);
    if (i >= 0) { if (L) nl[i] = L; else nl.splice(i, 1); } else if (L) {
      let j = 0;
      while (j < nl.length && nl[j].src < src) j++;
      nl.splice(j, 0, L);
    }
    const was = lines, far = new Set([src]);                              // 이 관에 붙어 깊이를 따르는 관들 (앞 · 뒤 모두) = 새로 만듦 → 그물 · 터파기가 같이 바뀜
    const spread = () => { for (let go = true; go;) { go = false; for (const q of lines) if (!far.has(q.src) && pipeLink(q).some((u) => u && far.has(u.Q.src))) { far.add(q.src); go = true; } } };
    spread(); lines = nl; spread(); far.delete(src);
    if (far.size) { lines = nl.map((q) => (far.has(q.src) && !q.hasZ ? buildLine(window.RV_PIPES.lines[q.src], q.src) || q : q)); pipeGen++; selGen++; }
    if (src === edSel()) selGen++; else pipeGen++;
    if (secCtx && !secDlg.hidden) secDraw();
    redraw();
  }
  function flushView() { if (dirty) { dirty = false; draw(); } }
  function edStart(view, x, y, e) {
    ED.down = null;
    if (!ED.on || ED.cut) return;                                        // 자르기 켬 = 누르기만 (tap → 자름)
    flushView();
    const zh = zgAt(x, y);                                               // 고른 점 높이 화살표 (땅 위 손잡이 바로 위면 손잡이)
    if (zh) {
      const h0 = handleAt(view, x, y), hd = h0 >= 0 ? S.hnd.find((q) => q.i === h0) : null;
      if (!(hd && Math.hypot(x - hd.sx, y - hd.sy) < 6)) { ED.down = { view: view, kind: 'z', i: ED.hi, x0: x, y0: y, started: false, fine: !!(e && e.shiftKey) }; return; }
    }
    let hi = handleAt(view, x, y);
    if (hi < 0) {
      const v = vtxAt(view, x, y);
      if (v) { ED.sel = v.src; ED.hov = -1; ED.hi = hi = v.i; redraw(); }
    }
    const L = edLine();
    if (!L) return;
    const on = hi < 0 && e && e.shiftKey ? pickOf(view, L, x, y) : null;
    if (hi >= 0) ED.down = { view: view, kind: e && e.shiftKey ? 'move' : 'pt', i: hi, x0: x, y0: y, started: false };
    else if (on && on.de <= PICK_DE) ED.down = { view: view, kind: 'move', i: -1, pk: on, x0: x, y0: y, started: false };
  }
  function edMove(dx, dy, ev) {
    const d = ED.down;
    if (!d) return;
    if (ev && d.kind === 'z') d.fine = !!ev.shiftKey;                    // Shift = 0.01 m 단위
    if (!d.started && !edBegin(d)) { ED.down = null; return; }
    ED.want = [d.x0 + dx, d.y0 + dy];
    redraw();
  }
  function edBegin(d) {
    const L = edLine(), raw = edRaw();
    if (!L || !raw) return false;
    d.before = JSON.stringify(raw);
    d.cp0 = ctrlPts(raw);
    d.sh0 = Array.isArray(raw.shore) ? JSON.stringify(raw.shore) : null;
    if (d.cp0.length !== L.ctrl.length) return false;
    vwNow();
    if (d.kind === 'z') {
      if (!zPrep(d, L, raw)) return false;
      d.m0 = zMouse(d, d.x0, d.y0);
      d.started = true;
      return true;
    }
    if (d.kind === 'pt') {
      const q = L.ctrl[d.i], c = camc(L.pts[q * 3], L.pts[q * 3 + 1], gAt(L, q)), hs = c[2] > NEAR ? scr(c) : null;
      d.off = hs ? [hs[0] - d.x0, hs[1] - d.y0] : [0, 0];
      ED.hi = d.i;
    } else {
      const z0 = d.i >= 0 ? gAt(L, L.ctrl[d.i]) : pickPoint(L, d.pk)[3];
      d.ref = groundHit(d.x0, d.y0, z0, true);
      if (!d.ref) return false;
    }
    d.started = true;
    return true;
  }
  function edApply() {
    const d = ED.down, at = ED.want;
    ED.want = null;
    if (!d || !d.started || !at) return;
    const L = edLine(), raw = edRaw();
    if (!L || !raw) return;
    if (d.kind === 'z') {                                                // 높이: 끈 만큼 (0.05 m · Shift 0.01 m) · 한계에서 멈춤
      const st = d.fine ? 0.01 : 0.05, z = d.z0 + zMouse(d, at[0], at[1]) - d.m0;
      zPut(d, raw, Math.round(z / st) * st - d.z0, true);
      return;
    }
    const cp = d.cp0.map((q) => q.slice());
    if (d.kind === 'pt') {
      const en = groundHit(at[0] + d.off[0], at[1] + d.off[1], gAt(L, L.ctrl[d.i]), true);
      if (!en) return;
      cp[d.i][0] = en[0]; cp[d.i][1] = en[1];
      // 끝점 달라붙기 (JACK 1215 «끝점을 끌어 다른 관로 끝점에 가까이 가면 스냅 · 놓으면 연결»): 끄는 점이 이 관의 첫 · 끝 점일 때 ·
      //   다른 관 (지장물 아님) 끝점이 화면에서 14 px 안 = 그 점 자리로 (가장 가까운 것) · 놓으면 두 끝이 같은 점 = 연결 (관경 같음 = 터파기 이어짐 · 다름 = 편락관)
      ED.snap = null;
      if (d.i === 0 || d.i === cp.length - 1) {
        const mx = at[0] + d.off[0], my = at[1] + d.off[1];
        let bd = 14;
        for (const Q of lines) {
          if (Q === L || Q.box || Q.pts.length < 6) continue;
          const qn = Q.pts.length / 3;
          for (const qk of [0, qn - 1]) {
            const c = camc(Q.pts[qk * 3], Q.pts[qk * 3 + 1], gAt(Q, qk));
            if (!(c[2] > NEAR)) continue;
            const hs = scr(c), dd = Math.hypot(hs[0] - mx, hs[1] - my);
            if (dd < bd) { bd = dd; ED.snap = { x: hs[0], y: hs[1], e: Q.pts[qk * 3], n: Q.pts[qk * 3 + 1], dia: Q.dia }; }
          }
        }
        if (ED.snap) { cp[d.i][0] = ED.snap.e; cp[d.i][1] = ED.snap.n; }
      }
    } else {
      const en = groundHit(at[0], at[1], d.ref[2], true);
      if (!en) return;
      const de = en[0] - d.ref[0], dn = en[1] - d.ref[1];
      cp.forEach((q) => { q[0] += de; q[1] += dn; });
    }
    if (d.sh0) raw.shore = JSON.parse(d.sh0);
    edRebuild(raw, cp);
    edPut(ED.sel);
  }
  // 기즈모 흰 점을 누름 (끌지 않음) → 절점 표고 (관 중심 EL) 직접 넣기 · Enter = 적용 (한계 = 끌기와 같음) · Esc · 칸 밖 = 취소 (JACK 1127)
  function zAsk() {
    const L = edLine();
    if (!L || ED.hi < 0 || !ZG.s0) return;
    const k = L.ctrl[ED.hi], g = gAt(L, k), r = L.dia / 2;
    let box = $('zAsk');
    if (!box) {
      box = document.createElement('div');
      box.id = 'zAsk';
      box.style.cssText = 'position:fixed;z-index:60;display:none;padding:8px 10px;border-radius:8px;background:#1f2329;border:1px solid #3b4250;'
        + 'box-shadow:0 6px 20px rgba(0,0,0,.45);color:#e6e9ee;font:12px/1.4 "맑은 고딕",sans-serif';
      box.innerHTML = '<label for="zAskIn" style="display:block;margin-bottom:4px;color:#aab2bf">절점 표고 EL (관 중심 · m)</label>'
        + '<input id="zAskIn" type="number" step="0.01" style="width:120px;padding:4px 6px;border-radius:6px;border:1px solid #4a5363;background:#121519;color:#fff;font:13px monospace">'
        + '<div id="zAskHint" style="margin-top:4px;color:#facc15"></div>';
      document.body.appendChild(box);
      const inp = $('zAskIn');
      const hide = () => { box.style.display = 'none'; };
      inp.addEventListener('input', () => {
        const v = parseFloat(inp.value), q = box._q;
        $('zAskHint').textContent = q && Number.isFinite(v) ? '토피 ' + (q.g - v - q.r).toFixed(2) + ' m' : '';
      });
      inp.addEventListener('keydown', (e) => {
        if (e.key === 'Escape') { e.preventDefault(); hide(); return; }
        if (e.key !== 'Enter') return;
        e.preventDefault();
        const v = parseFloat(inp.value), L2 = edLine(), raw = edRaw();
        hide();
        if (!Number.isFinite(v) || !L2 || !raw || ED.hi < 0) return;
        const d = { i: ED.hi };
        if (!zPrep(d, L2, raw)) return;
        const want = v - d.z0, c = zPut(d, raw, want, false), lim = Math.abs(c - want) > 1e-9 ? zLimTxt(want > c) : '';
        if (Math.abs(c) < 1e-9) { if (lim) toast(lim); return; }
        edCommit(d.src, d.before, JSON.stringify(edRaw()));
        const L3 = edLine();
        if (L3) toast((lim ? lim + ' · ' : '') + zTipTxt(L3, L3.ctrl[ED.hi]));
        redraw();
      });
      inp.addEventListener('blur', hide);
    }
    box._q = { g: g, r: r };
    const rc = cv.getBoundingClientRect(), inp = $('zAskIn');
    inp.value = zcAt(L, k).toFixed(2);
    $('zAskHint').textContent = '토피 ' + (g - zcAt(L, k) - r).toFixed(2) + ' m';
    box.style.display = 'block';
    const bw = box.offsetWidth, bh = box.offsetHeight;
    box.style.left = Math.max(4, Math.min(window.innerWidth - bw - 4, rc.left + ZG.s0[0] + 16)) + 'px';
    box.style.top = Math.max(4, Math.min(window.innerHeight - bh - 4, rc.top + ZG.s0[1] - bh / 2)) + 'px';
    inp.focus(); inp.select();
  }
  function edEnd(moved) {
    const d = ED.down;
    if (!d) return;
    if (d.started && ED.want) edApply();
    const snapped = ED.snap;
    ED.snap = null;
    ED.down = null;
    ED.want = null;
    if (snapped && d.started && moved) { const L0 = edLine(); toast('끝점 연결' + (L0 && Math.abs(L0.dia - snapped.dia) > 1e-4 ? ' · 편락관 D' + Math.round(Math.max(L0.dia, snapped.dia) * 1000) + '×' + Math.round(Math.min(L0.dia, snapped.dia) * 1000) : '')); redraw(); }
    if (d.kind === 'z' && !d.started && zgAt(d.x0, d.y0) === 2) { zAsk(); return 'ask'; }
    if (!d.started || !moved) return;
    const after = JSON.stringify(edRaw());
    if (after !== d.before) edCommit(ED.sel, d.before, after);
  }
  function edCommit(src, before, after) {
    if (!ED.orig.has(src)) ED.orig.set(src, JSON.parse(before));
    hxPush({ src: src, before: before, after: after });
    ED.dirty.add(src);
    pipesSaveSoon();
  }
  // 여러 줄을 한 번에 바꾼 일 (관 자르기 = 두 줄) → 되돌리기 한 번에 모두 · 기록 꼴은 edCommit 과 같음 + multi
  function edCommitN(rs) {
    rs.forEach((r) => { if (!ED.orig.has(r.src)) ED.orig.set(r.src, JSON.parse(r.before)); ED.dirty.add(r.src); });
    hxPush({ src: rs[0].src, before: rs[0].before, after: rs[0].after, multi: rs });
    pipesSaveSoon();
  }

  // ---- 꼭짓점 높이 (JACK 1127 «절점을 위아래로 · 간섭을 피하게»): 고른 점에 세로 화살표 (위 노랑 · 아래 청록) · 끌기 = 관 중심 높이
  //   0.05 m 단위 (Shift = 0.01 m) · PageUp / PageDown (Alt + ↑ / ↓) = 0.1 m · 한계 = 관 윗면 ≤ 땅 − 0.3 m · 토피 ≤ 20 m
  //   처음 바꿀 때 모든 점 높이 (zcAt) 를 pts z 에 적고 hasZ = true → 고른 점만 움직이고, 이웃 꼭짓점까지 사이 점은 바뀐 만큼을 직선으로 나눔 (지표를 따라가던 모양 그대로)
  const ZG = { on: false, s0: null, u: null, hov: 0, warn: '', wt: 0, off: false }, ZG_LEN = 40, Z_TOP = 0.3, Z_MAX = 20, ZG_SIDE = 48;
  function zgAt(x, y) {                                                  // → 1 위 화살표 · −1 아래 · 2 가운데 점 · 0 아님
    if (!ZG.on || !ED.on || ED.cut) return 0;
    const a = ZG.s0, u = ZG.u, dx = x - a[0], dy = y - a[1];
    if (Math.hypot(dx, dy) < 7) return 2;
    const t = dx * u[0] + dy * u[1], dl = Math.abs(-dx * u[1] + dy * u[0]);
    return dl < 9 && Math.abs(t) >= 5 && Math.abs(t) <= ZG_LEN + 3 ? (t > 0 ? 1 : -1) : 0;
  }
  function zgDraw(L) {
    const k = L.ctrl[ED.hi], e = L.pts[k * 3], n = L.pts[k * 3 + 1], zc = zcAt(L, k), g = gAt(L, k);
    let a = toScr(e, n, zc);
    if (!a) return;
    const b = toScr(e, n, zc + 1), sg = toScr(e, n, g);
    let ux = 0, uy = -1, l1 = 0;
    if (b) { const dx = b[0] - a[0], dy = b[1] - a[1]; l1 = Math.hypot(dx, dy); if (l1 > 2) { ux = dx / l1; uy = dy / l1; } }
    // 거의 바로 위에서 봄 (1 m 세로가 화면 18 px 안) = 절점 손잡이와 겹침 → 기즈모를 옆으로 비켜 그리고 화면 위아래로 끔 (JACK 1127)
    const off = l1 < 18;
    if (off) {
      const p = a.slice(), sx = p[0] + ZG_SIDE < cv.clientWidth - 12 ? ZG_SIDE : -ZG_SIDE;
      ov.setLineDash([3, 3]); ov.beginPath(); ov.moveTo(p[0], p[1]); ov.lineTo(p[0] + sx, p[1]);
      ov.strokeStyle = 'rgba(255, 255, 255, 0.6)'; ov.lineWidth = 1.4; ov.stroke(); ov.setLineDash([]);
      a = [p[0] + sx, p[1]]; ux = 0; uy = -1;
    }
    ZG.on = true; ZG.s0 = a; ZG.u = [ux, uy]; ZG.off = off;
    if (sg && !off) {                                                    // 땅 위 손잡이 → 관 중심 (점선)
      ov.setLineDash([4, 4]); ov.beginPath(); ov.moveTo(sg[0], sg[1]); ov.lineTo(a[0], a[1]);
      ov.strokeStyle = 'rgba(255, 255, 255, 0.55)'; ov.lineWidth = 1.4; ov.stroke(); ov.setLineDash([]);
    }
    const px = -uy, py = ux;
    [[1, PIN], [-1, PIN2]].forEach(([sg1, col]) => {
      const hv = ZG.hov === sg1 || ZG.hov === 2 || (ED.down && ED.down.kind === 'z');
      const x0 = a[0] + sg1 * ux * 8, y0 = a[1] + sg1 * uy * 8, x1 = a[0] + sg1 * ux * ZG_LEN, y1 = a[1] + sg1 * uy * ZG_LEN, hl = 12, hw = hv ? 7.5 : 6.5;
      ov.beginPath(); ov.moveTo(x0, y0); ov.lineTo(x1 - sg1 * ux * hl, y1 - sg1 * uy * hl);
      ov.strokeStyle = PIN_DARK; ov.lineWidth = hv ? 7 : 6; ov.stroke();
      ov.strokeStyle = col; ov.lineWidth = hv ? 3.6 : 2.8; ov.stroke();
      ov.beginPath(); ov.moveTo(x1, y1);
      ov.lineTo(x1 - sg1 * ux * hl + px * hw, y1 - sg1 * uy * hl + py * hw); ov.lineTo(x1 - sg1 * ux * hl - px * hw, y1 - sg1 * uy * hl - py * hw); ov.closePath();
      ov.fillStyle = col; ov.fill(); ov.strokeStyle = PIN_DARK; ov.lineWidth = 1.5; ov.stroke();
    });
    ov.beginPath(); ov.arc(a[0], a[1], 5, 0, 2 * Math.PI); ov.fillStyle = '#ffffff'; ov.fill(); ov.strokeStyle = PIN_DARK; ov.lineWidth = 1.6; ov.stroke();
    if (ED.down && ED.down.kind === 'z' && ED.down.started) msTag(zTipTxt(L, k), a[0], a[1] - ZG_LEN - 20, PIN);
  }
  const zTipTxt = (L, k) => '토피 ' + (gAt(L, k) - zcAt(L, k) - L.dia / 2).toFixed(2) + ' m · 표고 EL. ' + zcAt(L, k).toFixed(2);
  // 끌기 · 키 준비: d.i = 고른 점 (ctrl 차례) → 점마다 지금 높이 · 몫 (고른 점 1 · 이웃 꼭짓점 0 · 사이 직선) · 바꿀 수 있는 범위
  function zPrep(d, L, raw) {
    const cnt = L.pts.length / 3, ri = [];
    raw.pts.forEach((q, j) => { if (ptOk(q)) ri.push(j); });
    if (ri.length !== cnt || !(d.i >= 0 && d.i < L.ctrl.length)) return false;
    const k = L.ctrl[d.i], k0 = d.i > 0 ? L.ctrl[d.i - 1] : k, k1 = d.i + 1 < L.ctrl.length ? L.ctrl[d.i + 1] : k, C = L.cum, r = L.dia / 2;
    const z0 = new Float64Array(cnt), w = new Float64Array(cnt);
    let lo = -Infinity, hi = Infinity;
    for (let b = 0; b < cnt; b++) {
      z0[b] = zcAt(L, b);
      w[b] = b === k ? 1 : b > k0 && b < k && C[k] > C[k0] ? (C[b] - C[k0]) / (C[k] - C[k0]) : b > k && b < k1 && C[k1] > C[k] ? (C[k1] - C[b]) / (C[k1] - C[k]) : 0;
      if (w[b] > 1e-9) { const g = gAt(L, b); hi = Math.min(hi, (g - Z_TOP - r - z0[b]) / w[b]); lo = Math.max(lo, (g - Z_MAX - r - z0[b]) / w[b]); }
    }
    Object.assign(d, { src: L.src, L: L, ri: ri, k: k, z0s: z0, w: w, z0: z0[k], lo: Math.min(lo, 0), hi: Math.max(hi, 0) });
    if (d.before == null) d.before = JSON.stringify(raw);
    const c = zRay(d, d.x0 || 0, d.y0 || 0);
    d.flat = ZG.off || c == null;                                        // 거의 바로 위에서 봄 (기즈모 비켜 그림) = 화면 위아래 거리로
    return true;
  }
  function zRay(d, x, y) {                                               // 마우스 시선 ↔ 그 점을 지나는 세로 선: 가장 가까운 곳의 높이 (관로 좌표) · 못 셈 = null
    const vw = vwNow(), e = d.L.pts[d.k * 3] + TX, n = d.L.pts[d.k * 3 + 1] + TY;
    const nx = (x - vw.w / 2) / (vw.w / 2), ny = (vw.h / 2 - y) / (vw.h / 2);
    const r = [0, 1, 2].map((i) => vw.f[i] + nx * vw.tanH * vw.r[i] + ny * vw.tanV * vw.u[i]);
    const wx = e - vw.E[0], wy = n - vw.E[1], wz = -vw.E[2], c = r[0] * r[0] + r[1] * r[1] + r[2] * r[2], den = c - r[2] * r[2];
    if (den < 0.02 * c) return null;
    return (r[2] * (r[0] * wx + r[1] * wy + r[2] * wz) - c * wz) / den - TZ;
  }
  function zMouse(d, x, y) {
    if (d.flat) return -y * V.d * Math.tan(V.fov * Math.PI / 360) / Math.max(1, VW.h);
    const z = zRay(d, x, y);
    return z == null ? d.z0 : z;
  }
  function zWarn(t) { if (ZG.warn !== t || Date.now() - ZG.wt > 2500) { ZG.warn = t; ZG.wt = Date.now(); toast(t); } }
  // 바꾼 만큼 (dz · 고른 점) 을 쓰고 그림 다시 → 실제로 쓴 dz (한계에서 멈춤) · 0 이면 처음 그대로 (hasZ 도 그대로)
  const zLimTxt = (up) => (up ? '관 윗면 = 땅 ' + Z_TOP + ' m 아래까지' : '토피 ' + Z_MAX + ' m 까지');
  function zPut(d, raw, dz, warn) {
    const c = clamp(dz, d.lo, d.hi);
    if (warn && Math.abs(c - dz) > 1e-9) zWarn(zLimTxt(dz > c));
    if (Math.abs(c) < 1e-9) {
      if (JSON.stringify(raw) !== d.before) { window.RV_PIPES.lines[d.src] = JSON.parse(d.before); edPut(d.src); }
      return 0;
    }
    raw.hasZ = true;
    d.ri.forEach((j, b) => { const q = raw.pts[j]; raw.pts[j] = [q[0], q[1], round(d.z0s[b] + c * d.w[b], 3)]; });
    edPut(d.src);
    return c;
  }
  function zStep(dz) {                                                   // 키 (PageUp / PageDown · Alt + ↑ / ↓)
    const L = edLine(), raw = edRaw();
    if (!L || !raw || ED.hi < 0) { toast('점 먼저 고르기'); return; }
    const d = { i: ED.hi };
    if (!zPrep(d, L, raw)) return;
    const c = zPut(d, raw, dz, false), lim = Math.abs(c - dz) > 1e-9 ? zLimTxt(dz > c) : '';   // 키 = 한계 알림을 높이 알림과 함께 (덮이지 않게)
    if (!c) { if (lim) toast(lim); return; }
    edCommit(d.src, d.before, JSON.stringify(edRaw()));
    const L2 = edLine();
    if (L2) toast((lim ? lim + ' · ' : '') + zTipTxt(L2, L2.ctrl[ED.hi]));
  }
  function zReset() {                                                    // [토피로 되돌리기]: 높이 지움 → 평균매설깊이
    const raw = ED.sel >= 0 ? edRaw() : null;
    if (!raw || raw.hasZ !== true) return;
    const before = JSON.stringify(raw);
    raw.hasZ = false;
    raw.pts = raw.pts.map((q) => (ptOk(q) ? [q[0], q[1], null] : q));
    edPut(ED.sel);
    edCommit(ED.sel, before, JSON.stringify(raw));
    toast('토피로 · 평균매설깊이 ' + round(S.cover, 2) + ' m');
  }

  // ---- 관 자르기 (JACK 1127 «일부 구간 관을 지우고 싶어도 절단 기능이 없어 못 지워»): 그 자리에서 두 줄로 · 관경 · 관종 · 높이 그대로 · 이름 뒤 «-1 · -2»
  //   가시설 · 하천 구간 = 측점으로 나눠 그 쪽 줄로 (걸치면 둘로) · 분기 = 끝점이 관 중심선에 닿는지로 다시 셈 (따로 할 것 없음)
  function pipeCut(src, pk) {
    const Pp = window.RV_PIPES, raw = Pp && Array.isArray(Pp.lines) ? Pp.lines[src] : null, L = lines.find((q) => q.src === src);
    if (!raw || !L || !pk) return null;
    const ri = [];
    raw.pts.forEach((q, j) => { if (ptOk(q)) ri.push(j); });
    if (ri.length !== L.pts.length / 3) return null;
    const C = L.cum;
    let k = pk.k, t = clamp(pk.t, 0, 1);
    const s = C[k] + (C[k + 1] - C[k]) * t;
    if (s < 0.05 || s > L.len - 0.05) { toast('관 끝 가까이는 못 자름'); return null; }
    if ((C[k + 1] - C[k]) * t < 0.005) t = 0; else if ((C[k + 1] - C[k]) * (1 - t) < 0.005) { k++; t = 0; }
    const before = JSON.stringify(raw), gr = Array.isArray(raw.g) && raw.g.length === raw.pts.length ? raw.g : null, cr = ctrlOf(raw);
    const ja = ri[k], vtx = t === 0, jb = vtx ? ja : ri[k + 1];
    let cut = null, gc = null;
    if (!vtx) {
      const a = raw.pts[ja], b = raw.pts[jb], hz = raw.hasZ === true && isNum(a[2]) && isNum(b[2]);
      cut = [round(+a[0] + (b[0] - a[0]) * t, 3), round(+a[1] + (b[1] - a[1]) * t, 3), hz ? round(+a[2] + (b[2] - a[2]) * t, 3) : null];
      if (gr) { const g = isNum(gr[ja]) && isNum(gr[jb]) ? +gr[ja] + (gr[jb] - gr[ja]) * t : groundAt(cut[0], cut[1]); gc = Number.isFinite(g) ? round(g, 3) : null; }
    }
    const A = JSON.parse(before), B = JSON.parse(before);
    A.pts = raw.pts.slice(0, ja + 1).map((q) => q.slice()); B.pts = raw.pts.slice(jb).map((q) => q.slice());
    if (!vtx) { A.pts.push(cut.slice()); B.pts.unshift(cut.slice()); }
    A.ctrl = [...new Set(cr.filter((j) => j <= ja).concat([A.pts.length - 1]))];
    B.ctrl = [...new Set([0].concat(cr.filter((j) => j >= jb).map((j) => j - jb + (vtx ? 0 : 1))))];
    if (gr) { A.g = gr.slice(0, ja + 1); B.g = gr.slice(jb); if (!vtx) { A.g.push(gc); B.g.unshift(gc); } } else { delete A.g; delete B.g; }
    const part = (arr, first) => (Array.isArray(arr) ? arr.filter((q) => q && isNum(q.a) && isNum(q.b) && (first ? Math.min(+q.a, +q.b) < s - 0.01 : Math.max(+q.a, +q.b) > s + 0.01))
      .map((q) => { const a = Math.min(+q.a, +q.b), b = Math.max(+q.a, +q.b); return Object.assign({}, q, first ? { a: round(a, 2), b: round(Math.min(b, s), 2) } : { a: round(Math.max(a, s) - s, 2), b: round(b - s, 2) }); }) : null);
    [[A, true], [B, false]].forEach(([l, f]) => {
      delete l.ll;
      ['shore', 'river'].forEach((key) => { const v = part(raw[key], f); if (v && v.length) l[key] = v; else delete l[key]; });
    });
    const nm = String(raw.label || '').trim() || L.kind || '관';
    A.label = nm + '-1'; B.label = nm + '-2';
    const nb = Pp.lines.length;
    Pp.lines.push({ pts: [] });
    const bBefore = JSON.stringify(Pp.lines[nb]);
    Pp.lines[src] = A; Pp.lines[nb] = B;
    if (PC.src === src) cardHide();
    shCancel();
    edPut(src); edPut(nb);
    edCommitN([{ src: src, before: before, after: JSON.stringify(A) }, { src: nb, before: bBefore, after: JSON.stringify(B) }]);
    vcOnCut(src, nb, s);                                                 // 자른 점 뒤 밸브실 = 뒤 조각 (되돌리기 기록에도)
    infoUpd();
    return { a: src, b: nb, na: A.label, nb: B.label };
  }
  // 고치기 [자르기] 켬: 관 위 누르기 = 그 자리 자름 · 같은 관 (앞에서 자른 두 조각 중 하나) 을 한 번 더 자르면 그 사이 구간을 고름 → Delete = 지우기
  function cutSet(on) {
    ED.cut = !!on && ED.on; ED.cutLast = null;
    setOn($('edCut'), ED.cut);
    cv.classList.toggle('cut', ED.cut);
    cv.classList.remove('move', 'zmove', 'point');
    redraw();
  }
  function cutTap(view, x, y) {
    const src = lineAt(view, x, y), L = src >= 0 ? lines.find((q) => q.src === src) : null, pk = L ? pickOf(view, L, x, y) : null;
    if (!pk) { toast('관 위 누르기'); return; }
    const last = ED.cutLast, r = pipeCut(src, pk);
    if (!r) return;
    const mid = last && src === last.b ? r.a : last && src === last.a ? r.b : -1;   // 앞에서 자른 곳 ↔ 이번 자른 곳 사이 조각
    ED.hi = -1; ED.hov = -1;
    if (mid >= 0) {
      cutSet(false);
      ED.sel = mid;
      const M = lines.find((q) => q.src === mid);
      toast('구간 고름' + (M ? ' · ' + M.len.toFixed(1) + ' m' : '') + ' · Delete = 지우기');
    } else {
      ED.cutLast = r; ED.sel = -1;
      toast('관 자름 · 한 곳 더 자르면 그 사이 구간 고름');
    }
    redraw();
  }
  // 관이 아닌 누를 수 있는 것 (밸브실 · 도로 · 부지) 이 그 자리에 있는가
  function otherAt(x, y) {
    if (S.pipes && vcCan() && vcAt(x, y) >= 0) return true;
    if (!GD.show || !GD.sites.length) return false;
    const h = pickAt(x, y), w = h ? h.p : rayZ(x, y, V.tgt[2]);
    return !!w && GD.sites.some((s) => (s.kind === 'road' ? gdRoadHit(s, w[0], w[1]) : gdIn(s.pts, w[0] + ORG[0], w[1] + ORG[1])));
  }
  function edTap(view, x, y) {
    if (ED.cut) { cutTap(view, x, y); return; }
    if (zgAt(x, y)) return;                                              // 높이 화살표 누르기 (끌지 않음) = 그대로
    const hi = handleAt(view, x, y);
    if (hi >= 0) { ED.hi = hi; redraw(); return; }
    const v = vtxAt(view, x, y);
    if (v) { ED.sel = v.src; ED.hi = v.i; ED.hov = -1; ptFromView(v.src); redraw(); return; }
    const src = lineAt(view, x, y);
    if (src < 0 && view === 'v' && otherAt(x, y)) { edMode(false); tap(x, y); return; }   // 고치는 중에도 도로 · 부지 · 밸브실을 누르면 그것을 고름 (JACK 1216 «도로가 선택이 안 돼»)
    if (src >= 0) {
      if (src !== ED.sel) { ED.sel = src; ED.hi = -1; ED.hov = -1; }
      ptFromView(src);
    } else if (ED.hi >= 0) ED.hi = -1; else ED.sel = -1;
    redraw();
  }
  function edHover(view, x, y) {
    if (ED.cut) return;                                                  // 자르기 = 십자 커서 그대로
    const zh = zgAt(x, y), hi = zh ? -1 : handleAt(view, x, y), v = !zh && hi < 0 && vtxAt(view, x, y);
    cv.classList.toggle('zmove', !!zh);
    cv.classList.toggle('move', hi >= 0 || !!v);
    cv.classList.toggle('point', !zh && hi < 0 && !v && (lineAt(view, x, y) >= 0 || (view === 'v' && otherAt(x, y))));
    if (hi !== ED.hov || zh !== ZG.hov) { ED.hov = hi; ZG.hov = zh; redraw(); }
  }
  function edInsert(view, x, y) {
    const L = edLine(), raw = edRaw();
    if (!L || !raw || ED.down || handleAt(view, x, y) >= 0) return;
    const pk = pickOf(view, L, x, y);
    if (!pk || pk.de > PICK_DE) return;
    const p = pickPoint(L, pk), cp = ctrlPts(raw);
    if (cp.length !== L.ctrl.length) return;
    let j = 0;
    while (j + 2 < L.ctrl.length && L.ctrl[j + 1] <= pk.k) j++;
    if (Math.hypot(p[0] - cp[j][0], p[1] - cp[j][1]) < 0.05 || Math.hypot(p[0] - cp[j + 1][0], p[1] - cp[j + 1][1]) < 0.05) return;
    const before = JSON.stringify(raw);
    cp.splice(j + 1, 0, [p[0], p[1], p[2]]);
    edRebuild(raw, cp);
    edPut(ED.sel);
    ED.hi = j + 1;
    edCommit(ED.sel, before, JSON.stringify(raw));
  }
  function edDelete() {
    const raw = ED.sel >= 0 ? edRaw() : null;
    if (raw && ED.hi < 0) {                                              // 점을 안 고르고 Delete = 이 관 바로 지우기 (JACK 1127 «Del 하면 바로 지워지게» · 되돌리기 = Ctrl+Z)
      pipeDel(ED.sel); ED.sel = -1; redraw();
      return;
    }
    if (!raw || ED.hi < 0) { toast('관 먼저 누르기'); return; }
    const cp = ctrlPts(raw);
    if (cp.length <= 2) { toast('점 2개는 남김'); return; }
    if (ED.hi >= cp.length) return;
    const before = JSON.stringify(raw);
    cp.splice(ED.hi, 1);
    edRebuild(raw, cp);
    edPut(ED.sel);
    ED.hi = -1; ED.hov = -1;
    edCommit(ED.sel, before, JSON.stringify(raw));
  }
  // ---------------------------------------------------------------- 되돌리기 = 한 줄로 (JACK 1216 «어떠한 경우라도 바로 그전에 한 것이 순차적으로 · 관로만 되돌려지는 것 같아»)
  //   ED.undo 하나에 시간 순서대로: 관로 = {src, before, after} (그대로) · 관로 SHP = {pipes} · 그 밖 (부지 · 도로 / 밸브실 / 지장물 / AI / 터파기 설정 / GCP 점) = {also: [{k, before, after}]}
  //   바꾼 자리는 hxNote(k) 만 부름 → 그 일이 끝난 뒤 한 번 앞뒤를 견줘 쌓음 = 한 번의 조작이 여러 가지를 바꿔도 되돌리기 한 번
  const HX = { on: false, snap: {}, pend: new Set(), q: false, hold: 0, cur: null, mute: false, last: null, obFull: false };
  const HX_NAME = { gd: '부지 · 도로', vc: '밸브실', ob: '지장물', ai: 'AI 인식', cfg: '터파기 설정', ck: 'GCP 점' };
  const HX_K = {   // get → {t: 글, k: 견줄 글 (저절로 바뀌는 값은 뺌)} · put = 되살리기
    gd: { get: () => { const t = JSON.stringify(GD.sites); return { t: t, k: JSON.stringify(GD.sites, function (q, v) { return q === 'v' || q === 'pv' || (q === 'el' && this.kind === 'road') ? undefined : v; }) }; },   // 도로 el = 이름표 높이 (그릴 때 저절로)
      put: (t) => {
        const id = GD.sites[GD.sel] ? GD.sites[GD.sel].id : null, vm = GD.sites.reduce((m, s) => Math.max(m, s.v || 0), 0);
        const L = JSON.parse(t); L.forEach((s) => { s.v = Math.max(vm, s.v || 0) + 1; });
        GD.sites.splice(0, GD.sites.length, ...L); GD.memo.clear(); GD.mh.clear();
        GD.sel = L.findIndex((s) => s.id === id); GD.rsel = -1; GD.setK = ''; GD.mk = ''; gdShowOn(); gdChanged();
        if (PF.on && PF.id != null && !L.some((s) => s.id === PF.id)) pfClose();
      } },
    vc: { get: () => ({ t: JSON.stringify({ l: VC.list, b: [...VC.bad] }), k: JSON.stringify([VC.list, [...VC.bad]], (q, v) => (q === 'x' || q === 'y' ? undefined : v)) }),
      put: (t) => {
        const o = JSON.parse(t), id = VC.list[VC.sel] ? VC.list[VC.sel].id : null;
        vcPopClose(); VC.list = o.l.map((q, i) => vcClean(q, i)).filter((v) => v); VC.bad.clear(); o.b.forEach((b) => VC.bad.add(b));
        VC.sel = VC.list.findIndex((v) => v.id === id); VC.sig = ''; vcChanged(false);
      } },
    ob: { get: () => { if (window.RV_OBST === undefined && HX.snap.ob) return HX.snap.ob; const t = JSON.stringify(window.RV_OBST || null); return { t: t, k: t }; },   // 파일을 다시 읽는 동안 = 그 앞 상태
      put: (t) => {
        const a = window.RV_OBST || {}, b = JSON.parse(t) || { groups: [], lines: [], points: [] }, sig = (O) => (O.groups || []).map((g) => g.id).join() + '|' + (O.lines || []).length;
        if (sig(a) !== sig(b)) HX.obFull = true;                         // 묶음이 달라짐 = 줄까지 통째로 저장
        obPopClose(); window.RV_OBST = b; obOn = true; lsSet('rv_ui:obst:' + KEY0, true); setOn($('tgObst'), true); obSave();
      } },
    ai: { get: () => { const t = JSON.stringify(AI.data || null); return { t: t, k: t }; },
      put: (t) => { aiSet(JSON.parse(t) || { version: 1, made: '', origin: [ORG[0], ORG[1], H0], features: [] }); aiSaveSoon(); } },
    cfg: { get: () => { const t = JSON.stringify({ tr: TR, c: S.cover }); return { t: t, k: t }; },
      put: (t) => { const o = JSON.parse(t); setCover(o.c); trSet(o.tr); } },
    ck: { get: () => { const t = JSON.stringify(CK.pts); return { t: t, k: t }; },
      put: (t) => { CK.pts = JSON.parse(t); CK.active = CK.pts.findIndex((p) => !p.m); ckBuild(); ckRender(); gcSave(); redraw(); } },
  };
  const hxSame = (a, b) => { const f = (t) => t.replace(/-?\d+(\.\d+)?(e-?\d+)?|null/g, '0'); return a.length < 400000 && f(a) === f(b); };   // 숫자만 다름 (칸을 길게 누르기 · 글자마다)
  function hxTrim() {                                                    // 300칸 · 글자 1억 (약 200 MB) 까지 — 앞것부터 버림
    if (ED.undo.length > 300) ED.undo.shift();
    let n = 0;
    for (let i = ED.undo.length - 1; i >= 0; i--) { (ED.undo[i].also || []).forEach((r) => { n += r.before.length; }); if (n > 1e8 && i < ED.undo.length - 1) { ED.undo.splice(0, i + 1); break; } }
  }
  function hxPush(o) { ED.undo.push(o); hxTrim(); ED.redo = []; HX.last = null; HX.cur = o; hxSoon(); }
  function hxSoon() { if (HX.q) return; HX.q = true; queueMicrotask(() => { HX.q = false; hxFlush(); }); }
  function hxNote(k) { if (!HX.on || HX.mute) return; HX.pend.add(k); hxSoon(); }
  function hxFlush() {
    if (HX.hold || HX.mute || !HX.on) return;
    const ch = [];
    HX.pend.forEach((k) => { const a = HX.snap[k], b = HX_K[k].get(); if (a.k === b.k) return; HX.snap[k] = b; ch.push({ k: k, before: a.t, after: b.t }); });
    HX.pend.clear();
    const cur = HX.cur; HX.cur = null;
    if (!ch.length) return;
    if (cur) { cur.also = (cur.also || []).concat(ch); return; }         // 관로와 함께 바뀐 것 (관 자르기 = 밸브실도)
    const now = performance.now(), el = document.activeElement, inp = !!el && el.tagName === 'INPUT', top = ED.undo[ED.undo.length - 1], l = HX.last;
    if (l && top === l.o && ch.length === 1 && top.also.length === 1 && top.also[0].k === ch[0].k && now - l.t < (inp && l.el === el ? 1200 : 200) && hxSame(top.also[0].after, ch[0].after)) { top.also[0].after = ch[0].after; l.t = now; return; }
    const o = { also: ch };
    ED.undo.push(o); hxTrim();
    ED.redo = []; HX.last = { o: o, t: now, el: el };
  }
  function hxHold(on) { HX.hold = Math.max(0, HX.hold + (on ? 1 : -1)); if (!HX.hold) hxFlush(); }   // 여러 단계로 나뉜 일 (SHP 불러오기) = 되돌리기 하나
  function hxBase() { hxFlush(); Object.keys(HX_K).forEach((k) => { HX.snap[k] = HX_K[k].get(); }); HX.pend.clear(); HX.on = true; }
  function pipesSwap(text) {                                             // 관로 전체 바꿈 (SHP 불러오기 되돌리기)
    window.RV_PIPES = JSON.parse(text) || { layers: [], lines: [], origin: { E: ORG[0], N: ORG[1] } };
    poSet(window.RV_PIPES); lines = buildLines(window.RV_PIPES); pipeGen++; obSet(window.RV_OBST); secUI(); cardHide();
  }
  function edUndo(redo) {
    if (ED.down || GD.rdrag >= 0 || PF.d) return;                        // 끄는 중 (3D · 종단 창)
    if (HX.hold) { toast('불러오는 중'); return; }
    hxFlush();
    const o = (redo ? ED.redo : ED.undo).pop();
    if (!o) { toast(redo ? '다시 할 것 없음' : '되돌릴 것 없음'); return; }
    (redo ? ED.undo : ED.redo).push(o);
    const pick = (r) => (redo ? r.after : r.before), also = o.also || [];
    HX.mute = true;
    try {
      if (o.pipes) { if (ED.on) { ED.sel = -1; ED.hi = -1; ED.hov = -1; } pipesSwap(pick(o.pipes)); pipesSaveSoon(); } else if (o.src != null) {
        const rs = o.multi || [o];                                       // 관 자르기 = 두 줄 한 번에
        rs.forEach((r) => { window.RV_PIPES.lines[r.src] = JSON.parse(pick(r)); ED.dirty.add(r.src); });
        ED.sel = o.src; ED.hi = -1; ED.hov = -1; ED.cutLast = null;
        if (PC.src >= 0 && rs.some((r) => r.src === PC.src)) cardHide();
        rs.forEach((r) => edPut(r.src));
        pipesSaveSoon();
      }
      also.forEach((r) => HX_K[r.k].put(pick(r)));
    } finally { HX.mute = false; HX.pend.clear(); HX.cur = null; HX.last = null; }
    Object.keys(HX_K).forEach((k) => { if (k !== 'ai' || also.some((r) => r.k === 'ai')) HX.snap[k] = HX_K[k].get(); });
    infoUpd(); redraw();
    const nm = (o.pipes ? ['관로 불러오기'] : o.src != null ? ['관로'] : also.map((r) => HX_NAME[r.k])).join(' · ');
    if (!ED.on || o.src == null) toast((redo ? '다시 함' : '되돌림') + ' · ' + nm);
  }
  function edKey(e) {
    const k = e.key || '', lk = k.toLowerCase(), mod = e.ctrlKey || e.metaKey;
    if (k === 'Escape') { if (ED.cut) cutSet(false); else edMode(false); return true; }
    if (k === 'Delete' || k === 'Backspace') { edDelete(); return true; }
    if (!mod && (k === 'PageUp' || k === 'PageDown' || (e.altKey && (k === 'ArrowUp' || k === 'ArrowDown')))) { zStep(k === 'PageUp' || k === 'ArrowUp' ? 0.1 : -0.1); return true; }   // 고른 점 높이 ± 0.1 m
    if (mod && (e.code === 'KeyZ' || lk === 'z')) { edUndo(e.shiftKey); return true; }
    if (mod && (e.code === 'KeyY' || lk === 'y')) { edUndo(true); return true; }
    return false;
  }
  function edUI() {
    setOn($('tgEdit'), ED.on);
    $('edChip').classList.toggle('show', ED.on);
    document.body.classList.toggle('edOn', ED.on);
    $('edShp').hidden = !HOST();
    $('edDrop').hidden = !!HOST() || !ED.dirty.size;
  }
  function edMode(on) {
    on = !!on;
    if (on && !lines.length) { toast('관로 없음'); return; }
    if (on) { if (WLK.on || WLK.arm) wkStop(); }
    if (on) shCancel();
    if (ED.down) edEnd(true);
    ED.on = on;
    ED.sel = -1; ED.hi = -1; ED.hov = -1; ED.down = null; ED.want = null;
    ED.cut = false; ED.cutLast = null; ZG.on = false; ZG.hov = 0; setOn($('edCut'), false);
    if (on && !S.pipes) setPipes(true);
    cv.classList.remove('point', 'move', 'zmove', 'cut');
    edUI();
    redraw();
  }
  function edReset() {
    if (ED.on) edMode(false);
    shCancel();
    clearTimeout(pipeSaveT);
    pipeSaveT = 0;
    ED.dirty.clear(); ED.orig.clear();                                  // 되돌리기 목록은 그대로 (관로를 새로 불러온 것도 한 칸 · JACK 1216)
    ED.origSig = pipesSig(window.RV_PIPES);
    ED.origEdited = !!(window.RV_PIPES && window.RV_PIPES.edited);
    edUI();
  }
  let pipeSaveT = 0, pipeSaving = Promise.resolve(null);
  const pipesText = () => 'window.RV_PIPES = ' + JSON.stringify(window.RV_PIPES) + ';\n';
  function pipesSig(Pp) {
    let h = 2166136261;
    const add = (s) => { for (let i = 0; i < s.length; i++) { h ^= s.charCodeAt(i); h = Math.imul(h, 16777619) >>> 0; } };
    const ls = Pp && Array.isArray(Pp.lines) ? Pp.lines : [];
    add(String(ls.length));
    ls.forEach((l) => { const p = l && Array.isArray(l.pts) ? l.pts : []; add('|' + p.length + JSON.stringify(p[0] || null) + JSON.stringify(p[p.length - 1] || null)); });
    return h.toString(16);
  }
  function pipesSaveSoon() {
    window.RV_PIPES.edited = true;
    if (HOST()) {
      clearTimeout(pipeSaveT);
      pipeSaveT = setTimeout(pipesFlush, 800);
    } else {
      const out = {};
      ED.dirty.forEach((i) => { out[i] = window.RV_PIPES.lines[i]; });
      try { localStorage.setItem(PIPE_KEY, JSON.stringify({ sig: ED.origSig, lines: out, layers: window.RV_PIPES.layers })); } catch (e) { toast('이 브라우저에 저장 못 함'); }
    }
    edUI();
  }
  function pipesFlush() {
    if (pipeSaveT) {
      clearTimeout(pipeSaveT);
      pipeSaveT = 0;
      pipeSaving = pipeSaving.then(() => hostCall('save_pipes', pipesText())).then((r) => {
        if (!r || r.ok === false) toast('관로 저장 안 됨');
        return r;
      }, () => { toast('관로 저장 안 됨'); return null; });
    }
    return pipeSaving;
  }
  function edDiscard() {
    const Pp = window.RV_PIPES;
    if (Pp && Array.isArray(Pp.lines)) {
      ED.orig.forEach((l, i) => { Pp.lines[i] = l; });
      if (ED.origEdited) Pp.edited = true; else delete Pp.edited;
    }
    ED.orig.clear(); ED.dirty.clear(); ED.undo = []; ED.redo = [];
    try { localStorage.removeItem(PIPE_KEY); } catch (e) { /* 없어도 됨 */ }
    ED.sel = -1; ED.hi = -1; ED.hov = -1;
    lines = buildLines(Pp);
    pipeGen++;
    edUI();
    redraw();
    toast('고친 것 버림');
  }
  // SHP 와 함께 나가는 다각형 (JACK 1215 «관로 · 밸브(평면 영역 + 모든 치수) · 임시점용 터파기 범위 · 영구점용 관 넓이 SHP 가 함께»): 실제 좌표 · 속성 = 화면 셈 그대로
  function shpExtra() {
    const r3 = (v) => (isNum(v) ? round(Number(v), 3) : null), ar = (q) => Math.abs(area2(q)) / 2, out = { valves: [], temp: [], perm: [] };
    const abs = (q) => q.map((p) => [round(p[0] + PO.E, 3), round(p[1] + PO.N, 3)]);
    vcSync();
    VC.geo.forEach((G, i) => {
      if (!G) return;
      const v = VC.list[i], rect = v.shape === 'rect';
      out.valves.push({ pts: abs(G.out), rec: { NAME: '밸브실 ' + (i + 1), KIND: !rect ? '원형' : v.kind === 'steel' ? '철재' : v.kind === 'cpanel' ? '복합패널' : '사각', PIPE: G.label, STD: G.std,
        E: r3(G.e + PO.E), N: r3(G.n + PO.N), W_M: r3(G.W), L_M: r3(G.Lo), WALL_M: r3(v.wall), HIN_M: r3(G.hin), TOP_T_M: r3(G.ts), BOT_T_M: r3(G.tbs), TOE_M: r3(G.toe), DEPTH_M: r3(G.H),
        EL_GL: r3(G.g), EL_TOP: r3(G.zt), EL_BOT: r3(G.zb), EL_EXC: r3(G.zx), EL_PIPE: r3(G.zc), OFFSET_M: r3(G.off),
        EXC_W_M: r3(2 * G.a0), EXC_L_M: r3(2 * G.b0), EXT_W_M: r3(2 * G.a1), EXT_L_M: r3(2 * G.b1), EXC_H_M: r3(G.Hx), SLOPE: r3(G.nn), SHORING: v.shore ? { panel: '조립식간이흙막이', hpile: '토류벽흙막이', sheet: '시트파일' }[v.shore] || '' : '',
        CUT_M3: r3(G.cut), FILL_M3: r3(G.fill), CONC_M3: r3(G.conc), LEAN_M3: r3(G.lean), AREA_M2: r3(ar(G.out)) } });
      out.temp.push({ pts: abs(G.top), rec: { TYPE: '밸브실 굴착', NAME: '밸브실 ' + (i + 1), PIPE: G.label, DIA_MM: null, AREA_M2: r3(ar(G.top)) } });
    });
    for (const T of trSecGet()) {                                        // 관로 터파기 윗변 (조각마다 · 왼쪽 앞으로 → 오른쪽 거꾸로)
      const Lf = [], Rt = [];
      for (let j = 0; j < T.m; j++) { Lf.push([T.E[j] + T.LX[j] * T.WV[j], T.N[j] + T.LY[j] * T.WV[j]]); Rt.push([T.E[j] - T.LX[j] * T.WV[j], T.N[j] - T.LY[j] * T.WV[j]]); }
      const pg = Lf.concat(Rt.reverse()), L0 = T.c.nd[0];
      if (ar(pg) > 1e-4) out.temp.push({ pts: abs(pg), rec: { TYPE: '관로 터파기', NAME: (L0 && L0.label) || '', PIPE: (L0 && L0.label) || '', DIA_MM: Math.round(T.D * 1000), AREA_M2: r3(ar(pg)) } });
    }
    rvFeet().forEach((f) => { if (f.P && f.P.length >= 3) out.temp.push({ pts: abs(f.P), rec: { TYPE: '추진 수직구', NAME: '', PIPE: '', DIA_MM: null, AREA_M2: r3(ar(f.P)) } }); });
    for (const L of lines) {                                             // 영구점용 = 관 바깥지름 띠 (화면 그림과 같은 다각형)
      const pg = bandPoly(L.pts, L.bi, L.dia / 2, permJoins().get(L));
      if (pg && ar(pg) > 1e-6) out.perm.push({ pts: pg.map((p) => [round(p[0] + ORG[0], 3), round(p[1] + ORG[1], 3)]), rec: { NAME: L.label || '', DIA_MM: Math.round(L.dia * 1000), WIDTH_M: r3(L.dia), LEN_M: r3(L.len), AREA_M2: r3(ar(pg)) } });
    }
    return out;
  }
  function edShp() {
    if (!HOST() || ED.shpBusy) return;
    const bs = [$('edShp'), $('pmShpOut'), $('bShpOut')];
    const busy = (on) => { ED.shpBusy = on; bs.forEach((b) => { b.disabled = on; }); };
    busy(true);
    let extra = null;
    try { extra = shpExtra(); } catch (e) { extra = null; }
    pipesFlush().then(() => hostCall('export_pipes_shp', extra)).then((r) => {
      busy(false);
      if (!r) return;
      const p = String(r.path || '');
      if (r.ok) toast('SHP 저장 · ' + p + (Array.isArray(r.more) && r.more.length ? ' · + ' + r.more.map((q) => String(q[0]).replace(/^.*_/, '').replace('.shp', '') + ' ' + q[1]).join(' · ') : ''), () => hostCall('copy_text', p).then(() => toast('복사됨'), () => copyText(p)));
      else toast(String(r.msg || 'SHP 못 씀'));
    }, (e) => { busy(false); toast(errText(e)); });
  }
  $('tgEdit').addEventListener('click', () => edMode(!ED.on));
  $('edEnd').addEventListener('click', () => edMode(false));
  $('edCut').addEventListener('click', () => cutSet(!ED.cut));
  $('edZ0').addEventListener('click', zReset);
  $('edShp').addEventListener('click', edShp);
  $('pmShpOut').addEventListener('click', edShp);
  $('bShpOut').addEventListener('click', edShp);
  $('edDrop').addEventListener('click', () => toast('고친 관로 모두 버리기', edDiscard, '버리기'));
  const homeCal = beforeHome;
  beforeHome = () => Promise.all([homeCal(), pipesFlush()]);
  window.addEventListener('pagehide', () => { if (pipeSaveT) pipesFlush(); });
  window.addEventListener('pywebviewready', edUI);
  ED.origSig = pipesSig(window.RV_PIPES);
  ED.origEdited = !!(window.RV_PIPES && window.RV_PIPES.edited);
  (function restore() {
    const st = lsGet(PIPE_KEY);
    if (!st || HOST() || st.sig !== ED.origSig || !st.lines || typeof st.lines !== 'object') return;
    if (!window.RV_PIPES && Object.keys(st.lines).length) { window.RV_PIPES = { layers: [], lines: [], origin: { E: ORG[0], N: ORG[1] } }; poSet(window.RV_PIPES); }  // 관로 없던 프로젝트에 그린 새 관
    const Pp = window.RV_PIPES;
    if (!Pp || !Array.isArray(Pp.lines)) return;
    let n = 0;
    Object.keys(st.lines).map(Number).sort((a, b) => a - b).forEach((i) => {
      const l = st.lines[i];
      if (i === Pp.lines.length && l && Array.isArray(l.pts)) Pp.lines.push({ pts: [] });   // 이 브라우저에서 그린 새 관 (오른쪽 메뉴) = 끝에 자리 만들고
      if (!Number.isInteger(i) || i < 0 || i >= Pp.lines.length || !l || !Array.isArray(l.pts)) return;
      ED.orig.set(i, Pp.lines[i]);
      Pp.lines[i] = l;
      ED.dirty.add(i);
      n++;
    });
    if (!n) return;
    if (Array.isArray(st.layers) && st.layers.length > (Array.isArray(Pp.layers) ? Pp.layers.length : 0)) Pp.layers = st.layers;   // 새 관 층
    Pp.edited = true;
    lines = buildLines(Pp);
    toast('고친 관로 불러옴', edDiscard, '버리기');
  })();
  edUI();

  // ---------------------------------------------------------------- 가시설 (흙막이 · 관 위 두 점 = 구간 · RV_PIPES.lines[i].shore · 360 과 같음)
  const shBox = $('shBox'), shChip = $('shChip');
  function shOpen(on) { catSet('shore', on); }                         // 가시설 카테고리 펴기 · 접기 (머리줄 tgShore · 몸 shBox)
  CAT.shore.hook = (on) => { if (!on && !(SH.arm && SH.arm.indexOf('r:') === 0)) shCancel(); SH.sig = ''; shUI(); };
  function shArm(t) {
    if (SHORE_T.indexOf(t) < 0) return;
    if (!lines.length) { toast('관로 없음'); return; }
    if (WLK.on || WLK.arm) wkStop();
    if (ED.on) edMode(false);
    if (!S.pipes) setPipes(true);
    SH.arm = t; SH.a = null;
    cardHide(); shUI(); redraw();
  }
  function shCancel() {
    if (!SH.arm && !SH.a) return;
    SH.arm = null; SH.a = null;
    cv.classList.remove('point');
    shUI(); redraw();
  }
  function shTap(view, x, y) {
    const src = S.pipes ? lineAt(view, x, y) : -1, L = src >= 0 ? lines.find((q) => q.src === src) : null, pk = L && pickOf(view, L, x, y);
    if (!pk) { toast('관 위 누르기'); return; }
    const s = round(L.cum[pk.k] + (L.cum[pk.k + 1] - L.cum[pk.k]) * pk.t, 2), p = pickPoint(L, pk);
    if (!SH.a) { SH.a = { src: src, s: s, e: p[0], n: p[1], g: p[3] }; shUI(); redraw(); return; }
    if (src !== SH.a.src) { toast('같은 관 누르기'); return; }
    if (Math.abs(s - SH.a.s) < 0.1) { toast('너무 짧음'); return; }
    const a = Math.min(s, SH.a.s), b = Math.max(s, SH.a.s), t = SH.arm, s0 = SH.a.s;
    SH.arm = null; SH.a = null;
    cv.classList.remove('point');
    if (t.indexOf('r:') === 0) { rvAdd(src, s0, s, t.slice(2)); shUI(); return; }   // 하천 추진 · 횡단 (시점 = 처음 누른 점)
    shEdit(src, (list) => {
      const out = [];
      for (const q of list) {
        if (!(q.b > a && q.a < b)) { out.push(q); continue; }
        if (q.a < a) out.push(Object.assign({}, q, { b: a }));         // 잘린 앞뒤 = 세부 값 그대로
        if (q.b > b) out.push(Object.assign({}, q, { a: b }));
      }
      return out.concat([{ a: a, b: b, t: t }]);
    });
    toast(SHORE_NAME[t] + ' · ' + (b - a).toFixed(2) + ' m');
  }
  function shEdit(src, f) {
    const raw = window.RV_PIPES && Array.isArray(window.RV_PIPES.lines) ? window.RV_PIPES.lines[src] : null;
    if (!raw) return;
    const before = JSON.stringify(raw);
    const next = f((Array.isArray(raw.shore) ? raw.shore : []).map((q) => Object.assign({}, q)))
      .filter((q) => q && isNum(q.a) && isNum(q.b) && SHORE_T.indexOf(q.t) >= 0)
      .map((q) => Object.assign({ a: round(Math.min(+q.a, +q.b), 2), b: round(Math.max(+q.a, +q.b), 2), t: q.t }, shoreOpt(q)))
      .filter((q) => q.b - q.a >= 0.01).sort((p, q) => p.a - q.a);
    if (next.length) raw.shore = next; else delete raw.shore;
    const after = JSON.stringify(raw);
    if (after === before) return;
    edPut(src);
    edCommit(src, before, after);
    shUI();
  }
  // 가시설 줄 세부 (줄 안에 펼침 · 값 바꾸면 (입력 끝 = Enter · 칸 나감) 바로 터파기 · 3D · 수량 · 단면)
  function shDetail(L, q) {
    const box = document.createElement('div');
    box.className = 'shSet';
    box.style.cssText = 'flex:1 0 100%;display:flex;flex-wrap:wrap;gap:2px 12px;padding:6px 2px 2px';
    const wd = Math.round((L.dia + 2 * TR.margin) * 100) / 100;
    const num = (key, name, val, step, lo, hi, title, ph) => {
      const lab = document.createElement('label');
      lab.className = 'numbox'; lab.title = title;
      lab.appendChild(document.createTextNode(name));
      const inp = document.createElement('input');
      inp.type = 'number'; inp.step = String(step); inp.min = String(lo); inp.max = String(hi); inp.inputMode = 'decimal';
      inp.id = 'sh_' + key; inp.style.width = '68px';
      inp.value = val == null ? '' : String(Math.round(val * 100) / 100);
      if (ph != null) inp.placeholder = String(ph);
      inp.addEventListener('change', () => shSetVal(L, q, key, inp.value));
      lab.append(inp, document.createTextNode('m'));
      return lab;
    };
    box.append(num('a', '시점', q.a, 0.1, 0, L.len, '관 처음부터 측점'), num('b', '종점', q.b, 0.1, 0, L.len, '관 처음부터 측점'),
      num('w', '폭', q.w != null ? q.w : wd, 0.05, SHORE_LIM.w[0], SHORE_LIM.w[1], q.w != null ? '흙막이 안쪽 폭 · 직접 입력' : '흙막이 안쪽 폭 = 관경 + 단면 여유폭 × 2 · 고치려면 줄의 «폭» 체크'));
    { const w = box.querySelector('#sh_w'); w.disabled = q.w == null; w.parentNode.classList.toggle('auto', q.w == null); }
    if (q.t !== 'panel') box.appendChild(num('emb', '근입', shEmb(q), 0.1, SHORE_LIM.emb[0], SHORE_LIM.emb[1], '터파기 바닥 아래 땅속 길이'));
    if (q.t === 'hpile') box.appendChild(num('pitch', 'H-파일 간격', q.pitch || SHORE_PITCH, 0.1, SHORE_LIM.pitch[0], SHORE_LIM.pitch[1], 'H-파일 가운데 사이'));
    return box;
  }
  // 세부 값 → 기록 (폭 · 근입 · 간격 = 비우면 기본 · 시점 · 종점 = 관 안 · 이웃 가시설과 안 겹치게 · 0.1 m 이상)
  function shSetVal(L, q, key, v) {
    shEdit(L.src, (list) => {
      const r = list[q.i];
      if (!r) return list;
      if (key === 'w' || key === 'emb' || key === 'pitch') {
        if (v === '' || !isNum(v)) delete r[key]; else r[key] = clamp(+v, SHORE_LIM[key][0], SHORE_LIM[key][1]);
      } else if (isNum(v)) {
        const others = list.filter((o, j) => j !== q.i && o && isNum(o.a) && isNum(o.b));
        if (key === 'a') {
          const lo = Math.max(0, ...others.filter((o) => Math.max(o.a, o.b) <= q.a + 1e-6).map((o) => Math.max(o.a, o.b)));
          r.a = clamp(+v, lo, r.b - 0.1);
        } else {
          const hi = Math.min(L.len, ...others.filter((o) => Math.min(o.a, o.b) >= q.b - 1e-6).map((o) => Math.min(o.a, o.b)));
          r.b = clamp(+v, r.a + 0.1, hi);
        }
      }
      return list;
    });
    SH.sig = ''; shUI();
  }
  function lineAtS(L, s) {
    const C = L.cum;
    let k = 0;
    while (k + 2 < C.length && C[k + 1] < s) k++;
    const l = C[k + 1] - C[k];
    return { k: k, t: l > 0 ? clamp((s - C[k]) / l, 0, 1) : 0 };
  }
  function shGo(L, q) { const p = pickPoint(L, lineAtS(L, (q.a + q.b) / 2)); goTo(p[0], p[1], p[3]); }
  function shUI() {
    const arm = SH.arm;
    shChip.classList.toggle('show', !!arm);
    document.body.classList.toggle('shOn', !!arm);
    if (arm) {
      const rk = arm.indexOf('r:') === 0 ? arm.slice(2) : '';
      $('shTip').textContent = rk === 'jack' ? (SH.a ? '종점 (도달구)' : '시점 (발진구)') : rk ? (SH.a ? '종점' : '시점') : SH.a ? '끝점' : '시작점';
      $('shName').textContent = rk ? RV.NAME[rk] : SHORE_NAME[arm];
    }
    shChip.dataset.a = SH.a ? String(SH.a.s) : '';
    document.querySelectorAll('#shTypes button').forEach((b) => setOn(b, b.dataset.t === arm));
    if (shBox.hidden) return;
    const rows = [];
    for (const L of lines) for (const q of L.shore) rows.push([L, q]);
    const sig = rows.map(([L, q]) => [L.src, q.i, q.a, q.b, q.t, q.w, q.emb, q.pitch].join(':')).join('|') + '|' + SH.open + '|' + TR.margin;
    if (sig === SH.sig) return;
    SH.sig = sig;
    const box = $('shList');
    box.textContent = '';
    for (const [L, q] of rows) {
      const row = document.createElement('div');
      row.className = 'shRow';
      row.style.setProperty('--c', SHORE_COL[q.t]);
      Object.assign(row.dataset, { src: L.src, i: q.i, a: q.a, b: q.b, t: q.t });
      const sel = document.createElement('select');
      sel.title = '종류'; sel.setAttribute('aria-label', '가시설 종류');
      SHORE_T.forEach((t) => { const o = document.createElement('option'); o.value = t; o.textContent = SHORE_NAME[t]; sel.appendChild(o); });
      sel.value = q.t;
      sel.addEventListener('change', () => shEdit(L.src, (list) => list.map((r, j) => (j === q.i ? Object.assign(r, { t: sel.value }) : r))));
      const go = document.createElement('button');
      go.type = 'button'; go.className = 'shGo'; go.title = '그쪽 보기';
      go.textContent = (L.label || dTxt(L.dia)) + ' · ' + (q.b - q.a).toFixed(2) + ' m';
      const oid = L.src + ':' + q.i, opened = SH.open === oid;
      go.textContent += opened ? '  ▴' : '  ▾';
      go.title = '그쪽 보기 · 세부 (시점 · 종점 · 폭 · 근입)';
      go.addEventListener('click', () => { SH.open = opened ? '' : oid; shGo(L, q); shUI(); });
      const del = document.createElement('button');
      del.type = 'button'; del.className = 'shDel'; del.title = '지우기'; del.setAttribute('aria-label', '가시설 지우기'); del.textContent = '×';
      del.addEventListener('click', () => shEdit(L.src, (list) => list.filter((r, j) => j !== q.i)));
      // 폭: 체크 끔 = 관경 + 단면 여유폭 × 2 (단면을 바꾸면 같이 바뀜) · 켬 = 이 가시설만 직접 (JACK 1216)
      const wa = Math.round((L.dia + 2 * TR.margin) * 100) / 100, wl = document.createElement('label'), wc = document.createElement('input');
      wl.className = 'shW'; wl.title = q.w != null ? '폭 ' + q.w.toFixed(2) + ' m · 직접 입력 (끄면 자동)' : '폭 ' + wa.toFixed(2) + ' m · 자동 (켜면 직접 입력)';
      wc.type = 'checkbox'; wc.checked = q.w != null; wc.setAttribute('aria-label', '폭 직접 입력');
      wc.addEventListener('change', () => {
        const on = wc.checked;
        SH.open = oid;
        shSetVal(L, q, 'w', on ? String(clamp(wa, SHORE_LIM.w[0], SHORE_LIM.w[1])) : '');
        const b = on ? $('sh_w') : null; if (b) { b.focus(); b.select(); }
      });
      wl.append(wc, document.createTextNode('폭'));
      row.append(sel, go, wl, del);
      if (opened) { row.classList.add('sel'); Object.assign(row.style, { flexWrap: 'wrap', height: 'auto', minHeight: '28px', padding: '6px 4px 6px 10px', rowGap: '6px' }); row.appendChild(shDetail(L, q)); }
      box.appendChild(row);
    }
  }
  document.querySelectorAll('#shTypes button').forEach((b) => b.addEventListener('click', () => (SH.arm === b.dataset.t ? shCancel() : shArm(b.dataset.t))));
  $('shCancel').addEventListener('click', shCancel);

  // ---------------------------------------------------------------- 하천 추진 · 횡단 (JACK 1126 · 셈 = viewer/river.js · RV_PIPES.lines[i].river · 360 화면도 같은 셈)
  // 찍기 = 가시설과 같은 길 (SH.arm = 'r:jack' · 'r:open' · 시점 노란 고리 · Esc) · 시점 = 처음 누른 점 (추진 = 발진구)
  // 목록 줄 누르기 = 그 구간 고름 → 설정 칸 (값 바꾸면 3D · 수량 · 종단 바로) · 새 구간 = 그 종류에 마지막으로 쓴 값 (이 PC 기억)
  // 땅 = dem.js (맨땅 DTM) → 없으면 3D 모델 면 (위에서 본 높이 지도) → 없으면 파일 땅 높이
  const RV_DEF_KEY = 'rv_river:def';
  const RV_COL = { jack: '#22d3ee', open: '#60a5fa' };
  const RV_SHAPE = { rect: '사각', circ: '원형' }, RV_DAM = { bag: '톤마대', sheet: '시트파일' };
  const RVS = { cur: null, sig: '', setK: '', setV: '', dlgSig: '' };
  const rvMemo = new WeakMap();
  const rvName = (q) => (q.k === 'jack' ? '추진 · ' + RV_SHAPE[q.shape] + (q.shape === 'rect' && q.wall === 'sheet' ? ' 시트파일' : '') : '횡단 · ' + RV_DAM[q.dam]);
  function rvGround(e, n) {
    const z = demP(e, n);
    if (Number.isFinite(z)) return z;
    if (HM.z) { const m = hmMax(e + TX, n + TY, 0.4); if (Number.isFinite(m)) return m - TZ; }
    return groundAt(e, n);
  }
  function rvPlans(L) {
    if (!RV || !L.river || !L.river.length) return [];
    const key = DEM ? 'd' : 'h' + HM.ver, m = rvMemo.get(L);
    if (m && m.key === key) return m.p;
    const xy = [];
    for (let k = 0; k < L.pts.length; k += 3) xy.push([L.pts[k], L.pts[k + 1]]);
    const P = RV.path(xy);
    const p = L.river.map((q) => { const pl = RV.plan(q, P, rvGround, L.dia); if (pl) pl.i = q.i; return pl; }).filter((x) => x);
    rvMemo.set(L, { key: key, p: p });
    return p;
  }
  function rvAny() { return !!RV && lines.some((L) => L.river && L.river.length); }
  function rvPipeZ(L) { return rvPlans(L).filter((p) => Number.isFinite(p.zc)).map((p) => ({ a: p.a, b: p.b, zc: p.zc })); }
  // 측점 s 의 하천 계획 (터파기 · 수량): 추진 = 두 수직구 바깥 벽 사이 (river.js ta · tb · 수직구 안에 터파기 없음 · JACK 1127) · 횡단 = 구간 a ~ b
  // 추진 수직구 바닥 자리 (river.js foot · 관로 좌표 · 터파기 영역 = 임시점용 그림 · AI 영역) → [{src, P: [[e, n], …]}]
  function rvFeet() {
    const out = [];
    if (!RV) return out;
    for (const L of lines) if (L.river && L.river.length) for (const pl of rvPlans(L)) if (pl.k === 'jack' && pl.foot) for (const f of pl.foot) out.push({ src: L.src, P: f.poly });
    return out;
  }
  function rvTa(p) { return Number.isFinite(p.ta) ? p.ta : p.a; }
  function rvTb(p) { return Number.isFinite(p.tb) ? p.tb : p.b; }
  function rvAt(rp, s) { return rp.find((p) => p.k === 'jack' && s > rvTa(p) && s < rvTb(p)) || rp.find((p) => s > p.a && s < p.b) || null; }
  // 관 줄 → [x, y, z, 측점] (하천 구간 안 = 그 깊이 · 구간 끝 = 같은 자리에서 수직으로 꺾임)
  function rvPath(L, secs, zf) {
    const P = L.pts, C = L.cum, cnt = P.length / 3, out = [];
    const inSec = (s) => secs.find((q) => s > q.a && s < q.b);
    for (let k = 0; k + 1 < cnt; k++) {
      const s0 = C[k], l = C[k + 1] - s0, za = zf(L, k), zb = zf(L, k + 1), ts = [0, 1];
      if (l > 1e-9) for (const q of secs) for (const s of [q.a, q.b]) if (s > s0 + 1e-6 && s < s0 + l - 1e-6) ts.push((s - s0) / l);
      ts.sort((x, y) => x - y);
      for (const t of ts) {
        if (k > 0 && t === 0) continue;
        const s = s0 + l * t, x = P[k * 3] + (P[k * 3 + 3] - P[k * 3]) * t, y = P[k * 3 + 1] + (P[k * 3 + 4] - P[k * 3 + 1]) * t, zn = za + (zb - za) * t;
        const before = inSec(s - 1e-3), after = inSec(s + 1e-3), z0 = before ? before.zc : zn, z1 = after ? after.zc : zn;
        out.push([x, y, z0, s]);
        if (Math.abs(z1 - z0) > 1e-6) out.push([x, y, z1, s]);
      }
    }
    return out;
  }
  function rvDefs() { const v = lsGet(RV_DEF_KEY); return v && typeof v === 'object' ? v : {}; }
  const rvSame = (q, c) => !!q && Math.abs(q.a - c.a) < 1e-6 && Math.abs(q.b - c.b) < 1e-6;
  function rvCur() {
    const c = RVS.cur;
    if (!c) return null;
    const L = lines.find((x) => x.src === c.src), q = L && L.river.find((r) => rvSame(r, c));
    return q ? { L: L, q: q } : null;
  }
  function rvCurPlan() { const c = rvCur(); return c ? rvPlans(c.L).find((p) => p.i === c.q.i) || null : null; }
  function rvEdit(src, f) {
    const raw = window.RV_PIPES && Array.isArray(window.RV_PIPES.lines) ? window.RV_PIPES.lines[src] : null;
    if (!raw || !RV) return;
    const before = JSON.stringify(raw);
    const next = f((Array.isArray(raw.river) ? raw.river : []).map((q) => Object.assign({}, q))).map((q) => RV.clean(q)).filter((q) => q).sort((p, q) => p.a - q.a);
    if (next.length) raw.river = next; else delete raw.river;
    const after = JSON.stringify(raw);
    if (after === before) return;
    edPut(src);
    edCommit(src, before, after);
    RVS.sig = '';
  }
  function rvArm(k) {
    if (!RV || RV.KINDS.indexOf(k) < 0) return;
    if (!lines.length) { toast('관로 없음'); return; }
    if (ED.on) edMode(false);
    if (!S.pipes) setPipes(true);
    SH.arm = 'r:' + k; SH.a = null;
    cardHide(); shUI(); rvUI(); redraw();
  }
  function rvAdd(src, s0, s1, k) {
    const L = lines.find((x) => x.src === src);
    const q = L && RV.fresh(k, Math.min(s0, s1), Math.min(Math.max(s0, s1), L.len), rvDefs()[k]);
    if (!q) { toast('너무 짧음'); return; }
    if (k === 'jack') q.rev = s0 > s1;                                  // 시점 (처음 누른 점) = 발진구
    rvEdit(src, (list) => list.filter((r) => !(Math.max(+r.a, +r.b) > q.a && Math.min(+r.a, +r.b) < q.b)).concat([q]));   // 겹친 옛 구간은 뺌
    RVS.cur = { src: src, a: q.a, b: q.b };
    if (!catIs('river')) catSet('river', true);
    rvUI();
    const pl = rvCurPlan();
    toast(RV.NAME[k] + ' · ' + (q.b - q.a).toFixed(2) + ' m' + (pl && !pl.ok ? ' · ' + pl.msg : ''));
  }
  function rvSet(patch) {
    const c = rvCur();
    if (!c) return;
    rvEdit(c.L.src, (list) => list.map((r) => (rvSame(RV.clean(r, c.L.len), c.q) ? Object.assign(r, patch) : r)));
    const n = rvCur();
    if (n) {                                                             // 이 종류 새 구간 기본값 = 지금 값
      const d = rvDefs(), keep = Object.assign({}, n.q);
      ['a', 'b', 'i', 'k', 'rev'].forEach((x) => { delete keep[x]; });
      d[n.q.k] = keep;
      lsSet(RV_DEF_KEY, d);
    }
    rvUI();
  }
  function rvDel(L, q) {
    rvEdit(L.src, (list) => list.filter((r) => !rvSame(RV.clean(r, L.len), q)));
    if (RVS.cur && RVS.cur.src === L.src && rvSame(q, RVS.cur)) RVS.cur = null;
    rvUI();
  }
  function rvGo(L, q) {
    const p = pickPoint(L, lineAtS(L, (q.a + q.b) / 2));
    goTo(p[0], p[1], p[3]);
    V.d = clamp((q.b - q.a) * 1.4, 25, 300);
    redraw();
  }
  function rvFrom(L, pk, k) {
    catOpen('river');
    rvArm(k);
    const s = round(L.cum[pk.k] + (L.cum[pk.k + 1] - L.cum[pk.k]) * pk.t, 2), p = pickPoint(L, pk);
    SH.a = { src: L.src, s: s, e: p[0], n: p[1], g: p[3] };
    shUI(); redraw();
  }
  // 설정 칸 (고른 구간) = [열쇠, 이름, 단계, 단위, 설명] · 사각 = 폭 × 길이 두 칸
  const RV_F = {
    jack: [['cover', '토피', 0.1, 'm', '하상 (구간 가장 낮은 땅) → 관 윗면 · 관은 수평'], ['base', '기초 여유', 0.1, 'm', '관 바닥 → 수직구 바닥'],
      ['cas', '케이싱 Ø', 0.05, 'm', '강관 케이싱 바깥지름 · 0 = 관 바깥지름 + 0.2 m']],
    rect: [[['lw', 'll'], '발진', 0.5, 'm', '발진구 내공 폭 × 길이 (길이 = 관 방향)'], [['aw', 'al'], '도달', 0.5, 'm', '도달구 내공 폭 × 길이 (길이 = 관 방향)']],
    circ: [['ld', '발진 Ø', 0.5, 'm', '발진구 안지름 (라이너 플레이트)'], ['ad', '도달 Ø', 0.5, 'm', '도달구 안지름 (라이너 플레이트)']],
    open: [['cover', '토피', 0.1, 'm', '하상 (구간 가장 낮은 땅) → 관 윗면 · 관은 수평'], ['h', '높이', 0.1, 'm', '가물막이 천단 = 구간 가장 낮은 땅 + 높이 (수평)'],
      ['w', '간격', 0.5, 'm', '관 → 가물막이 둑 (양쪽 · 물 흐름은 관에 직각)']],
    sheet: [['emb', '근입', 0.5, 'm', '시트파일 땅속 길이']],
  };
  const RV_IN = {};
  function rvChips(lab, items, title) {
    const row = document.createElement('div');
    row.className = 'lrow';
    const k = document.createElement('span'); k.className = 'lk'; k.textContent = lab;
    const ch = document.createElement('div'); ch.className = 'chips';
    items.forEach(([id, t, fn, tt]) => {
      const b = document.createElement('button');
      b.type = 'button'; b.className = 'tg'; b.id = id; b.textContent = t; b.title = tt || title || t;
      b.addEventListener('click', fn);
      ch.appendChild(b);
    });
    row.append(k, ch);
    return row;
  }
  function rvNum(spec) {
    const [key, name, step, unit, title] = spec, keys = Array.isArray(key) ? key : [key];
    const lab = document.createElement('label');
    lab.className = 'numbox'; lab.title = title;
    lab.appendChild(document.createTextNode(name));
    keys.forEach((k, i) => {
      if (i) { const x = document.createElement('span'); x.className = 'xx'; x.textContent = '×'; lab.appendChild(x); }
      const inp = document.createElement('input');
      inp.type = 'number'; inp.step = String(step); inp.id = 'rv_' + k; inp.inputMode = 'decimal';
      inp.min = String(RV.LIM[k][0]); inp.max = String(RV.LIM[k][1]);
      inp.addEventListener('input', () => { if (isNum(inp.value)) rvSet({ [k]: Number(inp.value) }); });
      inp.addEventListener('change', () => { RVS.setV = ''; rvUI(); });
      RV_IN[k] = inp;
      lab.appendChild(inp);
    });
    lab.appendChild(document.createTextNode(unit));
    return lab;
  }
  function rvSetUI(cur) {
    const box = $('rvSet');
    if (!cur) { box.hidden = true; RVS.setK = ''; return; }
    const q = cur.q, sk = [cur.L.src, q.a, q.b, q.k, q.shape, q.dam].join(':');
    box.hidden = false;
    if (RVS.setK !== sk) {
      RVS.setK = sk; RVS.setV = '';
      box.textContent = '';
      Object.keys(RV_IN).forEach((k) => { delete RV_IN[k]; });
      if (q.k === 'jack') {
        box.appendChild(rvChips('수직구', [['rvRect', '사각', () => rvSet({ shape: 'rect' }), '사각 = 토류벽 또는 시트파일'], ['rvCirc', '원형', () => rvSet({ shape: 'circ' }), '원형 = 라이너 플레이트'],
          ['rvRev', '발진 ⇄', () => { const c = rvCur(); if (c) rvSet({ rev: !c.q.rev }); }, '발진구 · 도달구 바꾸기']]));
        // 사각 흙막이 고르기 (JACK 1127 «시트파일도 선택») · 원형 = 라이너 플레이트뿐 → 칸 없음
        if (q.shape === 'rect') box.appendChild(rvChips('흙막이', [['rvHp', '토류벽', () => rvSet({ wall: 'hpile' }), '토류벽 = H-파일 + 토류판'], ['rvSp', '시트파일', () => rvSet({ wall: 'sheet' }), '시트파일 · 근입 ' + RV.SP_EMB + ' m']]));
        RV_F.jack.concat(RV_F[q.shape]).forEach((f) => box.appendChild(rvNum(f)));
      } else {
        box.appendChild(rvChips('가물막이', [['rvBag', '톤마대', () => rvSet({ dam: 'bag' })], ['rvSheet', '시트파일', () => rvSet({ dam: 'sheet' })]]));
        box.appendChild(rvChips('단계', [['rvSt1', '1단계', () => rvSet({ st: 1 }), '1단계 = 시점 둑 → 가운데 (반폭)'], ['rvSt2', '2단계', () => rvSet({ st: 2 }), '2단계 = 가운데 → 종점 둑 (반폭)']]));
        RV_F.open.concat(q.dam === 'sheet' ? RV_F.sheet : []).forEach((f) => box.appendChild(rvNum(f)));
      }
    }
    const pl = rvCurPlan(), vs = JSON.stringify(q) + '|' + (pl ? pl.cas : '');
    if (RVS.setV === vs) return;
    RVS.setV = vs;
    Object.keys(RV_IN).forEach((k) => {
      const inp = RV_IN[k];
      if (document.activeElement === inp) return;
      inp.value = String(round(k === 'cas' && pl && pl.cas ? pl.cas : q[k], 3));
    });
    const on = (id, v) => { const b = $(id); if (b) setOn(b, v); };
    on('rvRect', q.shape === 'rect'); on('rvCirc', q.shape === 'circ'); on('rvHp', q.wall !== 'sheet'); on('rvSp', q.wall === 'sheet'); on('rvBag', q.dam === 'bag'); on('rvSheet', q.dam === 'sheet'); on('rvSt1', q.st === 1); on('rvSt2', q.st === 2);
    const rv = $('rvRev');
    if (rv) rv.title = '발진구 · 도달구 바꾸기 (지금 발진 = ' + (q.rev ? '종점' : '시점') + ')';
  }
  function rvUI() {
    if (!RV) return;
    const arm = SH.arm && SH.arm.indexOf('r:') === 0 ? SH.arm.slice(2) : '';
    document.querySelectorAll('#rvKinds [data-k]').forEach((b) => setOn(b, b.dataset.k === arm));
    const rows = [];
    for (const L of lines) for (const q of L.river) rows.push([L, q]);
    const tg = $('rvTag'), tt = rows.length ? String(rows.length) : '';
    if (tg.textContent !== tt) tg.textContent = tt;
    if (RVS.cur && !rvCur()) RVS.cur = null;
    const cur = rvCur();
    const sig = rows.map(([L, q]) => [L.src, q.a, q.b, q.k, q.shape, q.wall, q.dam].join(':')).join('|') + '#' + (cur ? [cur.L.src, cur.q.a, cur.q.b].join(':') : '');
    if (sig !== RVS.sig) {
      RVS.sig = sig;
      const box = $('rvList');
      box.textContent = '';
      for (const [L, q] of rows) {
        const row = document.createElement('div');
        row.className = 'shRow' + (cur && cur.q === q ? ' sel' : '');
        row.style.setProperty('--c', RV_COL[q.k]);
        Object.assign(row.dataset, { src: L.src, a: q.a, b: q.b, k: q.k });
        const go = document.createElement('button');
        go.type = 'button'; go.className = 'shGo'; go.title = '고르기 · 그쪽 보기';
        go.textContent = (L.label || dTxt(L.dia)) + ' · ' + rvName(q) + ' · ' + (q.b - q.a).toFixed(2) + ' m';
        go.addEventListener('click', () => { RVS.cur = { src: L.src, a: q.a, b: q.b }; rvUI(); rvGo(L, q); });
        const del = document.createElement('button');
        del.type = 'button'; del.className = 'shDel'; del.title = '지우기'; del.setAttribute('aria-label', '하천 구간 지우기'); del.textContent = '×';
        del.addEventListener('click', () => rvDel(L, q));
        row.append(go, del);
        box.appendChild(row);
      }
    }
    rvSetUI(cur);
    if (!$('rvDlg').hidden) rvDlgDraw();
  }
  function rvShow(on) {
    if (on && !rvCur()) { const L = lines.find((x) => x.river && x.river.length); if (L) RVS.cur = { src: L.src, a: L.river[0].a, b: L.river[0].b }; }
    if (on && !rvCur()) { toast('하천 구간 없음 · 추진 · 횡단 → 관 위 두 점'); on = false; }
    $('rvDlg').hidden = !on;
    setOn($('rvSec'), on);
    if (on) { if (!secDlg.hidden) secShow(false); RVS.dlgSig = ''; rvUI(); }
  }
  function rvDlgDraw() {
    const c = rvCur(), pl = rvCurPlan();
    if (!c || !pl) { rvShow(false); return; }
    const sig = [pipeGen, selGen, HM.ver, c.L.src, c.q.a, c.q.b].join('|');
    if (sig === RVS.dlgSig) return;
    RVS.dlgSig = sig;
    const g = RV.svg(pl, { W: 380, col: c.L.color }), svg = $('rvSvg');
    svg.setAttribute('viewBox', '0 0 ' + g.w + ' ' + g.h);
    svg.innerHTML = g.body;
    $('rvDTag').textContent = rvName(c.q) + ' · ' + (c.q.b - c.q.a).toFixed(2) + ' m';
    const box = $('rvRows');
    box.textContent = '';
    for (const [k, v] of RV.rows(pl)) {
      const a = document.createElement('span'), b = document.createElement('span');
      a.className = 'k'; a.textContent = k; b.className = 'v'; b.textContent = v;
      box.append(a, b);
    }
    Object.assign($('rvDlg').dataset, { k: c.q.k, a: c.q.a, b: c.q.b });
  }
  if (RV) {
    CAT.river.hook = (on) => { if (!on && SH.arm && SH.arm.indexOf('r:') === 0) shCancel(); RVS.sig = ''; RVS.setK = ''; rvUI(); };
    document.querySelectorAll('#rvKinds [data-k]').forEach((b) => b.addEventListener('click', () => (SH.arm === 'r:' + b.dataset.k ? shCancel() : rvArm(b.dataset.k))));
    $('rvSec').addEventListener('click', () => rvShow($('rvDlg').hidden));
    $('rvX').addEventListener('click', () => rvShow(false));
  } else { CAT.river.sec.hidden = true; $('qkRiver').hidden = true; }   // river.js 못 읽음 = 하천 카테고리 · 수량 갈래 숨김

  // ---------------------------------------------------------------- 신설관 밸브실 (JACK 1214 «신설관도 밸브실 추가 · 관로 기능에 밸브실 · 가시설처럼 모양 · 터파기 형태 · 가시설 유무 설정»)
  // 자료 = data/valves.js (window.RV_VALVES = {version: 1, crs, valves: [{id, name, src, s, shape, dia, w, l, wall, depth, ori, margin, dig, n, shore}]})
  //   자리 = 관 번호 src + 시점부터 거리 s (관을 고쳐 움직여도 따라감) · 관이 없어지면 목록에 «관 없음» (지우지 않음 · 그림 · 셈에서 뺌)
  //   치수 = 안치수 (원형 dia · 사각 w = 관에 직각 × l = 관 방향 · ori 'grid' = w 동서 × l 남북) · 바깥 = 안 + 2 × 벽 (wall)
  //   depth = 땅 → 밸브실 바닥 = 굴착 바닥 (null = 그 자리 관 바닥 − 0.3 m 까지 저절로) · 땅 = 부지정지 · 도로 면 위면 그 면 (gAt 과 같은 차례)
  //   굴착 바닥 = 바깥 + 2 × 여유폭 (margin) · 비탈 1:n (n null = 지금 터파기 설정 값) / 직각 (dig 'vert') · 가시설 있음 (shore) = 늘 직각 + 흙막이 (둘레 × 깊이)
  //   JACK 1215: ① 굴착은 늘 네모 («원형 맨홀이라고 터파기도 원형으로 하지 않아 · 그렇게 팔 수도 없어») — 원형 = 바깥지름 정사각 · 관 방향
  //     ② 기초 = 구조물 바닥 아래 버림 콘크리트 (VC_BASE · 표준도 값) → 굴착 바닥 = 구조물 바닥 − 0.1
  //     ⑤ 사각 = 표준도 꼴: 바닥판 (벽 바깥 + toe · 두께 tb) + 몸통 (안 높이 h + 윗슬래브 ts) + 맨홀 목 (윗슬래브 → 땅) · h · ts · tb · toe null = 표준도 (vcStd) · road = 도로구간 두께
  //        깊이 자동 = 큰 쪽 (관 바닥 − 0.4 − 바닥 슬래브 · 표준 0.25 + 윗슬래브 + 안 높이 + 바닥 슬래브) · 원형 = 옛 꼴 (관 바닥 − 0.3 · 땅까지 한 통)
  //     ③ off = 관 중심 → 밸브실 중심 (사각만 · + = 관 진행 방향 오른쪽 · 타이밸브실처럼 관 둘이 들어가는 것) · x · y 자리는 관 위 점 그대로
  //     ④ 구덩이 면은 관로 터파기와 합침 (셰이더 vcIn · cutIn · 조각 번호 VC_PID0 + i)
  // 모형 = 지장물과 같은 vaultMesh (몸통 땅속 + 맨홀 뚜껑 땅 위) · 구덩이 3D = 관로 구덩이와 같은 때 (스텐실 기둥 volMesh · 안쪽 면 pitDraw)
  // 수량 (밸브실이 선 관의 줄에 더함 · lineQty): 굴착 = 구덩이 부피 − 그 자리 관로 터파기 단면 × 관 방향 구덩이 길이 (바닥 · 윗변 평균 · 어림 · 두 번 셈 줄임)
  //   되메우기 = 굴착 − 구조물 바깥 부피 · 가시설 = 굴착 둘레 × 깊이
  // 저장 = 프로그램 save_valves (0.8 초 모아 · [저장] 때 씀) · 브라우저 · 태블릿 = 넣고 바꾸기 (저장 안 됨) · 스마트폰 = 보기만
  const VC_DEF = { shape: 'rect', dia: 1.5, w: 1.5, l: 1.5, wall: 0.2, ori: 'pipe', margin: 0.5, dig: 'slope', n: null, shore: false, off: 0 };
  const VC_LIM = { dia: [0.6, 10], w: [0.6, 10], l: [0.6, 10], wall: [0.1, 1], depth: [0.5, 15], margin: [0, 3], n: [0, 3], off: [-5, 5], h: [1, 8], ts: [0.1, 1], tb: [0.1, 1], toe: [0, 1] };
  const VC_BASE = { lean: 0.1, off: 0.1 };                              // 기초 = 버림 콘크리트 (표준도 Con'c 16 MPa) 두께 · 바닥판 바깥으로 내밈 (m) — 표준도에 잡석 없음
  // 제수밸브실 표준도 (JACK 1215 «누른 관경을 인식하고 그 표준도대로 초안 · 그 뒤 매개변수에서 바꿈») — 참고자료 «01. 제수밸브실_표준도면.dwg» A형
  //   [관경 끝 (mm), 길이 L (관 방향 안), 폭 W (안), [[관경 끝, 안 높이 H] …], 일반구간 [벽, 윗슬래브, 바닥 슬래브], 도로구간 [같음]] · 치수 m
  //   공통 (도면 단면 B-B): 땅 → 윗슬래브 0.25 · 바닥판 = 벽 바깥 + 0.3 · 버림 콘크리트 0.1 (바닥판 + 0.1) · 관 아래 여유 H1 = 0.4 (D80~350 표 값 · 큰 관경은 표를 안 옮김)
  const VC_STD = [
    [350, 2.4, 1.5, [[150, 1.8], [250, 1.9], [350, 2.0]], [0.25, 0.2, 0.25], [0.25, 0.25, 0.25]],
    [700, 4.1, 2.3, [[500, 2.2], [600, 2.4], [700, 2.5]], [0.25, 0.2, 0.25], [0.3, 0.35, 0.3]],
    [900, 4.5, 3.5, [[800, 3.1], [900, 3.2]], [0.4, 0.3, 0.4], [0.4, 0.4, 0.4]],
    [1100, 4.7, 4.0, [[1000, 3.4], [1100, 3.5]], [0.4, 0.3, 0.4], [0.4, 0.4, 0.4]],
    [1350, 4.7, 4.3, [[1200, 3.6], [1350, 3.8]], [0.4, 0.3, 0.4], [0.4, 0.4, 0.4]],
    [1500, 4.8, 5.0, [[1500, 3.9]], [0.4, 0.3, 0.4], [0.4, 0.4, 0.4]],
    [1650, 7.0, 5.0, [[1600, 4.2], [1650, 4.3]], [0.5, 0.4, 0.5], [0.5, 0.6, 0.5]],
    [2000, 7.0, 5.3, [[1800, 4.5], [1900, 4.6], [2000, 4.7]], [0.5, 0.4, 0.5], [0.6, 0.6, 0.6]],
    [2300, 7.0, 6.0, [[2100, 4.7], [2200, 4.9], [2300, 5.0]], [0.6, 0.5, 0.6], [0.7, 0.6, 0.7]],
    [2600, 7.0, 6.5, [[2400, 5.1], [2600, 5.2]], [0.6, 0.5, 0.6], [0.8, 0.6, 0.8]],
    [3000, 7.0, 7.0, [[2700, 5.4], [2800, 5.5], [2900, 5.6], [3000, 5.7]], [0.7, 0.5, 0.7], [0.8, 0.7, 0.8]]];
  const VC_STD_D0 = [80, 400, 800, 1000, 1200, 1500, 1600, 1800, 2100, 2400, 2700];
  const VC_COVER = 0.25, VC_TOE = 0.3, VC_H1 = 0.4, VC_NECK = 0.5;      // 땅 → 윗슬래브 · 바닥판 내밈 · 관 바닥 → 안 바닥 · 맨홀 목 반지름
  function vcStd(dia) {                                                  // 관경 (m) → 표준도 한 줄 (표 밖 = 가장 가까운 줄)
    const D = Math.round(dia * 1000);
    let i = VC_STD.findIndex((r) => D <= r[0]);
    if (i < 0) i = VC_STD.length - 1;
    const r = VC_STD[i], hr = r[3].find((q) => D <= q[0]) || r[3][r[3].length - 1];
    return { L: r[1], W: r[2], H: hr[1], gen: r[4], road: r[5], name: 'D' + VC_STD_D0[i] + (VC_STD_D0[i] === r[0] ? '' : '~' + r[0]), fit: D >= 80 && D <= 3000 };
  }
  const VC_PID0 = 262144;                                               // 셰이더 합집합: 밸브실 조각 번호 = VC_PID0 + i (관로 조각 번호와 안 겹치게 큼 · 개수 한도 없음 = cutSync 가 칸 목록에 실음)
  const VC_LEAN = [0.74, 0.74, 0.71];
  const VC_KEY = 'rv_valve:def', VC_SHORE_H = 1.5;                       // 직각 · 가시설 없음 = 이 깊이 넘으면 ⚠ (막지 않음)
  const VC_Q = [['vc_n', '밸브실', '개소'], ['vc_conc', '밸브실 콘크리트', 'm³'], ['vc_cut', '밸브실 터파기', 'm³'], ['vc_fill', '밸브실 되메우기', 'm³'], ['vc_lc', '밸브실 버림 콘크리트', 'm³'], ['vc_sh', '밸브실 가시설', 'm²']];
  const VC_BASEC = [0.6, 0.6, 0.58];                                                   // 기성품 밸브실 아래 기초 콘크리트
  const VC_STEEL = [0.13, 0.33, 0.72], VC_PANEL = [0.24, 0.25, 0.27];             // 철재 = 파랑 · 복합패널 = 짙은 회색 (JACK 1215)
  const VC_RGB = [0.66, 0.67, 0.64], VC_RGB_SEL = [0.56, 0.67, 0.84];                  // 고른 것 = 푸른 기 도는 콘크리트 (JACK 1215 «질감은 모두 콘크리트»)
  const VC = { list: [], sel: -1, arm: false, ver: 0, gen: 0, mk: '', ml: null, geo: [], gsig: '', bad: new Set(), base: new WeakMap(), saveT: 0, saves: 0, sig: '', setK: '', setIn: [], pop: -1, popK: '', popIn: [], tap: null,
    open: '' };                                                          // open = 세부설정을 펼친 밸브실 id (JACK 1221 «× 앞 ▾ 로 펴고 접기 · 기본 접힘 · 3D 에서 누르면 펼침»)
  const vcM = meshInit(meshNew()), vcPitM = meshInit(meshNew());
  const vcCan = () => DEV !== 'mob';                                     // 스마트폰 = 보기만
  const vcHost = () => { const h = HOST(); return !!h && typeof h.save_valves === 'function'; };
  const vf = (x, d) => (Number.isFinite(x) ? x.toFixed(d == null ? 2 : d) : '-');
  // 가시설 = 종류 (JACK 1215 «없음 있음이 아니라 어떤 종류를 선택할지» · 관로 가시설과 같은 셋) · 옛 자료 true = 토류벽 · 직각 굴착일 때만
  const vcShoreT = (x) => (x === true ? 'hpile' : SHORE_T.indexOf(x) >= 0 ? x : false);
  const VC_SH_MAT = { panel: [SH_PANEL, 8], hpile: [SH_WOOD, 9], sheet: [SH_SHEET, 11] };
  function vcClean(q, i) {
    if (!q || typeof q !== 'object' || !isNum(q.src) || !Number.isInteger(Number(q.src)) || !isNum(q.s)) return null;
    const pos = (k) => (isNum(q[k]) ? round(clamp(Number(q[k]), VC_LIM[k][0], VC_LIM[k][1]), 3) : VC_DEF[k]);
    return { id: String(q.id || 'v' + (i + 1)), name: String(q.name || '밸브실 ' + (i + 1)), src: Number(q.src), s: round(Math.max(0, Number(q.s)), 3),
      shape: q.shape === 'round' ? 'round' : 'rect', kind: q.shape !== 'round' && (q.kind === 'steel' || q.kind === 'cpanel') ? q.kind : '', dia: pos('dia'), w: pos('w'), l: pos('l'), wall: pos('wall'),
      depth: isNum(q.depth) ? round(clamp(Number(q.depth), VC_LIM.depth[0], VC_LIM.depth[1]), 3) : null,
      ori: 'pipe', margin: pos('margin'), dig: q.dig === 'vert' || vcShoreT(q.shore) ? 'vert' : 'slope',
      n: isNum(q.n) ? round(clamp(Number(q.n), VC_LIM.n[0], VC_LIM.n[1]), 3) : null, shore: vcShoreT(q.shore),
      off: isNum(q.off) ? round(clamp(Number(q.off), VC_LIM.off[0], VC_LIM.off[1]), 3) : 0,
      road: q.road !== false, ...Object.fromEntries(['h', 'ts', 'tb', 'toe'].map((k) => [k, isNum(q[k]) ? round(clamp(Number(q[k]), VC_LIM[k][0], VC_LIM[k][1]), 3) : null])),   // null = 표준도 값
      ...(isNum(q.x) && isNum(q.y) ? { x: round(Number(q.x), 3), y: round(Number(q.y), 3) } : {}) };   // x · y = 자리 (관로 파일 좌표 · 옛 자료 = 없음)
  }
  // 관로를 다시 불러온 뒤 (처음 열 때 · reloadPipes): (src, s) 자리가 저장된 x · y 와 1 m 넘게 다르면 가장 가까운 관 (5 m 안) 에 다시 붙임 · 없으면 «관 확인» (⚠ · 셈에서 뺌 · 지우지 않음)
  function vcPosOf(v) {
    const L = lines.find((q) => q.src === v.src);
    if (!L || !(L.len > 0)) return null;
    const pk = lineAtS(L, clamp(v.s, 0, L.len)), P = L.pts, k = pk.k, t = pk.t;
    return [P[k * 3] + (P[k * 3 + 3] - P[k * 3]) * t, P[k * 3 + 1] + (P[k * 3 + 4] - P[k * 3 + 1]) * t];
  }
  function vcRelink() {
    let moved = 0;
    VC.bad.clear();
    for (const v of VC.list) {
      if (!isNum(v.x) || !isNum(v.y)) continue;
      const p = vcPosOf(v);
      if (p && Math.hypot(p[0] - v.x, p[1] - v.y) <= 1) continue;
      let best = null;
      for (const L of lines) {
        const P = L.pts;
        for (let k = 0; k + 1 < P.length / 3; k++) {
          const ax = P[k * 3], ay = P[k * 3 + 1], dx = P[k * 3 + 3] - ax, dy = P[k * 3 + 4] - ay, l2 = dx * dx + dy * dy;
          const t = l2 > 0 ? clamp(((v.x - ax) * dx + (v.y - ay) * dy) / l2, 0, 1) : 0, d = Math.hypot(v.x - ax - dx * t, v.y - ay - dy * t);
          if (d <= 5 && (!best || d < best.d)) best = { d: d, src: L.src, s: L.cum[k] + (L.cum[k + 1] - L.cum[k]) * t };
        }
      }
      if (best) { v.src = best.src; v.s = round(best.s, 3); moved++; } else VC.bad.add(v.id);
    }
    if (moved || VC.bad.size) { hxNote('vc'); VC.gen++; VC.sig = ''; if (moved) vcSaveSoon(); toast('밸브실' + (moved ? ' · 다시 붙임 ' + moved + '개' : '') + (VC.bad.size ? ' · 관 확인 ' + VC.bad.size + '개' : '')); }
  }
  // 굴착 · 둘레 땅 높이 (부지정지 · 도로 면 → dem.js · 모델 면 → 파일 땅)
  function vcGz(x, y, dflt) {
    let z = GD_READY ? gdHAt(x, y) : NaN;
    if (!Number.isFinite(z)) z = rvGround(x, y);
    return Number.isFinite(z) ? z : dflt;
  }
  // 밸브실 하나 → 자리 · 치수 · 굴착 · 수량 (관 없음 = null)
  function vcGeoOf(v) {
    const L = VC.bad.has(v.id) ? null : lines.find((q) => q.src === v.src);
    if (!L || !(L.len > 0)) return null;
    const s = clamp(v.s, 0, L.len), pk = lineAtS(L, s), k = pk.k, t = pk.t, P = L.pts;
    const pe = P[k * 3] + (P[k * 3 + 3] - P[k * 3]) * t, pn = P[k * 3 + 1] + (P[k * 3 + 4] - P[k * 3 + 1]) * t;   // 관 위 점
    const dx = P[k * 3 + 3] - P[k * 3], dy = P[k * 3 + 4] - P[k * 3 + 1], dl = Math.hypot(dx, dy) || 1, ux = dx / dl, uy = dy / dl;
    const rect = v.shape === 'rect', off = rect ? v.off || 0 : 0;
    const e = pe + uy * off, n = pn - ux * off;                         // 밸브실 중심 (+ = 관 진행 방향 오른쪽)
    let g = GD_READY ? gdHAt(e, n) : NaN;
    const onGd = Number.isFinite(g);                                    // 부지정지 면 위 = 그 면이 땅
    if (!onGd) g = vcGz(e, n, gAt(L, k) + (gAt(L, k + 1) - gAt(L, k)) * t);   // 밸브실 중심 자리의 땅 (JACK 1215 «맨홀이 지표면에 안 닿음»: 예전엔 관 꼭짓점 사이를 곧게 이은 높이라 좌우로 옮기거나 땅이 굽으면 뚜껑이 땅에서 뜨거나 묻혔음)
    const zc = zcAt(L, k) + (zcAt(L, k + 1) - zcAt(L, k)) * t;
    // 뚜껑 놓는 높이 = 화면에 보이는 모델 면 (JACK 1215 «맨홀이 지표면에 닿지 않아»): 설계용 땅 (DEM) 과 3D 모델 면이 어긋난 곳에서 뚜껑이 묻히거나 떴음 · 차이가 1.5 m 넘으면 (나무 · 차) 설계용 땅 그대로 · DTM 보기 = 설계용 땅
    const hmz = HM.z && !DT.on && !onGd ? hmMax(e + TX, n + TY, 0.3) - TZ : NaN, gl = Number.isFinite(hmz) && Math.abs(hmz - g) < 1.5 ? hmz : g;
    // 사각 = 표준도 꼴 (바닥판 · 몸통 · 윗슬래브 · 맨홀 목) · 원형 = 옛 꼴 (한 통)
    const sd = vcStd(L.dia), sT = v.road ? sd.road : sd.gen;
    const hin = rect ? (v.h != null ? v.h : sd.H) : null, ts = rect ? (v.ts != null ? v.ts : sT[1]) : 0, tbs = rect ? (v.tb != null ? v.tb : sT[2]) : 0, toe = rect ? (v.toe != null ? v.toe : VC_TOE) : 0;
    const auto = round(clamp(rect ? Math.max(g - (zc - L.dia / 2 - VC_H1 - tbs), VC_COVER + ts + hin + tbs) : g - (zc - L.dia / 2 - 0.3), VC_LIM.depth[0], VC_LIM.depth[1]), 3);
    const H = v.depth != null ? v.depth : auto, zb = g - H;             // H = 땅 → 구조물 바닥
    const zt = rect ? Math.max(zb + tbs + 0.05, Math.min(g - 0.03, zb + tbs + hin + ts)) : g - 0.03, neck = rect && g - zt > 0.08;   // 몸통 윗면 · 맨홀 목 (윗슬래브가 땅보다 낮을 때)
    const tb = VC_BASE.lean, Hx = H + tb, zx = zb - tb;                 // 굴착 = 버림 콘크리트 아래까지
    const W = (rect ? v.w : v.dia) + 2 * v.wall, Lo = (rect ? v.l : v.dia) + 2 * v.wall;   // 바깥 (W = 관에 직각 · Lo = 관 방향)
    const vert = v.shore || v.dig === 'vert', nn = vert ? 0 : v.n != null ? v.n : TR.n, m = Math.max(v.margin, VC_BASE.off);
    const po = !rect || v.ori === 'pipe', ax = po ? [-uy, ux] : [1, 0], bx = po ? [ux, uy] : [0, 1];   // ax = W 쪽 · bx = Lo 쪽 (원형 = 관 방향 네모)
    const fa = W / 2 + toe, fb = Lo / 2 + toe;                          // 바닥판 반폭 (원형 = 바깥)
    const a0 = fa + m, b0 = fb + m, a1 = a0 + nn * Hx, b1 = b0 + nn * Hx;   // 굴착 바닥 · 윗변 반폭 (여유폭 = 바닥판 끝부터)
    const box = (ha, hb) => {                                          // 반시계 네모
      const out = [];
      for (const [p, q] of [[-1, -1], [1, -1], [1, 1], [-1, 1]]) out.push([e + ax[0] * ha * p + bx[0] * hb * q, n + ax[1] * ha * p + bx[1] * hb * q]);
      if (area2(out) < 0) out.reverse();
      return out;
    };
    const circ = (r) => { const out = []; for (let i = 0; i < 24; i++) { const th = i / 24 * 2 * Math.PI; out.push([e + r * Math.cos(th), n + r * Math.sin(th)]); } return out; };
    // 부피: 각뿔대 (네 변 같은 기울기 · 프리즈마토이드 식 H/6 (아래 + 4 가운데 + 위) · 직각 = 직육면체) · 구조물 = 사각 직육면체 / 원형 원기둥
    const V = Hx / 6 * (4 * a0 * b0 + 4 * (a0 + a1) * (b0 + b1) + 4 * a1 * b1);
    const Vs = rect ? 4 * fa * fb * tbs + W * Lo * Math.max(0, zt - zb - tbs) + (neck ? Math.PI * VC_NECK * VC_NECK * (g - zt) : 0) : Math.PI * W * W / 4 * H, per = 4 * (a0 + b0);
    const lean = 4 * (fa + VC_BASE.off) * (fb + VC_BASE.off) * VC_BASE.lean;
    // 관로 터파기와 겹친 부피 (어림): 그 자리 관로 터파기 단면 (secQ · lineQty 와 같은 식) × 관 방향 구덩이 길이 (바닥 · 윗변 평균) · 구덩이 부피를 넘지 않게
    const cu = Math.abs(ux * bx[0] + uy * bx[1]), cv = Math.abs(ux * ax[0] + uy * ax[1]);
    const chord = (ha, hb) => 2 * Math.min(cu > 1e-9 ? hb / cu : Infinity, cv > 1e-9 ? ha / cv : Infinity);
    //   추진 구간 (관로 터파기 없음) · 굴착 바닥이 관 바닥보다 얕음 · 좌우로 옮겨 관이 구덩이 바닥 밖 = 빼지 않음
    const rq = rvAt(rvPlans(L), s), jack = !!rq && rq.k === 'jack', away = Math.abs(off) >= a0;
    const sh0 = shoreAt(L, s), sq = secQ(L.dia, g, zc, sh0 ? 0 : TR.n, sh0 && sh0.w ? sh0.w / 2 : 0), At = sq[0];
    const ov = jack || away || zx > zc - L.dia / 2 ? 0 : Math.min(V, Math.max(0, At) * (chord(a0, b0) + chord(a1, b1)) / 2), cut = V - ov;
    // 개략공사비 수량 (JACK 1215 «밸브실 개략공사비도»): 콘크리트 = 바닥판 + (몸통 겉 − 속 빈 곳) / 원형 = 벽 고리 + 바닥 ·
    //   가시설 = 그림과 같은 셈: 간이흙막이 둘레 m · 토류벽 말뚝 (변마다 1.8 m 간격) + 판 m² · 시트파일 장 (0.4 m) · 띠장 m (위 0.5 m 부터 2 m 마다 · 바닥 위 0.8 m 까지)
    const wl = Math.max(0, Number(v.wall) || 0);
    const conc = Math.max(0, rect ? 4 * fa * fb * tbs + W * Lo * Math.max(0, zt - zb - tbs) - Math.max(0, W - 2 * wl) * Math.max(0, Lo - 2 * wl) * Math.max(0, hin || 0)
      : Math.PI / 4 * (W * W - Math.pow(Math.max(0, W - 2 * wl), 2)) * H + Math.PI / 4 * W * W * wl);
    const wn = Hx > 1.3 ? Math.floor((Hx - 1.3) / 2) + 1 : 0, sk = v.shore || '';
    const shP = sk === 'panel' ? per : 0, hpN = sk === 'hpile' ? 2 * (Math.max(1, Math.round(2 * a0 / 1.8)) + Math.max(1, Math.round(2 * b0 / 1.8))) : 0, hpA = sk === 'hpile' ? per * Hx : 0;
    const spN = sk === 'sheet' ? Math.ceil(per / 0.4 - 1e-9) : 0, wale = sk ? per * wn : 0;
    const top = box(a1, b1), topA = Math.abs(area2(top)) / 2;
      if (nn > 0) for (let it = 0; it < 2; it++) top.forEach((q, i) => {
        const du = (q[0] - e) * ax[0] + (q[1] - n) * ax[1], dv = (q[0] - e) * bx[0] + (q[1] - n) * bx[1], h = clamp(vcGz(q[0], q[1], g) - zx, 0.2, Hx + 3);
        top[i] = [e + ax[0] * Math.sign(du) * (a0 + nn * h) + bx[0] * Math.sign(dv) * (b0 + nn * h), n + ax[1] * Math.sign(du) * (a0 + nn * h) + bx[1] * Math.sign(dv) * (b0 + nn * h)];
      });
    // 임시점용 · 포장 깨기 넓이 = 굴착 윗변 넓이 − 관로 터파기 띠와 겹친 넓이 (띠 위 폭 × 관 방향 윗변 길이 · 어림 · 추진 구간 = 안 뺌)
    const occ = topA - (jack || away ? 0 : Math.min(topA, 2 * Math.max(0, sq[1]) * chord(a1, b1)));
    return { src: L.src, label: L.label || dTxt(L.dia), s: s, e: e, n: n, pe: pe, pn: pn, off: off, g: g, zc: zc, auto: auto, H: H, zb: zb, Hx: Hx, zx: zx, tb: tb, W: W, Lo: Lo, nn: nn, vert: vert, shore: v.shore,
      gl: gl, rot: po ? Math.atan2(ux, -uy) : 0, lid: Math.min(VAULT_LID / 2, Math.min(W, Lo) / 2 * 0.9), ax: ax, a0: a0, b0: b0, a1: a1, b1: b1,
      hin: hin, ts: ts, tbs: tbs, toe: toe, zt: zt, neck: neck, fa: fa, fb: fb, std: sd.name + (sd.fit ? '' : ' (표 밖)'),
      V: V, Vs: Vs, ov: ov, cut: cut, lean: lean, fill: Math.max(0, cut - Vs - lean), per: per, topA: topA, occ: occ, sh: v.shore ? per * Hx : 0,
      conc: conc, shP: shP, hpN: hpN, hpA: hpA, spN: spN, wale: wale,
      warn: !v.shore && v.dig === 'vert' && Hx > VC_SHORE_H,
      out: rect ? box(W / 2, Lo / 2) : circ(W / 2), fnd: box(fa + VC_BASE.off, fb + VC_BASE.off), bot: box(a0, b0), top: top, tz: top.map((p) => vcGz(p[0], p[1], g)) };
  }
  function vcSync() {                                                    // 관 · 땅 · 터파기 설정 · 밸브실이 바뀌었을 때만 다시 셈
    const k = [VC.gen, pipeGen, selGen, gdKey(), S.cover, HM.ver, DT.on ? 1 : 0, TR.n, TR.tp, TR.margin, TR.bed].join('|');
    if (k === VC.mk && VC.ml === lines) return;
    VC.mk = k; VC.ml = lines;
    VC.geo = VC.list.map((v) => vcGeoOf(v));
    // 판 번호 = 밸브실 모양 · 자리가 실제로 바뀔 때만 (관을 끌어도 밸브실이 그대로면 구덩이 · 기둥 그물을 다시 만들지 않음)
    const gs = VC.list.map((v, i) => { const G = VC.geo[i]; return G ? [v.id, v.shape, v.kind || '', G.src, G.e.toFixed(3), G.n.toFixed(3), G.g.toFixed(3), G.gl.toFixed(2), G.H.toFixed(3), G.W, G.Lo, G.nn, G.rot.toFixed(4), G.shore, G.a0.toFixed(3), G.zx.toFixed(3), G.zt.toFixed(3), G.tbs, G.toe, G.tz.map((z) => z.toFixed(2)).join(',')].join(':') : v.id + ':-'; }).join('|');
    if (gs !== VC.gsig) { VC.gsig = gs; VC.ver++; }
    let mv = false;                                                      // 자리 좌표 (x · y) 를 지금 관 위 자리로 (관을 고쳐 움직이면 따라감 → 저장)
    VC.geo.forEach((G, i) => { const v = VC.list[i]; if (G && !(Math.abs(G.pe - (v.x || 0)) < 1e-3 && Math.abs(G.pn - (v.y || 0)) < 1e-3 && isNum(v.x))) { if (isNum(v.x)) mv = true; v.x = round(G.pe, 3); v.y = round(G.pn, 3); } });   // 옛 자료 (x · y 없음) 를 채우는 것만으로는 저장 예약 안 함 (열기만 했는데 «고침» 이 되지 않게 · 1215 검토)
    if (mv) vcSaveSoon();
  }
  const vcVer = () => { vcSync(); return VC.ver; };
  const vcKey = () => vcVer() + ':' + VC.sel;
  function vcFeet() {                                                    // 굴착 윗변 (관로 좌표 · 임시점용 그림 · 편입용지 · rvFeet 꼴)
    vcSync();
    const out = [];
    VC.geo.forEach((G) => { if (G) out.push({ src: G.src, P: G.top }); });
    return out;
  }
  function vcQtyPut(L, q) {                                              // lineQty 줄에 이 관의 밸브실 수량
    vcSync();
    let c = 0, cut = 0, fill = 0, sh = 0, occ = 0, lc = 0, conc = 0, shP = 0, hpN = 0, hpA = 0, spN = 0, wale = 0;
    VC.geo.forEach((G) => { if (G && G.src === L.src) { c++; cut += G.cut; fill += G.fill; sh += G.sh; occ += G.occ; lc += G.lean; conc += G.conc; shP += G.shP; hpN += G.hpN; hpA += G.hpA; spN += G.spN; wale += G.wale; } });
    q.vc_n = c; q.vc_cut = cut; q.vc_fill = fill; q.vc_sh = sh; q.vc_lc = lc;
    q.vc_conc = conc; q.vc_shP = shP; q.vc_hpN = hpN; q.vc_hpA = hpA; q.vc_spN = spN; q.vc_wale = wale;   // 개략공사비 (JACK 1215): 콘크리트 m³ · 가시설 종류별 수량 (cost.js EXTRA)
    let b = VC.base.get(q);                                              // 임시점용 · 포장 깨기 = 관로 값 (기억된 줄 처음 값) + 밸브실 굴착 윗변 (추진 수직구 pav += f.area 와 같은 길)
    if (!b) { b = { pav: q.pav, tmp: q.tmp }; VC.base.set(q, b); }
    q.pav = b.pav + occ; q.tmp = b.tmp + occ;
    return q;
  }
  // 그물: 몸통 + 뚜껑 = 지장물 vaultMesh 를 (0, 0) 에 만들고 관 방향으로 돌려 옮김
  function vcBuild() {
    vcSync();
    const o = MO.slice(), VB = [], IB = [];
    VC.geo.forEach((G, i) => {
      if (!G) return;
      const v = VC.list[i], x = G.e - o[0], y = G.n - o[1], v0 = VB.length / VF, c = Math.cos(G.rot), sn = Math.sin(G.rot);
      // 종류 (JACK 1215 «철재 밸브실 = 파랑 · 복합패널 밸브실 = 짙은 회색 · 모양만 다르고 조절은 사각과 같게»): 치수 · 굴착 · 수량은 사각 그대로 · 겉모양 · 색만
      const kd = v.shape === 'rect' ? v.kind || '' : '', kb = kd === 'steel' ? VC_STEEL : kd === 'cpanel' ? VC_PANEL : VC_RGB;
      const rgb = i === VC.sel ? (kd ? kb.map((q) => Math.min(1, q * 1.25 + 0.08)) : VC_RGB_SEL) : kb, km = kd === 'steel' ? 13 : kd === 'cpanel' ? 14 : 4, lk = Math.min(1, Math.min(G.W, G.Lo) / 2 * 0.95 / LID3D_R);   // 뚜껑 크기 = 실물 (좁은 밸브실만 줄임)
      if (v.shape === 'rect') {
        const z = (q) => q - o[2];
        solidPrism(VB, IB, kd ? VC_BASEC : rgb, 0, 0, z(G.zb), z(G.zb + G.tbs), G.fa, G.fb, 4, Math.PI / 4);            // 바닥판 (철재 · 복합패널 = 기초 콘크리트 위에 앉힘 → 콘크리트 색)
        solidPrism(VB, IB, rgb, 0, 0, z(G.zb + G.tbs), z(G.zt), G.W / 2, G.Lo / 2, 4, Math.PI / 4);     // 몸통 + 윗슬래브
        if (G.gl - LID3D_H * lk - G.zt > 0.02) solidPrism(VB, IB, rgb, 0, 0, z(G.zt), z(G.gl + 0.01 - LID3D_H * lk), VC_NECK, VC_NECK, 24, 0);   // 맨홀 목 (윗슬래브 → 뚜껑 틀 밑)
        if (kd) {
          const hw = G.W / 2, hl = G.Lo / 2, z0 = z(G.zb + G.tbs), z1 = z(G.zt), dk = rgb.map((q) => q * 0.78), lt = rgb.map((q) => Math.min(1, q * 1.18 + 0.03));
          const bx = (cx, cy, rx, ry, a, b, col) => solidPrism(VB, IB, col, cx, cy, a, b, rx, ry, 4, Math.PI / 4);
          // 세부 (JACK 1215 «조금만 더 세밀하게»): 관이 벽을 지나는 자리 = 둥근 플랜지 + 볼트 8 개 · 맨홀 목 둘레 테 · 기초 앵커 (바닥 둘레 꺾쇠)
          const PL = lines.find((q) => q.src === G.src), pd = PL ? PL.dia : 0, px0 = G.off || 0, pz = z(G.zc);
          if (pd > 0 && Math.abs(px0) + pd / 2 + 0.12 < hw && pz - pd / 2 - 0.1 > z0 && pz + pd / 2 + 0.1 < z1) for (const sg of [1, -1]) {
            frustum([px0, sg * hl, pz], [0, sg, 0], 0, 0.07, pd / 2 + 0.1, pd / 2 + 0.1, lt, VB, IB, false, true, pd / 2 * 1.02);
            frustum([px0, sg * hl, pz], [0, sg, 0], 0.07, 0.16, pd / 2 * 1.12, pd / 2 * 1.12, dk, VB, IB, false, true, pd / 2 * 1.02);
            for (let k = 0; k < 8; k++) { const a = (k + 0.5) / 8 * 2 * Math.PI, rr = pd / 2 + 0.06; bx(px0 + rr * Math.cos(a), sg * (hl + 0.08), 0.014, 0.014, pz + rr * Math.sin(a) - 0.014, pz + rr * Math.sin(a) + 0.014, dk); }
          }
          solidPrism(VB, IB, lt, 0, 0, z1, z1 + 0.05, VC_NECK + 0.06, VC_NECK + 0.06, 24, 0);                                // 맨홀 목 둘레 테
          for (const sg of [1, -1]) for (const sg2 of [1, -1]) {                                                             // 기초 앵커 (네 모서리 가까이 · 변마다)
            bx(sg * (hw + 0.05), sg2 * (hl - 0.25), 0.05, 0.04, z0, z0 + 0.012, lt); bx(sg * (hw + 0.012), sg2 * (hl - 0.25), 0.012, 0.04, z0, z0 + 0.12, lt); bx(sg * (hw + 0.06), sg2 * (hl - 0.25), 0.014, 0.014, z0 + 0.012, z0 + 0.05, dk);
            bx(sg2 * (hw - 0.25), sg * (hl + 0.05), 0.04, 0.05, z0, z0 + 0.012, lt); bx(sg2 * (hw - 0.25), sg * (hl + 0.012), 0.04, 0.012, z0, z0 + 0.12, lt); bx(sg2 * (hw - 0.25), sg * (hl + 0.06), 0.014, 0.014, z0 + 0.012, z0 + 0.05, dk);
          }
          if (kd === 'steel') {
            // 철재 = 조립식 강판 패널 (JACK 1215 «철재 밸브실만의 특유의 이음매가 겉으로 보여 — 꼭 구현»): 패널마다 가장자리를 밖으로 접은 플랜지끼리 볼트로 조인 꼴 →
            //   겉에 돌출 이음 (세로 = 패널 폭 1 m 안팎 · 가로 = 패널 높이 1 m 안팎 · 모서리 · 윗판 둘레) + 이음 따라 볼트 머리 (0.2 m 간격) · 치수는 내가 정한 흔한 값
            const fo = 0.06, ft = 0.011, bo = 0.016, bh = 0.024, bp = 0.2, H2 = z1 - z0;
            const nx2 = Math.max(1, Math.round(G.Lo / 1.0)), ny2 = Math.max(1, Math.round(G.W / 1.0)), nz2 = Math.max(1, Math.round(H2 / 1.0));
            const zs = []; for (let k = 1; k < nz2; k++) zs.push(z0 + H2 * k / nz2);
            for (const sg of [1, -1]) {
              // 세로 이음 (긴 벽 = x 쪽 면 · 짧은 벽 = y 쪽 면) + 볼트
              for (let k = 0; k <= nx2; k++) {
                const yy = clamp(-hl + G.Lo * k / nx2, -hl + ft, hl - ft);
                bx(sg * (hw + fo / 2), yy, fo / 2, ft, z0, z1, dk);
                for (let zz = z0 + bp / 2; zz < z1 - 0.03; zz += bp) bx(sg * (hw + fo * 0.55), yy, bo, bh, zz - bo, zz + bo, lt);
              }
              for (let k = 0; k <= ny2; k++) {
                const xx = clamp(-hw + G.W * k / ny2, -hw + ft, hw - ft);
                bx(xx, sg * (hl + fo / 2), ft, fo / 2, z0, z1, dk);
                for (let zz = z0 + bp / 2; zz < z1 - 0.03; zz += bp) bx(xx, sg * (hl + fo * 0.55), bh, bo, zz - bo, zz + bo, lt);
              }
              // 가로 이음 (패널 단 사이) + 볼트
              for (const zz of zs) {
                bx(sg * (hw + fo / 2), 0, fo / 2, hl + fo, zz - ft, zz + ft, dk); bx(0, sg * (hl + fo / 2), hw + fo, fo / 2, zz - ft, zz + ft, dk);
                for (let t = -hl + bp / 2; t < hl; t += bp) bx(sg * (hw + fo * 0.55), t, bo, bo, zz - bh, zz + bh, lt);
                for (let t = -hw + bp / 2; t < hw; t += bp) bx(t, sg * (hl + fo * 0.55), bo, bo, zz - bh, zz + bh, lt);
              }
              // 윗판 둘레 볼트 (윗판 플랜지 위)
              for (let t = -hl + bp / 2; t < hl; t += bp) bx(sg * (hw + fo * 0.55), t, bo, bo, z1 - 0.012, z1 + 0.012 + bh, lt);
              for (let t = -hw + bp / 2; t < hw; t += bp) bx(t, sg * (hl + fo * 0.55), bo, bo, z1 - 0.012, z1 + 0.012 + bh, lt);
              for (const sg2 of [1, -1]) bx(sg * (hw - 0.12), sg2 * (hl - 0.12), 0.04, 0.012, z1, z1 + 0.09, lt);                 // 들고리
            }
            bx(0, 0, hw + fo, hl + fo, z1 - 0.012, z1 + 0.012, dk);                                                          // 윗판 + 둘레 플랜지
            bx(0, 0, hw + fo, hl + fo, z0, z0 + 0.022, dk);                                                                  // 바닥 둘레 플랜지
          } else {
            // 복합패널 = 평판 상자 + 얇은 윗판 (내밈) + 윗판 조임쇠 (0.9 m 안팎) + 패널 이음 띠 + 아래 받침 테
            bx(0, 0, hw + 0.05, hl + 0.05, z1 - 0.01, z1 + 0.015, lt);
            const nx2 = Math.max(1, Math.round(G.Lo / 0.9)), ny2 = Math.max(1, Math.round(G.W / 0.9));
            for (const sg of [1, -1]) {
              for (let k = 0; k <= nx2; k++) { const yy = -hl + G.Lo * k / nx2; bx(sg * (hw + 0.03), yy, 0.03, 0.03, z1 - 0.1, z1 + 0.03, lt); if (k > 0 && k < nx2) bx(sg * (hw + 0.004), yy, 0.004, 0.02, z0, z1 - 0.1, dk); }
              for (let k = 0; k <= ny2; k++) { const xx = -hw + G.W * k / ny2; bx(xx, sg * (hl + 0.03), 0.03, 0.03, z1 - 0.1, z1 + 0.03, lt); if (k > 0 && k < ny2) bx(xx, sg * (hl + 0.004), 0.02, 0.004, z0, z1 - 0.1, dk); }
            }
            bx(0, 0, hw + 0.02, hl + 0.02, z0, z0 + 0.09, dk);                                                               // 아래 받침 테
          }
        }
      } else vaultMesh(VB, IB, 0, 0, G.g - o[2], v.shape, { dia: G.W, w: G.W, l: G.Lo, h: G.H }, rgb, true);
      const vLid = VB.length / VF;
      lidMesh(VB, IB, 0, 0, G.gl - o[2] + 0.01, lk, [0.3, 0.31, 0.33]);          // 뚜껑 + 틀 (Revit 모형 · 윗면 = 땅 + 1 cm)
      for (let j = v0; j < VB.length / VF; j++) {
        const b = j * VF, px = VB[b], py = VB[b + 1], nx = VB[b + 3], ny = VB[b + 4];
        if (kd && j < vLid) VB[b + 9] = VB[b + 6] === VC_BASEC[0] && VB[b + 7] === VC_BASEC[1] && VB[b + 8] === VC_BASEC[2] ? 4 : km;   // 기성품: 기초 = 콘크리트 · 나머지 (몸통 · 이음 · 볼트) = 그 재질
        else if (VB[b + 6] === rgb[0] && VB[b + 7] === rgb[1] && VB[b + 8] === rgb[2]) VB[b + 9] = km;   // 몸통 = 콘크리트 결 (셰이더 conc) · 철재 = 쇠 · 복합패널 = 판

        VB[b] = x + px * c - py * sn; VB[b + 1] = y + px * sn + py * c; VB[b + 3] = nx * c - ny * sn; VB[b + 4] = nx * sn + ny * c;
      }
    });
    return { o: o, v: Float32Array.from(VB), i: Uint32Array.from(IB) };
  }
  // 구덩이 안쪽 면 (바닥 · 벽 · 가시설 있음 = 벽 안 5 cm 토류판) · 법선 = 구덩이 안쪽 (rvBuild face 와 같은 꼴)
  function vcPitBuild() {
    vcSync();
    const o = MO.slice(), VB = [], IB = [];
    const face = (ps, hint, col, mat) => {
      const q = ps.map((p) => [p[0] - o[0], p[1] - o[1], p[2] - o[2]]);
      let nr = q.length === 4 ? cross3([q[2][0] - q[0][0], q[2][1] - q[0][1], q[2][2] - q[0][2]], [q[3][0] - q[1][0], q[3][1] - q[1][1], q[3][2] - q[1][2]])
        : cross3([q[1][0] - q[0][0], q[1][1] - q[0][1], q[1][2] - q[0][2]], [q[2][0] - q[0][0], q[2][1] - q[0][1], q[2][2] - q[0][2]]);
      const l = Math.hypot(nr[0], nr[1], nr[2]);
      if (l < 1e-12) return;
      const sg = dot3(nr, hint) < 0 ? -1 / l : 1 / l, b = VB.length / VF;
      nr = [nr[0] * sg, nr[1] * sg, nr[2] * sg];
      q.forEach((p) => VB.push(p[0], p[1], p[2], nr[0], nr[1], nr[2], col[0], col[1], col[2], mat, 1, 99, 99));
      for (let i = 1; i + 1 < q.length; i++) IB.push(b, b + i, b + i + 1);
    };
    VC.geo.forEach((G, gi) => {
      if (!G) return;
      const B = G.bot, T = G.top, m = B.length, zb = G.zx, tag = 32 * (VC_PID0 + gi + 1);   // tag = 합집합 조각 번호 (관로 터파기 안 = 버림 · 제 구덩이는 안 버림)
      for (let i = 1; i + 1 < m; i++) face([[B[0][0], B[0][1], zb], [B[i][0], B[i][1], zb], [B[i + 1][0], B[i + 1][1], zb]], [0, 0, 1], TR_FLOOR, 3 + tag);
      for (let i = 0; i < m; i++) {
        const j = (i + 1) % m, hint = [G.e - (B[i][0] + B[j][0]) / 2, G.n - (B[i][1] + B[j][1]) / 2, 0.3];
        // 도로 표층 띠 (JACK 1215 «관로 터파기엔 표층이 보이는데 밸브실엔 안 보여 위화감»): 윗변에서 포장 두께 (TR.tp) 만큼 = 포장 색 · 그 아래 = 흙
        const mid = (k) => { const h = G.tz[k] - zb, t = h > 1e-6 ? clamp(1 - TR.tp / h, 0, 1) : 1; return [B[k][0] + (T[k][0] - B[k][0]) * t, B[k][1] + (T[k][1] - B[k][1]) * t, zb + h * t]; };
        const mi = mid(i), mj = mid(j);
        face([[B[i][0], B[i][1], zb], [B[j][0], B[j][1], zb], mj, mi], hint, TR_SOIL, 2 + tag);
        if (TR.tp > 0.005) face([mi, mj, [T[j][0], T[j][1], G.tz[j]], [T[i][0], T[i][1], G.tz[i]]], hint, TR_PAV, 1 + tag);
      }
      // 가시설 (JACK 1215 «파일 · 버팀대가 안 보이고 표면 재질만 → 실제 밸브실 가시설처럼»): 작은 네모 구덩이의 흔한 꼴 =
      //   벽 (토류판 · 시트파일 · 조립식 판) + 엄지말뚝 (토류벽 H-300 · 1.8 m 간격 / 조립식 = 지주 2 m) + 띠장 (H 형강 · 위에서 0.5 m · 그 아래 2 m 마다) + 모서리 버팀대 (띠장끼리 45°)
      //   가운데 가로 버팀대는 구조물 자리와 겹쳐 안 넣음 (구조물 올릴 때 해체하는 것) · 치수는 흔한 값 (내가 정함 · 구조 검토 값 아님)
      if (G.shore) {
        const sm = VC_SH_MAT[G.shore] || VC_SH_MAT.hpile, bxv = [-G.ax[1], G.ax[0]], ztop = Math.min(...G.tz);
        const inset = (p, d) => { const u = (p[0] - G.e) * G.ax[0] + (p[1] - G.n) * G.ax[1], v = (p[0] - G.e) * bxv[0] + (p[1] - G.n) * bxv[1], u2 = u - Math.sign(u) * d, v2 = v - Math.sign(v) * d;
          return [G.e + G.ax[0] * u2 + bxv[0] * v2, G.n + G.ax[1] * u2 + bxv[1] * v2]; };
        const beam = (a, b, hw, col, mat) => {                         // 네모 단면 막대 (a → b)
          const d = unit3([b[0] - a[0], b[1] - a[1], b[2] - a[2]]);
          let u = cross3(d, [0, 0, 1]);
          if (Math.hypot(u[0], u[1], u[2]) < 1e-6) u = [1, 0, 0];
          u = unit3(u);
          const v = cross3(d, u), cs = [[1, 1], [-1, 1], [-1, -1], [1, -1]].map(([p, q]) => [(u[0] * p + v[0] * q) * hw, (u[1] * p + v[1] * q) * hw, (u[2] * p + v[2] * q) * hw]);
          const at = (P, c) => [P[0] + c[0], P[1] + c[1], P[2] + c[2]];
          for (let i = 0; i < 4; i++) { const c0 = cs[i], c1 = cs[(i + 1) % 4]; face([at(a, c0), at(b, c0), at(b, c1), at(a, c1)], [c0[0] + c1[0], c0[1] + c1[1], c0[2] + c1[2]], col, mat + tag); }
          face(cs.map((c) => at(a, c)), [-d[0], -d[1], -d[2]], col, mat + tag); face(cs.map((c) => at(b, c)), d, col, mat + tag);
        };
        const W1 = B.map((q) => inset(q, 0.05));                       // 벽 면 (흙에서 5 cm 안)
        // 벽 모양 (JACK 1215 «텍스쳐만 들어가 있고 모양이 구축 안 됨 → 관로처럼»): 관로 터파기 가시설 (pitMesh shore) 과 같은 꼴 ·
        //   시트파일 = 요철 단면 (0.8 m 마다 사다리꼴) · 토류벽 = 말뚝 사이 토류판 (칸마다 나무 색 조금씩 다름) · 간이흙막이 = 2.5 m 판 + 가로 보강대 + 세로 테
        //   변마다: 흙 면 (B[i] → B[j]) 에서 안쪽으로 d · 변 따라 u · 아래 zb ~ 위 = 그 자리 땅 + up
        void W1; void sm;
        for (let i = 0; i < m; i++) {
          const j = (i + 1) % m, len = Math.hypot(B[j][0] - B[i][0], B[j][1] - B[i][1]) || 1, tx = (B[j][0] - B[i][0]) / len, ty = (B[j][1] - B[i][1]) / len;
          let ix = -ty, iy = tx;
          if (ix * (G.e - B[i][0]) + iy * (G.n - B[i][1]) < 0) { ix = -ix; iy = -iy; }       // 안쪽 (구덩이 가운데 쪽)
          const P2 = (u, d) => [B[i][0] + tx * u + ix * d, B[i][1] + ty * u + iy * d], zt = (u) => G.tz[i] + (G.tz[j] - G.tz[i]) * clamp(u / len, 0, 1);
          // 비스듬한 판 상자: (u0, d0) → (u1, d1) · 두께 ± th · z0 (바닥에서) ~ 땅 + up (z1 = 바닥에서 높이로 주면 그 높이까지)
          const sbx = (u0, d0, u1, d1, th, up, col, mat, z0, z1) => {
            const c = [P2(u0, d0 - th), P2(u1, d1 - th), P2(u1, d1 + th), P2(u0, d0 + th)], us = [u0, u1, u1, u0];
            const lo = zb + (z0 || 0), hiAt = (k) => (z1 != null ? zb + z1 : zt(us[k]) + up), cx = (c[0][0] + c[2][0]) / 2, cy = (c[0][1] + c[2][1]) / 2;
            for (let k = 0; k < 4; k++) { const k1 = (k + 1) % 4; face([[c[k][0], c[k][1], lo], [c[k1][0], c[k1][1], lo], [c[k1][0], c[k1][1], hiAt(k1)], [c[k][0], c[k][1], hiAt(k)]], [(c[k][0] + c[k1][0]) / 2 - cx, (c[k][1] + c[k1][1]) / 2 - cy, 0], col, mat + tag); }
            face(c.map((q, k) => [q[0], q[1], hiAt(k)]), [0, 0, 1], col, mat + tag);
          };
          if (G.shore === 'sheet') {
            const PT = 0.8, d0 = 0.03, d1 = SHORE_IN.sheet, prof = [[0, d0], [0.25, d0], [0.4, d1], [0.65, d1], [0.8, d0]];
            for (let k = 0; k * PT < len - 1e-6; k++) for (let q = 0; q + 1 < prof.length; q++) {
              const u0 = k * PT + prof[q][0], u1 = Math.min(k * PT + prof[q + 1][0], len);
              if (u1 - u0 < 1e-4) continue;
              const e1 = prof[q][1] + (prof[q + 1][1] - prof[q][1]) * (u1 - u0) / (prof[q + 1][0] - prof[q][0]);
              sbx(u0, prof[q][1], u1, e1, 0.008, 0.3, SH_SHEET, 11);
            }
          } else if (G.shore === 'hpile') {
            const n = Math.max(1, Math.round(len / 1.8));
            for (let k = 0; k < n; k++) { const t = 0.9 + 0.2 * (Math.abs(Math.sin((gi * 7 + i * 3 + k) * 12.9898) * 43758.5453) % 1); sbx(k * len / n + 0.02, 0.06, (k + 1) * len / n - 0.02, 0.06, 0.035, 0, [SH_WOOD[0] * t, SH_WOOD[1] * t, SH_WOOD[2] * t], 9); }
          } else {
            const n = Math.max(1, Math.ceil(len / 2.5 - 1e-6)), TH = SHORE_IN.panel, hgt = Math.min(G.tz[i], G.tz[j]) - zb;
            for (let k = 0; k < n; k++) {
              const u0 = k * len / n + 0.012, u1 = (k + 1) * len / n - 0.012;
              sbx(u0, 0.02 + TH / 2, u1, 0.02 + TH / 2, TH / 2, 0.1, SH_PANEL, 8);                                      // 판
              for (let z = 0.45; z + 0.07 < hgt; z += 0.6) sbx(u0 + 0.08, 0.02 + TH + 0.018, u1 - 0.08, 0.02 + TH + 0.018, 0.018, 0, SH_PANEL, 8, z, z + 0.07);   // 가로 보강대
              sbx(u0, 0.02 + TH + 0.022, u0 + 0.07, 0.02 + TH + 0.022, 0.022, 0.1, SH_PANEL, 8); sbx(u1 - 0.07, 0.02 + TH + 0.022, u1, 0.02 + TH + 0.022, 0.022, 0.1, SH_PANEL, 8);   // 세로 테
            }
          }
        }
        if (G.shore !== 'sheet') {                                     // 엄지말뚝 · 지주 (벽 앞 · 모서리 + 간격마다)
          const sp = G.shore === 'hpile' ? 1.8 : 2.0, hw = G.shore === 'hpile' ? 0.15 : 0.06, P1 = B.map((q) => inset(q, 0.05 + hw + 0.01));
          for (let i = 0; i < m; i++) {
            const j = (i + 1) % m, a = P1[i], b = P1[j], len = Math.hypot(b[0] - a[0], b[1] - a[1]), n = Math.max(1, Math.round(len / sp));
            const tx = (b[0] - a[0]) / (len || 1), ty = (b[1] - a[1]) / (len || 1);
            const slab = (cx, cy, ht, hn, z0, z1, col, mat) => {              // 세운 판 (벽 방향 반폭 ht · 벽 직각 반폭 hn)
              const c4 = [[1, 1], [-1, 1], [-1, -1], [1, -1]].map(([p, q]) => [cx + tx * ht * p - ty * hn * q, cy + ty * ht * p + tx * hn * q]);
              for (let u = 0; u < 4; u++) { const v = (u + 1) % 4; face([[c4[u][0], c4[u][1], z0], [c4[v][0], c4[v][1], z0], [c4[v][0], c4[v][1], z1], [c4[u][0], c4[u][1], z1]], [(c4[u][0] + c4[v][0]) / 2 - cx, (c4[u][1] + c4[v][1]) / 2 - cy, 0], col, mat + tag); }
              face(c4.map((q) => [q[0], q[1], z1]), [0, 0, 1], col, mat + tag);
            };
            for (let k = 0; k < n; k++) {
              const t = k / n, x = a[0] + (b[0] - a[0]) * t, y = a[1] + (b[1] - a[1]) * t, zt2 = G.tz[i] + (G.tz[j] - G.tz[i]) * t + 0.2;
              if (G.shore !== 'hpile') { beam([x, y, zb], [x, y, zt2], hw, SH_PANEL, 8); continue; }
              if (k === 0) { beam([x, y, zb], [x, y, zt2], 0.1, SH_HP, 10); continue; }      // 모서리 = 각형 (두 벽이 만남)
              slab(x - ty * 0.135, y + tx * 0.135, 0.15, 0.015, zb, zt2, SH_HP, 10); slab(x + ty * 0.135, y - tx * 0.135, 0.15, 0.015, zb, zt2, SH_HP, 10); slab(x, y, 0.01, 0.12, zb, zt2, SH_HP, 10);
            }
          }
        }
        const wd = G.shore === 'hpile' ? 0.05 + 0.3 + 0.15 : 0.05 + 0.15 + (G.shore === 'panel' ? 0.12 : 0.05), WL = B.map((q) => inset(q, wd));   // 띠장 중심선
        const side = Math.min(Math.hypot(WL[1][0] - WL[0][0], WL[1][1] - WL[0][1]), Math.hypot(WL[2][0] - WL[1][0], WL[2][1] - WL[1][1])), cc = Math.min(1.2, side * 0.3);
        // 1216 JACK «토류벽 보강대가 안 맞어»: ① 띠장 모서리가 중심선에서 끊겨 귀가 비었음 → 양 끝을 반폭만큼 늘려 맞물림
        //   ② 모서리 버팀대가 띠장 중심선에 걸쳐 띠장을 뚫고 나옴 → 띠장 안쪽 면 (중심선 + 반폭) 끼리 이음
        //   ③ 모서리마다 길이가 달랐음 (구조물에 가까운 모서리만 짧음) → 네 모서리 중 가장 짧은 값으로 통일
        const WH = 0.15, WI = B.map((q) => inset(q, wd + WH));           // 띠장 안쪽 면 모서리
        let cb = cc;
        for (let i = 0; i < m; i++) {
          const j = (i + 1) % m, h = (i + m - 1) % m, a = WI[i], b = WI[j], pv = WI[h];
          const l1 = Math.hypot(b[0] - a[0], b[1] - a[1]) || 1, l0 = Math.hypot(pv[0] - a[0], pv[1] - a[1]) || 1;
          // 구조물과 안 부딪히게 (JACK 1215 «사보강이 밸브실과 간섭»): 구조물 테두리 꼭짓점 중 모서리에 가장 가까운 것 (두 변 방향 거리 합) 보다 0.25 m 안쪽까지만 · 0.4 m 가 안 되면 안 넣음
          for (const q of G.out) cb = Math.min(cb, ((q[0] - a[0]) * (b[0] - a[0]) + (q[1] - a[1]) * (b[1] - a[1])) / l1 + ((q[0] - a[0]) * (pv[0] - a[0]) + (q[1] - a[1]) * (pv[1] - a[1])) / l0 - 0.25);
        }
        for (let z = ztop - 0.5; z > zb + 0.8; z -= 2.0) {              // 띠장 단
          for (let i = 0; i < m; i++) {
            const j = (i + 1) % m, a = WL[i], b = WL[j], h = (i + m - 1) % m;
            const l = Math.hypot(b[0] - a[0], b[1] - a[1]) || 1, ex = (b[0] - a[0]) / l * WH, ey = (b[1] - a[1]) / l * WH;
            beam([a[0] - ex, a[1] - ey, z], [b[0] + ex, b[1] + ey, z], WH, SH_YEL, 8 + 16);
            if (cb > 0.4) {                                              // 모서리 버팀대: 띠장 안쪽 면 모서리에서 두 변으로 cb 만큼 간 두 점을 이음
              const ai = WI[i], bi = WI[j], pi = WI[h], l1 = Math.hypot(bi[0] - ai[0], bi[1] - ai[1]) || 1, l0 = Math.hypot(pi[0] - ai[0], pi[1] - ai[1]) || 1;
              beam([ai[0] + (bi[0] - ai[0]) / l1 * cb, ai[1] + (bi[1] - ai[1]) / l1 * cb, z], [ai[0] + (pi[0] - ai[0]) / l0 * cb, ai[1] + (pi[1] - ai[1]) / l0 * cb, z], 0.1, SH_YEL, 8 + 16);
            }
          }
        }
      }
      // 기초 (JACK 1215 «밸브실의 기초가 없어»): 버림 콘크리트 (표준도 16 MPa · 0.1 m · 바닥판 + 0.1) · 윗면 + 옆면
      const F = G.fnd;
      [[zb, G.zb, VC_LEAN]].forEach(([z0, z1, col]) => {
        face(F.map((p) => [p[0], p[1], z1]), [0, 0, 1], col, 4 + tag);
        for (let i = 0; i < 4; i++) { const j = (i + 1) % 4; face([[F[i][0], F[i][1], z0], [F[j][0], F[j][1], z0], [F[j][0], F[j][1], z1], [F[i][0], F[i][1], z1]], [(F[i][0] + F[j][0]) / 2 - G.e, (F[i][1] + F[j][1]) / 2 - G.n, 0], col, 4 + tag); }
      });
    });
    return { o: o, v: Float32Array.from(VB), i: Uint32Array.from(IB) };
  }
  // 구덩이 기둥 (volMesh 고리 · 모델 면에 구멍): 굴착 윗변 + 5 cm · 바닥 0.5 m 아래 ~ 땅 위 VOL_UP (수직구 기둥과 같은 꼴)
  function vcVol(use, vtx, IB) {
    vcSync();
    VC.geo.forEach((G) => {
      if (!G || !use({ ids: [G.src] })) return;
      const q = G.top.map((p) => { const dx = p[0] - G.e, dy = p[1] - G.n, l = Math.hypot(dx, dy) || 1; return [p[0] + dx / l * 0.05, p[1] + dy / l * 0.05]; });
      const zlo = G.zx - 0.5, zhi = Math.max(G.g, ...G.tz) + VOL_UP, n = q.length, b = q.map((p) => vtx(p, zlo)), t = q.map((p) => vtx(p, zhi));
      for (let i = 1; i + 1 < n; i++) { IB.push(t[0], t[i], t[i + 1]); IB.push(b[0], b[i + 1], b[i]); }
      for (let i = 0; i < n; i++) { const i1 = (i + 1) % n; IB.push(b[i], b[i1], t[i1], b[i], t[i1], t[i]); }
    });
  }
  function vcPitPut() { meshPut(vcPitM, VC.list.length ? 'p|' + vcVer() : '', () => (VC.list.length ? vcPitBuild() : NO_MESH)); return vcPitM; }
  function vcDraw(pit) {                                                  // ug3d 고리: 불투명 (땅 위 뚜껑 · 구덩이 안 몸통) + 투시 = 땅속 몸통 반투명
    if (!TP || !VC.list.length) return;                                  // 관로 레이어를 꺼도 그림 (땅 위 뚜껑은 남음 · JACK 1215 «관로를 끄면 맨홀 뚜껑까지 없어져») — 땅속 몸통은 땅에 가려 안 보임
    meshPut(vcM, 'v|' + vcKey(), vcBuild);
    if (!vcM.n || !TT) return;
    tUse(1); gl.uniform1f(TT.u.u_nocut, 1);                             // 터파기 면과 같은 결 셰이더 (콘크리트) · 합집합 자르기는 안 함
    gl.disable(gl.STENCIL_TEST); gl.enable(gl.DEPTH_TEST); gl.depthFunc(gl.LESS); gl.depthMask(true); gl.disable(gl.BLEND);
    tOff(TT, vcM);
    gl.drawElements(gl.TRIANGLES, vcM.n, gl.UNSIGNED_INT, 0);
    if (xray && S.pipes && !pit) {                                       // 투시 = 땅 너머 몸통 반투명 (관로 레이어 켰을 때만) · 터파기를 보일 땐 안 함 — 관과 같게 구덩이 안 불투명만 (JACK 1215 «터파기 모드에서 밸브실만 반투명»: 제 앞면 위에 뒷면 · 속 면이 비쳐 겹쳐 보였음)
      gl.uniform1f(TT.u.u_alpha, OB_ALPHA);
      gl.depthFunc(gl.GREATER); gl.depthMask(false);
      gl.enable(gl.BLEND); gl.blendFuncSeparate(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA, gl.ZERO, gl.ONE);
      gl.drawElements(gl.TRIANGLES, vcM.n, gl.UNSIGNED_INT, 0);
      gl.depthFunc(gl.LESS); gl.depthMask(true); gl.disable(gl.BLEND);
    }
    gl.uniform1f(TT.u.u_nocut, 0);
  }
  // 땅 위 그림 (dcContent 고리): 구조물 바깥 테두리 + 맨홀 뚜껑 (고른 것 = 파랑)
  function vcPaint(c, px) {
    if (!S.pipes || !VC.list.length) return false;
    vcSync();
    let any = false;
    VC.geo.forEach((G, i) => {
      if (!G) return;
      c.beginPath();
      G.out.forEach((p, j) => (j ? c.lineTo(p[0] + TX, p[1] + TY) : c.moveTo(p[0] + TX, p[1] + TY)));
      c.closePath(); c.setLineDash([]);
      c.strokeStyle = 'rgba(8, 10, 14, 0.6)'; c.lineWidth = 3.4 * px; c.stroke();
      c.strokeStyle = i === VC.sel ? '#2f81f7' : '#c9ccd2'; c.lineWidth = 1.7 * px; c.stroke();
      c.beginPath(); c.arc(G.e + TX, G.n + TY, Math.max(G.lid, 2 * px), 0, 2 * Math.PI);
      c.fillStyle = 'rgb(38, 41, 46)'; c.fill(); c.strokeStyle = 'rgb(148, 153, 160)'; c.lineWidth = Math.max(0.05, px); c.stroke();
      any = true;
    });
    return any;
  }
  // ---- 넣기 · 고치기 · 저장
  function vcText() { vcSync(); return 'window.RV_VALVES = ' + JSON.stringify({ version: 1, crs: P.crs || 'EPSG:5186', valves: VC.list }) + ';\n'; }   // vcSync = 자리 좌표 x · y 를 지금 자리로
  // 관 자르기 (pipeCut 고리): 자른 점 s 뒤의 밸브실 = 뒤 조각 (새 번호 nb · s − 자른 s) · 되돌리기 기록 (마지막 ED.undo) 에 밸브실 앞뒤를 붙임
  function vcOnCut(src, nb, s) {
    const before = JSON.stringify(VC.list);
    VC.list.forEach((v) => { if (v.src === src && v.s > s) { v.src = nb; v.s = round(v.s - s, 3); } });
    const after = JSON.stringify(VC.list);
    if (after === before) return;
    vcChanged(false);                                                    // 되돌리기 = hxNote 가 관 자르기 칸에 함께 붙임
  }
  function vcSaveSoon() { if (!vcHost()) return; clearTimeout(VC.saveT); VC.saveT = setTimeout(vcFlush, 800); }
  function vcFlush() {
    if (!VC.saveT) return Promise.resolve(null);
    clearTimeout(VC.saveT); VC.saveT = 0; VC.saves++;
    return hostCall('save_valves', vcText()).then((r) => {
      if (!r || r.ok === false) toast('밸브실 저장 안 됨' + (r && r.msg ? ' · ' + r.msg : ''));
      return r;
    }, (e) => { toast('밸브실 저장 안 됨 · ' + errText(e).slice(0, 80)); return null; });
  }
  function vcDefs() { const d = lsGet(VC_KEY); return Object.assign({}, VC_DEF, d && typeof d === 'object' ? d : {}); }
  function vcChanged(keepDef) {
    VC.gen++; hxNote('vc');
    const v = VC.list[VC.sel];
    if (keepDef !== false && v) { const d = {}; Object.keys(VC_DEF).forEach((k) => { d[k] = v[k]; }); lsSet(VC_KEY, d); }   // 새 밸브실 = 마지막으로 쓴 값
    vcSaveSoon(); vcUI();
    if (VC.pop >= 0) vcPopUI();
    if (QT.on) qtyUI();
    redraw();
  }
  function vcName() { let k = 0; VC.list.forEach((v) => { const m = /(\d+)\s*$/.exec(v.name); if (m) k = Math.max(k, Number(m[1])); }); return '밸브실 ' + (k + 1); }
  function vcAdd(src, s) {
    const L = lines.find((q) => q.src === src);
    if (!L) return -1;
    const old = VC.list.findIndex((v) => v.src === src && !VC.bad.has(v.id) && Math.abs(v.s - s) <= 0.5);   // 같은 관 0.5 m 안 = 새로 안 만들고 그것을 고름
    if (old >= 0) { VC.sel = old; VC.sig = ''; vcUI(); redraw(); return old; }
    // 초안 = 그 관경의 표준도 (사각 · 도로구간 · 관 방향) · 굴착 설정 (여유폭 · 비탈 · 가시설) 은 마지막으로 쓴 값
    const sd = vcStd(L.dia);
    const v = vcClean(Object.assign({}, vcDefs(), { shape: 'rect', ori: 'pipe', w: sd.W, l: sd.L, wall: sd.road[0], h: null, ts: null, tb: null, toe: null, road: true, off: 0,
      id: 'v' + Date.now().toString(36) + VC.list.length, name: vcName(), src: src, s: clamp(s, 0, L.len), depth: null }), VC.list.length);
    VC.list.push(v); VC.sel = VC.list.length - 1;
    vcChanged(false);
    toast(v.name + ' · ' + (L.label || dTxt(L.dia)) + ' · 표준도 ' + sd.name + (sd.fit ? '' : ' (표 밖)'));
    return VC.sel;
  }
  function vcSet(patch, i) {
    i = i == null ? VC.sel : i;
    const v = VC.list[i], n = v && vcClean(Object.assign({}, v, patch), i);
    if (!n || JSON.stringify(n) === JSON.stringify(v)) return;
    VC.list[i] = n; VC.sel = i;
    vcChanged();
  }
  function vcDel(i) {
    if (!VC.list[i]) return;
    VC.list.splice(i, 1);
    if (VC.pop === i) vcPopClose(); else if (VC.pop > i) VC.pop--;
    VC.sel = VC.sel === i ? -1 : VC.sel > i ? VC.sel - 1 : VC.sel;
    vcChanged(false);
  }
  function vcArm(on) {
    on = !!on && vcCan();
    if (on && !lines.length) { toast('관로 없음'); on = false; }
    if (on) { if (WLK.on || WLK.arm) wkStop(); if (ED.on) edMode(false); if (OP.arm) obArm(false); if (SH.arm || SH.a) shCancel(); if (MS.kind) msClear(); if (!S.pipes) setPipes(true); cardHide(); }
    VC.arm = on; VC.hov = null;
    setOn($('vcAdd'), on);
    cv.classList.toggle('vcArm', on);
    if (on) toast('관로 위 누르기 · Esc = 끝');
  }
  // 화면 (x, y) 에서 가장 가까운 신설 관로 위 점 (16 px 안) → { L, k, t, s, e, n, g } · 없으면 null — 찍기 · 가이드점이 같은 셈
  function vcPick(x, y) {
    if (!S.pipes) return null;
    let best = null;
    for (const L of lines) { const r = viewPick(L, x, y); if (r && r.d <= 16 && (!best || r.d < best.r.d)) best = { L: L, r: r }; }
    if (!best) return null;
    const L = best.L, k = best.r.k, t = best.r.t, P = L.pts;
    return { L: L, k: k, t: t, s: L.cum[k] + (L.cum[k + 1] - L.cum[k]) * t, e: P[k * 3] + (P[k * 3 + 3] - P[k * 3]) * t, n: P[k * 3 + 1] + (P[k * 3 + 4] - P[k * 3 + 1]) * t,
      g: gAt(L, k) + (gAt(L, k + 1) - gAt(L, k)) * t, zc: zcAt(L, k) + (zcAt(L, k + 1) - zcAt(L, k)) * t };
  }
  function vcTap(x, y) {                                                 // 찍기: 신설 관로 중심선 (땅 위 선 · 터파기 · 투시 = 관 중심) 가까이 = 가이드점 자리에
    if (!S.pipes) return false;                                          // 관로 보기 끔 = 안 찍힘
    const h = vcPick(x, y);
    if (!h) { toast('관로 위만'); return false; }
    VC.hov = null;
    vcAdd(h.L.src, h.s);
    return true;
  }
  // 가이드점 (JACK 1215 «밸브실 찍을 때 관로 위에 가이드점 · 보일 때 누르면 그 자리에»): 찍는 중 마우스 가까운 관 위 점 = 초록 고리 + 관 이름 · 측점
  function vcHover(x, y) {
    const h = vcPick(x, y), was = VC.hov;
    VC.hov = h;
    if (!!h !== !!was || (h && was && (h.L !== was.L || Math.abs(h.s - was.s) > 0.02))) redraw();
  }
  function vcGuideOv() {
    const h = VC.arm ? VC.hov : null;
    if (!h) return;
    const s = toScr(h.e, h.n, S.depth || xray ? h.zc : h.g) || toScr(h.e, h.n, h.g);
    if (!s) return;
    ov.beginPath(); ov.arc(s[0], s[1], 9, 0, 2 * Math.PI);
    ov.strokeStyle = 'rgba(8, 10, 14, 0.75)'; ov.lineWidth = 5; ov.stroke();
    ov.strokeStyle = '#7ee787'; ov.lineWidth = 2.6; ov.stroke();
    ov.beginPath(); ov.arc(s[0], s[1], 3, 0, 2 * Math.PI); ov.fillStyle = '#7ee787'; ov.fill();
    msTag('밸브실 · ' + (h.L.base || h.L.label || dTxt(h.L.dia)) + ' · ' + h.s.toFixed(1) + ' m', s[0], s[1] - 24, '#7ee787');
  }
  function vcAt(x, y) {                                                  // 화면 (x, y) 에 가까운 밸브실 (뚜껑 14 px · 큰 밸브실 = 바깥 반폭 안)
    vcSync();
    let best = -1, bd = Infinity;
    VC.geo.forEach((G, i) => {
      if (!G) return;
      const s = toScr(G.e, G.n, G.g), s2 = toScr(G.e + Math.min(G.W, G.Lo) / 2, G.n, G.g);
      if (!s) return;
      const d = Math.hypot(s[0] - x, s[1] - y), lim = Math.max(14, s2 ? Math.hypot(s2[0] - s[0], s2[1] - s[1]) : 0);
      let hit = d <= lim;
      if (!hit) {                                                        // 몸체 (JACK 1215 «맨홀 부분만 잡힘 → 객체 몸체도»): 땅 위 테두리 안 · 터파기 / 투시로 몸통이 보일 땐 옆면 · 바닥 테두리 안도
        const inQ = (q) => { if (q.some((p) => !p)) return false; let w = false; for (let a = 0, b = q.length - 1; a < q.length; b = a++) { const A = q[a], B = q[b]; if ((A[1] > y) !== (B[1] > y) && x < (B[0] - A[0]) * (y - A[1]) / (B[1] - A[1]) + A[0]) w = !w; } return w; };
        const tp = G.out.map((p) => toScr(p[0], p[1], G.g));
        hit = inQ(tp);
        if (!hit && (xray || S.depth)) { const bt = G.out.map((p) => toScr(p[0], p[1], G.zb)); hit = inQ(bt); for (let a = 0; !hit && a < tp.length; a++) { const b = (a + 1) % tp.length; hit = inQ([tp[a], tp[b], bt[b], bt[a]]); } }
      }
      if (hit && d < bd) { bd = d; best = i; }
    });
    return best;
  }
  function vcDblTap(x, y) {                                              // 터치 두 번 탭 = 작은 창
    const now = performance.now(), t = VC.tap;
    VC.tap = { x: x, y: y, t: now };
    if (!t || now - t.t > 350 || Math.hypot(x - t.x, y - t.y) > 25 || !S.pipes || !vcCan()) return false;
    const i = vcAt(x, y);
    if (i < 0) return false;
    VC.tap = null; vcPopOpen(i, x, y);
    return true;
  }
  const vcDim = (v) => (v.shape === 'rect' ? '사각 ' + vf(v.w) + '×' + vf(v.l) : '원형 Ø' + vf(v.dia));
  // 숫자 줄 (gdNumRow) · 값 칸 되쓰기 목록 [칸, 지금 값]
  function vcNum(box, list, id, name, step, k, lim, get, title) {
    const inp = gdNumRow(box, id, name, step, k === 'n' ? '' : 'm', title || name, get(), (x) => vcSet({ [k]: x }, list === VC.popIn ? VC.pop : VC.sel), lim, true, get);
    list.push([inp, get]);
    return inp;
  }
  function vcInFill(list) { list.forEach(([inp, get]) => { if (document.activeElement !== inp) { const x = get(), t = x == null ? '' : String(round(x, 3)); if (t && inp.value !== t) inp.value = t; } }); }
  function vcSetUI() {
    const box = $('vcSet'), v = VC.list[VC.sel], G = VC.geo[VC.sel];
    if (!v || !vcCan() || VC.open !== v.id) { box.hidden = true; VC.setK = ''; return; }   // 접힘 = 고른 밸브실의 ▾ 를 안 폈음
    box.hidden = false;
    const sk = [VC.sel, v.id, v.shape, v.dig, v.shore, !!G].join(':');
    if (VC.setK !== sk) {
      VC.setK = sk; VC.setIn = [];
      box.textContent = '';
      const cur = () => VC.list[VC.sel], eff = (k) => () => { const c = cur(), g = VC.geo[VC.sel]; if (!c) return null; if (k === 'depth') return c.depth != null ? c.depth : g ? g.auto : null; if (k === 'n') return c.n != null ? c.n : TR.n;
        if (k === 'h' || k === 'ts' || k === 'tb' || k === 'toe') return c[k] != null ? c[k] : g ? g[{ h: 'hin', ts: 'ts', tb: 'tbs', toe: 'toe' }[k]] : null; return c[k]; };
      const stdOf = () => { const c = cur(), Lp = c && lines.find((q) => q.src === c.src); return Lp ? vcStd(Lp.dia) : null; };
      box.appendChild(rvChips('모양', [['vcRound', '원형', () => vcSet({ shape: 'round', kind: '' })], ['vcRect', '사각', () => vcSet({ shape: 'rect', kind: '' })],
        ['vcSteel', '철재', () => vcSet({ shape: 'rect', kind: 'steel' }), '철재 밸브실 (파랑 · 치수는 사각과 같게 조절)'], ['vcPanel', '복합패널', () => vcSet({ shape: 'rect', kind: 'cpanel' }), '복합패널 밸브실 (짙은 회색 · 치수는 사각과 같게 조절)']]));
      if (v.shape === 'rect') box.appendChild(rvChips('구간', [['vcGen', '일반', () => { const sd = stdOf(); vcSet(Object.assign({ road: false, ts: null, tb: null }, sd ? { wall: sd.gen[0] } : {})); }, '표준도 일반구간 두께'],
        ['vcRoad', '도로', () => { const sd = stdOf(); vcSet(Object.assign({ road: true, ts: null, tb: null }, sd ? { wall: sd.road[0] } : {})); }, '표준도 도로구간 두께']]));
      void 0;
      box.appendChild(rvChips('굴착', [['vcSlope', '사면', () => vcSet({ dig: 'slope', shore: false }), '사면 (1:n) · 위로 벌어짐'], ['vcVert', '직각', () => vcSet({ dig: 'vert' }), '직각 굴착']]));
      box.appendChild(rvChips('가시설', [['vcShN', '없음', () => vcSet({ shore: false })]].concat(SHORE_T.map((t) => ['vcSh_' + t, { panel: '간이흙막이', hpile: '토류벽', sheet: '시트파일' }[t], () => vcSet({ shore: t, dig: 'vert' }), SHORE_NAME[t] + ' (둘레 × 깊이)'])), '직각 굴착일 때 선택'));
      const grid = document.createElement('div'); grid.className = 'vcGrid';
      if (v.shape === 'rect') { vcNum(grid, VC.setIn, 'vc_w', '가로 (안)', 0.1, 'w', VC_LIM.w, eff('w'), '안치수 · 관에 직각'); vcNum(grid, VC.setIn, 'vc_l', '세로 (안)', 0.1, 'l', VC_LIM.l, eff('l'), '안치수 · 관 방향');
        vcNum(grid, VC.setIn, 'vc_off', '좌우 이동', 0.1, 'off', VC_LIM.off, eff('off'), '관 중심 → 밸브실 중심 · + = 관 진행 방향 오른쪽 · − = 왼쪽'); }
      else vcNum(grid, VC.setIn, 'vc_dia', '안지름', 0.1, 'dia', VC_LIM.dia, eff('dia'));
      vcNum(grid, VC.setIn, 'vc_wall', '벽 두께', 0.05, 'wall', VC_LIM.wall, eff('wall'));
      if (v.shape === 'rect') {
        vcNum(grid, VC.setIn, 'vc_h', '안 높이', 0.1, 'h', VC_LIM.h, eff('h'), '바닥 슬래브 윗면 → 윗슬래브 아랫면');
        vcNum(grid, VC.setIn, 'vc_ts', '윗슬래브', 0.05, 'ts', VC_LIM.ts, eff('ts'), '윗슬래브 두께');
        vcNum(grid, VC.setIn, 'vc_tb', '바닥 슬래브', 0.05, 'tb', VC_LIM.tb, eff('tb'), '바닥 슬래브 두께');
        vcNum(grid, VC.setIn, 'vc_toe', '바닥판 내밈', 0.05, 'toe', VC_LIM.toe, eff('toe'), '벽 바깥 → 바닥판 끝');
      }
      vcNum(grid, VC.setIn, 'vc_depth', '깊이', 0.1, 'depth', VC_LIM.depth, eff('depth'), '땅 → 구조물 바닥 (버림 콘크리트 ' + VC_BASE.lean + ' m 는 그 아래)');
      const ab = document.createElement('button'); ab.type = 'button'; ab.id = 'vcAuto'; ab.className = 'pb2'; ab.textContent = '깊이 자동'; ab.title = v.shape === 'rect' ? '큰 쪽: 관 바닥 − 0.4 m − 바닥 슬래브 · 표준 (땅 0.25 + 윗슬래브 + 안 높이 + 바닥 슬래브)' : '깊이 = 그 자리 관 바닥 − 0.3 m 까지';
      ab.addEventListener('click', () => vcSet({ depth: null }));
      grid.appendChild(ab);
      if (v.shape === 'rect') {
        const sb = document.createElement('button'); sb.type = 'button'; sb.id = 'vcStd'; sb.className = 'pb2'; sb.textContent = '표준도 값'; sb.title = '그 관경의 제수밸브실 표준도 치수로 되돌림';
        sb.addEventListener('click', () => { const sd = stdOf(), c = cur(); if (sd && c) vcSet({ w: sd.W, l: sd.L, wall: (c.road ? sd.road : sd.gen)[0], h: null, ts: null, tb: null, toe: null, depth: null }); });
        grid.appendChild(sb);
      }
      vcNum(grid, VC.setIn, 'vc_margin', '여유폭', 0.1, 'margin', VC_LIM.margin, eff('margin'), '구조물 바깥 → 굴착 바닥 끝');
      if (v.dig === 'slope' && !v.shore) vcNum(grid, VC.setIn, 'vc_n', '기울기 1:n', 0.1, 'n', VC_LIM.n, eff('n'), '사면 기울기 (기본 = 터파기 설정 값)');
      box.appendChild(grid);
      const info = document.createElement('div'); info.className = 'vcInfo'; info.id = 'vcInfo';
      const warn = document.createElement('div'); warn.className = 'vcWarn'; warn.id = 'vcWarn';
      box.append(info, warn);
    }
    vcInFill(VC.setIn);
    const on = (id, x) => { const b = $(id); if (b) setOn(b, x); };
    on('vcRound', v.shape === 'round'); on('vcRect', v.shape === 'rect' && !v.kind); on('vcSteel', v.kind === 'steel'); on('vcPanel', v.kind === 'cpanel'); on('vcGen', !v.road); on('vcRoad', v.road);
    on('vcSlope', v.dig === 'slope' && !v.shore); on('vcVert', v.dig === 'vert' || v.shore); on('vcShN', !v.shore); SHORE_T.forEach((t) => on('vcSh_' + t, v.shore === t)); on('vcAuto', v.depth == null);
    ['vcShN'].concat(SHORE_T.map((t) => 'vcSh_' + t)).forEach((id) => { const b = $(id); if (b) b.disabled = v.dig !== 'vert'; });   // 가시설 = 직각 굴착일 때만 고름
    const it = !G ? '관 없음 · 셈에서 뺌' : '굴착 ' + vf(G.cut, 1) + ' m³ (구덩이 ' + vf(G.V, 1) + ' − 관로 겹침 ' + vf(G.ov, 1) + ') · 되메우기 ' + vf(G.fill, 1) + ' m³' +
      (G.shore ? ' · ' + SHORE_NAME[G.shore] + ' ' + vf(G.sh, 1) + ' m²' : '') + ' · 버림 콘크리트 ' + vf(G.lean, 2) + ' m³ · 바닥 EL ' + vf(G.zb) + (v.shape === 'rect' ? ' · 표준도 ' + G.std : '');
    if ($('vcInfo').textContent !== it) $('vcInfo').textContent = it;
    const wt = G && G.warn ? '⚠ 직각 ' + VC_SHORE_H + ' m 넘음 · 가시설 없음' : '';
    if ($('vcWarn').textContent !== wt) $('vcWarn').textContent = wt;
  }
  // ▾ (줄의 × 앞) = 그 밸브실 세부설정 펴고 접기 · open = true 면 늘 펼침 (3D 에서 밸브실 누르기)
  function vcFold(i, open) {
    const v = VC.list[i];
    if (!v) return;
    const on = open != null ? !!open : !(VC.open === v.id && VC.sel === i);
    VC.sel = i; VC.open = on ? v.id : ''; VC.sig = ''; VC.setK = '';
    vcUI(); redraw();
    const b = $('vcSet');
    if (on && b && !b.hidden && b.scrollIntoView) b.scrollIntoView({ block: 'nearest' });
  }
  function vcUI() {
    const box = $('vcList');
    if (!box) return;
    vcSync();
    if (VC.arm && (OP.arm || ED.on || MS.kind || SH.arm || !S.pipes)) vcArm(false);   // 다른 그리기 도구 · 관로 보기 끔 = 찍기 끝
    if ($('vcAdd').hidden !== !vcCan()) $('vcAdd').hidden = !vcCan();
    const sig = VC.list.map((v, i) => [v.id, v.name, v.src, vcDim(v), VC.geo[i] ? VC.geo[i].label : VC.bad.has(v.id) ? '!' : '-'].join(':')).join('|') + '#' + VC.sel + '#' + VC.open;
    if (sig !== VC.sig) {
      VC.sig = sig;
      box.textContent = '';
      VC.list.forEach((v, i) => {
        const G = VC.geo[i], row = document.createElement('div');
        row.className = 'shRow vcRow' + (i === VC.sel ? ' sel' : '') + (G ? '' : ' off');
        row.style.setProperty('--c', '#2f81f7');
        row.dataset.i = String(i);
        const go = document.createElement('button');
        go.type = 'button'; go.className = 'shGo'; go.title = '고르기 · 그쪽 보기';
        go.textContent = v.name + ' · ' + (G ? G.label : VC.bad.has(v.id) ? '⚠ 관 확인' : '관 없음') + ' · ' + vcDim(v);
        go.addEventListener('click', () => { VC.sel = i; VC.sig = ''; vcUI(); const g = VC.geo[i]; if (g) goTo(g.e, g.n, g.g); redraw(); });
        row.appendChild(go);
        if (vcCan()) {
          const fo = document.createElement('button'), opn = VC.open === v.id && i === VC.sel;   // ▾ = 세부설정 펴고 접기 (× 앞 · JACK 1221)
          fo.type = 'button'; fo.className = 'vcFold' + (opn ? ' on' : ''); fo.title = opn ? '세부설정 접기' : '세부설정 펼치기'; fo.setAttribute('aria-expanded', opn ? 'true' : 'false'); fo.textContent = '▾';
          fo.addEventListener('click', () => vcFold(i));
          row.appendChild(fo);
          const del = document.createElement('button');
          del.type = 'button'; del.className = 'shDel'; del.title = '지우기'; del.setAttribute('aria-label', '밸브실 지우기'); del.textContent = '×';
          del.addEventListener('click', () => vcDel(i));
          row.appendChild(del);
        }
        box.appendChild(row);
      });
    }
    vcSetUI();
  }
  // 작은 창 (두 번 누르기 · 점 지장물 창과 같은 꼴 · 모양 · 치수 · 깊이만)
  function vcPopClose() { VC.pop = -1; VC.popK = ''; $('vcPop').hidden = true; }
  function vcPopOpen(i, x, y) {
    if (!VC.list[i] || !vcCan()) return;
    cardHide();                                                          // 관 카드와 함께 뜨지 않게
    VC.pop = i; VC.sel = i; VC.popK = '';
    vcPopUI(); vcUI(); redraw();
    const r = cv.getBoundingClientRect(), pop = $('vcPop');
    pop.style.left = clamp(r.left + x + 18, 8, innerWidth - 260) + 'px';
    pop.style.top = clamp(r.top + y - 40, 8, innerHeight - 240) + 'px';
  }
  function vcPopUI() {
    const v = VC.list[VC.pop], box = $('vcPopBody');
    if (!v) { vcPopClose(); return; }
    $('vcPop').hidden = false;
    const pk = VC.pop + ':' + v.id + ':' + v.shape;
    if (VC.popK !== pk) {
      VC.popK = pk; VC.popIn = [];
      $('vcPopName').textContent = v.name;
      box.textContent = '';
      const seg = document.createElement('div'); seg.className = 'obSeg';
      [['round', '원형'], ['rect', '사각']].forEach(([k, t]) => {
        const b = document.createElement('button'); b.type = 'button'; b.dataset.k = k; b.textContent = t; b.className = v.shape === k ? 'on' : '';
        b.addEventListener('click', () => vcSet({ shape: k }, VC.pop));
        seg.appendChild(b);
      });
      box.appendChild(seg);
      const grid = document.createElement('div'); grid.className = 'obGrid';
      const get = (k) => () => { const c = VC.list[VC.pop], g = VC.geo[VC.pop]; return !c ? null : k === 'depth' ? (c.depth != null ? c.depth : g ? g.auto : null) : c[k]; };
      if (v.shape === 'rect') { vcNum(grid, VC.popIn, 'vpW', '가로', 0.1, 'w', VC_LIM.w, get('w')); vcNum(grid, VC.popIn, 'vpL', '세로', 0.1, 'l', VC_LIM.l, get('l')); }
      else vcNum(grid, VC.popIn, 'vpDia', '지름', 0.1, 'dia', VC_LIM.dia, get('dia'));
      vcNum(grid, VC.popIn, 'vpH', '높이', 0.1, 'depth', VC_LIM.depth, get('depth'), '땅 → 바닥');
      box.appendChild(grid);
    }
    vcInFill(VC.popIn);
  }
  (function vcLoad(D) {                                                  // data/valves.js (없어도 됨)
    (D && Array.isArray(D.valves) ? D.valves : []).forEach((q, i) => { const v = vcClean(q, i); if (v) VC.list.push(v); });
    vcRelink();
  })(window.RV_VALVES);
  $('vcAdd').addEventListener('click', () => vcArm(!VC.arm));
  $('vcPopX').addEventListener('click', vcPopClose);
  { const homeVc = beforeHome; beforeHome = () => Promise.all([homeVc(), vcFlush()]); }
  window.addEventListener('pagehide', () => { if (VC.saveT) vcFlush(); });
  // 시험 고리 (window.__map3d.vc)
  function vcTest() {
    return { list: () => JSON.parse(JSON.stringify(VC.list)), add: vcAdd, set: (i, p) => vcSet(p, i), del: vcDel, sel: () => VC.sel, arm: vcArm, armed: () => VC.arm, tap: vcTap, at: vcAt, fold: vcFold, open: () => VC.open,
      geo: (i) => { vcSync(); const G = VC.geo[i]; return G ? JSON.parse(JSON.stringify(G)) : null; }, tris: () => vcM.n / 3, pitTris: () => vcPitM.n / 3, feet: vcFeet,
      cutN: () => { cutSync(); return CUT.pits || 0; }, text: vcText, saves: () => VC.saves, saveT: () => !!VC.saveT, flush: vcFlush, pop: () => VC.pop, popOpen: vcPopOpen,
      scr: (i) => { vcSync(); vwNow(); const G = VC.geo[i]; return G ? toScr(G.e, G.n, G.g) : null; }, defs: vcDefs, bad: () => [...VC.bad],
      load: (D) => { VC.list = []; VC.sel = -1; vcPopClose(); (D && Array.isArray(D.valves) ? D.valves : []).forEach((q, i) => { const v = vcClean(q, i); if (v) VC.list.push(v); }); vcRelink(); vcChanged(false); return VC.list.length; } };
  }

  // ---------------------------------------------------------------- AI 부대공 (JACK 1126 · 연석 · 석축 · 보도 · 포장 → 사람 확인 → 임시점용 안 수량)
  // 자료 = data/ai_budae.js (window.RV_AI · 엔진 도우미와 정한 꼴 version 1) · pts = 3D 화면 좌표 (매핑 원점 기준 · origin 이 매핑 원점과 다르면 그 차이만큼 옮김)
  // 화면: 종류 단추 (보이기 · 개수) · 후보 목록 (확인 안 한 것 → 360 과 어긋난 것 → 신뢰도 낮은 것 먼저 · 차례는 열 때 · 읽을 때 · 종류 바꿀 때만 다시 정함 = 누르는 동안 줄이 안 뜀)
  //       줄 = 종류 · 길이/넓이 · 신뢰도 · 상태 / [맞음] [아님] [종류 (같은 꼴 안에서)] [사진 (360)] · 누르면 그 자리로 + 강조
  // 겹침: 땅 위 그림 (선 = 연석 · 석축 · 면 = 반투명) + 석축 높이 면 (pts = 석축 밑 선 → + height · 반투명 그물) · 아님 = 옅은 점선 · 맞음 = 진하게
  // 수량 «부대공»: 임시점용 테두리 (trSecGet = 화면 그림과 같은 띠 · 칸마다 관 번호 SR) 칸을 세모 둘로 나눠 후보와 겹침 (선 = 안 길이 · 면 = 겹친 넓이) · 아님 뺌
  // 저장 = 프로그램 ai_save(project, data) (0.8 초 모아 · 처음 화면 갈 때 · 닫을 때) · 브라우저 (웹 공유) = 보기만 (확인 단추 없음)
  // (JACK 1214) unk = 임시점용 안 인식 안 된 넓이 («미확인» · 종류를 고르면 그 종류 · 맞음 / «해당 없음» = 아님 · 고르기 전엔 수량에 안 들어감)
  //   직접 입력 = kind 'manual' · 도형 없음 · qty (연석 · 석축 m · 포장 m²) · attrs.pipe (관 번호 · 없으면 첫 관) · 늘 맞음 (수량에 들어감)
  // (JACK 1216) etc = 사람이 이름을 쳐 넣은 것 (attrs.name · 넓이 또는 길이) · attrs.drawn = 화면에 그려 넣은 것 (겹치면 그린 것이 이김)
  const AI_T = ['curb', 'wall', 'sidewalk', 'asphalt', 'concrete', 'unpaved', 'etc', 'unk'];
  const AI_AREA = ['sidewalk', 'asphalt', 'concrete', 'unpaved'];
  const AI_MAN_T = ['curb', 'wall', 'sidewalk', 'asphalt', 'concrete', 'unpaved'];
  const AI_COL = { curb: '#f43f5e', wall: '#a855f7', sidewalk: '#22c55e', asphalt: '#3b82f6', concrete: '#eab308', unpaved: '#b45309', etc: '#14b8a6', unk: '#94a3b8' };
  const AI_LINE = new Set(['curb', 'wall']);
  const AI_ST = { ai: '확인 전', ok: '맞음', no: '아님' };
  const AI_VIS_KEY = 'rv_ai:vis:' + KEY0, AI_360_KEY = 'rv_ai360:' + KEY0, AI_ROWS = 300;
  const BD_Q = [['bd_curb', '연석', 'm'], ['bd_wall', '석축', 'm'], ['bd_wallA', '석축', 'm²'], ['bd_sidewalk', '보도블록', 'm²'], ['bd_asphalt', '아스팔트', 'm²'],
    ['bd_concrete', '콘크리트', 'm²'], ['bd_unpaved', '비포장', 'm²'], ['bd_etc', '기타', 'm²'], ['bd_etcL', '기타', 'm']];
  const AI = { data: null, feats: [], byId: new Map(), man: [], gen: 0, lgen: 0, openN: 0, sel: null, vis: {}, sig: '', ordK: '', order: [], kBuilt: false, bb: null, bbK: '',
    name: { curb: '연석', wall: '석축', sidewalk: '보도블록', asphalt: '아스팔트', concrete: '콘크리트', unpaved: '비포장', etc: '기타', unk: '미확인' }, saveT: 0, p360: '', phBad: false, job: null };
  (function () { const v = lsGet(AI_VIS_KEY) || {}; AI_T.forEach((k) => { AI.vis[k] = v[k] !== false; }); })();
  const aiNm = (f) => (f.cls === 'etc' && f.attrs && f.attrs.name ? String(f.attrs.name) : AI.name[f.cls]);   // 화면 이름 (쳐 넣은 이름)
  const aiFit = (F) => F.f.cls === 'etc' || F.line === AI_LINE.has(F.f.cls);
  const aiSt = (F) => (F.f.status === 'ok' || F.f.status === 'no' ? F.f.status : 'ai');
  const aiMis = (F) => F.f.cls !== 'unk' && !!(AI.data && AI.data.src360) && !(Array.isArray(F.f.src) && F.f.src.indexOf('360') >= 0);   // 360 을 함께 봤는데 360 이 못 찾음
  const aiAny = () => !!AI.data;
  // 임시점용 영역에 걸린 후보만 보임 · 셈 (JACK 1127 «관로를 불러왔을 때 · 터파기 임시점용 영역에 걸렸을 경우만»)
  //   영역 = 화면 임시점용 띠 (trSecGet · 수량과 같은 칸) · 석축 위 · 아래 선은 짝 (attrs.pair) 하나라도 걸리면 둘 다 · 관로 없음 = 아무것도 안 보임
  const AIZ = { of: null, lgen: -1, set: new Set(), ver: 0 };
  function aiZone() {
    const T3 = lines.length ? trSecGet() : null;
    const vcv = VC.list.length ? vcVer() : '';                           // 밸브실 굴착 자리 (aiFootCells)
    if (AIZ.of === T3 && AIZ.lgen === AI.lgen && AIZ.vc === vcv) return AIZ.set;
    AIZ.of = T3; AIZ.lgen = AI.lgen; AIZ.vc = vcv; AIZ.ver++;
    const set = new Set(), pairs = new Set();
    if (T3 && AI.feats.length) {
      for (const T of T3) {
        const pt = (k, sg) => [T.E[k] + T.LX[k] * T.WV[k] * sg + TX, T.N[k] + T.LY[k] * T.WV[k] * sg + TY];
        for (let j = 0; j + 1 < T.m; j++) {
          if (Math.abs(T.E[j + 1] - T.E[j]) + Math.abs(T.N[j + 1] - T.N[j]) < 1e-9) continue;
          const Q = [pt(j, 1), pt(j + 1, 1), pt(j + 1, -1), pt(j, -1)];
          const bx0 = Math.min(Q[0][0], Q[1][0], Q[2][0], Q[3][0]), bx1 = Math.max(Q[0][0], Q[1][0], Q[2][0], Q[3][0]);
          const by0 = Math.min(Q[0][1], Q[1][1], Q[2][1], Q[3][1]), by1 = Math.max(Q[0][1], Q[1][1], Q[2][1], Q[3][1]);
          let tris = null;
          for (const F of AI.feats) {
            if (set.has(F.id) || F.bb[2] < bx0 || F.bb[0] > bx1 || F.bb[3] < by0 || F.bb[1] > by1) continue;
            tris = tris || quadTris(Q);
            if (tris.some((tq) => (F.line ? lineInTri(F.P, tq) : clipArea(F.P, tq)) > 1e-9)) { set.add(F.id); if (F.f.attrs && F.f.attrs.pair) pairs.add(String(F.f.attrs.pair)); }
          }
        }
      }
      for (const fc of aiFootCells()) {                                  // 추진 수직구 바닥 자리도 터파기 영역 (1127)
        for (const F of AI.feats) {
          if (set.has(F.id) || F.bb[2] < fc.bb[0] || F.bb[0] > fc.bb[2] || F.bb[3] < fc.bb[1] || F.bb[1] > fc.bb[3]) continue;
          if (fc.tris.some((tq) => (F.line ? lineInTri(F.P, tq) : clipArea(F.P, tq)) > 1e-9)) { set.add(F.id); if (F.f.attrs && F.f.attrs.pair) pairs.add(String(F.f.attrs.pair)); }
        }
      }
      if (pairs.size) for (const F of AI.feats) if (F.f.attrs && F.f.attrs.pair && pairs.has(String(F.f.attrs.pair))) set.add(F.id);
    }
    AIZ.set = set;
    return set;
  }
  // 추진 수직구 바닥 자리 → AI 셈 칸 (세계 좌표 · 볼록 다각형 = 부채꼴 세모 · 관 번호)
  function aiFootCells() {
    return rvFeet().concat(vcFeet()).map((f) => {                         // + 밸브실 굴착 윗변 (aiZonePolys 와 같게)
      const Q = f.P.map((p) => [p[0] + TX, p[1] + TY]), tris = [];
      for (let i = 1; i + 1 < Q.length; i++) tris.push(triOf(Q[0], Q[i], Q[i + 1]));
      const xs = Q.map((p) => p[0]), ys = Q.map((p) => p[1]);
      return { src: f.src, tris: tris, bb: [Math.min(...xs), Math.min(...ys), Math.max(...xs), Math.max(...ys)] };
    });
  }
  const aiInZ = (F) => aiZone().has(F.id) && (F.f.cls === 'wall' || aiInMeas(F) >= (F.f.cls === 'unk' ? 0.3 : F.f.attrs && F.f.attrs.cand && aiSt(F) === 'ai' ? 1 : 0.05));   // 살짝 스친 것 («0.0 m²») 은 뺌 (JACK 1216)
  // 임시점용 칸 (볼록 · 반시계 · 서로 안 겹침) — 값 · 그림 · 수량이 모두 이 칸 (JACK 1216 «임시점용만 · 지금은 더 넓게»)
  //   관로 띠 + 수직구 · 밸브실 굴착 자리는 서로 겹침 → 먼저 넣은 칸과 겹친 곳을 빼고 넣어 같은 땅을 두 번 안 셈
  const AIC = { of: null, vc: '', L: null };
  function aiCells() {
    const T3 = lines.length ? trSecGet() : null, vcv = VC.list.length ? vcVer() : '';
    if (AIC.L && AIC.of === T3 && AIC.vc === vcv) return AIC.L;
    AIC.of = T3; AIC.vc = vcv;
    const out = AIC.L = [], grid = new Map(), GS = 8;
    const add = (P, src) => {
      const xs = P.map((p) => p[0]), ys = P.map((p) => p[1]), bb = [Math.min(...xs), Math.min(...ys), Math.max(...xs), Math.max(...ys)];
      const ks = [], near = new Set();
      for (let i = Math.floor(bb[0] / GS); i <= Math.floor(bb[2] / GS); i++) for (let j = Math.floor(bb[1] / GS); j <= Math.floor(bb[3] / GS); j++) {
        const k = i + ',' + j; ks.push(k); (grid.get(k) || []).forEach((n) => near.add(n));
      }
      let rest = [P];
      for (const n of near) {
        const o = out[n];
        if (!rest.length) return;
        if (o.bb[2] <= bb[0] || o.bb[0] >= bb[2] || o.bb[3] <= bb[1] || o.bb[1] >= bb[3]) continue;
        rest = [].concat(...rest.map((q) => convMinus(q, o.P)));
      }
      for (const q of rest) {
        const x = q.map((p) => p[0]), y = q.map((p) => p[1]), n = out.length;
        out.push({ src: src, P: q, bb: [Math.min(...x), Math.min(...y), Math.max(...x), Math.max(...y)] });
        ks.forEach((k) => { const g = grid.get(k); if (g) g.push(n); else grid.set(k, [n]); });
      }
    };
    for (const T of T3 || []) {
      const pt = (k, sg) => [T.E[k] + T.LX[k] * T.WV[k] * sg + TX, T.N[k] + T.LY[k] * T.WV[k] * sg + TY];
      for (let j = 0; j + 1 < T.m; j++) {
        if (Math.abs(T.E[j + 1] - T.E[j]) + Math.abs(T.N[j + 1] - T.N[j]) < 1e-9) continue;
        for (const t of quadTris([pt(j, 1), pt(j + 1, 1), pt(j + 1, -1), pt(j, -1)])) add(t, T.SR[j + 1]);
      }
    }
    if (T3) for (const fc of aiFootCells()) for (const t of fc.tris) add(t, fc.src);
    return out;
  }
  // 그려 넣은 넓이 → 서로 안 겹치는 볼록 조각 [{F, P, bb}] (나중에 그린 것이 먼저) — 다른 항목은 이만큼 빼서 같은 땅을 두 번 안 셈
  const AID = { gen: -1, L: [] };
  function aiDrawn() {
    if (AID.gen === AI.gen) return AID.L;
    AID.gen = AI.gen;
    const L = AID.L = [];
    AI.feats.filter((F) => !F.line && F.f.attrs && F.f.attrs.drawn && aiSt(F) !== 'no').reverse().forEach((F) => {
      const had = L.slice();
      earTris(F.P).forEach((t) => {
        let rest = [t];
        for (const o of had) rest = [].concat(...rest.map((q) => convMinus(q, o.P)));
        rest.forEach((q) => { const x = q.map((p) => p[0]), y = q.map((p) => p[1]); L.push({ F: F, P: q, bb: [Math.min(...x), Math.min(...y), Math.max(...x), Math.max(...y)] }); });
      });
    });
    return L;
  }
  const bbOff = (a, b) => a[2] < b[0] || a[0] > b[2] || a[3] < b[1] || a[1] > b[3];
  function aiCut(F, C) {
    if (bbOff(F.bb, C.bb)) return 0;
    if (F.line) return lineInTri(F.P, C.P);
    const D = aiDrawn(), own = !!(F.f.attrs && F.f.attrs.drawn) && aiSt(F) !== 'no';
    if (own) return D.reduce((v, d) => (d.F !== F || bbOff(d.bb, C.bb) ? v : v + clipArea(d.P, C.P)), 0);
    let v = clipArea(F.P, C.P);
    if (v > 0) for (const d of D) { if (bbOff(d.bb, C.bb) || bbOff(d.bb, F.bb)) continue; const q = convAnd(d.P, C.P); if (q) v -= clipArea(F.P, q); }
    return Math.max(0, v);
  }
  function aiInMeas(F) {                                                 // 임시점용 안 길이 · 넓이
    const L = aiCells();
    if (F.inOf !== L || F.inG !== AI.gen) { F.inOf = L; F.inG = AI.gen; F.inM = L.reduce((v, C) => v + aiCut(F, C), 0); }
    return F.inM;
  }
  const aiShow = (F) => catIs('ai') && !!AI.vis[F.f.cls] && aiInZ(F);   // AI 칸을 접으면 경계 숨김 (JACK 1127)
  // 임시점용 영역 → 도면 좌표 다각형들 (AI 엔진에 넘김 · 그 둘레만 인식)
  function aiZonePolys() {
    const out = [];
    if (!lines.length) return out;
    for (const T of trSecGet()) {
      const pt = (k, sg) => [round(T.E[k] + T.LX[k] * T.WV[k] * sg + TX + ORG[0], 3), round(T.N[k] + T.LY[k] * T.WV[k] * sg + TY + ORG[1], 3)];
      for (let j = 0; j + 1 < T.m; j++) {
        if (Math.abs(T.E[j + 1] - T.E[j]) + Math.abs(T.N[j + 1] - T.N[j]) < 1e-9) continue;
        out.push([pt(j, 1), pt(j + 1, 1), pt(j + 1, -1), pt(j, -1)]);
      }
    }
    for (const f of rvFeet().concat(vcFeet())) out.push(f.P.map((p) => [round(p[0] + TX + ORG[0], 3), round(p[1] + TY + ORG[1], 3)]));   // 추진 수직구 자리 (1127) · 밸브실 굴착 윗변 (1214)
    return out;
  }
  const aiKey = () => { aiZone(); return AI.gen + '|' + AI.sel + '|' + AI_T.map((k) => (AI.vis[k] ? 1 : 0)).join('') + '|' + AIZ.ver + '|' + (catIs('ai') ? 1 : 0); };
  const aiHost = (n) => { const h = HOST(); return !!h && typeof h[n] === 'function'; };
  const aiMeas = (F) => aiInMeas(F).toFixed(1) + (F.line ? ' m' : ' m²');   // 임시점용 안 값 (전에는 항목 전체 · JACK 1216)
  function area2(P) { let a = 0; for (let i = 0; i < P.length; i++) { const p = P[i], q = P[(i + 1) % P.length]; a += p[0] * q[1] - q[0] * p[1]; } return a; }
  function aiFeat(f, i, off) {
    if (!f || AI_T.indexOf(f.cls) < 0 || !Array.isArray(f.pts)) return null;
    const line = f.kind === 'line' || f.kind === 'area' ? f.kind === 'line' : AI_LINE.has(f.cls);   // kind 없으면 종류로
    const P = [];
    for (const q of f.pts) {
      if (!Array.isArray(q) || !isNum(q[0]) || !isNum(q[1])) continue;
      const x = Number(q[0]) + off[0], y = Number(q[1]) + off[1];
      let z = isNum(q[2]) ? Number(q[2]) + off[2] : NaN;
      if (!Number.isFinite(z)) { const g = demAt(x, y); z = Number.isFinite(g) ? g - H0 : 0; }   // 높이 없으면 맨땅 (dem.js)
      P.push([x, y, z]);
    }
    if (!line && P.length > 3 && Math.abs(P[0][0] - P[P.length - 1][0]) + Math.abs(P[0][1] - P[P.length - 1][1]) < 1e-9) P.pop();   // 닫힌 다각형 끝점 = 첫 점
    if (P.length < (line ? 2 : 3)) return null;
    let x0 = Infinity, x1 = -Infinity, y0 = Infinity, y1 = -Infinity, zs = 0;
    for (const p of P) { x0 = Math.min(x0, p[0]); x1 = Math.max(x1, p[0]); y0 = Math.min(y0, p[1]); y1 = Math.max(y1, p[1]); zs += p[2]; }
    let meas = 0, c = [(x0 + x1) / 2, (y0 + y1) / 2, zs / P.length];
    if (line) {                                                          // 길이 · 가운데 = 길이 절반 자리
      const cum = [0];
      for (let k = 1; k < P.length; k++) cum.push(cum[k - 1] + Math.hypot(P[k][0] - P[k - 1][0], P[k][1] - P[k - 1][1]));
      meas = cum[cum.length - 1];
      let k = 1;
      while (k + 1 < P.length && cum[k] < meas / 2) k++;
      const t = (meas / 2 - cum[k - 1]) / ((cum[k] - cum[k - 1]) || 1);
      c = [0, 1, 2].map((d) => P[k - 1][d] + (P[k][d] - P[k - 1][d]) * t);
    } else {                                                             // 넓이 · 가운데 = 무게중심 (오목하면 밖일 수 있음 · 이름표 자리만)
      const a2 = area2(P);
      meas = Math.abs(a2) / 2;
      if (Math.abs(a2) > 1e-9) {
        let cx = 0, cy = 0;
        for (let k = 0; k < P.length; k++) { const p = P[k], q = P[(k + 1) % P.length], w = p[0] * q[1] - q[0] * p[1]; cx += (p[0] + q[0]) * w; cy += (p[1] + q[1]) * w; }
        c = [cx / (3 * a2), cy / (3 * a2), c[2]];
      }
    }
    let id = f.id != null && f.id !== '' ? String(f.id) : '#' + i;
    if (AI.byId.has(id)) id += '#' + i;
    return { f: f, i: i, id: id, line: line, P: P, bb: [x0, y0, x1, y1], c: c, meas: meas, size: Math.max(x1 - x0, y1 - y0, 1) };
  }
  function aiSet(D) {
    AI.data = D && typeof D === 'object' && Array.isArray(D.features) ? D : null;
    AI.feats = []; AI.byId = new Map(); AI.man = [];
    if (AI.data) {
      const o = Array.isArray(AI.data.origin) ? AI.data.origin.map(Number) : [];
      const off = o.length >= 2 && Number.isFinite(o[0]) && Number.isFinite(o[1]) ? [o[0] - ORG[0], o[1] - ORG[1], Number.isFinite(o[2]) ? o[2] - H0 : 0] : [0, 0, 0];
      const cn = AI.data.classes && typeof AI.data.classes === 'object' ? AI.data.classes : {};
      AI_T.forEach((k) => { if (cn[k]) AI.name[k] = String(cn[k]); });
      AI.data.features.forEach((f, i) => {
        if (f && f.kind === 'manual') { if (AI_MAN_T.indexOf(f.cls) >= 0) AI.man.push({ f: f, i: i, id: f.id != null && f.id !== '' ? String(f.id) : 'm#' + i }); return; }   // 직접 입력 (JACK 1214)
        const F = aiFeat(f, i, off); if (F) { AI.feats.push(F); AI.byId.set(F.id, F); }
      });
      const s = AI.data.src360;
      if (!AI.p360 && s && /[\\/]/.test(String(s))) AI.p360 = String(s);   // 지난 인식에 쓴 360
    }
    if (AI.sel != null && !AI.byId.has(AI.sel)) AI.sel = null;
    AI.gen++; AI.lgen++; AI.sig = ''; AI.phBad = false;
    redraw();
  }
  function aiBox() {
    const k = aiKey();
    if (AI.bbK === k) return AI.bb;
    AI.bbK = k;
    let x0 = Infinity, x1 = -Infinity, y0 = Infinity, y1 = -Infinity;
    for (const F of AI.feats) if (aiShow(F)) { x0 = Math.min(x0, F.bb[0]); y0 = Math.min(y0, F.bb[1]); x1 = Math.max(x1, F.bb[2]); y1 = Math.max(y1, F.bb[3]); }
    AI.bb = x1 >= x0 ? [x0, y0, x1, y1] : null;
    return AI.bb;
  }
  const aiInP = (x, y, P) => { let v = false; for (let i = 0, j = P.length - 1; i < P.length; j = i++) { const a = P[i], b = P[j]; if ((a[1] > y) !== (b[1] > y) && x < (b[0] - a[0]) * (y - a[1]) / (b[1] - a[1]) + a[0]) v = !v; } return v; };
  // 임시점용 칸들의 바깥 테두리 (잔 토막 [x0, y0, x1, y1] · 칸끼리 맞닿은 변은 뺌) — 잘린 자리에도 경계 선을 그림 (JACK 1216 «바운더리가 확실하게»)
  const AIE = { of: null, L: [] };
  function aiPath() {                                                    // 칸 전체 자르기 길 (한 번만 만듦)
    const CL = aiCells();
    if (AIE.pOf !== CL) { AIE.pOf = CL; const q = AIE.path = new Path2D(); for (const C of CL) { C.P.forEach((p, i) => (i ? q.lineTo(p[0], p[1]) : q.moveTo(p[0], p[1]))); q.closePath(); } }
    return AIE.path;
  }
  function aiEdges() {
    const CL = aiCells();
    if (AIE.of === CL) return AIE.L;
    AIE.of = CL;
    const L = AIE.L = [], GS = 4, grid = new Map(), EP = 0.03;
    CL.forEach((C, n) => {
      for (let i = Math.floor((C.bb[0] - EP) / GS); i <= Math.floor((C.bb[2] + EP) / GS); i++) for (let j = Math.floor((C.bb[1] - EP) / GS); j <= Math.floor((C.bb[3] + EP) / GS); j++) {
        const k = i + ',' + j, g = grid.get(k); if (g) g.push(n); else grid.set(k, [n]);
      }
    });
    const ek = (a, b) => { const p = a.map((q) => Math.round(q * 1000)).slice(0, 2).join(','), q = b.map((t) => Math.round(t * 1000)).slice(0, 2).join(','); return p < q ? p + '|' + q : q + '|' + p; }, cnt = new Map();
    for (const C of CL) for (let i = 0; i < C.P.length; i++) { const k = ek(C.P[i], C.P[(i + 1) % C.P.length]); cnt.set(k, (cnt.get(k) || 0) + 1); }   // 두 칸이 똑같이 쓰는 변 = 안쪽 → 점을 안 찍음
    const covered = (x, y) => (grid.get(Math.floor(x / GS) + ',' + Math.floor(y / GS)) || []).some((n) => { const C = CL[n]; return x >= C.bb[0] && x <= C.bb[2] && y >= C.bb[1] && y <= C.bb[3] && aiInP(x, y, C.P); });
    for (const C of CL) {
      const sg = area2(C.P) >= 0 ? 1 : -1;
      for (let i = 0; i < C.P.length; i++) {
        const a = C.P[i], b = C.P[(i + 1) % C.P.length], dx = b[0] - a[0], dy = b[1] - a[1], l = Math.hypot(dx, dy);
        if (l < 1e-4 || cnt.get(ek(a, b)) > 1) continue;
        const ox = dy / l * EP * sg, oy = -dx / l * EP * sg, n = Math.max(1, Math.ceil(l / 0.15));
        for (let k = 0; k < n; k++) {
          const t = (k + 0.5) / n;
          if (covered(a[0] + dx * t + ox, a[1] + dy * t + oy)) continue;
          L.push([a[0] + dx * k / n, a[1] + dy * k / n, a[0] + dx * (k + 1) / n, a[1] + dy * (k + 1) / n]);
        }
      }
    }
    return L;
  }
  function aiRim(F) {                                                    // 이 항목이 임시점용 끝에서 잘린 자리
    const E = aiEdges();
    if (F.rimOf !== E) { F.rimOf = E; F.rim = E.filter((e) => { const x = (e[0] + e[2]) / 2, y = (e[1] + e[3]) / 2; return x >= F.bb[0] && x <= F.bb[2] && y >= F.bb[1] && y <= F.bb[3] && aiInP(x, y, F.P); }); }
    return F.rim;
  }
  // 땅 위 그림 (dcContent 안 · 세계 좌표 · px = 화면 한 화소 m) · 아님 → 미확인 → 맞음 → 고른 것 차례로 위에
  function aiPaint(c, px) {
    const rank = (F) => (F.id === AI.sel ? 3 : { no: 0, ai: 1, ok: 2 }[aiSt(F)]);
    const list = AI.feats.filter(aiShow).sort((a, b) => rank(a) - rank(b));
    if (!list.length) return false;
    c.lineCap = 'round'; c.lineJoin = 'round'; c.setLineDash([]);
    const picked = list.some((F) => F.id === AI.sel), path = aiPath();
    let vb = null;                                                       // 그림 범위 (세계 좌표) — 밖의 항목은 안 그림 (관로 수 km · 항목 수백 개)
    try { const m = c.getTransform().invertSelf(), q = [[0, 0], [c.canvas.width, 0], [0, c.canvas.height], [c.canvas.width, c.canvas.height]].map(([x, y]) => m.transformPoint({ x: x, y: y })); vb = [Math.min(...q.map((p) => p.x)) - 1, Math.min(...q.map((p) => p.y)) - 1, Math.max(...q.map((p) => p.x)) + 1, Math.max(...q.map((p) => p.y)) + 1]; } catch (e) { vb = null; }
    for (const F of list) {
      if (vb && vb.every(Number.isFinite) && bbOff(F.bb, vb)) continue;
      const st = aiSt(F), col = AI_COL[F.f.cls], P = F.P, sel = F.id === AI.sel, w = (F.line ? 2.6 : 1.7) * (st === 'ok' ? 1.4 : 1) * px;
      const cut = F.f.cls !== 'wall';                                    // 임시점용 밖은 안 그림 (석축은 위 · 아래 선이 한 벌이라 그대로)
      const own = () => { c.beginPath(); c.moveTo(P[0][0], P[0][1]); for (let i = 1; i < P.length; i++) c.lineTo(P[i][0], P[i][1]); if (!F.line) c.closePath(); };
      // 테두리 = 제 모양 선 (임시점용 안) + 임시점용 끝에서 잘린 자리 선 (안 자르고 그려 굵기가 반으로 안 줄게)
      const R = cut && !F.line && st !== 'no' || cut && !F.line && sel ? aiRim(F) : [];
      const rim = () => { if (!R.length) return; c.beginPath(); for (const e of R) { c.moveTo(e[0], e[1]); c.lineTo(e[2], e[3]); } c.stroke(); };
      // 선 두 겹 [색, 굵기, 진하기] · 고른 것 = 검은 띠 + 노란 굵은 선 (흰 눈 · 흰 차선 · 검은 포장 어디서나 보임)
      const A = sel ? ['#07090d', 11 * px, 1] : ['rgba(8, 10, 14, 0.6)', w + 2 * px, picked ? 0.5 : 0.9], B = sel ? ['#ffe600', 7 * px, 1] : [col, w, picked ? 0.6 : 1];
      const pen = (q) => { c.strokeStyle = q[0]; c.lineWidth = q[1]; c.globalAlpha = q[2]; };
      pen(A); rim();
      c.save(); if (cut) c.clip(path);                                   // 자르기는 항목마다 한 번만
      own();
      if (!F.line && (st !== 'no' || sel)) { c.globalAlpha = sel ? 0.5 : (st === 'ok' ? 0.4 : 0.22) * (picked ? 0.45 : 1); c.fillStyle = col; c.fill(); }
      if (st === 'no' && !sel) { c.setLineDash([4 * px, 4 * px]); pen([col, 1.3 * px, 0.55]); c.stroke(); c.setLineDash([]); }
      else { pen(A); c.stroke(); pen(B); c.stroke(); if (sel && F.line) { pen([col, 2.6 * px, 1]); c.stroke(); } }
      c.restore();
      pen(B); rim();
    }
    c.globalAlpha = 1; c.setLineDash([]);
    return true;
  }
  // 석축 높이 면 (밑 선 → + height · 양면 · 반투명 · 맞음 = 밝게 · 고른 것 = 더 밝게)
  const aiM = meshInit(meshNew());
  function aiBuild() {
    const o = MO.slice(), VB = [], IB = [], rgb = hexRgb(AI_COL.wall);
    for (const F of AI.feats) {
      const st = aiSt(F), h = num(F.f.height, 0);
      if (F.f.cls !== 'wall' || !F.line || st === 'no' || !(h > 0.05) || !aiInZ(F)) continue;
      if (F.f.attrs && F.f.attrs.edge === 'top') continue;            // 엔진은 석축을 위 · 아래 두 선으로 냄 → 면은 아래 선에서만 세움 (1126)
      const k = F.id === AI.sel ? 1.3 : st === 'ok' ? 1.05 : 0.8;
      for (let i = 0; i + 1 < F.P.length; i++) {
        const a = F.P[i], b = F.P[i + 1], dx = b[0] - a[0], dy = b[1] - a[1], l = Math.hypot(dx, dy);
        if (l < 1e-6) continue;
        const nx = -dy / l, ny = dx / l;                                 // 세계 → 관로 좌표 (e = x − TX · n = y − TY · 표고 = z + H0) − 그물 원점
        const q = [[a, 0], [b, 0], [b, h], [a, h]].map(([p, u]) => [p[0] - TX - o[0], p[1] - TY - o[1], p[2] + H0 + u - o[2]]);
        for (const sg of [1, -1]) {
          const base = VB.length / VF;
          q.forEach((p) => VB.push(p[0], p[1], p[2], nx * sg, ny * sg, 0, rgb[0], rgb[1], rgb[2], 0, k, 99, 99));
          IB.push(base, base + 1, base + 2, base, base + 2, base + 3);
        }
      }
    }
    return { o: o, v: Float32Array.from(VB), i: Uint32Array.from(IB) };
  }
  function aiDraw() {
    if (!TT || !AI.feats.length || !AI.vis.wall || !catIs('ai')) return;
    meshPut(aiM, 'ai|' + aiKey() + '|' + TX + '|' + TY, aiBuild);
    if (!aiM.n) return;
    tUse(0.5);
    gl.disable(gl.STENCIL_TEST); gl.enable(gl.DEPTH_TEST); gl.depthFunc(gl.LESS); gl.depthMask(false);
    gl.enable(gl.BLEND); gl.blendFuncSeparate(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA, gl.ZERO, gl.ONE);
    tOff(TT, aiM);
    gl.drawElements(gl.TRIANGLES, aiM.n, gl.UNSIGNED_INT, 0);
    gl.depthMask(true); gl.disable(gl.BLEND);
  }
  // 고른 후보 이름표 (overlay 안 · 화면 위)
  function aiLabel(w, h) {
    const F = AI.sel != null ? AI.byId.get(AI.sel) : null;
    if (!F || !aiShow(F)) return;
    const s = wScr([F.c[0], F.c[1], F.c[2] + (F.f.cls === 'wall' ? num(F.f.height, 0) : 0)]);
    if (!s || s[0] < 0 || s[1] < 0 || s[0] > w || s[1] > h) return;
    const st = aiSt(F), text = aiNm(F.f) + ' · ' + aiMeas(F) + (F.f.cls === 'unk' ? (st === 'no' ? ' · 해당 없음' : '') : ' · ' + AI_ST[st]);
    ov.font = '600 12px Malgun Gothic, Segoe UI, sans-serif'; ov.textAlign = 'left'; ov.textBaseline = 'middle';
    const pw = ov.measureText(text).width + 22, ph = 22, bx = clamp(s[0] - pw / 2, 4, w - pw - 4), by = clamp(s[1] - ph - 16, 4, h - ph - 4);
    ov.beginPath(); ov.moveTo(clamp(s[0], bx + 8, bx + pw - 8), by + ph); ov.lineTo(s[0], s[1]);
    ov.strokeStyle = 'rgba(8, 10, 14, 0.85)'; ov.lineWidth = 3.5; ov.stroke(); ov.strokeStyle = '#fff'; ov.lineWidth = 1.5; ov.stroke();
    roundRect(ov, bx, by, pw, ph, 11); ov.fillStyle = 'rgba(12, 14, 20, 0.88)'; ov.fill();
    ov.beginPath(); ov.arc(bx + 11, by + ph / 2, 4, 0, 2 * Math.PI); ov.fillStyle = AI_COL[F.f.cls]; ov.fill();
    ov.fillStyle = '#fff'; ov.fillText(text, bx + 19, by + ph / 2 + 0.5);
  }

  // ---- 겹침 셈 (외부 라이브러리 없이): 임시점용 칸 (네모) → 볼록 세모 둘 · 후보 다각형 (오목 됨) 을 세모로 자름 · 선은 세모 안 길이
  function triOf(a, b, c) { return (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]) >= 0 ? [a, b, c] : [a, c, b]; }    // 반시계로
  function quadTris(Q) {
    const cr = (a, b, c) => (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]), s = area2(Q);
    const ok = cr(Q[0], Q[1], Q[2]) * s > 0 && cr(Q[0], Q[2], Q[3]) * s > 0;                   // 대각선 0–2 가 안쪽이면 그대로 · 아니면 1–3 (오목 칸)
    const T = ok ? [[Q[0], Q[1], Q[2]], [Q[0], Q[2], Q[3]]] : [[Q[0], Q[1], Q[3]], [Q[1], Q[2], Q[3]]];
    return T.filter((t) => Math.abs(cr(t[0], t[1], t[2])) > 1e-12).map((t) => triOf(t[0], t[1], t[2]));
  }
  // 볼록 A ∩ 볼록 B (둘 다 반시계) · 안 겹치면 null
  function convAnd(A, B) {
    let r = A;
    for (let i = 0; i < B.length && r.length; i++) {
      const a = B[i], b = B[(i + 1) % B.length], o = [], sd = (p) => (b[0] - a[0]) * (p[1] - a[1]) - (b[1] - a[1]) * (p[0] - a[0]);
      for (let k = 0; k < r.length; k++) {
        const p = r[k], q = r[(k + 1) % r.length], sp = sd(p), sq = sd(q);
        if (sp >= 0) o.push(p);
        if ((sp >= 0) !== (sq >= 0)) { const t = sp / (sp - sq); o.push([p[0] + (q[0] - p[0]) * t, p[1] + (q[1] - p[1]) * t]); }
      }
      r = o;
    }
    return r.length >= 3 && Math.abs(area2(r)) / 2 > 1e-9 ? r : null;
  }
  // 엇갈리지 않는 다각형 → 반시계 세모들 (귀 자르기)
  function earTris(P0) {
    let P = P0.map((p) => [p[0], p[1]]);
    if (area2(P) < 0) P.reverse();
    const out = [], cr = (a, b, c) => (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]);
    while (P.length > 3) {
      let hit = -1;
      for (let i = 0; i < P.length; i++) {
        const a = P[(i + P.length - 1) % P.length], b = P[i], c = P[(i + 1) % P.length], s = cr(a, b, c);
        if (Math.abs(s) < 1e-9) { hit = i; break; }                     // 곧은 점 = 그냥 뺌
        if (s > 0 && !P.some((p) => p !== a && p !== b && p !== c && cr(a, b, p) >= 0 && cr(b, c, p) >= 0 && cr(c, a, p) >= 0)) { out.push([a, b, c]); hit = i; break; }
      }
      if (hit < 0) break;
      P = P.filter((_, i) => i !== hit);
    }
    if (P.length === 3 && cr(P[0], P[1], P[2]) > 1e-9) out.push(P);
    return out;
  }
  // 볼록 A − 볼록 B (둘 다 반시계) → 안 겹치는 볼록 조각들
  function convMinus(A, B) {
    if (!(clipArea(A, B) > 1e-7)) return [A];
    const half = (P, a, b, sg) => {
      const o = [], sd = (p) => sg * ((b[0] - a[0]) * (p[1] - a[1]) - (b[1] - a[1]) * (p[0] - a[0]));
      for (let k = 0; k < P.length; k++) {
        const p = P[k], q = P[(k + 1) % P.length], sp = sd(p), sq = sd(q);
        if (sp >= 0) o.push(p);
        if ((sp >= 0) !== (sq >= 0)) { const t = sp / (sp - sq); o.push([p[0] + (q[0] - p[0]) * t, p[1] + (q[1] - p[1]) * t]); }
      }
      return o.length >= 3 && Math.abs(area2(o)) / 2 > 1e-7 ? o : null;
    };
    const out = [];
    let r = A;
    for (let i = 0; i < B.length && r; i++) {
      const a = B[i], b = B[(i + 1) % B.length], x = half(r, a, b, -1);
      if (x) out.push(x);
      r = half(r, a, b, 1);
    }
    return out;
  }
  // 다각형 P (오목 됨 · [x, y, …]) ∩ 볼록 다각형 T (반시계) 넓이 (Sutherland–Hodgman · 자르는 쪽이 볼록이면 넓이는 맞음)
  function clipArea(P, T) {
    let out = P.map((p) => [p[0], p[1]]);
    for (let i = 0; i < T.length && out.length; i++) {
      const a = T[i], b = T[(i + 1) % T.length], inp = out, side = (p) => (b[0] - a[0]) * (p[1] - a[1]) - (b[1] - a[1]) * (p[0] - a[0]);
      out = [];
      for (let k = 0; k < inp.length; k++) {
        const p = inp[k], q = inp[(k + 1) % inp.length], sp = side(p), sq = side(q);
        if (sp >= 0) out.push(p);
        if ((sp >= 0) !== (sq >= 0)) { const t = sp / (sp - sq); out.push([p[0] + (q[0] - p[0]) * t, p[1] + (q[1] - p[1]) * t]); }
      }
    }
    return out.length >= 3 ? Math.abs(area2(out)) / 2 : 0;
  }
  // 꺾은선 P 가 볼록 다각형 T (반시계) 안에 든 길이 (Cyrus–Beck)
  function lineInTri(P, T) {
    let s = 0;
    for (let k = 0; k + 1 < P.length; k++) {
      const a = P[k], b = P[k + 1], dx = b[0] - a[0], dy = b[1] - a[1];
      let t0 = 0, t1 = 1;
      for (let i = 0; i < T.length && t0 < t1; i++) {
        const u = T[i], v = T[(i + 1) % T.length], ex = v[0] - u[0], ey = v[1] - u[1];
        const fa = ex * (a[1] - u[1]) - ey * (a[0] - u[0]), fd = ex * dy - ey * dx;        // 왼쪽 (≥ 0) = 안
        if (Math.abs(fd) < 1e-15) { if (fa < 0) t1 = -1; continue; }
        if (fd > 0) t0 = Math.max(t0, -fa / fd); else t1 = Math.min(t1, -fa / fd);
      }
      if (t1 > t0) s += (t1 - t0) * Math.hypot(dx, dy);
    }
    return s;
  }
  // 관마다 부대공 (Map 관 번호 → {bd_…}) · m.un = 들어간 미확인 후보 수 · 화면 임시점용 띠와 같은 칸 (trSecGet · 끝 여유 · 하천 추진 구간 빠짐)
  const AIQ = { of: null, gen: -1, m: null };
  function aiQtyAll() {
    const CL = aiCells();
    if (AIQ.m && AIQ.of === CL && AIQ.gen === AI.gen) return AIQ.m;
    AIQ.of = CL; AIQ.gen = AI.gen;
    // 미확인 구간 (unk) = 고르기 전엔 수량에 안 넣음 · 건수만 (JACK 1214)
    const m = new Map(), un = new Set(), feats = AI.feats.filter((F) => aiSt(F) !== 'no' && F.f.cls !== 'unk' && aiFit(F)), etc = new Map();
    const acc = (src) => { let q = m.get(src); if (!q) { q = {}; BD_Q.forEach(([k]) => { q[k] = 0; }); m.set(src, q); } return q; };
    for (const F of feats) {
      if (F.f.cls === 'wall' && F.f.attrs && F.f.attrs.edge === 'bottom') continue;   // 석축 = 위 선만 셈 (아래 선과 두 번 세지 않게 · 엔진 약속 · 1126)
      for (const C of CL) {                                              // 겹침 없는 칸 (JACK 1216 · 전에는 밸브실 자리 · 굽은 곳 안쪽을 두 번 셈)
        const v = aiCut(F, C);
        if (!(v > 1e-9)) continue;
        const q = acc(C.src), c = F.f.cls;
        if (c === 'wall') { q.bd_wall += v; q.bd_wallA += v * Math.max(0, num(F.f.height, 0)); } else q['bd_' + c + (c === 'etc' && F.line ? 'L' : '')] += v;
        if (c === 'etc') { const k = aiNm(F.f) + (F.line ? '|m' : '|m²'); etc.set(k, (etc.get(k) || 0) + v); }
        if (aiSt(F) === 'ai') un.add(F.id);
      }
    }
    // 직접 입력 (JACK 1214) = 그 관 (attrs.pipe · 없어진 관이면 첫 관) 에 수량 그대로 · 석축 m² = 길이 × height (있을 때)
    if (lines.length) {
      for (const M of AI.man) {
        const v = num(M.f.qty, 0);
        if (M.f.status === 'no' || !(v > 0)) continue;
        const want = M.f.attrs ? M.f.attrs.pipe : null, L = lines.find((l) => String(l.src) === String(want)) || lines[0];
        const q = acc(L.src), c = M.f.cls;
        if (c === 'wall') { q.bd_wall += v; q.bd_wallA += v * Math.max(0, num(M.f.height, 0)); } else q['bd_' + c] += v;
      }
    }
    m.un = un.size; m.etc = etc;
    m.unk = AI.feats.filter((F) => F.f.cls === 'unk' && aiSt(F) === 'ai' && aiInZ(F)).length;
    AIQ.m = m;
    return m;
  }
  function aiQtyPut(L, q) {
    const z = AI.feats.length || AI.man.length ? aiQtyAll().get(L.src) : null;
    BD_Q.forEach(([k]) => { q[k] = z ? z[k] : 0; });
    return q;
  }
  function aiQtyNote() {
    if (!AI.data) return 'AI 인식 안 함';
    if (!lines.length) return '관로 없음';
    const m = aiQtyAll(), n = m.un;
    return '임시점용 테두리 안 · 아님 뺌 · ' + (n ? '확인 안 함 ' + n + '개 포함' : '모두 확인함') +
      (m.unk ? ' · 미확인 구간 ' + m.unk + '건 뺌' : '') + (AI.man.length ? ' · 직접 입력 ' + AI.man.length + '건' : '') +   // JACK 1214
      (m.etc.size ? ' · 기타 = ' + [...m.etc].map(([k, v]) => k.split('|')[0] + ' ' + v.toFixed(1) + ' ' + k.split('|')[1]).join(', ') : '');
  }

  // ---- 확인 · 저장
  function aiSaveTxt(t, bad) { const e = $('aiSave'); e.textContent = t || ''; e.classList.toggle('bad', !!bad); }
  function aiFlush() {
    if (!AI.saveT) return Promise.resolve();
    clearTimeout(AI.saveT); AI.saveT = 0;
    const h = HOST();
    if (!h || typeof h.ai_save !== 'function' || !AI.data) return Promise.resolve();
    const data = JSON.parse(JSON.stringify(AI.data));
    aiSaveTxt('저장 중');
    return Promise.resolve().then(() => h.ai_save(projDir(), data)).then((r) => {
      const ok = !!r && r.ok !== false;
      aiSaveTxt(ok ? (r.held ? '저장 대기' : '저장됨') : '저장 안 됨', !ok);   // held = 윗줄 [저장] 을 기다림 (JACK 1127)
      if (!ok) toast('AI 확인 저장 안 됨' + (r && r.msg ? ' · ' + r.msg : ''));
      return r;
    }, (e) => { aiSaveTxt('저장 안 됨', true); toast('AI 확인 저장 안 됨 · ' + errText(e).slice(0, 80)); return null; });
  }
  function aiSaveSoon() { hxNote('ai'); if (!aiHost('ai_save')) return; clearTimeout(AI.saveT); AI.saveT = setTimeout(aiFlush, 800); aiSaveTxt('저장 대기'); }
  window.addEventListener('rv:saved', () => { if ($('aiSave').textContent === '저장 대기') aiSaveTxt('저장됨'); });
  function aiMark(F, patch) {
    if (!HOST()) return;                                                 // 브라우저 = 보기만
    Object.assign(F.f, patch);
    AI.gen++; AI.sel = F.id;
    redraw(); aiSaveSoon();
  }
  function aiGo(F) {
    AI.sel = F.id;
    V.tgt = F.c.slice();
    V.d = clamp(F.size * 1.5, 14, 160);
    redraw();
  }
  // 360 사진 (attrs.photo · 360 프로젝트 폴더 = src360 이 경로면 그것 · 이름만이면 고른 360 폴더 (끝 이름이 같을 때)):
  // data/pano/<이름>.js (RV_PANO_LOADED) → 없으면 data/thumb/<이름>.jpg · 프로그램 (file:) 에서만 · 못 열면 사진 단추 숨김
  function aiPhBase() {
    const s = String((AI.data && AI.data.src360) || ''), last = (q) => q.replace(/[\\/]+$/, '').split(/[\\/]/).pop();
    const d = /[\\/]/.test(s) ? s : s && AI.p360 && last(AI.p360) === s ? AI.p360 : '';
    if (!d || location.protocol !== 'file:') return '';
    const p = d.replace(/\\/g, '/').replace(/\/+$/, '');
    return encodeURI(p.indexOf('//') === 0 ? 'file:' + p : 'file:///' + p.replace(/^\/+/, '')).replace(/#/g, '%23').replace(/\?/g, '%3F');
  }
  function aiPhoto(F) {
    const base = aiPhBase(), nm = String((F.f.attrs && F.f.attrs.photo) || ''), id = nm.replace(/\.[^.]+$/, '');
    if (!base || !id) return;
    PH.list = []; PH.i = 0; PH.zoom = false; PH.at = F.c.slice();
    const seq = ++PH.seq;
    phBox.hidden = false; phImg.removeAttribute('src'); phMark.hidden = true;
    $('phName').textContent = nm; $('phNum').textContent = '360'; phBox.dataset.i = ''; phBox.dataset.ai = F.id;
    $('phPrev').disabled = true; $('phNext').disabled = true;
    phMsg('불러오는 중…'); redraw();
    const fail = () => { if (seq !== PH.seq) return; phMsg('360 사진 못 엶'); AI.phBad = true; };
    const show = (url) => {
      if (seq !== PH.seq || phBox.hidden) return;
      phImg.onload = () => { phImg.onerror = null; if (seq === PH.seq) phMsg(''); };
      phImg.onerror = () => { phImg.onerror = null; fail(); };
      phImg.src = url;
    };
    const enc = encodeURIComponent(id), prev = window.RV_PANO_LOADED, sc = document.createElement('script');
    let got = false;
    const back = () => { sc.remove(); window.RV_PANO_LOADED = prev; if (!got) show(base + '/data/thumb/' + enc + '.jpg'); };
    window.RV_PANO_LOADED = (pid, uri) => { got = true; show(uri); };
    sc.onload = back; sc.onerror = back;
    sc.src = base + '/data/pano/' + enc + '.js';
    document.head.appendChild(sc);
  }
  // 항목 자리 로드뷰 (JACK 1214 · 넓이 = 무게중심 · 선 = 길이 가운데 = F.c · 도면 좌표 = 세계 + ORG · 오른쪽 메뉴 «로드뷰 보기» 와 같은 프로그램 일)
  const AI_RV_SVG = '<circle cx="12" cy="6" r="2.6"/><path d="M12 9v6M9 21l3-6 3 6"/><path d="M4 17c0-1.6 2-2.8 5-3.3M20 17c0-1.6-2-2.8-5-3.3" opacity=".6"/>';
  function aiRview(F) {
    AI.sel = F.id; redraw();
    call('roadview_at', F.c[0] + ORG[0], F.c[1] + ORG[1]).then((r) => { if (r && r.ok === false) toast(String(r.msg || '로드뷰 열기 실패')); }, (e) => toast(errText(e)));
  }
  // 원본 드론 사진 근거 (JACK 1214 · attrs.pcrop = 엔진이 잘라 둔 data/ai_photo/<이름>.jpg · attrs.pname = 원본 사진 이름) → 같은 사진 창
  const aiPcOk = (a) => !!a && typeof a.pcrop === 'string' && /^data\/ai_photo\/[\w.-]+\.jpg$/.test(a.pcrop);
  function aiPcrop(F) {
    const a = F.f.attrs || {};
    if (!aiPcOk(a)) return;
    PH.list = []; PH.i = 0; PH.zoom = false; PH.at = F.c.slice();
    const seq = ++PH.seq;
    phBox.hidden = false; phImg.removeAttribute('src'); phMark.hidden = true;
    $('phName').textContent = String(a.pname || '원본 사진'); $('phNum').textContent = '원본'; phBox.dataset.i = ''; phBox.dataset.ai = F.id;
    $('phPrev').disabled = true; $('phNext').disabled = true;
    phMsg('불러오는 중…'); redraw();
    phImg.onload = () => { phImg.onerror = null; if (seq === PH.seq) phMsg(''); };
    phImg.onerror = () => { phImg.onerror = null; if (seq === PH.seq) phMsg('원본 사진 조각 못 엶'); };
    if (window.dhSrc) window.dhSrc(a.pcrop).then((u) => { phImg.src = u; }, () => { phImg.src = a.pcrop; }); else phImg.src = a.pcrop;   // 잠가 올린 공유본 = 풀어서
  }

  // ---- AI 인식 (프로그램 일 · 진행 막대 = 이 카테고리) : ai_status → (엔진 없으면 받기 ai_setup) → ai_run → 다 되면 결과 다시 읽음
  function aiJobUI(st, pct, line) {
    const pg = $('aiProg');
    pg.hidden = false;
    $('aiBar').style.width = clamp(num(pct, 0), 0, 100) + '%';
    $('aiLine').textContent = line || '';
    pg.classList.toggle('fail', st === 'fail'); pg.classList.toggle('done', st === 'done');
    pg.dataset.st = st;
    $('aiRun').disabled = st === 'run';
  }
  function aiJob(start, after, line0) {
    if (AI.job != null) { toast('AI 일 하는 중'); return; }
    catOpen('ai');
    AI.job = 'start';
    aiJobUI('run', 0, line0 || '준비');
    Promise.resolve().then(start).then((r) => {
      if (!r || r.ok === false || r.job == null) { AI.job = null; aiJobUI('fail', 0, (r && r.msg) || '못 함'); return; }
      AI.job = r.job;
      aiPoll(after);
    }, (e) => { AI.job = null; aiJobUI('fail', 0, errText(e)); });
  }
  function aiPoll(after) {
    setTimeout(() => {
      call('job', AI.job).then((r) => {
        if (!r) { AI.job = null; aiJobUI('fail', 0, '연결 끊김'); return; }
        if (r.state === 'done') { AI.job = null; aiJobUI('done', 100, r.line || '끝'); if (after) after(r); }
        else if (r.state === 'fail') { AI.job = null; aiJobUI('fail', r.pct, r.line || '못 함'); }
        else { aiJobUI('run', r.pct, r.line); aiPoll(after); }
      });
    }, 500);
  }
  function aiReload() {
    const sc = document.querySelector('script[src*="ai_budae"]'), src = ((sc && sc.getAttribute('src')) || 'data/ai_budae.js').replace(/\?.*$/, '');
    return loadScript(src, 'RV_AI').then((d) => {
      aiSet(d); hxNote('ai'); AI.openN++;
      if (!catIs('ai')) catSet('ai', true);
      const nz = AI.feats.filter(aiInZ).length;
      toast(nz ? 'AI 후보 ' + nz + '개 (임시점용 안) → 확인' : 'AI 찾은 것 없음 (임시점용 안)');
    }, () => aiJobUI('fail', 100, '결과 못 읽음'));
  }
  async function aiStart() {
    if (AI.job != null) { toast('AI 일 하는 중'); return; }
    if (!aiHost('ai_status') || !aiHost('ai_run')) { toast('AI 엔진 연결 없음 → 프로그램 업데이트'); return; }
    if (!lines.length) { toast('관로 없음 → 관로 먼저 (SHP 불러오기 · 그리기) · AI 는 임시점용 영역만 봄'); return; }
    const zone = aiZonePolys();
    if (!zone.length) { toast('임시점용 영역 없음 → 관로 확인'); return; }
    const st = await call('ai_status');
    if (!st) return;
    const slow = st.gpu === false || st.gpu === '' ? ' · 그래픽 카드 없음 (느림)' : '';
    const has = !!(st.ready || st.engine);   // 프로그램 ai_status = {ready, …} (1127: 화면이 engine 만 봐서 엔진이 있어도 매번 «받기» 를 물었음)
    const run = () => aiFlush().then(() => aiJob(() => call('ai_run', { project: projDir(), project360: AI.p360 || null, zone: zone }), aiReload,
      (AI.p360 ? 'AI 인식 준비 · 360 함께' : 'AI 인식 준비 · 3D 만') + slow));
    const go = () => (has ? run() : aiJob(() => call('ai_setup'), run, 'AI 엔진 받는 중'));
    const done = AI.feats.filter((F) => aiSt(F) !== 'ai').length;
    if (!has) toast('AI 엔진 없음 → 받기 (약 6 GB · 이 PC 처음 한 번만)', go, '받기');
    else if (done) toast('확인한 것 ' + done + '개 있음 → 다시 인식', go, '다시 인식');
    else go();
  }

  // ---- 카테고리 화면 (loop 에서 · 바뀔 때만 다시 그림)
  function aiKindsBuild() {
    const box = $('aiKinds');
    box.textContent = '';
    AI_T.forEach((k) => {
      const b = document.createElement('button');
      b.type = 'button'; b.className = 'tg'; b.id = 'aiK_' + k; b.dataset.k = k;
      b.innerHTML = '<i class="sw"></i><span></span><i class="n"></i>';
      b.querySelector('.sw').style.background = AI_COL[k];
      b.addEventListener('click', () => { AI.vis[k] = !AI.vis[k]; lsSet(AI_VIS_KEY, AI.vis); redraw(); });
      box.appendChild(b);
    });
    AI.kBuilt = true;
  }
  function aiRow(F, host, phB) {
    const st = aiSt(F), cls = F.f.cls, row = document.createElement('div');
    row.className = 'aiRow' + (F.id === AI.sel ? ' sel' : '');
    row.style.setProperty('--c', AI_COL[cls]);
    Object.assign(row.dataset, { id: F.id, st: st, cls: cls });
    const l1 = document.createElement('div'); l1.className = 'aiL1';
    const go = document.createElement('button');
    go.type = 'button'; go.className = 'aiGo'; go.title = (F.f.note ? String(F.f.note) + ' · ' : '') + '그 자리 보기';
    const unk = cls === 'unk', a = F.f.attrs || {}, b = document.createElement('b');
    b.textContent = a.cand && cls === 'curb' ? AI.name.curb + ' 후보' : aiNm(F.f);      // 포장 가장자리 후보 (JACK 1214)
    const cf = !unk && a.from !== 'unk' && !a.drawn && isNum(F.f.conf) ? ' · ' + Math.round(clamp(Number(F.f.conf), 0, 1) * 100) + '%' : '';   // 미확인에서 고른 것 = 신뢰도 없음
    go.append(b, ' · ' + aiMeas(F) + (cls === 'wall' && isNum(F.f.height) ? ' · 높이 ' + Number(F.f.height).toFixed(1) : '') +
      (cls === 'curb' && a.cand && isNum(F.f.height) ? ' · 높이 차 ' + Math.round(Number(F.f.height) * 100) + ' cm' : '') + cf +
      (unk && a.guess ? ' · ' + a.guess + ' 추정' : '') + (a.state && a.state !== '모름' ? ' · ' + a.state : ''));
    go.addEventListener('click', () => aiGo(F));
    l1.appendChild(go);
    if (st === 'ai' && aiMis(F)) { const m = document.createElement('span'); m.className = 'tag bad'; m.textContent = '360 다름'; m.title = '360 에서 못 찾음'; l1.appendChild(m); }
    if (!unk || st === 'no') { const tg = document.createElement('span'); tg.className = 'tag' + (st === 'ok' ? ' ok' : st === 'no' ? ' bad' : ''); tg.textContent = unk ? '해당 없음' : AI_ST[st]; l1.appendChild(tg); }
    row.appendChild(l1);
    const ph = phB && a.photo && !AI.phBad, pc = aiPcOk(a);
    if (!host && !ph && !pc) return row;
    const l2 = document.createElement('div'); l2.className = 'aiL2';
    if (host && unk) {                                                   // 미확인 = 종류 고르기 (포장 종류 → 맞음 · 해당 없음 → 아님 · JACK 1214)
      const sel = document.createElement('select'); sel.className = 'aiCls aiUnk'; sel.title = '종류 (고르면 수량에 들어감)'; sel.setAttribute('aria-label', '종류');
      [['', '종류 고르기']].concat(AI_AREA.map((k) => [k, AI.name[k]]), [['_name', '직접 입력…'], ['none', '해당 없음']]).forEach(([v, t]) => { const o = document.createElement('option'); o.value = v; o.textContent = t; sel.appendChild(o); });
      sel.value = st === 'no' ? 'none' : '';
      sel.addEventListener('change', () => {
        const v = sel.value;
        if (v === '_name') aiAskName(F, l2, sel);
        else if (v === 'none') aiMark(F, { status: 'no' });
        else if (v) aiMark(F, { cls: v, status: 'ok', attrs: Object.assign({}, a, { from: 'unk' }) });
        else aiMark(F, { status: 'ai' });
      });
      l2.append(sel);
    } else if (host) {
      const ok = document.createElement('button'); ok.hidden = !!a.drawn; ok.type = 'button'; ok.className = 'aiOk' + (st === 'ok' ? ' on' : ''); ok.textContent = '맞음'; ok.title = st === 'ok' ? '확인 풀기' : '맞음';
      ok.addEventListener('click', () => aiMark(F, { status: st === 'ok' ? 'ai' : 'ok' }));
      const no = document.createElement('button'); no.hidden = !!a.drawn; no.type = 'button'; no.className = 'aiNo' + (st === 'no' ? ' on' : ''); no.textContent = '아님'; no.title = st === 'no' ? '확인 풀기' : '아님 (수량에서 뺌)';
      no.addEventListener('click', () => aiMark(F, { status: st === 'no' ? 'ai' : 'no' }));
      const sel = document.createElement('select'); sel.className = 'aiCls'; sel.title = '종류 바꿈 (바꾸면 맞음)'; sel.setAttribute('aria-label', '종류 바꿈');
      AI_T.filter((k) => k !== 'unk' && (k === 'etc' ? cls === 'etc' : AI_LINE.has(k) === F.line)).map((k) => [k, k === 'etc' ? aiNm(F.f) : AI.name[k]]).concat([['_name', '직접 입력…']])
        .forEach(([v, t]) => { const o = document.createElement('option'); o.value = v; o.textContent = t; sel.appendChild(o); });
      sel.value = cls;
      sel.addEventListener('change', () => (sel.value === '_name' ? aiAskName(F, l2, sel) : aiMark(F, { cls: sel.value, status: 'ok' })));
      l2.append(ok, no, sel);
      if (a.drawn) {                                                     // 그려 넣은 것 = 맞음 · 아님 대신 지우기
        const x = document.createElement('button'); x.type = 'button'; x.className = 'aiDel'; x.textContent = '지우기';
        x.addEventListener('click', () => { AI.data.features = AI.data.features.filter((f) => f !== F.f); aiSet(AI.data); aiSaveSoon(); });
        l2.appendChild(x);
      }
    }
    if (host && aiHost('roadview_at')) {                                 // 이 자리 로드뷰 (JACK 1214 · 사람이 보고 맞음 / 아님 / 종류를 고르게 · 옛 프로그램 = 없음)
      const rb = document.createElement('button'); rb.type = 'button'; rb.className = 'aiRv'; rb.title = '이 자리 로드뷰 보기'; rb.setAttribute('aria-label', '이 자리 로드뷰 보기');
      rb.innerHTML = '<svg viewBox="0 0 24 24">' + AI_RV_SVG + '</svg>';
      rb.addEventListener('click', () => aiRview(F));
      l2.appendChild(rb);
    }
    if (ph) {
      const pb = document.createElement('button'); pb.type = 'button'; pb.className = 'aiPh'; pb.textContent = '사진'; pb.title = '360 사진 · ' + a.photo;
      pb.addEventListener('click', () => aiPhoto(F));
      l2.appendChild(pb);
    }
    if (pc) {                                                            // 원본 드론 사진 근거 (JACK 1214)
      const pb = document.createElement('button'); pb.type = 'button'; pb.className = 'aiPc'; pb.textContent = '원본'; pb.title = '원본 사진 조각' + (a.pname ? ' · ' + a.pname : '');
      pb.addEventListener('click', () => aiPcrop(F));
      l2.appendChild(pb);
    }
    row.appendChild(l2);
    return row;
  }
  // 이름 쳐 넣기 (JACK 1216 «이게 뭔지 쳐넣을 수 있게»): 종류 칸 자리에 글 칸 → Enter · 벗어남 = 저장 · Esc = 그만 · 쓴 이름은 다음부터 골라 넣음
  const AI_NAMES = ['흙 · 녹지', '화단', '잔디', '자갈', '배수로', '가드레일', '옹벽'];
  function aiNames() {
    const dl = $('aiNames'), L = [...new Set(AI.feats.filter((F) => F.f.cls === 'etc').map((F) => aiNm(F.f)).concat(AI_NAMES))];
    dl.textContent = '';
    L.forEach((t) => { const o = document.createElement('option'); o.value = t; dl.appendChild(o); });
  }
  function aiAskName(F, box, sel) {
    const old = F.f.cls === 'etc' ? aiNm(F.f) : '', inp = document.createElement('input');
    inp.type = 'text'; inp.maxLength = 20; inp.className = 'aiName'; inp.placeholder = '무엇인지 입력 → Enter'; inp.setAttribute('aria-label', '이름'); inp.setAttribute('list', 'aiNames'); inp.value = old;
    aiNames();
    let end = false;
    const done = (save) => {
      if (end) return;
      end = true;
      const t = inp.value.trim().replace(/\s+/g, ' ');
      if (save && t && t !== old) {
        const std = AI_T.find((k) => k !== 'unk' && k !== 'etc' && AI.name[k] === t && AI_LINE.has(k) === F.line);   // «아스팔트» 라고 치면 그 종류로
        aiMark(F, { cls: std || 'etc', status: 'ok', attrs: Object.assign({}, F.f.attrs, F.f.cls === 'unk' ? { from: 'unk' } : {}, std ? {} : { name: t }) });
      } else { AI.sig = ''; redraw(); }
    };
    inp.addEventListener('keydown', (e) => { e.stopPropagation(); if (e.isComposing) return; if (e.key === 'Enter') { e.preventDefault(); done(true); } else if (e.key === 'Escape') { e.preventDefault(); done(false); } });
    inp.addEventListener('blur', () => done(true));
    box.replaceChild(inp, sel); inp.focus(); inp.select();
  }
  // ---- 그려서 추가 (JACK 1216 «직접 추가가 어디에 추가하는 건지 모르겠어»): 종류 고르고 [화면에 그리기] → 점 찍기 → 길이 · 넓이는 저절로
  const AI_DW = [['sidewalk', 0], ['asphalt', 0], ['concrete', 0], ['unpaved', 0], ['etc', 0], ['curb', 1], ['wall', 1], ['etcL', 1]];
  function aiDrawUI() {
    const v = $('aiDwCls').value;
    $('aiDwName').hidden = v !== 'etc' && v !== 'etcL'; $('aiDwHw').hidden = v !== 'wall';
  }
  function aiDrawGo() {
    const v = $('aiDwCls').value, q = AI_DW.find((d) => d[0] === v);
    if (!HOST() || !q) return;
    if (!lines.length) { toast('관로 없음 → 관로 먼저'); return; }
    const name = $('aiDwName').value.trim().replace(/\s+/g, ' '), h = parseFloat($('aiDwH').value);
    if (v.indexOf('etc') === 0 && !name) { toast('이름 먼저 입력 (예: 화단)'); $('aiDwName').focus(); return; }
    if (v === 'wall' && !(h > 0)) { toast('석축 높이 → 0 보다 큰 값'); $('aiDwH').focus(); return; }
    AI.dw = { cls: v === 'etcL' ? 'etc' : v, line: !!q[1], name: name, h: v === 'wall' ? h : null };
    msStart(q[1] ? 'ail' : 'aia');
  }
  function aiFromMs() {
    const d = AI.dw, P = MS.pts.map((p) => p.slice());
    if (!d || !HOST()) { msClear(); return; }
    if (!d.line && crCross(P)) { toast('선이 서로 엇갈림 · 다시 찍기'); return; }
    if (!AI.data) AI.data = { version: 1, made: '', origin: [ORG[0], ORG[1], H0], features: [] };
    const o = Array.isArray(AI.data.origin) ? AI.data.origin.map(Number) : [ORG[0], ORG[1], H0], k = isNum(o[2]) ? o[2] - H0 : 0;
    const f = { id: 'd' + Date.now().toString(36), cls: d.cls, kind: d.line ? 'line' : 'area', pts: P.map((p) => [round(p[0] + ORG[0] - o[0], 3), round(p[1] + ORG[1] - o[1], 3), round(p[2] - k, 3)]),
      height: d.h, conf: 1, src: ['manual'], attrs: Object.assign({ state: '모름', material: '', photo: null, drawn: true }, d.cls === 'etc' ? { name: d.name } : {}), status: 'ok', note: '직접 그림' };
    const sel0 = AI.sel;
    AI.data.features.push(f); AI.sel = f.id; aiSet(AI.data);
    const F = AI.byId.get(f.id), v = F ? aiInMeas(F) : 0;
    if (!(v > 0.01)) {
      AI.data.features = AI.data.features.filter((q) => q !== f); AI.sel = sel0; aiSet(AI.data);
      toast('임시점용 밖 → 주황 점선 안에 그리기'); return;
    }
    f.attrs[d.line ? 'length' : 'area'] = round(F.meas, 1);
    AI.vis[d.cls] = true; lsSet(AI_VIS_KEY, AI.vis);
    msClear(); aiSaveSoon();
    toast(aiNm(f) + ' 추가 · ' + aiMeas(F) + (F.meas - v > 0.1 ? ' (임시점용 밖 · 겹친 곳 뺌)' : ''));
  }
  // ---- 직접 입력 (JACK 1214 · 도형 없음 · 확인된 항목 · AI 다시 인식해도 남음 = ai_budae.merge 가 사람이 고른 것으로 둠)
  function aiManRow(M, host) {
    const f = M.f, cls = f.cls, row = document.createElement('div'), unit = AI_LINE.has(cls) ? 'm' : 'm²';
    row.className = 'aiRow man';
    row.style.setProperty('--c', AI_COL[cls]);
    Object.assign(row.dataset, { id: M.id, st: 'man', cls: cls });
    const l1 = document.createElement('div'); l1.className = 'aiL1';
    const go = document.createElement('span'); go.className = 'aiGo';
    const L = lines.find((l) => String(l.src) === String(f.attrs && f.attrs.pipe));
    go.title = '직접 입력' + (L ? ' · ' + (L.base || L.label || '관') : '') + (f.note ? ' · ' + String(f.note) : '');
    const b = document.createElement('b'); b.textContent = AI.name[cls];
    go.append(b, ' · ' + num(f.qty, 0).toFixed(1) + ' ' + unit + (cls === 'wall' && isNum(f.height) ? ' · 높이 ' + Number(f.height).toFixed(1) : '') + (f.note ? ' · ' + String(f.note) : ''));
    const tg = document.createElement('span'); tg.className = 'tag ok'; tg.textContent = '직접 입력';
    l1.append(go, tg);
    if (host) {
      const x = document.createElement('button'); x.type = 'button'; x.className = 'aiDel'; x.textContent = '지우기'; x.title = '직접 입력 지우기';
      x.addEventListener('click', () => aiManDel(M));
      l1.appendChild(x);
    }
    row.appendChild(l1);
    return row;
  }
  function aiManDel(M) {
    if (!HOST() || !AI.data) return;
    AI.data.features = AI.data.features.filter((f) => f !== M.f);
    aiSet(AI.data); aiSaveSoon();
  }
  function aiManAdd() {
    if (!HOST()) return;
    const cls = $('aiManCls').value, v = parseFloat($('aiManQty').value), note = String($('aiManNote').value || '').trim().slice(0, 60);
    if (AI_MAN_T.indexOf(cls) < 0) return;
    if (!lines.length) { toast('관로 없음 → 관로 먼저'); return; }
    if (!(v > 0)) { toast('수량 → 0 보다 큰 값'); $('aiManQty').focus(); return; }
    const h = cls === 'wall' ? parseFloat($('aiManH').value) : NaN;   // 석축 = 높이 (넓이 = 길이 × 높이 · JACK 1214)
    if (cls === 'wall' && !(h > 0)) { toast('석축 높이 → 0 보다 큰 값'); $('aiManH').focus(); return; }
    if (!AI.data) AI.data = { version: 1, made: '', origin: [ORG[0], ORG[1], H0], features: [] };   // AI 인식 전에도 직접 입력 됨
    const L = qtyLine() || lines[0];
    AI.data.features.push({ id: 'm' + Date.now().toString(36), cls: cls, kind: 'manual', pts: [], qty: round(v, 2), height: cls === 'wall' ? round(h, 2) : null, conf: 1, src: ['manual'],
      attrs: { state: '모름', material: '', photo: null, unit: AI_LINE.has(cls) ? 'm' : 'm²', pipe: L.src }, status: 'ok', note: note });
    aiSet(AI.data); aiSaveSoon();
    $('aiManQty').value = ''; $('aiManNote').value = ''; $('aiManH').value = '';
  }
  function aiUI() {
    const host = !!HOST(), open = catIs('ai'), sig = [aiKey(), host, AI.phBad, open, AI.p360, AI.openN, lines.length > 0].join('|');
    if (sig === AI.sig) return;
    AI.sig = sig;
    const has = !!AI.data, cnt = {}, cntNo = {};
    AI_T.forEach((k) => { cnt[k] = 0; cntNo[k] = 0; });
    let nAi = 0, nOk = 0, nNo = 0;
    const inZ = AI.feats.filter(aiInZ), nz = inZ.length;
    for (const F of inZ) { const st = aiSt(F); if (st === 'no') { cntNo[F.f.cls]++; nNo++; } else cnt[F.f.cls]++; if (st === 'ai') nAi++; else if (st === 'ok') nOk++; }
    const tg = $('aiTag'), nm = AI.man.length;
    tg.textContent = !has || !nz ? '' : nAi ? '확인 전 ' + nAi : '확인 끝';   // «미확인» = 종류를 모르는 넓이에만 씀 (JACK 1216 «미확인이 1인데 왜 노란 글씨엔 2»)
    tg.classList.toggle('ok', has && nz > 0 && !nAi);
    tabBadge('review', has && nz ? nAi : 0);                             // 검토 탭 숫자 = 미확인 (JACK 1214)
    if (!open) return;
    $('aiNone').hidden = (has && nz > 0) || nm > 0;
    $('aiMan').hidden = !host || !lines.length;                         // 직접 추가 (JACK 1214)
    if (!$('aiDwCls').options.length) {
      AI_DW.forEach(([k, ln]) => { const o = document.createElement('option'); o.value = k; o.textContent = (k.indexOf('etc') ? AI.name[k] : '기타') + (ln ? ' (길이)' : ' (넓이)'); $('aiDwCls').appendChild(o); });
      aiNames(); aiDrawUI();
    }
    { const L = lines.length ? qtyLine() || lines[0] : null; $('aiManTo').textContent = L ? '«' + (L.base || L.label || dTxt(L.dia)) + '» 수량표에 더함' : ''; }
    if (!$('aiManCls').options.length) {
      AI_MAN_T.forEach((k) => { const o = document.createElement('option'); o.value = k; o.textContent = AI.name[k]; $('aiManCls').appendChild(o); });
      $('aiManU').textContent = 'm';
    }
    $('aiNone').textContent = !lines.length ? '관로 없음 → 관로를 불러오면 임시점용 영역에 걸린 것만 봄' : has ? 'AI 찾은 것 없음 (임시점용 안)' : 'AI 인식 안 함';
    $('aiRun').querySelector('span').textContent = has ? 'AI 다시 인식' : 'AI 인식';
    $('ai360Row').hidden = !host || !AI.p360;
    $('ai360Name').textContent = AI.p360 ? '360 · ' + AI.p360.replace(/[\\/]+$/, '').split(/[\\/]/).pop() : '';
    $('ai360Name').title = AI.p360;
    setOn($('ai360'), !!AI.p360);
    $('aiKinds').hidden = !has || !nz;
    if (!AI.kBuilt) aiKindsBuild();
    AI_T.forEach((k) => {
      const b = $('aiK_' + k);
      b.querySelector('span').textContent = AI.name[k];
      b.querySelector('.n').textContent = String(cnt[k]);
      b.title = AI.name[k] + ' · 후보 ' + cnt[k] + (cntNo[k] ? ' · 아님 ' + cntNo[k] : '') + ' (누르기 = 보이기 켜고 끄기)';
      b.disabled = !cnt[k] && !cntNo[k];
      b.hidden = (k === 'unk' || k === 'etc') && b.disabled;                              // 미확인 단추 = 미확인 구간 있을 때만 (옛 결과 = 예전처럼 여섯 · JACK 1214)
      setOn(b, AI.vis[k]);
    });
    $('aiHead').hidden = !has || (!nz && !nm);
    const hid = AI_T.filter((k) => !AI.vis[k] && cnt[k]).map((k) => AI.name[k] + ' ' + cnt[k]);   // 꺼 둔 종류 = 목록에 없음 → 몇 개인지 적음
    // 판단 근거 · 촬영 조건 알림 한 줄 (JACK 1214 · basis photo = 원본 사진 + 정사 · notes = «원본 사진 없음 → 정사영상 기준» · «연석 판정 신뢰 낮음 …»)
    const nts = has && Array.isArray(AI.data.notes) ? AI.data.notes.filter((x) => typeof x === 'string' && x).slice(0, 3) : [];
    $('aiNote').textContent = (has && AI.data.basis === 'photo' ? ['근거 · 원본 사진 + 정사영상'] : []).concat(nts, hid.length ? ['목록에서 숨김 = ' + hid.join(', ')] : []).join(' · ');
    $('aiNote').hidden = !has || !nz || !$('aiNote').textContent;
    $('aiSum').textContent = '후보 ' + (nz - nNo) + ' · 확인 ' + (nOk + nNo) + ' / ' + nz + ' (임시점용 안)' + (nm ? ' · 직접 ' + nm : '');
    // 차례 = 열 때 · 읽을 때 · 종류 단추 바꿀 때만 (확인 안 한 것 → 360 다름 → 신뢰도 낮은 것)
    const ordK = AI.lgen + '|' + AI.openN + '|' + AI_T.map((k) => (AI.vis[k] ? 1 : 0)).join('') + '|' + AIZ.ver;
    if (ordK !== AI.ordK) {
      AI.ordK = ordK;
      const rk = { ai: 0, ok: 1, no: 2 };
      AI.order = AI.feats.filter(aiShow)
        .sort((a, b) => rk[aiSt(a)] - rk[aiSt(b)] || aiMis(b) - aiMis(a) || num(a.f.conf, 1) - num(b.f.conf, 1) || a.i - b.i).map((F) => F.id);
    }
    const box = $('aiList'), phB = !!aiPhBase(), ids = AI.order.filter((id) => AI.byId.has(id) && aiShow(AI.byId.get(id)));
    box.textContent = '';
    AI.man.forEach((M) => box.appendChild(aiManRow(M, host)));         // 직접 입력 먼저 (JACK 1214)
    ids.slice(0, AI_ROWS).forEach((id) => box.appendChild(aiRow(AI.byId.get(id), host, phB)));
    $('aiMore').textContent = ids.length > AI_ROWS ? '… ' + (ids.length - AI_ROWS) + '개 더 (종류 단추로 줄이기)' : '';
    const sr = box.querySelector('.aiRow.sel');
    if (sr) sr.scrollIntoView({ block: 'nearest' });
  }
  CAT.ai.hook = (on) => { if (on) AI.openN++; AI.sig = ''; aiUI(); redraw(); };   // 펴면 경계 보임 · 접으면 숨김
  $('aiRun').addEventListener('click', aiStart);
  $('ai360').addEventListener('click', () => call('pick_folder').then((p) => { if (p) { AI.p360 = String(p); lsSet(AI_360_KEY, AI.p360); AI.sig = ''; } }));
  $('ai360X').addEventListener('click', () => { AI.p360 = ''; lsSet(AI_360_KEY, ''); AI.sig = ''; });
  $('aiQty').addEventListener('click', () => (QT.on && QT.view === 'budae' ? qShow(false) : qShow(true, 'budae')));
  $('aiDwCls').addEventListener('change', aiDrawUI);
  $('aiDwGo').addEventListener('click', aiDrawGo);
  $('aiManAdd').addEventListener('click', aiManAdd);                     // 직접 추가 (JACK 1214)
  $('aiManQty').addEventListener('keydown', (e) => { if (e.key === 'Enter') aiManAdd(); });
  $('aiManH').addEventListener('keydown', (e) => { if (e.key === 'Enter') aiManAdd(); });
  $('aiManCls').addEventListener('change', () => { $('aiManU').textContent = AI_LINE.has($('aiManCls').value) ? 'm' : 'm²'; $('aiManHw').hidden = $('aiManCls').value !== 'wall'; });
  AI.p360 = String(lsGet(AI_360_KEY) || '');
  aiSet(window.RV_AI);
  const homeAi = beforeHome;
  beforeHome = () => Promise.all([homeAi(), aiFlush()]);
  window.addEventListener('pagehide', () => { if (AI.saveT) aiFlush(); });

  // ---------------------------------------------------------------- 간단 부지정지 (JACK 1127 «초기단계에 구사하는 정도 · 부지정지 애드인처럼 거창하게는 아니고»)
  // 부지 = 도면 좌표 다각형 [[E, N], …] + 계획고 el + 절토 사면 1:cs · 성토 사면 1:fs · 소단 = 사면 높이 bh 마다 폭 bw 평평 (0 = 없음).
  // 기하 = 벡터 (JACK 1127 «깨짐 · 계단 없이 샤프하게»): 평탄면 = 다각형 그대로 (계획고 · 귀 자르기 삼각분할 · 테두리와 정확히 일치)
  //   사면 = 테두리에서 바깥으로 광선 (변 = 바깥 법선 · GD_RAY m 마다 · 볼록 꼭짓점 = 부채 GD_FAN° 마다 · 오목 꼭짓점 = 이웃 변 광선이 이등분선에서 만남)
  //   광선마다 땅 (dem.js) 과 사면 (1:n · bh 높이마다 bw 소단) 이 만나는 거리 (데이라이트) 를 1차원으로 찾음 (GD_DT 걸음 + 이분법 · 절토 / 성토도 광선마다)
  //   → 사면 그물 = 이웃 광선 사이 띠 (테두리 · 소단 선 · 데이라이트 선 꺾임점끼리 지퍼) · 다른 변이 더 가까워지면 그 광선은 거기서 멈춤 (오목한 곳 겹침 없음)
  //   수량 = 그 세모들을 격자 (0.25 m ~) 에 찍어 마디마다 (정지 − 땅) × 칸 넓이 · 정지 면적 = 세모 넓이 합 · 평탄면 = 다각형 넓이.
  // 그림 = 정지 면 그물 (실사 질감 viewer/textures · ambientCG CC0 · 평탄면 쇄석 · 절토 흙 · 성토 풀 · 소단 자갈 · 못 읽으면 셰이더 결)
  //   + 정지 범위 (세모 합) 안 모델 면은 버림 (부호 거리 질감 gz · 이중선형 = 경계가 화소보다 매끈 · MESH · 맨땅 셰이더 GD_CUT)
  //   + 데이라이트 둘레 «치마» (정지 면 끝 → 그 자리 모델 면 · 땅 + 3 m 까지 · 맨땅 ≠ 모델 면인 곳 틈 막음).
  // 땅 = dem.js (맨땅 DTM) → 없으면 3D 모델 면 높이 지도 → 없으면 파일 땅 높이 (하천 rvGround 와 같은 차례).
  // 저장 = 프로그램 save_grade (data/grade.js · window.RV_GRADE · 0.8 초 모아 · 처음 화면 · 닫을 때) · 브라우저 (웹 공유) = 보기만.
  const GD_DEF = { cs: 1.0, fs: 1.5, bh: 5.0, bw: 1.0 };
  const GD_LIM = { el: [-1000, 9000], cs: [0.1, 10], fs: [0.1, 10], bh: [0, 50], bw: [0, 20] };
  const GD_RAY = 0.4, GD_FAN = 6, GD_DT = 0.25, GD_MCAP = 150, GD_EMAX = 256, GD_QC = 0.25, GD_QN = 250000, GD_TEX = 2048;
  // 흙 수지 (JACK 1214 «정지 공사비가 너무 쌈» — 흙쌓기 단가는 펴고 다지는 품뿐): 모자란 흙 = 순성토 (성토 − 절토) → 운반 + 흙 값 · 남는 흙 = 사토 (절토 − 성토) → 운반
  //   토량 환산 (흐트러진 · 다져진 상태 부피 차이) 은 안 넣음 = 초기 검토용 · 전체 칸은 부지를 모두 합친 흙으로 다시 셈 (한 부지의 남는 흙을 다른 부지에 씀)
  const GD_Q = [['gd_cut', '절토', 'm³'], ['gd_fill', '성토', 'm³'], ['gd_borrow_h', '순성토 운반', 'm³'], ['gd_borrow_m', '순성토 재료 (흙 값)', 'm³'], ['gd_spoil', '사토 운반', 'm³'],
    ['gd_pad', '평탄면', 'm²'], ['gd_area', '정지 면적', 'm²'], ['gd_rlen', '도로 연장', 'm'], ['gd_rpave', '도로 포장', 'm²'], ['gd_rwalk', '보도 포장 (블록)', 'm²'], ['gd_rcurb', '도로 경계석', 'm']];
  const gdBal = (q) => { const c = q.gd_cut < 0.05 ? 0 : q.gd_cut, f = q.gd_fill < 0.05 ? 0 : q.gd_fill, b = Math.max(0, f - c);   // 0.05 m³ 아래 = 0 (수량 0.0 인데 금액만 찍히지 않게)
    q.gd_cut = c; q.gd_fill = f; q.gd_borrow_h = b; q.gd_borrow_m = b; q.gd_spoil = Math.max(0, c - f); return q; };
  const GD_F = [['el', '계획고 EL', 0.1, 'm', '평탄면 높이 (표고)'], ['cs', '절토 사면 1:', 0.1, '', '절토 사면 구배 (수직 1 : 수평 n)'], ['fs', '성토 사면 1:', 0.1, '', '성토 사면 구배 (수직 1 : 수평 n)'],
    ['bh', '소단 높이마다', 0.5, 'm', '사면 높이 이만큼마다 소단 (0 = 없음)'], ['bw', '소단 폭', 0.1, 'm', '소단 평평한 폭 (0 = 없음)']];
  const GD = { sites: [], sel: -1, nid: 1, gen: 0, show: true, saveT: 0, memo: new Map(), mh: new Map(), mk: '', tex: null, rect: null, tn: [1, 1], dummy: null, sig: '', setK: '',
    txTried: false, txc: null, txn: null, txd: null, rdrag: -1, rsel: -1, rz: null, rmoved: false, keep: [], rsolve: null };
  const GD_IN = {};
  GD_READY = true;
  // 부지정지 면 높이 (관로 좌표 → 절대 표고) · 정지 범위 밖 · 숨김 · 부지 없음 = NaN (수량 격자 gdRes().G 를 그대로 읽음)
  function gdHAt(e, n) {
    if (!GD.show || !GD.sites.length) return NaN;
    const x = e + TX, y = n + TY;
    for (let q = GD.sites.length - 1; q >= 0; q--) {                    // 겹치면 나중에 만든 것이 위 (누르기 gdTap 과 같은 차례)
      const s = GD.sites[q];
      let G, r; try { r = gdRes(s); G = r.G; } catch (err) { continue; }
      if (s.kind === 'road') {                                           // 도로 = 그물 세모 보간 (긴 도로는 수량 격자가 거칠어 계단 · 빠짐 → 셈 모듈의 정확한 높이)
        if (!r.road || !r.road.ok) continue;
        const h = RD.heightAt(r.road, x, y);
        if (Number.isFinite(h)) return h;
        continue;
      }
      const i = Math.floor((x - G.X0) / G.c), j = Math.floor((y - G.Y0) / G.c);
      if (i < 0 || j < 0 || i >= G.nx || j >= G.ny) continue;
      const id = j * G.nx + i;
      if (G.cls[id] && Number.isFinite(G.z[id])) return G.z[id];
    }
    return NaN;
  }
  const gdHost = () => { const h = HOST(); return !!h && typeof h.save_grade === 'function'; };
  // 부지 그리기 · 값 바꾸기 = 웹 (브라우저 · 태블릿) 에서도 됨 — 관로와 같게 «검토용 · 저장 안 됨» (JACK 1214 «관로는 되고 부지는 안 되면 일관성 없음») · 스마트폰 = 보기 전용
  const gdCan = () => DEV !== 'mob';
  const gdG = (x, y) => rvGround(x - TX, y - TY);                      // 세계 (x, y) → 땅 표고 (절대 · NaN = 모름)
  function gdIn(P, x, y) {
    let c = false;
    for (let i = 0, j = P.length - 1; i < P.length; j = i++) if ((P[i][1] > y) !== (P[j][1] > y) && x < (P[j][0] - P[i][0]) * (y - P[i][1]) / (P[j][1] - P[i][1]) + P[i][0]) c = !c;
    return c;
  }
  function gdBox(P) {
    let x0 = Infinity, x1 = -Infinity, y0 = Infinity, y1 = -Infinity;
    for (const p of P) { x0 = Math.min(x0, p[0]); x1 = Math.max(x1, p[0]); y0 = Math.min(y0, p[1]); y1 = Math.max(y1, p[1]); }
    return [x0, y0, x1, y1];
  }
  const gdW = (s) => s.pts.map((p) => [p[0] - ORG[0], p[1] - ORG[1]]);   // 도면 좌표 → 세계
  // 파일 · 그린 것 → 부지 (점 셋 이상 · 1 m² 이상 · 값은 한도 안 · 없으면 기본값)
  function gdClean(q, i) {
    if (q && q.kind === 'road') return gdRoadClean(q, i);
    if (!q || !Array.isArray(q.pts)) return null;
    const pts = [];
    for (const p of q.pts) {
      if (!Array.isArray(p) || !isNum(p[0]) || !isNum(p[1])) continue;
      const e = round(Number(p[0]), 3), n = round(Number(p[1]), 3), l = pts[pts.length - 1];
      if (!l || Math.abs(l[0] - e) + Math.abs(l[1] - n) > 1e-3) pts.push([e, n]);
    }
    if (pts.length > 3 && Math.abs(pts[0][0] - pts[pts.length - 1][0]) + Math.abs(pts[0][1] - pts[pts.length - 1][1]) < 1e-3) pts.pop();   // 닫힌 끝점 = 첫 점
    if (pts.length < 3 || Math.abs(area2(pts)) / 2 < 1) return null;
    const v = (k, d) => (isNum(q[k]) ? clamp(Number(q[k]), GD_LIM[k][0], GD_LIM[k][1]) : d);
    return { name: String(q.name || '').slice(0, 40) || '부지 ' + (i + 1), pts: pts, el: round(v('el', H0), 3), cs: v('cs', GD_DEF.cs), fs: v('fs', GD_DEF.fs), bh: v('bh', GD_DEF.bh), bw: v('bw', GD_DEF.bw), id: 0, v: 0 };
  }
  // 다각형 안 땅 평균 (새 부지 계획고 · [땅 평균]) · 0.1 m
  function gdMean(pts) {
    const P = pts.map((p) => [p[0] - ORG[0], p[1] - ORG[1]]), b = gdBox(P), st = Math.max(0.5, Math.sqrt((b[2] - b[0]) * (b[3] - b[1]) / 2500));
    let s = 0, n = 0;
    for (let y = b[1] + st / 2; y < b[3]; y += st) for (let x = b[0] + st / 2; x < b[2]; x += st) {
      if (!gdIn(P, x, y)) continue;
      const g = gdG(x, y);
      if (Number.isFinite(g)) { s += g; n++; }
    }
    if (n) return round(s / n, 1);
    const g = gdG((b[0] + b[2]) / 2, (b[1] + b[3]) / 2);
    return round(Number.isFinite(g) ? g : V.tgt[2] + H0, 1);
  }
  // 테두리에서 d m 떨어진 사면 높이 (1:n · bh 높이마다 bw 평평한 소단) → [높이, 소단 위?]
  function gdProf(d, n, bh, bw) {
    if (!(bh > 0 && bw > 0)) return [d / n, false];
    const s = bh * n, k = Math.floor(d / (s + bw)), r = d - k * (s + bw);
    return r > s ? [(k + 1) * bh, true] : [k * bh + r / n, false];
  }
  // 테두리 변 (거리 셈 · 꼭짓점 많으면 줄임) → [ax, ay, dx, dy, x0, y0, x1, y1] 줄 · 점 (x, y) 에서 테두리까지 거리
  function gdEdges(P) {
    const S = gdSimp(P, 0.02), ne = S.length, E = new Float64Array(ne * 8);
    S.forEach((a, k) => { const q = S[(k + 1) % ne]; E.set([a[0], a[1], q[0] - a[0], q[1] - a[1], Math.min(a[0], q[0]), Math.min(a[1], q[1]), Math.max(a[0], q[0]), Math.max(a[1], q[1])], k * 8); });
    return E;
  }
  function gdDistE(E, x, y) {
    let best = Infinity;
    for (let k = 0; k < E.length; k += 8) {
      const ex = Math.max(E[k + 4] - x, 0, x - E[k + 6]), ey = Math.max(E[k + 5] - y, 0, y - E[k + 7]);
      if (ex * ex + ey * ey >= best) continue;
      const dx = E[k + 2], dy = E[k + 3], L2 = dx * dx + dy * dy;
      let t = L2 > 0 ? ((x - E[k]) * dx + (y - E[k + 1]) * dy) / L2 : 0;
      t = t < 0 ? 0 : t > 1 ? 1 : t;
      const px = E[k] + dx * t - x, py = E[k + 1] + dy * t - y, d2 = px * px + py * py;
      if (d2 < best) best = d2;
    }
    return Math.sqrt(best);
  }
  // 귀 자르기 삼각분할 (반시계 다각형 → [[i, j, k], …] · 못 자르면 남은 것 부채)
  function gdEar(P) {
    const idx = P.map((p, i) => i), out = [], cr = (a, b, c) => (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]);
    while (idx.length > 3) {
      let cut = false;
      for (let k = 0; k < idx.length && !cut; k++) {
        const i0 = idx[(k + idx.length - 1) % idx.length], i1 = idx[k], i2 = idx[(k + 1) % idx.length], a = P[i0], b = P[i1], c = P[i2];
        if (cr(a, b, c) <= 1e-12) continue;
        let inside = false;
        for (const j of idx) { if (j !== i0 && j !== i1 && j !== i2 && cr(a, b, P[j]) >= 0 && cr(b, c, P[j]) >= 0 && cr(c, a, P[j]) >= 0) { inside = true; break; } }
        if (inside) continue;
        out.push([i0, i1, i2]); idx.splice(k, 1); cut = true;
      }
      if (!cut) break;                                                   // 변이 엇갈린 다각형 등
    }
    for (let k = 1; k + 1 < idx.length; k++) out.push([idx[0], idx[k], idx[k + 1]]);
    return out;
  }
  // 테두리 광선 (반시계 다각형): 볼록 꼭짓점 = 부채 (앞 변 법선 → 뒤 변 법선) · 곧음 = 하나 · 변 안 = GD_RAY m 마다 그 변 법선
  //   오목 꼭짓점 = 골 광선 (두 변에서 같은 거리인 가운데 선 · sc = 1 / cos(반각) → t 는 늘 «변까지 거리» 라 높이 · 소단이 양쪽 사면과 같음) ·
  //   골이 꺾이는 곳 (소단 · 땅 만나는 끝) 마다 두 변 위에 발을 하나씩 더 놓아 양쪽 사면이 골 선에서 딱 맞물림 (JACK 1216 «오목한 부분이 깨짐»: 전에는 길이 0 이라 V 틈이 났음)
  function gdRays(P, s, E) {
    const n = P.length, out = [], nrm = (a, b) => { const dx = b[0] - a[0], dy = b[1] - a[1], l = Math.hypot(dx, dy) || 1; return [dy / l, -dx / l]; };
    const val = P.map((a, i) => {                                        // 오목 꼭짓점 → { ry 골 광선, ft 변 위 발 거리 } · 아니면 null
      const pv = P[(i + n - 1) % n], b = P[(i + 1) % n], n0 = nrm(pv, a), n1 = nrm(a, b), cr = (a[0] - pv[0]) * (b[1] - a[1]) - (a[1] - pv[1]) * (b[0] - a[0]), bx = n0[0] + n1[0], by = n0[1] + n1[1], l = Math.hypot(bx, by);
      if (!(cr < 0) || Math.abs(n0[0] * n1[1] - n0[1] * n1[0]) < 1e-9 || l < 0.1) return null;   // 곧음 · 볼록 · 거의 접힌 꺾임 (174° 넘게)
      const c = l / 2, ry = { o: a, d: [bx / l, by / l], z0: false, sc: 1 / c }, th = Math.sqrt(Math.max(0, 1 - c * c)) / c;
      return { ry: ry, ft: gdRay(s, E, ry).pts.slice(1).map((q) => q[3] * th) };
    });
    for (let i = 0; i < n; i++) {
      const pv = P[(i + n - 1) % n], a = P[i], b = P[(i + 1) % n], n0 = nrm(pv, a), n1 = nrm(a, b);
      const cr = (a[0] - pv[0]) * (b[1] - a[1]) - (a[1] - pv[1]) * (b[0] - a[0]), sn = n0[0] * n1[1] - n0[1] * n1[0], cs = n0[0] * n1[0] + n0[1] * n1[1];
      if (cr > 0 && sn > 1e-9) {
        const t0 = Math.atan2(n0[1], n0[0]), da = Math.atan2(sn, cs), m = Math.max(1, Math.ceil(da / (GD_FAN * D2R)));
        for (let k = 0; k <= m; k++) { const t = t0 + da * k / m; out.push({ o: a, d: [Math.cos(t), Math.sin(t)], z0: false }); }
      } else if (val[i]) out.push(val[i].ry);
      else out.push({ o: a, d: n1, z0: cr < 0 && Math.abs(sn) > 1e-9 });
      const L = Math.hypot(b[0] - a[0], b[1] - a[1]), m = Math.max(1, Math.ceil(L / GD_RAY)), S = [];
      for (let k = 1; k < m; k++) S.push(L * k / m);
      for (const [v, g] of [[val[i], (q) => q], [val[(i + 1) % n], (q) => L - q]]) if (v) for (const q of v.ft) { const x = g(q); if (q < L - 1e-3 && x > 1e-3 && x < L - 1e-3) S.push(x); }
      S.sort((x, y) => x - y);
      S.forEach((x, k) => { if (!k || x - S[k - 1] > 1e-3) out.push({ o: [a[0] + (b[0] - a[0]) * x / L, a[1] + (b[1] - a[1]) * x / L], d: n1, z0: false }); });
    }
    return out;
  }
  // 광선 하나: 데이라이트 거리 (땅 = 사면) · 다른 변이 더 가까워지는 곳 (clamp) · GD_MCAP (trunc) 중 먼 것까지 → 꺾임점 [x, y, z, t, 갈래 (1 절토 · 2 성토 · 3 소단)]
  function gdRay(s, E, ry) {
    const zp = s.el, sc = ry.sc || 1, at = (t) => [ry.o[0] + ry.d[0] * t * sc, ry.o[1] + ry.d[1] * t * sc];
    const g0 = ry.z0 ? NaN : gdG(...at(0.03)), side = g0 > zp + 0.005 ? 1 : g0 < zp - 0.005 ? -1 : 0;
    const p0 = [ry.o[0], ry.o[1], zp, 0, 0];
    if (!side) return { pts: [p0], side: 0, cl: false, tr: false, d: ry.d };
    const n = side > 0 ? s.cs : s.fs;
    const f = (t) => { const q = at(t), g = gdG(q[0], q[1]); return Number.isFinite(g) ? side * (g - zp) - gdProf(t, n, s.bh, s.bw)[0] : NaN; };   // > 0 = 아직 깎거나 쌓을 것
    const ok = (t) => gdDistE(E, ...at(t)) >= t - 0.02 - 0.002 * t;
    const day = (lo, hi) => { for (let i = 0; i < 14; i++) { const m = (lo + hi) / 2; if (f(m) > 0) lo = m; else hi = m; } return (lo + hi) / 2; };
    let a = 0, te = 0, cl = false, tr = false;
    for (;;) {
      const b = Math.min(a + GD_DT, GD_MCAP);
      if (!ok(b)) {                                                      // 다른 변이 더 가까움 (오목한 곳) → 그 경계까지
        let lo = a, hi = b;
        for (let i = 0; i < 14; i++) { const m = (lo + hi) / 2; if (ok(m)) lo = m; else hi = m; }
        te = f(lo) > 0 ? lo : day(a, lo); cl = f(lo) > 0;
        break;
      }
      const fb = f(b);
      if (Number.isNaN(fb)) { te = a; break; }                            // 땅 모름 → 거기서 멈춤
      if (!(fb > 0)) { te = day(a, b); break; }
      if (b >= GD_MCAP) { te = b; tr = true; break; }
      a = b;
    }
    const pts = [p0], bk = [];
    if (s.bh > 0 && s.bw > 0) for (let k = 0, sl = s.bh * n; k * (sl + s.bw) + sl < te; k++) bk.push(k * (sl + s.bw) + sl, (k + 1) * (sl + s.bw));
    const add = (t) => { const q = at(t), r = gdProf(t, n, s.bh, s.bw); pts.push([q[0], q[1], zp + side * r[0], t, 0]); };
    for (const t of bk) if (t < te - 1e-6) add(t);
    if (te > 1e-6) add(te);
    for (let i = 0; i + 1 < pts.length; i++) pts[i][4] = gdProf((pts[i][3] + pts[i + 1][3]) / 2, n, s.bh, s.bw)[1] ? 3 : side > 0 ? 1 : 2;
    return { pts: pts, side: side, cl: cl, tr: tr, d: ry.d, sc: ry.sc };
  }
  // 세모들이 그 점을 덮는가 (2 m 칸에 나눠 둠)
  function gdCover(T) {
    const M = new Map(), S = 2;
    T.forEach((t) => { const [a, b, d] = t.p; for (let i = Math.floor(Math.min(a[0], b[0], d[0]) / S); i <= Math.floor(Math.max(a[0], b[0], d[0]) / S); i++) for (let j = Math.floor(Math.min(a[1], b[1], d[1]) / S); j <= Math.floor(Math.max(a[1], b[1], d[1]) / S); j++) { const k = i + ',' + j, L = M.get(k); if (L) L.push(t.p); else M.set(k, [t.p]); } });
    return (x, y) => (M.get(Math.floor(x / S) + ',' + Math.floor(y / S)) || []).some(([a, b, d]) => { const f = (p, q) => (q[0] - p[0]) * (y - p[1]) - (q[1] - p[1]) * (x - p[0]), u = f(a, b), v = f(b, d), w = f(d, a); return (u >= -1e-7 && v >= -1e-7 && w >= -1e-7) || (u <= 1e-7 && v <= 1e-7 && w <= 1e-7); });
  }
  // 닫힌 고리 꼭짓점 줄이기 (Douglas–Peucker · 테두리 거리 셈만 · GD_EMAX 넘을 때)
  function gdSimp(P, tol) {
    if (P.length <= GD_EMAX) return P;
    const Q = P.concat([P[0]]);
    let out = P;
    for (let t = tol, it = 0; it < 14 && out.length > GD_EMAX; it++, t *= 2) {
      const keep = new Uint8Array(Q.length), st = [[0, Q.length - 1]];
      keep[0] = 1;
      while (st.length) {
        const [a, b] = st.pop();
        let md = -1, mi = -1;
        for (let i = a + 1; i < b; i++) { const d = distPtSeg(Q[i][0], Q[i][1], Q[a][0], Q[a][1], Q[b][0], Q[b][1]); if (d > md) { md = d; mi = i; } }
        if (mi > 0 && md > t) { keep[mi] = 1; st.push([a, mi], [mi, b]); }
      }
      out = P.filter((p, i) => keep[i]);
    }
    return out.length >= 3 ? out : P;
  }
  // 세모를 격자 마디 (칸 가운데) 에 찍기: 마디마다 처음 덮은 세모의 높이 · 갈래 (세모 = [x, y, z] 셋 + 갈래 k)
  function gdRaster(T, G, z, cls) {
    const c = G.c;
    for (const t of T) {
      const [a, b, d] = t.p, ar = (b[0] - a[0]) * (d[1] - a[1]) - (b[1] - a[1]) * (d[0] - a[0]);
      if (Math.abs(ar) < 1e-12) continue;
      const i0 = Math.max(0, Math.ceil((Math.min(a[0], b[0], d[0]) - G.X0) / c - 0.5)), i1 = Math.min(G.nx - 1, Math.floor((Math.max(a[0], b[0], d[0]) - G.X0) / c - 0.5));
      const j0 = Math.max(0, Math.ceil((Math.min(a[1], b[1], d[1]) - G.Y0) / c - 0.5)), j1 = Math.min(G.ny - 1, Math.floor((Math.max(a[1], b[1], d[1]) - G.Y0) / c - 0.5));
      for (let j = j0; j <= j1; j++) {
        const y = G.Y0 + (j + 0.5) * c;
        for (let i = i0; i <= i1; i++) {
          const id = j * G.nx + i;
          if (cls[id]) continue;
          const x = G.X0 + (i + 0.5) * c;
          const w1 = ((d[0] - x) * (a[1] - y) - (d[1] - y) * (a[0] - x)) / ar, w2 = ((a[0] - x) * (b[1] - y) - (a[1] - y) * (b[0] - x)) / ar, w0 = 1 - w1 - w2;
          if (w0 < -1e-9 || w1 < -1e-9 || w2 < -1e-9) continue;
          z[id] = w0 * a[2] + w1 * b[2] + w2 * d[2]; cls[id] = t.k + 1;
        }
      }
    }
  }
  // 정지 셈 (벡터): 평탄면 세모 + 사면 세모 (광선 사이 지퍼) · 광선 끝 (치마) → 수량 격자 Q (z 절대 · cls 0 그대로 · 1 평탄면 · 2 절토 · 3 성토 · 4 소단 · g 땅)
  function gdRes(s) {
    if (s.kind === 'road') {                                             // 도로 = 같은 결과 꼴 (아래 «도로 작성») · 엇갈린 도로끼리 함께 풂
      const sol = gdRoadsSolve(), m0 = GD.memo.get(s.id);
      if (m0 && m0.key === sol.key) return m0;
      const rr = gdRoadRes(s, sol.key, sol);
      GD.memo.set(s.id, rr);
      return rr;
    }
    const key = s.v + '|' + (DEM ? 'd' : 'h' + HM.ver), m = GD.memo.get(s.id);
    if (m && m.key === key) return m;
    let P = gdW(s);
    if (area2(P) < 0) P = P.slice().reverse();                          // 반시계로
    const E = gdEdges(P), zp = s.el, T = [], BD = [];                   // BD = 정지 범위 바깥 변 (부호 거리 질감)
    const tri = (a, b, d, k) => { if (Math.abs((b[0] - a[0]) * (d[1] - a[1]) - (b[1] - a[1]) * (d[0] - a[0])) <= 1e-10) return false; T.push({ p: [a, b, d], k: k }); return true; };
    gdEar(P).forEach(([i, j, k]) => tri([P[i][0], P[i][1], zp], [P[j][0], P[j][1], zp], [P[k][0], P[k][1], zp], 0));
    const np = T.length, R = gdRays(P, s, E).map((ry) => gdRay(s, E, ry));
    for (let i = 0; i < R.length; i++) {                                 // 이웃 광선 사이 지퍼 (꺾임점 거리 차례)
      const A = R[i].pts, B = R[(i + 1) % R.length].pts;
      let ia = 0, ib = 0, any = false;
      while (ia < A.length - 1 || ib < B.length - 1) {
        if (ib >= B.length - 1 || (ia < A.length - 1 && A[ia + 1][3] <= B[ib + 1][3])) { any = tri(A[ia], B[ib], A[ia + 1], A[ia][4]) || any; ia++; } else { any = tri(A[ia], B[ib], B[ib + 1], B[ib][4]) || any; ib++; }
      }
      if (!any && Math.hypot(A[0][0] - B[0][0], A[0][1] - B[0][1]) > 1e-6) BD.push([A[0], B[0], 0, [R[i].d[0], R[i].d[1], 0]]);   // 사면 없는 테두리 조각 = 평탄면 변이 곧 경계
    }
    // 사면 세모 변 중 한 세모에만 든 것 = 바깥 변 (테두리 위 변 = 평탄면과 맞닿음 → 뺌 · 지퍼 이웃 · 부채는 같은 점 → 두 번) · [p, q, 갈래, 바깥 쪽]
    const ek = new Map(), pk = (p) => Math.round(p[0] * 1000) + ',' + Math.round(p[1] * 1000);
    for (let n = np; n < T.length; n++) for (let e = 0; e < 3; e++) {
      const p = T[n].p[e], q = T[n].p[(e + 1) % 3], o = T[n].p[(e + 2) % 3], a = pk(p), b = pk(q);
      if (a === b || (p[3] === 0 && q[3] === 0)) continue;
      const k = a < b ? a + '|' + b : b + '|' + a, v = ek.get(k);
      if (v) v[0]++; else ek.set(k, [1, p, q, T[n].k, [(p[0] + q[0]) / 2 - o[0], (p[1] + q[1]) / 2 - o[1], 0]]);
    }
    const hasV = R.some((q) => q.sc), cov = hasV ? gdCover(T) : null;     // 골 선 = 양쪽 사면이 맞닿음 (나눈 자리가 달라 한 번씩만 나옴) → 바로 밖이 덮였으면 바깥 변 아님
    for (const [n, p, q, k, h] of ek.values()) if (n === 1) { if (cov) { const l = Math.hypot(h[0], h[1]) || 1, x = (p[0] + q[0]) / 2, y = (p[1] + q[1]) / 2; if (cov(x + h[0] / l * 0.03, y + h[1] / l * 0.03)) continue; } BD.push([p, q, k, h]); }
    let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity, area = 0;
    for (const t of T) for (const p of t.p) { x0 = Math.min(x0, p[0]); y0 = Math.min(y0, p[1]); x1 = Math.max(x1, p[0]); y1 = Math.max(y1, p[1]); }
    for (const t of T) { const [a, b, d] = t.p; area += Math.abs((b[0] - a[0]) * (d[1] - a[1]) - (b[1] - a[1]) * (d[0] - a[0])) / 2; }
    const c = Math.max(GD_QC, Math.sqrt((x1 - x0 + 2) * (y1 - y0 + 2) / GD_QN)), G = { c: c, X0: x0 - c, Y0: y0 - c };
    G.nx = Math.ceil((x1 - x0) / c) + 2; G.ny = Math.ceil((y1 - y0) / c) + 2;
    const N = G.nx * G.ny, z = new Float32Array(N).fill(NaN), cls = new Uint8Array(N), g = new Float32Array(N).fill(NaN);
    gdRaster(T, G, z, cls);
    let cut = 0, fill = 0;
    for (let id = 0; id < N; id++) {
      if (!cls[id]) continue;
      const i = id % G.nx, j = (id - i) / G.nx;
      g[id] = gdG(G.X0 + (i + 0.5) * c, G.Y0 + (j + 0.5) * c);
      const dz = z[id] - g[id];
      if (dz > 0) fill += dz * c * c; else if (dz < 0) cut -= dz * c * c;
    }
    G.z = z; G.cls = cls; G.g = g;
    const r = { key: key, P: P, T: T, R: R, BD: BD, G: G, cut: cut, fill: fill, pad: Math.abs(area2(P)) / 2, area: area, trunc: R.some((q) => q.tr), c: c };
    GD.memo.set(s.id, r);
    return r;
  }
  // ---------------------------------------------------------------- 도로 작성 (JACK 1214 · 부지정지 안 · 셈 = viewer/road.js RV_ROAD · 계획_간이도로.md)
  //   도로도 «부지» 목록의 한 줄 (kind 'road' · pts = 중심선) → gdRes 가 같은 꼴 (세모 T · 바깥 변 BD · 수량 격자 G) 을 돌려줌
  //   = 그물 · 모델 버리기 · 관로 땅 높이 (gdHAt) · 수량 · 저장이 부지와 같은 길로 따라옴. 값 · 점을 바꾸면 s.v++ → 바로 다시 셈
  const RD = window.RV_ROAD || null;
  const RD_F = [['lanes', 'lanes', 1, ''], ['lw', 'laneW', 0.05, 'm'], ['sh', 'shoulder', 0.05, 'm'], ['cr', 'cross', 0.5, '%'], ['rad', 'radius', 5, 'm'], ['mg', 'maxGrade', 0.5, '%'],
    ['cs', 'cutSlope', 0.1, ''], ['fs', 'fillSlope', 0.1, ''], ['bh', 'benchH', 0.5, 'm'], ['bw', 'benchW', 0.1, 'm']];   // [부지 칸 이름, RV_ROAD 이름, 걸음, 단위]
  const RD_PF = { terrain: '지형 따라', ends: '시점 · 종점 높이', points: '점마다 높이' };
  const gdRoadPrm = (s) => ({ type: s.rt, lanes: s.lanes, laneW: s.lw, shoulder: s.sh, cross: s.cr, cutSlope: s.cs, fillSlope: s.fs, benchH: s.bh, benchW: s.bw,
    radius: s.rad, maxGrade: s.mg, profile: s.pf, z0: s.z0, z1: s.z1, zs: Array.isArray(s.zs) ? s.zs : [], walk: s.wk || 0 });
  function gdRoadPut(s, p) {                                             // RV_ROAD 값 묶음 → 도로 줄
    s.rt = p.type; s.lanes = p.lanes; s.lw = p.laneW; s.sh = p.shoulder; s.cr = p.cross; s.cs = p.cutSlope; s.fs = p.fillSlope; s.bh = p.benchH; s.bw = p.benchW;
    s.rad = p.radius; s.mg = p.maxGrade; s.pf = p.profile; s.z0 = p.z0; s.z1 = p.z1; s.zs = Array.isArray(p.zs) ? p.zs.slice() : [];
    s.wk = isNum(p.walk) ? Number(p.walk) : 0;                           // 보도 폭 (0 = 없음)
  }
  // 파일 · 그린 것 → 도로 (점 둘 이상 · 5 m 이상 · 값은 RV_ROAD.clean 이 한도 안으로)
  function gdRoadClean(q, i) {
    if (!RD || !q || !Array.isArray(q.pts)) return null;
    const pts = [], zq = Array.isArray(q.zs) ? q.zs : [], zk = [];        // zk = 남긴 점의 높이 (겹친 점을 뺄 때 같은 번호로 같이 뺌 · 1214 검토)
    q.pts.forEach((p, pi) => {
      if (!Array.isArray(p) || !isNum(p[0]) || !isNum(p[1])) return;
      const e = round(Number(p[0]), 3), n = round(Number(p[1]), 3), l = pts[pts.length - 1];
      if (!l || Math.hypot(l[0] - e, l[1] - n) > 0.01) { pts.push([e, n]); zk.push(zq[pi]); }
    });
    let len = 0;
    for (let k = 1; k < pts.length; k++) len += Math.hypot(pts[k][0] - pts[k - 1][0], pts[k][1] - pts[k - 1][1]);
    if (pts.length < 2 || len < 5) return null;
    const type = RD.TYPES[q.rt] ? q.rt : RD.DEF_TYPE, d = RD.defaults(type), raw = {};
    RD_F.forEach(([k, rk]) => { raw[rk] = isNum(q[k]) ? Number(q[k]) : d[rk]; });
    raw.type = type; raw.profile = RD.PROFILES.includes(q.pf) ? q.pf : d.profile;
    raw.z0 = isNum(q.z0) ? Number(q.z0) : null; raw.z1 = isNum(q.z1) ? Number(q.z1) : null;
    raw.walk = isNum(q.wk) ? Number(q.wk) : 0;
    raw.zs = zk.map((v) => (isNum(v) ? Number(v) : null));
    const c = RD.clean(raw);
    if (!c || !c.ok) return null;
    const s = { kind: 'road', name: String(q.name || '').slice(0, 40) || '도로 ' + (i + 1), pts: pts, el: H0, id: 0, v: 0 };
    gdRoadPut(s, c.prm);
    return s;
  }
  // 도로 한꺼번에 풀기 (JACK 1214 «도로가 엇갈리면 자연스럽게 교차로»): ① 저마다 셈 ② 나중 도로의 종단을 먼저 도로 높이에 맞춤 (엇갈리는 점에 핀)
  //   ③ 다른 도로의 차도를 «땅» 으로 보고 다시 셈 → 그 안에서는 사면이 안 생기고, 길어깨 · 보도 · 연석이 평평한 차로가 되며 차선이 끊김 (over)
  //   도로 하나만 바뀌어도 엇갈린 도로가 함께 바뀌므로 열쇠 = 모든 도로의 판 번호
  function gdRoadsSolve() {
    const roads = GD.sites.filter((q) => q.kind === 'road');
    const key = roads.map((q) => q.id + ':' + q.v).join(',') + '|' + (DEM ? 'd' : 'h' + HM.ver);
    if (GD.rsolve && GD.rsolve.key === key) return GD.rsolve;
    const P = roads.map(gdW), prm = roads.map(gdRoadPrm), ok = (b) => !!(b && b.ok && b.mesh.idx.length);
    const bld = (i, opt) => { try { return RD.build(P[i], prm[i], (opt && opt.ground) || gdG, Object.assign({ org: [0, 0] }, opt || {})); } catch (e) { window.__rdErr = String(e && e.message || e); return null; } };
    let B = RD ? roads.map((q, i) => bld(i, null)) : roads.map(() => null);
    let near = roads.map(() => null);
    const pins = roads.map(() => []), req = roads.map(() => []), meet = roads.map(() => false), below = roads.map(() => []), moved = roads.map(() => false), corner = roads.map(() => []), cuts = roads.map(() => []), stat = { cross: 0, tee: 0, moved: 0, pts: [] };
    if (RD && roads.length > 1 && RD.cross && RD.surfAt) {
      // 엇갈림 찾기: + (사거리) = 나중에 만든 도로가 먼저 도로 높이에 맞추고 그 아래로 · ㅗ (삼거리) = 끝이 닿은 도로 (가지) 가 상대 (본선) 에 맞추고 끝을 본선 중심선까지 늘림
      for (let i = 0; i < roads.length; i++) for (let j = i + 1; j < roads.length; j++) {
        if (!ok(B[i]) || !ok(B[j])) continue;
        let X = [];
        try { X = RD.cross(B[i], B[j]) || []; } catch (e) { X = []; }
        X.forEach((c) => {
          // 가지 (끝이 닿은 도로): who 'A' | 'B' (옛 꼴 = end 'A' | 'B') · 어느 끝인지 = end 'start' | 'end' (없으면 측점으로)
          const wb = c.who === 'B' || c.end === 'B';
          let br = c.tee ? (wb ? j : i) : j, mn = br === i ? j : i;
          if (!c.tee && below[mn].includes(br)) { const t = br; br = mn; mn = t; }   // 이미 반대 차례로 정해진 짝 (삼거리 + 사거리로 두 번 만남) = 그 차례를 따름 (서로 상대 아래로 내려가지 않게)
          if (!Number.isFinite(RD.heightAt(B[mn], c.e, c.n))) return;
          req[br].push({ e: c.e, n: c.n, mn: mn }); meet[i] = meet[j] = true;
          stat.pts.push({ i: i, j: j, e: c.e, n: c.n }); if (c.tee) stat.tee++; else stat.cross++;
          if (!below[br].includes(mn) && !below[mn].includes(br)) below[br].push(mn);
          const sb = br === i ? c.sA : c.sB, st = c.end === 'start' || (c.end !== 'end' && Number.isFinite(sb) && sb < B[br].qty.len / 2);
          if (c.tee) { const q = P[br] = P[br].slice(), k = st ? 0 : q.length - 1, o = st ? q[1] : q[q.length - 2];
            if (o && Math.hypot(o[0] - c.e, o[1] - c.n) > 1) { if (Math.hypot(q[k][0] - c.e, q[k][1] - c.n) > 0.05) stat.moved++; q[k] = [c.e, c.n]; moved[br] = true; } }   // 가지 끝 = 본선 중심선 위 (저장하는 점은 그대로)
        });
      }
      // 다시 짓는 차례 = 위에 놓일 도로 (본선 · 먼저 만든 것) 먼저 → 핀 높이는 «이미 다시 지은» 상대 도로에서 읽음
      //   (1214 검토: 셋 이상이 줄줄이 엇갈릴 때 핀을 꽂기 전 높이에 맞춰 단차가 남)
      const done = roads.map(() => false), order = [];
      for (let guard = 0; guard < roads.length; guard++) {
        let pick = -1;
        for (let i = 0; i < roads.length && pick < 0; i++) if (!done[i] && below[i].every((m2) => done[m2])) pick = i;
        if (pick < 0) pick = done.indexOf(false);                        // 차례가 맴돎 = 만든 순서대로
        if (pick < 0) break;
        done[pick] = true; order.push(pick);
      }
      // 먼저 놓인 도로 가장자리까지 거리 · 높이 (그 교차점 둘레 60 m 안에서만) → 가지 도로의 폭 전체가 그 면에 이어짐 (JACK 1216 «크로스되면 깨짐»: 가운데 한 점만 맞춰 가장자리에 턱이 있었음)
      near = roads.map((r0, i) => (req[i].length ? (x, y) => { let b = null;
        for (const q of req[i]) { if (Math.hypot(q.e - x, q.n - y) > 60) continue; const r = RD.nearCar(B[q.mn], x, y); if (r && (!b || r.d < b.d)) b = r; } return b; } : null));
      const R0 = RD.CORNER_R + 0.5, nomark = roads.map((r0, i) => (meet[i] ? (x, y) => stat.pts.some((q) => { if (q.i !== i && q.j !== i) return false; if (Math.hypot(q.e - x, q.n - y) > 60) return false;
        const r = RD.nearCar(B[q.i === i ? q.j : q.i], x, y); return !!r && r.d < R0; }) : null));
      for (const i of order) {
        pins[i] = req[i].map((q) => ({ e: q.e, n: q.n, z: RD.heightAt(B[q.mn], q.e, q.n) })).filter((q) => Number.isFinite(q.z));
        if (pins[i].length || moved[i]) { const b2 = bld(i, { pins: pins[i], near: near[i] }); if (ok(b2)) B[i] = b2; }
      }
      // 둥근 모서리 (가각): 두 도로 길어깨 끝 선을 R 6 m 로 이음 · 가지 도로의 것으로 침
      for (const i of order) for (const q of req[i]) { try { RD.corners(B[q.mn], B[i], q, gdG, RD.CORNER_R).forEach((c) => { corner[i].push(c); cuts[q.mn].push(c.cutM); cuts[i].push(c.cutB); }); } catch (e) { window.__rdErr = String(e && e.message || e); } }
      const cAll = [].concat(...corner);
      const car = (i, x, y) => {                                         // 다른 도로의 차도 (차로 · 길어깨) 안이면 그 면
        for (let j = 0; j < B.length; j++) { if (j === i || !ok(B[j])) continue; const q = RD.surfAt(B[j], x, y); if (q && (q.kind === 0 || q.kind === 1)) return q; }
        for (const c of cAll) for (const [a, b] of [[0, 0], [0.04, 0], [-0.04, 0], [0, 0.04], [0, -0.04]]) { const q = RD.surfAt(c, x + a, y + b); if (q && q.kind !== 2 && q.kind !== 3) return q; }   // 모서리 포장 (가장자리에 딱 걸린 점도)
        return null;
      };
      B = B.map((b0, i) => {
        if (!meet[i] || !ok(b0)) return b0;
        const b2 = bld(i, { pins: pins[i], near: near[i], nomark: nomark[i], cuts: cuts[i], terrain: gdG, ground: (x, y) => { const q = car(i, x, y); return q ? q.z : gdG(x, y); }, paved: (x, y) => !!car(i, x, y) });
        return ok(b2) ? b2 : b0;
      });
    }
    const map = new Map();
    roads.forEach((q, i) => map.set(q.id, { b: B[i], i: i, meet: meet[i], below: below[i], corner: corner[i] }));
    GD.rsolve = { key: key, map: map, B: B, all: B.filter(ok).concat(...corner), ids: roads.map((q) => q.id), ok: ok, stat: stat };
    return GD.rsolve;
  }
  const gdEmptyG = () => ({ c: 1, X0: 0, Y0: 0, nx: 0, ny: 0, z: new Float32Array(0), cls: new Uint8Array(0), g: new Float32Array(0) });
  // 도로 셈 → 부지와 같은 결과 꼴 (T 세모 [x, y, z 절대] · k 0 포장 · 1 절토 · 2 성토 · BD 바깥 변 · G 수량 격자) + road (RV_ROAD 결과: 선 · 알림 · 수량)
  function gdRoadRes(s, key, sol) {
    const P = gdW(s), T = [], BD = [], me = sol.map.get(s.id), b = me ? me.b : null;
    if (!b || !b.ok || !b.mesh.idx.length) {
      return { key: key, P: P, T: T, R: [], BD: BD, G: gdEmptyG(), cut: 0, fill: 0, pad: 0, area: 0, trunc: false, c: 1, road: b, len: 0, bad: (b && b.msg) || '도로 셈 실패' };
    }
    // 갈래: 0 차로 · 1 길어깨 · 2 절토 사면 · 3 성토 사면 · 4 보도 · 5 연석 → 정지 면 갈래 k (0 포장 · 1 절토 · 2 성토) + 셰이더 번호 rc
    const pos = b.mesh.pos, idx = b.mesh.idx, kd = b.mesh.kind, at = b.mesh.at || null, KK = [0, 0, 1, 2, 0, 0], two = s.lanes > 1;
    // 엇갈린 곳: 위에 놓일 도로 (사거리 = 먼저 만든 것 · 삼거리 = 본선) 의 차도 안에 든 꼭짓점은 그 면 3 cm 아래로 (같은 높이의 두 면이 겹쳐 깜박이지 않게)
    const under = me && me.meet && RD.surfAt ? me.below.map((j) => sol.B[j]).filter(sol.ok) : [];
    const zOf = (i) => { let z = pos[i * 3 + 2]; for (const o of under) { const q = RD.surfAt(o, pos[i * 3], pos[i * 3 + 1]); if (q && (q.kind === 0 || q.kind === 1) && z > q.z - 0.03) { const r = RD.nearCar(o, pos[i * 3], pos[i * 3 + 1]); z = Math.min(z, q.z - 0.03 * clamp(r ? -r.d / 0.4 : 1, 0, 1)); } } return z; };   // 가장자리 0.4 m 안 = 서서히 (턱 없이)
    const inU = under.length ? new Uint8Array(pos.length / 3) : null;      // 먼저 놓인 도로 차도 안 0.4 m 넘게 들어간 꼭짓점 → 셋 다면 그 세모는 안 그림 (두 겹 · 수량 두 번 안 되게)
    if (inU) for (let i = 0; i < inU.length; i++) for (const o of under) { const r = RD.nearCar(o, pos[i * 3], pos[i * 3 + 1]); if (r && r.d < -0.4) { inU[i] = 1; break; } }
    const V3 = (i) => [pos[i * 3], pos[i * 3 + 1], under.length ? zOf(i) : pos[i * 3 + 2], at ? at[i * 4] : 0, at ? at[i * 4 + 1] : 0];
    // 교차로: 다른 도로 차도 · 모서리 포장 (보도 포함) 안에 든 내 보도 · 연석 · 사면은 안 그림 (JACK 1216 «보도가 있으면 교차로가 깨짐»)
    const oth = me && me.meet ? sol.B.filter((o, j) => j !== me.i && sol.ok(o)) : [], cor = me && me.meet ? sol.all.slice(sol.B.filter(sol.ok).length) : [];
    const hid = (t) => { const a = idx[t * 3] * 3, q = idx[t * 3 + 1] * 3, d = idx[t * 3 + 2] * 3, x = (pos[a] + pos[q] + pos[d]) / 3, y = (pos[a + 1] + pos[q + 1] + pos[d + 1]) / 3;
      return oth.some((o) => { const h = RD.surfAt(o, x, y); return h && h.kind < 2; }) || cor.some((c) => { const h = RD.surfAt(c, x, y); return h && h.kind !== 2 && h.kind !== 3; }); };
    for (let t = 0; t < kd.length; t++) {
      if (oth.length && kd[t] > 1 && hid(t)) continue;
      if (inU && inU[idx[t * 3]] && inU[idx[t * 3 + 1]] && inU[idx[t * 3 + 2]]) continue;
      const i0 = idx[t * 3], i1 = idx[t * 3 + 1], i2 = idx[t * 3 + 2], a = V3(i0), q = V3(i1), d = V3(i2), kk = kd[t];
      if (kk === 5 ? Math.hypot(q[0] - a[0], q[1] - a[1], q[2] - a[2]) < 1e-6 : Math.abs((q[0] - a[0]) * (d[1] - a[1]) - (q[1] - a[1]) * (d[0] - a[0])) <= 1e-10) continue;   // 연석 = 선 면 (위에서 본 넓이 ≈ 0)
      const mark = at ? Math.min(at[i0 * 4 + 3], at[i1 * 4 + 3], at[i2 * 4 + 3]) > 0.5 : false;
      const rc = kk === 0 ? (at && mark ? (s.lanes > 2 ? 8 + s.lanes / 2 : two ? 2 : 7) : 6) : kk === 1 ? (at && !mark && me.meet ? 6 : 3) : kk === 4 ? 4 : kk === 5 ? 5 : 0;
      T.push({ p: [a, q, d], k: KK[kk] || 0, rk: kk, rc: rc, hw: at ? at[i0 * 4 + 2] : 0 });
    }
    for (const c of (me.corner || [])) {                                 // 교차로 모서리 (포장 · 사면)
      const p = c.mesh.pos, x = c.mesh.idx, ca = c.mesh.at, v = (i) => [p[i * 3], p[i * 3 + 1], p[i * 3 + 2], ca[i * 4], ca[i * 4 + 1]];
      for (let t = 0; t < c.mesh.kind.length; t++) { const kk = c.mesh.kind[t]; T.push({ p: [v(x[t * 3]), v(x[t * 3 + 1]), v(x[t * 3 + 2])], k: KK[kk] || 0, rk: kk, rc: kk === 0 ? 6 : kk === 4 ? 4 : kk === 5 ? 5 : 0, hw: 0 }); }
    }
    // 바깥 변 = 한 세모에만 든 변 (도로는 포장 끝도 바깥일 수 있음 · 사면 없는 곳) → 모델 버리는 범위 · 치마
    const ek = new Map(), pk = (p) => Math.round(p[0] * 1000) + ',' + Math.round(p[1] * 1000);
    for (const t of T) for (let e = 0; e < 3; e++) {
      const p = t.p[e], q = t.p[(e + 1) % 3], o = t.p[(e + 2) % 3], a = pk(p), c2 = pk(q);
      if (a === c2) continue;
      const k = a < c2 ? a + '|' + c2 : c2 + '|' + a, v = ek.get(k);
      if (v) v[0]++; else ek.set(k, [1, p, q, t.k, [(p[0] + q[0]) / 2 - o[0], (p[1] + q[1]) / 2 - o[1], 0]]);
    }
    // 다른 도로 · 모서리가 바로 밖을 덮은 변 = 바깥이 아님 → 뺌 (전에는 교차로 안에 치마 벽이 서고 모델이 실선처럼 비쳤음 · JACK 1216)
    const cov = (p, q, h) => { const l = Math.hypot(h[0], h[1]) || 1, x = (p[0] + q[0]) / 2, y = (p[1] + q[1]) / 2; return sol.all.some((o) => [0.04, 0.12].some((d) => RD.surfAt(o, x + h[0] / l * d, y + h[1] / l * d))); };
    for (const [n, p, q, k, h] of ek.values()) if (n === 1 && !(me.meet && cov(p, q, h))) BD.push([p, q, k, h]);
    let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity, area = 0;
    for (const t of T) { const [a, q, d] = t.p; area += Math.abs((q[0] - a[0]) * (d[1] - a[1]) - (q[1] - a[1]) * (d[0] - a[0])) / 2;
      for (const p of t.p) { x0 = Math.min(x0, p[0]); y0 = Math.min(y0, p[1]); x1 = Math.max(x1, p[0]); y1 = Math.max(y1, p[1]); } }
    const c = Math.max(GD_QC, Math.sqrt((x1 - x0 + 2) * (y1 - y0 + 2) / GD_QN)), G = { c: c, X0: x0 - c, Y0: y0 - c };
    G.nx = Math.ceil((x1 - x0) / c) + 2; G.ny = Math.ceil((y1 - y0) / c) + 2;
    const N = G.nx * G.ny, z = new Float32Array(N).fill(NaN), cls = new Uint8Array(N), g = new Float32Array(N).fill(NaN);
    gdRaster(T, G, z, cls);
    let cut = 0, fill = 0;                                               // 수량 = 부지와 같은 격자 셈 (부지와 더해도 같은 잣대 · 도로 셈의 양단면 값은 road.qty 에 남음)
    for (let id = 0; id < N; id++) {
      if (!cls[id]) continue;
      const i = id % G.nx, j = (id - i) / G.nx;
      g[id] = gdG(G.X0 + (i + 0.5) * c, G.Y0 + (j + 0.5) * c);
      const dz = z[id] - g[id];
      if (dz > 0) fill += dz * c * c; else if (dz < 0) cut -= dz * c * c;
    }
    G.z = z; G.cls = cls; G.g = g;
    let zs = 0;
    for (const a of b.axis) zs += a.z;
    s.el = b.axis.length ? zs / b.axis.length : H0;                      // 그쪽 보기 · 이름표 높이 (계획고 평균)
    return { key: key, P: P, T: T, R: [], BD: BD, G: G, cut: cut, fill: fill, pad: me.meet ? T.reduce((v, t) => (t.rk === 0 || t.rk === 1 ? v + Math.abs((t.p[1][0] - t.p[0][0]) * (t.p[2][1] - t.p[0][1]) - (t.p[1][1] - t.p[0][1]) * (t.p[2][0] - t.p[0][0])) / 2 : v), 0) : b.qty.pave, area: area, trunc: b.warns.some((w) => w.kind === 'slope'), c: c, road: b, len: b.qty.len, bad: '',
      // 보도 넓이 · 경계석 길이: 교차로가 있으면 실제로 그린 세모로 (모서리 포함 · 잘린 곳 뺌)
      walkA: me.meet ? T.reduce((v, t) => (t.rk === 4 ? v + Math.abs((t.p[1][0] - t.p[0][0]) * (t.p[2][1] - t.p[0][1]) - (t.p[1][1] - t.p[0][1]) * (t.p[2][0] - t.p[0][0])) / 2 : v), 0) : b.qty.walk,
      curbL: me.meet ? T.reduce((v, t) => { if (t.rk !== 5) return v; const [a, q, d] = t.p, u = [q[0] - a[0], q[1] - a[1], q[2] - a[2]], w = [d[0] - a[0], d[1] - a[1], d[2] - a[2]]; return v + Math.hypot(u[1] * w[2] - u[2] * w[1], u[2] * w[0] - u[0] * w[2], u[0] * w[1] - u[1] * w[0]) / 2 / Math.hypot(RD.CURB_H, RD.CURB_W); }, 0) : b.qty.curb };
  }
  // 도로 그릴 때 기존 도로 중심선에 붙기 (JACK 1214 «중심선에 스냅되면 ㅗ 분기 · 그냥 가로지르면 교차로»): 화면 12 px 안 가장 가까운 중심선 점 · Alt = 끔
  function gdRoadSnap(x, y, skip) {
    if (!GD.show) return null;
    let best = null, bd = 12;
    for (const q of GD.sites) {
      if (q.kind !== 'road' || q === skip) continue;
      let b0; try { b0 = gdRes(q).road; } catch (e) { continue; }
      if (!b0 || !b0.ok) continue;
      const A = b0.axis;
      for (const p of [A[0], A[A.length - 1]]) { const c = wScr([p.e, p.n, p.z - H0]), d = c ? Math.hypot(c[0] - x, c[1] - y) : 99; if (d < 14 && !(best && best.kind === 'end' && best.d <= d)) best = { kind: 'end', d: d, name: q.name, id: q.id, w: [p.e, p.n, p.z - H0] }; }   // 끝점 = 이어 붙이기
      let pv = null;
      for (let k = 0; k < A.length; k++) {
        const w = [A[k].e, A[k].n, A[k].z - H0], c = wScr(w);
        if (c && pv) {                                                   // 이웃 두 축 점 사이 화면 선분에 내린 발
          const dx = c[0] - pv.c[0], dy = c[1] - pv.c[1], L2 = dx * dx + dy * dy, t = L2 > 0 ? clamp(((x - pv.c[0]) * dx + (y - pv.c[1]) * dy) / L2, 0, 1) : 0;
          const d = Math.hypot(pv.c[0] + dx * t - x, pv.c[1] + dy * t - y);
          if (d < bd && !(best && best.kind === 'end')) { bd = d; best = { kind: 'mid', name: q.name, w: [pv.w[0] + (w[0] - pv.w[0]) * t, pv.w[1] + (w[1] - pv.w[1]) * t, pv.w[2] + (w[2] - pv.w[2]) * t] }; }
        }
        pv = c ? { c: c, w: w } : null;
      }
    }
    return best;
  }
  function gdRoadName() { const used = new Set(GD.sites.map((s) => s.name)); let n = 1; while (used.has('도로 ' + n)) n++; return '도로 ' + n; }
  function gdRoadAdd(q, quiet) {
    const s = gdRoadClean(Object.assign({}, q, { name: (q && q.name) || gdRoadName() }), GD.sites.length);
    if (!s) return null;
    s.id = GD.nid++; s.pv = s.id;
    GD.sites.push(s);
    GD.sel = GD.sites.length - 1;
    gdChanged();
    if (!quiet && !catIs('grade')) catSet('grade', true);
    return s;
  }
  function gdRoadFromMs() {                                              // 그리던 중심선 끝 → 새 도로 (기본 = 국지도로 2차로)
    if (!gdCan() || !RD) { toast('보기 전용'); msClear(); return; }
    const s = gdRoadAdd({ pts: MS.pts.map((p) => [p[0] + ORG[0], p[1] + ORG[1]]) });
    if (!s) { toast('너무 짧음 · 5 m 이상'); return; }
    msClear();
    const jn = gdRoadJoin(s);
    if (jn) { toast('«' + jn.name + '» 에 이어 붙임 · ' + qFmt0(gdRes(jn).len) + ' m', GD.joinBack, '되돌리기'); return; }
    const r = gdRes(s);
    toast(r.bad ? s.name + ' · ' + r.bad : s.name + ' · ' + RD.TYPES[s.rt].short + ' · ' + qFmt0(r.len) + ' m');
  }
  // 끝과 끝이 닿은 두 도로 = 한 도로로 (JACK 1216 «90도로 이어 붙이니 깨짐» · 관로 이어 그리기와 같게): 먼저 만든 도로의 설정 · 이름을 씀 · 굽은 곳은 저절로 둥글게
  //   그 끝에 다른 도로 끝이 둘 이상 모이면 (여러 갈래) 그대로 교차로 · 거의 되돌아가는 꺾임 (150° 넘게) 도 그대로
  function gdRoadJoin(s) {
    let res = null;
    const was = GD.sites.slice(), keep = was.map((q) => ({ pts: q.pts, zs: q.zs }));   // 되돌리기 (합치면 한쪽 도로의 종류 · 차로가 사라짐 · 1216 검토)
    GD.joinBack = () => { if (GD.joinG !== GD.gen) { toast('그 뒤 바뀐 것 있음 → Ctrl+Z'); return; } GD.sites.splice(0, GD.sites.length, ...was); was.forEach((q, i) => { q.pts = keep[i].pts; q.zs = keep[i].zs; q.v++; }); GD.memo.clear(); GD.mh.clear(); GD.sel = -1; GD.rsel = -1; GD.sig = ''; GD.mk = ''; gdChanged(); };
    for (let guard = 0; guard < 2; guard++) {
      const ends = (q) => [q.pts[0], q.pts[q.pts.length - 1]], near = (a, b) => Math.hypot(a[0] - b[0], a[1] - b[1]) < 0.5;
      let hit = null;
      ends(s).forEach((p, es) => { const L = []; GD.sites.forEach((q) => { if (q !== s && q.kind === 'road') ends(q).forEach((r, eq) => { if (near(p, r)) L.push([q, eq]); }); }); if (L.length === 1 && !hit) hit = [L[0][0], L[0][1], es]; });
      if (!hit) break;
      const [q, eq, es] = hit, rev = (L, on) => (on ? L.slice().reverse() : L.slice()), z = (u) => u.pts.map((p, i) => (Array.isArray(u.zs) && isNum(u.zs[i]) ? u.zs[i] : null));
      const a = rev(q.pts, eq === 0), az = rev(z(q), eq === 0), b = rev(s.pts, es === 1), bz = rev(z(s), es === 1);   // a 끝 → b 처음
      const u = [a[a.length - 1][0] - a[a.length - 2][0], a[a.length - 1][1] - a[a.length - 2][1]], v = [b[1][0] - b[0][0], b[1][1] - b[0][1]];
      if ((u[0] * v[0] + u[1] * v[1]) / (Math.hypot(u[0], u[1]) * Math.hypot(v[0], v[1]) || 1) < -0.866) break;
      const pts = a.concat(b.slice(1)), zs = az.concat(bz.slice(1)), old = GD.sites.indexOf(q) < GD.sites.indexOf(s) ? q : s, gone = old === q ? s : q, flip = old === q ? eq === 0 : es === 0;
      old.pts = flip ? pts.reverse() : pts; old.zs = flip ? zs.reverse() : zs; old.v++;   // 먼저 만든 도로의 방향 (시점 → 종점) 은 그대로
      if (old === s) { old.pts.reverse(); old.zs.reverse(); }
      GD.sites.splice(GD.sites.indexOf(gone), 1); GD.memo.delete(gone.id); GD.mh.delete(gone.id);
      GD.sel = GD.sites.indexOf(old); GD.rsel = -1; s = res = old;
    }
    if (res) { gdChanged(); GD.joinG = GD.gen; }
    return res;
  }
  // 중심선 자리 (화면 10 px 안 · 고른 도로 먼저) → {s, e, n, k (그 앞 점 번호)}
  function gdRoadLineAt(x, y) {
    let best = null, bd = 10;
    const L = GD.sites.filter((q) => q.kind === 'road'), cur = GD.sites[GD.sel];
    for (const s of L) {
      let b; try { b = gdRes(s).road; } catch (e) { continue; }
      if (!b || !b.ok) continue;
      for (let k = 0; k + 1 < b.axis.length; k++) {
        const p = b.axis[k], q = b.axis[k + 1], a = wScr([p.e, p.n, p.z - H0]), c = wScr([q.e, q.n, q.z - H0]);
        if (!a || !c) continue;
        const dx = c[0] - a[0], dy = c[1] - a[1], l2 = dx * dx + dy * dy, t = l2 > 0 ? clamp(((x - a[0]) * dx + (y - a[1]) * dy) / l2, 0, 1) : 0, d = Math.hypot(a[0] + dx * t - x, a[1] + dy * t - y) - (s === cur ? 3 : 0);
        if (d < bd) { bd = d; best = { s: s, e: p.e + (q.e - p.e) * t, n: p.n + (q.n - p.n) * t, z: p.z + (q.z - p.z) * t }; }
      }
    }
    if (!best) return null;
    const P = gdW(best.s); let m = Infinity;
    for (let k = 0; k + 1 < P.length; k++) { const d = distPtSeg(best.e, best.n, P[k][0], P[k][1], P[k + 1][0], P[k + 1][1]); if (d < m) { m = d; best.k = k; } }
    return best;
  }
  function gdRoadInsert(x, y) {                                          // 중심선 두 번 누르기 = 점 추가 (JACK 1216 · 관로와 같게)
    if (!GD.show || !gdCan()) return false;
    const h = gdRoadLineAt(x, y);
    return h ? gdRoadInsertAt(h) : false;
  }
  function gdRoadInsertAt(h) {                                           // 종단 창도 씀
    if (!gdCan()) return false;
    const s = h.s, P = gdW(s), i0 = GD.sites.indexOf(s);
    if (h.k == null) { let m = Infinity; for (let k = 0; k + 1 < P.length; k++) { const d = distPtSeg(h.e, h.n, P[k][0], P[k][1], P[k + 1][0], P[k + 1][1]); if (d < m) { m = d; h.k = k; } } }
    if (i0 !== GD.sel) gdPick(i0, false);
    const on = P.findIndex((p) => Math.hypot(p[0] - h.e, p[1] - h.n) < 0.5);
    if (on >= 0) { GD.rsel = on; redraw(); return true; }                // 이미 점이 있는 자리 = 그 점 고름
    const zs = s.pts.map((p, i) => (isNum(s.zs[i]) ? s.zs[i] : null));
    s.pts.splice(h.k + 1, 0, [round(h.e + ORG[0], 3), round(h.n + ORG[1], 3)]);
    zs.splice(h.k + 1, 0, s.pf === 'points' ? round(h.z, 2) : null); s.zs = zs; s.v++;
    GD.rsel = h.k + 1; GD.sig = '';
    gdChanged(); toast('점 추가 · 끌기 = 옮기기 · ↕ 끌기 = 높이');
    return true;
  }
  // 점 높이 (JACK 1216 «노드를 누르면 위아래 조정»): 고른 점 위 ↕ 손잡이 끌기 · ↑ ↓ 키 (0.1 m · Shift 1 m) → 높이 방식이 «점마다 높이» 로 바뀜 (다른 점 = 지금 계획고 그대로)
  function gdRoadNodeZ(s, i, z) {
    if (s.pf !== 'points') { const p = gdRoadPrm(s), a = gdRes(s).road; p.profile = 'points'; p.zs = []; gdRoadSeed(s, p, a); const c = RD.clean(p); if (!c || !c.ok) return false; gdRoadPut(s, c.prm); }
    const zs = s.pts.map((p, k) => (isNum(s.zs[k]) ? s.zs[k] : null));
    zs[i] = round(clamp(z, GD_LIM.el[0], GD_LIM.el[1]), 2); s.zs = zs; s.v++; GD.sig = '';
    return true;
  }
  const gdRoadNode = () => { const s = GD.sites[GD.sel]; return s && s.kind === 'road' && GD.rsel >= 0 && GD.rsel < s.pts.length && gdCan() && catIs('grade') ? s : null; };
  function gdRoadHandle(s) { const p = gdRoadVz(s)[GD.rsel], q = p ? wScr(p) : null; return q ? { x: q[0], y: q[1] - 34, p: p, q: q } : null; }
  function gdKeyDn(e) {                                                  // Delete = 고른 점 (셋 이상일 때) · 아니면 고른 도로 · 부지 지우기 / ↑ ↓ = 점 높이
    if (!GD.show || !gdCan() || !catIs('grade') || TAB.cur !== TAB_OF.grade || $('side').hidden) return false;
    const s = GD.sites[GD.sel], nd = gdRoadNode();
    if (e.key === 'Escape' && nd) { GD.rsel = -1; redraw(); return true; }
    if (nd && (e.key === 'ArrowUp' || e.key === 'ArrowDown')) {
      const z = s.pf === 'points' && isNum(s.zs[GD.rsel]) ? s.zs[GD.rsel] : gdRoadVz(s)[GD.rsel][2] - 0.05 + H0;
      if (gdRoadNodeZ(s, GD.rsel, z + (e.key === 'ArrowUp' ? 1 : -1) * (e.shiftKey ? 1 : 0.1))) gdChanged();
      return true;
    }
    if (e.key !== 'Delete' || !s) return false;
    if (nd && s.pts.length <= 2) { toast('점이 둘뿐 · 도로 지우기 = Esc → Del'); return true; }
    if (nd) { const i = GD.rsel; s.pts.splice(i, 1); s.zs = (Array.isArray(s.zs) ? s.zs : []).filter((q, k) => k !== i); s.v++; GD.rsel = -1; GD.sig = ''; gdChanged(); toast('점 지움'); return true; }
    gdDel(s); return true;
  }
  function gdRoadSet(k, v) {                                             // 값 하나 바꿈 → 한도 안으로 다듬어 다시 셈 (실시간)
    const s = GD.sites[GD.sel];
    if (!s || s.kind !== 'road' || !gdCan() || !RD) return;
    const p = gdRoadPrm(s);
    if (k === 'type') { if (!RD.TYPES[v]) return; const d = RD.defaults(v); p.type = v;
      if (!RD.TYPES[v].custom) { p.lanes = d.lanes; p.laneW = d.laneW; p.shoulder = d.shoulder; p.radius = d.radius; p.maxGrade = d.maxGrade; }
    } else if (k === 'profile') { if (!RD.PROFILES.includes(v)) return; p.profile = v; if (v !== 'terrain') { const a = gdRes(s).road; gdRoadSeed(s, p, a); } }
    else if (k === 'walkOn') p.walk = v === '1' ? (s.wk > 0 ? s.wk : (RD.WALK_DEF || 2)) : 0;
    else if (k === 'wk') { if (!Number.isFinite(v)) return; p.walk = Math.max(0.5, v); }
    else if (k === 'z0' || k === 'z1') { if (!Number.isFinite(v)) return; p[k] = round(clamp(v, GD_LIM.el[0], GD_LIM.el[1]), 3); }
    else if (k === 'zs') { if (!Array.isArray(v)) return; p.zs = v; }
    else { const f = RD_F.find((q) => q[0] === k); if (!f || !Number.isFinite(v)) return; p[f[1]] = k === 'lanes' && v > 2 && v % 2 && v < s.lanes ? v - 1 : v; }   // 차로: 2 ↔ 4 ↔ 6 ↔ 8
    const c = RD.clean(p);
    if (!c || !c.ok) return;
    gdRoadPut(s, c.prm); s.v++;
    gdChanged();
  }
  // 높이 방식을 «시점 · 종점» · «점마다» 로 바꿀 때 빈 높이 = 지금 계획고 (지형 따라 결과) 로 채움 → 바꾸는 순간 모양이 튀지 않게
  function gdRoadSeed(s, p, a) {
    const ax = a && a.axis && a.axis.length ? a.axis : null, zAt = (e, n) => { if (!ax) return null; let b = ax[0], bd = Infinity;
      for (const q of ax) { const d = (q.e - e) * (q.e - e) + (q.n - n) * (q.n - n); if (d < bd) { bd = d; b = q; } } return round(b.z, 2); };
    const P = gdW(s);
    if (p.z0 == null) p.z0 = zAt(P[0][0], P[0][1]);
    if (p.z1 == null) p.z1 = zAt(P[P.length - 1][0], P[P.length - 1][1]);
    if (p.profile === 'points') p.zs = P.map((q, i) => (isNum(p.zs[i]) ? p.zs[i] : zAt(q[0], q[1])));
  }
  const gdRoadHit = (s, x, y) => { let G; try { G = gdRes(s).G; } catch (e) { return false; }
    const i = Math.floor((x - G.X0) / G.c), j = Math.floor((y - G.Y0) / G.c); return i >= 0 && j >= 0 && i < G.nx && j < G.ny && !!G.cls[j * G.nx + i]; };
  // 꼭짓점 높이 (화면 손잡이 자리) = 가장 가까운 축 점의 계획고
  function gdRoadVz(s) {
    const a = gdRes(s).road, ax = a && a.axis && a.axis.length ? a.axis : null;
    return gdW(s).map((p) => { if (!ax) return [p[0], p[1], s.el - H0]; let b = ax[0], bd = Infinity;
      for (const q of ax) { const d = (q.e - p[0]) * (q.e - p[0]) + (q.n - p[1]) * (q.n - p[1]); if (d < bd) { bd = d; b = q; } } return [p[0], p[1], b.z - H0 + 0.05]; });
  }
  // 중심선 점 끌기 (고른 도로 · 그리는 중 아님): 누른 자리 12 px 안 꼭짓점 → 끄는 대로 다시 셈
  function gdRoadDown(x, y) {
    const s = GD.sites[GD.sel];
    if (!s || s.kind !== 'road' || !GD.show || !gdCan() || !catIs('grade') || TAB.cur !== TAB_OF.grade || $('side').hidden) return false;   // 부지정지 칸이 보일 때만
    let best = -1, bd = 12;
    gdRoadVz(s).forEach((p, i) => { const q = wScr(p); if (q) { const d = Math.hypot(q[0] - x, q[1] - y); if (d < bd) { bd = d; best = i; } } });
    const hd = gdRoadNode() ? gdRoadHandle(s) : null;                    // ↕ 손잡이 = 높이
    if (hd && Math.hypot(hd.x - x, hd.y - y) < 13) { const u = wScr([hd.p[0], hd.p[1], hd.p[2] + 1]), k = u ? hd.q[1] - u[1] : 0;
      GD.rz = { i: GD.rsel, y: y, z: s.pf === 'points' && isNum(s.zs[GD.rsel]) ? s.zs[GD.rsel] : hd.p[2] - 0.05 + H0, k: k > 4 ? k : 25 }; GD.rdrag = GD.rsel; return true; }
    if (best < 0) return false;
    GD.rdrag = best; GD.rz = null;
    return true;
  }
  function gdRoadDrag(x, y) {
    const s = GD.sites[GD.sel], i = GD.rdrag;
    if (!s || s.kind !== 'road' || !(i >= 0)) return;
    if (GD.rz) { if (gdRoadNodeZ(s, i, GD.rz.z + (GD.rz.y - y) / GD.rz.k)) { GD.rmoved = true; redraw(); } return; }
    const sn = gdRoadSnap(x, y, s), h = sn ? null : pickAt(x, y), w = sn ? sn.w : h ? h.p : rayZ(x, y, s.el - H0);   // 다른 도로 중심선에 붙음 (끝 점 = 삼거리)
    if (!w) return;
    const e = round(w[0] + ORG[0], 3), n = round(w[1] + ORG[1], 3), pv = s.pts[i - 1], nx = s.pts[i + 1];
    if ((pv && Math.hypot(pv[0] - e, pv[1] - n) < 0.5) || (nx && Math.hypot(nx[0] - e, nx[1] - n) < 0.5)) return;   // 이웃 점과 겹치지 않게
    s.pts[i] = [e, n]; s.v++;
    GD.rmoved = true; GD.sig = '';
    redraw();                                                            // 끄는 동안 = 도로 셈 + 그물만 (gdSync) · 무거운 것은 gdRoadUp 에서 한 번
  }
  function gdRoadUp() {
    const moved = GD.rmoved, s = GD.sites[GD.sel], i = GD.rdrag, rz = GD.rz;
    GD.rz = null; if (i >= 0) GD.rsel = i;                              // 누른 점 = 고름 (↕ 손잡이가 나옴)
    GD.rdrag = -1; GD.rmoved = false; GD.sig = '';
    if (moved && s && rz) { const q = gdRoadVz(s)[i]; if (q && Math.abs(q[2] - 0.05 + H0 - s.zs[i]) > 0.1) toast('교차로 안 = 먼저 만든 도로 높이에 맞춤'); }
    if (moved && s && !rz && (i === 0 || i === s.pts.length - 1)) { const j = gdRoadJoin(s); if (j) { GD.mk = ''; toast('«' + j.name + '» 에 이어 붙임', GD.joinBack, '되돌리기'); return; } }
    if (moved) { GD.mk = ''; gdChanged(); } else redraw();               // 손 뗌 = 모델 버리는 범위 · 관로 땅 높이 · 수량 · 저장 한 번
  }
  function gdRoadOv(s, on) {
    const r = gdRes(s), b = r.road;
    const stroke = (pts, col, w, dash) => {
      ov.beginPath();
      let any = false;
      for (let k = 0; k + 1 < pts.length; k++) {
        const sg = wClip([pts[k][0], pts[k][1], pts[k][2] - H0 + 0.03], [pts[k + 1][0], pts[k + 1][1], pts[k + 1][2] - H0 + 0.03]);
        if (!sg) continue;
        ov.moveTo(sg[0][0], sg[0][1]); ov.lineTo(sg[1][0], sg[1][1]); any = true;
      }
      if (!any) return;
      ov.setLineDash(dash || []); ov.strokeStyle = col; ov.lineWidth = w; ov.stroke(); ov.setLineDash([]);
    };
    // 차선은 면에 직접 그림 (셰이더 · 교차로 안에서 끊김) → 여기서는 고른 도로의 길어깨 끝 테두리만 (어느 도로를 골랐는지)
    if (on && b && b.ok) b.lines.forEach((L) => { if (L.k === 'shoulder') stroke(L.pts, '#ffd166', 1.6); });
    if (!on) return;
    if (b && b.ok && b.axis && b.axis.length > 1) { const C = b.axis.map((q) => [q.e, q.n, q.z + 0.03]); stroke(C, PIN_DARK, 4); stroke(C, '#ffb02e', 2); }   // 중심선 (1차로 = 면에 노란 선이 없어 안 보였음 · JACK 1216)
    const V2 = gdRoadVz(s);
    V2.forEach((p, i) => {                                               // 손잡이 (끌어 옮김)
      const q = wScr(p);
      if (!q) return;
      ov.beginPath(); ov.arc(q[0], q[1], i === GD.rdrag ? 7 : 5.5, 0, 6.2832);
      ov.fillStyle = i === GD.rsel ? '#ffffff' : '#f5a524'; ov.fill(); ov.strokeStyle = i === GD.rsel ? '#f5a524' : PIN_DARK; ov.lineWidth = i === GD.rsel ? 3 : 2; ov.stroke();
    });
    const hd = gdRoadNode() ? gdRoadHandle(s) : null;                    // 고른 점: ↕ 높이 손잡이 + 계획고
    if (hd) {
      ov.beginPath(); ov.moveTo(hd.q[0], hd.q[1] - 7); ov.lineTo(hd.x, hd.y + 10); ov.strokeStyle = '#f5a524'; ov.lineWidth = 2; ov.stroke();
      ov.beginPath(); ov.arc(hd.x, hd.y, 11, 0, 6.2832); ov.fillStyle = GD.rz ? '#ffd166' : '#f5a524'; ov.fill(); ov.strokeStyle = PIN_DARK; ov.lineWidth = 2; ov.stroke();
      ov.beginPath(); ov.moveTo(hd.x, hd.y - 7); ov.lineTo(hd.x - 4, hd.y - 2); ov.lineTo(hd.x + 4, hd.y - 2); ov.closePath(); ov.moveTo(hd.x, hd.y + 7); ov.lineTo(hd.x - 4, hd.y + 2); ov.lineTo(hd.x + 4, hd.y + 2); ov.closePath(); ov.fillStyle = PIN_DARK; ov.fill();
      msTag('EL ' + (hd.p[2] - 0.05 + H0).toFixed(2), hd.x, hd.y - 24, '#f5a524');
    }
    if (b && b.ok) b.warns.slice(0, 30).forEach((w) => {                 // 기준 미달 자리 ⚠
      const a = b.axis.reduce((m, q) => (Math.abs(q.s - w.s) < Math.abs(m.s - w.s) ? q : m), b.axis[0]), q = wScr([w.e, w.n, a.z - H0 + 0.2]);
      if (!q) return;
      ov.font = '700 13px sans-serif'; ov.textAlign = 'center'; ov.textBaseline = 'middle';
      ov.fillStyle = PIN_DARK; ov.beginPath(); ov.arc(q[0], q[1], 9, 0, 6.2832); ov.fill();
      ov.fillStyle = '#fbbf24'; ov.fillText('!', q[0], q[1] + 0.5);
    });
    const m = V2[Math.floor(V2.length / 2)], q = m ? wScr(m) : null;
    if (q) msTag(s.name + ' · ' + (RD ? RD.TYPES[s.rt].short : '도로') + ' · ' + qFmt0(r.len) + ' m', q[0], q[1] - 16, '#f5a524');
  }
  // 도로 설정 칸 (종류 하나 고르면 기준 값이 다 들어감 · 숫자는 필요할 때만)
  function gdRoadSetUI(box, s, host) {
    const mk = (tag, cls, txt) => { const e = document.createElement(tag); if (cls) e.className = cls; if (txt != null) e.textContent = txt; return e; };
    const sel = (id, opts, val, title, on) => {
      const nm = mk('span', 'gdNm', opts.name); nm.title = title;
      const c = document.createElement('select'); c.id = id; c.disabled = !host; c.className = 'gdSel'; c.title = title; c.setAttribute('aria-label', opts.name);
      opts.list.forEach(([v, t]) => { const o = document.createElement('option'); o.value = v; o.textContent = t; c.appendChild(o); });
      c.value = val; c.addEventListener('change', () => on(c.value));
      box.append(nm, c);
      return c;
    };
    const num = (id, name, step, unit, title, val, on, lim, cur) => gdNumRow(box, id, name, step, unit, title, val, on, lim, host, cur);
    GD_IN.rt = sel('rd_type', { name: '도로 종류', list: RD.ORDER.map((k) => [k, RD.TYPES[k].name]) }, s.rt, '종류를 고르면 차로 · 폭 · 반지름 · 종단경사 기준이 들어감', (v) => gdRoadSet('type', v));
    RD_F.forEach(([k, rk, step, unit]) => {
      const name = RD.LABEL[rk] + (k === 'cs' || k === 'fs' ? ' 1:' : ''), tt = k === 'rad' ? '굽은 곳 반지름 (기준보다 작으면 ⚠)' : k === 'mg' ? '최대 종단경사 (지형 따라 = 이 값까지 눌러 맞춤)' : RD.LABEL[rk];
      GD_IN[k] = num('rd_' + k, name, step, unit, tt, s[k], (v) => gdRoadSet(k, v), RD.LIM[rk], () => { const c = GD.sites[GD.sel]; return c ? c[k] : null; });
    });
    if (RD.LIM && RD.LIM.walk) {                                         // 보도 (JACK 1214 «보도 유무»): 없음 / 양쪽 · 있으면 폭 (기본 2 m)
      GD_IN.wkOn = sel('rd_walk', { name: '보도', list: [['0', '없음'], ['1', '양쪽']] }, s.wk > 0 ? '1' : '0', '보도 (연석 0.15 m 턱 · 블록 포장) 양쪽에 두기', (v) => gdRoadSet('walkOn', v));
      if (s.wk > 0) GD_IN.wk = num('rd_wk', '보도 폭', 0.5, 'm', '보도 폭 (한쪽)', s.wk, (v) => gdRoadSet('wk', v), [0.5, RD.LIM.walk[1]], () => { const c = GD.sites[GD.sel]; return c ? c.wk : null; });
    }
    GD_IN.pf = sel('rd_pf', { name: '높이', list: RD.PROFILES.map((k) => [k, RD_PF[k] || k]) }, s.pf, '계획고 정하는 법', (v) => gdRoadSet('profile', v));
    if (s.pf === 'ends') {
      GD_IN.z0 = num('rd_z0', '시점 EL', 0.1, 'm', '시점 계획고 (표고)', s.z0, (v) => gdRoadSet('z0', v), GD_LIM.el, () => { const c = GD.sites[GD.sel]; return c ? c.z0 : null; });
      GD_IN.z1 = num('rd_z1', '종점 EL', 0.1, 'm', '종점 계획고 (표고)', s.z1, (v) => gdRoadSet('z1', v), GD_LIM.el, () => { const c = GD.sites[GD.sel]; return c ? c.z1 : null; });
    } else if (s.pf === 'points') {
      // 점 높이 = 한 줄로 묶음 · 처음엔 접음 (JACK 1216 «계속 많아질 수 있으니 접었다 펼쳤다 · 기본은 접은 상태»)
      const tg = mk('button', 'gdWide rdZs', (GD.zOpen ? '▾ ' : '▸ ') + '점 높이 · ' + s.pts.length + '개'); tg.type = 'button'; tg.id = 'rd_zsT'; tg.setAttribute('aria-expanded', GD.zOpen ? 'true' : 'false');
      tg.addEventListener('click', () => { GD.zOpen = !GD.zOpen; GD.setK = ''; GD.sig = ''; redraw(); });
      box.appendChild(tg);
      if (GD.zOpen) s.pts.forEach((p, i) => num('rd_zs' + i, '점 ' + (i + 1) + ' EL', 0.1, 'm', '중심선 점 ' + (i + 1) + ' 계획고 (표고)', s.zs[i], (v) => {
        const c = GD.sites[GD.sel]; if (!c) return; const zs = s.pts.map((q, k) => (isNum(c.zs[k]) ? c.zs[k] : null)); zs[i] = round(clamp(v, GD_LIM.el[0], GD_LIM.el[1]), 3); gdRoadSet('zs', zs); }, GD_LIM.el, () => { const c = GD.sites[GD.sel]; return c && isNum(c.zs[i]) ? c.zs[i] : null; }));
    }
    const w = mk('div', 'dimTxt gdWide'); w.id = 'rdWarn'; box.appendChild(w);
    const n = mk('div', 'dimTxt gdWide', RD.BASIS + (RD.TYPES[s.rt].note ? ' · ' + RD.TYPES[s.rt].note : '')); n.id = 'rdBasis'; box.appendChild(n);
  }
  function gdRoadWarnUI(s) {
    const el = $('rdWarn');
    if (!el) return;
    const r = gdRes(s), b = r.road, W = b && b.ok ? b.warns : [], cnt = {};
    W.forEach((w) => { cnt[w.kind] = (cnt[w.kind] || 0) + 1; });
    const NM = { radius: '반지름', grade: '종단경사', slope: '사면 잘림', ground: '땅 높이 없음' };
    const t = r.bad ? r.bad : W.length ? '⚠ ' + Object.keys(cnt).map((k) => (NM[k] || k) + ' ' + cnt[k] + '곳').join(' · ') + ' · ' + W[0].text : '기준 안';
    if (el.textContent !== t) el.textContent = t;
    el.style.color = r.bad || W.length ? '#fbbf24' : '';
    const bs = $('rdBasis'), bt = RD.BASIS + (RD.TYPES[s.rt].note ? ' · ' + RD.TYPES[s.rt].note : '');
    if (bs && bs.textContent !== bt) bs.textContent = bt;              // 종류를 바꾸면 «규칙 밖 · 관리용» 도 따라
  }

  function gdQty() {
    const tot = {};
    GD_Q.forEach(([k]) => { tot[k] = 0; });
    let sel = null, trunc = false;
    GD.sites.forEach((s, i) => {
      const rd = s.kind === 'road', r = gdRes(s), q = gdBal({ gd_cut: r.cut, gd_fill: r.fill, gd_pad: rd ? 0 : r.pad, gd_area: r.area, gd_rlen: rd ? r.len : 0, gd_rpave: rd ? r.pad : 0,
        gd_rwalk: rd && r.road && r.road.ok ? (r.walkA || 0) : 0, gd_rcurb: rd && r.road && r.road.ok ? (r.curbL || 0) : 0 });
      GD_Q.forEach(([k]) => { tot[k] += q[k]; });
      if (i === GD.sel) sel = q;
      trunc = trunc || r.trunc;
    });
    gdBal(tot);                                                         // 전체 = 합친 절토 · 성토로 흙 수지를 다시
    const s = GD.sites[GD.sel];
    return { tot: tot, sel: sel, name: s ? s.name : GD.sites.length ? '부지 고르기' : '부지 없음',
      note: !GD.sites.length ? '부지 없음' : (trunc ? '사면 ' + GD_MCAP + ' m 넘는 곳 잘림 · 초기 검토용' : '초기 검토용 (격자 셈)') + ' · 흙 운반 · 흙 값 = 단가표에 직접 입력 · 비탈면 보호 · 표토 제거 · 토량 환산 미포함' + (GD.sites.length > 1 ? ' · 겹친 곳 이중 셈' : '') };
  }

  // ---- 그림: 정지 면 그물 (세모마다 갈래 하나 = 갈래 경계 = 그물 선 그대로 · 샤프) · 결 = 실사 질감 배열 (층 = 갈래 · 두 배율 + 큰 얼룩 = 반복 티 안 남 · 노멀 맵)
  //   질감 못 읽으면 (u_tx = 0) 셰이더 잡음 결
  const GFS = '#version 300 es\nprecision highp float; precision highp int; precision highp sampler2DArray;\n' +
    'in vec3 v_rel, v_nrm, v_col; in vec4 v_aux; out vec4 o;\nuniform vec3 u_cam; uniform float u_tx; uniform sampler2DArray tc, tn;\n' + SUN_GL +
    TFS.slice(TFS.indexOf('float FW;'), TFS.indexOf('vec3 wall(')) +                 // 값 잡음 (터파기 면과 같은 것 · 멀면 흐려짐)
    'vec3 grav(vec3 W){\n' +                                                          // 평탄면 = 밝은 쇄석
    '  vec3 c = vec3(0.71, 0.69, 0.64) * (1.0 + 0.10 * (nz(W, 1.7, 1.1) - 0.5) + 0.22 * (nz(W, 0.07, 3.3) - 0.5) + 0.30 * (nz(W, 0.025, 5.7) - 0.5) + 0.2 * (nz(W, 0.009, 2.6) - 0.5));\n' +
    '  c = mix(c, vec3(0.40, 0.39, 0.37), smoothstep(0.70, 0.76, nz(W, 0.035, 9.1)) * 0.6);\n' +
    '  return mix(c, vec3(0.88, 0.87, 0.84), smoothstep(0.72, 0.78, nz(W, 0.028, 13.7)) * 0.55); }\n' +
    'vec3 soil(vec3 W, vec3 N){\n' +                                                  // 절토 사면 = 흙 (빗물 골 = 경사 따라 늘인 잡음)
    '  vec2 g = length(N.xy) > 0.02 ? normalize(N.xy) : vec2(1.0, 0.0);\n' +
    '  vec3 U = vec3(dot(W.xy, vec2(-g.y, g.x)), dot(W.xy, g), W.z);\n' +
    '  float r = nz3(U, vec3(0.22, 2.4, 2.4), 2.1), r2 = nz3(U, vec3(0.07, 0.8, 0.8), 6.4);\n' +
    '  vec3 c = vec3(0.60, 0.44, 0.30) * (1.0 + 0.12 * (nz(W, 1.3, 4.4) - 0.5) + 0.2 * (nz(W, 0.09, 6.6) - 0.5) + 0.2 * (nz(W, 0.022, 8.8) - 0.5) - 0.22 * (r - 0.5) - 0.12 * (r2 - 0.5));\n' +
    '  return mix(c, vec3(0.76, 0.71, 0.62), smoothstep(0.76, 0.82, nz(W, 0.05, 11.3)) * 0.6); }\n' +
    'vec3 grass(vec3 W){\n' +                                                         // 성토 사면 = 풀
    '  vec3 c = mix(vec3(0.29, 0.45, 0.19), vec3(0.47, 0.54, 0.25), nz(W, 2.2, 2.7));\n' +
    '  c *= 1.0 + 0.2 * (nz(W, 0.3, 5.1) - 0.5) + 0.32 * (nz(W, 0.035, 7.3) - 0.5) + 0.26 * (nz(W, 0.011, 9.9) - 0.5);\n' +
    '  return mix(c, vec3(0.56, 0.49, 0.33), smoothstep(0.74, 0.8, nz(W, 0.45, 12.1)) * 0.35); }\n' +
    'vec3 berm(vec3 W){ return vec3(0.39, 0.37, 0.34) * (1.0 + 0.14 * (nz(W, 0.35, 3.9) - 0.5) + 0.26 * (nz(W, 0.03, 6.2) - 0.5)); }\n' +   // 소단 = 어두운 띠
    // 도로 (JACK 1214 «차로가 자갈 → 아스팔트 · 차선 · 보도 블록»): v_aux.x = 1 부지 평탄면 · 2 차로 (2차로 = 중앙선 + 끝선) · 7 차로 (1차로 = 끝선만) · 6 차로 (교차로 안 = 차선 없음)
    //   3 길어깨 · 4 보도 (블록) · 5 연석 · v_col = (측점 s, 중심선에서 가로 거리 d, 중심선 → 차로 끝 거리) m
    'vec3 asph(vec3 W){ float g = nz(W, 0.02, 3.1), m = nz(W, 0.7, 7.7), b = nz(W, 5.0, 1.3);\n' +
    '  return vec3(0.200, 0.203, 0.213) * (0.84 + 0.26 * g + 0.12 * (m - 0.5) + 0.16 * (b - 0.5)); }\n' +
    'vec3 blockc(vec2 q){\n' +                                                      // 보도 블록 0.2 × 0.1 m 엇갈려 쌓기 · 멀면 무늬 흐림
    '  vec2 u = vec2(q.x / 0.2, q.y / 0.1); u.x += mod(floor(u.y), 2.0) * 0.5; vec2 id = floor(u), f = fract(u);\n' +
    '  float h = fract(sin(dot(id, vec2(127.1, 311.7))) * 43758.5453);\n' +
    '  vec3 c = mix(vec3(0.62, 0.59, 0.57), vec3(0.67, 0.49, 0.42), step(0.7, h)) * (0.9 + 0.2 * fract(h * 7.3));\n' +
    '  float j = smoothstep(0.0, 0.07 + FW / 0.2, min(f.x, 1.0 - f.x)) * smoothstep(0.0, 0.12 + FW / 0.1, min(f.y, 1.0 - f.y));\n' +
    '  return mix(vec3(0.60, 0.55, 0.51), c * mix(0.6, 1.0, j), clamp(1.0 - FW / 0.07, 0.0, 1.0)); }\n' +
    'const vec4 SC = vec4(2.2, 2.6, 2.0, 1.7);\n' +                                   // 층마다 질감 한 장 = m (쇄석 · 흙 · 풀 · 소단 자갈)
    'void main(){\n' +
    '  vec3 W = v_rel + u_cam;\n' +
    '  FW = max(length(dFdx(W)), length(dFdy(W))) + 1e-5;\n' +
    '  vec3 N = normalize(v_nrm), Np = N, c;\n' +
    '  int L = v_aux.y > 0.5 ? 1 : v_aux.z > 0.5 ? 2 : v_aux.w > 0.5 ? 3 : 0;\n' +
    '  if (u_tx > 0.5) {\n' +
    '    vec2 P = abs(N.z) > 0.3 ? W.xy : vec2(dot(W.xy, normalize(vec2(-N.y, N.x) + 1e-6)), W.z);\n' +   // 위에서 (사면 · 평탄면) · 치마 벽 = 옆에서
    '    float s = L == 0 ? SC.x : L == 1 ? SC.y : L == 2 ? SC.z : SC.w;\n' +
    '    vec2 u1 = P / s, u2 = mat2(0.8, 0.6, -0.6, 0.8) * P / (s * 3.7) + vec2(0.31, 0.57);\n' +
    '    c = mix(texture(tc, vec3(u1, float(L))).rgb, texture(tc, vec3(u2, float(L))).rgb, 0.38) * (0.9 + 0.2 * nz(W, 9.0, 1.7)) * (L == 3 ? 0.8 : 1.0);\n' +   // 소단 = 조금 어두운 띠
    '    vec3 t1 = texture(tn, vec3(u1, float(L))).xyz * 2.0 - 1.0;\n' +
    '    if (abs(N.z) > 0.3) { vec3 T = normalize(vec3(1.0, 0.0, 0.0) - N * N.x), B = normalize(cross(N, T)); Np = normalize(T * t1.x + B * t1.y + N * max(t1.z, 0.3)); }\n' +
    '  } else c = L == 0 ? grav(W) : L == 1 ? soil(W, N) : L == 2 ? grass(W) : berm(W);\n' +
    '  float rc = v_aux.x;\n' +
    '  if (L == 0 && rc > 1.5) {\n' +
    '    Np = N;\n' +
    '    if (rc > 3.5 && rc < 4.5) c = blockc(v_col.xy);\n' +
    '    else if (rc > 4.5 && rc < 5.5) c = vec3(0.70, 0.70, 0.68) * (0.92 + 0.16 * nz(W, 0.3, 2.2));\n' +
    '    else {\n' +
    '      c = asph(W) * (rc > 2.5 && rc < 3.5 ? 1.10 : 1.0);\n' +
    '      if (rc < 2.5 || rc > 6.5) {\n' +                                         // 차선 (폭 0.15 m): 끝선 흰색 = 차로 끝 0.15 m 안쪽 · 중앙선 황색 (2차로)
    '        float d = v_col.y, hw = v_col.z, aa = fwidth(d) * 0.75 + 1e-4;\n' +
    '        float fade = clamp(1.4 - aa / 0.15, 0.0, 1.0);\n' +                    // 선이 화소보다 가늘어지면 옅게
    '        float e = (1.0 - smoothstep(0.075 - aa, 0.075 + aa, abs(abs(d) - (hw - 0.15)))) * fade;\n' +
    '        c = mix(c, vec3(0.90, 0.90, 0.88), e);\n' +
    '        if (rc > 7.5) {\n' +                                                 // 4차로 이상 (JACK 1216): 중앙선 = 황색 두 줄 · 차로 사이 = 흰 점선 (3 m 긋고 5 m 띔)
    '          float nl = floor(rc - 7.5), lw = hw / nl, k = abs(d) / lw, kr = floor(k + 0.5);\n' +
    '          float m2 = (1.0 - smoothstep(0.06 - aa, 0.06 + aa, abs(abs(d) - 0.14))) * fade; c = mix(c, vec3(0.93, 0.72, 0.10), m2);\n' +
    '          if (kr > 0.5 && kr < nl - 0.5) { float st = fract(v_col.x / 8.0) * 8.0, ds = smoothstep(0.0, 0.05, st) * (1.0 - smoothstep(3.0, 3.05, st));\n' +
    '            c = mix(c, vec3(0.90, 0.90, 0.88), (1.0 - smoothstep(0.075 - aa, 0.075 + aa, abs(abs(d) - kr * lw))) * fade * ds); } }\n' +
    '        if (rc < 2.5) { float m = (1.0 - smoothstep(0.075 - aa, 0.075 + aa, abs(d))) * fade; c = mix(c, vec3(0.93, 0.72, 0.10), m); }\n' +
    '      }\n' +
    '    }\n' +
    '  }\n' +
    '  float li = 0.46 + 0.6 * max(dot(Np, SUN), 0.0) + 0.06 * Np.z;\n' +
    '  o = vec4(min(c * li, vec3(1.0)), 1.0); }\n';
  let GDP = null;
  try { GDP = progRaw(PVS, GFS); } catch (e) { GDP = null; window.__gdErr = String(e); }
  const gdM = meshInit(meshNew());
  // 3D 모델 면 높이 (위에서 본 가장 높은 면 · 격자 마디마다 · 세계 z · 없으면 NaN) — hmSync 와 같은 그리기 (부지 격자 크기 그대로)
  function gdModelH(G) {
    if (!mesh || !mesh.done || !mesh.parts.length || !fext) return null;
    const nx = G.nx, ny = G.ny, Sx = nx * G.c, Sy = ny * G.c, cx = G.X0 + Sx / 2, cy = G.Y0 + Sy / 2;
    if (nx > maxTex || ny > maxTex) return null;
    const zlo = mesh.meta.min[2] - 5, zhi = mesh.meta.max[2] + 5, zr = zhi - zlo;
    const fb = gl.createFramebuffer(), tx = gl.createTexture(), dp = gl.createRenderbuffer();
    gl.bindTexture(gl.TEXTURE_2D, tx); gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA32F, nx, ny, 0, gl.RGBA, gl.FLOAT, null);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
    gl.bindRenderbuffer(gl.RENDERBUFFER, dp); gl.renderbufferStorage(gl.RENDERBUFFER, gl.DEPTH_COMPONENT24, nx, ny);
    gl.bindFramebuffer(gl.FRAMEBUFFER, fb); gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, tx, 0);
    gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.RENDERBUFFER, dp);
    gl.viewport(0, 0, nx, ny);
    gl.colorMask(true, true, true, true); gl.depthMask(true);
    gl.clearBufferfv(gl.COLOR, 0, [0, 0, 0, -1]); gl.clear(gl.DEPTH_BUFFER_BIT);
    gl.enable(gl.DEPTH_TEST); gl.depthFunc(gl.LESS); gl.disable(gl.BLEND); gl.disable(gl.STENCIL_TEST); gl.disable(gl.CULL_FACE);
    const M = [2 / Sx, 0, 0, 0, 0, 2 / Sy, 0, 0, 0, 0, -2 / zr, 0, -cx * 2 / Sx, -cy * 2 / Sy, (zlo + zhi) / zr, 1];   // 위에서 · 높은 면이 앞
    gl.useProgram(PICK.p); gl.uniformMatrix4fv(PICK.u.M, false, M); gl.uniform1f(PICK.u.id, 0);
    for (const p of mesh.parts) { gl.bindVertexArray(p.vao); gl.drawArrays(gl.TRIANGLES, 0, p.n); }
    const px = new Float32Array(nx * ny * 4);
    gl.readPixels(0, 0, nx, ny, gl.RGBA, gl.FLOAT, px);
    gl.bindFramebuffer(gl.FRAMEBUFFER, null); gl.bindVertexArray(null);
    gl.deleteFramebuffer(fb); gl.deleteTexture(tx); gl.deleteRenderbuffer(dp);
    const h = new Float32Array(nx * ny);
    for (let i = 0; i < nx * ny; i++) h[i] = px[i * 4 + 3] < 0 ? NaN : px[i * 4 + 2];
    return h;
  }
  // 3D 모델 면 높이 재기 (부지 둘레 · 0.25 m ~) → (x, y) → 세계 z (없으면 NaN) · 부지 셈이 바뀌거나 모델을 다 읽으면 다시
  function gdMH(s, r) {
    const key = r.key + '|' + (mesh && mesh.done ? 1 : 0), m = GD.mh.get(s.id);
    if (!m || m.key !== key) {
      const w = r.G.nx * r.G.c + 4, h = r.G.ny * r.G.c + 4, c0 = Math.max(0.25, Math.sqrt(w * h / 1e6));
      const G = { c: c0, X0: r.G.X0 - 2, Y0: r.G.Y0 - 2, nx: Math.ceil(w / c0), ny: Math.ceil(h / c0) };
      GD.mh.set(s.id, { key: key, G: G, h: gdModelH(G) });
    }
    const q = GD.mh.get(s.id);
    if (!q.h) return null;
    return (x, y) => { const i = Math.floor((x - q.G.X0) / q.G.c), j = Math.floor((y - q.G.Y0) / q.G.c); return i < 0 || j < 0 || i >= q.G.nx || j >= q.G.ny ? NaN : q.h[j * q.G.nx + i]; };
  }
  // 정지 범위 가장자리 ↔ 보이는 모델 면 잇기 (JACK 1217 «정지사면이 시작되는 부분 깨짐»)
  //   사면 끝은 맨땅 (DTM) 에 맞는데 화면에는 풀 · 흙더미가 든 모델이 보임 → 가장자리에 단차. 수량은 맨땅 그대로 · 여기는 그림만.
  //   ① 성토 끝인데 모델이 더 높음 (1.2 m 까지) = 모델을 남겨 사면 위에 자연히 얹힘 (keep → gdTexBuild 가 그 띠를 안 버림)
  //   ② 절토 끝인데 모델이 더 높음 = 절토 기울기 그대로 모델 면까지 더 올림 · ③ 성토 끝인데 모델이 더 낮음 = 성토 기울기로 더 내림
  //   ④ 그 밖 (포장 끝 · 3 m 안에 못 만남) = 모델 면까지 세운 벽 (밖으로 조금 기울여 모델 실선이 안 비치게)
  //   → { T 세모 {p, k, h}, F 덮는 세모 (버리는 범위에 더함), B 새 바깥 변, keep [[p, q]] }
  const GD_RIMH = 3, GD_KEEPH = 1.2;
  function gdRim(s, r) {
    if (DT.on) return null;
    const key = r.key + '|' + (mesh && mesh.done ? 1 : 0);
    if (r.rim && r.rim.key === key) return r.rim;
    const mh = gdMH(s, r);
    if (!mh) return null;
    const Z = (x, y) => { let a = 0, n = 0; for (const u of [-0.12, 0.12]) for (const v of [-0.12, 0.12]) { const z = mh(x + u, y + v); if (Number.isFinite(z)) { a += z; n++; } } return n ? a / n + H0 : NaN; };
    const pk = (p) => Math.round(p[0] * 1000) + ',' + Math.round(p[1] * 1000), DV = new Map(), out = { key: key, T: [], F: [], B: [], keep: [], Z: Z }, EV = new Map();
    for (const [p, q, , h] of r.BD) { const l = Math.hypot(h[0], h[1]) || 1; for (const a of [p, q]) { const k = pk(a), d = DV.get(k) || [0, 0]; d[0] += h[0] / l; d[1] += h[1] / l; DV.set(k, d); } }
    const OFF = 0.06;
    const end = (p, k) => {                                              // 꼭짓점 하나의 바깥 끝 → { e: [x, y, z], keep }
      const id = pk(p) + '|' + k, had = EV.get(id);
      if (had) return had;
      const d = DV.get(pk(p)), l = Math.hypot(d[0], d[1]) || 1, ox = d[0] / l, oy = d[1] / l, g = Z(p[0] + ox * 0.15, p[1] + oy * 0.15), dz = g - p[2];
      let R = { e: p, keep: false };
      if (Number.isFinite(dz) && Math.abs(dz) >= 0.02) {
        const up = dz > 0, n = k === 1 ? s.cs : k === 2 ? s.fs : 0;
        if (up && k === 2 && dz <= GD_KEEPH) R = { e: p, keep: true };
        else {
          if (n > 0 && (up ? k === 1 : k === 2)) for (let t = 0.05; t <= GD_RIMH * n; t += 0.05) { const z = p[2] + (up ? t : -t) / n, m = Z(p[0] + ox * t, p[1] + oy * t); if (!Number.isFinite(m)) break; if (up ? z >= m : z <= m) { R = { e: [p[0] + ox * t, p[1] + oy * t, m - 0.01], keep: false }; break; } }
          if (R.e === p) R = { e: [p[0] + ox * OFF, p[1] + oy * OFF, up ? Math.min(g, p[2] + GD_RIMH) : Math.max(g, p[2] - GD_RIMH) - 0.03], keep: false, wall: up ? [-ox, -oy, 0.3] : [ox, oy, 0.3] };
        }
      }
      EV.set(id, R);
      return R;
    };
    const by = new Map();
    for (const [p, q, k] of r.BD) {
      const a = end(p, k), b = end(q, k);
      for (const [v, u] of [[p, a], [q, b]]) { const id = pk(v), o = by.get(id); if (o && o.u !== u && o.u.e !== u.e) { const t = [v, o.u.e, u.e]; out.T.push({ p: t, k: k, h: u.wall || [0, 0, 1] }); out.F.push({ p: t, k: k }); out.B.push([o.u.e, u.e]); } else if (!o) by.set(id, { u: u }); }
      if (a.keep || b.keep) out.keep.push([p, q]);
      if (a.e === p && b.e === q) { out.B.push([p, q]); continue; }
      const h = a.wall || b.wall || [0, 0, 1];
      for (const t of [[p, q, b.e], [p, b.e, a.e]]) { out.T.push({ p: t, k: k, h: h }); out.F.push({ p: t, k: k }); }
      out.B.push([a.e, b.e]);
    }
    r.rim = out;
    return out;
  }
  function gdBuild() {
    const o = MO.slice(), VB = [], IB = [];
    if (!GD.show) return { o: o, v: new Float32Array(0), i: new Uint32Array(0) };
    const put = (a, b, d, k, hint, rc, hw) => {                                // 세모 하나 (꼭짓점 따로 · 면 법선 = 갈래 경계 · 꺾임이 샤프)
      const ux = b[0] - a[0], uy = b[1] - a[1], uz = b[2] - a[2], vx = d[0] - a[0], vy = d[1] - a[1], vz = d[2] - a[2];
      let nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
      const l = Math.hypot(nx, ny, nz);
      if (l < 1e-9) return;
      if (nx * hint[0] + ny * hint[1] + nz * hint[2] < 0) { nx = -nx; ny = -ny; nz = -nz; }
      const b0 = VB.length / VF;
      for (const p of [a, b, d]) VB.push(p[0] - TX - o[0], p[1] - TY - o[1], p[2] - o[2], nx / l, ny / l, nz / l, rc ? p[3] : 1, rc ? p[4] : 1, rc ? hw : 1, k === 0 ? (rc || 1) : 0, k === 1 ? 1 : 0, k === 2 ? 1 : 0, k === 3 ? 1 : 0);
      IB.push(b0, b0 + 1, b0 + 2);
    };
    for (const s of GD.sites) {
      const r = gdRes(s);
      for (const t of r.T) put(t.p[0], t.p[1], t.p[2], t.k, [0, 0, 1], t.rc || 0, t.hw || 0);
      // 가장자리: 맨땅 기준 사면 끝 ↔ 보이는 3D 모델 면의 높이 차를 메움 (gdRim · JACK 1217 · 예전 = 수직 벽 «치마»)
      const E = GD.rdrag >= 0 ? null : gdRim(s, r);                       // 도로 점 끄는 중 = 생략 (모델 높이 재기는 손 뗄 때)
      if (E) for (const t of E.T) put(t.p[0], t.p[1], t.p[2], t.k, t.h);
    }
    return { o: o, v: Float32Array.from(VB), i: Uint32Array.from(IB) };
  }
  // 정지 범위 부호 거리 질감 (R32F · 위에서 본 · 세계 좌표 · 칸 가운데 값 · 안 = +, 밖 = − · 경계 둘레만 참 거리 (세모 바깥 변까지) · 나머지 ±2 칸)
  //   셰이더가 네 칸을 이중선형으로 → 0 선 = 칸보다 매끈한 경계 (가까이 봐도 톱니 없음)
  function gdTexUp(data, w, h) {
    const t = gl.createTexture();
    gl.activeTexture(gl.TEXTURE4); gl.bindTexture(gl.TEXTURE_2D, t);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.R32F, w, h, 0, gl.RED, gl.FLOAT, data);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    return t;
  }
  function gdTexBuild() {
    if (GD.tex) { gl.deleteTexture(GD.tex); GD.tex = null; }
    GD.rect = null;
    if (!GD.show || !GD.sites.length) return;
    const rs = GD.sites.map(gdRes);
    let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
    const RM = rs.map((r, i) => gdRim(GD.sites[i], r));
    for (const r of rs.concat(RM.filter((q) => q).map((q) => ({ T: q.F })))) for (const t of r.T) for (const p of t.p) { x0 = Math.min(x0, p[0]); y0 = Math.min(y0, p[1]); x1 = Math.max(x1, p[0]); y1 = Math.max(y1, p[1]); }
    if (!(x1 > x0)) return;
    const cap = Math.min(GD_TEX, maxTex), tc = Math.max(0.03, (x1 - x0) / (cap - 8), (y1 - y0) / (cap - 8));
    const G = { c: tc, X0: x0 - 4 * tc, Y0: y0 - 4 * tc, nx: Math.ceil((x1 - x0) / tc) + 8, ny: Math.ceil((y1 - y0) / tc) + 8 }, nx = G.nx, ny = G.ny;
    const D = new Float32Array(nx * ny), mk = new Uint8Array(nx * ny), cl = 2 * tc, sh = 0.75 * tc;
    for (const r of rs) gdRaster(r.T, G, D, mk);
    const dz = RM.some((q) => q && q.keep.length) ? D.slice() : null;        // 정지 면 높이 (성토 끝 모델 남기기용)
    for (const q of RM) if (q) gdRaster(q.F, G, D, mk);
    // 바깥 변 (gdRes BD) → 칸 (8 칸 크기) 마다 모음 → 변 둘레 칸 = 참 거리 · 부호 = 세모 안 · 밖 · 버리는 범위를 0.75 칸 안쪽으로
    //   (칸보다 좁은 홈 · 절토 ↔ 성토 바뀌는 모서리 V 홈에서 모델만 버리고 정지 면은 없는 «구멍» 이 안 생기게)
    const bs = 8 * tc, bw = Math.ceil(nx * tc / bs) + 2, bh = Math.ceil(ny * tc / bs) + 2, bk = new Array(bw * bh);
    for (const L of rs.map((r, i) => (RM[i] ? RM[i].B : r.BD))) for (const [p, q] of L) {
      const i0 = Math.floor((Math.min(p[0], q[0]) - G.X0) / bs), i1 = Math.floor((Math.max(p[0], q[0]) - G.X0) / bs);
      const j0 = Math.floor((Math.min(p[1], q[1]) - G.Y0) / bs), j1 = Math.floor((Math.max(p[1], q[1]) - G.Y0) / bs);
      for (let j = Math.max(0, j0); j <= Math.min(bh - 1, j1); j++) for (let i = Math.max(0, i0); i <= Math.min(bw - 1, i1); i++) (bk[j * bw + i] = bk[j * bw + i] || []).push(p, q);
    }
    for (let j = 0; j < ny; j++) {
      const y = G.Y0 + (j + 0.5) * tc, bj = Math.floor((y - G.Y0) / bs);
      for (let i = 0; i < nx; i++) {
        const id = j * nx + i, x = G.X0 + (i + 0.5) * tc, bi = Math.floor((x - G.X0) / bs);
        let d = cl;
        for (let a = Math.max(0, bj - 1); a <= Math.min(bh - 1, bj + 1); a++) for (let b = Math.max(0, bi - 1); b <= Math.min(bw - 1, bi + 1); b++) {
          const L = bk[a * bw + b];
          if (L) for (let k = 0; k < L.length; k += 2) d = Math.min(d, distPtSeg(x, y, L[k][0], L[k][1], L[k + 1][0], L[k + 1][1]));
        }
        D[id] = (mk[id] ? d : -d) - sh;
      }
    }
    // 성토 끝 안쪽 띠: 모델이 정지 면보다 높은 (−0.1 ~ 1.2 m) 칸을 가장자리부터 4 m 까지 번져 가며 남김 → 버리는 선이 사면 밑에 숨음
    if (dz) RM.forEach((E) => {
      if (!E || !E.keep.length) return;
      let Q = [];
      const seen = new Uint8Array(nx * ny), add = (i, j, L) => { if (i < 0 || j < 0 || i >= nx || j >= ny) return; const id = j * nx + i; if (seen[id]) return; seen[id] = 1; if (mk[id] !== 3) return;   // 성토 사면에서만 (평탄면 · 포장 위로는 안 남김)
        const h = E.Z(G.X0 + (i + 0.5) * tc, G.Y0 + (j + 0.5) * tc) - dz[id]; if (!(h > -0.1 && h < GD_KEEPH + 0.3)) return; D[id] = -cl; L.push(i, j); };
      for (const [p, q] of E.keep) { const n = Math.max(1, Math.ceil(Math.hypot(q[0] - p[0], q[1] - p[1]) / tc * 1.5)); for (let k = 0; k <= n; k++) { const i = Math.floor((p[0] + (q[0] - p[0]) * k / n - G.X0) / tc), j = Math.floor((p[1] + (q[1] - p[1]) * k / n - G.Y0) / tc); for (let a = -1; a <= 1; a++) for (let b = -1; b <= 1; b++) add(i + a, j + b, Q); } }
      for (let step = Math.ceil(4 / tc); step > 0 && Q.length; step--) { const N2 = []; for (let k = 0; k < Q.length; k += 2) { add(Q[k] + 1, Q[k + 1], N2); add(Q[k] - 1, Q[k + 1], N2); add(Q[k], Q[k + 1] + 1, N2); add(Q[k], Q[k + 1] - 1, N2); } Q = N2; }
    });
    GD.tex = gdTexUp(D, nx, ny);
    GD.rect = [G.X0, G.Y0, nx * tc, ny * tc];
    GD.tn = [nx, ny];
  }
  // 실사 질감 (viewer/textures · 네 층 세로로 이은 그림 두 장 → 질감 배열 · 처음 부지가 생길 때 한 번) · 못 읽으면 셰이더 결
  function gdTxLoad() {
    if (GD.txTried) return;
    GD.txTried = true;
    const img = (u) => new Promise((ok, no) => { const im = new Image(); im.onload = () => ok(im); im.onerror = () => no(new Error(u)); im.src = u; });
    Promise.all([img('viewer/textures/gd_color.jpg'), img('viewer/textures/gd_normal.jpg')]).then((ims) => {
      const an = gl.getExtension('EXT_texture_filter_anisotropic');
      const tx = ims.map((im) => {
        const n = Math.max(1, Math.round(im.height / im.width)), t = gl.createTexture();
        gl.activeTexture(gl.TEXTURE5); gl.bindTexture(gl.TEXTURE_2D_ARRAY, t);
        gl.texImage3D(gl.TEXTURE_2D_ARRAY, 0, gl.RGB8, im.width, im.width, n, 0, gl.RGB, gl.UNSIGNED_BYTE, im);
        gl.generateMipmap(gl.TEXTURE_2D_ARRAY);
        gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR); gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
        gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_WRAP_S, gl.REPEAT); gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_WRAP_T, gl.REPEAT);
        if (an) gl.texParameterf(gl.TEXTURE_2D_ARRAY, an.TEXTURE_MAX_ANISOTROPY_EXT, Math.min(8, gl.getParameter(an.MAX_TEXTURE_MAX_ANISOTROPY_EXT)));
        return t;
      });
      gl.activeTexture(gl.TEXTURE0);
      if (gl.getError() !== gl.NO_ERROR) { tx.forEach((t) => gl.deleteTexture(t)); return; }
      GD.txc = tx[0]; GD.txn = tx[1];
      redraw();
    }).catch((e) => { window.__gdTxErr = String(e && e.message || e); });
  }
  // 그리기 앞 (draw): 부지 · 값이 바뀌었으면 그물 · 높이 질감 다시 · 셰이더에 묶음
  function gdSync() {
    const k = GD.show ? GD.sites.map((s) => s.id + ':' + s.v).join(',') + '|' + (DEM ? 'd' : 'h' + HM.ver) + '|' + TX + '|' + TY + '|' + (mesh && mesh.done ? 'm' : '') + (DT.on ? 't' : '') : '';
    if (GD.sites.length) gdTxLoad();
    if (k === GD.mk) return;
    GD.mk = k;
    meshPut(gdM, 'g|' + k, gdBuild);
    if (GD.rdrag >= 0) return;                                           // 도로 점 끄는 중 = 그물만 (거리 질감은 손 뗄 때)
    gdTexBuild();
  }
  function gdBind(SP) {
    if (!SP || !SP.u || SP.u.gz == null) return;
    const on = !!(GD.show && GD.tex && GD.rect);
    if (!GD.dummy) GD.dummy = gdTexUp(new Float32Array([-1]), 1, 1);
    gl.activeTexture(gl.TEXTURE4); gl.bindTexture(gl.TEXTURE_2D, on ? GD.tex : GD.dummy);
    gl.uniform1i(SP.u.gz, 4); gl.uniform4fv(SP.u.gr, on ? GD.rect : [1e9, 1e9, 1, 1]); gl.uniform1f(SP.u.gOn, on ? 1 : 0);
    gl.uniform2f(SP.u.gn, on ? GD.tn[0] : 1, on ? GD.tn[1] : 1);
  }
  function gdDraw() {
    if (!GDP || !GD.show || !gdM.n) return;
    gl.useProgram(GDP.p);
    gl.uniformMatrix4fv(GDP.u.u_vp, false, VW.VPr);
    gl.uniform3f(GDP.u.u_cam, VW.EP[0], VW.EP[1], VW.EP[2]);
    if (!GD.txc && !GD.txd) {                                            // 질감 배열 자리 채움 (못 읽었을 때 · 1 × 1)
      GD.txd = gl.createTexture();
      gl.activeTexture(gl.TEXTURE5); gl.bindTexture(gl.TEXTURE_2D_ARRAY, GD.txd);
      gl.texImage3D(gl.TEXTURE_2D_ARRAY, 0, gl.RGB8, 1, 1, 1, 0, gl.RGB, gl.UNSIGNED_BYTE, new Uint8Array([128, 128, 255]));
      gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MIN_FILTER, gl.NEAREST); gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
    }
    gl.activeTexture(gl.TEXTURE5); gl.bindTexture(gl.TEXTURE_2D_ARRAY, GD.txc || GD.txd);
    gl.activeTexture(gl.TEXTURE6); gl.bindTexture(gl.TEXTURE_2D_ARRAY, GD.txn || GD.txd);
    gl.activeTexture(gl.TEXTURE0);
    gl.uniform1i(GDP.u.tc, 5); gl.uniform1i(GDP.u.tn, 6); gl.uniform1f(GDP.u.u_tx, GD.txc ? 1 : 0);
    gl.disable(gl.STENCIL_TEST); gl.disable(gl.BLEND); gl.disable(gl.CULL_FACE); gl.enable(gl.DEPTH_TEST); gl.depthFunc(gl.LESS); gl.depthMask(true);
    gl.enable(gl.POLYGON_OFFSET_FILL); gl.polygonOffset(1, 2);          // 모델 면과 겹친 가장자리 = 모델이 이김 (깜박이지 않게)
    tOff(GDP, gdM);
    gl.drawElements(gl.TRIANGLES, gdM.n, gl.UNSIGNED_INT, 0);
    gl.disable(gl.POLYGON_OFFSET_FILL);
  }
  // 테두리 (계획고 높이 · 고른 것 = 굵게 · 이름표)
  function gdOverlay() {
    if (!GD.show || !GD.sites.length) return;
    // 이름표 레이어 (JACK 1127 «부지 경계 · 이름표는 이름표 레이어와 같이») — 꺼도 고른 것의 중심선 · 점 · 테두리는 늘 그림
    //   (JACK 1216 «도로를 눌러도 노드랑 중심선이 안 보여»: 이름표를 끄면 고른 표시까지 사라져 선택이 안 된 것처럼 보였음)
    GD.sites.forEach((s, i) => {
      if (!SHOW.lbl && i !== GD.sel) return;
      if (s.kind === 'road') { gdRoadOv(s, i === GD.sel); return; }
      const on = i === GD.sel, z = s.el - H0, c = gdW(s).map((p) => [p[0], p[1], z]);
      c.forEach((p, k) => {
        const sg = wClip(p, c[(k + 1) % c.length]);
        if (!sg) return;
        ov.beginPath(); ov.moveTo(sg[0][0], sg[0][1]); ov.lineTo(sg[1][0], sg[1][1]);
        ov.strokeStyle = PIN_DARK; ov.lineWidth = on ? 4.6 : 3.4; ov.stroke();
        ov.strokeStyle = on ? '#ffd166' : 'rgba(255, 221, 140, 0.85)'; ov.lineWidth = on ? 2.4 : 1.5; ov.stroke();
      });
      if (on) {
        const a2 = area2(c);
        let cx = 0, cy = 0;
        for (let k = 0; k < c.length; k++) { const p = c[k], q = c[(k + 1) % c.length], w2 = p[0] * q[1] - q[0] * p[1]; cx += (p[0] + q[0]) * w2; cy += (p[1] + q[1]) * w2; }
        const q = Math.abs(a2) > 1e-9 ? wScr([cx / (3 * a2), cy / (3 * a2), z]) : null;
        if (q && SHOW.lbl) msTag(s.name + ' · EL ' + s.el.toFixed(2), q[0], q[1], '#f5a524');
      }
    });
  }

  // ---------------------------------------------------------------- 지적도 입히기 · 국공유지 범례 · 편입용지 목록 (JACK 1214 «부지정지 때 했던 것 참고 · 지적도 드레이프 · 국공유지 범례 · 편입용지 점용 목록 xlsx»)
  //   자료 = data/cadastral.js (RV_CAD · 프로그램 cad_fetch 가 VWorld 필지 + 소유 구분을 받아 씀 · roadview/cadastral.py) → 웹 공유본에도 들어감
  //   그림 = 땅 위 그림 (decal) 에 필지 채움 (소유 구분 색) + 경계선 + 지번 → 3D 면에 그대로 입혀짐 · 범례 = 뷰 창 왼쪽 아래
  // 색 (JACK 1215): 국공유지 = 밝은 색 (작업에 지장 없게) · 사유지 = 붉은 계열 (되도록 가면 안 되는 땅) · 전체 옅게 (아래 객체가 보이게)
  const CAD_OWN = [['nat', '국유지', '#86efac'], ['pub', '공유지 (시·도 · 군)', '#fde68a'], ['mix', '일부 국공유', '#c4b5fd'], ['pri', '사유지', '#f87171'], ['unk', '소유 자료 없음', '#94a3b8']];
  const CAD_A = { nat: 0.14, pub: 0.14, mix: 0.16, pri: 0.2, unk: 0.1 };   // 채움 진하기
  const CAD_COL = {}; CAD_OWN.forEach(([k, , c]) => { CAD_COL[k] = c; });
  const CAD_WATER = '#38bdf8';                                           // 수도용지 (지목 «수») 표시 색
  const CAD = { on: false, gen: 0, busy: false, P: [], box: null, cnt: {}, note: '', made: '', leg: null, land: null };
  const cadArea = (r) => { let a = 0; for (let i = 0; i < r.length; i++) { const p = r[i], q = r[(i + 1) % r.length]; a += p[0] * q[1] - q[0] * p[1]; } return a / 2; };
  const cadIn = (r, x, y) => { let c = false; for (let i = 0, j = r.length - 1; i < r.length; j = i++) if ((r[i][1] > y) !== (r[j][1] > y) && x < (r[j][0] - r[i][0]) * (y - r[i][1]) / (r[j][1] - r[i][1]) + r[i][0]) c = !c; return c; };
  const cadHit = (q, x, y) => { let c = false; for (const r of q.R) if (cadIn(r, x, y)) c = !c; return c; };   // 고리 여럿 (구멍 · 떨어진 조각) = 짝홀 규칙
  function cadSet(D) {                                                   // RV_CAD → 세계 좌표 필지들 (고리 · 상자 · 넓이 · 글 자리)
    CAD.P = []; CAD.box = null; CAD.cnt = {}; CAD.note = ''; CAD.made = '';
    if (!D || !Array.isArray(D.parcels)) return;
    const o = Array.isArray(D.origin) ? D.origin : ORG, ox = Number(o[0]) - ORG[0], oy = Number(o[1]) - ORG[1];
    let X0 = Infinity, Y0 = Infinity, X1 = -Infinity, Y1 = -Infinity;
    for (const q of D.parcels) {
      if (!q || !Array.isArray(q.r)) continue;
      const R = q.r.filter((r) => Array.isArray(r) && r.length >= 3).map((r) => r.map((p) => [Number(p[0]) + ox, Number(p[1]) + oy]));
      if (!R.length) continue;
      let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
      for (const r of R) for (const p of r) { x0 = Math.min(x0, p[0]); y0 = Math.min(y0, p[1]); x1 = Math.max(x1, p[0]); y1 = Math.max(y1, p[1]); }
      if (!Number.isFinite(x0 + y0 + x1 + y1)) continue;
      // 넓이 = 큰 고리부터 · 더 큰 고리 안에 든 고리는 구멍 (뺌) · 글 자리 = 가장 큰 고리의 무게중심 (밖이면 상자 가운데)
      const ord = R.map((r) => ({ r: r, a: Math.abs(cadArea(r)) })).sort((a, b) => b.a - a.a);
      let area = 0;
      ord.forEach((e, i) => { let ins = 0; for (let j = 0; j < i; j++) if (cadIn(ord[j].r, e.r[0][0], e.r[0][1])) ins++; area += ins % 2 ? -e.a : e.a; });
      const big = ord[0].r, sa = cadArea(big);
      let cx = 0, cy = 0;
      for (let i = 0; i < big.length; i++) { const p = big[i], n = big[(i + 1) % big.length], w = p[0] * n[1] - n[0] * p[1]; cx += (p[0] + n[0]) * w; cy += (p[1] + n[1]) * w; }
      let ctr = Math.abs(sa) > 1e-9 ? [cx / (6 * sa), cy / (6 * sa)] : [(x0 + x1) / 2, (y0 + y1) / 2];
      const own = CAD_COL[q.o] ? q.o : 'unk', pc = { j: String(q.j || ''), o: own, c: String(q.c || ''), R: R, bb: [x0, y0, x1, y1], area: Math.max(0, area), ctr: ctr };
      pc.w = /수$/.test(pc.j.replace(/\s/g, ''));                          // 지목 «수» = 수도용지 (지번 끝 글자 · JACK 1215 «수도용지도 별도 표시»)
      if (pc.w) CAD.cnt.water = (CAD.cnt.water || 0) + 1;
      if (!cadHit(pc, ctr[0], ctr[1])) pc.ctr = [(x0 + x1) / 2, (y0 + y1) / 2];
      CAD.P.push(pc);
      CAD.cnt[own] = (CAD.cnt[own] || 0) + 1;
      X0 = Math.min(X0, x0); Y0 = Math.min(Y0, y0); X1 = Math.max(X1, x1); Y1 = Math.max(Y1, y1);
    }
    if (CAD.P.length) CAD.box = [X0, Y0, X1, Y1];
    CAD.note = String(D.note || ''); CAD.made = String(D.made || '');
    CAD.gen++;
  }
  const cadKey = () => (CAD.on && CAD.P.length ? 'c' + CAD.gen : '');
  // 땅 위 그림 (dcContent 안 · 세계 좌표 · px = 화면 한 화소 m): 채움 (국공유 = 진하게 · 사유 = 옅게) → 경계선 → 지번 글 (필지가 글보다 클 때만)
  function cadPaint(c, px) {
    if (!CAD.on || !CAD.P.length) return false;
    const path = (q) => { c.beginPath(); for (const r of q.R) { c.moveTo(r[0][0], r[0][1]); for (let i = 1; i < r.length; i++) c.lineTo(r[i][0], r[i][1]); c.closePath(); } };
    c.setLineDash([]); c.lineJoin = 'round';
    for (const q of CAD.P) { path(q); c.globalAlpha = CAD_A[q.o] || 0.12; c.fillStyle = CAD_COL[q.o]; c.fill('evenodd'); }
    for (const q of CAD.P) {
      path(q);
      c.globalAlpha = 0.3; c.strokeStyle = 'rgba(8, 10, 14, 0.9)'; c.lineWidth = 2.6 * px; c.stroke();
      c.globalAlpha = 0.75; c.strokeStyle = '#fbbf24'; c.lineWidth = 1.1 * px; c.stroke();
    }
    for (const q of CAD.P) {                                             // 수도용지 = 하늘색 채움 + 굵은 하늘색 테두리 (소유 색 위에 덧칠 · 경계선 위)
      if (!q.w) continue;
      path(q);
      c.globalAlpha = 0.22; c.fillStyle = CAD_WATER; c.fill('evenodd');
      c.globalAlpha = 0.9; c.strokeStyle = CAD_WATER; c.lineWidth = 2.2 * px; c.stroke();
    }
    // 글 = 화면 화소 크기로 (변환을 잠깐 풀고 그림 화소 자리에 직접 · 위아래 뒤집힘 없음)
    const m = c.getTransform(), fs = Math.max(9, 11 * px * m.a);        // m.a = 그림 화소 / m
    c.save(); c.setTransform(1, 0, 0, 1, 0, 0);
    c.font = '600 ' + fs.toFixed(1) + 'px "Malgun Gothic", sans-serif'; c.textAlign = 'center'; c.textBaseline = 'middle'; c.lineJoin = 'round';
    for (const q of CAD.P) {
      if (!q.j) continue;
      const wpx = Math.min(q.bb[2] - q.bb[0], q.bb[3] - q.bb[1]) * m.a, tw = c.measureText(q.j).width;
      if (wpx < fs * 1.6 || Math.sqrt(q.area) * m.a < tw * 0.9) continue;      // 필지가 글보다 작음 = 안 씀 (가까이 가면 보임)
      const x = m.a * q.ctr[0] + m.e, y = m.d * q.ctr[1] + m.f;
      c.globalAlpha = 0.85; c.strokeStyle = 'rgba(8, 10, 14, 0.95)'; c.lineWidth = fs * 0.28; c.strokeText(q.j, x, y);
      c.globalAlpha = 1; c.fillStyle = q.w ? '#bae6fd' : q.o === 'pri' || q.o === 'unk' ? '#f8fafc' : '#fff7d6'; c.fillText(q.j, x, y);
    }
    c.restore();
    c.globalAlpha = 1;
    return true;
  }
  // 범례 (뷰 창 왼쪽 아래 · 지적도를 켰을 때) — 소유 구분 색 · 필지 수 · 받은 날 · [다시 받기] (프로그램 안)
  function cadLegend() {
    if (!CAD.leg) {
      const el = document.createElement('div');
      el.id = 'cadLegend';
      el.style.cssText = 'position:absolute;left:12px;bottom:46px;z-index:3;min-width:150px;padding:9px 11px 8px;border-radius:10px;background:rgba(18,21,27,.9);border:1px solid #30363d;color:#c9d1d9;font-size:12px;line-height:1.75;pointer-events:auto;box-shadow:0 4px 14px rgba(0,0,0,.35)';
      (cv.parentElement || document.body).appendChild(el);
      CAD.leg = el;
    }
    const el = CAD.leg, show = CAD.on && CAD.P.length > 0;
    el.hidden = !show;
    if (!show) return;
    const sig = CAD.gen + '|' + (gdHost() ? 1 : 0);
    if (el.dataset.sig === sig) return;
    el.dataset.sig = sig;
    el.textContent = '';
    const h = document.createElement('div');
    h.style.cssText = 'display:flex;align-items:center;gap:8px;font-weight:700;color:#e6edf3;margin-bottom:2px';
    h.appendChild(document.createTextNode('지적 · 소유 구분'));
    const hst = HOST();
    if (hst && typeof hst.cad_fetch === 'function') {
      const b = document.createElement('button');
      b.type = 'button'; b.id = 'cadRe'; b.textContent = '다시 받기'; b.title = '지적 · 소유 구분 다시 받기 (VWorld)';
      b.style.cssText = 'margin-left:auto;height:20px;padding:0 7px;font-size:11px;border-radius:5px;border:1px solid #3b4250;background:#262b33;color:#cfd6df;cursor:pointer';
      b.addEventListener('click', () => cadFetch(true));
      h.appendChild(b);
    }
    el.appendChild(h);
    CAD_OWN.forEach(([k, name, col]) => {
      const n = CAD.cnt[k] || 0;
      if (!n && k !== 'nat' && k !== 'pub' && k !== 'pri') return;       // 국유 · 공유 · 사유는 0 이어도 보임 (국공유지가 없다는 것도 정보)
      const row = document.createElement('div'), sw = document.createElement('i'), t = document.createElement('span'), cn = document.createElement('b');
      row.style.cssText = 'display:flex;align-items:center;gap:7px'; row.dataset.own = k;
      sw.style.cssText = 'flex:none;width:14px;height:11px;border-radius:2px;border:1.5px solid #fbbf24;background:' + col + '88';
      t.textContent = name; cn.textContent = n + '필지'; cn.style.cssText = 'margin-left:auto;padding-left:10px;font-weight:600;color:#8b949e';
      row.append(sw, t, cn); el.appendChild(row);
    });
    if (CAD.cnt.water) {                                                 // 수도용지 줄 (있을 때만 · 소유 구분과 따로 = 지목)
      const row = document.createElement('div'), sw = document.createElement('i'), t = document.createElement('span'), cn = document.createElement('b');
      row.style.cssText = 'display:flex;align-items:center;gap:7px'; row.dataset.own = 'water';
      sw.style.cssText = 'flex:none;width:14px;height:11px;border-radius:2px;border:2px solid ' + CAD_WATER + ';background:' + CAD_WATER + '66';
      t.textContent = '수도용지 (지목 수)'; cn.textContent = CAD.cnt.water + '필지'; cn.style.cssText = 'margin-left:auto;padding-left:10px;font-weight:600;color:#8b949e';
      row.append(sw, t, cn); el.appendChild(row);
    }
    const f = document.createElement('div');
    f.style.cssText = 'margin-top:3px;color:#6e7681;font-size:11px;line-height:1.4';
    f.textContent = 'VWorld' + (CAD.made ? ' · ' + CAD.made.slice(0, 10) : '') + (CAD.note ? ' · ' + CAD.note : '');
    el.appendChild(f);
  }
  function cadShow(on) {
    CAD.on = !!on && CAD.P.length > 0;
    setOn($('bCad'), CAD.on);
    try { sessionStorage.setItem('rv_map3d:cad', CAD.on ? '1' : '0'); } catch (e) { /* 저장소 못 씀 */ }
    cadLegend(); redraw();
  }
  // 받기 (프로그램 안): cad_fetch → data/cadastral.js 다시 읽기 → 켬 · 웹 = 올릴 때 들어 있던 자료만
  function cadFetch(again) {
    const h = HOST();
    if (CAD.busy) return Promise.resolve(false);
    if (!h || typeof h.cad_fetch !== 'function') { toast(CAD.P.length ? '' : '지적 자료 없음 · 프로그램에서 받기'); return Promise.resolve(false); }
    CAD.busy = true; $('bCad').disabled = true; toast(again ? '지적 다시 받는 중' : '지적 받는 중');
    return Promise.resolve().then(() => h.cad_fetch()).then((r) => {
      if (!r || r.ok === false) { toast((r && r.msg) || '지적 받기 실패'); return false; }
      return loadScript('data/cadastral.js', 'RV_CAD').then((D) => {
        cadSet(D);
        if (!CAD.P.length) { toast('이 범위에 필지 없음'); cadShow(false); return false; }
        const pub = (CAD.cnt.nat || 0) + (CAD.cnt.pub || 0);
        toast('지적 ' + CAD.P.length + '필지 · 국공유 ' + pub + (r.note ? ' · ' + r.note : ''));
        cadShow(true);
        return true;
      });
    }).catch((e) => { toast('지적 받기 실패 · ' + errText(e).slice(0, 80)); return false; }).then((v) => { CAD.busy = false; $('bCad').disabled = false; return v; });
  }

  // ---- 편입용지 · 점용 목록 (검토 탭 · 엑셀): 화면에 그려진 영역 ↔ 필지 경계 겹침 넓이 (격자로 셈 · 칸 0.1 m ~)
  //   관로 = 영구점용 (관 바깥지름 띠) · 임시점용 (터파기 띠 + 추진 수직구) / 부지 = 부지정지 (평탄면 + 사면) · 도로 (포장 + 보도 + 사면)
  function landCalc() {
    const memoK = [CAD.gen, pipeGen, GD.gen, GD.show, S.cover, TR.n, TR.margin, TX, TY, lines.length, VC.list.length ? vcVer() : ''].join('|');   // + 밸브실 굴착 윗변
    if (CAD.land && CAD.land.k === memoK) return CAD.land.r;             // 같은 상태 = 기억값 (칸을 열 때마다 다시 세지 않게 · 1214 검토)
    const sets = { perm: [], temp: [], site: [], road: [] };            // 종류마다 다각형들 (세계 좌표 · [점들, 상자])
    const add = (k, pg) => { let a = Infinity, b = Infinity, c2 = -Infinity, d = -Infinity; for (const p of pg) { a = Math.min(a, p[0]); b = Math.min(b, p[1]); c2 = Math.max(c2, p[0]); d = Math.max(d, p[1]); } if (Number.isFinite(a + b + c2 + d)) sets[k].push({ p: pg, b: [a, b, c2, d] }); };
    for (const L of lines) { const pg = bandPoly(L.pts, L.bi, Math.max(L.dia / 2, 0.05)); if (pg) add('perm', pg); }
    for (const pg of aiZonePolys()) add('temp', pg.map((p) => [p[0] - ORG[0], p[1] - ORG[1]]));
    if (GD.show) for (const s of GD.sites) { let r; try { r = gdRes(s); } catch (e) { continue; } for (const t of r.T) add(s.kind === 'road' ? 'road' : 'site', [t.p[0], t.p[1], t.p[2]]); }
    let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity, occ = 0;
    Object.keys(sets).forEach((k) => sets[k].forEach((q) => { x0 = Math.min(x0, q.b[0]); y0 = Math.min(y0, q.b[1]); x1 = Math.max(x1, q.b[2]); y1 = Math.max(y1, q.b[3]); occ += (q.b[2] - q.b[0]) * (q.b[3] - q.b[1]); }));
    const empty = { rows: [], cell: 0 };
    if (!(x1 > x0)) { CAD.land = { k: memoK, r: empty }; return empty; }
    // 칸 = 0.1 m (걸린 넓이가 아주 크면 0.2 · 0.4 m) · 긴 관로도 칸이 커지지 않게 100 m 조각 (1024 칸) 으로 나눠 그림 (빈 조각은 건너뜀)
    const cell = occ > 4e6 ? 0.4 : occ > 1e6 ? 0.2 : 0.1, TS = 1024, span = TS * cell, a2 = cell * cell;
    const cn = document.createElement('canvas'); cn.width = TS; cn.height = TS;
    const c = cn.getContext('2d', { willReadFrequently: true });
    // 필지 찾기: 20 m 칸에 필지 번호 (상자 기준) → 칸 가운데 점이 든 필지
    const B = 20, bx = Math.ceil((x1 - x0) / B) + 1, by = Math.ceil((y1 - y0) / B) + 1, bins = new Map();
    CAD.P.forEach((q, i) => {
      const i0 = Math.max(0, Math.floor((q.bb[0] - x0) / B)), i1 = Math.min(bx - 1, Math.floor((q.bb[2] - x0) / B)), j0 = Math.max(0, Math.floor((q.bb[1] - y0) / B)), j1 = Math.min(by - 1, Math.floor((q.bb[3] - y0) / B));
      for (let j = j0; j <= j1; j++) for (let k = i0; k <= i1; k++) { const id = j * bx + k; let L2 = bins.get(id); if (!L2) bins.set(id, L2 = []); L2.push(i); }
    });
    const acc = CAD.P.map(() => ({ perm: 0, temp: 0, site: 0, road: 0 })), out = { perm: 0, temp: 0, site: 0, road: 0 };
    let last = -1;
    const mask = (k, tx, ty, list) => {                                  // 조각 하나에 종류 k 를 칠해 알파 배열로 (없으면 null)
      if (!list.length) return null;
      c.setTransform(1, 0, 0, 1, 0, 0); c.clearRect(0, 0, TS, TS);
      c.setTransform(1 / cell, 0, 0, -1 / cell, -tx / cell, (ty + span) / cell);
      c.fillStyle = '#fff'; c.strokeStyle = '#fff'; c.lineWidth = cell * 0.6; c.lineJoin = 'round';
      const seam = k === 'site' || k === 'road';                         // 세모 그물 = 이웃 세모 사이 틈을 가는 테두리로 메움 · 관 띠 · 터파기 띠는 테두리 없이 (넓이가 부풀지 않게)
      for (const q of list) { const pg = q.p; c.beginPath(); c.moveTo(pg[0][0], pg[0][1]); for (let i = 1; i < pg.length; i++) c.lineTo(pg[i][0], pg[i][1]); c.closePath(); c.fill(); if (seam) c.stroke(); }
      return c.getImageData(0, 0, TS, TS).data;
    };
    for (let ty = y0; ty < y1; ty += span) for (let tx = x0; tx < x1; tx += span) {
      const inT = (q) => q.b[2] >= tx && q.b[0] <= tx + span && q.b[3] >= ty && q.b[1] <= ty + span;
      const L = { perm: sets.perm.filter(inT), temp: sets.temp.filter(inT), site: sets.site.filter(inT), road: sets.road.filter(inT) };
      if (!L.perm.length && !L.temp.length && !L.site.length && !L.road.length) continue;
      const M = { perm: mask('perm', tx, ty, L.perm), temp: mask('temp', tx, ty, L.temp), site: mask('site', tx, ty, L.site), road: mask('road', tx, ty, L.road) };
      for (let j = 0; j < TS; j++) {
        const y = ty + span - (j + 0.5) * cell;
        if (y < y0 || y > y1) continue;
        const bj = Math.floor((y - y0) / B);
        for (let i = 0; i < TS; i++) {
          const o = (j * TS + i) * 4 + 3;
          const pm = M.perm ? M.perm[o] / 255 : 0, tm = M.temp ? M.temp[o] / 255 : 0, rd = M.road && M.road[o] >= 128 ? 1 : 0, st = M.site && M.site[o] >= 128 ? 1 : 0;
          if (pm + tm + rd + st <= 0) continue;
          // 겹친 곳은 한쪽에만: 임시점용 = 터파기 − 관 띠 · 부지 = 도로와 겹친 곳 뺌 (관 띠 · 터파기 띠는 가장자리 화소의 덮인 비율까지 셈)
          const vP = pm, vT = Math.max(0, tm - pm), vR = rd, vS = rd ? 0 : st;
          const x = tx + (i + 0.5) * cell;
          let hit = -1;
          if (last >= 0 && cadHit(CAD.P[last], x, y)) hit = last;        // 바로 앞 칸과 같은 필지인 때가 대부분
          else { const L2 = bins.get(bj * bx + Math.floor((x - x0) / B)); if (L2) for (const pi of L2) { const q = CAD.P[pi]; if (x >= q.bb[0] && x <= q.bb[2] && y >= q.bb[1] && y <= q.bb[3] && cadHit(q, x, y)) { hit = pi; break; } } }
          const to = hit >= 0 ? acc[hit] : out;
          if (hit >= 0) last = hit;
          to.perm += vP * a2; to.temp += vT * a2; to.road += vR * a2; to.site += vS * a2;
        }
      }
    }
    const rows = [];
    CAD.P.forEach((q, i) => { const a = acc[i]; if (a.perm + a.temp + a.site + a.road < 0.05) return;
      rows.push({ jibun: q.j, own: q.o, code: q.c, area: round(q.area, 2), perm: round(a.perm, 2), temp: round(a.temp, 2), site: round(a.site, 2), road: round(a.road, 2) }); });
    rows.sort((a, b) => a.jibun.localeCompare(b.jibun, 'ko', { numeric: true }));
    if (out.perm + out.temp + out.site + out.road >= 0.05) rows.push({ jibun: '(지적 밖)', own: 'unk', code: '', area: 0, perm: round(out.perm, 2), temp: round(out.temp, 2), site: round(out.site, 2), road: round(out.road, 2), memo: '받은 지적 범위 밖' });
    const res = { rows: rows, cell: cell };
    CAD.land = { k: memoK, r: res };
    return res;
  }
  function landSum() {
    const el = $('landSum');
    if (!el) return;
    if (!CAD.P.length) { el.textContent = '지적 자료 없음 → 내보내기 때 받음'; return; }
    const R = landCalc().rows, pub = R.filter((r) => r.own === 'nat' || r.own === 'pub' || r.own === 'mix').length;
    const sum = (k) => R.reduce((a, r) => a + (r[k] || 0), 0);
    el.textContent = R.length ? '걸린 필지 ' + R.length + ' (국공유 ' + pub + ') · 임시점용 ' + qFmt0(sum('temp')) + ' · 영구점용 ' + qFmt0(sum('perm')) + ' · 부지 ' + qFmt0(sum('site')) + ' · 도로 ' + qFmt0(sum('road')) + ' m²'
      : '걸린 필지 없음 (관로 · 부지 · 도로 없음)';
  }
  function landExport() {
    const go = () => {
      const r = landCalc();
      if (!r.rows.length) { toast('걸린 필지 없음 · 관로 · 부지 · 도로 먼저'); return null; }
      return call('export_land_xlsx', { title: String(P.title || document.title || ''), crs: P.crs || 'EPSG:5186', made: new Date().toLocaleString('sv').slice(0, 16),
        note: '면적 = 화면 영역과 필지 경계의 겹침 (칸 ' + round(r.cell, 2) + ' m 격자 · 개략) · 임시점용 = 터파기 띠에서 관 띠 (영구점용) 를 뺀 넓이 · 부지정지 = 도로와 겹친 곳 뺌' + (GD.show ? '' : ' · 부지정지 숨김 상태 = 부지 · 도로 빠짐'), rows: r.rows }).then((q) => {
        if (!q) return;
        if (q.ok === false) { toast(q.msg || '엑셀 저장 실패'); return; }
        toast('엑셀 저장 · 필지 ' + r.rows.length + '개');
        landSum();
      });
    };
    if (CAD.P.length) return go();
    return cadFetch(false).then((ok) => (ok ? go() : null));
  }

  // ---- 목록 · 설정 · 저장
  function gdName() { const used = new Set(GD.sites.map((s) => s.name)); let n = 1; while (used.has('부지 ' + n)) n++; return '부지 ' + n; }
  function gdChanged() { hxNote('gd'); GD.gen++; GD.sig = ''; gdSaveSoon(); redraw(); }
  function gdAdd(q, quiet) {
    const s = gdClean(Object.assign({}, q, { name: (q && q.name) || gdName() }), GD.sites.length);
    if (!s) return null;
    if (!isNum(q.el)) s.el = gdMean(s.pts);
    s.id = GD.nid++; s.pv = s.id;
    GD.sites.push(s);
    GD.sel = GD.sites.length - 1;
    gdChanged();
    if (!quiet && !catIs('grade')) catSet('grade', true);
    return s;
  }
  function gdFromMs() {                                                  // 그리던 다각형 닫기 → 새 부지
    if (crCross(MS.pts)) { toast('경계선이 서로 엇갈림 · 다시 찍기'); return; }
    if (!gdCan()) { toast('보기 전용'); msClear(); return; }
    const s = gdAdd({ pts: MS.pts.map((p) => [p[0] + ORG[0], p[1] + ORG[1]]) });
    if (!s) { toast('너무 작음 · 1 m² 이상'); return; }
    msClear();
    toast(s.name + ' · EL ' + s.el.toFixed(2) + ' m');
  }
  function gdSetVal(k, v) {
    const s = GD.sites[GD.sel];
    if (!s || !gdCan() || !GD_LIM[k] || !Number.isFinite(v)) return;
    v = round(clamp(v, GD_LIM[k][0], GD_LIM[k][1]), 3);
    if (s[k] === v) return;
    s[k] = v; s.v++;
    gdChanged();
  }
  function gdGo(s) {
    if (!s) return;
    const b = gdBox(gdW(s));
    V.tgt = [(b[0] + b[2]) / 2, (b[1] + b[3]) / 2, s.el - H0];
    V.d = clamp(Math.max(b[2] - b[0], b[3] - b[1]) * 2.2, 30, 1500);
    redraw();
  }
  const gdShowOn = () => { if (!GD.show) $('gdShow').click(); };         // 불러오거나 새로 만들면 [보이기] 를 켬
  function gdFit(n) {                                                    // 방금 넣은 n 개 모두 보이게
    const L = GD.sites.slice(-n).map((s) => { const b = gdBox(gdW(s)); return { e0: b[0] - TX, n0: b[1] - TY, e1: b[2] - TX, n1: b[3] - TY }; });
    if (L.length) goFit(boxOf(L));
  }
  function gdPick(i, go) {
    if (!GD.sites[i]) return;
    GD.sel = i; GD.sig = ''; GD.rsel = -1;
    catOpen('grade');
    if (go) gdGo(GD.sites[i]); else redraw();
  }
  function gdUnpick() {                                                  // Esc = 고른 도로 · 부지 풀기 (JACK 1216) · 고른 점이 있으면 점 먼저 (gdKeyDn) · 다음 Esc 에 여기
    if (GD.sel < 0 || !GD.sites[GD.sel]) return false;
    GD.sel = -1; GD.rsel = -1; GD.sig = ''; redraw();
    return true;
  }
  function gdDel(s) {
    // × = 바로 지움 (JACK 1215 «x 누르면 바로 지워지게 · 뷰 창에서 또 지우기 누르지 않게» · 예전 = 알림의 [지우기] 를 한 번 더 눌러야 했음)
    const i = GD.sites.indexOf(s);
    if (i < 0) return;
    GD.sites.splice(i, 1); GD.rsel = -1;
    GD.memo.delete(s.id); GD.mh.delete(s.id);
    if (GD.sel >= GD.sites.length || GD.sel === i) GD.sel = GD.sites.length ? Math.min(i, GD.sites.length - 1) : -1;
    else if (GD.sel > i) GD.sel--;
    gdChanged();
    toast('«' + s.name + '» 지움', () => { if (GD.sites.some((q) => q.id === s.id)) return; GD.sites.splice(Math.min(i, GD.sites.length), 0, s); s.v++; GD.sel = GD.sites.indexOf(s); gdChanged(); }, '되돌리기');
  }
  // 누르기 (관 · 땅 아님이 아닐 때): 부지 안 → 그 부지 고름
  function gdTap(x, y) {
    if (!GD.show || !GD.sites.length) return false;
    const hh = pickAt(x, y), w = hh ? hh.p : rayZ(x, y, V.tgt[2]);
    if (!w) return false;
    for (let i = GD.sites.length - 1; i >= 0; i--) {
      const s = GD.sites[i];
      if (s.kind === 'road' ? gdRoadHit(s, w[0], w[1]) : gdIn(s.pts, w[0] + ORG[0], w[1] + ORG[1])) { gdPick(i, false); return true; }
    }
    return false;
  }
  // 숫자 줄 하나 (JACK 1214 «값마다 눌러 올리고 내리기 · 단위 때문에 칸이 들쑥날쑥 → 줄 맞춤»): 이름 | − | 값 | + | 단위 (터파기 설정 창과 같은 꼴)
  //   − + = 한 걸음 · 누르고 있으면 계속 (0.4 초 뒤부터 0.1 초마다) · cur() = 지금 값 (다듬어진 값으로 칸을 되씀)
  function gdNumRow(box, id, name, step, unit, title, val, on, lim, host, cur, ids) {
    const nm = document.createElement('span'); nm.className = 'gdNm'; nm.textContent = name; nm.title = title || name;
    const inp = document.createElement('input');
    inp.type = 'number'; inp.step = String(step); inp.id = id; inp.inputMode = 'decimal'; inp.disabled = !host; inp.title = title || name; inp.setAttribute('aria-label', name);
    if (lim) { inp.min = String(lim[0]); inp.max = String(lim[1]); }
    inp.value = val == null ? '' : String(round(val, 3));
    inp.addEventListener('input', () => { if (isNum(inp.value)) on(Number(inp.value)); });
    inp.addEventListener('change', () => { const v = cur ? cur() : null; if (v != null) inp.value = String(round(v, 3)); });
    const mk = (dz, ch, tt, bid) => {
      const sb = document.createElement('button');
      sb.type = 'button'; sb.className = 'cb'; sb.textContent = ch; sb.title = name + ' ' + tt + ' (누르고 있으면 계속)'; sb.disabled = !host;
      if (bid) sb.id = bid;
      let t0 = 0, t1 = 0;
      const one = () => {
        const c = cur ? cur() : (isNum(inp.value) ? Number(inp.value) : null);
        if (c == null) return;
        on(round(Number(c) + dz, 3));
        const v = cur ? cur() : null;
        if (v != null) inp.value = String(round(v, 3));
      };
      const stop = () => { clearTimeout(t0); clearInterval(t1); t0 = t1 = 0; };
      sb.addEventListener('pointerdown', (e) => { e.preventDefault(); if (sb.disabled) return; stop(); one(); t0 = setTimeout(() => { t1 = setInterval(one, 100); }, 400); });
      ['pointerup', 'pointerleave', 'pointercancel', 'blur'].forEach((ev) => sb.addEventListener(ev, stop));
      sb.addEventListener('click', (e) => e.preventDefault());
      return sb;
    };
    const un = document.createElement('span'); un.className = 'gdUn'; un.textContent = unit || '';
    box.append(nm, mk(-step, '−', '내리기', ids && ids.dn), inp, mk(step, '+', '올리기', ids && ids.up), un);
    return inp;
  }
  function gdSetUI() {
    const box = $('gdSet'), s = GD.sites[GD.sel], host = gdCan();
    if (!s) { box.hidden = true; GD.setK = ''; return; }
    box.hidden = false;
    const rd = s.kind === 'road', sk = s.id + ':' + host + (rd ? ':r' + s.pf + s.pts.length + (s.wk > 0 ? 'w' : '') : '');
    if (GD.setK !== sk) {
      GD.setK = sk;
      box.textContent = '';
      Object.keys(GD_IN).forEach((k) => { delete GD_IN[k]; });
      if (rd) gdRoadSetUI(box, s, host);
      else GD_F.forEach(([k, name, step, unit, title]) => {
        const inp = gdNumRow(box, 'gd_' + k, name, step, unit, title, s[k], (v) => gdSetVal(k, v), GD_LIM[k], host, () => { const c = GD.sites[GD.sel]; return c ? c[k] : null; },
          k === 'el' ? { dn: 'gdDn', up: 'gdUp' } : null);
        GD_IN[k] = inp;
        if (k === 'el' && host) {                                         // [땅 평균] = 다각형 안 땅 높이 평균으로
          const b = document.createElement('button');
          b.type = 'button'; b.className = 'pb2 gdWide'; b.id = 'gdMean'; b.textContent = '땅 평균'; b.title = '다각형 안 땅 높이 평균으로';
          b.addEventListener('click', (e) => { e.preventDefault(); const c = GD.sites[GD.sel]; if (c) { gdSetVal('el', gdMean(c.pts)); inp.value = String(round(c.el, 3)); } });
          box.appendChild(b);
        }
      });
    }
    if (rd) { gdRoadWarnUI(s); if (GD_IN.rt && GD_IN.rt.value !== s.rt) GD_IN.rt.value = s.rt; }
    Object.keys(GD_IN).forEach((k) => { const inp = GD_IN[k]; if (k === 'rt' || k === 'pf' || k === 'wkOn' || document.activeElement === inp) return; const v = s[k]; inp.value = v == null ? '' : String(round(v, 3)); });
  }
  function gdUI() {
    const tg = $('gdTag'), tt = GD.sites.length ? String(GD.sites.length) : '';
    if (tg.textContent !== tt) tg.textContent = tt;
    if (GD.sel >= GD.sites.length) GD.sel = GD.sites.length - 1;
    if (!catIs('grade')) return;                                         // 접힌 동안은 목록을 안 그림 (셈은 그릴 때)
    const host = gdCan(), sig = GD.gen + '|' + GD.sel + '|' + host + '|' + GD.show + '|' + (DEM ? 'd' : HM.ver);
    if (sig === GD.sig) return;
    GD.sig = sig;
    $('gdNone').hidden = GD.sites.length > 0;
    setOn($('gdShow'), GD.show);
    const box = $('gdList');
    box.textContent = '';
    GD.sites.forEach((s, i) => {
      const r = gdRes(s), row = document.createElement('div');
      row.className = 'gdRow' + (i === GD.sel ? ' sel' : '');
      row.dataset.i = String(i);
      const go = document.createElement('button'), b = document.createElement('b'), sp = document.createElement('span');
      go.type = 'button'; go.className = 'gdGo';
      const rd = s.kind === 'road', wn = rd && r.road && r.road.ok ? r.road.warns.length : 0;
      b.textContent = rd ? s.name + ' · ' + (RD ? RD.TYPES[s.rt].short : '도로') + (r.bad ? ' · ' + r.bad : wn ? ' · ⚠ ' + wn : '') : s.name + ' · EL ' + s.el.toFixed(2) + ' m';
      sp.textContent = (rd ? qFmt0(r.len) + ' m' : fA(r.pad)) + ' · 절토 ' + qFmt0(r.cut) + ' · 성토 ' + qFmt0(r.fill) + ' m³';
      go.title = b.textContent + ' · ' + sp.textContent + ' · 정지 면적 ' + fA(r.area) + ' · 고르기 · 그쪽 보기';
      go.append(b, sp);
      go.addEventListener('click', () => gdPick(i, true));
      row.appendChild(go);
      if (host) {
        const del = document.createElement('button');
        del.type = 'button'; del.className = 'shDel'; del.title = '지우기'; del.setAttribute('aria-label', '부지 지우기'); del.textContent = '×';
        del.addEventListener('click', () => gdDel(s));
        row.appendChild(del);
      }
      box.appendChild(row);
    });
    gdSetUI();
  }
  const gdText = () => 'window.RV_GRADE = ' + JSON.stringify({ version: 1, crs: P.crs || 'EPSG:5186',
    sites: GD.sites.filter((s) => s.kind !== 'road').map((s) => ({ name: s.name, el: round(s.el, 3), cs: s.cs, fs: s.fs, bh: s.bh, bw: s.bw, pts: s.pts, shp: s.shp ? 1 : undefined })),
    // 도로 = 따로 (roads) — 옛 보기 화면이 다각형 부지로 잘못 읽지 않게 · 못 읽은 도로 (road.js 없음) 는 그대로 다시 적음
    roads: GD.sites.filter((s) => s.kind === 'road').map((s) => ({ kind: 'road', name: s.name, rt: s.rt, lanes: s.lanes, lw: s.lw, sh: s.sh, cr: s.cr, cs: s.cs, fs: s.fs, bh: s.bh, bw: s.bw,
      rad: s.rad, mg: s.mg, pf: s.pf, z0: s.z0, z1: s.z1, zs: s.zs, wk: s.wk || 0, pts: s.pts, shp: s.shp ? 1 : undefined })).concat(GD.keep) }) + ';\n';
  function gdSaveSoon() { if (!gdHost()) return; clearTimeout(GD.saveT); GD.saveT = setTimeout(gdFlush, 800); }
  function gdFlush() {
    if (!GD.saveT) return Promise.resolve(null);
    clearTimeout(GD.saveT); GD.saveT = 0;
    return hostCall('save_grade', gdText()).then((r) => {
      if (!r || r.ok === false) toast('부지정지 저장 안 됨' + (r && r.msg ? ' · ' + r.msg : ''));
      return r;
    }, (e) => { toast('부지정지 저장 안 됨 · ' + errText(e).slice(0, 80)); return null; });
  }
  (function gdLoad(D) {                                                  // data/grade.js (없어도 됨)
    (D && Array.isArray(D.sites) ? D.sites : []).forEach((q, i) => { const s = gdClean(q, i); if (s) { if (q && q.shp) s.shp = 1; s.id = GD.nid++; s.pv = s.id; GD.sites.push(s); } });
    (D && Array.isArray(D.roads) ? D.roads : []).forEach((q, i) => { const s = gdRoadClean(Object.assign({}, q, { kind: 'road' }), i); if (s) { if (q && q.shp) s.shp = 1; s.id = GD.nid++; s.pv = s.id; GD.sites.push(s); } else if (q && typeof q === 'object') GD.keep.push(q); });
    GD.sel = GD.sites.length ? 0 : -1;
  })(window.RV_GRADE);
  CAT.grade.hook = () => { GD.sig = ''; GD.setK = ''; gdUI(); };
  $('gdShow').addEventListener('click', () => { GD.show = !GD.show; setOn($('gdShow'), GD.show); GD.sig = ''; redraw(); });
  $('gdQty').addEventListener('click', () => (QT.on && QT.view === 'grade' ? qShow(false) : qShow(true, 'grade')));
  // 도로 단추: 셈 모듈 (road.js) 이 있고 그릴 수 있는 기기일 때만 · SHP = 프로그램 안 (선 SHP → 도로마다 기본 종류)
  $('gdRoad').hidden = !RD || !gdCan();
  if (!RD) $('gdRoadShp').hidden = true;
  $('gdRoadShp').addEventListener('click', () => call('road_shp').then((r) => {
    if (!r) return;
    if (r.ok === false) { toast(r.msg || 'SHP 못 읽음'); return; }
    let n = 0;
    (Array.isArray(r.lines) ? r.lines : []).forEach((q) => { const st = gdRoadAdd(q, true); if (st) { st.shp = 1; n++; } });
    if (n) { catOpen('grade'); gdShowOn(); gdRes(GD.sites[GD.sel]); gdFit(n); }   // gdRes 먼저 = 계획고 평균 (그쪽 보기 높이)
    toast((n ? '도로 ' + n + '개' : '넣을 선 없음') + (r.note ? ' · ' + r.note : ''));
  }));
  $('gdShp').addEventListener('click', () => call('grade_shp').then((r) => {
    if (!r) return;
    if (r.ok === false) { toast(r.msg || 'SHP 못 읽음'); return; }
    let n = 0;
    (Array.isArray(r.polys) ? r.polys : []).forEach((q) => { const st = gdAdd(q, true); if (st) { st.shp = 1; n++; } });
    if (n) { if (!catIs('grade')) catSet('grade', true); gdShowOn(); gdFit(n); }
    toast((n ? '부지 ' + n + '곳' : '넣을 다각형 없음') + (r.note ? ' · ' + r.note : ''));
  }));
  const homeGd = beforeHome;
  beforeHome = () => Promise.all([homeGd(), gdFlush()]);
  window.addEventListener('pagehide', () => { if (GD.saveT) gdFlush(); });

  // ---------------------------------------------------------------- 수량 · 지장물 간섭 (360 과 같은 셈 · 보기만)
  // 수량 카테고리 = 갈래 단추 (전체 · 관로 · 토공 · 포장 · 점용 · 가시설) → 아래 표 (그 갈래 줄만 · 이 관 / 전체) · 같은 단추 다시 = 닫기
  // 간섭 카테고리 = 이격 + 지장물 종류 단추 (전체 · 가스 …· 간섭 있는 종류만) → 아래 목록 (누르면 그쪽 보기)
  const QT = { on: false, view: 'all', memo: new WeakMap(), row: {}, rowEl: {}, txt: new Map() };
  const CF_KEY = 'rv_gap:' + KEY0, CF_CELL = 10, CF_STEP = 0.5;
  const CF = { gap: 0.3, list: [], of: null, key: '', t: 0, ver: 0, memo: new WeakMap(), grid: null, gridOf: -1 };
  if (isNum(lsGet(CF_KEY))) CF.gap = clamp(Number(lsGet(CF_KEY)), 0, 5);
  const Q_ROWS = [['len', '연장', 'm'], ['cut', '터파기', 'm³'], ['pav', '포장 깨기', 'm²'], ['sand', '모래 기초', 'm³'], ['fill', '되메우기', 'm³'],
    ['tmp', '임시점용', 'm²'], ['perm', '영구점용', 'm²']].concat(SHORE_T.map((t) => ['sh_' + t, { panel: '간이흙막이', hpile: '토류벽', sheet: '시트파일' }[t], 'm']));
  const RV_Q = RV ? RV.QROWS.map(([k, n, u]) => ['rv_' + k, n, u]) : [];          // 하천 추진 · 횡단 (river.js qty)
  const RV_QINT = new Set(['rv_shaft', 'rv_hp', 'rv_ssp', 'rv_bag']);              // 개수 = 소수 없이
  Q_ROWS.push(...RV_Q);
  Q_ROWS.push(...BD_Q);                                                            // AI 부대공 (임시점용 테두리 안 · 아님 뺌)
  Q_ROWS.push(...GD_Q);                                                            // 부지정지 (부지마다 · 관로와 따로 · «이 관» 칸 = 고른 부지)
  Q_ROWS.push(...VC_Q); RV_QINT.add('vc_n');                                       // 신설관 밸브실 (그 관 줄에 더함 · 개소 = 소수 없이)
  const Q_KIND = { all: ['수량', null], pipe: ['관로', ['len', 'vc_n', 'vc_conc']], earth: ['토공', ['cut', 'sand', 'fill', 'vc_cut', 'vc_fill', 'vc_lc']], pave: ['포장', ['pav']], occ: ['점용', ['tmp', 'perm']],
    shore: ['가시설', SHORE_T.map((t) => 'sh_' + t).concat(['vc_sh'])], river: ['하천', RV_Q.map((r) => r[0])], budae: ['부대공', BD_Q.map((r) => r[0])], grade: ['정지', GD_Q.map((r) => r[0])] };
  function secQ(D, g, zc, n, wo) {
    const zs = Math.min(zc - D / 2, g - 0.01), zb = zs - TR.bed, wb = wo > 0 ? wo : D / 2 + TR.margin, zt = g - TR.tp;   // wo = 가시설 폭 고친 구간 반폭
    const wv = wb + n * Math.max(0, zt - zb);
    return [2 * wv * (g - Math.max(zt, zb)) + (wb + wv) * Math.max(0, zt - zb), wv];
  }
  // 터파기 겹침 (JACK 1127 분기 · 가까운 관): 관마다 셈 (lineQty) 은 다른 관 터파기와 겹친 곳을 두 번 셈 → 겹친 부피 · 지표 면적을 뺌
  //   두 조각 이상 닿는 2 m 칸만 0.1 m 기둥: 조각마다 [터파기 바닥 (모래 기초 아래) ~ 땅] → 합 − 합집합 = 두 번 센 부피 · 닿은 조각 수 − 1 = 두 번 센 면적
  //   뺄 값은 그 기둥 주인 (관경 큰 · 같으면 긴 조각) 말고 나머지 관에 (분기 = 가지 관 쪽) · 같은 조각 안 꺾임은 관 따라 셈이 맞으므로 안 봄
  const OV = { of: null, m: new Map(), gen: 0 };
  function trOver() {
    const sec = trSecGet();
    if (OV.of === sec) return OV.m;
    OV.of = sec; OV.m = new Map(); OV.gen++;
    const C2 = 2, H = 0.1, NS = Math.round(C2 / H), cells = new Map();
    for (const T of sec) {
      for (let j = 0; j + 1 < T.m; j++) {
        const ax = T.E[j], ay = T.N[j], bx = T.E[j + 1], by = T.N[j + 1];
        if (Math.abs(bx - ax) + Math.abs(by - ay) < 1e-9) continue;
        const r = Math.max(T.WV[j], T.WV[j + 1]) + C2 * 0.7072;
        for (let iy = Math.floor((Math.min(ay, by) - r) / C2); iy <= Math.floor((Math.max(ay, by) + r) / C2); iy++) {
          for (let ix = Math.floor((Math.min(ax, bx) - r) / C2); ix <= Math.floor((Math.max(ax, bx) + r) / C2); ix++) {
            if (distPtSeg((ix + 0.5) * C2, (iy + 0.5) * C2, ax, ay, bx, by) > r) continue;
            const k = ix + ',' + iy, a = cells.get(k);
            if (a) a.push([T, j]); else cells.set(k, [[T, j]]);
          }
        }
      }
    }
    const add = (src, v, s) => { const o = OV.m.get(src) || [0, 0]; o[0] += v; o[1] += s; OV.m.set(src, o); };
    for (const [k, a] of cells) {
      const ps = [...new Set(a.map((q) => q[0]))];
      if (ps.length < 2) continue;
      const [cx, cy] = k.split(',').map(Number), sl = a.map((q) => ps.indexOf(q[0])), np = ps.length;
      const bb = ps.map(() => [Infinity, Infinity, -Infinity, -Infinity]);   // 조각마다 이 칸 안 지표 상자 (두 상자 이상 겹친 기둥만 셈)
      a.forEach(([T, j], i) => {
        const r = Math.max(T.WV[j], T.WV[j + 1]), b = bb[sl[i]];
        b[0] = Math.min(b[0], T.E[j] - r, T.E[j + 1] - r); b[2] = Math.max(b[2], T.E[j] + r, T.E[j + 1] + r);
        b[1] = Math.min(b[1], T.N[j] - r, T.N[j + 1] - r); b[3] = Math.max(b[3], T.N[j] + r, T.N[j + 1] + r);
      });
      const LO = new Float64Array(np), HI = new Float64Array(np), SRC = new Array(np), ix = [];
      for (let u = 0; u < NS; u++) {
        for (let v = 0; v < NS; v++) {
          const x = (cx * NS + u + 0.5) * H, y = (cy * NS + v + 0.5) * H;
          let nb = 0;
          for (const b of bb) if (x > b[0] && x < b[2] && y > b[1] && y < b[3]) nb++;
          if (nb < 2) continue;
          LO.fill(Infinity); HI.fill(-Infinity);
          for (let i = 0; i < a.length; i++) {
            const [T, j] = a[i], ax = T.E[j], ay = T.N[j], dx = T.E[j + 1] - ax, dy = T.N[j + 1] - ay, l = Math.hypot(dx, dy), t = ((x - ax) * dx + (y - ay) * dy) / (l * l);
            if ((j === 0 && t < T.ex[0] / l) || (j + 2 === T.m && t > 1 - T.ex[1] / l)) continue;   // 조각 끝 = 반듯이 (그림만 더 판 끝은 뺌)
            const tc = clamp(t, 0, 1), d = Math.hypot(x - ax - dx * tc, y - ay - dy * tc), at = (A) => A[j] + (A[j + 1] - A[j]) * tc;
            if (d >= at(T.WV)) continue;
            const g = at(T.G), zb = at(T.ZS) - TR.bed, wb = at(T.WB), n = T.ST[j + 1] ? 0 : TR.n;
            const lo = d > wb && n > 0 ? zb + (d - wb) / n : zb, s = sl[i];
            if (!(g > lo)) continue;
            if (HI[s] < LO[s]) SRC[s] = T.SR[j + 1];
            LO[s] = Math.min(LO[s], lo); HI[s] = Math.max(HI[s], g);
          }
          ix.length = 0;
          for (let s = 0; s < np; s++) if (HI[s] > LO[s]) ix.push(s);
          if (ix.length < 2) continue;
          ix.sort((p, q) => LO[p] - LO[q]);
          let sum = 0, uni = 0, hi = -Infinity, own = ix[0];
          for (const s of ix) {
            sum += HI[s] - LO[s]; uni += Math.max(0, HI[s] - Math.max(LO[s], hi)); hi = Math.max(hi, HI[s]);
            const dD = ps[s].D - ps[own].D;
            if (dD > 1e-6 || (dD > -1e-6 && HI[s] - LO[s] > HI[own] - LO[own])) own = s;
          }
          const rest = sum - (HI[own] - LO[own]);
          for (const s of ix) if (s !== own && rest > 0) add(SRC[s], (sum - uni) * H * H * (HI[s] - LO[s]) / rest, H * H);
        }
      }
    }
    return OV.m;
  }
  function lineQty(L) {
    const ovm = trOver(), key = [TR.tp, TR.n, TR.margin, TR.bed, S.cover, DEM ? '' : HM.ver, OV.gen, gdKey()].join('|');
    const m = QT.memo.get(L);
    if (m && m.key === key) return vcQtyPut(L, aiQtyPut(L, m.q));       // vcQtyPut = 밸브실 줄 (따로 셈 · 늘 넣음)
    const Pp = L.pts, D = L.dia, cnt = Pp.length / 3, C = L.cum;
    let len = 0, tlen = 0, cut = 0, pav = 0, sandA = 0, g0 = gQ(L, 0), z0 = zcQ(L, 0);   // sandA = ∫ 바닥 폭 (가시설 폭 고친 구간은 그 폭)
    let hpA = 0;                                                         // 토류벽 구간 ∫ 굴착 깊이 (땅 → 터파기 바닥 · 한쪽) = 흙막이판 m² ÷ 2 (개략공사비)
    const rp = rvPlans(L);                                               // 하천: 추진 = 터파기 없음 · 횡단 = 관 깊이 = 하천 깊이
    for (let k = 1; k < cnt; k++) {
      const g1 = gQ(L, k), z1 = zcQ(L, k), l = Math.hypot(Pp[k * 3] - Pp[k * 3 - 3], Pp[k * 3 + 1] - Pp[k * 3 - 2]);
      if (l > 0) {
        const ts = [0, 1];
        for (const q of L.shore.concat(rp)) for (const s of [q.a, q.b, q.ta, q.tb]) if (Number.isFinite(s) && s > C[k - 1] + 1e-9 && s < C[k] - 1e-9) ts.push((s - C[k - 1]) / l);
        ts.sort((a, b) => a - b);
        for (let i = 0; i + 1 < ts.length; i++) {
          const ta = ts[i], tb = ts[i + 1], tm = (ta + tb) / 2, h = (tb - ta) * l, sm = C[k - 1] + tm * l;
          const rq = rp.length ? rvAt(rp, sm) : null, rz = rq && Number.isFinite(rq.zc) ? rq.zc : null;
          if (rq && rq.k === 'jack') continue;                               // 추진 · 수직구 자리 (바깥 벽까지) = 터파기 없음 (수직구 굴착으로 셈)
          const sh0 = shoreAt(L, sm), n = sh0 ? 0 : TR.n, wo = sh0 && sh0.w ? sh0.w / 2 : 0, sq = (t) => secQ(D, g0 + (g1 - g0) * t, rz == null ? z0 + (z1 - z0) * t : rz, n, wo);
          const A = sq(ta), Mm = sq(tm), B = sq(tb);
          if (sh0 && sh0.t === 'hpile') {                                    // 굴착 깊이 = 땅 − (관 바닥 − 모래) (secQ 와 같은 바닥)
            const dp = (t) => { const g = g0 + (g1 - g0) * t, zc = rz == null ? z0 + (z1 - z0) * t : rz; return g - Math.min(zc - D / 2, g - 0.01) + TR.bed; };
            hpA += h / 6 * (dp(ta) + 4 * dp(tm) + dp(tb));
          }
          cut += h / 6 * (A[0] + 4 * Mm[0] + B[0]);
          pav += h / 3 * (A[1] + 4 * Mm[1] + B[1]);
          tlen += h; sandA += h * 2 * (wo > 0 ? wo : D / 2 + TR.margin);
        }
        len += l;
      }
      g0 = g1; z0 = z1;
    }
    const sand = sandA * TR.bed, pipe = Math.PI * D * D / 4 * tlen, ov = ovm.get(L.src);
    if (ov) { cut -= ov[0]; pav -= ov[1]; }                              // 다른 관 터파기와 겹친 곳 (두 번 셈) 뺌 → 되메우기 · 임시점용도 따라 줄어듦
    for (const pl of rp) if (pl.k === 'jack' && pl.foot) for (const f of pl.foot) pav += f.area;   // 추진 수직구 바닥 자리 = 포장 깨기 · 임시점용 (JACK 1127 «추진도 터파기 영역»)
    const q = { len: len, cut: cut, pav: pav, sand: sand, fill: cut - pipe - sand, tmp: pav, perm: D * len };
    SHORE_T.forEach((t) => { q['sh_' + t] = 0; });
    for (const s of L.shore) if (q['sh_' + s.t] != null) q['sh_' + s.t] += s.b - s.a;     // 가시설 연장 (관 측점 구간 b − a)
    RV_Q.forEach(([k]) => { q[k] = 0; });
    for (const pl of rvPlans(L)) { const z = RV.qty(pl); RV.QROWS.forEach(([k]) => { q['rv_' + k] += z[k]; }); }   // 하천 (구간마다 river.js)
    // 개략공사비에만 쓰는 수량 (표 줄 아님 · cost.js EXTRA): 개착 길이 · 토류벽 H-파일 본 수 (양쪽 · 3D 그림과 같은 간격) · 흙막이판 m² · 시트파일 본 수 (Type3 폭 0.4)
    q.tlen = tlen; q.sh_hpN = 0; q.sh_hpA = 2 * hpA; q.sh_spN = 0; q.rv_spN = 0;
    for (const s of L.shore) {
      if (s.t === 'hpile') q.sh_hpN += 2 * (Math.max(1, Math.round((s.b - s.a) / (s.pitch || SHORE_PITCH))) + 1);
      else if (s.t === 'sheet' && RVC) q.sh_spN += 2 * Math.ceil((s.b - s.a) / RVC.SP_W - 1e-9);
    }
    if (RVC) for (const pl of rp) q.rv_spN += RVC.sheetN(pl);
    QT.memo.set(L, { key: key, q: q });
    return vcQtyPut(L, aiQtyPut(L, q));                                  // 부대공 줄 = 따로 기억 (AI 확인 · 점용 테두리 바뀔 때) · 밸브실 줄
  }
  function qtyLine() {
    const EL = edLine();
    if (EL) return EL;
    const c = [V.tgt[0] - TX, V.tgt[1] - TY];
    let best = null, bd = Infinity;
    for (const L of lines) {
      if (Math.max(L.e0 - c[0], 0, c[0] - L.e1) > bd || Math.max(L.n0 - c[1], 0, c[1] - L.n1) > bd) continue;
      const Pp = L.pts;
      for (let k = 0; k + 3 < Pp.length; k += 3) { const d = distPtSeg(c[0], c[1], Pp[k], Pp[k + 1], Pp[k + 3], Pp[k + 4]); if (d < bd) { bd = d; best = L; } }
    }
    return best;
  }
  function qTxt(el, t) { if (QT.txt.get(el) !== t) { QT.txt.set(el, t); el.textContent = t; } }
  const qFmt = (v) => (Number.isFinite(v) ? v.toLocaleString('ko-KR', { minimumFractionDigits: 1, maximumFractionDigits: 1 }) : '-');
  const qFmt0 = (v) => (Number.isFinite(v) ? Math.round(v).toLocaleString('ko-KR') : '-');
  function qtyUI() {
    const L = qtyLine(), one = L ? lineQty(L) : null, tot = {}, gv = QT.view === 'grade', gq = gdQty();   // gq = 부지정지 {sel, tot, name}
    Q_ROWS.forEach(([k]) => { tot[k] = 0; });
    const pp = [];                                                       // 개략공사비: 관마다 관종 · 관경 · 개착 길이 (+ 금액에만 쓰는 수량 RVC.EXTRA)
    if (RVC) RVC.EXTRA.forEach((k) => { tot[k] = 0; });
    lines.forEach((Mq) => {
      const q = lineQty(Mq);
      Q_ROWS.forEach(([k]) => { tot[k] += q[k]; });
      if (RVC) { RVC.EXTRA.forEach((k) => { tot[k] += q[k] || 0; }); pp.push({ mat: Mq.mat, dia: Mq.dia, tlen: q.tlen, label: Mq.label }); }
    });
    qTxt($('qLine'), gv ? gq.name : L ? L.label || 'D' + Math.round(L.dia * 1000) : '관로 없음');
    qTxt($('qTab').children[1], gv ? '고른 부지' : '이 관');
    Q_ROWS.forEach(([k]) => {
      const gk = k in gq.tot, fm = RV_QINT.has(k) ? qFmt0 : qFmt;
      const [a, b] = QT.row[k], va = String(gk ? (gv && gq.sel ? gq.sel[k] : NaN) : one ? one[k] : NaN), vb = String(gk ? (GD.sites.length ? gq.tot[k] : NaN) : lines.length ? tot[k] : NaN);
      if (a.dataset.v !== va) { a.dataset.v = va; a.textContent = fm(Number(va)); }
      if (b.dataset.v !== vb) { b.dataset.v = vb; b.textContent = fm(Number(vb)); }
    });
    if (QT.view === 'all') {                                             // 전체 = 하천 구간 · AI 결과 있을 때만 그 줄
      const h = !rvAny(), hb = !aiAny(), hg = !GD.sites.length;
      RV_Q.forEach(([k]) => QT.rowEl[k].forEach((e) => { if (e.hidden !== h) e.hidden = h; }));
      BD_Q.forEach(([k]) => QT.rowEl[k].forEach((e) => { if (e.hidden !== hb) e.hidden = hb; }));
      GD_Q.forEach(([k]) => QT.rowEl[k].forEach((e) => { if (e.hidden !== hg) e.hidden = hg; }));
    }
    const vks = Q_KIND[QT.view][1], hv = !VC.list.length;                // 밸브실 줄 = 밸브실 있을 때 · 그 갈래일 때만 (모든 보기)
    VC_Q.forEach(([k]) => { const h = hv || (!!vks && vks.indexOf(k) < 0); QT.rowEl[k].forEach((e) => { if (e.hidden !== h) e.hidden = h; }); });
    qTxt($('qNote'), QT.view === 'river' ? (rvAny() ? '수직구 = 내공 × 깊이 · H-파일 근입 ' + RV.HP_EMB + ' m · 시트파일 근입 ' + RV.SP_EMB + ' m' : '하천 구간 없음') : QT.view === 'budae' ? aiQtyNote() : gv ? gq.note :
      QT.view !== 'pipe' && QT.view !== 'shore' && ['tp', 'n', 'margin', 'bed'].every((k) => TR[k] === TR_DEF[k]) ? '가시화 기본값 기준' : '');
    costUI(Object.assign({}, tot, gq.tot), pp);
  }
  // 개략공사비 (JACK 1127 · 셈 = viewer/cost.js · 360 화면과 같음): 수량 줄 밑 = 단가 · 금액 (전체 수량 기준 · 0 인 줄은 숨김)
  //   표 아래 = 갈래 소계 · «전체» = 관로 본공사 + 부대 공종 = 개략공사비 합계 · 단가 · 포장 · 보정 계수 = 이 PC 에 기억 (cost.js load/save)
  const CO = { o: RVC ? RVC.load() : null };
  function costUI(ct, pp) {
    if (!RVC) return;
    const C = RVC.calc(ct, pp, CO.o);
    QT.cost = C;
    Q_ROWS.forEach(([k, , u]) => {
      const e = QT.cEl[k];
      if (!e) return;
      const t = RVC.rowText(k, C, u), show = !!t && (k === 'len' ? pp.length > 0 : Number(ct[k]) > 1e-9), cls = 'qc' + (show ? (t.cls ? ' ' + t.cls : '') : ' empty');
      if (e.className !== cls) e.className = cls;
      if (!show) return;
      qTxt(e.firstChild, t.l); qTxt(e.lastChild, t.r);
      if (e.dataset.v !== String(t.v)) e.dataset.v = String(t.v);
      if (e.title !== t.tip) e.title = t.tip;
    });
    const qk = Q_KIND[QT.view][1], sr = RVC.sumRows(C, qk && !VC.list.length ? qk.filter((k) => k.indexOf('vc_') !== 0) : qk), sig = JSON.stringify(sr), box = $('qSum');   // 밸브실 0개 = 소계에서 뺌 (전과 같게)
    if (QT.sumSig !== sig) {
      QT.sumSig = sig; box.textContent = '';
      sr.forEach(([n, v, k, note]) => {
        const a = document.createElement('span'), b = document.createElement('span'), big = k === 'total' || k === 'sub';
        a.className = 'sl' + (big ? ' tot' : ''); a.textContent = n;
        b.className = 'sv' + (big ? ' tot' : ''); b.dataset.k = k; b.dataset.v = String(v); b.textContent = note || RVC.won(v) + '원';
        box.append(a, b);
        const ko = !note && big ? RVC.wonKo(v) : '';
        if (ko) { const c = document.createElement('span'); c.className = 'ko'; c.textContent = ko; box.appendChild(c); }
      });
    }
    if (box.hidden !== !sr.length) box.hidden = !sr.length;
  }
  function costWire() {                                                  // 포장 고르기 · (i) 설명 · [단가표] 창 (몸 = cost.js dlgFill)
    const pave = $('qPave'), info = $('qInfo'), ibox = $('qInfoBox'), dlg = $('cpDlg'), body = $('cpBody'), pb = $('qPrice');
    RVC.infoFill(ibox);
    pave.value = CO.o.pave;
    const env = {
      opt: () => CO.o, toast: toast,
      set: (o) => { CO.o = RVC.optClean(o); RVC.save(CO.o); pave.value = CO.o.pave; if ($('secPave')) $('secPave').value = CO.o.pave; QT.sumSig = ''; if (QT.on) qtyUI(); },
      pipes: () => lines.map((L) => ({ mat: L.mat, dia: L.dia, label: L.label })),
      copy: HOST() ? (t) => hostCall('copy_text', t).then((r) => { if (!(r && r.ok !== false)) copyText(t); toast('단가표 복사됨 · 엑셀에 붙여넣기'); }, () => { copyText(t); toast('단가표 복사됨 · 엑셀에 붙여넣기'); }) : null,
    };
    const close = () => { dlg.hidden = true; setOn(pb, false); };
    pave.addEventListener('change', () => { env.set(Object.assign({}, CO.o, { pave: pave.value })); if (!dlg.hidden) RVC.dlgFill(body, env); });
    const sp = $('secPave');                                             // 터파기 설정 창 «포장» = 같은 값 (JACK 1127 «터파기 설정 창에 포장 종류 함께»)
    if (sp) { sp.value = CO.o.pave; sp.addEventListener('change', () => { env.set(Object.assign({}, CO.o, { pave: sp.value })); if (!dlg.hidden) RVC.dlgFill(body, env); }); }
    info.addEventListener('click', () => { ibox.hidden = !ibox.hidden; setOn(info, !ibox.hidden); });
    pb.addEventListener('click', () => { if (!dlg.hidden) { close(); return; } RVC.dlgFill(body, env); dlg.hidden = false; setOn(pb, true); });
    $('cpX').addEventListener('click', close);
    $('cpDef').addEventListener('click', () => { RVC.dlgDefault(env); RVC.dlgFill(body, env); toast('단가 기본값으로'); });
    $('cpCsv').addEventListener('click', () => RVC.dlgCsv(env));
  }
  // 수량 표 열기 · 닫기 (view = 갈래 · 그 갈래 단추 켜짐 · 표 = 그 갈래 줄만)
  function qShow(on, view) {
    QT.on = !!on;
    if (view && Q_KIND[view]) QT.view = view;
    const ks = Q_KIND[QT.view][1];
    $('qtyBox').hidden = !QT.on;
    $('qtyBox').dataset.view = QT.view;
    document.querySelectorAll('[data-q]').forEach((b) => setOn(b, QT.on && b.dataset.q === QT.view));
    const noRv = !rvAny(), noAi = !aiAny(), noGd = !GD.sites.length, noVc = !VC.list.length;   // 전체 = 하천 구간 · AI 결과 · 부지 · 밸브실 있을 때만 그 줄
    Q_ROWS.forEach(([k]) => { QT.rowEl[k].forEach((e) => { e.hidden = (noVc && k.indexOf('vc_') === 0) || (ks ? ks.indexOf(k) < 0 : (noRv && k.indexOf('rv_') === 0) || (noAi && k.indexOf('bd_') === 0) || (noGd && k.indexOf('gd_') === 0)); }); });   // 밸브실 0개 = 갈래 보기에서도 숨김
    qTxt($('qTitle'), Q_KIND[QT.view][0]);
    if (QT.on) { if (!catIs('qty')) catSet('qty', true); qtyUI(); $('qtyBox').scrollIntoView({ block: 'nearest' }); }
    redraw();
  }
  (function buildQty() {
    const tab = $('qTab');
    ['', '이 관', '전체'].forEach((t) => { const s = document.createElement('span'); s.className = 'qh'; s.textContent = t; tab.appendChild(s); });
    QT.cEl = {};
    Q_ROWS.forEach(([k, name, unit]) => {
      const lab = document.createElement('span'); lab.className = 'ql'; lab.textContent = name + ' ' + unit;
      const a = document.createElement('span'), b = document.createElement('span');
      a.className = 'qv'; b.className = 'qv'; a.id = 'q_' + k; b.id = 'qt_' + k;
      tab.append(lab, a, b);
      let c = null;                                                      // 개략공사비 밑줄 (단가 · 금액 · 금액 있는 줄만)
      if (RVC && (k === 'len' || RVC.ROWS[k])) { c = document.createElement('div'); c.className = 'qc empty'; c.id = 'qc_' + k; c.append(document.createElement('span'), document.createElement('b')); tab.appendChild(c); QT.cEl[k] = c; }
      QT.row[k] = [a, b];
      QT.rowEl[k] = c ? [lab, a, b, c] : [lab, a, b];
    });
    if (RVC) costWire(); else $('qCost').hidden = true;
    document.querySelectorAll('[data-q]').forEach((b) => b.addEventListener('click', () => (QT.on && QT.view === b.dataset.q ? qShow(false) : qShow(true, b.dataset.q))));
    $('qX').addEventListener('click', () => qShow(false));
    const gap = $('qGap');
    gap.value = String(CF.gap);
    gap.addEventListener('input', () => { if (!isNum(gap.value)) return; CF.gap = clamp(Number(gap.value), 0, 5); lsSet(CF_KEY, CF.gap); redraw(); });
    gap.addEventListener('change', () => { gap.value = String(round(CF.gap, 3)); });
  })();
  // 간섭 카테고리: 이격 · 간섭 수 (머리줄 이름표도) · 지장물 종류 단추 · 목록 (간섭 자리 바뀔 때만 다시 그림)
  const CFV = { kind: '', ver: -1, has: null };
  const cfKind = (sp) => sp.kind || (obst[sp.oi] && obst[sp.oi].kind) || '지장물';
  function cfUI() {
    const has = obst.length > 0 || obPts.length > 0;
    if (CFV.has !== has) {
      CFV.has = has; CFV.ver = -1;
      $('cfNone').hidden = has; $('qClr').hidden = !has; $('cfKinds').hidden = !has; $('qList').hidden = !has;
    }
    if (CFV.ver === CF.ver) return;
    CFV.ver = CF.ver;
    const n = CF.list.length, hit = $('qHit'), tag = $('cfTag'), kb = $('cfKinds'), box = $('qList');
    hit.textContent = n ? '간섭 ' + n + '곳' : '간섭 없음';
    hit.classList.toggle('bad', n > 0);
    tag.textContent = has ? (n ? n + '곳' : '없음') : '';
    tag.classList.toggle('bad', n > 0);
    tag.classList.toggle('ok', has && !n);
    const cnt = new Map();
    CF.list.forEach((sp) => { const k = cfKind(sp); cnt.set(k, (cnt.get(k) || 0) + 1); });
    if (CFV.kind && !cnt.has(CFV.kind)) CFV.kind = '';
    kb.textContent = '';
    if (cnt.size) {
      [['', '전체', n]].concat([...cnt].map(([k, c]) => [k, k, c])).forEach(([k, t, c]) => {
        const b = document.createElement('button');
        b.type = 'button'; b.className = 'tg' + (CFV.kind === k ? ' on' : ''); b.dataset.k = k; b.title = k ? '관로 · 밸브실 ↔ ' + k : '관로 · 밸브실 ↔ 지장물 전체';
        b.append(t);
        const ni = document.createElement('i'); ni.className = 'n'; ni.textContent = String(c); b.appendChild(ni);
        b.addEventListener('click', () => { CFV.kind = k; CFV.ver = -1; cfUI(); });
        kb.appendChild(b);
      });
    }
    box.textContent = '';
    CF.list.forEach((sp, i) => {
      if (CFV.kind && cfKind(sp) !== CFV.kind) return;
      const b = document.createElement('button');
      b.type = 'button';
      b.textContent = (i + 1) + ' · ' + sp.p + ' ↔ ' + sp.o + ' · ' + (sp.c < -0.005 ? '겹침 ' + (-sp.c).toFixed(2) : Math.max(0, sp.c).toFixed(2)) + ' m';
      b.title = '그쪽 보기';
      b.dataset.at = [sp.e, sp.n, sp.c].map((v) => round(v, 4)).join(',');
      b.addEventListener('click', () => goTo(sp.e, sp.n, sp.z));
      box.appendChild(b);
    });
  }
  CAT.cf.hook = () => redraw();                                          // 펴면 간섭 고리 보임 · 접으면 숨김 (JACK 1127)
  const SS = [0, 0, 0, 0, 0, 0];
  function segSeg(ax, ay, az, bx, by, bz, cx, cy, cz, dx, dy, dz) {
    const ux = bx - ax, uy = by - ay, uz = bz - az, vx = dx - cx, vy = dy - cy, vz = dz - cz, wx = ax - cx, wy = ay - cy, wz = az - cz;
    const a = ux * ux + uy * uy + uz * uz, e = vx * vx + vy * vy + vz * vz, f = vx * wx + vy * wy + vz * wz;
    let s = 0, t = 0;
    if (a < 1e-12 && e >= 1e-12) t = clamp(f / e, 0, 1);
    else if (a >= 1e-12) {
      const c = ux * wx + uy * wy + uz * wz;
      if (e < 1e-12) s = clamp(-c / a, 0, 1);
      else {
        const b = ux * vx + uy * vy + uz * vz, den = a * e - b * b;
        s = den > 1e-12 * a * e ? clamp((b * f - c * e) / den, 0, 1) : 0.5;
        t = (b * s + f) / e;
        if (t < 0) { t = 0; s = clamp(-c / a, 0, 1); } else if (t > 1) { t = 1; s = clamp((b - c) / a, 0, 1); }
      }
    }
    SS[0] = ax + ux * s; SS[1] = ay + uy * s; SS[2] = az + uz * s;
    SS[3] = cx + vx * t; SS[4] = cy + vy * t; SS[5] = cz + vz * t;
    return Math.hypot(SS[0] - SS[3], SS[1] - SS[4], SS[2] - SS[5]);
  }
  function cfGrid() {
    if (CF.grid && CF.gridOf === obGen) return CF.grid;
    const cells = new Map(), segs = [];
    let rmax = 0;
    obst.forEach((O, oi) => {
      const Pp = O.pts, r = O.dia / 2;
      rmax = Math.max(rmax, r);
      for (let k = 0; k + 3 < Pp.length; k += 3) {
        const id = segs.push({ oi: oi, r: r, p: Pp, k: k }) - 1;
        const x0 = Math.floor(Math.min(Pp[k], Pp[k + 3]) / CF_CELL), x1 = Math.floor(Math.max(Pp[k], Pp[k + 3]) / CF_CELL);
        const y0 = Math.floor(Math.min(Pp[k + 1], Pp[k + 4]) / CF_CELL), y1 = Math.floor(Math.max(Pp[k + 1], Pp[k + 4]) / CF_CELL);
        for (let x = x0; x <= x1; x++) for (let y = y0; y <= y1; y++) { const c = x + ',' + y; if (!cells.has(c)) cells.set(c, []); cells.get(c).push(id); }
      }
    });
    CF.grid = { cells: cells, segs: segs, rmax: rmax };
    CF.gridOf = obGen;
    return CF.grid;
  }
  function cfLine(L) {
    const G = cfGrid(), out = [];
    if (!G.segs.length) return out;
    const Pp = L.pts, cnt = Pp.length / 3, rp = L.dia / 2, reach = CF.gap + rp + G.rmax;
    const stamp = new Int32Array(G.segs.length).fill(-1), runs = new Map();
    const flush = (oi) => {
      const r = runs.get(oi);
      runs.delete(oi);
      let mn = Infinity;
      r.it.forEach((b) => { mn = Math.min(mn, b.c); });
      const nr = r.it.filter((b) => b.c <= mn + 0.01), a = nr[(nr.length - 1) >> 1], b = nr[nr.length >> 1];
      const e = (a.e + b.e) / 2, n = (a.n + b.n) / 2, g = groundAt(e, n), z = (a.z + b.z) / 2;   // z = 관 중심 · 지장물 중심 가장 가까운 두 점 가운데 높이
      out.push({ src: L.src, oi: oi, c: mn, e: e, n: n, z: z, g: Number.isFinite(g) ? g : H0, p: L.label || 'D' + Math.round(L.dia * 1000), o: obst[oi].text });
    };
    let pi = 0;
    for (let k = 0; k + 1 < cnt; k++) {
      const ax = Pp[k * 3], ay = Pp[k * 3 + 1], az = zcQ(L, k), bx = Pp[k * 3 + 3], by = Pp[k * 3 + 4], bz = zcQ(L, k + 1);
      const np = Math.max(1, Math.ceil(Math.hypot(bx - ax, by - ay) / CF_STEP));
      for (let q = 0; q < np; q++, pi++) {
        const t0 = q / np, t1 = (q + 1) / np;
        const x0 = ax + (bx - ax) * t0, y0 = ay + (by - ay) * t0, z0 = az + (bz - az) * t0;
        const x1 = ax + (bx - ax) * t1, y1 = ay + (by - ay) * t1, z1 = az + (bz - az) * t1;
        const best = new Map();
        const cxa = Math.floor((Math.min(x0, x1) - reach) / CF_CELL), cxb = Math.floor((Math.max(x0, x1) + reach) / CF_CELL);
        const cya = Math.floor((Math.min(y0, y1) - reach) / CF_CELL), cyb = Math.floor((Math.max(y0, y1) + reach) / CF_CELL);
        for (let x = cxa; x <= cxb; x++) {
          for (let y = cya; y <= cyb; y++) {
            for (const id of G.cells.get(x + ',' + y) || []) {
              if (stamp[id] === pi) continue;
              stamp[id] = pi;
              const s = G.segs[id], Qp = s.p, j = s.k;
              const c = segSeg(x0, y0, z0, x1, y1, z1, Qp[j], Qp[j + 1], Qp[j + 2], Qp[j + 3], Qp[j + 4], Qp[j + 5]) - rp - s.r;
              if (c >= CF.gap) continue;
              const o = best.get(s.oi);
              if (!o || c < o.c) best.set(s.oi, { c: c, e: (SS[0] + SS[3]) / 2, n: (SS[1] + SS[4]) / 2, z: (SS[2] + SS[5]) / 2 });
            }
          }
        }
        best.forEach((b, oi) => {
          let r = runs.get(oi);
          if (!r) { r = { last: pi, it: [] }; runs.set(oi, r); }
          r.it.push(b);
          r.last = pi;
        });
        [...runs.keys()].forEach((oi) => { if (runs.get(oi).last !== pi) flush(oi); });
      }
    }
    [...runs.keys()].forEach(flush);
    return out;
  }
  // ---- 밸브실 · 점 지장물 (맨홀 · 전주 …) 간섭 (JACK 1217 «밸브실이랑 겹친 게 인식이 안 돼»: 전에는 관 ↔ 선 지장물만 견줬음)
  //   덩어리 = 네모 {box} · 원기둥 {r} (높이 z0 ~ z1) · 거리 = 겉까지 (안 = −)
  function cfSdf(q, x, y, z) {
    const dx = x - q.e, dy = y - q.n, dz = Math.max(q.z0 - z, z - q.z1);
    if (q.r != null) { const dr = Math.hypot(dx, dy) - q.r; return dr > 0 && dz > 0 ? Math.hypot(dr, dz) : Math.max(dr, dz); }
    const a = Math.abs(dx * q.ax[0] + dy * q.ax[1]) - q.ha, b = Math.abs(dx * q.bx[0] + dy * q.bx[1]) - q.hb;
    const o = Math.hypot(Math.max(a, 0), Math.max(b, 0), Math.max(dz, 0));
    return o > 0 ? o : Math.max(a, b, dz);
  }
  const cfRad = (q) => (q.r != null ? q.r : Math.hypot(q.ha, q.hb));
  function cfValves() {                                                  // 밸브실마다 구조물 덩어리 (바닥판 · 몸통 · 맨홀 목 / 원형 한 통)
    vcSync();
    const out = [];
    VC.geo.forEach((G, i) => {
      if (!G) return;
      const v = VC.list[i], P = [];
      if (v.shape === 'rect') {
        const b = { e: G.e, n: G.n, ax: G.ax, bx: [-G.ax[1], G.ax[0]] };
        P.push(Object.assign({ ha: G.W / 2, hb: G.Lo / 2, z0: G.zb, z1: G.zt }, b), Object.assign({ ha: G.fa, hb: G.fb, z0: G.zb, z1: G.zb + G.tbs }, b));
        if (G.neck) P.push({ e: G.e, n: G.n, r: VC_NECK, z0: G.zt, z1: G.g });
      } else P.push({ e: G.e, n: G.n, r: G.W / 2, z0: G.zb, z1: G.g });
      out.push({ name: v.name || '밸브실', src: G.src, g: G.g, parts: P });
    });
    return out;
  }
  const cfPoint = (q) => (q.shape === 'rect' ? { e: q.e, n: q.n, ax: [1, 0], bx: [0, 1], ha: q.w / 2, hb: q.l / 2, z0: q.g - q.depth, z1: q.g }
    : { e: q.e, n: q.n, r: q.dia / 2, z0: q.g - q.depth, z1: q.g + (q.shape === 'pole' ? q.height : 0) });
  function cfLineSolid(P, zAt, rad, parts) {                             // 선 (관 · 지장물) ↔ 덩어리들 → 가장 가까운 자리 {c, e, n, z} · 이격 밖 = null
    let best = null;
    for (const q of parts) {
      const R = cfRad(q) + rad + CF.gap + 0.1;
      for (let k = 0; k + 1 < P.length / 3; k++) {
        const ax = P[k * 3], ay = P[k * 3 + 1], dx = P[k * 3 + 3] - ax, dy = P[k * 3 + 4] - ay, l2 = dx * dx + dy * dy, l = Math.sqrt(l2);
        const tm = l2 > 0 ? ((q.e - ax) * dx + (q.n - ay) * dy) / l2 : 0, d = Math.hypot(ax + dx * tm - q.e, ay + dy * tm - q.n);
        if (d > R) continue;
        const h = l > 0 ? Math.sqrt(R * R - d * d) / l : 0, t0 = clamp(tm - h, 0, 1), t1 = clamp(tm + h, 0, 1);
        if (Math.hypot(ax + dx * (t0 + t1) / 2 - q.e, ay + dy * (t0 + t1) / 2 - q.n) > R + 0.01) continue;
        const za = zAt(k), zb = zAt(k + 1), N = Math.max(1, Math.ceil((t1 - t0) * l / 0.05));
        for (let i = 0; i <= N; i++) {
          const t = t0 + (t1 - t0) * i / N, x = ax + dx * t, y = ay + dy * t, z = za + (zb - za) * t, c = cfSdf(q, x, y, z) - rad;
          if (c < CF.gap && (!best || c < best.c)) best = { c: c, e: x, n: y, z: z };
        }
      }
    }
    return best;
  }
  function cfSolids() {                                                  // 밸브실 ↔ 선 · 점 지장물 · 관 ↔ 점 지장물
    const out = [], V = cfValves(), Q = obPts.map(cfPoint), add = (b, g, p, o, kind, src) => { if (b) out.push({ src: src, oi: -1, c: b.c, e: b.e, n: b.n, z: b.z, g: g, p: p, o: o, kind: kind }); };
    for (const v of V) {
      for (const O of obst) {
        const c0 = v.parts[0], R = Math.max(...v.parts.map(cfRad)) + O.dia / 2 + CF.gap + 0.1;
        if (O.e1 < c0.e - R || O.e0 > c0.e + R || O.n1 < c0.n - R || O.n0 > c0.n + R) continue;
        add(cfLineSolid(O.pts, (k) => O.pts[k * 3 + 2], O.dia / 2, v.parts), v.g, v.name, O.text, O.kind, v.src);
      }
      Q.forEach((q, i) => {                                              // 점 지장물 = 둘레 16점 + 가운데 · 높이 0.2 m 마다
        let b = null;
        for (const s of v.parts) {
          if (Math.hypot(s.e - q.e, s.n - q.n) > cfRad(s) + cfRad(q) + CF.gap) continue;
          const z0 = Math.max(q.z0, s.z0 - CF.gap), z1 = Math.min(q.z1, s.z1 + CF.gap), nz = Math.max(1, Math.ceil((z1 - z0) / 0.2));
          if (z1 < z0) continue;
          for (let j = 0; j <= nz; j++) for (let a = -1; a < 16; a++) {
            const z = z0 + (z1 - z0) * j / nz, u = a < 0 ? 0 : Math.cos(a * Math.PI / 8), w = a < 0 ? 0 : Math.sin(a * Math.PI / 8), m = q.r != null ? q.r : 1 / Math.max(Math.abs(u) / q.ha, Math.abs(w) / q.hb, 1e-9);
            const x = q.e + (a < 0 ? 0 : u * m), y = q.n + (a < 0 ? 0 : w * m), c = cfSdf(s, x, y, z);
            if (c < CF.gap && (!b || c < b.c)) b = { c: c, e: x, n: y, z: z };
          }
        }
        add(b, v.g, v.name, obPts[i].tag || '점 지장물', obPts[i].tag || '점 지장물', v.src);
      });
    }
    for (const L of lines) Q.forEach((q, i) => {
      const R = cfRad(q) + L.dia / 2 + CF.gap + 0.1;
      if (L.e1 < q.e - R || L.e0 > q.e + R || L.n1 < q.n - R || L.n0 > q.n + R) return;
      add(cfLineSolid(L.pts, (k) => zcQ(L, k), L.dia / 2, [q]), obPts[i].g, L.label || 'D' + Math.round(L.dia * 1000), obPts[i].tag || '점 지장물', obPts[i].tag || '점 지장물', L.src);
    });
    return out;
  }
  const cfKey = () => S.cover + '|' + CF.gap + '|' + obGen + '|' + gdKey() + '|' + vcVer();
  function cfCheck() {
    if (CF.of === lines && CF.key === cfKey()) return;
    if (!CF.t) CF.t = setTimeout(cfRun, 200);
  }
  function cfRun() {
    CF.t = 0;
    const key = cfKey(), out = [];
    CF.of = lines;
    CF.key = key;
    if (obst.length) {
      for (const L of lines) {
        let m = CF.memo.get(L);
        if (!m || m.key !== key) { m = { key: key, s: cfLine(L) }; CF.memo.set(L, m); }
        out.push(...m.s);
      }
    }
    if (obst.length || obPts.length) out.push(...cfSolids());
    CF.list = out;
    CF.ver++;
    redraw();
  }

  // ---------------------------------------------------------------- 검사점 (설계서 6.4 · 매핑에 쓰지 않은 독립 점)
  // pts = [{name, E, N, Z(측량 표고 | null), m: [E, N, Z] (3D 에서 찍은 곳) | null}] · 표시 = 팔면체 + 세로 막대 (모델 너머로도 보임)
  const CK = { pts: [], active: -1, vao: null, ranges: [] };
  const H0f = () => H0;
  function ckRel(p) { return [p.E - ORG[0], p.N - ORG[1], (p.Z != null ? p.Z : H0f()) - H0f()]; }
  function ckBuild() {
    const v = []; CK.ranges = [];
    const O = [[1, 0, 0], [-1, 0, 0], [0, 1, 0], [0, -1, 0], [0, 0, 1], [0, 0, -1]];
    const Fc = [[0, 2, 4], [2, 1, 4], [1, 3, 4], [3, 0, 4], [2, 0, 5], [1, 2, 5], [3, 1, 5], [0, 3, 5]];
    for (const p of CK.pts) {
      const c = ckRel(p), r = 0.25, h = 2.5, w = 0.04, s0 = v.length / 3;
      for (const f of Fc) for (const k of f) v.push(c[0] + r * O[k][0], c[1] + r * O[k][1], c[2] + r * O[k][2]);
      v.push(c[0] - w, c[1], c[2], c[0] + w, c[1], c[2], c[0] + w, c[1], c[2] + h, c[0] - w, c[1], c[2], c[0] + w, c[1], c[2] + h, c[0] - w, c[1], c[2] + h);
      v.push(c[0], c[1] - w, c[2], c[0], c[1] + w, c[2], c[0], c[1] + w, c[2] + h, c[0], c[1] - w, c[2], c[0], c[1] + w, c[2] + h, c[0], c[1] - w, c[2] + h);
      CK.ranges.push([s0, v.length / 3 - s0]);
    }
    CK.vao = v.length ? buf([[0, new Float32Array(v), 3]]) : null;
  }
  function drawChecks(M) {
    if (!CK.vao || $('ck').style.display === 'none') return;
    gl.disable(gl.DEPTH_TEST); gl.enable(gl.BLEND); gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
    gl.useProgram(FLAT.p); gl.uniformMatrix4fv(FLAT.u.M, false, M); gl.bindVertexArray(CK.vao);
    CK.ranges.forEach(([s, n], i) => {
      const p = CK.pts[i], c = i === CK.active ? [1, 0.6, 0.12, 0.95] : p.m ? [0.35, 0.9, 0.45, 0.9] : [1, 0.85, 0.4, 0.85];
      gl.uniform4f(FLAT.u.col, c[0], c[1], c[2], c[3]); gl.drawArrays(gl.TRIANGLES, s, n);
    });
    gl.enable(gl.DEPTH_TEST); gl.disable(gl.BLEND);
  }
  function ckRes(p) { return p.m ? { h: Math.hypot(p.m[0] - p.E, p.m[1] - p.N), z: p.Z != null ? p.m[2] - p.Z : null } : null; }
  function ckRender() {
    const box = $('ckList'); box.textContent = '';
    CK.pts.forEach((p, i) => {
      const r = ckRes(p), d = document.createElement('div');
      d.className = 'ci' + (i === CK.active ? ' on' : '');
      d.innerHTML = '<span class="nm"></span><span class="r"></span><button class="e" type="button" title="좌표 고치기">✎</button><button class="x" type="button" title="지우기">×</button>';
      d.querySelector('.nm').textContent = p.name + (p.Z != null ? ' · Z ' + p.Z.toFixed(2) : '');
      d.querySelector('.e').addEventListener('click', (ev) => { ev.stopPropagation(); gcOpen(i); });
      d.querySelector('.x').addEventListener('click', (ev) => { ev.stopPropagation(); CK.pts.splice(i, 1); CK.active = Math.min(CK.active, CK.pts.length - 1); ckBuild(); ckRender(); gcSave(); redraw(); });
      d.querySelector('.r').textContent = r ? '평면 ' + r.h.toFixed(3) + (r.z != null ? ' · 높이 ' + (r.z >= 0 ? '+' : '') + r.z.toFixed(3) : '') : '찍기 전';
      d.addEventListener('click', () => { CK.active = i; const c = ckRel(p); V.tgt = c; V.d = Math.min(V.d, 30); ckRender(); redraw(); });
      box.appendChild(d);
    });
    const ms = CK.pts.map(ckRes).filter(Boolean), hz = ms.map((r) => r.h), vz = ms.map((r) => r.z).filter((v) => v != null);
    const rm = (a) => (a.length ? Math.sqrt(a.reduce((s, v) => s + v * v, 0) / a.length) : null);
    $('ckRms').textContent = ms.length ? '평면 RMSE ' + rm(hz).toFixed(3) + (vz.length ? ' · 높이 ' + rm(vz).toFixed(3) : '') + ' m (' + ms.length + '/' + CK.pts.length + ')' : CK.pts.length + '점';
    $('ckHint').textContent = GC.arm ? '모델에서 측점 자리 누르기' : CK.active >= 0 ? '«' + CK.pts[CK.active].name + '» 을 모델에서 누르기' : CK.pts.length ? '점을 고르고 모델에서 누르기' : '[좌표 입력] 또는 [찍어서 추가]';
    gcState();
    window.__ck = { n: CK.pts.length, measured: ms.length, h: rm(hz), v: rm(vz) };
  }
  function ckMeasure(hh) {
    const p = CK.pts[CK.active]; if (!p) return;
    p.m = [hh.p[0] + ORG[0], hh.p[1] + ORG[1], hh.p[2] + H0f()];
    const nx = CK.pts.findIndex((q, j) => j > CK.active && !q.m);
    if (nx >= 0) { CK.active = nx; const c = ckRel(CK.pts[nx]); V.tgt = c; }
    ckRender(); redraw(); gcSave();
  }
  async function ckLoad() {                     // 검사점 파일 고르기 (프로그램) → true = 읽음
    const r = await call('pick_checkpoints'); if (!r) return false;
    if (!r.ok) { toast(r.msg); return false; }
    CK.pts = r.points.map((q) => ({ name: q.name, E: q.E, N: q.N, Z: q.Z, m: null })); CK.active = 0; hxNote('ck');
    ckBuild();
    if (r.note) toast(r.note);
    return true;
  }
  function ckShow() {
    catOpen('chk');   // 검사점 = 검토 탭 «검사점» (JACK 1214)
    $('ck').style.display = 'flex'; setOn($('bCheck'), true); ckRender(); redraw();
  }
  $('bCheck').addEventListener('click', async () => {
    if ($('ck').style.display !== 'none') { $('ck').style.display = 'none'; setOn($('bCheck'), false); redraw(); return; }
    await gcLoad();
    ckShow();
  });
  $('ckClose').addEventListener('click', () => { $('ck').style.display = 'none'; setOn($('bCheck'), false); CK.active = -1; redraw(); });
  $('ckSave').addEventListener('click', async () => {
    const q = await call('save_checks', CK.pts.map((p) => ({ name: p.name, E: p.E, N: p.N, Z: p.Z, mE: p.m ? p.m[0] : null, mN: p.m ? p.m[1] : null, mZ: p.m ? p.m[2] : null })));
    if (q && q.ok) toast('보고서 저장 · ' + q.msg); else if (q) toast(q.msg);
  });

  // ---------------------------------------------------------------- GCP 보정 (JACK 1215 «그 기능 자체를 GCP 를 보정하게 · 1 번 = 통째로 옮기기»)
  //   입력 = 팝업에 좌표를 치고 3D 에서 그 자리 누르기 / 3D 에서 먼저 누르고 좌표 치기 (둘 다) · 여러 점 = 붙여넣기 · 파일
  //   맞춤 = 찍은 곳 (m) → 측량 좌표 (E, N, Z): 3 점 이상 + 점들이 넉넉히 떨어짐 = 이동 + 회전 + 크기 / 그 밖 · 중간 파일 없음 = 이동만
  //   적용 = 프로그램 gcp_apply (결과물 다시 만듦 또는 이동만 바로) → 그린 관 («새 관») · 부지 · 도로 (SHP 로 불러온 것 빼고) 를 같은 만큼 옮김
  const GC = { arm: false, edit: -1, pend: null, rerun: false, fix: null, loaded: false };
  const gcNum = (t) => { const v = Number(String(t == null ? '' : t).replace(/,/g, '').trim()); return String(t == null ? '' : t).trim() !== '' && Number.isFinite(v) ? v : null; };
  // 동 · 북을 바꿔 친 것 (측량 성과표 X = 북 · Y = 동) → 모델 자리와 20 km 넘게 멀고 바꾸면 가까울 때만 저절로 바꿈
  function gcEN(E, N) {
    const far = (a, b) => Math.abs(a - ORG[0]) > 20000 || Math.abs(b - ORG[1]) > 20000;
    return far(E, N) && !far(N, E) ? [N, E, true] : [E, N, false];
  }
  function gcSave() { hxNote('ck'); const hh = HOST(); if (hh && typeof hh.gcp_save === 'function') call('gcp_save', { pts: CK.pts.map((p) => ({ name: p.name, E: p.E, N: p.N, Z: p.Z, m: p.m })) }); }
  async function gcLoad() {
    const hh = HOST();
    if (!hh || typeof hh.gcp_get !== 'function' || GC.loaded) return;
    const r = await call('gcp_get');
    if (!r || r.ok === false) return;
    GC.loaded = true; GC.rerun = !!r.rerun; GC.fix = r.fix || null;
    if (!CK.pts.length && Array.isArray(r.pts) && r.pts.length) {
      CK.pts = r.pts.filter((q) => q && isNum(q.E) && isNum(q.N)).map((q, i) => ({ name: String(q.name || 'P' + (i + 1)), E: Number(q.E), N: Number(q.N), Z: isNum(q.Z) ? Number(q.Z) : null, m: Array.isArray(q.m) && q.m.length === 3 && q.m.every(isNum) ? q.m.map(Number) : null }));
      CK.active = CK.pts.findIndex((p) => !p.m); ckBuild(); HX.snap.ck = HX_K.ck.get();
    }
  }
  function gcOpen(i, pend) {                                             // i = 고칠 줄 (−1 = 새 점) · pend = 먼저 찍은 곳 [E, N, Z]
    GC.edit = i; GC.pend = pend || null;
    const p = i >= 0 ? CK.pts[i] : null;
    $('gcName').value = p ? p.name : ''; $('gcE').value = p ? p.E : ''; $('gcN').value = p ? p.N : ''; $('gcZ').value = p && p.Z != null ? p.Z : '';
    $('gcMany').value = ''; $('gcManyL').hidden = i >= 0 || !!pend; $('gcMsg').textContent = '';
    $('gcNote').textContent = pend ? '찍은 곳 E ' + pend[0].toFixed(3) + ' · N ' + pend[1].toFixed(3) + ' · 표고 ' + pend[2].toFixed(3) + ' → 이 점의 측량 좌표 치기' : '좌표계 = ' + (P.crs || 'EPSG:5186') + ' · 넣은 뒤 3D 에서 그 자리 누르기';
    dlgOnClose = null; dlgShow('gcpDlg');
    setTimeout(() => $(p || pend ? 'gcE' : 'gcName').focus(), 0);
  }
  function gcRows(text) {                                                // 붙여넣기: 줄마다 [이름] E N [표고] (탭 · 빈칸 · ; · , 로 나눔)
    const out = [];
    for (const ln of String(text || '').split(/\r?\n/)) {
      let t = ln.trim().split(/[\t ;]+/).filter(Boolean);
      if (t.length < 2) t = ln.trim().split(',').map((x) => x.trim()).filter(Boolean);
      if (t.length < 2) continue;
      const nums = t.map(gcNum), named = nums[0] == null || (nums.length >= 4 && Math.abs(nums[0]) < 100000 && Math.abs(nums[1]) >= 100000);
      const q = named ? nums.slice(1) : nums;
      if (q[0] == null || q[1] == null) continue;
      out.push({ name: named ? t[0] : '', E: q[0], N: q[1], Z: q.length > 2 ? q[2] : null });
    }
    return out;
  }
  function gcOk() {
    const many = $('gcManyL').hidden ? [] : gcRows($('gcMany').value);
    let rows = many;
    if (!rows.length) {
      const E = gcNum($('gcE').value), N = gcNum($('gcN').value), zt = $('gcZ').value.trim(), Z = zt === '' ? null : gcNum(zt);
      if (E == null || N == null) { $('gcMsg').textContent = '동쪽 E · 북쪽 N 숫자'; return; }
      if (zt !== '' && Z == null) { $('gcMsg').textContent = '표고 숫자'; return; }
      rows = [{ name: $('gcName').value.trim(), E: E, N: N, Z: Z }];
    }
    let sw = 0;
    rows.forEach((q) => { const r = gcEN(q.E, q.N); q.E = r[0]; q.N = r[1]; if (r[2]) sw++; });
    const farAll = rows.filter((q) => Math.abs(q.E - ORG[0]) > 20000 || Math.abs(q.N - ORG[1]) > 20000).length;
    if (farAll) { $('gcMsg').textContent = '모델에서 20 km 넘게 먼 좌표 ' + farAll + '개 · 좌표계 (' + (P.crs || '') + ') 확인'; return; }
    if (GC.edit >= 0 && CK.pts[GC.edit]) Object.assign(CK.pts[GC.edit], { name: rows[0].name || CK.pts[GC.edit].name, E: rows[0].E, N: rows[0].N, Z: rows[0].Z });
    else rows.forEach((q) => CK.pts.push({ name: q.name || 'P' + (CK.pts.length + 1), E: q.E, N: q.N, Z: q.Z, m: GC.pend && rows.length === 1 ? GC.pend.slice() : null }));
    GC.pend = null;
    CK.active = CK.pts.findIndex((p) => !p.m);
    dlgClose(); ckBuild(); ckShow(); gcSave();
    if (CK.active >= 0) { V.tgt = ckRel(CK.pts[CK.active]); V.d = Math.min(V.d, 60); redraw(); }
    toast((rows.length > 1 ? '측점 ' + rows.length + '개' : '측점 넣음') + (sw ? ' · 동 · 북 바꿔 읽음 ' + sw + '개' : '') + (CK.active >= 0 ? ' · 3D 에서 그 자리 누르기' : ''));
  }
  // 맞춤: only = 이동만. 돌려줌 = { s, rot (rad), pivot, d, n, T (점 → 보정한 점), h0 · h1 (평면 RMSE 전 · 후), v0 · v1 (높이), full, bad }
  function gcFit(only) {
    const ps = CK.pts.filter((p) => p.m), n = ps.length;
    if (!n) return null;
    const mean = (a) => a.reduce((x, y) => x + y, 0) / a.length, rms = (a) => (a.length ? Math.sqrt(a.reduce((x, y) => x + y * y, 0) / a.length) : null);
    const cm = [mean(ps.map((p) => p.m[0])), mean(ps.map((p) => p.m[1]))], cg = [mean(ps.map((p) => p.E)), mean(ps.map((p) => p.N))];
    let a = 0, b = 0, v = 0;
    for (const p of ps) { const mx = p.m[0] - cm[0], my = p.m[1] - cm[1], gx = p.E - cg[0], gy = p.N - cg[1]; a += mx * gx + my * gy; b += mx * gy - my * gx; v += mx * mx + my * my; }
    const full = !only && n >= 3 && v / n > 25;                          // 3 점 이상 + 점들이 평균 5 m 넘게 흩어짐
    const sc = full ? Math.hypot(a, b) / v : 1, th = full ? Math.atan2(b, a) : 0, c = Math.cos(th), sn = Math.sin(th);
    const zs = ps.filter((p) => p.Z != null), pz = mean((zs.length ? zs : ps).map((p) => p.m[2])), dz = zs.length ? mean(zs.map((p) => p.Z)) - pz : 0;
    const pivot = [cm[0], cm[1], pz], d = [cg[0] - cm[0], cg[1] - cm[1], dz];
    const T = (q) => [pivot[0] + sc * (c * (q[0] - pivot[0]) - sn * (q[1] - pivot[1])) + d[0], pivot[1] + sc * (sn * (q[0] - pivot[0]) + c * (q[1] - pivot[1])) + d[1], pivot[2] + sc * (q[2] - pivot[2]) + d[2]];
    const after = ps.map((p) => T(p.m));
    return { s: sc, rot: th, pivot: pivot, d: d, n: n, T: T, full: full, bad: full && (Math.abs(sc - 1) > 0.01 || Math.abs(th) > Math.PI / 180),
      h0: rms(ps.map((p) => Math.hypot(p.m[0] - p.E, p.m[1] - p.N))), h1: rms(ps.map((p, i) => Math.hypot(after[i][0] - p.E, after[i][1] - p.N))),
      v0: rms(zs.map((p) => p.m[2] - p.Z)), v1: rms(ps.map((p, i) => (p.Z != null ? after[i][2] - p.Z : null)).filter((x) => x != null)) };
  }
  function gcState() {
    const hh = HOST(), can = !!hh && typeof hh.gcp_apply === 'function', F = gcFit(!GC.rerun), fx = $('ckFix'), bt = $('ckFit');
    if (!fx || !bt) return;
    setOn($('ckPick'), GC.arm);
    bt.disabled = !can || !F || F.bad || TB.id != null;
    if (!F) { fx.textContent = GC.fix ? (GC.fix.auto && !GC.fix.n ? '높이만 지형에 대략 맞춤 (' + (GC.fix.t[2] >= 0 ? '+' : '') + Number(GC.fix.t[2]).toFixed(1) + ' m)' : '보정 적용됨') : ''; return; }
    const mv = Math.hypot(F.d[0], F.d[1]);
    fx.textContent = F.bad ? '점 다시 확인 · 크기 ' + F.s.toFixed(4) + ' · 회전 ' + (F.rot * 180 / Math.PI).toFixed(2) + '°'
      : (F.full ? '이동 ' + mv.toFixed(3) + ' · 회전 ' + (F.rot * 180 / Math.PI).toFixed(3) + '° · 크기 ' + F.s.toFixed(5) : '이동 ' + mv.toFixed(3) + (GC.rerun ? '' : ' (이동만)')) + ' · 높이 ' + (F.d[2] >= 0 ? '+' : '') + F.d[2].toFixed(3) + ' m → 평면 ' + F.h1.toFixed(3) + (F.v1 != null ? ' · 높이 ' + F.v1.toFixed(3) : '');
  }
  // 그린 것 옮기기: 관 = «새 관» 레이어 (관로 좌표 = 실제 − 관로 원점) · 부지 · 도로 = SHP 로 불러온 것 (shp 표시) 빼고 (도면 좌표)
  function gcMoveUser(F) {
    let np = 0, ns = 0;
    const Pp = window.RV_PIPES;
    if (Pp && Array.isArray(Pp.lines) && Array.isArray(Pp.layers)) {
      const rs = [];
      Pp.lines.forEach((raw, src) => {
        const ly = raw && Pp.layers[raw.layer];
        if (!raw || !Array.isArray(raw.pts) || !raw.pts.length || !ly || ly.name !== '새 관') return;
        const before = JSON.stringify(raw);
        raw.pts = raw.pts.map((q) => { const z = isNum(q[2]) ? Number(q[2]) : null, t = F.T([q[0] + PO.E, q[1] + PO.N, z == null ? F.pivot[2] : z]); return [round(t[0] - PO.E, 3), round(t[1] - PO.N, 3), z == null ? null : round(t[2], 3)].concat(q.slice(3)); });
        rs.push({ src: src, before: before, after: JSON.stringify(raw) }); np++;
      });
      if (rs.length) { lines = buildLines(Pp); pipeGen++; edCommitN(rs); }
    }
    GD.sites.forEach((st) => {
      if (st.shp || !Array.isArray(st.pts)) return;
      const tz = (z) => (isNum(z) ? round(F.T([F.pivot[0], F.pivot[1], Number(z)])[2], 3) : z);
      st.pts = st.pts.map((q) => { const t = F.T([q[0], q[1], F.pivot[2]]); return [round(t[0], 3), round(t[1], 3)].concat(q.slice(2)); });
      if (st.kind === 'road') { if (Array.isArray(st.zs)) st.zs = st.zs.map(tz); st.z0 = tz(st.z0); st.z1 = tz(st.z1); } else st.el = tz(st.el);
      st.v = (st.v || 0) + 1; ns++;
    });
    if (ns) gdChanged();
    return { pipes: np, sites: ns };
  }
  function gcApply() {
    const hh = HOST();
    if (!hh || typeof hh.gcp_apply !== 'function') { toast('프로그램에서만'); return; }
    if (TB.id != null) { toast('다른 일 하는 중'); return; }
    const F = gcFit(!GC.rerun);
    if (!F || F.bad) return;
    const body = { s: F.s, rot_deg: F.rot * 180 / Math.PI, pivot: F.pivot, d: F.d, n: F.n, rms0: F.h0, rms1: F.h1, pts: CK.pts.map((p) => ({ name: p.name, E: p.E, N: p.N, Z: p.Z, m: p.m })) };
    const after = (r) => {
      if (!r || r.ok === false) return r;
      const mv = gcMoveUser(F);
      CK.pts.forEach((p) => { if (p.m) p.m = F.T(p.m); });
      GC.fix = { s: F.s }; gcSave(); ckRender();
      toast('보정 적용' + (mv.pipes || mv.sites ? ' · 그린 관 ' + mv.pipes + ' · 부지 · 도로 ' + mv.sites + ' 같이 옮김' : ''));
      return r;
    };
    toast('GCP 보정 · ' + F.n + '점 · ' + (GC.rerun ? '결과물 다시 만듦 (몇 분)' : '이동만 바로'), () => {
      if (GC.rerun) { tbJob('gcp', () => call('gcp_apply', body).then(after)); return; }
      call('gcp_apply', body).then((r) => {
        if (!r || r.ok === false) { toast((r && r.msg) || '보정 못 함'); return; }
        after(r);
        Promise.all([TB.flush(), gdFlush()]).then(() => setTimeout(() => location.reload(), 600));
      });
    }, '적용');
  }
  $('ckAdd').addEventListener('click', () => { GC.arm = false; gcOpen(-1); });
  $('ckPick').addEventListener('click', () => { GC.arm = !GC.arm; if (GC.arm) CK.active = -1; ckRender(); redraw(); });
  $('ckFile').addEventListener('click', async () => { if (await ckLoad()) { ckShow(); gcSave(); } });
  $('ckFit').addEventListener('click', gcApply);
  $('gcGo').addEventListener('click', gcOk);
  ['gcName', 'gcE', 'gcN', 'gcZ'].forEach((id) => $(id).addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); gcOk(); } else if (e.key === 'Escape') { e.preventDefault(); dlgClose(); } }));
  window.__ckApi = { gc: GC, fit: gcFit, open: gcOpen, ok: gcOk, rows: gcRows, move: gcMoveUser, set: (pts) => { CK.pts = pts.map((q) => ({ name: q.name, E: q.E, N: q.N, Z: q.Z, m: null })); CK.active = 0; ckBuild(); $('ck').style.display = 'flex'; ckRender(); redraw(); }, measure: (p) => ckMeasure({ p }), CK };

  // ---------------------------------------------------------------- 재기 · 새 관 그리기 · 잘라내기 경계 (JACK 1126 · 오른쪽 메뉴에서 시작)
  // MS.pts = 세계 점 (매핑 원점 기준 · z = 표고 − 원점 표고). dist = 거리 (평면 · 경사) · area = 면적 (평면) · height = 높이 차 ·
  // prof = 지형 단면 (땅 = dem.js · 3D 모델 면 = 위에서 본 띠 그리기) · pipe = 새 관 (끝나면 관경 · 관종 · 이름 창) · crop = 잘라내기 경계.
  // 점 찍기 = 누르기 · 끝 = 두 번 누르기 · Enter · Esc = 취소 · Backspace = 마지막 점 빼기. 결과 칸은 [지우기] 까지 남음.
  // ng = 땅 아님 다각형 (여러 개 · 닫으면 NG.draft 로 · [적용] = 지금 것 + 새 것 → nonground_set)
  const MS = { kind: '', pts: [], hov: null, done: false, drag: -1, dg: null, rect: false, rNew: false, res: null, prof: null };
  // 땅 아님 (JACK 1126 · 프로그램 안에서만): polys = 지정된 것 (도면 좌표 [[E, N], …]) · draft = 새로 그린 것 (세계 점) · sel = 지우려고 고른 것
  const NG = { polys: [], got: false, draft: [], sel: -1, selT: 0 };
  const MS_TIP = { dist: '거리 · 점 찍기 · 두 번 누르기 · Enter · Space = 끝', area: '면적 · 점 찍기 · 두 번 누르기 · Enter · Space = 닫기',
    height: '높이 차 · 두 점', prof: '지형 단면 · 두 점', pipe: '새 관 · 점 찍기 · 두 번 누르기 · Enter · Space = 끝', grade: '부지 · 점 찍기 · 두 번 누르기 · Enter · Space = 닫기', road: '도로 중심선 · 점 찍기 · 두 번 누르기 · Enter · Space = 끝',
    aia: 'AI 구조물 직접 추가 · 둘레 점 찍기 · 두 번 누르기 · Enter · Space = 닫기', ail: 'AI 구조물 직접 추가 · 선 따라 점 찍기 · 두 번 누르기 · Enter · Space = 끝' };
  const MS_COL = { dist: '#facc15', area: '#facc15', height: '#facc15', prof: '#facc15', pipe: '#a3e635', crop: '#f87171', ng: '#f87171', grade: '#f5a524', road: '#f5a524', aia: '#14b8a6', ail: '#14b8a6' };
  const fM = (v) => v.toFixed(2) + ' m';
  const fA = (v) => v.toLocaleString('ko-KR', { minimumFractionDigits: 1, maximumFractionDigits: 1 }) + ' m²';
  const msBox = $('msBox'), msChip = $('msChip');
  function msStart(kind, w) {
    if (WLK.on || WLK.arm) wkStop();
    msClear();
    if (ED.on) edMode(false);
    shCancel(); cardHide();
    MS.kind = kind; MS.pts = w ? [w.slice()] : []; MS.done = false; MS.hov = null; MS.drag = -1; MS.rect = false;
    cv.classList.add('pick');
    msUI(); redraw();
  }
  function msClear() {
    if (!MS.kind) return;
    MS.kind = ''; MS.pts = []; MS.hov = null; MS.done = false; MS.drag = -1; MS.dg = null; MS.res = null; MS.prof = null; MS.snap = null;
    NG.draft = [];
    cv.classList.remove('pick');
    msUI(); redraw();
  }
  // 화면 → 세계 점: 3D 모델 면 · 잘라내기는 모델 밖이면 지금 높이 수평면
  function rayZ(x, y, z) {
    const vw = vwNow(), nx = (x - vw.w / 2) / (vw.w / 2), ny = (vw.h / 2 - y) / (vw.h / 2);
    const d = [0, 1, 2].map((i) => vw.f[i] + nx * vw.tanH * vw.r[i] + ny * vw.tanV * vw.u[i]);
    if (Math.abs(d[2]) < 1e-9) return null;
    const t = (z - vw.E[2]) / d[2];
    return t > 0 ? [vw.E[0] + t * d[0], vw.E[1] + t * d[1], z] : null;
  }
  function msPoint(x, y) {
    const h = pickAt(x, y);
    if (h) return h.p.slice();
    return MS.kind === 'crop' || MS.kind === 'ng' ? rayZ(x, y, MS.pts.length ? MS.pts[MS.pts.length - 1][2] : V.tgt[2]) : null;
  }
  const wScr = (p) => toScr(p[0] - TX, p[1] - TY, p[2] - TZ);
  // 새 관 그리기 스냅 (JACK 1127 «기존 관 위에 스냅 · 다른 관 끝부분도 스냅 · 연속으로 이어 그리기»): 화면 (x, y) →
  //   다른 관 끝점 14 px 안 (가장 먼저) = kind 'end' · 꼭짓점 12 px 안 · 관 위 12 px 안 = kind 'mid' (분기) · 땅 위 선 · 관 중심 둘 다 봄
  //   → { kind, src, k | pk, end (0 = 처음 · 1 = 끝), e, n, zc (그 자리 관 중심 높이 · zcAt 보간), w (세계 점), name } · 없으면 null
  function snapAt(x, y) {
    if (!S.pipes || !lines.length) return null;
    vwNow();
    const sd = (L, k) => {
      let d = Infinity;
      for (const z of [gAt(L, k), zcAt(L, k)]) { const s = toScr(L.pts[k * 3], L.pts[k * 3 + 1], z); if (s) d = Math.min(d, Math.hypot(s[0] - x, s[1] - y)); }
      return d;
    };
    let best = null, bd = 14;
    for (const L of lines) { const c = L.pts.length / 3; [0, c - 1].forEach((k, end) => { const d = sd(L, k); if (d < bd) { bd = d; best = { kind: 'end', src: L.src, k: k, end: end }; } }); }
    if (!best) { bd = 12; for (const L of lines) for (const k of L.ctrl) { const d = sd(L, k); if (d < bd) { bd = d; best = { kind: 'mid', src: L.src, k: k }; } } }
    if (!best) { bd = 12; for (const L of lines) { const r = viewPick(L, x, y); if (r && r.de <= bd) { bd = r.de; best = { kind: 'mid', src: L.src, pk: { k: r.k, t: r.t } }; } } }
    if (!best) return null;
    const L = lines.find((q) => q.src === best.src);
    let e, n, zc;
    if (best.pk) {
      const k = best.pk.k, t = best.pk.t, p = pickPoint(L, best.pk);
      e = p[0]; n = p[1]; zc = zcAt(L, k) + (zcAt(L, k + 1) - zcAt(L, k)) * t;
    } else { e = L.pts[best.k * 3]; n = L.pts[best.k * 3 + 1]; zc = zcAt(L, best.k); }
    return Object.assign(best, { e: e, n: n, zc: zc, w: [e + TX, n + TY, zc + TZ], name: L.base || L.label || dTxt(L.dia) });
  }
  // 끝점에서 시작한 새 관 = 그 관에 이어 붙임 (같은 줄이 늘어남 · 관경 · 관종 · 이름 그대로 · 처음 쪽이면 앞에 붙이고 가시설 · 하천 측점을 늘어난 만큼 밈)
  function npExtend(sn) {
    const Pp = window.RV_PIPES, raw = Pp && Array.isArray(Pp.lines) ? Pp.lines[sn.src] : null, L = lines.find((q) => q.src === sn.src);
    if (!raw || !L || MS.pts.length < 2) { msClear(); return; }
    const before = JSON.stringify(raw), cp = ctrlPts(raw), hz = raw.hasZ === true, end = sn.end === 1, kE = end ? L.pts.length / 3 - 1 : 0, dEnd = gAt(L, kE) - zcAt(L, kE);   // 이어 그린 점 = 그 끝과 같은 중심 깊이
    const add = MS.pts.slice(1).map((p) => {
      const e = p[0] - TX, n = p[1] - TY;
      let z = null;
      if (hz) { if (p.sn) z = p.sn.zc; else { const g = groundAt(e, n); z = (Number.isFinite(g) ? g : H0) - dEnd; } }
      return [e, n, z];
    });
    { const P0 = end ? cp[cp.length - 1] : cp[0], q = [P0].concat(add); teeStubs(q, [null].concat(MS.pts.slice(1).map((p) => p.sn || null)), L.dia, sn.src); add.splice(0, add.length, ...q.slice(1)); }
    let prev = end ? cp[cp.length - 1] : cp[0], addL = 0;
    add.forEach((q) => { addL += Math.hypot(q[0] - prev[0], q[1] - prev[1]); prev = q; });
    if (end) cp.push(...add); else cp.unshift(...add.reverse());
    if (!end) ['shore', 'river'].forEach((key) => { if (Array.isArray(raw[key])) raw[key] = raw[key].map((q) => (q && isNum(q.a) && isNum(q.b) ? Object.assign({}, q, { a: round(+q.a + addL, 2), b: round(+q.b + addL, 2) }) : q)); });
    edRebuild(raw, cp);
    edPut(sn.src);
    edCommit(sn.src, before, JSON.stringify(raw));
    msClear();
    if (!S.pipes) setPipes(true);
    infoUpd(); redraw();
    toast('이어 그리기 · «' + (L.base || L.label || dTxt(L.dia)) + '» +' + addL.toFixed(1) + ' m');
  }
  function msTap(x, y) {
    if (!MS.kind) return false;
    if (MS.done) return MS.kind === 'crop';
    if (MS.kind === 'crop' && MS.rect) return true;                      // 네모 = 누르고 끌기 (msDown · msUp)
    let p = msPoint(x, y);
    // 새 관: 스냅 (snapAt) 된 채 누르면 그 관 위 정확한 자리 (평면 + 그 자리 관 중심 높이) — 관 중간 = 분기 (터파기 띠가 이어짐 · 끝 마구리 없음 · JACK 1127 «기존 관을 찍으면 분기»)
    //   다른 관 끝점 = 첫 점이면 그 관에 이어 그리기 (끝나면 그 관이 늘어남) · 다음 점이면 연결 (그 끝점에 정확히) · Alt = 스냅 끔
    if (MS.kind === 'pipe' && !MS.alt) {
      const sn = snapAt(x, y);
      if (sn) {
        p = sn.w.slice();
        p.sn = { kind: sn.kind, src: sn.src, end: sn.end, zc: sn.zc };
        toast(sn.kind === 'end' ? (MS.pts.length ? '연결 · «' + sn.name + '» 끝' : '이어 그리기 · «' + sn.name + '»') : '분기 · «' + sn.name + '» 에 붙임');
      }
    }
    if (MS.kind === 'road' && !MS.alt) {                                 // 도로: 기존 중심선에 붙음 (끝이 붙으면 삼거리 · 가로지르면 사거리)
      const sn = gdRoadSnap(x, y);
      if (sn) { p = sn.w.slice(); toast(sn.kind === 'end' ? '이어 붙임 · «' + sn.name + '» 끝' : '분기 · «' + sn.name + '» 중심선에 붙임'); }
    }
    if (!p) { toast('모델 위 누르기'); return true; }
    const last = MS.pts[MS.pts.length - 1];
    if (last && Math.hypot(p[0] - last[0], p[1] - last[1], p[2] - last[2]) < 0.01) return true;   // 두 번 누르기의 둘째
    MS.pts.push(p);
    if ((MS.kind === 'height' || MS.kind === 'prof') && MS.pts.length >= 2) { msFinish(); return true; }
    msUI(); redraw();
    return true;
  }
  function msFinish() {
    const k = MS.kind, need = k === 'area' || k === 'crop' || k === 'grade' || k === 'aia' ? 3 : 2;
    if (!k || MS.done) return;
    if (k === 'ng') { ngClose(); return; }                                // 땅 아님: 닫고 다음 다각형
    if (MS.pts.length < need) { toast('점 ' + need + '개 이상'); return; }
    if (k === 'pipe') { const s0 = MS.pts[0].sn; NP.ext = s0 && s0.kind === 'end' ? s0 : null; npShow(); return; }   // 끝점에서 시작 = 이어 그리기 — 창은 새 관과 같게 (JACK 1215) · 관경 · 관종이 같으면 그 관이 늘어나고 다르면 새 관 + 편락관
    if (k === 'grade') { gdFromMs(); return; }                            // 부지정지: 닫으면 새 부지
    if (k === 'aia' || k === 'ail') { aiFromMs(); return; }              // AI 구조물 그려서 추가 (JACK 1216)
    if (k === 'road') { gdRoadFromMs(); return; }                         // 도로: 끝내면 새 도로 (중심선)
    MS.done = true; MS.hov = null;
    if (k !== 'crop') cv.classList.remove('pick');
    if (k === 'prof') MS.prof = profGet(MS.pts[0], MS.pts[1]);
    msUI(); redraw();
  }
  function msBack() {
    if (!MS.kind || MS.done) return;
    if (MS.kind === 'ng' && !MS.pts.length && NG.draft.length) { MS.pts = NG.draft.pop(); msUI(); redraw(); return; }   // 닫은 것 다시 열기
    if (!MS.pts.length) return;
    MS.pts.pop(); msUI(); redraw();
  }
  function msCalc() {
    const Pp = MS.pts, n = Pp.length, r = { segs: [], plan: 0, slope: 0, area: 0, perim: 0, n: n };
    for (let i = 1; i < n; i++) {
      const a = Pp[i - 1], b = Pp[i], pl = Math.hypot(b[0] - a[0], b[1] - a[1]), dz = b[2] - a[2];
      r.segs.push([pl, Math.hypot(pl, dz), dz]); r.plan += pl; r.slope += Math.hypot(pl, dz);
    }
    if (n >= 3) {
      let a = 0;
      for (let i = 0, j = n - 1; i < n; j = i++) a += (Pp[j][0] + Pp[i][0]) * (Pp[j][1] - Pp[i][1]);
      r.area = Math.abs(a / 2);
      r.perim = r.plan + Math.hypot(Pp[0][0] - Pp[n - 1][0], Pp[0][1] - Pp[n - 1][1]);
    }
    return r;
  }
  function msUI() {
    const k = MS.kind, crop = k === 'crop', ng = k === 'ng', red = crop || ng;
    document.querySelectorAll('[data-ms]').forEach((b) => setOn(b, b.dataset.ms === k));   // 재기 · 직접 그리기 단추 (오른쪽 칸)
    setOn($('tbCut'), crop); setOn($('ngDraw'), ng);
    document.body.classList.toggle('msOn', !!k && !MS.done || crop);
    msChip.classList.toggle('show', !!k && (!MS.done || crop));
    msChip.classList.toggle('crop', red);
    $('msSeg').hidden = !crop;
    setOn($('msRect'), crop && MS.rect); setOn($('msPoly'), crop && !MS.rect);
    const n = MS.pts.length, nd = NG.draft.length;
    let tip = MS_TIP[k] || '';
    if (k === 'height' || k === 'prof') tip += n ? ' · 둘째 점' : ' · 첫 점';
    if (crop) tip = MS.done ? '점 끌어 고치기 · 적용 = 결과물 다시 만듦 (394장 3~5분 · 1.0.15 이전 프로젝트는 질감도 다시라 더 걸림)' : MS.rect ? (n ? '맞은 구석 누르기 · 끌기' : '두 구석 끌기') : '점 찍기 · 두 번 누르기 · Enter · Space = 닫기 · 점 끌어 고치기';
    if (ng) tip = n ? '땅 아님 · 점 찍기 · 두 번 누르기 · Enter · Space = 닫기' : nd ? '새 땅 아님 ' + nd + '곳 · 또 그리기 · 점 끌어 고치기 · 적용 = DTM 다시 만듦 (약 3분)' : '땅 아님 · 건물 둘레 점 찍기 · 두 번 누르기 · Enter · Space = 닫기';
    $('msTip').textContent = tip;
    const end = $('msEnd');
    end.hidden = k === 'height' || k === 'prof';
    end.textContent = red ? '적용' : '끝';
    end.disabled = crop ? !MS.done : ng ? !(nd || n >= 3) : n < (k === 'area' || k === 'grade' || k === 'aia' ? 3 : 2);
    msChip.dataset.kind = k; msChip.dataset.n = String(n); msChip.dataset.nd = String(nd);
    // 결과 칸
    const show = !!k && k !== 'pipe' && k !== 'grade' && k !== 'road' && k !== 'aia' && k !== 'ail' && !red && n >= (k === 'area' ? 3 : 2);
    msBox.hidden = !show;
    msBox.dataset.kind = show ? k : '';
    if (!show) { MS.res = null; return; }
    const r = MS.res = msCalc();
    msBox.classList.toggle('wide', k === 'prof');
    $('msTitle').textContent = { dist: '거리', area: '면적', height: '높이 차', prof: '지형 단면' }[k];
    const segs = $('msSegs'), svg = $('msSvg');
    segs.textContent = ''; svg.toggleAttribute('hidden', true);                 // SVG 는 .hidden 속성이 없음 → 글자 속성으로
    let rows = [];
    if (k === 'dist') {
      rows = [['plan', '평면 길이', r.plan, fM(r.plan)], ['slope', '경사 길이', r.slope, fM(r.slope)], ['n', '마디', r.segs.length, r.segs.length + '개']];
      if (r.segs.length > 1) {
        ['', '평면', '경사'].forEach((t) => { const s = document.createElement('span'); s.className = 'h'; s.textContent = t; segs.appendChild(s); });
        r.segs.forEach((g, i) => [String(i + 1), fM(g[0]), fM(g[1])].forEach((t, j) => { const s = document.createElement('span'); if (!j) s.className = 'h'; s.textContent = t; segs.appendChild(s); }));
      }
    } else if (k === 'area') {
      rows = [['area', '평면 면적', r.area, fA(r.area)], ['perim', '둘레', r.perim, fM(r.perim)], ['n', '점', n, n + '개']];
    } else {
      const a = MS.pts[0], b = MS.pts[1], g = r.segs[0], gr = g[0] > 0.01 ? g[2] / g[0] * 100 : NaN;
      rows = [['dz', '표고 차', g[2], (g[2] >= 0 ? '+' : '') + fM(g[2])], ['plan', '평면 거리', g[0], fM(g[0])],
        ['grade', '기울기', gr, Number.isFinite(gr) ? (gr >= 0 ? '+' : '') + gr.toFixed(1) + ' %' : '-'],
        ['za', 'A 표고', a[2] + H0, elTxt(a[2] + H0)], ['zb', 'B 표고', b[2] + H0, elTxt(b[2] + H0)]];
      if (k === 'prof') { rows = [rows[1], rows[0], rows[3], rows[4]]; rows[0] = ['len', '길이', g[0], fM(g[0])]; if (MS.prof) { svg.toggleAttribute('hidden', false); profSvg(svg, MS.prof); } }
    }
    kvRows($('msRows'), rows, 'ms_');
  }
  $('msEnd').addEventListener('click', () => { if (MS.kind === 'crop') crApply(); else if (MS.kind === 'ng') ngApply(); else msFinish(); });
  $('msX').addEventListener('click', msClear);
  $('msClr').addEventListener('click', msClear);
  // 지형 단면: 땅 (dem.js · 매끈한 땅 DTM) + 3D 모델 면 (위에서 본 가장 높은 면 · 두 점 사이 띠 1 화소 줄 그리기)
  function profModel(a, b, n) {
    if (!mesh || !fext) return null;
    const L = Math.hypot(b[0] - a[0], b[1] - a[1]);
    if (!(L > 0.01)) return null;
    const ux = (b[0] - a[0]) / L, uy = (b[1] - a[1]) / L, vx = -uy, vy = ux, hw = 0.05;
    const zlo = mesh.meta.min[2] - 5, zhi = mesh.meta.max[2] + 5, zr = zhi - zlo;
    const fb = gl.createFramebuffer(), tx = gl.createTexture(), dp = gl.createRenderbuffer();
    gl.bindTexture(gl.TEXTURE_2D, tx); gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA32F, n, 1, 0, gl.RGBA, gl.FLOAT, null);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
    gl.bindRenderbuffer(gl.RENDERBUFFER, dp); gl.renderbufferStorage(gl.RENDERBUFFER, gl.DEPTH_COMPONENT24, n, 1);
    gl.bindFramebuffer(gl.FRAMEBUFFER, fb); gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, tx, 0);
    gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.RENDERBUFFER, dp);
    gl.viewport(0, 0, n, 1);
    gl.colorMask(true, true, true, true); gl.depthMask(true);
    gl.clearBufferfv(gl.COLOR, 0, [0, 0, 0, -1]); gl.clear(gl.DEPTH_BUFFER_BIT);
    gl.enable(gl.DEPTH_TEST); gl.depthFunc(gl.LESS); gl.disable(gl.BLEND); gl.disable(gl.STENCIL_TEST); gl.disable(gl.CULL_FACE);
    // x = 측점 (0 ~ L → −1 ~ 1) · y = 선에서 옆 (±hw) · 깊이 = 높은 면이 앞 (hmSync 와 같음)
    const M = [2 * ux / L, vx / hw, 0, 0, 2 * uy / L, vy / hw, 0, 0, 0, 0, -2 / zr, 0,
      -2 * (ux * a[0] + uy * a[1]) / L - 1, -(vx * a[0] + vy * a[1]) / hw, (zlo + zhi) / zr, 1];
    gl.useProgram(PICK.p); gl.uniformMatrix4fv(PICK.u.M, false, M); gl.uniform1f(PICK.u.id, 0);
    for (const p of mesh.parts) { gl.bindVertexArray(p.vao); gl.drawArrays(gl.TRIANGLES, 0, p.n); }
    const px = new Float32Array(n * 4);
    gl.readPixels(0, 0, n, 1, gl.RGBA, gl.FLOAT, px);
    gl.bindFramebuffer(gl.FRAMEBUFFER, null); gl.bindVertexArray(null);
    gl.deleteFramebuffer(fb); gl.deleteTexture(tx); gl.deleteRenderbuffer(dp);
    const out = new Array(n);
    for (let i = 0; i < n; i++) out[i] = px[i * 4 + 3] < 0 ? NaN : px[i * 4 + 2] + H0;
    redraw();
    return out;
  }
  function profGet(a, b) {
    const L = Math.hypot(b[0] - a[0], b[1] - a[1]), n = clamp(Math.ceil(L / 0.1), 2, 1024), s = [], dtm = [], e = [], nn = [];
    for (let i = 0; i < n; i++) {
      const t = (i + 0.5) / n, x = a[0] + (b[0] - a[0]) * t, y = a[1] + (b[1] - a[1]) * t;
      s.push(t * L); e.push(x + ORG[0]); nn.push(y + ORG[1]); dtm.push(demAt(x, y));
    }
    return { L: L, s: s, e: e, n: nn, dtm: dtm, mdl: profModel(a, b, n) || dtm.map(() => NaN), za: a[2] + H0, zb: b[2] + H0 };
  }
  function profSvg(svg, pr) {
    const W = 400, H = 210, pl = 50, prr = 12, pt = 24, pb = 24;
    let z0 = Infinity, z1 = -Infinity;
    for (const v of pr.dtm.concat(pr.mdl)) if (Number.isFinite(v)) { if (v < z0) z0 = v; if (v > z1) z1 = v; }
    svg.dataset.n = String(pr.s.length);
    if (!(z1 >= z0)) { svg.innerHTML = '<text x="200" y="105" text-anchor="middle" fill="#8b8b8b" font-size="12">높이 자료 없음</text>'; return; }
    const pad = Math.max(0.4, (z1 - z0) * 0.12); z0 -= pad; z1 += pad;
    const X = (s) => pl + s / pr.L * (W - pl - prr), Y = (z) => pt + (z1 - z) / (z1 - z0) * (H - pt - pb);
    const n1 = (v) => v.toFixed(1);
    const nice = (span, k) => { const raw = span / k, p = Math.pow(10, Math.floor(Math.log10(raw))), m = raw / p; return (m < 1.5 ? 1 : m < 3.5 ? 2 : m < 7.5 ? 5 : 10) * p; };
    const txt = (x, y, t, an, col) => '<text x="' + n1(x) + '" y="' + n1(y) + '" text-anchor="' + (an || 'middle') + '" fill="' + (col || '#8b8b8b') + '" font-size="10.5" font-weight="600">' + t + '</text>';
    let s = '';
    const dz = nice(z1 - z0, 4), dsx = nice(pr.L, 5);
    for (let z = Math.ceil(z0 / dz) * dz; z <= z1; z += dz) s += '<line x1="' + pl + '" x2="' + (W - prr) + '" y1="' + n1(Y(z)) + '" y2="' + n1(Y(z)) + '" stroke="#2c2c2c" stroke-width="1"/>' + txt(pl - 5, Y(z) + 3.5, z.toFixed(dz < 1 ? 1 : 0), 'end');
    for (let d = 0; d <= pr.L + 1e-6; d += dsx) s += '<line x1="' + n1(X(d)) + '" x2="' + n1(X(d)) + '" y1="' + pt + '" y2="' + (H - pb) + '" stroke="#2c2c2c" stroke-width="1"/>' + txt(X(d), H - pb + 14, d.toFixed(dsx < 1 ? 1 : 0));
    const runs = (arr) => { const out = []; let cur = []; arr.forEach((v, i) => { if (Number.isFinite(v)) cur.push([X(pr.s[i]), Y(v)]); else if (cur.length) { out.push(cur); cur = []; } }); if (cur.length) out.push(cur); return out; };
    const path = (rs) => rs.map((r) => 'M' + r.map((q) => n1(q[0]) + ' ' + n1(q[1])).join('L')).join('');
    const gr = runs(pr.dtm), md = runs(pr.mdl);
    for (const r of gr) s += '<path d="M' + n1(r[0][0]) + ' ' + (H - pb) + 'L' + r.map((q) => n1(q[0]) + ' ' + n1(q[1])).join('L') + 'L' + n1(r[r.length - 1][0]) + ' ' + (H - pb) + 'Z" fill="#5a4330" fill-opacity="0.85"/>';
    if (md.length) s += '<path d="' + path(md) + '" fill="none" stroke="#5fb3ff" stroke-width="1.3" stroke-linejoin="round"/>';
    if (gr.length) s += '<path d="' + path(gr) + '" fill="none" stroke="#f0dfae" stroke-width="1.7" stroke-linejoin="round"/>';
    s += txt(X(0) + 2, pt - 8, 'A', 'start', '#e9e9e9') + txt(X(pr.L) - 2, pt - 8, 'B', 'end', '#e9e9e9');
    s += '<rect x="' + (pl + 22) + '" y="' + (pt - 14) + '" width="12" height="3" fill="#f0dfae"/>' + txt(pl + 38, pt - 9.5, '땅 (DTM)', 'start') +
      '<rect x="' + (pl + 110) + '" y="' + (pt - 14) + '" width="12" height="3" fill="#5fb3ff"/>' + txt(pl + 126, pt - 9.5, '3D 모델 면', 'start') + txt(pl - 5, pt - 9.5, 'EL', 'end') + txt(W - prr, H - 6, 'm', 'end');
    svg.setAttribute('viewBox', '0 0 ' + W + ' ' + H);
    svg.innerHTML = s;
  }
  // 겹쳐 그리기 (overlay 끝에서): 선 · 점 · 글 · 잘라내기 경계 (바깥 어둡게) · 원본 사진 자리
  function wClip(a, b) {
    const ca = camc(a[0] - TX, a[1] - TY, a[2] - TZ), cb = camc(b[0] - TX, b[1] - TY, b[2] - TZ);
    if (ca[2] < NEAR && cb[2] < NEAR) return null;
    const at = (t) => ca.map((v, i) => v + (cb[i] - v) * t);
    const A = ca[2] < NEAR ? at((NEAR - ca[2]) / (cb[2] - ca[2])) : ca, B = cb[2] < NEAR ? at((NEAR - ca[2]) / (cb[2] - ca[2])) : cb;
    return [scr(A), scr(B)];
  }
  function msTag(text, x, y, col) {
    ov.font = '600 12px Malgun Gothic, Segoe UI, sans-serif'; ov.textAlign = 'center'; ov.textBaseline = 'middle';
    const tw = ov.measureText(text).width + 16, th = 20, bx = clamp(x - tw / 2, 4, VW.w - tw - 4), by = clamp(y - th / 2, 4, VW.h - th - 4);
    roundRect(ov, bx, by, tw, th, 10); ov.fillStyle = 'rgba(12, 14, 20, 0.86)'; ov.fill();
    if (col) { ov.strokeStyle = col; ov.lineWidth = 1.2; ov.stroke(); }
    ov.fillStyle = '#fff'; ov.fillText(text, bx + tw / 2, by + th / 2 + 0.5);
  }
  function msLine(a, b, col, dash) {
    const s = wClip(a, b);
    if (!s) return null;
    ov.setLineDash(dash ? [6, 5] : []);
    ov.beginPath(); ov.moveTo(s[0][0], s[0][1]); ov.lineTo(s[1][0], s[1][1]);
    ov.strokeStyle = PIN_DARK; ov.lineWidth = 5; ov.stroke();
    ov.strokeStyle = col; ov.lineWidth = 2.2; ov.stroke();
    ov.setLineDash([]);
    return s;
  }
  function msDot(p, col, r) {
    const s = wScr(p);
    if (!s) return;
    ov.beginPath(); ov.arc(s[0], s[1], r || 4.5, 0, 2 * Math.PI);
    ov.fillStyle = col; ov.fill(); ov.strokeStyle = PIN_DARK; ov.lineWidth = 1.6; ov.stroke();
  }
  function cropWorld(pg) { return pg.map((q) => { const x = q[0] - ORG[0], y = q[1] - ORG[1], g = demAt(x, y); return [x, y, Number.isFinite(g) ? g - H0 : V.tgt[2]]; }); }
  function msOverlay() {
    const w = VW.w, h = VW.h;
    if (TB.crop && (MS.kind === 'crop' || !tbBox.hidden)) {             // 지금 잘린 경계 (옅게)
      const c = cropWorld(TB.crop);
      ov.setLineDash([5, 5]); ov.strokeStyle = 'rgba(255, 255, 255, 0.55)'; ov.lineWidth = 1.5;
      c.forEach((p, i) => { const s = wClip(p, c[(i + 1) % c.length]); if (s) { ov.beginPath(); ov.moveTo(s[0][0], s[0][1]); ov.lineTo(s[1][0], s[1][1]); ov.stroke(); } });
      ov.setLineDash([]);
    }
    if (ngShown()) NG.polys.forEach((pg, i) => {                          // 지정된 땅 아님 (붉은 점선 · 고른 것은 진하게)
      const c = cropWorld(pg), sc = c.map(wScr), on = i === NG.sel;
      if (sc.every(Boolean)) {
        ov.beginPath(); sc.forEach((q, j) => (j ? ov.lineTo(q[0], q[1]) : ov.moveTo(q[0], q[1]))); ov.closePath();
        ov.fillStyle = on ? 'rgba(248, 113, 113, 0.34)' : 'rgba(248, 113, 113, 0.1)'; ov.fill();
      }
      ov.setLineDash([6, 4]);
      c.forEach((p, j) => {
        const s = wClip(p, c[(j + 1) % c.length]);
        if (!s) return;
        ov.beginPath(); ov.moveTo(s[0][0], s[0][1]); ov.lineTo(s[1][0], s[1][1]);
        ov.strokeStyle = PIN_DARK; ov.lineWidth = on ? 4.5 : 3.6; ov.stroke();
        ov.strokeStyle = '#f87171'; ov.lineWidth = on ? 2.6 : 1.8; ov.stroke();
      });
      ov.setLineDash([]);
    });
    if (MS.kind === 'ng') NG.draft.forEach((pg) => {                      // 새로 그린 땅 아님 (닫힘 · 아직 적용 전)
      const sc = pg.map(wScr);
      if (sc.every(Boolean)) {
        ov.beginPath(); sc.forEach((q, j) => (j ? ov.lineTo(q[0], q[1]) : ov.moveTo(q[0], q[1]))); ov.closePath();
        ov.fillStyle = 'rgba(248, 113, 113, 0.24)'; ov.fill();
      }
      pg.forEach((p, j) => msLine(p, pg[(j + 1) % pg.length], MS_COL.ng, false));
      pg.forEach((p) => msDot(p, '#ffffff', 5.5));
    });
    if (PH.at && !phBox.hidden) {                                         // 원본 사진 자리
      const s = wScr(PH.at);
      if (s) { ov.beginPath(); ov.arc(s[0], s[1], 9, 0, 2 * Math.PI); ov.strokeStyle = PIN_DARK; ov.lineWidth = 5; ov.stroke(); ov.strokeStyle = CF_RED; ov.lineWidth = 2.5; ov.stroke(); }
    }
    const k = MS.kind;
    if (!k) return;
    const col = MS_COL[k];
    let Pp = MS.pts.slice();
    if (k === 'crop' && MS.rect && !MS.done && Pp.length === 1 && MS.hov) Pp = crRect(Pp[0], MS.hov);
    else if (!MS.done && MS.hov && Pp.length) Pp.push(MS.hov);
    const closed = (k === 'area' || k === 'crop' || k === 'ng' || k === 'grade' || k === 'aia') && Pp.length >= 3;
    if (closed) {
      const sc = Pp.map(wScr);
      if (sc.every(Boolean)) {
        ov.beginPath();
        if (k === 'crop') ov.rect(0, 0, w, h);
        sc.forEach((q, i) => (i ? ov.lineTo(q[0], q[1]) : ov.moveTo(q[0], q[1])));
        ov.closePath();
        ov.fillStyle = k === 'crop' ? 'rgba(0, 0, 0, 0.5)' : k === 'ng' ? 'rgba(248, 113, 113, 0.16)' : k === 'grade' ? 'rgba(245, 165, 36, 0.18)' : k === 'aia' ? 'rgba(20, 184, 166, 0.25)' : 'rgba(250, 204, 21, 0.16)';
        ov.fill('evenodd');
      }
    }
    const nSeg = closed ? Pp.length : Pp.length - 1;
    for (let i = 0; i < nSeg; i++) {
      const a = Pp[i], b = Pp[(i + 1) % Pp.length], s = msLine(a, b, col, !MS.done && (i >= MS.pts.length - 1));
      if (s && k === 'dist') msTag(fM(Math.hypot(b[0] - a[0], b[1] - a[1])), (s[0][0] + s[1][0]) / 2, (s[0][1] + s[1][1]) / 2 - 14);
    }
    if (k === 'height' && Pp.length >= 2) {                               // 세로 · 가로 보조선 + 표고 차 · 기울기
      const a = Pp[0], b = Pp[1], lo = a[2] <= b[2] ? a : b, hi = lo === a ? b : a, c = [lo[0], lo[1], hi[2]];
      msLine(lo, c, '#ffffff', true); msLine(c, hi, '#ffffff', true);
      const s = wClip(a, b), pl = Math.hypot(b[0] - a[0], b[1] - a[1]), dz = b[2] - a[2];
      if (s) msTag('Δ ' + (dz >= 0 ? '+' : '') + fM(dz) + (pl > 0.01 ? ' · ' + (dz / pl * 100).toFixed(1) + ' %' : ''), (s[0][0] + s[1][0]) / 2, (s[0][1] + s[1][1]) / 2 - 16, col);
    }
    if (k === 'prof' && Pp.length >= 2) {
      const s = wClip(Pp[0], Pp[1]);
      if (s) msTag(fM(Math.hypot(Pp[1][0] - Pp[0][0], Pp[1][1] - Pp[0][1])), (s[0][0] + s[1][0]) / 2, (s[0][1] + s[1][1]) / 2 - 16, col);
      const sa = wScr(Pp[0]), sb = wScr(Pp[1]);
      if (sa) msTag('A', sa[0], sa[1] - 18); if (sb) msTag('B', sb[0], sb[1] - 18);
    }
    if (k === 'area' && closed) {
      const sc = Pp.map(wScr).filter(Boolean);
      let A = 0;
      for (let i = 0, j = Pp.length - 1; i < Pp.length; j = i++) A += (Pp[j][0] + Pp[i][0]) * (Pp[j][1] - Pp[i][1]);
      if (sc.length) msTag(fA(Math.abs(A / 2)), sc.reduce((s2, q) => s2 + q[0], 0) / sc.length, sc.reduce((s2, q) => s2 + q[1], 0) / sc.length, col);
    }
    if (k === 'dist' && MS.pts.length >= 3) {
      const r = msCalc(), s = wScr(MS.pts[MS.pts.length - 1]);
      if (s) msTag('합계 ' + fM(r.plan), s[0], s[1] + 22, col);
    }
    MS.pts.forEach((p, i) => msDot(p, i === 0 && closed && !MS.done ? col : '#ffffff', k === 'crop' || k === 'ng' ? 5.5 : 4.5));
    const sn = (k === 'pipe' || k === 'road') && !MS.done ? MS.snap : null, ss = sn ? wScr(sn.w) : null;   // 새 관 스냅: 끝점 = 청록 고리 · 관 위 = 청록 마름모 + 이름표
    if (ss) {
      ov.beginPath();
      if (sn.kind === 'end') ov.arc(ss[0], ss[1], 8, 0, 2 * Math.PI);
      else { ov.moveTo(ss[0], ss[1] - 8); ov.lineTo(ss[0] + 8, ss[1]); ov.lineTo(ss[0], ss[1] + 8); ov.lineTo(ss[0] - 8, ss[1]); ov.closePath(); }
      ov.strokeStyle = PIN_DARK; ov.lineWidth = 5; ov.stroke();
      ov.strokeStyle = PIN2; ov.lineWidth = 2.6; ov.stroke();
      msTag((sn.kind === 'end' ? (MS.pts.length ? '연결 · ' : '이어 그리기 · ') : '분기 · ') + sn.name, ss[0], ss[1] - 24, PIN2);
    }
  }

  // ---------------------------------------------------------------- 잘라내기 (결과물 다듬기 · 오른쪽 메뉴 «여기서부터 잘라내기»): 위에서 보기 · 네모 = 두 구석 끌기 · 다각형 = 점 찍기
  // [적용] → crop_apply({polygon: [[E, N] 도면 좌표 절대값]}) → 진행 → 다시 엶
  function crStart(w) {
    if (!HOST()) { toast('프로그램 안에서만'); return; }
    msStart('crop', null);
    if (V.el <= 80) { V.el = 89.5; setOn($('bTop'), true); }
    if (w) V.tgt = w.slice();
    MS.rect = true;
    MS.pts = w ? [w.slice()] : [];
    if (tbBox.hidden) tbShow(true); else tbCropGet();
    msUI(); redraw();
  }
  function crRect(a, b) {                                              // 화면에 나란한 네모 (지금 방위)
    const az = V.az * D2R, r = [Math.cos(az), Math.sin(az)], u = [-r[1], r[0]];
    const du = (b[0] - a[0]) * r[0] + (b[1] - a[1]) * r[1], dv = (b[0] - a[0]) * u[0] + (b[1] - a[1]) * u[1], z = (a[2] + b[2]) / 2;
    return [[a[0], a[1], z], [a[0] + r[0] * du, a[1] + r[1] * du, z], [b[0], b[1], z], [a[0] + u[0] * dv, a[1] + u[1] * dv, z]];
  }
  function crMode(rect) {
    if (MS.kind !== 'crop') return;
    MS.rect = rect; MS.done = false; MS.hov = null;
    MS.pts = MS.pts.slice(0, 1);
    cv.classList.add('pick');
    msUI(); redraw();
  }
  $('msRect').addEventListener('click', () => crMode(true));
  $('msPoly').addEventListener('click', () => crMode(false));
  function crCross(P) {                                                // 다각형 변끼리 엇갈리면 true (이웃 변은 빼고)
    const n = P.length, cr = (a, b, c) => (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]);
    for (let i = 0; i < n; i++) for (let j = i + 2; j < n; j++) {
      if (i === 0 && j === n - 1) continue;
      const a = P[i], b = P[(i + 1) % n], c = P[j], d = P[(j + 1) % n];
      if (cr(a, b, c) * cr(a, b, d) < 0 && cr(c, d, a) * cr(c, d, b) < 0) return true;
    }
    return false;
  }
  function crApply() {
    if (MS.kind !== 'crop' || !MS.done || MS.pts.length < 3) { toast('경계 먼저'); return; }
    if (crCross(MS.pts)) { toast('경계선이 서로 엇갈림 · 점을 끌어 고치기'); return; }
    const poly = MS.pts.map((p) => [round(p[0] + ORG[0], 3), round(p[1] + ORG[1], 3)]);
    msClear();
    tbJob('crop', () => call('crop_apply', { polygon: poly }));
  }
  // 누르기 (왼쪽): 네모 그리기 · 꼭짓점 끌기 (잘라내기) → true 면 이 누르기는 재기 몫 (돌리기 · 옮기기 안 함)
  function msDown(x, y) {
    if (MS.kind === 'ng') {                                              // 땅 아님: 그리는 것 · 닫은 것 꼭짓점 끌기
      let best = null, bd = 10;
      const chk = (p, o) => { const s = wScr(p); if (s) { const d = Math.hypot(s[0] - x, s[1] - y); if (d < bd) { bd = d; best = o; } } };
      MS.pts.forEach((p, i) => chk(p, { i: i }));
      NG.draft.forEach((pg, d) => pg.forEach((p, i) => chk(p, { d: d, i: i })));
      if (!best) return false;
      if (best.d == null) MS.drag = best.i; else MS.dg = [best.d, best.i];
      return true;
    }
    if (MS.kind !== 'crop') return false;
    if (MS.rect && !MS.done) {
      MS.rNew = !MS.pts.length;
      if (MS.rNew) { const p = msPoint(x, y); if (!p) return false; MS.pts = [p]; MS.hov = null; redraw(); }
      return true;
    }
    let best = -1, bd = 10;
    for (let i = 0; i < MS.pts.length; i++) { const s = wScr(MS.pts[i]); if (s) { const d = Math.hypot(s[0] - x, s[1] - y); if (d < bd) { bd = d; best = i; } } }
    if (best < 0) return false;
    MS.drag = best;
    return true;
  }
  function msMove(x, y) {
    if (MS.dg) { const p = msPoint(x, y); if (p) { NG.draft[MS.dg[0]][MS.dg[1]] = p; redraw(); } return; }
    if (MS.drag >= 0) { const p = msPoint(x, y); if (p) { MS.pts[MS.drag] = p; redraw(); } return; }
    if (MS.kind === 'crop' && MS.rect && !MS.done) { MS.hov = msPoint(x, y); redraw(); }
  }
  function msUp(x, y, moved) {
    if (MS.dg) {                                                         // 닫은 땅 아님 꼭짓점: 안 끌고 누름 = 그 자리에 새 점
      MS.dg = null;
      if (!moved) msTap(x, y);
      msUI(); redraw();
      return;
    }
    if (MS.drag >= 0) {
      const i = MS.drag;
      MS.drag = -1;
      if (!moved && !MS.done) {
        if (i === 0 && MS.pts.length >= 3) msFinish();                  // 첫 점 누르기 = 닫기
        else if (i !== MS.pts.length - 1) msTap(x, y);
      }
      msUI(); redraw();
      return;
    }
    if (MS.kind === 'crop' && MS.rect && !MS.done && MS.pts.length === 1 && (moved || !MS.rNew)) {
      const b = msPoint(x, y), a = MS.pts[0];
      if (b && Math.hypot(b[0] - a[0], b[1] - a[1]) > 0.05) { MS.pts = crRect(a, b); MS.hov = null; MS.done = true; }
    }
    MS.rNew = false;
    msUI(); redraw();
  }
  TB.cut = (w) => crStart(w);
  TB.flush = () => Promise.all([pipesFlush(), gdFlush(), vcFlush()]);             // 결과물 다시 만들기 (다시 엶) 전에 관로 · 부지정지 저장
  TB.onCrop = redraw;

  // ---------------------------------------------------------------- 땅 아님 (JACK 1126 · 결과물 다듬기 «땅 아님» · 오른쪽 메뉴 «여기 땅 아님 지정»)
  // DTM 필터가 놓친 큰 건물 등을 다각형으로 → nonground_set({polygons: 지금 것 + 새 것}) → DTM · 등고선 · dem.js 다시 → 다시 엶.
  // 지정된 것 = 맨땅 보기 · 다듬기 칸 · 그리는 동안 붉은 점선 · 누르기 (오른쪽 메뉴) = 그것만 지우기. 프로그램 안에서만.
  const ngShown = () => NG.got && ngHost() && (DT.on || !tbBox.hidden || MS.kind === 'ng');
  function ngUI() {
    const n = NG.polys.length, st = $('ngState');
    st.textContent = n ? '땅 아님 ' + n + '곳' : '땅 아님 없음';
    st.classList.toggle('on', n > 0);
    $('ngClear').hidden = !n;
  }
  function ngGet() {
    const h = HOST();
    if (!h || typeof h.nonground_get !== 'function') return Promise.resolve(NG.polys);
    return Promise.resolve().then(() => h.nonground_get()).then((r) => {
      const ok = (q) => Array.isArray(q) && isNum(q[0]) && isNum(q[1]);
      NG.polys = (r && Array.isArray(r.polygons) ? r.polygons : []).filter((pg) => Array.isArray(pg) && pg.length >= 3 && pg.every(ok)).map((pg) => pg.map((q) => [Number(q[0]), Number(q[1])]));
      NG.got = true;
      if (NG.sel >= NG.polys.length) NG.sel = -1;
      ngUI(); redraw();
      return NG.polys;
    }, () => NG.polys);
  }
  TB.ngGet = ngGet;
  // 세계 점 w 가 든 지정된 다각형 차례 (없으면 -1)
  function ngAt(w) {
    const x = w[0] + ORG[0], y = w[1] + ORG[1];
    for (let k = NG.polys.length - 1; k >= 0; k--) {
      const p = NG.polys[k];
      let inside = false;
      for (let i = 0, j = p.length - 1; i < p.length; j = i++) {
        if ((p[i][1] > y) !== (p[j][1] > y) && x < (p[j][0] - p[i][0]) * (y - p[i][1]) / (p[j][1] - p[i][1]) + p[i][0]) inside = !inside;
      }
      if (inside) return k;
    }
    return -1;
  }
  function ngStart(w) {
    if (!ngHost()) { toast('프로그램 안에서만'); return; }
    if (MS.kind === 'ng') {                                              // 이미 그리는 중: 그리던 것은 닫아 두고 새로 (지우지 않음)
      if (MS.pts.length >= 3) ngClose(); else { MS.pts = []; MS.hov = null; MS.drag = -1; }
    } else msStart('ng', null);
    if (V.el <= 80) { V.el = 89.5; setOn($('bTop'), true); }
    if (w) { V.tgt = w.slice(); MS.pts = [w.slice()]; }
    if (tbBox.hidden) tbShow(true); else ngGet();
    msUI(); redraw();
  }
  TB.ng = ngStart;
  // 그리던 다각형 닫기 → NG.draft (점 셋 이상 · 변 안 엇갈림 · 1 m² 이상 = 프로그램이 받는 것)
  function ngClose() {
    const pg = MS.pts;
    if (pg.length < 3) { if (pg.length) toast('점 3개 이상'); return false; }
    if (crCross(pg)) { toast('경계선이 서로 엇갈림 · 점을 끌어 고치기'); return false; }
    let a = 0;
    for (let i = 0, j = pg.length - 1; i < pg.length; j = i++) a += (pg[j][0] + pg[i][0]) * (pg[j][1] - pg[i][1]);
    if (Math.abs(a / 2) < 1) { toast('너무 작음 · 1 m² 이상'); return false; }
    NG.draft.push(pg.slice());
    MS.pts = []; MS.hov = null; MS.drag = -1;
    msUI(); redraw();
    return true;
  }
  function ngSet(polys) { tbJob('ng', () => call('nonground_set', { polygons: polys })); }
  // [적용]: 그리던 것도 닫고 → 목록을 새로 읽어 (다른 데서 바뀌었어도) 지금 것 + 새 것
  function ngApply() {
    if (MS.kind !== 'ng') return;
    if (MS.pts.length && !ngClose()) return;
    if (!NG.draft.length) { toast('다각형 먼저'); return; }
    for (const pg of NG.draft) {                                         // 닫은 뒤 꼭짓점을 끌어 엇갈리거나 작아졌으면 막음 (1126 검토)
      let ar = 0;
      for (let i = 0, j = pg.length - 1; i < pg.length; j = i++) ar += (pg[j][0] + pg[i][0]) * (pg[j][1] - pg[i][1]);
      if (crCross(pg)) { toast('경계선이 서로 엇갈린 다각형이 있음 · 점을 끌어 고치기'); return; }
      if (Math.abs(ar / 2) < 1) { toast('너무 작은 다각형이 있음 · 1 m² 이상'); return; }
    }
    if (TB.id != null) { toast('다른 일 하는 중 · 끝난 뒤 적용'); return; }    // 그린 것을 지우기 전에 (1126 검토)
    const add = NG.draft.map((pg) => pg.map((p) => [round(p[0] + ORG[0], 3), round(p[1] + ORG[1], 3)]));
    const keep = NG.draft.map((pg) => pg.map((p) => p.slice()));
    msClear();
    const back = (r) => {                                                // 거절 · 실패 → 그리던 상태로 되돌림
      if (!r || r.ok === false || r.job == null) { msStart('ng', null); NG.draft = keep; msUI(); redraw(); }
      return r;
    };
    tbJob('ng', () => ngGet().then(() => (NG.got ? call('nonground_set', { polygons: NG.polys.concat(add) }) : { ok: false, msg: '땅 아님 목록 못 읽음' })).then(back, (e) => { back(null); throw e; }));
  }
  function ngAsk(i) {
    NG.sel = i; redraw();
    clearTimeout(NG.selT); NG.selT = setTimeout(() => { NG.sel = -1; redraw(); }, 10000);
    toast('땅 아님 ' + (i + 1) + ' 지우기 · DTM 다시 만듦', () => { const rest = NG.polys.filter((q, j) => j !== i); NG.sel = -1; ngSet(rest); }, '지우기');
  }
  // 누르기 (재기 · 고치기 · 관이 아닐 때): 지정된 다각형 안이면 지우기 묻기
  function ngTap(x, y) {
    if (!ngShown() || !NG.polys.length) return false;
    const h = pickAt(x, y), w = h ? h.p : rayZ(x, y, V.tgt[2]), i = w ? ngAt(w) : -1;
    if (i < 0) { if (NG.sel >= 0) { NG.sel = -1; redraw(); } return false; }
    ngAsk(i);
    return true;
  }
  $('ngDraw').addEventListener('click', () => ngStart(null));
  $('ngClear').addEventListener('click', () => toast('땅 아님 모두 없애고 DTM 다시 만들기', () => ngSet([]), '없애기'));
  window.addEventListener('pywebviewready', () => { if (DT.on || !tbBox.hidden) ngGet(); });

  // ---------------------------------------------------------------- 새 관 (오른쪽 메뉴 «여기서 새 관 그리기»): 점 찍기 → 관경 · 관종 · 이름 창 → RV_PIPES 새 줄
  // 저장 = 관로 고치기와 같은 길 (edCommit → save_pipes · 이 브라우저 · 되돌리기). 깊이 = 평균매설깊이 (관 표고 없음).
  const NP = { mat: 'ci', dia: 0, ext: null };
  function npMatUI() { $('npMat').querySelectorAll('button').forEach((b) => setOn(b, b.dataset.m === NP.mat)); }
  MAT_T.forEach((m) => {
    const b = document.createElement('button');
    b.type = 'button'; b.dataset.m = m; b.textContent = MAT_SHORT[m]; b.title = MAT_NAME[m];
    b.addEventListener('click', () => { NP.mat = m; npMatUI(); });
    $('npMat').appendChild(b);
  });
  function npShow() {
    const cnt = new Map();
    lines.forEach((L) => { const d = Math.round(L.dia * 1000); cnt.set(d, (cnt.get(d) || 0) + 1); });
    const top = [...cnt.entries()].sort((a, b) => b[1] - a[1])[0];
    const xL = NP.ext ? lines.find((q) => q.src === NP.ext.src) : null;   // 이어 그리기 = 그 관의 관경 · 관종 · 이름으로 채움
    if (NP.ext && !xL) NP.ext = null;
    $('npDia').value = String(xL ? Math.round(xL.dia * 1000) : NP.dia || (top ? top[0] : 300));
    if (xL && MAT_T.indexOf(xL.mat) >= 0) NP.mat = xL.mat;
    npMatUI();
    $('npName').value = xL ? (xL.base || xL.label || '') : '';
    $('npMsg').textContent = '';
    $('npNote').textContent = (xL ? '이어 그리기 · 관경 다르면 편락관 · ' : '') + '점 ' + MS.pts.length + '개 · ' + msCalc().plan.toFixed(1) + ' m · ' + (MS.pts.some((p) => p.sn) ? '관 중심 맞춤' : '깊이 = 평균매설깊이 ' + round(S.cover, 2) + ' m');
    dlgShow('npDlg');
  }
  function npGo() {
    const mm = Number($('npDia').value);
    if (!(mm >= 20 && mm <= 5000)) { $('npMsg').textContent = '관경 20 ~ 5000 mm'; return; }
    if (MS.kind !== 'pipe' || MS.pts.length < 2) { dlgClose(); return; }
    const xs = NP.ext, xL = xs ? lines.find((q) => q.src === xs.src) : null;
    NP.ext = null;
    if (xL && Math.round(xL.dia * 1000) === Math.round(mm) && (xL.mat || '') === NP.mat) { npExtend(xs); dlgClose(); return; }   // 먼저 늘리고 닫음 — 창을 닫으면 그린 점이 지워져 안 그려졌음 (JACK 1217)   // 같은 관경 · 관종 = 그 관이 늘어남
    const red = !!xL && Math.round(xL.dia * 1000) !== Math.round(mm);       // 관경이 다름 = 새 관 + 이음 자리에 편락관 (그물에서 저절로)
    if (!window.RV_PIPES || !Array.isArray(window.RV_PIPES.lines)) {
      window.RV_PIPES = { layers: [], lines: [], origin: { E: ORG[0], N: ORG[1] } };
      poSet(window.RV_PIPES);
    }
    const Pp = window.RV_PIPES;
    if (!Array.isArray(Pp.layers)) Pp.layers = [];
    let li = Pp.layers.findIndex((l) => l && l.name === '새 관');
    if (li < 0) { Pp.layers.push({ name: '새 관', color: '#a3e635' }); li = Pp.layers.length - 1; }
    const raw = { layer: li, label: $('npName').value.trim(), dia: round(mm / 1000, 4), hasZ: false, mat: NP.mat };
    const P0 = MS.pts.map((p) => [p[0] - TX, p[1] - TY, null]); teeStubs(P0, MS.pts.map((p) => p.sn || null), raw.dia, -1);
    edRebuild(raw, P0);
    const src = Pp.lines.length;
    Pp.lines.push({ pts: [] });
    const before = JSON.stringify(Pp.lines[src]);
    Pp.lines[src] = raw;
    lines = buildLines(Pp);
    pipeGen++;
    NP.dia = mm;
    edCommit(src, before, JSON.stringify(raw));
    const L = lines.find((q) => q.src === src);
    msClear();
    dlgClose();
    if (!S.pipes) setPipes(true);
    infoUpd(); redraw();
    toast('새 관 · D' + Math.round(mm) + ' · ' + (L ? L.len.toFixed(1) : '?') + ' m' + (red ? ' · 편락관 D' + Math.round(xL.dia * 1000) + '×' + Math.round(mm) : '') + (L ? pipeLink(L).filter((q) => q && q.mid).map((q) => ' · 분기관 D' + Math.round(q.Q.dia * 1000) + '×' + Math.round(mm)).join('') : ''));
  }
  $('npGo').addEventListener('click', npGo);
  ['npDia', 'npName'].forEach((id) => $(id).addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); npGo(); } else if (e.key === 'Escape') { e.preventDefault(); dlgClose(); } }));

  // ---------------------------------------------------------------- 관로 속성표 (JACK 1221 «엑셀처럼 · 행 누르면 그 관으로 · 필터 · 구경 고치면 3D 굵기에도»)
  //   줄 = 관 하나 · 열 = 번호 · 이름 · 묶음 · 구경 · 길이 · 관종 · 평균 토피 · 가시설 + 줄에 SHP 속성 (attrs · rec) 이 있으면 그 열들 (지금 관로 불러오기는 DBF 속성을 pipes.js 에 안 실음)
  //   필터 = DH 관로 DBF 편집기 (civil3d-pipe Ui/DbfGrid.cs) 꼴 그대로: 열 머리 ▾ → 정렬 · 수식 (>100 · 100~200 · >10 <30) · 값 찾기 · [모두선택] [필터만] [선택해제] · 값마다 체크 (개수)
  //   위 줄 = 찾기 (보이는 줄 · Enter 다음 · Shift+Enter 앞 · Esc 지움) · 몇 곳 · [필터 풀기] (걸렸을 때만)
  //   줄 누르기 = 그 관으로 (goFit · 5초 깜박) + 고름 (노란 덧그림 · 고치기 중이면 그 관 고름) · 3D 에서 관 누르기 = 그 줄 고르고 보이게 · 구경 칸 = diaSet (되돌리기 · 저장 = 관로 고치기와 같은 길)
  const PT = { on: false, sel: -1, gen: '', t: 0, iv: 0, busy: false, cols: [], colK: '', rows: [], view: [], trOf: new Map(), order: '', head: '', flt: {}, ex: {}, sort: null, hits: [], hitSet: new Set(), hitAt: -1, ordKey: '', rh: 25, sr: 0, fk: '', fItems: [] };
  const PT_SH = { panel: '간이흙막이', hpile: '토류벽', sheet: '시트파일' }, PT_VMAX = 1500;   // PT_VMAX = 넘으면 보이는 줄만 그림 (가상 스크롤)
  const ptSig = () => [pipeGen, selGen, lines.length, S.cover, GD.gen].join('|');
  const ptAttrs = (src) => { const raw = window.RV_PIPES && Array.isArray(window.RV_PIPES.lines) ? window.RV_PIPES.lines[src] : null, a = raw && (raw.attrs || raw.rec); return a && typeof a === 'object' && !Array.isArray(a) ? a : null; };
  const ptNum = (v) => { const t = String(v).trim().replace(/,/g, ''); return t !== '' && Number.isFinite(Number(t)) ? Number(t) : null; };
  const ptHasFlt = () => Object.keys(PT.flt).length > 0 || Object.keys(PT.ex).length > 0;
  function ptCover(L) {                                                  // 평균 토피 (관 윗면 기준 · 길이 가중)
    const n = L.cum.length;
    if (n < 2 || !(L.len > 0)) return null;
    let s = 0, c0 = gAt(L, 0) - zcAt(L, 0) - L.dia / 2;
    for (let k = 1; k < n; k++) { const c1 = gAt(L, k) - zcAt(L, k) - L.dia / 2; s += (c0 + c1) / 2 * (L.cum[k] - L.cum[k - 1]); c0 = c1; }
    return s / L.len;
  }
  // 수식 한 줄 → 판정 (DbfGrid.ParseExpr 와 같음): 빈칸으로 나눈 조건 모두 · >100 · >=100 · <50 · <=50 · =3 · <>0 · 100~200 (두 끝 포함) · 수만 = 같음 · 못 읽음 = null
  function ptExpr(text) {
    let t = String(text || '').replace(/≥/g, '>=').replace(/≤/g, '<=').replace(/≠/g, '<>');
    t = t.replace(/\s*~\s*/g, '~').replace(/(>=|<=|<>|!=|==|>|<|=)\s+/g, '$1');
    const tests = [];
    for (const tk0 of t.split(/[\s&]+/)) {
      const tk = tk0.replace(/,/g, '');
      if (!tk || tk.toLowerCase() === 'and') continue;
      const ti = tk.indexOf('~', 1);
      if (ti > 0 && ptNum(tk.slice(0, ti)) != null && ptNum(tk.slice(ti + 1)) != null) { const p = ptNum(tk.slice(0, ti)), q = ptNum(tk.slice(ti + 1)), a = Math.min(p, q), b = Math.max(p, q); tests.push((v) => v >= a && v <= b); continue; }
      const op = /^(>=|<=|<>|!=|==)/.test(tk) ? tk.slice(0, 2) : /^[><=]/.test(tk) ? tk[0] : '', x = ptNum(tk.slice(op.length));
      if (x == null) return null;
      tests.push(op === '>' ? (v) => v > x : op === '>=' ? (v) => v >= x : op === '<' ? (v) => v < x : op === '<=' ? (v) => v <= x : op === '<>' || op === '!=' ? (v) => Math.abs(v - x) > 1e-9 : (v) => Math.abs(v - x) <= 1e-9);
    }
    return tests.length ? (v) => tests.every((f) => f(v)) : null;
  }
  function ptCmp(a, b) {                                                 // 필터 값 차례: 빈 칸 → 수 (작은 것부터) → 글
    if ((a === '') !== (b === '')) return a === '' ? -1 : 1;
    const x = ptNum(a), y = ptNum(b);
    if ((x == null) !== (y == null)) return x == null ? 1 : -1;
    if (x != null && x !== y) return x - y;
    return String(a).localeCompare(String(b), 'ko');
  }
  function ptRowCmp(k, asc) {                                            // 줄 정렬: 수는 수로 · 빈 칸은 늘 맨 뒤
    return (p, q) => {
      const a = p.c[k], b = q.c[k];
      if ((a === '') !== (b === '')) return a === '' ? 1 : -1;
      const x = ptNum(a), y = ptNum(b);
      const r = x != null && y != null ? x - y : (x == null) !== (y == null) ? (x == null ? 1 : -1) : String(a).localeCompare(String(b), 'ko');
      return (asc ? r : -r) || p.src - q.src;
    };
  }
  function ptPass(r) {
    for (const k in PT.flt) if (!PT.flt[k].has(r.c[k])) return false;
    for (const k in PT.ex) { const x = ptNum(r.c[k]); if (x == null || !PT.ex[k].f(x)) return false; }
    return true;
  }
  function ptBuild() {                                                   // 관 자료 → 열 · 줄 (글) → 표
    PT.gen = ptSig();
    clearTimeout(PT.t); PT.t = 0;
    const ex = [], rows = [];
    for (const L of lines) {
      const raw = window.RV_PIPES.lines[L.src] || {}, a = ptAttrs(L.src), cov = ptCover(L);
      const c = { no: String(L.src + 1), name: String(raw.label || ''), grp: L.kind, dia: String(Math.round(L.dia * 1000)), len: L.len.toFixed(2), mat: MAT_NAME[L.mat] || '',
        cover: cov == null || !Number.isFinite(cov) ? '' : cov.toFixed(2), shore: [...new Set(L.shore.map((q) => PT_SH[q.t] || q.t))].join(' · ') };
      if (a) Object.keys(a).forEach((k) => { if (ex.indexOf(k) < 0) ex.push(k); c['a:' + k] = a[k] == null ? '' : String(a[k]); });
      rows.push({ src: L.src, c: c });
    }
    PT.cols = [['no', '번호', 1], ['name', '이름'], ['grp', '묶음'], ['dia', '구경(mm)', 1, 1], ['len', '길이(m)', 1], ['mat', '관종'], ['cover', '평균 토피(m)', 1], ['shore', '가시설']]
      .map(([k, name, nm, ed]) => ({ k: k, name: name, num: !!nm, edit: !!ed && DEV !== 'mob' }))
      .concat(ex.map((k) => ({ k: 'a:' + k, name: k, num: rows.every((r) => { const v = r.c['a:' + k]; return v == null || v === '' || ptNum(v) != null; }), edit: false })));
    rows.forEach((r) => { PT.cols.forEach((col) => { if (r.c[col.k] == null) r.c[col.k] = ''; }); });
    PT.rows = rows;
    const ks = new Set(PT.cols.map((col) => col.k));
    Object.keys(PT.flt).forEach((k) => { if (!ks.has(k)) delete PT.flt[k]; });
    Object.keys(PT.ex).forEach((k) => { if (!ks.has(k)) delete PT.ex[k]; });
    if (PT.sort && !ks.has(PT.sort.k)) PT.sort = null;
    if (PT.sel >= 0 && !lines.some((L) => L.src === PT.sel)) PT.sel = -1;
    ptRender();
  }
  function ptRow(r) {
    const tr = document.createElement('tr');
    tr.dataset.src = String(r.src); tr._v = {};
    PT.cols.forEach((col) => {
      const td = document.createElement('td');
      td.dataset.k = col.k;
      if (col.num) td.className = 'n';
      if (col.edit) { const inp = document.createElement('input'); inp.type = 'text'; inp.inputMode = 'numeric'; inp.className = 'ptDia'; inp.spellcheck = false; inp.dataset.src = String(r.src); inp.setAttribute('aria-label', '구경 mm'); td.appendChild(inp); }
      tr.appendChild(td);
    });
    PT.trOf.set(r.src, tr);
    ptFill(tr, r);
    return tr;
  }
  function ptFill(tr, r) {                                               // 바뀐 칸만 (고치던 구경 칸은 그대로)
    PT.cols.forEach((col, i) => {
      const v = r.c[col.k];
      if (tr._v[col.k] === v) return;
      const td = tr.children[i];
      if (col.edit) { const inp = td.firstChild; if (document.activeElement === inp) return; inp.value = v; }   // 치는 중 = 다음 그림 때
      else { td.textContent = v; td.title = v.length > 16 ? v : ''; }
      tr._v[col.k] = v;
    });
  }
  function ptRender() {
    if (!PT.on || PT.busy) return;
    PT.busy = true;
    try {
      const body = $('ptBody'), head = $('ptHead');
      let view = PT.rows.filter(ptPass);
      if (PT.sort) view = view.slice().sort(ptRowCmp(PT.sort.k, PT.sort.asc));
      PT.view = view;
      const ck = PT.cols.map((col) => col.k).join('|');
      if (ck !== PT.colK) { PT.colK = ck; PT.trOf.clear(); body.textContent = ''; PT.order = ''; }
      const hk = ck + '#' + PT.cols.map((col) => (PT.flt[col.k] || PT.ex[col.k] ? '*' : '') + (PT.sort && PT.sort.k === col.k ? (PT.sort.asc ? '+' : '-') : '')).join('|');
      if (hk !== PT.head) {                                              // 머리 = 이름 (정렬 ↑↓) + ▾ (필터 걸림 = ▼ 파랑)
        PT.head = hk; head.textContent = '';
        PT.cols.forEach((col) => {
          const th = document.createElement('th'), w = document.createElement('div'), nm = document.createElement('span'), fb = document.createElement('button'), on = !!(PT.flt[col.k] || PT.ex[col.k]);
          th.dataset.k = col.k; if (col.num) th.className = 'n';
          w.className = 'ptTh';
          nm.textContent = col.name + (PT.sort && PT.sort.k === col.k ? (PT.sort.asc ? ' ↑' : ' ↓') : '');
          fb.type = 'button'; fb.className = 'ptF' + (on ? ' on' : ''); fb.textContent = on ? '▼' : '▾'; fb.title = '필터 · 정렬'; fb.dataset.k = col.k;
          w.append(nm, fb); th.appendChild(w); head.appendChild(th);
        });
      }
      const live = new Set(PT.rows.map((r) => r.src));                  // 지운 관 줄 = 버림 (줄 그림은 ptBody 가 보이는 것만)
      PT.trOf.forEach((tr, s) => { if (!live.has(s)) { tr.remove(); PT.trOf.delete(s); } });
      PT.ordKey = view.map((r) => r.src).join(',');
      $('ptCnt').textContent = view.length === PT.rows.length ? PT.rows.length + '줄' : view.length + ' / ' + PT.rows.length + '줄';
      $('ptOff').hidden = !ptHasFlt();
      ptFindAll();
      ptBody(false);
    } finally { PT.busy = false; }
  }
  // 줄 그림: 1,500 줄까지 = 모두 · 넘으면 보이는 곳 ±30 줄만 (위 · 아래 빈 줄 높이 = 가상 스크롤 · 줄 높이 PT.rh = 실제로 잼) · 차례 · 범위가 바뀔 때만 다시 늘어놓음 (고치던 칸은 다시 잡음)
  function ptPad(h) { const tr = document.createElement('tr'), td = document.createElement('td'); tr.className = 'ptPad'; td.colSpan = Math.max(1, PT.cols.length); td.style.height = Math.max(0, h) + 'px'; tr.appendChild(td); return tr; }
  function ptBody(force) {
    if (!PT.on) return;
    const was = PT.busy;
    PT.busy = true;
    try {
      const body = $('ptBody'), w = $('ptWrap'), V = PT.view, n = V.length, virt = n > PT_VMAX;
      let i0 = 0, i1 = n;
      if (virt) {
        const hh = $('ptHead').offsetHeight || 25, top = Math.max(0, w.scrollTop);
        i0 = Math.max(0, Math.floor(top / PT.rh) - 30); i1 = Math.min(n, Math.ceil((top + Math.max(0, w.clientHeight - hh)) / PT.rh) + 30);
      }
      for (let i = i0; i < i1; i++) { const r = V[i], tr = PT.trOf.get(r.src); if (tr) ptFill(tr, r); else ptRow(r); }
      const key = (virt ? i0 + ':' + i1 + '#' : '') + PT.ordKey;
      if (force || key !== PT.order) {
        PT.order = key;
        const fa = document.activeElement, keep = fa && fa.classList && fa.classList.contains('ptDia') && body.contains(fa) ? [fa, fa.selectionStart, fa.selectionEnd] : null;
        const fr = document.createDocumentFragment();
        if (virt) fr.appendChild(ptPad(i0 * PT.rh));
        for (let i = i0; i < i1; i++) fr.appendChild(PT.trOf.get(V[i].src));
        if (virt) fr.appendChild(ptPad((n - i1) * PT.rh));
        body.textContent = ''; body.appendChild(fr);
        if (keep && keep[0].isConnected && document.activeElement !== keep[0]) { keep[0].focus(); try { keep[0].setSelectionRange(keep[1], keep[2]); } catch (e) { /* 없어도 됨 */ } }
      }
      for (let i = i0; i < i1; i++) { const r = V[i], tr = PT.trOf.get(r.src); tr.classList.toggle('sel', r.src === PT.sel); ptHitPaint(tr, r.src); }
      if (virt && i1 > i0) { const h = PT.trOf.get(V[i0].src).offsetHeight; if (h > 10 && Math.abs(h - PT.rh) > 0.5) { PT.rh = h; PT.order = ''; requestAnimationFrame(() => ptBody(false)); } }   // 줄 높이 = 실제 값
    } finally { PT.busy = was; }
  }
  function ptHitPaint(tr, src) {                                         // 찾은 칸 표시 (hit) · 지금 칸 (hitAt)
    if (!PT.hits.length && !tr._hit) return;
    const cur = PT.hitAt >= 0 ? PT.hits[PT.hitAt] : null;
    tr._hit = false;
    for (let i = 0; i < tr.children.length; i++) {
      const h = PT.hitSet.has(src + ':' + i), td = tr.children[i];
      td.classList.toggle('hit', h); td.classList.toggle('hitAt', !!cur && cur.src === src && cur.i === i);
      if (h) tr._hit = true;
    }
  }
  function ptFindAll() {                                                 // 찾기 = 보이는 줄의 모든 칸 (대소문자 안 가림) · 표시는 ptBody
    PT.hits = []; PT.hitSet = new Set();
    const q = $('ptFind').value.trim().toLowerCase();
    if (q) PT.view.forEach((r) => { PT.cols.forEach((col, i) => { if (String(r.c[col.k]).toLowerCase().indexOf(q) >= 0) { PT.hits.push({ src: r.src, i: i }); PT.hitSet.add(r.src + ':' + i); } }); });
    if (PT.hitAt >= PT.hits.length) PT.hitAt = -1;
    ptHitsUI();
  }
  function ptHitsUI() {
    const q = $('ptFind').value.trim(), el = $('ptHits'), none = !!q && !PT.hits.length;
    el.textContent = !q ? '' : none ? '없음' : PT.hitAt >= 0 ? (PT.hitAt + 1) + ' / ' + PT.hits.length : PT.hits.length + '곳';
    el.classList.toggle('none', none);
  }
  function ptFindStep(d) {
    if (!$('ptFind').value.trim()) { $('ptFind').focus(); return; }
    if (!PT.hits.length) { ptHitsUI(); return; }
    PT.hitAt = PT.hitAt < 0 ? (d > 0 ? 0 : PT.hits.length - 1) : ((PT.hitAt + d) % PT.hits.length + PT.hits.length) % PT.hits.length;
    ptPick(PT.hits[PT.hitAt].src, true);                                 // → ptMark → ptBody 가 hitAt 표시
    ptHitsUI();
  }
  function ptScrollTo(tr) {                                              // 표 안에서만 굴림 (붙어 있는 머리 줄 만큼 비켜)
    const w = $('ptWrap'), hh = $('ptHead').offsetHeight || 24, top = tr.offsetTop, bot = top + tr.offsetHeight;
    if (top - hh < w.scrollTop) w.scrollTop = top - hh; else if (bot > w.scrollTop + w.clientHeight) w.scrollTop = bot - w.clientHeight;
  }
  function ptMark(scroll) {                                              // 고른 줄 표시 · scroll = 보이게 굴림 (가상 스크롤 = 줄 차례 × 줄 높이)
    if (!PT.on) return;
    if (scroll && PT.sel >= 0) {
      const i = PT.view.findIndex((r) => r.src === PT.sel), w = $('ptWrap');
      if (i >= 0 && PT.view.length > PT_VMAX) {
        const t = i * PT.rh, hh = $('ptHead').offsetHeight || 25;
        if (t < w.scrollTop) w.scrollTop = t; else if (t + PT.rh + hh > w.scrollTop + w.clientHeight) w.scrollTop = t + PT.rh + hh - w.clientHeight;
      } else if (i >= 0) { const tr = PT.trOf.get(PT.sel); if (tr && tr.isConnected) ptScrollTo(tr); }
    }
    ptBody(false);
  }
  function ptPick(src, go) {                                             // 줄 고르기 · go = 3D 가 그 관으로
    const L = lines.find((q) => q.src === src);
    if (!L) return;
    PT.sel = src;
    if (ED.on && ED.sel !== src) { ED.sel = src; ED.hi = -1; ED.hov = -1; }
    if (go) { if (!S.pipes) setPipes(true); goFit(boxOf([L]), [L]); }
    ptMark(true);
    redraw();
  }
  function ptFromView(src) { if (!PT.on || src < 0) return; PT.sel = src; ptMark(true); redraw(); }   // 3D 에서 관 누르기 → 그 줄
  const ptDrag = () => !!(ED.down || GD.rdrag >= 0 || PF.d);            // 관 · 도로 · 종단 점을 끄는 중
  function ptTick() {                                                    // 표가 열린 동안 0.2 초마다 (3D 그림과 따로) · 관 자료가 바뀌면 0.15 초 뒤 표 다시 · 끄는 동안은 건너뛰고 놓은 뒤 한 번
    if (!PT.on || PT.t || ptDrag() || ptSig() === PT.gen) return;
    PT.t = setTimeout(() => { PT.t = 0; if (PT.on && !ptDrag()) ptBuild(); }, 150);
  }
  function ptOv() {                                                      // 고른 줄의 관 = 노란 덧그림 (표가 열려 있을 때 · 고치기 중엔 그물이 강조)
    if (!PT.on || PT.sel < 0 || !S.pipes || ED.on) return;
    const L = lines.find((q) => q.src === PT.sel);
    if (!L) return;
    const zf = S.depth || xray ? zcAt : gAt, n = L.pts.length / 3;
    ov.save(); ov.lineCap = 'round'; ov.lineJoin = 'round'; ov.beginPath();
    let pen = false;
    for (let k = 0; k < n; k++) {
      const s = toScr(L.pts[k * 3], L.pts[k * 3 + 1], zf(L, k));
      if (!s) { pen = false; continue; }
      if (pen) ov.lineTo(s[0], s[1]); else ov.moveTo(s[0], s[1]);
      pen = true;
    }
    ov.strokeStyle = PIN_DARK; ov.lineWidth = 7; ov.stroke(); ov.strokeStyle = PIN; ov.lineWidth = 3; ov.stroke();
    ov.restore();
  }
  function ptShow(on) {
    on = !!on;
    if (on && !lines.length) { toast('관로 없음'); on = false; }
    PT.on = on;
    $('ptDlg').hidden = !on;
    setOn($('ptOpen'), on);
    ptFltClose();
    clearInterval(PT.iv); PT.iv = 0;
    if (on) {
      if (PT.sel < 0) PT.sel = PC.src >= 0 ? PC.src : ED.on ? ED.sel : -1;
      if (!S.pipes) setPipes(true);
      ptBuild(); ptMark(true);
      PT.iv = setInterval(ptTick, 200);
    } else { clearTimeout(PT.t); PT.t = 0; }
    redraw();
  }
  // 구경 칸: Enter · ↑ ↓ = 넣고 옆 줄 칸 · 칸 나가기 = 넣기 · Esc = 그대로
  function ptDiaPut(inp) {
    const src = Number(inp.dataset.src), t = inp.value.replace(/[^\d.]/g, ''), L = lines.find((q) => q.src === src);
    if (!L) return;
    const cur = Math.round(L.dia * 1000);
    if (!isNum(t) || Math.round(Number(t)) === cur || !diaSet(src, Number(t))) { inp.value = String(cur); return; }
    if (!PT.busy) ptBuild();
  }
  function ptDiaMove(src, d) {
    const i = PT.view.findIndex((r) => r.src === src), r = i >= 0 ? PT.view[i + d] : null;
    if (!r) return;
    PT.sel = r.src;
    if (ED.on) { ED.sel = r.src; ED.hi = -1; ED.hov = -1; }
    ptMark(true); redraw();                                              // 보이게 굴림 (가상 스크롤이면 그 줄을 그림) 뒤에 칸을 찾음
    const tr = PT.trOf.get(r.src), inp = tr && tr.isConnected && tr.querySelector('.ptDia');
    if (inp) { inp.focus(); inp.select(); }
  }
  // 열 머리 ▾ = 필터 칸 (DbfGrid 의 필터 창과 같은 차례: 정렬 · 수식 · 값 찾기 · 모두선택 / 필터만 / 선택해제 · 값 목록)
  function ptFltClose() { const b = $('ptFlt'); if (b) b.hidden = true; PT.fk = ''; }
  function ptFltApply(k) {
    if (PT.fItems.every((it) => it.on)) delete PT.flt[k]; else PT.flt[k] = new Set(PT.fItems.filter((it) => it.on).map((it) => it.v));
    ptRender();
  }
  function ptFltOpen(k, th) {
    const box = $('ptFlt'), col = PT.cols.find((q) => q.k === k);
    if (!col) return;
    if (!box.hidden && PT.fk === k) { ptFltClose(); return; }
    PT.fk = k;
    const keep = PT.flt[k], cnt = new Map();
    PT.rows.forEach((r) => cnt.set(r.c[k], (cnt.get(r.c[k]) || 0) + 1));
    PT.fItems = [...cnt.keys()].sort(ptCmp).map((v) => ({ v: v, n: cnt.get(v), on: !keep || keep.has(v) }));
    box.textContent = '';
    const chip = (t, title, fn) => { const b = document.createElement('button'); b.type = 'button'; b.className = 'ptChip'; b.textContent = t; if (title) b.title = title; b.addEventListener('click', fn); return b; };
    const line = (...els) => { const d = document.createElement('div'); d.className = 'ptLine'; d.append(...els); return d; };
    const tt = document.createElement('b'); tt.textContent = col.name;
    const srt = (asc) => () => { PT.sort = { k: k, asc: asc }; ptFltClose(); ptRender(); };
    const ex = document.createElement('input'); ex.type = 'text'; ex.className = 'ptEx'; ex.placeholder = '수식 >100 · 100~200'; ex.spellcheck = false; ex.title = '>100 · <=50 · 100~200 · >10 <30 · Enter = 적용 · 비우고 Enter = 풀기';
    ex.value = PT.ex[k] ? PT.ex[k].t : '';
    ex.addEventListener('keydown', (e) => {
      if (e.key === 'Escape') { e.preventDefault(); ptFltClose(); return; }
      if (e.key !== 'Enter') return;
      e.preventDefault();
      const t = ex.value.trim();
      if (!t) { if (PT.ex[k]) { delete PT.ex[k]; ptRender(); } return; }
      const f = ptExpr(t);
      if (!f) { toast('수식 오류 → 예: >100 · <=50 · 100~200'); return; }
      PT.ex[k] = { t: t, f: f }; ptFltClose(); ptRender();
    });
    const fq = document.createElement('input'); fq.type = 'text'; fq.className = 'ptFq'; fq.placeholder = '값 찾기'; fq.spellcheck = false;
    const list = document.createElement('div'); list.className = 'ptVals';
    const shown = () => { const q = fq.value.trim().toLowerCase(); return q ? PT.fItems.filter((it) => (it.v === '' ? '(빈 칸)' : it.v).toLowerCase().indexOf(q) >= 0) : PT.fItems; };
    const relist = () => {
      list.textContent = '';
      const fr = document.createDocumentFragment();
      shown().forEach((it) => {
        const lb = document.createElement('label'), cb = document.createElement('input'), sp = document.createElement('span'), n = document.createElement('i');
        cb.type = 'checkbox'; cb.checked = it.on; cb.dataset.v = it.v;
        cb.addEventListener('change', () => { it.on = cb.checked; ptFltApply(k); });
        sp.textContent = it.v === '' ? '(빈 칸)' : it.v; n.textContent = String(it.n);
        lb.append(cb, sp, n); fr.appendChild(lb);
      });
      list.appendChild(fr);
    };
    const all = (on) => () => { PT.fItems.forEach((it) => { it.on = on; }); ptFltApply(k); relist(); };
    fq.addEventListener('input', relist);
    fq.addEventListener('keydown', (e) => { if (e.key === 'Escape') { e.preventDefault(); ptFltClose(); } });
    box.append(tt, line(chip('오름차순 정렬', '', srt(true)), chip('내림차순 정렬', '', srt(false))), ex, fq,
      line(chip('모두선택', '이 열의 필터를 풂', all(true)), chip('필터만', '아래에 보이는 값만 남김', () => { const s = new Set(shown()); PT.fItems.forEach((it) => { it.on = s.has(it); }); ptFltApply(k); relist(); }), chip('선택해제', '모든 값을 끔', all(false))), list);
    relist();
    box.hidden = false;
    const r = th.getBoundingClientRect(), bw = box.offsetWidth, bh = box.offsetHeight;
    box.style.left = clamp(r.left, 8, Math.max(8, innerWidth - bw - 8)) + 'px';
    box.style.top = clamp(r.bottom + 2, 8, Math.max(8, innerHeight - bh - 8)) + 'px';
    fq.focus();
  }
  $('ptOpen').addEventListener('click', () => ptShow(!PT.on));
  $('ptX').addEventListener('click', () => ptShow(false));
  $('ptOff').addEventListener('click', () => { PT.flt = {}; PT.ex = {}; ptFltClose(); ptRender(); });
  $('ptPrev').addEventListener('click', () => ptFindStep(-1));
  $('ptNext').addEventListener('click', () => ptFindStep(1));
  $('ptFind').addEventListener('input', () => { PT.hitAt = -1; ptFindAll(); ptBody(false); });
  $('ptWrap').addEventListener('scroll', () => { if (PT.on && PT.view.length > PT_VMAX && !PT.sr) PT.sr = requestAnimationFrame(() => { PT.sr = 0; ptBody(false); }); });   // 가상 스크롤 = 굴리면 보이는 줄 다시
  $('ptFind').addEventListener('keydown', (e) => {
    if (e.key === 'Enter') { e.preventDefault(); ptFindStep(e.shiftKey ? -1 : 1); } else if (e.key === 'Escape') { e.preventDefault(); $('ptFind').value = ''; PT.hitAt = -1; ptFindAll(); ptBody(false); }
  });
  $('ptHead').addEventListener('click', (e) => { const b = e.target.closest('.ptF'); if (b) ptFltOpen(b.dataset.k, b.closest('th')); });
  $('ptBody').addEventListener('click', (e) => {
    const tr = e.target.closest('tr');
    if (!tr || !tr.dataset.src) return;                                  // 가상 스크롤 빈 줄
    const src = Number(tr.dataset.src);
    ptPick(src, !(e.target.classList.contains('ptDia') && src === PT.sel));   // 고른 줄의 구경 칸 누르기 = 시점 그대로 (고치기만)
  });
  $('ptBody').addEventListener('keydown', (e) => {
    const inp = e.target;
    if (!inp.classList.contains('ptDia')) return;
    const src = Number(inp.dataset.src);
    if (e.key === 'Enter' || e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); ptDiaPut(inp); ptDiaMove(src, e.key === 'ArrowUp' || (e.key === 'Enter' && e.shiftKey) ? -1 : 1); }
    else if (e.key === 'Escape') { e.preventDefault(); const L = lines.find((q) => q.src === src); if (L) inp.value = String(Math.round(L.dia * 1000)); inp.blur(); }
  });
  $('ptBody').addEventListener('focusout', (e) => { if (e.target.classList && e.target.classList.contains('ptDia')) ptDiaPut(e.target); });
  window.addEventListener('pointerdown', (e) => { const b = $('ptFlt'); if (b && !b.hidden && !b.contains(e.target) && !(e.target.closest && e.target.closest('.ptF'))) ptFltClose(); }, true);
  // 관 지우기 (바로 · JACK 1127 «Del 하면 바로») — 자리는 남기고 빈 줄 ({pts: []}) · 되돌리기 = Ctrl+Z (화면 어디서나 · 알림 단추 없음)
  function pipeDel(src, batch) {                                         // batch = matSet 과 같음 (기록만 모음 · 알림 없음)
    const Pp = window.RV_PIPES, raw = Pp && Array.isArray(Pp.lines) ? Pp.lines[src] : null;
    if (!raw) return false;
    const before = JSON.stringify(raw);
    Pp.lines[src] = { pts: [] };
    const after = JSON.stringify(Pp.lines[src]);
    if (ED.sel === src) { ED.sel = -1; ED.hi = -1; ED.hov = -1; }
    if (PC.src === src) cardHide();
    shCancel();
    edPut(src);
    if (batch) batch.push({ src: src, before: before, after: after }); else edCommit(src, before, after);
    infoUpd();
    if (!batch) toast('관 지움 · Ctrl+Z 되돌리기');
    return true;
  }

  // ---------------------------------------------------------------- 원본 사진 (프로그램 안에서만): photos_at(E, N, H) → 좋은 순서 사진 · photo_view → 그림 + 그 자리
  const PH = { list: [], i: 0, zoom: false, at: null, seq: 0 };
  const phBox = $('phBox'), phImg = $('phImg'), phMark = $('phMark');
  function phMsg(t) { $('phMsg').textContent = t || ''; }
  function phClose() { phBox.hidden = true; PH.at = null; PH.seq++; redraw(); }
  function phOpen(E, N, Z, w) {
    PH.at = w; PH.list = []; PH.i = 0; PH.zoom = false; PH.seq++;
    phBox.hidden = false; phImg.removeAttribute('src'); phMark.hidden = true;
    $('phName').textContent = ''; $('phNum').textContent = ''; phBox.dataset.i = '';
    setOn($('phZoom'), false);
    phMsg('사진 찾는 중…'); redraw();
    const seq = PH.seq;
    call('photos_at', E, N, Z).then((r) => {
      if (seq !== PH.seq) return;
      if (!r) { phClose(); return; }
      if (!r.ok || !Array.isArray(r.photos) || !r.photos.length) { phMsg((r && r.msg) || '사진 없음'); return; }
      PH.list = r.photos;
      phShow();
    });
  }
  function phShow() {
    const q = PH.list[PH.i];
    if (!q) return;
    const seq = ++PH.seq;
    $('phName').textContent = q.name;
    $('phNum').textContent = (PH.i + 1) + ' / ' + PH.list.length;
    $('phPrev').disabled = PH.i <= 0; $('phNext').disabled = PH.i >= PH.list.length - 1;
    phMsg('불러오는 중…');
    call('photo_view', q.name, q.u, q.v, PH.zoom).then((v) => {
      if (seq !== PH.seq || phBox.hidden) return;
      if (!v || !v.ok) { phMsg((v && v.msg) || '사진 못 읽음'); return; }
      phImg.onload = () => {
        if (seq !== PH.seq) return;
        phMark.style.left = (v.x / v.w * 100) + '%'; phMark.style.top = (v.y / v.h * 100) + '%';
        phMark.hidden = false; phMsg('');
        Object.assign(phBox.dataset, { i: String(PH.i), name: q.name, x: String(v.x), y: String(v.y), w: String(v.w), h: String(v.h) });
      };
      phImg.src = v.url;
    });
  }
  function phStep(d) { const i = clamp(PH.i + d, 0, PH.list.length - 1); if (i !== PH.i) { PH.i = i; phShow(); } }
  $('phPrev').addEventListener('click', () => phStep(-1));
  $('phNext').addEventListener('click', () => phStep(1));
  $('phZoom').addEventListener('click', () => { PH.zoom = !PH.zoom; setOn($('phZoom'), PH.zoom); phShow(); });
  $('phX').addEventListener('click', phClose);

  // ---------------------------------------------------------------- 오른쪽 메뉴 (JACK 1126 · 오른쪽 눌렀다 떼기 · 누른 자리에 맞는 항목만 · 묶음 사이 구분선)
  const IC = {
    center: '<circle cx="12" cy="12" r="3"/><path d="M12 2v5M12 17v5M2 12h5M17 12h5"/>',
    copy: '<rect x="8" y="8" width="12" height="12" rx="2"/><path d="M16 8V6a2 2 0 0 0-2-2H6a2 2 0 0 0-2 2v8a2 2 0 0 0 2 2h2"/>',
    shot: '<path d="M4 8h3l2-3h6l2 3h3v11H4z"/><circle cx="12" cy="13" r="3.5"/>',
    home: '<path d="M3 11l9-7 9 7"/><path d="M5.5 9.5V20h13V9.5"/>',
    top: '<path d="M12 3 4 8l8 5 8-5zM4 12l8 5 8-5M4 16l8 5 8-5"/>',
    north: '<path d="M12 3l5 17-5-4-5 4z"/>',
    dist: '<path d="M4 18 20 6"/><circle cx="4" cy="18" r="1.8"/><circle cx="20" cy="6" r="1.8"/><circle cx="12" cy="12" r="1.8"/>',
    area: '<path d="M5 6l13 2 2 10-14 1z"/>',
    height: '<path d="M7 4v16M4 7l3-3 3 3M4 17l3 3 3-3"/><path d="M13 18l7-9"/>',
    prof: '<path d="M3 17l4-6 4 3 4-7 6 8"/><path d="M3 21h18"/>',
    pipe: '<path d="M3 8h9M3 16h9"/><path d="M12 8a2.2 4 0 0 1 0 8"/><path d="M18 8v8M14 12h8"/>',
    edit: '<path d="M4 20h4L19 9l-4-4L4 16z"/><path d="M13 7l4 4"/>',
    del: '<path d="M5 7h14M10 7V4h4v3M7 7l1 13h8l1-13"/>',
    shore: '<path d="M2 5h4M18 5h4"/><path d="M6 5v15M18 5v15"/><path d="M6 10h12"/>',
    river: '<path d="M2 8c2.5-2 4.5 2 7 0s4.5 2 7 0 4.5 2 6 0"/><path d="M4 12v9M20 12v9"/><path d="M4 17h16" stroke-dasharray="2.5 2"/>',
    info: '<circle cx="12" cy="12" r="9"/><path d="M12 11v6M12 7.5v.5"/>',
    photo: '<rect x="3" y="5" width="18" height="14" rx="2"/><circle cx="9" cy="10" r="2"/><path d="M21 16l-5-5-8 8"/>',
    rview: '<circle cx="12" cy="6" r="2.6"/><path d="M12 9v6M9 21l3-6 3 6"/><path d="M4 17c0-1.6 2-2.8 5-3.3M20 17c0-1.6-2-2.8-5-3.3" opacity=".6"/>',
    xray: '<path d="M2 9h20"/><path d="M4 15h16" stroke-dasharray="2.5 2.5"/><path d="M2 9c3-4.5 17-4.5 20 0" opacity=".5"/>',
    eye: '<path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12z"/><circle cx="12" cy="12" r="3"/>',
    folder: '<path d="M4 6h5l2 2h9v10a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2z"/>',
    ck: '<path d="M12 3 4 21h16z"/><path d="M12 10v5"/>',
    crop: '<path d="M6 2v14a2 2 0 0 0 2 2h14"/><path d="M18 22V8a2 2 0 0 0-2-2H2"/>',
    dtm: '<path d="M2 19l6-9 4 5 3-4 7 8z"/><path d="M6.5 15h3.2M13.5 15.5h3.5" opacity=".55"/>',
    model: '<path d="M12 3l8 4.5v9L12 21l-8-4.5v-9z"/><path d="M4 7.5l8 4.5 8-4.5M12 12v9"/>',
    gs: '<ellipse cx="9.5" cy="10" rx="6" ry="3.4" transform="rotate(-28 9.5 10)"/><ellipse cx="16" cy="15" rx="4.2" ry="2.4" transform="rotate(18 16 15)" opacity=".7"/><circle cx="7" cy="17.5" r="2" opacity=".5"/>',
    ng: '<path d="M4 7l9-3 7 6-3 10-12-2z" stroke-dasharray="3 2.2"/><path d="M9.5 10.5l5 5M14.5 10.5l-5 5"/>',
    cut: '<circle cx="6" cy="6" r="3"/><circle cx="6" cy="18" r="3"/><path d="M20 4 8.1 15.9M14.5 14.5 20 20M8.1 8.1 12 12"/>',
    marker: '<path d="M12 21s-6-5.3-6-10a6 6 0 0 1 12 0c0 4.7-6 10-6 10z"/><circle cx="12" cy="11" r="2.2"/>',
  };
  // ---------------------------------------------------------------- 마커 (JACK 1221 «오른쪽 메뉴로 마커 · AI 에게 "여기 (마커) 에 ○○ 해 줘"»)
  //   번호 = 찍은 차례 (하나 지워도 다른 번호 그대로 · 다 지우면 1부터) · 자리 = 누른 땅 위 점 (관 위를 눌렀으면 그 관 위 점 + 관 번호 · 측점)
  //   화면 위 핀 + 번호 (덧그림 · 늘 보임) · 저장 · 되돌리기 안 함 (임시 · 화면을 닫으면 사라짐) · AI 명령 markers.list · marker.add · markers.clear · pipe.add {markers}
  const MK = { list: [], no: 1 }, MK_COL = '#2f81f7', MK_UP = 30;
  function mkAdd(e, n, z, src, s) {                                      // e, n = 관로 좌표 · z = 절대 EL · src · s = 관 번호 · 측점 (없으면 null)
    const m = { no: MK.no++, e: e, n: n, z: z, src: src == null ? null : src, s: s == null ? null : s };
    MK.list.push(m);
    redraw();
    return m;
  }
  function mkClear(nos) {                                                // nos = 지울 번호들 (없으면 모두) → 지운 수
    const n0 = MK.list.length;
    MK.list = nos ? MK.list.filter((m) => nos.indexOf(m.no) < 0) : [];
    if (!MK.list.length) MK.no = 1;
    redraw();
    return n0 - MK.list.length;
  }
  function mkAt(x, y) {                                                  // 화면 (x, y) 가까운 마커 (핀 머리 · 땅 점 14 px 안) · 없으면 null
    let best = null, bd = 14;
    for (const m of MK.list) {
      const b = toScr(m.e, m.n, m.z);
      if (!b) continue;
      const d = Math.min(Math.hypot(b[0] - x, b[1] - y), Math.hypot(b[0] - x, b[1] - MK_UP - y));
      if (d < bd) { bd = d; best = m; }
    }
    return best;
  }
  function mkFromCtx(w, L, pk) {                                         // 오른쪽 메뉴 «마커 찍기»: 관 위 = 그 관 위 점 · 아니면 누른 모델 면
    let m;
    if (L && pk) { const p = pickPoint(L, pk); m = mkAdd(p[0], p[1], p[3], L.src, L.cum[pk.k] + (L.cum[pk.k + 1] - L.cum[pk.k]) * pk.t); }
    else m = mkAdd(w[0] - TX, w[1] - TY, w[2] - TZ, null, null);
    toast('마커 ' + m.no + '번' + (m.src != null ? ' · 관 ' + (m.src + 1) + '번 · 측점 ' + m.s.toFixed(1) + ' m' : ''));   // 관 번호 = 속성표 번호 (src + 1)
  }
  function mkOv() {                                                      // 핀: 땅 점 → 대 → 번호 머리 (돌려도 그 자리)
    if (!MK.list.length) return;
    ov.save();
    ov.font = '700 12.5px Malgun Gothic, Segoe UI, sans-serif'; ov.textAlign = 'center'; ov.textBaseline = 'middle';
    for (const m of MK.list) {
      const b = toScr(m.e, m.n, m.z);
      if (!b) continue;
      const t = String(m.no), r = Math.max(11, ov.measureText(t).width / 2 + 6), hx = b[0], hy = b[1] - MK_UP;
      ov.beginPath(); ov.moveTo(b[0], b[1]); ov.lineTo(hx, hy + r);
      ov.strokeStyle = PIN_DARK; ov.lineWidth = 4.5; ov.stroke(); ov.strokeStyle = '#ffffff'; ov.lineWidth = 2; ov.stroke();
      ov.beginPath(); ov.arc(b[0], b[1], 4, 0, 2 * Math.PI); ov.fillStyle = MK_COL; ov.fill(); ov.strokeStyle = '#ffffff'; ov.lineWidth = 1.5; ov.stroke();
      ov.beginPath(); ov.arc(hx, hy, r, 0, 2 * Math.PI); ov.fillStyle = MK_COL; ov.fill(); ov.strokeStyle = PIN_DARK; ov.lineWidth = 4; ov.stroke(); ov.strokeStyle = '#ffffff'; ov.lineWidth = 2; ov.stroke();
      ov.fillStyle = '#ffffff'; ov.fillText(t, hx, hy + 0.5);
    }
    ov.restore();
  }
  const ctxEl = $('ctxMenu');
  const CTX = { open: false, items: [], at: null };
  function ctxClose() {
    if (!CTX.open) return;
    CTX.open = false; CTX.items = []; CTX.at = null;
    ctxEl.hidden = true; ctxEl.textContent = '';
    $('ctxDot').hidden = true;
  }
  function ctxPlace(cx, cy) {
    const mw = ctxEl.offsetWidth, mh = Math.min(ctxEl.scrollHeight, innerHeight - 16);
    ctxEl.style.maxHeight = (innerHeight - 16) + 'px';
    let l = cx + 2, t = cy + 2;
    if (l + mw > innerWidth - 8) l = cx - mw - 2;
    if (t + mh > innerHeight - 8) t = Math.max(8, innerHeight - 8 - mh);
    ctxEl.style.left = Math.max(8, Math.min(l, innerWidth - mw - 8)) + 'px';
    ctxEl.style.top = Math.max(8, t) + 'px';
  }
  function viewHome() {
    if (!mesh) return;
    const mn = mesh.meta.min, mx = mesh.meta.max;
    V.tgt = [(mn[0] + mx[0]) / 2, (mn[1] + mx[1]) / 2, mn[2] + (mx[2] - mn[2]) * 0.3];
    V.d = Math.hypot(mx[0] - mn[0], mx[1] - mn[1]) * 0.85 * devFit(); V.az = 25; V.el = 38;
    setOn($('bTop'), false); redraw();
  }
  function copyXYZ(E, N, Z) {
    const t = E.toFixed(3) + ', ' + N.toFixed(3) + ', ' + Z.toFixed(3);
    const ok = () => toast('복사됨 · X ' + E.toFixed(3) + ' · Y ' + N.toFixed(3) + ' · Z ' + Z.toFixed(3) + ' · ' + (P.crs || 'EPSG:5186'));
    if (HOST()) hostCall('copy_text', t).then((r) => (r && r.ok !== false ? ok() : copyText(t)), () => copyText(t));
    else copyText(t);
  }
  function shotSave() {
    if (dirty) { dirty = false; draw(); }
    const c = document.createElement('canvas');
    c.width = cv.width; c.height = cv.height;
    const g = c.getContext('2d');
    g.fillStyle = '#1b1f26'; g.fillRect(0, 0, c.width, c.height);
    g.drawImage(cv, 0, 0); g.drawImage(ovc, 0, 0);
    const url = c.toDataURL('image/png'), d = new Date(), z2 = (v) => String(v).padStart(2, '0');
    const name = String(P.title || '3D').replace(/[\\/:*?"<>|]+/g, '_') + '_' + d.getFullYear() + z2(d.getMonth() + 1) + z2(d.getDate()) + '_' + z2(d.getHours()) + z2(d.getMinutes()) + '.png';
    if (HOST()) {
      call('save_image', { name: name, data: url }).then((r) => {
        if (r && r.ok) toast('저장 · ' + r.path, () => hostCall('copy_text', String(r.path)).then(() => toast('복사됨'), () => copyText(String(r.path))));
        else if (r) toast(r.msg || '저장 안 됨');
      });
    } else {
      const a = document.createElement('a');
      a.href = url; a.download = name; document.body.appendChild(a); a.click(); a.remove();
      toast('내려받기 · ' + name);
    }
  }
  // 검사점 찍기: 파일이 열려 있으면 지금 고른 검사점 (없으면 10 m 안 가까운 것) 을 이 자리로 · 없으면 파일 고르기부터 (고른 뒤 가까운 검사점)
  async function ckHere(w) {
    const fresh = !CK.pts.length;
    if (fresh && !(await ckLoad())) return;
    ckShow();
    if (fresh || CK.active < 0) {
      let bi = -1, bd = 10;
      CK.pts.forEach((p, i) => { const d = Math.hypot(p.E - ORG[0] - w[0], p.N - ORG[1] - w[1]); if (d < bd) { bd = d; bi = i; } });
      if (bi < 0) { toast('10 m 안 검사점 없음 · 점을 고르고 모델에서 누르기'); return; }
      CK.active = bi;
    }
    const nm = CK.pts[CK.active].name;
    ckMeasure({ p: w });
    toast('검사점 «' + nm + '» 찍음');
  }
  function ctxOpen(cx, cy, x, y) {
    ctxClose();
    if (!mesh || !dlgBack.hidden) return;
    vwNow();
    const h = pickAt(x, y), w = h ? h.p.slice() : null, host = !!HOST();
    const E = w ? w[0] + ORG[0] : 0, N = w ? w[1] + ORG[1] : 0, Z = w ? w[2] + H0 : 0;
    const src = S.pipes && lines.length ? lineAt('v', x, y) : -1, L = src >= 0 ? lines.find((q) => q.src === src) : null, pk = L ? pickOf('v', L, x, y) : null;
    const G = [[], [], [], []];                                          // 보기 · 재기 · 관로 · 기타
    const CLR = new Set(['pInfo', 'pEdit', 'pShore', 'pRiver', 'pCut', 'pDel', 'photo', 'ck', 'center']);    // 재기 · 잘라내기를 끝내고 할 것
    const wrap = (id, fn) => (fn && CLR.has(id) ? (...q) => { msClear(); return fn(...q); } : fn);
    const it = (g, id, ic, t, fn, o) => {
      const e = Object.assign({ id: id, ic: ic, t: t, fn: wrap(id, fn) }, o || {});
      if (e.sub && CLR.has(id)) e.sub = e.sub.map((q) => [q[0], q[1], wrap(id, q[2])]);
      G[g].push(e);
    };
    // JACK 1127 «빨간 줄 그은 건 오른쪽 메뉴에서 빼 · 옵션창에서 수행»: 좌표 복사 · 처음 시점 · 위에서 · 북쪽 · 맨땅 · 결과물 폴더 · 검사점 · 잘라내기 · 땅 아님 지정 = 옵션 칸 단추로
    if (w) it(0, 'center', 'center', '여기 가운데로', () => { V.tgt = w.slice(); redraw(); });
    if (w) it(0, 'mkAdd', 'marker', '마커 찍기', () => mkFromCtx(w, L, pk));   // 마커 (JACK 1221 · AI 에게 «여기 · 1번»)
    const mkHit = mkAt(x, y);
    if (mkHit) it(0, 'mkDel', 'del', '마커 ' + mkHit.no + '번 지우기', () => mkClear([mkHit.no]), { warn: true });
    else if (MK.list.length) it(0, 'mkClr', 'del', '마커 모두 지우기', () => mkClear(), { warn: true });
    it(0, 'shot', 'shot', '화면 그림 저장', shotSave);
    if (GS.ok && GS.prog && mesh.parts.length) it(0, 'gs', GS.on ? 'model' : 'gs', GS.on ? '모델 보기' : '가우시안 보기', () => gsSet(!GS.on));
    else if (GS.ok && GS.prog && DT.on) it(0, 'gs', 'gs', '가우시안 보기', () => gsSet(true));
    it(1, 'mDist', 'dist', '거리 재기', () => msStart('dist', w));
    it(1, 'mArea', 'area', '면적 재기', () => msStart('area', w));
    it(1, 'mHeight', 'height', '높이 차 (두 점)', () => msStart('height', w));
    it(1, 'mProf', 'prof', '지형 단면 (두 점)', () => msStart('prof', w));
    if (L && pk) {
      it(2, 'pInfo', 'info', '관 정보 · 그 자리 단면', () => { cardShow(L, pk, [x, y]); secShow(true, { src: L.src, k: pk.k, t: pk.t }); });
      it(2, 'pProf', 'prof', '종단 보기', () => pfOpen('pipe', L.src));
      it(2, 'pEdit', 'edit', '이 관 고치기', () => { cardHide(); edMode(true); ED.sel = L.src; ED.hi = -1; ED.hov = -1; redraw(); });
      it(2, 'pShore', 'shore', '이 관에 가시설 넣기', null, { sub: SHORE_T.map((t) => [t, { panel: '간이흙막이', hpile: '토류벽', sheet: '시트파일' }[t], () => shoreFrom(L, pk, t)]) });
      if (RV) it(2, 'pRiver', 'river', '여기서 하천 추진 · 횡단', null, { sub: [['jack', '추진', () => rvFrom(L, pk, 'jack')], ['open', '횡단', () => rvFrom(L, pk, 'open')]] });
      it(2, 'pCut', 'cut', '여기서 관 자르기', () => { const r = pipeCut(L.src, pk); if (r) toast('관 자름 · «' + r.na + '» · «' + r.nb + '»'); });
      it(2, 'pDel', 'del', '이 관 지우기', () => pipeDel(L.src), { warn: true });
    }
    const rdS = L ? null : (w && GD.show ? GD.sites.slice().reverse().find((s) => s.kind === 'road' && gdRoadHit(s, w[0], w[1])) : null) || (catIs('grade') && GD.sites[GD.sel] && GD.sites[GD.sel].kind === 'road' ? GD.sites[GD.sel] : null);
    if (rdS) it(2, 'rProf', 'prof', '종단 보기 · ' + rdS.name, () => pfOpen('road', rdS.id));
    else if (!L && ED.on && ED.sel >= 0) it(2, 'pProf', 'prof', '종단 보기 (고른 관)', () => pfOpen('pipe', ED.sel));
    if (!(L && pk) && w) it(2, 'pNew', 'pipe', '여기서 새 관 그리기', () => msStart('pipe', w));
    // 로드뷰 보기 (JACK 1214 «원본 사진 보기 자리에 · 팝업으로») — 누른 자리에서 가장 가까운 카카오 로드뷰를 작은 창으로 (프로그램 안에서만)
    if (w && host) it(3, 'rview', 'rview', '로드뷰 보기', () => { call('roadview_at', E, N).then((r) => { if (r && r.ok === false) toast(String(r.msg || '로드뷰 열기 실패')); }, (e) => toast(errText(e))); });
    it(3, 'xray', 'xray', xray ? '투시 끄기' : '투시 켜기', () => $('bXray').click());
    if (lines.length) it(3, 'pipes', 'eye', S.pipes ? '관로 숨기기' : '관로 보이기', () => setPipes(!S.pipes));
    const ngi = w && ngShown() ? ngAt(w) : -1;
    if (ngi >= 0) it(3, 'ngDel', 'del', '이 땅 아님 지우기', () => ngAsk(ngi), { warn: true });
    if (w) {
      const hd = document.createElement('div');
      hd.className = 'cHd'; hd.title = (P.crs || 'EPSG:5186') + ' · X = 동 · Y = 북 · Z = 표고 (' + (P.height || 'EGM2008') + ')';
      hd.textContent = 'X ' + E.toFixed(2) + ' · Y ' + N.toFixed(2) + ' · Z ' + Z.toFixed(2);
      ctxEl.appendChild(hd);
    }
    G.filter((g) => g.length).forEach((g, gi) => {
      if (gi) { const s = document.createElement('div'); s.className = 'sep'; ctxEl.appendChild(s); }
      for (const r of g) {
        const b = document.createElement('button');
        b.type = 'button'; b.className = 'ci' + (r.warn ? ' warn' : ''); b.dataset.id = r.id; b.setAttribute('role', 'menuitem');
        b.innerHTML = '<svg viewBox="0 0 24 24">' + IC[r.ic] + '</svg><span></span>';
        b.querySelector('span').textContent = r.t;
        ctxEl.appendChild(b);
        CTX.items.push(r.id);
        if (r.sub) {
          const sub = document.createElement('div');
          sub.className = 'sub'; sub.hidden = true; sub.dataset.of = r.id;
          r.sub.forEach(([sid, st, fn]) => {
            const sb = document.createElement('button');
            sb.type = 'button'; sb.dataset.id = r.id + ':' + sid; sb.textContent = st;
            sb.addEventListener('click', (e) => { e.stopPropagation(); ctxClose(); fn(); });
            sub.appendChild(sb);
          });
          ctxEl.appendChild(sub);
          b.addEventListener('click', (e) => { e.stopPropagation(); sub.hidden = !sub.hidden; ctxPlace(cx, cy); });
        } else b.addEventListener('click', (e) => { e.stopPropagation(); ctxClose(); r.fn(); });
    { const d = $('ctxDot'); d.style.left = cx + 'px'; d.style.top = cy + 'px'; d.hidden = false; }      // ★[JACK 1221] 오른쪽 메뉴가 열린 동안 누른 자리에 빨간 점 (어디를 찍고 열었는지) · 닫히면 사라짐
      }
    });
    CTX.open = true; CTX.at = w ? { x: x, y: y, E: E, N: N, Z: Z, src: L ? L.src : -1 } : { x: x, y: y, src: L ? L.src : -1 };
    ctxEl.hidden = false;
    ctxPlace(cx, cy);
  }
  function shoreFrom(L, pk, t) {
    if (shBox.hidden) shOpen(true); else if ($('side').hidden) sideShow(true);
    shArm(t);
    const s = round(L.cum[pk.k] + (L.cum[pk.k + 1] - L.cum[pk.k]) * pk.t, 2), p = pickPoint(L, pk);
    SH.a = { src: L.src, s: s, e: p[0], n: p[1], g: p[3] };
    shUI(); redraw();
  }
  window.addEventListener('pointerdown', (e) => { if (CTX.open && !ctxEl.contains(e.target)) ctxClose(); }, true);
  window.addEventListener('blur', ctxClose);
  window.addEventListener('resize', ctxClose);

  // ---------------------------------------------------------------- 종단 보기 (JACK 1216 «관로 · 도로를 고르고 오른쪽 메뉴 → 아래에 길게 종단 · 두 번 누르면 절점 · 절점을 움직이면 객체도»)
  //   관로 = 땅 (매끈한 땅 · 토피 기준) + 관 (굵기 그대로) + 절점 · 도로 = 계획고 선 + 점 + 경사 % · 휠 = 가로 확대 · 빈 곳 끌기 = 좌우 옮기기
  //   절점 위아래 끌기 = 3D 의 높이 조정과 같은 셈 (관 = zPrep/zPut 한계 · 되돌리기 Ctrl+Z / 도로 = gdRoadNodeZ «점마다 높이»)
  const PF = { on: false, kind: '', src: -1, id: 0, a: 0, b: 1, sel: -1, hs: null, d: null, sig: '', map: null };
  const pfCv = $('pfCv');
  function pfObj() {                                                     // → {len, at(s) → {e, n, z, g}, nd: [{s, z}], r, name} · 없으면 null
    if (PF.kind === 'pipe') {
      const L = lines.find((q) => q.src === PF.src);
      if (!L) return null;
      // 땅 = 원지반 · 만든 도로 · 부지 위는 그 계획면 (JACK 1216 «도로로 구축한 구간에 관로를 그리면 도로 표면이 원지반») · 가장자리가 뭉개지지 않게 0.5 m (긴 관 = 길이/800) 마다 읽음
      const n = L.cum.length, P = [], st = Math.max(0.5, L.len / 800), hA = (e, m) => (GD_READY ? gdHAt(e, m) : NaN), raw = (k) => (Number.isFinite(L.g[k]) ? L.g[k] : gAt(L, k));
      for (let k = 0; k < n; k++) {
        const a = k * 3, c = { s: L.cum[k], z: zcAt(L, k), g: gAt(L, k), e: L.pts[a], n: L.pts[a + 1] }; c.rd = Number.isFinite(hA(c.e, c.n)); P.push(c);
        if (k + 1 === n) break;
        const ds = L.cum[k + 1] - L.cum[k], m = Math.ceil(ds / st - 1e-9), z1 = zcAt(L, k + 1), g0 = raw(k), g1 = raw(k + 1);
        for (let j = 1; j < m; j++) { const t = j / m, e = L.pts[a] + (L.pts[a + 3] - L.pts[a]) * t, q = L.pts[a + 1] + (L.pts[a + 4] - L.pts[a + 1]) * t, h = hA(e, q), on = Number.isFinite(h); P.push({ s: L.cum[k] + ds * t, z: c.z + (z1 - c.z) * t, g: on ? h : g0 + (g1 - g0) * t, e: e, n: q, rd: on }); }
      }
      return { L: L, P: P, len: L.len, r: L.dia / 2, nd: L.ctrl.map((k) => ({ s: L.cum[k], z: zcAt(L, k), g: gAt(L, k) })), name: (L.base || L.label || '관') + ' · ' + dTxt(L.dia) };
    }
    const s = GD.sites.find((q) => q.id === PF.id);
    if (!s) return null;
    const b = gdRes(s).road;
    if (!b || !b.ok) return null;
    const P = b.axis.map((q) => ({ s: q.s, z: q.z, e: q.e, n: q.n })), W = gdW(s);
    const nd = W.map((p, i) => { let m = P[0], d = Infinity; for (const q of P) { const t = (q.e - p[0]) * (q.e - p[0]) + (q.n - p[1]) * (q.n - p[1]); if (t < d) { d = t; m = q; } }
      if (i === 0) m = P[0]; else if (i === W.length - 1) m = P[P.length - 1];
      return { s: m.s, z: m.z }; });
    return { S: s, P: P, len: P[P.length - 1].s, r: 0, nd: nd, name: s.name + ' · ' + RD.TYPES[s.rt].short };
  }
  function pfAt(O, s) {
    const P = O.P; s = clamp(s, 0, O.len);
    let k = 0; while (k + 2 < P.length && P[k + 1].s < s) k++;
    const a = P[k], b = P[k + 1], t = b.s > a.s ? (s - a.s) / (b.s - a.s) : 0, f = (c) => a[c] + (b[c] - a[c]) * t;
    return { s: s, z: f('z'), g: a.g == null ? NaN : f('g'), e: f('e'), n: f('n') };
  }
  // 곡관 (JACK 1216 «곡관 목록 · 표현은 DH 관로 애드인 참고» · BendLabel.cs 와 같은 규격 · 조합 · 글 꼴): 가장 가까운 규격 11¼ · 22½ · 45 (하나 또는 둘 · 90° 는 안 씀)
  //   11¼° 아래 꺾임: 주철 · 비금속 = 앞뒤 직선 반씩의 6 m 이음들이 허용 굴곡각 (KP 형) 의 반씩 나눠 받으면 곡관 없음 (애드인 JointLayout 을 줄인 셈) · 강관 = 5⅝° 아래 없음
  const PF_BEND = [[11.25], [22.5], [45], [22.5, 11.25], [45, 11.25], [45, 22.5], [45, 45]], PF_BNM = { 45: '45', 22.5: '22+1/2', 11.25: '11+1/4' };
  function pfBends(O) {
    const L = O.L, out = [], N = O.nd, dn = Math.round(L.dia * 1000), al = dn <= 150 ? 5 : dn <= 300 ? 4 : dn <= 500 ? 3 : dn <= 700 ? 2 : 1.5;
    for (let i = 1; i + 1 < N.length; i++) {
      const p = [i - 1, i, i + 1].map((k) => { const c = L.ctrl[k] * 3; return [L.pts[c], L.pts[c + 1]]; }), u = [p[1][0] - p[0][0], p[1][1] - p[0][1]], v = [p[2][0] - p[1][0], p[2][1] - p[1][1]], a = N[i].s - N[i - 1].s, b = N[i + 1].s - N[i].s;
      if (!(a > 0.01 && b > 0.01)) continue;
      const H = Math.abs(Math.atan2(u[0] * v[1] - u[1] * v[0], u[0] * v[0] + u[1] * v[1])) * 180 / Math.PI;
      const Vd = L.hasZ ? Math.abs(Math.atan((N[i + 1].z - N[i].z) / b) - Math.atan((N[i].z - N[i - 1].z) / a)) * 180 / Math.PI : 0;   // 높이를 안 정한 관 (땅 따라감) = 수직곡관 안 셈
      for (const [deg, vert] of [[H, false], [Vd, true]]) {
        const none = L.mat === 'steel' ? 5.625 : Math.min(11.24, (Math.floor(a / 12) + Math.floor(b / 12) + 1) * al * 0.5);
        if (deg <= Math.max(none, 0.05)) continue;
        let best = PF_BEND[0], bd = Infinity;
        for (const c of PF_BEND) { const d = Math.abs(deg - c.reduce((x, y) => x + y, 0)); if (d < bd - 1e-9) { bd = d; best = c; } }
        out.push({ i: i, s: N[i].s, vert: vert, deg: deg, t1: vert ? '수직곡관' : '수평곡관', t2: 'D=' + dn + 'x' + (best.length === 2 && best[0] === best[1] ? PF_BNM[best[0]] + '°X2EA' : best.map((q) => PF_BNM[q]).join('°+') + '°') });
      }
    }
    return out;
  }
  function pfTees(L) {                                                   // 이 관에서 갈라진 자리 (분기관 · JACK 1216)
    const out = [];
    lines.forEach((B) => { if (B !== L) pipeLink(B).forEach((q) => { if (q && q.mid && q.Q === L) out.push({ i: -1 - out.length, s: q.s, g: gAt(L, q.k) + (gAt(L, q.k + 1) - gAt(L, q.k)) * q.t, vert: false, deg: 0, t1: '분기관', t2: 'D' + Math.round(L.dia * 1000) + 'x' + Math.round(B.dia * 1000) }); }); });
    return out;
  }
  function pfValves(L) { if (!VC.list.length) return []; vcSync(); return VC.list.map((v, i) => ({ name: v.name, dim: vcDim(v), G: VC.geo[i] && VC.geo[i].src === L.src ? Object.assign({ wall: v.wall }, VC.geo[i]) : null })).filter((q) => q.G); }
  function pfOpen(kind, id) {
    if (kind === 'road') { PF.id = id; const i = GD.sites.findIndex((q) => q.id === id); if (i >= 0 && GD.sel !== i) { GD.sel = i; GD.rsel = -1; GD.sig = ''; } } else PF.src = id;
    Object.assign(PF, { on: true, kind: kind, a: 0, b: 1, sel: -1, hs: null, d: null, sig: '' });
    if (!pfObj()) { PF.on = false; toast('종단을 못 만듦'); return; }
    $('pfDlg').hidden = false; document.body.classList.add('pfOn'); redraw();
  }
  function pfClose() { if (!PF.on) return; if (PF.d) pfUp(); PF.on = false; $('pfDlg').hidden = true; document.body.classList.remove('pfOn'); redraw(); }
  function pfSync() {                                                    // 그리기마다: 바뀐 것이 있을 때만 다시 그림
    if (!PF.on) return;
    const O = pfObj();
    if (!O) { pfClose(); return; }
    const w = pfCv.clientWidth, h = pfCv.clientHeight, dp = window.devicePixelRatio || 1;
    const VS = O.L ? pfValves(O.L) : [];                                 // 이 관의 밸브실
    const sig = [VS.length ? vcVer() + VS.map((q) => q.name).join() : '', O.L ? O.L.mat + O.L.dia + JSON.stringify(O.L.shore) : '', w, h, dp, PF.a, PF.b, PF.sel, PF.hs, PF.d ? 1 : 0, O.name, O.len, O.nd.map((q) => q.s.toFixed(2) + ',' + q.z.toFixed(3)).join(';'), O.P.length, O.L ? O.P.reduce((v, q) => v + q.g, 0).toFixed(2) : O.P.reduce((v, q) => v + q.z, 0).toFixed(2)].join('|');
    if (sig === PF.sig || w < 50) return;
    PF.sig = sig;
    pfCv.width = Math.round(w * dp); pfCv.height = Math.round(h * dp);
    const c = pfCv.getContext('2d'); c.setTransform(dp, 0, 0, dp, 0, 0); c.clearRect(0, 0, w, h);
    // 아래 표 (도면 종단처럼 · JACK 1216 «기본적인 라벨»): 절점마다 측점 · 지반고 · 관 중심고 · 관저고 · 토피 / 도로 = 측점 · 계획고
    const BD = O.L ? [['측점 (m)', (q) => q.s.toFixed(1)], ['지반고', (q) => q.g.toFixed(2)], ['관저고', (q) => (q.z - O.r).toFixed(2)], ['토피 (m)', (q) => (q.g - q.z - O.r).toFixed(2)]]
      : [['측점 (m)', (q) => q.s.toFixed(1)], ['계획고', (q) => q.z.toFixed(2)]], RH = 17;
    const x0 = 72, x1 = w - 26, BN = O.L ? pfBends(O).concat(pfTees(O.L)) : [], SHR = O.L ? O.L.shore : [], y0 = BN.length ? 90 : VS.length ? 28 : 16, y1 = h - 8 - BD.length * RH, yb = y1 - (SHR.length ? 24 : 4), s0 = PF.a * O.len, s1 = PF.b * O.len, X = (s) => x0 + (s - s0) / (s1 - s0) * (x1 - x0);
    let lo = Infinity, hi = -Infinity;
    const see = [pfAt(O, s0), pfAt(O, s1)].concat(O.P.filter((q) => q.s >= s0 && q.s <= s1));
    see.forEach((q) => { lo = Math.min(lo, q.z - O.r); hi = Math.max(hi, q.z + O.r); if (Number.isFinite(q.g)) { lo = Math.min(lo, q.g); hi = Math.max(hi, q.g); } });
    VS.forEach(({ G }) => { if (G.s + G.b1 >= s0 && G.s - G.b1 <= s1) { lo = Math.min(lo, G.zx); hi = Math.max(hi, G.g); } });
    const mid = (lo + hi) / 2, sp = Math.max(hi - lo, 2) * 1.25; lo = mid - sp / 2; hi = mid + sp / 2;
    if (PF.d && PF.d.rng) [lo, hi] = PF.d.rng;                           // 끄는 동안 눈금은 그대로 (손 따라 정확히)
    const Z = (z) => yb - (z - lo) / (hi - lo) * (yb - y0);
    PF.map = { x0: x0, x1: x1, y0: y0, y1: yb, s0: s0, s1: s1, lo: lo, hi: hi, X: X, Z: Z };
    c.font = '11px "맑은 고딕", sans-serif';
    const nice = (v) => { const e = Math.pow(10, Math.floor(Math.log10(v))), m = v / e; return (m <= 1 ? 1 : m <= 2 ? 2 : m <= 5 ? 5 : 10) * e; };
    const zs = nice((hi - lo) / 4), ss = nice((s1 - s0) / Math.max(3, (x1 - x0) / 110));
    c.lineWidth = 1; c.strokeStyle = 'rgba(255,255,255,0.09)'; c.fillStyle = '#8f99a8';
    c.textAlign = 'right'; c.textBaseline = 'middle';
    for (let z = Math.ceil(lo / zs) * zs; z <= hi; z += zs) { const y = Z(z); c.beginPath(); c.moveTo(x0, y); c.lineTo(x1, y); c.stroke(); c.fillText(z.toFixed(zs < 1 ? 1 : 0), x0 - 7, y); }
    c.textAlign = 'center'; c.textBaseline = 'top';
    for (let s = Math.ceil(s0 / ss - 1e-9) * ss; s <= s1 + 1e-6; s += ss) { const x = X(s); c.beginPath(); c.moveTo(x, y0); c.lineTo(x, y1); c.stroke(); }
    c.save(); c.beginPath(); c.rect(x0 - 8, 0, x1 - x0 + 16, y1); c.clip();
    const path = (f) => { c.beginPath(); O.P.forEach((q, i) => (i ? c.lineTo(X(q.s), Z(f(q))) : c.moveTo(X(q.s), Z(f(q))))); };
    if (O.L) {                                                           // 관로: 땅 + 관
      path((q) => q.g); c.lineTo(X(O.len), y1); c.lineTo(X(0), y1); c.closePath(); c.fillStyle = 'rgba(150,116,74,0.20)'; c.fill();
      path((q) => q.g); c.strokeStyle = '#c9a26b'; c.lineWidth = 1.8; c.stroke();
      for (let i = 0; i < O.P.length; i++) {                             // 도로 · 부지 계획면 구간 = 굵은 주황 + 이름
        if (!O.P[i].rd) continue;
        let j = i; while (j + 1 < O.P.length && O.P[j + 1].rd) j++;
        c.beginPath(); for (let k = i; k <= j; k++) (k > i ? c.lineTo(X(O.P[k].s), Z(O.P[k].g)) : c.moveTo(X(O.P[k].s), Z(O.P[k].g))); c.strokeStyle = '#f5a524'; c.lineWidth = 3.4; c.stroke();
        const a = clamp(X(O.P[i].s), x0, x1), b = clamp(X(O.P[j].s), x0, x1), t = '계획면'; if (b - a > 44) { c.fillStyle = '#f5a524'; c.textAlign = 'center'; c.textBaseline = 'middle'; c.fillText(t, (a + b) / 2, Z(O.P[(i + j) >> 1].g) + 13); }
        i = j;
      }
      VS.forEach(({ G }) => {                                            // 밸브실 (JACK 1216): 굴착 (점선 · 가시설 = 그 색) → 버림 · 바닥판 · 몸통 (속 빈 곳) · 맨홀 목 — 관 방향으로 자른 모양
        const bx = (h, z0, z1, f, st) => { const a = X(G.s - h), b = X(G.s + h); c.fillStyle = f; c.fillRect(a, Z(z1), b - a, Z(z0) - Z(z1)); if (st) { c.strokeStyle = st; c.lineWidth = 1.2; c.strokeRect(a, Z(z1), b - a, Z(z0) - Z(z1)); } };
        const gl = pfAt(O, G.s - G.b1).g, gr = pfAt(O, G.s + G.b1).g;
        c.beginPath(); c.moveTo(X(G.s - G.b1), Z(gl)); c.lineTo(X(G.s - G.b0), Z(G.zx)); c.lineTo(X(G.s + G.b0), Z(G.zx)); c.lineTo(X(G.s + G.b1), Z(gr));
        c.fillStyle = 'rgba(17,22,29,0.55)'; c.fill(); c.strokeStyle = G.shore ? SHORE_COL[G.shore] : '#c9a26b'; c.lineWidth = G.shore ? 2.6 : 1.2; c.setLineDash(G.shore ? [] : [4, 3]); c.stroke(); c.setLineDash([]);
        bx(G.fb + VC_BASE.off, G.zx, G.zb, '#8d8677');
        if (G.hin != null) { bx(G.fb, G.zb, G.zb + G.tbs, '#9db4d6', '#5f7fae'); bx(G.Lo / 2, G.zb + G.tbs, G.zt, '#9db4d6', '#5f7fae'); const w0 = Math.max(0.1, G.Lo / 2 - G.wall); bx(w0, G.zb + G.tbs, Math.max(G.zb + G.tbs, G.zt - G.ts), '#1d2735', '#5f7fae'); }
        else bx(G.Lo / 2, G.zb, G.zt, 'rgba(157,180,214,0.55)', '#5f7fae');
        if (G.neck) bx(VC_NECK, G.zt, G.g, '#9db4d6', '#5f7fae');
      });
      const up = O.P.map((q) => [X(q.s), Z(q.z + O.r)]), dnL = O.P.map((q) => [X(q.s), Z(q.z - O.r)]), thin = up[0] && Math.abs(up[0][1] - dnL[0][1]) < 4;
      if (thin) { path((q) => q.z); c.strokeStyle = O.L.color; c.lineWidth = 4; c.stroke(); } else {
        c.beginPath(); up.concat(dnL.reverse()).forEach((p, i) => (i ? c.lineTo(p[0], p[1]) : c.moveTo(p[0], p[1]))); c.closePath();
        c.globalAlpha = 0.45; c.fillStyle = O.L.color; c.fill(); c.globalAlpha = 1; c.strokeStyle = O.L.color; c.lineWidth = 1.4; c.stroke(); }
    } else { path((q) => q.z); c.strokeStyle = '#f5a524'; c.lineWidth = 3; c.lineJoin = 'round'; c.stroke(); }
    c.textBaseline = 'middle';
    O.nd.forEach((q) => { const x = X(q.s); c.strokeStyle = 'rgba(255,255,255,0.22)'; c.lineWidth = 1; c.beginPath(); c.moveTo(x, O.L ? Z(q.g) : Z(q.z)); c.lineTo(x, y1); c.stroke(); });   // 절점 세로선 → 표
    if (O.L) { const m = pfAt(O, PF.map.s0 + (PF.map.s1 - PF.map.s0) * 0.03); c.textAlign = 'left'; c.fillStyle = '#c9a26b'; c.fillText('원지반', X(m.s), Math.max(Z(m.g) - 9, y0)); }
    O.nd.forEach((q, i) => {
      const x = X(q.s), y = Z(q.z), on = i === PF.sel, nx = O.nd[i + 1];
      if (nx) {                                                          // 구간: 관경 · 거리 · 경사 (자리가 좁으면 짧게)
        const ds = nx.s - q.s, gr = ((nx.z - q.z) / Math.max(ds, 0.01) * 100).toFixed(1) + ' %', a = clamp(x, x0, x1), b = clamp(X(nx.s), x0, x1), T = [(O.L ? MAT_NAME[O.L.mat] + ' ' + dTxt(O.L.dia) + ' · ' : '') + 'L ' + ds.toFixed(1) + ' m · ' + gr, O.L ? MAT_SHORT[O.L.mat] + ' ' + dTxt(O.L.dia) + ' · ' + gr : 'L ' + ds.toFixed(1) + ' · ' + gr, gr].find((t) => c.measureText(t).width + 18 < b - a);
        if (T) { const mx = (a + b) / 2, hw = c.measureText(T).width / 2 + 3, ys = [mx - hw, mx, mx + hw].map((v) => Z(pfAt(O, PF.map.s0 + (v - x0) / (x1 - x0) * (PF.map.s1 - PF.map.s0)).z - O.r)), ty = O.L ? Math.min(Math.max(...ys) + 13, yb - 7) : Math.max(Math.min(...ys) - 13, y0 + 4);   // 글 폭 안에서 관이 가장 낮은 곳 아래 (비탈에서 안 겹치게)
        c.textAlign = 'center'; c.fillStyle = '#aeb8c6'; c.fillText(T, mx, ty); }
      }
      c.beginPath(); c.arc(x, y, on ? 7 : 5.5, 0, 6.2832); c.fillStyle = on ? '#ffffff' : O.L ? O.L.color : '#f5a524'; c.fill(); c.strokeStyle = on ? '#f5a524' : '#10151d'; c.lineWidth = on ? 3 : 2; c.stroke();
    });
    if (PF.hs != null && !PF.d) { const x = X(PF.hs); c.strokeStyle = 'rgba(255,255,255,0.35)'; c.lineWidth = 1; c.setLineDash([3, 3]); c.beginPath(); c.moveTo(x, y0); c.lineTo(x, y1); c.stroke(); c.setLineDash([]); }
    c.restore();
    // 가시설 구간 (치수선 · 색 = 3D · 목록과 같음)
    SHR.forEach((q) => {
      const a = clamp(X(q.a), x0, x1), b = clamp(X(q.b), x0, x1), y = y1 - 11, nm = { panel: '간이흙막이', hpile: '토류벽', sheet: '시트파일' }[q.t];
      if (b - a < 2) return;
      c.save(); c.beginPath(); c.rect(a, y0, b - a, yb - y0); c.clip();
      c.beginPath(); O.P.forEach((p, i) => (i ? c.lineTo(X(p.s), Z(p.g)) : c.moveTo(X(p.s), Z(p.g)))); O.P.slice().reverse().forEach((p) => c.lineTo(X(p.s), Z(p.z - O.r) + 3)); c.closePath();
      c.globalAlpha = 0.22; c.fillStyle = SHORE_COL[q.t]; c.fill(); c.restore(); c.globalAlpha = 1;
      c.strokeStyle = SHORE_COL[q.t]; c.lineWidth = 1.6; c.beginPath(); c.moveTo(a, y); c.lineTo(b, y); c.moveTo(a, y - 5); c.lineTo(a, y + 5); c.moveTo(b, y - 5); c.lineTo(b, y + 5); c.stroke();
      const t = [nm + '  L=' + (q.b - q.a).toFixed(1) + ' m', nm].find((v) => c.measureText(v).width + 14 < b - a);
      if (t) { const tw = c.measureText(t).width + 8; c.fillStyle = '#11161d'; c.fillRect((a + b) / 2 - tw / 2, y - 7, tw, 14); c.fillStyle = SHORE_COL[q.t]; c.textAlign = 'center'; c.textBaseline = 'middle'; c.fillText(t, (a + b) / 2, y); }
    });
    // 밸브실 이름 · 안 치수 (땅 바로 위)
    VS.forEach(({ name, dim, G }) => { const x = X(G.s); if (x < x0 || x > x1) return; const y = Z(G.g) - 10, t = name + ' · ' + dim, tw = c.measureText(t).width / 2 + 5, tx = clamp(x, x0 + tw, x1 - tw);
      c.fillStyle = 'rgba(17,22,29,0.85)'; c.fillRect(tx - tw, y - 8, tw * 2, 15); c.fillStyle = '#8db8ff'; c.textAlign = 'center'; c.textBaseline = 'middle'; c.fillText(t, tx, y); });
    // 곡관 지시선: 땅에서 위로 세운 빨간 선 + 30° 선반 · 위 = 이름 · 아래 = 규격 (수평 = 흰 글 · 수직 = 초록 글) · 같은 점 둘 = 선반 둘 · 가까우면 (글이 겹치면) 고른 점 먼저 · 나머지는 확대하면 나옴
    const BX = [];
    BN.slice().sort((a, b) => (b.i === PF.sel) - (a.i === PF.sel) || a.s - b.s).forEach((m) => {
      const x = X(m.s); if (x < x0 - 1 || x > x1 + 1) return;
      const lv = BN.find((q) => q.i === m.i) === m ? 0 : 1, y = y0 - 12 + lv * 34, left = x + 92 > w - 6;
      if (BX.some((q) => q.i !== m.i && Math.abs(q.x - x) < (lv || q.lv ? 120 : 60))) return;
      BX.push({ i: m.i, x: x, lv: lv });
      const g = Z(m.g != null ? m.g : O.nd[m.i].g);
      c.strokeStyle = '#ff5a5a'; c.lineWidth = 1.2; c.beginPath(); c.moveTo(x, Math.max(g, y)); c.lineTo(x, y); c.stroke();
      c.save(); c.translate(x, y); c.rotate((left ? 30 : -30) * Math.PI / 180); c.beginPath(); c.moveTo(0, 0); c.lineTo(left ? -100 : 100, 0); c.stroke();
      c.font = '11px "맑은 고딕", sans-serif'; c.textAlign = left ? 'right' : 'left'; c.fillStyle = m.vert ? '#5fe08a' : '#ffffff'; c.textBaseline = 'bottom'; c.fillText(m.t1, left ? -6 : 6, -1); c.textBaseline = 'top'; c.fillText(m.t2, left ? -6 : 6, 2); c.restore();
    });
    // 표
    c.font = '11px "맑은 고딕", sans-serif'; c.textBaseline = 'middle';
    BD.forEach(([nm], r) => { const y = y1 + r * RH; c.fillStyle = r % 2 ? 'rgba(255,255,255,0.025)' : 'rgba(255,255,255,0.06)'; c.fillRect(4, y, w - 8, RH); c.textAlign = 'left'; c.fillStyle = '#8f99a8'; c.fillText(nm, 9, y + RH / 2 + 0.5); });
    c.strokeStyle = 'rgba(255,255,255,0.25)'; c.beginPath(); c.moveTo(4, y1); c.lineTo(w - 4, y1); c.stroke();
    c.textAlign = 'center';
    const put = [];
    const order = O.nd.map((q, i) => i).sort((a, b) => (b === PF.sel) - (a === PF.sel) || (b === 0 || b === O.nd.length - 1) - (a === 0 || a === O.nd.length - 1) || a - b);   // 겹치면 고른 점 · 양 끝 먼저
    for (const i of order) { const q = O.nd[i], x = X(q.s); if (x < x0 - 1 || x > x1 + 1 || put.some((p) => Math.abs(p - x) < 46)) continue; put.push(x); BD.forEach(([, f], r) => { c.fillStyle = i === PF.sel ? '#ffd166' : '#d5dbe4'; c.fillText(f(q), x, y1 + r * RH + RH / 2 + 0.5); }); }
    VS.forEach(({ G }) => { const x = X(G.s); if (x < x0 || x > x1 || put.some((p) => Math.abs(p - x) < 46)) return; put.push(x); const q = pfAt(O, G.s); c.fillStyle = '#8db8ff'; BD.forEach(([, f], r) => c.fillText(f(q), x, y1 + r * RH + RH / 2 + 0.5)); });   // 밸브실 자리 (파랑)
    const q = PF.sel >= 0 && O.nd[PF.sel] ? O.nd[PF.sel] : PF.hs != null ? pfAt(O, PF.hs) : null;
    $('pfName').textContent = O.name + ' · ' + O.len.toFixed(1) + ' m';
    $('pfTx').textContent = q ? '측점 ' + q.s.toFixed(1) + ' m · ' + (O.L ? '땅 EL ' + q.g.toFixed(2) + ' · 관 중심 EL ' + q.z.toFixed(2) + ' · 토피 ' + (q.g - q.z - O.r).toFixed(2) + ' m' : '계획고 EL ' + q.z.toFixed(2)) : '두 번 누르기 = 절점 추가 · 절점 위아래 끌기 = 높이 · 휠 = 확대';
  }
  const pfXY = (e) => { const r = pfCv.getBoundingClientRect(); return [e.clientX - r.left, e.clientY - r.top]; };
  const pfS = (x) => { const m = PF.map; return clamp(m.s0 + (x - m.x0) / (m.x1 - m.x0) * (m.s1 - m.s0), m.s0, m.s1); };
  const pfZ = (y) => { const m = PF.map; return m.lo + (m.y1 - y) / (m.y1 - m.y0) * (m.hi - m.lo); };
  function pfHit(O, x, y) { let b = -1, bd = 12; O.nd.forEach((q, i) => { const d = Math.hypot(PF.map.X(q.s) - x, PF.map.Z(q.z) - y); if (d < bd) { bd = d; b = i; } }); return b; }
  function pfUp() {
    const d = PF.d; PF.d = null; PF.sig = '';
    if (!d) return;
    if (d.k === 'pipe' && d.moved) { const raw = window.RV_PIPES.lines[PF.src], after = JSON.stringify(raw); if (after !== d.z.before) edCommit(PF.src, d.z.before, after); }
    if (d.k === 'road') gdRoadUp();
    redraw();
  }
  const PFT = new Map();                                                 // 종단 위 손가락 (태블릿 · 두 손가락 = 확대 · 1216 검토)
  const pfGone = (e) => { PFT.delete(e.pointerId); if (PFT.size < 2) PF.pin = null; };
  pfCv.addEventListener('pointerdown', (e) => {
    if (e.pointerType === 'touch') {
      PFT.set(e.pointerId, pfXY(e)[0]);
      if (PFT.size > 2) return;
      if (PFT.size === 2) { if (PF.d) pfUp(); const q = [...PFT.values()]; if (PF.on && PF.map) PF.pin = { w: Math.max(20, Math.abs(q[0] - q[1])), s: pfS((q[0] + q[1]) / 2), a: PF.a, b: PF.b }; e.preventDefault(); return; }
    }
    const O = PF.on && PF.map && e.button === 0 ? pfObj() : null;
    if (!O) return;
    e.preventDefault(); pfCv.setPointerCapture(e.pointerId);
    const [x, y] = pfXY(e), i = pfHit(O, x, y), rng = [PF.map.lo, PF.map.hi];
    if (i < 0) { PF.sel = -1; if (O.S) GD.rsel = -1; PF.d = { k: 'pan', x: x, a: PF.a, b: PF.b }; redraw(); return; }
    PF.sel = i;
    const off = O.nd[i].z - pfZ(y);
    if (O.L) {
      const z = { i: i }; if (ED.on) { ED.sel = PF.src; ED.hi = i; }
      PF.d = zPrep(z, O.L, window.RV_PIPES.lines[PF.src]) ? { k: 'pipe', z: z, off: off, y: y, rng: rng, moved: false } : null;
    } else {
      const j = GD.sites.indexOf(O.S); if (GD.sel !== j) { GD.sel = j; GD.sig = ''; }
      GD.rsel = i;
      PF.d = gdCan() ? { k: 'road', i: i, off: off, y: y, rng: rng, moved: false } : null;
    }
    redraw();
  });
  pfCv.addEventListener('pointermove', (e) => {
    if (!PF.on || !PF.map) return;
    if (PFT.has(e.pointerId)) PFT.set(e.pointerId, pfXY(e)[0]);
    if (PF.pin) {
      const O = pfObj(), q = [...PFT.values()]; if (!O || q.length < 2) return;
      const p = PF.pin, w = clamp((p.b - p.a) * p.w / Math.max(20, Math.abs(q[0] - q[1])), Math.min(1, 5 / O.len), 1), t = p.s / O.len, f = clamp(((q[0] + q[1]) / 2 - PF.map.x0) / (PF.map.x1 - PF.map.x0), 0, 1);
      PF.a = clamp(t - f * w, 0, 1 - w); PF.b = PF.a + w; redraw(); return;
    }
    const [x, y] = pfXY(e), d = PF.d;
    if (!d) { const O = pfObj(); if (!O) return; pfCv.style.cursor = pfHit(O, x, y) >= 0 ? 'ns-resize' : 'crosshair'; PF.hs = x >= PF.map.x0 && x <= PF.map.x1 ? pfS(x) : null; redraw(); return; }
    if (d.k === 'pan') { const w = d.b - d.a, t = clamp(d.a - (x - d.x) / (PF.map.x1 - PF.map.x0) * w, 0, 1 - w); PF.a = t; PF.b = t + w; redraw(); return; }
    if (!d.moved && Math.abs(y - d.y) < 3) return;
    d.moved = true;
    const z = Math.round((pfZ(y) + d.off) / 0.05) * 0.05;                // 5 cm 단위
    if (d.k === 'pipe') zPut(d.z, window.RV_PIPES.lines[PF.src], z - d.z.z0, true);
    else { const s = GD.sites.find((q) => q.id === PF.id); if (s) { GD.rdrag = d.i; GD.rz = { i: d.i }; if (gdRoadNodeZ(s, d.i, z)) GD.rmoved = true; redraw(); } }
  });
  pfCv.addEventListener('pointerup', (e) => { pfGone(e); pfUp(); });
  pfCv.addEventListener('pointercancel', (e) => { pfGone(e); pfUp(); });
  pfCv.addEventListener('pointerleave', () => { if (PF.hs != null && !PF.d) { PF.hs = null; redraw(); } });
  pfCv.addEventListener('wheel', (e) => {
    if (!PF.on || !PF.map) return;
    e.preventDefault();
    const O = pfObj(); if (!O) return;
    const t = pfS(pfXY(e)[0]) / O.len, w = clamp((PF.b - PF.a) * (e.deltaY > 0 ? 1.25 : 0.8), Math.min(1, 5 / O.len), 1), a = clamp(t - (t - PF.a) * w / (PF.b - PF.a), 0, 1 - w);
    PF.a = a; PF.b = a + w; redraw();
  }, { passive: false });
  pfCv.addEventListener('dblclick', (e) => {                             // 두 번 누르기 = 그 측점에 절점 (객체에도)
    const O = PF.on && PF.map ? pfObj() : null;
    if (!O) return;
    const [x, y] = pfXY(e);
    if (x < PF.map.x0 || x > PF.map.x1 || pfHit(O, x, y) >= 0) return;
    const q = pfAt(O, pfS(x));
    if (O.S) { if (gdRoadInsertAt({ s: O.S, e: q.e, n: q.n, z: q.z })) { PF.sel = GD.rsel; PF.sig = ''; } return; }
    const raw = window.RV_PIPES.lines[PF.src], cp = ctrlPts(raw), L = O.L;
    if (cp.length !== L.ctrl.length) return;
    let j = 0; while (j + 2 < O.nd.length && O.nd[j + 1].s <= q.s) j++;
    if (q.s - O.nd[j].s < 0.1 || O.nd[j + 1].s - q.s < 0.1) return;
    const before = JSON.stringify(raw);
    cp.splice(j + 1, 0, [q.e, q.n, L.hasZ ? q.z : null]);
    edRebuild(raw, cp); edPut(PF.src); edCommit(PF.src, before, JSON.stringify(raw));
    PF.sel = j + 1; if (ED.on) { ED.sel = PF.src; ED.hi = j + 1; } PF.sig = '';
    toast('절점 추가 · 위아래로 끌어 높이 조정');
  });
  $('pfX').addEventListener('click', pfClose);
  function pfOv() {                                                      // 3D 화면: 종단에서 가리킨 자리 = 흰 고리
    if (!PF.on) return;
    const O = pfObj(); if (!O) return;
    const q = PF.sel >= 0 && O.nd[PF.sel] ? pfAt(O, O.nd[PF.sel].s) : PF.hs != null ? pfAt(O, PF.hs) : null;
    if (!q) return;
    const a = O.L ? toScr(q.e, q.n, q.g) : wScr([q.e, q.n, q.z - H0]);
    if (!a) return;
    ov.beginPath(); ov.arc(a[0], a[1], 9, 0, 6.2832); ov.strokeStyle = PIN_DARK; ov.lineWidth = 5; ov.stroke(); ov.strokeStyle = '#ffffff'; ov.lineWidth = 2.4; ov.stroke();
  }

  // ---------------------------------------------------------------- 조작 (왼쪽 끌기 = 돌기 · 오른쪽 / Shift = 옮기기 · 위에서 보기면 왼쪽 = 옮기기 · 휠 = 마우스 쪽으로)
  let dn = null;
  const evXY = (e) => { const r = cv.getBoundingClientRect(); return [e.clientX - r.left, e.clientY - r.top]; };
  function tap(x, y) {
    vwNow();
    if (DEV === 'mob') { if (!pipeTap('v', x, y)) cardHide(); return; }  // 스마트폰 보기 전용 = 관 누르면 정보 카드만 (JACK 1214)
    if (MS.kind && msTap(x, y)) return;                                  // 재기 · 새 관 · 잘라내기 점 찍기
    if (GC.arm && $('ck').style.display !== 'none') {                    // 먼저 찍고 좌표 치기 (JACK 1215 «클릭하고 위치를 쳐 넣든가»)
      if (DT.on) { dtSet(false); toast('측점은 3D 모델 위에서 · 모델 보기로 바꿈 · 다시 누르기'); return; }
      const h0 = pickAt(x, y);
      if (h0) { GC.arm = false; ckRender(); gcOpen(-1, [h0.p[0] + ORG[0], h0.p[1] + ORG[1], h0.p[2] + H0f()]); return; }
    }
    if (CK.active >= 0 && $('ck').style.display !== 'none') {
      if (DT.on) { dtSet(false); toast('검사점은 3D 모델 위에서 · 모델 보기로 바꿈 · 다시 누르기'); return; }   // 맨땅 = 다듬고 메운 땅 (1126 검토)
      const h = pickAt(x, y); if (h) { ckMeasure(h); return; }
    }
    if (SH.arm) { shTap('v', x, y); return; }
    if (ED.on) { edTap('v', x, y); return; }
    if (objTap(x, y)) return;                                            // 가시설 · 하천 객체 고르기 (JACK 1127)
    if (S.pipes && vcCan()) {                                            // 밸브실 누르기 = 고름 + 설계 탭 밸브실 목록 · 설정 펼침 (JACK 1215 «밸브실 객체가 클릭이 안 돼»)
      const vi = vcAt(x, y);
      if (vi >= 0) { cardHide(); catOpen('pipe'); vcFold(vi, true); return; }   // 누른 밸브실의 세부설정 펼침 (JACK 1221)
    }
    if (pipeTap('v', x, y)) return;
    cardHide();
    if (!ngTap(x, y)) gdTap(x, y);                                       // 지정된 땅 아님 안 → 지우기 묻기 · 부지 안 → 그 부지 고름
  }
  function hover(x, y) {
    if (!mesh) return;
    vwNow();
    if (VC.arm) { vcHover(x, y); return; }                               // 밸브실 찍는 중 = 가이드점
    if (MS.kind && !MS.done) {                                           // 재는 중: 마지막 점 → 마우스 (네모는 첫 구석 → 마우스) · 새 관 = 스냅 점에 붙음
      MS.snap = MS.alt ? null : MS.kind === 'pipe' ? snapAt(x, y) : MS.kind === 'road' ? gdRoadSnap(x, y) : null;
      MS.hov = MS.snap ? MS.snap.w.slice() : msPoint(x, y); redraw(); return;
    }
    if (ED.on) { edHover('v', x, y); return; }
    cv.classList.toggle('point', S.pipes && lines.length > 0 && lineAt('v', x, y) >= 0 || otherAt(x, y));
  }
  // 손가락 (JACK 1214 · 스마트폰 · 태블릿 · 터치 화면) = 지도 앱 방식 (JACK «위에서 볼 땐 옮기기 · 기울면 돌리기라 이상함» → 통일):
  //   한 손가락 = 늘 옮기기 · 두 손가락 = 벌리면 확대 + 비틀면 돌리기 + 같이 밀면 옮기기 · 나란히 위아래로 밀면 기울기
  //   길게 누르기 = 오른쪽 누르기 메뉴 (스마트폰 보기 전용은 메뉴 없음) · 마우스 (pointerType mouse) 는 예전 그대로
  const TCH = new Map();                                                 // 닿은 손가락: pointerId → [clientX, clientY]
  let pin = null, lpT = 0;
  const lpStop = () => { clearTimeout(lpT); lpT = 0; };
  function pinStart() {
    const [a, b] = [...TCH.values()], r = cv.getBoundingClientRect(), mx = (a[0] + b[0]) / 2, my = (a[1] + b[1]) / 2;
    vwNow();
    const h = mesh ? pickAt(mx - r.left, my - r.top) : null;
    pin = { d0: Math.hypot(a[0] - b[0], a[1] - b[1]) || 1, mx: mx, my: my, d: V.d, t: V.tgt.slice(), h: h ? h.p.slice() : null,
            a0: Math.atan2(b[1] - a[1], b[0] - a[0]) * 180 / Math.PI, az: V.az, el: V.el, pa: a.slice(), pb: b.slice(), mode: '', rot: 0 };
  }
  function pinMove() {
    const [a, b] = [...TCH.values()];
    const k = pin.d0 / (Math.hypot(a[0] - b[0], a[1] - b[1]) || 1), mx = (a[0] + b[0]) / 2, my = (a[1] + b[1]) / 2;
    let da = Math.atan2(b[1] - a[1], b[0] - a[0]) * 180 / Math.PI - pin.a0; da = ((da + 540) % 360) - 180;   // 두 손가락을 이은 선이 돈 각 (화면 시계방향 +)
    if (!pin.mode) {                                                     // 손가락이 14 px 넘게 움직였을 때 한 번 정함: 기울기 / 확대 · 돌리기 · 옮기기
      if (Math.max(Math.hypot(a[0] - pin.pa[0], a[1] - pin.pa[1]), Math.hypot(b[0] - pin.pb[0], b[1] - pin.pb[1])) < 14) return;
      const ddx = Math.abs(mx - pin.mx), ddy = Math.abs(my - pin.my), same = (a[1] - pin.pa[1]) * (b[1] - pin.pb[1]) > 0;
      pin.mode = (same && ddy > 10 && ddy > 2 * ddx && Math.abs(1 - k) < 0.12 && Math.abs(da) < 8) ? 'tilt' : 'zr';   // 나란히 위아래로 = 기울기
    }
    if (pin.mode === 'tilt') { V.el = Math.max(3, Math.min(89.5, pin.el + (my - pin.my) * 0.3)); redraw(); return; }   // 위로 밀면 눕힘 · 아래로 밀면 위에서 보기
    if (!pin.rot && Math.abs(da) > 8) pin.rot = da > 0 ? 8 : -8;        // 8° 넘게 비틀어야 돌기 시작 (벌리다 조금 틀어진 것은 무시)
    if (pin.rot) V.az = pin.az + (da - pin.rot);                        // 손가락이 돈 만큼 화면 속 땅도 같은 쪽으로
    V.d = Math.max(2, pin.d * k);
    const t = pin.h && k < 1 ? pin.t.map((v, i) => v + (pin.h[i] - v) * (1 - k)) : pin.t;   // 벌리기 = 손가락 사이 땅 쪽으로 (휠과 같음)
    const dx = mx - pin.mx, dy = my - pin.my, az = V.az * Math.PI / 180, se = Math.sin(V.el * Math.PI / 180), s = V.d * 2 * Math.tan(V.fov * Math.PI / 360) / cv.clientHeight;
    V.tgt = [t[0] - (dx * Math.cos(az) + dy * Math.sin(az) * se) * s, t[1] - (dx * Math.sin(az) - dy * Math.cos(az) * se) * s, t[2]];
    redraw();
  }
  cv.addEventListener('pointerdown', (e) => {
    if (e.pointerType === 'touch') {
      TCH.set(e.pointerId, [e.clientX, e.clientY]);
      if (DEV === 'mob' && document.documentElement.dataset.mt) mobSheet('');   // 3D 를 누르면 올라온 칸 닫기
      if (TCH.size >= 2) {                                               // 두 번째 손가락: 하던 끌기 · 고치기를 끝내고 확대 + 옮기기
        lpStop();
        if (TCH.size === 2) {
          cv.classList.remove('drag');
          if (dn && dn.road) gdRoadUp();
          if (dn && dn.edit) edEnd(dn.moved);
          if (dn && dn.ms) { MS.drag = -1; MS.dg = null; MS.rNew = false; }
          dn = null; pinStart();
          try { cv.setPointerCapture(e.pointerId); } catch (err) { /* 없어도 됨 */ }
        }
        return;
      }
      pin = null;
    }
    if (e.button === 1) e.preventDefault();                              // 휠 누르기 = 자동 스크롤 막기
    ctxClose();
    const [x, y] = evXY(e);
    dn = { x: e.clientX, y: e.clientY, b: e.button, az: V.az, el: V.el, t: V.tgt.slice(), moved: false, edit: false, ms: false };
    if (e.button === 0 && MS.kind && mesh) { vwNow(); dn.ms = msDown(x, y); }
    else if (e.button === 0 && !MS.kind && !ED.on && mesh && gdRoadDown(x, y)) { vwNow(); dn.road = true; }   // 고른 도로의 중심선 점 끌기
    if (dn.ms || dn.road) { /* 잘라내기 네모 · 꼭짓점 끌기 · 도로 점 끌기 */ } else if (e.button === 0 && ED.on && mesh) { vwNow(); edStart('v', x, y, e); dn.edit = !!ED.down; }
    cv.setPointerCapture(e.pointerId);
    if (e.pointerType === 'touch' && DEV !== 'mob' && !dn.edit && !dn.ms && !dn.road) {   // 길게 누르기 (0.55 초 · 안 움직임) = 오른쪽 누르기 메뉴
      const d = dn, cx = e.clientX, cy = e.clientY;
      lpStop();
      lpT = setTimeout(() => { lpT = 0; if (dn === d && !d.moved && TCH.size === 1) { d.lp = true; cv.classList.remove('drag'); ctxOpen(cx, cy, x, y); } }, 550);
    }
  });
  cv.addEventListener('pointermove', (e) => {
    if (e.pointerType === 'touch' && TCH.has(e.pointerId)) {
      TCH.set(e.pointerId, [e.clientX, e.clientY]);
      if (pin) { if (TCH.size >= 2) pinMove(); return; }
    }
    if (!dn) { const [x, y] = evXY(e); MS.alt = e.altKey; hover(x, y); return; }   // Alt = 새 관 스냅 끔
    if (dn.lp) return;
    const dx = e.clientX - dn.x, dy = e.clientY - dn.y;
    if (!dn.moved && dx * dx + dy * dy < (e.pointerType === 'touch' ? 100 : 9)) return;   // 손가락 = 10 px 넘게 움직여야 끌기 (떨림)
    lpStop();
    dn.moved = true; cv.classList.add('drag');
    if (dn.ms) { const [x, y] = evXY(e); msMove(x, y); return; }
    if (dn.road) { const [x, y] = evXY(e); gdRoadDrag(x, y); return; }
    if (dn.edit) { edMove(dx, dy, e); return; }
    // JACK 1126: 오른쪽이 하던 일을 휠 버튼으로 · 오른쪽은 눌렀다 떼면 메뉴 (끌어도 아무것도 안 함)
    //   기본 = 왼쪽 돌리기 · 휠 옮기기 / 위에서 보기 = 왼쪽 옮기기 · 휠 돌리기 · Shift + 왼쪽 = 옮기기
    if (dn.b === 2) return;
    // JACK 1215 «정위에서 볼 때와 아닐 때 단추 일이 달라 헷갈림» → 어느 시점이든 같게: 왼쪽 = 시야 돌리기 · 휠 버튼 (또는 Shift + 왼쪽) = 위치 옮기기 · 휠 = 확대 · 오른쪽 = 메뉴
    const pan = e.pointerType === 'touch' ? true : (dn.b === 1 || e.shiftKey);   // 한 손가락 = 늘 옮기기
    if (pan) {
      const a = V.az * Math.PI / 180, k = V.d * 2 * Math.tan(V.fov * Math.PI / 360) / cv.clientHeight;
      V.tgt = [dn.t[0] - (dx * Math.cos(a) + dy * Math.sin(a) * Math.sin(V.el * Math.PI / 180)) * k,
               dn.t[1] - (dx * Math.sin(a) - dy * Math.cos(a) * Math.sin(V.el * Math.PI / 180)) * k, dn.t[2]];
    } else { V.az = dn.az - dx * 0.3; V.el = Math.max(3, Math.min(89.5, dn.el + dy * 0.3)); setOn($('bTop'), V.el > 80); }
    redraw();
  });
  cv.addEventListener('pointerup', (e) => {
    if (e.pointerType === 'touch') {
      TCH.delete(e.pointerId); lpStop();
      if (pin) { if (TCH.size < 2) pin = null; return; }                // 확대 끝 · 남은 손가락은 뗄 때까지 아무것도 안 함
    }
    cv.classList.remove('drag');
    const d = dn; dn = null;
    if (!d || d.lp) return;                                              // 길게 누르기 = 메뉴를 띄움 (누르기 처리 안 함)
    const [x, y] = evXY(e);
    MS.alt = e.altKey;
    if (d.ms) { vwNow(); msUp(x, y, d.moved); return; }
    if (d.road) { gdRoadUp(); return; }
    if (d.edit) { const r = edEnd(d.moved); if (!d.moved && r !== 'ask') tap(x, y); return; }   // 'ask' = 표고 넣기 칸 (누르기 처리 안 함)
    if (!d.moved && d.b === 0) {
      if (OP.arm) { vwNow(); obPickTap(x, y); return; }                   // 지장물 점 찍기 (관 위만)
      if (WLK.arm) { wkStart(x, y); return; }                              // 관측뷰 (걷기) 설 자리
      if (VC.arm) { vwNow(); vcTap(x, y); return; }                       // 신설관 밸브실 찍기 (신설 관로 위만)
      if (e.pointerType === 'touch') { vwNow(); if (obDblTap(x, y) || vcDblTap(x, y)) return; }
      tap(x, y);
    }
    if (!d.moved && d.b === 2) ctxOpen(e.clientX, e.clientY, x, y);   // 오른쪽 눌렀다 떼기 = 메뉴
  });
  cv.addEventListener('pointercancel', (e) => {
    if (e.pointerType === 'touch') { TCH.delete(e.pointerId); lpStop(); if (TCH.size < 2) pin = null; }
    cv.classList.remove('drag'); if (dn && dn.road) gdRoadUp(); if (dn && dn.edit) edEnd(dn.moved); if (dn && dn.ms) { MS.drag = -1; MS.dg = null; MS.rNew = false; } dn = null; });
  cv.addEventListener('contextmenu', (e) => e.preventDefault());
  cv.addEventListener('wheel', (e) => {
    e.preventDefault();
    ctxClose();
    const k = e.deltaY > 0 ? 1.15 : 1 / 1.15;
    const [x, y] = evXY(e), h = k < 1 ? pickAt(x, y) : null;
    if (h) V.tgt = V.tgt.map((v, i) => v + (h.p[i] - v) * (1 - k));
    V.d = Math.max(2, V.d * k); redraw();
  }, { passive: false });
  cv.addEventListener('dblclick', (e) => {
    const [x, y] = evXY(e);
    vwNow();
    if (VC.arm) return;                                                  // 밸브실 찍는 중 = 두 번 누르기 무시 (둘 생기거나 관로 고치기로 들어가지 않게)
    if (MS.kind) { if (!MS.done && !(MS.kind === 'crop' && MS.rect)) msFinish(); return; }   // 두 번 누르기 = 끝 (닫기)
    if (!ED.on && !OP.arm && obShow() && DEV !== 'mob') { const oi = obPtAt(x, y); if (oi >= 0) { obPopOpen(oi, x, y); return; } }   // 점 지장물 = 작은 창
    if (!ED.on && !VC.arm && S.pipes && vcCan()) { const vi = vcAt(x, y); if (vi >= 0) { vcPopOpen(vi, x, y); return; } }   // 신설관 밸브실 = 작은 창
    if (ED.on) { edInsert('v', x, y); return; }
    if (DEV !== 'mob' && catIs('grade') && TAB.cur === TAB_OF.grade && gdRoadInsert(x, y)) return;   // 도로 중심선 = 점 추가 (JACK 1216)
    if (S.pipes && !SH.arm && lines.length && DEV !== 'mob') {         // 관 두 번 누르기 → 관로 고치기 · 그 관 고름 (360 과 같음 · 스마트폰 보기 전용은 뺌 JACK 1214)
      const src = lineAt('v', x, y);
      if (src >= 0) { cardHide(); edMode(true); ED.sel = src; ptFromView(src); redraw(); return; }
    }
    const h = pickAt(x, y); if (h) { V.tgt = h.p; redraw(); }
  });
  window.addEventListener('keydown', (e) => {
    const tg = (e.target && e.target.tagName) || '';
    if ((tg === 'SELECT' || (tg === 'INPUT' && /^(number|checkbox|range|radio)$/.test(e.target.type))) && (e.ctrlKey || e.metaKey) && !e.altKey && (e.code === 'KeyZ' || e.code === 'KeyY') && dlgBack.hidden) {
      e.preventDefault(); e.target.blur(); edUndo(e.code === 'KeyY' || e.shiftKey); return;   // 숫자 칸에 커서가 있어도 되돌리기 (값은 칠 때 바로 들어감)
    }
    if (/^(INPUT|SELECT|TEXTAREA)$/.test(tg)) { if (e.key === 'Escape' && e.target.closest('#gdSet')) { e.target.blur(); gdUnpick(); } return; }   // 도로 · 부지 숫자 칸에서 Esc = 칸 나가고 고른 것 풀기
    if (CTX.open && e.key === 'Escape') { ctxClose(); return; }
    if (e.key === 'Escape' && OP.arm) { obArm(false); return; }
    if (e.key === 'Escape' && OP.i >= 0) { obPopClose(); return; }
    if (e.key === 'Escape' && VC.arm) { vcArm(false); return; }
    if (e.key === 'Escape' && VC.pop >= 0) { vcPopClose(); return; }
    if (e.key === 'Escape' && !dlgBack.hidden) { dlgClose(); return; }
    if (!phBox.hidden && (e.key === 'Escape' || e.key === 'ArrowLeft' || e.key === 'ArrowRight')) {
      if (e.key === 'Escape') phClose(); else phStep(e.key === 'ArrowLeft' ? -1 : 1);
      e.preventDefault(); return;
    }
    if (MS.kind && (!MS.done || MS.kind === 'crop')) {                   // 재기 · 새 관 · 잘라내기: Esc = 취소 · Enter = 끝 · Backspace = 마지막 점 빼기
      if (e.key === 'Escape') { msClear(); return; }
      if (e.key === 'Enter' && !dlgBack.hidden) return;                  // 새 관 창이 떠 있으면 창이 받음 (그리기 끝을 또 부르지 않게 · 1215 검토)
      if (e.key === 'Enter') { e.preventDefault(); if (MS.kind === 'crop' && MS.done) crApply(); else if (MS.kind === 'ng' && !MS.pts.length) ngApply(); else msFinish(); return; }
      if ((e.key === ' ' || e.code === 'Space') && dlgBack.hidden && !MS.done && !(MS.kind === 'ng' && !MS.pts.length)) { e.preventDefault(); msFinish(); return; }   // Space = 그리기 끝 (JACK 1215 «enter 로 끝인 거 space 도») · 적용 (다시 만들기) 은 Enter 만
      if ((e.key === 'Backspace' || ((e.ctrlKey || e.metaKey) && !e.shiftKey && e.code === 'KeyZ')) && !MS.done) { e.preventDefault(); msBack(); return; }   // 그리는 중 Ctrl+Z = 마지막 점
    }
    if (e.key === 'Escape' && PF.on) { pfClose(); return; }
    if (e.key === 'Escape' && (SH.arm || SH.a)) { shCancel(); return; }
    const umod = e.ctrlKey || e.metaKey, ulk = (e.key || '').toLowerCase();   // Ctrl+Z = 되돌리기 · Ctrl+Y (Ctrl+Shift+Z) = 다시 · 관로 고치기 밖에서도 (JACK 1127 «Ctrl+Z 로 상시»)
    if (umod && !e.altKey && (e.code === 'KeyZ' || e.code === 'KeyY' || ulk === 'z' || ulk === 'y') && !(e.target && e.target.isContentEditable)) {
      e.preventDefault(); if (MS.kind && !MS.done && MS.pts.length) return;   // 그리는 중 = 다시 하기 없음 (그린 것이 사라지지 않게)
      edUndo(e.code === 'KeyY' || ulk === 'y' || e.shiftKey); return;
    }
    if (ED.on && edKey(e)) { e.preventDefault(); return; }
    if (!ED.on && !WLK.on && !umod && gdKeyDn(e)) { e.preventDefault(); return; }
    if (e.key === 'Escape') { if (!secDlg.hidden) secShow(false); else if (!$('rvDlg').hidden) rvShow(false); else if (!ugEsc() && !gdUnpick() && AI.sel != null) { AI.sel = null; redraw(); } }
  });
  window.addEventListener('resize', redraw);
  $('bXray').addEventListener('click', () => { xray = !xray; setOn($('bXray'), xray); redraw(); });
  $('bTop').addEventListener('click', () => { if (WLK.on || WLK.arm) wkStop(); V.el = V.el > 80 ? 38 : 89.5; setOn($('bTop'), V.el > 80); redraw(); });
  // 시점뷰 = 누르면 아래로 펼침 (위에서 · 처음 시점 · 북쪽) · JACK 1215
  $('vView').addEventListener('click', () => { const on = $('vSub').hidden; $('vSub').hidden = !on; setOn($('vView'), on); $('vView').setAttribute('aria-expanded', on ? 'true' : 'false'); });

  // ---------------------------------------------------------------- 관측뷰 = 걷기 (JACK 1215 «누르고 해당 지점 클릭하면 사람의 걷기 모드 · 중력 · 방향키 · 마우스로 시점 · FPS처럼 · Esc 나 아래 모드 닫기»)
  // [관측뷰] → 화면에서 설 자리 누르기 → 눈 높이 1.7 m · 방향키 (WASD 도) 이동 · Shift = 빠르게 · 마우스 = 시점 (포인터 잠금 · 안 되면 끌어서) · 땅 (매끈한 땅 높이 groundAt) 을 따라 내려감 (중력)
  // 시점 = 궤도 카메라 V 를 그대로 씀: 눈 E 에서 앞 1 m 를 보는 꼴 (V.d = 1 · V.tgt = E + 앞) → 그리기 · 고르기 코드는 그대로. 끝내면 들어오기 전 시점으로.
  // 벽 · 건물 부딪힘 없음 (땅 높이만) · PC 프로그램 · PC 브라우저만 (스마트폰 · 태블릿 = 단추 없음)
  const WLK = { on: false, arm: false, e: 0, n: 0, z: 0, vz: 0, yaw: 0, pitch: 0, keys: new Set(), t: 0, save: null, lock: false, drag: null, EYE: 1.7, SPD: 1.4, RUN: 5 };
  const wkCan = () => DEV === '';
  function wkApply() {
    const a = WLK.yaw * Math.PI / 180, p = WLK.pitch * Math.PI / 180;
    const f = [-Math.cos(p) * Math.sin(a), Math.cos(p) * Math.cos(a), Math.sin(p)];           // 앞 (yaw 0 = 북 · V.az 와 같은 방향 약속)
    V.d = 1; V.az = WLK.yaw; V.el = -WLK.pitch;
    V.tgt = [WLK.e + TX + f[0], WLK.n + TY + f[1], WLK.z + TZ + f[2]];
  }
  function wkGround(e, n) { const g = groundAt(e, n); return Number.isFinite(g) ? g : NaN; }
  function wkArm(on) {
    on = !!on && wkCan() && !WLK.on;
    if (on && !mesh) { toast('모델 읽는 중'); on = false; }
    if (on) { if (ED.on) edMode(false); if (OP.arm) obArm(false); if (VC.arm) vcArm(false); if (SH.arm || SH.a) shCancel(); if (MS.kind) msClear(); cardHide(); }
    WLK.arm = on;
    setOn($('vWalk'), on || WLK.on);
    cv.classList.toggle('wkArm', on);
    if (on) toast('설 자리 누르기 · Esc = 끝');
  }
  function wkStart(x, y) {
    vwNow();
    const p = groundHit(x, y, V.tgt[2] - TZ);
    if (!p || !Number.isFinite(p[0])) { toast('땅 위를 누르기'); return false; }
    let g = wkGround(p[0], p[1]);
    if (!Number.isFinite(g)) g = p[2];
    WLK.save = { az: V.az, el: V.el, d: V.d, tgt: V.tgt.slice() };
    WLK.e = p[0]; WLK.n = p[1]; WLK.z = Math.max(g, p[2] - 0.5) + WLK.EYE; WLK.vz = 0;      // 누른 면이 땅보다 높으면 (지붕 · 차) 거기서 떨어짐
    WLK.yaw = V.az; WLK.pitch = -8; WLK.keys.clear(); WLK.t = performance.now(); WLK.drag = null;
    WLK.arm = false; WLK.on = true;
    cv.classList.remove('wkArm'); setOn($('vWalk'), true);
    $('wkBar').hidden = false; $('wkDot').hidden = false;
    try { const q = cv.requestPointerLock && cv.requestPointerLock(); if (q && q.catch) q.catch(() => {}); } catch (e) { /* 잠금 안 됨 = 끌어서 시점 */ }
    wkApply(); redraw();
    return true;
  }
  function wkStop() {
    if (!WLK.on && !WLK.arm) return;
    const was = WLK.on;
    WLK.on = false; WLK.arm = false; WLK.keys.clear(); WLK.drag = null;
    cv.classList.remove('wkArm'); setOn($('vWalk'), false);
    $('wkBar').hidden = true; $('wkDot').hidden = true;
    if (document.pointerLockElement === cv && document.exitPointerLock) document.exitPointerLock();
    WLK.lock = false;
    if (was && WLK.save) { V.az = WLK.save.az; V.el = WLK.save.el; V.d = WLK.save.d; V.tgt = WLK.save.tgt; }   // 들어오기 전 시점으로
    setOn($('bTop'), V.el > 80);
    WLK.save = null;
    redraw();
  }
  // 한 바퀴: 이동 (눈 방향의 수평 성분) → 땅 높이 → 중력 (떨어짐 9.8 m/s² · 오르막 · 턱은 바로 올라섬)
  function wkStep() {
    const now = performance.now(), dt = Math.min(0.4, Math.max(0, (now - WLK.t) / 1000));   // 화면이 느려도 (초당 몇 장) 걷는 빠르기는 같게
    WLK.t = now;
    const K = WLK.keys, a = WLK.yaw * Math.PI / 180, fx = -Math.sin(a), fy = Math.cos(a), rx = fy, ry = -fx;
    let mf = (K.has('ArrowUp') || K.has('KeyW') ? 1 : 0) - (K.has('ArrowDown') || K.has('KeyS') ? 1 : 0), mr = (K.has('ArrowRight') || K.has('KeyD') ? 1 : 0) - (K.has('ArrowLeft') || K.has('KeyA') ? 1 : 0);
    let moved = false;
    if (mf || mr) {
      const l = Math.hypot(mf, mr), sp = (K.has('ShiftLeft') || K.has('ShiftRight') ? WLK.RUN : WLK.SPD) * dt / l;
      const e2 = WLK.e + (fx * mf + rx * mr) * sp, n2 = WLK.n + (fy * mf + ry * mr) * sp;
      if (Number.isFinite(wkGround(e2, n2))) { WLK.e = e2; WLK.n = n2; moved = true; }           // 땅 자료 밖 = 못 나감
    }
    const g = wkGround(WLK.e, WLK.n), want = (Number.isFinite(g) ? g : WLK.z - WLK.EYE) + WLK.EYE;
    const z0 = WLK.z;
    if (WLK.z > want + 1e-4) { WLK.vz -= 9.8 * dt; WLK.z = Math.max(want, WLK.z + WLK.vz * dt); if (WLK.z === want) WLK.vz = 0; }
    else { WLK.z = want; WLK.vz = 0; }
    wkApply();
    if (moved || Math.abs(WLK.z - z0) > 1e-5) redraw();
  }
  function wkLook(dx, dy) { WLK.yaw -= dx * 0.12; WLK.pitch = clamp(WLK.pitch - dy * 0.12, -85, 85); wkApply(); redraw(); }
  if (wkCan()) $('vWalk').hidden = false;
  $('vWalk').addEventListener('click', () => { if (WLK.on) wkStop(); else wkArm(!WLK.arm); });
  $('wkClose').addEventListener('click', wkStop);
  document.addEventListener('pointerlockchange', () => {
    const lk = document.pointerLockElement === cv;
    if (WLK.on && WLK.lock && !lk) wkStop();                               // Esc 로 잠금이 풀림 = 모드 끝
    WLK.lock = lk;
  });
  // 걷는 동안 캔버스 입력은 여기서만 (궤도 끌기 · 휠 · 두 번 누르기 · 오른쪽 메뉴 · 다른 단축키로 안 넘어감)
  const wkEat = (e) => { e.stopImmediatePropagation(); e.preventDefault(); };
  window.addEventListener('mousemove', (e) => { if (WLK.on && WLK.lock) wkLook(e.movementX || 0, e.movementY || 0); }, true);
  ['pointerdown', 'pointermove', 'pointerup', 'pointercancel', 'wheel', 'dblclick', 'contextmenu', 'click'].forEach((t) => window.addEventListener(t, (e) => {
    if (WLK.on && (t === 'pointerup' || t === 'pointercancel')) WLK.drag = null;   // 캔버스 밖에서 떼도 끌기 끝 (안 그러면 단추를 안 눌러도 시점이 돎 · 1215 검토)
    if (!WLK.on || e.target !== cv) return;
    if (t === 'pointerdown') { if (!WLK.lock) { WLK.drag = [e.clientX, e.clientY]; try { const q = cv.requestPointerLock && cv.requestPointerLock(); if (q && q.catch) q.catch(() => {}); } catch (e2) { /* 끌어서 */ } } }
    else if (t === 'pointermove') { if (!WLK.lock && WLK.drag) { wkLook(e.clientX - WLK.drag[0], e.clientY - WLK.drag[1]); WLK.drag = [e.clientX, e.clientY]; } }
    else if (t === 'pointerup' || t === 'pointercancel') WLK.drag = null;
    wkEat(e);
  }, { capture: true, passive: false }));
  const WLK_KEYS = ['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight', 'KeyW', 'KeyA', 'KeyS', 'KeyD', 'ShiftLeft', 'ShiftRight'];
  window.addEventListener('keydown', (e) => {
    if (!WLK.on && !WLK.arm) return;
    if (/^(INPUT|SELECT|TEXTAREA)$/.test((e.target && e.target.tagName) || '')) return;
    if (e.key === 'Escape') { wkStop(); wkEat(e); return; }
    if (WLK.on && WLK_KEYS.indexOf(e.code) >= 0) { if (!WLK.keys.size) WLK.t = performance.now(); WLK.keys.add(e.code); wkEat(e); }
  }, true);
  window.addEventListener('keyup', (e) => { if (WLK.keys.delete(e.code) && WLK.on) wkEat(e); }, true);
  window.addEventListener('blur', () => WLK.keys.clear());
  $('bDtm').hidden = !DEM || !DTP;                                       // dem.js 없으면 맨땅 단추 숨김
  $('bDtm').addEventListener('click', () => dtSet(!DT.on));
  $('bDsm').addEventListener('click', () => dsSet(!DS.on));
  $('bGs').hidden = !GS.ok || !GS.prog;                                  // 결과물에 가우시안이 있을 때만
  $('bGs').addEventListener('click', () => gsSet(!GS.on));
  // 지적도 (보기): 자료가 있으면 켜고 끔 · 없으면 받아서 켬 (프로그램 안) · 웹 = 올릴 때 든 자료가 있을 때만 단추가 보임
  cadSet(window.RV_CAD);
  $('bCad').hidden = !CAD.P.length && !(HOST() && typeof HOST().cad_fetch === 'function');
  $('bCad').addEventListener('click', () => { if (CAD.P.length) cadShow(!CAD.on); else cadFetch(false); });
  try { if (CAD.P.length && sessionStorage.getItem('rv_map3d:cad') === '1') cadShow(true); } catch (e) { /* 저장소 못 씀 */ }
  // 편입용지 · 점용 목록 (검토 · 프로그램 안 = 엑셀)
  if ($('landXlsx')) { $('landXlsx').addEventListener('click', () => landExport()); if (CAT.land) CAT.land.hook = (on) => { if (on) landSum(); }; }
  // 웹 공유본에 가우시안 파일을 안 올렸으면 (올릴 때 «실사 3D 포함» 끔 · 1214) 단추 · 메뉴를 숨김
  if (GS.ok && !HOST() && /^https?:$/.test(location.protocol)) {
    fetch('data/gs/gs.json', { method: 'HEAD' }).then((r) => { if (r.status === 404) { GS.ok = false; $('bGs').hidden = true; } }, () => {});
  }
  $('vHome').addEventListener('click', () => { if (WLK.on || WLK.arm) wkStop(); viewHome(); });          // 시점 단추 = 걷기를 끝내고 (걷는 동안은 매 장 눈 자리로 되돌려 단추만 켜짐 · 1215 검토)
  $('vNorth').addEventListener('click', () => { if (WLK.on || WLK.arm) wkStop(); V.az = 0; redraw(); });
  $('vShot').addEventListener('click', shotSave);
  // 재기 (거리 · 면적 · 높이 차 · 지형 단면) · 관로 직접 그리기 = 오른쪽 메뉴와 같은 일 (첫 점부터 찍기) · 하는 중에 다시 누르면 취소
  document.querySelectorAll('[data-ms]').forEach((b) => b.addEventListener('click', () => {
    if (MS.kind === b.dataset.ms) { msClear(); return; }
    if (!mesh) return;
    msStart(b.dataset.ms, null);
  }));

  // ---------------------------------------------------------------- 시작
  function infoUpd() {
    if (!mesh) return;
    const gn = P.gs && P.gs.web ? ' · 가우시안 ' + Number(P.gs.web).toLocaleString() : '';
    $('info').textContent = (mesh.parts.length ? '세모 ' + mesh.meta.tris.toLocaleString() : '3D 모델 없음') + gn + ' · ' + (MAPSRC() ? '지도 기반 (' + (MAPSRC().terrain_name || '지도') + ') · 격자 ' + (MAPSRC().cell || '?') + ' m' : '사진 ' + (P.registered || '?') + '/' + (P.photos || '?') + '장 · ' + (P.gps ? 'GPS' : 'RTK') + ' 어긋남 ' +
      (P.rtk_rms != null ? P.rtk_rms.toFixed(2) + ' m' : '-')) + ' · ' + (P.crs || 'EPSG:5186') + ' + ' + (P.height || 'EGM2008') + (lines.length ? ' · 관로 ' + lines.length + '줄' : '');
  }
  obSet(window.RV_OBST);
  if (!TP) toast('지하 시설물 그리기 안 됨 (그래픽)');
  try { if (DEM && sessionStorage.getItem(DT_KEY) === '1') dtSet(true); } catch (e) { /* 저장소 못 씀 = 모델 보기 */ }
  try { if (GS.ok && !DT.on && sessionStorage.getItem(GS_KEY) === '1') gsSet(true); } catch (e) { /* 저장소 못 씀 = 모델 보기 */ }
  requestAnimationFrame(loop);
  tbRefresh();                                                           // 결과물 카테고리가 펴진 채 기억됐으면 잘림 · 땅 아님 상태 읽기
  loadMesh().then(() => {
    $('load').style.display = 'none';
    infoUpd();
    redraw();
  }).catch((e) => {
    // 탐색기에서 index.html 을 크롬 · 엣지로 바로 열면 브라우저가 폴더 안 자료 읽기를 막음 (1209 다른 PC «Failed to fetch») → 여는 법을 알림
    const blocked = location.protocol === 'file:' && !HOST() && /fetch|NetworkError|Load failed/i.test(String(e));
    $('load').style.whiteSpace = 'pre-line'; $('load').style.textAlign = 'center'; $('load').style.lineHeight = '1.7';
    $('load').textContent = blocked ? '이 파일은 브라우저로 바로 열 수 없음\n같은 폴더의 «3D_보기.cmd» 를 두 번 눌러 열기\n(또는 DH 에어로사이트 → 폴더 열기)' : '못 불러옴 · ' + e;
    window.__err = String(e);
  });
  // ---------------------------------------------------------------- 스마트폰 보기 전용 (JACK 1214 · 계획_모바일보기.md 3장)
  // 아래 단추 줄 #mBar (시점 · 레이어 · 수량 · 지도 · 더보기) · 칸 = #side (CSS 가 html[data-mt] 에 맞는 갈래만 보임) · 위치 지도 = #mapPane 을 body 로 옮겨 작게
  function mobSheet(t) {
    const R = document.documentElement;
    if (t) R.dataset.mt = t; else delete R.dataset.mt;
    document.querySelectorAll('#mBar [data-t]').forEach((b) => setOn(b, b.dataset.t === t));
    if (!t) return;
    if ($('side').hidden) sideShow(true);
    if (t === 'layer') {                                                 // 하천 · 부지정지는 있을 때만
      if ($('tgRiver')) $('tgRiver').hidden = !(RV && lines.some((L) => rvPlans(L).length));
      if (CAT.grade) CAT.grade.sec.classList.toggle('mNone', !GD.sites.length);
      setOn($('gdShow'), GD.show);
    }
    if (t === 'more') $('mInfo').textContent = $('info').textContent;
    $('side').scrollTop = 0;
  }
  (function mobInit() {
    const R = document.documentElement;
    if (!DEV && window.RV_DEV_AUTO && !RAW()) {                          // PC 꼴로 보는 스마트폰 · 태블릿 → 윗줄 «모바일 화면» (돌아가기)
      R.classList.add('pcForced');
      $('mBack').addEventListener('click', () => devGo(window.RV_DEV_AUTO === 'mob' ? 'mobile' : 'tablet'));
    }
    if (DEV !== 'mob') return;
    const IC_M = {
      view: '<path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12z"/><circle cx="12" cy="12" r="3"/>',
      layer: '<path d="M12 3 3 8l9 5 9-5zM3 12.5l9 5 9-5M3 17l9 5 9-5"/>',
      qty: '<path d="M17 5H7l6 7-6 7h10"/>',
      map: '<path d="M9 4 3 6.5V20l6-2.5 6 2.5 6-2.5V4l-6 2.5z"/><path d="M9 4v13.5M15 6.5V20"/>',
      more: '<circle cx="5" cy="12" r="1.6"/><circle cx="12" cy="12" r="1.6"/><circle cx="19" cy="12" r="1.6"/>',
    };
    const bar = document.createElement('nav');
    bar.id = 'mBar'; bar.setAttribute('aria-label', '보기 메뉴');
    [['view', '시점'], ['layer', '레이어'], ['qty', '수량'], ['map', '지도'], ['more', '더보기']].forEach(([t, name]) => {
      const b = document.createElement('button');
      b.type = 'button'; b.id = 'mb_' + t;
      if (t !== 'map') b.dataset.t = t;
      b.innerHTML = '<svg viewBox="0 0 24 24">' + IC_M[t] + '</svg><span></span>';
      b.querySelector('span').textContent = name;
      b.addEventListener('click', () => {
        if (t === 'map') { const on = !R.classList.contains('mapOn'); R.classList.toggle('mapOn', on); setOn(b, on); return; }
        mobSheet(R.dataset.mt === t ? '' : t);
      });
      bar.appendChild(b);
    });
    document.body.appendChild(bar);
    document.body.appendChild($('mapPane'));                             // 위치 지도 = 칸 밖 (지도 단추로 펴고 접기)
    const more = document.createElement('section');
    more.id = 'mMore';
    more.innerHTML = '<button class="mRow" id="mPc" type="button"><svg viewBox="0 0 24 24"><rect x="3" y="4" width="18" height="12" rx="1.5"/><path d="M8 20h8M12 16v4"/></svg><span>PC 화면으로 보기</span></button><div class="mInfo">조작 · 한 손가락 = 이동 · 두 손가락 벌리기 = 확대 · 비틀기 = 회전 · 나란히 위아래 = 기울기</div><div class="mInfo" id="mInfo"></div>';
    $('side').appendChild(more);
    $('mPc').addEventListener('click', () => devGo('pc'));
    const rb = document.createElement('button');                         // 레이어 «하천» (하천 추진 · 횡단이 있을 때만)
    rb.id = 'tgRiver'; rb.type = 'button'; rb.className = 'tg on'; rb.textContent = '하천'; rb.hidden = true;
    rb.addEventListener('click', () => { rvHide = !rvHide; setOn(rb, !rvHide); redraw(); });
    $('lyRow').querySelector('.chips').appendChild(rb);
  })();
  window.__map3d = {
    V: V,
    cad: { n: () => CAD.P.length, on: () => CAD.on, cnt: () => CAD.cnt, show: cadShow, set: (D) => { cadSet(D); return CAD.P.length; }, calc: landCalc, paints: () => DC.paints },   // 지적도 (시험)
    V, redraw, pickAt, S, ED, TR, SH, SHOW, CK, DC, LOD, PB, HM, hmMax,
    dev: () => ({ dev: DEV, mt: document.documentElement.dataset.mt || '', pin: !!pin, touches: TCH.size }),
    tr: () => TR, lines: () => lines, obst: () => obst, obPts: () => obPts, obGroups: () => obGroups, obText, OP, obArm, obm: () => Object.assign({ tris: obM.n / 3 }, OBM), view: vwNow, camc, toScr, gAt, zcAt, groundAt, demAt: demP,
    fit: () => { const f = { joints: [], bends: [], reducers: [] }; tubeM.forEach((m) => { if (m.fit && m.n) { f.joints.push(...m.fit.joints); f.bends.push(...m.fit.bends); f.reducers.push(...(m.fit.reducers || [])); } }); return f; },
    hnd: () => S.hnd, vtx: () => S.vtx, cf: () => CF.list, setMode, setPipes, trSet, secShow, edMode, shArm, mesh: () => mesh, T: () => [TX, TY, TZ],
    xray: (on) => { xray = !!on; setOn($('bXray'), xray); redraw(); },
    rebuild: () => { lines = buildLines(window.RV_PIPES); pipeGen++; redraw(); },
    ctx: () => ({ open: CTX.open, items: CTX.items.slice(), at: CTX.at }), MS, PH, TB, NP, profGet,
    dtSet, DT, CT, NG, ngGet, ngShown, gsSet,
    obj: { st: () => Object.assign({}, OBJ), xy: (k, src, i) => { vwNow(); const L = lines.find((l) => l.src === src), q = L && objList(L, k).find((r) => r.i === i); if (!q) return null; const P = objPath(L, q), p = P[P.length >> 1], s = toScr(p[0], p[1], p[3]); return s; }, count: (k) => lines.reduce((n, L) => n + objList(L, k).length, 0), list: (k) => lines.reduce((o, L) => o.concat(objList(L, k).map((q) => [L.src, q.i])), []) },
    reveal, catSet, catIs, qShow, QT, cfv: () => ({ kind: CFV.kind, ver: CFV.ver }), shOpen: (id) => { SH.open = String(id || ''); SH.sig = ''; shUI(); },
    rv: { ok: !!RV, arm: rvArm, set: rvSet, show: rvShow, ground: rvGround, plans: (src) => { const L = lines.find((q) => q.src === src); return L ? rvPlans(L) : []; },
      cur: () => { const c = rvCur(); return c ? { src: c.L.src, q: c.q } : null; }, pick: (src, a, b) => { RVS.cur = { src: src, a: a, b: b }; rvUI(); }, tris: () => rvM.n / 3,
      lineQty: (src) => { const L = lines.find((q) => q.src === src); return L ? lineQty(L) : null; },
      ends: () => trSecGet().map((T) => [[T.E[0], T.N[0]], [T.E[T.m - 1], T.N[T.m - 1]]]) },   // 터파기 띠 끝점 (수직구 바깥 벽 시험)
    shpExtra, CUT, over: () => [...trOver()],                                                               // 터파기 합집합 (셰이더 목록 · 겹침 수량 시험)
    gs: () => ({ ok: GS.ok, on: GS.on, ready: GS.ready, n: GS.n, sorted: GS.sorted, sorts: GS.sorts, err: GS.err, worker: !!(GS.wk && GS.wk instanceof Worker) }),
    ai: { st: () => ({ has: !!AI.data, n: AI.feats.length, man: AI.man.length, sel: AI.sel, vis: Object.assign({}, AI.vis), gen: AI.gen, p360: AI.p360, job: AI.job, phBad: AI.phBad, saveT: !!AI.saveT }),
      feat: (id) => { const F = AI.byId.get(String(id)); return F ? { id: F.id, cls: F.f.cls, st: aiSt(F), line: F.line, meas: F.meas, inMeas: aiInMeas(F), c: F.c, mis: aiMis(F) } : null; },
      qty: () => { const m = aiQtyAll(), o = { un: m.un }; m.forEach((v, k) => { o[k] = Object.assign({}, v); }); return o; },
      tris: () => aiM.n / 3, set: aiSet, flush: aiFlush, zone: () => [...aiZone()], zonePolys: aiZonePolys, cells: aiCells, drawPts: (P) => { MS.pts = P; msFinish(); } },
    ds: () => ({ on: DS.on, el: DS.el }), dsSet: dsSet,
    dt: () => ({ on: DT.on, parts: DT.parts ? DT.parts.length : 0, tris: DT.tris, mt: DT.mt, el: DT.el, ci: CT.minor, every: CT.every, keys: DT.parts ? DT.parts.map((p) => p.key) : [] }),
    rebuildPipes: () => { lines = buildLines(window.RV_PIPES); pipeGen++; redraw(); },
    tee: {                                                               // 시험 (관 중심 맞춤 · 분기)
      draw: (P, mm, mat) => { msClear(); MS.kind = 'pipe'; MS.pts = P.map((q) => { const g = groundAt(q[0], q[1]), w = [q[0] + TX, q[1] + TY, (Number.isFinite(g) ? g : H0) + TZ]; if (q[3]) { const L = lines.find((u) => u.src === q[2]); w.sn = { kind: q[3], src: q[2], end: 1, zc: L ? zcAt(L, 0) : 0 }; } return w; }); msFinish(); $('npDia').value = String(mm); NP.mat = mat; npGo(); return window.RV_PIPES.lines.length - 1; },
      info: (src) => { const L = lines.find((q) => q.src === src), q = pipeLink(L)[0], f = []; tubeM.forEach((m) => { if (m.fit && m.fit.tees) f.push(...m.fit.tees); }); const a = q ? zcAt(q.Q, q.k) : NaN, b = q ? zcAt(q.Q, q.k + 1) : NaN; return { z0: zcAt(L, 0), zq: q ? a + (b - a) * q.t : null, mid: !!q && q.mid, p: L.ctrl.map((k) => [L.pts[k * 3], L.pts[k * 3 + 1]]), tees: f, w: [L.pts[0] + TX, L.pts[1] + TY, zcAt(L, 0) + TZ] }; },
      cover: (v) => { if (v != null) { S.cover = v; redraw(); } return S.cover; },
      deep: (src, dz) => { const raw = window.RV_PIPES.lines[src], L = lines.find((q) => q.src === src); raw.pts.forEach((q, k) => { q[2] = round(zcAt(L, k) + dz, 3); }); raw.hasZ = true; edPut(src); },
    },
    pf: { open: pfOpen, gr: () => pfObj().P.map((q) => [q.s, q.g, q.rd, q.e, q.n]), valves: () => { const O = pfObj(); return O && O.L ? pfValves(O.L).map((q) => [q.name, q.dim, q.G.s, q.G.zx, q.G.g]) : []; }, lineScr: (k) => { vwNow(); const L = lines[0], q = toScr(L.pts[k * 3], L.pts[k * 3 + 1], gAt(L, k)), r = cv.getBoundingClientRect(); return [q[0] + r.left, q[1] + r.top]; }, close: pfClose, st: () => ({ on: PF.on, kind: PF.kind, sel: PF.sel, a: PF.a, b: PF.b }), bends: () => pfBends(pfObj()), nd: () => { const O = pfObj(), r = pfCv.getBoundingClientRect(); return O.nd.map((q) => [r.left + PF.map.X(q.s), r.top + PF.map.Z(q.z), q.s, q.z, q.g == null ? null : q.g]); },
      px: (s) => { const O = pfObj(), r = pfCv.getBoundingClientRect(); return [r.left + PF.map.X(s), r.top + PF.map.Z(pfAt(O, s).z)]; } },
    gd: { solve: gdRoadsSolve, join: (i) => { const r = gdRoadJoin(GD.sites[i]); return r ? r.name : ""; }, joinBack: () => GD.joinBack(), node: (i, k) => { GD.sel = i; GD.rsel = k; redraw(); }, tri: (i) => gdRes(GD.sites[i]).T.map((t) => ({ rk: t.rk, p: t.p })), hit: (i, x, y) => { const s = GD.sites[i]; return !!s && gdRes(s).T.some(({ p }) => { const f = (a, b) => (b[0] - a[0]) * (y - a[1]) - (b[1] - a[1]) * (x - a[0]), u = f(p[0], p[1]), v = f(p[1], p[2]), w = f(p[2], p[0]); return (u >= -1e-6 && v >= -1e-6 && w >= -1e-6) || (u <= 1e-6 && v <= 1e-6 && w <= 1e-6); }); }, ground: gdG, join: (i) => { const j = gdRoadJoin(GD.sites[i]); return j ? j.id : null; }, rsel: () => GD.rsel, handle: () => { const s = gdRoadNode(), h = s ? gdRoadHandle(s) : null; return h ? [h.x, h.y] : null; },
      nodes: () => { const s = GD.sites[GD.sel]; return gdRoadVz(s).map((p) => { const q = wScr(p) || [NaN, NaN]; return [q[0], q[1], p[2] - 0.05 + H0]; }); }, axisScr: (m) => { const A = gdRes(GD.sites[GD.sel]).road.axis, p = A.find((q) => q.s >= m), c = wScr([p.e, p.n, p.z - H0]); return [c[0], c[1]]; },
      addRoad: (q) => { const s = gdRoadAdd(q); return s ? s.id : null; }, roadSet: gdRoadSet, hAt: gdHAt,
      junc: () => { const st = gdRoadsSolve().stat; return { cross: st.cross, tee: st.tee, moved: st.moved }; },      // 엇갈림 (시험)
      juncZ: () => { const so = gdRoadsSolve(); return so.stat.pts.map((q) => RD.heightAt(so.B[q.i], q.e, q.n) - RD.heightAt(so.B[q.j], q.e, q.n)); },
      del: (i) => { const s = GD.sites[i]; if (!s) return false; GD.sites.splice(i, 1); GD.memo.delete(s.id); GD.mh.delete(s.id); GD.sel = Math.min(GD.sel, GD.sites.length - 1); gdChanged(); return true; },
      roadHandles: () => { const s = GD.sites[GD.sel]; if (!s || s.kind !== 'road') return []; const rc = cv.getBoundingClientRect(); return gdRoadVz(s).map((p) => { const q = wScr(p); return q ? [q[0] + rc.left, q[1] + rc.top] : null; }); }, rdrag: () => GD.rdrag,
      road: (i) => { const s = GD.sites[i]; if (!s || s.kind !== 'road') return null; const r = gdRes(s), b = r.road; return { len: r.len, cut: r.cut, fill: r.fill, pave: r.pad, bad: r.bad, tris: r.T.length, warns: b && b.ok ? b.warns.map((w) => w.kind + ':' + w.text) : [], fillets: b && b.ok ? b.fillets : [], axis: b && b.ok ? b.axis.length : 0, z0: b && b.ok && b.axis.length ? b.axis[0].z : null }; },
      sites: () => GD.sites.map((s) => JSON.parse(JSON.stringify(s))), sel: () => GD.sel, show: () => GD.show, add: (q) => { const s = gdAdd(q); return s ? s.id : null; },   // 부지정지 (시험)
      pick: (i) => gdPick(i, false), set: gdSetVal, flush: gdFlush, text: gdText, tris: () => gdM.n / 3, tex: () => !!GD.tex, rect: () => GD.rect, err: () => window.__gdErr || '', saveT: () => !!GD.saveT,
      res: (i) => { const s = GD.sites[i]; if (!s) return null; const r = gdRes(s), G = r.G; return { cut: r.cut, fill: r.fill, pad: r.pad, area: r.area, c: r.c, nx: G.nx, ny: G.ny, R: GD_MCAP, X0: G.X0, Y0: G.Y0, trunc: r.trunc }; },
      at: (i, x, y) => {                                                  // 세계 (x, y) 수량 격자 마디 → {cls, z (절대), g (땅)}
        const s = GD.sites[i]; if (!s) return null; const G = gdRes(s).G, ii = Math.floor((x - G.X0) / G.c), jj = Math.floor((y - G.Y0) / G.c);
        if (ii < 0 || jj < 0 || ii >= G.nx || jj >= G.ny) return null; const id = jj * G.nx + ii; return { cls: G.cls[id], z: G.z[id], g: G.g[id], x: G.X0 + (ii + 0.5) * G.c, y: G.Y0 + (jj + 0.5) * G.c };
      },
      geo: (i) => { const s = GD.sites[i]; if (!s) return null; const r = gdRes(s);                 // 벡터 기하 (시험): 평탄면 세모 꼭짓점 · 광선 끝 (데이라이트) 차례 · 갈래별 세모 수
        const kn = [0, 0, 0, 0]; r.T.forEach((t) => { kn[t.k]++; });
        return { pad: r.T.filter((t) => t.k === 0).map((t) => t.p.map((p) => [p[0], p[1], p[2]])), poly: r.P, ends: r.R.map((q) => { const e = q.pts[q.pts.length - 1]; return [e[0], e[1], e[2], q.side, q.cl ? 1 : 0]; }), kn: kn }; },
      tx: () => ({ ok: !!GD.txc, err: window.__gdTxErr || '' }), skirt: () => (gdM.n / 3) - GD.sites.reduce((a, s) => a + gdRes(s).T.length, 0),
      ground: gdG, prof: gdProf, mean: gdMean },
  };
  // 시험: 관 높이 화살표 · 간섭 고리 화면 자리 · 새 관 스냅 · 관 자르기 (JACK 1127)
  window.__map3d.tabOf = tabOf; window.__map3d.tab = () => TAB.cur; window.__map3d.tabGo = tabGo;   // 위 탭 (시험 · JACK 1214)
  window.__map3d.zg = () => ({ on: ZG.on, s0: ZG.s0, u: ZG.u, len: ZG_LEN, off: ZG.off });
  window.__map3d.cfr = () => S.cfr || [];
  window.__map3d.snapAt = (x, y) => { const s = snapAt(x, y); return s && { kind: s.kind, src: s.src, end: s.end, e: s.e, n: s.n, zc: s.zc, name: s.name }; };
  window.__map3d.pipeCut = (src, k, t) => pipeCut(src, { k: k, t: t });
  hxBase();                                                              // 되돌리기 = 지금 상태부터
  window.__map3d.hx = { n: () => ED.undo.length, m: () => ED.redo.length, undo: edUndo, flush: hxFlush, snap: (k) => HX_K[k].get().k, last: () => ED.undo[ED.undo.length - 1], K: HX_K, pipes: () => JSON.stringify(window.RV_PIPES.lines.map((l, i) => [i, l]).filter((q) => q[1] && q[1].pts && q[1].pts.length)) };   // 빈 줄 (지운 관 자리) 뺌
  window.__map3d.vc = vcTest();                                          // 신설관 밸브실 (시험)
  window.__map3d.pt = { show: ptShow, on: () => PT.on, sel: () => PT.sel, pick: ptPick, dia: diaSet, sort: (k, asc) => { PT.sort = k ? { k: k, asc: asc !== false } : null; ptRender(); },   // 관로 속성표 (시험)
    rows: () => PT.view.map((r) => Object.assign({ src: r.src }, r.c)), all: () => PT.rows.length, cols: () => PT.cols.map((c) => c.k),
    flt: (k, vals) => { if (vals) PT.flt[k] = new Set(vals); else delete PT.flt[k]; ptRender(); return PT.view.length; },
    ex: (k, t) => { const f = t ? ptExpr(t) : null; if (f) PT.ex[k] = { t: t, f: f }; else delete PT.ex[k]; ptRender(); return f ? PT.view.length : -1; },
    expr: (t, v) => { const f = ptExpr(t); return f ? f(v) : null; } };

  // ---------------------------------------------------------------- AI 명령 창구 (JACK 1221 «3D 설계 화면 안에서 말로 설계» · 앱 MCP 도구 → evaluate_js → window.__dhMcp(요청 JSON 글) → 응답 JSON 글)
  //   동기 (Promise 없음) · 요청 {cmd, …인자} → {ok: true, data} | {ok: false, msg} · 좌표 = 도면 좌표 (E · N 절대 · 프로젝트 CRS) · 표고 = 절대 EL · 점은 {lat, lon} 도 받음
  //   고치는 명령 = 사람이 화면에서 한 것과 같은 함수 (diaSet · matSet · pipeDel · 새 관 창 npGo · vcAdd · vcSet · vcDel · edUndo) → 되돌리기 (Ctrl+Z) · [저장] «저장 안 됨» 표시
  //   파일 저장 = save 명령 = 저장 요청만 (MCP 창 [저장] 을 사람이 눌러야 씀 · JACK 1221 검토) · 여러 관 한 번에 (setDia · setMat · delete) = 되돌리기 한 칸 (edCommitN · 도중 오류여도 남김)
  //   번호 인자 (src · srcs · valve 차례 · 마커 no) = 0 이상 정수 · 숫자 꼴 글만 (mInt) · 수 인자 = mNum · 틀리면 ok:false (isNum 은 [] · true · " " 를 수로 받아서 안 씀)
  function unsavedNow() {                                               // 저장 안 한 것: 프로그램 = [저장] 대기 + 0.8 초 저장 예약 (관로 · 밸브실 · 부지 · 설정 · AI 확인) / 브라우저 = 이 브라우저에만 고친 관
    return RAW() ? svDirty() || !!pipeSaveT || !!VC.saveT || !!GD.saveT || !!hostCalT || !!AI.saveT : ED.dirty.size > 0;
  }
  const MCP_HELP = [
    ['help', '', '명령 목록 · 인자'],
    ['info', '', '프로젝트 이름 · 좌표계 · 원점 · 범위 · 관 · 밸브실 · 마커 수 · 저장 안 됨 · 되돌리기 칸 수'],
    ['pipes.list', 'dia_min? dia_max? (mm) · text? (이름 · 묶음 · 속성 값에 든 글) · mat?', '관 전부 (src · 이름 · 묶음 · 구경 · 길이 · 관종 · 평균 토피 · 속성 · 시작/끝 E,N)'],
    ['pipe.get', 'src · ctrl_only? (원래 꼭짓점만) · ll? (위경도도)', '한 관 꼭짓점 (E · N · zc 관 중심 EL · g 땅 EL · cover 토피 · s 측점)'],
    ['pipe.setDia', 'src | srcs (5,000개까지) · dia_mm (20~5000)', '구경 바꾸기 (3D 굵기 · 터파기 바로)'],
    ['pipe.setMat', 'src | srcs (5,000개까지) · mat (ci 주철관 · steel 강관 · plastic 비금속관)', '관종 바꾸기'],
    ['pipe.add', 'pts [[E,N] | {E,N} | {lat,lon} | {src, end: "start"|"end"} | {src, s}] (2,000점까지) 또는 markers [1, 2, 3] (마커 번호 차례) · dia_mm? · name? · mat? · snap? (m · 기본 0.3 · 0 = 안 붙임)',
      '새 관 (깊이 = 평균매설깊이 · 다른 관 끝 · 관 위 snap m 안이면 붙음 = 연결 · 분기 · 첫 점이 같은 구경 · 관종 관의 끝이면 그 관이 늘어남)'],
    ['pipe.delete', 'src | srcs (5,000개까지)', '관 지우기'],
    ['valves.list', '', '밸브실 전부 (id · 관 · 측점 · 모양 · 치수 · 깊이 · E,N · 굴착 수량)'],
    ['valve.add', 'src + s (측점 m) | E,N | lat,lon (+ tol m · 기본 3) · shape (rect|round) · kind (""|steel|cpanel) · w · l · dia · wall · depth · margin · n · off · h · ts · tb · toe (수 · m) · dig (slope|vert) · shore (false|panel|hpile|sheet) · road (참/거짓) · name',
      '밸브실 넣기 (처음 = 그 관경 제수밸브실 표준도 · 준 값만 바꿈 · 같은 관 0.5 m 안에 이미 있으면 거절)'],
    ['valve.delete', 'valve (id 또는 차례 · 0부터)', '밸브실 지우기'],
    ['view.goto', 'src | valve | E,N | lat,lon · d? (보는 거리 m)', '화면 이동 + 5초 깜박'],
    ['view.select', 'src | valve', '고르기 (관 = 정보 카드 · 속성표 줄 / 밸브실 = 세부설정 펼침)'],
    ['markers.list', '', '사용자가 찍은 마커 (no · E · N · z 땅 EL · pipe 관 번호 src · sta 측점 m)'],
    ['marker.add', 'E,N | lat,lon · z?', '마커 찍기 (자리를 짚어 보여 줄 때 · 번호 = 다음 차례)'],
    ['markers.clear', 'no? (번호 · 번호 목록 · 없으면 모두)', '마커 지우기'],
    ['ground', 'pts [[E,N] …] (5,000점까지) | E,N | lat,lon', '땅 EL (g = 지형 · plan = 부지 · 도로 계획면 · use = 관 토피 기준)'],
    ['qty', 'src? (한 관만)', '수량 (화면 수량 표와 같은 셈) · 구경별 연장 · 개략공사비'],
    ['undo', '', '되돌리기 (Ctrl+Z 와 같음)'],
    ['redo', '', '다시 (Ctrl+Y)'],
    ['save', '', '저장 요청 (화면 MCP 창에 [저장] [안 함] · 사용자가 [저장] 을 눌러야 저장됨 · 프로그램 안에서만)']];
  const MCP_MAT = { ci: 'ci', steel: 'steel', plastic: 'plastic', 주철관: 'ci', 주철: 'ci', 덕타일: 'ci', 강관: 'steel', 비금속관: 'plastic', 비금속: 'plastic', pe: 'plastic', pvc: 'plastic' };
  const MSG_SRC = 'src 는 관 번호 (0부터의 정수 · 화면 번호 − 1)', MSG_NO = 'no 는 마커 번호 (1부터의 정수)', MSG_VALVE = 'valve 는 밸브실 id 또는 차례 (0부터의 정수)';
  const M_PTS = 2000, M_SRCS = 5000, M_GROUND = 5000;                   // 큰 목록 한도
  const mOk = (data) => ({ ok: true, data: data === undefined ? {} : data });
  const mNo = (msg) => ({ ok: false, msg: msg });
  const mR = (v, k) => (Number.isFinite(v) ? round(v, k == null ? 3 : k) : null);
  const mEN = (e, n) => ({ E: mR(e + PO.E), N: mR(n + PO.N) });           // 관로 좌표 → 도면 좌표
  // 번호 = 0 이상 정수 (숫자형 정수 · «12» 꼴 글만 · 참거짓 · 배열 · 빈 글 · «0x3» · 소수 = null) · 수 = 숫자형 · 숫자 꼴 글만 (isNum 은 [] · true · " " 도 받아서 쓰지 않음)
  const mInt = (v) => (typeof v === 'number' ? (Number.isInteger(v) && v >= 0 ? v : null) : typeof v === 'string' && /^\s*\d+\s*$/.test(v) ? Number(v) : null);
  const mNum = (v) => (typeof v === 'number' ? (Number.isFinite(v) ? v : null) : typeof v === 'string' && /^\s*[-+]?(\d+\.?\d*|\.\d+)(e[-+]?\d+)?\s*$/i.test(v) ? Number(v) : null);
  const mLine = (src) => { const i = mInt(src); return i == null ? null : lines.find((q) => q.src === i) || null; };
  function mPipeOf(v) { const i = mInt(v); if (i == null) return { msg: MSG_SRC }; const L = lines.find((q) => q.src === i); return L ? { L: L } : { msg: '관 없음 · src ' + i }; }
  const mMat = (m) => (typeof m === 'string' ? MCP_MAT[m.trim()] || MCP_MAT[m.trim().toLowerCase()] || null : null);
  const mUnsaved = () => unsavedNow();
  function mXY(q) {                                                      // 요청 점 → 관로 좌표 [e, n] ([E, N] · {E, N} · {lat, lon}) · 못 읽음 = null
    if (Array.isArray(q)) return q.length >= 2 && mNum(q[0]) != null && mNum(q[1]) != null ? [mNum(q[0]) - PO.E, mNum(q[1]) - PO.N] : null;
    if (!q || typeof q !== 'object') return null;
    if (mNum(q.E) != null && mNum(q.N) != null) return [mNum(q.E) - PO.E, mNum(q.N) - PO.N];
    const M = window.__map3dMap, la = mNum(q.lat), lo = mNum(q.lon);
    if (la != null && lo != null && M && M.m2en) {                       // 위경도 → 웹 메르카토르 → 격자 (지도 칸의 m2en)
      const s = Math.sin(clamp(la, -85.0511, 85.0511) * D2R), en = M.m2en((lo + 180) / 360, 0.5 - Math.log((1 + s) / (1 - s)) / (4 * Math.PI));
      return [en[0] - PO.E, en[1] - PO.N];
    }
    return null;
  }
  function mSrcs(a) {                                                    // src | srcs → {ok: 있는 관, bad: 없는 번호} · 번호 꼴이 틀리거나 너무 많으면 {msg}
    if (a.srcs != null && !Array.isArray(a.srcs)) return { msg: 'srcs 는 관 번호 목록' };
    const want = Array.isArray(a.srcs) ? a.srcs : a.src != null ? [a.src] : [];
    if (!want.length) return { msg: 'src 또는 srcs' };
    if (want.length > M_SRCS) return { msg: 'srcs 는 ' + M_SRCS.toLocaleString() + '개까지' };
    const byS = new Set(lines.map((L) => L.src)), seen = new Set(), ok = [], bad = [];
    for (const s of want) {
      const i = mInt(s);
      if (i == null) return { msg: MSG_SRC };
      if (!byS.has(i)) bad.push(i); else if (!seen.has(i)) { seen.add(i); ok.push(i); }
    }
    return ok.length ? { ok: ok, bad: bad } : { msg: '관 없음 · src ' + bad.join(', ') };
  }
  function mValveOf(a) {                                                 // valve (id 글 · 차례 정수) → {i} | {msg}
    const r = a.valve != null ? a.valve : a.id != null ? a.id : a.index;
    if (r == null) return { msg: 'valve (id 또는 차례)' };
    if (typeof r === 'string') { const j = VC.list.findIndex((v) => v.id === r); if (j >= 0) return { i: j }; }
    const i = mInt(r);
    if (i == null) return { msg: typeof r === 'string' ? '밸브실 없음 · id ' + r : MSG_VALVE };
    return VC.list[i] ? { i: i } : { msg: '밸브실 없음 · 차례 ' + i };
  }
  function mPipe(L, vn) {                                                // 관 한 줄 요약 (속성표 PT 와 같은 값) · vn = 관마다 밸브실 수 (목록 = Map 한 번)
    const raw = window.RV_PIPES.lines[L.src] || {}, a = ptAttrs(L.src), n = L.pts.length / 3;
    return { src: L.src, no: L.src + 1, name: String(raw.label || ''), group: L.kind, dia_mm: Math.round(L.dia * 1000), len_m: mR(L.len, 2), mat: L.mat, mat_name: MAT_NAME[L.mat] || '',
      cover_m: mR(ptCover(L), 2), design_z: !!L.hasZ, shore: L.shore.map((q) => ({ type: PT_SH[q.t] || q.t, s0: mR(q.a, 2), s1: mR(q.b, 2) })),
      valves: vn ? vn.get(L.src) || 0 : VC.list.filter((v) => v.src === L.src).length,
      attrs: a ? Object.assign({}, a) : null, start: mEN(L.pts[0], L.pts[1]), end: mEN(L.pts[n * 3 - 3], L.pts[n * 3 - 2]) };
  }
  function mValve(v, i) {
    const G = VC.geo[i];
    return Object.assign({ id: v.id, index: i, name: v.name, src: v.src, s: v.s, shape: v.shape, kind: v.kind || '', w: v.w, l: v.l, dia: v.dia, wall: v.wall, depth: G ? mR(G.H) : v.depth, depth_auto: v.depth == null,
      margin: v.margin, dig: v.dig, shore: v.shore, off: v.off, road: v.road, std: G ? G.std : null, on_pipe: !!G, check: VC.bad.has(v.id) },
    G ? Object.assign(mEN(G.e, G.n), { g: mR(G.g), zb: mR(G.zb), cut_m3: mR(G.cut, 2), fill_m3: mR(G.fill, 2), conc_m3: mR(G.conc, 2), lean_m3: mR(G.lean, 2) }) : {});
  }
  function mSnapOf(b) {                                                  // snapAt 끝부분과 같은 셈: 붙은 자리 평면 + 그 자리 관 중심 높이
    const L = mLine(b.src);
    let e, n, zc;
    if (b.pk) { const k = b.pk.k, t = b.pk.t, p = pickPoint(L, b.pk); e = p[0]; n = p[1]; zc = zcAt(L, k) + (zcAt(L, k + 1) - zcAt(L, k)) * t; }
    else { e = L.pts[b.k * 3]; n = L.pts[b.k * 3 + 1]; zc = zcAt(L, b.k); }
    return Object.assign(b, { e: e, n: n, zc: zc, w: [e + TX, n + TY, zc + TZ] });
  }
  function mSnapNear(e, n, tol) {                                        // snapAt 차례를 m 로: 다른 관 끝점 → 원래 꼭짓점 → 관 위 (tol m 안)
    let best = null, bd = tol;
    for (const L of lines) { const c = L.pts.length / 3; [0, c - 1].forEach((k, end) => { const d = Math.hypot(L.pts[k * 3] - e, L.pts[k * 3 + 1] - n); if (d <= bd) { bd = d; best = { kind: 'end', src: L.src, k: k, end: end }; } }); }
    if (!best) for (const L of lines) for (const k of L.ctrl) { const d = Math.hypot(L.pts[k * 3] - e, L.pts[k * 3 + 1] - n); if (d <= bd) { bd = d; best = { kind: 'mid', src: L.src, k: k }; } }
    if (!best) for (const L of lines) {
      const P = L.pts;
      for (let k = 0; k + 1 < P.length / 3; k++) {
        const ax = P[k * 3], ay = P[k * 3 + 1], dx = P[k * 3 + 3] - ax, dy = P[k * 3 + 4] - ay, l2 = dx * dx + dy * dy, t = l2 > 0 ? clamp(((e - ax) * dx + (n - ay) * dy) / l2, 0, 1) : 0, d = Math.hypot(e - ax - dx * t, n - ay - dy * t);
        if (d <= bd) { bd = d; best = { kind: 'mid', src: L.src, pk: { k: k, t: t } }; }
      }
    }
    return best ? mSnapOf(best) : null;
  }
  function mNearPipe(e, n, tol) {                                        // 가장 가까운 관 위 점 (vcRelink 와 같은 셈) → {src, s, d}
    let best = null;
    for (const L of lines) {
      const P = L.pts;
      for (let k = 0; k + 1 < P.length / 3; k++) {
        const ax = P[k * 3], ay = P[k * 3 + 1], dx = P[k * 3 + 3] - ax, dy = P[k * 3 + 4] - ay, l2 = dx * dx + dy * dy, t = l2 > 0 ? clamp(((e - ax) * dx + (n - ay) * dy) / l2, 0, 1) : 0, d = Math.hypot(e - ax - dx * t, n - ay - dy * t);
        if (d <= tol && (!best || d < best.d)) best = { d: d, src: L.src, s: L.cum[k] + (L.cum[k + 1] - L.cum[k]) * t };
      }
    }
    return best;
  }
  const mMark = (m) => { const on = m.src != null && !!mLine(m.src); return Object.assign({ no: m.no }, mEN(m.e, m.n), { z: mR(m.z), pipe: on ? m.src : null, sta: on ? mR(m.s, 2) : null }); };
  function mFlash(e, n, g) { FLASH.L = [{ e: e, n: n, g: Number.isFinite(g) ? g : H0 }]; FLASH.t = performance.now() + 5000; }
  function mUndo(redo) {
    hxFlush();
    const st = redo ? ED.redo : ED.undo;
    if (!st.length) return mNo(redo ? '다시 할 것 없음' : '되돌릴 것 없음');
    const o = st[st.length - 1], n0 = st.length;
    edUndo(!!redo);
    if (st.length === n0) return mNo('지금은 못 함 (끄는 중 · 불러오는 중)');
    const what = o.pipes ? '관로 불러오기' : o.src != null ? '관로' + (o.multi && o.multi.length > 1 ? ' ' + o.multi.length + '줄' : '') : (o.also || []).map((r) => HX_NAME[r.k] || r.k).join(' · ');
    return mOk({ what: what, undo_left: ED.undo.length, redo_left: ED.redo.length });
  }
  function mSaveAsk() {                                                  // AI 저장 요청 → MCP 창 (맨 끝 IIFE · __dhMcpDock) 에 [저장] [안 함] · 창이 없으면 알림 단추 · 사람이 눌러야 svSave
    const D = window.__dhMcpDock;
    if (D && typeof D.ask === 'function') D.ask('AI 저장 요청', () => svSave(), '저장');
    else toast('AI 저장 요청', () => svSave(), '저장');
  }
  // 밸브실 인자: 수 칸 (null = 자동 · 표준도 값인 칸만) · 고르는 칸 · 틀린 값 = 거절 (기본값으로 바꾸지 않음)
  const MV_NUM = ['w', 'l', 'dia', 'wall', 'depth', 'margin', 'n', 'off', 'h', 'ts', 'tb', 'toe'], MV_NULL = new Set(['depth', 'n', 'h', 'ts', 'tb', 'toe']);
  function mValvePatch(a) {                                              // → {patch} | {msg}
    const patch = {};
    for (const k of MV_NUM) {
      if (a[k] === undefined) continue;
      if (a[k] === null && MV_NULL.has(k)) { patch[k] = null; continue; }
      const x = mNum(a[k]), lim = VC_LIM[k];
      if (x == null) return { msg: k + ' 는 수 (m)' };
      if (lim && (x < lim[0] || x > lim[1])) return { msg: k + ' 는 ' + lim[0] + ' ~ ' + lim[1] };
      patch[k] = x;
    }
    if (a.shape !== undefined) { if (a.shape !== 'rect' && a.shape !== 'round') return { msg: 'shape = rect · round' }; patch.shape = a.shape; }
    if (a.kind !== undefined) { if (['', 'steel', 'cpanel'].indexOf(a.kind) < 0) return { msg: 'kind = "" · steel · cpanel' }; patch.kind = a.kind; }
    if (a.dig !== undefined) { if (a.dig !== 'slope' && a.dig !== 'vert') return { msg: 'dig = slope · vert' }; patch.dig = a.dig; }
    if (a.shore !== undefined) { if (!(a.shore === false || SHORE_T.indexOf(a.shore) >= 0)) return { msg: 'shore = false · panel · hpile · sheet' }; patch.shore = a.shore; }
    if (a.road !== undefined) { if (typeof a.road !== 'boolean') return { msg: 'road = true · false' }; patch.road = a.road; }
    if (a.name !== undefined) { if (typeof a.name !== 'string' || !a.name.trim()) return { msg: 'name = 글' }; patch.name = a.name.trim(); }
    return { patch: patch };
  }
  const MCP = {
    help: () => mOk({ cmds: MCP_HELP.map(([c, a, d]) => ({ cmd: c, args: a, desc: d })),
      notes: ['요청 {"cmd": "…", 인자} → 응답 {"ok": true, "data"} | {"ok": false, "msg"}', '좌표 = 도면 좌표 E · N (절대 · ' + (P.crs || 'EPSG:5186') + ') · 표고 = EL (' + (P.height || 'EGM2008') + ') · 점은 {lat, lon} 도 됨',
        'src = 관 번호 (0부터의 정수 · 관을 지워도 다른 관 번호는 그대로) · 화면의 번호 (속성표 «번호» · 알림 «관 N번») = src + 1',
        '고친 것 = 화면 [저장] «저장 안 됨» · save = 사용자에게 저장 요청 (MCP 창의 [저장] 을 사람이 눌러야 파일에 씀) · undo = 바로 앞 일 되돌림 (사람이 한 일과 한 줄)',
        '사용자가 «여기» · «마커» · «1번» 이라고 하면 markers.list 로 자리를 읽을 것 (사용자가 화면 오른쪽 메뉴 «마커 찍기» 로 찍은 점)',
        '마커 여러 개를 차례로 이으면 관 노선 = pipe.add {markers: [1, 2, 3]} (관 위 마커 = 그 관에 붙음 · 분기)', '마커 = 임시 (저장 · 되돌리기 안 함 · 화면을 닫으면 사라짐)'] }),
    info: () => {
      const bb = Array.isArray(P.bbox) && P.bbox.length === 4 && P.bbox.every(isNum) ? P.bbox.map(Number)
        : mesh && mesh.meta && mesh.meta.min ? [mesh.meta.min[0] + ORG[0], mesh.meta.min[1] + ORG[1], mesh.meta.max[0] + ORG[0], mesh.meta.max[1] + ORG[1]] : null;
      const pb = lines.length ? boxOf(lines) : null;
      return mOk({ title: P.title || '', kind: MAPSRC() ? '지도 기반 3D 설계' : '드론 3D 매핑', crs: P.crs || 'EPSG:5186', height: P.height || 'EGM2008', origin: { E: ORG[0], N: ORG[1], H: H0 },
        bbox: bb ? { E0: mR(bb[0]), N0: mR(bb[1]), E1: mR(bb[2]), N1: mR(bb[3]) } : null, pipes_bbox: pb ? { E0: mR(pb[0] + PO.E), N0: mR(pb[1] + PO.N), E1: mR(pb[2] + PO.E), N1: mR(pb[3] + PO.N) } : null,
        pipes: lines.length, valves: VC.list.length, markers: MK.list.length, sites: GD.sites.length, cover_m: S.cover, unsaved: mUnsaved(), program: !!RAW(), tutorial: svTut(),
        undo: ED.undo.length, redo: ED.redo.length, view: { E: mR(V.tgt[0] + ORG[0]), N: mR(V.tgt[1] + ORG[1]), d: mR(V.d, 1) } });
    },
    'pipes.list': (a) => {
      const lo0 = a.dia_min == null ? -Infinity : mNum(a.dia_min), hi0 = a.dia_max == null ? Infinity : mNum(a.dia_max), mt = a.mat != null ? mMat(a.mat) : null;
      if (lo0 == null || hi0 == null) return mNo('dia_min · dia_max 는 수 (mm)');
      if (a.mat != null && !mt) return mNo('관종 = ci · steel · plastic');
      const tx = String(a.text != null ? a.text : a.name != null ? a.name : '').trim().toLowerCase(), vn = new Map(), out = [];
      VC.list.forEach((v) => vn.set(v.src, (vn.get(v.src) || 0) + 1));
      for (const L of lines) {
        const mm = Math.round(L.dia * 1000);
        if (mm < lo0 || mm > hi0 || (mt && L.mat !== mt)) continue;
        const p = mPipe(L, vn);
        if (tx && ![p.name, p.group].concat(Object.values(p.attrs || {})).some((v) => String(v == null ? '' : v).toLowerCase().indexOf(tx) >= 0)) continue;
        out.push(p);
      }
      return mOk({ pipes: out, n: out.length, total: lines.length });
    },
    'pipe.get': (a) => {
      const Q = mPipeOf(a.src);
      if (!Q.L) return mNo(Q.msg);
      const L = Q.L, n = L.pts.length / 3, cs = new Set(L.ctrl), M = a.ll === true ? window.__map3dMap : null, out = [];
      for (let k = 0; k < n; k++) {
        if (a.ctrl_only === true && !cs.has(k)) continue;
        const e = L.pts[k * 3], nn = L.pts[k * 3 + 1], g = gAt(L, k), zc = zcAt(L, k);
        const p = Object.assign(mEN(e, nn), { zc: mR(zc), g: mR(g), cover: mR(g - zc - L.dia / 2, 2), s: mR(L.cum[k], 2), ctrl: cs.has(k) });
        if (M && M.ll) { const l = M.ll(e + PO.E, nn + PO.N); p.lon = round(l[0], 8); p.lat = round(l[1], 8); }
        out.push(p);
      }
      return mOk(Object.assign(mPipe(L), { pts: out }));
    },
    'pipe.setDia': (a) => {
      const Q = mSrcs(a), d0 = mNum(a.dia_mm), mm = d0 == null ? NaN : Math.round(d0);
      if (Q.msg) return mNo(Q.msg);
      if (!(mm >= 20 && mm <= 5000)) return mNo('dia_mm 는 구경 20 ~ 5000 (mm)');
      const B = [], same = [];
      try { Q.ok.forEach((s) => { if (!diaSet(s, mm, B)) same.push(s); }); }
      finally { if (B.length) { edCommitN(B); toast('관경 D' + mm + ' · ' + B.length + '줄'); } }   // 도중에 오류가 나도 바꾼 것은 되돌리기 한 칸으로
      return mOk({ changed: B.map((r) => r.src), same: same, missing: Q.bad, dia_mm: mm });
    },
    'pipe.setMat': (a) => {
      const Q = mSrcs(a), m = mMat(a.mat);
      if (Q.msg) return mNo(Q.msg);
      if (!m) return mNo('관종 = ci (주철관) · steel (강관) · plastic (비금속관)');
      const B = [], same = [];
      try { Q.ok.forEach((s) => { if (!matSet(s, m, B)) same.push(s); }); }
      finally { if (B.length) { edCommitN(B); toast(MAT_NAME[m] + ' · ' + B.length + '줄'); } }
      return mOk({ changed: B.map((r) => r.src), same: same, missing: Q.bad, mat: m });
    },
    'pipe.delete': (a) => {
      const Q = mSrcs(a);
      if (Q.msg) return mNo(Q.msg);
      const B = [];
      try { Q.ok.forEach((s) => { pipeDel(s, B); }); }
      finally { if (B.length) { edCommitN(B); toast('관 지움 ' + B.length + '줄 · Ctrl+Z 되돌리기'); } }
      return mOk({ deleted: B.map((r) => r.src), missing: Q.bad, left: lines.length });
    },
    'pipe.add': (a) => {
      if (MS.kind) return mNo('화면에서 그리는 중 · 먼저 끝내기');
      if (!dlgBack.hidden) return mNo('창이 열려 있음 · 먼저 닫기');
      let pts0 = a.pts;
      if (a.markers != null) {                                           // 마커 번호 차례 → 점 (관 위 마커 = 그 관 측점 · 관이 바뀌어 자리가 어긋나면 E,N)
        if (!Array.isArray(a.markers)) return mNo('markers 는 마커 번호 목록');
        if (a.markers.length > M_PTS) return mNo('markers 는 ' + M_PTS.toLocaleString() + '개까지');
        pts0 = [];
        for (const no of a.markers) {
          const k = mInt(no);
          if (k == null) return mNo(MSG_NO);
          const m = MK.list.find((q) => q.no === k);
          if (!m) return mNo('마커 ' + k + '번 없음 · markers.list');
          const L = m.src != null ? mLine(m.src) : null, p = L ? pickPoint(L, lineAtS(L, clamp(m.s, 0, L.len))) : null;
          pts0.push(p && Math.hypot(p[0] - m.e, p[1] - m.n) < 0.05 ? { src: L.src, s: m.s } : { E: m.e + PO.E, N: m.n + PO.N });
        }
      }
      if (!Array.isArray(pts0) || pts0.length < 2) return mNo('pts 또는 markers = 점 2개 이상');
      if (pts0.length > M_PTS) return mNo('pts 는 ' + M_PTS.toLocaleString() + '점까지');
      const d0 = a.dia_mm != null ? mNum(a.dia_mm) : null, mm = d0 != null ? Math.round(d0) : null, mat = a.mat != null ? mMat(a.mat) : null;
      if (a.dia_mm != null && !(mm >= 20 && mm <= 5000)) return mNo('dia_mm 는 구경 20 ~ 5000 (mm)');
      if (a.mat != null && !mat) return mNo('관종 = ci · steel · plastic');
      if (a.name != null && typeof a.name !== 'string') return mNo('name = 글');
      const sn0 = a.snap == null ? 0.3 : mNum(a.snap);
      if (sn0 == null || sn0 < 0) return mNo('snap 은 0 이상 수 (m)');
      const tol = sn0, W = [], joins = [];
      for (let i = 0; i < pts0.length; i++) {
        const q = pts0[i];
        let sn = null, xy = null;
        if (q && typeof q === 'object' && !Array.isArray(q) && q.src != null) {   // 관에 붙이기: {src, end} = 그 끝 · {src, s} = 그 측점 (관 중간 = 분기)
          const Q = mPipeOf(q.src);
          if (!Q.L) return mNo('점 ' + i + ' · ' + Q.msg);
          const L = Q.L, c = L.pts.length / 3, endOf = (e1) => mSnapOf({ kind: 'end', src: L.src, k: e1 ? c - 1 : 0, end: e1 ? 1 : 0 });
          if (q.end != null) {
            if (['start', 'end', '처음', '끝', 0, 1].indexOf(q.end) < 0) return mNo('점 ' + i + ' · end = "start" · "end"');
            sn = endOf(q.end === 'end' || q.end === 1 || q.end === '끝');
          } else if (mNum(q.s) != null) { const s = clamp(mNum(q.s), 0, L.len); sn = s < 0.01 || s > L.len - 0.01 ? endOf(s > L.len / 2) : mSnapOf({ kind: 'mid', src: L.src, pk: lineAtS(L, s) }); }
          else return mNo('점 ' + i + ' · end 또는 s (측점 m)');
        } else {
          xy = mXY(q);
          if (!xy) return mNo('점 ' + i + ' 못 읽음 · [E, N] · {E, N} · {lat, lon}');
          if (tol > 0) sn = mSnapNear(xy[0], xy[1], tol);
        }
        let w;
        if (sn) { w = sn.w.slice(); w.sn = { kind: sn.kind, src: sn.src, end: sn.end, zc: sn.zc }; joins.push({ i: i, kind: sn.kind === 'end' ? '끝' : '분기', src: sn.src }); }
        else { const g = groundAt(xy[0], xy[1]); w = [xy[0] + TX, xy[1] + TY, (Number.isFinite(g) ? g : H0) + TZ]; }
        const last = W[W.length - 1];
        if (last && Math.hypot(w[0] - last[0], w[1] - last[1]) < 0.01) continue;
        W.push(w);
      }
      if (W.length < 2) return mNo('서로 다른 점 2개 이상');
      const Pp0 = window.RV_PIPES, n0 = Pp0 && Array.isArray(Pp0.lines) ? Pp0.lines.length : 0, ext = W[0].sn && W[0].sn.kind === 'end' ? W[0].sn.src : -1, len0 = ext >= 0 ? mLine(ext).len : 0;
      msStart('pipe'); MS.pts = W;
      msFinish();                                                        // → 새 관 창 (npShow) = 화면에서 점을 찍고 끝낸 것과 같음
      if (dlgBack.hidden || MS.kind !== 'pipe') { msClear(); return mNo('새 관 창이 안 뜸'); }
      if (mm != null) $('npDia').value = String(mm);
      if (mat) { NP.mat = mat; npMatUI(); }
      if (a.name != null) $('npName').value = a.name;
      npGo();                                                            // 창의 [넣기] (관경 · 관종이 같은 관 끝에서 시작 = 그 관이 늘어남)
      if (!dlgBack.hidden) { const t = $('npMsg').textContent; dlgClose(); msClear(); return mNo(t || '못 넣음'); }
      const n1 = window.RV_PIPES && Array.isArray(window.RV_PIPES.lines) ? window.RV_PIPES.lines.length : 0, L = mLine(n1 > n0 ? n1 - 1 : ext);
      if (!L) return mNo('못 넣음');
      return mOk(Object.assign(mPipe(L), { extended: n1 === n0, added_m: mR(n1 === n0 ? L.len - len0 : L.len, 2), joins: joins }));
    },
    'markers.list': () => mOk({ markers: MK.list.map(mMark), n: MK.list.length }),
    'marker.add': (a) => {
      const xy = mXY(a);
      if (!xy) return mNo('E, N 또는 lat, lon');
      const z0 = a.z == null ? null : mNum(a.z);
      if (a.z != null && z0 == null) return mNo('z 는 수 (EL)');
      const pl = GD_READY ? gdHAt(xy[0], xy[1]) : NaN, g = rvGround(xy[0], xy[1]), b = mNearPipe(xy[0], xy[1], 0.3);   // 관 0.3 m 안 = 그 관 번호 · 측점도 (자리는 준 그대로)
      const m = mkAdd(xy[0], xy[1], z0 != null ? z0 : Number.isFinite(pl) ? pl : Number.isFinite(g) ? g : H0, b ? b.src : null, b ? b.s : null);
      return mOk(mMark(m));
    },
    'markers.clear': (a) => {
      let nos = null;
      if (a.no != null) {
        nos = [];
        for (const x of Array.isArray(a.no) ? a.no : [a.no]) { const k = mInt(x); if (k == null) return mNo(MSG_NO); nos.push(k); }
      }
      const k = mkClear(nos);
      return mOk({ removed: k, left: MK.list.length });
    },
    'valves.list': () => { vcSync(); return mOk({ valves: VC.list.map(mValve), n: VC.list.length }); },
    'valve.add': (a) => {
      if (!vcCan()) return mNo('스마트폰 보기 = 보기만');
      const V0 = mValvePatch(a);                                         // 값부터 검사 (틀리면 넣지 않음)
      if (V0.msg) return mNo(V0.msg);
      let src, s;
      if (a.src != null) {
        const Q = mPipeOf(a.src), s0 = mNum(a.s);
        if (!Q.L) return mNo(Q.msg);
        if (s0 == null) return mNo('s 는 측점 (m · 수)');
        src = Q.L.src; s = clamp(s0, 0, Q.L.len);
      } else {
        const xy = mXY(a), tol = a.tol == null ? 3 : mNum(a.tol);
        if (!xy) return mNo('src + s · 또는 E, N · lat, lon');
        if (tol == null || tol < 0) return mNo('tol 은 0 이상 수 (m)');
        const b = mNearPipe(xy[0], xy[1], tol);
        if (!b) return mNo(tol + ' m 안에 관 없음');
        src = b.src; s = b.s;
      }
      const ex = VC.list.findIndex((v) => v.src === src && !VC.bad.has(v.id) && Math.abs(v.s - s) <= 0.5);   // vcAdd 가 «그것을 고름» 하는 자리 = AI 가 조용히 기존 것을 바꾸지 않게 거절
      if (ex >= 0) return mNo('그 자리에 밸브실 있음 (' + VC.list[ex].name + ' · valve.delete 뒤 다시 · 또는 다른 자리)');
      const i = vcAdd(src, s);
      if (i < 0) return mNo('못 넣음');
      if (Object.keys(V0.patch).length) vcSet(V0.patch, i);
      vcSync();
      return mOk(mValve(VC.list[i], i));
    },
    'valve.delete': (a) => {
      const Q = mValveOf(a);
      if (Q.msg) return mNo(Q.msg);
      const v = VC.list[Q.i];
      vcDel(Q.i);
      return mOk({ deleted: v.id, name: v.name, left: VC.list.length });
    },
    'view.goto': (a) => {
      const d0 = a.d == null ? null : mNum(a.d);
      if (a.d != null && d0 == null) return mNo('d 는 보는 거리 (m · 수)');
      if (WLK.on || WLK.arm) wkStop();
      if (a.src != null) {
        const Q = mPipeOf(a.src);
        if (!Q.L) return mNo(Q.msg);
        if (!S.pipes) setPipes(true);
        goFit(boxOf([Q.L]), [Q.L]);
      } else if (a.valve != null || a.id != null || a.index != null) {
        vcSync();
        const Q = mValveOf(a), G = Q.msg ? null : VC.geo[Q.i];
        if (Q.msg) return mNo(Q.msg);
        if (!G) return mNo('밸브실이 관에 안 붙음 (관 확인)');
        goTo(G.e, G.n, G.g); mFlash(G.e, G.n, G.g);
      } else {
        const xy = mXY(a);
        if (!xy) return mNo('src · valve · E,N · lat,lon 가운데 하나');
        const g = rvGround(xy[0], xy[1]);
        goTo(xy[0], xy[1], g); mFlash(xy[0], xy[1], g);
      }
      if (d0 != null) V.d = clamp(d0, 2, 5000);
      redraw();
      return mOk({ E: mR(V.tgt[0] + ORG[0]), N: mR(V.tgt[1] + ORG[1]), d: mR(V.d, 1) });
    },
    'view.select': (a) => {
      if (a.src != null) {
        const Q = mPipeOf(a.src);
        if (!Q.L) return mNo(Q.msg);
        const L = Q.L;
        if (!S.pipes) setPipes(true);
        const pk = lineAtS(L, L.len / 2), p = pickPoint(L, pk), zc = zcAt(L, pk.k) + (zcAt(L, pk.k + 1) - zcAt(L, pk.k)) * pk.t;
        const scr = () => { vwNow(); const s = toScr(p[0], p[1], S.depth || xray ? zc : p[3]); return s && s[0] >= 0 && s[1] >= 0 && s[0] <= cv.clientWidth && s[1] <= cv.clientHeight ? s : null; };
        let s = scr();
        if (!s) { goFit(boxOf([L]), [L]); s = scr(); }                    // 화면 밖 = 그 관으로 옮긴 뒤
        if (ED.on) { ED.sel = L.src; ED.hi = -1; ED.hov = -1; }
        cardShow(L, pk, s || [cv.clientWidth / 2, cv.clientHeight / 2]);
        PT.sel = L.src;
        if (PT.on) ptMark(true);
        redraw();
        return mOk({ src: L.src, card: true });
      }
      if (a.valve == null && a.id == null && a.index == null) return mNo('src 또는 valve (id · 차례)');
      const Q = mValveOf(a);
      if (Q.msg) return mNo(Q.msg);
      if (!vcCan()) return mNo('스마트폰 보기 = 보기만');
      cardHide(); catOpen('pipe'); vcFold(Q.i, true);
      return mOk({ valve: VC.list[Q.i].id, index: Q.i });
    },
    ground: (a) => {
      if (a.pts != null && !Array.isArray(a.pts)) return mNo('pts 는 점 목록');
      const list = Array.isArray(a.pts) ? a.pts : [a];
      if (list.length > M_GROUND) return mNo('점 ' + M_GROUND.toLocaleString() + '개까지');
      const out = [];
      for (const q of list) {
        const xy = mXY(q);
        if (!xy) return mNo('점 못 읽음 · [E, N] · {E, N} · {lat, lon}');
        const g = rvGround(xy[0], xy[1]), pl = GD_READY ? gdHAt(xy[0], xy[1]) : NaN;
        out.push(Object.assign(mEN(xy[0], xy[1]), { g: mR(g), plan: mR(pl), use: mR(Number.isFinite(pl) ? pl : g) }));
      }
      return mOk({ pts: out });
    },
    qty: (a) => {
      if (a.src != null) {
        const Q = mPipeOf(a.src);
        if (!Q.L) return mNo(Q.msg);
        const L = Q.L, q = lineQty(L), rows = [];
        Q_ROWS.forEach(([k, nm, u]) => { const v = q[k]; if (Number.isFinite(v) && Math.abs(v) > 1e-9) rows.push({ k: k, name: nm, unit: u, value: mR(v, 2) }); });
        return mOk({ src: L.src, name: L.base || L.label || dTxt(L.dia), rows: rows });
      }
      if (!lines.length && !GD.sites.length) return mNo('관 · 부지 없음');
      const tot = {}, pp = [], by = new Map(), gq = gdQty(), rows = [];
      Q_ROWS.forEach(([k]) => { tot[k] = 0; });
      if (RVC) RVC.EXTRA.forEach((k) => { tot[k] = 0; });
      lines.forEach((L) => {                                             // qtyUI 와 같은 셈 (관마다 lineQty 합 · 부지 = gdQty)
        const q = lineQty(L), mm = Math.round(L.dia * 1000), key = mm + '|' + L.mat, b = by.get(key) || { dia_mm: mm, mat: L.mat, mat_name: MAT_NAME[L.mat] || '', n: 0, len_m: 0 };
        Q_ROWS.forEach(([k]) => { tot[k] += q[k] || 0; });
        if (RVC) { RVC.EXTRA.forEach((k) => { tot[k] += q[k] || 0; }); pp.push({ mat: L.mat, dia: L.dia, tlen: q.tlen, label: L.label }); }
        b.n++; b.len_m += L.len; by.set(key, b);
      });
      Q_ROWS.forEach(([k, nm, u]) => { const v = k in gq.tot ? gq.tot[k] : tot[k]; if (Number.isFinite(v) && Math.abs(v) > 1e-9) rows.push({ k: k, name: nm, unit: u, value: mR(v, 2) }); });
      const out = { rows: rows, by_dia: [...by.values()].sort((x, y) => x.dia_mm - y.dia_mm || x.mat.localeCompare(y.mat)).map((b) => Object.assign(b, { len_m: mR(b.len_m, 2) })),
        basis: trDefault() ? '터파기 단면 = 가시화 기본값' : '터파기 단면 = 직접 넣은 값', cover_m: S.cover };
      if (RVC) {
        const C = RVC.calc(Object.assign({}, tot, gq.tot), pp, CO.o), nm = (k) => { const r = Q_ROWS.find((q) => q[0] === k); return r ? r[1] : k; };
        out.cost = { pipe_won: Math.round(C.pipe.amt), extra_won: Math.round(C.extra), total_won: Math.round(C.total), total_ko: RVC.wonKo(C.total),
          rows: Object.keys(C.rows).filter((k) => C.rows[k].st === 'ok' && C.rows[k].amt > 0).map((k) => ({ k: k, name: nm(k), won: Math.round(C.rows[k].amt) })), note: '개략공사비 · 단가표 · 보정 계수 = 이 PC 값' };
      }
      if (GD.sites.length) out.grade_note = gq.note;
      return mOk(out);
    },
    undo: () => mUndo(false),
    redo: () => mUndo(true),
    save: () => {                                                        // 사람이 누르게 (JACK 1221 검토): 바로 저장하지 않고 MCP 창에 [저장] [안 함]
      if (!RAW()) return mNo('브라우저 보기 = 파일 저장 없음 (고친 것은 이 브라우저에 기억)');
      if (!mUnsaved()) return mOk({ requested: false, saved: false, unsaved: false, note: '저장할 것 없음' });
      mSaveAsk();
      return mOk({ requested: true, saved: false, tutorial: svTut(), note: '사용자가 화면에서 [저장] 을 눌러야 저장됨' });
    },
  };
  window.__dhMcp = function (req) {
    let q;
    try { q = typeof req === 'string' ? JSON.parse(req) : req; } catch (e) { return JSON.stringify(mNo('요청 JSON 못 읽음')); }
    if (!q || typeof q !== 'object') return JSON.stringify(mNo('요청 = {"cmd": "…"}'));
    const f = Object.prototype.hasOwnProperty.call(MCP, q.cmd) ? MCP[q.cmd] : null;
    if (!f) return JSON.stringify(mNo('모르는 명령 «' + String(q.cmd || '') + '» · help 로 목록'));
    try { return JSON.stringify(f(q)); } catch (e) { return JSON.stringify(mNo('오류 · ' + errText(e).slice(0, 160))); }
  };
})();

// ------------------------------------------------------------ MCP 창 (JACK 1221 «뷰 창 하단에 · 상단 저장 단추 줄에 MCP 단추 · 누르면 뜨고 다시 누르면 꺼짐» · «둘 다» = 대화 칸 + 쓰는 AI 고르기 · 연결)
//   대화 = 앱이 이 PC 의 Claude Code 를 불러 3D 설계 도구 (MCP) 로 답함 (roadview/mcp_server.py chat_start) — 앱 안에서만 (웹 공유 · 브라우저로 연 파일에는 단추가 안 보임)
(() => {
  'use strict';
  const api = () => (window.pywebview && window.pywebview.api) || null;
  const $ = (id) => document.getElementById(id);
  const btn = $('bMcp'), dock = $('mcpDock');
  if (!btn || !dock) return;
  const esc = (s) => String(s == null ? '' : s).replace(/[&<>]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;' }[c]));
  const errMsg = (e) => String((e && e.message) || e || '오류').slice(0, 120);
  let st = {}, session = '', busy = '', timer = 0, booted = false;
  const show = () => {
    const s = st[$('mcpSel').value] || {};
    $('mcpStat').textContent = !s.have ? '설치 안 됨' : s.on ? '연결됨' : '연결 안 됨';
    $('mcpStat').className = 'mcpStat' + (s.on ? ' on' : '');
    $('mcpConn').textContent = s.on ? '해제' : '연결'; $('mcpConn').disabled = !s.have;
    const chat = $('mcpSel').value === 'code';
    $('mcpIn').disabled = !chat || !!busy; $('mcpSend').disabled = !chat || !!busy;
    $('mcpIn').placeholder = chat ? '예) ○○시청 둘레 500 m 를 3D 설계로 만들어 줘' : '이 창의 대화는 Claude Code 만 · 다른 AI 는 그 프로그램에서';
  };
  const fill = async () => { const a = api(); try { st = (a && a.mcp_get ? await a.mcp_get() : null) || {}; } catch (e) { st = {}; } show(); };   // 못 읽어도 창은 그대로 (JACK 1221 검토)
  const add = (who, text, cls) => {
    const d = document.createElement('div');
    d.className = 'mcpMsg ' + who + (cls ? ' ' + cls : '');
    d.innerHTML = esc(text).replace(/\*\*(.+?)\*\*/g, '<b>$1</b>').replace(/\n/g, '<br>');
    $('mcpLog').appendChild(d); $('mcpLog').scrollTop = $('mcpLog').scrollHeight;
    return d;
  };
  const open = async (on) => {
    dock.hidden = !on; btn.classList.toggle('on', on);
    if (!on) return;
    await fill();
    let v = ''; try { v = localStorage.getItem('dh.mcp.ai') || ''; } catch (e) { /* 무시 */ }
    if (!st[v]) v = ['code', 'desktop', 'codex', 'gemini'].find((k) => (st[k] || {}).on) || 'code';
    $('mcpSel').value = v; show();
    if (!$('mcpIn').disabled) $('mcpIn').focus();
  };
  // 보내기 · 기다리기: 앱 호출이 오류를 던져도 «답하는 중» 을 지우고 다시 칠 수 있게 (JACK 1221 검토 · 전에는 오류 한 번에 창이 막힘)
  const fail = (wait, msg) => { if (wait) wait.remove(); busy = ''; add('ai', msg, 'bad'); show(); };
  const poll = async (id, wait) => {
    let r;
    try { const a = api(); r = (a && a.mcp_chat_poll ? await a.mcp_chat_poll(id) : null) || { done: true, ok: false, text: '응답 없음' }; }
    catch (e) { r = { done: true, ok: false, text: '응답 못 받음 · ' + errMsg(e) }; }
    if (busy !== id) return;
    try {
      if (!r.done) { wait.textContent = '답하는 중 · ' + (r.sec || 0) + '초'; timer = setTimeout(() => poll(id, wait), 1500); return; }
      wait.remove(); busy = '';
      if (r.session) session = r.session;
      add('ai', r.text || '(답 없음)', r.ok ? '' : 'bad');
      show(); $('mcpIn').focus();
    } catch (e) { fail(wait, '오류 · ' + errMsg(e)); }
  };
  const send = async () => {
    const t = $('mcpIn').value.trim(), a = api();
    if (!t || busy || !a || !a.mcp_chat) return;
    $('mcpIn').value = ''; add('me', t);
    const wait = add('ai', '답하는 중', 'wait');
    busy = '?'; show();
    let r;
    try { r = (await a.mcp_chat({ text: t, ai: $('mcpSel').value, session: session })) || { ok: false, msg: '응답 없음' }; }
    catch (e) { r = { ok: false, msg: '못 보냄 · ' + errMsg(e) }; }
    if (!r.ok || r.id == null) { fail(wait, r.msg || '못 보냄'); return; }
    busy = r.id; poll(r.id, wait);
  };
  // 화면 쪽 요청 (3D 화면 __dhMcp save = «AI 저장 요청»): 대화 기록 아래 한 줄 + [저장] [안 함] · 창이 닫혀 있으면 엶 · [저장] = 화면의 저장 (사람이 눌러야)
  const ask = (text, yes, okText) => {
    const old = dock.querySelector('.mcpAsk');
    if (old) old.remove();
    const row = document.createElement('div'), sp = document.createElement('span'), b1 = document.createElement('button'), b2 = document.createElement('button');
    row.className = 'mcpAsk'; sp.textContent = text;
    b1.type = 'button'; b1.className = 'ok'; b1.textContent = okText || '저장';
    b2.type = 'button'; b2.textContent = '안 함';
    const done = (go) => {
      row.remove();
      if (!booted) { dock.hidden = true; btn.classList.remove('on'); }   // 창 단추가 안 붙은 화면 (닫기 단추 연결 전) = 고르면 닫음
      if (!go) { add('ai', text + ' · 안 함', 'note'); return; }
      try { yes(); add('ai', text + ' · 저장 시작', 'note'); } catch (e) { add('ai', '저장 못 함 · ' + errMsg(e), 'bad'); }
    };
    b1.addEventListener('click', () => done(true));
    b2.addEventListener('click', () => done(false));
    row.append(sp, b1, b2);
    dock.insertBefore(row, dock.querySelector('.mcpIn'));
    if (dock.hidden) open(true).catch(() => {});
  };
  window.__dhMcpDock = { ask: ask, open: () => open(true) };
  const boot = () => {
    if (booted) return true;
    if (!api() || !api().mcp_get) return false;                             // 앱 밖 (웹 공유 · 파일로 연 화면) = 단추 없음
    booted = true;
    btn.hidden = false;
    btn.addEventListener('click', () => open(dock.hidden));
    $('mcpX').addEventListener('click', () => open(false));
    $('mcpSel').addEventListener('change', () => { try { localStorage.setItem('dh.mcp.ai', $('mcpSel').value); } catch (e) { /* 무시 */ } show(); });
    $('mcpConn').addEventListener('click', async () => {
      const k = $('mcpSel').value; $('mcpConn').disabled = true;
      let r;
      try { r = (await api().mcp_set({ target: k, on: !((st[k] || {}).on) })) || { ok: false, msg: '응답 없음' }; }
      catch (e) { r = { ok: false, msg: '못 함 · ' + errMsg(e) }; }
      await fill(); add('ai', r.msg || (r.ok ? '됨' : '실패'), r.ok ? 'note' : 'bad');
    });
    $('mcpSend').addEventListener('click', send);
    $('mcpNew').addEventListener('click', () => { if (busy) return; session = ''; $('mcpLog').textContent = ''; $('mcpIn').focus(); });
    $('mcpIn').addEventListener('keydown', (e) => { e.stopPropagation(); if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) { e.preventDefault(); send(); } if (e.key === 'Escape') open(false); });
    ['keyup', 'keypress', 'wheel', 'pointerdown', 'contextmenu'].forEach((t) => dock.addEventListener(t, (e) => e.stopPropagation()));   // 3D 화면 단축키 · 끌기와 안 섞이게
    return true;
  };
  if (!boot()) {                                                            // 앱 API 가 늦게 붙는 순간 (api 는 있는데 mcp_get 이 아직) = 붙을 때 · 0.5 초마다 10 번 다시
    window.addEventListener('pywebviewready', boot);
    let k = 0;
    const tm = setInterval(() => { if (boot() || ++k >= 10) clearInterval(tm); }, 500);
  }
})();
