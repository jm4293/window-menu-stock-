using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;

namespace StockBar;

/// <summary>
/// 트레이 앱 본체. macOS AppDelegate(NSStatusItem + NSMenu)를 윈도우 NotifyIcon + ContextMenuStrip 로 포팅.
/// 윈도우 트레이는 텍스트를 못 넣으므로: 아이콘에 대표 등락%를 그리고, 전체 시세는 툴팁에 표시한다.
/// </summary>
sealed class TrayApp : ApplicationContext
{
    readonly NotifyIcon _tray;
    readonly Form _marshal;             // 백그라운드(웹소켓) → UI 스레드 마샬링용 숨김 폼
    readonly System.Windows.Forms.Timer _refreshTimer = new();
    System.Windows.Forms.Timer? _flashTimer;

    LSClient? _client;
    Config? _config;
    LSWebSocket? _ws;

    List<Quote> _quotes = new();
    string? _lastError;
    DateTime? _lastUpdate;

    readonly HashSet<string> _liveTick = new();
    readonly List<string> _wsLog = new();
    System.Windows.Forms.Timer? _sessionTimer;   // 정규장↔NXT 세션 변화 감시
    MarketSession _currentSession = MarketSession.Closed;

    // 값 변동 시 잠깐 색을 깜빡이기 위한 상태
    readonly Dictionary<string, double> _prevPrices = new();
    readonly Dictionary<string, (Color color, DateTime until)> _flash = new();
    const double FlashSeconds = 1.3;
    static readonly Color FlashUp = Color.FromArgb(255, 140, 140);
    static readonly Color FlashDown = Color.FromArgb(140, 194, 255);

    Icon? _currentIcon;

    public TrayApp()
    {
        _marshal = new Form { ShowInTaskbar = false, WindowState = FormWindowState.Minimized };
        _ = _marshal.Handle; // 핸들 강제 생성(이 스레드가 UI 스레드)

        _tray = new NotifyIcon
        {
            Visible = true,
            Icon = TrayIconRenderer.Placeholder(),
            Text = "주식 로딩…",
        };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowMenu(); };

        _refreshTimer.Tick += (_, _) => Refresh();

        // 메시지 루프(UI 동기화 컨텍스트)가 시작된 뒤 초기화해야
        // await 이후 UI 스레드로 정상 복귀한다.
        _marshal.BeginInvoke(new Action(Reload));
    }

    // 백그라운드 스레드 → UI 스레드
    void Post(Action a)
    {
        if (_marshal.IsHandleCreated && _marshal.InvokeRequired) _marshal.BeginInvoke(a);
        else a();
    }

    void ShowMenu()
    {
        // NotifyIcon 의 내부 ShowContextMenu 호출(좌클릭에서도 우클릭과 동일하게 메뉴 열기)
        var m = typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic);
        if (m != null) { m.Invoke(_tray, null); return; }
        // 폴백: 커서 위치에 직접 표시
        _tray.ContextMenuStrip?.Show(Cursor.Position);
    }

    // ---- 로드/갱신 ----

    void Reload()
    {
        _refreshTimer.Stop();
        _sessionTimer?.Stop(); _sessionTimer?.Dispose(); _sessionTimer = null;
        _ws?.Close(); _ws = null;
        _liveTick.Clear();
        _config = Config.Load();

        if (_config is { } cfg)
        {
            _client = new LSClient(cfg.Appkey, cfg.Appsecret);
            _refreshTimer.Interval = Math.Max(2, cfg.RefreshSeconds) * 1000;
            _refreshTimer.Start();
            Refresh();
            if (cfg.UseWebSocket)
            {
                StartWebSocket();
                // 30초마다 세션(정규장↔NXT↔장마감) 변화를 감지해 자동 재구독
                _sessionTimer = new System.Windows.Forms.Timer { Interval = 30_000 };
                _sessionTimer.Tick += (_, _) => CheckSessionChange();
                _sessionTimer.Start();
            }
        }
        else
        {
            _client = null;
            _quotes = new();
            _lastError = "API 키 입력 필요 (메뉴 → API 키 설정)";
            // 키가 없으면 설정 창을 한 번 띄워준다
            PromptSetupIfNeeded();
        }
        UpdateTrayDisplay();
        BuildMenu();
    }

    void PromptSetupIfNeeded()
    {
        var res = Dialogs.Setup();
        if (res is { } r)
        {
            var cfg = Config.Load() ?? new Config();
            cfg.Appkey = r.appkey;
            cfg.Appsecret = r.appsecret;
            cfg.Save();
            Reload();
        }
    }

    // REST 스냅샷: 기준가·이름·지수 갱신 (실시간 들어온 종목은 가격 유지)
    async void Refresh()
    {
        if (_client is not { } client || _config is not { } cfg) return;

        var result = new List<Quote>();
        string? firstError = null;
        foreach (var code in cfg.Indices)
            try { result.Add(await client.FetchIndexAsync(code)); }
            catch (Exception e) { firstError ??= e.Message; }
        // 세션별 거래소 구분: 정규장=KRX, 그 외=통합(NXT 반영)
        var exch = Market.Current() == MarketSession.Krx ? cfg.StockExchKRX : cfg.StockExchNXT;
        foreach (var code in cfg.Stocks)
            try { result.Add(await client.FetchStockAsync(code, exch)); }
            catch (Exception e) { firstError ??= e.Message; }

        // (await 이후 UI 스레드로 복귀됨)
        if (result.Count > 0)
        {
            var merged = new List<Quote>();
            foreach (var q in result)
            {
                if (!q.IsIndex && _liveTick.Contains(q.Code) &&
                    _quotes.FirstOrDefault(x => x.Code == q.Code && !x.IsIndex) is { } live)
                {
                    // 실시간 가격 유지, 기준가/이름만 REST로 갱신
                    merged.Add(Quote.Make(q.Code, q.Name, live.Price, q.Base, false));
                }
                else merged.Add(q);
            }

            if (_config?.UseColor ?? true)
                foreach (var q in merged)
                    if (_prevPrices.TryGetValue(q.Code, out var old) && old != q.Price)
                        _flash[q.Code] = (q.Price > old ? FlashUp : FlashDown, DateTime.Now.AddSeconds(FlashSeconds));

            foreach (var q in merged) _prevPrices[q.Code] = q.Price;
            _quotes = merged;
            _lastError = null;
        }
        else _lastError = firstError;

        _lastUpdate = DateTime.Now;
        UpdateTrayDisplay();
        BuildMenu();
        ScheduleFlashRevert();
    }

    // ---- 웹소켓 ----

    async void StartWebSocket()
    {
        if (_client is not { } client || _config is not { } cfg || !cfg.UseWebSocket) return;
        _currentSession = Market.Current();
        if (_currentSession == MarketSession.Closed)
        {
            _wsLog.Add($"장마감 시간 — 실시간 미연결 ({Market.SeoulTimeString()} KST)");
            return;
        }
        try
        {
            var tok = await client.AccessTokenAsync();
            ConnectWS(tok, cfg);
        }
        catch (Exception e) { _wsLog.Add("토큰 오류: " + e.Message); }
    }

    // 세션(정규장↔NXT↔장마감)이 바뀌면 웹소켓을 새 세션 코드로 재구독
    void CheckSessionChange()
    {
        if (_config is not { } cfg || !cfg.UseWebSocket || !cfg.AutoSwitchSession) return;
        var s = Market.Current();
        if (s == _currentSession) return;
        _currentSession = s;
        _wsLog.Add($"⟳ 세션 전환 → {Market.Label(s)} ({Market.SeoulTimeString()} KST)");
        _ws?.Close(); _ws = null;
        if (s == MarketSession.Closed)   // 장마감: 실시간 종료, 마지막 가격은 유지
        {
            UpdateTrayDisplay(); BuildMenu(); return;
        }
        StartWebSocket();
        UpdateTrayDisplay(); BuildMenu();
    }

    // 현재 세션에 맞는 실시간 체결 코드
    List<string> RealtimeCodesForCurrentSession(Config cfg)
    {
        if (cfg.AutoSwitchSession && _currentSession == MarketSession.Nxt) return cfg.RealtimeCodesNXT;
        return cfg.RealtimeCodesKRX;   // 정규장 또는 자동전환 OFF
    }

    void ConnectWS(string token, Config cfg)
    {
        var codes = RealtimeCodesForCurrentSession(cfg);
        _wsLog.Add($"연결: {Market.Label(_currentSession)} 세션 · 구독 [{string.Join(", ", codes)}] ({Market.SeoulTimeString()} KST)");

        var subs = new List<(string, string)>();
        foreach (var code in cfg.Stocks)
            foreach (var tr in codes)                 // 정규장=KRX(S3_/K3_), 그 외=NXT(NS3)
                subs.Add((tr, code));

        var sock = new LSWebSocket(token, subs);
        sock.OnRaw = text => Post(() =>
        {
            _wsLog.Add($"[{Market.SeoulTimeStringSec()}] {text}");
            if (_wsLog.Count > 60) _wsLog.RemoveRange(0, _wsLog.Count - 60);
        });
        sock.OnMessage = (_, trKey, body) =>
        {
            var price = Json.FirstDouble(body, "price", "jisu", "pricejisu", "cur", "now") ?? 0;
            Post(() => ApplyTick(trKey, price));
        };
        sock.Connect();
        _ws = sock;
    }

    void ApplyTick(string code, double price)
    {
        if (price <= 0) return;
        var i = _quotes.FindIndex(q => q.Code == code && !q.IsIndex);
        if (i < 0) return;

        var old = _quotes[i].Price;
        var q = _quotes[i];
        _liveTick.Add(code);
        _quotes[i] = Quote.Make(q.Code, q.Name, price, q.Base, false);
        if ((_config?.UseColor ?? true) && old != price && old > 0)
            _flash[code] = (price > old ? FlashUp : FlashDown, DateTime.Now.AddSeconds(FlashSeconds));
        _prevPrices[code] = price;
        UpdateTrayDisplay();
        ScheduleFlashRevert();
    }

    // ---- 트레이 표시(아이콘 + 툴팁) ----

    void UpdateTrayDisplay()
    {
        if (_quotes.Count == 0)
        {
            SetIcon(TrayIconRenderer.Placeholder());
            _tray.Text = Clip(_lastError != null ? "⚠ " + _lastError : "주식 로딩…");
            return;
        }

        var showLabels = _config?.ShowLabels ?? true;
        var showChange = _config?.ShowChange ?? true;
        var useColor = _config?.UseColor ?? true;
        var now = DateTime.Now;

        // 툴팁: 전체 시세를 줄바꿈으로 (윈도우 트레이의 '메뉴바 텍스트' 대체)
        var sb = new StringBuilder();
        foreach (var q in _quotes)
        {
            if (sb.Length > 0) sb.Append('\n');
            if (showLabels) sb.Append(q.Name).Append(' ');
            sb.Append(q.ValueText(showChange));
        }
        _tray.Text = Clip(sb.ToString());

        // 아이콘: 대표 1~2개 항목의 화살표+등락%
        Quote q0 = _quotes[0];
        var c0 = IconColor(q0, useColor, now);
        var l0 = $"{Quote.Arrow(q0.Sign)}{Quote.FormatNumber(q0.Diff, 1)}";
        if (_quotes.Count >= 2)
        {
            var q1 = _quotes[1];
            var c1 = IconColor(q1, useColor, now);
            var l1 = $"{Quote.Arrow(q1.Sign)}{Quote.FormatNumber(q1.Diff, 1)}";
            SetIcon(TrayIconRenderer.Render(l0, c0, l1, c1));
        }
        else SetIcon(TrayIconRenderer.Render(l0, c0));
    }

    Color IconColor(Quote q, bool useColor, DateTime now)
    {
        if (useColor && _flash.TryGetValue(q.Code, out var f) && now < f.until) return f.color;
        return Quote.ColorForSign(q.Sign);
    }

    void SetIcon(Icon icon)
    {
        _tray.Icon = icon;
        _currentIcon?.Dispose();
        _currentIcon = icon;
    }

    static string Clip(string s)
    {
        s = s.Replace("\r", "");
        return s.Length <= 127 ? s : s.Substring(0, 124) + "…";
    }

    void ScheduleFlashRevert()
    {
        _flashTimer?.Stop();
        _flashTimer?.Dispose();
        if (_flash.Count == 0) return;
        var maxUntil = _flash.Values.Max(v => v.until);
        var ms = (maxUntil - DateTime.Now).TotalMilliseconds + 50;
        if (ms <= 0) { UpdateTrayDisplay(); return; }
        _flashTimer = new System.Windows.Forms.Timer { Interval = (int)ms };
        _flashTimer.Tick += (_, _) => { _flashTimer!.Stop(); UpdateTrayDisplay(); };
        _flashTimer.Start();
    }

    // ---- 메뉴 ----

    void BuildMenu()
    {
        var menu = new ContextMenuStrip { ShowImageMargin = false };
        var mono = new Font("Consolas", 9.5f);

        if (_quotes.Count == 0 && _lastError != null)
        {
            menu.Items.Add(Disabled("⚠ " + _lastError));
        }
        else
        {
            foreach (var q in _quotes)
            {
                var it = new ToolStripMenuItem(q.LineText) { Font = mono, ForeColor = Quote.ColorForSign(q.Sign) };
                menu.Items.Add(it); // 클릭 핸들러 없음 = 동작 없음
            }
        }

        // 지수 값이 0이면 진단: 실제 응답 필드 표시
        if (_quotes.Any(q => q.IsIndex && q.Price == 0) && _client?.LastIndexBlock is { } blk
            && blk.ValueKind == JsonValueKind.Object)
        {
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Disabled("▼ 지수 응답 필드 (진단)"));
            foreach (var p in blk.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                menu.Items.Add(Disabled($"{p.Name} = {p.Value}", 8.5f));
        }

        menu.Items.Add(new ToolStripSeparator());
        if (_lastUpdate is { } t)
            menu.Items.Add(Disabled("마지막 갱신: " + t.ToString("HH:mm:ss")));

        // 현재 세션·거래소 표시
        {
            var s = Market.Current();
            var exch = s == MarketSession.Krx ? (_config?.StockExchKRX ?? "") : (_config?.StockExchNXT ?? "U");
            var exchLabel = exch.Length == 0 ? "KRX" : (exch == "U" ? "통합" : (exch == "N" ? "NXT" : exch));
            menu.Items.Add(Disabled($"시세: {Market.Label(s)} · {exchLabel} ({Market.SeoulTimeString()} KST)"));
        }

        Add(menu, "지금 새로고침", (_, _) => Refresh());
        Add(menu, "종목 추가…", (_, _) => AddStock());

        // 종목 삭제 서브메뉴
        var removeItem = new ToolStripMenuItem("종목 삭제");
        foreach (var code in _config?.Stocks ?? new())
        {
            var nm = _quotes.FirstOrDefault(q => q.Code == code && !q.IsIndex)?.Name ?? code;
            var sub = new ToolStripMenuItem($"{nm} ({code})");
            var c = code;
            sub.Click += (_, _) => RemoveStock(c);
            removeItem.DropDownItems.Add(sub);
        }
        removeItem.Enabled = removeItem.DropDownItems.Count > 0;
        menu.Items.Add(removeItem);

        menu.Items.Add(new ToolStripSeparator());

        // 토글
        AddCheck(menu, "종목명 표시", _config?.ShowLabels ?? true, () => Toggle(c => c.ShowLabels = !c.ShowLabels));
        AddCheck(menu, "등락 표시", _config?.ShowChange ?? true, () => Toggle(c => c.ShowChange = !c.ShowChange));
        AddCheck(menu, "변동 시 색상 깜빡임", _config?.UseColor ?? true, () => Toggle(c => c.UseColor = !c.UseColor));

        // 지수 표시 토글
        var idxItem = new ToolStripMenuItem("지수 표시");
        foreach (var (nm, code) in new[] { ("코스피", "001"), ("코스닥", "301") })
        {
            var it = new ToolStripMenuItem(nm) { Checked = _config?.Indices.Contains(code) ?? false };
            var c = code;
            it.Click += (_, _) => ToggleIndex(c);
            idxItem.DropDownItems.Add(it);
        }
        menu.Items.Add(idxItem);

        menu.Items.Add(new ToolStripSeparator());
        Add(menu, "지수 응답 보기(진단)", (_, _) => DiagnoseRaw("t1511", "지수(t1511) 원본 응답"));
        Add(menu, "주식 응답 보기(진단)", (_, _) => DiagnoseRaw("t1102", "주식(t1102) 원본 응답"));
        Add(menu, "실시간 응답 보기(진단)", (_, _) => DiagnoseRealtime());
        Add(menu, "API 키 설정…", (_, _) => EditKeys());
        Add(menu, "설정 파일 열기", (_, _) => OpenConfig());
        if (_config?.Debug ?? false)
            Add(menu, "디버그 로그 보기", (_, _) => OpenDebug());
        Add(menu, "설정 다시 불러오기", (_, _) => Reload());
        menu.Items.Add(new ToolStripSeparator());
        Add(menu, "종료", (_, _) => Quit());

        _tray.ContextMenuStrip = menu;
    }

    static ToolStripMenuItem Disabled(string text, float? fontPx = null)
    {
        var it = new ToolStripMenuItem(text) { Enabled = false };
        if (fontPx is { } px) it.Font = new Font("Consolas", px);
        return it;
    }

    static void Add(ContextMenuStrip menu, string title, EventHandler onClick)
    {
        var it = new ToolStripMenuItem(title);
        it.Click += onClick;
        menu.Items.Add(it);
    }

    static void AddCheck(ContextMenuStrip menu, string title, bool check, Action onClick)
    {
        var it = new ToolStripMenuItem(title) { Checked = check };
        it.Click += (_, _) => onClick();
        menu.Items.Add(it);
    }

    // ---- 액션 ----

    void Toggle(Action<Config> mutate)
    {
        if (_config is not { } cfg) return;
        mutate(cfg);
        cfg.Save();
        UpdateTrayDisplay();
        BuildMenu();
    }

    void ToggleIndex(string code)
    {
        if (_config is not { } cfg) return;
        if (cfg.Indices.Contains(code))
        {
            cfg.Indices.RemoveAll(x => x == code);
            _quotes.RemoveAll(q => q.IsIndex && q.Code == code);
        }
        else
        {
            cfg.Indices.Add(code);
            cfg.Indices.Sort(StringComparer.Ordinal);
        }
        cfg.Save();
        UpdateTrayDisplay();
        BuildMenu();
        Refresh();
    }

    void RemoveStock(string code)
    {
        if (_config is not { } cfg) return;
        cfg.Stocks.RemoveAll(x => x == code);
        cfg.Save();
        _quotes.RemoveAll(q => q.Code == code);
        UpdateTrayDisplay();
        BuildMenu();
        Refresh();
    }

    void AddStock()
    {
        var input = Dialogs.Prompt("종목 추가",
            "6자리 종목코드 또는 종목명을 입력하세요.\n예: 005930  또는  삼성전자");
        if (string.IsNullOrEmpty(input)) return;

        if (input.Length == 6 && input.All(char.IsDigit)) AddCode(input);
        else SearchAndAdd(input);
    }

    void AddCode(string code)
    {
        if (_config is not { } cfg) return;
        if (!cfg.Stocks.Contains(code)) cfg.Stocks.Add(code);
        cfg.Save();
        BuildMenu();
        Refresh();
    }

    async void SearchAndAdd(string keyword)
    {
        if (_client is not { } client) return;
        try
        {
            var matches = await client.SearchStocksAsync(keyword);
            if (matches.Count == 0)
                Dialogs.Info("검색 결과 없음", $"'{keyword}' 에 해당하는 종목이 없습니다.\n6자리 종목코드로 추가해 보세요.");
            else if (matches.Count == 1 || matches[0].name == keyword)
            {
                var m = matches[0];
                AddCode(m.code);
                Dialogs.Info("추가됨", $"{m.name} ({m.code})");
            }
            else
            {
                var list = string.Join("\n", matches.Take(12).Select(m => $"{m.name} ({m.code})"));
                Dialogs.Info("여러 종목이 검색됨", $"원하는 종목의 6자리 코드로 다시 추가하세요:\n\n{list}");
            }
        }
        catch (Exception e)
        {
            Dialogs.Info("검색 실패", $"{e.Message}\n6자리 종목코드로 직접 추가해 주세요.");
        }
    }

    void DiagnoseRaw(string trCd, string title)
    {
        var raw = _client?.LastResponses.GetValueOrDefault(trCd)
                  ?? "(아직 응답이 없습니다 — '지금 새로고침' 후 다시 시도)";
        Dialogs.TextViewer(title + "  (Ctrl+A 전체선택 → Ctrl+C 복사)", Pretty(raw));
    }

    void DiagnoseRealtime()
    {
        var s = Market.Current();
        var codes = _config is { } c ? string.Join(", ", RealtimeCodesForCurrentSession(c)) : "";
        var header = $"현재 세션: {Market.Label(s)}  ({Market.SeoulTimeString()} KST)\n구독 코드: [{codes}]\n";
        if (s == MarketSession.Closed) header += "장마감 시간 — 실시간 미연결 상태입니다.\n";
        header += "\n";
        var body = _wsLog.Count == 0
            ? "(아직 실시간 메시지가 없습니다 — 운영시간에 잠시 후 다시 시도)"
            : string.Join("\n", _wsLog.TakeLast(40));
        Dialogs.TextViewer("실시간(웹소켓) 진단  (Ctrl+A → Ctrl+C)", header + body);
    }

    void EditKeys()
    {
        var cur = Config.Load() ?? new Config();
        var res = Dialogs.Setup(cur.Appkey.Contains("여기에") ? "" : cur.Appkey,
                                cur.Appsecret.Contains("여기에") ? "" : cur.Appsecret);
        if (res is { } r)
        {
            cur.Appkey = r.appkey;
            cur.Appsecret = r.appsecret;
            cur.Save();
            Reload();
        }
    }

    void OpenConfig()
    {
        if (!File.Exists(Config.ConfigFile)) Config.Load(); // 템플릿 생성
        OpenPath(Config.ConfigFile);
    }

    void OpenDebug()
    {
        var sb = new StringBuilder($"# StockBar 디버그 로그 — {DateTime.Now}\n\n");
        foreach (var (tr, raw) in _client?.LastResponses ?? new())
            sb.Append("## ").Append(tr).Append('\n').Append(raw).Append("\n\n");
        File.WriteAllText(Config.DebugLogFile, sb.ToString(), new UTF8Encoding(false));
        OpenPath(Config.DebugLogFile);
    }

    static void OpenPath(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception e) { Dialogs.Info("열기 실패", e.Message); }
    }

    static string Pretty(string raw)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            return JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            });
        }
        catch { return raw; }
    }

    void Quit()
    {
        _refreshTimer.Stop();
        _sessionTimer?.Stop();
        _ws?.Close();
        _tray.Visible = false;
        _tray.Dispose();
        ExitThread();
    }
}
