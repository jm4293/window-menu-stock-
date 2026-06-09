using System.Text;
using System.Text.Json;

namespace StockBar;

/// <summary>
/// 설정. macOS 버전과 동일하게 ~/.stockbar/config.json 에 저장한다.
/// 윈도우에서는 C:\Users\&lt;사용자&gt;\.stockbar\config.json 이 된다.
/// </summary>
sealed class Config
{
    public string Appkey = "";
    public string Appsecret = "";
    public int RefreshSeconds = 5;
    public bool ShowLabels = true;   // 종목명 표시 (false면 숫자만)
    public bool ShowChange = true;   // 등락(화살표+%) 표시
    public bool UseColor = true;     // 등락 색상 사용
    public List<string> Indices = new() { "001" };   // 업종코드 (코스피=001, 코스닥=301)
    public List<string> Stocks = new() { "005930" }; // 종목코드 (삼성전자=005930)
    public bool Debug = false;
    public bool UseWebSocket = true; // 실시간 웹소켓 사용
    // 실시간 체결 코드: US3=통합(KRX+NXT), S3_=KOSPI, K3_=KOSDAQ, NS3=NXT
    // 시각에 따라 자동 전환:
    //  - 정규장(평일 09:00~15:30): KRX 체결 코드 (S3_=코스피, K3_=코스닥) — 둘 다 구독, 해당 시장만 수신
    //  - 정규장 외 NXT 운영시간(08:00~09:00, 15:30~20:00): NXT 체결 코드 (NS3)
    // AutoSwitchSession=false 면 항상 RealtimeCodesKRX 사용(예: ["US3"] 통합 고정).
    public bool AutoSwitchSession = true;                       // 시각 기준 KRX↔NXT 자동 전환
    public List<string> RealtimeCodesKRX = new() { "S3_", "K3_" }; // 정규장 체결 코드(웹소켓)
    public List<string> RealtimeCodesNXT = new();               // NXT 웹소켓 체결 코드(현재 미지원 — REST로 처리)
    // REST 현재가(t1102) 거래소 구분(exchgubun): ""=KRX, "N"=NXT, "U"=통합(KRX+NXT)
    public string StockExchKRX = "";   // 정규장 세션: KRX 시세
    public string StockExchNXT = "U";  // 정규장 외 세션: 통합(NXT 거래 반영, 미거래 종목은 KRX 종가)

    public bool IsConfigured =>
        Appkey.Length > 0 && !Appkey.Contains("여기에") &&
        Appsecret.Length > 0 && !Appsecret.Contains("여기에");

    // ---- 경로 ----
    public static string ConfigDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".stockbar");
    public static string ConfigFile => Path.Combine(ConfigDir, "config.json");
    public static string DebugLogFile => Path.Combine(ConfigDir, "debug.log");

    /// <summary>config.json 읽기. 없으면 템플릿 생성 후 null. 미설정이면 null.</summary>
    public static Config? Load()
    {
        if (!File.Exists(ConfigFile))
        {
            Directory.CreateDirectory(ConfigDir);
            var tpl = new Config { Appkey = "여기에_APP_KEY_입력", Appsecret = "여기에_APP_SECRET_입력" };
            tpl.Save();
            return null;
        }

        JsonElement obj;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(ConfigFile));
            obj = doc.RootElement.Clone();
        }
        catch { return null; }

        var cfg = new Config();
        cfg.Appkey = Json.GetString(obj, "appkey") ?? "";
        cfg.Appsecret = Json.GetString(obj, "appsecret") ?? "";

        var rs = Json.Get(obj, "refreshSeconds");
        if (rs.HasValue) cfg.RefreshSeconds = Json.AsInt(rs.Value) ?? 5;
        cfg.ShowLabels = GetBool(obj, "showLabels", true);
        cfg.ShowChange = GetBool(obj, "showChange", true);
        cfg.UseColor = GetBool(obj, "useColor", true);
        cfg.Debug = GetBool(obj, "debug", false);
        cfg.UseWebSocket = GetBool(obj, "useWebSocket", true);

        cfg.AutoSwitchSession = GetBool(obj, "autoSwitchSession", true);
        // 구버전 호환: 단일 realtimeCodes 가 있으면 양쪽 세션 기본값으로 적용
        var legacy = GetStringList(obj, "realtimeCodes");
        if (legacy.Count > 0) { cfg.RealtimeCodesKRX = legacy; cfg.RealtimeCodesNXT = new List<string>(legacy); }
        var krx = GetStringList(obj, "realtimeCodesKRX");
        if (krx.Count > 0) cfg.RealtimeCodesKRX = krx;
        // NXT는 빈 배열도 유효(미지원 의도) → 키가 있으면 그대로 반영
        if (Json.Get(obj, "realtimeCodesNXT") is { ValueKind: JsonValueKind.Array })
            cfg.RealtimeCodesNXT = GetStringList(obj, "realtimeCodesNXT");
        var ek = Json.GetString(obj, "stockExchKRX"); if (ek != null) cfg.StockExchKRX = ek;
        var en = Json.GetString(obj, "stockExchNXT"); if (en != null) cfg.StockExchNXT = en;

        // indices / 구버전 indexCode 호환
        var idx = GetStringList(obj, "indices");
        if (idx.Count > 0) cfg.Indices = idx;
        else { var one = Json.GetString(obj, "indexCode"); if (one != null) cfg.Indices = new() { one }; }

        // stocks / 구버전 stockCode 호환
        var stk = GetStringList(obj, "stocks");
        if (stk.Count > 0) cfg.Stocks = stk;
        else { var one = Json.GetString(obj, "stockCode"); if (one != null) cfg.Stocks = new() { one }; }

        return cfg.IsConfigured ? cfg : null;
    }

    public void Save()
    {
        Directory.CreateDirectory(ConfigDir);
        var opts = new JsonSerializerOptions
        {
            WriteIndented = true,
            // 한글이 \uXXXX 로 깨지지 않도록 그대로 기록
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        // 키 정렬을 macOS(sortedKeys)와 맞춤
        var map = new SortedDictionary<string, object>(StringComparer.Ordinal)
        {
            ["appkey"] = Appkey,
            ["appsecret"] = Appsecret,
            ["refreshSeconds"] = RefreshSeconds,
            ["showLabels"] = ShowLabels,
            ["showChange"] = ShowChange,
            ["useColor"] = UseColor,
            ["indices"] = Indices,
            ["stocks"] = Stocks,
            ["debug"] = Debug,
            ["useWebSocket"] = UseWebSocket,
            ["autoSwitchSession"] = AutoSwitchSession,
            ["realtimeCodesKRX"] = RealtimeCodesKRX,
            ["realtimeCodesNXT"] = RealtimeCodesNXT,
            ["stockExchKRX"] = StockExchKRX,
            ["stockExchNXT"] = StockExchNXT,
        };
        File.WriteAllText(ConfigFile, JsonSerializer.Serialize(map, opts), new UTF8Encoding(false));
    }

    static bool GetBool(JsonElement obj, string key, bool dflt)
    {
        var e = Json.Get(obj, key);
        if (!e.HasValue) return dflt;
        return e.Value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => dflt,
        };
    }

    static List<string> GetStringList(JsonElement obj, string key)
    {
        var list = new List<string>();
        var e = Json.Get(obj, key);
        if (e.HasValue && e.Value.ValueKind == JsonValueKind.Array)
            foreach (var item in e.Value.EnumerateArray())
            {
                var s = Json.AsString(item);
                if (!string.IsNullOrEmpty(s)) list.Add(s);
            }
        return list;
    }
}
