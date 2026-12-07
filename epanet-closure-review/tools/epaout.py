"""EPANET 2.2 이진 결과(.out) 판독기 + runepanet 실행 도우미."""
import struct, subprocess, os
import numpy as np

RUNEPANET = r"C:\Program Files (x86)\EPANET 2.2\runepanet.exe"
IDLEN = 32


def run(inp, rpt, out):
    r = subprocess.run([RUNEPANET, inp, rpt, out], capture_output=True)
    txt = (r.stdout + r.stderr).decode('cp949', 'replace')
    return r.returncode, txt


class Out:
    def __init__(self, path, enc='cp949'):
        b = open(path, 'rb').read()
        self.raw = b
        o = 0
        hdr = struct.unpack_from('<15i', b, o); o += 60
        (magic, ver, nN, nT, nL, nP, nV, qflag, tracenode, funits, punits,
         stats, rstart, rstep, dur) = hdr
        assert magic == 516114521, '결과 파일 머리 오류'
        self.nN, self.nT, self.nL, self.nP = nN, nT, nL, nP
        self.qflag, self.rstart, self.rstep, self.dur = qflag, rstart, rstep, dur
        o += 80 * 3 + 260 * 2 + 32 * 2
        dec = lambda s: s.split(b'\0', 1)[0].decode(enc, 'replace').strip()
        self.node_ids = [dec(b[o + i * IDLEN:o + (i + 1) * IDLEN]) for i in range(nN)]; o += nN * IDLEN
        self.link_ids = [dec(b[o + i * IDLEN:o + (i + 1) * IDLEN]) for i in range(nL)]; o += nL * IDLEN
        self.link_n1 = np.frombuffer(b, '<i4', nL, o) - 1; o += 4 * nL
        self.link_n2 = np.frombuffer(b, '<i4', nL, o) - 1; o += 4 * nL
        self.link_type = np.frombuffer(b, '<i4', nL, o); o += 4 * nL
        self.tank_idx = np.frombuffer(b, '<i4', nT, o) - 1; o += 4 * nT
        self.tank_area = np.frombuffer(b, '<f4', nT, o); o += 4 * nT
        self.elev = np.frombuffer(b, '<f4', nN, o); o += 4 * nN
        self.length = np.frombuffer(b, '<f4', nL, o); o += 4 * nL
        self.diam = np.frombuffer(b, '<f4', nL, o); o += 4 * nL
        # 에너지 구역
        o += nP * (4 + 6 * 4) + 4
        per_size = 4 * (4 * nN + 8 * nL)
        # 끝부분(epilog): 4 floats + 3 ints
        nper = struct.unpack_from('<i', b, len(b) - 12)[0]
        self.nper = nper
        self.node = np.zeros((nper, 4, nN), 'f4')
        self.link = np.zeros((nper, 8, nL), 'f4')
        for k in range(nper):
            arr = np.frombuffer(b, '<f4', 4 * nN + 8 * nL, o)
            self.node[k] = arr[:4 * nN].reshape(4, nN)
            self.link[k] = arr[4 * nN:].reshape(8, nL)
            o += per_size
        self.warn = struct.unpack_from('<i', b, len(b) - 8)[0]
        self.nidx = {s: i for i, s in enumerate(self.node_ids)}
        self.lidx = {s: i for i, s in enumerate(self.link_ids)}
        self.times = [rstart + k * rstep for k in range(nper)]
        del self.raw

    # 변수: 절점 0수요 1수두 2압력 3수질 / 관로 0유량 1유속 2손실 3수질 4상태 5설정 6반응 7마찰
    def demand(self, nid): return self.node[:, 0, self.nidx[nid]]
    def head(self, nid): return self.node[:, 1, self.nidx[nid]]
    def pressure(self, nid): return self.node[:, 2, self.nidx[nid]]
    def flow(self, lid): return self.link[:, 0, self.lidx[lid]]
    def status(self, lid): return self.link[:, 4, self.lidx[lid]]
