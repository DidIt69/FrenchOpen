using System.Net;
using System.Text.Json;

// Bot autonome de simulation des tables de marque Kata & Kumité (FrenchOpen)
// Exemple : dotnet run --project tools/FrenchOpen.Bot.Table -- --url http://localhost:5000 --tatami 0 --interval 1800

string? explicitUrl = GetArg(args, "--url");
int tatamiId = int.TryParse(GetArg(args, "--tatami"), out var t) ? t : 0; // 0 = tous les tatamis
int intervalMs = int.TryParse(GetArg(args, "--interval"), out var i) ? Math.Max(300, i) : 1800;
string? user = GetArg(args, "--user");
string? pass = GetArg(args, "--password");

using var handler = new HttpClientHandler
{
    CookieContainer = new CookieContainer(),
    ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
};
string baseUrl = await ResolveBaseUrlAsync(explicitUrl, handler);
using var http = new HttpClient(handler) { BaseAddress = new Uri(baseUrl.TrimEnd('/')) };

Console.WriteLine($"🥋 Bot Tables de Marque démarré -> {baseUrl} ({(tatamiId > 0 ? $"Tatami {tatamiId}" : "Tous tatamis")}, intervalle {intervalMs}ms)");

if (!string.IsNullOrWhiteSpace(user))
{
    var form = new FormUrlEncodedContent(new Dictionary<string, string>
    {
        ["username"] = user,
        ["password"] = pass ?? ""
    });
    await http.PostAsync("/api/auth/login", form);
}

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

while (!cts.IsCancellationRequested)
{
    try
    {
        var resp = await http.PostAsync($"/api/bots/table/step?tatamiId={tatamiId}", null, cts.Token);

        if (!resp.IsSuccessStatusCode)
        {
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] ❌ HTTP {(int)resp.StatusCode} ({resp.ReasonPhrase})");
        }
        else
        {
            var json = await resp.Content.ReadAsStringAsync(cts.Token);
            using var doc = JsonDocument.Parse(json);
            bool done = doc.RootElement.TryGetProperty("done", out var d) && d.GetBoolean();
            string msg = doc.RootElement.TryGetProperty("message", out var m) ? (m.GetString() ?? json) : json;
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {msg}");
            if (done)
            {
                await Task.Delay(3000, cts.Token);
                continue;
            }
        }
    }
    catch (OperationCanceledException)
    {
        break;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] ⚠️ Erreur connexion : {ex.InnerException?.Message ?? ex.Message}");
    }

    try { await Task.Delay(intervalMs, cts.Token); } catch (OperationCanceledException) { break; }
}

Console.WriteLine("🥋 Bot Tables de Marque arrêté.");

static async Task<string> ResolveBaseUrlAsync(string? explicitUrl, HttpClientHandler handler)
{
    if (!string.IsNullOrWhiteSpace(explicitUrl)) return explicitUrl;
    string[] candidates = ["https://localhost:7048", "http://localhost:5136", "http://localhost:5000"];
    using var probe = new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(2) };
    foreach (var candidate in candidates)
    {
        try
        {
            using var resp = await probe.GetAsync($"{candidate}/api/bots/status");
            if (resp.IsSuccessStatusCode || resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Redirect)
                return candidate;
        }
        catch { }
    }
    return candidates[0];
}

static string? GetArg(string[] args, string name)
{
    for (int i = 0; i < args.Length - 1; i++)
    {
        if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            return args[i + 1];
    }
    return null;
}
