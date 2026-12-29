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
        private static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(24);
        private static readonly TimeSpan UserCacheLifetime = TimeSpan.FromMinutes(10);
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

        private readonly KeyService _keyService;
        private readonly DatabaseService _db;
        private readonly DiscordSocketClient _client;
        private readonly VerifyApiService? _verify;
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

        public LicenseApiService(KeyService keyService, DatabaseService db, DiscordSocketClient client, VerifyApiService? verify = null)
        {
            _keyService = keyService;
            _db = db;
            _client = client;
            _verify = verify;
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

        private static bool IsPlainVersion(string? s)
        {
            if (string.IsNullOrWhiteSpace(s) || s.Length > 24) return false;
            int dots = 0;
            foreach (char c in s)
            {
                if (c == '.') dots++;
                else if (c < '0' || c > '9') return false;
            }
            return dots == 2;
        }

        private static bool IsSha256(string? s)
        {
            return s != null && s.Length == 64 && s.All(c =>
                (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'));
        }

        private async Task HandleRequestAsync(HttpListenerContext ctx)
        {
            try
            {
                var path = ctx.Request.Url?.AbsolutePath.TrimEnd('/') ?? string.Empty;
                if (path.Length == 0) path = "/";

                if (path is "/verify" or "/verify/callback" or "/verify/fingerprint" or "/verify/log" or "/verify/banner" or "/verify/bg" or "/verify/avatar")
                {
                    if (_verify != null) { await _verify.HandleAsyncPublic(ctx); return; }
                }

                ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
                ctx.Response.Headers["X-Frame-Options"] = "DENY";
                ctx.Response.Headers["Referrer-Policy"] = "no-referrer";

                if (ctx.Request.HttpMethod == "GET" && path == "/health")
                {
                    await WriteJsonAsync(ctx.Response, 200, "{\"ok\":true}");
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

                        await WriteTextAsync(ctx.Response, 200, PanelPage(session), "text/html; charset=utf-8", noStore: true);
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
                    var payload = await BuildPanelPayloadAsync(session);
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

                if (ctx.Request.HttpMethod == "POST" && path == "/api/partner/generate")
                {
                    await HandlePartnerGenerateAsync(ctx);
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

                if (ctx.Request.HttpMethod == "POST" && path == "/api/panel/keys-freeze")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    if (!HasValidCsrf(ctx, session)) { await WriteJsonAsync(ctx.Response, 403, "{\"ok\":false}"); return; }
                    await HandlePanelKeysFreezeAsync(ctx, session);
                    return;
                }

                if (ctx.Request.HttpMethod == "GET" && path == "/api/panel/export")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    var payload = await BuildPanelPayloadAsync(session);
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

                if (ctx.Request.HttpMethod == "GET" && path == "/api/version")
                {
                    var cur = _db.GetCurrentAppExe();
                    /* Ignore broken/fake uploads (e.g. version "undefined" or a
                     * malformed hash) so they can never trigger a client update. */
                    if (cur == null || !IsPlainVersion(cur.Value.version) ||
                        !IsSha256(cur.Value.sha256) || cur.Value.bytes.Length < 1024 * 1024 ||
                        !cur.Value.fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    { await WriteJsonAsync(ctx.Response, 404, "{\"ok\":false,\"error\":\"No valid exe uploaded\"}"); return; }
                    await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new
                    {
                        version = cur.Value.version,
                        url = "/api/exe",
                        sha256 = cur.Value.sha256,
                        size = cur.Value.bytes.Length
                    }));
                    return;
                }

                if (ctx.Request.HttpMethod == "GET" && path == "/api/exe")
                {
                    var cur = _db.GetCurrentAppExe();
                    if (cur == null) { await WriteJsonAsync(ctx.Response, 404, "{\"ok\":false,\"error\":\"No exe uploaded\"}"); return; }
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
                    var exes = _db.ListAppExes().Select(x => new
                    {
                        version = x.Version,
                        fileName = x.FileName,
                        sha256 = x.Sha256,
                        size = x.Size,
                        uploadedAtUtc = x.UploadedAtUtc
                    });
                    await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(exes));
                    return;
                }

                if (ctx.Request.HttpMethod == "POST" && path == "/api/panel/exes/upload")
                {
                    try
                    {
                        var session = GetSession(ctx);
                        if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false,\"error\":\"Unauthorized\"}"); return; }
                        if (!HasValidCsrf(ctx, session)) { await WriteJsonAsync(ctx.Response, 403, "{\"ok\":false,\"error\":\"Invalid CSRF token\"}"); return; }
                        
                        var version = (ctx.Request.Headers["X-Exe-Version"] ?? "").Trim();
                        var fname = (ctx.Request.Headers["X-Exe-Name"] ?? "").Trim();
                        
                        Console.WriteLine($"[EXE UPLOAD] Version: {version}, Filename: {fname}, ContentLength: {ctx.Request.ContentLength64}");
                        
                        if (!IsPlainVersion(version))
                        { 
                            Console.WriteLine($"[EXE UPLOAD ERROR] Invalid version: {version}");
                            await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"error\":\"Invalid version\"}"); 
                            return; 
                        }
                        
                        using var ms = new MemoryStream();
                        Console.WriteLine("[EXE UPLOAD] Reading stream...");
                        await ctx.Request.InputStream.CopyToAsync(ms);
                        var bytes = ms.ToArray();
                        Console.WriteLine($"[EXE UPLOAD] Read {bytes.Length} bytes");
                        
                        // Allow up to 500MB (Railway has request size limits, but let's try)
                        if (bytes.Length < 1024 || bytes.Length > 524288000)
                        { 
                            Console.WriteLine($"[EXE UPLOAD ERROR] Invalid size: {bytes.Length}");
                            await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"error\":\"Invalid exe size (must be 1KB-500MB)\"}"); 
                            return; 
                        }
                        
                        if (string.IsNullOrWhiteSpace(fname)) fname = "senza.exe";
                        
                        Console.WriteLine($"[EXE UPLOAD] Saving to database...");
                        _db.SetAppExe(version, fname, bytes);
                        Console.WriteLine($"[EXE UPLOAD SUCCESS] Version {version}, {bytes.Length} bytes");
                        
                        await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new { ok = true, version, size = bytes.Length }));
                        return;
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"[EXE UPLOAD EXCEPTION] {ex.GetType().Name}: {ex.Message}");
                        Console.Error.WriteLine($"[EXE UPLOAD STACK] {ex.StackTrace}");
                        try 
                        { 
                            await WriteJsonAsync(ctx.Response, 500, JsonSerializer.Serialize(new { ok = false, error = $"Upload failed: {ex.Message}" })); 
                        } 
                        catch (Exception innerEx) 
                        { 
                            Console.Error.WriteLine($"[EXE UPLOAD] Failed to write error response: {innerEx.Message}"); 
                        }
                        return;
                    }
                }

                if (ctx.Request.HttpMethod == "POST" && path == "/api/panel/exes/delete")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    if (!HasValidCsrf(ctx, session)) { await WriteJsonAsync(ctx.Response, 403, "{\"ok\":false}"); return; }
                    using var sr = new StreamReader(ctx.Request.InputStream);
                    var bodyJson = await sr.ReadToEndAsync();
                    var doc = JsonDocument.Parse(bodyJson);
                    var version = doc.RootElement.GetProperty("version").GetString() ?? "";
                    var ok = _db.DeleteAppExe(version);
                    await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new { ok }));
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
                await WriteTextAsync(ctx.Response, 403, ForbiddenPage(username, discordId), "text/html; charset=utf-8", noStore: true);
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
            if (string.IsNullOrWhiteSpace(channelRaw))
            {
                channelRaw = Environment.GetEnvironmentVariable("PANEL_LOG_CHANNEL_ID")?.Trim() ?? "";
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

            await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new { ok = true, keys = createdCodes }));
        }

        private static string? GetPartnerApiKey()
        {
            var raw = Environment.GetEnvironmentVariable("RESELLER_API_KEY");
            return string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
        }

        private static bool IsValidPartnerApiKey(string? provided)
        {
            var expected = GetPartnerApiKey();
            if (string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(provided)) return false;
            var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
            var providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(provided));
            return CryptographicOperations.FixedTimeEquals(expectedHash, providedHash);
        }

        private static string? NormalizePartnerProduct(string raw)
        {
            return raw.Trim().ToLowerInvariant() switch
            {
                "emu" => "Emu",
                "rob run" or "robrun" => "Rob Run",
                "spoofer" or "temp spoofer" => "Spoofer",
                _ => null
            };
        }

        private static string? NormalizePartnerDuration(string raw)
        {
            return raw.Trim().ToLowerInvariant() switch
            {
                "day" or "1day" or "1 day" => "Day",
                "3days" or "3day" or "3 days" or "3 day" => "3Days",
                "week" or "1week" or "1 week" => "Week",
                "month" or "1month" or "1 month" => "Month",
                "lft" or "lifetime" => "LFT",
                _ => null
            };
        }

        private async Task HandlePartnerGenerateAsync(HttpListenerContext ctx)
        {
            if (string.IsNullOrEmpty(GetPartnerApiKey()))
            {
                await WriteJsonAsync(ctx.Response, 503, "{\"ok\":false,\"error\":\"Integración de resellers no configurada (falta RESELLER_API_KEY).\"}");
                return;
            }

            var provided = ctx.Request.Headers["X-Reseller-Key"]?.Trim();
            if (!IsValidPartnerApiKey(provided))
            {
                await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false,\"error\":\"No autorizado.\"}");
                return;
            }

            if (_keyService.AreKeysFrozen())
            {
                await WriteJsonAsync(ctx.Response, 503, "{\"ok\":false,\"error\":\"Las keys están congeladas temporalmente. Intenta de nuevo más tarde.\"}");
                return;
            }

            var contentType = ctx.Request.ContentType ?? string.Empty;
            if (!contentType.StartsWith("application/json", StringComparison.OrdinalIgnoreCase))
            {
                await WriteJsonAsync(ctx.Response, 415, "{\"ok\":false,\"error\":\"Content-Type debe ser application/json.\"}");
                return;
            }

            string body;
            using (var sr = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding ?? Encoding.UTF8))
            {
                body = await sr.ReadToEndAsync();
            }
            if (body.Length > 8192)
            {
                await WriteJsonAsync(ctx.Response, 413, "{\"ok\":false,\"error\":\"Solicitud demasiado grande.\"}");
                return;
            }

            string productRaw = "", durationRaw = "", notes = "", resellerName = "";
            int quantity = 1;
            try
            {
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"error\":\"JSON inválido.\"}");
                    return;
                }
                productRaw = root.TryGetProperty("product", out var pEl) && pEl.ValueKind == JsonValueKind.String ? (pEl.GetString() ?? "") : "";
                durationRaw = root.TryGetProperty("duration", out var dEl) && dEl.ValueKind == JsonValueKind.String ? (dEl.GetString() ?? "") : "";
                notes = root.TryGetProperty("notes", out var nEl) && nEl.ValueKind == JsonValueKind.String ? (nEl.GetString() ?? "") : "";
                if (root.TryGetProperty("resellerName", out var rEl) && rEl.ValueKind == JsonValueKind.String)
                    resellerName = rEl.GetString() ?? "";
                else if (root.TryGetProperty("reseller", out var r2El) && r2El.ValueKind == JsonValueKind.String)
                    resellerName = r2El.GetString() ?? "";

                if (root.TryGetProperty("quantity", out var qEl))
                {
                    if (qEl.ValueKind == JsonValueKind.Number && qEl.TryGetInt32(out var qv)) quantity = qv;
                    else if (qEl.ValueKind == JsonValueKind.String && int.TryParse(qEl.GetString(), out var qs)) quantity = qs;
                    else quantity = 0;
                }
            }
            catch (JsonException)
            {
                await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"error\":\"JSON inválido.\"}");
                return;
            }

            var product = NormalizePartnerProduct(productRaw);
            var duration = NormalizePartnerDuration(durationRaw);
            if (product == null || duration == null)
            {
                await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"error\":\"Producto o plan inválido.\"}");
                return;
            }

            var allowedDurations = product == "Emu"
                ? new[] { "Day", "3Days", "Week", "Month", "LFT" }
                : new[] { "Day", "Week", "Month", "LFT" };
            if (!allowedDurations.Contains(duration))
            {
                await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"error\":\"Plan no disponible para ese producto.\"}");
                return;
            }
            if (quantity < 1 || quantity > 25)
            {
                await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"error\":\"La cantidad debe ser entre 1 y 25.\"}");
                return;
            }

            notes = notes.Trim();
            if (notes.Length > 300) notes = notes.Substring(0, 300);
            resellerName = resellerName.Trim();
            if (resellerName.Length == 0) resellerName = "Reseller";
            if (resellerName.Length > 80) resellerName = resellerName.Substring(0, 80);

            var createdCodes = new List<string>(quantity);
            for (int i = 0; i < quantity; i++)
            {
                string? created = null;
                for (int attempt = 0; attempt < 5 && created == null; attempt++)
                {
                    var candidate = _keyService.GenerateUniqueCode(product, duration);
                    try
                    {
                        _keyService.GenerateKeyWithCode(
                            candidate,
                            product,
                            duration,
                            createdByDiscordId: 0,
                            createdByName: resellerName,
                            notes: notes,
                            resellerKey: true);
                        created = candidate;
                    }
                    catch (Exception) when (attempt < 4)
                    {
                        // Colisión de código con otra generación concurrente: se reintenta.
                    }
                }
                if (created == null)
                {
                    await WriteJsonAsync(ctx.Response, 500, JsonSerializer.Serialize(new
                    {
                        ok = false,
                        error = "No se pudo guardar la key en la base del bot.",
                        keys = createdCodes
                    }));
                    return;
                }
                createdCodes.Add(created);
            }

            await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new
            {
                ok = true,
                keys = createdCodes
            }));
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
                        await TryRemoveCustomerRoleAsync(claimedId);
                    msg = ok ? "Key baneada." : "Key no encontrada.";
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
                        msg = ok ? "Usuario vinculado." : "Key no encontrada.";
                    }
                    else
                    {
                        msg = "Discord ID inválido.";
                    }
                    break;
                }
                case "update_notes":
                {
                    var notes = root.TryGetProperty("notes", out var nEl) ? (nEl.GetString() ?? "").Trim() : "";
                    ok = _keyService.UpdateNotes(key, notes);
                    msg = ok ? "Notas guardadas." : "Key no encontrada.";
                    break;
                }
                case "reseller_on":
                    ok = _keyService.SetResellerKey(key, true);
                    msg = ok ? "Key marcada como reseller: valida sin rol Customer." : "Key no encontrada.";
                    break;
                case "reseller_off":
                    ok = _keyService.SetResellerKey(key, false);
                    msg = ok ? "Bypass quitado: vuelve a exigir rol Customer." : "Key no encontrada.";
                    break;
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
                    break;
                }
                default:
                    msg = "Acción desconocida.";
                    break;
            }

            await WriteJsonAsync(ctx.Response, ok ? 200 : 400, JsonSerializer.Serialize(new { ok, message = msg }));
        }

        private async Task HandlePanelKeysFreezeAsync(HttpListenerContext ctx, PanelSession session)
        {
            if (!ctx.Request.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) ?? true)
            {
                await WriteJsonAsync(ctx.Response, 415, "{\"ok\":false}");
                return;
            }

            using var sr = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
            var body = await sr.ReadToEndAsync();
            if (body.Length > 2048) { await WriteJsonAsync(ctx.Response, 413, "{\"ok\":false}"); return; }

            bool frozen;
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (!doc.RootElement.TryGetProperty("frozen", out var fEl) ||
                    (fEl.ValueKind != JsonValueKind.True && fEl.ValueKind != JsonValueKind.False))
                {
                    await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"error\":\"Missing frozen boolean\"}");
                    return;
                }
                frozen = fEl.GetBoolean();
            }
            catch (JsonException)
            {
                await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"error\":\"Invalid JSON\"}");
                return;
            }

            _keyService.SetKeysFrozen(frozen);
            Console.WriteLine($"[PANEL] keys_frozen={frozen} by {(string.IsNullOrWhiteSpace(session.Username) ? "admin" : session.Username)}");
            await WriteJsonAsync(ctx.Response, 200, JsonSerializer.Serialize(new
            {
                ok = true,
                frozen,
                frozenAtUtc = _keyService.GetKeysFrozenAtUtc(),
                message = frozen
                    ? "Todas las keys detenidas. Nadie puede entrar al loader."
                    : "Keys reactivadas. El acceso al loader vuelve a estar permitido."
            }));
        }

        private async Task HandleVerifyAsync(HttpListenerContext ctx)
        {
            using var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
            var body = await reader.ReadToEndAsync();
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            string key = root.TryGetProperty("key", out var kp) ? (kp.GetString() ?? "") : "";
            string hwid = root.TryGetProperty("hwid", out var hp) ? (hp.GetString() ?? "") : "";
            string? product = root.TryGetProperty("product", out var pp) ? pp.GetString() : null;
            string? clientIp = GetClientIp(ctx);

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
                await WriteJsonAsync(ctx.Response, 403, JsonSerializer.Serialize(new { ok = false, error = err }));
            }
        }

        private async Task HandleHeartbeatAsync(HttpListenerContext ctx)
        {
            using var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
            var body = await reader.ReadToEndAsync();
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            string key = root.TryGetProperty("key", out var kp) ? (kp.GetString() ?? "") : "";
            string hwid = root.TryGetProperty("hwid", out var hp) ? (hp.GetString() ?? "") : "";
            string? clientIp = GetClientIp(ctx);

            if (_keyService.RecordHeartbeat(key, hwid, clientIp, out var err))
            {
                await WriteJsonAsync(ctx.Response, 200, "{\"ok\":true}");
            }
            else
            {
                await WriteJsonAsync(ctx.Response, 403, JsonSerializer.Serialize(new { ok = false, error = err }));
            }
        }

        private static string? GetClientIp(HttpListenerContext ctx)
        {
            string? PickValid(string? raw)
            {
                if (string.IsNullOrWhiteSpace(raw)) return null;
                var candidate = raw.Split(',')[0].Trim();
                if (candidate.StartsWith("[") && candidate.Contains(']'))
                {
                    var end = candidate.IndexOf(']');
                    candidate = candidate.Substring(1, end - 1);
                }
                else if (candidate.Count(c => c == ':') == 1)
                {
                    candidate = candidate.Split(':')[0];
                }
                return IPAddress.TryParse(candidate, out var parsed) ? parsed.ToString() : null;
            }

            return PickValid(ctx.Request.Headers["CF-Connecting-IP"])
                ?? PickValid(ctx.Request.Headers["X-Forwarded-For"])
                ?? PickValid(ctx.Request.Headers["X-Real-IP"])
                ?? ctx.Request.RemoteEndPoint?.Address.ToString();
        }

        private async Task<string> BuildPanelPayloadAsync(PanelSession session)
        {
            var keys = _keyService.GetAllKeys();
            var allTickets = _db.GetAllTickets();
            var allVouches = _db.GetAllVouches();
            var keysFrozen = _keyService.AreKeysFrozen();
            var keysFrozenAtUtc = _keyService.GetKeysFrozenAtUtc();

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
                profiles[uid] = await ResolveDiscordUserAsync(uid);
            }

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
                    resellerKey = k.ResellerKey,
                    bannedAtUtc = k.BannedAtUtc?.ToString("O"),
                    ownerId = k.OwnerId.ToString(CultureInfo.InvariantCulture),
                    claimedByDiscordId = k.ClaimedByDiscordId.ToString(CultureInfo.InvariantCulture),
                    createdAt = k.CreatedAt.ToString("O"),
                    activatedAtUtc = k.ActivatedAtUtc?.ToString("O"),
                    expiresAtUtc = expiresAt?.ToString("O"),
                    lastVerifiedAtUtc = k.LastVerifiedAtUtc?.ToString("O"),
                    lastIp = k.LastIp ?? "",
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
                freeze = new
                {
                    frozen = keysFrozen,
                    frozenAtUtc = keysFrozenAtUtc,
                    message = keysFrozen ? KeyService.KeysFrozenError : ""
                },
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
                    botTag = _client.CurrentUser?.Username ?? "Senza Bot",
                    botId = (_client.CurrentUser?.Id ?? 0).ToString(CultureInfo.InvariantCulture),
                    guilds = guildSummaries,
                    channels = textChannels,
                    presenceEnabled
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
                keys = keyItems
            };

            return JsonSerializer.Serialize(payload);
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

        private async Task<CachedDiscordProfile?> ResolveDiscordUserAsync(ulong userId)
        {
            if (userId == 0) return null;

            if (_userCache.TryGetValue(userId, out var cached) &&
                DateTime.UtcNow - cached.FetchedUtc < UserCacheLifetime)
            {
                return cached;
            }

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
                            if (role.Id == 1571134904618717244UL ||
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

        private async Task TryRemoveCustomerRoleAsync(ulong userId)
        {
            foreach (var guild in _client.Guilds)
            {
                try
                {
                    var role = guild.GetRole(1571134904618717244UL)
                        ?? guild.Roles.FirstOrDefault(r => string.Equals(r.Name, "Customer", StringComparison.OrdinalIgnoreCase));
                    if (role == null) continue;

                    IGuildUser? member = guild.GetUser(userId) ?? await ((IGuild)guild).GetUserAsync(userId);
                    if (member != null && member.RoleIds.Contains(role.Id))
                    {
                        await member.RemoveRoleAsync(role);
                    }
                }
                catch { }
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
            var errorHtml = string.IsNullOrWhiteSpace(error)
                ? ""
                : $"<div class='alert error'>{WebUtility.HtmlEncode(error)}</div>";

            var callbackUrl = GetPublicBaseUrl(ctx) + "/panel/callback";
            var oauthReady = IsDiscordOAuthConfigured();
            var oauthSection = oauthReady
                ? "<a class='discord-btn' href='/panel/login/discord'>" +
                  "<svg width='20' height='20' viewBox='0 0 24 24' fill='currentColor'><path d='M20.317 4.37a19.791 19.791 0 0 0-4.885-1.515.074.074 0 0 0-.079.037c-.21.375-.444.864-.608 1.25a18.27 18.27 0 0 0-5.487 0 12.64 12.64 0 0 0-.617-1.25.077.077 0 0 0-.079-.037A19.736 19.736 0 0 0 3.677 4.37a.07.07 0 0 0-.032.027C.533 9.046-.32 13.58.099 18.057a.082.082 0 0 0 .031.057 19.9 19.9 0 0 0 5.993 3.03.078.078 0 0 0 .084-.028c.462-.63.874-1.295 1.226-1.994.021-.041.001-.09-.041-.106a13.107 13.107 0 0 1-1.872-.892.077.077 0 0 1-.008-.128 10.2 10.2 0 0 0 .372-.292.074.074 0 0 1 .077-.01c3.928 1.793 8.18 1.793 12.062 0a.074.074 0 0 1 .078.01c.12.098.246.198.373.292a.077.077 0 0 1-.006.127 12.299 12.299 0 0 1-1.873.892.077.077 0 0 0-.041.107c.36.698.772 1.362 1.225 1.993a.076.076 0 0 0 .084.028 19.839 19.839 0 0 0 6.002-3.03.077.077 0 0 0 .032-.054c.5-5.177-.838-9.674-3.549-13.66a.061.061 0 0 0-.031-.028z'/></svg>" +
                  "Entrar con Discord</a>"
                : $"<div class='alert warn'>Falta configurar <code>DISCORD_CLIENT_SECRET</code> en Railway.<br><small>Redirect URI para Discord Developer Portal:<br><code>{WebUtility.HtmlEncode(callbackUrl)}</code></small></div>";

            var passwordForm = _passwordHashes.Count > 0
                ? "<details class='fallback'><summary>Acceso alternativo con contraseña</summary>" +
                  "<form method='post' action='/panel/login'>" +
                  "<label for='username'>Usuario</label><input id='username' name='username' autocomplete='username' required>" +
                  "<label for='password'>Contraseña</label><input id='password' name='password' type='password' autocomplete='current-password' required>" +
                  "<button type='submit'>Entrar</button></form></details>"
                : "";

            return "<!doctype html><html lang='es'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'>" +
                "<title>Senza Key Panel · Acceso Privado</title>" +
                "<style>*{box-sizing:border-box}body{background:radial-gradient(circle at top,#1b1332,#09090f 60%);color:#e5e7eb;font-family:'Segoe UI',system-ui,sans-serif;display:grid;place-items:center;min-height:100vh;margin:0;padding:20px}" +
                ".card{width:min(420px,100%);background:#12121d;border:1px solid #2b2640;border-radius:18px;padding:30px;box-shadow:0 24px 60px rgba(0,0,0,.55)}" +
                ".badge{display:inline-block;padding:4px 10px;border-radius:999px;background:#24193f;color:#c4b5fd;font-size:12px;font-weight:600;margin-bottom:14px}" +
                "h1{color:#f5f3ff;font-size:24px;margin:0 0 8px}p{color:#9ca3af;font-size:14px;line-height:1.5;margin:0 0 20px}" +
                ".discord-btn{display:flex;align-items:center;justify-content:center;gap:10px;width:100%;padding:13px 16px;background:#5865F2;color:#fff;text-decoration:none;border-radius:10px;font-weight:600;font-size:15px;transition:.15s}" +
                ".discord-btn:hover{background:#4752c4}.alert{padding:12px 14px;border-radius:10px;font-size:13px;margin-bottom:16px;line-height:1.45}" +
                ".alert.error{background:#2d151b;border:1px solid #7f1d1d;color:#fecaca}.alert.warn{background:#292014;border:1px solid #854d0e;color:#fde68a}" +
                "code{background:#09090f;padding:2px 6px;border-radius:4px;word-break:break-all}.fallback{margin-top:18px;border-top:1px solid #242436;padding-top:14px;color:#9ca3af;font-size:13px}" +
                "label{display:block;margin:12px 0 6px;color:#d1d5db}input{width:100%;padding:10px;border:1px solid #312e47;border-radius:8px;background:#09090f;color:#fff}" +
                "button{width:100%;margin-top:14px;padding:10px;background:#7c3aed;color:#fff;border:0;border-radius:8px;font-weight:600;cursor:pointer}.foot{margin-top:18px;font-size:12px;color:#6b7280;text-align:center}</style>" +
                "</head><body><main class='card'><span class='badge'>Privado · Solo 2 cuentas autorizadas</span>" +
                "<h1>Senza Key Panel</h1><p>Inicia sesión con tu cuenta de Discord autorizada para gestionar todas las keys, usuarios y licencias online.</p>" +
                errorHtml + oauthSection + passwordForm +
                "<div class='foot'>Acceso restringido por Discord ID</div></main></body></html>";
        }

        private static string ForbiddenPage(string username, ulong discordId)
        {
            return "<!doctype html><html lang='es'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'>" +
                "<title>Acceso Denegado · Senza Key Panel</title>" +
                "<style>body{background:#09090f;color:#e5e7eb;font-family:'Segoe UI',system-ui,sans-serif;display:grid;place-items:center;min-height:100vh;margin:0;padding:20px}" +
                ".card{max-width:440px;background:#12121d;border:1px solid #7f1d1d;border-radius:16px;padding:28px;text-align:center}" +
                "h1{color:#fca5a5;margin:0 0 10px;font-size:22px}p{color:#9ca3af;line-height:1.5}code{background:#1c1c2a;padding:3px 7px;border-radius:5px;color:#f3f4f6}" +
                "a{display:inline-block;margin-top:16px;padding:10px 16px;background:#27273a;color:#fff;text-decoration:none;border-radius:8px}</style></head><body>" +
                $"<div class='card'><h1>Acceso denegado</h1><p>La cuenta <b>@{WebUtility.HtmlEncode(username)}</b> (<code>{discordId}</code>) no está en la lista privada de propietarios autorizados.</p>" +
                "<a href='/panel'>Volver</a></div></body></html>";
        }

        private string PanelPage(PanelSession session)
        {
            var csrf = WebUtility.HtmlEncode(session.CsrfToken);
            return """"
<!doctype html>
<html lang='es'>
<head>
<meta charset='utf-8'>
<meta name='viewport' content='width=device-width,initial-scale=1'>
<meta name='csrf-token' content='__CSRF__'>
<title>Senza Key Panel · Control Privado</title>
<style>
:root{--bg:#09090f;--card:#12121d;--card2:#181827;--border:#26263b;--text:#f3f4f6;--muted:#9ca3af;--accent:#7c3aed;--accent2:#a78bfa;--green:#22c55e;--amber:#f59e0b;--red:#ef4444;--blue:#3b82f6}
*{box-sizing:border-box}
body{margin:0;background:var(--bg);color:var(--text);font-family:'Segoe UI',system-ui,-apple-system,sans-serif}
.wrap{max-width:1440px;margin:0 auto;padding:20px}
header{display:flex;flex-wrap:wrap;gap:14px;justify-content:space-between;align-items:center;padding:16px 20px;background:var(--card);border:1px solid var(--border);border-radius:16px;margin-bottom:18px}
.brand{display:flex;align-items:center;gap:12px}
.logo{width:40px;height:40px;border-radius:12px;background:linear-gradient(135deg,#7c3aed,#4f46e5);display:grid;place-items:center;font-weight:800;font-size:18px;color:#fff}
.brand h1{margin:0;font-size:19px;color:#f5f3ff}
.brand small{color:var(--muted);font-size:12px;display:flex;align-items:center;gap:6px}
.dot{width:8px;height:8px;border-radius:50%;display:inline-block;background:var(--amber)}
.dot.on{background:var(--green)}
.top-right{display:flex;flex-wrap:wrap;align-items:center;gap:10px}
.me-pill{display:flex;align-items:center;gap:8px;background:var(--card2);border:1px solid var(--border);padding:6px 12px 6px 6px;border-radius:999px;font-size:13px}
.me-pill img{width:28px;height:28px;border-radius:50%;object-fit:cover}
button,.btn{background:var(--accent);color:#fff;border:0;padding:9px 13px;border-radius:9px;font-size:13px;font-weight:600;cursor:pointer;text-decoration:none;display:inline-flex;align-items:center;gap:6px;transition:.15s}
button:hover,.btn:hover{filter:brightness(1.1)}
.btn-ghost{background:var(--card2);border:1px solid var(--border);color:#e5e7eb}
.btn-danger{background:#dc2626}
.btn-warn{background:#b45309}
.btn-green{background:#15803d}
.btn-sm{padding:6px 9px;font-size:12px;border-radius:7px}
button:disabled{opacity:.4;cursor:not-allowed;filter:none}
.freeze-card{display:flex;flex-wrap:wrap;gap:14px;justify-content:space-between;align-items:center;background:var(--card);border:1px solid #166534;border-radius:16px;padding:16px 18px;margin-bottom:18px}
.freeze-card.frozen{border-color:#dc2626;background:#1d1014}
.freeze-title{display:flex;align-items:center;gap:10px;font-weight:700;font-size:15px;flex-wrap:wrap}
.freeze-pill{display:inline-flex;align-items:center;padding:4px 10px;border-radius:999px;font-size:11px;font-weight:800;letter-spacing:.03em}
.freeze-pill.live{background:#123322;color:#86efac}
.freeze-pill.stop{background:#3b1218;color:#fca5a5}
.freeze-hint{color:var(--muted);font-size:12px;margin-top:6px;max-width:760px}
.freeze-actions{display:flex;gap:10px;flex-wrap:wrap}
.stats{display:grid;grid-template-columns:repeat(auto-fit,minmax(150px,1fr));gap:12px;margin-bottom:18px}
.stat{background:var(--card);border:1px solid var(--border);border-radius:14px;padding:14px 16px;cursor:pointer;transition:.15s}
.stat:hover{border-color:var(--accent2)}
.stat.active-filter{border-color:var(--accent2);background:#1b1630}
.stat .label{font-size:12px;color:var(--muted)}
.stat .val{font-size:24px;font-weight:700;margin-top:4px}
.card{background:var(--card);border:1px solid var(--border);border-radius:16px;padding:18px;margin-bottom:18px}
.gen-grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(160px,1fr));gap:10px;align-items:end}
label.fld{display:block;font-size:12px;color:var(--muted);margin-bottom:5px}
input,select,textarea{width:100%;padding:9px 11px;background:#09090f;border:1px solid var(--border);border-radius:9px;color:#fff;font-size:13px}
.filters{display:flex;flex-wrap:wrap;gap:10px;margin-bottom:14px}
.filters input{flex:1 1 260px}
.filters select{flex:0 1 165px}
.table-wrap{overflow-x:auto;border:1px solid var(--border);border-radius:12px}
table{width:100%;border-collapse:collapse;min-width:1050px}
th,td{padding:11px 12px;border-bottom:1px solid #1f1f30;text-align:left;font-size:13px;vertical-align:middle}
th{background:var(--card2);color:#c4b5fd;font-weight:600;white-space:nowrap}
tr:hover td{background:#151524}
code{background:#1b1b2c;padding:3px 7px;border-radius:6px;font-family:Consolas,monospace;font-size:12px;color:#e9d5ff}
.badge{display:inline-flex;align-items:center;padding:3px 9px;border-radius:999px;font-size:11px;font-weight:700}
.st-active{background:#143321;color:#86efac}
.st-pending{background:#192842;color:#93c5fd}
.st-unclaimed{background:#2b2312;color:#fcd34d}
.st-expired{background:#2d1a10;color:#fdba74}
.st-banned{background:#341419;color:#fca5a5}
.user-cell{display:flex;align-items:center;gap:9px;min-width:190px}
.user-cell img{width:32px;height:32px;border-radius:50%;object-fit:cover;background:#1f1f30;flex-shrink:0}
.user-meta{line-height:1.25}
.user-meta b{display:block;font-size:13px}
.user-meta small{color:var(--muted);font-size:11px}
.actions{display:flex;flex-wrap:wrap;gap:5px}
.generated-box{margin-top:12px;padding:12px;background:#151127;border:1px solid #4c1d95;border-radius:10px;display:none}
.toast{position:fixed;right:20px;bottom:20px;background:#1f1b33;border:1px solid var(--accent2);color:#fff;padding:11px 16px;border-radius:10px;font-size:13px;z-index:99;display:none;box-shadow:0 12px 30px rgba(0,0,0,.5)}
.modal-bg{position:fixed;inset:0;background:rgba(0,0,0,.72);display:none;align-items:center;justify-content:center;padding:18px;z-index:50}
.modal{width:min(860px,100%);max-height:90vh;overflow-y:auto;background:var(--card);border:1px solid var(--border);border-radius:18px;padding:22px}
.modal-head{display:flex;justify-content:space-between;align-items:center;margin-bottom:16px}
.detail-grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(300px,1fr));gap:16px}
.subcard{background:#0d0d16;border:1px solid var(--border);border-radius:12px;padding:14px}
.subcard h3{margin:0 0 10px;font-size:14px;color:#c4b5fd}
.kv{display:grid;grid-template-columns:130px 1fr;gap:6px 10px;font-size:13px;margin-bottom:8px}
.kv span:first-child{color:var(--muted)}
.role-pill{display:inline-block;padding:2px 8px;border-radius:999px;font-size:11px;border:1px solid #32324d;margin:2px 4px 2px 0;background:#161626}
.row-form{display:flex;gap:8px;margin-top:8px;flex-wrap:wrap}
.row-form input{flex:1 1 120px}
</style>
</head>
<body>
<div class='wrap'>
  <header>
    <div class='brand'>
      <div class='logo'>S</div>
      <div>
        <h1>Senza Key Panel</h1>
        <small><span id='botDot' class='dot'></span> <span id='botStatus'>Conectando...</span></small>
      </div>
    </div>
    <div class='top-right'>
      <div class='me-pill'><img id='meAvatar' src='' alt=''><div><b id='meName'>Cargando...</b> <span id='meId' style='color:#9ca3af;font-size:11px'></span></div></div>
      <button class='btn-ghost' onclick='loadData()'>Actualizar</button>
      <a class='btn btn-ghost' href='/api/panel/export'>Exportar JSON</a>
      <a class='btn btn-ghost' href='/api/panel/backup-db'>Backup .DB</a>
      <button class='btn-ghost' onclick="document.getElementById('importDbFile').click()">Importar .DB</button>
      <input id='importDbFile' type='file' accept='.db,.sqlite,.sqlite3' style='display:none' onchange='importDb(this)'>
      <button class='btn-ghost' onclick='logout()'>Cerrar sesión</button>
    </div>
  </header>

  <section class='freeze-card' id='freezeCard'>
    <div>
      <div class='freeze-title'><span id='freezePill' class='freeze-pill live'>KEYS ACTIVAS</span><span id='freezeTitle'>Acceso de keys al loader</span></div>
      <div id='freezeHint' class='freeze-hint'>Cargando estado...</div>
    </div>
    <div class='freeze-actions'>
      <button class='btn-danger' id='stopAllKeysBtn' onclick='setKeysFrozen(true)'>Stop all keys</button>
      <button class='btn-green' id='continueAllKeysBtn' onclick='setKeysFrozen(false)'>Continuar las keys</button>
    </div>
  </section>

  <section class='stats' id='statsGrid'></section>

  <section class='card'>
    <div style='display:flex;justify-content:space-between;align-items:center;margin-bottom:12px'>
      <strong style='font-size:15px'>Exes · Auto-update</strong>
      <small style='color:var(--muted)'>Sube el senza.exe nuevo; los Customers se actualizan solos al abrirlo</small>
    </div>
    <div class='gen-grid'>
      <div><label class='fld'>Versión (ej: 1.0.3)</label><input id='exeVersion' placeholder='1.0.3'></div>
      <div><label class='fld'>Archivo .exe</label><input id='exeFile' type='file' accept='.exe'></div>
      <div><button style='width:100%' onclick='uploadExe()'>+ Subir exe</button></div>
    </div>
    <div id='exeMsg' style='margin-top:10px;font-size:13px;color:var(--muted)'></div>
    <div id='exeList' style='margin-top:12px'></div>
  </section>

  <section class='card'>
    <div style='display:flex;justify-content:space-between;align-items:center;margin-bottom:12px'>
      <strong style='font-size:15px'>Generar nuevas keys en la base de datos</strong>
      <small style='color:var(--muted)'>Se guardan al instante en SQLite</small>
    </div>
    <div class='gen-grid'>
      <div><label class='fld'>Producto</label><select id='genProduct'><option value='Rob Run'>Rob Run</option><option value='Spoofer'>Temp Spoofer</option><option value='Emu'>Emu</option></select></div>
      <div><label class='fld'>Plan / Duración</label><select id='genDuration'><option value='Day'>1 Day</option><option value='3Days'>3 Days</option><option value='Week'>1 Week</option><option value='Month'>1 Month</option><option value='LFT'>Lifetime (LFT)</option></select></div>
      <div><label class='fld'>Cantidad (1-25)</label><input id='genQty' type='number' min='1' max='25' value='1'></div>
      <div><label class='fld'>Discord ID cliente (opcional)</label><input id='genAssign' placeholder='Ej: 272526440824832000'></div>
      <div><label class='fld'>Enviar a canal Discord (opcional)</label><select id='genChannel'><option value=''>Solo base de datos</option></select></div>
      <div><label class='fld'>Nota (opcional)</label><input id='genNotes' placeholder='Ej: Ticket #42 / PayPal'></div>
      <div><button style='width:100%' onclick='generateKeys()'>+ Generar Key(s)</button></div>
    </div>
    <div class='generated-box' id='generatedBox'></div>
  </section>

  <section class='card'>
    <div class='filters'>
      <input id='searchInput' placeholder='Buscar por key, usuario Discord, ID, IP, HWID, nota o creador...' oninput='renderTable()'>
      <select id='statusFilter' onchange='renderTable()'>
        <option value=''>Todos los estados</option>
        <option value='active'>Activas</option>
        <option value='pending'>Sin activar en loader</option>
        <option value='unclaimed'>Sin reclamar</option>
        <option value='expired'>Caducadas</option>
        <option value='banned'>Baneadas</option>
      </select>
      <select id='productFilter' onchange='renderTable()'>
        <option value=''>Todos los productos</option>
        <option value='Rob Run'>Rob Run</option>
        <option value='Spoofer'>Temp Spoofer</option>
        <option value='Emu'>Emu</option>
      </select>
      <select id='planFilter' onchange='renderTable()'>
        <option value=''>Todos los planes</option>
        <option value='Day'>Day</option>
        <option value='Week'>Week</option>
        <option value='Month'>Month</option>
        <option value='LFT'>LFT</option>
      </select>
    </div>
    <div class='table-wrap'>
      <table>
        <thead>
          <tr>
            <th>Key</th>
            <th>Producto / Plan</th>
            <th>Estado / Restante</th>
            <th>Usuario Discord</th>
            <th>Conexión / IP</th>
            <th>HWID</th>
            <th>Fechas (UTC)</th>
            <th>Acciones</th>
          </tr>
        </thead>
        <tbody id='keysBody'></tbody>
      </table>
    </div>
  </section>
</div>

<div class='modal-bg' id='detailModal' onclick='if(event.target===this)closeModal()'>
  <div class='modal'>
    <div class='modal-head'>
      <h2 style='margin:0;font-size:18px' id='modalTitle'>Detalle de Key</h2>
      <button class='btn-ghost btn-sm' onclick='closeModal()'>Cerrar</button>
    </div>
    <div id='modalBody'></div>
  </div>
</div>

<div class='toast' id='toast'></div>

<script>
const csrf = document.querySelector('meta[name=csrf-token]').content;
let stateData = { keys: [], stats: {}, me: {}, bot: {}, freeze: { frozen: false } };
let quickStatus = '';
let onlineOnly = false;
let activeModalCode = null;

function esc(v){
  return String(v ?? '').replace(/[&<>\x22\x27]/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','\x22':'&quot;','\x27':'&#39;'}[c]));
}

function fmtDate(iso){
  if(!iso) return '—';
  const d = new Date(iso);
  if(isNaN(d)) return esc(iso);
  return d.toISOString().replace('T',' ').slice(0,16) + ' UTC';
}

function toast(msg){
  const t = document.getElementById('toast');
  t.textContent = msg;
  t.style.display = 'block';
  clearTimeout(toast._tm);
  toast._tm = setTimeout(()=> t.style.display='none', 3200);
}

function copyText(txt){
  navigator.clipboard.writeText(txt).then(()=>toast('Copiado: ' + txt));
}

async function apiPost(url, payload){
  const r = await fetch(url, {
    method: 'POST',
    headers: {'Content-Type':'application/json','X-CSRF-Token':csrf},
    body: JSON.stringify(payload)
  });
  if(r.status === 401){ location.href='/panel'; return null; }
  return await r.json();
}

async function loadExes(){
  const box = document.getElementById('exeList');
  if(!box) return;
  const r = await fetch('/api/panel/exes', { cache:'no-store' });
  if(r.status === 401){ location.href='/panel'; return; }
  const list = await r.json();
  if(!list.length){ box.innerHTML = "<small style='color:var(--muted)'>No hay exes subidos.</small>"; return; }
  box.innerHTML = list.map(x =>
    "<div style='display:flex;gap:10px;align-items:center;padding:8px 0;border-top:1px solid var(--line)'>" +
      "<b>" + x.version + "</b>" +
      "<span style='color:var(--muted);font-size:12px'>" + (x.fileName||'senza.exe') + " · " + Math.round(x.size/1024) + " KB</span>" +
      "<code style='font-size:10px;color:var(--muted)'>" + (x.sha256||'').slice(0,16) + "</code>" +
      "<button class='btn btn-ghost' onclick=\"deleteExe('" + x.version + "')\">Eliminar</button>" +
    "</div>").join('');
}

async function uploadExe(){
  const msg = document.getElementById('exeMsg');
  const ver = (document.getElementById('exeVersion').value||'').trim();
  const file = document.getElementById('exeFile').files[0];
  if(!ver || !file){ msg.textContent = 'Pon versión y selecciona el .exe.'; return; }
  msg.textContent = 'Subiendo ' + file.name + '...';
  const r = await fetch('/api/panel/exes/upload', {
    method:'POST',
    headers:{'Content-Type':'application/octet-stream','X-CSRF-Token':csrf,
             'X-Exe-Version':ver,'X-Exe-Name':file.name},
    body: await file.arrayBuffer()
  });
  const j = await r.json().catch(()=>({ok:false,error:'Bad response'}));
  msg.textContent = j.ok ? ('Subido ' + ver + ' · ' + Math.round(j.size/1024) + ' KB') : ('Error: ' + (j.error||'upload failed'));
  if(j.ok) await loadExes();
}

async function deleteExe(ver){
  await apiPost('/api/panel/exes/delete', { version: ver });
  await loadExes();
}

async function loadData(){
  const r = await fetch('/api/panel/keys', { cache: 'no-store' });
  if(r.status === 401){ location.href='/panel'; return; }
  const data = await r.json();
  stateData = data;
  loadExes();

  document.getElementById('meName').textContent = data.me.globalName || data.me.username || 'Admin';
  document.getElementById('meId').textContent = data.me.discordId && data.me.discordId !== '0' ? '(' + data.me.discordId + ')' : '';
  const av = document.getElementById('meAvatar');
  if(data.me.avatarUrl){ av.src = data.me.avatarUrl; av.style.display='block'; } else { av.style.display='none'; }

  const dot = document.getElementById('botDot');
  dot.className = 'dot' + (data.bot.ready ? ' on' : '');
  const guildTxt = (data.bot.guilds || []).map(g => g.name + ' (' + g.memberCount + ')').join(', ');
  document.getElementById('botStatus').textContent = (data.bot.ready ? 'Bot online: ' : 'Bot conectando: ') + (data.bot.botTag || '') + (guildTxt ? ' · ' + guildTxt : '');

  syncSelectOptions('genChannel', (data.bot.channels || []).map(c => [c.id, c.name]), 'Solo base de datos');
  const uniqueProds = [...new Set(['Rob Run', 'Spoofer', 'Emu', ...(data.keys || []).map(k => k.product).filter(Boolean)])];
  syncSelectOptions('productFilter', uniqueProds.map(p => [p, p]), 'Todos los productos');
  const uniquePlans = [...new Set(['Day', '3Days', 'Week', 'Month', 'LFT', ...(data.keys || []).map(k => k.duration).filter(Boolean)])];
  syncSelectOptions('planFilter', uniquePlans.map(p => [p, p]), 'Todos los planes');

  renderFreeze();
  renderStats();
  renderTable();
  if(activeModalCode){
    const found = stateData.keys.find(k => k.code === activeModalCode);
    if(found) openModal(activeModalCode); else closeModal();
  }
}

function renderFreeze(){
  const f = stateData.freeze || {};
  const frozen = !!f.frozen;
  const card = document.getElementById('freezeCard');
  const pill = document.getElementById('freezePill');
  card.className = 'freeze-card' + (frozen ? ' frozen' : '');
  pill.className = 'freeze-pill ' + (frozen ? 'stop' : 'live');
  pill.textContent = frozen ? 'STOP ALL KEYS ACTIVO' : 'KEYS ACTIVAS';
  document.getElementById('freezeTitle').textContent = frozen ? 'Acceso al loader bloqueado para todas las keys' : 'Acceso al loader permitido';
  document.getElementById('freezeHint').textContent = frozen
    ? 'Verify y heartbeat responden 403. Ninguna key puede entrar al loader' + (f.frozenAtUtc ? ' desde ' + fmtDate(f.frozenAtUtc) : '') + '. Pulsa Continuar las keys al terminar la actualizaci\u00f3n.'
    : 'Pulsa Stop all keys antes de subir una actualizaci\u00f3n. Las bans, HWIDs y tiempos de cada key se conservan.';
  document.getElementById('stopAllKeysBtn').disabled = frozen;
  document.getElementById('continueAllKeysBtn').disabled = !frozen;
}

async function setKeysFrozen(frozen){
  const question = frozen
    ? '\u00bfDetener TODAS las keys? Ning\u00fan loader podr\u00e1 entrar hasta que pulses Continuar las keys.'
    : '\u00bfReactivar el acceso de todas las keys al loader?';
  if(!confirm(question)) return;
  const btn = document.getElementById(frozen ? 'stopAllKeysBtn' : 'continueAllKeysBtn');
  btn.disabled = true;
  const res = await apiPost('/api/panel/keys-freeze', { frozen });
  if(!res){ await loadData(); return; }
  toast(res.message || (res.ok ? 'Hecho' : 'Error'));
  await loadData();
}

function syncSelectOptions(id, pairs, emptyLabel){
  const el = document.getElementById(id);
  if(!el) return;
  const prev = el.value;
  el.innerHTML = `<option value=''>${esc(emptyLabel)}</option>` +
    pairs.map(([v, l]) => `<option value='${esc(v)}'>${esc(l)}</option>`).join('');
  if([...el.options].some(o => o.value === prev)) el.value = prev;
}

function fmtRel(iso){
  if(!iso) return 'Sin conexiones';
  const d = new Date(iso);
  if(isNaN(d)) return esc(iso);
  const sec = Math.max(0, Math.floor((Date.now() - d.getTime()) / 1000));
  if(sec < 60) return 'Hace ' + sec + 's';
  if(sec < 3600) return 'Hace ' + Math.floor(sec / 60) + 'm';
  if(sec < 86400) return 'Hace ' + Math.floor(sec / 3600) + 'h';
  return 'Hace ' + Math.floor(sec / 86400) + 'd';
}

function discordStatusText(st){
  const map = { Online:'🟢 Discord Online', Idle:'🌙 Discord Ausente', DoNotDisturb:'⛔ No molestar', AFK:'🌙 AFK', Offline:'⚫ Discord Offline', Invisible:'⚫ Invisible' };
  return map[st] || '';
}

function setQuickFilter(st){
  if(st === '__online__'){
    onlineOnly = !onlineOnly;
    quickStatus = '';
    document.getElementById('statusFilter').value = '';
  } else {
    onlineOnly = false;
    quickStatus = (quickStatus === st) ? '' : st;
    document.getElementById('statusFilter').value = quickStatus;
  }
  renderStats();
  renderTable();
}

function renderStats(){
  const s = stateData.stats || {};
  const cards = [
    ['Total Keys', s.total ?? 0, ''],
    ['Conectados ahora', s.onlineNow ?? 0, '__online__'],
    ['Activas', s.active ?? 0, 'active'],
    ['Sin activar', s.pending ?? 0, 'pending'],
    ['Sin reclamar', s.unclaimed ?? 0, 'unclaimed'],
    ['Caducadas', s.expired ?? 0, 'expired'],
    ['Baneadas', s.banned ?? 0, 'banned'],
    ['HWID vinculado', s.hwidBound ?? 0, '']
  ];
  document.getElementById('statsGrid').innerHTML = cards.map(([label, val, st]) => {
    const active = (st === '__online__' && onlineOnly) || (st && st !== '__online__' && quickStatus === st);
    return `<div class='stat ${active ? 'active-filter' : ''}' onclick="setQuickFilter('${st}')"><div class='label'>${esc(label)}</div><div class='val'>${val}</div></div>`;
  }).join('');
}

function statusBadge(k){
  const labels = { active:'Activa', pending:'Sin activar', unclaimed:'Sin reclamar', expired:'Caducada', banned:'Baneada' };
  return `<span class='badge st-${esc(k.status)}'>${labels[k.status] || esc(k.status)}</span>`;
}

function renderTable(){
  const q = document.getElementById('searchInput').value.trim().toLowerCase();
  const st = document.getElementById('statusFilter').value;
  const prod = document.getElementById('productFilter').value;
  const plan = document.getElementById('planFilter').value;

  const filtered = (stateData.keys || []).filter(k => {
    if(onlineOnly && !k.isOnline) return false;
    if(st && k.status !== st) return false;
    if(prod && k.product.toLowerCase() !== prod.toLowerCase()) return false;
    if(plan && k.duration.toLowerCase() !== plan.toLowerCase()) return false;
    if(q){
      const du = k.discordUser || {};
      const hay = [k.code, k.product, k.duration, k.hwid, k.lastIp, k.ipHistory, k.notes, k.createdByName, k.claimedByDiscordId, du.username, du.globalName, du.nickname, du.id].join(' ').toLowerCase();
      if(!hay.includes(q)) return false;
    }
    return true;
  });

  const body = document.getElementById('keysBody');
  if(!filtered.length){
    body.innerHTML = `<tr><td colspan='8' style='text-align:center;color:#9ca3af;padding:28px'>No hay keys que coincidan con el filtro.</td></tr>`;
    return;
  }

  body.innerHTML = filtered.map(k => {
    const du = k.discordUser;
    const userHtml = du
      ? `<div class='user-cell'>
           <img src='${esc(du.avatarUrl)}' alt=''>
           <div class='user-meta'>
             <b>${esc(du.globalName || du.username || du.id)}</b>
             <small>@${esc(du.username || 'desconocido')} · <code>${esc(du.id)}</code></small>
             <small>${du.inGuild ? (du.hasCustomerRole ? '✅ Customer' : 'En servidor') : 'Fuera del servidor'} · ${du.ticketCount} tickets · ${du.vouchCount} vouches</small>
           </div>
         </div>`
      : `<span style='color:#9ca3af'>Sin reclamar</span>`;

    const hwidShort = k.hwid ? (k.hwid.length > 22 ? k.hwid.slice(0,22) + '…' : k.hwid) : '';
    const hwidHtml = k.hwid
      ? `<code title='${esc(k.hwid)}' style='cursor:pointer' onclick="copyText('${esc(k.hwid)}')">${esc(hwidShort)}</code>`
      : `<span style='color:#6b7280'>Sin vincular</span>`;

    const banBtn = k.banned
      ? `<button class='btn-green btn-sm' onclick="doAction('${esc(k.code)}','unban')">Desbanear</button>`
      : `<button class='btn-warn btn-sm' onclick="doAction('${esc(k.code)}','ban')">Banear</button>`;

    const dsTxt = du ? discordStatusText(du.discordStatus) : '';
    const connBadge = k.loaderOnline
      ? `<span class='badge st-active'>🟢 Conectado (Loader)</span>`
      : (k.lastVerifiedAtUtc
        ? `<span style='font-size:12px;color:#d1d5db'>${esc(fmtRel(k.lastVerifiedAtUtc))}</span>`
        : `<span style='font-size:12px;color:#6b7280'>Sin conexiones</span>`);
    const ipHtml = k.lastIp
      ? `<div style='margin-top:4px'><code style='cursor:pointer' title='Copiar IP' onclick="copyText('${esc(k.lastIp)}')">${esc(k.lastIp)}</code>${k.ipBanned ? ` <span class='badge st-banned'>IP Ban</span>` : ''}</div>`
      : `<div style='font-size:11px;color:#6b7280;margin-top:3px'>Sin IP registrada</div>`;
    const dsHtml = dsTxt ? `<div style='font-size:11px;color:#9ca3af;margin-top:3px'>${esc(dsTxt)}</div>` : '';

    return `<tr>
      <td>
        <code style='cursor:pointer' onclick="copyText('${esc(k.code)}')">${esc(k.code)}</code>
        ${k.notes ? `<div style='font-size:11px;color:#c4b5fd;margin-top:4px'>📝 ${esc(k.notes)}</div>` : ''}
      </td>
      <td><b>${esc(k.product)}</b><div style='color:#9ca3af;font-size:12px'>Plan: ${esc(k.duration)}</div></td>
      <td>${statusBadge(k)}<div style='font-size:12px;color:#d1d5db;margin-top:4px'>${esc(k.remainingText)}</div></td>
      <td>${userHtml}</td>
      <td>${connBadge}${dsHtml}${ipHtml}</td>
      <td>${hwidHtml}</td>
      <td style='font-size:11px;color:#9ca3af'>
        <div>Creada: ${fmtDate(k.createdAt)}</div>
        <div>Activada: ${fmtDate(k.activatedAtUtc)}</div>
        <div>Último uso: ${fmtDate(k.lastVerifiedAtUtc)}</div>
      </td>
      <td>
        <div class='actions'>
          <button class='btn-sm' onclick="openModal('${esc(k.code)}')">Ver todo</button>
          <button class='btn-ghost btn-sm' onclick="doAction('${esc(k.code)}','reset')">Reset HWID</button>
          <button class='btn-ghost btn-sm' onclick="doAction('${esc(k.code)}','add1d')">+1d</button>
          <button class='btn-ghost btn-sm' onclick="doAction('${esc(k.code)}','add7d')">+7d</button>
          ${banBtn}
          <button class='btn-danger btn-sm' onclick="confirmDelete('${esc(k.code)}')">Eliminar</button>
        </div>
      </td>
    </tr>`;
  }).join('');
}

async function generateKeys(){
  const product = document.getElementById('genProduct').value;
  const duration = document.getElementById('genDuration').value;
  const quantity = parseInt(document.getElementById('genQty').value || '1', 10);
  const assignDiscordId = document.getElementById('genAssign').value.trim();
  const discordChannelId = document.getElementById('genChannel').value;
  const notes = document.getElementById('genNotes').value.trim();

  const res = await apiPost('/api/panel/generate', { product, duration, quantity, assignDiscordId, discordChannelId, notes });
  if(!res) return;
  if(!res.ok){ toast(res.error || 'Error al generar'); return; }

  const box = document.getElementById('generatedBox');
  box.style.display = 'block';
  box.innerHTML = `<b>✅ Generadas (${res.keys.length}):</b> ` + res.keys.map(c => `<code style='cursor:pointer;margin:0 4px' onclick="copyText('${esc(c)}')">${esc(c)}</code>`).join(' ');
  toast('Key(s) añadidas a la base de datos');
  await loadData();
}

async function doAction(code, action, extra = {}){
  const res = await apiPost('/api/panel/action', { key: code, action, ...extra });
  if(!res) return;
  toast(res.message || (res.ok ? 'Hecho' : 'Error'));
  await loadData();
}

function confirmDelete(code){
  if(!confirm('¿Eliminar permanentemente la key ' + code + ' de la base de datos?')) return;
  doAction(code, 'delete');
}

function confirmDiscordBan(code, username){
  if(!confirm('¿Banear del servidor de Discord a ' + (username || 'este usuario') + ' y bloquear su key e IP?')) return;
  doAction(code, 'discord_ban');
}

function openModal(code){
  const k = stateData.keys.find(x => x.code === code);
  if(!k) return;
  activeModalCode = code;
  document.getElementById('modalTitle').textContent = 'Key: ' + k.code;
  const du = k.discordUser;
  const userOtherKeys = du ? stateData.keys.filter(x => x.discordUser && x.discordUser.id === du.id) : [];

  const userSection = du ? `
    <div class='subcard'>
      <h3>Usuario de Discord</h3>
      <div style='display:flex;align-items:center;gap:12px;margin-bottom:12px'>
        <img src='${esc(du.avatarUrl)}' style='width:54px;height:54px;border-radius:50%'>
        <div>
          <div style='font-size:16px;font-weight:700'>${esc(du.globalName || du.username)}</div>
          <div style='color:#9ca3af;font-size:13px'>@${esc(du.username)} · <code style='cursor:pointer' onclick="copyText('${esc(du.id)}')">${esc(du.id)}</code></div>
        </div>
      </div>
      <div class='kv'>
        <span>En servidor</span><span>${du.inGuild ? 'Sí (' + esc(du.guildName) + ')' : 'No encontrado en el servidor'}</span>
        <span>Estado Discord</span><span>${esc(discordStatusText(du.discordStatus) || 'Activa ENABLE_PRESENCE_INTENT para ver presencia')}</span>
        <span>Apodo</span><span>${esc(du.nickname || '—')}</span>
        <span>Rol Customer</span><span>${du.hasCustomerRole ? '✅ Sí' : '❌ No'}</span>
        <span>Cuenta creada</span><span>${fmtDate(du.accountCreatedUtc)}</span>
        <span>Entró al servidor</span><span>${fmtDate(du.joinedAtUtc)}</span>
        <span>Tickets</span><span>${du.ticketCount} total (${du.openTicketCount} abiertos)</span>
        <span>Vouches</span><span>${du.vouchCount} (${du.avgStars || '—'} ⭐)</span>
      </div>
      <div style='margin-top:8px'>${(du.roles || []).map(r => `<span class='role-pill' style='border-color:${esc(r.color)}'>${esc(r.name)}</span>`).join('') || '<small style="color:#6b7280">Sin roles cargados</small>'}</div>
      <div style='margin-top:12px'><strong style='font-size:12px;color:#c4b5fd'>Todas sus keys (${userOtherKeys.length}):</strong>
        <div style='margin-top:6px;display:flex;flex-wrap:wrap;gap:6px'>${userOtherKeys.map(ok => `<code style='cursor:pointer' onclick="openModal('${esc(ok.code)}')">${esc(ok.code)} (${esc(ok.status)})</code>`).join('')}</div>
      </div>
    </div>`
    : `<div class='subcard'><h3>Usuario de Discord</h3><p style='color:#9ca3af;font-size:13px'>Esta key todavía no ha sido reclamada por ningún usuario de Discord.</p></div>`;

  document.getElementById('modalBody').innerHTML = `
    <div class='detail-grid'>
      <div class='subcard'>
        <h3>Datos completos de la Key</h3>
        <div class='kv'>
          <span>Código</span><span><code style='cursor:pointer' onclick="copyText('${esc(k.code)}')">${esc(k.code)}</code></span>
          <span>Producto</span><span>${esc(k.product)}</span>
          <span>Plan</span><span>${esc(k.duration)}</span>
          <span>Estado</span><span>${statusBadge(k)}</span>
          <span>Restante</span><span>${esc(k.remainingText)}</span>
          <span>HWID</span><span>${k.hwid ? `<code style='cursor:pointer' onclick="copyText('${esc(k.hwid)}')">${esc(k.hwid)}</code>` : 'Sin vincular'}</span>
          <span>Creada</span><span>${fmtDate(k.createdAt)}</span>
          <span>Creada por</span><span>${esc(k.createdByName || (k.createdByDiscordId !== '0' ? k.createdByDiscordId : 'Histórico'))}</span>
          <span>Activada</span><span>${fmtDate(k.activatedAtUtc)}</span>
          <span>Caduca</span><span>${fmtDate(k.expiresAtUtc)}</span>
          <span>Último verify</span><span>${fmtDate(k.lastVerifiedAtUtc)} (${esc(fmtRel(k.lastVerifiedAtUtc))})</span>
          <span>Conexión</span><span>${k.loaderOnline ? '🟢 Conectado en loader ahora' : '⚫ Desconectado del loader'}</span>
          <span>Última IP</span><span>${k.lastIp ? `<code style='cursor:pointer' onclick="copyText('${esc(k.lastIp)}')">${esc(k.lastIp)}</code>${k.ipBanned ? ` <span class='badge st-banned'>Baneada</span>` : ''}` : 'Sin IP registrada'}</span>
          <span>Historial IPs</span><span style='font-size:11px;word-break:break-all'>${esc(k.ipHistory || '—')}</span>
          <span>Baneada</span><span>${k.banned ? 'Sí (' + fmtDate(k.bannedAtUtc) + ')' : 'No'}</span>
          <span>Sin rol Customer</span><span>${k.resellerKey ? 'Sí (reseller)' : 'No'}</span>
        </div>
        <div class='row-form'>
          <input id='mDays' type='number' placeholder='Días (+/-)' value='0'>
          <input id='mHours' type='number' placeholder='Horas (+/-)' value='0'>
          <button class='btn-sm' onclick="doAction('${esc(k.code)}','add_time',{days:+document.getElementById('mDays').value,hours:+document.getElementById('mHours').value})">Ajustar tiempo</button>
        </div>
        <div class='row-form'>
          <input id='mAssign' placeholder='Discord ID (0 para desvincular)' value='${esc(k.claimedByDiscordId !== '0' ? k.claimedByDiscordId : '')}'>
          <button class='btn-ghost btn-sm' onclick="doAction('${esc(k.code)}','assign_user',{discordId:document.getElementById('mAssign').value})">Asignar Discord ID</button>
        </div>
        <div class='row-form'>
          <input id='mNotes' placeholder='Notas internas...' value='${esc(k.notes)}'>
          <button class='btn-ghost btn-sm' onclick="doAction('${esc(k.code)}','update_notes',{notes:document.getElementById('mNotes').value})">Guardar nota</button>
        </div>
        <div style='margin-top:12px;display:flex;flex-wrap:wrap;gap:6px'>
          <button class='btn-ghost btn-sm' onclick="doAction('${esc(k.code)}','reset')">Reset HWID</button>
          <button class='btn-ghost btn-sm' onclick="doAction('${esc(k.code)}','reset_activation')">Reiniciar activación</button>
          <button class='btn-ghost btn-sm' onclick="doAction('${esc(k.code)}','${k.resellerKey ? 'reseller_off' : 'reseller_on'}')">${k.resellerKey ? 'Quitar bypass Customer' : 'Permitir sin rol Customer'}</button>
          ${k.banned ? `<button class='btn-green btn-sm' onclick="doAction('${esc(k.code)}','unban')">Desbanear</button>` : `<button class='btn-warn btn-sm' onclick="doAction('${esc(k.code)}','ban')">Banear Key</button>`}
          ${k.lastIp ? (k.ipBanned ? `<button class='btn-green btn-sm' onclick="doAction('${esc(k.code)}','unban_ip',{ip:'${esc(k.lastIp)}'})">Desbanear IP</button>` : `<button class='btn-warn btn-sm' onclick="doAction('${esc(k.code)}','ban_ip',{ip:'${esc(k.lastIp)}'})">Banear IP</button>`) : ''}
          ${du ? `<button class='btn-danger btn-sm' onclick="confirmDiscordBan('${esc(k.code)}','${esc(du.username || du.id)}')">Banear en Discord</button>` : ''}
          <button class='btn-danger btn-sm' onclick="confirmDelete('${esc(k.code)}')">Eliminar</button>
        </div>
      </div>
      ${userSection}
    </div>`;

  document.getElementById('detailModal').style.display = 'flex';
}

function closeModal(){
  activeModalCode = null;
  document.getElementById('detailModal').style.display = 'none';
}

async function importDb(input){
  const file = input.files && input.files[0];
  if(!file) return;
  try{
    const buf = await file.arrayBuffer();
    const r = await fetch('/api/panel/import-db', {
      method: 'POST',
      headers: {'Content-Type':'application/octet-stream','X-CSRF-Token':csrf},
      body: buf
    });
    const res = await r.json();
    if(res.ok){
      toast(`Importadas ${res.imported} keys (existentes: ${res.skipped})`);
      await loadData();
    }else{
      toast(res.error || 'Error al importar .DB');
    }
  }catch(e){
    toast('Error al subir .DB');
  }finally{
    input.value = '';
  }
}

async function logout(){
  await fetch('/panel/logout', { method:'POST', headers:{'X-CSRF-Token':csrf} });
  location.href = '/panel';
}

loadData();
setInterval(() => {
  if(!activeModalCode && document.visibilityState === 'visible') loadData();
}, 10000);
</script>
</body>
</html>
"""".Replace("__CSRF__", csrf);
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
