/* 드론 로드뷰 — 3D 매핑 만들기 (JACK 1125: 경사촬영 사진 → 3D 모델 · 정사 · DSM · 지표면)
 * 1127 «단계 카드형» (JACK «매핑 창 배치 · 이름을 우리 꼴로 → 이름 · 위치 · 분위기 대폭»):
 *   위 = 단계 띠 ① 사진 ─ ② 작업 영역 ─ ③ 받을 결과 ─ ④ 만들기 (끝낸 단계 체크 · 누르면 그 자리 깜박) · 오른쪽 끝 = 이름 · 실행 기록 · 카드 줄 접기 · 도움말
 *   가운데 = 위성지도 (찍은 자리 → 바라본 곳 · 작업 영역) · 지도 위 도구 (모든 사진 · 작업 영역 지정 · 영역 지우기) · 사진 없으면 가운데 큰 단추
 *   아래 = 받을 결과 그림 카드 (누르면 켜고 끔 · ⋯ = 세부 옵션 떠 있는 칸 · 끈 카드 옵션은 흐리게 · 누를 수 없음 · 값은 그대로)
 *          + 처리 수준 ▾ (빠른 작업 · 표준 작업 · 정밀 작업) · 저장 위치 · 병렬 처리 참여 · 작업 설정 (저장한 설정 · 특징점 밀도 · 좌표계) · 이 설정 저장
 *   맨 아래 = 상태 줄 (예상 시간 · 사진 수 · 처리 수준 · 장치 · 좌표계 · [정지] [3D 매핑])
 *   만드는 동안 = 카드 줄 자리에 단계 시간표 (지금 단계 강조 · 끝난 단계 체크 · 걸린 시간) + 남은 시간 · 끝 예상 · 지난 시간 크게 · 실행 기록은 접어 둠
 *   고른 값 · 카드 줄 접힘 = localStorage (rv.map.ui) · 저장한 설정 = 앱 설정 폴더 (app.template_*) · 화면 안 이름만 바꿈 (안쪽 열쇠 data-o · data-q · data-k 그대로)
 */
(function () {
  'use strict';
  const $ = (id) => document.getElementById(id);
  const $$ = (sel) => Array.from(document.querySelectorAll(sel));
  const call = (...a) => window.RV.call(...a);
  const toast = (t) => window.RV.toast(t);
  // 사진 한 장 처리 시간 어림 (초) — 단계별 · 1125 실측 (보통 394장 · 보통 80장 3D만 / 전부 · 정밀 80장 · 빠르게 80장)
  //   base = 특징점 · 맞추기 · 카메라 · 왜곡 펴기 (많을수록 늘어 394장 기준) · pts / mesh = 점구름 (측량용 / 3D 만)
  //   mP / mM = 3D 면 (측량용 점구름 / 3D 만 점구름) · tex = 질감 · out = 정사 · DSM · DTM (3D 만이면 거의 0)
  const SEC = {
    fast: { base: 1.5, pts: 1.6, mesh: 1.6, mP: 0.4, mM: 0.4, tex: 1.0, out: 0.1 },
    normal: { base: 2.8, pts: 7.1, mesh: 1.7, mP: 3.4, mM: 1.0, tex: 3.3, out: 0.5 },
    fine: { base: 3.0, pts: 29.7, mesh: 7.1, mP: 15.6, mM: 3.6, tex: 6.6, out: 1.5 },
  };
  const UIK = 'rv.map.ui', OUTV = 'rv.map.outs.v';
  // 화면 이름 (JACK 1127 · 상용 프로그램 낱말 피함) — 안쪽 열쇠는 그대로
  const OUT_NAME = { mesh: '3D 매핑', ortho: '정사 지도', dtm: '수치지형모델', dsm: '수치표면모델', contour: '등고선', las: '포인트 클라우드', gs: '가우시안' };   // 차례 = 카드 차례 (JACK 1216)
  const QNAME = { fast: '빠른 작업', normal: '표준 작업', fine: '정밀 작업' };
  const QSUB = { fast: '사진 1/4 · 최단 시간', normal: '사진 1/2 · 일반 표준 작업', fine: '원본 크기 · 3~4배 시간소요' };
  const GS_SEC = { low: 75, normal: 280, high: 1130, ultra: 4000 };   // 가우시안 학습 초 (gsplat.QUALITY_SEC · 80장 RTX 5070 Ti 실측 · 사진 수와 거의 무관)
  // 시간 글: «1시간 54분» · «8분» (전에는 «1.9시간» 처럼 소수 · JACK 1126 «1.9시간인지 7분인지 모르겠어»)
  const fmtDur = (sec) => { const m = Math.max(1, Math.round(sec / 60)); return m < 60 ? m + '분' : Math.floor(m / 60) + '시간' + (m % 60 ? ' ' + (m % 60) + '분' : ''); };
  const fmtShort = (sec) => (sec < 60 ? Math.max(1, Math.round(sec)) + '초' : sec < 3600 ? Math.floor(sec / 60) + '분 ' + String(Math.round(sec % 60)).padStart(2, '0') + '초' : fmtDur(sec));
  const hhmm = (t) => { const d = new Date(t); return String(d.getHours()).padStart(2, '0') + ':' + String(d.getMinutes()).padStart(2, '0'); };
  // 상태 줄 예상 시간 (글 차례 = «예상 시간» → 큰 숫자 → «사진 …» · check_home_cluster.py 가 이 차례로 읽음)
  const clock = (k, big, sub, cls) => { const e = $('mEst'); e.className = 'mest ' + (cls || ''); e.innerHTML = '<span class="tk">' + k + '</span><b class="tbig">' + big + '</b><span class="tsm">' + sub + '</span>'; };
  // 세부 설정 기본값 = 1.0.17 까지 만들던 그대로
  const DEF = { outs: ['mesh', 'ortho', 'dtm', 'dsm'], q: 'normal', crs: 'EPSG:5186', ct: 1, feat: 'normal', orthoRes: 'auto', orthoFill: true, meshRatio: 100,
    meshFmt: [], gsQ: 'normal', gsDom: false, lasDensity: 100, lasClassify: true, demCell: 0.5, ctBase: 0, ctLabel: 100, ctClean: false, tinStep: 100, keepWork: true,
    gentle: true };       // 매핑 중 PC 함께 쓰기 (JACK 1215 · rv_cli --gentle · 기본 켬)
  const LIM = { meshRatio: [5, 100], ctBase: [-1000, 9000], ctLabel: [0, 1000], tinStep: [25, 5000], ct: [0.5, 50] };
  const VKEYS = ['feat', 'orthoRes', 'orthoFill', 'meshRatio', 'meshFmt', 'gsQ', 'gsDom', 'lasDensity', 'lasClassify', 'demCell', 'ctBase', 'ctLabel', 'ctClean', 'tinStep', 'keepWork', 'gentle'];
  // PC 함께 쓰기를 켜면 엔진이 코어 1~2개를 비우고 낮은 우선순위로 돎 → 예상 시간 × 1.12 (어림 · 잰 값 아님 · 10~15 % 가운데)
  const gentleF = () => (S.v.gentle === false ? 1 : 1.12);
  const S = { info: {}, folder: '', photos: [], sel: new Set(), q: 'normal', area: false, job: null, outTouched: false,
    outs: new Set(DEF.outs), v: {}, fold: {}, sys: null, run: null, pop: null };
  const clamp = (k, x) => { const L = LIM[k], n = Number(x); if (x === '' || x == null || !isFinite(n)) return DEF[k]; /* 빈 칸 = 기본값 (0 → 하한 아님 · 1126 검토) */ const r = L ? Math.min(L[1], Math.max(L[0], n)) : n; return k === 'ctLabel' && r > 0 && r < 5 ? 5 : r; };   /* 주석 간격 0 = 없음 · 아니면 5 m 이상 */
  // 함께 처리 (cluster.js): 점구름의 9할(깊이 지도)을 내 PC + 도우미가 나눔 · 합치기 1할은 내 PC
  const workers = () => (window.RVCluster ? window.RVCluster.workers() : 1);
  const perPhoto = () => {
    const k = SEC[S.q], pts = ['dsm', 'dtm', 'las', 'contour'].some((o) => S.outs.has(o))   /* 정사는 원본 사진 색 → 가벼운 점구름 (1126) */, mesh = S.outs.has('mesh');
    const w = workers(), share = w > 1 ? 0.1 + 0.9 / w : 1;
    // + 특징점 · 맞추기를 CPU 로 (1215 · SiftGPU 안 씀): 80장 실측 +183초 = 장당 2.3초 (표준 3200 px) · 빠른 · 정밀은 사진 넓이 비율로 어림
    const cpu = { fast: 0.9, normal: 2.3, fine: 3.6 }[S.q] || 2.3;
    return k.base + cpu + (pts ? k.pts : k.mesh) * share + (mesh ? (pts ? k.mP : k.mM) * (S.v.meshRatio || 100) / 100 + k.tex : 0) + (pts ? k.out : 0.05);
  };
  // 예상 시간 배수 (JACK 1214): 이 PC 에서 돌린 기록이 있으면 그 값 (처리 수준마다 · 없으면 다른 수준 평균) · 없으면 사양 어림 · 장치 확인 전 = 1
  const speedF = () => {
    const sp = S.sys && S.sys.speed, L = (sp && sp.learned) || {};
    if (L[S.q] && L[S.q].f > 0) return { f: L[S.q].f, src: '이 PC 실측 기준 (' + L[S.q].n + '회)' };
    const o = Object.values(L).filter((v) => v && v.f > 0);
    if (o.length) return { f: o.reduce((a, v) => a + v.f, 0) / o.length, src: '이 PC 실측 기준 (다른 처리 수준)' };
    if (sp && sp.guess > 0) return { f: sp.guess, src: '사양 기준 어림 · 첫 실행 후 실측 반영' };
    return { f: 1, src: '' };
  };
  const baseSec = () => (S.sel.size * perPhoto() + (S.outs.has('gs') ? GS_SEC[S.v.gsQ] || 0 : 0)) * gentleF();   // 기준 PC 예상 초 (PC 함께 쓰기 몫 포함 → 배운 이 PC 배수가 이 옵션에 안 흔들림)
  const gsOk = () => !!(S.sys && S.sys.gs_ok);
  const gsWhy = () => (S.sys ? (S.sys.gs_why || '실사 3D(가우시안 스플래팅)를 쓸 수 없음') : '장치 확인 중');
  const esc = (t) => String(t).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));

  // ------------------------------------------------------------ 설정 값 ↔ 칸
  function values() {
    const v = { outs: [...S.outs], q: S.q, crs: $('mCrs').value, ct: clamp('ct', $('mCt').value) };
    for (const k of VKEYS) v[k] = Array.isArray(S.v[k]) ? [...S.v[k]] : S.v[k];
    return v;
  }
  function apply(vals) {
    const v = Object.assign({}, DEF, vals || {});
    S.outs = new Set((Array.isArray(v.outs) ? v.outs : []).filter((o) => o in OUT_NAME));
    S.q = ['fast', 'normal', 'fine'].includes(v.q) ? v.q : 'normal';
    if ([...$('mCrs').options].some((o) => o.value === v.crs)) $('mCrs').value = v.crs;
    $('mCt').value = clamp('ct', v.ct);
    for (const k of VKEYS) {
      const d = DEF[k];
      S.v[k] = Array.isArray(d) ? (Array.isArray(v[k]) ? v[k].filter((f) => f === 'ply' || f === 'obj') : [])
        : typeof d === 'boolean' ? !!v[k] : typeof d === 'number' ? clamp(k, v[k]) : String(v[k]);
    }
    paint();
  }
  function paint() {
    $$('#mp .sw[data-o]').forEach((b) => {
      const o = b.dataset.o, on = S.outs.has(o), card = b.closest('.tcard');
      b.classList.toggle('on', on); b.setAttribute('aria-checked', on ? 'true' : 'false');
      card.classList.toggle('off', !on);
      card.querySelectorAll('.tcb select, .tcb input, .tcb button').forEach((e) => { e.disabled = !on || !!S.job; });   // 끈 카드 = 옵션 누를 수 없음 (값은 그대로) · 만드는 중도 잠금
      const st = card.querySelector('.mpst');
      if (st) { st.textContent = on ? '켜짐 · 이 결과를 만듦' : '꺼짐 · 카드를 눌러 켜야 바뀜'; st.classList.toggle('off', !on); }
    });
    $$('#mp [data-k]').forEach((e) => {
      const k = e.dataset.k;
      if (e.classList.contains('sw')) e.classList.toggle('on', !!S.v[k]);
      else if (String(e.value) !== String(S.v[k])) e.value = S.v[k];
    });
    $$('#mFmt button[data-f]').forEach((b) => b.classList.toggle('on', S.v.meshFmt.includes(b.dataset.f)));
    $$('#mQ button').forEach((b) => b.classList.toggle('on', b.dataset.q === S.q));
    $('mQName').textContent = QNAME[S.q]; $('mQSub').textContent = QSUB[S.q];
    const o = $('mCrs').selectedOptions[0]; $('mCrsBar').textContent = o ? o.textContent : $('mCrs').value;
    const gc = $('mGsCard'), na = !!S.sys && !gsOk();               // 가우시안: 엔진 · 그래픽카드가 안 되면 흐리게 + 이유 한 줄
    gc.classList.toggle('na', na);
    gc.querySelector('.sw[data-o=gs]').title = na ? gsWhy() : '실사 3D 받기';
    $('mGsWhy').textContent = na ? gsWhy() : ''; $('mGsWhy').classList.toggle('hide', !na);
    const outs = Object.keys(OUT_NAME).filter((o) => S.outs.has(o));
    $('mOutsSum').textContent = outs.length ? outs.length + '개 켬 · ' + outs.map((x) => OUT_NAME[x]).join(' · ') + (S.fold.__cards ? ' · 처리 수준 ' + QNAME[S.q] : '') : '카드를 눌러 켜기 · 켠 것만 만듦';
    est();
  }
  function saveUi() { try { localStorage.setItem(UIK, JSON.stringify({ fold: S.fold, vals: values() })); } catch (e) { /* 저장소 없음 */ } }
  function changed() { paint(); saveUi(); }
  function loadUi() {
    let u = null;
    try { u = JSON.parse(localStorage.getItem(UIK) || 'null'); } catch (e) { u = null; }
    // 처음 선택 = 3D · 정사 · DTM · DSM (JACK 1216 «포인트 클라우드 · 가우시안 · 등고선은 체크 해제») · 전에 켜 둔 것이 남은 PC 도 이 판에서 한 번은 새 기본으로 · 그 뒤에는 고른 대로 기억
    let v0 = ''; try { v0 = localStorage.getItem(OUTV) || ''; localStorage.setItem(OUTV, '2'); } catch (e) { /* 없음 */ }
    if (u && typeof u === 'object') { S.fold = u.fold || {}; apply(v0 === '2' || !u.vals ? u.vals : Object.assign({}, u.vals, { outs: DEF.outs.slice() })); }
    else apply({ outs: DEF.outs.slice() });
    $('mp').classList.toggle('cardsMin', !!S.fold.__cards);
    $('mHdrSet').classList.toggle('on', !!S.fold.__cards);
  }

  // ------------------------------------------------------------ 단계 띠 (① 사진 · ② 작업 영역 · ③ 받을 결과 · ④ 만들기)
  function steps() {
    const n = S.sel.size, has = S.photos.length > 0, outs = S.outs.size, run = !!S.job;
    const st = {
      photo: { done: has, sub: has ? S.photos.length + '장' : '폴더 · 파일' },
      area: { done: has && n >= 3, sub: !has ? '지도에서' : S.range ? '지정 영역 · ' + n + '장' : n === S.photos.length ? '모든 사진' : '고름 ' + n + '장' },
      outs: { done: outs > 0, sub: outs ? outs + '개' : '카드 켜기' },
      go: { done: false, sub: run ? '만드는 중' : '' },
    };
    if (!run && has && n >= 3 && outs) { const sec = baseSec() * speedF().f; st.go.sub = '약 ' + fmtDur(sec); }   // 아래 예상 시간과 같은 값 (이 PC 배수 · PC 함께 쓰기 · 1215)
    let cur = run ? 'go' : (['photo', 'area', 'outs', 'go'].find((k) => !st[k].done) || 'go');
    $$('#mSteps .mstep').forEach((b) => {
      const k = b.dataset.step;
      b.classList.toggle('done', st[k].done); b.classList.toggle('cur', k === cur); b.classList.toggle('run', k === 'go' && run);
      b.querySelector('em').textContent = st[k].sub;
      b.setAttribute('aria-current', k === cur ? 'step' : 'false');
    });
    $$('#mSteps .mlink').forEach((l) => l.classList.toggle('done', !!st[l.dataset.after].done));
  }
  function flash(el) { if (!el) return; el.classList.remove('mflash'); void el.offsetWidth; el.classList.add('mflash'); setTimeout(() => el.classList.remove('mflash'), 1200); }
  function stepGo(k) {
    popClose();
    if (k === 'photo') { $('mp').classList.remove('phx'); flash(S.photos.length ? $('mPhotoBox') : $('mPick')); if (!S.photos.length) $('mPick').focus(); }
    else if (k === 'area') { if (!S.photos.length) { toast('사진 첨부 누락'); flash($('mPick')); return; } flash($('mTools')); }
    else if (k === 'outs') { if (S.job) return; if (S.fold.__cards) cardsToggle(); const c = document.querySelector('#mCards .tcard:not(.off)') || document.querySelector('#mCards .tcard'); if (c) c.scrollIntoView({ block: 'nearest', inline: 'nearest' }); flash($('mCards')); }
    else if (k === 'go') { flash(S.job ? $('mRun') : $('mBuild')); if (!$('mBuild').disabled) $('mBuild').focus(); }
  }

  // ------------------------------------------------------------ 떠 있는 칸 (카드 세부 옵션 · 처리 수준 · 작업 설정)
  function popClose() {
    if (!S.pop) return;
    S.pop.el.classList.remove('open'); if (S.pop.btn) { S.pop.btn.classList.remove('on'); S.pop.btn.setAttribute('aria-expanded', 'false'); }
    S.pop = null;
  }
  // 칸 자리: 기준(카드 · 단추) 위쪽 (아래 줄이라 위로 띄움) · 화면 밖으로 안 나가게
  function popOpen(el, anchor, btn) {
    if (S.pop && S.pop.el === el) { popClose(); return; }
    popClose();
    el.classList.add('open'); S.pop = { el, btn };
    if (btn) { btn.classList.add('on'); btn.setAttribute('aria-expanded', 'true'); }
    const r = anchor.getBoundingClientRect(), w = el.offsetWidth, h = el.offsetHeight, W = window.innerWidth, H = window.innerHeight;
    let x = Math.min(W - w - 8, Math.max(8, r.left + r.width / 2 - w / 2)), y = r.top - h - 10;
    if (y < 8) y = Math.min(H - h - 8, r.bottom + 10);
    el.style.left = Math.round(x) + 'px'; el.style.top = Math.round(Math.max(8, y)) + 'px';
  }
  function popInit() {
    $$('#mCards .cmore').forEach((b) => b.addEventListener('click', (e) => {
      e.stopPropagation();
      const card = b.closest('.tcard');
      popOpen(card.querySelector('.mpop'), card, b);
    }));
    $('mQBtn').addEventListener('click', (e) => { e.stopPropagation(); popOpen($('mQPop'), $('mQBtn'), $('mQBtn')); });
    $('mSetBtn').addEventListener('click', (e) => { e.stopPropagation(); popOpen($('mSetPop'), $('mSetBtn'), $('mSetBtn')); });
    // 바깥 누르면 닫힘 (칸 안 · 여는 단추 · i 설명 칸은 그대로)
    document.addEventListener('pointerdown', (e) => {
      if (!S.pop) return;
      const t = e.target;
      if (S.pop.el.contains(t) || (S.pop.btn && S.pop.btn.contains(t)) || (t.closest && t.closest('.qpop'))) return;
      popClose();
    }, true);
    document.addEventListener('keydown', (e) => { if (e.key === 'Escape') { popClose(); tipsShow(false); } });
    window.addEventListener('resize', popClose);
    $('mCards').addEventListener('scroll', popClose);
    // 좁은 창 = 카드 줄 가로로 넘침 → 마우스 휠로도 옆으로 (노트북 1366 px)
    $('mCards').addEventListener('wheel', (e) => {
      const c = $('mCards');
      if (c.scrollWidth <= c.clientWidth + 1 || Math.abs(e.deltaX) > Math.abs(e.deltaY)) return;
      e.preventDefault(); c.scrollLeft += e.deltaY;
    }, { passive: false });
  }
  function tipsShow(on) { $('mTips').classList.toggle('hide', !on); $('mHelp').classList.toggle('on', on); }

  // ------------------------------------------------------------ 위성지도
  const MAP = { z: 15, cx: 0, cy: 0, imgs: new Map(), fitted: false, key: '', base: 'Satellite' };   // base = 브이월드 지도 종류 (Satellite 위성 · Base 일반)
  const BASEK = 'rv.map.base';
  const TILE_MAX = 19, ZOOM_MAX = 21;                                  // 위성 그림 단계 한도 · 확대 한도 (19 넘으면 그림을 키움)
  const wpx = (lat, lon, z) => { const s = 256 * Math.pow(2, z), r = lat * Math.PI / 180; return [(lon + 180) / 360 * s, (1 - Math.log(Math.tan(r) + 1 / Math.cos(r)) / Math.PI) / 2 * s]; };
  const mapEl = () => $('mMap');
  const size = () => [mapEl().clientWidth, mapEl().clientHeight];

  function fit() {
    if (!S.photos.length) {                         // 사진 없음 = 우리나라 전체 (큰 단추 뒤 바탕 · 사진이 오면 사진에 맞춤)
      if (!MAP.home) { const c = wpx(36.2, 127.8, 7); MAP.z = 7; MAP.cx = c[0]; MAP.cy = c[1]; MAP.home = true; }
      return;
    }
    let la0 = 90, la1 = -90, lo0 = 180, lo1 = -180;
    for (const p of S.photos) for (const [la, lo] of [[p.lat, p.lon], [p.look_lat, p.look_lon]]) { la0 = Math.min(la0, la); la1 = Math.max(la1, la); lo0 = Math.min(lo0, lo); lo1 = Math.max(lo1, lo); }
    const [w, h] = size();
    if (!w || !h) return;                             // 화면이 숨어 있으면 (크기 0) 보일 때 맞춤
    let z = 20; for (; z > 6; z--) { const a = wpx(la1, lo0, z), b = wpx(la0, lo1, z); if (b[0] - a[0] < w - 80 && b[1] - a[1] < h - 80) break; }
    const c = wpx((la0 + la1) / 2, (lo0 + lo1) / 2, z); MAP.z = Math.min(z, 19); const k = Math.pow(2, MAP.z - z);
    MAP.cx = c[0] * k; MAP.cy = c[1] * k; MAP.fitted = true; MAP.home = false;
  }
  function tiles() {
    const box = mapEl().querySelector('.tiles');
    if (!MAP.key) { box.textContent = ''; return; }
    // 브이월드 위성 = 19단계까지 · 더 확대하면 19단계 그림을 키움 (전에는 20단계 그림이 없어 검게 나왔음 · JACK 1126)
    const [w, h] = size(), z = Math.min(MAP.z, TILE_MAX), T = 256 * Math.pow(2, MAP.z - z), x0 = MAP.cx - w / 2, y0 = MAP.cy - h / 2, n = Math.pow(2, z), want = new Set();
    for (let ty = Math.floor(y0 / T); ty <= Math.floor((y0 + h) / T); ty++) for (let tx = Math.floor(x0 / T); tx <= Math.floor((x0 + w) / T); tx++) {
      if (ty < 0 || ty >= n) continue;
      const k = MAP.base + '/' + z + '/' + tx + '/' + ty; want.add(k);
      let im = MAP.imgs.get(k);
      if (!im) { im = document.createElement('img'); im.draggable = false; im.onerror = () => { im.style.visibility = 'hidden'; };
        im.src = 'https://api.vworld.kr/req/wmts/1.0.0/' + MAP.key + '/' + MAP.base + '/' + z + '/' + ty + '/' + (((tx % n) + n) % n) + (MAP.base === 'Base' ? '.png' : '.jpeg'); MAP.imgs.set(k, im); box.appendChild(im); }
      im.style.left = (tx * T - x0) + 'px'; im.style.top = (ty * T - y0) + 'px'; im.style.width = im.style.height = T + 'px';
    }
    for (const [k, im] of MAP.imgs) if (!want.has(k)) { im.remove(); MAP.imgs.delete(k); }
  }
  // 촬영 방향 = 사진마다 작은 초록 카메라 뿔 (사각뿔 선 그림 · JACK 1214 «이런 느낌이면 돼» — 꼭짓점 = 찍은 자리 · 밑면 = 사진이 향한 쪽)
  //   작은 3D 뿔을 위에서 내려다본 그림: 방위각(yaw · 북 기준 시계방향)과 아래로 숙인 각(pitch)으로 밑면 자리를 셈 → 비스듬히 찍은 사진은 그쪽으로 뻗고,
  //   바로 아래를 찍은 사진은 점 둘레 네모 + 대각선. 크기는 화면 기준 고정 (D px) — 실제 찍힌 범위가 아님.
  function viewShape(x, y, yawDeg, pitchDeg) {
    const D = 24, HW = 0.55, HH = 0.41, f = (v) => v.toFixed(1);
    const az = (Number(yawDeg) || 0) * Math.PI / 180, dn = Math.min(90, Math.max(5, -(Number.isFinite(Number(pitchDeg)) ? Number(pitchDeg) : -90))) * Math.PI / 180;
    const fx = Math.sin(az), fy = -Math.cos(az), rx = Math.cos(az), ry = Math.sin(az);            // 화면: 오른쪽 = 동 · 아래 = 남
    const cf = Math.cos(dn), su = Math.sin(dn);                                                    // 앞 방향의 수평 성분 · 카메라 위 방향의 수평 성분
    const q = (a, b) => [x + D * (fx * (cf + b * su) + rx * a), y + D * (fy * (cf + b * su) + ry * a)];
    const c = [q(-HW, HH), q(HW, HH), q(HW, -HH), q(-HW, -HH)];
    let d = 'M' + c.map((p) => f(p[0]) + ' ' + f(p[1])).join('L') + 'Z';
    for (const p of c) d += 'M' + f(x) + ' ' + f(y) + 'L' + f(p[0]) + ' ' + f(p[1]);
    return '<path d="' + d + '" class="dView"/>';
  }
  function draw() {
    $('mLoadT').textContent = S.photos.length ? '사진 추가' : '사진 부르기';
    $('mp').classList.toggle('hasph', S.photos.length > 0);       // 사진 칸 꼴 (없음 = 가운데 큰 단추 · 있음 = 왼쪽 아래 작은 칸)
    if (!MAP.fitted) fit();
    tiles();
    const [w, h] = size(), x0 = MAP.cx - w / 2, y0 = MAP.cy - h / 2;
    const P = (la, lo) => { const p = wpx(la, lo, MAP.z); return [(p[0] - x0).toFixed(1), (p[1] - y0).toFixed(1)]; };
    let s = '';
    // 찍은 자리 ● + 촬영 방향 (작은 초록 카메라 뿔 · viewShape) (JACK 1126 · 1214)
    let off = '', ray = '', shot = '';
    for (const p of S.photos) {
      const [x, y] = P(p.lat, p.lon), nm = esc(p.name), on = S.sel.has(p.name);
      if (!on) { off += '<circle cx="' + x + '" cy="' + y + '" r="2.6" class="dOff"><title>' + nm + ' · 미선택</title></circle>'; continue; }
      ray += viewShape(+x, +y, p.yaw, p.pitch);
      shot += '<circle cx="' + x + '" cy="' + y + '" r="3.2" class="dShot a' + acc(p).c + '"><title>' + nm + ' · ' + acc(p).t + '</title></circle>';
    }
    s += off + ray + shot;
    { const p = PL.cur && S.photos.find((q) => q.name === PL.cur); if (p) { const [x, y] = P(p.lat, p.lon); s += viewShape(+x, +y, p.yaw, p.pitch) + '<circle cx="' + x + '" cy="' + y + '" r="9" class="dCur"/>'; } }   // 사진 목록에서 고른 사진
    const lg = $('mLegend'); if (lg) lg.classList.toggle('hide', !S.photos.length);
    if (lg) [1, 2, 3].forEach((c) => lg.querySelector('.lgA' + c).classList.toggle('hide', !S.photos.some((p) => acc(p).c === c)));
    if (S.range) {                                    // 작업 영역 (주황 점선) — 이 안을 보는 사진만 · 결과물도 이 안만
      const pts = S.range.map((q) => P(q[0], q[1]).join(',')).join(' ');
      s = '<polygon points="' + pts + '" fill="#ffb020" fill-opacity=".10" stroke="#ffb020" stroke-width="2" stroke-dasharray="6 4"/>' + s;
    }
    mapEl().querySelector('.ov').innerHTML = s;
  }
  // 예상 시간 · 켠 결과물 수 (카드를 켜고 끄면 바로)
  function est() {
    const n = S.sel.size;
    $('mSel').textContent = S.photos.length ? '고름 ' + n + ' / ' + S.photos.length + '장' + (S.range ? ' · 영역 안만' : '') : '';
    $$('#mp .roi').forEach((e) => { e.textContent = S.range ? '지정 영역' : '모든 사진'; });
    steps();
    if (S.job) return;                                                  // 만드는 중 = poll 이 단계 시간표 · 남은 시간을 그림 (예상 시간과 섞이지 않게)
    const outs = [...S.outs], F = speedF(), sec = baseSec() * F.f;
    const head = '결과물 ' + outs.length + '개' + (outs.length ? ' (' + outs.map((o) => OUT_NAME[o]).join(' · ') + ')' : '');
    const qn = '처리 수준 ' + QNAME[S.q] + (workers() > 1 ? ' · PC ' + workers() + '대' : '');
    if (!n) clock('예상 시간', '–', '사진을 넣으면 나옴 · ' + qn + '<br>' + esc(head), 'idle');
    else if (!outs.length) clock('예상 시간', '–', '사진 ' + n + '장 · ' + qn + '<br>받을 결과 카드 켜기', 'idle');
    else clock('예상 시간', fmtDur(sec), '사진 ' + n + '장 · ' + qn + ' · ' + esc(head) + '<br>지금 누르면 <b>' + hhmm(Date.now() + sec * 1000) + '</b> 쯤 끝' + (F.src ? ' · ' + F.src : ''));
  }
  function take(r) {
    if (!r) return;
    if (!r.ok) { toast(r.msg); return; }
    if (r.photos.length < 3) { toast('위치 있는 매핑 사진 부족 (' + r.photos.length + '장)'); return; }
    r.photos.forEach((p) => { p.dir = r.folder; p.file = p.name; });
    S.folder = r.folder; S.photos = r.photos; S.sel = new Set(r.photos.map((p) => p.name)); S.range = null;
    info(r.picked != null ? '고른 사진 ' : '', r.other_dir);
    if (!S.outTouched) $('mOut').value = r.out;
    $('mOut').title = $('mOut').value;
    if (!$('mTitle').value) $('mTitle').value = r.folder.split(/[\\/]/).filter(Boolean).pop();
    MAP.fitted = false; draw(); est(); plDraw();
  }
  // 일반 드론 사진 자동 인식 (JACK 1217) = 반 넘게 RTK 고정이 아님 (mapping.gps_mode 와 같은 잣대) → 매핑이 알아서 위치를 느슨하게 · 높이는 지형에 대략 맞춤
  const isGps = () => S.photos.length > 0 && 2 * S.photos.filter((p) => p.rtk === 50).length < S.photos.length;
  function gpsNote() { const on = isGps(); if (on && !S.gpsOn) toast('일반 드론 사진 → 일반 GPS 방식으로 자동 전환 · 매핑 뒤 GCP 보정 필요'); S.gpsOn = on; const t = $('mGps'); if (t) t.classList.toggle('hide', !on); }
  function info(head, other) {
    gpsNote();
    const rtk = S.photos.filter((p) => p.rtk === 50).length;
    $('mInfo').textContent = (head || '') + S.photos.length + '장 · ' + (isGps() ? '일반 GPS 드론' + (rtk ? ' (RTK 고정 ' + rtk + '장)' : '') : 'RTK 고정 ' + rtk + '장') + ' · ' + (dirGroups().length > 1 ? '폴더 ' + dirGroups().length + '곳' : dirName(S.folder)) + (other ? ' · 다른 폴더 ' + other + '장 뺌' : '');
    $('mInfo').title = '누르면 사진 목록 · ' + dirGroups().map((g) => g.dir + ' (' + g.list.length + '장)').join('\n');
  }
  // 사진 더 넣기 (JACK 1214 «처음 부르고 추가로 더 부를 수도» · 1217 다른 폴더도) : 여러 폴더면 만들 때 한 폴더로 모음 · 같은 이름이면 뒤에 _2
  function addMore(r) {
    if (!r) return;
    if (!r.ok) { toast(r.msg); return; }
    const k = normDir(r.folder), same = new Set(S.photos.filter((p) => normDir(dirOf(p)) === k).map((p) => (p.file || p.name).toLowerCase())), names = new Set(S.photos.map((p) => p.name.toLowerCase()));
    const add = r.photos.filter((p) => !same.has(p.name.toLowerCase()));
    if (!add.length) { toast(r.photos.length ? '이미 넣은 사진' : '위치 있는 매핑 사진 없음'); return; }
    add.forEach((p) => { p.dir = r.folder; p.file = p.name; const m = /^(.*?)(\.[^.]+)$/.exec(p.name) || [0, p.name, '']; for (let i = 2; names.has(p.name.toLowerCase()); i++) p.name = m[1] + '_' + i + m[2]; names.add(p.name.toLowerCase()); });
    const cm = (p) => [p.model, p.src, p.w, p.h].join('|'), c0 = cm(S.photos[0]), odd = add.filter((p) => cm(p) !== c0).length;   // 매핑 = 카메라 한 종류만 (많은 쪽)
    S.photos = S.photos.concat(add);
    for (const p of add) S.sel.add(p.name);
    info('', r.other_dir);
    toast('사진 ' + add.length + '장 추가' + (odd ? ' · 카메라가 다른 사진 ' + odd + '장 → 많은 쪽 카메라만 씀' : ''));
    MAP.fitted = false; draw(); est(); plDraw();
  }
  // 위치 정확도 (JACK 1217): 드론이 사진에 적은 추정 오차 (수평 · 높이 합침) → { c 단계 0 초록 · 1 노랑 · 2 주황 · 3 빨강, t 글, v 차례용 m }
  const ACC_OK = 0.03;
  const mTxt = (v) => (v < 1 ? (v * 100).toFixed(v < 0.1 ? 1 : 0) + ' cm' : v.toFixed(1) + ' m');
  function acc(p) {
    const v = Array.isArray(p.std) ? Math.hypot(p.std[0], p.std[1]) : NaN, has = Number.isFinite(v), fl = p.rtk | 0;
    if (fl === 50) return { c: has && v > ACC_OK ? 1 : 0, t: has ? mTxt(v) : 'RTK', v: has ? v : 0.02, s: 'RTK 고정' };
    if (fl > 0) return { c: 2, t: has ? mTxt(v) : 'RTK 고정 안 됨', v: 10 + (has ? v : 5), s: 'RTK 고정 안 됨' };
    return { c: 3, t: 'RTK 없음', v: 100, s: 'RTK 없음 (일반 GPS · 몇 m 오차 가능)' };
  }
  // ---- 사진 목록 (JACK 1217): 부른 폴더마다 묶음 · 사진 누르면 정보 + 미리보기 + 지도에서 깜박 · 빼기 = 목록에서만 (파일은 그대로)
  const PL = { on: false, bad: false, cur: '', got: new Map(), fold: new Set() };
  const dirOf = (p) => p.dir || S.folder, fullOf = (p) => dirOf(p).replace(/[\\/]+$/, '') + '\\' + (p.file || p.name);
  const normDir = (d) => String(d || '').replace(/[\\/]+$/, '').replace(/\//g, '\\').toLowerCase();
  const dirName = (d) => String(d || '').split(/[\\/]/).filter(Boolean).pop() || d;
  function dirGroups() { const m = new Map(); for (const p of S.photos) { const d = dirOf(p), k = normDir(d); if (!m.has(k)) m.set(k, { dir: d, list: [] }); m.get(k).list.push(p); } const L = [...m.values()]; if (PL.bad) { const w = (g) => acc(g.list[0]).v; L.forEach((g) => g.list.sort((a, b) => acc(b).v - acc(a).v)); L.sort((a, b) => w(b) - w(a)); } return L; }   // 나쁜 것부터 = 폴더 안 · 폴더끼리
  function plShow(on) { PL.on = !!on && S.photos.length > 0; $('mList').classList.toggle('hide', !PL.on); $('mListBtn').classList.toggle('on', PL.on); if (PL.on) plDraw(); else if (PL.cur) { PL.cur = ''; draw(); } }
  function plDraw() {
    if (!PL.on) return;
    if (!S.photos.length) { plShow(false); return; }
    const gs = dirGroups(), lock = !!S.job, X = '<svg viewBox="0 0 24 24"><path d="M6 6l12 12M18 6 6 18" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round"/></svg>';
    if (PL.cur && !S.photos.some((p) => p.name === PL.cur)) PL.cur = '';
    $('mListN').textContent = S.photos.length + '장' + (gs.length > 1 ? ' · 폴더 ' + gs.length + '곳' : '');
    $('mListAll').disabled = lock;
    { const n = S.photos.filter((p) => acc(p).c > 0).length; $('mListBad').textContent = '나쁜 것부터' + (n ? ' · ' + n + '장' : ''); $('mListBad').classList.toggle('has', n > 0); }
    const top = $('mListRows').scrollTop;
    $('mListRows').innerHTML = gs.map((g, i) => {
      const f = PL.fold.has(normDir(g.dir));
      return '<div class="plg" data-g="' + i + '"><button class="plgn" title="' + esc(g.dir) + '"><i class="' + (f ? 'cl' : '') + '"></i><b>' + esc(dirName(g.dir)) + '</b><span>' + g.list.length + '장</span></button>'
        + '<button class="plx" data-dir="' + i + '" title="이 폴더 사진 모두 빼기 (파일은 그대로)" aria-label="폴더 빼기"' + (lock ? ' disabled' : '') + '>폴더 빼기</button></div>'
        + (f ? '' : g.list.map((p) => '<div class="plr' + (p.name === PL.cur ? ' cur' : '') + (S.sel.has(p.name) ? '' : ' off') + '" data-n="' + esc(p.name) + '"><span class="pn">' + esc(p.name) + '</span><span class="pr a' + acc(p).c + '">' + acc(p).t + '</span>'
          + '<button class="plx1" title="목록에서 빼기 (파일은 그대로)" aria-label="빼기"' + (lock ? ' disabled' : '') + '>' + X + '</button></div>').join(''));
    }).join('');
    $('mListRows').scrollTop = top;
    PL.gs = gs;
    plInfo();
  }
  async function plInfo() {
    const p = S.photos.find((q) => q.name === PL.cur), box = $('mListInfo');
    if (!p) { box.innerHTML = '<div class="pli0">사진 정보</div>'; return; }
    const full = fullOf(p), f1 = (v, d) => (Number.isFinite(v) ? Number(v).toFixed(d) : '–'), got = PL.got.get(full) || null;
    const row = (k, v) => '<div class="plk"><span>' + k + '</span><b>' + esc(v || '–') + '</b></div>';
    box.innerHTML = '<div class="plimg">' + (got && got.img ? '<img alt="" src="' + got.img + '">' : '<span>' + (got ? '미리보기 없음' : '불러오는 중') + '</span>') + '</div><div class="plt" title="' + esc(full) + '">' + esc(p.name) + '</div>'
      + row('찍은 시각', got && got.time ? got.time.replace(/^(\d+):(\d+):(\d+)/, '$1.$2.$3') : '') + row('위치 방식', acc(p).s) + (Array.isArray(p.std) ? row('정확도 (추정)', '수평 ' + mTxt(p.std[0]) + ' · 높이 ' + mTxt(p.std[1])) : '')
      + row('위도 · 경도', f1(p.lat, 6) + ' · ' + f1(p.lon, 6)) + row('이륙 기준 높이', f1(p.rel, 1) + ' m') + row('고도 (파일 값)', f1(p.alt, 1) + ' m')
      + row('카메라 방향', f1(p.yaw, 0) + '° · 아래로 ' + f1(-(p.pitch == null ? -90 : p.pitch), 0) + '°') + row('카메라', [p.model, p.src].filter(Boolean).join(' · ')) + row('크기', (p.w ? p.w + ' × ' + p.h : '') + (got && got.mb ? ' · ' + got.mb + ' MB' : ''))
      + row('노출', got ? [got.shutter && got.shutter + '초', got.f && 'f/' + got.f, got.iso && 'ISO ' + got.iso].filter(Boolean).join(' · ') : '') + row('매핑에 씀', S.sel.has(p.name) ? '고름' : '미선택 (작업 영역 밖)') + row('폴더', dirOf(p));
    if (!got) { const r = await call('map_photo_info', full); PL.got.set(full, r && r.ok ? r : { bad: true }); if (PL.got.size > 60) PL.got.delete(PL.got.keys().next().value); if (PL.cur === p.name && PL.on) plInfo(); }
  }
  function plPick(name) {
    PL.cur = name;
    const p = S.photos.find((q) => q.name === name);
    if (p) { const [w, h] = size(), q = wpx(p.lat, p.lon, MAP.z), x = q[0] - MAP.cx + w / 2, y = q[1] - MAP.cy + h / 2, L = Math.min(w * 0.6, 720); if (x < L || x > w - 30 || y < 60 || y > h - 80) { MAP.cx = q[0] - L / 2; MAP.cy = q[1]; MAP.fitted = true; } }   // 목록에 안 가리게 오른쪽 가운데로
    draw(); $$('#mListRows .plr').forEach((e) => e.classList.toggle('cur', e.dataset.n === name)); plInfo();
  }
  function plDrop(names, what) {                                         // 목록에서 빼기 → 알림 [되돌리기]
    if (S.job || !names.length) return;
    const kill = new Set(names), was = { photos: S.photos, sel: new Set(S.sel), folder: S.folder, range: S.range, out: $('mOut').value, title: $('mTitle').value };
    let next = -1; if (kill.has(PL.cur)) { const i = S.photos.findIndex((p) => p.name === PL.cur); next = S.photos.slice(i + 1).concat(S.photos.slice(0, i).reverse()).findIndex((p) => !kill.has(p.name)); next = next < 0 ? '' : S.photos.slice(i + 1).concat(S.photos.slice(0, i).reverse())[next].name; }
    S.photos = S.photos.filter((p) => !kill.has(p.name)); kill.forEach((n) => S.sel.delete(n));
    if (next !== -1) PL.cur = next;
    if (!S.photos.length) { gpsNote(); S.folder = ''; S.range = null; $('mInfo').textContent = ''; $('mp').classList.remove('phx'); if (!S.outTouched) $('mOut').value = ''; MAP.fitted = false; }
    else if (!S.photos.some((p) => normDir(dirOf(p)) === normDir(S.folder))) S.folder = dirOf(S.photos[0]);
    if (S.photos.length) info(''); draw(); est(); plDraw(); if (!S.photos.length) plShow(false);
    undoBar(what + ' 뺌 · 파일은 그대로', () => { if (S.job) return; S.photos = was.photos; S.sel = was.sel; S.folder = was.folder; S.range = was.range; $('mOut').value = was.out; info(''); draw(); est(); plDraw(); });
  }
  function undoBar(text, back) {
    const b = $('mUndo'); b.innerHTML = '<span></span><button>되돌리기</button>'; b.firstChild.textContent = text; b.classList.remove('hide');
    b.lastChild.addEventListener('click', () => { b.classList.add('hide'); back(); }); clearTimeout(b._t); b._t = setTimeout(() => b.classList.add('hide'), 8000);
  }
  function plInit() {
    $('mListBtn').addEventListener('click', () => plShow(!PL.on)); $('mInfo').addEventListener('click', () => { if (S.photos.length) plShow(!PL.on); });
    $('mListX').addEventListener('click', () => plShow(false));
    $('mListBad').addEventListener('click', () => { PL.bad = !PL.bad; $('mListBad').classList.toggle('on', PL.bad); $('mListRows').scrollTop = 0; plDraw(); });
    $('mListAll').addEventListener('click', () => plDrop(S.photos.map((p) => p.name), '사진 ' + S.photos.length + '장 모두'));
    $('mListRows').addEventListener('click', (e) => {
      const r = e.target.closest('.plr'), d = e.target.closest('[data-dir]'), g = e.target.closest('.plgn');
      if (d) { const q = PL.gs[+d.dataset.dir]; plDrop(q.list.map((p) => p.name), '«' + dirName(q.dir) + '» ' + q.list.length + '장'); return; }
      if (g) { const k = normDir(PL.gs[+g.parentNode.dataset.g].dir); if (PL.fold.has(k)) PL.fold.delete(k); else PL.fold.add(k); plDraw(); return; }
      if (!r) return;
      if (e.target.closest('.plx1')) plDrop([r.dataset.n], r.dataset.n); else plPick(r.dataset.n);
    });
    document.addEventListener('keydown', (e) => {
      if (!PL.on || $('mp').classList.contains('hide') || /^(INPUT|SELECT|TEXTAREA)$/.test((e.target && e.target.tagName) || '')) return;
      if (e.key === 'Escape') { plShow(false); return; }
      if (!PL.cur) return;
      if (e.key === 'Delete') { e.preventDefault(); plDrop([PL.cur], PL.cur); }
      if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); const L = [].concat(...dirGroups().map((g) => g.list)), i = L.findIndex((p) => p.name === PL.cur), n = L[Math.max(0, Math.min(L.length - 1, i + (e.key === 'ArrowDown' ? 1 : -1)))]; plPick(n.name); const el = document.querySelector('#mListRows .plr.cur'); if (el) el.scrollIntoView({ block: 'nearest' }); }
    });
  }
  // 사진 부르기 → [폴더] [파일] 고르기 (JACK 1214) · 사진이 이미 있으면 더하기 (다른 폴더도) · 없으면 새로
  const loadMenu = (on) => { const m = $('mLoadMenu'); m.classList.toggle('hide', !on); $('mLoad').classList.toggle('on', on); $('mLoad').setAttribute('aria-expanded', on ? 'true' : 'false'); };
  const load = async (api) => { loadMenu(false); const r = await call(api); if (S.photos.length) addMore(r); else take(r); };
  const pick = async () => take(await call('pick_mapping_folder'));
  const pickFiles = async () => take(await call('pick_mapping_files'));
  // 지도: 끌기 = 옮기기 · 휠 = 확대 · «작업 영역 지정» 켜면 끌기 = 네모 (바라보는 곳이 안에 든 사진을 고름 · Shift = 더하기)
  function mapInit() {
    const el = mapEl(); let dn = null;
    // 휠 단추(가운데) · 오른쪽 단추 끌기 = 늘 지도 옮기기 — «작업 영역 지정» 이 켜져 있어도 네모는 왼쪽 단추만 (JACK 1214)
    el.addEventListener('pointerdown', (e) => { if (e.button === 1) e.preventDefault();
      dn = { x: e.clientX, y: e.clientY, cx: MAP.cx, cy: MAP.cy, area: S.area && e.button === 0, add: e.shiftKey }; el.setPointerCapture(e.pointerId); });
    el.addEventListener('mousedown', (e) => { if (e.button === 1) e.preventDefault(); });   // 휠 단추의 자동 스크롤 표시 막기
    el.addEventListener('auxclick', (e) => e.preventDefault());
    el.addEventListener('pointermove', (e) => {
      if (!dn) return; const dx = e.clientX - dn.x, dy = e.clientY - dn.y, r = el.getBoundingClientRect();
      if (dn.area) { const b = $('mBox'); b.classList.remove('hide'); b.style.left = (Math.min(e.clientX, dn.x) - r.left) + 'px'; b.style.top = (Math.min(e.clientY, dn.y) - r.top) + 'px'; b.style.width = Math.abs(dx) + 'px'; b.style.height = Math.abs(dy) + 'px'; return; }
      MAP.cx = dn.cx - dx; MAP.cy = dn.cy - dy; if (S.photos.length) MAP.fitted = true; draw();
    });
    el.addEventListener('pointerup', (e) => {
      if (dn && dn.area) {
        $('mBox').classList.add('hide');
        const r = el.getBoundingClientRect(), [w, h] = size(), x0 = MAP.cx - w / 2, y0 = MAP.cy - h / 2;
        const ax = Math.min(e.clientX, dn.x) - r.left, bx = Math.max(e.clientX, dn.x) - r.left, ay = Math.min(e.clientY, dn.y) - r.top, by = Math.max(e.clientY, dn.y) - r.top;
        if (bx - ax > 4 && by - ay > 4) {
          if (!dn.add) S.sel.clear();
          for (const p of S.photos) { const q = wpx(p.look_lat, p.look_lon, MAP.z), x = q[0] - x0, y = q[1] - y0; if (x >= ax && x <= bx && y >= ay && y <= by) S.sel.add(p.name); }
          // 작업 영역을 남김 (위경도 네 구석 · Shift = 앞 영역과 합친 네모) → 지도에 보이고 · 만들기 때 결과물도 이 안만 (JACK 1126 «범위가 안 나와»)
          const ll = (sx, sy) => { const s2 = 256 * Math.pow(2, MAP.z), gx = x0 + sx, gy = y0 + sy;
            return [Math.atan(Math.sinh(Math.PI * (1 - 2 * gy / s2))) * 180 / Math.PI, gx / s2 * 360 - 180]; };
          let la0 = ll(ax, by)[0], la1 = ll(ax, ay)[0], lo0 = ll(ax, ay)[1], lo1 = ll(bx, ay)[1];
          if (dn.add && !S.range) {
            // Shift = 넓히기인데 앞 영역이 없음(= 모든 사진) → 영역 없음 그대로 (작은 네모로 줄어들지 않게 · 1126 검토)
          } else {
            if (dn.add) { la0 = Math.min(la0, ...S.range.map((q) => q[0])); la1 = Math.max(la1, ...S.range.map((q) => q[0])); lo0 = Math.min(lo0, ...S.range.map((q) => q[1])); lo1 = Math.max(lo1, ...S.range.map((q) => q[1])); }
            S.range = [[la1, lo0], [la1, lo1], [la0, lo1], [la0, lo0]];
          }
          draw(); est();
        }
      }
      dn = null;
    });
    el.addEventListener('wheel', (e) => {
      e.preventDefault(); const nz = Math.max(6, Math.min(ZOOM_MAX, MAP.z + (e.deltaY < 0 ? 1 : -1))); if (nz === MAP.z) return;
      const r = el.getBoundingClientRect(), mx = e.clientX - r.left, my = e.clientY - r.top, [w, h] = size(), f = Math.pow(2, nz - MAP.z);
      const wx = (MAP.cx - w / 2 + mx) * f, wy = (MAP.cy - h / 2 + my) * f; MAP.z = nz; MAP.cx = wx - mx + w / 2; MAP.cy = wy - my + h / 2; if (S.photos.length) MAP.fitted = true; draw();
    }, { passive: false });
    window.addEventListener('resize', () => { if (!$('mp').classList.contains('hide')) draw(); });
  }
  function areaMode(on) { S.area = on; $('mArea').classList.toggle('on', on); mapEl().classList.toggle('area', on); if (!on) $('mBox').classList.add('hide'); }

  // ------------------------------------------------------------ 만들기 · 단계 시간표
  // 단계 = 엔진 진행 글 (mapping.STAGE_LABEL · @진행) 의 앞머리로 맞춤 · 결과물마다 안 하는 단계는 뺌
  const RUN_ST = [
    { k: 'align', name: '사진 맞추기', m: ['특징점', '맞추기', '카메라 풀기', '왜곡 펴기'] },
    { k: 'cloud', name: '3D 모양 계산', m: ['모양 계산', '측량', '점구름'] },   // «측량 점구름 · 함께 처리» 도
    { k: 'mesh', name: '면 만들기', m: ['3D 면'], need: 'mesh' },
    { k: 'tex', name: '질감 입히기', m: ['질감'], need: 'mesh' },
    { k: 'out', name: '정사 · 지형', m: ['결과물'] },
    { k: 'gs', name: '실사 3D', m: ['가우시안', '엔진 내려받기', '엔진 풀기'], need: 'gs' },
    { k: 'end', name: '끝', m: ['끝'] },
  ];
  function runStart() {
    const outs = S.outs, pts = ['ortho', 'dsm', 'dtm', 'las', 'contour'].some((o) => outs.has(o));
    const plan = RUN_ST.filter((s) => !s.need || outs.has(s.need)).map((s) => Object.assign({}, s, { name: s.k === 'out' && !pts ? '결과물 정리' : s.name }));
    S.run = { plan, idx: 0, ts: [Date.now()], te: [], sub: '준비' };
    $('mRunSum').textContent = '사진 ' + S.sel.size + '장 · 처리 수준 ' + QNAME[S.q] + ' · ' + [...outs].map((o) => OUT_NAME[o]).join(' · ');
    $('mLeft').textContent = '재는 중'; $('mEta').textContent = '–'; $('mGone').textContent = '–';
    timeline();
  }
  function stageOf(label) {
    const L = String(label || '').trim();
    if (!L || !S.run) return -1;
    return S.run.plan.findIndex((s) => s.m.some((m) => L === m || L.indexOf(m) === 0));
  }
  function timeline() {
    const R = S.run; if (!R) return;
    const now = Date.now();
    $('mTime').innerHTML = R.plan.map((s, i) => {
      const cls = i < R.idx || (s.k === 'end' && i === R.idx) ? 'done' : i === R.idx ? 'cur' : '';
      let em = '';
      if (i < R.idx) em = R.ts[i] && R.te[i] ? fmtShort((R.te[i] - R.ts[i]) / 1000) : '바로 끝';   // 지난번 것 다시 씀 · 아주 짧은 단계
      else if (i === R.idx && s.k !== 'end') em = esc(R.sub || '준비') + ' · ' + fmtShort((now - (R.ts[i] || now)) / 1000) + '째';
      return '<li class="ts ' + cls + '" data-k="' + s.k + '"><i class="tn"></i><b>' + s.name + '</b><em>' + em + '</em></li>';
    }).join('');
  }
  function needName() {
    const host = document.querySelector('#mp .mmap') || $('mMap');
    let n = $('mNeedName');
    if (!n) {
      n = document.createElement('div'); n.id = 'mNeedName';
      n.style.cssText = 'position:absolute;left:50%;bottom:22px;transform:translateX(-50%);z-index:30;padding:11px 20px;border-radius:10px;background:#0b0b0bf0;border:1px solid #22d3ee;color:#e8f9fc;font-size:15px;font-weight:600;pointer-events:none;opacity:0;transition:opacity .25s;white-space:nowrap';
      n.textContent = '프로젝트 이름을 입력하세요.';
      if (getComputedStyle(host).position === 'static') host.style.position = 'relative';
      host.appendChild(n);
    }
    n.style.opacity = '1'; clearTimeout(n._t); n._t = setTimeout(() => { n.style.opacity = '0'; }, 3500);
    const t = $('mTitle'); t.focus(); t.style.outline = '2px solid #22d3ee'; setTimeout(() => { t.style.outline = ''; }, 3500);
  }
  async function build() {
    popClose();
    // 프로젝트 이름 = 꼭 (JACK 1215 «매핑 시 꼭 프로젝트 이름을 넣게 · 없으면 뷰 창 가운데 아래에 알림»): 지도 칸 가운데 아래에 알림 + 이름 칸에 커서
    if (!$('mTitle').value.trim()) { needName(); return; }
    if (S.sel.size < 3) { toast('사진 3장 이상 고르기'); stepGo(S.photos.length ? 'area' : 'photo'); return; }
    if (S.outs.has('gs') && !gsOk()) { toast('실사 3D 사용 불가 · ' + gsWhy()); return; }
    if (!S.outs.size) { toast('받을 결과 카드 켜기'); stepGo('outs'); return; }
    const v = S.v;
    $('mBuild').disabled = true;                                        // 시작 요청 기다리는 동안 두 번 누르기 막음
    const r = await call('start_mapping', { folder: S.folder, out: $('mOut').value, names: [...S.sel], sources: dirGroups().length > 1 || S.photos.some((p) => p.file && p.file !== p.name) ? S.photos.filter((p) => S.sel.has(p.name)).map((p) => ({ path: fullOf(p), name: p.name })) : null, quality: S.q, title: $('mTitle').value, crs: $('mCrs').value,
      outputs: [...S.outs], contour: clamp('ct', $('mCt').value), range: S.range,
      feat: v.feat, ortho_res: v.orthoRes, ortho_fill: v.orthoFill, mesh_ratio: v.meshRatio, mesh_formats: v.meshFmt, gs_quality: v.gsQ, gs_dom: v.gsDom,
      las_density: v.lasDensity, las_classify: v.lasClassify, dem_cell: v.demCell, contour_base: 0 /* 기준 높이 칸 뺌 (JACK 1214) → 늘 0 · 옛 저장값 안 씀 */, contour_label: v.ctLabel,
      contour_clean: v.ctClean, tin_step: v.tinStep / 100, keep_work: v.keepWork !== false, gentle: v.gentle !== false,
      est_sec: workers() > 1 ? 0 : Math.round(baseSec()) });               // 기준 PC 예상 초 → 끝나면 실제 시간과 견줘 이 PC 배수를 배움 (함께 처리 = 안 배움)
    if (!r || !r.ok) { $('mBuild').disabled = false; if (r) toast(r.msg); return; }
    S.job = r.job; $('mBuild').disabled = true; $('mStop').disabled = false; $('mBar').style.width = '0%'; $('mStatus').textContent = '';
    runStart(); logShow(false); lockUi(true); poll();                     // 실행 기록은 접어 둠 (단계 시간표가 먼저 · JACK 1127)
  }
  async function poll() {
    if (!S.job) return;
    const j0 = await call('job', S.job);
    if (!j0 && (S.miss = (S.miss || 0) + 1) < 5) { setTimeout(poll, 1500); return; }   // 한두 번 못 읽어도 작업은 뒤에서 도는 중 (1127 검토)
    S.miss = 0;
    const j = j0 || { state: 'fail', line: '작업 상태를 못 읽음' };
    $('mBar').style.width = (j.pct || 0) + '%';
    $('jobPillText').textContent = Math.round(j.pct || 0) + '% · ' + (j.pill || j.line || '매핑 중').slice(0, 40);
    if (j.state === 'run') {                                             // 만드는 중 = 단계 시간표 · 남은 시간 · 끝 예상 · 지난 시간
      const R = S.run, i = stageOf(j.label), now = Date.now();
      if (R && i > R.idx) { R.te[R.idx] = now; for (let k = R.idx + 1; k < i; k++) R.ts[k] = R.te[k] = 0; R.ts[i] = now; R.idx = i; }   // 뒤로 안 감 · 건너뛴 단계 = 바로 끝
      if (R && j.label) R.sub = j.label;
      timeline();
      const left = j.left == null ? -1 : j.left;
      $('mLeft').textContent = left < 0 ? '재는 중' : left < 60 ? '1분 안' : fmtDur(left);
      $('mEta').textContent = j.eta || '–';
      $('mGone').textContent = (j.elapsed || 0) < 60 ? Math.max(0, j.elapsed || 0) + '초' : fmtDur(j.elapsed || 0);
      clock('만드는 중', '', '지금 <b>' + esc(j.label || '준비') + '</b>' + (j.eta ? ' · <b>' + esc(j.eta) + '</b> 쯤 끝' : '') + '<br>창을 닫아도 계속 진행', 'run');   // «알약» 낱말 뺌 (JACK 1214 · 백신 프로그램 이름과 헷갈림)
      $('mStatus').textContent = '';
    } else $('mStatus').textContent = (j.line || '') + (j.state === 'fail' && j.trace ? ' · 기록 파일 보기 ▸' : '');
    $('mStatus').title = $('mStatus').textContent;
    if (j.state === 'fail') {                                            // 실패 = 실행 기록을 펴고 · 상태 글을 누르면 전 과정 기록 파일 (JACK 1209)
      logShow(true);
      const jid = S.job; $('mStatus').style.cursor = j.trace ? 'pointer' : ''; $('mStatus').onclick = j.trace ? () => call('show_trace', jid) : null;
    } else { $('mStatus').style.cursor = ''; $('mStatus').onclick = null; }
    const lg = $('mLog'); lg.textContent = (j.log || []).join('\n'); lg.scrollTop = lg.scrollHeight;
    if (j.state === 'run') { setTimeout(poll, 1000); return; }
    if (j.state === 'done' && S.run) { const R = S.run, now = Date.now(); R.te[R.idx] = now; R.idx = R.plan.length - 1; R.ts[R.idx] = now; timeline(); }
    $('mBuild').disabled = false; $('mStop').disabled = true; $('jobPill').classList.add('hide');
    const out = j.out; S.job = null; lockUi(false); est();
    if (j.state === 'done') sysinfo();                                   // 이번 실행으로 배운 예상 시간 배수를 다시 읽음 (JACK 1214)
    if (j.state === 'done') { $('mStatus').textContent = '끝 · 여는 중…'; const q = await call('open_project', out); if (q && !q.ok) toast(q.msg); }
  }
  // 만드는 중 = 사진 · 작업 영역 · 설정 잠금 (JACK 1126 «시작 누르고 나서도 범위가 그려져» · 바꿔도 이미 도는 처리엔 안 들어감)
  const LOCK_IDS = ['mLoad', 'mAll', 'mArea', 'mNone', 'mPick', 'mPickFiles', 'mOutB', 'mOut', 'mTpl', 'mTplSave', 'mTitle', 'mRen', 'mQBtn', 'mSetBtn', 'mClu'];
  function lockUi(on) {
    $('mp').classList.toggle('running', on);
    if (on) { popClose(); if (S.area) areaMode(false); }
    plDraw();
    LOCK_IDS.forEach((id) => { const e = $(id); if (e) e.disabled = on; });
    $$('#mp [data-lock] select, #mp [data-lock] input, #mp [data-lock] button').forEach((e) => { if (!LOCK_IDS.includes(e.id)) e.disabled = on; });
    if (!on) paint();                                                    // 끈 카드 옵션은 다시 잠긴 채로
    else steps();
  }
  // i 표시 = 누르면 설명 칸 (JACK 1126 «i 를 눌러도 아무것도 안 나와» · 전에는 마우스를 올려 두어야만 떴음)
  function tipInit() {
    const pop = document.createElement('div'); pop.className = 'qpop hide'; document.body.appendChild(pop);
    let cur = null;
    const hide = () => { pop.classList.add('hide'); cur = null; };
    $$('#mp .qi').forEach((q) => { q.dataset.tip = q.title; q.removeAttribute('title'); });
    document.addEventListener('click', (e) => {
      const q = e.target.closest && e.target.closest('#mp .qi');
      if (!q) { if (!pop.contains(e.target)) hide(); return; }
      e.preventDefault(); e.stopPropagation();
      if (cur === q) { hide(); return; }
      cur = q; pop.textContent = q.dataset.tip || ''; pop.classList.remove('hide');
      const r = q.getBoundingClientRect(), w = pop.offsetWidth, h = pop.offsetHeight;
      pop.style.left = Math.max(8, Math.min(window.innerWidth - w - 8, r.left + r.width / 2 - w / 2)) + 'px';
      pop.style.top = (r.bottom + 6 + h > window.innerHeight ? r.top - h - 6 : r.bottom + 6) + 'px';
    }, true);
    document.addEventListener('keydown', (e) => { if (e.key === 'Escape') hide(); });
    $('mCards').addEventListener('scroll', hide);
    window.addEventListener('resize', hide);
  }
  // ------------------------------------------------------------ 실행 기록 · 카드 줄 접기 · 장치 성능
  function logShow(on) { $('mLogBox').classList.toggle('hide', !on); ['mLogBtn', 'mHdrLog', 'mRunLog'].forEach((id) => $(id).classList.toggle('on', on)); }
  // 실행 기록 칸 높이 = 위 가장자리 끌기 · 기억 · 두 번 누르면 처음 높이 (JACK 1126 «오른쪽 칸처럼 조절»)
  function logGripInit() {
    const box = $('mLogBox'), g = document.createElement('div'), KEY = 'rv_ui:logH';
    g.className = 'logGrip'; g.title = '끌어서 높이 바꾸기 · 두 번 누르면 처음 높이'; box.prepend(g);
    const maxH = () => Math.max(120, box.parentElement.getBoundingClientRect().height - 60);
    const apply = (h) => { box.style.height = Math.round(Math.max(90, Math.min(h, maxH()))) + 'px'; };
    let saved = 0; try { saved = Number(localStorage.getItem(KEY)) || 0; } catch (e) { /* 저장소 없음 */ }
    if (saved > 0) apply(saved);
    let dn = null;
    g.addEventListener('pointerdown', (e) => { if (e.button !== 0) return; dn = { y: e.clientY, h: box.getBoundingClientRect().height }; g.setPointerCapture(e.pointerId); g.classList.add('on'); e.preventDefault(); });
    g.addEventListener('pointermove', (e) => { if (dn) apply(dn.h + (dn.y - e.clientY)); });
    const up = () => { if (!dn) return; dn = null; g.classList.remove('on'); try { localStorage.setItem(KEY, String(Math.round(box.getBoundingClientRect().height))); } catch (e) { /* 저장 못 해도 됨 */ } };
    g.addEventListener('pointerup', up); g.addEventListener('pointercancel', up);
    g.addEventListener('dblclick', () => { box.style.height = ''; try { localStorage.removeItem(KEY); } catch (e) { /* 없어도 됨 */ } });
  }
  const logToggle = () => logShow($('mLogBox').classList.contains('hide'));
  // 카드 줄 접기 = 지도를 크게 (작업 영역 그릴 때) · 머리줄만 남음 (켠 결과 요약)
  function cardsToggle() {
    const c = !$('mp').classList.contains('cardsMin');
    popClose();
    $('mp').classList.toggle('cardsMin', c); $('mHdrSet').classList.toggle('on', c); S.fold.__cards = c; paint(); saveUi();
    window.dispatchEvent(new Event('resize'));
  }
  async function sysinfo() {
    const d = await call('sysinfo');
    if (!d) return;
    S.sys = d;
    const good = d.engines && d.gpu_nvidia;
    $('mDevDot').className = 'dot ' + (good ? 'ok' : 'warn');
    $('mDevName').textContent = d.gpu_nvidia ? String(d.gpu || 'NVIDIA').replace(/^NVIDIA\s+(GeForce\s+)?/i, '') : 'CPU 처리 (저속)';
    $('mDev').title = '장치 성능 · ' + (good ? '준비됨' : (!d.gpu_nvidia ? 'NVIDIA 그래픽카드 없음 → CPU 처리 (저속)' : '엔진 = 처음 만들 때 내려받음'));
    if (S.outs.has('gs') && !gsOk()) S.outs.delete('gs');       // 이 PC 에서 못 하는 결과물은 꺼 둠
    paint(); est();                                           // 예상 시간 = 이 PC 배수로 다시 (JACK 1214)
  }
  function devPop() {
    const p = $('mDevPop');
    if (!p.classList.contains('hide')) { p.classList.add('hide'); $('mDev').classList.remove('on'); return; }
    const d = S.sys;
    const L = !d ? ['장치 확인 중'] : [
      '<b>CPU</b>' + esc(d.cpu || '?') + ' · ' + d.cores + '코어',
      '<b>메모리</b>' + d.ram_gb + ' GB' + (d.ram_free_gb != null ? ' (남은 ' + d.ram_free_gb + ' GB)' : ''),
      '<b>그래픽카드</b>' + (d.gpu_nvidia ? esc(d.gpu) + ' · ' + d.vram_gb + ' GB' : 'NVIDIA 없음 → CPU 처리 (저속)'),
      '<b>엔진</b>' + (d.engines ? 'COLMAP · OpenMVS 준비됨' : '처음 만들 때 내려받음'),
      '<b>가우시안</b>' + (d.gs_ok ? '사용 가능' : '사용 불가') + (d.gs_why ? ' · ' + esc(d.gs_why) : ''),
      '<b>예상 시간</b>기준 PC 의 ' + speedF().f.toFixed(2) + '배' + (speedF().src ? ' · ' + speedF().src : ''),
    ];
    p.innerHTML = L.join('<br>');
    p.classList.remove('hide'); $('mDev').classList.add('on');
  }
  // ------------------------------------------------------------ 저장한 설정 (기본 = 기본값 · 저장한 것 = 앱 설정 폴더)
  async function tplList(sel) {
    const L = (await call('templates_list')) || [];
    const s = $('mTpl'); s.textContent = '';
    s.add(new Option('기본', ''));
    for (const n of L) s.add(new Option(n, n));
    s.value = sel && L.includes(sel) ? sel : '';
  }
  async function tplPick() {
    const n = $('mTpl').value;
    if (!n) { apply(DEF); saveUi(); toast('기본 설정'); return; }
    const r = await call('template_load', n);
    if (!r || !r.ok) { toast(r ? r.msg : '저장한 설정 못 읽음'); return; }
    apply(r.values); saveUi(); toast('저장한 설정 «' + n + '»');
  }
  async function tplSave() {
    const n = $('mTplName').value.trim();
    if (!n) { toast('설정 이름 넣기'); $('mTplName').focus(); return; }
    const r = await call('template_save', n, values());
    if (!r || !r.ok) { if (r) toast(r.msg); return; }
    await tplList(r.name);
    $('mTplRow').classList.add('hide'); $('mTplSave').classList.remove('hide');
    toast('설정 저장 · ' + r.name);
  }

  function open() { $('mp').classList.remove('hide', 'phx'); $('jobPill').classList.add('hide'); draw(); est(); }   // 사진은 «사진 폴더 열기 · 사진 파일 고르기» 로 (열 때 저절로 창 띄우지 않음 · JACK 1126)
  function close() { popClose(); tipsShow(false); $('mp').classList.add('hide'); if (S.job) $('jobPill').classList.remove('hide'); }
  function init(info) {
    S.info = info || {}; MAP.key = S.info.vworld || '';
    $('mBack').addEventListener('click', close);
    $('mPick').addEventListener('click', pick);
    $('mPickFiles').addEventListener('click', pickFiles);
    $('mLoad').addEventListener('click', (e) => { e.stopPropagation(); loadMenu($('mLoadMenu').classList.contains('hide')); });
    $('mLoadDir').addEventListener('click', () => load('pick_mapping_folder'));
    $('mLoadFiles').addEventListener('click', () => load('pick_mapping_files'));
    document.addEventListener('click', (e) => { if (!e.target.closest('#mLoadMenu')) loadMenu(false); });
    document.addEventListener('keydown', (e) => { if (e.key === 'Escape') loadMenu(false); });
    // 지도 종류 (위성지도 · 일반지도 · 고른 것 기억)
    const baseSet = (b) => { MAP.base = b === 'Base' ? 'Base' : 'Satellite'; $$('#mBase button').forEach((e) => e.classList.toggle('on', e.dataset.base === MAP.base)); };
    try { baseSet(localStorage.getItem(BASEK)); } catch (e) { baseSet('Satellite'); }
    $$('#mBase button').forEach((e) => e.addEventListener('click', () => { baseSet(e.dataset.base); try { localStorage.setItem(BASEK, MAP.base); } catch (e2) { /* 저장소 없음 */ } tiles(); }));
    $('mPhX').addEventListener('click', () => $('mp').classList.add('phx'));
    tipInit(); logGripInit(); popInit(); plInit();
    $('mBuild').addEventListener('click', build);
    $('mStop').addEventListener('click', async () => { if (S.job) await call('stop_job', S.job); });
    $('mAll').addEventListener('click', () => { areaMode(false); S.sel = new Set(S.photos.map((p) => p.name)); S.range = null; draw(); est(); });   // 모든 사진 = 작업 영역 지정도 풀림 (JACK 1214)
    $('mNone').addEventListener('click', () => { S.sel.clear(); S.range = null; draw(); est(); });
    $('mArea').title = '지도에서 끌어 네모 → 그 안을 찍은 사진만 쓰고 결과물도 그 안만 · Shift = 넓히기';
    $('mArea').addEventListener('click', () => { areaMode(!S.area); if (S.area) toast('지도에서 끌어 네모 → 그 안만 만듦 · Shift = 넓히기'); });
    $$('#mp [data-act=area]').forEach((b) => b.addEventListener('click', () => { popClose(); if (!S.photos.length) { toast('사진 첨부 누락'); stepGo('photo'); return; } if (!S.area) $('mArea').click(); }));   // 세부 옵션 «작업 영역 ›» = 작업 영역 지정
    $('mOutB').addEventListener('click', async () => { const d = await call('pick_folder'); if (d) { $('mOut').value = d; $('mOut').title = d; S.outTouched = true; } });
    $('mOut').addEventListener('input', () => { S.outTouched = true; $('mOut').title = $('mOut').value; });
    $('mRen').addEventListener('click', (e) => { e.preventDefault(); $('mTitle').focus(); $('mTitle').select(); });
    $('mTitle').addEventListener('keydown', (e) => { if (e.key === 'Enter') $('mTitle').blur(); });
    // 단계 띠
    $$('#mSteps .mstep').forEach((b) => b.addEventListener('click', () => stepGo(b.dataset.step)));
    // 결과 카드: 카드 아무 데나 = 켜고 끄기 (⋯ · 떠 있는 칸 · 스위치는 따로)
    $$('#mCards .tcard').forEach((c) => c.addEventListener('click', (e) => {
      if (e.target.closest('.cmore, .mpop, .sw')) return;
      const b = c.querySelector('.sw[data-o]'); if (b && !b.disabled) b.click();
    }));
    $$('#mp .sw[data-o]').forEach((b) => b.addEventListener('click', (e) => {
      e.stopPropagation();
      const o = b.dataset.o;
      if (o === 'gs' && !S.outs.has(o) && !gsOk()) { toast(gsWhy()); return; }
      if (S.outs.has(o)) S.outs.delete(o); else S.outs.add(o);
      changed();
    }));
    // 세부 옵션
    $$('#mp [data-k]').forEach((e) => {
      const k = e.dataset.k;
      if (e.classList.contains('sw')) { e.addEventListener('click', () => { S.v[k] = !S.v[k]; changed(); }); return; }
      e.addEventListener('change', () => {
        const d = DEF[k];
        S.v[k] = typeof d === 'number' ? clamp(k, e.value) : e.value;
        e.value = S.v[k]; changed();
      });
    });
    $$('#mFmt button[data-f]').forEach((b) => b.addEventListener('click', () => {
      const f = b.dataset.f, L = S.v.meshFmt;
      S.v.meshFmt = L.includes(f) ? L.filter((x) => x !== f) : L.concat([f]); changed();
    }));
    $$('#mQ button').forEach((b) => b.addEventListener('click', () => { S.q = b.dataset.q; changed(); popClose(); }));
    $('mCrs').addEventListener('change', changed);
    $('mCt').addEventListener('change', () => { $('mCt').value = clamp('ct', $('mCt').value); changed(); });
    // 저장한 설정
    $('mTpl').addEventListener('change', tplPick);
    $('mTplSave').addEventListener('click', () => { $('mTplSave').classList.add('hide'); $('mTplRow').classList.remove('hide'); $('mTplName').value = $('mTpl').value; $('mTplName').focus(); });
    $('mTplOk').addEventListener('click', tplSave);
    $('mTplName').addEventListener('keydown', (e) => { if (e.key === 'Enter') tplSave(); if (e.key === 'Escape') $('mTplX').click(); });
    $('mTplX').addEventListener('click', () => { $('mTplRow').classList.add('hide'); $('mTplSave').classList.remove('hide'); });
    // 머리 단추 · 상태 줄
    $('mLogBtn').addEventListener('click', logToggle);
    $('mHdrLog').addEventListener('click', logToggle);
    $('mRunLog').addEventListener('click', logToggle);
    $('mFold').addEventListener('click', cardsToggle);
    $('mHdrSet').addEventListener('click', cardsToggle);
    $('mHelp').addEventListener('click', (e) => { e.stopPropagation(); tipsShow($('mTips').classList.contains('hide')); });
    document.addEventListener('pointerdown', (e) => {                    // 도움말 · 장치 성능 = 바깥 누르면 닫힘
      if (!$('mTips').classList.contains('hide') && !$('mTips').contains(e.target) && !$('mHelp').contains(e.target)) tipsShow(false);
      if (!$('mDevPop').classList.contains('hide') && !$('mDevPop').contains(e.target) && !$('mDev').contains(e.target)) { $('mDevPop').classList.add('hide'); $('mDev').classList.remove('on'); }
    }, true);
    $('mDev').addEventListener('click', devPop);
    loadUi();
    tplList();
    sysinfo();
    mapInit();
  }
  window.RVMap = { init, open, close, _S: S, _est: est, _test: { baseSec: () => baseSec(), addMore: (r) => addMore(r), lockUi: (on) => lockUi(on), poll: () => poll(), est: () => est(), setPhotos: (folder, photos, out) => { S.folder = folder; S.photos = photos; S.sel = new Set(photos.map((p) => p.name)); $('mOut').value = out || ''; MAP.fitted = false; draw(); est(); },
    take, build, draw, values, apply, runStart, stageOf, timeline, popClose } };
})();
