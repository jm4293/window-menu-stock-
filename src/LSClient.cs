using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace StockBar;

/// <summary>LS증권 OpenAPI REST 클라이언트. (Swift LSClient 포팅)</summary>
sealed class LSClient
{
    const string Base = "https://openapi.ls-sec.co.kr:8080";
    readonly string _appkey;
    readonly string _appsecret;
    readonly HttpClient _http = new();

    string? _cachedToken;
    DateTime _tokenExpiry = DateTime.MinValue;

    // 디버그용
    public readonly Dictionary<string, string> LastResponses = new();
    public JsonElement? LastIndexBlock;

    // 종목 마스터 캐시
    List<(string code, string name)> _stockMaster = new();

    public LSClient(string appkey, string appsecret)
    {
        _appkey = appkey;
        _appsecret = appsecret;
        _http.Timeout = TimeSpan.FromSeconds(15);
    }

    public Task<string> AccessTokenAsync() => TokenAsync();

    async Task<string> TokenAsync()
    {
        if (_cachedToken != null && DateTime.UtcNow < _tokenExpiry) return _cachedToken;

        var body = $"grant_type=client_credentials&appkey={_appkey}&appsecretkey={_appsecret}&scope=oob";
        using var req = new HttpRequestMessage(HttpMethod.Post, Base + "/oauth2/token");
        req.Content = new StringContent(body, Encoding.UTF8, "application/x-www-form-urlencoded");

        using var resp = await _http.SendAsync(req).ConfigureAwait(false);
        var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new ApiException($"HTTP {(int)resp.StatusCode} {Truncate(text, 120)}");

        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        var tok = Json.GetString(root, "access_token");
        if (tok == null) throw new ApiException("응답 파싱 실패(token)");

        _cachedToken = tok;
        var expires = Json.FirstDouble(root, "expires_in") ?? 86400;
        _tokenExpiry = DateTime.UtcNow.AddSeconds(expires - 60);
        return tok;
    }

    async Task<JsonElement> QueryAsync(string path, string trCd, string inBlock, Dictionary<string, object> parms)
    {
        var tok = await TokenAsync().ConfigureAwait(false);
        using var req = new HttpRequestMessage(HttpMethod.Post, Base + path);
        var payload = JsonSerializer.Serialize(new Dictionary<string, object> { [inBlock] = parms });
        req.Content = new StringContent(payload, Encoding.UTF8, "application/json");
        // LS는 charset 표기를 요구 → 헤더를 명시적으로 세팅
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        req.Headers.TryAddWithoutValidation("authorization", "Bearer " + tok);
        req.Headers.TryAddWithoutValidation("tr_cd", trCd);
        req.Headers.TryAddWithoutValidation("tr_cont", "N");
        req.Headers.TryAddWithoutValidation("tr_cont_key", "");

        using var resp = await _http.SendAsync(req).ConfigureAwait(false);
        var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
        LastResponses[trCd] = text;
        if (!resp.IsSuccessStatusCode)
            throw new ApiException($"HTTP {(int)resp.StatusCode} {Truncate(text, 120)}");

        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    /// <summary>주식 현재가 — t1102. exchgubun: ""=KRX, "N"=NXT, "U"=통합(KRX+NXT)</summary>
    public async Task<Quote> FetchStockAsync(string code, string exchgubun = "")
    {
        var parms = new Dictionary<string, object> { ["shcode"] = code };
        if (exchgubun.Length > 0) parms["exchgubun"] = exchgubun;
        var obj = await QueryAsync("/stock/market-data", "t1102", "t1102InBlock", parms).ConfigureAwait(false);
        var outBlock = Json.Get(obj, "t1102OutBlock");
        if (!outBlock.HasValue) throw new ApiException("응답 파싱 실패(t1102OutBlock)");
        var o = outBlock.Value;

        var price = Json.FirstDouble(o, "price") ?? 0;
        var baseVal = Json.FirstDouble(o, "recprice", "jnilclose") ?? 0;
        if (baseVal == 0) baseVal = price - (Json.FirstDouble(o, "change") ?? 0);
        var name = Json.GetString(o, "hname") ?? code;
        return Quote.Make(code, name, price, baseVal, false);
    }

    /// <summary>업종 현재가(지수) — t1511. 필드명이 환경마다 달라 다중 후보 탐색.</summary>
    public async Task<Quote> FetchIndexAsync(string code)
    {
        var obj = await QueryAsync("/indtp/market-data", "t1511", "t1511InBlock",
            new() { ["upcode"] = code }).ConfigureAwait(false);
        var outBlock = Json.Get(obj, "t1511OutBlock") ?? Json.Get(obj, "t1511OutBlock1");
        var o = outBlock ?? obj;
        LastIndexBlock = o;

        var price = Json.FirstDouble(o, "pricejisu", "jisu", "price", "sijisu") ?? 0;
        var baseVal = Json.FirstDouble(o, "jniljisu") ?? 0;
        if (baseVal == 0) baseVal = price - (Json.FirstDouble(o, "change", "diffval") ?? 0);
        var name = code == "001" ? "코스피" : (code == "301" ? "코스닥" : $"지수{code}");
        return Quote.Make(code, name, price, baseVal, true);
    }

    /// <summary>종목명/코드 검색 — t8436 (전체 마스터 캐시 후 부분일치)</summary>
    public async Task<List<(string code, string name)>> SearchStocksAsync(string keyword)
    {
        if (_stockMaster.Count == 0)
        {
            var obj = await QueryAsync("/stock/etc", "t8436", "t8436InBlock",
                new() { ["gubun"] = "0" }).ConfigureAwait(false);
            var arr = Json.Get(obj, "t8436OutBlock");
            if (!arr.HasValue || arr.Value.ValueKind != JsonValueKind.Array)
                throw new ApiException("응답 파싱 실패(t8436OutBlock)");
            var list = new List<(string, string)>();
            foreach (var item in arr.Value.EnumerateArray())
            {
                var c = Json.GetString(item, "shcode");
                var n = Json.GetString(item, "hname");
                if (c != null && n != null) list.Add((c, n));
            }
            _stockMaster = list;
        }

        var q = keyword.Trim();
        return _stockMaster
            .Where(x => x.name.Contains(q))
            .OrderBy(x => x.name.Length)
            .ToList();
    }

    static string Truncate(string s, int n) => s.Length <= n ? s : s.Substring(0, n);
}

sealed class ApiException : Exception
{
    public ApiException(string msg) : base(msg) { }
}
