using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DH.Pipe.Core.Hydro;

/// <summary>
/// ★[JACK 1203 «전체적으로 EPANET 하고 똑같이»] EPANET 엔진이 쓰는 이진 결과 파일(.out) 읽기 — EPANET 화면 프로그램이 결과를 읽는 바로 그 파일.
/// 시간(보고 시각)마다 절점 4값(수요 · 수두 · 압력 · 수질) · 선 8값(유량 · 유속 · 손실 · 수질 · 상태 · 설정 · 반응률 · 마찰계수),
/// 펌프마다 에너지 6값, 끝에 반응률 평균 4값. 꼴은 EPANET 2.2 사용 설명서 «Output File Format».
/// 손실: 관 = 단위 손실(m/km) · 펌프 · 밸브 = 손실 수두(m) — 엔진이 그렇게 적는다.
/// </summary>
public sealed class EpaOutFile
{
    public const int Magic = 516114521;
    public int NodeCount, TankCount, LinkCount, PumpCount, ValveCount;
    /// <summary>수질: 0 없음 · 1 화학 물질 · 2 체류 시간 · 3 추적.</summary>
    public int QualityKind;
    public int FlowUnits, PressureUnits;
    public int ReportStart, ReportStep, Duration;       // 초
    public int Periods;
    public bool Warnings;
    public string[] NodeIds = Array.Empty<string>(), LinkIds = Array.Empty<string>();
    public int[] LinkTypes = Array.Empty<int>();
    public string ChemName = "", ChemUnits = "";

    /// <summary>펌프 에너지: 선 번호(1부터) · 가동률(%) · 평균 효율(%) · 유량당 전력(kWh/㎥) · 평균 전력(kW) · 최대 전력(kW) · 하루 비용.</summary>
    public sealed record PumpEnergy(int Link, double Utilization, double Efficiency, double KwhPerFlow, double AvgKw, double PeakKw, double CostPerDay);
    public List<PumpEnergy> Energy { get; } = new();
    public double DemandCharge;
    /// <summary>평균 반응률: 관 안 · 관 벽 · 탱크 · 공급원 유입.</summary>
    public double[] Reaction = new double[4];

    // 값: [시간][값 종류][객체]
    private float[][][] _node = Array.Empty<float[][]>(), _link = Array.Empty<float[][]>();
    public const int NDemand = 0, NHead = 1, NPressure = 2, NQuality = 3;
    public const int LFlow = 0, LVelocity = 1, LHeadloss = 2, LQuality = 3, LStatus = 4, LSetting = 5, LReaction = 6, LFriction = 7;

    private Dictionary<string, int>? _nodeIx, _linkIx;
    public int NodeIndex(string id) { _nodeIx ??= Index(NodeIds); return _nodeIx.TryGetValue(id, out int i) ? i : -1; }
    public int LinkIndex(string id) { _linkIx ??= Index(LinkIds); return _linkIx.TryGetValue(id, out int i) ? i : -1; }
    private static Dictionary<string, int> Index(string[] ids) { var d = new Dictionary<string, int>(); for (int i = 0; i < ids.Length; i++) d[ids[i]] = i; return d; }

    public float Node(int period, int kind, int index) => _node[period][kind][index];
    public float Link(int period, int kind, int index) => _link[period][kind][index];
    /// <summary>그 보고 시각(초).</summary>
    public int TimeOf(int period) => ReportStart + period * ReportStep;

    public static EpaOutFile Read(string path)
    {
        using var fs = File.OpenRead(path);
        using var r = new BinaryReader(fs);
        var f = new EpaOutFile();
        if (fs.Length < 15 * 4 + 12) throw new InvalidDataException("결과 파일이 너무 짧음");
        // 꼬리: 보고 시각 수 · 경고 · 표식
        fs.Seek(-12, SeekOrigin.End);
        f.Periods = r.ReadInt32(); f.Warnings = r.ReadInt32() != 0;
        if (r.ReadInt32() != Magic) throw new InvalidDataException("EPANET 결과 파일이 아님(끝 표식)");
        fs.Seek(0, SeekOrigin.Begin);
        if (r.ReadInt32() != Magic) throw new InvalidDataException("EPANET 결과 파일이 아님(앞 표식)");
        r.ReadInt32();                                   // 판
        f.NodeCount = r.ReadInt32(); f.TankCount = r.ReadInt32(); f.LinkCount = r.ReadInt32(); f.PumpCount = r.ReadInt32(); f.ValveCount = r.ReadInt32();
        f.QualityKind = r.ReadInt32(); r.ReadInt32();    // 추적 절점
        f.FlowUnits = r.ReadInt32(); f.PressureUnits = r.ReadInt32(); r.ReadInt32();    // 통계 종류
        f.ReportStart = r.ReadInt32(); f.ReportStep = r.ReadInt32(); f.Duration = r.ReadInt32();
        fs.Seek(3 * 80 + 2 * 260, SeekOrigin.Current);  // 제목 3줄 · 입력 · 보고 파일 이름
        f.ChemName = Text(r.ReadBytes(32)); f.ChemUnits = Text(r.ReadBytes(32));
        f.NodeIds = new string[f.NodeCount]; for (int i = 0; i < f.NodeCount; i++) f.NodeIds[i] = Text(r.ReadBytes(32));
        f.LinkIds = new string[f.LinkCount]; for (int i = 0; i < f.LinkCount; i++) f.LinkIds[i] = Text(r.ReadBytes(32));
        fs.Seek(8L * f.LinkCount, SeekOrigin.Current);  // 선의 앞 · 뒤 절점 번호
        f.LinkTypes = new int[f.LinkCount]; for (int i = 0; i < f.LinkCount; i++) f.LinkTypes[i] = r.ReadInt32();
        fs.Seek(8L * f.TankCount + 4L * f.NodeCount + 8L * f.LinkCount, SeekOrigin.Current);   // 탱크 번호 · 단면적 · 절점 표고 · 선 길이 · 지름
        for (int i = 0; i < f.PumpCount; i++)
            f.Energy.Add(new PumpEnergy(r.ReadInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
        f.DemandCharge = r.ReadSingle();
        long per = 4L * (4 * f.NodeCount + 8 * f.LinkCount);
        long left = fs.Length - fs.Position - 28;        // 꼬리 = 반응률 4 + 정수 3
        if (per > 0 && f.Periods * per > left) f.Periods = (int)(left / per);
        if (f.Periods < 0) f.Periods = 0;
        f._node = new float[f.Periods][][]; f._link = new float[f.Periods][][];
        for (int t = 0; t < f.Periods; t++)
        {
            f._node[t] = new float[4][]; f._link[t] = new float[8][];
            for (int k = 0; k < 4; k++) f._node[t][k] = Floats(r, f.NodeCount);
            for (int k = 0; k < 8; k++) f._link[t][k] = Floats(r, f.LinkCount);
        }
        if (fs.Length - fs.Position >= 28) for (int i = 0; i < 4; i++) f.Reaction[i] = r.ReadSingle();
        return f;
    }

    private static float[] Floats(BinaryReader r, int n)
    {
        var bytes = r.ReadBytes(n * 4);
        var a = new float[n];
        Buffer.BlockCopy(bytes, 0, a, 0, Math.Min(bytes.Length, n * 4));
        return a;
    }

    private static string Text(byte[] b)
    {
        int n = Array.IndexOf(b, (byte)0);
        return HydroRunner.InpEncoding().GetString(b, 0, n < 0 ? b.Length : n).Trim();      // 이름은 엔진에 넘긴 INP 와 같은 글자표(한글 이름)
    }

    /// <summary>시각(초) → «시:분»(EPANET 의 Time 목록과 같은 꼴 — 0:00 · 1:00 …).</summary>
    public static string Clock(int seconds) => $"{seconds / 3600}:{seconds % 3600 / 60:00}";
}
