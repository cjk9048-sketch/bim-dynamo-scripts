/* 간이 도로 셈 (viewer/road.js) 화면 없이 시험 — node viewer_test/check_road_calc.js
 * 평지 · 성토 · 절토 단면은 손셈 (사다리꼴 + 횡단경사 보정) 과 견줌 · 좌표는 지어낸 값 (현장 값 아님).
 */
'use strict';
const path = require('path');
const R = require(path.join(__dirname, '..', 'viewer', 'road.js'));

let nPass = 0, nFail = 0;
const r4 = (v) => (typeof v === 'number' ? +v.toFixed(4) : v);
function chk(name, cond, info) {
  if (cond) nPass++; else nFail++;
  console.log('   %s  %s%s', cond ? '통과' : '실패', name, info !== undefined ? '  (' + info + ')' : '');
}
function near(name, got, want, tol) { chk(name, Math.abs(got - want) <= tol, '값 ' + r4(got) + ' · 기대 ' + r4(want) + ' ± ' + tol); }

const E0 = 1000, N0 = 2000;                                          // 지어낸 원점
const flat = (z) => () => z;
const prm = (type, o) => Object.assign(R.defaults(type), o || {});
const cnt = (res, k) => res.warns.filter((w) => w.kind === k).length;

console.log('== 종류 표 · 매개변수');
chk('기본 = 국지도로', R.defaults().type === 'local' && R.TYPES.local.def === true);
chk('모르는 열쇠 = 국지도로', R.defaults('zz').type === 'local');
for (const k of ['mgmt', 'access', 'local', 'collector']) {
  const t = R.TYPES[k];
  near(t.name + ' 전체 폭 = 차로 × 폭 + 길어깨 × 2', t.lanes * t.laneW + 2 * t.shoulder, t.width, 1e-9);
}
chk('국지도로 반지름 60 · 산지 경사 15', R.TYPES.local.radius === 60 && R.defaults('local').maxGrade === 15);
chk('집산도로 반지름 140 · 산지 경사 10', R.TYPES.collector.radius === 140 && R.defaults('collector').maxGrade === 10);
chk('관리용 = 규칙 밖 표시', R.TYPES.mgmt.outside === true && R.TYPES.mgmt.lanes === 1);
chk('근거 글', /2015 시행본/.test(R.BASIS) && /개략 검토용/.test(R.BASIS));
chk('차로 4 → 2 (끝값)', R.clean({ lanes: 4 }).prm.lanes === 2);
chk('차로 폭 글자 → ok:false', R.clean({ laneW: 'abc' }).ok === false);
chk('직접 입력 = 국지도로 숫자로 시작', R.defaults('custom').laneW === 3 && R.defaults('custom').type === 'custom');

console.log('== 평지 직선 100 m 국지도로');
const P2 = [[E0, N0], [E0 + 100, N0]];
let r = R.build(P2, prm('local', { cross: 0 }), flat(100));
chk('ok', r.ok, r.msg);
near('연장 100', r.qty.len, 100, 1e-9);
near('포장 면적 = 8 × 100', r.qty.pave, 800, 1e-9);
near('절토 0 (횡단경사 0)', r.qty.cut, 0, 1e-6);
near('성토 0 (횡단경사 0)', r.qty.fill, 0, 1e-6);
near('차지한 넓이 = 포장 (사면 없음)', r.qty.area, 800, 1e-3);
chk('경고 없음', r.warns.length === 0, r.warns.map((w) => w.text).join(' / '));
chk('단면 간격 2 m (51 단면)', r.sections.length === 51 && r.axis.length === 51, r.sections.length);
r = R.build(P2, prm('local'), flat(100));
// 횡단경사 2 % = 가운데만 땅 높이 · 양쪽은 깎임: 포장 쐐기 2 × ½ × 4 × 0.08 + 사면 2 × ½ × 0.08 × 0.08 (1:1)
near('횡단경사 2 % = 쐐기만 절토 (손셈 32.64)', r.qty.cut, (2 * 0.5 * 4 * 0.08 + 2 * 0.5 * 0.08 * 0.08) * 100, 0.05);
near('  성토 0', r.qty.fill, 0, 1e-6);
chk('  경고 없음', r.warns.length === 0);

console.log('== 성토 2 m · 절토 2 m (시점 · 종점 높이)');
const ends100 = prm('local', { profile: 'ends', z0: 100, z1: 100 });
r = R.build(P2, ends100, flat(98));
// 손셈: 길어깨 끝 높이 2 − 0.08 = 1.92 · 사면 1:1.5 → 가로 2.88 · 단면 = 8 × 2 − 0.32 (쐐기) + 2 × ½ × 1.92 × 2.88
const aF = 8 * 2 - 0.32 + 2 * 0.5 * 1.92 * 2.88;
near('성토 = 단면 21.21 × 100 (횡단경사 보정 손셈)', r.qty.fill, aF * 100, 0.5);
near('  사다리꼴 22 × 100 과 ±5 %', r.qty.fill / 2200, 1, 0.05);
near('  절토 0', r.qty.cut, 0, 1e-6);
chk('  단면 좌우 = 성토', r.sections[10].side[0] === -1 && r.sections[10].side[1] === -1);
near('  성토 사면 가로 2.88', Math.hypot(r.sections[10].left[3][0] - r.sections[10].left[2][0], r.sections[10].left[3][1] - r.sections[10].left[2][1]), 2.88, 1e-3);
near('  차지한 넓이 = (8 + 2 × 2.88) × 100', r.qty.area, (8 + 2 * 2.88) * 100, 0.5);
near('  성토 사면 넓이 = 2 × 빗변 × 100', r.qty.fillSlopeArea, 2 * Math.hypot(2.88, 1.92) * 100, 0.5);
chk('  경고 없음', r.warns.length === 0);
const rF = r;
r = R.build(P2, ends100, flat(102));
const aC = 8 * 2 + 0.32 + 2 * 0.5 * 2.08 * 2.08;                    // 길어깨 끝 2.08 · 1:1 → 가로 2.08
near('절토 = 단면 20.65 × 100 (횡단경사 보정 손셈)', r.qty.cut, aC * 100, 0.5);
near('  사다리꼴 20 × 100 과 ±5 %', r.qty.cut / 2000, 1, 0.05);
near('  성토 0', r.qty.fill, 0, 1e-6);
chk('  단면 좌우 = 절토', r.sections[10].side[0] === 1 && r.sections[10].side[1] === 1);

console.log('== 소단 (성토 6 m · 5 m 마다 1 m)');
r = R.build(P2, ends100, flat(94));
let L = r.sections[25].left;
chk('단면 점 = 가운데 · 차로 끝 · 길어깨 끝 · 소단 시작 · 소단 끝 · 땅', L.length === 6, L.length);
near('  소단 높이 같음 (평평)', L[3][2] - L[4][2], 0, 1e-9);
near('  소단 폭 1 m', Math.hypot(L[4][0] - L[3][0], L[4][1] - L[3][1]), 1, 1e-9);
near('  소단 = 길어깨 끝 − 5 m', L[3][2], 99.92 - 5, 1e-9);
near('  땅과 만난 점 = 길어깨 끝에서 9.88 m (7.5 + 1 + 0.92 × 1.5)', Math.hypot(L[5][0] - L[2][0], L[5][1] - L[2][1]), 9.88, 1e-3);
near('  땅과 만난 점 높이 = 땅', L[5][2], 94, 1e-3);
const aB = 8 * 6 - 0.32 + 2 * ((5.92 + 0.92) / 2 * 7.5 + 0.92 * 1 + 0.5 * 0.92 * 1.38);
near('  성토량 (소단 단면 손셈 102.09 × 100)', r.qty.fill, aB * 100, 1);

console.log('== 굽은 곳 (직각 꺾임)');
r = R.build([[E0, N0], [E0 + 200, N0], [E0 + 200, N0 + 200]], prm('local', { profile: 'ends', z0: 100, z1: 100 }), flat(100));
chk('ok', r.ok, r.msg);
chk('둥글림 하나 · 꼭짓점 번호 1', r.fillets.length === 1 && r.fillets[0].i === 1);
near('  반지름 = 기준 60', r.fillets[0].r, 60, 1e-9);
chk('  줄이지 않음', r.fillets[0].short === false && r.fillets[0].need === 60);
near('  호 길이 = 60 × π/2', r.qty.len - 2 * 140, 60 * Math.PI / 2, 1e-6);
chk('  연장 < 꺾은선 400', r.qty.len < 400, r4(r.qty.len));
near('  꼭짓점 측점 = 호 가운데 (140 + 30π/2)', r.fillets[0].s, 140 + 60 * Math.PI / 4, 1e-6);
let dmax = 0;
for (const a of r.axis) if (a.s > 140 + 1e-6 && a.s < 140 + 30 * Math.PI - 1e-6) dmax = Math.max(dmax, Math.abs(Math.hypot(a.e - (E0 + 140), a.n - (N0 + 60)) - 60));
near('  호 위 측점 = 중심에서 60', dmax, 0, 1e-6);
let arcN = r.axis.filter((a) => a.s > 140 + 1e-6 && a.s < 140 + 30 * Math.PI - 1e-6).length;
chk('  굽은 곳 더 촘촘 (1 m 안 · 94 개 넘음)', arcN >= 94, arcN);
chk('  반지름 경고 없음', cnt(r, 'radius') === 0);
near('  포장 면적 = 8 × 연장', r.qty.pave, 8 * r.qty.len, 1e-9);
r = R.build([[E0, N0], [E0 + 20, N0], [E0 + 20, N0 + 20]], prm('local'), flat(100));
near('양옆 20 m → 반지름 10 (접선 = 직선의 반)', r.fillets[0].r, 10, 1e-9);
chk('  줄임 표시', r.fillets[0].short === true);
chk('  반지름 경고 하나', cnt(r, 'radius') === 1, r.warns.map((w) => w.text).join(' / '));
chk('  경고 글 = «반지름 10 m · 기준 60 m 미달»', r.warns.some((w) => w.kind === 'radius' && /^반지름 10 m · 기준 60 m 미달/.test(w.text)));
r = R.build([[E0, N0], [E0 + 100, N0], [E0 + 200, N0 + 0.5]], prm('local'), flat(100));
chk('0.5° 미만 꺾임 = 둥글림 없음', r.ok && r.fillets.length === 0, (Math.atan2(0.5, 100) * 180 / Math.PI).toFixed(2) + '°');
r = R.build([[E0, N0], [E0 + 200, N0], [E0 + 200, N0 + 200]], prm('local', { radius: 30 }), flat(100));
chk('반지름 30 (기준 60 보다 작게 넣음) = 경고', cnt(r, 'radius') === 1 && r.fillets[0].r === 30 && !r.fillets[0].short);
r = R.build([[E0, N0], [E0 + 200, N0], [E0 + 200, N0 + 200]], prm('custom', { radius: 20 }), flat(100));
chk('직접 입력 반지름 20 = 경고 없음 (기준 없음)', r.ok && cnt(r, 'radius') === 0 && r.fillets[0].r === 20);
r = R.build([[E0, N0], [E0 + 20, N0], [E0 + 20, N0 + 20]], prm('custom', { radius: 20 }), flat(100));
chk('직접 입력 · 직선 짧아 줄임 = «반지름 20 → 10 m · 직선 짧음»', r.warns.some((w) => w.text === '반지름 20 → 10 m · 직선 짧음'), r.warns.map((w) => w.text).join(' / '));

console.log('== 종단경사');
const slope30 = (e) => 50 + 0.3 * (e - E0);
const P300 = [[E0, N0], [E0 + 300, N0]];
r = R.build(P300, prm('local'), slope30);
let gmax = 0;
for (let i = 0; i + 1 < r.axis.length; i++) gmax = Math.max(gmax, Math.abs((r.axis[i + 1].z - r.axis[i].z) / (r.axis[i + 1].s - r.axis[i].s)) * 100);
chk('30 % 비탈 «지형 따라» = 모든 구간 ≤ 15 %', gmax <= 15 + 0.01, '가장 급함 ' + gmax.toFixed(4) + ' %');
chk('  grade 칸도 ≤ 15 %', r.axis.every((a) => Math.abs(a.grade) <= 15.01));
chk('  경사 경고 없음', cnt(r, 'grade') === 0);
near('  절토 · 성토 고르게 (앞 · 뒤 평균) — 가운데 계획고 = 땅', r.axis[Math.floor(r.axis.length / 2)].z, slope30(E0 + 150), 0.5);
r = R.build(P300, prm('local', { profile: 'ends', z0: 50, z1: 140 }), slope30);
chk('«시점 · 종점» 30 % = 경사 경고', cnt(r, 'grade') === 1, r.warns.map((w) => w.text).join(' / '));
chk('  경고 글 = «종단경사 30.0 % · 기준 15 % 초과»', r.warns.some((w) => w.text === '종단경사 30.0 % · 기준 15 % 초과'));
const rolling = (e, n) => 100 + 6 * Math.sin((e - E0) / 25) + 3 * Math.cos((n - N0) / 30);
r = R.build([[E0, N0], [E0 + 400, N0 + 60]], prm('collector'), rolling);
gmax = 0;
for (let i = 0; i + 1 < r.axis.length; i++) gmax = Math.max(gmax, Math.abs((r.axis[i + 1].z - r.axis[i].z) / (r.axis[i + 1].s - r.axis[i].s)) * 100);
chk('굽이치는 땅 · 집산도로 «지형 따라» ≤ 10 %', gmax <= 10.01 && cnt(r, 'grade') === 0, gmax.toFixed(3) + ' %');
const P3 = [[E0, N0], [E0 + 100, N0], [E0 + 200, N0]];
r = R.build(P3, prm('local', { profile: 'points', zs: [100, 110, 100] }), flat(90));
const zAt = (res, s) => res.axis.reduce((b, a) => (Math.abs(a.s - s) < Math.abs(b.s - s) ? a : b)).z;
near('«꼭짓점 높이» 직선 구간 (s = 50 → 105)', zAt(r, 50), 105, 1e-9);
near('  꺾이는 곳 포물선 (s = 100 → 110 − 0.2 × 10 / 4)', zAt(r, 100), 109.5, 1e-9);
near('  포물선 시작 (s = 90 → 109)', zAt(r, 90), 109, 1e-9);
chk('  경사 10 % = 경고 없음', cnt(r, 'grade') === 0);
r = R.build(P3, prm('local', { profile: 'points', zs: [100, null, 100] }), flat(90));
near('  빈 꼭짓점 = 땅 90 → s = 50 은 95', zAt(r, 50), 95, 1e-9);
near('  골짜기 포물선 (s = 100 → 90 + 0.2 × 10 / 4)', zAt(r, 100), 90.5, 1e-9);

console.log('== 횡단 (1차로 한쪽 · 2차로 가운데)');
r = R.build(P2, prm('mgmt', { profile: 'ends', z0: 100, z1: 100 }), flat(100));
let sc = r.sections[20];
near('1차로: 왼쪽 차로 끝 − 오른쪽 = 0.02 × 3', sc.left[1][2] - sc.right[1][2], 0.06, 1e-9);
near('  길어깨 끝 차 = 0.02 × 4', sc.left[2][2] - sc.right[2][2], 0.08, 1e-9);
chk('  가운데선 없음 · 차로선 둘 · 길어깨선 둘', !r.lines.some((l) => l.k === 'center') && r.lines.filter((l) => l.k === 'lane').length === 2 && r.lines.filter((l) => l.k === 'shoulder').length === 2);
near('  포장 면적 = 4 × 100', r.qty.pave, 400, 1e-9);
r = R.build(P2, ends100, flat(100));
sc = r.sections[20];
chk('2차로: 가운데가 가장 높음', sc.left[0][2] > sc.left[1][2] && sc.left[0][2] > sc.right[1][2]);
near('  양쪽 차로 끝 같은 높이', sc.left[1][2] - sc.right[1][2], 0, 1e-9);
near('  차로 끝 = 가운데 − 0.02 × 3', sc.left[0][2] - sc.left[1][2], 0.06, 1e-9);
chk('  가운데선 있음', r.lines.some((l) => l.k === 'center' && l.pts.length === r.sections.length));

console.log('== heightAt (성토 2 m 도로)');
near('차로 가운데 = 계획고', R.heightAt(rF, E0 + 50, N0), 100, 1e-4);
near('차로 위 (가운데에서 2 m) = 100 − 0.04', R.heightAt(rF, E0 + 50.3, N0 + 2), 99.96, 1e-4);
near('사면 가운데 = 99.92 − 1.44 / 1.5', R.heightAt(rF, E0 + 50, N0 + 4 + 1.44), 98.96, 1e-4);
near('  오른쪽 사면도', R.heightAt(rF, E0 + 77.7, N0 - 4 - 1.44), 98.96, 1e-4);
chk('바깥 = NaN', Number.isNaN(R.heightAt(rF, E0 + 50, N0 + 20)));
chk('시점 앞 = NaN', Number.isNaN(R.heightAt(rF, E0 - 5, N0)));
chk('못 셈 결과 = NaN', Number.isNaN(R.heightAt(R.build(null, {}, flat(1)), E0, N0)));

console.log('== 땅을 못 만나는 사면 · 땅 없음');
r = R.build(P2, ends100, (e, n) => 102 + 2 * Math.abs(n - N0));    // 땅이 1:0.5 로 계속 오름 → 1:1 사면이 못 만남
chk('사면 경고 (좌우 하나씩)', cnt(r, 'slope') === 2, r.warns.map((w) => w.text).join(' / '));
chk('  글 = «사면 60 m 넘음 · 잘림»', r.warns.some((w) => w.text === '사면 60 m 넘음 · 잘림'));
L = r.sections[10].left;
near('  가로 60 m 에서 자름', Math.hypot(L[L.length - 1][0] - L[2][0], L[L.length - 1][1] - L[2][1]), 60, 1e-9);
chk('  잘림 표시', r.sections[10].trunc[0] === true && r.sections[10].trunc[1] === true);
r = R.build(P2, ends100, (e) => (e - E0 >= 40 && e - E0 <= 60 ? NaN : 98));
chk('땅 없음 = ground 경고 한 번', r.ok && cnt(r, 'ground') === 1, r.warns.map((w) => w.text).join(' / '));
chk('  그 단면 = 포장만 (좌우 점 3 개)', r.sections[25].left.length === 3 && r.sections[25].right.length === 3);
chk('  그 밖 단면 = 사면 있음', r.sections[5].left.length === 4);
chk('  성토량 < 땅 다 있을 때', r.qty.fill < rF.qty.fill - 100 && r.qty.fill > 0, r4(r.qty.fill));
r = R.build(P2, prm('local'), () => NaN);
chk('땅 전부 없음 + «지형 따라» = ok:false', r.ok === false && r.msg === '땅 높이 없음', r.msg);
r = R.build(P2, prm('local'), (e) => (e - E0 < 30 ? NaN : 100 + 0.05 * (e - E0)));
chk('땅 일부 없음 + «지형 따라» = 셈 됨 (빈 곳은 끝 값)', r.ok && Number.isFinite(r.axis[0].z) && cnt(r, 'ground') === 1);

console.log('== 그물 · 테두리 (굽은 도로 · 굽이치는 땅)');
const PC = [[E0, N0], [E0 + 150, N0 + 30], [E0 + 260, N0 - 40], [E0 + 400, N0 + 10]];
r = R.build(PC, prm('local'), rolling);
const M = r.mesh, nv = M.pos.length / 3, nt = M.idx.length / 3;
let imax = 0;
for (let i = 0; i < M.idx.length; i++) imax = Math.max(imax, M.idx[i]);
chk('ok', r.ok, r.msg);
chk('idx 가 pos 범위 안', imax < nv, imax + ' < ' + nv);
chk('kind 길이 = 세모 수', M.kind.length === nt && nt > 0, nt);
chk('pos NaN 없음', M.pos.every(Number.isFinite));
chk('kind = 0 · 1 · 2 · 3 모두 나옴', [0, 1, 2, 3].every((k) => M.kind.indexOf(k) >= 0), [0, 1, 2, 3].map((k) => M.kind.filter((x) => x === k).length).join(' · '));
chk('mesh.org = 첫 점 (반올림)', M.org[0] === E0 && M.org[1] === N0);
let up = 0;
for (let t = 0; t < nt; t++) {
  const a = 3 * M.idx[3 * t], b = 3 * M.idx[3 * t + 1], c = 3 * M.idx[3 * t + 2];
  if ((M.pos[b] - M.pos[a]) * (M.pos[c + 1] - M.pos[a + 1]) - (M.pos[b + 1] - M.pos[a + 1]) * (M.pos[c] - M.pos[a]) > 0) up++;
}
chk('세모 모두 위에서 반시계', up === nt, up + ' / ' + nt);
const E = r.edge;
chk('테두리 닫힘 (첫 점 = 끝 점)', E.length === 2 * r.sections.length + 1 && E[0] === E[E.length - 1]);
chk('선 = 차로 둘 · 가운데 · 길어깨 둘', r.lines.length === 5 && r.lines.every((l) => l.pts.length === r.sections.length));
near('포장 면적 = 8 × 연장', r.qty.pave, 8 * r.qty.len, 1e-9);
chk('차지한 넓이 > 포장 면적', r.qty.area > r.qty.pave);
chk('절토 · 성토 둘 다 > 0', r.qty.cut > 0 && r.qty.fill > 0, '절토 ' + r.qty.cut.toFixed(1) + ' · 성토 ' + r.qty.fill.toFixed(1));
const a40 = r.axis[40];
near('heightAt 중심선 = 축 계획고', R.heightAt(r, a40.e, a40.n), a40.z, 1e-3);
chk('mesh.org 넣기', R.build(P2, ends100, flat(98), { org: [E0 - 500, N0 - 500] }).mesh.pos[0] === 500);
near('opt.step 5 → 단면 21', R.build(P2, ends100, flat(98), { step: 5 }).sections.length, 21, 0);

console.log('== 잘못된 입력 (예외 없이 ok:false)');
const bad = [
  ['pts 없음', () => R.build(null, {}, flat(1))],
  ['점 1개', () => R.build([[E0, N0]], {}, flat(1))],
  ['같은 점 둘 (길이 0)', () => R.build([[E0, N0], [E0, N0]], {}, flat(1))],
  ['좌표 NaN', () => R.build([[E0, N0], [NaN, N0]], {}, flat(1))],
  ['좌표 빈 칸', () => R.build([[E0, N0], [null, N0]], {}, flat(1))],
  ['차로 폭 NaN', () => R.build(P2, { laneW: NaN }, flat(1))],
  ['반지름 글자', () => R.build(P2, { radius: 'x' }, flat(1))],
  ['땅 함수 아님', () => R.build(P2, {}, null)],
  ['매개변수 글자', () => R.build(P2, 'local', flat(1))],
];
for (const [nm, fn] of bad) {
  let o, thrown = false;
  try { o = fn(); } catch (e) { thrown = true; }
  chk(nm + ' → ok:false', !thrown && o && o.ok === false && typeof o.msg === 'string' && o.msg.length > 0, thrown ? '예외' : o && o.msg);
}
r = R.build([[E0, N0], [E0, N0], [E0 + 50, N0], [E0 + 50.001, N0], [E0 + 100, N0]], {}, flat(100));
chk('겹친 점은 하나로 (셈 됨)', r.ok && Math.abs(r.qty.len - 100) < 1e-9, r.msg);
r = R.build(P2, {}, () => { throw new Error('x'); });
chk('땅 함수가 예외 = 땅 없음으로 (ok:false · 예외 안 냄)', r.ok === false);

console.log('== 성능 (1 km · 2 m 간격)');
const PK = [[E0, N0], [E0 + 250, N0 + 40], [E0 + 480, N0 - 30], [E0 + 700, N0 + 60], [E0 + 1000, N0]];
const hill = (e, n) => 100 + 8 * Math.sin((e - E0) / 60) + 6 * Math.cos((n - N0) / 45) + 0.02 * (e - E0);
const times = [];
let rk;
for (let k = 0; k < 7; k++) { const t0 = process.hrtime.bigint(); rk = R.build(PK, prm('local'), hill); times.push(Number(process.hrtime.bigint() - t0) / 1e6); }
times.sort((a, b) => a - b);
const med = times[3];
console.log('   연장 %s m · 단면 %d · 세모 %d · build 가운데값 %s ms (가장 빠름 %s · 가장 느림 %s)', rk.qty.len.toFixed(1), rk.sections.length, rk.mesh.idx.length / 3,
  med.toFixed(1), times[0].toFixed(1), times[6].toFixed(1));
chk('1 km build < 300 ms', rk.ok && med < 300, med.toFixed(1) + ' ms');
let t0 = process.hrtime.bigint(), hits = 0;
for (let k = 0; k < 20000; k++) { const a = rk.axis[k % rk.axis.length]; if (Number.isFinite(R.heightAt(rk, a.e + ((k * 7) % 11) - 5, a.n + ((k * 13) % 17) - 8))) hits++; }
const th = Number(process.hrtime.bigint() - t0) / 1e6;
console.log('   heightAt 2만 번 %s ms (격자 만들기 포함 · 도로 안 %d)', th.toFixed(1), hits);
chk('heightAt 2만 번 < 200 ms', th < 200, th.toFixed(1) + ' ms');

console.log('\n%d 통과 · %d 실패', nPass, nFail);
process.exit(nFail ? 1 : 0);
