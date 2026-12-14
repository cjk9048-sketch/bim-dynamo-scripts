// 드론 로드뷰 처음 화면 큰 카드용 3D 드론 (직접 만든 모델 · 상표 · 로고 · 제품 그림 없음)
// three.js (MIT · https://threejs.org) + RoundedBoxGeometry · RoomEnvironment 를 esbuild 로 한 파일(IIFE)로 묶은 것이 drone3d.js.
// 다시 묶는 법: npm i three esbuild → npx esbuild drone3d.src.js --bundle --minify --format=iife --legal-comments=inline --outfile=drone3d.js
//   window.Drone3D.create(canvas, 'mapping' | '360', { pose: {yaw, pitch, roll} }) → { resize(w, h, dpr), render(t초), dispose() }
//   pose 를 주면 그 자세로 고정 (모델 확인용) · WebGL 이 안 되면 null
//   mapping = 모서리를 깎은 긴 몸체의 매핑 기체 (앞팔 옆으로 · 뒷팔 아래 뒤로 · 3축 짐벌 + 여러 렌즈 블록)
//   360     = 양옆 얇은 덕트 네 개 + 탄소판 틀 + 가운데 세로 360 카메라 블록의 납작한 기체
// 모양 원칙 (JACK 1214 «귀여움 → 각지게» → «전문적인 모양»): 실제 산업용 기체처럼 — 매끈한 면 + 모서리만 깎은 단면(로프트) ·
//   형광 선 없음 · 실물 부품(위성 안테나 · 냉각 틈 · 3축 짐벌 · 착륙 다리 · 감지 창) · 짙은 회색 무광 · 종류색은 작은 띠로만.
import * as THREE from 'three';
import { RoomEnvironment } from 'three/examples/jsm/environments/RoomEnvironment.js';
import { RoundedBoxGeometry } from 'three/examples/jsm/geometries/RoundedBoxGeometry.js';

const V3 = THREE.Vector3;
const UP = new V3(0, 1, 0);

function materials(kind) {
  const std = (c, r, m, extra) => new THREE.MeshStandardMaterial(Object.assign({ color: c, roughness: r, metalness: m }, extra || {}));
  const DS = { side: THREE.DoubleSide };
  return {
    body: std(0x42474d, 0.58, 0.18, DS),          // 짙은 회색 무광 (몸체)
    cover: std(0x2a2e33, 0.5, 0.22, DS),          // 배터리 · 덮개
    arm: std(0x1b1e21, 0.48, 0.3, DS),            // 팔 (탄소 느낌)
    groove: std(0x0b0d0f, 0.85, 0.05),
    plate: std(0x1a1d20, 0.6, 0.25),
    metal: std(0x1c1f23, 0.32, 0.85),
    steel: std(0x9099a1, 0.3, 0.9),
    duct: std(0x34393e, 0.55, 0.2, DS),
    black: std(0x121418, 0.42, 0.3, DS),
    rubber: std(0x0e0f11, 0.9, 0.0),
    band: std(kind === 'mapping' ? 0x1fb6cf : 0xe2951f, 0.5, 0.2),     // 종류색 작은 띠
    glass: new THREE.MeshPhysicalMaterial({ color: 0x04060a, roughness: 0.04, metalness: 0, clearcoat: 1, clearcoatRoughness: 0.03, envMapIntensity: 1.8 }),
    tint: new THREE.MeshPhysicalMaterial({ color: 0x12294a, roughness: 0.05, metalness: 0.35, clearcoat: 1, clearcoatRoughness: 0.02, envMapIntensity: 2.0 }),
    laser: new THREE.MeshPhysicalMaterial({ color: 0x3a0707, roughness: 0.08, metalness: 0.2, clearcoat: 1, envMapIntensity: 1.5 }),
    blade: std(0x16181b, 0.5, 0.2, { side: THREE.DoubleSide, transparent: true, opacity: 0.62 }),
    disc: new THREE.MeshBasicMaterial({ color: 0xcfd9df, transparent: true, opacity: 0.06, side: THREE.DoubleSide, depthWrite: false }),
    red: new THREE.MeshBasicMaterial({ color: 0xff3b3b }),
    green: new THREE.MeshBasicMaterial({ color: 0x38ff8a }),
    white: new THREE.MeshBasicMaterial({ color: 0xe8f4ff }),
  };
}

function shadowed(o) { o.traverse((m) => { if (m.isMesh && !m.material.isMeshBasicMaterial) { m.castShadow = true; m.receiveShadow = true; } }); return o; }

// 모서리를 깎은 네모 단면 한 장 (점 8개) : 가운데 c · 옆 방향 side · 위 방향 up · 반폭 w · 위/아래 높이 top/bot · 깎는 크기 ch
function ring(c, side, up, w, top, bot, ch) {
  const P = (x, y) => c.clone().addScaledVector(side, x).addScaledVector(up, y);
  return [P(w - ch, top), P(w, top - ch), P(w, bot + ch), P(w - ch, bot), P(-(w - ch), bot), P(-w, bot + ch), P(-w, top - ch), P(-(w - ch), top)];
}
// 단면들을 이어 붙인 덩어리 (면마다 평평 · 긴 모서리 선이 또렷함) + 양 끝 막음
function loft(rings, mat) {
  const pos = [];
  const tri = (a, b, c) => pos.push(a.x, a.y, a.z, b.x, b.y, b.z, c.x, c.y, c.z);
  for (let i = 0; i < rings.length - 1; i++) for (let j = 0; j < 8; j++) {
    const k = (j + 1) % 8;
    tri(rings[i][j], rings[i + 1][k], rings[i][k]); tri(rings[i][j], rings[i + 1][j], rings[i + 1][k]);
  }
  const f = rings[0], l = rings[rings.length - 1];
  for (let j = 1; j < 7; j++) { tri(f[0], f[j], f[j + 1]); tri(l[0], l[j + 1], l[j]); }
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.computeVertexNormals();
  return new THREE.Mesh(g, mat);
}
// 앞뒤(z)로 늘어선 단면 [z, 반폭, 위, 아래, 깎기] 로 만든 몸체
const X = new V3(1, 0, 0);
function hullZ(secs, mat) { return loft(secs.map(([z, w, t, b, c]) => ring(new V3(0, 0, z), X, UP, w, t, b, c)), mat); }
// 두 점 사이 깎은 네모 단면 막대 (끝으로 갈수록 가늘게)
function beam(a, b, w0, h0, w1, h1, ch, mat) {
  const d = b.clone().sub(a).normalize();
  const side = new V3().crossVectors(d, UP).normalize();
  const up = new V3().crossVectors(side, d).normalize();
  return loft([ring(a, side, up, w0, h0, -h0, ch), ring(b, side, up, w1, h1, -h1, ch * 0.8)], mat);
}
// 얇은 모따기 상자 (모서리가 빛을 받는 작은 둥글림)
function cbox(w, h, d, c, mat) { return new THREE.Mesh(new RoundedBoxGeometry(w, h, d, 2, c), mat); }
function pane(w, h, d, mat) { return new THREE.Mesh(new THREE.BoxGeometry(w, h, d), mat); }
function cyl(r0, r1, h, mat, seg) { return new THREE.Mesh(new THREE.CylinderGeometry(r0, r1, h, seg || 32), mat); }
function cylZ(r, len, mat) { const g = new THREE.CylinderGeometry(r, r, len, 32); g.rotateX(Math.PI / 2); return new THREE.Mesh(g, mat); }
function cylX(r, len, mat) { const g = new THREE.CylinderGeometry(r, r, len, 32); g.rotateZ(Math.PI / 2); return new THREE.Mesh(g, mat); }
function rod(a, b, r, mat) {
  const d = b.clone().sub(a), len = d.length();
  const m = new THREE.Mesh(new THREE.CylinderGeometry(r, r, len, 12), mat);
  m.position.copy(a).addScaledVector(d, 0.5);
  m.quaternion.setFromUnitVectors(UP, d.normalize());
  return m;
}
// 감지 창 : 검은 유리판 + 작은 렌즈 둘 (dir = 'z' 앞뒤 · 'x' 옆)
function visionPair(w, h, m, dir) {
  const g = new THREE.Group();
  if (dir === 'x') {
    g.add(pane(0.012, h, w, m.glass));
    for (const s of [-1, 1]) { const l = cylX(h * 0.3, 0.02, m.tint); l.position.z = s * w * 0.28; g.add(l); }
  } else {
    g.add(pane(w, h, 0.012, m.glass));
    for (const s of [-1, 1]) { const l = cylZ(h * 0.3, 0.02, m.tint); l.position.x = s * w * 0.28; g.add(l); }
  }
  return g;
}
// 모터 : 받침 + 고정자 틈 + 회전자 종 + 축
function motor(r, m) {
  const g = new THREE.Group();
  const base = cyl(r, r * 1.08, r * 0.7, m.metal); base.position.y = r * 0.35; g.add(base);
  const gap = cyl(r * 0.82, r * 0.82, r * 0.25, m.steel); gap.position.y = r * 0.8; g.add(gap);
  const bell = cyl(r * 0.92, r, r * 0.75, m.metal); bell.position.y = r * 1.28; g.add(bell);
  const cap = cyl(r * 0.45, r * 0.6, r * 0.25, m.steel); cap.position.y = r * 1.75; g.add(cap);
  g.userData.top = r * 1.85;
  return g;
}

// 프로펠러 : 날개 n 장 + 도는 반투명 원판 (빠르게 돌 때의 흐림)
function makeProp(R, m, n) {
  const g = new THREE.Group();
  const sh = new THREE.Shape();
  sh.moveTo(0.04, -0.03);
  sh.quadraticCurveTo(R * 0.4, -R * 0.15, R * 0.96, -R * 0.06);
  sh.lineTo(R, R * 0.02);
  sh.quadraticCurveTo(R * 0.45, R * 0.11, 0.04, 0.035);
  sh.closePath();
  const geo = new THREE.ExtrudeGeometry(sh, { depth: 0.008, bevelEnabled: false, curveSegments: 10 });
  geo.rotateX(-Math.PI / 2);
  const spin = new THREE.Group();
  for (let i = 0; i < n; i++) { const b = new THREE.Mesh(geo, m.blade); b.rotation.y = i * Math.PI * 2 / n; spin.add(b); }
  const disc = new THREE.Mesh(new THREE.CircleGeometry(R, 48).rotateX(-Math.PI / 2), m.disc);
  disc.position.y = 0.004;
  g.add(spin, disc);
  const hub = cyl(0.035, 0.045, 0.04, m.metal, 20); hub.position.y = 0.012; g.add(hub);
  g.userData.spin = spin;
  return g;
}

// ---- 매핑 기체 : 모서리를 깎은 긴 몸체 · 위 배터리 · 앞팔 옆으로 · 뒷팔 아래 뒤로 · 3축 짐벌 + 렌즈 블록
function buildMapping(m) {
  const root = new THREE.Group(), props = [];
  // 몸체 (앞코 → 어깨 → 몸통 → 꼬리)
  root.add(hullZ([
    [0.93, 0.13, 0.04, -0.10, 0.03],
    [0.78, 0.23, 0.11, -0.14, 0.05],
    [0.50, 0.30, 0.16, -0.17, 0.07],
    [-0.42, 0.30, 0.16, -0.17, 0.07],
    [-0.72, 0.26, 0.13, -0.15, 0.06],
    [-0.85, 0.18, 0.07, -0.10, 0.04],
  ], m.body));
  // 위 배터리 (어두운 덮개 · 뒤로 살짝 나옴) + 잔량 표시 · 잠금
  root.add(hullZ([[0.30, 0.17, 0.2, 0.13, 0.03], [0.22, 0.2, 0.225, 0.13, 0.035], [-0.70, 0.2, 0.225, 0.11, 0.035], [-0.80, 0.16, 0.19, 0.09, 0.03]], m.cover));
  for (let i = 0; i < 4; i++) { const l = pane(0.022, 0.006, 0.022, i < 3 ? m.green : m.groove); l.position.set(-0.06 + i * 0.04, 0.227, -0.6); root.add(l); }
  const latch = cbox(0.12, 0.02, 0.05, 0.008, m.plate); latch.position.set(0, 0.228, -0.68); root.add(latch);
  // 위성 안테나 (낮은 원반) · 위 표시등
  const gnss = cyl(0.095, 0.105, 0.035, m.black); gnss.position.set(0, 0.165, 0.5); root.add(gnss);
  const gcap = cyl(0.07, 0.07, 0.008, m.plate); gcap.position.set(0, 0.186, 0.5); root.add(gcap);
  const beacon = cbox(0.05, 0.02, 0.05, 0.008, m.white); beacon.position.set(0, 0.232, 0.0); root.add(beacon);
  // 감지 창 (앞 · 뒤 · 옆 · 아래)
  const vf = visionPair(0.2, 0.06, m); vf.position.set(0, -0.03, 0.931); root.add(vf);
  const vb = visionPair(0.24, 0.06, m); vb.position.set(0, -0.015, -0.851); root.add(vb);
  const vd = pane(0.16, 0.012, 0.1, m.glass); vd.position.set(0, -0.171, -0.1); root.add(vd);
  for (const sx of [-1, 1]) {
    const vs = visionPair(0.16, 0.05, m, 'x'); vs.position.set(sx * 0.301, 0.0, 0.33); root.add(vs);
    for (let i = 0; i < 7; i++) {                                                   // 옆 냉각 틈 (비스듬한 줄)
      const s = pane(0.008, 0.11, 0.016, m.groove); s.position.set(sx * 0.301, -0.005, 0.1 - i * 0.06); s.rotation.x = 0.5; root.add(s);
    }
    const seam = pane(0.006, 0.006, 0.9, m.groove); seam.position.set(sx * 0.3, 0.092, -0.0); root.add(seam);   // 몸체 이음 선
    // 뒤 착륙 다리 + 아래로 내린 안테나
    const leg = cbox(0.05, 0.13, 0.16, 0.015, m.plate); leg.position.set(sx * 0.2, -0.225, -0.5); root.add(leg);
    const foot = cbox(0.06, 0.025, 0.19, 0.01, m.rubber); foot.position.set(sx * 0.2, -0.295, -0.5); root.add(foot);
  }
  // 3축 짐벌 : 받침판 → 방향 모터 → 뒤 기둥 · 기울기 모터 → 옆 팔 · 끄덕임 모터 → 카메라
  const damp = cbox(0.3, 0.03, 0.26, 0.01, m.plate); damp.position.set(0, -0.185, 0.56); root.add(damp);
  for (const sx of [-1, 1]) for (const sz of [-1, 1]) { const b = cyl(0.022, 0.022, 0.03, m.rubber, 12); b.position.set(sx * 0.11, -0.21, 0.56 + sz * 0.09); root.add(b); }
  const yaw = cyl(0.085, 0.085, 0.07, m.metal); yaw.position.set(0, -0.245, 0.54); root.add(yaw);
  const post = cbox(0.08, 0.22, 0.05, 0.015, m.plate); post.position.set(0, -0.36, 0.5); root.add(post);
  const rollM = cylZ(0.075, 0.07, m.metal); rollM.position.set(0, -0.43, 0.545); root.add(rollM);
  const yoke = cbox(0.5, 0.06, 0.035, 0.012, m.plate); yoke.position.set(0.03, -0.43, 0.595); root.add(yoke);
  const sideArm = cbox(0.035, 0.07, 0.2, 0.012, m.plate); sideArm.position.set(0.27, -0.43, 0.68); root.add(sideArm);
  const pitchM = cylX(0.065, 0.05, m.metal); pitchM.position.set(0.275, -0.43, 0.77); root.add(pitchM);
  const blk = cbox(0.46, 0.27, 0.3, 0.03, m.black); blk.position.set(0, -0.43, 0.77); root.add(blk);
  const front = 0.77 + 0.15;
  const face = pane(0.42, 0.23, 0.012, m.glass); face.position.set(0, -0.43, front); root.add(face);                    // 앞 유리판
  const wide = cylZ(0.085, 0.06, m.metal); wide.position.set(-0.1, -0.43, front + 0.01); root.add(wide);                // 광각 (큰 렌즈)
  const wideRing = new THREE.Mesh(new THREE.TorusGeometry(0.08, 0.009, 10, 40), m.steel); wideRing.position.set(-0.1, -0.43, front + 0.04); root.add(wideRing);
  const wideGlass = new THREE.Mesh(new THREE.SphereGeometry(0.072, 24, 12, 0, Math.PI * 2, 0, Math.PI / 2).rotateX(Math.PI / 2), m.tint); wideGlass.scale.z = 0.35; wideGlass.position.set(-0.1, -0.43, front + 0.035); root.add(wideGlass);
  for (const y of [-0.37, -0.49]) {                                                                                       // 망원 둘
    const t = cylZ(0.042, 0.05, m.metal); t.position.set(0.09, y, front + 0.005); root.add(t);
    const tg = cylZ(0.033, 0.052, m.tint); tg.position.set(0.09, y, front + 0.006); root.add(tg);
  }
  const rf = pane(0.05, 0.03, 0.014, m.laser); rf.position.set(0.175, -0.37, front + 0.002); root.add(rf);              // 레이저 거리계 창
  const fill = pane(0.05, 0.03, 0.014, m.white); fill.position.set(0.175, -0.49, front + 0.002); root.add(fill);        // 보조 조명
  // 팔 : 앞팔 = 옆으로 펴짐(높음) · 뒷팔 = 아래 뒤로 내려 펴짐(낮음)
  const spec = [
    [1, 1, new V3(0.27, 0.06, 0.46), new V3(0.86, 0.17, 0.6), 0.5],
    [-1, 1, new V3(-0.27, 0.06, 0.46), new V3(-0.86, 0.17, 0.6), 0.5],
    [1, -1, new V3(0.27, 0.0, -0.44), new V3(0.82, -0.15, -0.8), 0.5],
    [-1, -1, new V3(-0.27, 0.0, -0.44), new V3(-0.82, -0.15, -0.8), 0.5],
  ];
  for (const [sx, sz, a, b, R] of spec) {
    const hinge = cyl(0.075, 0.075, 0.13, m.metal, 24); hinge.position.set(a.x + sx * 0.03, a.y, a.z); root.add(hinge);   // 접는 축
    root.add(beam(a, b, 0.062, 0.042, 0.045, 0.032, 0.016, m.arm));
    if (sz > 0) {                                                                                                         // 앞팔 종류색 띠 (앞뒤 구분)
      const p0 = a.clone().lerp(b, 0.62), p1 = a.clone().lerp(b, 0.7);
      root.add(beam(p0, p1, 0.056, 0.04, 0.055, 0.039, 0.016, m.band));
    }
    const mt = motor(0.085, m); mt.position.set(b.x, b.y, b.z); root.add(mt);
    const mount = cyl(0.095, 0.08, 0.06, m.arm, 24); mount.position.set(b.x, b.y - 0.01, b.z); root.add(mount);
    const p = makeProp(R, m, 2); p.position.set(b.x, b.y + mt.userData.top, b.z); root.add(p); props.push([p, (sx * sz) > 0 ? 1 : -1]);
    if (sz > 0) {                                                                                                         // 앞 착륙 다리
      root.add(rod(new V3(b.x, b.y - 0.03, b.z), new V3(b.x, b.y - 0.3, b.z + 0.02), 0.016, m.plate));
      const ft = cyl(0.026, 0.026, 0.03, m.rubber, 12); ft.position.set(b.x, b.y - 0.31, b.z + 0.02); root.add(ft);
    } else {                                                                                                              // 뒷팔 아래 안테나
      root.add(rod(new V3(b.x, b.y - 0.03, b.z), new V3(b.x, b.y - 0.2, b.z - 0.01), 0.013, m.plate));
    }
    const led = pane(0.05, 0.016, 0.03, sz > 0 ? m.red : m.green); led.position.set(b.x, b.y - 0.045, b.z + sz * 0.085); root.add(led);
  }
  shadowed(root);
  return { root, props };
}

// ---- 납작한 360 기체 : 얇은 둥근 덕트 네 개 + 탄소판 틀 + 가운데 세로 360 카메라 블록 + 뒤 배터리 · 안테나
function buildOsv(m) {
  const root = new THREE.Group(), props = [];
  const DX = 1.02, DZ = 0.6;
  // 가운데 몸체 (앞뒤로 깎임)
  root.add(hullZ([[0.5, 0.3, 0.09, -0.13, 0.04], [0.38, 0.4, 0.14, -0.16, 0.05], [-0.38, 0.4, 0.14, -0.16, 0.05], [-0.5, 0.3, 0.09, -0.13, 0.04]], m.body));
  // 아래 탄소판 틀 : 가로대 + 양옆 세로대 + 기둥
  const bar = cbox(DX * 2, 0.03, 0.4, 0.01, m.arm); bar.position.y = -0.14; root.add(bar);
  const barT = cbox(DX * 2 - 0.5, 0.025, 0.28, 0.01, m.arm); barT.position.y = 0.1; root.add(barT);
  for (const sx of [-1, 1]) {
    const rail = cbox(0.16, 0.03, DZ * 2, 0.01, m.arm); rail.position.set(sx * DX, -0.14, 0); root.add(rail);
    for (const sz of [-1, 1]) { const st = cyl(0.016, 0.016, 0.24, m.steel, 10); st.position.set(sx * 0.62, -0.02, sz * 0.1); root.add(st); }
    const link = cbox(0.1, 0.2, 0.16, 0.02, m.duct); link.position.set(sx * DX, 0, 0); root.add(link);                   // 앞뒤 덕트 잇기
  }
  // 가운데 세로 360 카메라 블록 (옆면 냉각 홈 · 위아래 어안 렌즈)
  const blk = cbox(0.5, 0.92, 0.56, 0.035, m.black); root.add(blk);
  for (const sx of [-1, 1]) for (let i = 0; i < 7; i++) {
    const g = pane(0.008, 0.018, 0.36, m.groove); g.position.set(sx * 0.251, -0.3 + i * 0.1, 0); root.add(g);
  }
  for (const k of [1, -1]) {
    const d = new THREE.Mesh(new THREE.SphereGeometry(0.19, 40, 20, 0, Math.PI * 2, 0, Math.PI / 2), m.glass);
    d.position.y = k * 0.47; if (k < 0) d.rotation.x = Math.PI; root.add(d);
    const seat = cyl(0.225, 0.225, 0.03, m.metal, 48); seat.position.y = k * 0.465; root.add(seat);
    const bez = new THREE.Mesh(new THREE.TorusGeometry(0.197, 0.014, 12, 56), m.steel); bez.rotation.x = Math.PI / 2; bez.position.y = k * 0.482; root.add(bez);
    const core = new THREE.Mesh(new THREE.SphereGeometry(0.065, 16, 10), m.tint); core.position.y = k * 0.55; core.scale.y = 0.6; root.add(core);
  }
  const vf = visionPair(0.26, 0.05, m); vf.position.set(0, -0.06, 0.281); root.add(vf);                                  // 블록 앞 감지 창
  const tag = pane(0.2, 0.014, 0.008, m.band); tag.position.set(0, 0.3, 0.281); root.add(tag);                            // 종류색 작은 띠
  const rec = pane(0.03, 0.03, 0.008, m.red); rec.position.set(0.16, 0.36, 0.281); root.add(rec);                         // 녹화 표시등
  // 뒤 배터리 + 안테나 둘
  const bat = cbox(0.52, 0.2, 0.26, 0.03, m.cover); bat.position.set(0, 0.0, -0.6); root.add(bat);
  const strap = pane(0.09, 0.212, 0.272, m.rubber); strap.position.set(0, 0.0, -0.6); root.add(strap);
  for (const sx of [-1, 1]) {
    root.add(rod(new V3(sx * 0.2, 0.09, -0.66), new V3(sx * 0.34, 0.36, -0.86), 0.012, m.plate));
    const tip = cyl(0.02, 0.02, 0.07, m.rubber, 10); tip.position.set(sx * 0.34, 0.36, -0.86); tip.quaternion.setFromUnitVectors(UP, new V3(sx * 0.14, 0.27, -0.2).normalize()); root.add(tip);
  }
  // 덕트 네 개 : 얇은 벽 · 꺾인 단면 (단면 마디마다 따로 돌려 모서리 선이 또렷함)
  const prof = [[0.43, 0.11], [0.445, 0.135], [0.5, 0.135], [0.528, 0.105], [0.528, -0.09], [0.5, -0.13], [0.45, -0.13], [0.43, -0.105], [0.43, 0.11]];
  const rim = new THREE.Group();
  for (let i = 0; i < prof.length - 1; i++) rim.add(new THREE.Mesh(new THREE.LatheGeometry([new THREE.Vector2(prof[i][0], prof[i][1]), new THREE.Vector2(prof[i + 1][0], prof[i + 1][1])], 64), m.duct));
  for (const [sx, sz] of [[1, 1], [-1, 1], [1, -1], [-1, -1]]) {
    const g = new THREE.Group(); g.position.set(sx * DX, 0.0, sz * DZ);
    g.add(rim.clone());
    for (let i = 0; i < 3; i++) {                                                   // 가는 받침살 셋
      const s = pane(0.44, 0.02, 0.028, m.plate); const a = i * Math.PI * 2 / 3 + (sz > 0 ? 0.52 : -0.52);
      s.position.set(Math.cos(a) * 0.22, -0.09, Math.sin(a) * 0.22); s.rotation.y = -a; g.add(s);
    }
    const mt = motor(0.07, m); mt.position.y = -0.11; g.add(mt);
    const p = makeProp(0.4, m, 3); p.position.y = -0.11 + mt.userData.top; g.add(p); props.push([p, (sx * sz) > 0 ? 1 : -1]);
    const sen = pane(0.1, 0.04, 0.012, m.glass); sen.position.set(0, 0.0, sz * 0.529); g.add(sen);                        // 덕트 앞뒤 센서 창
    const led = pane(0.012, 0.022, 0.09, sz > 0 ? m.white : m.red); led.position.set(sx * 0.53, 0.0, 0); g.add(led);
    root.add(g);
  }
  shadowed(root);
  return { root, props };
}

function create(canvas, kind, opts) {
  opts = opts || {};
  let renderer;
  try {
    renderer = new THREE.WebGLRenderer({ canvas, antialias: true, alpha: true, powerPreference: 'low-power' });
    if (!renderer.getContext()) return null;
  } catch (e) { return null; }
  try {
    renderer.setClearColor(0x000000, 0);
    renderer.toneMapping = THREE.ACESFilmicToneMapping;
    renderer.toneMappingExposure = 1.1;
    renderer.outputColorSpace = THREE.SRGBColorSpace;
    renderer.shadowMap.enabled = true;
    renderer.shadowMap.type = THREE.PCFSoftShadowMap;
    const scene = new THREE.Scene();
    const pm = new THREE.PMREMGenerator(renderer);
    scene.environment = pm.fromScene(new RoomEnvironment(), 0.04).texture;
    pm.dispose();
    const m = materials(kind);
    const model = kind === 'mapping' ? buildMapping(m) : buildOsv(m);
    const holder = new THREE.Group(); holder.add(model.root); scene.add(holder);
    const key = new THREE.DirectionalLight(0xffffff, 1.9); key.position.set(2.5, 5, 3.5); key.castShadow = true;
    key.shadow.mapSize.set(1024, 1024); key.shadow.radius = 6; key.shadow.bias = -0.0004;
    Object.assign(key.shadow.camera, { left: -3, right: 3, top: 3, bottom: -3, near: 1, far: 14 });
    scene.add(key);
    const rim = new THREE.DirectionalLight(kind === 'mapping' ? 0x38d6f0 : 0xffb25a, 1.2); rim.position.set(-3.5, 2, -3); scene.add(rim);
    const floor = new THREE.Mesh(new THREE.PlaneGeometry(12, 12).rotateX(-Math.PI / 2), new THREE.ShadowMaterial({ opacity: 0.5 }));
    floor.position.y = -1.25; floor.receiveShadow = true; scene.add(floor);
    const cam = new THREE.PerspectiveCamera(30, 1.5, 0.1, 60);
    const place = () => {
      // 드론이 칸 폭의 약 38 % · 위쪽 제목과 안 겹치게 아래로 (lookAt 을 위로)
      const t2 = Math.tan(THREE.MathUtils.degToRad(cam.fov / 2));
      const need = kind === 'mapping' ? [6.9, 4.4] : [7.8, 4.4];
      const d = Math.max(need[0] / (2 * t2 * cam.aspect), need[1] / (2 * t2));
      cam.position.set(0, d * 0.2, d); cam.lookAt(0, 0.72, 0);
    };
    return {
      resize(w, h, dpr) { renderer.setPixelRatio(dpr || 1); renderer.setSize(w, h, false); cam.aspect = w / h; cam.updateProjectionMatrix(); place(); },
      render(t) {
        for (const [p, dirn] of model.props) p.userData.spin.rotation.y = t * 38 * dirn;
        if (opts.pose) {
          holder.position.y = 0; holder.rotation.set(opts.pose.pitch || 0, opts.pose.yaw || 0, opts.pose.roll || 0);
        } else if (kind === 'mapping') {
          holder.position.y = Math.sin(t * 1.2) * 0.07;
          holder.rotation.set(0.14 + Math.sin(t * 0.8) * 0.05, 0.4 + Math.sin(t * 0.35) * 0.6, Math.sin(t * 0.6) * 0.07);
        } else {
          holder.position.y = Math.sin(t * 1.3) * 0.08;
          holder.rotation.set(0.07 + Math.sin(t * 0.7) * 0.04, Math.sin(t * 0.3) * 0.75, Math.sin(t * 0.5) * 0.05);
        }
        renderer.render(scene, cam);
      },
      dispose() { renderer.dispose(); },
    };
  } catch (e) { try { renderer.dispose(); } catch (e2) { /* 무시 */ } return null; }
}

window.Drone3D = { create };
