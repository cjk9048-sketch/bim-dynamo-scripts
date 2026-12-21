/* 드론 로드뷰 — 간이 도로 셈 (JACK 1214 «부지정지 안 도로 작성 · 선 + 종류만 고르면 기준 값으로 도로 · 개략 확인용»)
 * 화면과 떼어 둔 셈만: 중심선 둥글림 · 종단 높이 · 횡단 (차로 · 길어깨 · 연석 · 보도 · 사면 · 소단) · 그물 · 수량 · 알림 · 교차로 도움. 계획 = 계획_간이도로.md.
 * 3D 매핑 화면 (viewer/map3d.js) 이 부름 · node 로도 시험 (module.exports · viewer_test/check_road_calc.js).
 *
 * 접점:
 *   RV_ROAD.TYPES · ORDER · BASIS          → 도로 종류 표 (계획서 2장) · 고르는 차례 · 근거 글 (화면 한 줄)
 *   RV_ROAD.WALK_DEF · CURB_H · CURB_W     → 보도 권장 폭 2 m (규칙 2015 시행본 보도 유효폭 최소) · 연석 높이 0.15 · 연석 가로 0.02
 *   RV_ROAD.defaults(typeKey)              → 매개변수 묶음 (종류 값 + 공통 기본값 · 모르는 열쇠 = 국지도로 · walk = 0)
 *   RV_ROAD.clean(prm)                     → {ok, msg, prm} 빈 값 = 종류 기본값 · 범위 밖 = 끝값 · 숫자 아님 = ok:false
 *   RV_ROAD.build(pts, prm, ground, opt)   → 도로 (pts = 중심선 [[E, N], …] · ground(e, n) = 땅 표고 · 없으면 NaN/null)
 *                                            opt = {step (단면 간격 m · 기본 2), org ([E, N] · mesh.pos 를 이 점 기준으로),
 *                                                   pins ([{e, n, z}] · 종단이 그 자리에서 z 를 지나게 · 앞뒤 25 m 코사인으로 녹임 · 둘레 ±20 m 단면 0.5 m),
 *                                                   over ((e, n) → 참 = 다른 도로 차도 안 · 그 쪽 길어깨 · 연석 · 보도를 차로 꼴로 · 가운데가 참이면 차선 끔)}
 *                                                   near ((e, n) → {d, z} | null · 먼저 놓인 도로 차도 가장자리까지 거리 (안 = 음수) 와 그 면 높이 · 안 = 그 높이 그대로 ·
 *                                                         밖 JOIN_W 까지 폭 전체를 그 높이로 녹임 → 가장자리 따라 턱이 없음 · JACK 1216), nomark ((e, n) → 참 = 차선 끔)}
 *   RV_ROAD.nearCar(res, e, n)             → {d, z} 차도 (길어깨 끝) 까지 거리 · 그 자리 (밖이면 가장자리) 높이
 *   RV_ROAD.corners(main, br, c, ground, R) → 교차로 모서리 (둥근 가각 + 사면) [{ok, mesh}] (surfAt 에 그대로 씀)
 *   RV_ROAD.heightAt(res, e, n)            → 그 자리 계획면 높이 (도로 · 사면 밖 = NaN) · 처음 부를 때 격자를 만들어 둠
 *   RV_ROAD.surfAt(res, e, n)              → {z, kind} (그 자리 세모의 갈래) · 밖 = null · heightAt 과 같은 격자
 *   RV_ROAD.cross(resA, resB)              → 두 도로 중심선이 만나는 점 [{e, n, sA, sB, tee, end, who}] (삼거리 = 끝이 상대 반폭 + 5 m 안 · end 'start' | 'end' · who 'A' | 'B')
 * 좌표 = E (동) · N (북) · Z (표고) m 그대로. mesh.pos 만 mesh.org 를 뺀 값 (Float32 에 큰 좌표를 담으면 6 cm 씩 뭉개져서).
 * mesh.kind (세모마다) = 0 차로 · 1 길어깨 · 2 절토 사면 · 3 성토 사면 · 4 보도 · 5 연석 (KIND_NAME).
 * mesh.at (꼭짓점마다 4) = [s 측점, d 중심선에서 가로 거리 (왼쪽 +), half 중심선 → 차로 끝, mark 1 차선 그림 / 0 안 그림] — 셰이더 차선 · 보도 블록 무늬용.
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
  const NUM = ['lanes', 'laneW', 'shoulder', 'cross', 'cutSlope', 'fillSlope', 'benchH', 'benchW', 'radius', 'maxGrade', 'walk'];
  const LABEL = { lanes: '차로 수', laneW: '차로 폭', shoulder: '길어깨', cross: '횡단경사', cutSlope: '절토 사면', fillSlope: '성토 사면',
    benchH: '소단 높이', benchW: '소단 폭', radius: '반지름', maxGrade: '최대 종단경사', walk: '보도 폭' };
  // 범위 밖 = 끝값으로 (차로 = 1 · 2 · 4 · 6 · 8 (JACK 1216 · 홀수는 올림 · 가운데 중앙선 양쪽 같은 수) · 소단 높이 0 = 소단 없음 · 반지름 0 = 둥글림 없음 · 보도 0 = 없음)
  const LIM = { lanes: [1, 8], laneW: [1, 6], shoulder: [0, 5], cross: [0, 10], cutSlope: [0.1, 10], fillSlope: [0.1, 10],
    benchH: [0, 50], benchW: [0, 20], radius: [0, 3000], maxGrade: [0.5, 50], walk: [0, 10] };
  const KIND_NAME = ['차로', '길어깨', '절토 사면', '성토 사면', '보도', '연석'];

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
  const WALK_DEF = 2.0;                   // m, 보도 권장 폭 (규칙 2015 시행본 · 보도 유효폭 최소 2 m)
  const CURB_H = 0.15;                    // m, 연석 높이 (길어깨 끝 → 보도)
  const CURB_W = 0.02;                    // m, 연석 면 가로 (거의 수직 · 그물 세모가 위에서 넓이를 갖게)
  const WALK_CS = 2;                      // %, 보도 횡단경사 (도로 쪽으로 내림 · 물이 차도 쪽으로)
  const PIN_W = 25;                       // m, 핀 높이 차를 녹이는 거리 (코사인 1 → 0)
  const JOIN_W = 12;                      // m, 교차로 밖에서 폭 전체를 상대 도로 가장자리 높이로 녹이는 거리
  const CORNER_R = 6;                     // m, 교차로 모서리 (가각) 반지름 · 내가 정함 (좁으면 들어가는 만큼)
  const PIN_DENSE = 20;                   // m, 핀 둘레 촘촘한 단면 구간 (앞뒤)
  const PIN_STEP = 0.5;                   // m, 그 구간 단면 간격 (교차로 둘레 모양이 거칠지 않게)
  const RANK = [0, 1, 4, 5, 2, 3];        // 겹친 곳 고르는 차례 (갈래 → 순위): 차로 · 길어깨 · 보도 · 연석 · 절토 · 성토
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
      radius: t.radius, maxGrade: t.gradeMnt, walk: 0, profile: 'terrain', z0: null, z1: null, zs: [] };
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
    if (o.lanes > 2 && o.lanes % 2) o.lanes++;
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
  // 측점 줄 s · 값 v 에서 x 자리 값 (사이 직선 · 밖은 끝 값)
  function interp(s, v, x) {
    const N = s.length;
    if (x <= s[0]) return v[0];
    if (x >= s[N - 1]) return v[N - 1];
    let lo = 0, hi = N - 1;
    while (hi - lo > 1) { const md = (lo + hi) >> 1; if (s[md] <= x) lo = md; else hi = md; }
    const ds = s[hi] - s[lo];
    return ds > 0 ? v[lo] + (v[hi] - v[lo]) * (x - s[lo]) / ds : v[lo];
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
  // 사면 시작점에서 d m 나간 곳의 사면 높이 차 (1:n · bh 높이마다 bw 평평한 소단) → [높이 차, 소단 위?]
  function prof(d, n, bh, bw) {
    if (!(bh > 0 && bw > 0)) return [d / n, false];
    const s = bh * n, k = Math.floor(d / (s + bw)), r = d - k * (s + bw);
    return r > s ? [(k + 1) * bh, true] : [k * bh + r / n, false];
  }

  // 사면 하나 (build 의 단면 · 교차로 모서리가 같이 씀): G = 땅 함수 · P = 도로 값 묶음
  function slopeRay(G, P, ox, oy, oz, dx, dy) {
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
    }

  // ---------------------------------------------------------------- 빈 결과 (못 셈)
  function empty(msg) {
    return { ok: false, msg: msg, axis: [], fillets: [], sections: [], pins: [],
      mesh: { pos: new Float32Array(0), idx: new Uint32Array(0), kind: new Uint8Array(0), at: new Float32Array(0), org: [0, 0] },
      lines: [], edge: [], qty: { len: 0, pave: 0, cut: 0, fill: 0, area: 0, cutSlopeArea: 0, fillSlopeArea: 0, walk: 0, curb: 0 }, warns: [] };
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
    const OV = typeof opt.over === 'function' ? (e, n) => { try { return !!opt.over(e, n); } catch (_) { return false; } } : null;
    const warns = [];

    // ---- 굽은 곳: 꼭짓점마다 원호 (접선 길이 T = r tan(꺾임/2) · 양옆 직선의 반 안에 안 들어가면 들어가는 만큼 r 을 줄임)
    const m = V.length - 1, sL = [], sU = [];
    for (let k = 0; k < m; k++) { const dx = V[k + 1][0] - V[k][0], dy = V[k + 1][1] - V[k][1], l = Math.hypot(dx, dy); sL.push(l); sU.push([dx / l, dy / l]); }
    const T0 = TYPES[P.type], need = T0.custom ? P.radius : T0.radius;
    const FL = [], fillets = [];
    for (let k = 1; k < m; k++) {
      const u1 = sU[k - 1], u2 = sU[k], ang = Math.atan2(u1[0] * u2[1] - u1[1] * u2[0], u1[0] * u2[0] + u1[1] * u2[1]), a = Math.abs(ang);
      if (a < MIN_TURN) continue;
      const tn = Math.tan(a / 2), avail = Math.min(sL[k - 1], sL[k]) / 2, av2 = Math.min(sL[k - 1] * (k === 1 ? 0.95 : 0.5), sL[k] * (k === m - 1 ? 0.95 : 0.5));
      let r = P.radius, T = r * tn, short = false;
      if (T > avail) { T = avail; r = T / tn; short = true; }
      { const rm = P.lanes * P.laneW / 2 + P.shoulder + 1; if (short && r < rm) { T = Math.min(av2, rm * tn); r = T / tn; } }   // 반 폭보다 급하면 안쪽이 접힘 → 끝 구간은 거의 다 써서 키움 (JACK 1216 «이어 붙이니 깨짐»)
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
    let S = 0;
    for (const el of EL) { el.s0 = S; S += el.len; }
    const L = S;
    // ---- 핀 (교차로): 그 점에서 가장 가까운 중심선 자리 측점 (직선 = 수선 발 · 원호 = 중심에서 본 각) · 요소 끝은 이웃 요소가 맡음
    const project = (pe, pn) => {
      let best = Infinity, bs = 0;
      for (const el of EL) {
        let lo;
        if (el.k === 0) lo = clamp((pe - el.p0[0]) * el.u[0] + (pn - el.p0[1]) * el.u[1], 0, el.len);
        else {
          const wx = el.p0[0] - el.cx, wy = el.p0[1] - el.cy, qx = pe - el.cx, qy = pn - el.cy;
          lo = clamp(Math.atan2(wx * qy - wy * qx, wx * qx + wy * qy) * el.sg * el.r, 0, el.len);
        }
        const p = at(el, lo), d = Math.hypot(p[0] - pe, p[1] - pn);
        if (d < best) { best = d; bs = el.s0 + lo; }
      }
      return bs;
    };
    const PINS = [];
    if (Array.isArray(opt.pins)) for (const p of opt.pins) if (p && isNum(p.e) && isNum(p.n) && isNum(p.z)) PINS.push({ s: project(Number(p.e), Number(p.n)), z: Number(p.z) });
    const CUTS = Array.isArray(opt.cuts) ? opt.cuts.filter((p) => p && isNum(p[0]) && isNum(p[1])).map((p) => project(Number(p[0]), Number(p[1]))) : [];
    // ---- 축 측점: 직선 = step · 원호 = min(step/2, 3°) · 핀 ±20 m = 0.5 m (핀 측점은 꼭 넣음) · 요소 시작점은 늘 넣음
    //      vs = 꼭짓점 측점 (원호 가운데 · 둥글림 없으면 그 점) · 요소 안 자리는 요소 시작에서 잰 길이로 (핀 없으면 예전과 같은 값)
    const AX = [], vs = new Float64Array(m + 1);
    for (const el of EL) {
      if (el.v0 >= 0) vs[el.v0] = el.s0;
      if (el.k === 1) { vs[el.v] = el.s0 + el.len / 2; FL[el.v].mid = at(el, el.len / 2); }
      if (el.len < 1e-3) continue;                           // 원호 사이 길이 0 직선 등
      const h = el.k === 1 ? Math.min(st / 2, Math.max(0.2, el.r * ARC_DA)) : st, cuts = [0, el.len];
      for (const p of PINS) for (const cs0 of [p.s - PIN_DENSE, p.s, p.s + PIN_DENSE]) { const lc = cs0 - el.s0; if (lc > 1e-3 && lc < el.len - 1e-3) cuts.push(lc); }
      for (const cs of CUTS) { const lc = cs - el.s0; if (lc > 0.02 && lc < el.len - 0.02 && !cuts.some((q) => Math.abs(q - lc) < 0.02)) cuts.push(lc); }   // 모서리 (가각) 가 시작하는 측점에 단면 하나 → 보도 · 연석을 그 자리에서 딱 자름
      if (cuts.length > 2) cuts.sort((x, y) => x - y);
      for (let q = 0; q + 1 < cuts.length; q++) {
        const c0 = cuts[q], len = cuts[q + 1] - c0;
        if (len < 1e-3) continue;
        const md = el.s0 + c0 + len / 2, hh = PINS.some((p) => Math.abs(md - p.s) < PIN_DENSE) ? Math.min(h, PIN_STEP) : h;
        const nn = Math.max(1, Math.ceil(len / hh - 1e-9));
        for (let j = 0; j < nn; j++) {
          const lo = c0 + len * j / nn, p = at(el, lo);
          AX.push({ s: el.s0 + lo, e: p[0], n: p[1], dir: q === 0 && j === 0 && el.cdir ? el.cdir : [p[2], p[3]] });
        }
      }
    }
    AX.push({ s: L, e: V[m][0], n: V[m][1], dir: sU[m - 1].slice() });
    vs[m] = L;
    const N = AX.length, sA = new Float64Array(N), gA = new Float64Array(N);
    // 종단용 땅 = opt.terrain (있으면) — 교차로에서 마지막 셈의 «땅» 은 상대 도로 면이라, 그것으로 종단을 다시 정하면 모서리와 높이가 어긋남 (JACK 1217 «분기 보도 깨짐»)
    const GT = typeof opt.terrain === 'function' ? (e, n) => { const v = opt.terrain(e, n); return typeof v === 'number' && Number.isFinite(v) ? v : NaN; } : G;
    for (let i = 0; i < N; i++) { sA[i] = AX[i].s; gA[i] = GT(AX[i].e, AX[i].n); }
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
      for (let k = 0; k <= m; k++) { const q = P.zs[VI[k]]; zv[k] = q !== null && q !== undefined ? q : GT(V[k][0], V[k][1]); }   // zs = 원래 점 번호로
      const zf = fillGaps(vs, zv);
      if (!zf) return empty('꼭짓점 높이 없음');
      zA = sA.map((s) => vcurve(vs, zf, s));
    }
    // 핀: 종단을 다 정한 뒤 차례로 · 핀 측점 높이 차를 앞뒤 25 m 에서 코사인으로 녹임 (핀 자리 = 1 · 25 m = 0 · 기울기도 0 으로 매끈하게)
    const pins = [];
    for (const p of PINS) {
      const dz = p.z - interp(sA, zA, p.s);
      for (let i = 0; i < N; i++) { const d = Math.abs(sA[i] - p.s); if (d < PIN_W) zA[i] += dz * 0.5 * (1 + Math.cos(Math.PI * d / PIN_W)); }
      pins.push({ s: p.s, z: p.z, dz: dz });
    }
    // 먼저 놓인 도로 차도 안 (near d ≤ 0) = 그 면 높이 그대로 · 양쪽 끝 차이는 앞뒤 25 m (다음 구간까지가 짧으면 그만큼) 코사인으로 녹임
    const NR = typeof opt.near === 'function' ? (e, n) => { try { const q = opt.near(e, n); return q && Number.isFinite(q.d) && Number.isFinite(q.z) ? q : null; } catch (_) { return null; } } : null;
    const warp = (e, n, z) => { const q = NR(e, n); if (!q || q.d >= JOIN_W) return z; const w = q.d <= 0 ? 1 : 0.5 * (1 + Math.cos(Math.PI * q.d / JOIN_W)); return z + (q.z - z) * w; };
    let zB = zA;                                             // 폭 녹이기 전 종단 (단면 바깥 점은 여기서 저마다 녹임)
    if (NR) {
      const z0 = Float64Array.from(zA), run = [];
      for (let i = 0; i < N; i++) { const q = NR(AX[i].e, AX[i].n); if (q && q.d <= 0) { const r = run[run.length - 1]; if (r && r.b === i - 1) r.b = i; else run.push({ a: i, b: i }); zA[i] = q.z; } }
      for (let r = 0; r <= run.length; r++) {
        const L0 = run[r - 1], R0 = run[r], i0 = L0 ? L0.b + 1 : 0, i1 = R0 ? R0.a - 1 : N - 1;
        if (!run.length) break;
        const gap = L0 && R0 ? sA[R0.a] - sA[L0.b] : Infinity, W = Math.min(PIN_W, gap), tp = (d) => (d >= W ? 0 : 0.5 * (1 + Math.cos(Math.PI * d / W)));
        for (let i = i0; i <= i1; i++) zA[i] = z0[i] + (L0 ? (zA[L0.b] - z0[L0.b]) * tp(sA[i] - sA[L0.b]) : 0) + (R0 ? (zA[R0.a] - z0[R0.a]) * tp(sA[R0.a] - sA[i]) : 0);
      }
      zB = Float64Array.from(zA);
      for (let i = 0; i < N; i++) zA[i] = warp(AX[i].e, AX[i].n, zA[i]);
    }
    const grA = new Float64Array(N);                         // 측점 i → i+1 경사 % (끝 = 앞 구간)
    for (let i = 0; i + 1 < N; i++) { const ds = sA[i + 1] - sA[i]; grA[i] = ds > 1e-9 ? (zA[i + 1] - zA[i]) / ds * 100 : (i ? grA[i - 1] : 0); }
    if (N > 1) grA[N - 1] = grA[N - 2];
    // 경사 알림 = 기준을 넘는 구간마다 하나 (가장 급한 자리 · 핀 넣은 뒤 값)
    const glim = P.maxGrade + 0.005;
    for (let i = 0; i + 1 < N;) {
      if (Math.abs(grA[i]) <= glim) { i++; continue; }
      let j = i, w = i;
      while (j + 1 < N && Math.abs(grA[j]) > glim) { if (Math.abs(grA[j]) > Math.abs(grA[w])) w = j; j++; }
      warns.push({ kind: 'grade', s: sA[w], e: AX[w].e, n: AX[w].n, text: '종단경사 ' + Math.abs(grA[w]).toFixed(1) + ' % · 기준 ' + fm(P.maxGrade) + ' % 초과' });
      i = j;
    }
    const axis = AX.map((a, i) => ({ s: a.s, e: a.e, n: a.n, z: zA[i], g: gA[i], dir: a.dir, grade: grA[i] }));

    // ---- 횡단: 한쪽 점 = 가운데 · 차로 끝 · 길어깨 끝 (+ 보도가 있으면 연석 위 · 보도 바깥 끝) → 그다음 사면
    // 2차로 = 가운데가 높은 양쪽 내림 · 1차로 = 가운데 = 차로 가운데 · 오른쪽으로 한 번에 내림. 길어깨도 같은 경사.
    // 연석 = 길어깨 끝에서 0.15 m 올라섬 (가로 0.02) · 보도 = 바깥으로 2 % 오름 (도로 쪽 내림).
    // 다른 도로 차도 안 (over) 쪽 = 길어깨 · 연석 · 보도를 차로 경사 그대로 이어 평평한 차로 꼴 (연석 높이 0 · 점 수는 같게 → 이웃 단면 사이 자연히 경사로)
    const hl = P.lanes * P.laneW / 2, ws = hl + P.shoulder, cs = P.cross / 100, one = P.lanes === 1;
    const wk = P.walk, hasW = wk > 1e-6, uC = ws + CURB_W, uW = uC + wk;
    const UL = hasW ? [0, hl, ws, uC, uW] : [0, hl, ws], NP = UL.length;   // 한쪽 포장 점의 가로 거리 (바깥 +)
    const laneDz = (u, sd) => (one && sd === 0 ? cs * u : -cs * u);        // 차로 경사로 u m 나간 곳 높이 차 (sd 0 왼쪽 · 1 오른쪽)
    const TZ = [0, 1].map((sd) => [false, true].map((ov) => UL.map((u, j) => (j <= 2 || ov ? laneDz(u, sd) : laneDz(ws, sd) + CURB_H + (j === 4 ? WALK_CS / 100 * wk : 0)))));
    const BK = [0, 1, 5, 4];                                 // 띠 갈래: 가운데 → 차로 끝 · → 길어깨 끝 · 연석 · 보도
    const uS = (hl + ws) / 2, uWm = uC + wk / 2;             // over 묻는 자리: 길어깨 가운데 · 보도 가운데
    // 사면 하나: 시작점 (ox, oy, oz) 에서 바깥 (dx, dy) 으로 · 땅이 높으면 절토 (1:cutSlope 올라감) · 낮으면 성토 (1:fillSlope 내려감)
    // 0.25 m 걸음 → 부호가 바뀌면 이분법 · 60 m 까지 못 만나면 자름 (trunc) · 땅 모름 = 사면 없음 / 거기서 멈춤 (nog)
    // 다른 도로 · 모서리 포장과 맞닿은 자리 (opt.paved) = 6 cm 안 차이는 사면 없음 (실 같은 사면이 안 생기게 · JACK 1216)
    const slope = (ox, oy, oz, dx, dy) => (typeof opt.paved === 'function' && opt.paved(ox, oy) && Math.abs(G(ox, oy) - oz) < 0.06 ? { side: 0, pts: [], t: [], trunc: false, nog: false } : slopeRay(G, P, ox, oy, oz, dx, dy));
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
    const sections = [], SD = [];                            // SD[i] = 좌우 [{side, t, trunc, ov}] (그물 지퍼 · 보도 수량용)
    let cut = 0, fill = 0, gWarn = false, wLen = 0;          // wLen = 보도 · 연석이 선 길이 (좌우 합 · 중심선 길이로)
    const prevTr = [false, false];
    for (let i = 0; i < N; i++) {
      const a = AX[i], nx = -a.dir[1], ny = a.dir[0], z = zA[i], lr = [], sd2 = [];
      const ovC = OV ? OV(a.e, a.n) : false;
      let cA = 0, fA = 0;
      for (let sd = 0; sd < 2; sd++) {
        const sg = sd === 0 ? 1 : -1, ox = nx * sg, oy = ny * sg;
        const ov = OV ? OV(a.e + ox * uS, a.n + oy * uS) || (hasW && OV(a.e + ox * uWm, a.n + oy * uWm)) : false;
        const tz = TZ[sd][ov ? 1 : 0];
        const pl = UL.map((u, j) => { const x = a.e + ox * u, y = a.n + oy * u; if (!NR || !j) return [x, y, z + tz[j]];
          if (j > 2 && !ov) return [x, y, NaN]; return [x, y, warp(x, y, zB[i] + tz[j])]; }), se = pl[NP - 1];
        if (NR && hasW && !ov) for (let j = 3; j < NP; j++) pl[j][2] = pl[2][2] + tz[j] - tz[2];   // 연석 · 보도 = 길 가장자리 높이에서 올라섬 (모서리 보도와 같은 셈 · 저마다 녹이면 이음 자리가 14 cm 까지 어긋났음 · JACK 1217)
        const r = slope(se[0], se[1], se[2], ox, oy);
        for (const q of r.pts) pl.push(q);
        if (r.nog && !gWarn) { gWarn = true; warns.push({ kind: 'ground', s: a.s, e: se[0], n: se[1], text: '땅 높이 없음 · 포장만' }); }
        if (r.trunc && !prevTr[sd]) { const q = r.pts[r.pts.length - 1]; warns.push({ kind: 'slope', s: a.s, e: q[0], n: q[1], text: '사면 ' + MAXW + ' m 넘음 · 잘림' }); }
        prevTr[sd] = r.trunc;
        const ar = area(pl);
        cA += ar[0]; fA += ar[1];
        lr.push(pl); sd2.push({ side: r.side, t: [0].concat(r.t), trunc: r.trunc, ov: ov });
      }
      if (i) {
        const ds = sA[i] - sA[i - 1];
        cut += (sections[i - 1].cut + cA) / 2 * ds; fill += (sections[i - 1].fill + fA) / 2 * ds;   // 양단면 평균법
        if (hasW) for (let sd = 0; sd < 2; sd++) wLen += ((SD[i - 1][sd].ov ? 0 : 1) + (sd2[sd].ov ? 0 : 1)) / 2 * ds;
      }
      sections.push({ s: a.s, left: lr[0], right: lr[1], side: [sd2[0].side, sd2[1].side], trunc: [sd2[0].trunc, sd2[1].trunc], cut: cA, fill: fA,
        over: [sd2[0].ov, sd2[1].ov], mark: ovC || (typeof opt.nomark === 'function' && opt.nomark(a.e, a.n)) ? 0 : 1 });
      SD.push(sd2);
    }

    // ---- 그물: 단면마다 꼭짓점 (가운데 하나 + 좌우 나머지) · 포장 = 이웃 단면 같은 번호끼리 네모 · 사면 = 사면 시작점에서 거리 (t) 순 지퍼
    const org = Array.isArray(opt.org) && isNum(opt.org[0]) && isNum(opt.org[1]) ? [Number(opt.org[0]), Number(opt.org[1])] : [Math.round(V[0][0]), Math.round(V[0][1])];
    const POS = [], AT = [], IDX = [], KIND = [], ROW = [];
    const vtx = (p, s, d, mk) => { POS.push(p[0] - org[0], p[1] - org[1], p[2]); AT.push(s, d, hl, mk); return POS.length / 3 - 1; };
    sections.forEach((sec, i) => {
      const mk = sec.mark, c0 = vtx(sec.left[0], sec.s, 0, mk), row = [[c0], [c0]];
      for (let sd = 0; sd < 2; sd++) {
        const pl = sd === 0 ? sec.left : sec.right, sg = sd === 0 ? 1 : -1, t = SD[i][sd].t;
        for (let k = 1; k < pl.length; k++) row[sd].push(vtx(pl[k], sec.s, sg * (k < NP ? UL[k] : UL[NP - 1] + t[k - NP + 1]), mk));
      }
      ROW.push(row);
    });
    let pArea = 0, cSA = 0, fSA = 0;
    // 세모 하나: 위에서 봐 반시계로 맞춤 (화면 조명용) · 위에서 넓이 0 (길어깨 0 등) = 뺌
    const tri = (a, b, c, k) => {
      const ax = POS[3 * a], ay = POS[3 * a + 1], az = POS[3 * a + 2], bx = POS[3 * b] - ax, by = POS[3 * b + 1] - ay, bz = POS[3 * b + 2] - az;
      const cx = POS[3 * c] - ax, cy = POS[3 * c + 1] - ay, cz = POS[3 * c + 2] - az, cr = bx * cy - by * cx;
      if (Math.abs(cr) < 1e-10) return;
      if (cr > 0) IDX.push(a, b, c); else IDX.push(a, c, b);
      KIND.push(k);
      pArea += Math.abs(cr) / 2;
      if (k === 2 || k === 3) {                              // 사면 넓이 = 비탈 면 그대로 (위에서 본 넓이 아님 · 사면 보호공 수량용)
        const x = by * cz - bz * cy, y = bz * cx - bx * cz, a3 = Math.hypot(x, y, cr) / 2;
        if (k === 2) cSA += a3; else fSA += a3;
      }
    };
    const quad = (a, b, c, d, k) => { tri(a, b, c, k); tri(a, c, d, k); };
    for (let i = 0; i + 1 < N; i++) {
      for (let sd = 0; sd < 2; sd++) {
        const A = ROW[i][sd], B = ROW[i + 1][sd], ov = SD[i][sd].ov || SD[i + 1][sd].ov;   // 한쪽이라도 over = 차로 (연석 → 0 경사로도 아스팔트로)
        for (let j = 0; j + 1 < NP; j++) quad(A[j], A[j + 1], B[j + 1], B[j], ov ? 0 : BK[j]);
        const ta = SD[i][sd].t, tb = SD[i + 1][sd].t, ka = SD[i][sd].side > 0 ? 2 : 3, kb = SD[i + 1][sd].side > 0 ? 2 : 3;
        const na = ta.length, nb = tb.length, o = NP - 1;
        let p = 0, q = 0;
        while (p < na - 1 || q < nb - 1) {
          if (q >= nb - 1 || (p < na - 1 && ta[p + 1] <= tb[q + 1])) { tri(A[o + p], A[o + 1 + p], B[o + q], ka); p++; }
          else { tri(A[o + p], B[o + 1 + q], B[o + q], kb); q++; }
        }
      }
    }
    const mesh = { pos: Float32Array.from(POS), idx: Uint32Array.from(IDX), kind: Uint8Array.from(KIND), at: Float32Array.from(AT), org: org };

    // ---- 그리기 선 · 바깥 테두리 (왼쪽 사면 끝 시점 → 종점 · 오른쪽 사면 끝 종점 → 시점 · 첫 점으로 닫음)
    const lineOf = (key, j) => sections.map((sc) => sc[key][j]);
    const lines = [{ k: 'lane', pts: lineOf('left', 1) }, { k: 'lane', pts: lineOf('right', 1) }];
    if (!one) lines.push({ k: 'center', pts: lineOf('left', 0) });
    if (P.shoulder > 1e-6) lines.push({ k: 'shoulder', pts: lineOf('left', 2) }, { k: 'shoulder', pts: lineOf('right', 2) });
    const edge = sections.map((sc) => sc.left[sc.left.length - 1]).concat(sections.map((sc) => sc.right[sc.right.length - 1]).reverse());
    edge.push(edge[0]);

    warns.sort((x, y) => x.s - y.s);
    return { ok: true, msg: '', basis: BASIS, prm: P, need: need, width: 2 * (hasW ? uW : ws),
      axis: axis, fillets: fillets, sections: sections, pins: pins, mesh: mesh, lines: lines, edge: edge,
      qty: { len: L, pave: 2 * ws * L, cut: cut, fill: fill, area: pArea, cutSlopeArea: cSA, fillSlopeArea: fSA, walk: wk * wLen, curb: hasW ? wLen : 0 }, warns: warns };
  }

  // ---------------------------------------------------------------- 그 자리 계획면 (도로 위 관로 · 땅 높이 · 교차로 땅 함수)
  // 그물 세모를 4 m 칸에 미리 나눠 둠 (처음 부를 때 · 그물마다 한 번) · 겹친 곳 (급한 굽이 안쪽 · 교차로) = RANK 순 (차로 · 길어깨 · 보도 · 연석 · 사면) · 같으면 먼저 나온 세모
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
  function surfAt(res, e, n) {
    if (!res || !res.ok || !res.mesh || !res.mesh.idx || !res.mesh.idx.length || !Number.isFinite(e) || !Number.isFinite(n)) return null;
    const M = res.mesh;
    let H = HZ ? HZ.get(M) : M._hz;
    if (!H) { H = hIndex(M); if (HZ) HZ.set(M, H); else M._hz = H; }
    const x = e - M.org[0], y = n - M.org[1], i = Math.floor((x - H.x0) / H.c), j = Math.floor((y - H.y0) / H.c);
    if (i < 0 || j < 0 || i >= H.nx || j >= H.ny) return null;
    const pos = M.pos, idx = M.idx, kd = M.kind, cl = j * H.nx + i, EPS = 1e-6;
    let bz = NaN, bk = -1, br = 99;
    for (let q = H.start[cl]; q < H.start[cl + 1]; q++) {
      const t = H.list[q], k = kd[t], rk = RANK[k] !== undefined ? RANK[k] : 9;
      if (rk >= br) continue;
      const a = 3 * idx[3 * t], b = 3 * idx[3 * t + 1], d = 3 * idx[3 * t + 2];
      const ax = pos[a], ay = pos[a + 1], bx = pos[b], by = pos[b + 1], dx = pos[d], dy = pos[d + 1];
      const den = (by - dy) * (ax - dx) + (dx - bx) * (ay - dy);
      if (Math.abs(den) < 1e-12) continue;
      const w0 = ((by - dy) * (x - dx) + (dx - bx) * (y - dy)) / den, w1 = ((dy - ay) * (x - dx) + (ax - dx) * (y - dy)) / den, w2 = 1 - w0 - w1;
      if (w0 < -EPS || w1 < -EPS || w2 < -EPS) continue;
      bz = w0 * pos[a + 2] + w1 * pos[b + 2] + w2 * pos[d + 2]; bk = k; br = rk;
    }
    return bk < 0 ? null : { z: bz, kind: bk };
  }
  // 차도 (차로 + 길어깨) 가장자리까지 거리 d (안 = 음수 · 끝을 지나면 그 거리) 와 높이 z (밖 = 가장 가까운 가장자리 높이)
  function nearCar(res, e, n) {
    const A = res && res.ok ? res.axis : null;
    if (!A || A.length < 2) return null;
    const P = res.prm, hw = P.lanes * P.laneW / 2 + P.shoulder;
    let b = null, bd = Infinity;
    for (let i = 0; i + 1 < A.length; i++) {
      const p = A[i], q = A[i + 1], dx = q.e - p.e, dy = q.n - p.n, l2 = dx * dx + dy * dy;
      if (!(l2 > 0)) continue;
      const t0 = ((e - p.e) * dx + (n - p.n) * dy) / l2, t = clamp(t0, 0, 1), x = p.e + dx * t, y = p.n + dy * t, d = (x - e) * (x - e) + (y - n) * (y - n);
      if (d < bd) { bd = d; const l = Math.sqrt(l2);
        b = { x: x, y: y, ux: dx / l, uy: dy / l, z: p.z + (q.z - p.z) * t, o: (i === 0 && t0 < 0) ? -t0 * l : (i + 2 === A.length && t0 > 1) ? (t0 - 1) * l : 0 }; }
    }
    const u = -(e - b.x) * b.uy + (n - b.y) * b.ux, c = clamp(u, -hw + 1e-3, hw - 1e-3), s = surfAt(res, b.x - b.uy * c + (b.o ? b.ux * (e > b.x === b.ux > 0 ? -1e-3 : 1e-3) : 0), b.y + b.ux * c);
    const cs = P.cross / 100, z = s && s.kind <= 1 ? s.z : b.z + (P.lanes === 1 && c > 0 ? cs * c : -cs * Math.abs(c));
    return { d: b.o > 0 ? Math.max(b.o, Math.abs(u) - hw) : Math.abs(u) - hw, z: z };
  }
  // 교차로 모서리: 두 도로 길어깨 끝 선이 만나는 점 C 에서 두 선을 따라 T 만큼 간 곳을 둥글게 (두 선에 접하는 원뿔 곡선 · 곧은 선이면 정확히 반지름 R 의 원) 잇고 포장으로 채움
  //   높이 = 두 가장자리 높이를 거리로 섞음 (가장자리에서는 그 도로 높이와 똑같음 → 턱 없음) · 둥근 선 밖 = 가지 도로 설정의 사면.
  //   보도 (JACK 1216): 둥근 선을 따라 연석 + 보도 띠가 돌아감 (폭 · 턱 = 두 도로 값 사이로 · 한쪽만 있으면 0 으로 줄어듦) · 도로 자신의 보도는 모서리 안에서 그리는 쪽 (map3d) 이 뺌 · cut = 두 도로를 자를 자리
  function corners(M, B, c, ground, R) {
    const out = [];
    if (!M || !B || !M.ok || !B.ok) return out;
    const wM = M.prm.walk > 1e-6 ? M.prm.walk + CURB_W : 0, wB = B.prm.walk > 1e-6 ? B.prm.walk + CURB_W : 0, wX = Math.max(wM, wB), hM = wM ? CURB_H : 0, hB = wB ? CURB_H : 0;
    R = Math.max(R > 0 ? R : CORNER_R, wX ? wX + 3 : 0);
    const G = (e, n) => { const v = ground(e, n); return typeof v === 'number' && Number.isFinite(v) ? v : NaN; };
    const edge = (r, k, j) => { const P = r.sections.map((s) => s[k][j || 2]), L = [0]; for (let i = 1; i < P.length; i++) L.push(L[i - 1] + Math.hypot(P[i][0] - P[i - 1][0], P[i][1] - P[i - 1][1])); return { P: P, L: L, len: L[L.length - 1] }; };
    const at = (E, s) => { let lo = 0, hi = E.P.length - 1; s = clamp(s, 0, E.len); while (hi - lo > 1) { const m = (lo + hi) >> 1; if (E.L[m] <= s) lo = m; else hi = m; }
      const d = E.L[hi] - E.L[lo], t = d > 0 ? (s - E.L[lo]) / d : 0, a = E.P[lo], b = E.P[hi]; return [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t]; };
    const lim = (M.width + B.width) * 2;
    const hit = (E, F) => { let best = null, bd = lim;
      for (let i = 0; i + 1 < E.P.length; i++) { const a = E.P[i], b = E.P[i + 1]; if (Math.hypot(a[0] - c.e, a[1] - c.n) > lim + 5) continue;
        for (let j = 0; j + 1 < F.P.length; j++) { const p = F.P[j], q = F.P[j + 1]; if (Math.hypot(p[0] - c.e, p[1] - c.n) > lim + 5) continue;
          const rx = b[0] - a[0], ry = b[1] - a[1], sx = q[0] - p[0], sy = q[1] - p[1], den = rx * sy - ry * sx;
          if (Math.abs(den) < 1e-12) continue;
          const t = ((p[0] - a[0]) * sy - (p[1] - a[1]) * sx) / den, u = ((p[0] - a[0]) * ry - (p[1] - a[1]) * rx) / den;
          if (t < 0 || t > 1 || u < 0 || u > 1) continue;
          const x = a[0] + rx * t, y = a[1] + ry * t, d = Math.hypot(x - c.e, y - c.n);
          if (d < bd) { bd = d; best = { x: x, y: y, s: E.L[i] + Math.hypot(rx, ry) * t, f: F.L[j] + Math.hypot(sx, sy) * u }; } } }
      return best; };
    for (const km of ['left', 'right']) for (const kb of ['left', 'right']) {
      const E = edge(M, km), F = edge(B, kb), h = hit(E, F);
      if (!h) continue;
      const away = (K, s0, O) => { for (const g of [1, -1]) { const s = s0 + g; if (s < 0 || s > K.len) continue; const p = at(K, s), q = nearCar(O, p[0], p[1]); if (q && q.d > 0.05) return g; } return 0; };
      const gm = away(E, h.s, B), gb = away(F, h.f, M);
      if (!gm || !gb) continue;
      const C = at(E, h.s), m1 = at(E, h.s + gm), b1 = at(F, h.f + gb), um = unit(m1[0] - C[0], m1[1] - C[1], 1, 0), ub = unit(b1[0] - C[0], b1[1] - C[1], 1, 0);
      const ph = Math.acos(clamp(um[0] * ub[0] + um[1] * ub[1], -1, 1));
      if (ph < 0.26 || ph > 2.9) continue;                   // 15° 안쪽 · 거의 한 줄 = 모서리 없음
      const T = Math.min(R / Math.tan(ph / 2), 20, (gm > 0 ? E.len - h.s : h.s) - 0.05, (gb > 0 ? F.len - h.f : h.f) - 0.05);
      if (!(T > 0.5)) continue;
      const A0 = at(E, h.s + gm * T), B0 = at(F, h.f + gb * T), X = [];
      { const ta = at(E, h.s + gm * (T - 0.1)), tb = at(F, h.f + gb * (T - 0.1)), d1 = [ta[0] - A0[0], ta[1] - A0[1]], d2 = [tb[0] - B0[0], tb[1] - B0[1]], den = d1[0] * d2[1] - d1[1] * d2[0];   // 두 끝 접선이 만나는 점 = 조절점
        const t = Math.abs(den) > 1e-9 ? ((B0[0] - A0[0]) * d2[1] - (B0[1] - A0[1]) * d2[0]) / den : NaN;
        const x = A0[0] + d1[0] * t, y = A0[1] + d1[1] * t; X.push(Number.isFinite(x) && Math.hypot(x - C[0], y - C[1]) < T ? x : C[0], Number.isFinite(y) && Math.hypot(x - C[0], y - C[1]) < T ? y : C[1]); }
      const NV = 16, NU = 4, w = Math.sin(ph / 2), zOf = (x, y) => { const p = nearCar(M, x, y), q = nearCar(B, x, y), a = Math.max(0, p.d), b = Math.max(0, q.d); return a + b > 1e-6 ? (p.z * b + q.z * a) / (a + b) : p.z; };
      const POS = [], IDX = [], KIND = [], AT = [], v = (p) => { POS.push(p[0] - M.mesh.org[0], p[1] - M.mesh.org[1], p[2]); AT.push(0, 0, 1, 0); return POS.length / 3 - 1; };
      const tri = (a, b, d, k) => { const cr = (POS[3 * b] - POS[3 * a]) * (POS[3 * d + 1] - POS[3 * a + 1]) - (POS[3 * b + 1] - POS[3 * a + 1]) * (POS[3 * d] - POS[3 * a]);
        if (Math.abs(cr) < 1e-8) return; if (cr > 0) IDX.push(a, b, d); else IDX.push(a, d, b); KIND.push(k); };
      const Q = [], row = [];
      for (let k = 0; k <= NV; k++) {
        const f = k / NV, p = f <= 0.5 ? at(E, h.s + gm * T * (1 - 2 * f)) : at(F, h.f + gb * T * (2 * f - 1));   // 가장자리 (A → C → B)
        const b0 = (1 - f) * (1 - f), b1w = 2 * f * (1 - f) * w, b2 = f * f, d = b0 + b1w + b2, qx = (b0 * A0[0] + b1w * X[0] + b2 * B0[0]) / d, qy = (b0 * A0[1] + b1w * X[1] + b2 * B0[1]) / d;
        const r = [v(p)];
        if (k > 0 && k < NV) { for (let u = 1; u <= NU; u++) { const x = p[0] + (qx - p[0]) * u / NU, y = p[1] + (qy - p[1]) * u / NU; r.push(v([x, y, zOf(x, y)])); } }
        else for (let u = 1; u <= NU; u++) r.push(r[0]);
        row.push(r); const l = r[NU]; Q.push([POS[3 * l] + M.mesh.org[0], POS[3 * l + 1] + M.mesh.org[1], POS[3 * l + 2], l]);
      }
      for (let k = 0; k < NV; k++) for (let u = 0; u < NU; u++) { tri(row[k][u], row[k + 1][u], row[k + 1][u + 1], 0); tri(row[k][u], row[k + 1][u + 1], row[k][u + 1], 0); }
      // 사면 (둥근 선 → 바깥) · 양 끝은 두 도로 가장자리를 따라 2.5 m 더 감 (도로 단면 간격 때문에 도로 사면이 모서리 앞에서 끊겨 세모 틈이 났음 · JACK 1216)
      //   보도가 있으면 바깥 = 보도 끝 선. 둥근 선 점마다 연석 (턱) → 보도 → 바깥 끝 · 반지름이 보도 폭보다 작으면 (짧은 도로) 두 보도 바깥 선이 만나는 점으로 모음
      const NQ = Q.map((p, k) => { const a = Q[Math.max(0, k - 1)], b = Q[Math.min(NV, k + 1)], x = b[1] - a[1], y = a[0] - b[0], l = Math.hypot(x, y) || 1; return [x / l, y / l]; }), m0 = NV >> 1;
      // 양 끝 = 도로 가장자리에 정확히 직각 (현으로 잡으면 몇 도 틀어져 경사진 도로에서 보도 이음이 어긋남 · JACK 1217)
      [[0, E, h.s + gm * T], [NV, F, h.f + gb * T]].forEach(([k, K, s0]) => { const a = at(K, s0 - 0.1), b = at(K, s0 + 0.1), l = Math.hypot(b[0] - a[0], b[1] - a[1]); if (!(l > 1e-6)) return; let x = (b[1] - a[1]) / l, y = (a[0] - b[0]) / l; if (x * NQ[k][0] + y * NQ[k][1] < 0) { x = -x; y = -y; } NQ[k] = [x, y]; });
      const so = NQ[m0][0] * (C[0] - Q[m0][0]) + NQ[m0][1] * (C[1] - Q[m0][1]) > 0 ? -1 : 1, Re = T * Math.tan(ph / 2), tight = wX > 0 && Re < wX + 0.2, tOut = wX ? Math.max(T, wX / Math.tan(ph / 2)) : T;
      let QO = Q;
      if (wX > 0) {
        const D = [C[0] + (um[0] + ub[0]) * wX / Math.sin(ph), C[1] + (um[1] + ub[1]) * wX / Math.sin(ph)]; let al = 0;
        const vv = (p, s, d) => { POS.push(p[0] - M.mesh.org[0], p[1] - M.mesh.org[1], p[2]); AT.push(s, d, 1, 0); return POS.length / 3 - 1; };
        const RW = Q.map((p, k) => { const f = k / NV, w = wM + (wB - wM) * f, hc = hM + (hB - hM) * f, n = [NQ[k][0] * so, NQ[k][1] * so], cw = Math.min(CURB_W, w); if (k) al += Math.hypot(p[0] - Q[k - 1][0], p[1] - Q[k - 1][1]);
          const zo = p[2] + hc + Math.max(0, w - CURB_W) * WALK_CS / 100, o = tight ? [D[0], D[1], zo] : [p[0] + n[0] * w, p[1] + n[1] * w, zo];
          return [vv(p, al, 0), vv([p[0] + n[0] * cw, p[1] + n[1] * cw, p[2] + hc], al, cw), vv(o, al, w), o]; });
        for (let k = 0; k < NV; k++) { const a = RW[k], b = RW[k + 1]; tri(a[0], b[0], b[1], 5); tri(a[0], b[1], a[1], 5); tri(a[1], b[1], b[2], 4); tri(a[1], b[2], a[2], 4); }
        QO = RW.map((r) => [r[3][0], r[3][1], r[3][2], r[2]]);
        if (tight) QO = [QO[0], QO[m0], QO[NV]];
      }
      const EO = wM ? edge(M, km, 4) : E, FO = wB ? edge(B, kb, 4) : F;
      const ext = (K, KO, s0, g, O) => { const o = []; for (let e = 0.5; e <= 2.5; e += 0.5) { const s = s0 + g * (tOut + e); if (s < 0 || s > K.len) break; const c0 = at(K, s), q = nearCar(O, c0[0], c0[1]); if (!q || q.d < 0.3) break;
        let p = c0; if (KO !== K) { let bi = 0, bd = Infinity; for (let i = 0; i + 1 < KO.P.length; i++) { const a = KO.P[i], b = KO.P[i + 1], dx = b[0] - a[0], dy = b[1] - a[1], l2 = dx * dx + dy * dy, t = l2 > 0 ? clamp(((c0[0] - a[0]) * dx + (c0[1] - a[1]) * dy) / l2, 0, 1) : 0, d = Math.hypot(a[0] + dx * t - c0[0], a[1] + dy * t - c0[1]); if (d < bd) { bd = d; bi = KO.L[i] + Math.sqrt(l2) * t; } } p = at(KO, bi); }
        o.push([p[0], p[1], p[2], v(p)]); } return o; };
      const E0 = ext(E, EO, h.s, gm, B).reverse(), QX = E0.concat(QO, ext(F, FO, h.f, gb, M)), mid = E0.length + (QO.length >> 1), NX = QX.map((p, k) => { const a = QX[Math.max(0, k - 1)], b = QX[Math.min(QX.length - 1, k + 1)], x = b[1] - a[1], y = a[0] - b[0], l = Math.hypot(x, y) || 1; return [x / l, y / l]; });
      if (tight) NX[mid] = unit((um[0] + ub[0]) * so * so, um[1] + ub[1], 1, 0);
      const sgn = NX[Math.max(0, mid - (tight ? 1 : 0))][0] * (C[0] - QX[mid][0]) + NX[Math.max(0, mid - (tight ? 1 : 0))][1] * (C[1] - QX[mid][1]) > 0 ? -1 : 1;   // 차례대로 돈 선이라 바깥 쪽은 모두 같은 손
      const SR = QX.map((p, k) => { const g1 = tight && k === mid ? 1 : sgn, nx = NX[k][0] * g1, ny = NX[k][1] * g1;
        const r = slopeRay(G, B.prm, p[0], p[1], p[2], nx, ny); return { side: r.side, t: [0].concat(r.t), v: [p[3]].concat(r.pts.map(v)) }; });
      for (let k = 0; k + 1 < SR.length; k++) { const a = SR[k], b = SR[k + 1]; let p = 0, q = 0;
        while (p < a.t.length - 1 || q < b.t.length - 1) {
          if (q >= b.t.length - 1 || (p < a.t.length - 1 && a.t[p + 1] <= b.t[q + 1])) { tri(a.v[p], a.v[p + 1], b.v[q], a.side > 0 ? 2 : 3); p++; }
          else { tri(a.v[p], b.v[q + 1], b.v[q], b.side > 0 ? 2 : 3); q++; } } }
      if (IDX.length) out.push({ ok: true, cutM: [A0[0], A0[1]], cutB: [B0[0], B0[1]], r: T * Math.tan(ph / 2), mesh: { pos: Float32Array.from(POS), idx: Uint32Array.from(IDX), kind: Uint8Array.from(KIND), at: Float32Array.from(AT), org: M.mesh.org.slice() } });
    }
    return out;
  }
  function heightAt(res, e, n) { const h = surfAt(res, e, n); return h ? h.z : NaN; }

  // ---------------------------------------------------------------- 두 도로 중심선이 만나는 점 (교차로 자리 찾기 · JACK 1214 «교차로는 ㅗ + 모두 대응»)
  // 축 꺾은선끼리 선분 교차 (16 마디 묶음 상자로 먼저 거름) → 십자 {tee: false, end: '', who: ''}.
  // 삼거리 (ㅗ) = 한 도로 끝이 상대 중심선에서 «상대 반폭 (res.width / 2 · 차로 + 길어깨 + 보도) + 5 m» 안 (끝을 조금 못 미치게 · 넘게 그려도 붙게)
  //   · 끝이 조금 넘음 = 십자로 잡힌 점이 그 끝에서 (측점으로) 상대 반폭 + 5 m 안 → 십자 대신 tee 하나 (점 = 그 교차점 · 끝 방향 그대로 잘림)
  //   · 닿음 · 못 미침 = 끝점에서 상대 중심선 위 가장 가까운 점
  //   {e, n, sA, sB, tee: true, end: 'start' | 'end' (끝나는 도로의 시점 / 종점), who: 'A' | 'B' (끝나는 도로)} · 끝 하나에 tee 하나 · 두 끝이 한자리 (꺾인 곳) = 하나만
  const TEE_GAP = 5;                      // m, 삼거리로 붙이는 여유 (상대 반폭에 더함)
  const TEE_OVER = 1;                     // m, 가로질러 그린 끝이 상대 길 밖으로 이만큼도 안 나가면 삼거리 · 더 나가면 사거리 (JACK 1216: 18 m 도로 둘을 엇갈렸는데 삼거리로 잘렸음)
  function nearOn(P, e, n) {
    let best = { d: Infinity, e: P[0].e, n: P[0].n, s: P[0].s };
    for (let i = 0; i + 1 < P.length; i++) {
      const a = P[i], b = P[i + 1], dx = b.e - a.e, dy = b.n - a.n, l2 = dx * dx + dy * dy;
      const t = l2 > 0 ? clamp(((e - a.e) * dx + (n - a.n) * dy) / l2, 0, 1) : 0, x = a.e + dx * t, y = a.n + dy * t, d = Math.hypot(x - e, y - n);
      if (d < best.d) best = { d: d, e: x, n: y, s: a.s + (b.s - a.s) * t };
    }
    return best;
  }
  function cross(A, B) {
    if (!A || !B || !A.ok || !B.ok || !Array.isArray(A.axis) || !Array.isArray(B.axis) || A.axis.length < 2 || B.axis.length < 2) return [];
    const pa = A.axis, pb = B.axis, LA = pa[pa.length - 1].s, LB = pb[pb.length - 1].s, CH = 16;
    const gA = (A.width || 0) / 2 + TEE_GAP, gB = (B.width || 0) / 2 + TEE_GAP, oA = gA - TEE_GAP + TEE_OVER, oB = gB - TEE_GAP + TEE_OVER, raw = [], out = [], done = {};
    const boxes = (P) => {
      const o = [];
      for (let i = 0; i + 1 < P.length; i += CH) {
        const j1 = Math.min(P.length - 1, i + CH);
        let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
        for (let k = i; k <= j1; k++) { const p = P[k]; if (p.e < x0) x0 = p.e; if (p.e > x1) x1 = p.e; if (p.n < y0) y0 = p.n; if (p.n > y1) y1 = p.n; }
        o.push([i, j1, x0, y0, x1, y1]);
      }
      return o;
    };
    const BA = boxes(pa), BB = boxes(pb);
    for (const ba of BA) for (const bb of BB) {
      if (ba[4] < bb[2] || bb[4] < ba[2] || ba[5] < bb[3] || bb[5] < ba[3]) continue;
      for (let i = ba[0]; i < ba[1]; i++) for (let j = bb[0]; j < bb[1]; j++) {
        const p1 = pa[i], p2 = pa[i + 1], q1 = pb[j], q2 = pb[j + 1];
        const rx = p2.e - p1.e, ry = p2.n - p1.n, sx = q2.e - q1.e, sy = q2.n - q1.n, den = rx * sy - ry * sx;
        if (Math.abs(den) < 1e-12) continue;                 // 나란함
        const qx = q1.e - p1.e, qy = q1.n - p1.n, t = (qx * sy - qy * sx) / den, u = (qx * ry - qy * rx) / den;
        if (t < -1e-9 || t > 1 + 1e-9 || u < -1e-9 || u > 1 + 1e-9) continue;
        const e = p1.e + rx * t, n = p1.n + ry * t;
        if (raw.some((o) => Math.hypot(o.e - e, o.n - n) < 0.01)) continue;   // 마디 끝 겹침
        raw.push({ e: e, n: n, sA: p1.s + (p2.s - p1.s) * t, sB: q1.s + (q2.s - q1.s) * u });
      }
    }
    // 십자로 잡힌 점: 끝에서 상대 반폭 + 5 m 안이면 끝이 조금 넘은 삼거리 (가장 가까운 끝 · 이미 쓴 끝은 건너뜀 · 다 썼으면 그 끝의 겹친 점이라 버림)
    for (const c of raw) {
      const cand = [];
      if (c.sA <= oB + 1e-9) cand.push(['A', 'start', c.sA]);
      if (LA - c.sA <= oB + 1e-9) cand.push(['A', 'end', LA - c.sA]);
      if (c.sB <= oA + 1e-9) cand.push(['B', 'start', c.sB]);
      if (LB - c.sB <= oA + 1e-9) cand.push(['B', 'end', LB - c.sB]);
      if (!cand.length) { out.push({ e: c.e, n: c.n, sA: c.sA, sB: c.sB, tee: false, end: '', who: '' }); continue; }
      cand.sort((x, y) => x[2] - y[2]);
      const k = cand.find((q) => !done[q[0] + q[1]]);
      if (!k) continue;
      done[k[0] + k[1]] = true;
      out.push({ e: c.e, n: c.n, sA: c.sA, sB: c.sB, tee: true, end: k[1], who: k[0] });
    }
    // 끝점이 상대 중심선에 닿음 · 못 미침: 상대 중심선 위 가장 가까운 점 (이미 tee 가 된 끝 · 한자리에 이미 tee 가 있으면 건너뜀)
    const touch = (P1, P2, g, who) => {
      for (const [p, end] of [[P1[0], 'start'], [P1[P1.length - 1], 'end']]) {
        if (done[who + end]) continue;
        const c = nearOn(P2, p.e, p.n);
        if (!(c.d <= g + 1e-9) || out.some((o) => Math.hypot(o.e - c.e, o.n - c.n) <= g)) continue;
        done[who + end] = true;
        out.push(who === 'A' ? { e: c.e, n: c.n, sA: p.s, sB: c.s, tee: true, end: end, who: who } : { e: c.e, n: c.n, sA: c.s, sB: p.s, tee: true, end: end, who: who });
      }
    };
    touch(pa, pb, gB, 'A');
    touch(pb, pa, gA, 'B');
    out.sort((x, y) => x.sA - y.sA);
    return out;
  }

  const API = { BASIS: BASIS, TYPES: TYPES, ORDER: ORDER, DEF_TYPE: DEF_TYPE, PROFILES: PROFILES, LIM: LIM, LABEL: LABEL, MAXW: MAXW,
    WALK_DEF: WALK_DEF, CURB_H: CURB_H, CURB_W: CURB_W, PIN_W: PIN_W, TEE_GAP: TEE_GAP, KIND_NAME: KIND_NAME,
    defaults: defaults, clean: clean, build: build, heightAt: heightAt, surfAt: surfAt, cross: cross, nearCar: nearCar, corners: corners, JOIN_W: JOIN_W, CORNER_R: CORNER_R };
  root.RV_ROAD = API;
  if (typeof module !== 'undefined' && module.exports) module.exports = API;
})(typeof window !== 'undefined' ? window : globalThis);
