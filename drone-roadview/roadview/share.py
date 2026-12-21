"""드론 로드뷰 폴더를 시놀로지 NAS(File Station)에 올린다 — civil3d-grading Web3DShare.cs 와 같은 방식.

python -m roadview.share <폴더> [--name 이름] [--new] [--remove] [--test]
설정은 애드인과 같은 %APPDATA%\\DH.Grading\\share3d.json (비밀번호 = DPAPI). 비밀번호 · 세션 id 는 어디에도 찍지 않는다.
"""
import argparse
import base64
import ctypes
import json
import math
import os
import re
import secrets
import ssl
import sys
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid
from concurrent.futures import ThreadPoolExecutor, as_completed
from ctypes import wintypes

JUNK_EXT = (".tmp",)
JUNK_NAMES = {"만들기_기록.txt", "pano_index.json", "terrain.json"}
ENTROPY = b"DH.Grading.Web3DShare.v1"
THREADS = 4
RETRIES = 3
CTX = ssl.create_default_context()


def _appdata():
    return os.path.join(os.environ.get("APPDATA", os.path.expanduser("~")), "DH.Grading")


CFG_PATH = os.path.join(_appdata(), "share3d.json")
MANIFEST_PATH = os.path.join(_appdata(), "roadview_share.json")


# ---------- 오류 · 설정 ----------
class NasError(Exception):
    def __init__(self, msg, code=-1):
        super().__init__(msg)
        self.code = code


def _common(c):
    if c == 105:
        return "이 계정에 권한이 없습니다(File Station 허용 · 폴더 권한)"
    if c in (106, 107, 119):
        return "로그인이 끊겼습니다 — 다시 해 보세요"
    if c in (101, 102, 103, 104):
        return "NAS가 요청을 이해하지 못했습니다(DSM 판 확인)"
    return "NAS가 거절했습니다"


def why_auth(c):
    return {
        400: "계정 또는 비밀번호가 틀립니다",
        401: "계정이 꺼져 있습니다",
        402: "이 계정은 쓸 수 없습니다(권한)",
        403: "2단계 인증 계정입니다 — 3D 전용 계정(2단계 인증 없음)을 쓰세요",
        404: "2단계 인증 계정입니다 — 3D 전용 계정(2단계 인증 없음)을 쓰세요",
        406: "2단계 인증 계정입니다 — 3D 전용 계정(2단계 인증 없음)을 쓰세요",
        407: "NAS가 이 PC 주소를 막았습니다(로그인 여러 번 실패 — DSM 보안에서 풀기)",
        408: "비밀번호가 만료됐거나 바꿔야 합니다 — DSM에서 그 계정으로 한 번 들어가 바꾸세요",
        409: "비밀번호가 만료됐거나 바꿔야 합니다 — DSM에서 그 계정으로 한 번 들어가 바꾸세요",
        410: "비밀번호가 만료됐거나 바꿔야 합니다 — DSM에서 그 계정으로 한 번 들어가 바꾸세요",
    }.get(c) or _common(c)


def why_file(c):
    return {
        408: "파일 · 폴더가 없습니다",
        409: "그 폴더에 쓸 권한이 없습니다",
        410: "그 폴더에 쓸 권한이 없습니다",
        411: "그 폴더에 쓸 권한이 없습니다",
        414: "같은 이름이 있습니다",
        416: "NAS 저장 공간이 모자랍니다",
    }.get(c) or _common(c)


class _Blob(ctypes.Structure):
    _fields_ = [("cbData", wintypes.DWORD), ("pbData", ctypes.POINTER(ctypes.c_char))]


def unprotect(b64):
    if not b64:
        return ""
    raw = base64.b64decode(b64)
    crypt32 = ctypes.WinDLL("crypt32", use_last_error=True)
    kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
    crypt32.CryptUnprotectData.argtypes = [
        ctypes.POINTER(_Blob), ctypes.c_void_p, ctypes.POINTER(_Blob), ctypes.c_void_p,
        ctypes.c_void_p, wintypes.DWORD, ctypes.POINTER(_Blob)]
    crypt32.CryptUnprotectData.restype = wintypes.BOOL
    kernel32.LocalFree.argtypes = [ctypes.c_void_p]
    kernel32.LocalFree.restype = ctypes.c_void_p
    inb = _Blob(len(raw), ctypes.cast(ctypes.create_string_buffer(raw, len(raw)), ctypes.POINTER(ctypes.c_char)))
    ent = _Blob(len(ENTROPY), ctypes.cast(ctypes.create_string_buffer(ENTROPY, len(ENTROPY)), ctypes.POINTER(ctypes.c_char)))
    out = _Blob()
    if not crypt32.CryptUnprotectData(ctypes.byref(inb), None, ctypes.byref(ent), None, None, 0, ctypes.byref(out)):
        raise NasError("저장된 비밀번호를 풀지 못했습니다 — Civil 3D 공유 설정에서 다시 저장하세요")
    try:
        return ctypes.string_at(out.pbData, out.cbData).decode("utf-8")
    finally:
        kernel32.LocalFree(ctypes.cast(out.pbData, ctypes.c_void_p))


# ---------- 설치본 공유 계정 (JACK 1209 «배포본 받은 사람도 내 NAS 에 올라가게 · 공유용 게스트 계정 · 설치한 사람은 모르게»)
# 설치 폴더 dh.keys.json 의 «nas» = {Dsm, Web, Folder, User(가림), Pass(가림)} — 저장소에는 없음 (설치 파일에만).
# 가림 = 그냥 열어서는 안 보이게 섞은 것 (암호화가 아님 · 프로그램이 풀어 써야 하므로 작정하고 뜯으면 알아낼 수 있음 → 권한 좁은 공유 전용 계정만).
_OBF = b"DH.Roadview.SharedNas.v1"


def _stream(n):
    import hashlib
    out, i = b"", 0
    while len(out) < n:
        out += hashlib.sha256(_OBF + i.to_bytes(4, "little")).digest()
        i += 1
    return out[:n]


def obscure(text):
    raw = text.encode("utf-8")
    return "o1:" + base64.b64encode(bytes(a ^ b for a, b in zip(raw, _stream(len(raw))))).decode("ascii")


def reveal(val):
    raw = base64.b64decode(val[3:])
    return bytes(a ^ b for a, b in zip(raw, _stream(len(raw)))).decode("utf-8")


def _valid(c):
    return bool(c and c.get("Dsm") and c.get("Web") and c.get("User") and c.get("Pass") and str(c.get("Folder", "")).startswith("/"))


def password(cfg):
    p = cfg.get("Pass", "")
    return reveal(p) if p.startswith("o1:") else unprotect(p)


def account(cfg):
    u = cfg.get("User", "")
    return reveal(u) if u.startswith("o1:") else u


def protect(text):
    """비밀번호 → 이 윈도우 계정으로만 풀리는 꼴 (DPAPI · unprotect 와 짝 · Civil 3D 공유 설정과 같은 방식)."""
    raw = str(text).encode("utf-8")
    crypt32, kernel32 = ctypes.windll.crypt32, ctypes.windll.kernel32
    crypt32.CryptProtectData.argtypes = [
        ctypes.POINTER(_Blob), ctypes.c_wchar_p, ctypes.POINTER(_Blob), ctypes.c_void_p,
        ctypes.c_void_p, wintypes.DWORD, ctypes.POINTER(_Blob)]
    crypt32.CryptProtectData.restype = wintypes.BOOL
    kernel32.LocalFree.argtypes = [ctypes.c_void_p]
    kernel32.LocalFree.restype = ctypes.c_void_p
    inb = _Blob(len(raw), ctypes.cast(ctypes.create_string_buffer(raw, len(raw)), ctypes.POINTER(ctypes.c_char)))
    ent = _Blob(len(ENTROPY), ctypes.cast(ctypes.create_string_buffer(ENTROPY, len(ENTROPY)), ctypes.POINTER(ctypes.c_char)))
    out = _Blob()
    if not crypt32.CryptProtectData(ctypes.byref(inb), None, ctypes.byref(ent), None, None, 0, ctypes.byref(out)):
        raise NasError("비밀번호를 보관하지 못했습니다")
    try:
        return base64.b64encode(ctypes.string_at(out.pbData, out.cbData)).decode("ascii")
    finally:
        kernel32.LocalFree(ctypes.cast(out.pbData, ctypes.c_void_p))


# ---------- 에어로사이트 NAS 설정 (JACK 1215 «나중에 회사 NAS 로 전환 · 사용자가 설정할 수 있게») ----------
# %APPDATA%\DH.Roadview\nas.json = {Dsm, Web, Folder, User, Pass(DPAPI)} · 있으면 이것이 먼저 (그다음 Civil 3D 공유 설정 → 설치본 공유 계정)
def own_cfg_path():
    return os.path.join(os.environ.get("APPDATA") or os.path.expanduser("~"), "DH.Roadview", "nas.json")


def clean_nas(d, keep_pass=""):
    """화면에서 넣은 값 → 설정 dict (틀리면 NasError · 비밀번호 빈칸 = keep_pass 그대로)."""
    dsm = str((d or {}).get("Dsm") or "").strip().rstrip("/")
    web = str((d or {}).get("Web") or "").strip().rstrip("/")
    folder = "/" + str((d or {}).get("Folder") or "").strip().strip("/")
    user = str((d or {}).get("User") or "").strip()
    pw = str((d or {}).get("Pass") or "")
    def host_ok(u):
        try:
            q = urllib.parse.urlsplit(u)
            return q.scheme == "https" and bool(q.hostname) and not any(ch.isspace() for ch in u)
        except ValueError:
            return False
    if not host_ok(dsm):
        raise NasError("NAS 주소 = https://이름:포트 꼴 (빈칸 없이 · 예: https://이름:5001)")
    if not host_ok(web):
        raise NasError("웹 주소 = https://이름/경로 꼴 (빈칸 없이)")
    if folder == "/" or any(c in folder for c in '\\:*?"<>|'):
        raise NasError("올릴 폴더 = /공유폴더/하위폴더 꼴")
    if not user:
        raise NasError("계정 빈칸")
    if not pw and not keep_pass:
        raise NasError("비밀번호 빈칸")
    return {"Dsm": dsm, "Web": web, "Folder": folder, "User": user, "Pass": protect(pw) if pw else keep_pass}


def save_own_config(c):
    p = own_cfg_path()
    os.makedirs(os.path.dirname(p), exist_ok=True)
    tmp = p + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump({k: c[k] for k in ("Dsm", "Web", "Folder", "User", "Pass")}, f, ensure_ascii=False, indent=1)
    os.replace(tmp, p)


def drop_own_config():
    try:
        os.remove(own_cfg_path())
    except OSError:
        pass


def test_config(c):
    """로그인 → 올릴 폴더에 작은 파일 올리고 지움 → 웹 주소로 읽힘 확인은 안 함 (웹 서버 설정은 NAS 쪽 일). 실패 = NasError."""
    s = Session(c)
    try:
        name = "_aerosite_test_%s.txt" % secrets.token_hex(4)
        s.upload(c["Folder"].rstrip("/"), name, b"DH AeroSite NAS test")
        try:
            s.delete(c["Folder"].rstrip("/") + "/" + name)
        except NasError as ex:                           # 올리기는 됐는데 지우기 권한이 없음 = 공유 지우기 · 최신화가 안 됨
            raise NasError("올리기는 되지만 지우기 실패 (지우기 권한 확인 · 시험 파일 %s 가 남음) — %s" % (name, ex))
    finally:
        s.logout()


def load_config():
    """에어로사이트 NAS 설정 (%APPDATA%\\DH.Roadview\\nas.json) → Civil 3D 공유 설정 (%APPDATA%\\DH.Grading\\share3d.json) → 설치본 공유 계정. cfg['_src'] = 어느 것인지."""
    try:
        with open(own_cfg_path(), "r", encoding="utf-8-sig") as f:
            c = json.load(f)
        if isinstance(c, dict) and _valid(c):
            unprotect(c["Pass"])                         # 다른 PC 에서 옮겨 온 파일 = 못 풂 → 이 설정은 건너뜀
            c["_src"] = "에어로사이트 설정"
            return c
    except Exception:                                    # noqa: BLE001 — 깨진 파일 · 못 푸는 비밀번호 = 다음 설정으로
        pass
    try:
        with open(CFG_PATH, "r", encoding="utf-8-sig") as f:
            c = json.load(f)
        if isinstance(c, dict) and _valid(c):
            c["_src"] = "내 설정"
            return c
    except (OSError, ValueError):
        pass
    try:
        from .keys import install_nas
        c = install_nas()
        if _valid(c):
            c["_src"] = "설치본 공유 계정"
            return c
    except Exception:
        pass
    return None


# ---------- DSM ----------
def _http(url, data=None, headers=None, timeout=900):
    req = urllib.request.Request(url, data=data, headers=headers or {})
    try:
        with urllib.request.urlopen(req, timeout=timeout, context=CTX) as r:
            return r.status, r.read(), r.headers
    except urllib.error.HTTPError as e:
        return e.code, e.read(), e.headers


def _call(res, what, auth=False):
    status, body, _ = res
    if status < 200 or status >= 300:
        raise NasError(f"{what} — NAS 응답 {status}")
    try:
        root = json.loads(body.decode("utf-8"))
    except ValueError:
        raise NasError(f"{what} — NAS가 알 수 없는 답을 했습니다(DSM 주소 확인)")
    if root.get("success"):
        return root.get("data") or {}
    code = (root.get("error") or {}).get("code", -1)
    raise NasError(f"{what} — {why_auth(code) if auth else why_file(code)}(코드 {code})", code)


class Session:
    def __init__(self, cfg):
        self.cfg = cfg
        dsm = cfg["Dsm"]
        if not dsm.lower().startswith("https://"):
            raise NasError("DSM 주소가 https가 아닙니다 — 웹 공유 설정에서 고치세요")
        self.base = dsm.rstrip("/")
        self.auth_path = self.up_path = self.del_path = "entry.cgi"
        self.up_ver = self.del_ver = 2
        self.sid = ""
        self._lock = threading.Lock()
        try:
            q = _call(_http(f"{self.base}/webapi/query.cgi?api=SYNO.API.Info&version=1&method=query"
                            "&query=SYNO.API.Auth,SYNO.FileStation.Upload,SYNO.FileStation.Delete"), "NAS 연결")
        except (urllib.error.URLError, OSError) as ex:
            raise NasError(f"NAS에 연결하지 못했습니다(DSM 주소 · 인터넷 확인) — {ex}")
        if "SYNO.API.Auth" in q:
            self.auth_path = q["SYNO.API.Auth"].get("path", self.auth_path)
        if "SYNO.FileStation.Upload" in q:
            self.up_path = q["SYNO.FileStation.Upload"].get("path", self.up_path)
            self.up_ver = min(2, q["SYNO.FileStation.Upload"].get("maxVersion", 2))
        if "SYNO.FileStation.Delete" in q:
            self.del_path = q["SYNO.FileStation.Delete"].get("path", self.del_path)
            self.del_ver = min(2, q["SYNO.FileStation.Delete"].get("maxVersion", 2))
        self.login()

    def login(self):
        form = urllib.parse.urlencode({
            "api": "SYNO.API.Auth", "version": "6", "method": "login", "session": "FileStation", "format": "sid",
            "account": account(self.cfg), "passwd": password(self.cfg)}).encode()
        data = _call(_http(f"{self.base}/webapi/{self.auth_path}", form,
                           {"Content-Type": "application/x-www-form-urlencoded"}), "NAS 로그인", auth=True)
        self.sid = data.get("sid", "")

    def relogin(self, old_sid):
        with self._lock:
            if self.sid == old_sid:
                self.login()

    def logout(self):
        try:
            _http(f"{self.base}/webapi/{self.auth_path}?api=SYNO.API.Auth&version=6&method=logout"
                  f"&session=FileStation&_sid={self.sid}", timeout=30)
        except Exception:
            pass

    def upload(self, folder, name, data):
        b = "----dh3d" + uuid.uuid4().hex
        parts = []
        for k, v in (("path", folder), ("create_parents", "true"), ("overwrite", "true")):
            parts.append(f'--{b}\r\nContent-Disposition: form-data; name="{k}"\r\n\r\n{v}\r\n'.encode("utf-8"))
        parts.append(f'--{b}\r\nContent-Disposition: form-data; name="file"; filename="{name}"\r\n'
                     "Content-Type: application/octet-stream\r\n\r\n".encode("utf-8"))
        parts.append(data)
        parts.append(f"\r\n--{b}--\r\n".encode())
        body = b"".join(parts)
        for attempt in range(RETRIES):
            sid = self.sid
            try:
                _call(_http(f"{self.base}/webapi/{self.up_path}?api=SYNO.FileStation.Upload&version={self.up_ver}"
                            f"&method=upload&_sid={sid}", body,
                            {"Content-Type": "multipart/form-data; boundary=" + b}), "올리기")
                return
            except NasError as e:
                if e.code in (106, 107, 119):
                    self.relogin(sid)
                elif e.code in (105, 408, 409, 410, 411, 416) or attempt == RETRIES - 1:
                    raise
            except (urllib.error.URLError, OSError, TimeoutError):
                if attempt == RETRIES - 1:
                    raise
            time.sleep(2 * (attempt + 1))

    def delete(self, remote):
        self.delete_many([remote])

    def delete_many(self, remotes):
        path = urllib.parse.quote(json.dumps(list(remotes), ensure_ascii=False), safe="")
        _call(_http(f"{self.base}/webapi/{self.del_path}?api=SYNO.FileStation.Delete&version={self.del_ver}"
                    f"&method=delete&path={path}&_sid={self.sid}"), "지우기")

    # ---- 읽기 (촬영 이력 등록부 · 1214) — 위 메서드와 따로 · List · Download 경로는 처음 쓸 때 물어 봄
    def _api(self, name):
        apis = self.__dict__.setdefault("_apis", {})
        if name not in apis:
            path, ver = "entry.cgi", 2
            try:
                q = _call(_http(f"{self.base}/webapi/query.cgi?api=SYNO.API.Info&version=1&method=query&query={name}",
                                timeout=60), "NAS 연결")
                if name in q:
                    path = q[name].get("path", path)
                    ver = min(2, q[name].get("maxVersion", 2))
            except (NasError, urllib.error.URLError, OSError):
                pass
            apis[name] = (path, ver)
        return apis[name]

    def list_folder(self, folder):
        """폴더 안 파일 [(이름, 경로)] (하위 폴더 뺌) · 폴더 없음 = NasError 408."""
        path, ver = self._api("SYNO.FileStation.List")
        out, off = [], 0
        while True:
            q = urllib.parse.urlencode({"api": "SYNO.FileStation.List", "version": ver, "method": "list",
                                        "folder_path": folder, "offset": off, "limit": 500, "_sid": self.sid})
            d = _call(_http(f"{self.base}/webapi/{path}?{q}", timeout=60), "목록 읽기")
            files = d.get("files") or []
            out += [(f.get("name", ""), f.get("path", "")) for f in files if not f.get("isdir")]
            off += len(files)
            if not files or off >= int(d.get("total") or 0):
                return out

    def download(self, remote):
        """파일 하나 → bytes · 없으면 NasError 408."""
        path, ver = self._api("SYNO.FileStation.Download")
        q = urllib.parse.urlencode({"api": "SYNO.FileStation.Download", "version": ver, "method": "download",
                                    "path": remote, "mode": "download", "_sid": self.sid})
        status, body, headers = _http(f"{self.base}/webapi/{path}?{q}", timeout=60)
        if status < 200 or status >= 300:
            raise NasError(f"받기 — NAS 응답 {status}")
        if headers is not None and "json" in (headers.get_content_type() or ""):
            try:
                root = json.loads(body.decode("utf-8"))
            except ValueError:
                root = None
            if isinstance(root, dict) and root.get("success") is False:     # NAS 오류 답 (등록 파일에는 success 칸이 없음)
                code = (root.get("error") or {}).get("code", -1)
                raise NasError(f"받기 — {why_file(code)}(코드 {code})", code)
        return body


def check_web(url):
    try:
        req = urllib.request.Request(url, headers={"Range": "bytes=0-1023"})
        with urllib.request.urlopen(req, timeout=30, context=CTX) as r:
            ct = r.headers.get_content_type()
            if "html" not in ct:
                return f"웹 주소가 웹페이지가 아니라 «{ct}»로 내보냅니다(내려받기로 열림)"
            return None
    except urllib.error.HTTPError as e:
        if e.code == 404:
            return "웹 주소에서 파일이 안 보입니다(404) — Web Station이 그 폴더를 웹으로 내놓는지 · 웹 주소가 맞는지 확인"
        return f"웹 주소가 {e.code}로 답합니다"
    except Exception as ex:
        return f"웹 주소에 연결하지 못했습니다 — {ex}"


# ---------- 폴더 · 목록 ----------
def scan(folder):
    """[(원격 상대경로, 로컬 경로, 크기, mtime_ns)] — 쓰레기 파일 제외, 로드뷰.html 만 있으면 index.html 로."""
    out = {}
    # 3D 매핑 결과 폴더 (data/mapping.js): 보기에 쓰는 것만 — index.html · viewer/ · data/ (work = 중간 자료 수 GB · 결과물 = 원본 tif · las 는 뺌 · 1126)
    mapping = os.path.exists(os.path.join(folder, "data", "mapping.js"))
    for root, dirs, names in os.walk(folder):
        if mapping and os.path.normcase(os.path.abspath(root)) == os.path.normcase(os.path.abspath(folder)):
            dirs[:] = [d for d in dirs if d in ("viewer", "data")]
        dirs[:] = [d for d in dirs if d not in ("_gcp_backup", "_원본보관")]      # GCP 보정 되돌리기용 사본 = 웹에 안 올림 (1215)
        for n in names:
            if n in JUNK_NAMES or n.lower().endswith(JUNK_EXT):
                continue
            if mapping and (root == folder or os.path.abspath(root) == os.path.abspath(folder)) and n != "index.html":
                continue
            if mapping and n.lower().endswith((".tif", ".tfw", ".prj")):     # data/지면.tif 등 (보기 화면이 안 씀)
                continue
            p = os.path.join(root, n)
            rel = os.path.relpath(p, folder).replace(os.sep, "/")
            st = os.stat(p)
            out[rel] = (p, st.st_size, st.st_mtime_ns)
    if "index.html" not in out and "로드뷰.html" in out:
        out["index.html"] = out["로드뷰.html"]
    return [(rel, p, sz, mt) for rel, (p, sz, mt) in sorted(out.items())]


def load_manifest():
    try:
        with open(MANIFEST_PATH, "r", encoding="utf-8") as f:
            return json.load(f)
    except (OSError, ValueError):
        return {}


def save_manifest(m):
    os.makedirs(os.path.dirname(MANIFEST_PATH), exist_ok=True)
    tmp = MANIFEST_PATH + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(m, f, ensure_ascii=False, indent=1)
    os.replace(tmp, MANIFEST_PATH)


def gb(n):
    return f"{n / 1073741824:.1f} GB" if n >= 1073741824 else f"{n / 1048576:.0f} MB"


def bust(html, stamp):
    """index.html 안 data/ · viewer/ 의 js · css 주소에 ?v=stamp (예전 ?v= 는 바꿈) → 브라우저가 새 파일을 받음."""
    import re
    t = html.decode("utf-8", "replace")
    t = re.sub(r'((?:src|href)=")((?:data|viewer)/[^"?#]+\.(?:js|css))(?:\?v=[^"#]*)?"', lambda m_: m_.group(1) + m_.group(2) + "?v=" + stamp + '"', t)
    return t.encode("utf-8")


def web_url(cfg, name):
    return cfg["Web"].rstrip("/") + "/" + urllib.parse.quote(name) + "/index.html"


# ---------- 촬영 이력 등록부 (JACK 1214) ----------
# 웹 공유를 한 번이라도 올린 3D 매핑 프로젝트 = NAS «올릴 곳/_sites/<rv 이름>.json» 한 파일 (다시 올리면 덮어씀 · 공유 지우면 같이 지움).
# 내용 = {v, name, lat, lon, url, date, updated, photos, area_m2, kind, dept, owner, locked} — PC 이름 · 사용자 이름 · 로컬 경로 · 비밀번호는 넣지 않음.
# 360 로드뷰 프로젝트는 등록 안 함 (용량). 등록 실패는 웹 공유 실패가 아님 (알림 한 줄).
SITES_DIR = "_sites"
SITES_CACHE = os.path.join(os.environ.get("APPDATA", os.path.expanduser("~")), "DH.Roadview", "sites_cache.json")


def _sites_root(cfg):
    return cfg["Folder"].rstrip("/") + "/" + SITES_DIR


# 등록부는 «올릴 곳» 아래라 웹으로도 열린다 (1214 검토: 공유 링크만 가진 사람이 _sites/<rv 이름>.json 으로 잠근 현장의 이름 · 위치를 봄)
# → 내용은 암호화하고 (AES-GCM), 파일 이름도 rv 이름에서 짐작 못 하게 (HMAC). 열쇠 = 프로그램끼리만 아는 값 (설치본 공유 계정 값에서 만듦 ·
#   저장소에는 없음) → 어느 PC 의 프로그램이든 읽지만, 웹에서 파일을 받아도 못 읽는다. 프로그램을 뜯으면 알아낼 수 있는 수준 (가림) 임은 같다.
def _sites_key(cfg):
    import hashlib
    secret = ""
    try:
        from .keys import install_nas
        p = install_nas().get("Pass", "")
        secret = reveal(p) if p.startswith("o1:") else ""
    except Exception:                                    # noqa: BLE001
        secret = ""
    if not secret:                                       # 설치 키 없음 (개발 실행 · 내 설정만) → 그 설정 값으로 (같은 설정끼리만 서로 읽음)
        try:
            secret = password(cfg)
        except Exception:                                # noqa: BLE001
            secret = str(cfg.get("Pass", ""))
    return hashlib.sha256(b"DH.AeroSite.Sites.v1\0" + secret.encode("utf-8")).digest()


def _sites_key_old(cfg):
    """1.0.41 까지 부지정지 애드인을 깐 PC 가 쓰던 열쇠 (그 설정의 비밀번호) — 그때 올린 등록을 읽고 지울 때만."""
    import hashlib
    try:
        secret = password(cfg)
    except Exception:                                    # noqa: BLE001
        secret = str(cfg.get("Pass", ""))
    return hashlib.sha256(b"DH.AeroSite.Sites.v1\0" + secret.encode("utf-8")).digest()


def _shared_cfg(cfg):
    """내 설정으로 올리는 PC → 설치본 공유 설정 (같은 NAS · 다른 폴더일 때만) · 아니면 None.
    JACK 1216: 이 PC 는 내 설정 폴더 · 노트북은 설치본 공유 폴더 → 서로의 촬영 이력이 안 보였음 → 등록은 공유 폴더에도 함께, 목록은 둘을 합쳐 봄."""
    try:
        from .keys import install_nas
        c = install_nas()
    except Exception:                                    # noqa: BLE001
        return None
    n = lambda v: str(v or "").rstrip("/").lower()       # noqa: E731
    if not _valid(c) or n(c.get("Dsm")) != n(cfg.get("Dsm")) or n(c.get("Folder")) == n(cfg.get("Folder")):
        return None
    return c


def _site_file(cfg, rn, key=None):
    import hashlib
    import hmac
    return "s_" + hmac.new(key or _sites_key(cfg), rn.encode("utf-8"), hashlib.sha256).hexdigest()[:32] + ".bin"


def _site_seal(cfg, entry):
    from . import weblock
    return weblock.seal(_sites_key(cfg), json.dumps(entry, ensure_ascii=False).encode("utf-8"))


def _site_open(cfg, blob):
    from . import weblock
    try:
        return json.loads(weblock.unseal(_sites_key(cfg), blob).decode("utf-8"))
    except Exception:                                    # noqa: BLE001 — 옛 열쇠로 올린 것
        return json.loads(weblock.unseal(_sites_key_old(cfg), blob).decode("utf-8"))


def _site_rn(d):
    """등록 내용의 주소 → rv 이름 (…/<rv 이름>/index.html?v=…) · 아니면 ''."""
    q = str(d.get("url") or "").split("?")[0].split("/")
    return q[-2] if len(q) > 4 and _safe_name(q[-2]) else ""


def _read_mapping(folder):
    """data/mapping.js (window.RV_MAPPING = {...}) → dict · 3D 매핑 프로젝트가 아니면 None."""
    p = os.path.join(folder, "data", "mapping.js")
    if not os.path.isfile(p):
        return None
    try:
        with open(p, "r", encoding="utf-8") as f:
            M = json.loads(f.read().split("=", 1)[1].strip().rstrip(";"))
    except (OSError, ValueError, IndexError):
        return {}
    return M if isinstance(M, dict) else {}


def _shot_date(folder, M):
    """촬영일 = 사진 한 장의 EXIF 찍은 날 (YYYY-MM-DD) · 사진 폴더가 이 PC 에 없으면 None."""
    me = os.path.normcase(os.path.abspath(folder))
    for d in (M.get("photos_dir"), _photo_dir(folder)):
        if not d or not os.path.isdir(d) or os.path.normcase(os.path.abspath(d)) == me:
            continue
        try:
            names = sorted(n for n in os.listdir(d) if n.lower().endswith((".jpg", ".jpeg")))
        except OSError:
            continue
        for n in names[:3]:
            try:
                from PIL import Image
                with Image.open(os.path.join(d, n)) as im:
                    ex = im.getexif()
                    t = ex.get_ifd(0x8769).get(0x9003) or ex.get(0x0132)
                s = str(t or "")[:10].replace(":", "-")
                time.strptime(s, "%Y-%m-%d")
                return s
            except Exception:                        # noqa: BLE001 — 사진 하나 못 읽음 = 다음 사진
                continue
    return None


def site_entry(folder, url, dept="", owner="", locked=False):
    """등록 내용 dict · 3D 매핑 프로젝트가 아니면 None · 위치(원점 · 좌표계)를 못 구하면 ValueError.
    dept · owner = 웹 공유 때 적은 부서 · 담당자 · locked = 비밀번호 잠금 여부 (비밀번호 자체는 어디에도 안 넣음)."""
    M = _read_mapping(folder)
    if M is None:
        return None
    o = M.get("origin")
    try:
        E, N = (float(o["E"]), float(o["N"])) if isinstance(o, dict) else (float(o[0]), float(o[1]))
        from .geo import Geo
        lat, lon = Geo(M.get("crs") or "EPSG:5186").en_to_ll(E, N)
    except Exception as ex:                          # noqa: BLE001
        raise ValueError("mapping.js 원점 · 좌표계 없음 (%s)" % type(ex).__name__)
    if not (math.isfinite(lat) and math.isfinite(lon) and -90 <= lat <= 90 and -180 <= lon <= 180):
        raise ValueError("원점이 지도 밖")
    area = None
    try:                                             # bbox = 매핑 범위 네모 (도면 좌표 m) → 넓이 어림
        bb = [float(v) for v in M["bbox"][:4]]
        area = round(abs((bb[2] - bb[0]) * (bb[3] - bb[1]))) or None
    except Exception:                                # noqa: BLE001
        pass
    try:
        photos = int(M.get("photos") or 0) or None
    except (TypeError, ValueError):
        photos = None
    rng = _site_range(M, bb if area else None)
    return {"v": 1, "name": str(M.get("title") or os.path.basename(os.path.abspath(folder)))[:80],
            "lat": round(lat, 6), "lon": round(lon, 6), "url": url, "date": _shot_date(folder, M),
            "updated": time.strftime("%Y-%m-%d %H:%M:%S"), "photos": photos, "area_m2": area, "kind": "3d",
            "dept": str(dept or "").strip()[:40], "owner": str(owner or "").strip()[:40], "locked": bool(locked),
            "range": rng}


RANGE_MAX = 120                                      # 촬영 범위 꼭짓점 한도 (넘으면 솎음)


def _site_range(M, bb):
    """촬영 범위 = [[위도, 경도], …] (JACK 1215 «점을 누르면 촬영 범위 노란 점선») · 잘라내기 경계가 있으면 그것 · 없으면 매핑 범위 네모 · 못 구하면 None."""
    poly = None
    try:
        c = [[float(p[0]), float(p[1])] for p in (M.get("crop") or [])]
        if len(c) >= 3:
            poly = c[::max(1, -(-len(c) // RANGE_MAX))]
    except Exception:                                # noqa: BLE001 — 깨진 crop (사전 꼴 등) = 네모로
        poly = None
    if poly is None and bb:
        poly = [[bb[0], bb[1]], [bb[2], bb[1]], [bb[2], bb[3]], [bb[0], bb[3]]]
    if not poly:
        return None
    try:
        from .geo import Geo
        g = Geo(M.get("crs") or "EPSG:5186")
        out = [[round(v, 6) for v in g.en_to_ll(e, n)] for e, n in poly]
    except Exception:                                # noqa: BLE001
        return None
    return out if all(math.isfinite(a) and math.isfinite(b) and -90 <= a <= 90 and -180 <= b <= 180 for a, b in out) else None


def _clean_range(v):
    """받은 촬영 범위 → [[위도, 경도], …] (3점 이상 · 한도 안) 또는 None (옛 등록 = 칸 없음)."""
    if not isinstance(v, list) or not 3 <= len(v) <= RANGE_MAX + 1:
        return None
    out = []
    for p in v:
        if not (isinstance(p, (list, tuple)) and len(p) == 2 and all(isinstance(x, (int, float)) and not isinstance(x, bool) and math.isfinite(x) for x in p)
                and -90 <= p[0] <= 90 and -180 <= p[1] <= 180):
            return None
        out.append([float(p[0]), float(p[1])])
    return out


def register_site(cfg, folder, rn, url, dept="", owner="", locked=False):
    """웹 공유 끝 → 등록부에 올림 (3D 매핑만). 실패해도 웹 공유는 성공 — 알림 한 줄. → 등록했는지."""
    try:
        e = site_entry(folder, url, dept, owner, locked)
    except ValueError as ex:
        print("⚠ 촬영 이력 등록 건너뜀 · 위치 모름 (%s)" % ex, flush=True)
        return False
    if e is None:                                    # 360 로드뷰 = 등록 안 함
        return False
    try:
        s = Session(cfg)
        try:
            s.upload(_sites_root(cfg), _site_file(cfg, rn), _site_seal(cfg, e))
            _drop_old_site(s, cfg, rn)
        finally:
            s.logout()
    except Exception as ex:                          # noqa: BLE001
        print("⚠ 촬영 이력 등록 실패 (웹 공유는 됨) · %s" % ex, flush=True)
        return False
    sh = _shared_cfg(cfg)
    if sh:                                           # 다른 PC 에서도 보이게 (같은 열쇠 · 같은 파일 이름)
        try:
            s = Session(sh)
            try:
                s.upload(_sites_root(sh), _site_file(cfg, rn), _site_seal(cfg, e))
            finally:
                s.logout()
        except Exception as ex:                      # noqa: BLE001
            print("⚠ 촬영 이력 · 다른 PC 쪽 등록 실패 (촬영 이력을 열면 다시 함) · %s" % ex, flush=True)
    print("촬영 이력 등록 · " + e["name"], flush=True)
    return True


def _drop_old_site(s, cfg, rn):
    """옛 열쇠 이름의 등록 파일 지움 (없으면 그만)."""
    old = _site_file(cfg, rn, _sites_key_old(cfg))
    if old != _site_file(cfg, rn):
        try:
            s.delete(_sites_root(cfg) + "/" + old)
        except Exception:                            # noqa: BLE001
            pass


def unregister_site(s, cfg, rn):
    """공유 지우기 때 등록 파일도 지움 (없어도 됨 · 실패 = 알림 한 줄)."""
    _drop_old_site(s, cfg, rn)
    try:
        s.delete(_sites_root(cfg) + "/" + _site_file(cfg, rn))
    except NasError as e:
        if e.code != 408:
            print("⚠ 촬영 이력 등록 지우기 실패 · %s" % e)
    except Exception as ex:                          # noqa: BLE001
        print("⚠ 촬영 이력 등록 지우기 실패 · %s" % ex)
    sh = _shared_cfg(cfg)
    if not sh:
        return
    try:
        s2 = Session(sh)
        try:
            s2.delete(_sites_root(sh) + "/" + _site_file(cfg, rn))
        finally:
            s2.logout()
    except Exception as ex:                          # noqa: BLE001
        if getattr(ex, "code", None) != 408:
            print("⚠ 촬영 이력 · 다른 PC 쪽 지우기 실패 · %s" % ex)


def _clean_site(d, rn):
    """받은 등록 하나 → 화면에 넘길 dict · 깨졌거나 칸이 모자라면 None."""
    if not isinstance(d, dict):
        return None
    try:
        lat, lon = float(d["lat"]), float(d["lon"])
    except (KeyError, TypeError, ValueError):
        return None
    url = str(d.get("url") or "")
    if not (-90 <= lat <= 90 and -180 <= lon <= 180) or not url.startswith("https://"):
        return None

    def num(v):
        return v if isinstance(v, (int, float)) and not isinstance(v, bool) and math.isfinite(v) else None
    return {"id": rn, "name": str(d.get("name") or rn)[:80], "lat": lat, "lon": lon, "url": url,
            "date": str(d.get("date"))[:10] if d.get("date") else None,
            "updated": str(d.get("updated"))[:19] if d.get("updated") else None,
            "photos": num(d.get("photos")), "area_m2": num(d.get("area_m2")), "kind": "3d",
            "dept": str(d.get("dept") or "")[:40], "owner": str(d.get("owner") or "")[:40], "locked": d.get("locked") is True,
            "range": _clean_range(d.get("range"))}


def _save_sites_cache(items):
    try:
        os.makedirs(os.path.dirname(SITES_CACHE), exist_ok=True)
        tmp = SITES_CACHE + ".tmp"
        with open(tmp, "w", encoding="utf-8") as f:
            json.dump({"saved": time.strftime("%Y-%m-%d %H:%M"), "items": items}, f, ensure_ascii=False)
        os.replace(tmp, SITES_CACHE)
    except OSError:
        pass


def load_sites_cache():
    """마지막으로 받은 목록 → (items, 받은 시각) · 없으면 ([], None)."""
    try:
        with open(SITES_CACHE, "r", encoding="utf-8") as f:
            d = json.load(f)
        items = [_clean_site(x, str(x.get("id") or "")) for x in d.get("items", []) if isinstance(x, dict)]
        return [x for x in items if x], d.get("saved")
    except (OSError, ValueError, AttributeError):
        return [], None


def _read_sites(cfg):
    """등록부 폴더 하나 → {파일 이름: (등록 원본 dict, 다듬은 dict 또는 None)} · 폴더 없음 = {}."""
    root = _sites_root(cfg)
    s = Session(cfg)
    try:
        try:
            files = s.list_folder(root)
        except NasError as e:
            if e.code != 408:
                raise
            files = []
        want = [n for n, _ in files if re.fullmatch(r"s_[0-9a-f]{32}\.bin", n)]

        def get(n):
            try:
                blob = s.download(root + "/" + n)
                if len(blob) > 65536:
                    return n, None, None
                d = _site_open(cfg, blob)
                return n, d, _clean_site(d, n[:-4])
            except Exception:                        # noqa: BLE001 — 파일 하나 깨짐 = 그것만 뺌
                return n, None, None
        with ThreadPoolExecutor(THREADS) as ex:
            return {n: (b, x) for n, b, x in ex.map(get, want)}
    finally:
        s.logout()


def list_sites(cfg):
    """등록부 읽기 → [등록] (이름 차례) · _sites 폴더 없음 = [] · 깨진 파일은 건너뜀 · 받은 목록은 sites_cache.json 에 보관.
    내 설정으로 올리는 PC = 설치본 공유 등록부도 합침 · 거기 없는 (더 새) 내 등록은 채워 넣음 → 다른 PC 에서도 보임 (1216)."""
    both = {}                                        # rv 이름 → 다듬은 등록 (같은 현장이 여럿이면 최신 것)

    def put(m):
        for n, (d, x) in m.items():
            if x:
                k = _site_rn(d) or n
                if k not in both or (both[k]["updated"] or "") < (x["updated"] or ""):
                    both[k] = x
    own = _read_sites(cfg)
    put(own)
    sh = _shared_cfg(cfg)
    if sh:
        try:
            far = _read_sites(sh)
            have = {_site_rn(d): (x["updated"] or "") for d, x in far.values() if x}
            new = {}
            for d, x in own.values():
                rn = _site_rn(d) if x else ""
                if rn and have.get(rn, " ") < (x["updated"] or "") and (rn not in new or new[rn][1] < (x["updated"] or "")):
                    new[rn] = (d, x["updated"] or "")
            if new:
                s = Session(sh)
                try:
                    for rn, (d, _u) in new.items():
                        s.upload(_sites_root(sh), _site_file(sh, rn), _site_seal(sh, d))
                finally:
                    s.logout()
            put(far)
        except Exception as ex:                      # noqa: BLE001 — 공유 쪽이 안 돼도 내 목록은 보임
            print("⚠ 촬영 이력 · 다른 PC 쪽 못 읽음 · %s" % ex, flush=True)
    items = sorted(both.values(), key=lambda x: (x["name"], x["id"]))
    _save_sites_cache(items)
    return items


# ---------- 동작 ----------
def do_test(cfg):
    s = Session(cfg)
    try:
        print("로그인 됨")
    finally:
        s.logout()
    bad = check_web(cfg["Web"].rstrip("/") + "/")
    # 폴더 주소가 404/403 이어도 웹이 답하는 것 — 연결 자체만 본다
    if bad and "연결하지 못했습니다" in bad:
        print("웹 주소 확인 실패: " + bad)
        return 1
    print("웹 주소 응답 있음" + (f" ({bad})" if bad else ""))
    print("연결 시험 통과")
    return 0


def _safe_name(n):
    """원격 폴더 이름: rv_ 뒤 영문 · 숫자 · _ · - 1~64자 (빈 이름 · 경로 섞임 막기)."""
    import re as _re
    return bool(_re.fullmatch(r"rv_[A-Za-z0-9_-]{1,64}", n or ""))


def do_remove(cfg, folder):
    key = os.path.abspath(folder)
    m = load_manifest()
    ent = m.get(key)
    if not ent:
        print("올린 기록이 없습니다")
        return 0
    if not same_nas(ent, cfg):                           # 다른 NAS 에 올린 것 = 지금 NAS 에서 지워 봐야 옛 사본은 남음 → 기록을 없애지 않음
        print("다른 NAS 에 올린 공유 — NAS 설정을 그때 것으로 되돌린 뒤 지우기 (지금 NAS 에는 없음)")
        return 2
    # 이름이 비었거나 이상하면 공유 폴더 전체(/web/3d/)를 지울 수 있다 → rv_ 로 시작하는 한 단어만 허용
    if not _safe_name(ent.get("name", "")):
        print("기록된 이름이 이상해서 지우지 않습니다: %r" % ent.get("name"))
        return 2
    s = Session(cfg)
    try:
        try:
            s.delete(cfg["Folder"].rstrip("/") + "/" + ent["name"])
        except NasError as e:
            if e.code != 408:
                raise
        unregister_site(s, cfg, ent["name"])             # 촬영 이력 등록도 지움 (1214)
    finally:
        s.logout()
    m.pop(key, None)
    save_manifest(m)
    print("NAS에서 지움: " + ent["name"])
    return 0


def _lock_js():
    """프로그램에 든 비밀번호 잠금 문 (viewer/lock.js) 경로 · 없으면 None."""
    base = os.path.join(getattr(sys, "_MEIPASS", ""), "viewer") if getattr(sys, "frozen", False) \
        else os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "viewer")
    p = os.path.join(base, "lock.js")
    return p if os.path.exists(p) else None


PENDING_SKIP = ("index.html", "data/basemap.js", "viewer/lock.js")   # 프로그램이 열 때 · 올릴 때마다 다시 쓰는 파일 (고친 것이 아님)


def nas_tag(cfg):
    """올린 기록이 어느 NAS · 어느 폴더 것인지 (1215 검토: NAS 를 바꾼 뒤 옛 기록으로 «바뀐 파일만» 올리면 새 NAS 에 일부만 올라감)."""
    return (str(cfg.get("Dsm") or "").rstrip("/").lower() + "|" + str(cfg.get("Folder") or "").rstrip("/")) if cfg else ""


def same_nas(ent, cfg):
    """기록의 NAS 가 지금 설정과 같은지 · 표시가 없는 옛 기록 = 같다고 봄 (그때는 NAS 를 못 바꿨음)."""
    t = (ent or {}).get("nas")
    return not t or t == nas_tag(cfg)


def pending(folder):
    """올린 뒤 PC 에서 바뀐 파일 (JACK 1215 «올린 이후로 수정사항이 발생했으면 공유 업데이트») → {shared, n, names}.
    올린 기록 (크기 · 수정 시각) 과 견줌 · NAS 에 안 물음 (빠름). 안 올린 폴더 = shared False.
    세지 않는 것: 프로그램이 저절로 다시 쓰는 파일 · 지난번에 뺀 실사 3D · 보기 화면 파일은 크기가 바뀐 것만 (프로그램을 새로 깔았을 때)."""
    key = os.path.abspath(folder)
    ent = load_manifest().get(key)
    if not ent or not ent.get("url"):
        return {"shared": False, "n": 0, "names": []}
    done = ent.get("files") or {}
    items = scan(key)
    if not same_nas(ent, load_config()):                 # 다른 NAS 에 올린 기록 = 지금 NAS 에는 아무것도 없음 → 전부 다시
        return {"shared": True, "n": len(items), "names": ["다른 NAS 에 올린 기록 · 전체 다시 올림"], "other_nas": True}
    # 읽기만 한다 (1215 검토): 예전에는 여기서 webpack.web_items 를 불러 조각을 다시 줄이고 보관함의 .part 를 지웠음
    #   → 15초마다 도는 확인이 올리는 중인 임시 파일을 지우거나 화면을 멈출 수 있었음.
    #   가볍게 올린 조각 (.binz) 은 원본 .bin 의 수정 시각을 그대로 달고 있으므로 그 시각만 견줌.
    from .webpack import EXT as _BINZ
    packed = any(isinstance(k, str) and k.endswith(_BINZ) for k in done)
    names = []
    for r, _p, sz, mt in items:
        if r in PENDING_SKIP:
            continue
        old = done.get(r)
        if old == [sz, mt]:
            continue
        if packed and r.startswith("data/tiles/") and r.endswith(".bin"):
            o2 = done.get(r[:-4] + _BINZ)
            if o2 and o2[1] == mt:
                continue
        if packed and r == "data/mesh.json":             # 가벼운 판의 목록 파일을 올렸음 (조각이 바뀌면 조각에서 잡힘)
            continue
        if old is None and r.startswith("data/gs/"):     # 지난번에 실사 3D 를 빼고 올림
            continue
        if r.startswith("viewer/") and old and old[0] == sz:
            continue
        names.append(r)
    have = {r for r, *_ in items}
    have |= {r[:-4] + _BINZ for r in have if r.startswith("data/tiles/") and r.endswith(".bin")}
    names += [r for r in done if r not in have and r not in PENDING_SKIP and not r.startswith("viewer/")]   # PC 에서 지운 것
    return {"shared": True, "n": len(names), "names": names[:20]}


def do_upload(cfg, folder, name, new, dept="", owner="", password="", with_gs=True):
    """dept · owner = 전국 촬영 지도 · 잠금 문에 보일 부서 · 담당자. password = 웹에서 볼 때 칠 비밀번호 (3D 매핑만 · 보관하지 않음).
    with_gs = 실사 3D(가우시안) 파일도 올림."""
    key = os.path.abspath(folder)
    items = scan(key)
    is3d = any(r == "data/mapping.js" for r, *_ in items)
    if is3d:                                             # 올릴 때만 가벼운 꼴로 (PC 파일은 그대로 · 1214)
        from . import webpack
        items = webpack.web_items(key, items, with_gs)
    if not items:
        print("올릴 파일이 없습니다")
        return 1
    if not any(r == "index.html" for r, *_ in items):
        print("index.html 도 로드뷰.html 도 없습니다 — 로드뷰를 먼저 만드세요")
        return 1
    m = load_manifest()
    ent = m.get(key)
    if name:
        if ent and ent["name"] != name:
            ent = None
        rn = name if name.startswith("rv_") else "rv_" + name
    elif ent and not new:
        rn = ent["name"]
    else:
        rn = "rv_" + secrets.token_hex(16)
    if not _safe_name(rn):
        print("이름에는 영문 · 숫자 · _ · - 만 (예: rv_조치원 대신 rv_jochiwon): %r" % rn)
        return 2
    if not ent or ent["name"] != rn:
        ent = {"name": rn, "url": web_url(cfg, rn), "files": {}}
    if not same_nas(ent, cfg):                           # NAS 를 바꿈 → 옛 기록은 새 NAS 와 무관 · 전부 다시 올림 (옛 NAS 사본은 그대로 남음)
        print("NAS 설정이 바뀜 → 전체를 새 NAS 에 올림 (옛 NAS 에 올린 것은 그대로 남음)", flush=True)
        ent["files"] = {}
    ent["nas"] = nas_tag(cfg)
    ent["url"] = web_url(cfg, rn)
    m[key] = ent
    done_files = ent["files"]
    # 비밀번호 잠금 (3D 매핑만 · 1214): 지난번과 같은 비밀번호 = 같은 열쇠로 바뀐 파일만 · 다르거나 처음 = 새 열쇠로 전부 다시
    lkey = None
    if is3d and password:
        from . import weblock
        lkey = weblock.open_lock(ent["lock"], password) if ent.get("lock") else None
        if lkey is None:
            ent["lock"], lkey = weblock.new_lock(password)
            for r in done_files:                         # 기록은 남겨 둠 (PC 에서 없어진 파일을 NAS 에서 지우는 데 씀)
                done_files[r] = None
            save_manifest(m)                             # 새 열쇠를 먼저 적음 (올리다 꺼져도 옛 비밀번호로 «올릴 것 0개» 가 되지 않게 · 1214 검토)
        if not any(r == "viewer/lock.js" for r, *_ in items):
            lj = _lock_js()
            if not lj:
                print("잠금 파일(lock.js) 없음 → 프로그램 다시 설치")
                return 1
            st_ = os.stat(lj)
            items.append(("viewer/lock.js", lj, st_.st_size, st_.st_mtime_ns))
    elif ent.get("lock"):
        if is3d:
            print("비밀번호 필요 → 넣고 다시 올리기 (잠가서 올린 공유본)")
            return 2
        ent.pop("lock", None)
    dept, owner = dept or str(ent.get("dept") or ""), owner or str(ent.get("owner") or "")   # 안 넘어오면 지난번 값 (명령줄로 다시 올릴 때 빈칸으로 덮지 않게)
    if dept or owner:
        ent["dept"], ent["owner"] = dept, owner
    # index.html 은 아래에서 늘 다시 올림 (자료 주소에 ?v=올린 시각 · JACK 1127 «다시 올리기 해도 예전 것이 나와» = 브라우저가 예전 data/*.js 를 씀)
    todo = [(r, p, sz, mt) for r, p, sz, mt in items if r != "index.html" and done_files.get(r) != [sz, mt]]
    total_bytes = sum(sz for _, _, sz, _ in items)
    print(f"파일 {len(items)}개 ({gb(total_bytes)}) · 올릴 것 {len(todo)}개 · 이름 {rn}", flush=True)
    failed = []
    if todo:
        remote_root = cfg["Folder"].rstrip("/") + "/" + rn
        s = Session(cfg)
        lock = threading.Lock()
        st = {"n": 0, "bytes": 0, "last": -1, "saved": 0}
        todo_bytes = sum(sz for _, _, sz, _ in todo)

        def work(item):
            rel, p, sz, mt = item
            with open(p, "rb") as f:
                data = f.read()
            if lkey and weblock.is_locked_path(rel):
                data = weblock.seal(lkey, data, rel)
            d, _, base = rel.rpartition("/")
            s.upload(remote_root + ("/" + d if d else ""), base, data)
            with lock:
                done_files[rel] = [sz, mt]
                st["n"] += 1
                st["bytes"] += sz
                pct = st["n"] * 100 // len(todo)
                if pct // 2 != st["last"] // 2 or st["n"] == len(todo):
                    st["last"] = pct
                    print(f"올리는 중 {st['n']} / {len(todo)} · {gb(st['bytes'])}", flush=True)
                if st["n"] - st["saved"] >= 100:
                    st["saved"] = st["n"]
                    save_manifest(m)

        t0 = time.time()
        try:
            with ThreadPoolExecutor(THREADS) as ex:
                futs = {ex.submit(work, it): it for it in todo}
                for fu in as_completed(futs):
                    try:
                        fu.result()
                    except Exception as e:
                        failed.append((futs[fu][0], str(e)))
        finally:
            save_manifest(m)
            s.logout()
        print(f"걸린 시간 {time.time() - t0:.0f}초 · 올림 {st['n']}개 · 실패 {len(failed)}개", flush=True)
    else:
        save_manifest(m)
        print("올릴 것 0개 — 이미 다 올라가 있습니다")
    for r, e in failed[:10]:
        print(f"실패: {r} — {e}")
    from . import trace
    for r, e in failed[10:]:
        trace.write(f"실패: {r} — {e}", "✖ ")
    if failed:
        print("다시 실행하면 실패한 것만 이어서 올립니다")
        return 1
    # PC 에서 없어진 파일(사진점 지우기 등)은 NAS 의 이 rv_ 폴더 안에서도 지운다 (1124 JACK «같이 지우기»)
    local = {r for r, *_ in items}
    stale = [r for r in sorted(done_files) if r not in local and r and not r.startswith("/")
             and "\\" not in r and ".." not in r.split("/")]
    if stale:
        remote_root = cfg["Folder"].rstrip("/") + "/" + rn
        s = Session(cfg)
        gone = 0
        try:
            for i in range(0, len(stale), 40):
                part = stale[i:i + 40]
                try:
                    s.delete_many([remote_root + "/" + r for r in part])
                except NasError as e:
                    if e.code != 408:            # 408 = 없는 파일이 섞임 → 하나씩 (없는 것은 지운 것으로 봄)
                        raise
                    for r in part:
                        try:
                            s.delete(remote_root + "/" + r)
                        except NasError as e2:
                            if e2.code != 408:
                                raise
                for r in part:
                    done_files.pop(r, None)
                gone += len(part)
        finally:
            save_manifest(m)
            s.logout()
        print(f"PC 에서 없어진 파일 {gone}개 NAS 에서도 지움", flush=True)
    stamp = time.strftime("%y%m%d%H%M%S")
    idx = next(((p, sz, mt) for r, p, sz, mt in items if r == "index.html"), None)
    s = Session(cfg)
    try:
        with open(idx[0], "rb") as f:
            html = bust(f.read(), stamp)
        if lkey:
            html = weblock.lock_index(html, ent["lock"], dept, owner, stamp)
        s.upload(cfg["Folder"].rstrip("/") + "/" + rn, "index.html", html)
    finally:
        s.logout()
    done_files["index.html"] = [idx[1], idx[2]]
    ent["url"] = web_url(cfg, rn) + "?v=" + stamp
    save_manifest(m)
    register_site(cfg, key, rn, ent["url"], dept, owner, bool(lkey))         # 촬영 이력 등록부 (3D 매핑만 · 실패해도 공유는 성공 · 1214)
    bad = check_web(ent["url"])
    if bad:
        print("⚠ " + bad)
    print("주소: " + ent["url"])
    return 0


def _photo_dir(folder):
    """이 프로젝트의 사진을 부른 폴더 (3D 매핑 = work/args.json 의 photos) · 모르면 프로젝트 폴더."""
    try:
        with open(os.path.join(folder, "work", "args.json"), "r", encoding="utf-8") as f:
            p = json.load(f).get("photos")
        if p and os.path.isdir(p):
            return p
    except (OSError, ValueError, AttributeError):
        pass
    return folder


def probe(cfg):
    """올릴 수 있는지 끝까지 시험: 로그인 → 작은 파일 올리기 → 웹 주소로 읽기 → 지우기. → (됨?, [글 줄])"""
    out, ok = [], True
    name = "rv_probe_" + secrets.token_hex(6)
    root = cfg["Folder"].rstrip("/") + "/" + name
    try:
        s = Session(cfg)
    except NasError as e:
        return False, ["로그인 실패 · " + str(e)]
    out.append("로그인 됨")
    try:
        try:
            s.upload(root, "index.html", b"<!doctype html><title>probe</title>ok")
            out.append("올리기 됨")
            bad = check_web(cfg["Web"].rstrip("/") + "/" + name + "/index.html")
            out.append("웹 주소로 읽기 " + ("됨" if not bad else "실패 · " + bad))
            ok = ok and not bad
        except (NasError, OSError) as e:
            ok = False
            out.append("올리기 실패 · %s" % e)
        try:
            s.delete(root)
            out.append("지우기 됨")
        except (NasError, OSError) as e:
            out.append("지우기 실패 · %s (다시 올리기 · 지운 사진 반영에 필요)" % e)
            ok = False
    finally:
        s.logout()
    return ok, out


def set_shared(argv=None):
    """JACK PC 에서 한 번: 설치본에 넣을 공유 계정을 물어 dh.keys.json «nas» 에 가려서 저장 (주소 · 폴더는 내 설정에서 · 저장 전에 끝까지 시험)."""
    import getpass
    from .keys import install_key_files
    mine = None
    try:
        with open(CFG_PATH, "r", encoding="utf-8-sig") as f:
            mine = json.load(f)
    except (OSError, ValueError):
        pass
    if not _valid(mine):
        print("이 PC 에 NAS 공유 설정이 없습니다 (주소 · 폴더를 가져올 곳이 없음)")
        return 2
    print("NAS %s · 올릴 곳 %s · 웹 주소 %s" % (mine["Dsm"], mine["Folder"], mine["Web"]))
    user = input("설치본에 넣을 공유 계정 이름: ").strip()
    pw = getpass.getpass("그 계정 비밀번호 (화면에 안 보임): ")
    if not user or not pw:
        print("비어 있음 → 그만둠")
        return 2
    cfg = {"Dsm": mine["Dsm"], "Web": mine["Web"], "Folder": mine["Folder"], "User": obscure(user), "Pass": obscure(pw)}
    ok, lines = probe(cfg)
    for ln in lines:
        print("  " + ln)
    if not ok:
        print("이 계정으로는 안 됨 → 저장 안 함 (DSM 에서 이 계정에 File Station 허용 · «%s» 폴더 읽기/쓰기 권한 · 2단계 인증 끔 확인)" % mine["Folder"])
        return 1
    dst = install_key_files()[-1][0]
    try:
        with open(dst, "r", encoding="utf-8-sig") as f:
            d = json.load(f)
    except (OSError, ValueError):
        d = {}
    d["nas"] = cfg
    with open(dst, "w", encoding="utf-8") as f:
        json.dump(d, f, ensure_ascii=False, indent=1)
    print("저장됨 → %s (다음 설치 파일부터 들어감)" % dst)
    return 0


def main(argv=None):
    from . import trace
    if argv is None:
        argv = sys.argv[1:]
    if argv and argv[0] == "--set-shared":
        return set_shared(argv[1:])
    return trace.guard(_main, argv)


def _main(argv=None):
    from . import trace
    for s in (sys.stdout, sys.stderr):
        try:
            s.reconfigure(encoding="utf-8", errors="replace")
        except Exception:
            pass
    ap = argparse.ArgumentParser(prog="roadview.share")
    ap.add_argument("folder", nargs="?", default=".")
    ap.add_argument("--name")
    ap.add_argument("--new", action="store_true", help="새 무작위 이름으로")
    ap.add_argument("--remove", action="store_true", help="NAS에서 지우고 기록도 지움")
    ap.add_argument("--test", action="store_true", help="로그인 · 웹 응답만 확인")
    ap.add_argument("--dept", default="", help="부서 (전국 촬영 지도 · 잠금 문에 보임)")
    ap.add_argument("--owner", default="", help="담당자")
    ap.add_argument("--no-gs", action="store_true", help="실사 3D(가우시안) 파일은 올리지 않음")
    a = ap.parse_args(argv)
    if not a.test and os.path.isdir(a.folder):
        key = os.path.abspath(a.folder)
        trace.start("웹공유", _photo_dir(key), key, argv)
    cfg = load_config()
    trace.write("NAS 설정 파일 = %s (%s)" % (CFG_PATH, "있음" if os.path.exists(CFG_PATH) else "없음"))
    if cfg is None:
        print("NAS 공유 설정이 없습니다 — 이 PC 설정도 · 설치본 공유 계정도 없음")
        print("다른 사람에게 보내려면: 결과물 «폴더로 내보내기» → 받은 사람은 폴더 안 «3D_보기.cmd» 를 실행")
        return 2
    trace.write("NAS 설정 = %s · 올릴 곳 %s · 웹 주소 %s" % (cfg.get("_src"), cfg.get("Folder"), cfg.get("Web")))
    try:
        if a.test:
            return do_test(cfg)
        if not os.path.isdir(a.folder):
            print("폴더가 없습니다: " + a.folder)
            return 1
        if a.remove:
            return do_remove(cfg, a.folder)
        # 비밀번호는 명령줄에 남지 않게 환경 변수로만 받는다 (DH_SHARE_PW)
        return do_upload(cfg, a.folder, a.name, a.new, a.dept.strip(), a.owner.strip(), os.environ.get("DH_SHARE_PW", ""), not a.no_gs)
    except NasError as e:
        print("실패: " + str(e))
        trace.write("NAS 오류 코드 %s" % e.code, "✖ ")
        return 1


if __name__ == "__main__":
    sys.exit(main())
