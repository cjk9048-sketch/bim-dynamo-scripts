/* 드론 로드뷰 — 첫 화면 (홈). 프로젝트 생성 = 편집 화면(edit.js). 파이썬 쪽 = window.pywebview.api */
(function () {
  'use strict';
  const $ = (id) => document.getElementById(id);
  let api = null;

  function toast(t) { const e = $('toast'); e.textContent = t; e.classList.add('show'); clearTimeout(e._t); e._t = setTimeout(() => e.classList.remove('show'), 2600); }
  // 파이썬 쪽에서 오류가 나면 조용히 멈추지 않고 알림으로 (1123: 파일 창이 «아무 반응 없음»이었음)
  async function call(name, ...args) {
    try { return await api[name](...args); } catch (e) { toast('오류 · ' + String((e && e.message) || e).slice(0, 120)); return null; }
  }
  function ready(fn) {
    if (window.pywebview && window.pywebview.api) { fn(); return; }
    window.addEventListener('pywebviewready', fn, { once: true });
  }
  const fmtDate = (s) => (s || '').replace(/^\d{4}-/, '').replace('-', '.');
  window.RV = { call, toast, $, page: showPage };

  // ------------------------------------------------------------ 메뉴
  function showPage(p) {                                         // 화면은 홈 하나 (옛 «함께 처리» 화면 = 왼쪽 [병렬 처리] 펼침 칸 · JACK 1215)
    if (p === 'cluster') { if (window.RVCluster) window.RVCluster.open(true); return; }
    loadList(); loadTutorials();
  }

  // ------------------------------------------------------------ 최근 프로젝트
  // 종류 마커 (썸네일 왼쪽 위 알약) — 3D 매핑 = 하늘색 · 360 로드뷰 = 주황
  function kindPill(kd) {
    // 3D 설계 (지도 기반) 로 만든 프로젝트 = «수치지도» · 초록 (JACK 1221 «3d매핑이라고 나오게 하지 말고»)
    if (kd === 'design') return '<span class="mk"><svg viewBox="0 0 24 24"><path d="M3 18 9 8l4 6 3-4 5 8z"/></svg>수치지도</span>';
    return kd === 'mapping'
      ? '<span class="mk"><svg viewBox="0 0 24 24"><path d="M12 2 3 7v10l9 5 9-5V7zm0 2.3 6.6 3.7L12 11.7 5.4 8zM5 9.7l6 3.4v6.6l-6-3.4zm8 10V13.1l6-3.4v6.6z"/></svg>3D 매핑</span>'
      : '<span class="mk"><svg viewBox="0 0 24 24"><path d="M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zm0 2c1.7 0 3.4 2.6 3.9 6H8.1C8.6 7.6 10.3 5 12 5zM5.1 11a7 7 0 0 1 3-5 11 11 0 0 0-1 5zm0 2h2a11 11 0 0 0 1 5 7 7 0 0 1-3-5zm3 0h7.8c-.5 3.4-2.2 6-3.9 6s-3.4-2.6-3.9-6zm9.8 0h2a7 7 0 0 1-3 5 11 11 0 0 0 1-5zm0-2a11 11 0 0 0-1-5 7 7 0 0 1 3 5z"/></svg>360</span>';
  }

  // 튜토리얼 (프로그램에 담긴 매핑 결과 · 3D · 360 둘 다) — 함수가 없거나 목록이 비면 줄 숨김
  async function loadTutorials() {
    const box = $('tutBox');
    let L = [];
    if (api && typeof api.tutorials === 'function') { try { L = (await api.tutorials()) || []; } catch (e) { L = []; } }
    box.classList.toggle('hide', !L.length);
    const g = $('tuts'); g.textContent = '';
    for (const x of L) {
      const kd = x.kind === 'mapping' ? 'mapping' : '360';
      const d = document.createElement('div');
      d.className = 'card tut k-' + kd;
      d.tabIndex = 0;
      d.innerHTML = '<div class="thumb"></div>' + kindPill(kd) + '<span class="tb">튜토리얼</span><div class="t"></div><div class="m"></div>';
      if (x.thumb_url) d.querySelector('.thumb').style.backgroundImage = 'url("' + String(x.thumb_url).replace(/"/g, '%22') + '")';
      d.querySelector('.t').textContent = x.title || '';
      d.querySelector('.m').textContent = x.desc || '';
      d.title = x.desc || x.title || '';
      let busy = false;
      const go = async () => {
        if (busy) return; busy = true; d.classList.add('busy'); d.querySelector('.m').textContent = '여는 중…';
        const r = await call('open_tutorial', x.key);
        busy = false; d.classList.remove('busy'); d.querySelector('.m').textContent = x.desc || '';
        if (r && !r.ok) toast(r.msg || '열지 못함');
      };
      d.addEventListener('click', go);
      d.addEventListener('keydown', (e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); go(); } });
      g.appendChild(d);
    }
  }
  async function loadList() {
    const L = (await call('list_projects')) || [];
    const box = $('grid');
    box.textContent = '';
    $('cnt').textContent = '(' + L.length + ')';
    $('empty').classList.toggle('hide', L.length > 0);
    for (const x of L) {
      const d = document.createElement('div');
      const kd = x.kind === 'mapping' ? (x.src === 'map' ? 'design' : 'mapping') : '360';           // kind 가 없으면 360 (옛 기록)
      d.className = 'card k-' + kd + (x.exists ? '' : ' gone');
      d.innerHTML = '<div class="thumb"></div>' + kindPill(kd) + '<div class="t"></div><div class="m"></div><button class="rm" title="목록에서 빼기">×</button>';
      const th = d.querySelector('.thumb');
      const bg = (u) => 'url("' + String(u).replace(/"/g, '%22') + '")';
      if (x.thumb_url) th.style.backgroundImage = bg(x.thumb_url);
      // 컷: 마우스를 올리면 그 프로젝트의 여러 장면이 넘어감
      const cuts = (x.cut_urls || []).filter(Boolean);
      if (cuts.length > 1) {
        let k = 0, iv = 0;
        d.addEventListener('mouseenter', () => { iv = setInterval(() => { k = (k + 1) % cuts.length; th.style.backgroundImage = bg(cuts[k]); }, 650); });
        d.addEventListener('mouseleave', () => { clearInterval(iv); k = 0; if (x.thumb_url) th.style.backgroundImage = bg(x.thumb_url); });
        cuts.forEach((u) => { const im = new Image(); im.src = u; });
      }
      d.querySelector('.t').textContent = x.title || '(이름 없음)';
      d.querySelector('.m').textContent = (x.exists ? '' : '폴더 없음 · ') + (x.size_gb != null ? x.size_gb + ' GB · ' : '') + (x.shots ? x.shots + '곳 · ' : '') + fmtDate(x.updated);
      d.title = x.path;
      d.addEventListener('click', async (e) => {
        if (e.target.classList.contains('rm')) return;
        if (!x.exists) { toast('폴더 없음'); return; }
        const r = await call('open_project', x.path);
        if (r && !r.ok) toast(r.msg);
      });
      d.querySelector('.rm').addEventListener('click', async (e) => { e.stopPropagation(); await call('remove_project', x.path); loadList(); });
      box.appendChild(d);
    }
  }

  // ------------------------------------------------------------ 큰 카드 그림 (직접 그린 canvas · 사진 · 영상 · 로고 없음)
  // 왼쪽 = 하늘에 뜬 360 드론 (둥실) · 오른쪽 = 어두운 공간의 레이저 격자 속을 나는 매핑 드론.
  // 가볍게: 30fps 이하 · 창이 숨거나 다른 화면이 덮으면 멈춤 · 움직임 줄이기 설정이면 멈춘 그림 한 장.
  const TAU = Math.PI * 2;
  // 윈도우 «애니메이션 효과» 가 꺼진 PC 도 많아(이 PC 도 그렇게 잡힘) 설정을 따르면 그림이 늘 멈춰 보임 → 따르지 않고 가볍게(30fps 이하) 움직임
  const reduce = false;

  function rr(c, x, y, w, h, r) {
    c.beginPath(); c.moveTo(x + r, y); c.arcTo(x + w, y, x + w, y + h, r); c.arcTo(x + w, y + h, x, y + h, r);
    c.arcTo(x, y + h, x, y, r); c.arcTo(x, y, x + w, y, r); c.closePath();
  }
  function ell(c, x, y, rx, ry, rot) { c.beginPath(); c.ellipse(x, y, Math.max(rx, 0.01), Math.max(ry, 0.01), rot || 0, 0, TAU); }

  // 구름 한 장 (미리 그려 두고 크기만 바꿔 씀)
  let cloudImg = null;
  function cloudSprite() {
    if (cloudImg) return cloudImg;
    const k = document.createElement('canvas'); k.width = 300; k.height = 130;
    const c = k.getContext('2d');
    const bl = [[60, 80, 46], [110, 62, 58], [170, 66, 56], [225, 82, 44], [140, 92, 50], [90, 96, 38], [200, 98, 36]];
    for (const [x, y, r] of bl) {
      const g = c.createRadialGradient(x, y, 0, x, y, r);
      g.addColorStop(0, 'rgba(255,255,255,.75)'); g.addColorStop(1, 'rgba(255,255,255,0)');
      c.fillStyle = g; c.fillRect(x - r, y - r, r * 2, r * 2);
    }
    return (cloudImg = k);
  }
  const CLOUDS = [[.05, .62, 1.5, .010, .9], [.35, .78, 1.9, .007, .8], [.62, .58, 1.3, .013, .7], [.85, .86, 2.1, .008, .85], [.2, .93, 2.4, .006, .9], [.5, .40, 0.9, .016, .45], [.9, .35, 0.8, .012, .4]];

  // ---- 3D 설계 카드 (JACK 1221): 등고선 지형 그물이 천천히 돌고 그 위로 관로 한 줄 · 드론 없음 = 지도 자료로 만든 땅
  function frameDesign(c, w, h, t) {
    const bg = c.createLinearGradient(0, 0, 0, h); bg.addColorStop(0, '#050a07'); bg.addColorStop(1, '#0d2016');
    c.fillStyle = bg; c.fillRect(0, 0, w, h);
    const N = 22, a = t * 0.12, ca = Math.cos(a), sa = Math.sin(a), f = Math.min(w, h) * 0.95, cx = w / 2, cy = h * 0.58;
    const Z = (x, y) => 0.55 * Math.exp(-((x - 0.3) * (x - 0.3) + (y + 0.2) * (y + 0.2)) * 3) + 0.32 * Math.exp(-((x + 0.5) * (x + 0.5) + (y - 0.4) * (y - 0.4)) * 5) + 0.06 * Math.sin(x * 5 + y * 3);
    const P = (x, y, z) => { const X = x * ca - y * sa, Y = x * sa + y * ca, d = 3.1 + Y * 0.9; return [cx + X / d * f * 1.35, cy - (z * 0.9 - 0.42 + Y * 0.36) / d * f * 1.35, d]; };
    c.lineWidth = 1;
    for (let k = 0; k < 2; k++) for (let i = 0; i <= N; i++) {
      c.beginPath();
      for (let j = 0; j <= N; j++) { const u = -1 + 2 * i / N, v = -1 + 2 * j / N, x = k ? v : u, y = k ? u : v, p = P(x, y, Z(x, y)); if (j) c.lineTo(p[0], p[1]); else c.moveTo(p[0], p[1]); }
      c.strokeStyle = 'rgba(74,222,128,' + (0.16 + 0.1 * Math.sin(i * 0.7 + t)) + ')'; c.stroke();
    }
    // 등고선 (높이마다 점으로)
    for (let lv = 0.1; lv < 0.6; lv += 0.1) {
      c.fillStyle = 'rgba(190,255,215,' + (0.35 + lv * 0.7) + ')';
      for (let i = 0; i < 90; i++) for (let j = 0; j < 90; j++) { const x = -1 + i / 45, y = -1 + j / 45, z = Z(x, y); if (Math.abs(z - lv) < 0.006) { const p = P(x, y, z); c.fillRect(p[0], p[1], 1.6, 1.6); } }
    }
    // 관로 한 줄 (땅 위로 따라감 · 빛이 흐름)
    c.beginPath(); const L = [];
    for (let i = 0; i <= 60; i++) { const s = i / 60, x = -0.85 + 1.7 * s, y = 0.55 - 0.9 * s + 0.25 * Math.sin(s * 5), p = P(x, y, Z(x, y) + 0.015); L.push(p); if (i) c.lineTo(p[0], p[1]); else c.moveTo(p[0], p[1]); }
    c.strokeStyle = 'rgba(96,165,250,.95)'; c.lineWidth = 3; c.lineJoin = 'round'; c.stroke();
    const q = L[Math.floor(((t * 0.25) % 1) * 60)];
    const g = c.createRadialGradient(q[0], q[1], 0, q[0], q[1], 16); g.addColorStop(0, 'rgba(191,219,254,.95)'); g.addColorStop(1, 'rgba(96,165,250,0)');
    c.fillStyle = g; c.fillRect(q[0] - 16, q[1] - 16, 32, 32);
  }

  // ---- 360 드론 (정면) : 프로펠러 가드 · 가운데 검은 몸통 · 위아래 둥근 360 렌즈
  function drone360(c, cx, cy, s, t) {
    c.save();
    c.translate(cx + Math.sin(t * 0.6) * 0.12 * s, cy + Math.sin(t * 1.4) * 0.16 * s);
    c.rotate(Math.sin(t * 0.9) * 0.03);
    // 가드 (둥근 고리) 와 돌아가는 날개 흐림
    for (const sd of [-1, 1]) {
      const gx = sd * 2.35 * s, gy = -0.12 * s;
      ell(c, gx, gy, 1.4 * s, 0.34 * s); c.fillStyle = 'rgba(255,255,255,' + (0.10 + 0.05 * Math.sin(t * 30 + sd)) + ')'; c.fill();
      ell(c, gx, gy, 1.4 * s, 0.34 * s); c.lineWidth = 0.15 * s; c.strokeStyle = '#d3d9df'; c.stroke();
      ell(c, gx, gy + 0.04 * s, 1.4 * s, 0.34 * s); c.lineWidth = 0.04 * s; c.strokeStyle = 'rgba(70,80,92,.55)'; c.stroke();
      c.save(); c.translate(gx, gy); c.scale(1, 0.24); c.rotate(t * 18 * sd);
      c.strokeStyle = 'rgba(40,46,54,.3)'; c.lineWidth = 0.2 * s; c.beginPath(); c.moveTo(-1.2 * s, 0); c.lineTo(1.2 * s, 0); c.stroke(); c.restore();
      // 팔
      rr(c, (sd > 0 ? 0.9 : -1.45) * s, -0.3 * s, 0.55 * s, 0.4 * s, 0.12 * s); c.fillStyle = '#8f979f'; c.fill();
    }
    // 가로 몸통 (은회색)
    let g = c.createLinearGradient(0, -0.5 * s, 0, 0.7 * s); g.addColorStop(0, '#b9c0c7'); g.addColorStop(1, '#6f7780');
    rr(c, -1.7 * s, -0.42 * s, 3.4 * s, 0.95 * s, 0.34 * s); c.fillStyle = g; c.fill();
    // 앞 센서 (좌우)
    for (const sd of [-1, 1]) {
      ell(c, sd * 1.22 * s, 0.1 * s, 0.2 * s, 0.2 * s); c.fillStyle = '#1b2026'; c.fill();
      ell(c, sd * 1.22 * s, 0.1 * s, 0.09 * s, 0.09 * s); c.fillStyle = '#5b86c7'; c.fill();
      ell(c, sd * 1.7 * s, -0.06 * s, 0.07 * s, 0.07 * s);
      c.fillStyle = sd < 0 ? 'rgba(255,90,90,' + (0.5 + 0.5 * Math.sin(t * 5)) + ')' : 'rgba(90,255,150,' + (0.5 + 0.5 * Math.sin(t * 5 + 1)) + ')'; c.fill();
    }
    // 가운데 검은 몸통 + 위아래 렌즈 돔
    g = c.createLinearGradient(-0.8 * s, 0, 0.8 * s, 0); g.addColorStop(0, '#15181c'); g.addColorStop(.5, '#2c3138'); g.addColorStop(1, '#15181c');
    rr(c, -0.78 * s, -0.7 * s, 1.56 * s, 1.75 * s, 0.26 * s); c.fillStyle = g; c.fill();
    for (let i = 0; i < 5; i++) { c.fillStyle = 'rgba(255,255,255,.05)'; c.fillRect(-0.62 * s, (-0.3 + i * 0.28) * s, 1.24 * s, 0.05 * s); }
    for (const [dy, up] of [[-0.78, 1], [1.13, -1]]) {
      g = c.createRadialGradient(-0.15 * s, (dy - up * 0.1) * s, 0, 0, dy * s, 0.6 * s);
      g.addColorStop(0, '#9cc0e6'); g.addColorStop(.35, '#2c4a6e'); g.addColorStop(1, '#0c1219');
      ell(c, 0, dy * s, 0.6 * s, 0.4 * s); c.fillStyle = g; c.fill();
      ell(c, -0.2 * s, (dy - up * 0.1) * s, 0.16 * s, 0.07 * s); c.fillStyle = 'rgba(255,255,255,.45)'; c.fill();
    }
    // 가운데 둥근 360 렌즈 (정면)
    g = c.createRadialGradient(-0.12 * s, 0.1 * s, 0, 0, 0.2 * s, 0.5 * s);
    g.addColorStop(0, '#6d96c9'); g.addColorStop(.4, '#1d2f49'); g.addColorStop(1, '#07090d');
    ell(c, 0, 0.2 * s, 0.46 * s, 0.46 * s); c.fillStyle = g; c.fill();
    c.lineWidth = 0.05 * s; c.strokeStyle = '#4a525c'; c.stroke();
    ell(c, -0.14 * s, 0.05 * s, 0.1 * s, 0.06 * s, -0.5); c.fillStyle = 'rgba(255,255,255,.5)'; c.fill();
    c.restore();
  }

  function frame360(c, w, h, t) {
    const sky = c.createLinearGradient(0, 0, 0, h);
    sky.addColorStop(0, '#3c6c9e'); sky.addColorStop(.55, '#7ea5c8'); sky.addColorStop(1, '#c4d8e8');
    c.fillStyle = sky; c.fillRect(0, 0, w, h);
    const sp = cloudSprite();
    for (const [x, y, k, v, a] of CLOUDS) {
      const cw = sp.width * k * (h / 480), ch = sp.height * k * (h / 480);
      const px = (((x + t * v) % 1.3) + 1.3) % 1.3 - 0.15;
      c.globalAlpha = a; c.drawImage(sp, px * w - cw / 2, y * h - ch / 2, cw, ch);
    }
    c.globalAlpha = 1;
    drone360(c, w * 0.5, h * 0.60, Math.min(w / 8.6, h / 6.4), t);
  }

  // ---- 3D 매핑 : 레이저 격자 방 + 매핑 드론
  function droneMap(c, cx, cy, s, t) {
    c.save(); c.translate(cx, cy); c.rotate(Math.sin(t * 0.8) * 0.05);
    // 스캔 빛 (아래로 퍼짐)
    let g = c.createLinearGradient(0, 0, 0, s * 5);
    g.addColorStop(0, 'rgba(34,211,238,.30)'); g.addColorStop(1, 'rgba(34,211,238,0)');
    c.beginPath(); c.moveTo(-0.1 * s, 0.7 * s); c.lineTo(-2.2 * s, 5 * s); c.lineTo(2.2 * s, 5 * s); c.lineTo(0.1 * s, 0.7 * s); c.closePath(); c.fillStyle = g; c.fill();
    // 팔 + 날개 (뒤 둘 작고 위 · 앞 둘 크고 아래)
    const R = [[-1.9, -0.55, .8], [1.9, -0.55, .8], [-2.1, 0.35, 1], [2.1, 0.35, 1]];
    c.strokeStyle = '#3a4650'; c.lineWidth = 0.18 * s; c.lineCap = 'round';
    for (const [x, y] of R) { c.beginPath(); c.moveTo(0, 0); c.lineTo(x * s * 0.85, (y - 0.1) * s); c.stroke(); }
    for (const [x, y, k] of R) {
      ell(c, x * s, (y - 0.12) * s, 0.95 * s * k, 0.2 * s * k); c.fillStyle = 'rgba(190,235,240,' + (0.14 + 0.06 * Math.sin(t * 40 + x)) + ')'; c.fill();
      c.save(); c.translate(x * s, (y - 0.12) * s); c.scale(1, 0.22); c.rotate(t * 25 * (x > 0 ? 1 : -1));
      c.strokeStyle = 'rgba(200,225,230,.5)'; c.lineWidth = 0.18 * s; c.beginPath(); c.moveTo(-0.9 * s * k, 0); c.lineTo(0.9 * s * k, 0); c.stroke(); c.restore();
      ell(c, x * s, (y - 0.04) * s, 0.16 * s, 0.12 * s); c.fillStyle = '#222b33'; c.fill();
    }
    // 몸통
    g = c.createLinearGradient(0, -0.6 * s, 0, 0.7 * s); g.addColorStop(0, '#59656f'); g.addColorStop(1, '#1d252c');
    rr(c, -1.1 * s, -0.55 * s, 2.2 * s, 1.0 * s, 0.4 * s); c.fillStyle = g; c.fill();
    c.fillStyle = 'rgba(255,255,255,.12)'; rr(c, -0.85 * s, -0.45 * s, 1.7 * s, 0.14 * s, 0.07 * s); c.fill();
    ell(c, -1.0 * s, 0.05 * s, 0.07 * s, 0.07 * s); c.fillStyle = 'rgba(255,80,80,' + (0.5 + 0.5 * Math.sin(t * 6)) + ')'; c.fill();
    ell(c, 1.0 * s, 0.05 * s, 0.07 * s, 0.07 * s); c.fillStyle = 'rgba(80,255,160,' + (0.5 + 0.5 * Math.sin(t * 6 + 2)) + ')'; c.fill();
    // 아래 짐벌 카메라 (밝은 하늘색 렌즈)
    rr(c, -0.5 * s, 0.35 * s, 1.0 * s, 0.4 * s, 0.18 * s); c.fillStyle = '#262f37'; c.fill();
    ell(c, 0, 0.78 * s, 0.34 * s, 0.34 * s); c.fillStyle = '#10161b'; c.fill();
    ell(c, 0, 0.78 * s, 0.17 * s, 0.17 * s); c.fillStyle = '#22d3ee'; c.shadowColor = '#22d3ee'; c.shadowBlur = 12; c.fill(); c.shadowBlur = 0;
    c.restore();
  }

  function frameMap(c, w, h, t) {
    const bg = c.createLinearGradient(0, 0, 0, h); bg.addColorStop(0, '#05090b'); bg.addColorStop(1, '#0d1c20');
    c.fillStyle = bg; c.fillRect(0, 0, w, h);
    const f = h * 0.95, cx = w / 2, cy = h * 0.46, FY = 1.25, ZN = 0.9, ZF = 15, XW = 4;
    const P = (x, y, z) => [cx + x / z * f, cy + y / z * f];
    const off = (t * 0.45) % 1;                              // 격자가 천천히 다가옴
    // 드론 자리 (월드)
    const dX = Math.sin(t * 0.5) * 1.4, dY = -0.25 + Math.sin(t * 0.9) * 0.18, dZ = 5.6;
    const hot = (x, z) => Math.max(0, 1 - Math.hypot(x - dX, (z - dZ - 1.4) * 0.8) / 2.6);
    const col = (a) => 'rgba(47,129,247,' + a + ')';
    c.lineWidth = 1;
    // 바닥 선 (앞뒤로 · 가로로)
    for (let x = -XW; x <= XW; x++) {
      const a = P(x, FY, ZN), b = P(x, FY, ZF);
      const g = c.createLinearGradient(0, a[1], 0, b[1]); g.addColorStop(0, col(0.55)); g.addColorStop(1, col(0));
      c.strokeStyle = g; c.beginPath(); c.moveTo(a[0], a[1]); c.lineTo(b[0], b[1]); c.stroke();
    }
    for (let k = 0; k < ZF; k++) {
      const z = k + 1 - off; if (z < ZN) continue;
      const al = Math.max(0, 1 - z / ZF);
      const a = P(-XW, FY, z), b = P(XW, FY, z);
      c.strokeStyle = col(0.5 * al); c.beginPath(); c.moveTo(a[0], a[1]); c.lineTo(b[0], b[1]); c.stroke();
      for (let x = -XW; x <= XW; x++) {            // 교차점 = 빛나는 점 (드론 아래가 더 밝음)
        const p = P(x, FY, z), b2 = hot(x, z), r = (1.1 + b2 * 2.2) * (1.3 - z / ZF * 0.9);
        c.fillStyle = b2 > 0.05 ? 'rgba(170,235,255,' + Math.min(1, al * 0.9 + b2) + ')' : 'rgba(215,235,240,' + (al * 0.85) + ')';
        c.fillRect(p[0] - r, p[1] - r, r * 2, r * 2);
      }
    }
    // 양 옆 벽 (세로 · 가로 격자)
    for (const sd of [-1, 1]) {
      const X = sd * XW;
      for (let k = 0; k < ZF; k++) {
        const z = k + 1 - off; if (z < ZN) continue;
        const al = Math.max(0, 1 - z / ZF);
        const a = P(X, FY, z), b = P(X, -2.4, z);
        c.strokeStyle = col(0.4 * al); c.beginPath(); c.moveTo(a[0], a[1]); c.lineTo(b[0], b[1]); c.stroke();
        for (let y = FY; y >= -2.4; y -= 0.95) {
          const p = P(X, y, z), r = 1.0 * (1.3 - z / ZF * 0.9);
          c.fillStyle = 'rgba(215,235,240,' + (al * 0.8) + ')'; c.fillRect(p[0] - r, p[1] - r, r * 2, r * 2);
        }
      }
      for (let y = FY; y >= -2.4; y -= 0.95) {
        const a = P(X, y, ZN), b = P(X, y, ZF);
        const g = c.createLinearGradient(a[0], a[1], b[0], b[1]); g.addColorStop(0, col(0.4)); g.addColorStop(1, col(0));
        c.strokeStyle = g; c.beginPath(); c.moveTo(a[0], a[1]); c.lineTo(b[0], b[1]); c.stroke();
      }
    }
    // 드론 아래 바닥 스캔 고리 (퍼지며 사라짐)
    const fp = P(dX, FY, dZ + 1.4);
    for (let i = 0; i < 2; i++) {
      const ph = ((t * 0.5 + i * 0.5) % 1), rx = (0.4 + ph * 2.3) / (dZ + 1.4) * f;
      ell(c, fp[0], fp[1], rx, rx * 0.22); c.strokeStyle = 'rgba(120,225,250,' + (0.7 * (1 - ph)) + ')'; c.lineWidth = 1.5; c.stroke();
    }
    c.lineWidth = 1;
    const dp = P(dX, dY, dZ);
    droneMap(c, dp[0], dp[1], f / dZ * 0.42, t);
  }

  const HERO = [];
  // 큰 카드 = 실제 드론 영상(있으면) 바탕 + 3D 드론 (three.js) · WebGL 이 안 되면 위에서 그린 canvas 그림
  const MEDIA = '../../tutorial/_media/';
  // 카드 사진 (JACK 1127 · tutorial/_media/card_*.jpg · 설치 파일에만 · 저장소엔 안 올림): 평소 = 멈춘 사진 · 마우스 올리면 움직임 (home.css .phon)
  // 사진이 없으면 (개발 · 사진 빠진 설치) 예전 그대로 = 드론 영상 + 3D 드론 (three.js) · WebGL 도 안 되면 canvas 그림
  function heroSetup(cid, draw, g3id, kind, vid, media, photo) {
    const cv = $(cid); if (!cv) return;
    const o = { cv, c: cv.getContext('2d'), draw, w: 0, h: 0, dpr: 1, g3: null, v: null, ph: false };
    const art = cv.parentNode;
    const g3init = () => {
      const g3 = window.Drone3D && $(g3id) ? window.Drone3D.create($(g3id), kind) : null;
      if (!g3) return;
      o.g3 = g3; art.classList.add('g3on');
      const v = $(vid);
      if (v) {
        o.v = v;
        v.poster = MEDIA + media + '.jpg';
        v.addEventListener('loadeddata', () => v.classList.add('on'));
        v.addEventListener('error', () => { v.classList.remove('on'); v.removeAttribute('src'); o.v = null; });
        v.src = MEDIA + media + '.mp4';
      }
    };
    if (photo) {
      const im = new Image();
      im.className = 'photo'; im.alt = ''; im.draggable = false; im.decoding = 'async';
      im.addEventListener('load', () => { o.ph = true; art.classList.add('phon'); });
      im.addEventListener('error', () => { im.remove(); g3init(); fit(); });
      im.src = MEDIA + photo;
      art.insertBefore(im, art.firstChild);
    } else g3init();
    const fit = () => {
      const r = cv.parentNode.getBoundingClientRect();
      if (r.width < 2 || r.height < 2) return;
      o.dpr = Math.min(window.devicePixelRatio || 1, 1.25);
      o.w = r.width; o.h = r.height;
      if (o.g3) o.g3.resize(r.width, r.height, o.dpr);
      else { cv.width = Math.round(r.width * o.dpr); cv.height = Math.round(r.height * o.dpr); }
      if (reduce) paint(o, 3.2);
    };
    if (window.ResizeObserver) new ResizeObserver(fit).observe(cv.parentNode); else window.addEventListener('resize', fit);
    fit();
    HERO.push(o);
  }
  function paint(o, t) {
    if (!o.w || o.ph) return;                                           // 사진 카드 = 그리지 않음 (움직임은 CSS)
    if (o.g3) { o.g3.render(t); return; }
    o.c.setTransform(o.dpr, 0, 0, o.dpr, 0, 0);
    o.draw(o.c, o.w, o.h, t);
  }
  function heroVideos(on) {
    for (const o of HERO) {
      if (!o.v) continue;
      if (on && !reduce) { if (o.v.paused) { const p = o.v.play(); if (p && p.catch) p.catch(() => {}); } }
      else if (!o.v.paused) o.v.pause();
    }
  }
  let hRaf = 0, hTimer = 0, hLast = 0;
  function heroActive() {
    return !document.hidden && !$('pageHome').classList.contains('hide') && $('ed').classList.contains('hide') && $('mp').classList.contains('hide') && (!$('dz') || $('dz').classList.contains('hide'));
  }
  function heroTick(now) {
    hRaf = 0;
    if (!heroActive()) { heroVideos(false); hTimer = setTimeout(() => { hTimer = 0; heroKick(); }, 400); return; }
    heroVideos(true);
    if (now - hLast >= 33) { hLast = now; for (const o of HERO) paint(o, now / 1000); }
    hRaf = requestAnimationFrame(heroTick);
  }
  function heroKick() { if (!hRaf && !hTimer) hRaf = requestAnimationFrame(heroTick); }
  function heroStart() {
    // 카드 = 움직이는 3D 드론 + 우리 영상 바탕 (JACK 1127 «실제 드론 사진 쓴 거 그냥 애니메이션으로» · 사진 인자를 안 넘김 = 사진 안 씀)
    heroSetup('hCvMap', frameMap, 'hG3Map', 'mapping', 'hVidMap', 'home_3d');
    heroSetup('hCv360', frame360, 'hG3360', '360', 'hVid360', 'home_360');
    heroSetup('hCvDz', frameDesign, '', '', '', '');
    if (reduce) return;
    document.addEventListener('visibilitychange', heroKick);
    heroKick();
  }
  // 연결 점검 (JACK 1209 «API 들이 다른 배포본에서도 되는지») — 하나씩 실제로 불러 본 결과 · 기록 파일
  function checkInit() {
    const esc = (s) => String(s == null ? '' : s).replace(/[&<>]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;' }[c]));
    let file = '';
    $('chkClose').addEventListener('click', () => $('chk').classList.add('hide'));
    $('chkFile').addEventListener('click', () => { if (file) call('show_file', file); });
    $('bCheck').addEventListener('click', async () => {
      $('chk').classList.remove('hide'); $('chkSum').textContent = '시험 중 · 30초쯤'; $('chkList').innerHTML = ''; $('chkFile').disabled = true;
      const r = await call('self_check', false);
      if (!r || !r.ok) { $('chkSum').textContent = '점검 실패 · ' + ((r && r.msg) || ''); return; }
      file = r.path || ''; $('chkFile').disabled = !file;
      $('chkSum').textContent = '오류 ' + r.bad + ' · 점검 필요 ' + r.warn + ' · 확인됨 ' + (r.items.length - r.bad - r.warn);
      const nm = { ok: '확인됨', warn: '점검 필요', bad: '오류' };   // JACK 1214 «됨 → 확인됨»
      $('chkList').innerHTML = r.items.map((it) => '<div class="chkRow"><i class="' + it.state + '">' + nm[it.state] + '</i><b>' + esc(it.name) + '<small>' + esc(it.use) + '</small></b><p>' + esc(it.msg) + '</p></div>').join('');
    });
  }
  // ------------------------------------------------------------ 전국 촬영 지도 (JACK 1214)
  // 웹 공유를 한 번이라도 올린 3D 매핑 현장 = NAS 등록부 (share.py list_sites · api.sites_list) → 대한민국 지도 위 점 + 이름.
  // 점 누르면 카드 (이름 · 촬영일 · 사진 수 · 최신화 · [3D 보기] = api.site_open) · 가까운 점 = 묶음 (누르면 확대 → 풀림).
  // 지도 = 3D 매핑 화면 (mapping.js) 과 같은 브이월드 타일 · 같은 키 · 같은 기억 칸 (rv.map.base).
  const ST = { z: 7, cx: 0, cy: 0, imgs: new Map(), key: '', base: 'Satellite', items: [], q: '', sel: null, groups: [], busy: false };
  const ST_KR = [33.0, 124.6, 38.7, 131.0];                     // 처음 범위 = 남한 전체 (제주 ~ 휴전선 · 서해 ~ 울릉도)
  const ST_R = 18, ST_ZMIN = 6, ST_ZMAX = 19;                  // ST_R = 이보다 가까운 점 (화면 px) 은 한 묶음
  const stWpx = (lat, lon, z) => { const s = 256 * Math.pow(2, z), r = lat * Math.PI / 180; return [(lon + 180) / 360 * s, (1 - Math.log(Math.tan(r) + 1 / Math.cos(r)) / Math.PI) / 2 * s]; };
  const stEl = () => $('stMap');
  const stEsc = (s) => String(s == null ? '' : s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
  const stDay = (s) => (s ? String(s).slice(0, 10).replace(/-/g, '.') : '');
  function stHome() {
    const el = stEl(), w = el.clientWidth, h = el.clientHeight;
    let z = 10, a, b;
    for (; z > ST_ZMIN; z--) { a = stWpx(ST_KR[2], ST_KR[1], z); b = stWpx(ST_KR[0], ST_KR[3], z); if (b[0] - a[0] < w - 40 && b[1] - a[1] < h - 40) break; }
    a = stWpx(ST_KR[2], ST_KR[1], z); b = stWpx(ST_KR[0], ST_KR[3], z);
    ST.z = z; ST.cx = (a[0] + b[0]) / 2; ST.cy = (a[1] + b[1]) / 2;
  }
  function stTiles() {
    const el = stEl(), box = el.querySelector('.tiles');
    $('stNote').classList.toggle('hide', !!ST.key);
    if (!ST.key) { box.textContent = ''; return; }
    const w = el.clientWidth, h = el.clientHeight, z = Math.min(ST.z, 19), T = 256 * Math.pow(2, ST.z - z), x0 = ST.cx - w / 2, y0 = ST.cy - h / 2, n = Math.pow(2, z), want = new Set();
    for (let ty = Math.floor(y0 / T); ty <= Math.floor((y0 + h) / T); ty++) for (let tx = Math.floor(x0 / T); tx <= Math.floor((x0 + w) / T); tx++) {
      if (ty < 0 || ty >= n) continue;
      const k = ST.base + '/' + z + '/' + tx + '/' + ty; want.add(k);
      let im = ST.imgs.get(k);
      if (!im) { im = document.createElement('img'); im.draggable = false; im.onerror = () => { im.style.visibility = 'hidden'; };
        im.src = 'https://api.vworld.kr/req/wmts/1.0.0/' + ST.key + '/' + ST.base + '/' + z + '/' + ty + '/' + (((tx % n) + n) % n) + (ST.base === 'Base' ? '.png' : '.jpeg'); ST.imgs.set(k, im); box.appendChild(im); }
      im.style.left = (tx * T - x0) + 'px'; im.style.top = (ty * T - y0) + 'px'; im.style.width = im.style.height = T + 'px';
    }
    for (const [k, im] of ST.imgs) if (!want.has(k)) { im.remove(); ST.imgs.delete(k); }
  }
  function stShown() {                                          // 검색 = 이름 · 부서 · 담당자
    const q = ST.q.trim().toLowerCase();
    return q ? ST.items.filter((x) => [x.name, x.dept, x.owner].some((v) => String(v || '').toLowerCase().indexOf(q) >= 0)) : ST.items;
  }
  function stCount() {
    const n = stShown().length, all = ST.items.length;
    $('stCnt').textContent = ST.busy ? '' : (ST.q.trim() ? n + ' / ' + all : all) + '건';
    const e = $('stEmpty');
    e.textContent = ST.busy ? '불러오는 중' : !all ? '등록된 현장 없음' : !n ? '검색 결과 없음' : '';
    e.classList.toggle('hide', !e.textContent);
  }
  function stDraw() {
    stTiles();
    const el = stEl(), w = el.clientWidth, h = el.clientHeight, x0 = ST.cx - w / 2, y0 = ST.cy - h / 2;
    const gs = [];
    for (const it of stShown()) {                               // 가까운 점 = 한 묶음 (화면 px 기준 · 확대하면 풀림)
      const p = stWpx(it.lat, it.lon, ST.z), x = p[0] - x0, y = p[1] - y0;
      const g = gs.find((q) => Math.abs(q.x - x) < ST_R && Math.abs(q.y - y) < ST_R);
      if (g) g.items.push(it); else gs.push({ x, y, items: [it] });
    }
    ST.groups = gs;
    const sel = new Set(ST.sel || []), boxes = [];
    const tw = (s) => [...s].reduce((a, c) => a + (c.charCodeAt(0) > 255 ? 12.5 : 7), 0);
    let dots = '', grps = '', labels = '';
    let rng = '';                                                 // 고른 현장의 촬영 범위 = 노란 점선 (JACK 1215 · 등록에 range 가 있을 때)
    for (const it of ST.items) {
      if (!sel.has(it.id) || !it.range) continue;
      rng += '<polygon class="srng" points="' + it.range.map((q) => { const p = stWpx(q[0], q[1], ST.z); return (p[0] - x0).toFixed(1) + ',' + (p[1] - y0).toFixed(1); }).join(' ') + '"/>';
    }
    gs.forEach((g, i) => {
      const x = g.x.toFixed(1), y = g.y.toFixed(1);
      if (g.x < -40 || g.y < -40 || g.x > w + 40 || g.y > h + 40) return;
      if (g.items.length > 1) {
        grps += '<g class="sgrp" data-g="' + i + '"><title>' + stEsc(g.items.map((t) => t.name).join(' · ')) + '</title><circle cx="' + x + '" cy="' + y + '" r="12"/>'
          + '<text x="' + x + '" y="' + (g.y + 4).toFixed(1) + '">' + g.items.length + '</text></g>';
        return;
      }
      const it = g.items[0], on = sel.has(it.id);
      dots += '<g class="sdot' + (on ? ' on' : '') + '" data-k="' + i + '"><title>' + stEsc(it.name) + '</title><circle cx="' + x + '" cy="' + y + '" r="' + (on ? 7.5 : 6) + '"/></g>';
      const r = [g.x + 10, g.y - 9, g.x + 10 + tw(it.name), g.y + 6];          // 이름 글 자리 · 앞 글과 겹치면 생략 (점 · 확대로 확인)
      if (!on && ST.noName) return;                              // [이름] 끔 = 고른 현장 이름만 (JACK 1216 «많아지면 글씨가 겹칠 것 같다»)
      if (!on && boxes.some((b) => r[0] < b[2] && r[2] > b[0] && r[1] < b[3] && r[3] > b[1])) return;
      boxes.push(r);
      labels += '<text x="' + r[0].toFixed(1) + '" y="' + (g.y + 4).toFixed(1) + '">' + stEsc(it.name) + '</text>';
    });
    el.querySelector('.ov').innerHTML = rng + grps + dots + labels;
    stPlace();
  }
  function stPlace() { /* 카드 = 지도 종류 단추 위에 늘 같은 자리 (JACK 1215 «절점 옆에 두지 말고 상시 고정») · 자리는 home.css .stcard */ }
  function stCard(items) {
    const c = $('stCard');
    if (!items || !items.length) { ST.sel = null; c.classList.add('hide'); c.textContent = ''; return; }
    ST.sel = items.map((t) => t.id);
    const row = (k, v) => '<div class="srow"><span>' + k + '</span><b>' + stEsc(v || '–') + '</b></div>';
    const who = (t) => [t.dept, t.owner].filter(Boolean).join(' · ');          // 부서 · 담당자 (둘 다 비면 줄 없음)
    const lock = '<div class="slock"><svg viewBox="0 0 24 24"><path d="M7 10V7a5 5 0 0 1 10 0v3h1a1 1 0 0 1 1 1v9a1 1 0 0 1-1 1H6a1 1 0 0 1-1-1v-9a1 1 0 0 1 1-1zm2 0h6V7a3 3 0 0 0-6 0z"/></svg>비밀번호 필요</div>';
    c.innerHTML = items.map((t, i) => '<div class="sit"><div class="sch">' + stEsc(t.name) + '</div>' + (who(t) ? '<div class="swho">' + stEsc(who(t)) + '</div>' : '')
      + (t.locked ? lock : '') + row('촬영일', stDay(t.date)) + row('사진 수', t.photos ? t.photos + '장' : '')
      + row('최신화', stDay(t.updated)) + '<button class="pri sgo" data-i="' + i + '">3D 보기</button></div>').join('');
    c.querySelectorAll('.sgo').forEach((b) => b.addEventListener('click', async () => {
      const r = await call('site_open', items[+b.dataset.i].url);
      if (r && !r.ok) toast(r.msg || '열 수 없는 주소');
    }));
    c.classList.remove('hide');
  }
  // 고른 현장의 촬영 범위가 화면에서 너무 작거나(전국 화면에서는 점보다 작음) 넘치면 그 범위에 맞춰 확대 · 이동 (범위 없는 옛 등록 = 그대로)
  function stFit(items) {
    const pts = []; for (const t of items) if (t.range) for (const q of t.range) pts.push(q);
    if (!pts.length) return;
    const el = stEl(), w = el.clientWidth, h = el.clientHeight;
    const ext = (z) => { let a = Infinity, b = Infinity, c = -Infinity, d = -Infinity; for (const q of pts) { const p = stWpx(q[0], q[1], z); a = Math.min(a, p[0]); b = Math.min(b, p[1]); c = Math.max(c, p[0]); d = Math.max(d, p[1]); } return [a, b, c, d]; };
    let e = ext(ST.z);
    const x0 = ST.cx - w / 2, y0 = ST.cy - h / 2;
    const big = Math.max(e[2] - e[0], e[3] - e[1]), fits = e[2] - e[0] < w * 0.7 && e[3] - e[1] < h * 0.7 && e[0] >= x0 + 8 && e[2] <= x0 + w - 8 && e[1] >= y0 + 8 && e[3] <= y0 + h - 8;   // 크기뿐 아니라 화면 안에 다 들어와 있는지도 (1215 검토)
    if (big >= 90 && fits) return;                              // 이미 잘 보임
    let z = ST_ZMAX;
    for (; z > ST_ZMIN; z--) { e = ext(z); if (e[2] - e[0] < w * 0.5 && e[3] - e[1] < h * 0.5) break; }
    e = ext(z); ST.z = z; ST.cx = (e[0] + e[2]) / 2; ST.cy = (e[1] + e[3]) / 2;
  }
  function stZoomAt(nz, mx, my) {
    nz = Math.max(ST_ZMIN, Math.min(ST_ZMAX, nz)); if (nz === ST.z) return;
    const el = stEl(), w = el.clientWidth, h = el.clientHeight, f = Math.pow(2, nz - ST.z);
    const wx = (ST.cx - w / 2 + mx) * f, wy = (ST.cy - h / 2 + my) * f; ST.z = nz; ST.cx = wx - mx + w / 2; ST.cy = wy - my + h / 2;
  }
  async function stLoad() {
    ST.busy = true; ST.items = []; stCard(null); stCount(); stDraw();
    $('stMsg').textContent = ''; $('stMsg').classList.remove('warn');
    const r = (await call('sites_list')) || { ok: false, items: [], msg: 'NAS 연결 안 됨' };
    ST.busy = false;
    ST.items = (r.items || []).filter((t) => t && Number.isFinite(+t.lat) && Number.isFinite(+t.lon) && t.url);
    for (const t of ST.items) t.range = Array.isArray(t.range) && t.range.length >= 3 && t.range.every((q) => Array.isArray(q) && Number.isFinite(+q[0]) && Number.isFinite(+q[1])) ? t.range.map((q) => [+q[0], +q[1]]) : null;
    $('stMsg').textContent = r.ok ? '' : (r.msg || 'NAS 연결 안 됨') + (r.cached && r.saved && ST.items.length ? ' (' + stDay(r.saved) + ')' : '');
    $('stMsg').title = r.why || '';
    $('stMsg').classList.toggle('warn', !r.ok);
    stCount(); stDraw();
  }
  function stOpen() {
    $('st').classList.remove('hide');
    stHome(); stDraw();                                           // 칸 크기는 지금 읽음 (숨은 창에서 rAF 가 멈춰도 그려지게)
    stLoad();
  }
  function stClose() { $('st').classList.add('hide'); stCard(null); }
  function sitesInit(info) {
    ST.key = (info && info.vworld) || '';
    const el = stEl(); let dn = null;
    const baseSet = (b) => { ST.base = b === 'Base' ? 'Base' : 'Satellite'; document.querySelectorAll('#stBase button[data-base]').forEach((e) => e.classList.toggle('on', e.dataset.base === ST.base)); };
    try { baseSet(localStorage.getItem('rv.map.base')); } catch (e) { baseSet('Satellite'); }
    document.querySelectorAll('#stBase button[data-base]').forEach((e) => e.addEventListener('click', () => {
      baseSet(e.dataset.base); try { localStorage.setItem('rv.map.base', ST.base); } catch (e2) { /* 저장소 없음 */ } stDraw();
    }));
    const nameSet = (on) => { ST.noName = !on; $('stName').classList.toggle('on', on); $('stName').setAttribute('aria-pressed', String(on)); };
    try { nameSet(localStorage.getItem('rv.map.name') !== '0'); } catch (e) { nameSet(true); }
    $('stName').addEventListener('click', () => {
      nameSet(!!ST.noName); try { localStorage.setItem('rv.map.name', ST.noName ? '0' : '1'); } catch (e2) { /* 저장소 없음 */ } stDraw();
    });
    $('bSites').addEventListener('click', stOpen);
    $('stX').addEventListener('click', stClose);
    document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && !$('st').classList.contains('hide')) stClose(); });
    $('stQ').addEventListener('input', () => { ST.q = $('stQ').value; stCard(null); stCount(); stDraw(); });
    el.addEventListener('pointerdown', (e) => {
      if (e.button !== 0 || e.target.closest('.stcard, .mbase')) return;
      dn = { x: e.clientX, y: e.clientY, cx: ST.cx, cy: ST.cy, hit: e.target.closest('[data-k], [data-g]'), moved: false };
      try { el.setPointerCapture(e.pointerId); } catch (e2) { /* 이미 뗀 포인터 */ }
    });
    el.addEventListener('pointermove', (e) => {
      if (!dn) return; const dx = e.clientX - dn.x, dy = e.clientY - dn.y;
      if (!dn.moved && Math.abs(dx) + Math.abs(dy) > 4) { dn.moved = true; el.classList.add('drag'); }
      if (dn.moved) { ST.cx = dn.cx - dx; ST.cy = dn.cy - dy; stDraw(); }
    });
    const up = () => {
      const d = dn; dn = null; el.classList.remove('drag');
      if (!d || d.moved) return;
      const g = d.hit ? ST.groups[+(d.hit.dataset.g != null ? d.hit.dataset.g : d.hit.dataset.k)] : null;
      if (g && g.items.length > 1 && ST.z < ST_ZMAX) {                // 묶음 = 그 자리로 두 단계 확대 (점이 풀림)
        stCard(null); stZoomAt(ST.z + 2, g.x, g.y); stDraw();
      } else if (g) { stCard(g.items); stFit(g.items); stDraw(); }                    // 점 (또는 끝까지 확대해도 같은 자리인 묶음) = 카드
      else { stCard(null); stDraw(); }
    };
    el.addEventListener('pointerup', up);
    el.addEventListener('pointercancel', () => { dn = null; el.classList.remove('drag'); });
    el.addEventListener('wheel', (e) => {
      e.preventDefault(); const r = el.getBoundingClientRect();
      stZoomAt(ST.z + (e.deltaY < 0 ? 1 : -1), e.clientX - r.left, e.clientY - r.top); stDraw();
    }, { passive: false });
    window.addEventListener('resize', () => { if (!$('st').classList.contains('hide')) stDraw(); });
    window.RVSites = { open: stOpen, close: stClose, draw: stDraw, _S: ST };
  }

  // ------------------------------------------------------------ 연결 설정 (JACK 1222 «API 키 · AI 연결 · NAS 설정을 하나로 · 팝업에서 탭으로»)
  // 왼쪽 설정 → [연결 설정] 하나 · 창 안 탭 셋 (API 키 · AI 연결 · NAS) · 탭을 열 때마다 그 탭 값을 다시 읽음 · 마지막에 본 탭을 기억
  const CONN = {};
  function connInit() {
    const tab = async (t) => {
      if (!CONN[t]) t = 'keys';
      document.querySelectorAll('#connTabs button').forEach((b) => { const on = b.dataset.tab === t; b.classList.toggle('on', on); b.setAttribute('aria-selected', on ? 'true' : 'false'); });
      ['keys', 'mcp', 'nas'].forEach((k) => $(k).classList.toggle('hide', k !== t));
      try { localStorage.setItem('dh.conn.tab', t); } catch (e) { /* 무시 */ }
      try { await CONN[t](); } catch (e) { /* 탭마다 제 알림 줄에 적음 */ }
    };
    const close = () => $('conn').classList.add('hide');
    $('bConn').addEventListener('click', async () => {
      let t = ''; try { t = localStorage.getItem('dh.conn.tab') || ''; } catch (e) { /* 무시 */ }
      $('conn').classList.remove('hide'); await tab(t || 'keys');
    });
    $('connTabs').addEventListener('click', (e) => { const b = e.target.closest('button[data-tab]'); if (b) tab(b.dataset.tab); });
    $('connClose').addEventListener('click', close);
    document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && !$('conn').classList.contains('hide')) close(); });
    window.RVConn = { open: (t) => { $('conn').classList.remove('hide'); return tab(t || 'keys'); }, close };
  }
  // ------------------------------------------------------------ NAS 설정 (JACK 1215 «회사 NAS 로 전환할 수 있게 사용자가 설정»)
  // 왼쪽 설정 → [NAS 설정] : 주소 · 웹 주소 · 올릴 폴더 · 계정 · 비밀번호 → [연결 시험] · [저장] (연결이 될 때만 저장) · [기본값] = 이 설정 지움
  function nasInit() {
    const msg = (t, k) => { const m = $('nasMsg'); m.textContent = t || ''; m.className = 'nasMsg' + (k ? ' ' + k : ''); };
    const vals = () => ({ Dsm: $('nasDsm').value, Web: $('nasWeb').value, Folder: $('nasFolder').value, User: $('nasUser').value, Pass: $('nasPass').value });
    let nasOwn = false;
    const busy = (on) => ['nasTest', 'nasSave', 'nasReset'].forEach((id) => { $(id).disabled = on || (id === 'nasReset' && !nasOwn); });   // [기본값] = 넣은 설정이 있을 때만
    const fill = async () => {
      const r = (await call('nas_get')) || {};
      nasOwn = !!r.own;
      $('nasDsm').value = r.Dsm || ''; $('nasWeb').value = r.Web || ''; $('nasFolder').value = r.Folder || ''; $('nasUser').value = r.User || ''; $('nasPass').value = '';
      $('nasPass').placeholder = r.own ? '바꿀 때만 입력' : '';
      $('nasSrc').textContent = r.src ? '' : '설정 없음';
      $('nasReset').disabled = !r.own;
    };
    CONN.nas = async () => { msg(''); await fill(); };
    const run = async (name, wait) => {
      busy(true); msg(wait);
      try { const r = (await call(name, vals())) || { ok: false, msg: '응답 없음' }; msg(r.msg || (r.ok ? '완료' : '실패'), r.ok ? 'ok' : 'bad'); return !!r.ok; }
      catch (e) { msg(String((e && e.message) || e), 'bad'); return false; }
      finally { busy(false); }
    };
    $('nasTest').addEventListener('click', () => run('nas_test', '연결 시험 중'));
    $('nasSave').addEventListener('click', async () => { if (await run('nas_set', '연결 확인 뒤 저장 중')) { const m = $('nasMsg').textContent; await fill(); msg(m, 'ok'); } });
    $('nasReset').addEventListener('click', async () => { busy(true); const r = (await call('nas_reset')) || {}; await fill(); busy(false); $('nasReset').disabled = true; msg(r.msg || '기본 설정', 'ok'); });
  }
  // ------------------------------------------------------------ API 키 (JACK 1215 «설정 안에서 관리 · 기본은 안 나타나게 · 추가하면 그걸로 업데이트»)
  // 칸은 늘 비어 있음 (기본 키 · 넣은 키 모두 화면에 안 보냄) · 칸 안 글 = «기본 키 사용 중» / «넣은 키 사용 중» · 넣고 [저장] = 그 키로 · [기본값] = 넣은 키 지움
  function keysInit() {
    const msg = (t, k) => { const m = $('keysMsg'); m.textContent = t || ''; m.className = 'nasMsg' + (k ? ' ' + k : ''); };
    const rows = [['vworld', 'keyVworld', 'keyVworldX'], ['kakao', 'keyKakao', 'keyKakaoX'], ['datago', 'keyDatago', 'keyDatagoX']];
    const fill = async () => {
      const r = (await call('keys_get')) || {};
      rows.forEach(([n, i, x]) => { const s = r[n] || {}; $(i).value = ''; $(i).placeholder = s.own ? '넣은 키 사용 중 · 바꿀 때만 입력' : s.have ? '기본 키 사용 중' : '키 없음'; $(x).disabled = !s.own; });
    };
    const busy = (on) => ['keysSave', 'keyVworldX', 'keyKakaoX', 'keyDatagoX'].forEach((id) => { if (on) $(id).disabled = true; else if (id === 'keysSave') $(id).disabled = false; });
    CONN.keys = async () => { msg(''); await fill(); };
    $('keysSave').addEventListener('click', async () => {
      busy(true); msg('확인 중');
      let r;
      try { r = (await call('keys_set', { vworld: $('keyVworld').value, kakao: $('keyKakao').value, datago: $('keyDatago').value })) || { ok: false, msg: '응답 없음' }; } catch (e) { r = { ok: false, msg: String((e && e.message) || e) }; }
      if (r.ok) await fill();
      busy(false); if (!r.ok) await fill().catch(() => {});
      msg(r.msg || (r.ok ? '저장' : '실패'), r.ok ? 'ok' : 'bad');
    });
    rows.forEach(([n, i, x]) => $(x).addEventListener('click', async () => { busy(true); const r = (await call('keys_reset', n)) || {}; await fill(); busy(false); msg(r.msg || '기본 키로', r.ok === false ? 'bad' : 'ok'); }));
  }
  // ------------------------------------------------------------ 오픈소스 고지 (JACK 1215 «홈 구석에 작은 버튼 하나로 확인»)
  function ossInit() {
    let file = '';
    $('bOss').addEventListener('click', async () => {
      $('ossText').textContent = '읽는 중'; $('oss').classList.remove('hide');
      const r = (await call('oss_text')) || { ok: false, msg: '응답 없음' };
      file = r.path || '';
      $('ossText').textContent = r.ok ? r.text : (r.msg || '고지 파일 없음');
      $('ossText').scrollTop = 0; $('ossFile').disabled = !file;
    });
    $('ossClose').addEventListener('click', () => $('oss').classList.add('hide'));
    $('ossFile').addEventListener('click', () => { if (file) call('show_file', file); });
    $('oss').addEventListener('pointerdown', (e) => { if (e.target === $('oss')) $('oss').classList.add('hide'); });
    document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && !$('oss').classList.contains('hide')) $('oss').classList.add('hide'); });
  }
  // ------------------------------------------------------------ AI 연결 (MCP) (JACK 1221 «MCP 관련 설정은 홈 설정에서») — Claude 가 말로 3D 설계를 만들게 연결 · 해제
  function mcpInit() {
    // ★[JACK 1221 «셋 중 하나 선택하고 나서 연동» · «콤보상자가 좋겠어»] 콤보에서 쓰는 AI 프로그램 하나를 고르고 → [연결]
    const msg = (t, k) => { const m = $('mcpMsg'); m.textContent = t || ''; m.className = 'nasMsg' + (k ? ' ' + k : ''); };
    const adv = (hide) => document.querySelectorAll('#mcp .mcpAdv').forEach((e) => { if (hide) e.classList.add('hide'); else e.classList.toggle('hide'); });
    let st = {};
    const show = () => {
      const s = st[$('mcpSel').value] || {};
      $('mcpS1').value = !s.have ? '설치 안 됨' : s.on ? '연결됨' : '연결 안 됨'; $('mcpB1').textContent = s.on ? '해제' : '연결'; $('mcpB1').disabled = !s.have;
      $('mcpCmd').value = st.cmd || '';
    };
    const fill = async () => { st = (await call('mcp_get')) || {}; show(); };
    $('mcpSel').addEventListener('change', () => { try { localStorage.setItem('dh.mcp.ai', $('mcpSel').value); } catch (e) { /* 무시 */ } msg(''); show(); });
    CONN.mcp = async () => {
      msg(''); adv(true); await fill();
      let v = ''; try { v = localStorage.getItem('dh.mcp.ai') || ''; } catch (e) { /* 무시 */ }
      if (!st[v]) v = ['code', 'desktop', 'codex', 'gemini'].find((k) => (st[k] || {}).on) || 'code';      // 고른 적 없으면 이미 연결된 것 · 없으면 Claude Code
      $('mcpSel').value = v; show();
    };
    $('mcpB1').addEventListener('click', async () => {
      const t = $('mcpSel').value;
      $('mcpB1').disabled = true; msg('확인 중');
      const r = (await call('mcp_set', { target: t, on: !((st[t] || {}).on) })) || { ok: false, msg: '응답 없음' };
      await fill(); msg(r.msg || (r.ok ? '됨' : '실패'), r.ok ? 'ok' : 'bad');
    });
    $('mcpMore').addEventListener('click', () => adv(false));
    $('mcpCopy').addEventListener('click', async () => { try { await navigator.clipboard.writeText($('mcpCmd').value); msg('복사', 'ok'); } catch (e) { $('mcpCmd').select(); msg('Ctrl+C 로 복사'); } });
  }
  ready(mcpInit);
  ready(connInit);
  ready(ossInit);
  ready(keysInit);
  ready(nasInit);
  ready(checkInit);
  ready(async () => {
    api = window.pywebview.api;
    const info = (await call('app_info')) || {};
    $('ver').textContent = 'v' + (info.version || '');
    document.querySelectorAll('.nav[data-page]').forEach((a) => a.addEventListener('click', () => showPage(a.dataset.page)));
    showPage('home');
    $('bOpen').addEventListener('click', async () => { const r = await call('pick_open'); if (r && !r.ok) toast(r.msg); });
    // 패키지 파일 (.aerosite) 열기 = 문서 폴더에 풀고 그 프로젝트로 (JACK 1214)
    $('bOpenPkg').addEventListener('click', async () => { const b = $('bOpenPkg'), t = b.querySelector('span'); if (b.disabled) return; b.disabled = true; t.textContent = '여는 중';
      try { const r = await call('open_package'); if (r && !r.ok) toast(r.msg); } finally { b.disabled = false; t.textContent = '패키지 열기'; } });
    window.__rvToast = (m) => toast(m);
    $('bCreate').addEventListener('click', () => window.RVEdit && window.RVEdit.open());
    $('jobPill').addEventListener('click', () => {
      if (window.RVMap && window.RVMap._S.job) window.RVMap.open(); else if (window.RVEdit) window.RVEdit.open();
    });
    $('bMapping').addEventListener('click', () => window.RVMap && window.RVMap.open());
    $('bDesign').addEventListener('click', () => window.RVDesign && window.RVDesign.open());
    if (window.RVEdit) window.RVEdit.init(info);
    if (window.RVMap) window.RVMap.init(info);
    if (window.RVDesign) window.RVDesign.init(info);
    if (window.RVCluster) window.RVCluster.init();
    sitesInit(info);
  });
  heroStart();           // 그림은 파이썬 연결과 무관 (먼저 움직이기 시작)
})();
