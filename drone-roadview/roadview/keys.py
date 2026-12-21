"""DH.Grading 과 같은 VWorld 키 쓰기 (키는 찍지 않는다).

순서 (그레이딩 VWorldKey.Current 와 같음):
  1) 내 키   — %APPDATA%\\DH.Grading\\vworld.json «key» (Windows DPAPI · 이 사용자만 풂)
  2) 설치 키 — DH.Grading 설치 폴더 dh.keys.json «vworld»
  3) 에어로사이트 설치 키 — 이 프로그램 설치 폴더 dh.keys.json (1209: 부지정지 애드인을 안 깐 PC 에서 위성지도 · 지형 DB 가 안 됨
     → 설치 파일이 같은 키 파일을 함께 넣음 · 저장소에는 없음)
"""
from __future__ import annotations

import base64
import json
import os
import re
import sys

_ENTROPY = b'DH.Grading.VWorldKey.v1'
_KEY_RE = re.compile(r'^[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}$')


def _unprotect(b64: str, entropy: bytes) -> str:
    import ctypes
    from ctypes import wintypes

    class BLOB(ctypes.Structure):
        _fields_ = [('cbData', wintypes.DWORD), ('pbData', ctypes.POINTER(ctypes.c_char))]

    data = base64.b64decode(b64)
    bin_ = ctypes.create_string_buffer(data, len(data))
    bent = ctypes.create_string_buffer(entropy, len(entropy))
    bi = BLOB(len(data), ctypes.cast(bin_, ctypes.POINTER(ctypes.c_char)))
    be = BLOB(len(entropy), ctypes.cast(bent, ctypes.POINTER(ctypes.c_char)))
    bo = BLOB()
    f = ctypes.windll.crypt32.CryptUnprotectData
    f.argtypes = [ctypes.POINTER(BLOB), ctypes.c_void_p, ctypes.POINTER(BLOB), ctypes.c_void_p, ctypes.c_void_p,
                  wintypes.DWORD, ctypes.POINTER(BLOB)]
    f.restype = wintypes.BOOL
    if not f(ctypes.byref(bi), None, ctypes.byref(be), None, None, 0, ctypes.byref(bo)):
        raise OSError('DPAPI')
    try:
        return ctypes.string_at(bo.pbData, bo.cbData).decode('utf-8').strip()
    finally:
        ctypes.windll.kernel32.LocalFree(bo.pbData)


def _protect(text: str, entropy: bytes) -> str:
    import ctypes
    from ctypes import wintypes

    class BLOB(ctypes.Structure):
        _fields_ = [('cbData', wintypes.DWORD), ('pbData', ctypes.POINTER(ctypes.c_char))]

    data = text.encode('utf-8')
    bin_ = ctypes.create_string_buffer(data, len(data))
    bent = ctypes.create_string_buffer(entropy, len(entropy))
    bi = BLOB(len(data), ctypes.cast(bin_, ctypes.POINTER(ctypes.c_char)))
    be = BLOB(len(entropy), ctypes.cast(bent, ctypes.POINTER(ctypes.c_char)))
    bo = BLOB()
    f = ctypes.windll.crypt32.CryptProtectData
    f.argtypes = [ctypes.POINTER(BLOB), ctypes.c_wchar_p, ctypes.POINTER(BLOB), ctypes.c_void_p, ctypes.c_void_p,
                  wintypes.DWORD, ctypes.POINTER(BLOB)]
    f.restype = wintypes.BOOL
    if not f(ctypes.byref(bi), None, ctypes.byref(be), None, None, 0, ctypes.byref(bo)):
        raise OSError('DPAPI')
    try:
        return base64.b64encode(ctypes.string_at(bo.pbData, bo.cbData)).decode('ascii')
    finally:
        ctypes.windll.kernel32.LocalFree(bo.pbData)


# ---------- 에어로사이트 설정에서 넣은 키 (JACK 1215 «API 키도 설정 안에서 관리 · 기본은 안 나타나게 · 추가하면 그걸로») ----------
# %APPDATA%\DH.Roadview\keys.json = {"vworld": DPAPI, "kakao": DPAPI} · 있으면 이것이 가장 먼저 · 지우면 예전 차례 (내 키 → 설치 키)
OWN_SRC = '에어로사이트 설정'
OWN_NAMES = ('vworld', 'kakao', 'gemini', 'datago')      # gemini = 3D 설계의 다리 자리 땅 그림 생성 (계정 연동 · 1221) · datago = 공공데이터포털 (교량 · 터널 · 표지)
_OWN_ENTROPY = b'DH.Roadview.ApiKeys.v1'


def own_keys_path():
    return os.path.join(os.environ.get('APPDATA') or os.path.expanduser('~'), 'DH.Roadview', 'keys.json')


def _own_load():
    try:
        d = json.load(open(own_keys_path(), encoding='utf-8-sig'))
        return d if isinstance(d, dict) else {}
    except Exception:                                    # noqa: BLE001 — 없음 · 깨짐
        return {}


def own_key(name):
    """설정에서 넣은 키 (못 풀거나 없으면 '') · 값은 찍지 않는다."""
    enc = _own_load().get(name)
    if not isinstance(enc, str) or not enc:
        return ''
    try:
        return _unprotect(enc, _OWN_ENTROPY)
    except Exception:                                    # noqa: BLE001 — 다른 PC 에서 옮겨 온 파일
        return ''


def check_key(name, value):
    """꼴 검사 → 틀리면 까닭 글 · 맞으면 ''."""
    v = str(value or '').strip()
    if name == 'vworld':
        return '' if _KEY_RE.match(v) else '지도 키 꼴 아님 (8-4-4-4-12 자리 영문 · 숫자)'
    if name == 'kakao':
        return '' if re.fullmatch(r'[0-9A-Za-z]{20,64}', v) else '카카오 키 꼴 아님 (영문 · 숫자 20~64자)'
    if name == 'gemini':
        return '' if re.fullmatch(r'[\x21-\x7e]{20,2000}', v) else 'Gemini 키 꼴 아님 (빈칸 · 한글 없이 20자 이상)'      # 꼴은 느슨하게 (키 꼴이 바뀜 · 1221: 긴 키가 걸림) — 되는지는 구글에 물어서 확인
    if name == 'datago':
        return '' if re.fullmatch(r'[0-9A-Za-z%+/=_\-]{30,200}', v) else '공공데이터 키 꼴 아님'
    return '모르는 키'


def set_own_key(name, value):
    """넣기 (value 빈칸 = 지움 → 기본 키로). 꼴이 틀리면 ValueError."""
    if name not in OWN_NAMES:
        raise ValueError('모르는 키')
    d = {k: v for k, v in _own_load().items() if k in OWN_NAMES and isinstance(v, str) and v}
    v = str(value or '').strip()
    if v:
        why = check_key(name, v)
        if why:
            raise ValueError(why)
        d[name] = _protect(v, _OWN_ENTROPY)
    else:
        d.pop(name, None)
    p = own_keys_path()
    if not d:
        try:
            os.remove(p)
        except OSError:
            pass
        return
    os.makedirs(os.path.dirname(p), exist_ok=True)
    tmp = p + '.tmp'
    with open(tmp, 'w', encoding='utf-8') as f:
        json.dump(d, f, ensure_ascii=False, indent=1)
    os.replace(tmp, p)


def install_key_files():
    """설치 키 파일 후보 [(경로, 출처 이름)] — 부지정지 설치 폴더 → 에어로사이트 설치 폴더 (실행 파일 옆 · 개발 중에는 drone-roadview 폴더)."""
    appd = os.environ.get('APPDATA', '')
    out = [(os.path.join(appd, 'Autodesk', 'ApplicationPlugins', 'DH.Grading.bundle', 'Contents', 'dh.keys.json'), '부지정지 설치 키')]
    if getattr(sys, 'frozen', False):
        out.append((os.path.join(os.path.dirname(os.path.abspath(sys.executable)), 'dh.keys.json'), '에어로사이트 설치 키'))
    else:
        out.append((os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'dh.keys.json'), '에어로사이트 설치 키'))
    return out


def install_keys():
    """→ (dh.keys.json 내용 dict, 출처) · 없으면 ({}, '키 파일 없음'). 값은 어디에도 찍지 않는다."""
    for p, src in install_key_files():
        if os.path.exists(p):
            try:
                d = json.load(open(p, encoding='utf-8-sig'))
                if isinstance(d, dict) and d:
                    return d, src
            except Exception:
                pass
    return {}, '키 파일 없음'


def install_nas():
    """설치본 공유 NAS 설정 dict (없으면 {}) — «nas» 칸이 든 첫 파일.
    부지정지 설치 키에는 nas 가 없어 install_keys() 로는 그 애드인을 깐 PC 에서 못 찾았음 (1216 · 촬영 이력이 PC 끼리 안 보인 까닭)."""
    for p, _src in install_key_files():
        try:
            with open(p, encoding='utf-8-sig') as f:
                n = json.load(f).get('nas')
            if isinstance(n, dict) and n:
                return dict(n)
        except Exception:
            pass
    return {}


def gemini_key():
    """→ (키, 모델 이름 | '') — 설정에서 넣은 것 · 없으면 설치 키 파일 «gemini» (모델 = «gemini_model»). 값은 찍지 않는다."""
    k = own_key('gemini')
    model = ''
    for p, _ in install_key_files():
        try:
            d = json.load(open(p, encoding='utf-8-sig'))
            k = k or str(d.get('gemini') or '').strip()
            model = model or str(d.get('gemini_model') or '').strip()
        except Exception:
            pass
    return k, model


def vworld_key():
    """→ (키, 출처) — 없으면 ('', '키 없음')."""
    k = own_key('vworld')
    if _KEY_RE.match(k or ''):
        return k, OWN_SRC
    appd = os.environ.get('APPDATA', '')
    p = os.path.join(appd, 'DH.Grading', 'vworld.json')
    if os.path.exists(p):
        try:
            enc = json.load(open(p, encoding='utf-8-sig')).get('key', '')
            if enc:
                k = _unprotect(enc, _ENTROPY)
                if _KEY_RE.match(k):
                    return k, '내 키'
        except Exception:
            pass
    for p, src in install_key_files():
        if os.path.exists(p):
            try:
                k = (json.load(open(p, encoding='utf-8-sig')).get('vworld') or '').strip()
                if _KEY_RE.match(k):
                    return k, src
            except Exception:
                pass
    return '', '키 없음'


_KAKAO_ENTROPY = b'DH.Grading.KakaoKey.v1'
_SEAL_PREFIX = 'enc1:'
KAKAO_DOMAIN = 'https://dh.map'          # 카카오 JavaScript 키를 등록한 사이트 도메인 (부지정지 로드뷰 창과 같음)


def _unseal(text, purpose):
    """설치 키 파일의 가린 값 (enc1: + base64(nonce 12 + 암호문 + tag 16) · AES-GCM · 용도 이름 = AAD) → 글 · 못 풀면 ''.
    부지정지 DH.Grading.Core.SealedText 와 같은 꼴 (같은 키 파일을 함께 씀)."""
    if not isinstance(text, str) or not text.startswith(_SEAL_PREFIX):
        return ''
    try:
        import hashlib
        from cryptography.hazmat.primitives.ciphers.aead import AESGCM
        raw = base64.b64decode(text[len(_SEAL_PREFIX):].strip())
        if len(raw) < 28:
            return ''
        key = hashlib.sha256('DH.Grading.SealedText.v1/builtin'.encode('utf-8')).digest()
        return AESGCM(key).decrypt(raw[:12], raw[12:], purpose.encode('utf-8')).decode('utf-8').strip()
    except Exception:                                    # noqa: BLE001 — 깨진 값 · 용도 다름 · 부품 없음
        return ''


def kakao_key():
    """카카오 지도 JavaScript 키 → (키, 출처) — 내 키 (%APPDATA%\\DH.Grading\\kakao.json · DPAPI) → 설치 키 파일 «kakao» (가린 값). 값은 찍지 않는다."""
    k = own_key('kakao')
    if k:
        return k, OWN_SRC
    p = os.path.join(os.environ.get('APPDATA', ''), 'DH.Grading', 'kakao.json')
    if os.path.exists(p):
        try:
            enc = json.load(open(p, encoding='utf-8-sig')).get('key', '')
            k = _unprotect(enc, _KAKAO_ENTROPY) if enc else ''
            if k:
                return k, '내 키'
        except Exception:                                # noqa: BLE001
            pass
    for p, src in install_key_files():
        if os.path.exists(p):
            try:
                v = (json.load(open(p, encoding='utf-8-sig')).get('kakao') or '').strip()
            except Exception:                            # noqa: BLE001
                continue
            k = _unseal(v, 'kakao') if v.startswith(_SEAL_PREFIX) else v
            if k:
                return k, src
    return '', '키 없음'
