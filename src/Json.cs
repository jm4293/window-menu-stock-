using System.Globalization;
using System.Text.Json;

namespace StockBar;

/// <summary>
/// LS API 응답은 같은 필드가 문자열/숫자로 섞여 오므로 유연하게 파싱한다.
/// (Swift 버전의 anyToDouble / anyToInt / anyString 에 대응)
/// </summary>
static class Json
{
    public static string? AsString(JsonElement v)
    {
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.ToString(),
            _ => null,
        };
    }

    public static double? AsDouble(JsonElement v)
    {
        switch (v.ValueKind)
        {
            case JsonValueKind.Number:
                return v.GetDouble();
            case JsonValueKind.String:
                var t = (v.GetString() ?? "").Trim().Replace(",", "");
                if (t.Length == 0) return null;
                return double.TryParse(t, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : null;
            default:
                return null;
        }
    }

    public static int? AsInt(JsonElement v)
    {
        var d = AsDouble(v);
        return d.HasValue ? (int)d.Value : (int?)null;
    }

    /// <summary>obj 에서 key 로 element 를 꺼낸다(없으면 null).</summary>
    public static JsonElement? Get(JsonElement obj, string key)
    {
        if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var v))
            return v;
        return null;
    }

    public static string? GetString(JsonElement obj, string key)
    {
        var e = Get(obj, key);
        return e.HasValue ? AsString(e.Value) : null;
    }

    /// <summary>여러 후보 키 중 처음으로 숫자로 해석되는 값을 반환.</summary>
    public static double? FirstDouble(JsonElement obj, params string[] keys)
    {
        foreach (var k in keys)
        {
            var e = Get(obj, k);
            if (e.HasValue)
            {
                var d = AsDouble(e.Value);
                if (d.HasValue) return d;
            }
        }
        return null;
    }
}
