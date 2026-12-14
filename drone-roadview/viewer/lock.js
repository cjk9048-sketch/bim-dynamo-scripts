/* 웹 공유 비밀번호 잠금 문 (JACK 1214) — 잠가서 올린 3D 공유본에서만 읽힘 (index.html 의 window.DH_LOCK).
   비밀번호 → 열쇠(PBKDF2-SHA256) → data/ 파일을 받아 AES-GCM 으로 풀어 보기 프로그램에 넘김.
   · fetch('data/…') 는 여기서 감싸 풀어 줌 · 그림은 window.dhSrc(url) 로 푼 주소를 받음
   · 스크립트는 DH_LOCK.scripts 차례대로: data/ = 풀어서 넣음 · 그 밖 = 그대로 읽음
   roadview/weblock.py 와 같은 꼴 (nonce 12 + 암호문 + tag 16). */
(function () {
  'use strict';
  var L = window.DH_LOCK;
  if (!L) return;
  var CHECK = 'DH.AeroSite.WebLock.v1', SKEY = 'dh.lock.' + L.salt, key = null, rawFetch = window.fetch.bind(window);
  var b64 = function (s) { var b = atob(s), a = new Uint8Array(b.length); for (var i = 0; i < b.length; i++) a[i] = b.charCodeAt(i); return a; };
  var hex = function (a) { return Array.prototype.map.call(a, function (x) { return ('0' + x.toString(16)).slice(-2); }).join(''); };
  var unhex = function (s) { var a = new Uint8Array(s.length / 2); for (var i = 0; i < a.length; i++) a[i] = parseInt(s.substr(i * 2, 2), 16); return a; };
  var base = new URL('data/', document.baseURI).href;
  var isData = function (u) { try { return new URL(u, document.baseURI).href.indexOf(base) === 0; } catch (e) { return false; } };
  var MIME = { jpg: 'image/jpeg', jpeg: 'image/jpeg', png: 'image/png', webp: 'image/webp', json: 'application/json', js: 'text/javascript' };
  var mime = function (u) { var m = /\.([a-z0-9]+)(?:[?#]|$)/i.exec(String(u)); return (m && MIME[m[1].toLowerCase()]) || 'application/octet-stream'; };

  // 주소 → 암호에 묶인 상대경로 «data/…» (올릴 때 weblock.seal 의 path 와 같은 글자 · ?v= 뺌)
  var relOf = function (u) { var h = new URL(u, document.baseURI); return 'data/' + decodeURIComponent(h.href.split(/[?#]/)[0].slice(base.length)).normalize('NFC'); };
  async function open(buf, rel) {
    var a = new Uint8Array(buf);
    return crypto.subtle.decrypt({ name: 'AES-GCM', iv: a.subarray(0, 12), additionalData: new TextEncoder().encode(rel) }, key, a.subarray(12));
  }
  async function importKey(raw) { return crypto.subtle.importKey('raw', raw, 'AES-GCM', false, ['decrypt']); }
  async function tryKey(raw) {
    var k = await importKey(raw), c = b64(L.check);
    try {
      var p = await crypto.subtle.decrypt({ name: 'AES-GCM', iv: c.subarray(0, 12) }, k, c.subarray(12));
      if (new TextDecoder().decode(p) !== CHECK) return false;
    } catch (e) { return false; }
    key = k;
    return true;
  }
  async function tryPass(pw) {
    var m = await crypto.subtle.importKey('raw', new TextEncoder().encode(pw), 'PBKDF2', false, ['deriveBits']);
    var raw = new Uint8Array(await crypto.subtle.deriveBits({ name: 'PBKDF2', hash: 'SHA-256', salt: b64(L.salt), iterations: L.iters }, m, 256));
    if (!(await tryKey(raw))) return false;
    try { sessionStorage.setItem(SKEY, hex(raw)); } catch (e) { /* 저장 막힘 → 다음에 다시 물음 */ }
    return true;
  }

  function install() {
    window.fetch = async function (u, o) {
      var url = typeof u === 'string' ? u : (u && u.url) || '';
      if (!isData(url) || (o && o.method && String(o.method).toUpperCase() !== 'GET')) return rawFetch(u, o);   // 있는지만 묻는 요청 (HEAD) = 그대로
      // 캐시 다시 확인 (no-cache): 비밀번호를 바꿔 다시 올린 뒤 브라우저에 남은 옛 암호문 · 잠그기 전 평문으로 풀다 실패하지 않게 (1214 검토)
      var r = await rawFetch(u, Object.assign({}, o || {}, { cache: 'no-cache' }));
      if (!r.ok) return r;
      var plain = await open(await r.arrayBuffer(), relOf(url));
      return new Response(plain, { status: 200, headers: { 'Content-Type': mime(url) } });
    };
    window.dhSrc = async function (url) {
      if (!isData(url)) return url;
      var r = await window.fetch(url);
      if (!r.ok) throw new Error(url + ' 못 읽음');
      return URL.createObjectURL(await r.blob());
    };
  }
  function addScript(make) {
    return new Promise(function (res, rej) {
      var s = document.createElement('script');
      make(s, res, rej);
      document.body.appendChild(s);
    });
  }
  async function loadAll() {
    var q = L.v ? '?v=' + L.v : '';
    for (var i = 0; i < L.scripts.length; i++) {
      var it = L.scripts[i];
      try {
        if (isData(it.src)) {
          var r = await window.fetch(it.src + q);
          if (!r.ok) { if (it.opt) continue; throw new Error(it.src + ' 못 읽음'); }
          var code = await r.text();
          await addScript(function (s, res) { s.textContent = code; setTimeout(res, 0); });
        } else {
          await addScript(function (s, res, rej) { s.onload = res; s.onerror = function () { it.opt ? res() : rej(new Error(it.src + ' 못 읽음')); }; s.src = it.src + q; });
        }
      } catch (e) {
        if (!it.opt) throw e;
      }
    }
  }

  // ---- 화면
  var box = document.createElement('div');
  box.id = 'dhLock';
  box.innerHTML = '<style>#dhLock{position:fixed;inset:0;z-index:99999;background:#0d1117;display:flex;align-items:center;justify-content:center;font:14px/1.5 "Malgun Gothic","Apple SD Gothic Neo",sans-serif;color:#c9d1d9}'
    + '#dhLock .c{width:min(340px,86vw);background:#161b22;border:1px solid #30363d;border-radius:12px;padding:24px}'
    + '#dhLock h1{margin:0 0 4px;font-size:17px;color:#e6edf3;font-weight:600}#dhLock .w{color:#8b949e;font-size:13px;min-height:20px;margin-bottom:14px}'
    + '#dhLock input{width:100%;box-sizing:border-box;height:42px;padding:0 12px;border-radius:8px;border:1px solid #30363d;background:#0d1117;color:#e6edf3;font-size:16px;outline:0}#dhLock input:focus{border-color:#2f81f7}'
    + '#dhLock button{width:100%;height:42px;margin-top:10px;border:0;border-radius:8px;background:#2f81f7;color:#fff;font-size:15px;font-weight:600;cursor:pointer}#dhLock button:disabled{opacity:.6;cursor:default}'
    + '#dhLock .e{color:#f85149;font-size:13px;min-height:20px;margin-top:8px}</style>'
    + '<form class="c" autocomplete="off"><h1>비밀번호</h1><div class="w"></div><input type="password" id="dhLockPw" aria-label="비밀번호" autocomplete="off"><button type="submit">열기</button><div class="e" role="alert"></div></form>';
  var who = [L.dept, L.owner].filter(Boolean).join(' · ');
  box.querySelector('.w').textContent = who ? '문의: ' + who : '';
  var form = box.querySelector('form'), inp = box.querySelector('input'), btn = box.querySelector('button'), err = box.querySelector('.e');

  async function go() {
    install();
    box.remove();
    try { await loadAll(); } catch (e) {
      document.body.appendChild(box); err.textContent = '자료 읽기 실패 · 새로 고침'; btn.disabled = true; inp.disabled = true;
    }
  }
  form.addEventListener('submit', async function (ev) {
    ev.preventDefault();
    if (!inp.value || btn.disabled) return;
    btn.disabled = true; err.textContent = ''; btn.textContent = '확인 중';
    var ok = false;
    try { ok = await tryPass(inp.value); } catch (e) { ok = false; }
    btn.textContent = '열기';
    if (ok) { go(); return; }
    btn.disabled = false; err.textContent = '비밀번호 불일치'; inp.select();
  });

  (async function start() {
    if (!(window.crypto && crypto.subtle)) {                       // http 주소 · 아주 옛 브라우저
      document.body.appendChild(box); err.textContent = '이 브라우저에서 열 수 없음 (https 주소 필요)'; btn.disabled = true; inp.disabled = true;
      return;
    }
    var saved = null;
    try { saved = sessionStorage.getItem(SKEY); } catch (e) { saved = null; }
    if (saved) { try { if (await tryKey(unhex(saved))) { go(); return; } } catch (e) { /* 아래로 */ } }
    document.body.appendChild(box);
    inp.focus();
  })();
  window.__dhLock = { locked: function () { return !key; } };
})();
