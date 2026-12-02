using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DH.Pipe.Core.Draw;
using DH.Pipe.Core.Export;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Model3D;
using DH.Pipe.Core.Profile;
using DH.Pipe.Core.Quantity;
using DH.Pipe.Core.Section;
using CivilApp = Autodesk.Civil.ApplicationServices;
using CivilDb = Autodesk.Civil.DatabaseServices;
using CivilStyles = Autodesk.Civil.DatabaseServices.Styles;

namespace DH.Pipe.Civil;

/// <summary>
/// 묻지 않고 하는 일들(노선 만들기 · 종단 · 공법 · 그리기 · 엑셀 · 3D).
/// 명령(묻는 쪽)과 자가 시험이 같은 함수를 부른다. 못 하면 까닭을 적어 던진다.
/// </summary>
internal static partial class Ops
{
    /// <summary>한 노선의 계산 결과 한 벌.</summary>
    internal sealed class Calc
    {
        public Built B { get; set; } = new();
        public List<StationRow> Rows { get; set; } = new();
        public EarthTable Earth { get; set; } = new();
        public Summary Sum { get; set; } = new();
        public List<ProfileIssue> Issues { get; set; } = new();
        public List<ObstacleCheck> Obst { get; set; } = new();
        /// <summary>알림(원지반 범위 · 종단이 짧음 · 종단 곡선 …).</summary>
        public List<string> Notes => B.Notes;

        /// <summary>그릴 단면들(경계 측점은 전 · 후 두 장).</summary>
        public List<SectionResult> Sections()
        {
            var secs = new List<SectionResult>();
            foreach (var r in Rows)
            {
                secs.Add(r.Before);
                if (r.IsBreak) secs.Add(r.After);
            }
            return secs;
        }
    }

    /// <param name="built">이미 읽어 둔 자료(있으면 도면을 다시 읽지 않는다).</param>
    internal static Calc Compute(Database db, RouteData route, Built? built = null)
    {
        var b = built ?? RouteBuilder.Build(db, route);
        if (b.Ctx.Profile.IsEmpty) throw new InvalidOperationException("종단 없음 → [처음 종단]");
        var c = new Calc { B = b };
        double s0 = Math.Max(b.S0, b.Ctx.Profile.S0), s1 = Math.Min(b.S1, b.Ctx.Profile.S1);
        if (s1 - s0 < 0.5) throw new InvalidOperationException("종단이 노선과 안 겹침 → [처음 종단]");
        b.Ctx.Bore?.ResetCount();
        c.Rows = RouteEngine.BuildRows(b.Ctx, s0, s1);
        // 암선이 위층을 뚫고 올라온 자리는 눌러 내렸다 — 그 자리 수량은 덜 믿어야 한다(부지정지와 같은 알림)
        if (b.Ctx.Bore is { Fixed: > 0 } bore && !b.Notes.Any(n => n.StartsWith("지층 역전", StringComparison.Ordinal)))
            b.Notes.Add($"지층 역전 눌러 내림(최대 {bore.FixedMax:0.00} m) — 보링공 값 확인");
        int outside = c.Rows.Count(r => r.After.Messages.Contains(RouteEngine.OutsideStrata) || r.Before.Messages.Contains(RouteEngine.OutsideStrata));
        if (outside > 0) b.Notes.Add($"지층면 밖 측점 {outside}곳 — " + (route.Strata.Count > 0 ? "땅속 값으로 셈" : "토사로 셈"));
        c.Earth = EarthTable.Build(c.Rows, route.Std.DepthLimit);
        c.Sum = Summary.Build(b.Ctx, c.Rows, b.Ground);
        c.Issues = ProfileCheck.Run(b.Ctx.Profile, b.Ground, route);
        c.Obst = ProfileCheck.Obstacles(b.Ctx.Profile, b.Ground, route);
        return c;
    }

    /// <summary>평면 라벨의 확장 자료 이름 — 라벨마다 «열쇠 · 저절로 놓이는 자리»를 적어 둔다.</summary>
    internal const string LabelApp = "DH_PIPE_LBL";
}
