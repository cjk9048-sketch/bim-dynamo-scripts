"""GCP 보정 시험 (JACK 1215) — 화면 없이 파이썬만 · 임시 폴더에서.
python -X utf8 viewer_test/check_gcp.py [3D 매핑 프로젝트 폴더 (읽기만 · 기본 = 설치본 튜토리얼)]

(a) 합성: 두 보정을 차례로 점에 = 합성한 누적을 한 번 (1e-6 m) · «추가 보정»(pivot · s · rot · d) 을 누적 뒤에 합성 (다시 만들기 길 · _rerun 은 가짜)
(b) to_5186_h 가 GCP_FIX 를 씀 (pyproj 는 가짜로 바꿈 · 인터넷 없이) · 다른 좌표계 보정은 안 씀
(c) 이동만: 본보기 작은 파일 사본 (mapping.js · mesh.json · gs.json · tfw · dem.js) + 작은 DTM.tif 를 맞게 고침 · 회전은 거절 · 중간 실패면 되돌림
(d) gcp_clear 가 원래 값으로 (1e-6 · float32 칸 값은 float32 한 눈금 안)
현장 좌표는 시험에 적지 않음 (본보기 파일에서 읽어 견줌).
"""
import base64
import json
import math
import os
import pathlib
import shutil
import sys
import tempfile
import types

import numpy as np

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT))
from roadview import mapping  # noqa: E402
from roadview.app import Api  # noqa: E402

RES = []


def ok(name, cond, info=""):
    RES.append((name, bool(cond)))
    print(("통과 " if cond else "실패 ") + name + ("  · " + str(info) if info != "" else ""))
    sys.stdout.flush()


def rd_js(p):
    return json.loads(pathlib.Path(p).read_text(encoding="utf-8").split("=", 1)[1].strip().rstrip(";"))


def tfw(p):
    return [float(x) for x in pathlib.Path(p).read_text().split()]


def dem_vals(p):
    D = rd_js(p)
    return {k: np.frombuffer(base64.b64decode(v), "<f4").astype(np.float64) for k, v in D["tiles"].items()}, D


def tif(p):
    from PIL import Image
    with Image.open(p) as im:
        return np.asarray(im, np.float32).copy()


def snap(d):
    """폴더 안 파일 → 바이트 (되돌림 견줌 · 백업 폴더 빼고)."""
    out = {}
    for r, _, fs in os.walk(d):
        if "_gcp_backup" in r:
            continue
        for f in fs:
            p = os.path.join(r, f)
            out[os.path.relpath(p, d)] = open(p, "rb").read()
    return out


def pivot_fwd(pv, s, rot, dd, E, N, H):
    """«추가 보정» 정의 그대로: P' = pivot + s·Rz(rot)·(P − pivot) + d."""
    th = math.radians(rot); c, sn = math.cos(th), math.sin(th)
    x, y, z = E - pv[0], N - pv[1], H - pv[2]
    return pv[0] + s * (c * x - sn * y) + dd[0], pv[1] + s * (sn * x + c * y) + dd[1], pv[2] + s * z + dd[2]


def make_copy(src, dst):
    """본보기에서 작은 파일만 (3D 조각 · 정사 tif · 미리보기 그림은 안 씀) + 작은 DTM.tif · 다각형 · 가짜 LAS."""
    from PIL import Image
    for r in ("data/mapping.js", "data/mesh.json", "data/gs/gs.json", "data/dem.js", "data/지면.tfw", "결과물/DTM.tfw",
              "결과물/정사영상.tfw", "결과물/정보.txt"):
        if (src / r).exists():
            (dst / r).parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(src / r, dst / r)
    M = rd_js(dst / "data/mapping.js")
    rng = np.random.default_rng(7)
    Z = (30 + 20 * rng.random((40, 50))).astype(np.float32)
    Z[:5, :7] = -9999                                  # 자료 없음 칸 (그대로여야 함)
    Image.fromarray(Z).save(dst / "결과물/DTM.tif")       # mapping.write_raster 와 같은 꼴
    cx, cy = (M["bbox"][0] + M["bbox"][2]) / 2, (M["bbox"][1] + M["bbox"][3]) / 2
    sq = lambda r: [[cx - r, cy - r], [cx + r, cy - r], [cx + r, cy + r], [cx - r, cy + r]]   # noqa: E731
    (dst / "data/crop.json").write_text(json.dumps({"polygon": sq(40.0), "crs": M["crs"]}), encoding="utf-8")
    (dst / "data/nonground.json").write_text(json.dumps({"polygons": [sq(5.0)], "crs": M["crs"]}), encoding="utf-8")
    (dst / "결과물/점구름.las").write_bytes(b"LASF")
    return M


def main():
    src = pathlib.Path(sys.argv[1]) if len(sys.argv) > 1 else \
        pathlib.Path(os.environ["LOCALAPPDATA"]) / "Programs" / "DH.Roadview" / "tutorial" / "3D_매핑_튜토리얼"
    if not (src / "data" / "mapping.js").exists():
        print("본보기 프로젝트 없음 · " + str(src)); return 2
    tmp = pathlib.Path(tempfile.mkdtemp(prefix="gcp_check_"))
    try:
        run(src, tmp)
    finally:
        shutil.rmtree(tmp, ignore_errors=True)
    bad = [n for n, c in RES if not c]
    print("\n%d개 중 %d개 통과%s" % (len(RES), len(RES) - len(bad), (" · 실패: " + ", ".join(bad)) if bad else ""))
    return 1 if bad else 0


def run(src, tmp):
    rng = np.random.default_rng(1215)
    # ---------------------------------------------------------------- (a) 합성
    E = 2e5 + 5e4 * rng.random(200); N = 4e5 + 5e4 * rng.random(200); H = 100 * rng.random(200)
    A = {"s": 1.0003, "rot_deg": 0.37, "t": [12.3, -45.6, 0.78]}
    B = {"s": 0.9998, "rot_deg": -1.21, "t": [-830.1, 4420.7, -1.5]}
    two = mapping.gcp_fwd(B, *mapping.gcp_fwd(A, E, N, H))
    one = mapping.gcp_fwd(mapping.gcp_compose(A, B), E, N, H)
    err = max(float(np.abs(two[i] - one[i]).max()) for i in range(3))
    ok("(a) 두 보정 차례 = 합성 한 번", err < 1e-6, "%.2e m" % err)
    back = mapping.gcp_inv(mapping.gcp_compose(A, B), *one)
    err = max(float(np.abs(back[i] - (E, N, H)[i]).max()) for i in range(3))
    ok("(a) 거꾸로 (gcp_inv) 가 원래 점", err < 1e-6, "%.2e m" % err)
    ok("(a) None = 보정 없음", mapping.gcp_compose(None, None) == {"s": 1.0, "rot_deg": 0.0, "t": [0.0, 0.0, 0.0]})

    # 다시 만들기 길 (work/stages.json 있음 · _map_args · _rerun 은 가짜): 추가 보정 → gcp.json 누적 · 다각형 옮김 · 거절이면 되돌림
    rr = tmp / "rerun"
    M = make_copy(src, rr)
    (rr / "work").mkdir(); (rr / "work" / "stages.json").write_text("{}", encoding="utf-8")
    api = Api(); api._project = str(rr)
    api._map_args = lambda: {"outputs": ["mesh"]}
    calls = []
    api._rerun = lambda **k: (calls.append(k), {"ok": True, "job": "J1"})[1]
    crop0 = json.loads((rr / "data/crop.json").read_text(encoding="utf-8"))["polygon"]
    o = M["origin"]
    P1 = dict(s=1.0002, rot_deg=0.3, pivot=[o[0] + 3.0, o[1] - 7.0, o[2] + 1.0], d=[0.12, -0.34, 0.05], n=4, rms0=0.21, rms1=0.02,
              pts=[{"name": "G1", "E": 1.0, "N": 2.0, "H": 3.0}])
    P2 = dict(s=0.9999, rot_deg=-0.11, pivot=[o[0] - 20.0, o[1] + 9.0, o[2]], d=[-0.05, 0.02, -0.01], n=5, rms0=0.05, rms1=0.01)
    r1 = api.gcp_apply(P1)
    ok("(a) 다시 만들기 → {ok, job} 그대로", r1 == {"ok": True, "job": "J1"} and len(calls) == 1 and calls[0].get("A") == {"outputs": ["mesh"]}, r1)
    g1 = json.loads((rr / "data/gcp.json").read_text(encoding="utf-8"))
    ok("(a) gcp.json 꼴", all(k in g1 for k in ("version", "s", "rot_deg", "t", "crs", "made", "n", "rms0", "rms1")) and g1["n"] == 4, sorted(g1))
    r2 = api.gcp_apply(P2)
    g2 = json.loads((rr / "data/gcp.json").read_text(encoding="utf-8"))
    En = o[0] + 200 * rng.random(50) - 100; Nn = o[1] + 200 * rng.random(50) - 100; Hn = o[2] + 30 * rng.random(50)
    want = pivot_fwd(P2["pivot"], P2["s"], P2["rot_deg"], P2["d"], *pivot_fwd(P1["pivot"], P1["s"], P1["rot_deg"], P1["d"], En, Nn, Hn))
    got = mapping.gcp_fwd(g2, En, Nn, Hn)
    err = max(float(np.abs(got[i] - want[i]).max()) for i in range(3))
    ok("(a) 누적 = 추가 ∘ 기존 (pivot 꼴 두 번)", r2.get("ok") and err < 1e-6, "%.2e m" % err)
    crop2 = json.loads((rr / "data/crop.json").read_text(encoding="utf-8"))["polygon"]
    cw = [pivot_fwd(P2["pivot"], P2["s"], P2["rot_deg"], P2["d"], *pivot_fwd(P1["pivot"], P1["s"], P1["rot_deg"], P1["d"], q[0], q[1], 0.0))[:2] for q in crop0]
    err = max(abs(a - b) for q, w in zip(crop2, cw) for a, b in zip(q, w))
    ok("(a) 잘라내기 다각형도 추가 보정으로", err < 1e-6, "%.2e m" % err)
    ok("(a) 입력표 간직 (gcp_pts.json)", api.gcp_get()["pts"] == P1["pts"] and api.gcp_get()["rerun"] is True)
    before = snap(rr)
    api._rerun = lambda **k: {"ok": False, "msg": "가짜 거절"}
    r3 = api.gcp_apply({k: v for k, v in P1.items() if k != "pts"})
    ok("(a) 다시 만들기 거절 → 파일 되돌림", r3 == {"ok": False, "msg": "가짜 거절"} and snap(rr) == before, r3)
    api._rerun = lambda **k: {"ok": True, "job": "J2"}
    r4 = api.gcp_clear()
    crop4 = json.loads((rr / "data/crop.json").read_text(encoding="utf-8"))["polygon"]
    err = max(abs(a - b) for q, w in zip(crop4, crop0) for a, b in zip(q, w))
    ok("(a) gcp_clear (다시 만들기) → gcp.json 지움 · 다각형 원래대로", r4 == {"ok": True, "job": "J2"} and not (rr / "data/gcp.json").exists() and err < 1e-6,
       "%s · %.2e m" % (r4, err))

    # ---------------------------------------------------------------- (b) to_5186_h 가 GCP_FIX 를 씀 (가짜 pyproj = 항등 변환)
    class _T:
        def transform(self, *a):
            return tuple(np.asarray(v, np.float64) for v in a)
    fake = types.ModuleType("pyproj")
    fake.Transformer = types.SimpleNamespace(from_crs=lambda *a, **k: _T())
    fake.network = types.SimpleNamespace(set_network_enabled=lambda *_: None)
    real = sys.modules.get("pyproj")
    sys.modules["pyproj"] = fake
    try:
        X = np.c_[E, N, H]
        mapping.GCP_FIX = None
        e0 = mapping.to_5186_h(X)
        ok("(b) 보정 없음 = 변환 그대로", max(float(np.abs(e0[i] - X[:, i]).max()) for i in range(3)) == 0.0)
        bd = tmp / "b"; (bd / "data").mkdir(parents=True)
        (bd / "data/gcp.json").write_text(json.dumps(dict(A, version=1, crs="EPSG:5186")), encoding="utf-8")
        mapping.set_crs("EPSG:5186")
        f = mapping.set_gcp(str(bd))
        e1 = mapping.to_5186_h(X); w1 = mapping.gcp_fwd(A, E, N, H)
        err = max(float(np.abs(e1[i] - w1[i]).max()) for i in range(3))
        ok("(b) set_gcp → to_5186_h 끝에서 보정", f is not None and err < 1e-9 and e1[0].dtype == np.float64, "%.2e m" % err)
        mapping.set_crs("EPSG:5187")
        ok("(b) 다른 좌표계로 만든 보정은 안 씀", mapping.set_gcp(str(bd)) is None)
        mapping.set_crs("EPSG:5186")
        (bd / "data/gcp.json").write_text("{깨짐", encoding="utf-8")
        ok("(b) 깨진 gcp.json = None", mapping.set_gcp(str(bd)) is None)
    finally:
        mapping.GCP_FIX = None
        if real is not None:
            sys.modules["pyproj"] = real
        else:
            sys.modules.pop("pyproj", None)

    # ---------------------------------------------------------------- (c) 이동만 (중간 파일 없음)
    mv = tmp / "move"
    M0 = make_copy(src, mv)
    api = Api(); api._project = str(mv)
    O = {"map": M0, "mesh": json.loads((mv / "data/mesh.json").read_text(encoding="utf-8")),
         "gs": json.loads((mv / "data/gs/gs.json").read_text(encoding="utf-8")),
         "tfw": {r: tfw(mv / r) for r in ("data/지면.tfw", "결과물/DTM.tfw", "결과물/정사영상.tfw")},
         "dem": dem_vals(mv / "data/dem.js"), "tif": tif(mv / "결과물/DTM.tif"),
         "crop": json.loads((mv / "data/crop.json").read_text(encoding="utf-8"))["polygon"],
         "ng": json.loads((mv / "data/nonground.json").read_text(encoding="utf-8"))["polygons"],
         "info": (mv / "결과물/정보.txt").read_text(encoding="utf-8")}
    ok("(c) gcp_get: 다시 만들기 없음 · 보정 없음", api.gcp_get() == {"ok": True, "pts": [], "fix": None, "rerun": False})
    s0 = snap(mv)
    rj = api.gcp_apply({"s": 1.0, "rot_deg": 0.2, "pivot": M0["origin"], "d": [0.1, 0.1, 0.0]})
    ok("(c) 회전 · 배율 → 거절 · 파일 그대로", rj == {"ok": False, "msg": "중간 파일 없음 → 이동만 가능"} and snap(mv) == s0, rj)
    d1 = [0.123456, -0.654321, 0.321]
    r = api.gcp_apply({"s": 1.0, "rot_deg": 0.0, "pivot": M0["origin"], "d": d1, "n": 3, "rms0": 0.2, "rms1": 0.01})
    ok("(c) 이동 → {ok, moved, d, fix, msg}", r.get("ok") is True and r.get("moved") is True and r.get("d") == d1 and set(r) == {"ok", "moved", "d", "fix", "msg"}, r)
    ok("(c) 결과물 안 좌표 파일 알림 (LAS)", "점구름.las" in r.get("msg", ""), r.get("msg"))
    M1 = rd_js(mv / "data/mapping.js")
    e = max(abs(M1["origin"][i] - M0["origin"][i] - d1[i]) for i in range(3))
    e = max(e, max(abs(M1["bbox"][i] - M0["bbox"][i] - d1[i % 2]) for i in range(4)))
    ok("(c) mapping.js 원점 · 범위 + 요약 칸", e < 1e-9 and M1.get("gcp", {}).get("n") == 3, "%.2e" % e)
    mj = json.loads((mv / "data/mesh.json").read_text(encoding="utf-8")); gj = json.loads((mv / "data/gs/gs.json").read_text(encoding="utf-8"))
    e = max(max(abs(mj["origin"][i] - O["mesh"]["origin"][i] - d1[i]), abs(gj["origin"][i] - O["gs"]["origin"][i] - d1[i])) for i in range(3))
    ok("(c) mesh.json · gs.json 원점 (조각 · 가우시안 = 원점 기준 상대)", e < 1e-9 and mj["tiles"] == O["mesh"]["tiles"] and gj["min"] == O["gs"]["min"], "%.2e" % e)
    e = max(max(abs(tfw(mv / r_)[4] - v[4] - d1[0]), abs(tfw(mv / r_)[5] - v[5] - d1[1]), max(abs(tfw(mv / r_)[i] - v[i]) for i in range(4)))
            for r_, v in O["tfw"].items())
    ok("(c) tfw 5 · 6번째 줄 (세 파일)", e < 1e-6, "%.2e" % e)
    dv, D1 = dem_vals(mv / "data/dem.js")
    D0 = rd_js(src / "data/dem.js")
    fin = all(np.array_equal(np.isfinite(dv[k]), np.isfinite(O["dem"][0][k])) for k in dv)
    e = max(float(np.nanmax(np.abs(dv[k] - O["dem"][0][k] - d1[2]))) for k in dv if np.isfinite(dv[k]).any())
    ok("(c) dem.js 칸 값 + dz (표고 절대값) · x0/y0 그대로 · 빈칸 그대로", fin and e < 1e-5 and D1["x0"] == D0["x0"] and D1["y0"] == D0["y0"]
       and D1.get("mtiles") == D0.get("mtiles"), "%.2e m" % e)
    T1 = tif(mv / "결과물/DTM.tif"); v0 = O["tif"] > -9998
    e = float(np.abs(T1[v0].astype(np.float64) - O["tif"][v0] - d1[2]).max())
    ok("(c) DTM.tif 칸 값 + dz · -9999 그대로", e < 1e-5 and np.all(T1[~v0] == -9999), "%.2e m" % e)
    c1 = json.loads((mv / "data/crop.json").read_text(encoding="utf-8"))["polygon"]
    n1 = json.loads((mv / "data/nonground.json").read_text(encoding="utf-8"))["polygons"]
    e = max(abs(c1[i][j] - O["crop"][i][j] - d1[j]) for i in range(4) for j in range(2))
    e = max(e, max(abs(n1[0][i][j] - O["ng"][0][i][j] - d1[j]) for i in range(4) for j in range(2)))
    ok("(c) 잘라내기 · 땅 아님 다각형", e < 1e-9, "%.2e" % e)
    G = json.loads((mv / "data/gcp.json").read_text(encoding="utf-8"))
    ok("(c) gcp.json 누적 = 이동 d", G["s"] == 1.0 and G["rot_deg"] == 0.0 and max(abs(G["t"][i] - d1[i]) for i in range(3)) < 1e-12, G["t"])
    info1 = (mv / "결과물/정보.txt").read_text(encoding="utf-8")
    ok("(c) 정보.txt GCP 한 줄 · 원점 줄", "GCP 보정: 점 3개" in info1 and ("H %.1f" % (O["map"]["origin"][2] + d1[2])) in info1)
    ok("(c) 백업 한 벌 (data/_gcp_backup)", (mv / "data/_gcp_backup/data/mapping.js").exists() and (mv / "data/_gcp_backup/_목록.json").exists())

    # 중간 실패 → 되돌림 (정보.txt 차례에서 일부러 실패 · mapping.js · tfw · dem.js · tif 는 이미 바뀐 뒤)
    s1 = snap(mv)
    keep = mapping.gcp_text
    mapping.gcp_text = lambda *_: (_ for _ in ()).throw(RuntimeError("시험용 실패"))
    try:
        rf = api.gcp_apply({"s": 1.0, "rot_deg": 0.0, "pivot": [0, 0, 0], "d": [5.0, 5.0, 1.0]})
    finally:
        mapping.gcp_text = keep
    s2 = snap(mv)
    ok("(c) 중간 실패 → 모든 파일 되돌림", rf.get("ok") is False and "되돌림" in rf.get("msg", "") and s2 == s1,
       "%s · 다른 파일 %s" % (rf, [k for k in s1 if s1.get(k) != s2.get(k)]))

    # ---------------------------------------------------------------- (d) 두 번 더 옮긴 뒤 gcp_clear → 원래 값
    d2 = [-1.5, 2.25, -0.4]
    r2 = api.gcp_apply({"s": 1.0, "rot_deg": 0.0, "pivot": [0, 0, 0], "d": d2, "n": 4, "rms0": 0.1, "rms1": 0.01})
    G = json.loads((mv / "data/gcp.json").read_text(encoding="utf-8"))
    ok("(d) 두 번째 이동 · 누적 = d1 + d2", r2.get("ok") and max(abs(G["t"][i] - d1[i] - d2[i]) for i in range(3)) < 1e-9, G["t"])
    rc = api.gcp_clear()
    ok("(d) gcp_clear → {ok, moved, d = −누적, fix: None}", rc.get("ok") and rc.get("moved") and rc.get("fix") is None
       and max(abs(rc["d"][i] + d1[i] + d2[i]) for i in range(3)) < 1e-9, rc)
    M2 = rd_js(mv / "data/mapping.js")
    e = max(max(abs(M2["origin"][i] - M0["origin"][i]) for i in range(3)), max(abs(M2["bbox"][i] - M0["bbox"][i]) for i in range(4)))
    mj = json.loads((mv / "data/mesh.json").read_text(encoding="utf-8")); gj = json.loads((mv / "data/gs/gs.json").read_text(encoding="utf-8"))
    e = max(e, max(max(abs(mj["origin"][i] - O["mesh"]["origin"][i]), abs(gj["origin"][i] - O["gs"]["origin"][i])) for i in range(3)))
    e = max(e, max(abs(tfw(mv / r_)[i] - v[i]) for r_, v in O["tfw"].items() for i in range(6)))
    c2 = json.loads((mv / "data/crop.json").read_text(encoding="utf-8"))["polygon"]
    e = max(e, max(abs(c2[i][j] - O["crop"][i][j]) for i in range(4) for j in range(2)))
    ok("(d) 원점 · 범위 · mesh · gs · tfw · 다각형 원래대로 (1e-6)", e < 1e-6 and "gcp" not in M2 and not (mv / "data/gcp.json").exists(), "%.2e" % e)
    dv, _ = dem_vals(mv / "data/dem.js")
    e1 = max(float(np.nanmax(np.abs(dv[k] - O["dem"][0][k]))) for k in dv if np.isfinite(dv[k]).any())
    T2 = tif(mv / "결과물/DTM.tif")
    e2 = float(np.abs(T2.astype(np.float64) - O["tif"]).max())
    ulp = float(np.spacing(np.float32(64.0)))         # 표고 32~64 m 칸 값은 고칠 때마다 float32 로 반올림 (세 번 · 1e-6 은 float32 로 불가)
    ok("(d) dem.js · DTM.tif 표고 원래대로 (float32 반올림 %.1e m 안)" % ulp, e1 <= ulp and e2 <= ulp, "dem %.2e · tif %.2e m" % (e1, e2))
    ok("(d) 정보.txt 원래 글 그대로", (mv / "결과물/정보.txt").read_text(encoding="utf-8") == O["info"])
    ok("(d) 보정 없을 때 gcp_clear = 보정 없음", api.gcp_clear() == {"ok": True, "msg": "보정 없음"})


if __name__ == "__main__":
    sys.exit(main())
