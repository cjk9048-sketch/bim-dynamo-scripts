"""inp 해석(CP949): 절점 · 관로 정보와 설명(주석)."""
import re


def parse(path, enc='cp949'):
    nodes, links = {}, {}
    sec = None
    with open(path, 'r', encoding=enc, errors='replace') as f:
        for line in f:
            s = line.strip()
            if not s:
                continue
            if s.startswith('['):
                sec = s.upper()
                continue
            if s.startswith(';'):
                continue
            body, _, cmt = line.partition(';')
            t = body.split()
            if not t:
                continue
            cmt = cmt.strip().strip('"').strip()
            if sec == '[JUNCTIONS]':
                nodes[t[0]] = dict(kind='절점', elev=float(t[1]), base=float(t[2]) if len(t) > 2 else 0.0,
                                   pat=t[3] if len(t) > 3 else '', desc=cmt)
            elif sec == '[RESERVOIRS]':
                nodes[t[0]] = dict(kind='저수지', elev=float(t[1]), base=0.0, pat=t[2] if len(t) > 2 else '', desc=cmt)
            elif sec == '[TANKS]':
                nodes[t[0]] = dict(kind='배수지', elev=float(t[1]), base=0.0, pat='', desc=cmt,
                                   init=float(t[2]), minl=float(t[3]), maxl=float(t[4]))
            elif sec == '[PIPES]':
                links[t[0]] = dict(kind='관로', n1=t[1], n2=t[2], length=float(t[3]), diam=float(t[4]),
                                   c=float(t[5]), status=t[7] if len(t) > 7 else 'OPEN', desc=cmt)
            elif sec == '[PUMPS]':
                links[t[0]] = dict(kind='펌프', n1=t[1], n2=t[2], desc=cmt, diam=0.0, length=0.0)
            elif sec == '[VALVES]':
                links[t[0]] = dict(kind='밸브', n1=t[1], n2=t[2], diam=float(t[3]), vtype=t[4],
                                   setting=t[5] if len(t) > 5 else '', desc=cmt, length=0.0)
    return nodes, links
