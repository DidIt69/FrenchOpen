using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using FrenchOpen.Core.Enums;
using FrenchOpen.Core.Services;
using FrenchOpen.Infrastructure.Data;
using FrenchOpen.Infrastructure.Services;
using FrenchOpen.Web.Components;
using FrenchOpen.Web.Services;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents(options =>
    {
        // Augmente les timeouts pour les connexions lentes (Safari, mobile)
        options.DisconnectedCircuitRetentionPeriod = TimeSpan.FromMinutes(5);
    });

// SignalR : configuration pour compatibilité Safari / iOS
// Safari peut bloquer les WebSockets dans certains contextes (ITP, proxy).
// On active le fallback LongPolling pour garantir le fonctionnement.
builder.Services.AddSignalR(options =>
{
    options.EnableDetailedErrors = builder.Environment.IsDevelopment();
    options.ClientTimeoutInterval = TimeSpan.FromSeconds(60);
    options.HandshakeTimeout = TimeSpan.FromSeconds(30);
    options.KeepAliveInterval = TimeSpan.FromSeconds(15);
});

// Reverse proxy (Azure App Service) : lit X-Forwarded-Proto et X-Forwarded-For
// pour que Request.IsHttps reflète correctement HTTPS derrière le load balancer Azure.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// Authentication & Authorization Services (Cookie Scheme for HTTP & Cascading State)
builder.Services.AddAuthentication(options =>
{
    options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    options.DefaultAuthenticateScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    options.DefaultSignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
})
.AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, options =>
{
    options.LoginPath = "/login";
    options.AccessDeniedPath = "/login";
    options.ExpireTimeSpan = TimeSpan.FromHours(12);
    options.SlidingExpiration = true;
    // SameSite=Lax est recommandé pour les cookies d'authentification first-party
    // (évite le blocage par Safari ITP / Protection contre le pistage Edge/Chrome).
    // SecurePolicy=SameAsRequest devient automatiquement Secure sur HTTPS grâce à UseForwardedHeaders().
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
});

// Antiforgery : SameSite=Lax + SameAsRequest (cohérent avec le cookie d'authentification)
builder.Services.AddAntiforgery(options =>
{
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
});

builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddSingleton<IAuthService, AuthService>();
builder.Services.AddScoped<ILanguageService, LanguageService>();
builder.Services.AddScoped<UserPreferencesService>();

// ─── Configuration de la base de données ───────────────────────────────────
// Priorité de configuration (du plus fort au plus faible) :
//   1. Variables d'environnement Azure App Service
//   2. appsettings.{Environment}.json
//   3. appsettings.json
//
// Dans Azure App Service, définir :
//   - Application Setting  : DatabaseProvider = SqlServer
//   - Connection String    : DefaultConnection = Server=tcp:... (type: Custom)
//     OU Application Setting : ConnectionStrings__DefaultConnection = Server=tcp:...

var dbProvider   = builder.Configuration["DatabaseProvider"] ?? "Sqlite";
var connStr      = builder.Configuration.GetConnectionString("DefaultConnection")
                ?? builder.Configuration["ConnectionStrings__DefaultConnection"]
                ?? builder.Configuration["DefaultConnection"];  // fallback si mis comme App Setting simple

// ─── Diagnostics de démarrage ─────────────────────────────────────────────
var env = builder.Environment.EnvironmentName;
Console.Error.WriteLine("╔══════════════════════════════════════════════════════╗");
Console.Error.WriteLine($"║  ENVIRONMENT  : {env,-36}║");
Console.Error.WriteLine($"║  DatabaseProvider : {dbProvider,-33}║");
Console.Error.WriteLine($"║  ConnStr trouvée  : {(connStr != null ? "OUI" : "NON"),-33}║");
if (connStr != null)
{
    var preview = connStr.Length > 60 ? connStr[..60] + "..." : connStr;
    Console.Error.WriteLine($"║  ConnStr début    : {preview,-33}║");
}
Console.Error.WriteLine("╚══════════════════════════════════════════════════════╝");

bool useSqlServer = dbProvider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase);

if (useSqlServer && string.IsNullOrWhiteSpace(connStr))
{
    Console.Error.WriteLine("[ERREUR] DatabaseProvider=SqlServer mais aucune connection string trouvée !");
    throw new InvalidOperationException(
        "DatabaseProvider=SqlServer mais ConnectionStrings:DefaultConnection est vide. " +
        "Vérifiez la configuration Azure App Service.");
}

var effectiveConnStr = connStr ?? "Data Source=tournament.db";

builder.Services.AddDbContext<TournamentDbContext>(options =>
{
    if (useSqlServer)
    {
        options.UseSqlServer(effectiveConnStr);
        Console.Error.WriteLine("[DB] ✅ Utilisation de SQL SERVER");
    }
    else
    {
        options.UseSqlite(effectiveConnStr);
        Console.Error.WriteLine("[DB] ⚠️  Utilisation de SQLITE");
    }
});
// ─────────────────────────────────────────────────────────────────────────

// Domain & Infrastructure Services
builder.Services.AddSingleton<IKumiteBracketGenerator, KumiteBracketGenerator>();
builder.Services.AddSingleton<IKataTournamentManager, KataTournamentManager>();
builder.Services.AddSingleton<IExcelTournamentService, ExcelTournamentService>();
builder.Services.AddSingleton<IDrawPdfExportService, DrawPdfExportService>();

// Centralized Tournament Service with background timer clock
builder.Services.AddSingleton<TournamentService>();
builder.Services.AddSingleton<ITournamentService>(sp => sp.GetRequiredService<TournamentService>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<TournamentService>());

var app = builder.Build();

// Doit être le tout premier middleware pour interpréter X-Forwarded-Proto (Azure App Service)
app.UseForwardedHeaders();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();

// Minimal API for Excel Template download
app.MapGet("/api/tournament/excel-template", (IExcelTournamentService excelService) =>
{
    var bytes = excelService.GenerateSampleExcelTemplate();
    return Results.File(
        bytes,
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        "Modele_Competition_Kyokushin.xlsx");
});

// Minimal APIs for PDF Draw exports (All categories & Single category)
app.MapGet("/api/tournament/draws-pdf", (ITournamentService tournamentService, IDrawPdfExportService pdfService) =>
{
    var bytes = pdfService.GenerateAllDrawsPdf(
        tournamentService.GetTournament(),
        tournamentService.GetCategories(),
        tournamentService.GetMatches(),
        tournamentService.GetKataPerformances(),
        tournamentService.GetTatamis());
    return Results.File(bytes, "application/pdf", "Tirages_Toutes_Categories.pdf");
}).RequireAuthorization(policy => policy.RequireRole("Admin"));

app.MapGet("/api/tournament/draws-pdf/{categoryId:int}", (int categoryId, ITournamentService tournamentService, IDrawPdfExportService pdfService) =>
{
    var category = tournamentService.GetCategory(categoryId);
    if (category == null) return Results.NotFound("Catégorie introuvable.");

    var bytes = pdfService.GenerateCategoryDrawPdf(
        tournamentService.GetTournament(),
        category,
        tournamentService.GetMatches(),
        tournamentService.GetKataPerformances(),
        tournamentService.GetTatamis());

    var safeName = string.Concat(category.Name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
    return Results.File(bytes, "application/pdf", $"Tirage_{safeName}.pdf");
}).RequireAuthorization(policy => policy.RequireRole("Admin"));

// Bot / Test automation endpoints (Development sans auth ou Admin authentifié)
var botGroup = app.MapGroup("/api/bots");
if (!app.Environment.IsDevelopment())
{
    botGroup.RequireAuthorization(policy => policy.RequireRole("Admin"));
}

botGroup.MapGet("/status", (ITournamentService ts) =>
{
    var competitors = ts.GetCompetitors();
    var tatamis = ts.GetTatamis();
    var checkedKeys = ts.GetCollectorCheckedKeys();
    return Results.Ok(new
    {
        competitorsTotal = competitors.Count,
        competitorsPresent = competitors.Count(c => c.Status == CompetitorStatus.Present),
        competitorsAbsent = competitors.Count(c => c.Status == CompetitorStatus.Absent),
        weighInPending = competitors.Count(c => !c.IsWeighInValidated && c.Status == CompetitorStatus.Absent),
        collectorChecked = checkedKeys.Count,
        tatamis = tatamis.Select(t => new
        {
            t.Id,
            t.Name,
            t.IsPaused,
            kataFinished = ts.IsKataCompetitionFinished(tatamiId: t.Id),
            currentKata = t.CurrentKataPerformance?.CompetitorDisplayName,
            currentKumite = t.CurrentKumiteMatch != null ? $"{t.CurrentKumiteMatch.AkaDisplayName} vs {t.CurrentKumiteMatch.ShiroDisplayName}" : null
        })
    });
});

botGroup.MapPost("/weighin/step", (ITournamentService ts, int stationId = 1, int overweightRate = 5, int absentRate = 5) =>
{
    var rng = Random.Shared;
    var pending = ts.GetCompetitors()
        .Where(c => !c.IsWeighInValidated && c.Status == CompetitorStatus.Absent && !c.IsModifiedAfterDraw)
        .ToList();

    if (pending.Count == 0)
    {
        return Results.Ok(new { done = true, message = "Aucun compétiteur en attente de pesée." });
    }

    var comp = pending[0];
    if (rng.Next(100) < Math.Clamp(absentRate, 0, 100))
    {
        ts.SetCompetitorStatus(comp.Id, CompetitorStatus.Absent);
        // Marquer comme traité pour ne pas boucler indéfiniment
        comp.IsModifiedAfterDraw = true;
        comp.ModificationReason = "Absent simulé (Bot Pesée)";
        return Results.Ok(new { done = false, action = "absent", competitor = comp.FullName, remaining = pending.Count - 1, message = $"🔴 Absent simulé : {comp.FullName}" });
    }

    string code = comp.BibNumber.HasValue ? comp.BibNumber.Value.ToString() : comp.Id.ToString();
    var station = ts.ScanCompetitorForWeighIn(stationId, code);
    bool isKataOnly = !comp.IsKumiteRegistered && comp.IsKataRegistered;

    if (isKataOnly)
    {
        ts.ValidateWeighIn(stationId, comp.Weight);
        return Results.Ok(new { done = false, action = "kata_present", competitor = comp.FullName, remaining = pending.Count - 1, message = $"🥋 Présence Kata validée : {comp.FullName}" });
    }

    double maxAllowed = station.KumiteCategory?.EffectiveMaxWeight ?? (comp.Weight + 2.0);
    double minAllowed = station.KumiteCategory?.EffectiveMinWeight ?? 0;
    bool simulateOverweight = rng.Next(100) < Math.Clamp(overweightRate, 0, 100);

    if (simulateOverweight && station.KumiteCategory?.EffectiveMaxWeight != null)
    {
        double overweight = Math.Round(maxAllowed + 0.8, 1);
        ts.UpdateWeighedWeight(stationId, overweight);
        ts.RejectWeighIn(stationId, $"Hors poids simulé ({overweight:F1} kg)");
        return Results.Ok(new { done = false, action = "rejected", competitor = comp.FullName, weight = overweight, remaining = pending.Count - 1, message = $"⚠️ Hors poids simulé : {comp.FullName} ({overweight:F1} kg)" });
    }

    double validWeight = comp.Weight;
    if (station.KumiteCategory?.EffectiveMaxWeight is double maxW && validWeight > maxW)
    {
        validWeight = Math.Max(minAllowed, Math.Round(maxW - 0.5, 1));
    }
    else
    {
        validWeight = Math.Round(Math.Max(minAllowed, validWeight + (rng.NextDouble() * 0.6 - 0.3)), 1);
    }

    ts.ValidateWeighIn(stationId, validWeight);
    return Results.Ok(new { done = false, action = "validated", competitor = comp.FullName, weight = validWeight, remaining = pending.Count - 1, message = $"✅ Pesée validée : {comp.FullName} ({validWeight:F1} kg)" });
});

botGroup.MapPost("/collector/step", (ITournamentService ts) =>
{
    var tatamis = ts.GetTatamis();
    var allKata = ts.GetKataPerformances();
    var checkedKeys = ts.GetCollectorCheckedKeys();

    foreach (var t in tatamis)
    {
        var kataPending = t.AssignedKataPerformances
            .Concat(allKata.Where(p => p.TatamiId == t.Id))
            .GroupBy(p => p.Id)
            .Select(g => g.First())
            .Where(p => p.Status != MatchStatus.Finished)
            .OrderBy(p => p.CompetitionDay)
            .ThenBy(p => p.Round)
            .ThenBy(p => p.PerformanceOrder);

        foreach (var p in kataPending)
        {
            string key = $"p_{p.Id}";
            if (!checkedKeys.Contains(key))
            {
                ts.SetCollectorCheckedKey(key, true);
                return Results.Ok(new { done = false, key, tatami = t.Name, competitor = p.CompetitorDisplayName, message = $"✅ En place (Kata) : {t.Name} — {p.CompetitorDisplayName} (#{p.PerformanceOrder})" });
            }
        }

        if (ts.IsKataCompetitionFinished(tatamiId: t.Id))
        {
            var kumitePending = t.AssignedKumiteMatches
                .Where(m => m.Status != MatchStatus.Finished)
                .OrderBy(m => m.CompetitionDay)
                .ThenBy(m => m.MatchNumber);

            foreach (var m in kumitePending)
            {
                if (m.AkaCompetitor != null || !string.IsNullOrWhiteSpace(m.AkaDisplayName))
                {
                    string akaKey = $"k_{m.Id}_aka";
                    if (!checkedKeys.Contains(akaKey))
                    {
                        ts.SetCollectorCheckedKey(akaKey, true);
                        return Results.Ok(new { done = false, key = akaKey, tatami = t.Name, competitor = m.AkaDisplayName, message = $"✅ En place (AKA) : {t.Name} — {m.AkaDisplayName} (#{m.MatchNumber})" });
                    }
                }
                if (m.ShiroCompetitor != null || !string.IsNullOrWhiteSpace(m.ShiroDisplayName))
                {
                    string shiroKey = $"k_{m.Id}_shiro";
                    if (!checkedKeys.Contains(shiroKey))
                    {
                        ts.SetCollectorCheckedKey(shiroKey, true);
                        return Results.Ok(new { done = false, key = shiroKey, tatami = t.Name, competitor = m.ShiroDisplayName, message = $"✅ En place (SHIRO) : {t.Name} — {m.ShiroDisplayName} (#{m.MatchNumber})" });
                    }
                }
            }
        }
    }

    return Results.Ok(new { done = true, message = "Tous les compétiteurs actifs sont déjà en place." });
});

botGroup.MapPost("/table/step", (ITournamentService ts, int tatamiId = 0) =>
{
    var rng = Random.Shared;
    var tatamis = ts.GetTatamis()
        .Where(t => tatamiId <= 0 || t.Id == tatamiId)
        .Where(t => !t.IsPaused)
        .ToList();

    var actions = new List<string>();

    foreach (var t in tatamis)
    {
        bool kataFinished = ts.IsKataCompetitionFinished(tatamiId: t.Id);
        if (!kataFinished && t.CurrentKataPerformance != null && t.CurrentKataPerformance.Status != MatchStatus.Finished)
        {
            var perf = t.CurrentKataPerformance;
            if (!perf.CompetitorId.HasValue && perf.Round == FrenchOpen.Core.Enums.KataRound.Turn2)
            {
                continue;
            }

            int baseNote = rng.Next(64, 86);
            var scores = Enumerable.Range(0, 5)
                .Select(_ => (double)Math.Clamp(baseNote + rng.Next(-3, 4), 55, 100))
                .ToList();

            ts.SubmitKataScores(perf.Id, scores);

            var catPerfs = ts.GetKataPerformances()
                .Where(p => p.CategoryId == perf.CategoryId && p.Round == perf.Round)
                .ToList();
            if (catPerfs.All(p => p.Status == MatchStatus.Finished))
            {
                if (perf.Round == FrenchOpen.Core.Enums.KataRound.Turn1)
                {
                    ts.QualifyKataRound1(perf.CategoryId);
                }
                else
                {
                    ts.FinalizeKataRound2(perf.CategoryId);
                }
            }

            actions.Add($"🥋 {t.Name} : {perf.CompetitorDisplayName} ({perf.FinalScore:0} pts)");
        }
        else if (kataFinished && t.CurrentKumiteMatch != null && t.CurrentKumiteMatch.Status != MatchStatus.Finished)
        {
            var m = t.CurrentKumiteMatch;
            if (!m.AkaCompetitorId.HasValue || !m.ShiroCompetitorId.HasValue) continue;

            bool akaAbsent = m.AkaCompetitor?.Status == CompetitorStatus.Absent;
            bool shiroAbsent = m.ShiroCompetitor?.Status == CompetitorStatus.Absent;

            CornerColor winner;
            MatchWinnerReason reason;
            if (akaAbsent && !shiroAbsent)
            {
                winner = CornerColor.Shiro;
                reason = MatchWinnerReason.Kiken;
            }
            else if (shiroAbsent && !akaAbsent)
            {
                winner = CornerColor.Aka;
                reason = MatchWinnerReason.Kiken;
            }
            else
            {
                winner = rng.Next(2) == 0 ? CornerColor.Aka : CornerColor.Shiro;
                reason = rng.Next(3) switch
                {
                    0 => MatchWinnerReason.Ippon,
                    1 => MatchWinnerReason.WazaAriDecision,
                    _ => MatchWinnerReason.Hantei
                };
                if (reason == MatchWinnerReason.Ippon) ts.AddScore(m.Id, winner, "ippon");
                else if (reason == MatchWinnerReason.WazaAriDecision) ts.AddScore(m.Id, winner, "wazaari");
            }

            ts.DeclareWinner(m.Id, winner, reason);
            actions.Add($"🥊 {t.Name} : Combat #{m.MatchNumber} → {(winner == CornerColor.Aka ? m.AkaDisplayName : m.ShiroDisplayName)} ({reason})");
        }
    }

    if (actions.Count == 0)
    {
        return Results.Ok(new { done = true, message = "Aucune rencontre active sur les tatamis sélectionnés." });
    }

    return Results.Ok(new { done = false, actions, message = string.Join(" | ", actions) });
});

// Authentication endpoints for Cookie Sign-in and Sign-out
app.MapMethods("/api/auth/login", ["GET", "POST"], async (HttpContext httpContext, IAuthService authService) =>
{
    string username = string.Empty;
    string password = string.Empty;
    string returnUrl = httpContext.Request.Query["returnUrl"].ToString();

    if (httpContext.Request.HasFormContentType)
    {
        var form = await httpContext.Request.ReadFormAsync();
        username = form["username"].ToString().Trim();
        password = form["password"].ToString();
        if (form.ContainsKey("returnUrl"))
        {
            returnUrl = form["returnUrl"].ToString();
        }
    }

#if DEBUG
    // Support connexions rapides par paramètre query (ex: ?quick=admin) uniquement en Debug
    string quick = httpContext.Request.Query["quick"].ToString();
    if (!string.IsNullOrWhiteSpace(quick))
    {
        username = quick switch
        {
            "admin" => "admin",
            "table" => "table",
            "tv" => "tv",
            "streamer" => "streamer",
            "collector" => "collector",
            "pesee" or "weighin" => "pesee",
            _ => username
        };
        password = quick switch
        {
            "admin" => "admin123",
            "table" => "table123",
            "tv" => "tv123",
            "streamer" => "streamer123",
            "collector" => "collector123",
            "pesee" or "weighin" => "pesee123",
            _ => password
        };
    }
#endif

    var session = authService.Authenticate(username, password);
    var forwardedProto = httpContext.Request.Headers["X-Forwarded-Proto"].ToString();
    if (session == null)
    {
        Console.Error.WriteLine($"[AUTH] Échec login user='{username}' hasForm={httpContext.Request.HasFormContentType} isHttps={httpContext.Request.IsHttps} xfp='{forwardedProto}' contentType='{httpContext.Request.ContentType}'");
        var errUrl = $"/login?error=invalid&returnUrl={Uri.EscapeDataString(returnUrl)}";
        return Results.Redirect(errUrl);
    }

    var claims = new List<Claim>
    {
        new(ClaimTypes.Name, session.Username),
        new(ClaimTypes.Role, session.Role),
        new("DisplayName", session.DisplayName)
    };
    var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
    await httpContext.SignInAsync(
        CookieAuthenticationDefaults.AuthenticationScheme,
        new ClaimsPrincipal(identity),
        new AuthenticationProperties
        {
            IsPersistent = true,
            ExpiresUtc = DateTimeOffset.UtcNow.AddHours(12)
        });

    var safeReturn = !string.IsNullOrWhiteSpace(returnUrl)
        && !returnUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
        && !returnUrl.StartsWith("//")
        && !returnUrl.TrimStart('/').StartsWith("login", StringComparison.OrdinalIgnoreCase);

    var target = safeReturn
        ? (returnUrl.StartsWith("/") ? returnUrl : $"/{returnUrl}")
        : (session.Role == "Admin" ? "/admin" : (session.Role == "Table" ? "/tatami/1/controller" : (session.Role == "Streamer" ? "/tatami/1/streamer" : (session.Role == "Collector" ? "/collector" : (session.Role == "WeighIn" ? "/weighin/controller" : "/tatami/1/tv")))));

    Console.Error.WriteLine($"[AUTH] Login OK user='{session.Username}' role='{session.Role}' isHttps={httpContext.Request.IsHttps} xfp='{forwardedProto}' -> '{target}'");
    return Results.Redirect(target);
}).DisableAntiforgery();

app.MapMethods("/api/auth/logout", ["GET", "POST"], async (HttpContext httpContext) =>
{
    await httpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect("/");
}).DisableAntiforgery();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
