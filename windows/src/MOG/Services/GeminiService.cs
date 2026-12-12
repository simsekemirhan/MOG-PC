using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MOG.Services;

public sealed record GeminiModel(string Id, string DisplayName);

/// <summary>Google Gemini — Interactions API (POST /v1beta/interactions) istemcisi. Model listesi dinamik alınır.</summary>
public sealed class GeminiService
{
    private const string Base = "https://generativelanguage.googleapis.com/v1beta";
    public const string PreferredModel = "gemini-3.5-flash-lite";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(90) };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTime _last = DateTime.MinValue;

    public List<GeminiModel> Models { get; private set; } = new();

    /// <summary>Yalnızca biçim ön kontrolü: AIza… veya AQ.… ile başlayan, boşluksuz, güvenli karakterli anahtar. Asıl doğrulama API çağrısıyla yapılır.</summary>
    public static bool LooksLikeKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        key = key.Trim();
        if (key.Length < 20 || key.Length > 256) return false;
        if (!(key.StartsWith("AIza", StringComparison.Ordinal) || key.StartsWith("AQ.", StringComparison.Ordinal))) return false;
        return key.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.' or '~');
    }

    public string? Key => App.Ctx.Settings.GetGeminiKey();
    public string Model => string.IsNullOrEmpty(App.Ctx.Settings.Data.GeminiModel) ? PreferredModel : App.Ctx.Settings.Data.GeminiModel;

    private static HttpRequestMessage Req(HttpMethod m, string url, string key, JsonNode? body = null)
    {
        var r = new HttpRequestMessage(m, url);
        r.Headers.Add("x-goog-api-key", key);
        if (body != null) r.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        return r;
    }

    private static string ErrorText(HttpStatusCode code, string body)
    {
        string msg = body;
        try { msg = JsonNode.Parse(body)?["error"]?["message"]?.GetValue<string>() ?? body; } catch { }
        return code switch
        {
            HttpStatusCode.TooManyRequests => "Kota doldu (429). Ücretsiz katmanda biraz bekleyip tekrar deneyin. " + Trim(msg),
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Anahtar reddedildi (" + (int)code + "). " + Trim(msg),
            HttpStatusCode.BadRequest => "İstek hatası: " + Trim(msg),
            _ => $"Hata {(int)code}: {Trim(msg)}"
        };
    }
    private static string Trim(string s) => s.Length > 300 ? s[..300] + "…" : s;

    /// <summary>Anahtarla modelleri listeler (aynı zamanda anahtar doğrulaması).</summary>
    public async Task<(bool ok, string message)> LoadModelsAsync(string? key = null)
    {
        key ??= Key;
        if (!LooksLikeKey(key)) return (false, "Anahtar biçimi tanınmadı (AIza… veya AQ.… bekleniyor).");
        try
        {
            var list = new List<GeminiModel>();
            string? token = null;
            do
            {
                var url = $"{Base}/models?pageSize=200" + (token != null ? "&pageToken=" + Uri.EscapeDataString(token) : "");
                using var resp = await Http.SendAsync(Req(HttpMethod.Get, url, key!));
                var body = await resp.Content.ReadAsStringAsync();
                if (!resp.IsSuccessStatusCode) return (false, ErrorText(resp.StatusCode, body));
                var root = JsonNode.Parse(body)!;
                foreach (var m in root["models"]?.AsArray() ?? new JsonArray())
                {
                    var name = (m?["name"]?.GetValue<string>() ?? "").Replace("models/", "");
                    if (!name.StartsWith("gemini")) continue;
                    var methods = m?["supportedGenerationMethods"]?.AsArray().Select(x => x?.GetValue<string>() ?? "").ToList() ?? new();
                    if (methods.Count > 0 && !methods.Contains("generateContent") && !methods.Any(x => x.Contains("nteraction"))) continue;
                    if (new[] { "embedding", "tts", "image", "live", "audio", "robotics", "computer-use", "aqa", "native-audio" }.Any(name.Contains)) continue;
                    list.Add(new GeminiModel(name, m?["displayName"]?.GetValue<string>() ?? name));
                }
                token = root["nextPageToken"]?.GetValue<string>();
            } while (!string.IsNullOrEmpty(token));

            Models = list.OrderByDescending(m => m.Id.Contains("flash-lite")).ThenByDescending(m => m.Id, StringComparer.Ordinal).ToList();
            if (Models.Count == 0) return (false, "Bu anahtarla kullanılabilir Gemini modeli bulunamadı.");
            var cur = App.Ctx.Settings.Data.GeminiModel;
            if (string.IsNullOrEmpty(cur) || Models.All(m => m.Id != cur))
            {
                var pick = Models.FirstOrDefault(m => m.Id == PreferredModel) ?? Models.FirstOrDefault(m => m.Id.Contains("flash-lite")) ?? Models.FirstOrDefault(m => m.Id.Contains("flash")) ?? Models[0];
                App.Ctx.Settings.Data.GeminiModel = pick.Id;
            }
            App.Ctx.Settings.Save();
            return (true, $"{Models.Count} model bulundu.");
        }
        catch (TaskCanceledException) { return (false, "Zaman aşımı — bağlantınızı kontrol edin."); }
        catch (Exception ex) { return (false, "Bağlantı hatası: " + ex.Message); }
    }

    /// <summary>Seçili modelle küçük bir Interactions çağrısı yaparak bağlantıyı test eder.</summary>
    public async Task<(bool ok, string message)> TestAsync()
    {
        var key = Key;
        if (key == null) return (false, "Anahtar kayıtlı değil.");
        try
        {
            var (_, json, err) = await PostAsync(key, new JsonObject { ["model"] = Model, ["input"] = "Yalnızca OK yaz.", ["store"] = false });
            if (err != null) return (false, err);
            return (true, $"{Model} yanıt verdi: " + (ExtractText(json!) is { Length: > 0 } t ? t.Trim() : "(boş)"));
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    private async Task<(HttpStatusCode code, JsonNode? json, string? error)> PostAsync(string key, JsonObject body)
    {
        await _gate.WaitAsync();
        try
        {
            if (App.Ctx.Settings.Data.GeminiFreeTier)
            {
                var wait = TimeSpan.FromSeconds(3.5) - (DateTime.UtcNow - _last);   // ücretsiz kota: dakikadaki istek sayısını sınırla
                if (wait > TimeSpan.Zero) await Task.Delay(wait);
            }
            using var resp = await Http.SendAsync(Req(HttpMethod.Post, $"{Base}/interactions", key, body));
            _last = DateTime.UtcNow;
            var text = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode) return (resp.StatusCode, null, ErrorText(resp.StatusCode, text));
            return (resp.StatusCode, JsonNode.Parse(text), null);
        }
        finally { _gate.Release(); }
    }

    public static string ExtractText(JsonNode root)
    {
        var sb = new StringBuilder();
        void FromContent(JsonNode? c)
        {
            if (c is JsonValue v && v.TryGetValue<string>(out var s)) sb.Append(s);
            else if (c is JsonArray a) foreach (var p in a) { if (p?["text"] is JsonNode t) sb.Append(t.GetValue<string>()); else FromContent(p); }
            else if (c is JsonObject o && o["text"] is JsonNode t2) sb.Append(t2.GetValue<string>());
        }
        if (root["steps"] is JsonArray steps)
        {
            foreach (var st in steps)
                if (st?["type"]?.GetValue<string>() == "model_output") { FromContent(st["content"] ?? st["text"]); }
        }
        else if (root["outputs"] is JsonArray outs)
        {
            foreach (var o in outs) if (o?["type"]?.GetValue<string>() == "text") FromContent(o["text"]);
        }
        if (sb.Length == 0 && root["output_text"] is JsonNode ot) sb.Append(ot.GetValue<string>());
        return sb.ToString();
    }

    /// <summary>Kullanıcı mesajını gönderir; işlev çağrılarını yerel güvenli araçlarla çalıştırıp döngüyü tamamlar.</summary>
    public async Task<string> ChatAsync(string userText, JsonArray tools, string system, Func<string, JsonObject, Task<string>> exec, Action<string>? status = null, CancellationToken ct = default)
    {
        var key = Key;
        if (key == null) return "Gemini API anahtarı ayarlanmamış. Yapay Zekâ sayfasından veya Ayarlar → Gemini bölümünden anahtar ekleyin.";
        var s = App.Ctx.Settings.Data;
        string? prev = string.IsNullOrEmpty(s.LastInteractionId) ? null : s.LastInteractionId;
        JsonNode input = userText;
        int maxLoops = s.GeminiFreeTier ? 4 : 8;

        for (int i = 0; i < maxLoops; i++)
        {
            ct.ThrowIfCancellationRequested();
            var body = new JsonObject { ["model"] = Model, ["input"] = input.DeepClone(), ["tools"] = tools.DeepClone(), ["system_instruction"] = system };
            if (prev != null) body["previous_interaction_id"] = prev;
            var (_, json, err) = await PostAsync(key, body);
            if (err != null && prev != null && i == 0 && err.Contains("previous", StringComparison.OrdinalIgnoreCase))
            {   // eski etkileşim süresi dolmuş olabilir: sohbeti yeniden başlat
                prev = null; s.LastInteractionId = ""; body.Remove("previous_interaction_id");
                (_, json, err) = await PostAsync(key, body);
            }
            if (err != null) return "⚠ " + err;
            prev = json!["id"]?.GetValue<string>() ?? prev;
            s.LastInteractionId = prev ?? "";

            var calls = (json["steps"] as JsonArray)?.Where(x => x?["type"]?.GetValue<string>() == "function_call").ToList()
                        ?? (json["outputs"] as JsonArray)?.Where(x => x?["type"]?.GetValue<string>() == "function_call").ToList() ?? new();
            if (calls.Count == 0)
            {
                App.Ctx.Settings.Save();
                var text = ExtractText(json);
                return string.IsNullOrWhiteSpace(text) ? "(Model boş yanıt döndürdü.)" : text.Trim();
            }

            var results = new JsonArray();
            foreach (var c in calls)
            {
                var name = c!["name"]!.GetValue<string>();
                var id = c["id"]?.GetValue<string>() ?? "";
                var args = c["arguments"] as JsonObject ?? new JsonObject();
                status?.Invoke("⚙ " + name);
                string result;
                try { result = await exec(name, args); }
                catch (Exception ex) { result = JsonSerializer.Serialize(new { error = ex.Message }); }
                results.Add(new JsonObject
                {
                    ["type"] = "function_result", ["name"] = name, ["call_id"] = id,
                    ["result"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = result })
                });
            }
            input = results;
        }
        return "İşlem adım sınırına ulaştı. Lütfen isteği daha dar tanımlayın.";
    }

    public void ResetConversation() { App.Ctx.Settings.Data.LastInteractionId = ""; App.Ctx.Settings.Save(); }
}
