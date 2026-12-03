// DH 관로 — EPANET 해석 도우미(32비트).
// 쓰기: DH.Pipe.Epanet.exe <입력.inp> <결과.txt>            — 정상 상태 한 번(옛 방식 · 값은 글로)
//       DH.Pipe.Epanet.exe <입력.inp> <결과.txt> <결과.out>  — EPANET 과 같은 차례(수리 → 수질 → 보고)로 풀고 이진 결과 파일을 남긴다(시간 모의 · 수질)            — 정상 상태 한 번(옛 방식 · 값은 글로)
//       DH.Pipe.Epanet.exe <입력.inp> <결과.txt> <결과.out>  — EPANET 과 같은 차례(수리 → 수질 → 보고)로 풀고 이진 결과 파일을 남긴다(시간 모의 · 수질)
// 결과 글(UTF-8 · 탭 구분): «N 절점 수두 압력 수요» · «L 관 유량 유속 손실수두» · «W 경고» · «E 오류» · 끝에 «OK».
using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

static class Program
{
    const string Dll = "epanet2.dll";
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)] static extern int ENopen(string inp, string rpt, string outf);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int ENsolveH();
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int ENclose();
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int ENsolveQ();
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int ENreport();
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int ENgetcount(int obj, out int n);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int ENgetnodevalue(int i, int prop, out float v);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int ENgetlinkvalue(int i, int prop, out float v);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)] static extern int ENgetnodeid(int i, StringBuilder id);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)] static extern int ENgetlinkid(int i, StringBuilder id);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)] static extern int ENgeterror(int code, StringBuilder msg, int len);

    // EPANET 상수: 개수(절점 0 · 링크 2) · 절점 값(수요 9 · 수두 10 · 압력 11) · 링크 값(유량 8 · 유속 9 · 손실 10)
    static int Main(string[] a)
    {
        if (a.Length < 2) { Console.Error.WriteLine("usage: DH.Pipe.Epanet <inp> <out>"); return 2; }
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        int code = 0;
        try
        {
            bool full = a.Length >= 3;
            int e = ENopen(a[0], Path.ChangeExtension(a[1], ".rpt"), full ? a[2] : "");
            if (e > 100) { sb.Append("E\t").Append(Msg(e)).Append('\n'); code = 1; }
            else if (full)
            {
                // EPANET 의 명령줄 프로그램과 같은 차례: 수리 해석 → 수질 해석(수질이 없으면 수리 결과만 옮겨 적는다) → 보고서
                if (e > 0) sb.Append("W\t").Append(Msg(e)).Append('\n');
                e = ENsolveH();
                if (e > 100) { sb.Append("E\t").Append(Msg(e)).Append('\n'); code = 1; }
                else
                {
                    if (e > 0) sb.Append("W\t").Append(Msg(e)).Append('\n');
                    e = ENsolveQ();
                    if (e > 100) { sb.Append("E\t").Append(Msg(e)).Append('\n'); code = 1; }
                    else
                    {
                        if (e > 0) sb.Append("W\t").Append(Msg(e)).Append('\n');
                        e = ENreport();
                        if (e > 100) sb.Append("W\t").Append(Msg(e)).Append('\n');
                        sb.Append("OK\t1\n");
                    }
                }
            }
            else
            {
                if (e > 0) sb.Append("W\t").Append(Msg(e)).Append('\n');
                e = ENsolveH();
                if (e > 100) { sb.Append("E\t").Append(Msg(e)).Append('\n'); code = 1; }
                else
                {
                    if (e > 0) sb.Append("W\t").Append(Msg(e)).Append('\n');
                    ENgetcount(0, out int nn); ENgetcount(2, out int nl);
                    for (int i = 1; i <= nn; i++)
                    {
                        var id = new StringBuilder(64); ENgetnodeid(i, id);
                        ENgetnodevalue(i, 10, out float head); ENgetnodevalue(i, 11, out float pr); ENgetnodevalue(i, 9, out float dm);
                        sb.Append("N\t").Append(id).Append('\t').Append(head.ToString("R", inv)).Append('\t').Append(pr.ToString("R", inv)).Append('\t').Append(dm.ToString("R", inv)).Append('\n');
                    }
                    for (int i = 1; i <= nl; i++)
                    {
                        var id = new StringBuilder(64); ENgetlinkid(i, id);
                        ENgetlinkvalue(i, 8, out float q); ENgetlinkvalue(i, 9, out float v); ENgetlinkvalue(i, 10, out float hl);
                        sb.Append("L\t").Append(id).Append('\t').Append(q.ToString("R", inv)).Append('\t').Append(v.ToString("R", inv)).Append('\t').Append(hl.ToString("R", inv)).Append('\n');
                    }
                    sb.Append("OK\t1\n");
                }
            }
            try { ENclose(); } catch { }
        }
        catch (Exception ex) { sb.Append("E\t").Append(ex.GetType().Name).Append(": ").Append(ex.Message.Replace('\n', ' ').Replace('\t', ' ')).Append('\n'); code = 3; }
        File.WriteAllText(a[1], sb.ToString(), new UTF8Encoding(false));
        return code;
    }

    static string Msg(int code)
    {
        var m = new StringBuilder(256);
        try { ENgeterror(code, m, 255); } catch { }
        return ("EPANET " + code + " " + m).Trim().Replace('\t', ' ').Replace('\n', ' ');
    }
}
