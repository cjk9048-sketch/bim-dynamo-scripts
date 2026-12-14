"""웹 공유 용량 줄이기 (JACK 1214 «NAS 용량은 한정적 · 최적화»).

3D 매핑 결과를 NAS 에 올릴 때만 쓰는 가벼운 꼴. PC 의 프로젝트 파일은 그대로 둔다.
  · 3D 조각(tiles/tNN.bin) = 세모마다 꼭짓점 셋을 그대로 적은 파일 → 겹치는 꼭짓점을 하나로 묶고(번호표),
    자리 · 그림 좌표를 16비트 눈금으로 적은 뒤 gzip → tNN.binz (잰 값: 원래의 18 % 안팎 · 자리 눈금 수 mm)
  · 실사 3D(data/gs) = 한 건 100 MB 넘음 → 기본은 올림 (with_gs=False 로 뺌 · JACK 1214 «품질 우선»)
보기 화면(map3d.js)은 mesh.json 조각의 pack == 'q1' 을 보고 풀어 읽는다.

binz (gzip 안쪽 · 리틀 엔디언):
  'DHQ1' · u32 꼭짓점 수(nu) · u32 세모 꼭짓점 수(n) · f32×3 자리 최소 · f32×3 자리 눈금 · f32×2 그림 최소 · f32×2 그림 눈금
  u16[nu×3] 자리 · u16[nu×2] 그림 좌표 · u32[n] 번호 (nu ≤ 65536 이면 u16[n])
"""
import gzip
import hashlib
import json
import os
import struct

import numpy as np

MAGIC = b"DHQ1"
PACK = "q1"
EXT = ".binz"


def pack_tile(raw, n):
    """조각 하나 (float32 자리 n×3 + 그림 좌표 n×2) → binz 바이트."""
    a = np.frombuffer(raw, dtype="<f4", count=n * 5)
    pos, uv = a[:n * 3].reshape(n, 3), a[n * 3:].reshape(n, 2)
    key = np.ascontiguousarray(np.concatenate([pos, uv], axis=1))
    void = key.view(np.dtype((np.void, key.dtype.itemsize * 5))).ravel()
    _, first, inv = np.unique(void, return_index=True, return_inverse=True)
    u = key[first]
    nu = len(u)

    def quant(v):
        mn = v.min(axis=0).astype(np.float64)
        span = v.max(axis=0).astype(np.float64) - mn
        step = np.where(span > 0, span / 65535.0, 1.0)
        return mn, step, np.round((v - mn) / step).clip(0, 65535).astype("<u2")

    pmn, pst, q = quant(u[:, :3])
    tmn, tst, quv = quant(u[:, 3:])
    idx = inv.astype("<u2" if nu <= 65536 else "<u4")
    head = MAGIC + struct.pack("<II", nu, n) + struct.pack("<3f3f2f2f", *pmn, *pst, *tmn, *tst)
    return gzip.compress(head + q.tobytes() + quv.tobytes() + idx.tobytes(), compresslevel=6, mtime=0)


def unpack_tile(blob):
    """binz → (자리 n×3, 그림 좌표 n×2) float32 — 시험 · 확인용 (보기 화면의 풀기와 같은 셈)."""
    b = gzip.decompress(blob)
    if b[:4] != MAGIC:
        raise ValueError("binz 머리 다름")
    nu, n = struct.unpack_from("<II", b, 4)
    f = struct.unpack_from("<10f", b, 12)
    o = 52
    q = np.frombuffer(b, "<u2", nu * 3, o).reshape(nu, 3); o += nu * 6
    quv = np.frombuffer(b, "<u2", nu * 2, o).reshape(nu, 2); o += nu * 4
    idx = np.frombuffer(b, "<u2" if nu <= 65536 else "<u4", n, o)
    pos = (np.array(f[0:3], "f8") + q * np.array(f[3:6], "f8")).astype("f4")
    uv = (np.array(f[6:8], "f8") + quv * np.array(f[8:10], "f8")).astype("f4")
    return pos[idx], uv[idx]


def _cache_dir(folder):
    base = os.environ.get("LOCALAPPDATA") or os.path.expanduser("~")
    h = hashlib.sha1(os.path.normcase(os.path.abspath(folder)).encode("utf-8")).hexdigest()[:16]
    d = os.path.join(base, "DH.Roadview", "webpack", h)
    os.makedirs(d, exist_ok=True)
    return d


def web_items(folder, items, with_gs=True, log=print):
    """scan() 목록 → 올릴 목록 (3D 매핑 폴더만 바꿈 · 아니면 그대로).

    items = [(원격 상대경로, 로컬 경로, 크기, mtime_ns)]. 줄인 파일은 PC 보관함(%LOCALAPPDATA%)에 두고
    원본의 수정 시각을 그대로 붙여, 원본이 안 바뀌면 다시 올리지 않게 한다.
    줄이기에 실패하면 그 조각은 원래 파일 그대로 올린다 (공유는 되게)."""
    by = {r: (p, sz, mt) for r, p, sz, mt in items}
    if "data/mapping.js" not in by or "data/mesh.json" not in by:
        return items
    out = dict(by)
    saved = 0
    if not with_gs:
        for r in [r for r in out if r.startswith("data/gs/")]:
            saved += out.pop(r)[1]
    try:
        with open(by["data/mesh.json"][0], "r", encoding="utf-8") as f:
            meta = json.load(f)
    except (OSError, ValueError):
        return [(r, *v) for r, v in sorted(out.items())]
    cache = _cache_dir(folder)
    changed = False
    tiles = meta.get("tiles") or []
    used = set()
    for ti, t in enumerate(tiles):
        rel = "data/" + str(t.get("bin", ""))
        n = int(t.get("verts") or 0)
        if t.get("pack") or rel not in out or n <= 0 or not rel.endswith(".bin"):
            continue
        src, sz, mt = out[rel]
        if sz != n * 20:                                   # 알 수 없는 꼴 → 그대로
            continue
        dst = os.path.join(cache, os.path.basename(rel)[:-4] + EXT)
        try:
            st = os.stat(dst) if os.path.exists(dst) else None
            if not st or st.st_mtime_ns != mt:
                log("3D 조각 줄이는 중 %d / %d" % (ti + 1, len(tiles)))
                with open(src, "rb") as f:
                    blob = pack_tile(f.read(), n)
                with open(dst + ".part", "wb") as f:
                    f.write(blob)
                os.replace(dst + ".part", dst)
                os.utime(dst, ns=(mt, mt))
                st = os.stat(dst)
        except Exception as ex:                             # 메모리 · 디스크 등 → 이 조각은 원본으로
            log(f"조각 줄이기 실패 → 원본으로 올림: {os.path.basename(rel)} — {ex}")
            continue
        used.add(os.path.basename(dst))
        out.pop(rel)
        new_rel = rel[:-4] + EXT
        out[new_rel] = (dst, st.st_size, mt)
        saved += sz - st.st_size
        t["bin"] = t["bin"][:-4] + EXT
        t["pack"] = PACK
        changed = True
    if changed:
        mj = os.path.join(cache, "mesh.json")
        body = json.dumps(meta, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
        old = None
        try:
            with open(mj, "rb") as f:
                old = f.read()
        except OSError:
            pass
        if old != body:
            with open(mj, "wb") as f:
                f.write(body)
        st = os.stat(mj)
        out["data/mesh.json"] = (mj, st.st_size, st.st_mtime_ns)
    try:                                                # 보관함 정리: 이제 안 쓰는 조각 (조각 수가 줄었을 때)
        for fn in os.listdir(cache):
            if fn.endswith((EXT, ".part")) and fn not in used:
                os.remove(os.path.join(cache, fn))
    except OSError:
        pass
    if saved > 0:
        log("웹 공유 용량 줄임: %.0f MB" % (saved / 1e6))
    return [(r, *v) for r, v in sorted(out.items())]
