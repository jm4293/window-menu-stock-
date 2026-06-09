using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace StockBar;

/// <summary>
/// LS 실시간 웹소켓. 종목별 체결을 구독한다. (Swift LSWebSocket 포팅)
/// 연결이 끊기면 3초 후 자동 재연결. KeepAlive(30s)로 핑 자동 전송.
/// </summary>
sealed class LSWebSocket
{
    static readonly Uri Url = new("wss://openapi.ls-sec.co.kr:9443/websocket");
    readonly string _token;
    readonly List<(string cd, string key)> _subs;
    ClientWebSocket? _ws;
    CancellationTokenSource? _cts;
    volatile bool _closed;

    public Action<string, string, JsonElement>? OnMessage;  // (trCd, trKey, body)
    public Action<string>? OnRaw;

    public LSWebSocket(string token, IEnumerable<(string, string)> subscriptions)
    {
        _token = token;
        _subs = subscriptions.Select(s => (s.Item1, s.Item2)).ToList();
    }

    public void Connect()
    {
        _cts = new CancellationTokenSource();
        _ = RunAsync(_cts.Token);
    }

    public void Close()
    {
        _closed = true;
        try { _cts?.Cancel(); } catch { }
        try { _ws?.Abort(); } catch { }
        _ws?.Dispose();
    }

    async Task RunAsync(CancellationToken ct)
    {
        while (!_closed && !ct.IsCancellationRequested)
        {
            try
            {
                _ws = new ClientWebSocket();
                _ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
                await _ws.ConnectAsync(Url, ct).ConfigureAwait(false);

                OnRaw?.Invoke($"[OPEN] 웹소켓 연결됨 — 구독 {_subs.Count}건 전송");
                foreach (var s in _subs)
                {
                    await SendAsync("3", s.cd, s.key, ct).ConfigureAwait(false);
                    OnRaw?.Invoke($"[SUB→] {s.cd} / {s.key}");
                }

                await ReceiveLoopAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception e)
            {
                if (!_closed) OnRaw?.Invoke($"[FAIL] 연결/수신 오류: {e.Message} → 3초 후 재연결");
            }

            if (_closed || ct.IsCancellationRequested) break;
            try { await Task.Delay(3000, ct).ConfigureAwait(false); } catch { break; }
            if (_closed || ct.IsCancellationRequested) break;
            OnRaw?.Invoke("[RECONNECT] 재연결 시도");
        }
    }

    async Task ReceiveLoopAsync(CancellationToken ct)
    {
        var buf = new byte[16 * 1024];
        var sb = new StringBuilder();
        while (!_closed && _ws!.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            WebSocketReceiveResult result;
            sb.Clear();
            do
            {
                result = await _ws.ReceiveAsync(new ArraySegment<byte>(buf), ct).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    OnRaw?.Invoke($"[CLOSE] 서버가 연결 종료 code={_ws.CloseStatus} {_ws.CloseStatusDescription}");
                    return; // 루프 종료 → 재연결
                }
                sb.Append(Encoding.UTF8.GetString(buf, 0, result.Count));
            } while (!result.EndOfMessage);

            Handle(sb.ToString());
        }
    }

    async Task SendAsync(string trType, string trCd, string trKey, CancellationToken ct)
    {
        try
        {
            var msg = new Dictionary<string, object>
            {
                ["header"] = new Dictionary<string, object> { ["token"] = _token, ["tr_type"] = trType },
                ["body"] = new Dictionary<string, object> { ["tr_cd"] = trCd, ["tr_key"] = trKey },
            };
            var data = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(msg));
            await _ws!.SendAsync(new ArraySegment<byte>(data), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) { OnRaw?.Invoke($"[SEND-FAIL] {trCd}: {e.Message}"); }
    }

    void Handle(string text)
    {
        OnRaw?.Invoke(text);
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var header = Json.Get(root, "header");
            var trCd = header.HasValue ? (Json.GetString(header.Value, "tr_cd") ?? "") : "";
            var trKey = header.HasValue ? (Json.GetString(header.Value, "tr_key") ?? "") : "";
            var body = Json.Get(root, "body");
            if (body.HasValue && body.Value.ValueKind == JsonValueKind.Object)
                OnMessage?.Invoke(trCd, trKey, body.Value.Clone());
        }
        catch { /* 무시 */ }
    }
}
