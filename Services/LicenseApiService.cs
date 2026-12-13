using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;

namespace NiceTryBot.Services
{
    public class LicenseApiService
    {
        private static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(12);
        private readonly KeyService _keyService;
        private readonly DiscordSocketClient _client;
        private readonly Dictionary<string, byte[]> _passwordHashes = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, PanelSession> _sessions = new();
        private readonly ConcurrentDictionary<string, LoginAttempts> _loginAttempts = new();
        private HttpListener? _listener;

        private sealed record PanelSession(string CsrfToken, DateTime ExpiresUtc);
        private sealed record LoginAttempts(int Count, DateTime WindowStartedUtc);

        public LicenseApiService(KeyService keyService, DiscordSocketClient client)
        {
            _keyService = keyService;
            _client = client;

            AddCredential(1);
            AddCredential(2);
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

        public void Start(int port = 5055)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    _listener = new HttpListener();
                    _listener.Prefixes.Add($"http://*:{port}/");
                    _listener.Start();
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

                if (path is "/panel" or "/panel/login")
                {
                    if (ctx.Request.HttpMethod == "GET")
                    {
                        if (_passwordHashes.Count == 0)
                        {
                            await WriteTextAsync(ctx.Response, 503, "Panel login is not configured.", "text/plain; charset=utf-8");
                            return;
                        }

                        var session = GetSession(ctx);
                        if (session == null)
                        {
                            await WriteTextAsync(ctx.Response, 200, LoginPage(), "text/html; charset=utf-8", noStore: true);
                            return;
                        }

                        await WriteTextAsync(ctx.Response, 200, PanelPage(session.CsrfToken), "text/html; charset=utf-8", noStore: true);
                        return;
                    }

                    if (ctx.Request.HttpMethod == "POST" && path == "/panel/login")
                    {
                        await LoginAsync(ctx);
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
                    ctx.Response.Headers.Add("Set-Cookie", "ntb_panel=; Path=/; HttpOnly; SameSite=Strict; Max-Age=0" + (IsHttps(ctx) ? "; Secure" : string.Empty));
                    ctx.Response.StatusCode = 303;
                    ctx.Response.RedirectLocation = "/panel";
                    ctx.Response.Close();
                    return;
                }

                if (ctx.Request.HttpMethod == "POST" && path == "/api/panel/action")
                {
                    var session = GetSession(ctx);
                    if (session == null) { await WriteJsonAsync(ctx.Response, 401, "{\"ok\":false}"); return; }
                    if (!HasValidCsrf(ctx, session)) { await WriteJsonAsync(ctx.Response, 403, "{\"ok\":false}"); return; }
                    if (!ctx.Request.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) ?? true)
                    {
                        await WriteJsonAsync(ctx.Response, 415, "{\"ok\":false}");
                        return;
                    }

                    using var sr = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
                    string body = await sr.ReadToEndAsync();
                    if (body.Length > 8192) { await WriteJsonAsync(ctx.Response, 413, "{\"ok\":false}"); return; }
                    using var doc = JsonDocument.Parse(body);
                    string key = doc.RootElement.GetProperty("key").GetString() ?? "";
                    string action = doc.RootElement.GetProperty("action").GetString() ?? "";
                    bool ok = action switch
                    {
                        "reset" => _keyService.ResetHWID(key),
                        "add1d" => _keyService.AddTime(key, 1, 0, out _),
                        "add7d" => _keyService.AddTime(key, 7, 0, out _),
                        "ban" => _keyService.BanKey(key, out _),
                        _ => false
                    };
                    await WriteJsonAsync(ctx.Response, ok ? 200 : 400, ok ? "{\"ok\":true}" : "{\"ok\":false}");
                    return;
                }

                if (ctx.Request.HttpMethod == "POST" && path == "/api/verify")
                {
                    using var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
                    var body = await reader.ReadToEndAsync();
                    using var doc = JsonDocument.Parse(body);
                    var root = doc.RootElement;

                    string key = root.TryGetProperty("key", out var kp) ? (kp.GetString() ?? "") : "";
                    string hwid = root.TryGetProperty("hwid", out var hp) ? (hp.GetString() ?? "") : "";
                    string? product = root.TryGetProperty("product", out var pp) ? pp.GetString() : null;

                    if (_keyService.VerifyAndBindHwid(key, hwid, product, out var err, out var keyObj) && keyObj != null)
                    {
                        string discordName = "";
                        string avatarUrl = "";
                        if (keyObj.ClaimedByDiscordId != 0)
                        {
                            var user = _client.GetUser(keyObj.ClaimedByDiscordId);
                            if (user != null)
                            {
                                discordName = !string.IsNullOrWhiteSpace(user.GlobalName) ? user.GlobalName : user.Username;
                                avatarUrl = user.GetAvatarUrl(ImageFormat.Png, 128) ?? user.GetDefaultAvatarUrl();
                            }
                        }

                        TimeSpan? life = keyObj.Duration.ToUpperInvariant() switch
                        {
                            "DAY" => TimeSpan.FromDays(1),
                            "WEEK" => TimeSpan.FromDays(7),
                            "MONTH" => TimeSpan.FromDays(30),
                            "LFT" => null,
                            _ => null
                        };
                        long expiresAtUnix = life.HasValue && keyObj.ActivatedAtUtc.HasValue
                            ? new DateTimeOffset(keyObj.ActivatedAtUtc.Value + life.Value).ToUnixTimeSeconds()
                            : DateTimeOffset.UtcNow.AddYears(10).ToUnixTimeSeconds();

                        var okJson = JsonSerializer.Serialize(new
                        {
                            ok = true,
                            product = keyObj.Product,
                            duration = keyObj.Duration,
                            expires_at = expiresAtUnix,
                            discord_name = discordName,
                            avatar_url = avatarUrl
                        });
                        await WriteJsonAsync(ctx.Response, 200, okJson);
                    }
                    else
                    {
                        await WriteJsonAsync(ctx.Response, 403, JsonSerializer.Serialize(new { ok = false, error = err }));
                    }
                    return;
                }

                await WriteJsonAsync(ctx.Response, 404, "{\"ok\":false,\"error\":\"Not found\"}");
            }
            catch
            {
                try { await WriteJsonAsync(ctx.Response, 400, "{\"ok\":false,\"error\":\"Bad request\"}"); } catch { }
            }
        }

        private async Task LoginAsync(HttpListenerContext ctx)
        {
            var ip = ctx.Request.RemoteEndPoint?.Address.ToString() ?? "unknown";
            var now = DateTime.UtcNow;
            var attempts = _loginAttempts.AddOrUpdate(ip,
                _ => new LoginAttempts(0, now),
                (_, old) => now - old.WindowStartedUtc > TimeSpan.FromMinutes(15) ? new LoginAttempts(0, now) : old);
            if (attempts.Count >= 10)
            {
                await WriteTextAsync(ctx.Response, 429, LoginPage("Demasiados intentos. Espera 15 minutos."), "text/html; charset=utf-8", noStore: true);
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
                await WriteTextAsync(ctx.Response, 401, LoginPage("Usuario o contraseña incorrectos."), "text/html; charset=utf-8", noStore: true);
                return;
            }

            _loginAttempts.TryRemove(ip, out _);
            var sessionId = RandomToken(32);
            var csrf = RandomToken(24);
            _sessions[sessionId] = new PanelSession(csrf, now.Add(SessionLifetime));
            var secure = IsHttps(ctx) ? "; Secure" : string.Empty;
            ctx.Response.Headers.Add("Set-Cookie", $"ntb_panel={sessionId}; Path=/; HttpOnly; SameSite=Strict; Max-Age={(int)SessionLifetime.TotalSeconds}{secure}");
            ctx.Response.StatusCode = 303;
            ctx.Response.RedirectLocation = "/panel";
            ctx.Response.Close();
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
            ctx.Request.IsSecureConnection || string.Equals(ctx.Request.Headers["X-Forwarded-Proto"], "https", StringComparison.OrdinalIgnoreCase);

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

        private string LoginPage(string? error = null)
        {
            var errorHtml = error == null ? "" : $"<p class='error'>{WebUtility.HtmlEncode(error)}</p>";
            return "<!doctype html><html lang='es'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'><title>Senza Key Panel · Acceso</title>" +
                "<style>body{background:#0b0b10;color:#e5e7eb;font-family:Segoe UI,sans-serif;display:grid;place-items:center;min-height:90vh;margin:0}.card{width:min(360px,calc(100% - 48px));background:#13131c;border:1px solid #29293a;border-radius:14px;padding:26px}h1{color:#c4b5fd;font-size:23px;margin:0 0 8px}p{color:#a1a1aa}label{display:block;margin:16px 0 6px}input{box-sizing:border-box;width:100%;padding:11px;border:1px solid #38384a;border-radius:8px;background:#0b0b10;color:#fff}button{width:100%;margin-top:20px;padding:11px;background:#7c3aed;color:white;border:0;border-radius:8px;font-weight:600;cursor:pointer}.error{color:#fca5a5}</style></head><body><main class='card'><h1>Senza Key Panel</h1><p>Inicia sesión para continuar.</p>" + errorHtml +
                "<form method='post' action='/panel/login'><label for='username'>Usuario</label><input id='username' name='username' autocomplete='username' required><label for='password'>Contraseña</label><input id='password' name='password' type='password' autocomplete='current-password' required><button>Entrar</button></form></main></body></html>";
        }

        private string PanelPage(string csrfToken)
        {
            var sb = new StringBuilder();
            sb.Append("<!doctype html><html lang='es'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'><meta name='csrf-token' content='");
            sb.Append(WebUtility.HtmlEncode(csrfToken));
            sb.Append("'><title>Senza Key Panel</title><style>body{background:#0b0b10;color:#e5e7eb;font-family:Segoe UI,sans-serif;margin:24px}h1{color:#a78bfa;margin:0}header{display:flex;justify-content:space-between;align-items:center;margin-bottom:16px}table{width:100%;border-collapse:collapse;background:#13131c;border-radius:8px;overflow:hidden}th,td{padding:10px 12px;border-bottom:1px solid #232334;text-align:left;font-size:13px}th{background:#1b1b29;color:#c4b5fd}button{background:#7c3aed;color:#fff;border:0;padding:7px 10px;border-radius:5px;cursor:pointer;margin:2px}button.del{background:#dc2626}button.logout{background:#343444}code{background:#1e1e2e;padding:2px 6px;border-radius:4px}.notice{color:#a1a1aa}@media(max-width:800px){main{overflow-x:auto}table{min-width:900px}}</style></head><body><header><h1>Senza Key Panel</h1><form method='post' action='/panel/logout'><button class='logout' type='submit'>Cerrar sesión</button></form></header><main><p class='notice'>Sesión privada · las acciones se aplican al instante.</p><table><tr><th>Key</th><th>Producto</th><th>Plan</th><th>Cliente</th><th>HWID</th><th>Activada (UTC)</th><th>Acciones</th></tr>" );

            foreach (var key in _keyService.GetAllKeys())
            {
                var customer = key.ClaimedByDiscordId != 0
                    ? (_client.GetUser(key.ClaimedByDiscordId)?.Username ?? key.ClaimedByDiscordId.ToString())
                    : "Sin reclamar";
                var hwid = string.IsNullOrWhiteSpace(key.HWID) ? "Sin vincular" : key.HWID;
                var activated = key.ActivatedAtUtc.HasValue ? key.ActivatedAtUtc.Value.ToString("yyyy-MM-dd HH:mm") : "Sin activar";
                sb.Append("<tr><td><code>").Append(WebUtility.HtmlEncode(key.Code)).Append("</code></td><td>").Append(WebUtility.HtmlEncode(key.Product))
                    .Append("</td><td>").Append(WebUtility.HtmlEncode(key.Duration)).Append("</td><td>").Append(WebUtility.HtmlEncode(customer))
                    .Append("</td><td><code>").Append(WebUtility.HtmlEncode(hwid)).Append("</code></td><td>").Append(WebUtility.HtmlEncode(activated)).Append("</td><td>")
                    .Append("<button data-action='reset' data-key='").Append(WebUtility.HtmlEncode(key.Code)).Append("'>Reset HWID</button>")
                    .Append("<button data-action='add1d' data-key='").Append(WebUtility.HtmlEncode(key.Code)).Append("'>+1 día</button>")
                    .Append("<button data-action='add7d' data-key='").Append(WebUtility.HtmlEncode(key.Code)).Append("'>+7 días</button>")
                    .Append("<button class='del' data-action='ban' data-key='").Append(WebUtility.HtmlEncode(key.Code)).Append("'>Ban/Eliminar</button></td></tr>");
            }

            sb.Append("</table></main><script>const csrf=document.querySelector('meta[name=csrf-token]').content;document.querySelectorAll('button[data-action]').forEach(b=>b.addEventListener('click',async()=>{if(b.dataset.action==='ban'&&!confirm('¿Eliminar esta key?'))return;const r=await fetch('/api/panel/action',{method:'POST',headers:{'Content-Type':'application/json','X-CSRF-Token':csrf},body:JSON.stringify({key:b.dataset.key,action:b.dataset.action})});if(r.ok)location.reload();else alert('No se pudo completar la acción. Inicia sesión de nuevo.')}));document.querySelector('form[action=\"/panel/logout\"]').addEventListener('submit',async e=>{e.preventDefault();await fetch('/panel/logout',{method:'POST',headers:{'X-CSRF-Token':csrf}});location.href='/panel'});</script></body></html>");
            return sb.ToString();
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
