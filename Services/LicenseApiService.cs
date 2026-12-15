using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using NiceTryBot.Models;

namespace NiceTryBot.Services
{
    public class LicenseApiService
    {
        private const ulong DefaultCustomerRoleId = 1571134904618717244UL;
        private static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(24);
        private static readonly TimeSpan UserCacheLifetime = TimeSpan.FromMinutes(10);
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

        private readonly KeyService _keyService;
        private readonly DatabaseService _db;
        private readonly DiscordSocketClient _client;
        private readonly GeoIpService _geoIp;
        private readonly R2StorageService _r2;
        private readonly HashSet<ulong> _allowedDiscordIds;
        private readonly Dictionary<string, byte[]> _passwordHashes = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, PanelSession> _sessions = new();
        private readonly ConcurrentDictionary<string, DateTime> _oauthStates = new();
        private readonly ConcurrentDictionary<string, LoginAttempts> _loginAttempts = new();
        private readonly ConcurrentDictionary<ulong, CachedDiscordProfile> _userCache = new();
        private HttpListener? _listener;

        private sealed record PanelSession(
            ulong DiscordId,
            string Username,
            string GlobalName,
            string AvatarUrl,
            string AuthMode,
            string CsrfToken,
            DateTime ExpiresUtc);

        private sealed record LoginAttempts(int Count, DateTime WindowStartedUtc);

        private sealed record CachedDiscordProfile(
            ulong Id,
            string Username,
            string GlobalName,
            string AvatarUrl,
            DateTimeOffset AccountCreatedUtc,
            bool InGuild,
            string GuildName,
            string Nickname,
            DateTimeOffset? JoinedAtUtc,
            bool HasCustomerRole,
            List<RoleSummary> Roles,
            DateTime FetchedUtc);

        private sealed record RoleSummary(string Id, string Name, string Color);

        public LicenseApiService(KeyService keyService, DatabaseService db, DiscordSocketClient client, GeoIpService geoIp)
        {
            _keyService = keyService;
            _db = db;
            _client = client;
            _geoIp = geoIp;
            _r2 = new R2StorageService();
            _allowedDiscordIds = LoadAllowedDiscordIds();

            AddCredential(1);
            AddCredential(2);
        }

        private static HashSet<ulong> LoadAllowedDiscordIds()
        {
            var raw = Environment.GetEnvironmentVariable("ALLOWED_PANEL_DISCORD_IDS");
            if (!string.IsNullOrWhiteSpace(raw))
            {
                var parsed = raw.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => ulong.TryParse(s.Trim(), out var id) ? id : 0UL)
                    .Where(id => id != 0)
                    .ToHashSet();
                if (parsed.Count > 0) return parsed;
            }
            return new HashSet<ulong>(BotPermissions.AllowedUserIds);
        }

        private void AddCredential(int number)
        {
            var username = Environment.GetEnvironmentVariable($"PANEL_USER_{number}");
            var password = Environment.GetEnvironmentVariable($"PANEL_PASSWORD_{number}");
            if (string.IsNullOrWhiteSpace(username) && string.IsNullOrWhiteSpace(password)) return;
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
                throw new InvalidOperationException($"Set both PANEL_USER_{number} and PANEL_PASSWORD_{number}, or leave both empty.");
            if (password.Length < 12)
                throw new InvalidOperationException($"PANEL_PASSWORD_{number} must be at least 12 characters.");
            if (!_passwordHashes.TryAdd(username, SHA256.HashData(Encoding.UTF8.GetBytes(password))))
                throw new InvalidOperationException("Panel usernames must be unique.");
        }

        private string? GetDiscordClientId()
        {
            var explicitId = Environment.GetEnvironmentVariable("DISCORD_CLIENT_ID")
                ?? Environment.GetEnvironmentVariable("CLIENT_ID");
            if (!string.IsNullOrWhiteSpace(explicitId)) return explicitId.Trim();
            var botId = _client.CurrentUser?.Id ?? 0;
            return botId != 0 ? botId.ToString(CultureInfo.InvariantCulture) : null;
        }

        private static string? GetDiscordClientSecret()
        {
            var secret = Environment.GetEnvironmentVariable("DISCORD_CLIENT_SECRET");
            return string.IsNullOrWhiteSpace(secret) ? null : secret.Trim();
        }

        private bool IsDiscordOAuthConfigured()
            => !string.IsNullOrWhiteSpace(GetDiscordClientId()) && !string.IsNullOrWhiteSpace(GetDiscordClientSecret());

        private Dictionary<string, string> GetConnectorSettingsSnapshot()
        {
            var dbSettings = _db.GetAllPanelSettings();
            string GetOrDefault(string key, string fallback = "") =>
                dbSettings.TryGetValue(key, out var val) ? val : fallback;

            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["log_channel_id"] = GetOrDefault("log_channel_id", Environment.GetEnvironmentVariable("PANEL_LOG_CHANNEL_ID")?.Trim() ?? ""),
                ["webhook_url"] = GetOrDefault("webhook_url", Environment.GetEnvironmentVariable("PANEL_WEBHOOK_URL")?.Trim() ?? ""),
                ["customer_role_id"] = string.IsNullOrWhiteSpace(GetOrDefault("customer_role_id")) ? DefaultCustomerRoleId.ToString(CultureInfo.InvariantCulture) : GetOrDefault("customer_role_id"),
                ["api_shared_secret"] = GetOrDefault("api_shared_secret", Environment.GetEnvironmentVariable("LOADER_API_SECRET")?.Trim() ?? ""),
                ["notify_on_generate"] = GetOrDefault("notify_on_generate", "true"),
                ["notify_on_verify"] = GetOrDefault("notify_on_verify", "false"),
                ["notify_on_hwid_mismatch"] = GetOrDefault("notify_on_hwid_mismatch", "true"),
                ["notify_on_ban"] = GetOrDefault("notify_on_ban", "true"),
                ["auto_sync_role_on_assign"] = GetOrDefault("auto_sync_role_on_assign", "false")
            };
        }

        private ulong GetConfiguredCustomerRoleId(Dictionary<string, string>? settings = null)
        {
            settings ??= GetConnectorSettingsSnapshot();
            return ulong.TryParse(settings.GetValueOrDefault("customer_role_id", ""), out var id) && id != 0
                ? id
                : DefaultCustomerRoleId;
        }

        public void Start(int port = 5055)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    _listener = new HttpListener();
                    _listener.Prefixes.Add($"http://*:{port}/");
                    try
                    {
                        _listener.Start();
                    }
                    catch (HttpListenerException)
                    {
                        _listener = new HttpListener();
                        _listener.Prefixes.Add($"http://localhost:{port}/");
                        _listener.Start();
                    }

                    Console.WriteLine($"HTTP listener started on port {port}.");

                    while (_listener.IsListening)
                    {
                        var ctx = await _listener.GetContextAsync();
                        _ = Task.Run(() => HandleRequestAsync(ctx));
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"HTTP listener failed: {ex.Message}");
                }
            });
        }

        private async Task HandleRequestAsync(HttpListenerContext ctx)
        {
            try
            {
                var path = ctx.Request.Url?.AbsolutePath.TrimEnd('/') ?? string.Empty;
                if (path.Length == 0) path = "/";

                ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
                ctx.Response.Headers["X-Frame-Options"] = "DENY";
                ctx.Response.Headers["Referrer-Policy"] = "no-referrer";

                if (ctx.Request.HttpMethod == "GET" && path == "/health")
                {
                    await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new
                    {
                        ok = true,
                        botReady = _client.ConnectionState == ConnectionState.Connected,
                        latencyMs = _client.Latency
                    }));
                    return;
                }

                if (ctx.Request.HttpMethod == "GET" && path == "/")
                {
                    Redirect(ctx.Response, "/panel");
                    return;
                }

                if (ctx.Request.HttpMethod == "GET" && path == "/panel/login/discord")
                {
                    await StartDiscordOAuthAsync(ctx);
                    return;
                }

                if (ctx.Request.HttpMethod == "GET" && path == "/panel/callback")
                {
                    await HandleDiscordCallbackAsync(ctx);
                    return;
                }

                if (path is "/panel" or "/panel/login")
                {
                    if (ctx.Request.HttpMethod == "GET")
                    {
                        var session = GetSession(ctx);
                        if (session == null)
                        {
                            var queryError = ctx.Request.QueryString["error"];
                            await WriteTextAsync(ctx.Response, 200, LoginPage(ctx, queryError), "text/html; charset=utf-8", noStore: true);
                            return;
                        }

                        await WriteTextAsync(ctx.Response, 200, PanelHtmlBuilder.PanelPage(session.CsrfToken), "text/html; charset=utf-8", noStore: true);
                        return;
                    }

                    if (ctx.Request.HttpMethod == "POST" && path == "/panel/login")
                    {
                        await PasswordLoginAsync(ctx);
                        return;
                    }
                }

                if (ctx.Request.HttpMethod == "POST" && path == "/panel/logout")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    if (!HasValidCsrf(ctx, session)) { await WriteJsonAsync(ctx.Response, 403, "{\"ok\":false}"); return; }
                    var cookie = ctx.Request.Cookies["ntb_panel"]?.Value;
                    if (!string.IsNullOrEmpty(cookie)) _sessions.TryRemove(cookie, out _);
                    ClearCookie(ctx, "ntb_panel");
                    Redirect(ctx.Response, "/panel");
                    return;
                }

                if (ctx.Request.HttpMethod == "GET" && path == "/api/panel/keys")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false,\"error\":\"Unauthorized\"}"); return; }
                    var payload = await BuildPanelPayloadAsync(ctx, session);
                    await WriteJsonAsync(ctx.Response, 200, payload);
                    return;
                }

                if (ctx.Request.HttpMethod == "POST" && path == "/api/panel/generate")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    if (!HasValidCsrf(ctx, session)) { await WriteJsonAsync(ctx.Response, 403, "{\"ok\":false}"); return; }
                    await HandlePanelGenerateAsync(ctx, session);
                    return;
                }

                if (ctx.Request.HttpMethod == "POST" && path == "/api/panel/action")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    if (!HasValidCsrf(ctx, session)) { await WriteJsonAsync(ctx.Response, 403, "{\"ok\":false}"); return; }
                    await HandlePanelActionAsync(ctx);
                    return;
                }

                if (ctx.Request.HttpMethod == "POST" && path == "/api/panel/bulk-action")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    if (!HasValidCsrf(ctx, session)) { await WriteJsonAsync(ctx.Response, 403, "{\"ok\":false}"); return; }
                    await HandlePanelBulkActionAsync(ctx);
                    return;
                }

                if (ctx.Request.HttpMethod == "GET" && path == "/api/panel/geo")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    var ip = ctx.Request.QueryString["ip"] ?? "";
                    var geo = await _geoIp.LookupAsync(ip);
                    await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new { ok = true, geo }, CamelCaseJsonOptions));
                    return;
                }

                if (ctx.Request.HttpMethod == "POST" && path == "/api/panel/geo-batch")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    if (!HasValidCsrf(ctx, session)) { await WriteJsonAsync(ctx.Response, 403, "{\"ok\":false}"); return; }
                    await HandleGeoBatchAsync(ctx);
                    return;
                }

                if (ctx.Request.HttpMethod == "GET" && path == "/api/panel/members")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    var q = (ctx.Request.QueryString["q"] ?? "").Trim();
                    var members = SearchDiscordMembers(q);
                    await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new { ok = true, members }, CamelCaseJsonOptions));
                    return;
                }

                if (ctx.Request.HttpMethod == "GET" && path == "/api/panel/events")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    int limit = int.TryParse(ctx.Request.QueryString["limit"], out var lv) ? Math.Clamp(lv, 1, 400) : 150;
                    var rows = _db.GetRecentVerifyEvents(limit);
                    _geoIp.WarmInBackground(rows.Select(r => r.Ip), 15);
                    var items = rows.Select(r => new
                    {
                        id = r.Id,
                        timestampUtc = r.TimestampUtc,
                        eventType = r.EventType,
                        keyCode = r.KeyCode,
                        product = r.Product,
                        hwid = r.Hwid,
                        ip = r.Ip,
                        success = r.Success,
                        message = r.Message,
                        geo = string.IsNullOrWhiteSpace(r.Ip) ? null : _geoIp.TryGetCached(r.Ip)
                    });
                    await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new { ok = true, events = items }, CamelCaseJsonOptions));
                    return;
                }

                if (ctx.Request.HttpMethod == "GET" && path == "/api/panel/banned-ips")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    var rows = _db.GetBannedIpDetails();
                    _geoIp.WarmInBackground(rows.Select(r => r.Ip), 15);
                    var items = rows.Select(r => new
                    {
                        ip = r.Ip,
                        reason = r.Reason,
                        bannedAtUtc = r.BannedAtUtc,
                        geo = _geoIp.TryGetCached(r.Ip)
                    });
                    await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new { ok = true, ips = items }, CamelCaseJsonOptions));
                    return;
                }

                if (ctx.Request.HttpMethod == "POST" && path == "/api/panel/banned-ips")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    if (!HasValidCsrf(ctx, session)) { await WriteJsonAsync(ctx.Response, 403, "{\"ok\":false}"); return; }
                    await HandleBannedIpManageAsync(ctx);
                    return;
                }

                if (ctx.Request.HttpMethod == "GET" && path == "/api/panel/connectors")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    var settings = GetConnectorSettingsSnapshot();
                    var payload = new
                    {
                        ok = true,
                        botReady = _client.ConnectionState == ConnectionState.Connected,
                        latencyMs = _client.Latency,
                        botTag = _client.CurrentUser?.Username ?? "Senza Bot",
                        botId = (_client.CurrentUser?.Id ?? 0).ToString(CultureInfo.InvariantCulture),
                        presenceEnabled = string.Equals(Environment.GetEnvironmentVariable("ENABLE_PRESENCE_INTENT"), "true", StringComparison.OrdinalIgnoreCase),
                        oauthConfigured = IsDiscordOAuthConfigured(),
                        r2Configured = _r2.IsConfigured(),
                        publicBaseUrl = GetPublicBaseUrl(ctx),
                        callbackUrl = GetPublicBaseUrl(ctx) + "/panel/callback",
                        guilds = _client.Guilds.Select(g => new
                        {
                            id = g.Id.ToString(CultureInfo.InvariantCulture),
                            name = g.Name,
                            memberCount = g.MemberCount
                        }).ToList(),
                        settings
                    };
                    await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(payload, CamelCaseJsonOptions));
                    return;
                }

                if (ctx.Request.HttpMethod == "POST" && path == "/api/panel/connectors")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    if (!HasValidCsrf(ctx, session)) { await WriteJsonAsync(ctx.Response, 403, "{\"ok\":false}"); return; }
                    await HandleSaveConnectorsAsync(ctx);
                    return;
                }

                if (ctx.Request.HttpMethod == "POST" && path == "/api/panel/connectors/test")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    if (!HasValidCsrf(ctx, session)) { await WriteJsonAsync(ctx.Response, 403, "{\"ok\":false}"); return; }
                    await HandleTestConnectorAsync(ctx);
                    return;
                }

                if (ctx.Request.HttpMethod == "POST" && path == "/api/panel/connectors/simulate-verify")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    if (!HasValidCsrf(ctx, session)) { await WriteJsonAsync(ctx.Response, 403, "{\"ok\":false}"); return; }
                    await HandleSimulateVerifyAsync(ctx);
                    return;
                }

                if (ctx.Request.HttpMethod == "GET" && path == "/api/version")
                {
                    var activeInfo = await ResolveCurrentExeVersionAsync(ctx);
                    if (activeInfo == null)
                    {
                        await WriteJsonAsync(ctx.Response, 404, "{\"ok\":false,\"error\":\"No exe uploaded\"}");
                        return;
                    }
                    await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new
                    {
                        version = activeInfo.Version,
                        url = activeInfo.Url,
                        sha256 = activeInfo.Sha256,
                        size = activeInfo.Size
                    }));
                    return;
                }

                if (ctx.Request.HttpMethod == "GET" && path == "/api/exe")
                {
                    var cur = _db.GetCurrentAppExe();
                    if (cur == null) { await WriteJsonAsync(ctx.Response, 404, "{\"ok\":false,\"error\":\"No exe uploaded\"}"); return; }
                    if (!string.IsNullOrWhiteSpace(cur.Value.downloadUrl))
                    {
                        ctx.Response.StatusCode = 302;
                        ctx.Response.Headers["Location"] = cur.Value.downloadUrl;
                        ctx.Response.Close();
                        return;
                    }
                    if (cur.Value.bytes == null) { await WriteJsonAsync(ctx.Response, 404, "{\"ok\":false,\"error\":\"Exe not found\"}"); return; }
                    var bytes = cur.Value.bytes;
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = "application/octet-stream";
                    ctx.Response.Headers["Cache-Control"] = "no-store";
                    ctx.Response.Headers["X-Exe-Version"] = cur.Value.version;
                    ctx.Response.ContentLength64 = bytes.Length;
                    await ctx.Response.OutputStream.WriteAsync(bytes, 0, bytes.Length);
                    ctx.Response.Close();
                    return;
                }

                if (ctx.Request.HttpMethod == "GET" && path == "/api/panel/exes")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    var current = await ResolveCurrentExeVersionAsync(ctx);
                    await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new
                    {
                        ok = true,
                        r2WriteEnabled = _r2.HasS3WriteAccess(),
                        r2PublicUrl = _r2.PublicBaseUrl,
                        current,
                        exes = _db.ListAppExes()
                    }, CamelCaseJsonOptions));
                    return;
                }

                if (ctx.Request.HttpMethod == "POST" && path == "/api/panel/exes/upload")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false,\"error\":\"Unauthorized\"}"); return; }
                    if (!HasValidCsrf(ctx, session)) { await WriteJsonAsync(ctx.Response, 403, "{\"ok\":false,\"error\":\"Invalid CSRF\"}"); return; }
                    await HandleExeUploadAsync(ctx, session);
                    return;
                }

                if (ctx.Request.HttpMethod == "POST" && path == "/api/panel/exes/register")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false,\"error\":\"Unauthorized\"}"); return; }
                    if (!HasValidCsrf(ctx, session)) { await WriteJsonAsync(ctx.Response, 403, "{\"ok\":false,\"error\":\"Invalid CSRF\"}"); return; }

                    using var sr = new StreamReader(ctx.Request.InputStream);
                    var body = await sr.ReadToEndAsync();
                    using var doc = JsonDocument.Parse(body);
                    var version = doc.RootElement.TryGetProperty("version", out var vEl) ? (vEl.GetString() ?? "").Trim() : "";
                    var filename = doc.RootElement.TryGetProperty("filename", out var fEl) ? (fEl.GetString() ?? "senza.exe").Trim() : "senza.exe";
                    var downloadUrl = doc.RootElement.TryGetProperty("downloadUrl", out var uEl) ? (uEl.GetString() ?? "").Trim() : "";
                    var size = doc.RootElement.TryGetProperty("size", out var sEl) && sEl.TryGetInt64(out var sv) ? sv : 0;

                    if (string.IsNullOrWhiteSpace(version) || string.IsNullOrWhiteSpace(downloadUrl))
                    { await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"error\":\"Falta versión o URL\"}"); return; }

                    _db.SetAppExeUrl(version, filename, downloadUrl, "", size);
                    bool r2Updated = false;
                    if (_r2.HasS3WriteAccess())
                    {
                        var pub = await _r2.PublishVersionJsonAsync(version, downloadUrl, "", size);
                        r2Updated = pub.ok;
                    }
                    _db.SetPanelSettings(new Dictionary<string, string> { ["exe_source"] = r2Updated ? "r2" : "db" });
                    _db.AddVerifyEvent("admin", $"EXE v{version}", "", "", GetClientIp(ctx) ?? "", true, $"Registrado auto-update v{version} -> {downloadUrl}");
                    await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new { ok = true, version, downloadUrl, r2Updated }));
                    return;
                }

                if (ctx.Request.HttpMethod == "POST" && path == "/api/panel/exes/activate")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    if (!HasValidCsrf(ctx, session)) { await WriteJsonAsync(ctx.Response, 403, "{\"ok\":false}"); return; }
                    using var sr = new StreamReader(ctx.Request.InputStream);
                    var body = await sr.ReadToEndAsync();
                    using var doc = JsonDocument.Parse(body);
                    var version = doc.RootElement.TryGetProperty("version", out var vEl) ? (vEl.GetString() ?? "").Trim() : "";
                    if (string.IsNullOrWhiteSpace(version) || !_db.TouchAppExe(version))
                    { await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"error\":\"Versión no encontrada\"}"); return; }

                    var cur = _db.GetCurrentAppExe();
                    bool r2Updated = false;
                    if (cur != null && !string.IsNullOrWhiteSpace(cur.Value.downloadUrl) && _r2.HasS3WriteAccess())
                    {
                        var pub = await _r2.PublishVersionJsonAsync(cur.Value.version, cur.Value.downloadUrl, cur.Value.sha256, 0);
                        r2Updated = pub.ok;
                    }
                    _db.SetPanelSettings(new Dictionary<string, string> { ["exe_source"] = r2Updated ? "r2" : "db" });
                    _db.AddVerifyEvent("admin", $"EXE v{version}", "", "", GetClientIp(ctx) ?? "", true, $"Activada versión v{version} para auto-update");
                    await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new { ok = true, version, r2Updated }));
                    return;
                }

                if (ctx.Request.HttpMethod == "POST" && path is "/api/panel/exes/presign" or "/api/panel/exes/confirm")
                {
                    await WriteJsonAsync(ctx.Response, 410, "{\"ok\":false,\"error\":\"Usa subida directa en el panel\"}");
                    return;
                }

                if (ctx.Request.HttpMethod == "POST" && path == "/api/panel/exes/delete")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    if (!HasValidCsrf(ctx, session)) { await WriteJsonAsync(ctx.Response, 403, "{\"ok\":false}"); return; }
                    using var sr = new StreamReader(ctx.Request.InputStream);
                    var bodyJson = await sr.ReadToEndAsync();
                    using var doc = JsonDocument.Parse(bodyJson);
                    var version = doc.RootElement.GetProperty("version").GetString() ?? "";
                    var ok = _db.DeleteAppExe(version);
                    if (ok && _r2.HasS3WriteAccess())
                    {
                        _ = _r2.DeleteExeAsync(version);
                    }
                    await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new { ok }));
                    return;
                }

                if (ctx.Request.HttpMethod == "GET" && path == "/api/panel/export")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    var payload = await BuildPanelPayloadAsync(ctx, session);
                    ctx.Response.Headers["Content-Disposition"] = $"attachment; filename=\"senza-keys-{DateTime.UtcNow:yyyyMMdd-HHmm}.json\"";
                    await WriteJsonAsync(ctx.Response, 200, payload);
                    return;
                }

                if (ctx.Request.HttpMethod == "POST" && path == "/api/panel/import-db")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    if (!HasValidCsrf(ctx, session)) { await WriteJsonAsync(ctx.Response, 403, "{\"ok\":false}"); return; }

                    using var ms = new MemoryStream();
                    await ctx.Request.InputStream.CopyToAsync(ms);
                    var bytes = ms.ToArray();
                    var (imported, skipped, importedVouches, importedTickets) = _db.ImportKeysFromSqliteBytes(bytes);
                    _db.AddVerifyEvent("admin", "IMPORT_DB", "", "", GetClientIp(ctx) ?? "", true, $"Imported {imported} keys (skipped {skipped})");
                    await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new
                    {
                        ok = true,
                        imported,
                        skipped,
                        importedVouches,
                        importedTickets
                    }));
                    return;
                }

                if (ctx.Request.HttpMethod == "GET" && path == "/api/panel/backup-db")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    var bytes = _db.ExportDatabaseSnapshotBytes();
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = "application/octet-stream";
                    ctx.Response.Headers["Cache-Control"] = "no-store";
                    ctx.Response.Headers["Content-Disposition"] = $"attachment; filename=\"NiceTryBotDatabase-{DateTime.UtcNow:yyyyMMdd-HHmm}.db\"";
                    ctx.Response.ContentLength64 = bytes.Length;
                    await ctx.Response.OutputStream.WriteAsync(bytes, 0, bytes.Length);
                    ctx.Response.Close();
                    return;
                }

                if (ctx.Request.HttpMethod == "POST" && path == "/api/verify")
                {
                    await HandleVerifyAsync(ctx);
                    return;
                }

                if (ctx.Request.HttpMethod == "POST" && path == "/api/heartbeat")
                {
                    await HandleHeartbeatAsync(ctx);
                    return;
                }

                await WriteJsonAsync(ctx.Response, 404, "{\"ok\":false,\"error\":\"Not found\"}");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"HTTP error: {ex.Message}");
                try { await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"error\":\"Bad request\"}"); } catch { }
            }
        }

        private static readonly JsonSerializerOptions CamelCaseJsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        private async Task StartDiscordOAuthAsync(HttpListenerContext ctx)
        {
            var clientId = GetDiscordClientId();
            var clientSecret = GetDiscordClientSecret();
            if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            {
                await WriteTextAsync(ctx.Response, 503,
                    LoginPage(ctx, "Falta configurar DISCORD_CLIENT_SECRET (y/o DISCORD_CLIENT_ID) en Railway Variables."),
                    "text/html; charset=utf-8", noStore: true);
                return;
            }

            CleanupExpiredStates();
            var state = RandomToken(24);
            _oauthStates[state] = DateTime.UtcNow.AddMinutes(10);
            SetCookie(ctx, "ntb_oauth_state", state, 600, "Lax");

            var callbackUrl = GetPublicBaseUrl(ctx) + "/panel/callback";
            var authorizeUrl =
                $"https://discord.com/oauth2/authorize?client_id={Uri.EscapeDataString(clientId)}" +
                $"&response_type=code" +
                $"&redirect_uri={Uri.EscapeDataString(callbackUrl)}" +
                $"&scope=identify" +
                $"&state={Uri.EscapeDataString(state)}";

            Redirect(ctx.Response, authorizeUrl);
        }

        private async Task HandleDiscordCallbackAsync(HttpListenerContext ctx)
        {
            var clientId = GetDiscordClientId();
            var clientSecret = GetDiscordClientSecret();
            if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            {
                await WriteTextAsync(ctx.Response, 503,
                    LoginPage(ctx, "Discord OAuth2 no está configurado en el servidor."),
                    "text/html; charset=utf-8", noStore: true);
                return;
            }

            var oauthErr = ctx.Request.QueryString["error"];
            if (!string.IsNullOrWhiteSpace(oauthErr))
            {
                await WriteTextAsync(ctx.Response, 401,
                    LoginPage(ctx, $"Autorización cancelada en Discord ({oauthErr})."),
                    "text/html; charset=utf-8", noStore: true);
                return;
            }

            var code = ctx.Request.QueryString["code"];
            var state = ctx.Request.QueryString["state"];
            var stateCookie = ctx.Request.Cookies["ntb_oauth_state"]?.Value;
            ClearCookie(ctx, "ntb_oauth_state");

            if (string.IsNullOrWhiteSpace(code) ||
                string.IsNullOrWhiteSpace(state) ||
                string.IsNullOrWhiteSpace(stateCookie) ||
                !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(state), Encoding.UTF8.GetBytes(stateCookie)) ||
                !_oauthStates.TryRemove(state, out var stateExp) ||
                stateExp < DateTime.UtcNow)
            {
                await WriteTextAsync(ctx.Response, 400,
                    LoginPage(ctx, "Sesión OAuth expirada o inválida. Vuelve a intentarlo."),
                    "text/html; charset=utf-8", noStore: true);
                return;
            }

            var callbackUrl = GetPublicBaseUrl(ctx) + "/panel/callback";
            using var tokenContent = new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("client_id", clientId),
                new KeyValuePair<string, string>("client_secret", clientSecret),
                new KeyValuePair<string, string>("grant_type", "authorization_code"),
                new KeyValuePair<string, string>("code", code),
                new KeyValuePair<string, string>("redirect_uri", callbackUrl)
            });

            using var tokenRes = await Http.PostAsync("https://discord.com/api/oauth2/token", tokenContent);
            var tokenBody = await tokenRes.Content.ReadAsStringAsync();
            if (!tokenRes.IsSuccessStatusCode)
            {
                await WriteTextAsync(ctx.Response, 401,
                    LoginPage(ctx, "No se pudo validar el código con Discord. Revisa la Redirect URI y Client Secret."),
                    "text/html; charset=utf-8", noStore: true);
                return;
            }

            using var tokenJson = JsonDocument.Parse(tokenBody);
            var accessToken = tokenJson.RootElement.TryGetProperty("access_token", out var atp) ? atp.GetString() : null;
            if (string.IsNullOrWhiteSpace(accessToken))
            {
                await WriteTextAsync(ctx.Response, 401,
                    LoginPage(ctx, "Discord no devolvió un token de acceso."),
                    "text/html; charset=utf-8", noStore: true);
                return;
            }

            using var meReq = new HttpRequestMessage(HttpMethod.Get, "https://discord.com/api/users/@me");
            meReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var meRes = await Http.SendAsync(meReq);
            var meBody = await meRes.Content.ReadAsStringAsync();
            if (!meRes.IsSuccessStatusCode)
            {
                await WriteTextAsync(ctx.Response, 401,
                    LoginPage(ctx, "No se pudo leer tu perfil de Discord."),
                    "text/html; charset=utf-8", noStore: true);
                return;
            }

            using var meJson = JsonDocument.Parse(meBody);
            var root = meJson.RootElement;
            var idStr = root.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
            var username = root.TryGetProperty("username", out var unEl) ? (unEl.GetString() ?? "") : "";
            var globalName = root.TryGetProperty("global_name", out var gnEl) && gnEl.ValueKind == JsonValueKind.String
                ? (gnEl.GetString() ?? username)
                : username;
            var avatarHash = root.TryGetProperty("avatar", out var avEl) && avEl.ValueKind == JsonValueKind.String
                ? avEl.GetString()
                : null;

            if (!ulong.TryParse(idStr, out var discordId))
            {
                await WriteTextAsync(ctx.Response, 401, LoginPage(ctx, "ID de Discord inválido."), "text/html; charset=utf-8", noStore: true);
                return;
            }

            if (!_allowedDiscordIds.Contains(discordId))
            {
                await WriteTextAsync(ctx.Response, 403, PanelHtmlBuilder.ForbiddenPage(username, discordId), "text/html; charset=utf-8", noStore: true);
                return;
            }

            var avatarUrl = !string.IsNullOrWhiteSpace(avatarHash)
                ? $"https://cdn.discordapp.com/avatars/{discordId}/{avatarHash}.png?size=128"
                : $"https://cdn.discordapp.com/embed/avatars/{(discordId >> 22) % 6}.png";

            var sessionId = RandomToken(32);
            var csrf = RandomToken(24);
            _sessions[sessionId] = new PanelSession(
                discordId,
                username,
                string.IsNullOrWhiteSpace(globalName) ? username : globalName,
                avatarUrl,
                "discord",
                csrf,
                DateTime.UtcNow.Add(SessionLifetime));

            SetCookie(ctx, "ntb_panel", sessionId, (int)SessionLifetime.TotalSeconds, "Lax");
            Redirect(ctx.Response, "/panel");
        }

        private async Task PasswordLoginAsync(HttpListenerContext ctx)
        {
            if (_passwordHashes.Count == 0)
            {
                await WriteTextAsync(ctx.Response, 403, LoginPage(ctx, "Acceso por usuario/contraseña desactivado. Usa Discord."), "text/html; charset=utf-8", noStore: true);
                return;
            }

            var ip = ctx.Request.RemoteEndPoint?.Address.ToString() ?? "unknown";
            var now = DateTime.UtcNow;
            var attempts = _loginAttempts.AddOrUpdate(ip,
                _ => new LoginAttempts(0, now),
                (_, old) => now - old.WindowStartedUtc > TimeSpan.FromMinutes(15) ? new LoginAttempts(0, now) : old);
            if (attempts.Count >= 10)
            {
                await WriteTextAsync(ctx.Response, 429, LoginPage(ctx, "Demasiados intentos. Espera 15 minutos."), "text/html; charset=utf-8", noStore: true);
                return;
            }

            using var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
            var body = await reader.ReadToEndAsync();
            if (body.Length > 4096) { await WriteTextAsync(ctx.Response, 413, "Solicitud demasiado grande.", "text/plain; charset=utf-8"); return; }
            var form = ParseForm(body);
            var username = form.GetValueOrDefault("username", "");
            var password = form.GetValueOrDefault("password", "");
            bool valid = _passwordHashes.TryGetValue(username, out var expectedHash) &&
                CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(password)), expectedHash);
            if (!valid)
            {
                _loginAttempts[ip] = attempts with { Count = attempts.Count + 1 };
                await WriteTextAsync(ctx.Response, 401, LoginPage(ctx, "Usuario o contraseña incorrectos."), "text/html; charset=utf-8", noStore: true);
                return;
            }

            _loginAttempts.TryRemove(ip, out _);
            var sessionId = RandomToken(32);
            var csrf = RandomToken(24);
            _sessions[sessionId] = new PanelSession(0, username, username, "", "password", csrf, now.Add(SessionLifetime));
            SetCookie(ctx, "ntb_panel", sessionId, (int)SessionLifetime.TotalSeconds, "Lax");
            Redirect(ctx.Response, "/panel");
        }

        private async Task HandleGeoBatchAsync(HttpListenerContext ctx)
        {
            using var sr = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
            var body = await sr.ReadToEndAsync();
            if (body.Length > 16384) { await WriteJsonAsync(ctx.Response, 413, "{\"ok\":false}"); return; }

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("ips", out var ipsEl) || ipsEl.ValueKind != JsonValueKind.Array)
            {
                await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false}");
                return;
            }

            var rawList = ipsEl.EnumerateArray()
                .Where(x => x.ValueKind == JsonValueKind.String)
                .Select(x => x.GetString()?.Trim() ?? "")
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(40)
                .ToList();

            var geos = new Dictionary<string, IpGeoInfo>(StringComparer.OrdinalIgnoreCase);
            var tasks = rawList.Select(async raw =>
            {
                var info = await _geoIp.LookupAsync(raw);
                lock (geos) geos[raw] = info;
            });
            await Task.WhenAll(tasks);

            await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new { ok = true, geos }, CamelCaseJsonOptions));
        }

        private List<object> SearchDiscordMembers(string query)
        {
            var results = new List<object>();
            var customerRoleId = GetConfiguredCustomerRoleId();
            var seen = new HashSet<ulong>();
            var q = query.Trim();

            foreach (var guild in _client.Guilds)
            {
                foreach (var m in guild.Users)
                {
                    if (m.IsBot || !seen.Add(m.Id)) continue;

                    var idStr = m.Id.ToString(CultureInfo.InvariantCulture);
                    var username = m.Username ?? "";
                    var globalName = !string.IsNullOrWhiteSpace(m.GlobalName) ? m.GlobalName : username;
                    var nick = m.Nickname ?? "";

                    if (!string.IsNullOrEmpty(q))
                    {
                        bool match = username.Contains(q, StringComparison.OrdinalIgnoreCase)
                            || globalName.Contains(q, StringComparison.OrdinalIgnoreCase)
                            || nick.Contains(q, StringComparison.OrdinalIgnoreCase)
                            || idStr.Contains(q, StringComparison.OrdinalIgnoreCase);
                        if (!match) continue;
                    }

                    bool hasCustomer = m.Roles.Any(r => r.Id == customerRoleId || string.Equals(r.Name, "Customer", StringComparison.OrdinalIgnoreCase));
                    var avatarUrl = m.GetAvatarUrl(ImageFormat.Png, 128)
                        ?? m.GetDefaultAvatarUrl()
                        ?? $"https://cdn.discordapp.com/embed/avatars/{(m.Id >> 22) % 6}.png";

                    results.Add(new
                    {
                        id = idStr,
                        username,
                        globalName = string.IsNullOrWhiteSpace(nick) ? globalName : nick,
                        avatarUrl,
                        hasCustomerRole = hasCustomer
                    });

                    if (results.Count >= 15) return results;
                }
            }
            return results;
        }

        private async Task HandlePanelGenerateAsync(HttpListenerContext ctx, PanelSession session)
        {
            if (!ctx.Request.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) ?? true)
            {
                await WriteJsonAsync(ctx.Response, 415, "{\"ok\":false}");
                return;
            }

            using var sr = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
            var body = await sr.ReadToEndAsync();
            if (body.Length > 8192) { await WriteJsonAsync(ctx.Response, 413, "{\"ok\":false}"); return; }

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var product = root.TryGetProperty("product", out var pEl) ? (pEl.GetString() ?? "").Trim() : "";
            var duration = root.TryGetProperty("duration", out var dEl) ? (dEl.GetString() ?? "").Trim() : "";
            var quantity = root.TryGetProperty("quantity", out var qEl) && qEl.TryGetInt32(out var qVal) ? qVal : 1;
            var notes = root.TryGetProperty("notes", out var nEl) ? (nEl.GetString() ?? "").Trim() : "";
            var assignRaw = root.TryGetProperty("assignDiscordId", out var aEl) ? (aEl.GetString() ?? "").Trim() : "";
            var channelRaw = root.TryGetProperty("discordChannelId", out var cEl) ? (cEl.GetString() ?? "").Trim() : "";

            var settings = GetConnectorSettingsSnapshot();
            if (string.IsNullOrWhiteSpace(channelRaw) && settings.GetValueOrDefault("notify_on_generate") == "true")
            {
                channelRaw = settings.GetValueOrDefault("log_channel_id", "");
            }

            if (string.IsNullOrWhiteSpace(product) || string.IsNullOrWhiteSpace(duration))
            {
                await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"error\":\"Producto y plan son obligatorios.\"}");
                return;
            }
            if (quantity < 1 || quantity > 25)
            {
                await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"error\":\"La cantidad debe ser entre 1 y 25.\"}");
                return;
            }

            ulong assignId = 0;
            string assignUsername = "";
            string assignGlobalName = "";
            string assignAvatarUrl = "";
            if (!string.IsNullOrWhiteSpace(assignRaw))
            {
                if (!ulong.TryParse(assignRaw, out assignId) || assignId == 0)
                {
                    await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"error\":\"Discord ID inválido.\"}");
                    return;
                }
                var profile = await ResolveDiscordUserAsync(assignId);
                if (profile != null)
                {
                    assignUsername = profile.Username;
                    assignGlobalName = profile.GlobalName;
                    assignAvatarUrl = profile.AvatarUrl;
                }
            }

            var createdCodes = new List<string>(quantity);
            var creatorName = !string.IsNullOrWhiteSpace(session.Username) ? session.Username : "Panel";
            for (int i = 0; i < quantity; i++)
            {
                var code = _keyService.GenerateUniqueCode(product, duration);
                _keyService.GenerateKeyWithCode(
                    code,
                    product,
                    duration,
                    createdByDiscordId: session.DiscordId,
                    createdByName: creatorName,
                    assignDiscordId: assignId,
                    assignUsername: assignUsername,
                    assignGlobalName: assignGlobalName,
                    assignAvatarUrl: assignAvatarUrl,
                    notes: notes);
                createdCodes.Add(code);
            }

            if (assignId != 0 && settings.GetValueOrDefault("auto_sync_role_on_assign") == "true")
            {
                await TrySetCustomerRoleAsync(assignId, grant: true, settings);
            }

            _db.AddVerifyEvent("admin", string.Join(", ", createdCodes.Take(3)), product, "", GetClientIp(ctx) ?? "", true,
                $"Generadas {createdCodes.Count} key(s) ({duration}) por {creatorName}");

            if (ulong.TryParse(channelRaw, out var targetChannelId) && targetChannelId != 0)
            {
                if (_client.GetChannel(targetChannelId) is IMessageChannel textCh)
                {
                    try
                    {
                        var embed = new EmbedBuilder()
                            .WithTitle("New Key Generated (Panel) / Nueva Key Generada")
                            .AddField("Product", product, true)
                            .AddField("Duration", duration, true)
                            .AddField("Generated By", creatorName, true)
                            .WithDescription($"```\n{string.Join("\n", createdCodes)}\n```")
                            .WithColor(new Color(0x89, 0x2B, 0xE2))
                            .Build();
                        await textCh.SendMessageAsync(text: string.Join("\n", createdCodes), embed: embed);
                    }
                    catch { }
                }
            }

            if (settings.GetValueOrDefault("notify_on_generate") == "true")
            {
                _ = SendWebhookNotificationAsync(
                    settings.GetValueOrDefault("webhook_url", ""),
                    "🔑 Nuevas Keys Generadas",
                    $"**Producto:** {product} ({duration})\n**Cantidad:** {createdCodes.Count}\n**Admin:** {creatorName}\n```{string.Join("\n", createdCodes)}```",
                    0x8b5cf6);
            }

            await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new { ok = true, keys = createdCodes }));
        }

        private async Task HandlePanelBulkActionAsync(HttpListenerContext ctx)
        {
            using var sr = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
            var body = await sr.ReadToEndAsync();
            if (body.Length > 32768) { await WriteJsonAsync(ctx.Response, 413, "{\"ok\":false}"); return; }

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            string action = root.TryGetProperty("action", out var aEl) ? (aEl.GetString() ?? "").Trim() : "";
            if (!root.TryGetProperty("keys", out var keysEl) || keysEl.ValueKind != JsonValueKind.Array || string.IsNullOrWhiteSpace(action))
            {
                await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"error\":\"Solicitud inválida\"}");
                return;
            }

            var codes = keysEl.EnumerateArray()
                .Where(x => x.ValueKind == JsonValueKind.String)
                .Select(x => (x.GetString() ?? "").Trim())
                .Where(s => !string.IsNullOrEmpty(s))
                .Distinct(StringComparer.Ordinal)
                .Take(100)
                .ToList();

            int done = 0;
            var settings = GetConnectorSettingsSnapshot();
            foreach (var code in codes)
            {
                bool ok = false;
                switch (action)
                {
                    case "reset": ok = _keyService.ResetHWID(code); break;
                    case "add1d": ok = _keyService.AddTime(code, 1, 0, out _); break;
                    case "add7d": ok = _keyService.AddTime(code, 7, 0, out _); break;
                    case "ban":
                        ok = _keyService.SetKeyBanned(code, true, out var cid);
                        if (ok && cid != 0) await TrySetCustomerRoleAsync(cid, false, settings);
                        break;
                    case "unban": ok = _keyService.SetKeyBanned(code, false, out _); break;
                    case "delete": ok = _keyService.DeleteKey(code, out _); break;
                }
                if (ok) done++;
            }

            _db.AddVerifyEvent("admin", $"BULK:{done}/{codes.Count}", "", "", GetClientIp(ctx) ?? "", true, $"Bulk {action} en {done} key(s)");
            await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new { ok = true, message = $"Acción '{action}' aplicada a {done}/{codes.Count} keys." }));
        }

        private async Task HandlePanelActionAsync(HttpListenerContext ctx)
        {
            if (!ctx.Request.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) ?? true)
            {
                await WriteJsonAsync(ctx.Response, 415, "{\"ok\":false}");
                return;
            }

            using var sr = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
            var body = await sr.ReadToEndAsync();
            if (body.Length > 16384) { await WriteJsonAsync(ctx.Response, 413, "{\"ok\":false}"); return; }

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            string key = root.TryGetProperty("key", out var kEl) ? (kEl.GetString() ?? "").Trim() : "";
            string action = root.TryGetProperty("action", out var aEl) ? (aEl.GetString() ?? "").Trim() : "";

            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(action))
            {
                await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"error\":\"Missing key or action\"}");
                return;
            }

            bool ok = false;
            string msg = string.Empty;
            var settings = GetConnectorSettingsSnapshot();
            var clientIp = GetClientIp(ctx) ?? "";

            switch (action)
            {
                case "reset":
                    ok = _keyService.ResetHWID(key);
                    msg = ok ? "HWID reseteado." : "Key no encontrada.";
                    break;
                case "reset_activation":
                    ok = _keyService.ResetActivation(key);
                    msg = ok ? "Activación reiniciada." : "Key no encontrada.";
                    break;
                case "add1d":
                    ok = _keyService.AddTime(key, 1, 0, out msg);
                    break;
                case "add7d":
                    ok = _keyService.AddTime(key, 7, 0, out msg);
                    break;
                case "add30d":
                    ok = _keyService.AddTime(key, 30, 0, out msg);
                    break;
                case "add_time":
                {
                    int days = root.TryGetProperty("days", out var dEl) && dEl.TryGetInt32(out var dv) ? dv : 0;
                    int hours = root.TryGetProperty("hours", out var hEl) && hEl.TryGetInt32(out var hv) ? hv : 0;
                    ok = _keyService.AddTime(key, days, hours, out msg);
                    break;
                }
                case "ban":
                {
                    ok = _keyService.SetKeyBanned(key, true, out var claimedId);
                    if (ok && claimedId != 0)
                        await TrySetCustomerRoleAsync(claimedId, false, settings);
                    msg = ok ? "Key baneada." : "Key no encontrada.";
                    if (ok && settings.GetValueOrDefault("notify_on_ban") == "true")
                        _ = DispatchConnectorNoticeAsync(settings, "⛔ Key Baneada", $"Key `{key}` baneada desde el panel.", 0xef4444);
                    break;
                }
                case "unban":
                    ok = _keyService.SetKeyBanned(key, false, out _);
                    msg = ok ? "Key desbaneada." : "Key no encontrada.";
                    break;
                case "delete":
                    ok = _keyService.DeleteKey(key, out _);
                    msg = ok ? "Key eliminada de la base de datos." : "Key no encontrada.";
                    break;
                case "assign_user":
                {
                    var rawId = root.TryGetProperty("discordId", out var uEl) ? (uEl.GetString() ?? "").Trim() : "";
                    if (string.IsNullOrWhiteSpace(rawId) || rawId == "0")
                    {
                        ok = _keyService.SetCustomer(key, 0, "", "", "");
                        msg = ok ? "Usuario desvinculado." : "Key no encontrada.";
                    }
                    else if (ulong.TryParse(rawId, out var targetId))
                    {
                        var profile = await ResolveDiscordUserAsync(targetId);
                        ok = _keyService.SetCustomer(
                            key,
                            targetId,
                            profile?.Username ?? "",
                            profile?.GlobalName ?? "",
                            profile?.AvatarUrl ?? "");
                        if (ok && settings.GetValueOrDefault("auto_sync_role_on_assign") == "true")
                            await TrySetCustomerRoleAsync(targetId, true, settings);
                        _userCache.TryRemove(targetId, out _);
                        msg = ok ? "Usuario vinculado." : "Key no encontrada.";
                    }
                    else
                    {
                        msg = "Discord ID inválido.";
                    }
                    break;
                }
                case "sync_role":
                {
                    var targetKey = _keyService.GetKeyInfo(key);
                    var targetUid = targetKey == null ? 0UL : (targetKey.ClaimedByDiscordId != 0 ? targetKey.ClaimedByDiscordId : targetKey.OwnerId);
                    if (targetUid == 0)
                    {
                        msg = "La key no tiene usuario de Discord vinculado.";
                        break;
                    }
                    bool grant = !root.TryGetProperty("grant", out var gEl) || gEl.ValueKind != JsonValueKind.False;
                    ok = await TrySetCustomerRoleAsync(targetUid, grant, settings);
                    _userCache.TryRemove(targetUid, out _);
                    msg = ok
                        ? (grant ? "Rol Customer asignado en Discord." : "Rol Customer retirado en Discord.")
                        : "No se pudo modificar el rol (el usuario no está en el servidor o faltan permisos).";
                    break;
                }
                case "dm_user":
                {
                    var targetKey = _keyService.GetKeyInfo(key);
                    var targetUid = targetKey == null ? 0UL : (targetKey.ClaimedByDiscordId != 0 ? targetKey.ClaimedByDiscordId : targetKey.OwnerId);
                    if (targetKey == null || targetUid == 0)
                    {
                        msg = "La key no tiene usuario de Discord vinculado.";
                        break;
                    }
                    var extraMsg = root.TryGetProperty("message", out var mEl) ? (mEl.GetString() ?? "").Trim() : "";
                    ok = await TrySendKeyDmAsync(targetUid, targetKey, extraMsg);
                    msg = ok ? "DM enviado correctamente por Discord." : "No se pudo enviar DM (el usuario tiene DMs cerrados o no comparte servidor).";
                    break;
                }
                case "update_notes":
                {
                    var notes = root.TryGetProperty("notes", out var nEl) ? (nEl.GetString() ?? "").Trim() : "";
                    ok = _keyService.UpdateNotes(key, notes);
                    msg = ok ? "Notas guardadas." : "Key no encontrada.";
                    break;
                }
                case "ban_ip":
                {
                    var targetKey = _keyService.GetKeyInfo(key);
                    var ip = root.TryGetProperty("ip", out var ipEl) ? (ipEl.GetString() ?? "").Trim() : (targetKey?.LastIp ?? "");
                    if (string.IsNullOrWhiteSpace(ip))
                    {
                        msg = "No hay IP registrada en esta key.";
                    }
                    else
                    {
                        _keyService.BanIp(ip, $"Banned via panel (key {key})");
                        ok = true;
                        msg = $"IP {ip} baneada.";
                        if (settings.GetValueOrDefault("notify_on_ban") == "true")
                            _ = DispatchConnectorNoticeAsync(settings, "🛡️ IP Baneada", $"IP `{ip}` bloqueada (Key `{key}`).", 0xef4444);
                    }
                    break;
                }
                case "unban_ip":
                {
                    var targetKey = _keyService.GetKeyInfo(key);
                    var ip = root.TryGetProperty("ip", out var ipEl) ? (ipEl.GetString() ?? "").Trim() : (targetKey?.LastIp ?? "");
                    if (string.IsNullOrWhiteSpace(ip))
                    {
                        msg = "No hay IP para desbanear.";
                    }
                    else
                    {
                        _keyService.UnbanIp(ip);
                        ok = true;
                        msg = $"IP {ip} desbaneada.";
                    }
                    break;
                }
                case "discord_ban":
                {
                    var targetKey = _keyService.GetKeyInfo(key);
                    if (targetKey == null)
                    {
                        msg = "Key no encontrada.";
                        break;
                    }
                    var targetUid = targetKey.ClaimedByDiscordId != 0 ? targetKey.ClaimedByDiscordId : targetKey.OwnerId;
                    if (targetUid == 0)
                    {
                        msg = "Esta key no tiene usuario de Discord vinculado.";
                        break;
                    }
                    var reason = root.TryGetProperty("reason", out var rEl) && !string.IsNullOrWhiteSpace(rEl.GetString())
                        ? rEl.GetString()!.Trim()
                        : $"Banned via Senza Panel (Key {key})";
                    int bannedGuilds = 0;
                    foreach (var guild in _client.Guilds)
                    {
                        try
                        {
                            await guild.AddBanAsync(targetUid, 0, reason);
                            bannedGuilds++;
                        }
                        catch { }
                    }
                    _keyService.SetKeyBanned(key, true, out _);
                    if (!string.IsNullOrWhiteSpace(targetKey.LastIp))
                        _keyService.BanIp(targetKey.LastIp, reason);
                    ok = bannedGuilds > 0;
                    msg = ok
                        ? $"Usuario {targetUid} baneado en Discord ({bannedGuilds} servidor/es), key e IP bloqueadas."
                        : "No se pudo banear en Discord (revisa permisos Ban Members del bot). Key bloqueada.";
                    if (settings.GetValueOrDefault("notify_on_ban") == "true")
                        _ = DispatchConnectorNoticeAsync(settings, "🔨 Ban en Discord + Key", $"Usuario `{targetUid}` / Key `{key}`.\n{msg}", 0xef4444);
                    break;
                }
                default:
                    msg = "Acción desconocida.";
                    break;
            }

            _db.AddVerifyEvent("admin", key, "", "", clientIp, ok, $"{action}: {msg}");
            await WriteJsonAsync(ctx.Response, ok ? 200 : 400, JsonSerializer.Serialize(new { ok, message = msg }));
        }

        private async Task HandleBannedIpManageAsync(HttpListenerContext ctx)
        {
            using var sr = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
            var body = await sr.ReadToEndAsync();
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var action = root.TryGetProperty("action", out var aEl) ? (aEl.GetString() ?? "").Trim() : "";
            var ip = GeoIpService.NormalizeIp(root.TryGetProperty("ip", out var ipEl) ? ipEl.GetString() : "");
            var reason = root.TryGetProperty("reason", out var rEl) ? (rEl.GetString() ?? "").Trim() : "";

            if (string.IsNullOrWhiteSpace(ip))
            {
                await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"message\":\"IP inválida.\"}");
                return;
            }

            if (action == "ban")
            {
                _keyService.BanIp(ip, string.IsNullOrWhiteSpace(reason) ? "Manual ban via KeyAdmin" : reason);
                _db.AddVerifyEvent("admin", "IP_BAN", "", "", ip, true, $"IP {ip} baneada: {reason}");
                await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new { ok = true, message = $"IP {ip} baneada." }));
                return;
            }
            if (action == "unban")
            {
                _keyService.UnbanIp(ip);
                _db.AddVerifyEvent("admin", "IP_UNBAN", "", "", ip, true, $"IP {ip} desbaneada");
                await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new { ok = true, message = $"IP {ip} desbaneada." }));
                return;
            }

            await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"message\":\"Acción desconocida.\"}");
        }

        private async Task HandleSaveConnectorsAsync(HttpListenerContext ctx)
        {
            using var sr = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
            var body = await sr.ReadToEndAsync();
            if (body.Length > 16384) { await WriteJsonAsync(ctx.Response, 413, "{\"ok\":false}"); return; }

            using var doc = JsonDocument.Parse(body);
            var allowedKeys = new[]
            {
                "log_channel_id", "webhook_url", "customer_role_id", "api_shared_secret",
                "notify_on_generate", "notify_on_verify", "notify_on_hwid_mismatch", "notify_on_ban", "auto_sync_role_on_assign"
            };

            var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var k in allowedKeys)
            {
                if (doc.RootElement.TryGetProperty(k, out var el) && el.ValueKind == JsonValueKind.String)
                    updates[k] = (el.GetString() ?? "").Trim();
            }

            _db.SetPanelSettings(updates);
            _userCache.Clear();
            _db.AddVerifyEvent("admin", "CONNECTORS", "", "", GetClientIp(ctx) ?? "", true, "Configuración de conectores guardada");
            await WriteJsonAsync(ctx.Response, 200, "{\"ok\":true,\"message\":\"Conectores guardados correctamente.\"}");
        }

        private async Task HandleTestConnectorAsync(HttpListenerContext ctx)
        {
            using var sr = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
            var body = await sr.ReadToEndAsync();
            using var doc = JsonDocument.Parse(body);
            var target = doc.RootElement.TryGetProperty("target", out var tEl) ? (tEl.GetString() ?? "").Trim() : "";
            var settings = GetConnectorSettingsSnapshot();

            if (target == "channel")
            {
                var chRaw = settings.GetValueOrDefault("log_channel_id", "");
                if (!ulong.TryParse(chRaw, out var chId) || chId == 0)
                {
                    await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"message\":\"Selecciona y guarda primero un canal de Discord.\"}");
                    return;
                }
                if (_client.GetChannel(chId) is not IMessageChannel ch)
                {
                    await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"message\":\"No se encontró ese canal o el bot no tiene acceso.\"}");
                    return;
                }
                var embed = new EmbedBuilder()
                    .WithTitle("🔌 Test de Conector · Senza KeyAdmin")
                    .WithDescription("El conector entre el Panel Web y este canal de Discord funciona correctamente.")
                    .WithColor(new Color(0x06, 0xB6, 0xD4))
                    .WithCurrentTimestamp()
                    .Build();
                await ch.SendMessageAsync(embed: embed);
                await WriteJsonAsync(ctx.Response, 200, "{\"ok\":true,\"message\":\"Mensaje de prueba enviado al canal de Discord.\"}");
                return;
            }

            if (target == "webhook")
            {
                var wh = settings.GetValueOrDefault("webhook_url", "");
                if (string.IsNullOrWhiteSpace(wh))
                {
                    await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"message\":\"Configura y guarda una Webhook URL primero.\"}");
                    return;
                }
                bool sent = await SendWebhookNotificationAsync(wh, "🔌 Test Webhook · Senza KeyAdmin", "Conexión Webhook operativa correctamente.", 0x06b6d4);
                await WriteJsonAsync(ctx.Response, sent ? 200 : 400, sent
                    ? "{\"ok\":true,\"message\":\"Webhook probado correctamente.\"}"
                    : "{\"ok\":false,\"message\":\"No se pudo enviar al Webhook (revisa la URL).\"}");
                return;
            }

            await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"message\":\"Destino de prueba inválido.\"}");
        }

        private async Task HandleSimulateVerifyAsync(HttpListenerContext ctx)
        {
            using var sr = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
            var body = await sr.ReadToEndAsync();
            using var doc = JsonDocument.Parse(body);
            var r = doc.RootElement;
            string code = r.TryGetProperty("key", out var kp) ? (kp.GetString() ?? "").Trim() : "";
            string hwid = r.TryGetProperty("hwid", out var hp) ? (hp.GetString() ?? "").Trim() : "";
            string? expectedProduct = r.TryGetProperty("product", out var pp) ? pp.GetString()?.Trim() : null;
            if (string.IsNullOrWhiteSpace(expectedProduct)) expectedProduct = null;

            string error = "";
            bool wouldPass = false;
            var key = string.IsNullOrWhiteSpace(code) ? null : _keyService.GetKeyInfo(code);

            if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(hwid))
                error = "Missing key or HWID.";
            else if (key == null)
                error = "Invalid key.";
            else if (key.Banned)
                error = "Key is banned.";
            else if (key.ClaimedByDiscordId == 0)
                error = "Key valid, but need customer role.";
            else if (!string.IsNullOrWhiteSpace(expectedProduct) && !string.Equals(key.Product, expectedProduct, StringComparison.OrdinalIgnoreCase))
                error = $"Key is for {key.Product}, not {expectedProduct}.";
            else
            {
                var life = KeyService.GetDurationLife(key.Duration);
                if (life.HasValue && key.ActivatedAtUtc.HasValue && DateTime.UtcNow > key.ActivatedAtUtc.Value + life.Value)
                    error = "Key has expired.";
                else if (!string.IsNullOrWhiteSpace(key.HWID) && !string.Equals(key.HWID, hwid, StringComparison.Ordinal))
                    error = "HWID mismatch (key locked to another PC).";
                else
                    wouldPass = true;
            }

            await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new
            {
                dryRun = true,
                wouldPass,
                httpStatus = wouldPass ? 200 : 403,
                error = wouldPass ? null : error,
                product = key?.Product,
                duration = key?.Duration,
                hwidBound = key?.HWID,
                claimedByDiscordId = key?.ClaimedByDiscordId.ToString(CultureInfo.InvariantCulture)
            }, CamelCaseJsonOptions));
        }

        private sealed record ActiveExeVersionDto(string Version, string Url, string Sha256, long Size, string Source);

        private async Task<ActiveExeVersionDto?> ResolveCurrentExeVersionAsync(HttpListenerContext ctx)
        {
            var sourcePref = _db.GetPanelSetting("exe_source") ?? "";
            var dbCur = _db.GetCurrentAppExe();

            if (!string.Equals(sourcePref, "db", StringComparison.OrdinalIgnoreCase) && _r2.IsConfigured())
            {
                var latest = await _r2.GetLatestVersionAsync();
                if (latest != null)
                {
                    return new ActiveExeVersionDto(latest.Value.version, latest.Value.publicUrl, latest.Value.sha256, latest.Value.size, "r2");
                }
            }

            if (dbCur != null)
            {
                var url = !string.IsNullOrWhiteSpace(dbCur.Value.downloadUrl)
                    ? dbCur.Value.downloadUrl
                    : GetPublicBaseUrl(ctx) + "/api/exe";
                var size = dbCur.Value.bytes != null ? dbCur.Value.bytes.LongLength : 0L;
                return new ActiveExeVersionDto(dbCur.Value.version, url, dbCur.Value.sha256, size, !string.IsNullOrWhiteSpace(dbCur.Value.downloadUrl) ? "r2-url" : "db");
            }

            if (string.Equals(sourcePref, "db", StringComparison.OrdinalIgnoreCase) && _r2.IsConfigured())
            {
                var latest = await _r2.GetLatestVersionAsync();
                if (latest != null)
                {
                    return new ActiveExeVersionDto(latest.Value.version, latest.Value.publicUrl, latest.Value.sha256, latest.Value.size, "r2");
                }
            }

            return null;
        }

        private async Task HandleExeUploadAsync(HttpListenerContext ctx, PanelSession session)
        {
            var version = (ctx.Request.QueryString["version"] ?? "").Trim();
            var filename = Path.GetFileName((ctx.Request.QueryString["filename"] ?? "").Trim());
            if (string.IsNullOrWhiteSpace(version))
            {
                await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"error\":\"Indica la versión (ej: 1.0.8).\"}");
                return;
            }
            if (string.IsNullOrWhiteSpace(filename))
                filename = $"senza-{version}.exe";

            const int MaxExeBytes = 150 * 1024 * 1024;
            if (ctx.Request.ContentLength64 > MaxExeBytes)
            {
                await WriteJsonAsync(ctx.Response, 413, "{\"ok\":false,\"error\":\"Archivo demasiado grande (máx 150 MB).\"}");
                return;
            }

            using var ms = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await ctx.Request.InputStream.ReadAsync(buffer, 0, buffer.Length)) > 0)
            {
                if (ms.Length + read > MaxExeBytes)
                {
                    await WriteJsonAsync(ctx.Response, 413, "{\"ok\":false,\"error\":\"Archivo demasiado grande (máx 150 MB).\"}");
                    return;
                }
                ms.Write(buffer, 0, read);
            }

            var bytes = ms.ToArray();
            if (bytes.Length < 1024)
            {
                await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"error\":\"El archivo .exe está vacío o es inválido.\"}");
                return;
            }

            string storageMode = "db";
            string finalUrl = GetPublicBaseUrl(ctx) + "/api/exe";
            string sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            string r2Warning = "";

            if (_r2.HasS3WriteAccess())
            {
                var up = await _r2.UploadExeAndPublishAsync(version, filename, bytes);
                if (up.ok && !string.IsNullOrWhiteSpace(up.publicUrl))
                {
                    _db.SetAppExeUrl(version, filename, up.publicUrl, up.sha256, bytes.LongLength);
                    _db.SetPanelSettings(new Dictionary<string, string> { ["exe_source"] = "r2" });
                    storageMode = "r2";
                    finalUrl = up.publicUrl;
                    sha256 = up.sha256;
                }
                else
                {
                    r2Warning = up.error;
                    _db.SetAppExe(version, filename, bytes);
                    _db.SetPanelSettings(new Dictionary<string, string> { ["exe_source"] = "db" });
                }
            }
            else
            {
                _db.SetAppExe(version, filename, bytes);
                _db.SetPanelSettings(new Dictionary<string, string> { ["exe_source"] = "db" });
            }

            var creator = !string.IsNullOrWhiteSpace(session.Username) ? session.Username : "Panel";
            _db.AddVerifyEvent("admin", $"EXE v{version}", "", "", GetClientIp(ctx) ?? "", true,
                $"Auto-update v{version} ({bytes.Length / 1024} KB) publicado en {storageMode.ToUpperInvariant()} por {creator}");

            var settings = GetConnectorSettingsSnapshot();
            if (settings.GetValueOrDefault("notify_on_generate") == "true")
            {
                _ = DispatchConnectorNoticeAsync(
                    settings,
                    $"🚀 Nueva versión publicada: v{version}",
                    $"**Archivo:** `{filename}` ({bytes.Length / 1024} KB)\n**Modo:** {storageMode.ToUpperInvariant()}\n**Admin:** {creator}\nLos clientes conectados recibirán el auto-update en `/api/version`.",
                    0x06b6d4);
            }

            var msg = storageMode == "r2"
                ? $"v{version} subida a Cloudflare R2 y version.json actualizado para todos."
                : $"v{version} publicada desde el servidor (/api/exe) para auto-update" + (string.IsNullOrEmpty(r2Warning) ? "." : $" (R2 fallback: {r2Warning}).");

            await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new
            {
                ok = true,
                version,
                filename,
                size = bytes.LongLength,
                sha256,
                url = finalUrl,
                mode = storageMode,
                message = msg
            }, CamelCaseJsonOptions));
        }

        private bool IsLoaderApiAuthorized(HttpListenerContext ctx)
        {
            var settings = GetConnectorSettingsSnapshot();
            var secret = settings.GetValueOrDefault("api_shared_secret", "");
            if (string.IsNullOrWhiteSpace(secret)) return true;

            var provided = ctx.Request.Headers["X-Api-Key"] ?? "";
            return !string.IsNullOrEmpty(provided) && CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(provided),
                Encoding.UTF8.GetBytes(secret));
        }

        private async Task HandleVerifyAsync(HttpListenerContext ctx)
        {
            string? clientIp = GetClientIp(ctx);
            if (!IsLoaderApiAuthorized(ctx))
            {
                _db.AddVerifyEvent("verify", "", "", "", clientIp ?? "", false, "Unauthorized X-Api-Key");
                await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false,\"error\":\"Invalid API key.\"}");
                return;
            }

            using var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
            var body = await reader.ReadToEndAsync();
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            string key = root.TryGetProperty("key", out var kp) ? (kp.GetString() ?? "") : "";
            string hwid = root.TryGetProperty("hwid", out var hp) ? (hp.GetString() ?? "") : "";
            string? product = root.TryGetProperty("product", out var pp) ? pp.GetString() : null;

            var settings = GetConnectorSettingsSnapshot();

            if (_keyService.VerifyAndBindHwid(key, hwid, product, out var err, out var keyObj, clientIp) && keyObj != null)
            {
                string discordName = keyObj.ClaimedByGlobalName;
                string avatarUrl = keyObj.ClaimedByAvatarUrl;
                if (keyObj.ClaimedByDiscordId != 0 && (string.IsNullOrWhiteSpace(discordName) || string.IsNullOrWhiteSpace(avatarUrl)))
                {
                    var profile = await ResolveDiscordUserAsync(keyObj.ClaimedByDiscordId);
                    if (profile != null)
                    {
                        discordName = !string.IsNullOrWhiteSpace(profile.GlobalName) ? profile.GlobalName : profile.Username;
                        avatarUrl = profile.AvatarUrl;
                        if (string.IsNullOrWhiteSpace(keyObj.ClaimedByUsername))
                        {
                            keyObj.ClaimedByUsername = profile.Username;
                            keyObj.ClaimedByGlobalName = profile.GlobalName;
                            keyObj.ClaimedByAvatarUrl = profile.AvatarUrl;
                            _keyService.UpdateKey(keyObj);
                        }
                    }
                }

                TimeSpan? life = KeyService.GetDurationLife(keyObj.Duration);
                long expiresAtUnix = life.HasValue && keyObj.ActivatedAtUtc.HasValue
                    ? new DateTimeOffset(keyObj.ActivatedAtUtc.Value + life.Value).ToUnixTimeSeconds()
                    : DateTimeOffset.UtcNow.AddYears(10).ToUnixTimeSeconds();

                _db.AddVerifyEvent("verify", keyObj.Code, keyObj.Product, hwid, clientIp ?? "", true, "Verificación correcta");
                if (!string.IsNullOrWhiteSpace(clientIp)) _geoIp.WarmInBackground(new[] { clientIp }, 1);
                if (settings.GetValueOrDefault("notify_on_verify") == "true")
                {
                    _ = DispatchConnectorNoticeAsync(
                        settings,
                        "✅ Verify Exitoso",
                        $"Key: `{keyObj.Code}` ({keyObj.Product})\nUsuario: {discordName}\nIP: `{clientIp ?? "—"}`",
                        0x22c55e);
                }

                var okJson = JsonSerializer.Serialize(new
                {
                    ok = true,
                    product = keyObj.Product,
                    duration = keyObj.Duration,
                    expires_at = expiresAtUnix,
                    discord_name = discordName ?? "",
                    avatar_url = avatarUrl ?? ""
                });
                await WriteJsonAsync(ctx.Response, 200, okJson);
            }
            else
            {
                _db.AddVerifyEvent("verify", key.Trim(), product ?? "", hwid, clientIp ?? "", false, err);
                if (!string.IsNullOrWhiteSpace(clientIp)) _geoIp.WarmInBackground(new[] { clientIp }, 1);
                if (settings.GetValueOrDefault("notify_on_hwid_mismatch") == "true")
                {
                    _ = DispatchConnectorNoticeAsync(
                        settings,
                        "⚠️ Verify Rechazado",
                        $"Key: `{key.Trim()}`\nError: **{err}**\nIP: `{clientIp ?? "—"}`\nHWID: `{hwid}`",
                        0xf59e0b);
                }
                await WriteJsonAsync(ctx.Response, 403, JsonSerializer.Serialize(new { ok = false, error = err }));
            }
        }

        private async Task HandleHeartbeatAsync(HttpListenerContext ctx)
        {
            string? clientIp = GetClientIp(ctx);
            if (!IsLoaderApiAuthorized(ctx))
            {
                await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false,\"error\":\"Invalid API key.\"}");
                return;
            }

            using var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
            var body = await reader.ReadToEndAsync();
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            string key = root.TryGetProperty("key", out var kp) ? (kp.GetString() ?? "") : "";
            string hwid = root.TryGetProperty("hwid", out var hp) ? (hp.GetString() ?? "") : "";

            if (_keyService.RecordHeartbeat(key, hwid, clientIp, out var err))
            {
                _db.AddVerifyEvent("heartbeat", key.Trim(), "", hwid, clientIp ?? "", true, "Heartbeat OK");
                await WriteJsonAsync(ctx.Response, 200, "{\"ok\":true}");
            }
            else
            {
                _db.AddVerifyEvent("heartbeat", key.Trim(), "", hwid, clientIp ?? "", false, err);
                await WriteJsonAsync(ctx.Response, 403, JsonSerializer.Serialize(new { ok = false, error = err }));
            }
        }

        private static string? GetClientIp(HttpListenerContext ctx)
        {
            static string? PickValid(string? raw)
            {
                if (string.IsNullOrWhiteSpace(raw)) return null;
                var norm = GeoIpService.NormalizeIp(raw.Split(',')[0]);
                return string.IsNullOrEmpty(norm) ? null : norm;
            }

            return PickValid(ctx.Request.Headers["CF-Connecting-IP"])
                ?? PickValid(ctx.Request.Headers["X-Forwarded-For"])
                ?? PickValid(ctx.Request.Headers["X-Real-IP"])
                ?? PickValid(ctx.Request.RemoteEndPoint?.Address.ToString());
        }

        private async Task<string> BuildPanelPayloadAsync(HttpListenerContext ctx, PanelSession session)
        {
            var keys = _keyService.GetAllKeys();
            var allTickets = _db.GetAllTickets();
            var allVouches = _db.GetAllVouches();
            var settings = GetConnectorSettingsSnapshot();
            var customerRoleId = GetConfiguredCustomerRoleId(settings);

            var ticketsByUser = allTickets.GroupBy(t => t.UserId).ToDictionary(g => g.Key, g => g.ToList());
            var vouchesByUser = allVouches.GroupBy(v => v.UserId).ToDictionary(g => g.Key, g => g.ToList());

            var userIds = keys
                .Select(k => k.ClaimedByDiscordId != 0 ? k.ClaimedByDiscordId : k.OwnerId)
                .Where(id => id != 0)
                .Distinct()
                .ToList();

            var profiles = new Dictionary<ulong, CachedDiscordProfile?>();
            foreach (var uid in userIds)
            {
                profiles[uid] = await ResolveDiscordUserAsync(uid, customerRoleId);
            }

            _geoIp.WarmInBackground(keys.Select(k => k.LastIp), 20);

            var now = DateTime.UtcNow;
            var bannedIps = _keyService.GetBannedIps();
            bool presenceEnabled = string.Equals(Environment.GetEnvironmentVariable("ENABLE_PRESENCE_INTENT"), "true", StringComparison.OrdinalIgnoreCase);
            var keyItems = new List<object>(keys.Count);
            int activeCount = 0, pendingCount = 0, unclaimedCount = 0, expiredCount = 0, bannedCount = 0, hwidCount = 0, onlineCount = 0;

            foreach (var k in keys)
            {
                var effectiveUserId = k.ClaimedByDiscordId != 0 ? k.ClaimedByDiscordId : k.OwnerId;
                var life = KeyService.GetDurationLife(k.Duration);
                DateTime? expiresAt = (life.HasValue && k.ActivatedAtUtc.HasValue)
                    ? k.ActivatedAtUtc.Value + life.Value
                    : null;

                long? remainingSeconds = null;
                string remainingText;
                string status;

                if (k.Banned)
                {
                    status = "banned";
                    remainingText = "Baneada";
                    bannedCount++;
                }
                else if (effectiveUserId == 0)
                {
                    status = "unclaimed";
                    remainingText = life.HasValue ? $"{k.Duration} (sin reclamar)" : "Lifetime (sin reclamar)";
                    unclaimedCount++;
                }
                else if (life.HasValue && expiresAt.HasValue)
                {
                    var left = expiresAt.Value - now;
                    remainingSeconds = (long)left.TotalSeconds;
                    if (left <= TimeSpan.Zero)
                    {
                        status = "expired";
                        var ago = now - expiresAt.Value;
                        remainingText = $"Caducada hace {(int)ago.TotalDays}d {ago.Hours}h";
                        expiredCount++;
                    }
                    else
                    {
                        status = "active";
                        remainingText = $"{(int)left.TotalDays}d {left.Hours}h {left.Minutes}m";
                        activeCount++;
                    }
                }
                else if (!life.HasValue)
                {
                    status = "active";
                    remainingText = "Lifetime";
                    activeCount++;
                }
                else
                {
                    status = "pending";
                    remainingText = $"{k.Duration} (sin activar en loader)";
                    pendingCount++;
                }

                if (!string.IsNullOrWhiteSpace(k.HWID)) hwidCount++;

                bool loaderOnline = k.LastVerifiedAtUtc.HasValue && (now - k.LastVerifiedAtUtc.Value) <= TimeSpan.FromMinutes(10);
                string discordStatus = effectiveUserId != 0 ? GetLiveDiscordStatus(effectiveUserId, presenceEnabled) : "unknown";
                bool isDiscordOnline = discordStatus is "Online" or "Idle" or "DoNotDisturb" or "AFK";
                if (loaderOnline || isDiscordOnline) onlineCount++;
                bool ipBanned = !string.IsNullOrWhiteSpace(k.LastIp) && bannedIps.Contains(k.LastIp);
                var cachedGeo = !string.IsNullOrWhiteSpace(k.LastIp) ? _geoIp.TryGetCached(k.LastIp) : null;

                object? discordUserObj = null;
                if (effectiveUserId != 0)
                {
                    profiles.TryGetValue(effectiveUserId, out var prof);
                    if (prof != null && string.IsNullOrWhiteSpace(k.ClaimedByUsername) && !string.IsNullOrWhiteSpace(prof.Username))
                    {
                        k.ClaimedByUsername = prof.Username;
                        k.ClaimedByGlobalName = prof.GlobalName;
                        k.ClaimedByAvatarUrl = prof.AvatarUrl;
                        _keyService.UpdateKey(k);
                    }

                    ticketsByUser.TryGetValue(effectiveUserId, out var uTickets);
                    vouchesByUser.TryGetValue(effectiveUserId, out var uVouches);

                    var fallbackAvatar = $"https://cdn.discordapp.com/embed/avatars/{(effectiveUserId >> 22) % 6}.png";
                    var accountCreated = DateTimeOffset.FromUnixTimeMilliseconds((long)((effectiveUserId >> 22) + 1420070400000UL));
                    discordUserObj = new
                    {
                        id = effectiveUserId.ToString(CultureInfo.InvariantCulture),
                        username = prof?.Username is { Length: > 0 } u ? u : k.ClaimedByUsername,
                        globalName = prof?.GlobalName is { Length: > 0 } g ? g : k.ClaimedByGlobalName,
                        avatarUrl = prof?.AvatarUrl is { Length: > 0 } a ? a : (!string.IsNullOrWhiteSpace(k.ClaimedByAvatarUrl) ? k.ClaimedByAvatarUrl : fallbackAvatar),
                        accountCreatedUtc = accountCreated.UtcDateTime.ToString("O"),
                        inGuild = prof?.InGuild ?? false,
                        guildName = prof?.GuildName ?? "",
                        nickname = prof?.Nickname ?? "",
                        joinedAtUtc = prof?.JoinedAtUtc?.UtcDateTime.ToString("O"),
                        hasCustomerRole = prof?.HasCustomerRole ?? false,
                        roles = prof?.Roles ?? new List<RoleSummary>(),
                        ticketCount = uTickets?.Count ?? 0,
                        openTicketCount = uTickets?.Count(t => t.IsOpen) ?? 0,
                        vouchCount = uVouches?.Count ?? 0,
                        avgStars = (uVouches != null && uVouches.Count > 0) ? Math.Round(uVouches.Average(v => v.Stars), 1) : 0.0,
                        discordStatus
                    };
                }

                keyItems.Add(new
                {
                    code = k.Code,
                    product = k.Product,
                    duration = k.Duration,
                    hwid = k.HWID ?? "",
                    banned = k.Banned,
                    bannedAtUtc = k.BannedAtUtc?.ToString("O"),
                    ownerId = k.OwnerId.ToString(CultureInfo.InvariantCulture),
                    claimedByDiscordId = k.ClaimedByDiscordId.ToString(CultureInfo.InvariantCulture),
                    createdAt = k.CreatedAt.ToString("O"),
                    activatedAtUtc = k.ActivatedAtUtc?.ToString("O"),
                    expiresAtUtc = expiresAt?.ToString("O"),
                    lastVerifiedAtUtc = k.LastVerifiedAtUtc?.ToString("O"),
                    lastIp = k.LastIp ?? "",
                    lastIpGeo = cachedGeo,
                    ipHistory = k.IpHistory ?? "",
                    ipBanned,
                    loaderOnline,
                    isOnline = loaderOnline || isDiscordOnline,
                    createdByDiscordId = k.CreatedByDiscordId.ToString(CultureInfo.InvariantCulture),
                    createdByName = k.CreatedByName,
                    notes = k.Notes,
                    status,
                    remainingText,
                    remainingSeconds,
                    discordUser = discordUserObj
                });
            }

            var guildSummaries = _client.Guilds.Select(g => new
            {
                id = g.Id.ToString(CultureInfo.InvariantCulture),
                name = g.Name,
                memberCount = g.MemberCount
            }).ToList();

            var textChannels = _client.Guilds
                .SelectMany(g => g.TextChannels.Select(c => new
                {
                    id = c.Id.ToString(CultureInfo.InvariantCulture),
                    name = $"#{c.Name} ({g.Name})",
                    position = c.Position
                }))
                .OrderBy(c => c.position)
                .Select(c => new { c.id, c.name })
                .ToList();

            var payload = new
            {
                ok = true,
                me = new
                {
                    discordId = session.DiscordId.ToString(CultureInfo.InvariantCulture),
                    username = session.Username,
                    globalName = session.GlobalName,
                    avatarUrl = session.AvatarUrl,
                    authMode = session.AuthMode
                },
                bot = new
                {
                    ready = _client.ConnectionState == ConnectionState.Connected,
                    latencyMs = _client.Latency,
                    botTag = _client.CurrentUser?.Username ?? "Senza Bot",
                    botId = (_client.CurrentUser?.Id ?? 0).ToString(CultureInfo.InvariantCulture),
                    guilds = guildSummaries,
                    channels = textChannels,
                    presenceEnabled,
                    publicBaseUrl = GetPublicBaseUrl(ctx)
                },
                stats = new
                {
                    total = keys.Count,
                    active = activeCount,
                    pending = pendingCount,
                    unclaimed = unclaimedCount,
                    expired = expiredCount,
                    banned = bannedCount,
                    hwidBound = hwidCount,
                    onlineNow = onlineCount
                },
                bannedIpCount = bannedIps.Count,
                recentEventsCount = _db.GetRecentVerifyEvents(400).Count,
                keys = keyItems
            };

            return JsonSerializer.Serialize(payload, CamelCaseJsonOptions);
        }

        private string GetLiveDiscordStatus(ulong userId, bool presenceEnabled)
        {
            if (!presenceEnabled) return "disabled";
            foreach (var guild in _client.Guilds)
            {
                var member = guild.GetUser(userId);
                if (member != null) return member.Status.ToString();
            }
            var user = _client.GetUser(userId);
            return user != null ? user.Status.ToString() : "Offline";
        }

        private async Task<CachedDiscordProfile?> ResolveDiscordUserAsync(ulong userId, ulong? customerRoleIdOverride = null)
        {
            if (userId == 0) return null;

            if (_userCache.TryGetValue(userId, out var cached) &&
                DateTime.UtcNow - cached.FetchedUtc < UserCacheLifetime)
            {
                return cached;
            }

            var customerRoleId = customerRoleIdOverride ?? GetConfiguredCustomerRoleId();

            try
            {
                IUser? user = _client.GetUser(userId);
                if (user == null)
                {
                    user = await _client.Rest.GetUserAsync(userId);
                }

                if (user == null) return null;

                var username = user.Username ?? userId.ToString(CultureInfo.InvariantCulture);
                var globalName = !string.IsNullOrWhiteSpace(user.GlobalName) ? user.GlobalName : username;
                var avatarUrl = user.GetAvatarUrl(ImageFormat.Png, 128)
                    ?? user.GetDefaultAvatarUrl()
                    ?? $"https://cdn.discordapp.com/embed/avatars/{(userId >> 22) % 6}.png";

                bool inGuild = false;
                string guildName = "";
                string nickname = "";
                DateTimeOffset? joinedAt = null;
                bool hasCustomerRole = false;
                var roles = new List<RoleSummary>();

                foreach (var guild in _client.Guilds)
                {
                    IGuildUser? member = guild.GetUser(userId);
                    if (member == null)
                    {
                        try { member = await _client.Rest.GetGuildUserAsync(guild.Id, userId); } catch { }
                    }

                    if (member != null)
                    {
                        inGuild = true;
                        guildName = guild.Name;
                        nickname = member.Nickname ?? "";
                        joinedAt = member.JoinedAt;

                        foreach (var roleId in member.RoleIds)
                        {
                            var role = guild.GetRole(roleId);
                            if (role == null || role.IsEveryone) continue;
                            if (role.Id == customerRoleId ||
                                string.Equals(role.Name, "Customer", StringComparison.OrdinalIgnoreCase))
                            {
                                hasCustomerRole = true;
                            }
                            roles.Add(new RoleSummary(
                                role.Id.ToString(CultureInfo.InvariantCulture),
                                role.Name,
                                role.Color.RawValue != 0 ? $"#{role.Color.RawValue:X6}" : "#9ca3af"));
                        }
                        break;
                    }
                }

                var profile = new CachedDiscordProfile(
                    userId,
                    username,
                    globalName,
                    avatarUrl,
                    user.CreatedAt,
                    inGuild,
                    guildName,
                    nickname,
                    joinedAt,
                    hasCustomerRole,
                    roles,
                    DateTime.UtcNow);

                _userCache[userId] = profile;
                return profile;
            }
            catch
            {
                return null;
            }
        }

        private async Task<bool> TrySetCustomerRoleAsync(ulong userId, bool grant, Dictionary<string, string>? settings = null)
        {
            var customerRoleId = GetConfiguredCustomerRoleId(settings);
            bool anySuccess = false;
            foreach (var guild in _client.Guilds)
            {
                try
                {
                    var role = guild.GetRole(customerRoleId)
                        ?? guild.Roles.FirstOrDefault(r => string.Equals(r.Name, "Customer", StringComparison.OrdinalIgnoreCase));
                    if (role == null) continue;

                    IGuildUser? member = guild.GetUser(userId) ?? await ((IGuild)guild).GetUserAsync(userId);
                    if (member == null) continue;

                    if (grant && !member.RoleIds.Contains(role.Id))
                    {
                        await member.AddRoleAsync(role);
                        anySuccess = true;
                    }
                    else if (!grant && member.RoleIds.Contains(role.Id))
                    {
                        await member.RemoveRoleAsync(role);
                        anySuccess = true;
                    }
                    else
                    {
                        anySuccess = true;
                    }
                }
                catch { }
            }
            return anySuccess;
        }

        private async Task<bool> TrySendKeyDmAsync(ulong userId, Key key, string customMessage)
        {
            try
            {
                IUser? user = _client.GetUser(userId);
                if (user == null) user = await _client.Rest.GetUserAsync(userId);
                if (user == null) return false;

                var dm = await user.CreateDMChannelAsync();
                var embed = new EmbedBuilder()
                    .WithTitle("🔑 Tu licencia · Senza")
                    .AddField("Key", $"```\n{key.Code}\n```", false)
                    .AddField("Producto", key.Product, true)
                    .AddField("Plan", key.Duration, true)
                    .WithColor(new Color(0x89, 0x2B, 0xE2))
                    .WithCurrentTimestamp();

                if (!string.IsNullOrWhiteSpace(customMessage))
                    embed.WithDescription(customMessage);

                await dm.SendMessageAsync(embed: embed.Build());
                return true;
            }
            catch
            {
                return false;
            }
        }

        private async Task DispatchConnectorNoticeAsync(Dictionary<string, string> settings, string title, string description, uint colorHex)
        {
            var chRaw = settings.GetValueOrDefault("log_channel_id", "");
            if (ulong.TryParse(chRaw, out var chId) && chId != 0 && _client.GetChannel(chId) is IMessageChannel ch)
            {
                try
                {
                    var embed = new EmbedBuilder()
                        .WithTitle(title)
                        .WithDescription(description)
                        .WithColor(new Color(colorHex))
                        .WithCurrentTimestamp()
                        .Build();
                    await ch.SendMessageAsync(embed: embed);
                }
                catch { }
            }

            var wh = settings.GetValueOrDefault("webhook_url", "");
            if (!string.IsNullOrWhiteSpace(wh))
            {
                await SendWebhookNotificationAsync(wh, title, description, (int)colorHex);
            }
        }

        private static async Task<bool> SendWebhookNotificationAsync(string webhookUrl, string title, string description, int color)
        {
            if (string.IsNullOrWhiteSpace(webhookUrl)) return false;
            try
            {
                var payload = JsonSerializer.Serialize(new
                {
                    embeds = new[]
                    {
                        new
                        {
                            title,
                            description,
                            color,
                            timestamp = DateTime.UtcNow.ToString("O")
                        }
                    }
                });
                using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                using var res = await Http.PostAsync(webhookUrl, content);
                return res.IsSuccessStatusCode;
            }
            catch
            {
                return false;
            }
        }

        private PanelSession? GetSession(HttpListenerContext ctx)
        {
            var token = ctx.Request.Cookies["ntb_panel"]?.Value;
            if (string.IsNullOrEmpty(token) || !_sessions.TryGetValue(token, out var session)) return null;
            if (session.ExpiresUtc <= DateTime.UtcNow)
            {
                _sessions.TryRemove(token, out _);
                return null;
            }
            return session;
        }

        private static bool HasValidCsrf(HttpListenerContext ctx, PanelSession session)
        {
            var value = ctx.Request.Headers["X-CSRF-Token"];
            return !string.IsNullOrEmpty(value) && CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(value), Encoding.UTF8.GetBytes(session.CsrfToken));
        }

        private static bool IsHttps(HttpListenerContext ctx) =>
            ctx.Request.IsSecureConnection
            || string.Equals(ctx.Request.Headers["X-Forwarded-Proto"], "https", StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RAILWAY_PUBLIC_DOMAIN"));

        private static string GetPublicBaseUrl(HttpListenerContext ctx)
        {
            var configured = Environment.GetEnvironmentVariable("PANEL_PUBLIC_URL");
            if (!string.IsNullOrWhiteSpace(configured))
                return configured.Trim().TrimEnd('/');

            var proto = ctx.Request.Headers["X-Forwarded-Proto"];
            if (string.IsNullOrWhiteSpace(proto))
                proto = IsHttps(ctx) ? "https" : "http";

            var host = ctx.Request.Headers["X-Forwarded-Host"]
                ?? ctx.Request.Headers["Host"]
                ?? Environment.GetEnvironmentVariable("RAILWAY_PUBLIC_DOMAIN")
                ?? $"localhost:{ctx.Request.LocalEndPoint?.Port ?? 5055}";

            return $"{proto}://{host}".TrimEnd('/');
        }

        private static void SetCookie(HttpListenerContext ctx, string name, string value, int maxAgeSeconds, string sameSite)
        {
            var secure = IsHttps(ctx) ? "; Secure" : string.Empty;
            ctx.Response.Headers.Add("Set-Cookie", $"{name}={value}; Path=/; HttpOnly; SameSite={sameSite}; Max-Age={maxAgeSeconds}{secure}");
        }

        private static void ClearCookie(HttpListenerContext ctx, string name)
        {
            var secure = IsHttps(ctx) ? "; Secure" : string.Empty;
            ctx.Response.Headers.Add("Set-Cookie", $"{name}=; Path=/; HttpOnly; SameSite=Lax; Max-Age=0{secure}");
        }

        private static void Redirect(HttpListenerResponse response, string location)
        {
            response.StatusCode = 302;
            response.RedirectLocation = location;
            response.Close();
        }

        private void CleanupExpiredStates()
        {
            var now = DateTime.UtcNow;
            foreach (var kv in _oauthStates)
            {
                if (kv.Value < now) _oauthStates.TryRemove(kv.Key, out _);
            }
        }

        private static string RandomToken(int bytes)
        {
            var value = Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes));
            return value.TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        private static Dictionary<string, string> ParseForm(string body)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var part in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var pair = part.Split('=', 2);
                var key = WebUtility.UrlDecode(pair[0].Replace('+', ' '));
                var value = pair.Length > 1 ? WebUtility.UrlDecode(pair[1].Replace('+', ' ')) : string.Empty;
                result[key] = value;
            }
            return result;
        }

        private string LoginPage(HttpListenerContext ctx, string? error = null)
        {
            var callbackUrl = GetPublicBaseUrl(ctx) + "/panel/callback";
            return PanelHtmlBuilder.LoginPage(callbackUrl, IsDiscordOAuthConfigured(), _passwordHashes.Count > 0, error);
        }

        private static async Task WriteTextAsync(HttpListenerResponse response, int statusCode, string text, string contentType, bool noStore = false)
        {
            var data = Encoding.UTF8.GetBytes(text);
            response.StatusCode = statusCode;
            response.ContentType = contentType;
            response.ContentLength64 = data.Length;
            if (noStore) response.Headers["Cache-Control"] = "no-store";
            await response.OutputStream.WriteAsync(data, 0, data.Length);
            response.Close();
        }

        private static async Task WriteJsonAsync(HttpListenerResponse response, int statusCode, string json)
        {
            var data = Encoding.UTF8.GetBytes(json);
            response.StatusCode = statusCode;
            response.ContentType = "application/json; charset=utf-8";
            response.ContentLength64 = data.Length;
            response.Headers["Cache-Control"] = "no-store";
            await response.OutputStream.WriteAsync(data, 0, data.Length);
            response.Close();
        }
    }
}
