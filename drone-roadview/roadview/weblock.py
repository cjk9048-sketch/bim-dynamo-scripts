"""웹 공유 비밀번호 잠금 (JACK 1214 «웹뷰를 볼 때 비밀번호를 쳐야 뜨게»).

NAS 웹 공유는 파일을 그대로 내주므로 서버가 비밀번호를 검사하지 못한다 → 올릴 때 data/ 파일을 비밀번호로 암호화하고,
볼 때 브라우저(viewer/lock.js)가 비밀번호로 풀어 쓴다. 비밀번호는 어디에도 보관하지 않는다 (잊으면 새 비밀번호로 다시 올림).

  열쇠   = PBKDF2-HMAC-SHA256(비밀번호, salt 16바이트, ITERS) → 32바이트
  파일   = nonce 12바이트 + AES-256-GCM(암호문 + tag 16바이트) · 함께 묶는 값(AAD) = 상대경로 «data/…»
  확인값 = seal(열쇠, CHECK) — 비밀번호가 맞는지 브라우저 · 프로그램이 이것으로 봄
3D 매핑 프로젝트(data/mapping.js)에만 쓴다.
"""
import base64
import hashlib
import json
import os
import re

ITERS = 600_000          # OWASP 권고 (PBKDF2-SHA256) · 브라우저에서 0.3 ~ 1초 (1214 검토: 20만 → 60만)
CHECK = b"DH.AeroSite.WebLock.v1"
OVERHEAD = 28


def _aes(key):
    from cryptography.hazmat.primitives.ciphers.aead import AESGCM
    return AESGCM(key)


def key_of(password, salt, iters=ITERS):
    return hashlib.pbkdf2_hmac("sha256", password.encode("utf-8"), salt, int(iters), 32)


def seal(key, data, path=None):
    """path = 그 파일의 상대경로 (data/…) — 암호에 함께 묶음 (AAD) → NAS 에서 암호문끼리 자리를 바꿔 놓아도 안 풀림."""
    nonce = os.urandom(12)
    return nonce + _aes(key).encrypt(nonce, data, path.encode("utf-8") if path else None)


def unseal(key, blob, path=None):
    return _aes(key).decrypt(blob[:12], blob[12:], path.encode("utf-8") if path else None)


def new_lock(password):
    """새 잠금 정보 {salt, iters, check} (글자 = base64) 와 열쇠."""
    salt = os.urandom(16)
    key = key_of(password, salt)
    return {"salt": base64.b64encode(salt).decode("ascii"), "iters": ITERS,
            "check": base64.b64encode(seal(key, CHECK)).decode("ascii")}, key


def open_lock(lock, password):
    """지난번 잠금 정보와 비밀번호가 맞으면 열쇠 · 아니면 None."""
    try:
        key = key_of(password, base64.b64decode(lock["salt"]), lock.get("iters", ITERS))
        return key if unseal(key, base64.b64decode(lock["check"])) == CHECK else None
    except Exception:                                    # noqa: BLE001 — 깨진 정보 · 다른 비밀번호
        return None


def is_locked_path(rel):
    """잠그는 파일 = data/ 아래 전부 (보기 프로그램 viewer/ · index.html 은 그대로)."""
    return rel.replace("\\", "/").startswith("data/")


_TAG = re.compile(r'<script\s+src="([^"]+)"([^>]*)>\s*</script>\s*', re.I)


def lock_index(html, lock, dept="", owner="", stamp=""):
    """index.html (bytes) → 잠금 판. <script src> 들을 걷어 내고 그 자리에 잠금 문(viewer/lock.js)을 둔다.
    lock.js 가 비밀번호를 받아 data/ 스크립트는 풀어서, viewer/ 스크립트는 그대로 차례로 읽는다."""
    t = html.decode("utf-8", "replace")
    scripts = []

    def take(m):
        src = m.group(1).split("?")[0]
        scripts.append({"src": src, "opt": "onerror" in m.group(2)})
        return "\x00" if len(scripts) == 1 else ""

    t2 = _TAG.sub(take, t)
    if not scripts:
        return html
    info = {"salt": lock["salt"], "iters": lock["iters"], "check": lock["check"],
            "dept": dept, "owner": owner, "v": stamp, "scripts": scripts}
    body = json.dumps(info, ensure_ascii=False).replace("<", "\\u003c")     # 부서 · 담당자 글에 < 가 있어도 스크립트가 안 깨지게
    gate = ("<script>window.DH_LOCK=" + body + ";</script>\n"
            '<script src="viewer/lock.js' + ("?v=" + stamp if stamp else "") + '"></script>\n')
    return t2.replace("\x00", gate, 1).encode("utf-8")
