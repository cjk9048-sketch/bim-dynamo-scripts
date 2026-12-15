using Autodesk.AutoCAD.DatabaseServices;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;
using MapApp = Autodesk.Gis.Map.HostMapApplicationServices;
using MapConst = Autodesk.Gis.Map.Constants;
using Od = Autodesk.Gis.Map.ObjectData;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1211 «만들어진 급수관에도 OD 를 급수관자동이라는 이름으로 해서 속성정보를 입력 — 기존에 준 엑셀이나 SAA005.shp 의 dbf 를 참고 ·
///   관리번호는 자동 부여 · 나머지는 다 속성만 만들고 비워 · 단 상수관용도는 급수관 · 상수관번호에는 그 관의 모(母) 배수관 관리번호»]
/// 객체 자료(OD) 표 «급수관자동» — 프로그램이 만든 급수관(폴리선)마다 한 줄. 칸 = 급수관로(SAA005)의 속성 칸(참고자료\관망해석 필수 shp.xlsx).
/// 칸은 모두 글자. 채우는 칸 = 관리번호 · 상수관용도 · 상수관번호 + [JACK 1214] 지물부호(SAA005) · 구경 · 행정구역(그 급수관을 낸 계량기의 칸) — 나머지는 빈칸.
/// </summary>
internal static class ServiceOd
{
    internal const string Table = "급수관자동";
    // 칸 차례(바꾸면 옛 도면의 표와 어긋난다 — 뒤에만 덧붙일 것)
    private static readonly string[] Fields =
    {
        "지자체코드", "지물부호", "관리번호", "행정구역", "관리기관", "설치일자", "관재질", "상수관용도", "구경", "연장", "접합종류", "최저깊이", "최고깊이",
        "공사번호", "관라벨", "대장초기화", "상수관부호", "상수관번호", "블록부호", "블록번호", "광역구분", "변경일시", "블록명",
    };
    private const int FCode = 1, FId = 2, FDong = 3, FUse = 7, FDia = 8, FMain = 17;
    /// <summary>지물부호 — 급수관로.</summary>
    internal const string Code = "SAA005";
    private static bool _broken;

    /// <summary>표를 연다(없으면 만든다). 못 쓰면 null — 한 번 실패하면 이 실행 동안은 다시 안 해 본다.</summary>
    internal static Od.Table? Open(Database db)
    {
        if (_broken || PipeLog.Headless) return null;
        try
        {
            var doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null || doc.Database != db) return null;      // 지도 부품은 지금 도면만 다룬다
            var project = MapApp.Application.ActiveProject;
            var tables = project.ODTables;
            if (!tables.IsTableDefined(Table))
            {
                var defs = project.MapUtility.NewODFieldDefinitions();
                for (int i = 0; i < Fields.Length; i++) defs.Add(Fields[i], Fields[i], MapConst.DataType.Character, i);
                tables.Add(Table, defs, "프로그램이 만든 급수관(DH 관로)", true);
            }
            return tables[Table];
        }
        catch (System.Exception ex) { _broken = true; PipeLog.Line("[관망] 객체 자료(OD) «급수관자동» 표를 못 씀 — " + ex.Message); return null; }
    }

    /// <summary>급수관 하나에 한 줄 — 관리번호 · 상수관용도(급수관) · 상수관번호(모 배수관의 관리번호). 됐으면 true.</summary>
    /// <param name="dia">구경(그 급수관을 낸 계량기의 구경 칸 — 없으면 빈칸).</param>
    /// <param name="dong">행정구역(읍면동 — 그 계량기의 칸 · 없으면 빈칸).</param>
    internal static bool Put(Od.Table table, DBObject ent, string id, string mainId, string dia = "", string dong = "")
    {
        try
        {
            using var rec = Od.Record.Create();
            table.InitRecord(rec);
            for (int i = 0; i < Fields.Length && i < rec.Count; i++) rec[i].Assign(i == FId ? id : i == FUse ? "급수관" : i == FMain ? mainId : i == FCode ? Code : i == FDia ? dia : i == FDong ? dong : "");
            table.AddRecord(rec, ent);
            return true;
        }
        catch (System.Exception ex) { if (!_broken) PipeLog.Line("[관망] 객체 자료(OD) «급수관자동» 쓰기 — " + ex.Message); _broken = true; return false; }
    }
}
