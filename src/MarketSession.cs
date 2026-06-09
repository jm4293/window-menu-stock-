namespace StockBar;

/// <summary>장 세션 (한국시간 기준). Swift MarketSession 포팅.</summary>
enum MarketSession
{
    Krx,    // 평일 09:00~15:30 (KRX 정규장)
    Nxt,    // 정규장 외 NXT 운영시간 (08:00~09:00, 15:30~20:00)
    Closed, // 그 외(심야·주말)
}

static class Market
{
    public static string Label(MarketSession s) => s switch
    {
        MarketSession.Krx => "정규장",
        MarketSession.Nxt => "NXT",
        _ => "장마감",
    };

    static TimeZoneInfo? _kst;
    static TimeZoneInfo Kst
    {
        get
        {
            if (_kst == null)
            {
                // 윈도우="Korea Standard Time", 그 외(IANA)="Asia/Seoul"
                foreach (var id in new[] { "Korea Standard Time", "Asia/Seoul" })
                {
                    try { _kst = TimeZoneInfo.FindSystemTimeZoneById(id); break; } catch { }
                }
                _kst ??= TimeZoneInfo.Local;
            }
            return _kst;
        }
    }

    public static DateTime SeoulNow() => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Kst);

    /// <summary>한국시간 기준 현재 세션. 주말(토·일)은 휴장.</summary>
    public static MarketSession Current()
    {
        var d = SeoulNow();
        if (d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) return MarketSession.Closed;
        var mins = d.Hour * 60 + d.Minute;
        const int krxOpen = 9 * 60, krxClose = 15 * 60 + 30;  // 09:00 ~ 15:30 정규장
        const int nxtOpen = 8 * 60, nxtClose = 20 * 60;       // 08:00 ~ 20:00 NXT 운영시간
        if (mins >= krxOpen && mins < krxClose) return MarketSession.Krx;
        if (mins >= nxtOpen && mins < nxtClose) return MarketSession.Nxt;
        return MarketSession.Closed;
    }

    public static string SeoulTimeString() => SeoulNow().ToString("HH:mm");
    public static string SeoulTimeStringSec() => SeoulNow().ToString("HH:mm:ss");
}
