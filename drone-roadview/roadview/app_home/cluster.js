/* DH 에어로사이트 — 병렬 처리 (JACK 1126 «함께 처리» · 옆 PC 와 3D 매핑 점구름을 나눠 처리 · 공유 폴더 = 작업 게시판 · cluster.py)
 * JACK 1215: 왼쪽 메뉴 [병렬 처리] 하나로 정리 — 누르면 아래로 펼침 → 이 PC 역할 고르기
 *   메인 = 이 PC 의 매핑을 참여 PC 와 나눔 (설정 use) · 참여 = 이 PC 가 일감을 받음 (도우미 프로세스) · 둘 중 하나만 · 켜진 것을 다시 누르면 끔
 * 펼친 칸: 역할 둘 · 공유 폴더 · 참여 PC 목록 · 매핑 화면 «병렬 처리» 줄 (참여 PC 몇 대) = 메인 켜고 끄기
 */
(function () {
  'use strict';
  const $ = (id) => document.getElementById(id);
  const call = (...a) => window.RV.call(...a);
  const toast = (t) => window.RV.toast(t);
  const C = { cfg: null, me: { state: 'off' } };
  const shown = (id) => { const e = $(id); return !!(e && !e.closest('.hide')); };

  function meText(m) {
    if (!m || m.state === 'off') return '';
    if (m.state === 'busy') return '일감 ' + (m.job || '') + ' · ' + Math.round(m.pct || 0) + '% · 처리 ' + (m.done || 0);
    if (m.state === 'install') return m.msg || '엔진 준비';
    return '기다리는 중 · 처리 ' + (m.done || 0);
  }
  const isOpen = () => !$('cPanel').classList.contains('hide');
  // 설정 (톱니바퀴) 펼침 = 병렬 처리 · 연결 점검 두 단추 (JACK 1215)
  function setBox(on) {
    $('setBox').classList.toggle('hide', !on);
    const b = $('bSet'); b.classList.toggle('open', on); b.setAttribute('aria-expanded', on ? 'true' : 'false');
  }
  function setOpen(on) {
    if (on) setBox(true);
    $('cPanel').classList.toggle('hide', !on);
    const b = $('bHelper'); b.classList.toggle('open', on); b.setAttribute('aria-expanded', on ? 'true' : 'false');
    if (on) refresh();
  }
  // 왼쪽 단추 글 (칸이 좁음): 꺼짐 = 빈칸 · 메인 = «메인» · 참여 = «참여» / 일하는 중 «참여 45%» — 대수 · 처리 수는 펼친 칸에
  function paintHead() {
    const help = C.me.state !== 'off', main = !!(C.cfg && C.cfg.use && C.cfg.board);
    $('bHelper').classList.toggle('on', help || main);
    $('bSet').classList.toggle('on', help || main);
    $('cState').textContent = $('sState').textContent = help ? '참여' + (C.me.state === 'busy' ? ' ' + Math.round(C.me.pct || 0) + '%' : '') : main ? '메인' : '';
  }
  function paintMe(m) {
    C.me = m || { state: 'off' };
    $('cHelp').classList.toggle('on', C.me.state !== 'off');
    $('cMe').textContent = meText(C.me);
    paintHead();
  }
  function paint(c) {
    if (!c) return;
    C.cfg = c; paintMe(c.me);
    $('cBoard').value = c.board || '';
    $('cBoard').title = c.board || '';
    $('cUse').classList.toggle('on', !!(c.use && c.board));
    $('cUseSub').textContent = !c.board ? '공유 폴더 선택 필요' : (c.board_ok ? '' : (c.why || '공유 폴더 사용 불가'));
    const L = (c.helpers || []);
    const alive = L.filter((h) => h.alive);
    $('cCnt').textContent = '(' + alive.length + ')';
    const box = $('cList'); box.textContent = '';
    $('cEmpty').classList.toggle('hide', alive.length > 0 || !c.board_ok);
    paintHead();
    for (const h of L) {
      const d = document.createElement('div');
      d.className = 'share' + (h.alive ? '' : ' gone');
      d.innerHTML = '<div class="t"></div><div class="u"></div>';
      d.querySelector('.t').textContent = h.host || '?';
      d.querySelector('.u').textContent = (h.cores || '?') + '코어 · ' + (h.ram_gb || '?') + ' GB · ' + (h.alive ? meText(h) : '꺼짐');
      box.appendChild(d);
    }
    mapRow();
  }
  // 매핑 화면 «함께 처리» 줄: 켜짐 · 도우미 몇 대 (내 PC 와 같은 PC 도우미는 안 셈)
  function mapRow() {
    const b = $('mClu'), s = $('mCluSub'), c = C.cfg;
    if (!b || !c) return;
    const on = !!(c.use && c.board);
    b.classList.toggle('on', on); b.textContent = on ? '켜짐' : '꺼짐';
    s.textContent = !c.board ? '공유 폴더 없음 · 처음 화면 «병렬 처리»' : (on ? (c.board_ok ? '참여 PC ' + (c.workers || 0) + '대' + (c.workers ? '' : ' · 단독 처리') : '공유 폴더 사용 불가 · 단독 처리') : '');
    if (window.RVMap && window.RVMap._est) window.RVMap._est();      // 도우미 수가 바뀌면 예상 시간도
  }
  async function refresh() { paint(await call('cluster_get')); }
  async function tick() {
    if ((isOpen() && !$('setBox').classList.contains('hide')) || shown('mp')) await refresh();   // 설정을 접어 두면 게시판을 안 읽음
    else if (shown('pageHome')) paintMe(await call('helper_status'));
  }
  // 역할 = 둘 중 하나 (JACK 1215 «참여인지 메인인지 선택») · 켜진 것을 다시 누르면 꺼짐
  let roleBusy = false;                                                  // 전환 중 다시 누르기 막음 (느린 게시판에서 둘 다 켜지지 않게 · 1215 검토)
  async function setRole(role) {
    if (roleBusy) return;
    if (!(C.cfg && C.cfg.board)) { toast('공유 폴더 선택 필요'); setOpen(true); return; }
    roleBusy = true; ['cUse', 'cHelp'].forEach((id) => { $(id).disabled = true; });
    try {
      const help = C.me.state !== 'off', main = !!C.cfg.use;
      if (role === 'main') {
        if (!main && help) { const r0 = await call('helper_toggle', false); if (r0 && r0.ok === false) { toast(r0.msg || '참여 끄기 실패'); await refresh(); return; } }
        const c = await call('cluster_set', { use: !main });
        if (!c) { toast('설정 실패'); await refresh(); return; }
        paint(c);
        toast(main ? '병렬 처리 끔' : '메인 · 이 PC 의 3D 매핑을 참여 PC 와 분산 처리');
      } else {
        if (!help && main) await call('cluster_set', { use: false });
        const r = await call('helper_toggle', !help);
        await refresh();
        if (!r || r.ok === false) { toast((r && r.msg) || '참여 전환 실패'); return; }
        toast(help ? '병렬 처리 끔' : '참여 · 이 PC 가 다른 PC 의 작업 수신');
      }
    } finally { roleBusy = false; ['cUse', 'cHelp'].forEach((id) => { $(id).disabled = false; }); }
  }
  function init() {
    $('bSet').addEventListener('click', () => setBox($('setBox').classList.contains('hide')));
    $('bHelper').addEventListener('click', () => setOpen(!isOpen()));
    $('cPick').addEventListener('click', async () => { const c = await call('cluster_pick'); if (c) paint(c); });
    $('cUse').addEventListener('click', () => setRole('main'));
    $('cHelp').addEventListener('click', () => setRole('help'));
    const mb = $('mClu');
    if (mb) mb.addEventListener('click', async () => {                    // 매핑 화면 줄 = 메인 켜고 끄기 (참여 중이면 참여를 끔)
      if (!(C.cfg && C.cfg.board)) { toast('처음 화면 왼쪽 «병렬 처리» 에서 공유 폴더 선택'); return; }
      if (!C.cfg.use && C.me.state !== 'off') await call('helper_toggle', false);
      paint(await call('cluster_set', { use: !C.cfg.use }));
    });
    refresh();
    let busy = false;                                                    // 공유 폴더가 느리거나 끊겨도 앞 호출이 끝나기 전엔 다음을 안 부름 (1126 검토)
    setInterval(async () => { if (busy) return; busy = true; try { await tick(); } catch (e) { /* 다음에 다시 */ } finally { busy = false; } }, 4000);
  }
  // 매핑 시간 어림용: 점구름을 나눌 PC 수 (내 PC + 도우미 · 꺼져 있으면 1)
  const workers = () => (C.cfg && C.cfg.use && C.cfg.board_ok ? 1 + (C.cfg.workers || 0) : 1);
  window.RVCluster = { init, show: refresh, workers, open: setOpen };
})();
