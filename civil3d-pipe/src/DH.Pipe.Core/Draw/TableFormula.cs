using System.Globalization;

namespace DH.Pipe.Core.Draw;

/// <summary>
/// ★[JACK 1202 «QGIS 의 수식 계산기처럼 여러 값을 가지고 수식으로»] 토적표 칸의 수식.
///   · 값 = [항목 이름] — 예: [터파기 토사 육상] + [터파기 풍화암 육상]
///   · 셈 = + − × ÷ ( ) · 숫자 · 함수 round(x, 자릿수) · max(a, b, …) · min(a, b, …) · abs(x) · if(조건, 참, 거짓)
///   · 견줌 = &gt; &lt; &gt;= &lt;= = != (참 1 · 거짓 0)
/// 틀린 수식은 까닭을 돌려준다(값은 NaN).
/// </summary>
public static class TableFormula
{
    public static double Eval(string expr, Func<string, double?> lookup, out string error)
    {
        error = "";
        try
        {
            var p = new Parser(expr ?? "", lookup);
            double v = p.Compare();
            p.Skip();
            if (p.I < p.S.Length) throw new FormatException($"«{p.S[p.I..].Trim()}» 를 읽을 수 없음");
            return v;
        }
        catch (Exception ex) { error = ex.Message; return double.NaN; }
    }

    /// <summary>수식에 쓰인 [이름] 들.</summary>
    public static List<string> Names(string expr)
    {
        var res = new List<string>();
        for (int i = 0; i < (expr ?? "").Length; i++)
        {
            if (expr![i] != '[') continue;
            int j = expr.IndexOf(']', i + 1);
            if (j < 0) break;
            res.Add(expr[(i + 1)..j].Trim());
            i = j;
        }
        return res;
    }

    private sealed class Parser
    {
        public readonly string S;
        public int I;
        private readonly Func<string, double?> _lookup;
        public Parser(string s, Func<string, double?> lookup) { S = s; _lookup = lookup; }
        public void Skip() { while (I < S.Length && char.IsWhiteSpace(S[I])) I++; }
        private bool Eat(string t) { Skip(); if (string.CompareOrdinal(S, I, t, 0, t.Length) != 0) return false; I += t.Length; return true; }

        public double Compare()
        {
            double a = Sum();
            while (true)
            {
                if (Eat(">=")) a = a >= Sum() ? 1 : 0;
                else if (Eat("<=")) a = a <= Sum() ? 1 : 0;
                else if (Eat("!=") || Eat("<>")) a = Math.Abs(a - Sum()) > 1e-12 ? 1 : 0;
                else if (Eat(">")) a = a > Sum() ? 1 : 0;
                else if (Eat("<")) a = a < Sum() ? 1 : 0;
                else if (Eat("=")) a = Math.Abs(a - Sum()) <= 1e-12 ? 1 : 0;
                else return a;
            }
        }

        private double Sum()
        {
            double a = Product();
            while (true)
            {
                if (Eat("+")) a += Product();
                else if (Eat("-") || Eat("−")) a -= Product();
                else return a;
            }
        }

        private double Product()
        {
            double a = Unary();
            while (true)
            {
                if (Eat("*") || Eat("×")) a *= Unary();
                else if (Eat("/") || Eat("÷")) { double b = Unary(); a = Math.Abs(b) < 1e-300 ? 0 : a / b; }      // 0 으로 나누면 0(빈 단면)
                else return a;
            }
        }

        private double Unary() => Eat("-") || Eat("−") ? -Unary() : Eat("+") ? Unary() : Atom();

        private double Atom()
        {
            Skip();
            if (I >= S.Length) throw new FormatException("수식이 끝나지 않음");
            char c = S[I];
            if (c == '(') { I++; double v = Compare(); if (!Eat(")")) throw new FormatException("«)» 가 없음"); return v; }
            if (c == '[')
            {
                int j = S.IndexOf(']', I + 1);
                if (j < 0) throw new FormatException("«]» 가 없음");
                string name = S[(I + 1)..j].Trim();
                I = j + 1;
                return _lookup(name) ?? throw new FormatException($"«{name}» 항목 없음");
            }
            if (char.IsDigit(c) || c == '.')
            {
                int j = I;
                while (j < S.Length && (char.IsDigit(S[j]) || S[j] == '.')) j++;
                double v = double.Parse(S[I..j], CultureInfo.InvariantCulture);
                I = j;
                return v;
            }
            if (char.IsLetter(c))
            {
                int j = I;
                while (j < S.Length && char.IsLetter(S[j])) j++;
                string fn = S[I..j].ToLowerInvariant();
                I = j;
                if (!Eat("(")) throw new FormatException($"«{fn}» 뒤에 «(» 가 없음 — 항목은 [이름] 으로");
                var args = new List<double>();
                if (!Eat(")"))
                {
                    do args.Add(Compare()); while (Eat(","));
                    if (!Eat(")")) throw new FormatException("«)» 가 없음");
                }
                double Need(int n) { if (args.Count != n) throw new FormatException($"{fn}( ) 의 값은 {n}개"); return 0; }
                switch (fn)
                {
                    case "round": if (args.Count == 1) return Math.Round(args[0], MidpointRounding.AwayFromZero); Need(2); return Math.Round(args[0], (int)Math.Clamp(args[1], 0, 10), MidpointRounding.AwayFromZero);
                    case "abs": Need(1); return Math.Abs(args[0]);
                    case "max": if (args.Count == 0) Need(1); return args.Max();
                    case "min": if (args.Count == 0) Need(1); return args.Min();
                    case "if": Need(3); return Math.Abs(args[0]) > 1e-12 ? args[1] : args[2];
                    default: throw new FormatException($"«{fn}» 함수 없음(round · max · min · abs · if)");
                }
            }
            throw new FormatException($"«{c}» 를 읽을 수 없음");
        }
    }
}
