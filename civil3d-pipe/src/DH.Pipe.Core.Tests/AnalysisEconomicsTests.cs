using System.Text;
using DH.Pipe.Core.Hydro.Analysis;
using Xunit;

namespace DH.Pipe.Core.Tests;

public class AnalysisEconomicsTests
{
    // 시험용 단가 — 꾸민 숫자(실제 표준단가가 아님)
    private const string BaseCsv =
        "구분,관종,관경mm,항목,값,단위,기준연월,출처,비고\r\n" +
        "관로공사,DCIP,150,토사/직접비,100000,원/m,2020-01,시험 출처 가,\r\n" +
        "관로공사,DCIP,200,토사/직접비,140000,원/m,2020-01,시험 출처 가,\r\n" +
        "관로공사,DCIP,150,토사/간접비,20000,원/m,2020-01,시험 출처 가,\r\n" +
        "관로공사,DCIP,200,토사/간접비,30000,원/m,2020-01,시험 출처 가,\r\n" +
        "지수,,,건설공사비지수,100,,2020-01,시험 지수,\r\n" +
        "지수,,,건설공사비지수,125.3,,2025-01,시험 지수,\r\n";

    /// <summary>처음 값 표의 지수 배수 2014(연평균 84.20) → 2026-10(139.16 잠정 · 표의 가장 늦은 달 = 기본 «지금») = 1.652732.</summary>
    private const double F = 139.16 / 84.20;

    [Fact]
    public void CRF_와_현가계수_손셈()
    {
        // r 0.1 · N 2 → CRF = 0.1 × 1.21 ÷ 0.21 = 0.576190… · 현가계수 = 1/1.1 + 1/1.21 = 1.735537…
        Assert.Equal(0.1 * 1.21 / 0.21, Economics.Crf(0.1, 2), 12);
        Assert.Equal(1 / 1.1 + 1 / 1.21, Economics.PvFactor(0.1, 2), 12);
        Assert.Equal(0.061391542908593, Economics.Crf(0.045, 30), 12);
        Assert.Equal(0.1, Economics.Crf(0, 10), 12);
        Assert.Equal(0, Economics.Crf(0.05, 0));
    }

    [Fact]
    public void 현재가치와_연간균등비_손셈_재투자_포함()
    {
        // r 0.1 · N 2 · 재투자 1년마다(끝 해 빼고 → 1년차 한 번) · 공사비 100 · 설비비 10 · 연비용 50 · 관 내용연수 2년(= 기간 → 잔존가치 0)
        //   PV = 100 + 10 + 10/1.1 + 50/1.1 + 50/1.21 = 205.8678 · 연간균등비 = PV × CRF = 118.6190
        var e = Economics.Evaluate(100, 10, 50, new EconParams { DiscountRate = 0.1, Years = 2, ReinvestEveryYears = 1, PipeLifeYears = 2 });
        Assert.Equal(205.86776859504135, e.PresentValueWon, 9);
        Assert.Equal(118.61904761904756, e.AnnualEquivalentWon, 9);
        Assert.Equal(new[] { 1 }, e.ReinvestYears);
        Assert.Equal(0, e.SalvagePvWon);
        // 재투자 · 잔존가치 없으면 연간균등비 = 공사비 × CRF + 연비용
        var f = Economics.Evaluate(100, 0, 50, new EconParams { DiscountRate = 0.1, Years = 2, PipeLifeYears = 2 });
        Assert.Equal(100 * Economics.Crf(0.1, 2) + 50, f.AnnualEquivalentWon, 9);
        // 처음 값(0.045 · 30년 · 15년 재투자 · 관 내용연수 30년): 15년차 한 번(30년차는 분석 끝이라 뺌) · 잔존가치 0
        var g = Economics.Evaluate(1.0e9, 2.0e8, 6.0e7);
        Assert.Equal(new[] { 15 }, g.ReinvestYears);
        Assert.Equal(0, g.SalvagePvWon);
        Assert.Equal(2280677401.120485, g.PresentValueWon, 2);
        Assert.Equal(140014304.53154707, g.AnnualEquivalentWon, 2);
    }

    [Fact]
    public void 관_내용연수가_분석_기간보다_길면_정액_잔존가치를_끝_해에_할인해_뺀다()
    {
        // 공사비 10억 · 내용연수 40년 · 분석 30년 · r 0.045 → 잔존 10억 × 10/40 = 2.5억 ÷ 1.045^30 = 66,750,003.9
        var e = Economics.Evaluate(1.0e9, 0, 0, new EconParams { PipeLifeYears = 40 });
        Assert.Equal(2.5e8 / Math.Pow(1.045, 30), e.SalvagePvWon, 3);
        Assert.Equal(66750003.88, e.SalvagePvWon, 1);
        Assert.Equal(1.0e9 - e.SalvagePvWon, e.PresentValueWon, 3);
        // 내용연수가 짧으면 잔존가치 0 + 알림(관 재투자는 셈 안 함)
        var s = Economics.Evaluate(1.0e9, 0, 0, new EconParams { PipeLifeYears = 20 });
        Assert.Equal(0, s.SalvagePvWon);
        Assert.Contains(s.Warnings, w => w.Contains("내용연수(20년)"));
    }

    [Fact]
    public void 경제성_경계_기간_0_할인율_잘못_음수_비용_NaN()
    {
        var e = Economics.Evaluate(100, 0, 10, new EconParams { Years = 0, DiscountRate = -2 });
        Assert.Equal(1, e.Years);
        Assert.Equal(0.045, e.DiscountRate);
        Assert.Equal(2, e.Warnings.Count);
        Assert.Contains(Economics.Evaluate(-1, 0, 0).Warnings, w => w.Contains("음수"));
        Assert.Empty(Economics.Evaluate(0, 0, 0).ReinvestYears);
        var n = Economics.Evaluate(double.NaN, 0, double.PositiveInfinity);
        Assert.Equal(0, n.PresentValueWon);
        Assert.Equal(2, n.Warnings.Count(w => w.Contains("숫자가 아님")));
    }

    [Fact]
    public void 대안_비교는_기준_만족과_단가_있음_가운데_연간균등비로_순위를_매긴다()
    {
        var alts = new[]
        {
            new Alternative { Name = "가압장", ConstructionWon = 3e8, EquipmentWon = 2e8, AnnualPowerWon = 1.2e8, AnnualMaintenanceWon = 2e7 },
            new Alternative { Name = "관경 키움", ConstructionWon = 1e9, AnnualPowerWon = 5e7, AnnualMaintenanceWon = 1e7 },
            new Alternative { Name = "단가 없음", ConstructionWon = null, AnnualPowerWon = 1 },
            new Alternative { Name = "기준 불만족", ConstructionWon = 1, MeetsCriteria = false },
        };
        var t = Economics.Compare(alts);
        Assert.Equal(new[] { "가압장", "관경 키움", "단가 없음", "기준 불만족" }, t.Rows.Select(r => r.Name).ToArray());
        // 관경 키움: 1e9 × 0.0613915 + 6e7 = 121,391,543 · 가압장은 연비용이 커서 더 비쌈
        Assert.Equal(1e9 * Economics.Crf(0.045, 30) + 6e7, t.Rows[1].AnnualEquivalentWon!.Value, 3);
        Assert.Equal(1, t.Rows[1].Rank);
        Assert.Equal(2, t.Rows[0].Rank);
        Assert.Null(t.Rows[2].Rank);
        Assert.Null(t.Rows[2].PresentValueWon);
        Assert.Contains("단가 없음", t.Rows[2].Note);
        Assert.Null(t.Rows[3].Rank);
        Assert.NotNull(t.Rows[3].AnnualEquivalentWon);
        Assert.Contains("기준 불만족", t.Rows[3].Note);
        Assert.Contains(Economics.Compare(Array.Empty<Alternative>()).Warnings, w => w.Contains("대안 없음"));
    }

    [Fact]
    public void 단가표_CSV_읽기_쓰기_왕복_따옴표_한글_빈_관경_수식_막음_L12()
    {
        var t = PriceTable.Parse(BaseCsv + "포장복구,,,\"아스팔트, 표층\",35000,원/㎡,2025-01,\"시험 \"\"출처\"\"\",\"여러\r\n줄 비고\"\r\n"
            + "포장복구,,,=1+2,1,-,,@출처,-메모\r\n");
        Assert.Equal(8, t.Rows.Count);
        var pave = t.Rows[6];
        Assert.Equal("아스팔트, 표층", pave.Item);
        Assert.Null(pave.DiaMm);
        Assert.Equal("시험 \"출처\"", pave.Source);
        Assert.Equal("여러\r\n줄 비고", pave.Note);
        Assert.Equal(PriceTable.OriginUser, pave.Origin);
        // 엑셀 수식이 되는 칸은 앞에 ' 를 붙여 쓰고 읽을 때 뗀다(단위 «-» 하나는 그대로)
        string csv = t.ToCsv();
        Assert.Contains("'=1+2", csv);
        Assert.Contains("'@출처", csv);
        Assert.Contains("'-메모", csv);
        Assert.Contains(",-,", csv);
        string dir = Path.Combine(Path.GetTempPath(), "dh_price_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string f = Path.Combine(dir, "단가.csv");
            t.Write(f);
            var back = PriceTable.Read(f);
            Assert.Equal(t.Rows.Count, back.Rows.Count);
            for (int i = 0; i < t.Rows.Count; i++) Assert.Equal(t.Rows[i], back.Rows[i]);
            Assert.Equal("=1+2", back.Rows[7].Item);
            Assert.Empty(back.Warnings);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void 단가표_칸_차례가_달라도_머리로_읽고_못_읽는_줄은_알린다_머리_없는_글의_BOM_L13()
    {
        var t = PriceTable.Parse("값,구분,항목,관경mm,관종\n5000,관로공사,토사/직접비,100,PE\nabc,관로공사,x,100,PE\n1,,빈 구분,,\n7000,관로공사,토사/직접비,100,pe\n");
        var r = Assert.Single(t.Rows);
        Assert.Equal(7000, r.Value);                // 같은 키(관종 대소문자 무시) → 뒤의 줄
        Assert.Equal(100, r.DiaMm);
        Assert.Equal("pe", r.Material);
        Assert.Contains(t.Warnings, w => w.Contains("못 읽은 줄 2개"));
        Assert.Contains(t.Warnings, w => w.Contains("두 번"));
        // 머리 줄 없는 글 맨 앞의 BOM 은 떼고 첫 구분을 읽는다
        var b = PriceTable.Parse("﻿관로공사,DCIP,150,토사/직접비,100000\n");
        Assert.Equal("관로공사", Assert.Single(b.Rows).Kind);
    }

    [Fact]
    public void 단가표_파일_글자표_BOM_UTF8_CP949_를_읽고_깨지면_알린다_M1()
    {
        string text = "구분,관종,관경mm,항목,값,단위,기준연월,출처,비고\r\n관로공사,DCIP,150,토사/직접비,100000,원/m,2025-01,시험,\r\n";
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        string dir = Path.Combine(Path.GetTempPath(), "dh_enc_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            foreach (var (name, enc, cp949) in new[]
            {
                ("cp949.csv", Encoding.GetEncoding(949), true),           // 한국어 엑셀 «CSV(쉼표로 분리)»
                ("utf8.csv", (Encoding)new UTF8Encoding(false), false),
                ("utf8bom.csv", new UTF8Encoding(true), false),
                ("utf16.csv", Encoding.Unicode, false),
            })
            {
                string f = Path.Combine(dir, name);
                File.WriteAllText(f, text, enc);
                var t = PriceTable.Read(f);
                var row = Assert.Single(t.Rows);
                Assert.Equal("관로공사", row.Kind);
                Assert.Equal(100000, t.Quote("관로공사", "DCIP", "토사/직접비", 150, "")!.Value);
                Assert.Equal(cp949, t.Warnings.Any(w => w.Contains("CP949")));
            }
        }
        finally { Directory.Delete(dir, true); }
        // 머리 줄을 못 찾았는데 깨진 글자 → 글자표 확인
        var broken = PriceTable.Parse("��,�,값\n");
        Assert.Contains(broken.Warnings, w => w.Contains("글자표 확인"));
    }

    [Fact]
    public void 처음_값_표는_내장_자원이고_경고_없이_읽히고_왕복된다_E9()
    {
        var d = PriceTable.Defaults();
        Assert.Empty(d.Warnings);
        Assert.Equal(327, d.Rows.Count);
        Assert.All(d.Rows, r => Assert.Equal(PriceTable.OriginDefault, r.Origin));
        Assert.Equal(44, d.Rows.Count(r => r.Kind == "관로공사"));
        Assert.Equal(23, d.Rows.Count(r => r.Kind == "지수"));            // 연평균 2014~2018 · 2020~2025(11) + 달 12(2018-12 · 2019-01 더함)
        Assert.Equal(16, d.Rows.Count(r => r.Kind == "지수(참고)"));
        Assert.Equal(84, d.Rows.Count(r => r.Kind == "시간대"));
        Assert.Contains(d.Rows, r => r.Kind.EndsWith("(참고)"));
        Assert.Equal("2026-10", d.LatestIndexYm());
        Assert.Equal(84.20, d.IndexAt("2014"));
        Assert.Equal(new[] { "ASP포장", "콘크리트포장", "비포장" }, d.Grounds());
        Assert.Equal(8, d.Grades().Count);
        // 내보내기 → 다시 읽기 → 같은 줄(«(참고)» 줄까지)
        var back = PriceTable.Parse(d.ToCsv(), PriceTable.OriginDefault);
        Assert.Empty(back.Warnings);
        Assert.Equal(d.Rows, back.Rows);
        // «(참고)» 구분은 셈에 안 쓴다 — 관로공사 단가는 관로공사 줄에서만
        Assert.Equal("관로공사", d.Quote("관로공사", "", "ASP포장/개략공사비", 300, "")!.Rows[0].Kind);
    }

    [Fact]
    public void 사용자_표가_같은_키로_덮는다()
    {
        var basis = PriceTable.Parse(BaseCsv, PriceTable.OriginDefault);
        var user = PriceTable.Parse("구분,관종,관경mm,항목,값,단위,기준연월,출처,비고\n관로공사,dcip,200,토사/직접비,150000,원/m,2025-06,사용자 견적,\n관로공사,DCIP,250,토사/직접비,175000,원/m,2025-06,사용자 견적,\n");
        Assert.Equal(327, PriceTable.Merge(PriceTable.Defaults(), new PriceTable()).Rows.Count);
        var m = PriceTable.Merge(basis, user);
        Assert.Equal(7, m.Rows.Count);
        var d200 = m.Rows.Single(r => r.DiaMm == 200 && r.Item == "토사/직접비");
        Assert.Equal(150000, d200.Value);
        Assert.Equal(PriceTable.OriginUser, d200.Origin);
        Assert.True(d200.Overrode);
        Assert.False(d200.ValueOnlyEdit);
        Assert.Equal("사용자 견적", d200.Source);
        var d150 = m.Rows.Single(r => r.DiaMm == 150 && r.Item == "토사/직접비");
        Assert.Equal(PriceTable.OriginDefault, d150.Origin);
        var d250 = m.Rows.Single(r => r.DiaMm == 250);
        Assert.False(d250.Overrode);
        Assert.Equal(PriceTable.OriginUser, d250.Origin);
        Assert.Equal(1, m.Rows.IndexOf(d200));                    // 덮은 줄은 제자리
    }

    [Fact]
    public void 내보낸_표를_그대로_넣으면_처음_값이고_값만_고친_줄은_알리되_기준연월대로_보정한다_M2_N3()
    {
        var basis = PriceTable.Parse(BaseCsv, PriceTable.OriginDefault);
        var same = PriceTable.Merge(basis, PriceTable.Parse(basis.ToCsv()));
        Assert.All(same.Rows, r => { Assert.Equal(PriceTable.OriginDefault, r.Origin); Assert.False(r.Overrode); });
        Assert.DoesNotContain(same.Warnings, w => w.Contains("출처 · 기준연월 확인"));
        // D200 만 140000 → 150000 (출처 · 기준연월은 처음 값 그대로)
        var m = PriceTable.Merge(basis, PriceTable.Parse(basis.ToCsv().Replace(",140000,", ",150000,")));
        Assert.Equal(PriceTable.OriginDefault, m.Rows.Single(r => r.DiaMm == 150 && r.Item == "토사/직접비").Origin);
        var d200 = m.Rows.Single(r => r.DiaMm == 200 && r.Item == "토사/직접비");
        Assert.True(d200.ValueOnlyEdit);
        Assert.Equal(PriceTable.OriginUser, d200.Origin);
        Assert.Contains(m.Warnings, w => w.Contains("기준연월도 지금으로 고치세요") && w.Contains("1개"));
        // N3: 기준연월 칸(2020-01)대로 보정 — 150,000 × 1.253 = 187,950 · 안 고친 D150 도 보정
        var q = m.Quote("관로공사", "DCIP", "토사/직접비", 200, "2025-01")!;
        Assert.Equal(187950, q.Value, 6);
        Assert.Contains("지수 보정 2020-01 → 2025-01", q.Note);
        Assert.Equal(125300, m.Quote("관로공사", "DCIP", "토사/직접비", 150, "2025-01")!.Value, 6);
        // 합치기를 안 하고 고친 CSV 만 써도 같은 값 · 보간도 두 줄 다 보정한 값 사이(175 → (125,300 + 187,950) ÷ 2)
        var alone = PriceTable.Parse(basis.ToCsv().Replace(",140000,", ",150000,"));
        Assert.Equal(q.Value, alone.Quote("관로공사", "DCIP", "토사/직접비", 200, "2025-01")!.Value, 6);
        Assert.Equal((125300 + 187950) / 2.0, m.Quote("관로공사", "DCIP", "토사/직접비", 175, "2025-01")!.Value, 6);
        Assert.Equal(m.Quote("관로공사", "DCIP", "토사/직접비", 175, "2025-01")!.Value, alone.Quote("관로공사", "DCIP", "토사/직접비", 175, "2025-01")!.Value, 6);
        // 값과 기준연월을 함께 고치면(지금 값) 보정 없음 · 알림 없음
        var both = PriceTable.Merge(basis, PriceTable.Parse(basis.ToCsv().Replace("140000,원/m,2020-01", "150000,원/m,2025-01")));
        Assert.Equal(150000, both.Quote("관로공사", "DCIP", "토사/직접비", 200, "2025-01")!.Value, 6);
        Assert.DoesNotContain(both.Warnings, w => w.Contains("기준연월도 지금으로"));
    }

    [Fact]
    public void 관경_보간은_두_관경_사이_선형이고_보간_표시와_출처를_남긴다()
    {
        var t = PriceTable.Parse(BaseCsv, PriceTable.OriginDefault);
        var exact = t.Quote("관로공사", "DCIP", "토사/직접비", 150, "")!;
        Assert.Equal("표", exact.How);
        Assert.Equal(100000, exact.Value);
        Assert.Equal(100000, exact.Won);
        // 손셈: 150 → 100,000 · 200 → 140,000 → 175 = 120,000
        var mid = t.Quote("관로공사", "DCIP", "토사/직접비", 175, "")!;
        Assert.Equal("보간", mid.How);
        Assert.True(mid.Interpolated);
        Assert.Equal(120000, mid.Value, 9);
        Assert.Equal(2, mid.Rows.Count);
        Assert.Equal("시험 출처 가", mid.Sources);
        Assert.Equal("2020-01", mid.YearMonths);
        Assert.False(mid.UserEdited);
        Assert.Equal("원/m", mid.Unit);
        // 밖: 2차식 줄이 없으면 끝 값
        var low = t.Quote("관로공사", "DCIP", "토사/직접비", 100, "")!;
        Assert.Equal("끝 값", low.How);
        Assert.Equal(100000, low.Value);
        // 2차식(Dr.Pipe 꼴) 줄이 있으면 밖은 a·D² + b·D + c : 0.5 × 100² + 100 × 100 + 50,000 = 65,000
        var c = PriceTable.Merge(t, PriceTable.Parse("구분,관종,관경mm,항목,값\n관로공사,DCIP,,토사/직접비#a,0.5\n관로공사,DCIP,,토사/직접비#b,100\n관로공사,DCIP,,토사/직접비#c,50000\n"));
        var q = c.Quote("관로공사", "DCIP", "토사/직접비", 100, "")!;
        Assert.Equal("2차식", q.How);
        Assert.Equal(65000, q.Value, 9);
        Assert.True(q.UserEdited);
        // 관종이 빈 «공통» 줄 · 없는 단가
        var common = PriceTable.Parse("구분,관종,관경mm,항목,값\n포장복구,,,아스팔트,35000\n");
        Assert.Equal(35000, common.Quote("포장복구", "PE", "아스팔트", 300)!.Value);
        Assert.Null(t.Quote("관로공사", "PE", "토사/직접비", 150));
        Assert.Null(t.Quote("관로공사", "DCIP", "토사/직접비", double.NaN));
    }

    [Fact]
    public void 이차식_계수는_같은_관종_묶음_같은_관경_구간에서만_고른다_L4()
    {
        // DCIP #a · #b 와 공통 #c 만 있으면 한 묶음이 다 차지 않음 → 2차식 안 씀(끝 값)
        var mix = PriceTable.Parse("구분,관종,관경mm,항목,값\n관로공사,DCIP,,토사/직접비#a,0.5\n관로공사,DCIP,,토사/직접비#b,100\n관로공사,,,토사/직접비#c,50000\n관로공사,DCIP,150,토사/직접비,100000\n");
        Assert.Equal("끝 값", mix.Quote("관로공사", "DCIP", "토사/직접비", 100, "")!.How);
        // 관경 구간: 관경 칸 빈(0~) 식과 600~ 식 — D700 은 600~ 식(1 × 700 + 0 + 1000 = 1700) · D50 은 0~ 식(2 × 50 = 100)
        var seg = PriceTable.Parse("구분,관종,관경mm,항목,값\n" +
            "관로공사,,,X#a,0\n관로공사,,,X#b,2\n관로공사,,,X#c,0\n" +
            "관로공사,,600,X#a,0\n관로공사,,600,X#b,1\n관로공사,,600,X#c,1000\n" +
            "관로공사,,100,X,500\n관로공사,,500,X,900\n");
        Assert.Equal(1700, seg.Quote("관로공사", "", "X", 700, "")!.Value, 9);
        Assert.Equal(100, seg.Quote("관로공사", "", "X", 50, "")!.Value, 9);
        // 계수마다 기준연월이 달라도 계수마다 보정
        var esc = PriceTable.Parse("구분,관종,관경mm,항목,값,단위,기준연월\n관로공사,,,Y#a,0,원/m,2020-01\n관로공사,,,Y#b,0,원/m,2025-01\n관로공사,,,Y#c,1000,원/m,2020-01\n" +
            "지수,,,건설공사비지수,100,,2020-01\n지수,,,건설공사비지수,125.3,,2025-01\n");
        Assert.Equal(1253, esc.Quote("관로공사", "", "Y", 300)!.Value, 6);
    }

    [Fact]
    public void 시점_보정은_지수_비로_바꾸고_지금을_안_주면_가장_늦은_지수_달_E2_E3_L10()
    {
        var t = PriceTable.Parse(BaseCsv);
        // 손셈: 1,000,000 × 125.3 ÷ 100 = 1,253,000
        Assert.Equal(1253000, t.Escalate(1000000, "2020-01", "2025.1")!.Value, 6);
        Assert.Equal(125.3, t.IndexAt("202501"));
        Assert.Null(t.Escalate(1000000, "2020-01", "2019-06"));          // 그 앞의 지수 줄도 없음
        var how = new List<string>();
        // M-a: 2024-01 없음 → 앞뒤 줄 2020-01(100) · 2025-01(125.3) 직선 보간 = 100 + 25.3 × 48/60 = 120.24 → 1,202,400
        Assert.Equal(1202400, t.Escalate(1000000, "2020-01", "2024-01", notes: how)!.Value, 6);
        Assert.Contains(how, h => h.Contains("2024-01 지수 없음 — 2020-01 ~ 2025-01 직선 보간"));
        Assert.Equal(1000000, t.Escalate(1000000, "2020-01", "2020-01"));
        // 단가 찾기에서 시점 보정: D150 100,000(2020-01) → 2025-01 = 125,300
        var q = t.Quote("관로공사", "DCIP", "토사/직접비", 150, "2025-01")!;
        Assert.Equal(125300, q.Value, 6);
        Assert.Contains("지수 보정 2020-01 → 2025-01 (×1.253)", q.Note);
        // 지금을 안 주면 표의 가장 늦은 지수 달(2025-01) · 빈 글이면 보정 안 함
        Assert.Equal(125300, t.Quote("관로공사", "DCIP", "토사/직접비", 150)!.Value, 6);
        Assert.Equal(100000, t.Quote("관로공사", "DCIP", "토사/직접비", 150, "")!.Value, 6);
        var near = t.Quote("관로공사", "DCIP", "토사/직접비", 150, "2030-01")!;            // 2030-01 없음 · 뒤 줄 없음 → 앞의 가장 가까운 2025-01(60달 떨어짐)
        Assert.Equal(125300, near.Value, 6);
        Assert.Contains("2030-01 지수 없음 — 앞의 가장 가까운 2025-01 · 지수 표가 성김(60달 떨어진 값)", near.Note);
        Assert.False(near.NotEscalated);                                   // 보정은 함 — 성김은 따로 알림
        Assert.Equal(60, near.SparseIndexMonths);
        var miss = t.Quote("관로공사", "DCIP", "토사/직접비", 150, "2019-06")!;
        Assert.Equal(100000, miss.Value);
        Assert.Contains("지수 없음", miss.Note);
        Assert.True(miss.NotEscalated);
        var bad = t.Quote("관로공사", "DCIP", "토사/직접비", 150, "올해")!;
        Assert.Equal(100000, bad.Value);
        Assert.Contains("보정 연월을 못 읽음", bad.Note);
        Assert.True(bad.NotEscalated);
        Assert.Equal("2025-01", PriceTable.NormYm("2025.1"));
        Assert.Equal("2025-01", PriceTable.NormYm("202501"));
        Assert.Equal("2025-01", PriceTable.NormYm("2025-01-15"));
        Assert.Equal("2014", PriceTable.NormYm("2014"));                  // 해만 → 연평균
        Assert.Equal("2014", PriceTable.NormYm("2014년"));
        Assert.Equal("", PriceTable.NormYm("기준 없음"));
        // 처음 값 표: 2014(연평균 84.20) → 2026-10(139.16) · 2026-09(139.49)
        var d = PriceTable.Defaults();
        Assert.Equal(1000 * F, d.Escalate(1000, "2014", "2026-10")!.Value, 9);
        Assert.Equal(1000 * 139.49 / 84.20, d.Escalate(1000, "2014", "2026-09")!.Value, 9);
    }

    [Fact]
    public void 처음_값_표_관로_공사비_손셈_D300_ASP_신설_교체_보간_2차식_E1_E7()
    {
        var d = PriceTable.Defaults();
        // D300 ASP 신설 기본(2026-10) = 402,525 × 139.16 ÷ 84.20 = 665,265.8 원/m (포장을 안 주면 표의 첫 포장 ASP포장)
        var r = Economics.PipeCost(new[] { new CostPipe("A", "DCIP", 300, 10), new CostPipe("B", "DCIP", 300, 10, "ASP포장", "교체"), new CostPipe("C", "", 125, 1) }, d);
        Assert.Equal("ASP포장", r.Lines[0].Ground);
        Assert.Equal(665265.8, r.Lines[0].UnitWonPerM!.Value, 1);
        Assert.Equal(402525 * F, r.Lines[0].UnitWonPerM!.Value, 6);
        Assert.Contains("개략공사비", r.Lines[0].Note);
        Assert.Contains("지수 보정 2014 → 2026-10 (×1.653)", r.Lines[0].Note);
        // 보정 연월 2026-09 = 402,525 × 139.49 ÷ 84.20 = 666,843.4
        Assert.Equal(666843.4, d.Quote("관로공사", "", "ASP포장/개략공사비", 300, "2026-09")!.Won, 1);
        // 교체 × 1.2
        Assert.Equal(402525 * F * 1.2, r.Lines[1].UnitWonPerM!.Value, 6);
        Assert.Contains("공사계수 교체 ×1.2", r.Lines[1].Note);
        // D125: 100(236,098) 과 150(268,073) 사이 보간
        Assert.Equal((236098 + 268073) / 2.0 * F, r.Lines[2].UnitWonPerM!.Value, 6);
        Assert.Contains("보간", r.Lines[2].Note);
        Assert.True(r.Complete);
        Assert.Equal(r.TotalWon, r.CompleteTotalWon);
        // D800 · D650(표 밖, 2차식 있음): (0.317834·D² + 829.32·D + 134,885) × 지수 배수
        foreach (double dia in new[] { 800.0, 650.0 })
        {
            var q = d.Quote("관로공사", "DCIP", "ASP포장/개략공사비", dia)!;
            Assert.Equal("2차식", q.How);
            Assert.Equal((0.317834 * dia * dia + 829.32 * dia + 134885) * F, q.Won, 6);
        }
        // 공통 D800 = (0.317834 × 800² + 829.32 × 800 + 134,885) × 139.16 ÷ 84.20 = 1,001,754.76 × 1.652732 = 1,655,631.74
        Assert.Equal(1001754.76 * 139.16 / 84.20, d.Quote("관로공사", "", "ASP포장/개략공사비", 800)!.Won, 3);
        // 갱생 × 0.9 · 공사계수 줄이 없는 공사는 1 + 알림
        var g = Economics.PipeCost(new[] { new CostPipe("G", "", 300, 1, "비포장", "갱생"), new CostPipe("X", "", 300, 1, "비포장", "이설") }, d);
        Assert.Equal(222956 * F * 0.9, g.Lines[0].UnitWonPerM!.Value, 6);
        Assert.Equal(222956 * F, g.Lines[1].UnitWonPerM!.Value, 6);
        Assert.Contains(g.Warnings, w => w.Contains("공사계수 줄이 없는 관 1개"));
    }

    [Fact]
    public void 단위_천원_백만원은_원으로_바꾼다_E7()
    {
        var t = PriceTable.Parse("구분,관종,관경mm,항목,값,단위\n관로공사,,100,A/개략공사비,250,천원/m\n관로공사,,200,A/개략공사비,0.4,백만원/m\n");
        var q = t.Quote("관로공사", "", "A/개략공사비", 100, "")!;
        Assert.Equal(250, q.Value);
        Assert.Equal(250000, q.Won);
        // 단위가 다른 두 줄 사이 보간도 원으로 맞춰서: 150 → (250,000 + 400,000) ÷ 2 = 325,000 원
        var m = t.Quote("관로공사", "", "A/개략공사비", 150, "")!;
        Assert.Equal(325000, m.Won, 6);
        Assert.Contains("단위가 다른 줄을 섞음", m.Note);
        Assert.Equal(325000, Economics.PipeCost(new[] { new CostPipe("P", "", 150, 1) }, t, atYearMonth: "").Lines[0].UnitWonPerM!.Value, 6);
    }

    [Fact]
    public void 가압장_공사비는_주관_관경으로_찾고_표_밖은_끝_값_E8()
    {
        var d = PriceTable.Defaults();
        // 가압장 250 = 72,715 천원 × 1,000 × 139.16 ÷ 84.20 = 120,178,377.7 원
        var b250 = Economics.BoosterCost(250, d)!;
        Assert.Equal(120178377.7, b250.Won, 1);
        Assert.Equal("표", b250.How);
        // 200 = 150(46,080) 과 250(72,715) 사이 직선 보간
        var b200 = Economics.BoosterCost(200, d)!;
        Assert.Equal("보간", b200.How);
        Assert.Equal((46080 + 72715) / 2.0 * 1000 * F, b200.Won, 3);
        // 600 = 표 밖 → 끝 값(450 · 117,235 천원) + «표 밖»
        var b600 = Economics.BoosterCost(600, d)!;
        Assert.Equal("끝 값", b600.How);
        Assert.Equal(117235 * 1000 * F, b600.Won, 3);
        Assert.Contains("표 밖 — 끝 값(D450)", b600.Note);
        Assert.Null(Economics.BoosterCost(300, new PriceTable()));
    }

    [Fact]
    public void 관_공사비는_직접비_간접비_간접비율_개략공사비_차례로_찾고_단가_없는_관은_비운다()
    {
        var t = PriceTable.Parse(BaseCsv, PriceTable.OriginDefault);
        var pipes = new[]
        {
            new CostPipe("A", "DCIP", 175, 100),             // 직접 120,000 + 간접 25,000 (둘 다 보간) = 145,000 원/m × 100 m
            new CostPipe("B", "DCIP", 200, 50, "도로"),      // 도로 단가 없음
            new CostPipe("C", "PE", 150, 30),                // 관종 없음
        };
        var r = Economics.PipeCost(pipes, t, atYearMonth: "");
        Assert.Equal("토사", r.Lines[0].Ground);
        Assert.Equal(145000, r.Lines[0].UnitWonPerM!.Value, 9);
        Assert.Equal(14500000, r.Lines[0].AmountWon!.Value, 6);
        Assert.Contains("보간", r.Lines[0].Note);
        Assert.Null(r.Lines[1].AmountWon);
        Assert.Contains("단가 없음(도로/직접비 · 도로/개략공사비)", r.Lines[1].Note);
        Assert.Null(r.Lines[2].UnitWonPerM);
        Assert.Equal(14500000, r.TotalWon, 6);
        Assert.Null(r.CompleteTotalWon);                  // 다 차지 않은 합은 공사비로 안 냄
        Assert.Equal(2, r.Missing);
        Assert.Equal(80, r.MissingLengthM, 9);
        Assert.False(r.Complete);
        Assert.Contains(r.Warnings, w => w.Contains("단가 없는 관 2개"));
        // 직접비만 · 시점 보정
        var direct = Economics.PipeCost(new[] { pipes[0] }, t, withIndirect: false, atYearMonth: "2025-01");
        Assert.Equal(120000 * 1.253 * 100, direct.TotalWon, 6);
        Assert.True(direct.Complete);
        Assert.Equal(direct.TotalWon, direct.CompleteTotalWon);
        Assert.Contains(Economics.PipeCost(Array.Empty<CostPipe>(), t).Warnings, w => w.Contains("관 없음"));
        // 간접비 줄이 없으면 간접비율(%) — 직접 100,000 × (1 + 10 %) = 110,000 (비율은 지수 보정 안 함)
        var rate = PriceTable.Parse("구분,관종,관경mm,항목,값,단위,기준연월\n관로공사,,150,토사/직접비,100000,원/m,2020-01\n관로공사,,,토사/간접비율,10,%,2020-01\n");
        Assert.Equal(110000, Economics.PipeCost(new[] { new CostPipe("R", "", 150, 1) }, rate).Lines[0].UnitWonPerM!.Value, 6);
        // 간접비 · 비율이 없고 개략공사비가 있으면 개략공사비
        var approx = PriceTable.Parse("구분,관종,관경mm,항목,값\n관로공사,,150,토사/직접비,100000\n관로공사,,150,토사/개략공사비,180000\n");
        var ap = Economics.PipeCost(new[] { new CostPipe("Q", "", 150, 1) }, approx).Lines[0];
        Assert.Equal(180000, ap.UnitWonPerM!.Value, 6);
        Assert.Contains("개략공사비(총공사비)", ap.Note);
        // 길이 NaN → 0 + 알림(합이 NaN 이 되지 않게)
        var nan = Economics.PipeCost(new[] { new CostPipe("N", "DCIP", 150, double.NaN) }, t, atYearMonth: "");
        Assert.Equal(0, nan.TotalWon);
        Assert.Contains(nan.Warnings, w => w.Contains("길이가 숫자가 아닌 관 1개"));
    }

    [Fact]
    public void 시간대_줄은_한_항목에_여러_줄이_되고_계절째_새로_채운다_H2_L9()
    {
        var t2 = PriceTable.Parse("구분,관종,관경mm,항목,값\n시간대,,,여름/최대부하,17\n시간대,,,여름/최대부하,18\n시간대,,,여름/최대부하,19\n" +
            "시간대,,,계절/여름,6\n시간대,,,계절/여름,7\n시간대,,,계절/여름,8\n시간대,,,계절/여름,9\n");
        Assert.Equal(7, t2.Rows.Count);
        Assert.DoesNotContain(t2.Warnings, w => w.Contains("두 번"));
        var warn = new List<string>();
        var tf = t2.ToTariff(null, warn);
        foreach (int h in new[] { 17, 18, 19 }) Assert.Equal(LoadBand.Peak, tf.BandOf(PowerSeason.Summer, h));
        // 여름 24시를 그 줄들로만 새로 채움 — 처음 값 최대부하(15 · 16 · 20시)와 섞지 않음(L9) · 빈 시는 중간부하
        foreach (int h in new[] { 15, 16, 20, 3 }) Assert.Equal(LoadBand.Mid, tf.BandOf(PowerSeason.Summer, h));
        Assert.Contains(warn, w => w.Contains("여름 시간대 줄이 3시만") && w.Contains("중간부하"));
        // 달도 줄들로만: 6~9월 여름 · 나머지는 봄가을
        Assert.Equal(PowerSeason.Summer, tf.SeasonOf(9));
        Assert.Equal(PowerSeason.SpringFall, tf.SeasonOf(1));
        Assert.Contains(warn, w => w.Contains("계절 줄이 4달만"));
        // 합치기: 처음 값 표에 사용자 여름 최대부하 17 · 18 만 → 여름 묶음째 사용자 줄 · 봄가을은 처음 값 그대로
        var user = PriceTable.Parse("구분,관종,관경mm,항목,값,단위,기준연월,출처\n시간대,,,여름/최대부하,17,시,2026-12,사용자\n시간대,,,여름/최대부하,18,시,2026-12,사용자\n");
        var m = PriceTable.Merge(PriceTable.Defaults(), user);
        Assert.Contains(m.Warnings, w => w.Contains("시간대 줄로 바꾼 묶음") && w.Contains("여름"));
        Assert.Equal(2, m.Rows.Count(r => r.Kind == "시간대" && r.Item.StartsWith("여름/")));
        var mt = m.ToTariff();
        Assert.Equal(LoadBand.Peak, mt.BandOf(PowerSeason.Summer, 17));
        Assert.Equal(LoadBand.Mid, mt.BandOf(PowerSeason.Summer, 15));            // 처음 값 15시 최대부하는 빠짐
        Assert.Equal(LoadBand.Mid, mt.BandOf(PowerSeason.Summer, 23));            // 처음 값 경부하도 빠짐(새로 채움)
        Assert.Equal(LoadBand.Peak, mt.BandOf(PowerSeason.SpringFall, 15));       // 봄가을은 처음 값
        Assert.Equal(PowerSeason.Summer, mt.SeasonOf(7));                         // 계절 줄은 처음 값 그대로
    }

    [Fact]
    public void 처음_값_표로_산업용_을_고압A_선택2_요금표를_만든다_E4_E5()
    {
        var d = PriceTable.Defaults();
        var warn = new List<string>();
        var t = d.ToTariff(null, warn);                       // 처음 값 종별 = 산업용(을) 고압A 선택Ⅱ
        Assert.Equal("산업용(을) 고압A 선택Ⅱ", t.Grade);
        Assert.Equal(8320, t.BasicWonPerKwMonth);
        // 여름 최대부하 = 229.0 + 기후환경 9.0 + 연료비조정 5.0 = 243.0 원/kWh
        Assert.Equal(243.0, t.Price(PowerSeason.Summer, LoadBand.Peak), 9);
        Assert.Equal(1.127, t.TaxFactor, 12);                 // 1 + 10 % + 2.7 %
        foreach (int h in new[] { 15, 16, 17, 18, 19, 20 }) Assert.Equal(LoadBand.Peak, t.BandOf(PowerSeason.Summer, h));
        foreach (int h in new[] { 22, 23, 0, 3, 7 }) Assert.Equal(LoadBand.Light, t.BandOf(PowerSeason.Summer, h));
        Assert.Equal(LoadBand.Peak, t.BandOf(PowerSeason.Winter, 9));
        Assert.Equal(PowerSeason.Winter, t.SeasonOf(12));
        Assert.Contains(warn, w => w.Contains("주말할인"));
        Assert.DoesNotContain(warn, w => w.Contains("없음"));
        // 다른 종별 · 없는 종별
        var g1 = d.ToTariff("일반용(을) 고압A 선택Ⅰ");
        Assert.Equal(227.8 + 14, g1.Price(PowerSeason.Summer, LoadBand.Peak), 9);
        var w2 = new List<string>();
        var none = d.ToTariff("없는 종별", w2);
        Assert.Equal("산업용(을) 고압A 선택Ⅱ", none.Grade);
        Assert.Contains(w2, w => w.Contains("«없는 종별» 줄 없음"));
        // 동력비: 100 kW 하루 내내 · 계약 100 kW → 청구액 = 전기요금계 × 1.127
        var r = EnergyCost.Calc(new[] { new PumpDay { Id = "P", Kw = Enumerable.Repeat(100.0, 24).ToArray(), VolumeM3 = 1000 } }, t, 100);
        Assert.Equal(r.AnnualWon * 1.127, r.AnnualBilledWon, 3);
        Assert.Equal(r.AnnualWon * 0.10, r.AnnualVatWon, 3);
        Assert.Equal(r.AnnualWon * 0.027, r.AnnualFundWon, 3);
        Assert.Equal(8320 * 100 * 12, r.AnnualBasicWon, 3);
        // N10 절대값 손셈: kW 당 하루 여름 4,180.4 · 봄가을 3,468.6 · 겨울 4,105.6 → 92 · 153 · 120일 → 1,407,964.6 원/kW·년
        //   × 100 kW = 140,796,460 + 기본 9,984,000 = 150,780,460 × 1.127 = 169,929,578.4 원
        Assert.Equal(140796460, r.AnnualEnergyWon, 1);
        Assert.Equal(150780460, r.AnnualWon, 1);
        Assert.Equal(169929578.4, r.AnnualBilledWon, 1);
    }

    [Fact]
    public void 단가표의_전기요금_줄로_요금표를_만들고_출처를_담는다_관종_빈_옛_꼴()
    {
        string csv = "구분,관종,관경mm,항목,값,단위,기준연월,출처,비고\n" +
                     "전기요금기본,,,기본요금,7000,원/kW/월,2025-01,시험 요금,\n";
        foreach (string s in new[] { "여름", "봄가을", "겨울" })
            foreach (var (b, v) in new[] { ("경부하", 50), ("중간부하", 100), ("최대부하", 150) })
                csv += $"전기요금량,,,{s}/{b},{v},원/kWh,2025-01,시험 요금,\n";
        csv += "시간대,,,여름/최대부하,10,시,,,\n시간대,,,계절/여름,9,월,,,\n시간대,,,여름/점심,3,시,,,\n";
        var warn = new List<string>();
        var tariff = PriceTable.Parse(csv).ToTariff(null, warn);
        Assert.Equal("", tariff.Grade);
        Assert.Equal(7000, tariff.BasicWonPerKwMonth);
        Assert.Equal(150, tariff.Price(PowerSeason.Winter, LoadBand.Peak));
        Assert.Equal(LoadBand.Peak, tariff.BandOf(PowerSeason.Summer, 10));
        Assert.Equal(LoadBand.Mid, tariff.BandOf(PowerSeason.SpringFall, 10));
        Assert.Equal(PowerSeason.Summer, tariff.SeasonOf(9));
        Assert.Equal(12, tariff.Sources.Count);
        Assert.All(tariff.Sources, r => Assert.Equal(PriceTable.OriginUser, r.Origin));
        Assert.Contains(warn, w => w.Contains("여름 시간대 줄이 1시만"));
        Assert.Contains(warn, w => w.Contains("계절 줄이 1달만"));
        Assert.Contains(warn, w => w.Contains("이름을 못 읽은") && w.Contains("1개"));
        Assert.Contains(warn, w => w.Contains("전기요금기타 줄 없음"));
        Assert.DoesNotContain(warn, w => w.Contains("전기요금량 없음"));
        // 동력비에 그대로 씀: 1 kW × 24시간 · 9월(여름으로 바뀜)
        var r2 = EnergyCost.Calc(new[] { new PumpDay { Id = "P", Kw = Enumerable.Repeat(1.0, 24).ToArray(), VolumeM3 = 10 } }, tariff, 1);
        Assert.Empty(r2.Warnings);
        // 빈 표 → 모두 처음 값 + 알림
        var w2 = new List<string>();
        var empty = new PriceTable().ToTariff(null, w2);
        Assert.Equal(0, empty.BasicWonPerKwMonth);
        Assert.Contains(w2, w => w.Contains("전기요금기본 줄 없음"));
        Assert.Contains(w2, w => w.Contains("전기요금량 없음"));
        Assert.Contains(w2, w => w.Contains("시간대 줄 없음"));
    }

    [Fact]
    public void 사용자_표로_처음_값_단가를_덮으면_사용자_값과_출처가_나온다()
    {
        var user = PriceTable.Parse("구분,관종,관경mm,항목,값,단위,기준연월,출처\n관로공사,,300,ASP포장/개략공사비,500000,원/m,2026-09,사용자 견적\n");
        var m = PriceTable.Merge(PriceTable.Defaults(), user);
        var q = m.Quote("관로공사", "DCIP", "ASP포장/개략공사비", 300)!;
        Assert.True(q.UserEdited);
        Assert.Equal("사용자 견적", q.Sources);
        Assert.Equal(500000 * 139.16 / 139.49, q.Won, 6);    // 기준연월 2026-09 → 지금(2026-10 잠정): × 139.16 ÷ 139.49 = 498,817.12
        Assert.Equal(500000, m.Quote("관로공사", "DCIP", "ASP포장/개략공사비", 300, "2026-09")!.Won, 6);   // 보정 연월 = 기준연월 → 보정 없음
        Assert.True(m.Rows.Single(r => r.Key == user.Rows[0].Key).Overrode);
    }

    [Fact]
    public void 표에_없는_보정_연월은_달은_앞뒤_보간_해는_연평균_6달_평균_7월_보간으로_찾고_메모한다_N2_M_a()
    {
        var d = PriceTable.Defaults();
        // 2026-07: 그 달 · 2026 연평균 줄 없음 → 앞뒤 2026-06(138.22) · 2026-08(139.1) 보간 = 138.66 — 402,525 × 138.66 ÷ 84.20 = 662,875.5
        var jul = d.Quote("관로공사", "", "ASP포장/개략공사비", 300, "2026-07")!;
        Assert.Equal(662875.5, jul.Won, 1);
        Assert.Contains("2026-07 지수 없음 — 2026-06 ~ 2026-08 직선 보간", jul.Note);
        Assert.False(jul.NotEscalated);
        Assert.Equal(0, jul.SparseIndexMonths);
        // 2025(해): 연평균 줄 131.42 가 있음 → 그 줄 그대로 — 402,525 × 131.42 ÷ 84.20 = 628,264.08
        var y25 = d.Quote("관로공사", "", "ASP포장/개략공사비", 300, "2025")!;
        Assert.Equal(402525 * 131.42 / 84.20, y25.Won, 6);
        Assert.DoesNotContain("2025 연평균 줄 없음", y25.Note);
        // 2025-05(달): 같은 해 연평균을 먼저 쓰지 않음 → 2024-11(130.2 확정) ~ 2025 연평균(2025-07 · 131.42)의 6/8 = 131.115
        //   402,525 × 131.13 ÷ 84.20
        var m25 = d.Quote("관로공사", "", "ASP포장/개략공사비", 300, "2025-05")!;
        Assert.Equal(402525 * (130.2 + 1.22 * 6 / 8) / 84.20, m25.Won, 6);
        Assert.Contains("2025-05 지수 없음 — 2024-11 ~ 2025 연평균 직선 보간(연평균은 그해 7월)", m25.Note);
        // 2019(해): 연평균 줄 없음 · 그해 달 줄 2개(2019-01 · 2019-12) → 2019-07 로 보고 2019-01(97.48) ~ 2019-12(98.63) 보간 6/11 = 98.1073
        var y19 = d.Quote("관로공사", "", "ASP포장/개략공사비", 300, "2019")!;
        Assert.Equal(402525 * (97.48 + 1.15 * 6 / 11) / 84.20, y19.Won, 6);
        Assert.Contains("2019 연평균 줄 없음(그해 달 줄 2개 — 6개 미만) · 2019-07 로 봄 — 2019-01 ~ 2019-12 직선 보간", y19.Note);
        // 2026(해): 그해 달 줄 4개(06 · 08 · 09 · 10 — 6개 미만) → 평균을 안 쓰고 2026-07 로 봄 = 2026-07 과 같은 값
        var y26 = d.Quote("관로공사", "", "ASP포장/개략공사비", 300, "2026")!;
        Assert.Equal(jul.Won, y26.Won, 6);
        Assert.Contains("2026 연평균 줄 없음(그해 달 줄 4개 — 6개 미만) · 2026-07 로 봄 — 2026-06 ~ 2026-08 직선 보간", y26.Note);
        // 사용자 줄 기준연월 «2014-07» → 2014 연평균(7월 자리 · 84.20) → 처음 값과 같은 665,265.8
        var user = PriceTable.Merge(d, PriceTable.Parse("구분,관종,관경mm,항목,값,단위,기준연월,출처\n관로공사,,300,ASP포장/개략공사비,402525,원/m,2014-07,사용자\n"));
        var u = user.Quote("관로공사", "", "ASP포장/개략공사비", 300)!;
        Assert.Equal(665265.8, u.Won, 1);
        Assert.Contains("2014-07 지수 없음 — 2014 연평균(연평균은 그해 7월)", u.Note);
        // «2014-01» → 첫 지수 줄(2014 연평균 = 2014-07)보다 앞 · 뒤 줄만 있음 → 같은 해 연평균(84.20) → 402,525 × 139.16 ÷ 84.20 = 665,265.8
        var early = PriceTable.Merge(d, PriceTable.Parse("구분,관종,관경mm,항목,값,단위,기준연월,출처\n관로공사,,300,ASP포장/개략공사비,402525,원/m,2014-01,사용자\n"))
            .Quote("관로공사", "", "ASP포장/개략공사비", 300)!;
        Assert.Equal(665265.8, early.Won, 1);
        Assert.False(early.NotEscalated);
        Assert.Contains("앞 지수 줄 없음 — 같은 해 연평균", early.Note);
        // «2013-06» → 앞 줄 없음 · 같은 해 연평균도 없음 → 보정 못 함(값 그대로 · NotEscalated)
        var none = PriceTable.Merge(d, PriceTable.Parse("구분,관종,관경mm,항목,값,단위,기준연월,출처\n관로공사,,300,ASP포장/개략공사비,402525,원/m,2013-06,사용자\n"))
            .Quote("관로공사", "", "ASP포장/개략공사비", 300)!;
        Assert.Equal(402525, none.Won, 6);
        Assert.True(none.NotEscalated);
        Assert.Contains("지수 없음(2013-06 또는 2026-10 — 그 앞의 지수 줄도 없음)", none.Note);
        // 끝내 못 찾으면(2010-01 앞에 지수 줄 없음) 기준연월 값 그대로 · 결과 알림 · 합계 비움
        var c = Economics.PipeCost(new[] { new CostPipe("A", "", 300, 10), new CostPipe("B", "", 300, 10) }, d, atYearMonth: "2010-01");
        Assert.Equal(402525, c.Lines[0].UnitWonPerM!.Value, 6);
        Assert.Equal(2, c.NotEscalated);
        Assert.True(c.Complete);
        Assert.Null(c.CompleteTotalWon);
        Assert.Contains(c.Warnings, w => w.Contains("시점 보정 못 한 관 2개"));
        // 기준연월 없는 줄을 보정하라고 하면 못 함
        var noYm = PriceTable.Merge(d, PriceTable.Parse("구분,관종,관경mm,항목,값,단위\n관로공사,,300,ASP포장/개략공사비,500000,원/m\n"));
        var nq = Economics.PipeCost(new[] { new CostPipe("N", "", 300, 1) }, noYm);
        Assert.Null(nq.CompleteTotalWon);
        Assert.Contains("기준연월 없음", nq.Lines[0].Note);
        // 보정 안 함("") · 그 달이 있음 → 다 참
        Assert.Equal(402525 * 20, Economics.PipeCost(new[] { new CostPipe("A", "", 300, 10), new CostPipe("B", "", 300, 10) }, d, atYearMonth: "").CompleteTotalWon!.Value, 6);
        Assert.NotNull(Economics.PipeCost(new[] { new CostPipe("A", "", 300, 10) }, d, atYearMonth: "2024-11").CompleteTotalWon);
    }

    [Fact]
    public void 지수_달_물음은_연평균을_7월에_둔_앞뒤_줄_보간이고_해_물음은_연평균_6달_평균_7월_보간_차례다_M_a()
    {
        var d = PriceTable.Defaults();
        // 직선 보간: 2019-05 = 2019-01(97.48) ~ 2019-12(98.63), 4/11 → 97.8982
        Assert.Equal(97.48 + 1.15 * 4 / 11, d.IndexFind("2019-05", out string h1)!.Value, 9);
        Assert.Contains("2019-05 지수 없음 — 2019-01 ~ 2019-12 직선 보간", h1);
        // 2018-10 = 2018 연평균(2018-07 · 94.24) ~ 2018-12(95.81), 3/5 → 95.182(연평균은 7월)
        Assert.Equal(94.24 + 1.57 * 3 / 5, d.IndexFind("2018-10", out string h0)!.Value, 9);
        Assert.Contains("2018-10 지수 없음 — 2018 연평균 ~ 2018-12 직선 보간(연평균은 그해 7월)", h0);
        // 2019(해) = 달 줄 2개(6개 미만) → 2019-07 로 보고 보간 6/11 → 98.1073
        Assert.Equal(97.48 + 1.15 * 6 / 11, d.IndexFind("2019", out string h3)!.Value, 9);
        Assert.Contains("2019 연평균 줄 없음(그해 달 줄 2개 — 6개 미만) · 2019-07 로 봄", h3);
        // 달 물음은 같은 해 연평균을 먼저 쓰지 않는다(조정자 정함) — 연평균을 7월에 두고 앞뒤 줄 보간
        //   2021-03 = 2020(7월) 100 ~ 2021(7월) 111.5 의 8/12 = 107.6667(같은 해 연평균 111.5 를 쓰면 +3.5 %)
        Assert.Equal(100 + 11.5 * 8 / 12, d.IndexFind("2021-03", out string h21)!.Value, 9);
        Assert.Contains("2021-03 지수 없음 — 2020 연평균 ~ 2021 연평균 직선 보간(연평균은 그해 7월)", h21);
        //   2016-06 = 2015(7월) 84.06 ~ 2016(7월) 85.4 의 11/12 = 85.2883 · 2025-05 = 2024-11 130.2 ~ 2025(7월) 131.42 의 6/8 = 131.115
        Assert.Equal(84.06 + 1.34 * 11 / 12, d.IndexFind("2016-06", out _)!.Value, 9);
        Assert.Equal(130.2 + 1.22 * 6 / 8, d.IndexFind("2025-05", out _)!.Value, 9);
        //   2026-07 = 2026-06 138.22 ~ 2026-08 139.1 의 1/2 = 138.66(그대로)
        Assert.Equal(138.66, d.IndexFind("2026-07", out _)!.Value, 9);
        // 해 물음은 그대로 — 연평균 줄이 있으면 그 줄(2021 → 111.5 · 메모 없음)
        Assert.Equal(111.5, d.IndexFind("2021", out string hy)!.Value, 9);
        Assert.Equal("", hy);
        // 같은 자리(7월)에 연평균 줄과 달 줄이 둘 다 있으면 달 줄: 2030 연평균 110 · 2030-07 112 · 2030-09 120 → 2030-08 = 112 ~ 120 의 1/2 = 116
        var tie = PriceTable.Parse("구분,관종,관경mm,항목,값,단위,기준연월\n지수,,,건설공사비지수,110,,2030\n지수,,,건설공사비지수,112,,2030-07\n지수,,,건설공사비지수,120,,2030-09\n");
        Assert.Equal(116, tie.IndexFind("2030-08", out string ht)!.Value, 9);
        Assert.Contains("2030-08 지수 없음 — 2030-07 ~ 2030-09 직선 보간", ht);
        Assert.Equal(110, tie.IndexFind("2030", out _)!.Value, 9);          // 해 물음은 연평균 줄
        // 달 물음에 앞 줄이 없고 뒤 줄만 있으면 같은 해에서 가장 가까운 뒤 줄(F5 · 같은 자리면 달 줄): 2030-03 → 2030-07 = 112 · 2014-06 → 84.20 · 2013-06 → null
        Assert.Equal(112, tie.IndexFind("2030-03", out string hs)!.Value, 9);
        Assert.Contains("2030-03 앞 지수 줄 없음 — 같은 해 가장 가까운 뒤 줄 2030-07", hs);
        Assert.Equal(84.20, d.IndexFind("2014-06", out _)!.Value, 9);
        Assert.Null(d.IndexFind("2013-06", out _));
        // 사용자 줄(500,000 원/m) → 2026-10: 2019-05 = 500,000 × 139.16 ÷ 97.8982 = 710,738.4
        //   2019 = 500,000 × 139.16 ÷ 98.1073 · 2021-03 = 500,000 × 139.16 ÷ 107.6667 = 646,253.87
        foreach (var (ym, want) in new[] { ("2019-05", 500000 * 139.16 / (97.48 + 1.15 * 4 / 11)), ("2019", 500000 * 139.16 / (97.48 + 1.15 * 6 / 11)), ("2021-03", 500000 * 139.16 / (100 + 11.5 * 8 / 12)) })
        {
            var user = PriceTable.Merge(d, PriceTable.Parse($"구분,관종,관경mm,항목,값,단위,기준연월,출처\n관로공사,,300,ASP포장/개략공사비,500000,원/m,{ym},사용자\n"));
            var u = user.Quote("관로공사", "", "ASP포장/개략공사비", 300)!;
            Assert.Equal(want, u.Won, 6);
            Assert.False(u.NotEscalated);
            Assert.Equal(0, u.SparseIndexMonths);
        }
        // 해 물음의 경계: 그해 달 줄 6개(4~9월 · 반년에 3개씩) → 그 평균 (104+…+109) ÷ 6 = 106.5
        //   5개(1~5월) → 2030-07 로 보고 앞 2030-05(105) ~ 뒤 2031-01(120) 보간 2/8 → 108.75
        static string Months(int n) => string.Concat(Enumerable.Range(1, n).Select(m => $"지수,,,건설공사비지수,{100 + m},,2030-{m:00}\n"));
        const string head = "구분,관종,관경mm,항목,값,단위,기준연월\n", next = "지수,,,건설공사비지수,120,,2031-01\n";
        string Spread() => string.Concat(new[] { 4, 5, 6, 7, 8, 9 }.Select(m => $"지수,,,건설공사비지수,{100 + m},,2030-{m:00}\n"));
        Assert.Equal(106.5, PriceTable.Parse(head + Spread() + next).IndexFind("2030", out string h6)!.Value, 9);
        Assert.Contains("2030 연평균 줄 없음 — 2030년 6달 평균", h6);
        Assert.Equal(108.75, PriceTable.Parse(head + Months(5) + next).IndexFind("2030", out string h5)!.Value, 9);
        Assert.Contains("그해 달 줄 5개 — 6개 미만", h5);
        // 해를 물었는데 그해 7월 줄이 있으면 그 값 · 앞 줄이 없으면 null(뒤 줄만으로는 보정 안 함)
        Assert.Equal(110, PriceTable.Parse(head + "지수,,,건설공사비지수,110,,2030-07\n").IndexFind("2030", out string hj)!.Value, 9);
        Assert.Contains("2030 연평균 줄 없음(그해 달 줄 1개 — 6개 미만) · 2030-07 로 봄 — 2030-07", hj);
        Assert.Null(d.IndexFind("2013-12", out _));
        Assert.Null(d.IndexFind("", out _));
    }

    [Fact]
    public void 해_물음의_달_평균은_위아래_반년에_3달씩_있을_때만_쓰고_아니면_7월_보간이다_F4()
    {
        const string head = "구분,관종,관경mm,항목,값,단위,기준연월\n", y20 = "지수,,,건설공사비지수,100,,2020\n";
        // 검토 장면: 2020 연평균 100 · 2021 의 7~12월만(114 · 116 · … · 124, 가파름) → 평균(119) 대신 2021-07 로 봄 = 7월 줄 100 + 2 × 7 = 114
        string late = string.Concat(Enumerable.Range(7, 6).Select(m => $"지수,,,건설공사비지수,{100 + 2 * m},,2021-{m:00}\n"));
        Assert.Equal(100 + 2 * 7, PriceTable.Parse(head + y20 + late).IndexFind("2021", out string h1)!.Value, 9);
        Assert.Contains("2021 연평균 줄 없음(그해 달 줄 6개 — 1~6월 0개 · 7~12월 6개, 반년에 3개 미만) · 2021-07 로 봄 — 2021-07", h1);
        // 1~6월만(101 … 106) + 2022-01(120) → 2021-07 로 보고 2021-06(106) ~ 2022-01(120) 보간 1/7 = 108
        string early = string.Concat(Enumerable.Range(1, 6).Select(m => $"지수,,,건설공사비지수,{100 + m},,2021-{m:00}\n"));
        Assert.Equal(106 + 14.0 / 7, PriceTable.Parse(head + early + "지수,,,건설공사비지수,120,,2022-01\n").IndexFind("2021", out string h2)!.Value, 9);
        Assert.Contains("1~6월 6개 · 7~12월 0개, 반년에 3개 미만", h2);
        // 위 반년 3개 · 아래 반년 3개(경계) → 평균 (101 + 102 + 103 + 110 + 111 + 112) ÷ 6 = 106.5
        string both = string.Concat(new[] { 1, 2, 3, 10, 11, 12 }.Select(m => $"지수,,,건설공사비지수,{100 + m},,2021-{m:00}\n"));
        Assert.Equal(106.5, PriceTable.Parse(head + y20 + both).IndexFind("2021", out string h3)!.Value, 9);
        Assert.Contains("2021 연평균 줄 없음 — 2021년 6달 평균", h3);
        // 위 2개 · 아래 4개 → 7월 보간: 2021-02(102) ~ 2021-09(109) 의 5/7 = 107
        string skew = string.Concat(new[] { 1, 2, 9, 10, 11, 12 }.Select(m => $"지수,,,건설공사비지수,{100 + m},,2021-{m:00}\n"));
        Assert.Equal(102 + 7.0 * 5 / 7, PriceTable.Parse(head + y20 + skew).IndexFind("2021", out _)!.Value, 9);
    }

    [Fact]
    public void 달_물음에_앞_줄이_없으면_같은_해에서_가장_가까운_뒤_줄을_쓴다_F5()
    {
        // 표(2020 연평균 100 · 2020-05 99 · 2020-07 105): 2020-04 → 바로 뒤 달 줄 2020-05 = 99(연평균 100 이 아님)
        var t = PriceTable.Parse("구분,관종,관경mm,항목,값,단위,기준연월\n지수,,,건설공사비지수,100,,2020\n지수,,,건설공사비지수,99,,2020-05\n지수,,,건설공사비지수,105,,2020-07\n");
        Assert.Equal(99, t.IndexFind("2020-04", out string h)!.Value, 9);
        Assert.Contains("2020-04 앞 지수 줄 없음 — 같은 해 가장 가까운 뒤 줄 2020-05", h);
        Assert.Equal(99, t.IndexFind("2020-01", out _)!.Value, 9);
        Assert.Null(t.IndexFind("2019-12", out _));                         // 같은 해 줄 없음
        // 처음 값 표: 2014-01 → 같은 해에 뒤 줄은 2014 연평균(7월)뿐 → 84.20 그대로
        var d = PriceTable.Defaults();
        Assert.Equal(84.20, d.IndexFind("2014-01", out string h14)!.Value, 9);
        Assert.Contains("2014-01 앞 지수 줄 없음 — 같은 해 연평균(2014)", h14);
    }

    [Fact]
    public void 지수_표가_성기면_앞_줄_값을_쓰고_12달이_넘으면_결과_Warnings_에_올리되_NotEscalated_는_아니다_M_a()
    {
        var d = PriceTable.Defaults();
        // 뒤 줄이 없는 2027-10 → 앞 2026-10(139.16) · 12달(경계) → 알림 없음 · 2027-11 → 13달 → «지수 표가 성김(13달 떨어진 값)»
        Assert.Equal(139.16, d.IndexFind("2027-10", out string h12, out int s12)!.Value, 9);
        Assert.Equal(0, s12);
        Assert.DoesNotContain("성김", h12);
        Assert.Equal(139.16, d.IndexFind("2027-11", out string h13, out int s13)!.Value, 9);
        Assert.Equal(13, s13);
        Assert.Contains("2027-11 지수 없음 — 앞의 가장 가까운 2026-10 · 지수 표가 성김(13달 떨어진 값)", h13);
        // 공사비 2028-06 → 2026-10 에서 20달: 보정은 했으므로 NotEscalated 0 · 합계 있음(= 2026-10 값) · Warnings 에 성김 알림
        var c = Economics.PipeCost(new[] { new CostPipe("A", "", 300, 10), new CostPipe("B", "", 300, 10) }, d, atYearMonth: "2028-06");
        Assert.Equal(0, c.NotEscalated);
        Assert.Equal(402525 * F * 20, c.CompleteTotalWon!.Value, 3);
        Assert.Equal(20, c.Lines[0].Quotes[0].SparseIndexMonths);
        Assert.Contains(c.Warnings, w => w.Contains("지수 표가 성김(20달 떨어진 값)") && w.Contains("관 2개"));
        // 보정 연월을 안 주면(가장 늦은 지수 달) 성김 알림 없음 · 가압장도 같은 값을 실어 냄
        Assert.DoesNotContain(Economics.PipeCost(new[] { new CostPipe("A", "", 300, 10) }, d).Warnings, w => w.Contains("성김"));
        Assert.Equal(20, Economics.BoosterCost(250, d, "2028-06")!.SparseIndexMonths);
        Assert.Equal(0, Economics.BoosterCost(250, d)!.SparseIndexMonths);
    }

    [Fact]
    public void 지수_줄이_없는_표를_보정_연월_없이_쓰면_기준연월이_있는_줄은_시점_보정_못_함으로_센다_L_a()
    {
        // 합치기 없이 사용자 표만 — 지수 줄 0 · 보정 연월 null(«가장 늦은 지수 달»을 못 정함)
        var t = PriceTable.Parse("구분,관종,관경mm,항목,값,단위,기준연월\n관로공사,,300,토사/개략공사비,500000,원/m,2019-05\n관로공사,,400,토사/개략공사비,600000,원/m\n");
        Assert.Equal("", t.LatestIndexYm());
        var q = t.Quote("관로공사", "", "토사/개략공사비", 300)!;
        Assert.Equal(500000, q.Won, 6);
        Assert.True(q.NotEscalated);
        Assert.Contains("표에 지수 줄이 없음 — 시점 보정 못 함", q.Note);
        var c = Economics.PipeCost(new[] { new CostPipe("A", "", 300, 10, "토사") }, t);
        Assert.Equal(1, c.NotEscalated);
        Assert.Equal(5000000, c.TotalWon, 6);
        Assert.Null(c.CompleteTotalWon);                                  // 보정 안 된 값이 합계로 나가지 않음
        // 기준연월이 없는 줄은 보정할 것이 없어 그대로 · 보정 안 함("")을 고르면 NotEscalated 아님
        Assert.False(t.Quote("관로공사", "", "토사/개략공사비", 400)!.NotEscalated);
        Assert.False(t.Quote("관로공사", "", "토사/개략공사비", 300, "")!.NotEscalated);
        Assert.Equal(5000000, Economics.PipeCost(new[] { new CostPipe("A", "", 300, 10, "토사") }, t, atYearMonth: "").CompleteTotalWon!.Value, 6);
    }

    [Fact]
    public void 관종_줄이_그_관경을_덮지_못하면_공통_줄을_쓴다_N4()
    {
        // 사용자 PE D100 · D150 만 → D300 은 공통 표 D300(665,265.8) · «관종 표 밖 — 공통 값»
        var m = PriceTable.Merge(PriceTable.Defaults(), PriceTable.Parse("구분,관종,관경mm,항목,값,단위,기준연월,출처\n" +
            "관로공사,PE,100,ASP포장/개략공사비,100000,원/m,2026-09,사용자\n관로공사,PE,150,ASP포장/개략공사비,150000,원/m,2026-09,사용자\n"));
        var q300 = m.Quote("관로공사", "PE", "ASP포장/개략공사비", 300)!;
        Assert.Equal(665265.8, q300.Won, 1);
        Assert.Equal("표", q300.How);
        Assert.Contains("관종 표 밖 — 공통 값", q300.Note);
        Assert.False(q300.UserEdited);
        // PE 표 안(D125)은 PE 줄 보간(2026-09 → 2026-10 보정 × 139.16 ÷ 139.49) · D80 은 공통 표 D80(191,340 × 139.16 ÷ 84.20 = 316,233.66)
        Assert.Equal(125000 * 139.16 / 139.49, m.Quote("관로공사", "PE", "ASP포장/개략공사비", 125)!.Won, 6);
        Assert.Equal(191340 * 139.16 / 84.20, m.Quote("관로공사", "PE", "ASP포장/개략공사비", 80)!.Won, 6);
        // 공통 표도 못 덮으면(D800) 관종 쪽 규칙 그대로(공통 2차식)
        Assert.Equal("2차식", m.Quote("관로공사", "PE", "ASP포장/개략공사비", 800)!.How);
        // 공통 줄이 없는 표는 관종 끝 값 + 메모
        var only = PriceTable.Parse("구분,관종,관경mm,항목,값\n관로공사,PE,100,X,100000\n관로공사,PE,150,X,150000\n");
        var end = only.Quote("관로공사", "PE", "X", 300, "")!;
        Assert.Equal("끝 값", end.How);
        Assert.Contains("표 밖 — 끝 값(D150)", end.Note);
    }

    [Fact]
    public void 이차식은_구간_하한_600_위에서만_쓰여_D75_는_표_밖_끝_값_D80_이다_N6()
    {
        var d = PriceTable.Defaults();
        var q = d.Quote("관로공사", "", "ASP포장/개략공사비", 75)!;
        Assert.Equal("끝 값", q.How);
        Assert.Equal(80, q.Rows[0].DiaMm);
        Assert.Contains("표 밖 — 끝 값(D80)", q.Note);
        Assert.Equal(191340 * F, q.Won, 6);                       // D80 값 그대로(D75 가 D80 보다 비싸지 않음)
        Assert.True(q.Won <= d.Quote("관로공사", "", "ASP포장/개략공사비", 80)!.Won);
        Assert.All(d.Rows.Where(r => r.Item.Contains('#')), r => Assert.Equal(600, r.DiaMm));
        Assert.Equal("표", d.Quote("관로공사", "", "ASP포장/개략공사비", 600)!.How);
        Assert.Equal("2차식", d.Quote("관로공사", "", "ASP포장/개략공사비", 601)!.How);
    }

    [Fact]
    public void 엑셀이_날짜로_바꾼_연월_꼴도_읽는다()
    {
        foreach (string s in new[] { "Sep-26", "26-Sep", "1-Sep-26", "sep 2026", "September 2026", "2026.9", "2026년 9월", "2026-09-01", "202609", "2026/09" })
            Assert.Equal("2026-09", PriceTable.NormYm(s));
        Assert.Equal("1995-01", PriceTable.NormYm("Jan-95"));
        Assert.Equal("", PriceTable.NormYm("Sep"));
        Assert.Equal("", PriceTable.NormYm("2026-13"));
        // L-b: 숫자 꼴(4자리 해 + 1~2자리 달)을 달 이름보다 먼저 · 달 이름 옆에 1자리 수뿐이면(일-달 «1-Sep») 해 근거가 없어 빈 글
        Assert.Equal("2026-09", PriceTable.NormYm("2026-09 (May 잠정)"));
        Assert.Equal("", PriceTable.NormYm("2026-13 (May)"));
        Assert.Equal("", PriceTable.NormYm("1-Sep"));
        Assert.Equal("", PriceTable.NormYm("Sep-5"));
        Assert.Equal("2026", PriceTable.NormYm("Decimal 2026"));              // «Decimal» 은 달 이름이 아님 → 해만
        foreach (string s in new[] { "Sept. 2026", "2026-Sep", "sep-2026", "2026/09/15" })
            Assert.Equal("2026-09", PriceTable.NormYm(s));
        Assert.Equal("2029-12", PriceTable.NormYm("Dec-29"));                // 엑셀 2자리 해 경계
        Assert.Equal("1930-01", PriceTable.NormYm("Jan-30"));
        // 엑셀이 바꾼 기준연월 줄로도 지수 키 · 보정이 그대로
        var t = PriceTable.Parse("구분,관종,관경mm,항목,값,단위,기준연월\n지수,,,건설공사비지수,100,,Jan-20\n지수,,,건설공사비지수,125.3,,1-Jan-25\n관로공사,,100,X,1000,원/m,2020-01-01\n");
        Assert.Equal("2025-01", t.LatestIndexYm());
        Assert.Equal(1253, t.Quote("관로공사", "", "X", 100)!.Won, 6);
    }
}
