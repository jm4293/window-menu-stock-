using System.Drawing;
using System.Globalization;

namespace StockBar;

/// <summary>시세 한 줄(지수 또는 종목).</summary>
sealed class Quote
{
    public string Code = "";
    public string Name = "";
    public double Price;
    public double Diff;    // 등락율(%)
    public string Sign = "3"; // 2 상승, 3 보합, 5 하락
    public bool IsIndex;
    public double Base;    // 기준가(전일종가/전일지수)

    /// <summary>기준가와 현재가로 등락율/부호를 계산해 Quote 생성.</summary>
    public static Quote Make(string code, string name, double price, double baseVal, bool isIndex)
    {
        double diff = 0;
        string sign = "3";
        if (baseVal > 0 && price > 0)
        {
            var ch = price - baseVal;
            diff = Math.Abs(ch / baseVal * 100);
            sign = ch > 0 ? "2" : (ch < 0 ? "5" : "3");
        }
        return new Quote { Code = code, Name = name, Price = price, Diff = diff, Sign = sign, IsIndex = isIndex, Base = baseVal };
    }

    public int Decimals => IsIndex ? 2 : 0;

    public string ValueText(bool showChange)
    {
        var s = FormatNumber(Price, Decimals);
        if (showChange) s += $" {Arrow(Sign)}{FormatNumber(Diff, 2)}%";
        return s;
    }

    /// <summary>드롭다운 메뉴/툴팁 한 줄 표기.</summary>
    public string LineText => $"{Name}   {FormatNumber(Price, Decimals)}   {Arrow(Sign)}{FormatNumber(Diff, 2)}%";

    // ---- 한국식 색/화살표 규칙 ----
    public static string Arrow(string sign) => sign switch
    {
        "1" or "2" => "▲",
        "4" or "5" => "▼",
        _ => "–",
    };

    // 상승=빨강, 하락=파랑, 보합=기본
    public static readonly Color Up = Color.FromArgb(255, 59, 48);     // systemRed
    public static readonly Color Down = Color.FromArgb(0, 122, 255);   // systemBlue
    public static readonly Color Neutral = Color.FromArgb(210, 210, 210);

    public static Color ColorForSign(string sign) => sign switch
    {
        "1" or "2" => Up,
        "4" or "5" => Down,
        _ => Neutral,
    };

    public static string FormatNumber(double v, int decimals)
    {
        var nf = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        return v.ToString("N" + decimals, nf);
    }
}
