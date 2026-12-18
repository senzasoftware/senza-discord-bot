using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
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

namespace NiceTryBot.Services
{
    /* Standalone web verification.
     * GET  /verify                -> Discord OAuth (identify) page
     * GET  /verify/callback       -> fetch profile + IP + hardware hints, log it,
     *                               DM the owner, show success
     * GET  /verify/log            -> owner-only JSON dump of all verifications
     *
     * This is independent of the key panel: customers must verify in the browser
     * even if they never open the loader. */
    public sealed class VerifyApiService
    {
        private readonly DiscordSocketClient _client;
        private readonly ulong _ownerId;
        private static readonly HttpClient Http = new();
        private readonly ConcurrentDictionary<string, DateTime> _states = new();
        private HttpListener? _listener;

        private sealed record Verification(
            string Id,
            DateTime Utc,
            ulong DiscordId,
            string Username,
            string GlobalName,
            string AvatarUrl,
            string Ip,
            string UserAgent,
            string Hardware,
            string Email,
            bool Verified);

        public VerifyApiService(DiscordSocketClient client, ulong ownerId)
        {
            _client = client;
            _ownerId = ownerId;
        }

        /* Runs inside the LicenseApiService listener (same port). */
        public async Task HandleAsyncPublic(HttpListenerContext ctx)
        {
            try { await HandleAsync(ctx); }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[verify] {ex.Message}");
                try { await Write(ctx, 500, "Internal error", "text/plain; charset=utf-8"); } catch { }
            }
        }

        private static string PublicBase(HttpListenerContext ctx)
        {
            var host = Environment.GetEnvironmentVariable("RAILWAY_PUBLIC_DOMAIN");
            if (!string.IsNullOrWhiteSpace(host)) return "https://" + host.Trim();
            var reqHost = ctx.Request.Headers["X-Forwarded-Host"] ?? ctx.Request.Url?.Host ?? "localhost";
            var proto = ctx.Request.Headers["X-Forwarded-Proto"] ?? (ctx.Request.IsLocal ? "http" : "https");
            return $"{proto}://{reqHost}";
        }

        public static string VerifyUrl
        {
            get
            {
                var host = Environment.GetEnvironmentVariable("RAILWAY_PUBLIC_DOMAIN");
                return string.IsNullOrWhiteSpace(host)
                    ? "https://senza-welcome-bot-production.up.railway.app/verify"
                    : "https://" + host.Trim() + "/verify";
            }
        }

        private static string ClientId => Environment.GetEnvironmentVariable("DISCORD_CLIENT_ID") ?? "";
        private static string ClientSecret => Environment.GetEnvironmentVariable("DISCORD_CLIENT_SECRET") ?? "";
        private static string Token() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

        private static async Task Write(HttpListenerContext ctx, int status, string body, string type)
        {
            var bytes = Encoding.UTF8.GetBytes(body);
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = type;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            ctx.Response.ContentLength64 = bytes.Length;
            await ctx.Response.OutputStream.WriteAsync(bytes, 0, bytes.Length);
            ctx.Response.Close();
        }

        private static async Task Redirect(HttpListenerContext ctx, string to)
        {
            ctx.Response.StatusCode = 302;
            ctx.Response.RedirectLocation = to;
            ctx.Response.Close();
            await Task.CompletedTask;
        }

        private static string Html(string title, string body) =>
            $"<!doctype html><html lang='es'><head><meta charset='utf-8'><title>{title}</title>" +
            "<style>*{box-sizing:border-box}html,body{margin:0;min-height:100%}" +
            "body{background:#08060f url('/verify/bg') center/cover no-repeat fixed;color:#e5e7eb;" +
            "font-family:system-ui,-apple-system,Segoe UI,sans-serif;display:grid;place-items:center;" +
            "min-height:100vh;padding:24px}" +
            "body::before{content:'';position:fixed;inset:0;background:rgba(8,6,15,.45);z-index:0}" +
            ".card{position:relative;z-index:1;width:min(520px,94vw);padding:34px 30px;text-align:center;" +
            "background:rgba(28,24,42,.62);border:1px solid rgba(255,255,255,.10);border-radius:22px;" +
            "backdrop-filter:blur(22px);-webkit-backdrop-filter:blur(22px);" +
            "box-shadow:0 24px 70px rgba(0,0,0,.55)}" +
            ".avatar{width:110px;height:110px;border-radius:50%;object-fit:cover;margin:0 auto 14px;display:block;" +
            "box-shadow:0 10px 30px rgba(0,0,0,.5);border:2px solid rgba(255,255,255,.15)}" +
            ".card h1{margin:0 0 12px;font-size:30px;font-weight:800;letter-spacing:.5px;color:#fff}" +
            ".card p{margin:0 auto 22px;max-width:380px;font-size:14px;line-height:1.55;color:#c9c6d6}" +
            "a.btn{display:block;width:100%;margin:0;padding:14px 20px;background:#5865F2;color:#fff;" +
            "text-decoration:none;border-radius:12px;font-weight:600;font-size:15px;" +
            "box-shadow:0 8px 24px rgba(88,101,242,.35)}" +
            "a.btn:hover{background:#4752c4}" +
            ".card img{width:100%;border-radius:12px;margin-top:22px;display:block}</style>" +
            "</head><body><div class='card'>" + body;
        private static string HtmlEnd(string body) =>
            body + "</div></body></html>"; // optional banner added explicitly per page

        private static string BannerPath => Path.Combine(AppContext.BaseDirectory, "Assets", "welcome_banner.png");
        private static string GalaxyPath => Path.Combine(AppContext.BaseDirectory, "Assets", "verify_bg.png");
        private static string AvatarPath => Path.Combine(AppContext.BaseDirectory, "Assets", "verify_avatar.png");

        private async Task HandleAsync(HttpListenerContext ctx)
        {
            var path = ctx.Request.Url?.AbsolutePath.TrimEnd('/') ?? "/";
            if (path.Length == 0) path = "/";

            if (ctx.Request.HttpMethod == "GET" && path == "/verify")
            {
                if (string.IsNullOrWhiteSpace(ClientId) || string.IsNullOrWhiteSpace(ClientSecret))
                { await Write(ctx, 503, HtmlEnd(Html("Verify", "Verify no configurado en el servidor.")), "text/html; charset=utf-8"); return; }
                var state = Token();
                _states[state] = DateTime.UtcNow;
                var url = "https://discord.com/api/oauth2/authorize?response_type=code" +
                          $"&client_id={Uri.EscapeDataString(ClientId)}" +
                          $"&redirect_uri={Uri.EscapeDataString(PublicBase(ctx) + "/verify/callback")}" +
                          "&scope=identify%20email&prompt=consent" +
                          $"&state={state}";
                var page = Html("Senza Verify",
                    "<img class='avatar' src='/verify/avatar' alt='Senza'><h1>Senza</h1>" +
                    "<p>Conecta tu cuenta de Discord para verificarte. " +
                    "Registraremos tu IP y datos de hardware para prevención de raids.</p>" +
                    $"<a class='btn' href='{url}'>Verify</a>");
                await Write(ctx, 200, HtmlEnd(page), "text/html; charset=utf-8");
                return;
            }

            if (ctx.Request.HttpMethod == "GET" && path == "/verify/callback")
            {
                var q = ctx.Request.QueryString;
                var code = q["code"];
                var state = q["state"] ?? "";
                if (string.IsNullOrWhiteSpace(code) || !_states.TryRemove(state, out var at) || at < DateTime.UtcNow.AddMinutes(-10))
                { await Write(ctx, 400, HtmlEnd(Html("Verify", "Sesión inválida o expirada. Vuelve a intentarlo.")), "text/html; charset=utf-8"); return; }

                using var tokenContent = new FormUrlEncodedContent(new[]
                {
                    new KeyValuePair<string,string>("client_id", ClientId),
                    new KeyValuePair<string,string>("client_secret", ClientSecret),
                    new KeyValuePair<string,string>("grant_type", "authorization_code"),
                    new KeyValuePair<string,string>("code", code),
                    new KeyValuePair<string,string>("redirect_uri", PublicBase(ctx) + "/verify/callback")
                });
                using var tokenRes = await Http.PostAsync("https://discord.com/api/oauth2/token", tokenContent);
                var tokenBody = await tokenRes.Content.ReadAsStringAsync();
                if (!tokenRes.IsSuccessStatusCode)
                { await Write(ctx, 401, HtmlEnd(Html("Verify", "Discord rechazó el código. Reintenta.")), "text/html; charset=utf-8"); return; }
                using var tj = JsonDocument.Parse(tokenBody);
                var access = tj.RootElement.TryGetProperty("access_token", out var ap) ? ap.GetString() : null;
                if (string.IsNullOrWhiteSpace(access))
                { await Write(ctx, 401, HtmlEnd(Html("Verify", "Sin token de Discord.")), "text/html; charset=utf-8"); return; }

                using var req = new HttpRequestMessage(HttpMethod.Get, "https://discord.com/api/users/@me");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
                using var meRes = await Http.SendAsync(req);
                var meBody = await meRes.Content.ReadAsStringAsync();
                if (!meRes.IsSuccessStatusCode)
                { await Write(ctx, 401, HtmlEnd(Html("Verify", "No se pudo leer tu perfil.")), "text/html; charset=utf-8"); return; }
                using var me = JsonDocument.Parse(meBody);
                var r = me.RootElement;
                ulong.TryParse(r.TryGetProperty("id", out var idp) ? idp.GetString() : null, out var did);
                var username = r.TryGetProperty("username", out var up) ? up.GetString() ?? "" : "";
                var global = r.TryGetProperty("global_name", out var gp) && gp.ValueKind == JsonValueKind.String ? gp.GetString() ?? username : username;
                var email = r.TryGetProperty("email", out var ep) && ep.ValueKind == JsonValueKind.String ? ep.GetString() ?? "" : "";
                var avatarHash = r.TryGetProperty("avatar", out var avp) && avp.ValueKind == JsonValueKind.String ? avp.GetString() : null;
                var avatar = !string.IsNullOrWhiteSpace(avatarHash)
                    ? $"https://cdn.discordapp.com/avatars/{did}/{avatarHash}.png?size=128"
                    : $"https://cdn.discordapp.com/embed/avatars/{(did >> 22) % 6}.png";

                var ip = ctx.Request.Headers["X-Forwarded-For"]?.Split(',')[0].Trim()
                         ?? ctx.Request.RemoteEndPoint?.Address.ToString() ?? "unknown";
                var ua = ctx.Request.Headers["User-Agent"] ?? "unknown";
                var hw = CheckFingerprint(ctx);

                var entry = new Verification(Token(), DateTime.UtcNow, did, username, global,
                    avatar, ip, ua, hw, email, true);
                await SaveAndNotify(entry);

                var js = @"<script>
(async()=>{try{
 const nav={ua:navigator.userAgent,lang:navigator.language,platform:navigator.platform,
  cores:navigator.hardwareConcurrency,mem:navigator.deviceMemory,tz:Intl.DateTimeFormat().resolvedOptions().timeZone,
  screen:screen.width+'x'+screen.height+'x'+screen.colorDepth,gpu:'n/a'};
 const c=document.createElement('canvas');const gl=c.getContext('webgl');
 if(gl){const d=gl.getExtension('WEBGL_debug_renderer_info');
  nav.gpu=d?gl.getParameter(d.UNMASKED_RENDERER_WEBGL):gl.getParameter(gl.RENDERER);}
 await fetch('/verify/fingerprint',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(nav)});
}catch(e){}})();</script>";
                await Write(ctx, 200, HtmlEnd(Html("Verificado",
                    $"<h1>âœ… Verificado</h1><p><b>{System.Net.WebUtility.HtmlEncode(global)}</b> quedÃ³ registrado.</p>" +
                    "<p>Se enviÃ³ un aviso al owner con tu IP y datos de hardware.</p>" + js)), "text/html; charset=utf-8");
                return;
            }

            if (ctx.Request.HttpMethod == "GET" && path == "/verify/avatar")
            {
                if (!File.Exists(AvatarPath)) { await Write(ctx, 404, "no avatar", "text/plain"); return; }
                var av = await File.ReadAllBytesAsync(AvatarPath);
                ctx.Response.StatusCode = 200;
                ctx.Response.ContentType = "image/png";
                ctx.Response.ContentLength64 = av.Length;
                await ctx.Response.OutputStream.WriteAsync(av, 0, av.Length);
                ctx.Response.Close();
                return;
            }

            if (ctx.Request.HttpMethod == "GET" && path == "/verify/bg")
            {
                if (!File.Exists(GalaxyPath)) { await Write(ctx, 404, "no bg", "text/plain"); return; }
                var bg = await File.ReadAllBytesAsync(GalaxyPath);
                ctx.Response.StatusCode = 200;
                ctx.Response.ContentType = "image/png";
                ctx.Response.ContentLength64 = bg.Length;
                await ctx.Response.OutputStream.WriteAsync(bg, 0, bg.Length);
                ctx.Response.Close();
                return;
            }

            if (ctx.Request.HttpMethod == "GET" && path == "/verify/banner")
            {
                if (!File.Exists(BannerPath)) { await Write(ctx, 404, "no banner", "text/plain"); return; }
                var bytes = await File.ReadAllBytesAsync(BannerPath);
                ctx.Response.StatusCode = 200;
                ctx.Response.ContentType = "image/png";
                ctx.Response.ContentLength64 = bytes.Length;
                await ctx.Response.OutputStream.WriteAsync(bytes, 0, bytes.Length);
                ctx.Response.Close();
                return;
            }

            if (ctx.Request.HttpMethod == "POST" && path == "/verify/fingerprint")
            {
                using var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
                var body = await reader.ReadToEndAsync();
                if (body.Length > 8192) { await Write(ctx, 413, "too big", "text/plain"); return; }
                File.AppendAllText(LogPath, "FINGERPRINT " + body + Environment.NewLine);
                await Write(ctx, 200, "{\"ok\":true}", "application/json");
                return;
            }

            if (ctx.Request.HttpMethod == "GET" && path == "/verify/log")
            {
                var token = ctx.Request.QueryString["token"] ?? "";
                if (token != Environment.GetEnvironmentVariable("VERIFY_ADMIN_TOKEN"))
                { await Write(ctx, 403, "{\"ok\":false}", "application/json"); return; }
                var all = ReadAll().Select(v => new
                {
                    v.Id, v.Utc, v.DiscordId, v.Username, v.GlobalName, v.Ip,
                    v.UserAgent, v.Hardware, v.Email, v.Verified
                });
                await Write(ctx, 200, JsonSerializer.Serialize(all), "application/json");
                return;
            }

            await Write(ctx, 404, "Not found", "text/plain");
        }

        /* Hardware hints from the browser: nothing invasive, just what the
         * navigator exposes. Combined with IP it gives a ban fingerprint. */
        private static string CheckFingerprint(HttpListenerContext ctx)
        {
            // The callback page cannot run JS before we log, so we record the
            // UA + Accept-Language as the initial hardware/browser hint and let
            // the client-side script append the rest through /verify/fingerprint.
            var lang = ctx.Request.Headers["Accept-Language"] ?? "";
            return $"ua={ctx.Request.Headers["User-Agent"]} lang={lang}";
        }

        private static string LogPath
        {
            get
            {
                var pd = Environment.GetEnvironmentVariable("ProgramData") ?? "C:\\ProgramData";
                var dir = Path.Combine(pd, "SysIntegrityBackup");
                Directory.CreateDirectory(dir);
                return Path.Combine(dir, "verify.log");
            }
        }

        private static List<Verification> ReadAll()
        {
            var list = new List<Verification>();
            if (!File.Exists(LogPath)) return list;
            foreach (var line in File.ReadLines(LogPath))
            {
                try { list.Add(JsonSerializer.Deserialize<Verification>(line)!); } catch { }
            }
            return list;
        }

        private async Task SaveAndNotify(Verification v)
        {
            File.AppendAllText(LogPath, JsonSerializer.Serialize(v) + Environment.NewLine);
            try
            {
                var owner = await _client.GetUserAsync(_ownerId);
                if (owner == null) return;
                var dm = await owner.CreateDMChannelAsync();
                var eb = new EmbedBuilder()
                    .WithTitle("âœ… Nueva verificaciÃ³n web")
                    .WithDescription(
                        $"**{v.GlobalName}** (@{v.Username}, ID `{v.DiscordId}`) se verificÃ³ en la web.\n" +
                        $"IP: `{v.Ip}`\n" +
                        $"Hardware/UA: `{v.Hardware}`\n" +
                        $"Email: `{(string.IsNullOrWhiteSpace(v.Email) ? "â€”" : v.Email)}`\n" +
                        $"UTC: {v.Utc:yyyy-MM-dd HH:mm:ss}")
                    .WithColor(new Color(0x89, 0x2B, 0xE2))
                    .Build();
                await dm.SendMessageAsync(embed: eb);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[verify] DM failed: {ex.Message}");
            }
        }
    }
}
