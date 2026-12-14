/* 드론 로드뷰 — 간이 도로 셈 (JACK 1214 «부지정지 안 도로 작성 · 선 + 종류만 고르면 기준 값으로 도로 · 개략 확인용»)
 * 화면과 떼어 둔 셈만: 중심선 둥글림 · 종단 높이 · 횡단 (차로 · 길어깨 · 사면 · 소단) · 그물 · 수량 · 알림. 계획 = 계획_간이도로.md.
 * 3D 매핑 화면 (viewer/map3d.js) 이 부름 · node 로도 시험 (module.exports · viewer_test/check_road_calc.js).
 *
 * 접점:
 *   RV_ROAD.TYPES · ORDER · BASIS          → 도로 종류 표 (계획서 2장) · 고르는 차례 · 근거 글 (화면 한 줄)
 *   RV_ROAD.defaults(typeKey)              → 매개변수 묶음 (종류 값 + 공통 기본값 · 모르는 열쇠 = 국지도로)
 *   RV_ROAD.clean(prm)                     → {ok, msg, prm} 빈 값 = 종류 기본값 · 범위 밖 = 끝값 · 숫자 아님 = ok:false
 *   RV_ROAD.build(pts, prm, ground, opt)   → 도로 (pts = 중심선 [[E, N], …] · ground(e, n) = 땅 표고 · 없으면 NaN/null)
 *                                            opt = {step (단면 간격 m · 기본 2), org ([E, N] · mesh.pos 를 이 점 기준으로)}
 *   RV_ROAD.heightAt(res, e, n)            → 그 자리 계획면 높이 (도로 · 사면 밖 = NaN) · 처음 부를 때 격자를 만들어 둠
 * 좌표 = E (동) · N (북) · Z (표고) m 그대로. mesh.pos 만 mesh.org 를 뺀 값 (Float32 에 큰 좌표를 담으면 6 cm 씩 뭉개져서).
 * 예외를 던지지 않음: 못 셈 = {ok:false, msg} (나머지 칸은 빈 꼴 그대로 · 부르는 쪽이 그냥 안 그리면 됨).
 */
(function (root) {
  'use strict';
  const BASIS = '도로의 구조·시설 기준에 관한 규칙 (2015 시행본) · 개략 검토용';
  // 도로 종류 (계획서 2장 표) · radius = 최소 평면곡선 반지름 (편경사 6 % · 제19조) · gradeFlat / gradeMnt = 최대 종단경사 평지 / 산지 % (제25조)
  // 관리용 1차로 = 규칙의 차로 표에 없는 꼴 (배수지 · 가압장 진입) → 길어깨 0.5 m 는 계획서에서 정한 값 · outside = «규칙 밖» 표시
  const TYPES = {
    mgmt: { name: '관리용 도로 (1차로)', short: '관리용 도로', speed: 20, lanes: 1, laneW: 3.0, shoulder: 0.5, width: 4.0, radius: 15, gradeFlat: 8, gradeMnt: 16, outside: true, note: '규칙 밖 · 관리용' },
    access: { name: '진입도로 (2차로 · 국지)', short: '진입도로', speed: 30, lanes: 2, laneW: 3.0, shoulder: 1.0, width: 8.0, radius: 30, gradeFlat: 8, gradeMnt: 16, outside: false, note: '' },
    local: { name: '국지도로 (2차로)', short: '국지도로', speed: 40, lanes: 2, laneW: 3.0, shoulder: 1.0, width: 8.0, radius: 60, gradeFlat: 7, gradeMnt: 15, outside: false, note: '', def: true },
    collector: { name: '집산도로 (2차로)', short: '집산도로', speed: 60, lanes: 2, laneW: 3.25, shoulder: 1.5, width: 9.5, radius: 140, gradeFlat: 7, gradeMnt: 10, outside: false, note: '' },
    // 직접 입력 = 기준 값 없음 (처음 숫자는 국지도로 · 반지름 알림은 넣은 반지름보다 줄었을 때만)
    custom: { name: '직접 입력', short: '도로', speed: null, lanes: null, laneW: null, shoulder: null, width: null, radius: null, gradeFlat: null, gradeMnt: null, outside: false, note: '', custom: true },
  };
  const ORDER = ['mgmt', 'access', 'local', 'collector', 'custom'];
  const DEF_TYPE = 'local';
  const PROFILES = ['terrain', 'ends', 'points'];
  const NUM = ['lanes', 'laneW', 'shoulder', 'cross', 'cutSlope', 'fillSlope', 'benchH', 'benchW', 'radius', 'maxGrade'];
  const LABEL = { lanes: '차로 수', laneW: '차로 폭', shoulder: '길어깨', cross: '횡단경사', cutSlope: '절토 사면', fillSlope: '성토 사면',
    benchH: '소단 높이', benchW: '소단 폭', radius: '반지름', maxGrade: '최대 종단경사' };
  // 범위 밖 = 끝값으로 (차로 = 1 · 2 만 · 4차로 이상은 계획서 범위 밖 · 소단 높이 0 = 소단 없음 · 반지름 0 = 둥글림 없음)
  const LIM = { lanes: [1, 2], laneW: [1, 6], shoulder: [0, 5], cross: [0, 10], cutSlope: [0.1, 10], fillSlope: [0.1, 10],
    benchH: [0, 50], benchW: [0, 20], radius: [0, 3000], maxGrade: [0.5, 50] };

  const MIN_TURN = 0.5 * Math.PI / 180;   // 이보다 덜 꺾인 꼭짓점 = 둥글림 없음
  const DUP = 0.01;                       // m, 이웃 점이 이보다 가까우면 같은 점 (하나로)
  const STEP = 2;                         // m, 단면 간격 기본
  const ARC_DA = 3 * Math.PI / 180;       // 굽은 곳 단면 = 3° 넘지 않게 · 그리고 직선 간격의 반 (굽은 곳 사면이 덜 끊겨 보이게)
  const SMOOTH_W = 30;                    // m, «지형 따라» 땅 높이 고르는 길이 (이동 평균 창)
  const VC_H = 10;                        // m, «꼭짓점 높이 직접» 꺾이는 곳 앞뒤 포물선 길이
  const FLAT = 0.005;                     // m, 땅 − 계획면이 이 안이면 사면 없음
  const DT = 0.25;                        // m, 사면이 땅과 만나는 점 찾는 걸음 (부지정지 GD_DT 와 같음)
  const MAXW = 60;                        // m, 사면 가로 한도 (넘으면 거기서 자름)
  const QSTEP = 0.25;                     // m, 단면 넓이 띠 폭 (부지정지 수량 격자와 같은 굵기)
  const HCELL = 4;                        // m, heightAt 격자 칸
  const R2D = 180 / Math.PI;

  const isNum = (v) => (typeof v === 'number' ? Number.isFinite(v) : typeof v === 'string' && v.trim() !== '' && Number.isFinite(Number(v)));
  const given = (v) => v !== undefined && v !== null && v !== '';
  const clamp = (v, a, b) => (v < a ? a : v > b ? b : v);
  const fm = (v) => String(v >= 10 ? Math.round(v) : Math.round(v * 10) / 10);   // 글 숫자 (10 아래만 소수 한 자리)
  const unit = (x, y, fx, fy) => { const l = Math.hypot(x, y); return l > 1e-12 ? [x / l, y / l] : [fx, fy]; };

  // ---------------------------------------------------------------- 매개변수
  function defaults(key) {
    const k = TYPES[key] ? key : DEF_TYPE, t = TYPES[k].custom ? TYPES[DEF_TYPE] : TYPES[k];
    return { type: k, lanes: t.lanes, laneW: t.laneW, shoulder: t.shoulder, cross: 2, cutSlope: 1.0, fillSlope: 1.5, benchH: 5, benchW: 1,
      radius: t.radius, maxGrade: t.gradeMnt, profile: 'terrain', z0: null, z1: null, zs: [] };
  }
  // 빈 칸 = 종류 기본값 · 범위 밖 = 끝값 · 숫자 아님 (NaN · 글자) = ok:false. 높이 (z0 · z1 · zs) 는 고르는 값이라 비면 null (= 땅 높이 씀)
  function clean(p) {
    if (p !== undefined && p !== null && typeof p !== 'object') return { ok: false, msg: '매개변수 오류', prm: null };
    p = p || {};
    const d = defaults(p.type), o = { type: d.type };
    for (const k of NUM) {
      if (!given(p[k])) { o[k] = d[k]; continue; }
      if (!isNum(p[k])) return { ok: false, msg: '숫자 아님 · ' + LABEL[k], prm: null };
      o[k] = clamp(Number(p[k]), LIM[k][0], LIM[k][1]);
    }
    o.lanes = Math.round(o.lanes);
    o.profile = PROFILES.indexOf(p.profile) >= 0 ? p.profile : d.profile;
    const zv = (v) => (given(v) && isNum(v) ? Number(v) : null);
    o.z0 = zv(p.z0); o.z1 = zv(p.z1);
    o.zs = Array.isArray(p.zs) ? p.zs.map(zv) : [];
    return { ok: true, msg: '', prm: o };
  }

  // ---------------------------------------------------------------- 종단 도우미
  // 빈 값 (NaN) = 앞뒤 아는 값 사이 직선 · 끝은 가장 가까운 값 그대로 · 아는 값이 없으면 null
  function fillGaps(s, v) {
    const N = v.length, o = new Float64Array(N);
    let prev = -1;
    for (let i = 0; i < N; i++) {
      if (!Number.isFinite(v[i])) continue;
      o[i] = v[i];
      if (prev < 0) for (let j = 0; j < i; j++) o[j] = v[i];
      else for (let j = prev + 1; j < i; j++) o[j] = v[prev] + (v[i] - v[prev]) * (s[j] - s[prev]) / (s[i] - s[prev]);
      prev = i;
    }
    if (prev < 0) return null;
    for (let j = prev + 1; j < N; j++) o[j] = v[prev];
    return o;
  }
  // 이동 평균 (창 W m · 간격이 고르지 않아 누적 적분 차로 셈 · 끝은 창이 잘린 만큼만)
  function smooth(s, g, W) {
    const N = s.length, I = new Float64Array(N), L = s[N - 1], o = new Float64Array(N);
    for (let i = 1; i < N; i++) I[i] = I[i - 1] + (g[i] + g[i - 1]) / 2 * (s[i] - s[i - 1]);
    const integ = (x) => {                                   // ∫0^x g ds (g = 측점 사이 직선)
      if (x <= s[0]) return 0;
      if (x >= L) return I[N - 1];
      let lo = 0, hi = N - 1;
      while (hi - lo > 1) { const md = (lo + hi) >> 1; if (s[md] <= x) lo = md; else hi = md; }
      const ds = s[hi] - s[lo], t = x - s[lo], sl = ds > 0 ? (g[hi] - g[lo]) / ds : 0;
      return I[lo] + g[lo] * t + 0.5 * sl * t * t;
    };
    for (let i = 0; i < N; i++) {
      const a = Math.max(0, s[i] - W / 2), b = Math.min(L, s[i] + W / 2);
      o[i] = b - a > 1e-9 ? (integ(b) - integ(a)) / (b - a) : g[i];
    }
    return o;
  }
  // 경사 눌러 맞춤: 앞 → 뒤 한 번 · 뒤 → 앞 한 번 (이웃 측점 차 ≤ gmax × 거리) → 두 줄의 평균.
  // 두 줄이 다 기준 안이면 평균도 기준 안 (|Δ평균| ≤ (|Δf| + |Δb|) / 2). 한쪽으로만 누르면 끝쪽에 깎기 · 쌓기가 몰려서 평균을 씀.
  function limitGrade(s, z, gmax) {
    const N = z.length, f = Float64Array.from(z), b = Float64Array.from(z);
    for (let i = 1; i < N; i++) { const d = gmax * (s[i] - s[i - 1]); f[i] = clamp(f[i], f[i - 1] - d, f[i - 1] + d); }
    for (let i = N - 2; i >= 0; i--) { const d = gmax * (s[i + 1] - s[i]); b[i] = clamp(b[i], b[i + 1] - d, b[i + 1] + d); }
    for (let i = 0; i < N; i++) z[i] = (f[i] + b[i]) / 2;
  }
  // 꼭짓점 높이 직접: 측점 vs · 높이 zv 사이 직선 + 꺾이는 곳 앞뒤 h (≤ 10 m · 양옆 구간의 반) 포물선 (앞 경사 → 뒤 경사로 고르게 바뀜)
  function vcurve(vs, zv, s) {
    const m = vs.length - 1;
    let lo = 0, hi = m;
    while (hi - lo > 1) { const md = (lo + hi) >> 1; if (vs[md] <= s) lo = md; else hi = md; }
    const gr = (j) => (zv[j + 1] - zv[j]) / (vs[j + 1] - vs[j]);
    let z = zv[lo] + gr(lo) * (s - vs[lo]);
    for (const j of [lo, lo + 1]) {
      if (j <= 0 || j >= m) continue;
      const h = Math.min(VC_H, (vs[j] - vs[j - 1]) / 2, (vs[j + 1] - vs[j]) / 2);
      if (!(h > 1e-6) || Math.abs(s - vs[j]) >= h) continue;
      const g1 = gr(j - 1), g2 = gr(j), x = s - (vs[j] - h);
      z = zv[j] - g1 * h + g1 * x + (g2 - g1) / (4 * h) * x * x;
    }
    return z;
  }

  // ---------------------------------------------------------------- 사면 (부지정지 gdProf · gdRay 와 같은 셈)
  // 길어깨 끝에서 d m 나간 곳의 사면 높이 차 (1:n · bh 높이마다 bw 평평한 소단) → [높이 차, 소단 위?]
  function prof(d, n, bh, bw) {
    if (!(bh > 0 && bw > 0)) return [d / n, false];
    const s = bh * n, k = Math.floor(d / (s + bw)), r = d - k * (s + bw);
    return r > s ? [(k + 1) * bh, true] : [k * bh + r / n, false];
  }

  // ---------------------------------------------------------------- 빈 결과 (못 셈)
  function empty(msg) {
    return { ok: false, msg: msg, axis: [], fillets: [], sections: [],
      mesh: { pos: new Float32Array(0), idx: new Uint32Array(0), kind: new Uint8Array(0), org: [0, 0] },
      lines: [], edge: [], qty: { len: 0, pave: 0, cut: 0, fill: 0, area: 0, cutSlopeArea: 0, fillSlopeArea: 0 }, warns: [] };
  }

  // ---------------------------------------------------------------- 도로 만들기
  function build(pts, prm, ground, opt) {
    try { return build0(pts, prm, ground, opt && typeof opt === 'object' ? opt : {}); }
    catch (err) { const o = empty('셈 오류'); o.err = String(err && err.message); return o; }
  }

  function build0(pts, prm, ground, opt) {
    if (typeof ground !== 'function') return empty('땅 함수 없음');
    const c = clean(prm);
    if (!c.ok) return empty(c.msg);
    const P = c.prm;
    if (!Array.isArray(pts) || pts.length < 2) return empty('점 2개 미만');
    const V = [], VI = [];                                   // 다듬은 꼭짓점 · 그 원래 번호
    for (let i = 0; i < pts.length; i++) {
      const q = pts[i];
      if (!q || !isNum(q[0]) || !isNum(q[1])) return empty('좌표 오류');
      const e = Number(q[0]), n = Number(q[1]), l = V[V.length - 1];
      if (l && Math.hypot(e - l[0], n - l[1]) < DUP) continue;   // 같은 점 겹침 = 하나로
      V.push([e, n]); VI.push(i);
    }
    if (V.length < 2) return empty('길이 0');
    const st = isNum(opt.step) ? clamp(Number(opt.step), 0.25, 50) : STEP;
    const G = (e, n) => { let v; try { v = ground(e, n); } catch (_) { return NaN; } return typeof v === 'number' && Number.isFinite(v) ? v : NaN; };
    const warns = [];

    // ---- 굽은 곳: 꼭짓점마다 원호 (접선 길이 T = r tan(꺾임/2) · 양옆 직선의 반 안에 안 들어가면 들어가는 만큼 r 을 줄임)
    const m = V.length - 1, sL = [], sU = [];
    for (let k = 0; k < m; k++) { const dx = V[k + 1][0] - V[k][0], dy = V[k + 1][1] - V[k][1], l = Math.hypot(dx, dy); sL.push(l); sU.push([dx / l, dy / l]); }
    const T0 = TYPES[P.type], need = T0.custom ? P.radius : T0.radius;
    const FL = [], fillets = [];
    for (let k = 1; k < m; k++) {
      const u1 = sU[k - 1], u2 = sU[k], ang = Math.atan2(u1[0] * u2[1] - u1[1] * u2[0], u1[0] * u2[0] + u1[1] * u2[1]), a = Math.abs(ang);
      if (a < MIN_TURN) continue;
      const tn = Math.tan(a / 2), avail = Math.min(sL[k - 1], sL[k]) / 2;
      let r = P.radius, T = r * tn, short = false;
      if (T > avail) { T = avail; r = T / tn; short = true; }
      if (!(r > 1e-3)) { r = 0; T = 0; }                    // 거의 되돌아가는 꺾임 · 반지름 0 = 둥글림 없음
      FL[k] = { r: r, T: T, a: a, sg: ang > 0 ? 1 : -1, f: fillets.length, mid: V[k] };
      fillets.push({ i: VI[k], e: V[k][0], n: V[k][1], ang: a * R2D, r: r, need: need, short: short, s: 0 });
    }
    // ---- 중심선 = 직선 · 원호 이음 (원호 중심 = 시작점에서 왼쪽 (sg = 1) / 오른쪽 (−1) 으로 r)
    const EL = [];
    const pushLine = (p0, p1, u, cdir, v0) => EL.push({ k: 0, len: Math.hypot(p1[0] - p0[0], p1[1] - p0[1]), p0: p0, u: u, cdir: cdir, v0: v0 });
    const pushArc = (p0, u, f, v) => EL.push({ k: 1, len: f.r * f.a, p0: p0, u: u, r: f.r, sg: f.sg, cx: p0[0] - f.sg * f.r * u[1], cy: p0[1] + f.sg * f.r * u[0], v: v });
    const at = (el, a) => {                                  // 요소 위 a m → [e, n, dx, dy]
      if (el.k === 0) return [el.p0[0] + el.u[0] * a, el.p0[1] + el.u[1] * a, el.u[0], el.u[1]];
      const th = el.sg * a / el.r, co = Math.cos(th), si = Math.sin(th), wx = el.p0[0] - el.cx, wy = el.p0[1] - el.cy;
      return [el.cx + wx * co - wy * si, el.cy + wx * si + wy * co, el.u[0] * co - el.u[1] * si, el.u[0] * si + el.u[1] * co];
    };
    let cur = V[0], cdir = null, v0 = 0;
    for (let k = 1; k <= m; k++) {
      const u = sU[k - 1], f = k < m ? FL[k] : null;
      if (f && f.r > 0) {
        const tc = [V[k][0] - u[0] * f.T, V[k][1] - u[1] * f.T];
        pushLine(cur, tc, u, cdir, v0); pushArc(tc, u, f, k);
        cur = [V[k][0] + sU[k][0] * f.T, V[k][1] + sU[k][1] * f.T]; cdir = null; v0 = -1;
      } else {
        pushLine(cur, V[k], u, cdir, v0);
        cur = V[k]; v0 = k;
        // 둥글림 없는 꺾임 (0.5° 미만 · 반지름 0) = 그 점 단면 방향은 두 직선 방향의 가운데
        cdir = k < m ? unit(u[0] + sU[k][0], u[1] + sU[k][1], sU[k][0], sU[k][1]) : null;
      }
    }
    // ---- 축 측점: 직선 = step · 원호 = min(step/2, 3°) · 요소 시작점은 늘 넣음 · vs = 꼭짓점 측점 (원호 가운데 · 둥글림 없으면 그 점)
    const AX = [], vs = new Float64Array(m + 1);
    let S = 0;
    for (const el of EL) {
      if (el.v0 >= 0) vs[el.v0] = S;
      if (el.k === 1) { vs[el.v] = S + el.len / 2; FL[el.v].mid = at(el, el.len / 2); }
      if (el.len < 1e-3) { S += el.len; continue; }            // 원호 사이 길이 0 직선 등
      const h = el.k === 1 ? Math.min(st / 2, Math.max(0.2, el.r * ARC_DA)) : st, nn = Math.max(1, Math.ceil(el.len / h - 1e-9));
      for (let j = 0; j < nn; j++) {
        const a = el.len * j / nn, p = at(el, a);
        AX.push({ s: S + a, e: p[0], n: p[1], dir: j === 0 && el.cdir ? el.cdir : [p[2], p[3]] });
      }
      S += el.len;
    }
    AX.push({ s: S, e: V[m][0], n: V[m][1], dir: sU[m - 1].slice() });
    vs[m] = S;
    const N = AX.length, L = S, sA = new Float64Array(N), gA = new Float64Array(N);
    for (let i = 0; i < N; i++) { sA[i] = AX[i].s; gA[i] = G(AX[i].e, AX[i].n); }
    for (let k = 1; k < m; k++) {
      const f = FL[k];
      if (!f) continue;
      const fl = fillets[f.f];
      fl.s = vs[k];
      if (!T0.custom && fl.r < need - 0.01) {                // 직접 입력 = 기준 없음 → 줄였을 때만 알림 (아래 줄)
        const tx = fl.r < 0.05 ? '둥글림 없음 · 기준 ' + fm(need) + ' m' : '반지름 ' + fm(fl.r) + ' m · 기준 ' + fm(need) + ' m 미달' + (fl.short ? ' · 직선 짧음' : '');
        warns.push({ kind: 'radius', s: vs[k], e: f.mid[0], n: f.mid[1], text: tx });
      } else if (fl.short) warns.push({ kind: 'radius', s: vs[k], e: f.mid[0], n: f.mid[1], text: '반지름 ' + fm(P.radius) + ' → ' + fm(fl.r) + ' m · 직선 짧음' });
    }

    // ---- 종단 (계획고)
    let zA;
    if (P.profile === 'terrain') {
      const gf = fillGaps(sA, gA);
      if (!gf) return empty('땅 높이 없음');
      zA = smooth(sA, gf, SMOOTH_W);
      limitGrade(sA, zA, P.maxGrade / 100);
    } else if (P.profile === 'ends') {
      const gf = fillGaps(sA, gA);
      const z0 = P.z0 !== null ? P.z0 : gf ? gf[0] : NaN, z1 = P.z1 !== null ? P.z1 : gf ? gf[N - 1] : NaN;
      if (!Number.isFinite(z0) || !Number.isFinite(z1)) return empty('시점 · 종점 높이 없음');
      zA = sA.map((s) => z0 + (z1 - z0) * s / L);
    } else {
      const zv = new Float64Array(m + 1);
      for (let k = 0; k <= m; k++) { const q = P.zs[VI[k]]; zv[k] = q !== null && q !== undefined ? q : G(V[k][0], V[k][1]); }   // zs = 원래 점 번호로
      const zf = fillGaps(vs, zv);
      if (!zf) return empty('꼭짓점 높이 없음');
      zA = sA.map((s) => vcurve(vs, zf, s));
    }
    const grA = new Float64Array(N);                         // 측점 i → i+1 경사 % (끝 = 앞 구간)
    for (let i = 0; i + 1 < N; i++) { const ds = sA[i + 1] - sA[i]; grA[i] = ds > 1e-9 ? (zA[i + 1] - zA[i]) / ds * 100 : (i ? grA[i - 1] : 0); }
    if (N > 1) grA[N - 1] = grA[N - 2];
    // 경사 알림 = 기준을 넘는 구간마다 하나 (가장 급한 자리)
    const glim = P.maxGrade + 0.005;
    for (let i = 0; i + 1 < N;) {
      if (Math.abs(grA[i]) <= glim) { i++; continue; }
      let j = i, w = i;
      while (j + 1 < N && Math.abs(grA[j]) > glim) { if (Math.abs(grA[j]) > Math.abs(grA[w])) w = j; j++; }
      warns.push({ kind: 'grade', s: sA[w], e: AX[w].e, n: AX[w].n, text: '종단경사 ' + Math.abs(grA[w]).toFixed(1) + ' % · 기준 ' + fm(P.maxGrade) + ' % 초과' });
      i = j;
    }
    const axis = AX.map((a, i) => ({ s: a.s, e: a.e, n: a.n, z: zA[i], g: gA[i], dir: a.dir, grade: grA[i] }));

    // ---- 횡단: 템플릿 [u (왼쪽 +), 가운데 대비 높이] — 가운데 · 차로 끝 · 길어깨 끝
    // 2차로 = 가운데가 높은 양쪽 내림 · 1차로 = 가운데 = 차로 가운데 · 오른쪽으로 한 번에 내림. 길어깨도 같은 경사.
    const hl = P.lanes * P.laneW / 2, ws = hl + P.shoulder, cs = P.cross / 100, one = P.lanes === 1;
    const TPL = [[[0, 0], [hl, one ? cs * hl : -cs * hl], [ws, one ? cs * ws : -cs * ws]], [[0, 0], [-hl, -cs * hl], [-ws, -cs * ws]]];
    // 사면 하나: 길어깨 끝 (ox, oy, oz) 에서 바깥 (dx, dy) 으로 · 땅이 높으면 절토 (1:cutSlope 올라감) · 낮으면 성토 (1:fillSlope 내려감)
    // 0.25 m 걸음 → 부호가 바뀌면 이분법 · 60 m 까지 못 만나면 자름 (trunc) · 땅 모름 = 사면 없음 / 거기서 멈춤 (nog)
    const slope = (ox, oy, oz, dx, dy) => {
      const g0 = G(ox, oy);
      if (!Number.isFinite(g0)) return { side: 0, pts: [], t: [], trunc: false, nog: true };
      const side = g0 > oz + FLAT ? 1 : g0 < oz - FLAT ? -1 : 0;
      if (!side) return { side: 0, pts: [], t: [], trunc: false, nog: false };
      const n = side > 0 ? P.cutSlope : P.fillSlope, bh = P.benchH, bw = P.benchW;
      const f = (t) => { const g = G(ox + dx * t, oy + dy * t); return Number.isFinite(g) ? side * (g - oz) - prof(t, n, bh, bw)[0] : NaN; };   // > 0 = 아직 깎거나 쌓을 것
      let a = 0, te = 0, trunc = false, nog = false;
      for (;;) {
        const b = Math.min(a + DT, MAXW), fb = f(b);
        if (Number.isNaN(fb)) { te = a; nog = true; break; }
        if (!(fb > 0)) {
          let lo = a, hi = b;
          for (let i = 0; i < 14; i++) { const md = (lo + hi) / 2; if (f(md) > 0) lo = md; else hi = md; }   // 걸음 안에서 땅이 갑자기 모름이 되면 NaN > 0 = 거짓 → 가까운 쪽
          te = (lo + hi) / 2; break;
        }
        if (b >= MAXW) { te = MAXW; trunc = true; break; }
        a = b;
      }
      const tl = [];
      if (bh > 0 && bw > 0) for (let k = 0, sl = bh * n; k * (sl + bw) + sl < te - 1e-6; k++) tl.push(k * (sl + bw) + sl, (k + 1) * (sl + bw));   // 소단 시작 · 끝
      const ts = tl.filter((t) => t < te - 1e-6);
      if (te > 1e-6) ts.push(te);
      return { side: side, t: ts, pts: ts.map((t) => [ox + dx * t, oy + dy * t, oz + side * prof(t, n, bh, bw)[0]]), trunc: trunc, nog: nog };
    };
    // 단면 넓이 (계획면과 땅 사이 · 꺾은선 마디마다 0.25 m 안 띠 · 띠 가운데 땅 · 땅 모름 띠는 뺌) → [절토, 성토] m²
    const area = (pl) => {
      let cA = 0, fA = 0;
      for (let k = 0; k + 1 < pl.length; k++) {
        const p = pl[k], q = pl[k + 1], h = Math.hypot(q[0] - p[0], q[1] - p[1]);
        if (h < 1e-9) continue;
        const nn = Math.max(1, Math.ceil(h / QSTEP - 1e-9)), w = h / nn;
        for (let j = 0; j < nn; j++) {
          const t = (j + 0.5) / nn, g = G(p[0] + (q[0] - p[0]) * t, p[1] + (q[1] - p[1]) * t);
          if (!Number.isFinite(g)) continue;
          const d = g - (p[2] + (q[2] - p[2]) * t);
          if (d > 0) cA += d * w; else fA -= d * w;
        }
      }
      return [cA, fA];
    };
    const sections = [], SD = [];                            // SD[i] = 좌우 [{side, t}] (그물 지퍼용)
    let cut = 0, fill = 0, gWarn = false;
    const prevTr = [false, false];
    for (let i = 0; i < N; i++) {
      const a = AX[i], nx = -a.dir[1], ny = a.dir[0], z = zA[i], lr = [], sd2 = [];
      let cA = 0, fA = 0;
      for (let sd = 0; sd < 2; sd++) {
        const pl = TPL[sd].map((q) => [a.e + nx * q[0], a.n + ny * q[0], z + q[1]]), se = pl[2], sg = sd === 0 ? 1 : -1;
        const r = slope(se[0], se[1], se[2], nx * sg, ny * sg);
        for (const q of r.pts) pl.push(q);
        if (r.nog && !gWarn) { gWarn = true; warns.push({ kind: 'ground', s: a.s, e: se[0], n: se[1], text: '땅 높이 없음 · 포장만' }); }
        if (r.trunc && !prevTr[sd]) { const q = r.pts[r.pts.length - 1]; warns.push({ kind: 'slope', s: a.s, e: q[0], n: q[1], text: '사면 ' + MAXW + ' m 넘음 · 잘림' }); }
        prevTr[sd] = r.trunc;
        const ar = area(pl);
        cA += ar[0]; fA += ar[1];
        lr.push(pl); sd2.push({ side: r.side, t: [0].concat(r.t), trunc: r.trunc });
      }
      if (i) { const ds = sA[i] - sA[i - 1]; cut += (sections[i - 1].cut + cA) / 2 * ds; fill += (sections[i - 1].fill + fA) / 2 * ds; }   // 양단면 평균법
      sections.push({ s: a.s, left: lr[0], right: lr[1], side: [sd2[0].side, sd2[1].side], trunc: [sd2[0].trunc, sd2[1].trunc], cut: cA, fill: fA });
      SD.push(sd2);
    }

    // ---- 그물: 단면마다 꼭짓점 (가운데 하나 + 좌우 나머지) · 포장 = 이웃 단면 같은 번호끼리 네모 · 사면 = 길어깨 끝에서 거리 (t) 순 지퍼
    const org = Array.isArray(opt.org) && isNum(opt.org[0]) && isNum(opt.org[1]) ? [Number(opt.org[0]), Number(opt.org[1])] : [Math.round(V[0][0]), Math.round(V[0][1])];
    const POS = [], IDX = [], KIND = [], ROW = [];
    const vtx = (p) => { POS.push(p[0] - org[0], p[1] - org[1], p[2]); return POS.length / 3 - 1; };
    for (const sec of sections) {
      const c0 = vtx(sec.left[0]), row = [[c0], [c0]];
      for (let k = 1; k < sec.left.length; k++) row[0].push(vtx(sec.left[k]));
      for (let k = 1; k < sec.right.length; k++) row[1].push(vtx(sec.right[k]));
      ROW.push(row);
    }
    let pArea = 0, cSA = 0, fSA = 0;
    // 세모 하나: 위에서 봐 반시계로 맞춤 (화면 조명용) · 위에서 넓이 0 (길어깨 0 등) = 뺌
    const tri = (a, b, c, k) => {
      const ax = POS[3 * a], ay = POS[3 * a + 1], az = POS[3 * a + 2], bx = POS[3 * b] - ax, by = POS[3 * b + 1] - ay, bz = POS[3 * b + 2] - az;
      const cx = POS[3 * c] - ax, cy = POS[3 * c + 1] - ay, cz = POS[3 * c + 2] - az, cr = bx * cy - by * cx;
      if (Math.abs(cr) < 1e-10) return;
      if (cr > 0) IDX.push(a, b, c); else IDX.push(a, c, b);
      KIND.push(k);
      pArea += Math.abs(cr) / 2;
      if (k >= 2) {                                          // 사면 넓이 = 비탈 면 그대로 (위에서 본 넓이 아님 · 사면 보호공 수량용)
        const x = by * cz - bz * cy, y = bz * cx - bx * cz, a3 = Math.hypot(x, y, cr) / 2;
        if (k === 2) cSA += a3; else fSA += a3;
      }
    };
    const quad = (a, b, c, d, k) => { tri(a, b, c, k); tri(a, c, d, k); };
    for (let i = 0; i + 1 < N; i++) {
      for (let sd = 0; sd < 2; sd++) {
        const A = ROW[i][sd], B = ROW[i + 1][sd];
        quad(A[0], A[1], B[1], B[0], 0);
        quad(A[1], A[2], B[2], B[1], 1);
        const ta = SD[i][sd].t, tb = SD[i + 1][sd].t, ka = SD[i][sd].side > 0 ? 2 : 3, kb = SD[i + 1][sd].side > 0 ? 2 : 3;
        const na = ta.length, nb = tb.length;
        let p = 0, q = 0;
        while (p < na - 1 || q < nb - 1) {
          if (q >= nb - 1 || (p < na - 1 && ta[p + 1] <= tb[q + 1])) { tri(A[2 + p], A[3 + p], B[2 + q], ka); p++; }
          else { tri(A[2 + p], B[3 + q], B[2 + q], kb); q++; }
        }
      }
    }
    const mesh = { pos: Float32Array.from(POS), idx: Uint32Array.from(IDX), kind: Uint8Array.from(KIND), org: org };

    // ---- 그리기 선 · 바깥 테두리 (왼쪽 사면 끝 시점 → 종점 · 오른쪽 사면 끝 종점 → 시점 · 첫 점으로 닫음)
    const lineOf = (key, j) => sections.map((sc) => sc[key][j]);
    const lines = [{ k: 'lane', pts: lineOf('left', 1) }, { k: 'lane', pts: lineOf('right', 1) }];
    if (!one) lines.push({ k: 'center', pts: lineOf('left', 0) });
    if (P.shoulder > 1e-6) lines.push({ k: 'shoulder', pts: lineOf('left', 2) }, { k: 'shoulder', pts: lineOf('right', 2) });
    const edge = sections.map((sc) => sc.left[sc.left.length - 1]).concat(sections.map((sc) => sc.right[sc.right.length - 1]).reverse());
    edge.push(edge[0]);

    warns.sort((x, y) => x.s - y.s);
    return { ok: true, msg: '', basis: BASIS, prm: P, need: need, width: 2 * ws,
      axis: axis, fillets: fillets, sections: sections, mesh: mesh, lines: lines, edge: edge,
      qty: { len: L, pave: 2 * ws * L, cut: cut, fill: fill, area: pArea, cutSlopeArea: cSA, fillSlopeArea: fSA }, warns: warns };
  }

  // ---------------------------------------------------------------- 그 자리 계획면 높이 (도로 위 관로 · 땅 높이)
  // 그물 세모를 4 m 칸에 미리 나눠 둠 (처음 부를 때 · 그물마다 한 번) · 겹친 곳 (급한 굽이 안쪽 사면) = 차로 · 길어깨 먼저 · 그다음 먼저 나온 세모
  const HZ = typeof WeakMap === 'function' ? new WeakMap() : null;
  function hIndex(M) {
    const pos = M.pos, idx = M.idx, nt = idx.length / 3;
    let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
    for (let k = 0; k < pos.length; k += 3) { const x = pos[k], y = pos[k + 1]; if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
    let c = HCELL;
    while (((x1 - x0) / c + 1) * ((y1 - y0) / c + 1) > 4e6) c *= 2;     // 아주 긴 도로 = 칸을 키움 (격자 4백만 칸 안)
    const nx = Math.floor((x1 - x0) / c) + 1, ny = Math.floor((y1 - y0) / c) + 1;
    const start = new Uint32Array(nx * ny + 1);
    const each = (t, fn) => {
      const a = 3 * idx[3 * t], b = 3 * idx[3 * t + 1], d = 3 * idx[3 * t + 2];
      const i0 = Math.floor((Math.min(pos[a], pos[b], pos[d]) - x0) / c), i1 = Math.floor((Math.max(pos[a], pos[b], pos[d]) - x0) / c);
      const j0 = Math.floor((Math.min(pos[a + 1], pos[b + 1], pos[d + 1]) - y0) / c), j1 = Math.floor((Math.max(pos[a + 1], pos[b + 1], pos[d + 1]) - y0) / c);
      for (let j = j0; j <= j1; j++) for (let i = i0; i <= i1; i++) fn(j * nx + i);
    };
    for (let t = 0; t < nt; t++) each(t, (cl) => { start[cl + 1]++; });
    for (let k = 0; k < nx * ny; k++) start[k + 1] += start[k];
    const list = new Uint32Array(start[nx * ny]), fillAt = Uint32Array.from(start);
    for (let t = 0; t < nt; t++) each(t, (cl) => { list[fillAt[cl]++] = t; });
    return { x0: x0, y0: y0, c: c, nx: nx, ny: ny, start: start, list: list };
  }
  function heightAt(res, e, n) {
    if (!res || !res.ok || !res.mesh || !res.mesh.idx || !res.mesh.idx.length || !Number.isFinite(e) || !Number.isFinite(n)) return NaN;
    const M = res.mesh;
    let H = HZ ? HZ.get(M) : M._hz;
    if (!H) { H = hIndex(M); if (HZ) HZ.set(M, H); else M._hz = H; }
    const x = e - M.org[0], y = n - M.org[1], i = Math.floor((x - H.x0) / H.c), j = Math.floor((y - H.y0) / H.c);
    if (i < 0 || j < 0 || i >= H.nx || j >= H.ny) return NaN;
    const pos = M.pos, idx = M.idx, kd = M.kind, cl = j * H.nx + i, EPS = 1e-6;
    let best = NaN, bk = 99;
    for (let q = H.start[cl]; q < H.start[cl + 1]; q++) {
      const t = H.list[q];
      if (kd[t] >= bk) continue;
      const a = 3 * idx[3 * t], b = 3 * idx[3 * t + 1], d = 3 * idx[3 * t + 2];
      const ax = pos[a], ay = pos[a + 1], bx = pos[b], by = pos[b + 1], dx = pos[d], dy = pos[d + 1];
      const den = (by - dy) * (ax - dx) + (dx - bx) * (ay - dy);
      if (Math.abs(den) < 1e-12) continue;
      const w0 = ((by - dy) * (x - dx) + (dx - bx) * (y - dy)) / den, w1 = ((dy - ay) * (x - dx) + (ax - dx) * (y - dy)) / den, w2 = 1 - w0 - w1;
      if (w0 < -EPS || w1 < -EPS || w2 < -EPS) continue;
      best = w0 * pos[a + 2] + w1 * pos[b + 2] + w2 * pos[d + 2]; bk = kd[t];
    }
    return best;
  }

  const API = { BASIS: BASIS, TYPES: TYPES, ORDER: ORDER, DEF_TYPE: DEF_TYPE, PROFILES: PROFILES, LIM: LIM, LABEL: LABEL, MAXW: MAXW,
    KIND_NAME: ['차로', '길어깨', '절토 사면', '성토 사면'],
    defaults: defaults, clean: clean, build: build, heightAt: heightAt };
  root.RV_ROAD = API;
  if (typeof module !== 'undefined' && module.exports) module.exports = API;
})(typeof window !== 'undefined' ? window : globalThis);
