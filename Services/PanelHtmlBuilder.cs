using System.Net;

namespace NiceTryBot.Services
{
    public static class PanelHtmlBuilder
    {
        public static string LoginPage(string callbackUrl, bool oauthReady, bool hasPasswordLogins, string? error = null)
        {
            var errorHtml = string.IsNullOrWhiteSpace(error)
                ? ""
                : $"<div class='alert error'>{WebUtility.HtmlEncode(error)}</div>";

            var oauthSection = oauthReady
                ? "<a class='discord-btn' href='/panel/login/discord'>" +
                  "<svg width='20' height='20' viewBox='0 0 24 24' fill='currentColor'><path d='M20.317 4.37a19.791 19.791 0 0 0-4.885-1.515.074.074 0 0 0-.079.037c-.21.375-.444.864-.608 1.25a18.27 18.27 0 0 0-5.487 0 12.64 12.64 0 0 0-.617-1.25.077.077 0 0 0-.079-.037A19.736 19.736 0 0 0 3.677 4.37a.07.07 0 0 0-.032.027C.533 9.046-.32 13.58.099 18.057a.082.082 0 0 0 .031.057 19.9 19.9 0 0 0 5.993 3.03.078.078 0 0 0 .084-.028c.462-.63.874-1.295 1.226-1.994.021-.041.001-.09-.041-.106a13.107 13.107 0 0 1-1.872-.892.077.077 0 0 1-.008-.128 10.2 10.2 0 0 0 .372-.292.074.074 0 0 1 .077-.01c3.928 1.793 8.18 1.793 12.062 0a.074.074 0 0 1 .078.01c.12.098.246.198.373.292a.077.077 0 0 1-.006.127 12.299 12.299 0 0 1-1.873.892.077.077 0 0 0-.041.107c.36.698.772 1.362 1.225 1.993a.076.076 0 0 0 .084.028 19.839 19.839 0 0 0 6.002-3.03.077.077 0 0 0 .032-.054c.5-5.177-.838-9.674-3.549-13.66a.061.061 0 0 0-.031-.028z'/></svg>" +
                  "Entrar con Discord</a>"
                : $"<div class='alert warn'>Falta configurar <code>DISCORD_CLIENT_SECRET</code>.<br><small>Redirect URI para Discord Developer Portal:<br><code>{WebUtility.HtmlEncode(callbackUrl)}</code></small></div>";

            var passwordForm = hasPasswordLogins
                ? "<details class='fallback'><summary>Acceso alternativo con contraseña</summary>" +
                  "<form method='post' action='/panel/login'>" +
                  "<label for='username'>Usuario</label><input id='username' name='username' autocomplete='username' required>" +
                  "<label for='password'>Contraseña</label><input id='password' name='password' type='password' autocomplete='current-password' required>" +
                  "<button type='submit'>Entrar</button></form></details>"
                : "";

            return "<!doctype html><html lang='es'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'>" +
                "<title>Senza KeyAdmin · Acceso Privado</title>" +
                "<style>" +
                "*{box-sizing:border-box}" +
                "body{background:radial-gradient(ellipse at 20% 0%,rgba(124,58,237,.24),transparent 45%),radial-gradient(ellipse at 85% 95%,rgba(6,182,212,.16),transparent 45%),#06070c;color:#e5e7eb;font-family:'Segoe UI',system-ui,-apple-system,sans-serif;display:grid;place-items:center;min-height:100vh;margin:0;padding:20px}" +
                ".card{width:min(440px,100%);background:rgba(15,17,28,.88);backdrop-filter:blur(16px);border:1px solid rgba(148,163,184,.16);border-radius:22px;padding:34px;box-shadow:0 30px 80px rgba(0,0,0,.65)}" +
                ".brand{display:flex;align-items:center;gap:12px;margin-bottom:18px}" +
                ".logo{width:44px;height:44px;border-radius:14px;background:linear-gradient(135deg,#8b5cf6,#06b6d4);display:grid;place-items:center;font-weight:800;font-size:20px;color:#fff;box-shadow:0 10px 25px rgba(139,92,246,.35)}" +
                ".badge{display:inline-flex;align-items:center;gap:6px;padding:4px 10px;border-radius:999px;background:rgba(139,92,246,.16);border:1px solid rgba(167,139,250,.28);color:#c4b5fd;font-size:11px;font-weight:600;letter-spacing:.02em}" +
                "h1{color:#f8fafc;font-size:24px;margin:0 0 6px;letter-spacing:-.02em}" +
                "p{color:#94a3b8;font-size:14px;line-height:1.55;margin:0 0 22px}" +
                ".discord-btn{display:flex;align-items:center;justify-content:center;gap:10px;width:100%;padding:14px 18px;background:linear-gradient(135deg,#5865F2,#4752c4);color:#fff;text-decoration:none;border-radius:12px;font-weight:600;font-size:15px;box-shadow:0 10px 25px rgba(88,101,242,.35);transition:transform .15s,filter .15s}" +
                ".discord-btn:hover{filter:brightness(1.08);transform:translateY(-1px)}" +
                ".alert{padding:12px 14px;border-radius:12px;font-size:13px;margin-bottom:16px;line-height:1.45}" +
                ".alert.error{background:rgba(127,29,29,.35);border:1px solid rgba(248,113,113,.35);color:#fecaca}" +
                ".alert.warn{background:rgba(120,53,15,.35);border:1px solid rgba(251,191,36,.35);color:#fde68a}" +
                "code{background:rgba(0,0,0,.45);padding:2px 7px;border-radius:6px;word-break:break-all;font-family:Consolas,monospace;font-size:12px}" +
                ".fallback{margin-top:20px;border-top:1px solid rgba(148,163,184,.14);padding-top:14px;color:#94a3b8;font-size:13px}" +
                "summary{cursor:pointer;user-select:none}" +
                "label{display:block;margin:12px 0 6px;color:#cbd5e1;font-size:12px;font-weight:600}" +
                "input{width:100%;padding:10px 12px;border:1px solid rgba(148,163,184,.2);border-radius:10px;background:rgba(7,9,15,.8);color:#fff;outline:none}" +
                "input:focus{border-color:#8b5cf6}" +
                "button{width:100%;margin-top:14px;padding:11px;background:linear-gradient(135deg,#7c3aed,#6366f1);color:#fff;border:0;border-radius:10px;font-weight:600;cursor:pointer}" +
                ".foot{margin-top:20px;font-size:12px;color:#64748b;text-align:center}" +
                "</style></head><body><main class='card'>" +
                "<div class='brand'><div class='logo'>S</div><div><span class='badge'>🔒 Acceso Restringido</span></div></div>" +
                "<h1>Senza KeyAdmin</h1><p>Panel de control privado para gestionar licencias, HWID, GeoIP, Discord y conectores del loader.</p>" +
                errorHtml + oauthSection + passwordForm +
                "<div class='foot'>Protegido por Discord OAuth2 &amp; CSRF</div></main></body></html>";
        }

        public static string ForbiddenPage(string username, ulong discordId)
        {
            return "<!doctype html><html lang='es'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'>" +
                "<title>Acceso Denegado · Senza KeyAdmin</title>" +
                "<style>body{background:radial-gradient(circle at top,rgba(220,38,38,.18),transparent 50%),#06070c;color:#e5e7eb;font-family:'Segoe UI',system-ui,sans-serif;display:grid;place-items:center;min-height:100vh;margin:0;padding:20px}" +
                ".card{max-width:440px;background:rgba(15,17,28,.9);border:1px solid rgba(248,113,113,.35);border-radius:20px;padding:30px;text-align:center;box-shadow:0 24px 60px rgba(0,0,0,.6)}" +
                "h1{color:#fca5a5;margin:0 0 10px;font-size:22px}p{color:#94a3b8;line-height:1.55;font-size:14px}code{background:#151828;padding:3px 8px;border-radius:6px;color:#f1f5f9}" +
                "a{display:inline-block;margin-top:16px;padding:10px 18px;background:#1e2235;border:1px solid rgba(148,163,184,.2);color:#fff;text-decoration:none;border-radius:10px;font-weight:600}</style></head><body>" +
                $"<div class='card'><h1>Acceso denegado</h1><p>La cuenta <b>@{WebUtility.HtmlEncode(username)}</b> (<code>{discordId}</code>) no está autorizada para acceder a KeyAdmin.</p>" +
                "<a href='/panel'>Volver al inicio</a></div></body></html>";
        }

        public static string PanelPage(string csrf)
        {
            var safeCsrf = WebUtility.HtmlEncode(csrf);
            return """"
<!doctype html>
<html lang='es'>
<head>
<meta charset='utf-8'>
<meta name='viewport' content='width=device-width,initial-scale=1'>
<meta name='csrf-token' content='__CSRF__'>
<title>Senza KeyAdmin · Control Center</title>
<style>
:root{
  --bg:#06070c;
  --panel:rgba(14,16,27,.84);
  --panel-solid:#0e101b;
  --panel2:rgba(22,25,40,.9);
  --border:rgba(148,163,184,.14);
  --border-hi:rgba(139,92,246,.42);
  --text:#f1f5f9;
  --muted:#94a3b8;
  --dim:#64748b;
  --accent:#8b5cf6;
  --accent2:#a78bfa;
  --cyan:#06b6d4;
  --green:#22c55e;
  --amber:#f59e0b;
  --red:#ef4444;
  --blue:#3b82f6;
}
*{box-sizing:border-box}
html,body{margin:0;padding:0;background:
  radial-gradient(ellipse at 12% -5%, rgba(139,92,246,.18), transparent 42%),
  radial-gradient(ellipse at 92% 0%, rgba(6,182,212,.12), transparent 36%),
  var(--bg);
  color:var(--text);
  font-family:'Segoe UI',system-ui,-apple-system,sans-serif;
  min-height:100vh;
}
.wrap{max-width:1540px;margin:0 auto;padding:18px 20px 60px}
header.topbar{
  display:flex;flex-wrap:wrap;gap:14px;justify-content:space-between;align-items:center;
  padding:14px 18px;background:var(--panel);backdrop-filter:blur(14px);
  border:1px solid var(--border);border-radius:18px;margin-bottom:16px;
  box-shadow:0 16px 40px rgba(0,0,0,.35);
}
.brand{display:flex;align-items:center;gap:12px}
.logo{
  width:42px;height:42px;border-radius:13px;
  background:linear-gradient(135deg,#8b5cf6,#06b6d4);
  display:grid;place-items:center;font-weight:800;font-size:19px;color:#fff;
  box-shadow:0 8px 20px rgba(139,92,246,.32);flex-shrink:0;
}
.brand h1{margin:0;font-size:18px;font-weight:700;letter-spacing:-.02em;display:flex;align-items:center;gap:8px}
.brand .ver{font-size:11px;font-weight:600;padding:2px 8px;border-radius:999px;background:rgba(139,92,246,.16);color:#c4b5fd;border:1px solid rgba(139,92,246,.3)}
.brand small{color:var(--muted);font-size:12px;display:flex;align-items:center;gap:7px;margin-top:2px;flex-wrap:wrap}
.dot{width:8px;height:8px;border-radius:50%;display:inline-block;background:var(--amber);box-shadow:0 0 8px rgba(245,158,11,.6)}
.dot.on{background:var(--green);box-shadow:0 0 10px rgba(34,197,94,.7)}
.top-right{display:flex;flex-wrap:wrap;align-items:center;gap:8px}
.me-pill{display:flex;align-items:center;gap:9px;background:var(--panel2);border:1px solid var(--border);padding:5px 12px 5px 5px;border-radius:999px;font-size:13px}
.me-pill img{width:28px;height:28px;border-radius:50%;object-fit:cover;background:#1e293b}
button,.btn{
  background:linear-gradient(135deg,#7c3aed,#6366f1);color:#fff;border:0;
  padding:8px 13px;border-radius:10px;font-size:13px;font-weight:600;cursor:pointer;
  text-decoration:none;display:inline-flex;align-items:center;justify-content:center;gap:6px;
  transition:transform .12s,filter .12s,border-color .15s;white-space:nowrap;
}
button:hover,.btn:hover{filter:brightness(1.1);transform:translateY(-1px)}
button:active,.btn:active{transform:translateY(0)}
.btn-ghost{background:var(--panel2);border:1px solid var(--border);color:#e2e8f0}
.btn-ghost:hover{border-color:var(--border-hi)}
.btn-cyan{background:linear-gradient(135deg,#0891b2,#0284c7)}
.btn-danger{background:linear-gradient(135deg,#dc2626,#b91c1c)}
.btn-warn{background:linear-gradient(135deg,#d97706,#b45309)}
.btn-green{background:linear-gradient(135deg,#16a34a,#15803d)}
.btn-sm{padding:5px 9px;font-size:12px;border-radius:8px}
.btn-xs{padding:3px 7px;font-size:11px;border-radius:6px}

.nav-tabs{
  display:flex;flex-wrap:wrap;gap:8px;margin-bottom:16px;
  background:var(--panel);padding:6px;border-radius:14px;border:1px solid var(--border);
}
.tab-btn{
  background:transparent;color:var(--muted);padding:9px 15px;border-radius:10px;font-size:13px;font-weight:600;
  border:1px solid transparent;display:inline-flex;align-items:center;gap:8px;
}
.tab-btn:hover{color:#fff;background:rgba(255,255,255,.04);transform:none}
.tab-btn.active{
  background:linear-gradient(135deg,rgba(139,92,246,.24),rgba(6,182,212,.14));
  color:#fff;border-color:rgba(167,139,250,.35);
}
.tab-count{background:rgba(255,255,255,.1);padding:1px 7px;border-radius:999px;font-size:11px;color:#e2e8f0}

.tab-pane{display:none}
.tab-pane.active{display:block}

.stats{display:grid;grid-template-columns:repeat(auto-fit,minmax(150px,1fr));gap:10px;margin-bottom:16px}
.stat{
  background:var(--panel);backdrop-filter:blur(10px);
  border:1px solid var(--border);border-radius:14px;padding:13px 15px;
  cursor:pointer;transition:.15s;position:relative;overflow:hidden;
}
.stat:hover{border-color:var(--border-hi);transform:translateY(-1px)}
.stat.active-filter{border-color:var(--accent2);background:rgba(124,58,237,.16);box-shadow:0 8px 24px rgba(124,58,237,.18)}
.stat .label{font-size:12px;color:var(--muted);display:flex;justify-content:space-between;align-items:center}
.stat .val{font-size:24px;font-weight:700;margin-top:4px;letter-spacing:-.02em}

.card{
  background:var(--panel);backdrop-filter:blur(12px);
  border:1px solid var(--border);border-radius:16px;padding:18px;margin-bottom:16px;
}
.card-head{display:flex;flex-wrap:wrap;justify-content:space-between;align-items:center;gap:10px;margin-bottom:14px}
.card-title{font-size:15px;font-weight:700;color:#f8fafc;display:flex;align-items:center;gap:8px}
.pill-group{display:flex;flex-wrap:wrap;gap:6px}
.pill-opt{
  background:rgba(15,18,30,.9);border:1px solid var(--border);color:var(--muted);
  padding:7px 12px;border-radius:9px;font-size:12px;font-weight:600;cursor:pointer;
}
.pill-opt:hover{color:#fff;border-color:rgba(148,163,184,.35);transform:none}
.pill-opt.selected{background:rgba(139,92,246,.22);border-color:var(--accent2);color:#f5f3ff}

.gen-grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(190px,1fr));gap:12px;align-items:end}
label.fld{display:block;font-size:11px;font-weight:600;text-transform:uppercase;letter-spacing:.04em;color:var(--muted);margin-bottom:6px}
input,select,textarea{
  width:100%;padding:9px 11px;background:rgba(7,9,16,.88);border:1px solid var(--border);
  border-radius:10px;color:#fff;font-size:13px;outline:none;transition:border-color .15s;
}
input:focus,select:focus,textarea:focus{border-color:var(--accent2)}

.picker-wrap{position:relative}
.picker-drop{
  position:absolute;left:0;right:0;top:calc(100% + 4px);z-index:40;
  background:#111424;border:1px solid var(--border-hi);border-radius:12px;
  max-height:240px;overflow-y:auto;box-shadow:0 16px 40px rgba(0,0,0,.65);display:none;
}
.picker-item{
  display:flex;align-items:center;gap:9px;padding:8px 11px;cursor:pointer;border-bottom:1px solid rgba(148,163,184,.08);font-size:12px;
}
.picker-item:hover{background:rgba(139,92,246,.16)}
.picker-item img{width:26px;height:26px;border-radius:50%;object-fit:cover;flex-shrink:0}
.picker-item small{color:var(--muted);display:block;font-size:11px}

.filters{display:flex;flex-wrap:wrap;gap:9px;margin-bottom:12px;align-items:center}
.filters .search-box{flex:1 1 280px;position:relative}
.filters .search-box input{padding-left:32px}
.filters .search-ico{position:absolute;left:10px;top:50%;transform:translateY(-50%);color:var(--dim);font-size:13px;pointer-events:none}
.filters select{flex:0 1 160px}

.bulk-bar{
  display:none;flex-wrap:wrap;align-items:center;justify-content:space-between;gap:10px;
  padding:10px 14px;margin-bottom:12px;border-radius:12px;
  background:linear-gradient(90deg,rgba(139,92,246,.2),rgba(6,182,212,.14));
  border:1px solid rgba(167,139,250,.38);
}
.bulk-bar.show{display:flex}

.table-wrap{overflow-x:auto;border:1px solid var(--border);border-radius:13px;background:rgba(7,9,15,.55)}
table{width:100%;border-collapse:collapse;min-width:1160px}
th,td{padding:11px 12px;border-bottom:1px solid rgba(148,163,184,.08);text-align:left;font-size:13px;vertical-align:middle}
th{background:rgba(20,23,38,.95);color:#cbd5e1;font-weight:600;font-size:12px;white-space:nowrap;user-select:none}
th.sortable{cursor:pointer}
th.sortable:hover{color:#fff}
tr:hover td{background:rgba(139,92,246,.05)}

code{background:rgba(30,34,54,.85);padding:3px 7px;border-radius:6px;font-family:Consolas,'JetBrains Mono',monospace;font-size:12px;color:#e9d5ff;border:1px solid rgba(148,163,184,.12)}
.badge{display:inline-flex;align-items:center;gap:4px;padding:3px 9px;border-radius:999px;font-size:11px;font-weight:700;white-space:nowrap}
.st-active{background:rgba(22,163,74,.18);color:#86efac;border:1px solid rgba(34,197,94,.28)}
.st-pending{background:rgba(59,130,246,.18);color:#93c5fd;border:1px solid rgba(59,130,246,.28)}
.st-unclaimed{background:rgba(245,158,11,.16);color:#fcd34d;border:1px solid rgba(245,158,11,.28)}
.st-expired{background:rgba(234,88,12,.18);color:#fdba74;border:1px solid rgba(234,88,12,.28)}
.st-banned{background:rgba(220,38,38,.2);color:#fca5a5;border:1px solid rgba(239,68,68,.3)}
.st-info{background:rgba(6,182,212,.15);color:#67e8f9;border:1px solid rgba(6,182,212,.28)}

.user-cell{display:flex;align-items:center;gap:10px;min-width:195px}
.avatar-wrap{position:relative;flex-shrink:0}
.avatar-wrap img{width:34px;height:34px;border-radius:50%;object-fit:cover;background:#1e293b;display:block}
.pres-dot{position:absolute;right:-1px;bottom:-1px;width:10px;height:10px;border-radius:50%;border:2px solid #0b0d16;background:#64748b}
.pres-Online{background:#22c55e}.pres-Idle,.pres-AFK{background:#f59e0b}.pres-DoNotDisturb{background:#ef4444}
.user-meta{line-height:1.28}
.user-meta b{display:block;font-size:13px;color:#f8fafc}
.user-meta small{color:var(--muted);font-size:11px;display:block}

.geo-line{display:flex;align-items:center;flex-wrap:wrap;gap:5px;margin-top:5px;font-size:11px;color:#cbd5e1}
.maps-link{
  display:inline-flex;align-items:center;gap:4px;padding:2px 8px;border-radius:6px;
  background:rgba(6,182,212,.16);border:1px solid rgba(6,182,212,.34);color:#67e8f9;
  text-decoration:none;font-size:11px;font-weight:600;transition:.12s;
}
.maps-link:hover{background:rgba(6,182,212,.28);color:#fff}

.actions{display:flex;flex-wrap:wrap;gap:5px}
.generated-box{margin-top:14px;padding:12px 14px;background:rgba(139,92,246,.12);border:1px solid rgba(167,139,250,.35);border-radius:12px;display:none}

.toast{
  position:fixed;right:20px;bottom:20px;background:#16192b;border:1px solid var(--accent2);
  color:#fff;padding:11px 16px;border-radius:12px;font-size:13px;z-index:120;display:none;
  box-shadow:0 14px 36px rgba(0,0,0,.55);max-width:420px;
}

.modal-bg{position:fixed;inset:0;background:rgba(3,4,9,.78);backdrop-filter:blur(6px);display:none;align-items:center;justify-content:center;padding:18px;z-index:80}
.modal{width:min(1040px,100%);max-height:92vh;overflow-y:auto;background:#0e101c;border:1px solid var(--border-hi);border-radius:20px;padding:22px;box-shadow:0 30px 90px rgba(0,0,0,.75)}
.modal-head{display:flex;justify-content:space-between;align-items:center;gap:12px;margin-bottom:16px;padding-bottom:12px;border-bottom:1px solid var(--border)}
.detail-grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(300px,1fr));gap:14px}
.subcard{background:rgba(8,10,18,.85);border:1px solid var(--border);border-radius:14px;padding:15px}
.subcard h3{margin:0 0 11px;font-size:13px;text-transform:uppercase;letter-spacing:.05em;color:#c4b5fd;display:flex;align-items:center;justify-content:space-between;gap:8px}
.kv{display:grid;grid-template-columns:125px 1fr;gap:7px 10px;font-size:13px;margin-bottom:8px;align-items:start}
.kv span:first-child{color:var(--muted);font-size:12px}
.role-pill{display:inline-block;padding:2px 8px;border-radius:999px;font-size:11px;border:1px solid #32324d;margin:2px 4px 2px 0;background:#161626}
.row-form{display:flex;gap:8px;margin-top:9px;flex-wrap:wrap;align-items:center}
.row-form input{flex:1 1 120px}

.ip-hist-list{display:flex;flex-direction:column;gap:7px;max-height:220px;overflow-y:auto;margin-top:8px}
.ip-hist-item{display:flex;flex-wrap:wrap;align-items:center;justify-content:space-between;gap:8px;padding:8px 10px;background:rgba(20,23,38,.7);border:1px solid var(--border);border-radius:10px;font-size:12px}

.conn-grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(340px,1fr));gap:16px}
.switch-row{display:flex;align-items:center;justify-content:space-between;gap:12px;padding:10px 12px;background:rgba(8,10,18,.75);border:1px solid var(--border);border-radius:10px;margin-bottom:8px;font-size:13px}
.switch-row input[type=checkbox]{width:18px;height:18px;accent-color:#8b5cf6;cursor:pointer;flex-shrink:0}
pre.codebox{
  background:#07080f;border:1px solid var(--border);border-radius:12px;padding:13px;
  font-family:Consolas,'JetBrains Mono',monospace;font-size:12px;color:#cbd5e1;
  overflow-x:auto;margin:8px 0 0;line-height:1.5;
}
.muted{color:var(--muted)}
.small{font-size:12px}
</style>
</head>
<body>
<div class='wrap'>
  <header class='topbar'>
    <div class='brand'>
      <div class='logo'>S</div>
      <div>
        <h1>Senza KeyAdmin <span class='ver'>Control Center</span></h1>
        <small>
          <span id='botDot' class='dot'></span>
          <span id='botStatus'>Conectando...</span>
          <span id='botLatency' style='color:#67e8f9'></span>
        </small>
      </div>
    </div>
    <div class='top-right'>
      <div class='me-pill'>
        <img id='meAvatar' src='' alt=''>
        <div><b id='meName'>Cargando...</b> <span id='meId' style='color:#94a3b8;font-size:11px'></span></div>
      </div>
      <button id='autoRefreshBtn' class='btn-ghost btn-sm' onclick='toggleAutoRefresh()' title='Pausar/reanudar actualización automática'>⏯ Auto: ON</button>
      <button class='btn-ghost btn-sm' onclick='loadData()'>↻ Actualizar</button>
      <a class='btn btn-ghost btn-sm' href='/api/panel/export'>Export JSON</a>
      <a class='btn btn-ghost btn-sm' href='/api/panel/backup-db'>Backup .DB</a>
      <button class='btn-ghost btn-sm' onclick="document.getElementById('importDbFile').click()">Importar .DB</button>
      <input id='importDbFile' type='file' accept='.db,.sqlite,.sqlite3' style='display:none' onchange='importDb(this)'>
      <button class='btn-ghost btn-sm' onclick='logout()'>Salir</button>
    </div>
  </header>

  <nav class='nav-tabs'>
    <button class='tab-btn active' data-tab='keys' onclick="switchTab('keys')">🔑 Licencias <span class='tab-count' id='cntKeys'>0</span></button>
    <button class='tab-btn' data-tab='activity' onclick="switchTab('activity')">📡 Actividad en Vivo <span class='tab-count' id='cntEvents'>0</span></button>
    <button class='tab-btn' data-tab='connectors' onclick="switchTab('connectors')">🔌 Conectores &amp; API</button>
    <button class='tab-btn' data-tab='exes' onclick="switchTab('exes')">📦 Exes / Auto-Update</button>
    <button class='tab-btn' data-tab='bannedips' onclick="switchTab('bannedips')">🛡️ IPs Baneadas <span class='tab-count' id='cntBannedIps'>0</span></button>
  </nav>

  <!-- TAB 1: KEYS -->
  <div class='tab-pane active' id='tab-keys'>
    <section class='stats' id='statsGrid'></section>

    <section class='card'>
      <div class='card-head'>
        <div class='card-title'>🚀 Auto-Update Loader (.exe) <span id='mainExeBadge' class='badge st-info'>Cargando versión...</span></div>
        <div style='display:flex;gap:8px;align-items:center;flex-wrap:wrap'>
          <span id='mainExeUrl' class='small muted'></span>
          <button class='btn-ghost btn-xs' onclick="switchTab('exes')">Historial / URL R2</button>
        </div>
      </div>
      <div class='gen-grid' style='grid-template-columns:160px minmax(220px,1.5fr) 230px'>
        <div>
          <label class='fld'>Nueva versión</label>
          <input id='quickExeVersion' placeholder='Ej: 1.0.8'>
        </div>
        <div>
          <label class='fld'>Archivo .exe del Loader</label>
          <input id='quickExeFile' type='file' accept='.exe' style='padding:6px 10px'>
        </div>
        <div>
          <button id='quickExeBtn' class='btn-cyan' style='width:100%;height:38px' onclick="uploadExeUpdate('quickExeVersion','quickExeFile','quickExeMsg','quickExeBtn')">⬆ Subir y Actualizar para todos</button>
        </div>
      </div>
      <div id='quickExeMsg' class='small muted' style='margin-top:8px'></div>
    </section>

    <section class='card'>
      <div class='card-head'>
        <div class='card-title'>⚡ Generador rápido de Keys</div>
        <small class='muted'>Guardado inmediato en SQLite · Autocompletado de miembros de Discord</small>
      </div>
      <div class='gen-grid'>
        <div>
          <label class='fld'>Producto</label>
          <div class='pill-group' id='genProductPills'>
            <button type='button' class='pill-opt selected' onclick="pickGenOpt('genProduct','Rob Run',this)">Rob Run</button>
            <button type='button' class='pill-opt' onclick="pickGenOpt('genProduct','Spoofer',this)">Temp Spoofer</button>
            <button type='button' class='pill-opt' onclick="pickGenOpt('genProduct','Emu',this)">Emu</button>
          </div>
          <input type='hidden' id='genProduct' value='Rob Run'>
        </div>
        <div>
          <label class='fld'>Plan / Duración</label>
          <div class='pill-group' id='genDurPills'>
            <button type='button' class='pill-opt selected' onclick="pickGenOpt('genDuration','Day',this)">1D</button>
            <button type='button' class='pill-opt' onclick="pickGenOpt('genDuration','Week',this)">1W</button>
            <button type='button' class='pill-opt' onclick="pickGenOpt('genDuration','Month',this)">1M</button>
            <button type='button' class='pill-opt' onclick="pickGenOpt('genDuration','LFT',this)">LFT</button>
          </div>
          <input type='hidden' id='genDuration' value='Day'>
        </div>
        <div>
          <label class='fld'>Cantidad (1-25)</label>
          <input id='genQty' type='number' min='1' max='25' value='1'>
        </div>
        <div class='picker-wrap'>
          <label class='fld'>Asignar cliente Discord (buscar o ID)</label>
          <input id='genAssign' placeholder='Escribe nombre, @user o Discord ID...' autocomplete='off'
                 oninput="searchMembers('genAssign','genAssignDrop')" onfocus="searchMembers('genAssign','genAssignDrop')">
          <div class='picker-drop' id='genAssignDrop'></div>
        </div>
        <div>
          <label class='fld'>Publicar en canal Discord</label>
          <select id='genChannel'><option value=''>Solo base de datos</option></select>
        </div>
        <div>
          <label class='fld'>Nota interna</label>
          <input id='genNotes' placeholder='Ej: Ticket #42 / PayPal / Reseller'>
        </div>
        <div>
          <button style='width:100%;height:38px' onclick='generateKeys()'>+ Generar Key(s)</button>
        </div>
      </div>
      <div class='generated-box' id='generatedBox'></div>
    </section>

    <section class='card'>
      <div class='filters'>
        <div class='search-box'>
          <span class='search-ico'>🔍</span>
          <input id='searchInput' placeholder='Buscar key, usuario, Discord ID, IP, ciudad/país/ISP, HWID o nota... (Pulsa /)' oninput='renderTable()'>
        </div>
        <select id='statusFilter' onchange='quickStatus=this.value;renderStats();renderTable()'>
          <option value=''>Todos los estados</option>
          <option value='active'>Activas</option>
          <option value='pending'>Sin activar</option>
          <option value='unclaimed'>Sin reclamar</option>
          <option value='expired'>Caducadas</option>
          <option value='banned'>Baneadas</option>
        </select>
        <select id='productFilter' onchange='renderTable()'><option value=''>Todos los productos</option></select>
        <select id='planFilter' onchange='renderTable()'><option value=''>Todos los planes</option></select>
        <select id='sortBy' onchange='renderTable()'>
          <option value='created_desc'>Orden: Más recientes</option>
          <option value='verified_desc'>Orden: Último verify</option>
          <option value='status'>Orden: Estado</option>
          <option value='product'>Orden: Producto</option>
        </select>
        <button class='btn-ghost btn-sm' onclick='clearFilters()'>Limpiar</button>
      </div>

      <div class='bulk-bar' id='bulkBar'>
        <div><strong id='bulkCount'>0</strong> keys seleccionadas</div>
        <div style='display:flex;flex-wrap:wrap;gap:6px'>
          <button class='btn-ghost btn-sm' onclick="runBulk('reset')">Reset HWID</button>
          <button class='btn-ghost btn-sm' onclick="runBulk('add1d')">+1 Día</button>
          <button class='btn-ghost btn-sm' onclick="runBulk('add7d')">+7 Días</button>
          <button class='btn-warn btn-sm' onclick="runBulk('ban')">Banear</button>
          <button class='btn-green btn-sm' onclick="runBulk('unban')">Desbanear</button>
          <button class='btn-danger btn-sm' onclick="runBulk('delete')">Eliminar</button>
          <button class='btn-ghost btn-sm' onclick='clearSelection()'>Cancelar</button>
        </div>
      </div>

      <div class='table-wrap'>
        <table>
          <thead>
            <tr>
              <th style='width:34px'><input type='checkbox' id='selectAllCb' onclick='toggleSelectAll(this.checked)' style='width:16px;height:16px;cursor:pointer'></th>
              <th>Key</th>
              <th>Producto / Plan</th>
              <th>Estado / Restante</th>
              <th>Usuario Discord</th>
              <th>Conexión / IP / Ubicación (GeoIP)</th>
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

  <!-- TAB 2: ACTIVITY LOGS -->
  <div class='tab-pane' id='tab-activity'>
    <section class='card'>
      <div class='card-head'>
        <div class='card-title'>📡 Registro en vivo de verificaciones, heartbeats y acciones</div>
        <div style='display:flex;gap:8px;align-items:center'>
          <select id='evTypeFilter' onchange='renderEvents()' style='width:auto'>
            <option value=''>Todos los eventos</option>
            <option value='verify'>/api/verify</option>
            <option value='heartbeat'>/api/heartbeat</option>
            <option value='admin'>Acciones Panel</option>
          </select>
          <select id='evStatusFilter' onchange='renderEvents()' style='width:auto'>
            <option value=''>Todos</option>
            <option value='ok'>Exitosos</option>
            <option value='fail'>Fallidos / Bloqueados</option>
          </select>
          <button class='btn-ghost btn-sm' onclick='loadEvents()'>↻ Recargar</button>
        </div>
      </div>
      <div class='table-wrap'>
        <table>
          <thead>
            <tr>
              <th>Fecha (UTC)</th>
              <th>Tipo</th>
              <th>Estado</th>
              <th>Key</th>
              <th>Producto</th>
              <th>IP &amp; Ubicación (GeoIP)</th>
              <th>HWID</th>
              <th>Detalle</th>
            </tr>
          </thead>
          <tbody id='eventsBody'></tbody>
        </table>
      </div>
    </section>
  </div>

  <!-- TAB 3: CONNECTORS & API -->
  <div class='tab-pane' id='tab-connectors'>
    <div class='conn-grid'>
      <section class='card'>
        <div class='card-head'>
          <div class='card-title'>🤖 Estado de Conectores Discord &amp; OAuth2</div>
          <span class='badge st-info' id='connGatewayBadge'>Comprobando...</span>
        </div>
        <div class='kv' id='connStatusKv'></div>
        <div style='margin-top:12px'>
          <label class='fld'>Servidores conectados</label>
          <div id='connGuildsList' class='small muted'>—</div>
        </div>
      </section>

      <section class='card'>
        <div class='card-head'>
          <div class='card-title'>🔌 Configuración de Conectores y Alertas</div>
          <button class='btn-sm' onclick='saveConnectors()'>Guardar cambios</button>
        </div>
        <div>
          <label class='fld'>Canal de logs en Discord (generación, verify, alertas)</label>
          <select id='cfgLogChannel'><option value=''>Desactivado / usar variable de entorno</option></select>
        </div>
        <div style='margin-top:10px'>
          <label class='fld'>Discord Webhook URL (opcional, notificaciones instantáneas)</label>
          <input id='cfgWebhookUrl' placeholder='https://discord.com/api/webhooks/...'>
        </div>
        <div style='margin-top:10px'>
          <label class='fld'>ID del Rol Customer en Discord</label>
          <input id='cfgCustomerRoleId' placeholder='1571134904618717244'>
        </div>
        <div style='margin-top:10px'>
          <label class='fld'>API Secret opcional para Loader (header X-Api-Key)</label>
          <input id='cfgApiSecret' placeholder='Vacío = sin clave requerida (compatible con loaders actuales)'>
        </div>
        <div style='margin-top:12px'>
          <div class='switch-row'><span>Notificar al generar keys desde el panel</span><input type='checkbox' id='cfgNotifyGen'></div>
          <div class='switch-row'><span>Notificar en cada /api/verify exitoso</span><input type='checkbox' id='cfgNotifyVerify'></div>
          <div class='switch-row'><span>Alertar en HWID mismatch / IP baneada / key inválida</span><input type='checkbox' id='cfgNotifyHwid'></div>
          <div class='switch-row'><span>Notificar al banear key o IP</span><input type='checkbox' id='cfgNotifyBan'></div>
          <div class='switch-row'><span>Auto-asignar rol Customer en Discord al vincular usuario</span><input type='checkbox' id='cfgAutoRole'></div>
        </div>
        <div style='display:flex;flex-wrap:wrap;gap:8px;margin-top:10px'>
          <button class='btn-ghost btn-sm' onclick="testConnector('channel')">Probar Canal Discord</button>
          <button class='btn-ghost btn-sm' onclick="testConnector('webhook')">Probar Webhook</button>
        </div>
      </section>

      <section class='card'>
        <div class='card-head'>
          <div class='card-title'>🧪 Simulador / Tester de Loader API</div>
          <span class='badge st-active'>Dry-Run seguro</span>
        </div>
        <p class='small muted' style='margin-top:0'>Comprueba qué respondería <code>/api/verify</code> sin modificar el HWID ni activar la key.</p>
        <div class='row-form'>
          <input id='simKey' placeholder='Key (ej: Senza-Day-1234)'>
          <input id='simHwid' placeholder='HWID de prueba'>
          <input id='simProd' placeholder='Producto (opcional: Rob Run / Spoofer / Emu)'>
        </div>
        <div style='margin-top:10px;display:flex;gap:8px'>
          <button class='btn-cyan btn-sm' onclick='simulateVerify()'>▶ Probar verificación</button>
        </div>
        <pre class='codebox' id='simResult'>Pulsa "Probar verificación" para ver la respuesta exacta del conector...</pre>
      </section>

      <section class='card'>
        <div class='card-head'>
          <div class='card-title'>📦 Snippets de integración del Loader</div>
          <div class='pill-group'>
            <button class='pill-opt selected' onclick="showSnippet('curl',this)">cURL</button>
            <button class='pill-opt' onclick="showSnippet('cpp',this)">C++</button>
            <button class='pill-opt' onclick="showSnippet('cs',this)">C#</button>
            <button class='btn-ghost btn-xs' onclick="copyText(document.getElementById('apiSnippetBox').textContent)">Copiar</button>
          </div>
        </div>
        <div class='kv' id='apiEndpointsKv'></div>
        <pre class='codebox' id='apiSnippetBox'></pre>
      </section>
    </div>
  </div>

  <!-- TAB 4: BANNED IPS -->
  <div class='tab-pane' id='tab-bannedips'>
    <section class='card'>
      <div class='card-head'>
        <div class='card-title'>🛡️ Gestión de IPs Baneadas</div>
        <button class='btn-ghost btn-sm' onclick='loadBannedIps()'>↻ Recargar</button>
      </div>
      <div class='row-form' style='margin-bottom:14px'>
        <input id='banIpInput' placeholder='IP a banear (ej: 1.2.3.4)'>
        <input id='banIpReason' placeholder='Motivo (opcional)'>
        <button class='btn-danger btn-sm' onclick='banIpDirect()'>🚫 Banear IP</button>
      </div>
      <div class='table-wrap'>
        <table>
          <thead>
            <tr>
              <th>IP</th>
              <th>Ubicación aproximada (GeoIP)</th>
              <th>Google Maps</th>
              <th>Motivo</th>
              <th>Fecha (UTC)</th>
              <th>Acción</th>
            </tr>
          </thead>
          <tbody id='bannedIpsBody'></tbody>
        </table>
      </div>
    </section>
  </div>

  <!-- TAB 5: EXES / R2 -->
  <div class='tab-pane' id='tab-exes'>
    <section class='card'>
      <div class='card-head'>
        <div class='card-title'>📦 Exes · Auto-Update (R2 &amp; Servidor) <span id='tabExeBadge' class='badge st-info'>—</span></div>
        <button class='btn-ghost btn-sm' onclick='loadExes()'>↻ Recargar</button>
      </div>
      <p class='small muted' style='margin-top:0'>Sube el nuevo <code>.exe</code> directamente aquí (actualiza R2 <code>version.json</code> o sirve vía <code>/api/exe</code> para que todos los usuarios instalados reciban la actualización automática) o registra una URL pública manual.</p>
      <div class='row-form' style='margin-bottom:10px'>
        <input id='tabExeVersion' placeholder='Versión (ej: 1.0.8)' style='max-width:170px'>
        <input id='tabExeFile' type='file' accept='.exe' style='padding:6px 10px;flex:1 1 240px'>
        <button id='tabExeBtn' class='btn-cyan btn-sm' onclick="uploadExeUpdate('tabExeVersion','tabExeFile','exeMsg','tabExeBtn')">⬆ Subir .exe y Publicar</button>
      </div>
      <div class='row-form' style='margin-bottom:12px'>
        <input id='exeVersion' placeholder='Versión URL manual (ej: 1.0.8)' style='max-width:190px'>
        <input id='exeUrl' placeholder='URL pública de R2 (https://.../senza-1.0.8.exe)' style='flex:2 1 260px'>
        <button class='btn-ghost btn-sm' onclick='registerExe()'>+ Registrar URL R2</button>
      </div>
      <div id='exeMsg' class='small muted' style='margin-bottom:12px'></div>
      <div class='table-wrap'>
        <table>
          <thead>
            <tr>
              <th>Versión</th>
              <th>Archivo</th>
              <th>Destino / Tamaño</th>
              <th>SHA256</th>
              <th>Fecha (UTC)</th>
              <th>Acciones</th>
            </tr>
          </thead>
          <tbody id='exeListBody'></tbody>
        </table>
      </div>
    </section>
  </div>
</div>

<!-- DETAIL MODAL -->
<div class='modal-bg' id='detailModal' onclick='if(event.target===this)closeModal()'>
  <div class='modal'>
    <div class='modal-head'>
      <div style='display:flex;align-items:center;gap:10px;flex-wrap:wrap'>
        <h2 style='margin:0;font-size:18px' id='modalTitle'>Detalle de Key</h2>
        <button class='btn-ghost btn-xs' onclick="if(activeModalCode)copyText(activeModalCode)">📋 Copiar Key</button>
      </div>
      <button class='btn-ghost btn-sm' onclick='closeModal()'>Cerrar (Esc)</button>
    </div>
    <div id='modalBody'></div>
  </div>
</div>

<div class='toast' id='toast'></div>

<script>
const csrf = document.querySelector('meta[name=csrf-token]').content;
let stateData = { keys: [], stats: {}, me: {}, bot: {}, connectors: {} };
let geoCache = {};
let pendingGeoFetch = new Set();
let quickStatus = '';
let onlineOnly = false;
let activeModalCode = null;
let selectedCodes = new Set();
let autoRefresh = true;
let activeTab = 'keys';
let currentSnippetLang = 'curl';
let eventsData = [];
let bannedIpsData = [];
let memberSearchTimers = {};

function esc(v){
  return String(v ?? '').replace(/[&<>\x22\x27]/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','\x22':'&quot;','\x27':'&#39;'}[c]));
}

function escJs(v){
  return esc(String(v ?? '').replace(/\\/g, '\\\\').replace(/'/g, "\\'"));
}

function fmtDate(iso){
  if(!iso) return '—';
  const d = new Date(iso);
  if(isNaN(d)) return esc(iso);
  return d.toISOString().replace('T',' ').slice(0,16) + ' UTC';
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

function countryFlag(cc){
  if(!cc || cc.length !== 2 || cc === 'LOCAL') return '🌐';
  const code = cc.toUpperCase();
  return String.fromCodePoint(...[...code].map(c => 127397 + c.charCodeAt(0)));
}

function toast(msg){
  const t = document.getElementById('toast');
  t.textContent = msg;
  t.style.display = 'block';
  clearTimeout(toast._tm);
  toast._tm = setTimeout(()=> t.style.display='none', 3400);
}

function copyText(txt){
  if(!txt) return;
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

function switchTab(name){
  activeTab = name;
  document.querySelectorAll('.tab-btn').forEach(b => b.classList.toggle('active', b.dataset.tab === name));
  document.querySelectorAll('.tab-pane').forEach(p => p.classList.toggle('active', p.id === 'tab-' + name));
  if(name === 'activity') loadEvents();
  if(name === 'connectors') loadConnectors();
  if(name === 'exes') loadExes();
  if(name === 'bannedips') loadBannedIps();
}

function toggleAutoRefresh(){
  autoRefresh = !autoRefresh;
  const btn = document.getElementById('autoRefreshBtn');
  btn.textContent = autoRefresh ? '⏯ Auto: ON' : '⏸ Auto: OFF';
  toast(autoRefresh ? 'Actualización automática activada (10s)' : 'Actualización automática pausada');
}

function pickGenOpt(inputId, val, el){
  document.getElementById(inputId).value = val;
  el.parentElement.querySelectorAll('.pill-opt').forEach(b => b.classList.remove('selected'));
  el.classList.add('selected');
}

async function loadData(){
  try{
    const r = await fetch('/api/panel/keys', { cache: 'no-store' });
    if(r.status === 401){ location.href='/panel'; return; }
    const data = await r.json();
    stateData = data;

    (data.keys || []).forEach(k => {
      if(k.lastIp && k.lastIpGeo) geoCache[k.lastIp] = k.lastIpGeo;
    });

    document.getElementById('meName').textContent = data.me.globalName || data.me.username || 'Admin';
    document.getElementById('meId').textContent = data.me.discordId && data.me.discordId !== '0' ? '(' + data.me.discordId + ')' : '';
    const av = document.getElementById('meAvatar');
    if(data.me.avatarUrl){ av.src = data.me.avatarUrl; av.style.display='block'; } else { av.style.display='none'; }

    const dot = document.getElementById('botDot');
    dot.className = 'dot' + (data.bot.ready ? ' on' : '');
    const guildTxt = (data.bot.guilds || []).map(g => g.name + ' (' + g.memberCount + ')').join(', ');
    document.getElementById('botStatus').textContent = (data.bot.ready ? 'Bot online: ' : 'Bot conectando: ') + (data.bot.botTag || '') + (guildTxt ? ' · ' + guildTxt : '');
    document.getElementById('botLatency').textContent = data.bot.latencyMs != null ? ('· ' + data.bot.latencyMs + 'ms') : '';

    document.getElementById('cntKeys').textContent = data.stats.total ?? 0;
    document.getElementById('cntEvents').textContent = data.recentEventsCount ?? 0;
    document.getElementById('cntBannedIps').textContent = data.bannedIpCount ?? 0;
    loadExes();

    syncSelectOptions('genChannel', (data.bot.channels || []).map(c => [c.id, c.name]), 'Solo base de datos');
    syncSelectOptions('cfgLogChannel', (data.bot.channels || []).map(c => [c.id, c.name]), 'Desactivado / env var');

    const uniqueProds = [...new Set(['Rob Run', 'Spoofer', 'Emu', ...(data.keys || []).map(k => k.product).filter(Boolean)])];
    syncSelectOptions('productFilter', uniqueProds.map(p => [p, p]), 'Todos los productos');
    const uniquePlans = [...new Set(['Day', 'Week', 'Month', 'LFT', ...(data.keys || []).map(k => k.duration).filter(Boolean)])];
    syncSelectOptions('planFilter', uniquePlans.map(p => [p, p]), 'Todos los planes');

    renderStats();
    renderTable();
    resolveMissingGeos((data.keys || []).map(k => k.lastIp));

    if(activeModalCode){
      const found = (data.keys || []).find(x => x.code === activeModalCode);
      if(found) openModal(activeModalCode); else closeModal();
    }
    if(activeTab === 'activity') loadEvents();
  }catch(e){
    console.error(e);
  }
}

function syncSelectOptions(id, pairs, emptyLabel){
  const el = document.getElementById(id);
  if(!el) return;
  const prev = el.value;
  el.innerHTML = `<option value=''>${esc(emptyLabel)}</option>` +
    pairs.map(([v, l]) => `<option value='${esc(v)}'>${esc(l)}</option>`).join('');
  if([...el.options].some(o => o.value === prev)) el.value = prev;
}

async function resolveMissingGeos(ips){
  const uniq = [...new Set((ips || []).filter(ip => ip && !geoCache[ip] && !pendingGeoFetch.has(ip)))].slice(0, 40);
  if(!uniq.length) return;
  uniq.forEach(ip => pendingGeoFetch.add(ip));
  try{
    const res = await apiPost('/api/panel/geo-batch', { ips: uniq });
    if(res && res.ok && res.geos){
      Object.assign(geoCache, res.geos);
      renderTable();
      if(activeModalCode) openModal(activeModalCode);
      if(activeTab === 'activity') renderEvents();
      if(activeTab === 'bannedips') renderBannedIps();
    }
  }finally{
    uniq.forEach(ip => pendingGeoFetch.delete(ip));
  }
}

function parseHistoryIps(hist){
  if(!hist) return [];
  return hist.split('|').map(part => {
    const t = part.trim();
    const m = t.match(/^([^\s(]+)(?:\s*\(([^)]+)\))?/);
    return m ? { ip: m[1], when: m[2] || '' } : null;
  }).filter(Boolean);
}

function formatGeoCompact(ip){
  if(!ip) return '';
  const g = geoCache[ip];
  if(!g) return `<span class='geo-line muted'>⏳ Resolviendo ubicación...</span>`;
  if(g.isPrivate){
    return `<div class='geo-line'><span class='badge st-info'>🏠 Red local / LAN</span></div>`;
  }
  const loc = [g.city, g.region, g.countryCode || g.country].filter(Boolean).join(', ');
  const flags = [];
  if(g.isProxy) flags.push(`<span class='badge st-banned'>VPN/Proxy</span>`);
  if(g.isHosting) flags.push(`<span class='badge st-unclaimed'>Hosting</span>`);
  const mapsBtn = g.googleMapsUrl
    ? `<a class='maps-link' href='${esc(g.googleMapsUrl)}' target='_blank' rel='noopener noreferrer' title='Abrir ubicación aproximada en Google Maps'>📍 Maps</a>`
    : '';
  const ispTxt = g.isp ? `<span class='muted' title='${esc(g.isp)}'>· ${esc(g.isp.length > 22 ? g.isp.slice(0,22)+'…' : g.isp)}</span>` : '';
  return `<div class='geo-line'>
    <span>${countryFlag(g.countryCode)} <b>${esc(loc || 'Ubicación desconocida')}</b></span>
    ${ispTxt} ${flags.join(' ')} ${mapsBtn}
  </div>`;
}

function discordStatusText(st){
  const map = { Online:'🟢 Discord Online', Idle:'🌙 Ausente', DoNotDisturb:'⛔ No molestar', AFK:'🌙 AFK', Offline:'⚫ Offline', Invisible:'⚫ Invisible' };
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

function clearFilters(){
  document.getElementById('searchInput').value = '';
  document.getElementById('statusFilter').value = '';
  document.getElementById('productFilter').value = '';
  document.getElementById('planFilter').value = '';
  document.getElementById('sortBy').value = 'created_desc';
  quickStatus = '';
  onlineOnly = false;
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

function getFilteredKeys(){
  const q = document.getElementById('searchInput').value.trim().toLowerCase();
  const st = document.getElementById('statusFilter').value;
  const prod = document.getElementById('productFilter').value;
  const plan = document.getElementById('planFilter').value;
  const sort = document.getElementById('sortBy').value;

  const list = (stateData.keys || []).filter(k => {
    if(onlineOnly && !k.isOnline) return false;
    if(st && k.status !== st) return false;
    if(prod && k.product.toLowerCase() !== prod.toLowerCase()) return false;
    if(plan && k.duration.toLowerCase() !== plan.toLowerCase()) return false;
    if(q){
      const du = k.discordUser || {};
      const g = geoCache[k.lastIp] || {};
      const hay = [
        k.code, k.product, k.duration, k.hwid, k.lastIp, k.ipHistory, k.notes,
        k.createdByName, k.claimedByDiscordId, du.username, du.globalName, du.nickname, du.id,
        g.city, g.region, g.country, g.isp
      ].join(' ').toLowerCase();
      if(!hay.includes(q)) return false;
    }
    return true;
  });

  if(sort === 'verified_desc'){
    list.sort((a,b) => (b.lastVerifiedAtUtc || '').localeCompare(a.lastVerifiedAtUtc || ''));
  } else if(sort === 'status'){
    list.sort((a,b) => (a.status || '').localeCompare(b.status || ''));
  } else if(sort === 'product'){
    list.sort((a,b) => (a.product || '').localeCompare(b.product || ''));
  }
  return list;
}

function renderTable(){
  const filtered = getFilteredKeys();
  const body = document.getElementById('keysBody');
  if(!filtered.length){
    body.innerHTML = `<tr><td colspan='9' style='text-align:center;color:#94a3b8;padding:30px'>No hay keys que coincidan con el filtro.</td></tr>`;
    updateBulkBar();
    return;
  }

  body.innerHTML = filtered.map(k => {
    const du = k.discordUser;
    const presClass = du && du.discordStatus ? ('pres-' + du.discordStatus) : '';
    const userHtml = du
      ? `<div class='user-cell'>
           <div class='avatar-wrap'>
             <img src='${esc(du.avatarUrl)}' alt=''>
             ${du.discordStatus && du.discordStatus !== 'disabled' ? `<span class='pres-dot ${esc(presClass)}' title='${esc(du.discordStatus)}'></span>` : ''}
           </div>
           <div class='user-meta'>
             <b>${esc(du.globalName || du.username || du.id)}</b>
             <small>@${esc(du.username || 'desconocido')} · <code style='cursor:pointer;padding:1px 5px' onclick="copyText('${esc(du.id)}')">${esc(du.id)}</code></small>
             <small>${du.inGuild ? (du.hasCustomerRole ? '✅ Customer' : 'En servidor') : 'Fuera del servidor'} · ${du.ticketCount} tkt · ${du.vouchCount} vch</small>
           </div>
         </div>`
      : `<span class='muted'>Sin reclamar</span>`;

    const hwidShort = k.hwid ? (k.hwid.length > 20 ? k.hwid.slice(0,20) + '…' : k.hwid) : '';
    const hwidHtml = k.hwid
      ? `<div style='display:flex;align-items:center;gap:5px'>
           <code title='${esc(k.hwid)}' style='cursor:pointer' onclick="copyText('${esc(k.hwid)}')">${esc(hwidShort)}</code>
           <button class='btn-ghost btn-xs' title='Resetear HWID' onclick="doAction('${esc(k.code)}','reset')">↺</button>
         </div>`
      : `<span class='muted small'>Sin vincular</span>`;

    const banBtn = k.banned
      ? `<button class='btn-green btn-sm' onclick="doAction('${esc(k.code)}','unban')">Desbanear</button>`
      : `<button class='btn-warn btn-sm' onclick="doAction('${esc(k.code)}','ban')">Banear</button>`;

    const dsTxt = du ? discordStatusText(du.discordStatus) : '';
    const connBadge = k.loaderOnline
      ? `<span class='badge st-active'>🟢 Conectado (Loader)</span>`
      : (k.lastVerifiedAtUtc
        ? `<span style='font-size:12px;color:#cbd5e1'>${esc(fmtRel(k.lastVerifiedAtUtc))}</span>`
        : `<span class='muted small'>Sin conexiones</span>`);

    const ipHtml = k.lastIp
      ? `<div style='margin-top:4px;display:flex;align-items:center;gap:5px;flex-wrap:wrap'>
           <code style='cursor:pointer' title='Copiar IP' onclick="copyText('${esc(k.lastIp)}')">${esc(k.lastIp)}</code>
           ${k.ipBanned ? `<span class='badge st-banned'>IP Ban</span>` : ''}
         </div>${formatGeoCompact(k.lastIp)}`
      : `<div class='small muted' style='margin-top:3px'>Sin IP registrada</div>`;

    const dsHtml = dsTxt ? `<span style='font-size:11px;color:#94a3b8;margin-left:6px'>${esc(dsTxt)}</span>` : '';
    const checked = selectedCodes.has(k.code) ? 'checked' : '';

    return `<tr>
      <td><input type='checkbox' ${checked} onchange="toggleRowSelect('${esc(k.code)}',this.checked)" style='width:16px;height:16px;cursor:pointer'></td>
      <td>
        <code style='cursor:pointer' title='Copiar key' onclick="copyText('${esc(k.code)}')">${esc(k.code)}</code>
        ${k.notes ? `<div style='font-size:11px;color:#c4b5fd;margin-top:4px'>📝 ${esc(k.notes)}</div>` : ''}
      </td>
      <td><b>${esc(k.product)}</b><div class='muted small'>Plan: ${esc(k.duration)}</div></td>
      <td>${statusBadge(k)}<div class='small' style='color:#cbd5e1;margin-top:4px'>${esc(k.remainingText)}</div></td>
      <td>${userHtml}</td>
      <td><div>${connBadge}${dsHtml}</div>${ipHtml}</td>
      <td>${hwidHtml}</td>
      <td style='font-size:11px;color:#94a3b8'>
        <div>Creada: ${fmtDate(k.createdAt)}</div>
        <div>Activada: ${fmtDate(k.activatedAtUtc)}</div>
        <div>Último uso: ${fmtDate(k.lastVerifiedAtUtc)}</div>
      </td>
      <td>
        <div class='actions'>
          <button class='btn-sm' onclick="openModal('${esc(k.code)}')">Ver todo</button>
          <button class='btn-ghost btn-sm' onclick="doAction('${esc(k.code)}','add1d')">+1d</button>
          ${banBtn}
          <button class='btn-danger btn-sm' onclick="confirmDelete('${esc(k.code)}')">✕</button>
        </div>
      </td>
    </tr>`;
  }).join('');

  updateBulkBar();
}

function toggleRowSelect(code, on){
  if(on) selectedCodes.add(code); else selectedCodes.delete(code);
  updateBulkBar();
}

function toggleSelectAll(on){
  const visible = getFilteredKeys().map(k => k.code);
  if(on) visible.forEach(c => selectedCodes.add(c));
  else visible.forEach(c => selectedCodes.delete(c));
  renderTable();
}

function clearSelection(){
  selectedCodes.clear();
  document.getElementById('selectAllCb').checked = false;
  renderTable();
}

function updateBulkBar(){
  const bar = document.getElementById('bulkBar');
  document.getElementById('bulkCount').textContent = selectedCodes.size;
  bar.classList.toggle('show', selectedCodes.size > 0);
}

async function runBulk(action){
  const codes = [...selectedCodes];
  if(!codes.length) return;
  if(action === 'delete' && !confirm(`¿Eliminar permanentemente ${codes.length} keys?`)) return;
  if(action === 'ban' && !confirm(`¿Banear ${codes.length} keys?`)) return;
  const res = await apiPost('/api/panel/bulk-action', { keys: codes, action });
  if(!res) return;
  toast(res.message || 'Acción masiva completada');
  selectedCodes.clear();
  document.getElementById('selectAllCb').checked = false;
  await loadData();
}

function searchMembers(inputId, dropId){
  clearTimeout(memberSearchTimers[inputId]);
  const q = document.getElementById(inputId).value.trim();
  const drop = document.getElementById(dropId);
  if(!q || /^\d{17,20}$/.test(q)){ drop.style.display='none'; return; }
  memberSearchTimers[inputId] = setTimeout(async () => {
    const r = await fetch('/api/panel/members?q=' + encodeURIComponent(q), { cache: 'no-store' });
    if(!r.ok) return;
    const data = await r.json();
    const list = data.members || [];
    if(!list.length){ drop.style.display='none'; return; }
    drop.innerHTML = list.map(m => `
      <div class='picker-item' data-id='${esc(m.id)}' data-label='${esc(m.globalName || m.username)}'
           onclick="pickMember('${escJs(inputId)}','${escJs(dropId)}',this.dataset.id,this.dataset.label)">
        <img src='${esc(m.avatarUrl)}' alt=''>
        <div style='min-width:0;flex:1'>
          <b>${esc(m.globalName || m.username)}</b> ${m.hasCustomerRole ? "<span class='badge st-active'>Customer</span>" : ''}
          <small>@${esc(m.username)} · ${esc(m.id)}</small>
        </div>
      </div>`).join('');
    drop.style.display = 'block';
  }, 180);
}

function pickMember(inputId, dropId, id, label){
  document.getElementById(inputId).value = id;
  document.getElementById(dropId).style.display = 'none';
  toast('Usuario seleccionado: ' + label);
}

document.addEventListener('click', e => {
  if(!e.target.closest('.picker-wrap')){
    document.querySelectorAll('.picker-drop').forEach(d => d.style.display = 'none');
  }
});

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
  window._lastGeneratedCodes = res.keys.join('\n');
  box.innerHTML = `<div style='display:flex;justify-content:space-between;align-items:center;gap:10px;flex-wrap:wrap'>
    <div><b>✅ Generadas (${res.keys.length}):</b> ${res.keys.map(c => `<code style='cursor:pointer;margin:2px 4px' onclick="copyText('${escJs(c)}')">${esc(c)}</code>`).join(' ')}</div>
    <button class='btn-ghost btn-xs' onclick="copyText(window._lastGeneratedCodes)">📋 Copiar todas</button>
  </div>`;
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

  const historyEntries = parseHistoryIps(k.ipHistory);
  const allModalIps = [k.lastIp, ...historyEntries.map(h => h.ip)].filter(Boolean);
  resolveMissingGeos(allModalIps);

  const g = k.lastIp ? geoCache[k.lastIp] : null;
  let geoSection = '';
  if(!k.lastIp){
    geoSection = `<p class='muted small'>Todavía no hay ninguna IP registrada para esta key.</p>`;
  } else if(!g){
    geoSection = `<p class='muted small'>⏳ Consultando geolocalización de <code>${esc(k.lastIp)}</code>...</p>`;
  } else if(g.isPrivate){
    geoSection = `<div class='kv'><span>IP</span><span><code>${esc(k.lastIp)}</code></span><span>Tipo</span><span>🏠 Red local / Privada (sin geolocalización pública)</span></div>`;
  } else {
    const coords = (g.latitude != null && g.longitude != null) ? `${g.latitude}, ${g.longitude}` : '—';
    const flags = [];
    if(g.isProxy) flags.push(`<span class='badge st-banned'>⚠ VPN / Proxy detectado</span>`);
    if(g.isHosting) flags.push(`<span class='badge st-unclaimed'>🖥 Datacenter / Hosting</span>`);
    if(g.isMobile) flags.push(`<span class='badge st-info'>📱 Red Móvil</span>`);
    if(!flags.length) flags.push(`<span class='badge st-active'>ISP Residencial</span>`);

    geoSection = `
      <div class='kv'>
        <span>IP Actual</span><span><code style='cursor:pointer' onclick="copyText('${esc(k.lastIp)}')">${esc(k.lastIp)}</code> ${k.ipBanned ? "<span class='badge st-banned'>IP Baneada</span>" : ''}</span>
        <span>País</span><span>${countryFlag(g.countryCode)} <b>${esc(g.country || '—')}</b> (${esc(g.countryCode || '—')})</span>
        <span>Región</span><span>${esc(g.region || '—')}</span>
        <span>Ciudad / CP</span><span><b>${esc(g.city || '—')}</b>${g.district ? ' · ' + esc(g.district) : ''}${g.postal ? ' (CP ' + esc(g.postal) + ')' : ''}</span>
        <span>Coordenadas</span><span><code>${esc(coords)}</code></span>
        <span>ISP / Org</span><span>${esc(g.isp || '—')}${g.org && g.org !== g.isp ? ' · ' + esc(g.org) : ''}</span>
        <span>ASN / Zona</span><span>${esc(g.asn || '—')} · ${esc(g.timezone || '—')}</span>
        <span>Tipo red</span><span>${flags.join(' ')}</span>
      </div>
      <div style='font-size:11px;color:#94a3b8;margin:6px 0 10px'>ℹ Ubicación aproximada por GeoIP (nodo/ciudad del proveedor ISP, no dirección física exacta).</div>
      <div style='display:flex;flex-wrap:wrap;gap:8px'>
        ${g.googleMapsUrl ? `<a class='btn btn-cyan btn-sm' href='${esc(g.googleMapsUrl)}' target='_blank' rel='noopener noreferrer'>📍 Abrir en Google Maps</a>` : ''}
        ${k.ipBanned
          ? `<button class='btn-green btn-sm' onclick="doAction('${esc(k.code)}','unban_ip',{ip:'${esc(k.lastIp)}'})">Desbanear IP</button>`
          : `<button class='btn-warn btn-sm' onclick="doAction('${esc(k.code)}','ban_ip',{ip:'${esc(k.lastIp)}'})">Banear IP</button>`}
      </div>`;
  }

  const histHtml = historyEntries.length
    ? `<div class='ip-hist-list'>${historyEntries.map(h => {
        const hg = geoCache[h.ip];
        const locTxt = hg ? (hg.isPrivate ? 'Red local' : `${countryFlag(hg.countryCode)} ${[hg.city, hg.countryCode].filter(Boolean).join(', ')}`) : '⏳ ...';
        const mapsBtn = hg && hg.googleMapsUrl
          ? `<a class='maps-link' href='${esc(hg.googleMapsUrl)}' target='_blank' rel='noopener noreferrer'>📍 Maps</a>`
          : '';
        return `<div class='ip-hist-item'>
          <div>
            <code style='cursor:pointer' onclick="copyText('${esc(h.ip)}')">${esc(h.ip)}</code>
            <span class='muted' style='margin-left:6px'>${esc(h.when)}</span>
            <div style='margin-top:3px;color:#cbd5e1'>${locTxt}</div>
          </div>
          <div style='display:flex;gap:5px;align-items:center'>
            ${mapsBtn}
            <button class='btn-warn btn-xs' onclick="doAction('${esc(k.code)}','ban_ip',{ip:'${esc(h.ip)}'})">Ban IP</button>
          </div>
        </div>`;
      }).join('')}</div>`
    : `<div class='small muted'>Sin historial previo.</div>`;

  const userSection = du ? `
    <div class='subcard'>
      <h3>Usuario de Discord</h3>
      <div style='display:flex;align-items:center;gap:12px;margin-bottom:12px'>
        <img src='${esc(du.avatarUrl)}' style='width:54px;height:54px;border-radius:50%;object-fit:cover'>
        <div>
          <div style='font-size:16px;font-weight:700'>${esc(du.globalName || du.username)}</div>
          <div class='muted small'>@${esc(du.username)} · <code style='cursor:pointer' onclick="copyText('${esc(du.id)}')">${esc(du.id)}</code></div>
        </div>
      </div>
      <div class='kv'>
        <span>En servidor</span><span>${du.inGuild ? 'Sí (' + esc(du.guildName) + ')' : 'No encontrado en el servidor'}</span>
        <span>Presencia</span><span>${esc(discordStatusText(du.discordStatus) || 'Activa ENABLE_PRESENCE_INTENT')}</span>
        <span>Apodo</span><span>${esc(du.nickname || '—')}</span>
        <span>Rol Customer</span><span>${du.hasCustomerRole ? '✅ Sí' : '❌ No'}</span>
        <span>Cuenta creada</span><span>${fmtDate(du.accountCreatedUtc)}</span>
        <span>Entró al server</span><span>${fmtDate(du.joinedAtUtc)}</span>
        <span>Tickets</span><span>${du.ticketCount} total (${du.openTicketCount} abiertos)</span>
        <span>Vouches</span><span>${du.vouchCount} (${du.avgStars || '—'} ⭐)</span>
      </div>
      <div style='margin-top:8px'>${(du.roles || []).map(r => `<span class='role-pill' style='border-color:${esc(r.color)}'>${esc(r.name)}</span>`).join('') || '<small class="muted">Sin roles cargados</small>'}</div>
      <div style='margin-top:12px;display:flex;flex-wrap:wrap;gap:6px'>
        <button class='btn-ghost btn-sm' onclick="doAction('${esc(k.code)}','sync_role',{grant:${du.hasCustomerRole ? 'false' : 'true'}})">${du.hasCustomerRole ? 'Quitar rol Customer' : 'Dar rol Customer'}</button>
        <button class='btn-cyan btn-sm' onclick="sendKeyDm('${esc(k.code)}')">✉ Enviar Key por DM</button>
        <button class='btn-danger btn-sm' onclick="confirmDiscordBan('${escJs(k.code)}','${escJs(du.username || du.id)}')">🔨 Banear en Discord</button>
      </div>
      <div style='margin-top:12px'><strong class='small' style='color:#c4b5fd'>Todas sus keys (${userOtherKeys.length}):</strong>
        <div style='margin-top:6px;display:flex;flex-wrap:wrap;gap:6px'>${userOtherKeys.map(ok => `<code style='cursor:pointer' onclick="openModal('${esc(ok.code)}')">${esc(ok.code)} (${esc(ok.status)})</code>`).join('')}</div>
      </div>
    </div>`
    : `<div class='subcard'><h3>Usuario de Discord</h3><p class='muted small'>Esta key todavía no ha sido reclamada por ningún usuario de Discord.</p></div>`;

  document.getElementById('modalBody').innerHTML = `
    <div class='detail-grid'>
      <div class='subcard'>
        <h3>Datos de la Licencia</h3>
        <div class='kv'>
          <span>Código</span><span><code style='cursor:pointer' onclick="copyText('${esc(k.code)}')">${esc(k.code)}</code></span>
          <span>Producto</span><span><b>${esc(k.product)}</b> · ${esc(k.duration)}</span>
          <span>Estado</span><span>${statusBadge(k)} (${esc(k.remainingText)})</span>
          <span>HWID</span><span>${k.hwid ? `<code style='cursor:pointer;word-break:break-all' onclick="copyText('${esc(k.hwid)}')">${esc(k.hwid)}</code>` : 'Sin vincular'}</span>
          <span>Creada</span><span>${fmtDate(k.createdAt)} · por ${esc(k.createdByName || (k.createdByDiscordId !== '0' ? k.createdByDiscordId : 'Histórico'))}</span>
          <span>Activada</span><span>${fmtDate(k.activatedAtUtc)}</span>
          <span>Caduca</span><span>${fmtDate(k.expiresAtUtc)}</span>
          <span>Último verify</span><span>${fmtDate(k.lastVerifiedAtUtc)} (${esc(fmtRel(k.lastVerifiedAtUtc))})</span>
          <span>Conexión</span><span>${k.loaderOnline ? '🟢 Conectado en loader ahora' : '⚫ Desconectado'}</span>
          <span>Baneada</span><span>${k.banned ? 'Sí (' + fmtDate(k.bannedAtUtc) + ')' : 'No'}</span>
        </div>
        <div class='row-form'>
          <input id='mDays' type='number' placeholder='Días (+/-)' value='0'>
          <input id='mHours' type='number' placeholder='Horas (+/-)' value='0'>
          <button class='btn-sm' onclick="doAction('${esc(k.code)}','add_time',{days:+document.getElementById('mDays').value,hours:+document.getElementById('mHours').value})">Ajustar tiempo</button>
        </div>
        <div class='row-form picker-wrap'>
          <input id='mAssign' placeholder='Buscar usuario Discord o ID (0 = quitar)' value='${esc(k.claimedByDiscordId !== '0' ? k.claimedByDiscordId : '')}'
                 autocomplete='off' oninput="searchMembers('mAssign','mAssignDrop')">
          <div class='picker-drop' id='mAssignDrop'></div>
          <button class='btn-ghost btn-sm' onclick="doAction('${esc(k.code)}','assign_user',{discordId:document.getElementById('mAssign').value})">Asignar</button>
        </div>
        <div class='row-form'>
          <input id='mNotes' placeholder='Notas internas...' value='${esc(k.notes)}'>
          <button class='btn-ghost btn-sm' onclick="doAction('${esc(k.code)}','update_notes',{notes:document.getElementById('mNotes').value})">Guardar nota</button>
        </div>
        <div style='margin-top:12px;display:flex;flex-wrap:wrap;gap:6px'>
          <button class='btn-ghost btn-sm' onclick="doAction('${esc(k.code)}','reset')">Reset HWID</button>
          <button class='btn-ghost btn-sm' onclick="doAction('${esc(k.code)}','reset_activation')">Reiniciar activación</button>
          ${k.banned ? `<button class='btn-green btn-sm' onclick="doAction('${esc(k.code)}','unban')">Desbanear</button>` : `<button class='btn-warn btn-sm' onclick="doAction('${esc(k.code)}','ban')">Banear Key</button>`}
          <button class='btn-danger btn-sm' onclick="confirmDelete('${esc(k.code)}')">Eliminar</button>
        </div>
      </div>

      <div class='subcard'>
        <h3>📍 Ubicación GeoIP &amp; Historial</h3>
        ${geoSection}
        <div style='margin-top:14px'><strong class='small' style='color:#c4b5fd'>Historial reciente de IPs:</strong></div>
        ${histHtml}
      </div>

      ${userSection}
    </div>`;

  document.getElementById('detailModal').style.display = 'flex';
}

function closeModal(){
  activeModalCode = null;
  document.getElementById('detailModal').style.display = 'none';
}

async function sendKeyDm(code){
  const custom = prompt('Mensaje opcional adicional para enviar por DM junto con la key (deja vacío para mensaje estándar):', '');
  if(custom === null) return;
  await doAction(code, 'dm_user', { message: custom });
}

async function loadEvents(){
  const r = await fetch('/api/panel/events?limit=150', { cache: 'no-store' });
  if(!r.ok) return;
  const data = await r.json();
  eventsData = data.events || [];
  (eventsData || []).forEach(e => { if(e.ip && e.geo) geoCache[e.ip] = e.geo; });
  renderEvents();
  resolveMissingGeos(eventsData.map(e => e.ip));
}

function renderEvents(){
  const tFilter = document.getElementById('evTypeFilter').value;
  const sFilter = document.getElementById('evStatusFilter').value;
  const rows = (eventsData || []).filter(ev => {
    if(tFilter && ev.eventType !== tFilter) return false;
    if(sFilter === 'ok' && !ev.success) return false;
    if(sFilter === 'fail' && ev.success) return false;
    return true;
  });
  const body = document.getElementById('eventsBody');
  if(!rows.length){
    body.innerHTML = `<tr><td colspan='8' style='text-align:center;color:#94a3b8;padding:28px'>No hay eventos registrados todavía.</td></tr>`;
    return;
  }
  body.innerHTML = rows.map(ev => {
    const geo = ev.ip ? geoCache[ev.ip] : null;
    const geoBadge = geo && !geo.isPrivate
      ? `${countryFlag(geo.countryCode)} ${esc([geo.city, geo.countryCode].filter(Boolean).join(', '))} ${geo.googleMapsUrl ? `<a class='maps-link' href='${esc(geo.googleMapsUrl)}' target='_blank' rel='noopener noreferrer'>📍 Maps</a>` : ''}`
      : (geo && geo.isPrivate ? '🏠 LAN' : '');
    return `<tr>
      <td class='small muted'>${fmtDate(ev.timestampUtc)}</td>
      <td><span class='badge st-info'>${esc(ev.eventType)}</span></td>
      <td>${ev.success ? "<span class='badge st-active'>OK</span>" : "<span class='badge st-banned'>FAIL</span>"}</td>
      <td><code style='cursor:pointer' onclick="copyText('${esc(ev.keyCode)}')">${esc(ev.keyCode || '—')}</code></td>
      <td class='small'>${esc(ev.product || '—')}</td>
      <td>${ev.ip ? `<div><code style='cursor:pointer' onclick="copyText('${esc(ev.ip)}')">${esc(ev.ip)}</code></div><div class='geo-line'>${geoBadge}</div>` : '—'}</td>
      <td class='small'>${ev.hwid ? `<code>${esc(ev.hwid.slice(0,16))}</code>` : '—'}</td>
      <td class='small'>${esc(ev.message)}</td>
    </tr>`;
  }).join('');
}

async function loadConnectors(){
  const r = await fetch('/api/panel/connectors', { cache: 'no-store' });
  if(!r.ok) return;
  const data = await r.json();
  stateData.connectors = data;

  const badge = document.getElementById('connGatewayBadge');
  badge.className = 'badge ' + (data.botReady ? 'st-active' : 'st-unclaimed');
  badge.textContent = data.botReady ? `Online · ${data.latencyMs}ms` : 'Conectando...';

  document.getElementById('connStatusKv').innerHTML = `
    <span>Bot Discord</span><span><b>${esc(data.botTag)}</b> (<code>${esc(data.botId)}</code>)</span>
    <span>Presencia</span><span>${data.presenceEnabled ? '✅ ENABLE_PRESENCE_INTENT activo' : '⚠ Desactivado (opcional)'}</span>
    <span>OAuth2 Panel</span><span>${data.oauthConfigured ? '✅ Configurado' : '❌ Falta DISCORD_CLIENT_SECRET'}</span>
    <span>Redirect URI</span><span><code style='cursor:pointer;word-break:break-all' onclick="copyText('${esc(data.callbackUrl)}')">${esc(data.callbackUrl)}</code></span>
    <span>URL Pública</span><span><code style='cursor:pointer' onclick="copyText('${esc(data.publicBaseUrl)}')">${esc(data.publicBaseUrl)}</code></span>
  `;

  document.getElementById('connGuildsList').innerHTML = (data.guilds || []).length
    ? data.guilds.map(g => `<div style='padding:6px 10px;background:rgba(20,23,38,.7);border:1px solid var(--border);border-radius:8px;margin-top:6px'><b>${esc(g.name)}</b> · ID <code>${esc(g.id)}</code> · ${g.memberCount} miembros</div>`).join('')
    : 'Ningún servidor conectado todavía.';

  const s = data.settings || {};
  document.getElementById('cfgLogChannel').value = s.log_channel_id || '';
  document.getElementById('cfgWebhookUrl').value = s.webhook_url || '';
  document.getElementById('cfgCustomerRoleId').value = s.customer_role_id || '1571134904618717244';
  document.getElementById('cfgApiSecret').value = s.api_shared_secret || '';
  document.getElementById('cfgNotifyGen').checked = s.notify_on_generate === 'true';
  document.getElementById('cfgNotifyVerify').checked = s.notify_on_verify === 'true';
  document.getElementById('cfgNotifyHwid').checked = s.notify_on_hwid_mismatch === 'true';
  document.getElementById('cfgNotifyBan').checked = s.notify_on_ban === 'true';
  document.getElementById('cfgAutoRole').checked = s.auto_sync_role_on_assign === 'true';

  document.getElementById('apiEndpointsKv').innerHTML = `
    <span>Verify POST</span><span><code style='cursor:pointer' onclick="copyText('${esc(data.publicBaseUrl)}/api/verify')">${esc(data.publicBaseUrl)}/api/verify</code></span>
    <span>Heartbeat POST</span><span><code style='cursor:pointer' onclick="copyText('${esc(data.publicBaseUrl)}/api/heartbeat')">${esc(data.publicBaseUrl)}/api/heartbeat</code></span>
    <span>Health GET</span><span><code style='cursor:pointer' onclick="copyText('${esc(data.publicBaseUrl)}/health')">${esc(data.publicBaseUrl)}/health</code></span>
  `;
  renderSnippet();
}

function showSnippet(lang, btn){
  currentSnippetLang = lang;
  btn.parentElement.querySelectorAll('.pill-opt').forEach(b => b.classList.remove('selected'));
  btn.classList.add('selected');
  renderSnippet();
}

function renderSnippet(){
  const c = stateData.connectors || {};
  const base = c.publicBaseUrl || location.origin;
  const sec = (c.settings && c.settings.api_shared_secret) ? c.settings.api_shared_secret : '';
  const hdrCurl = sec ? ` \\\n  -H "X-Api-Key: ${sec}"` : '';
  const hdrCs = sec ? `\nclient.DefaultRequestHeaders.Add("X-Api-Key", "${sec}");` : '';
  const hdrCpp = sec ? `L"Content-Type: application/json\\r\\nX-Api-Key: ${sec}\\r\\n"` : `L"Content-Type: application/json\\r\\n"`;

  let txt = '';
  if(currentSnippetLang === 'curl'){
    txt = `curl -X POST "${base}/api/verify" \\\n  -H "Content-Type: application/json"${hdrCurl} \\\n  -d '{"key":"Senza-Day-1234","hwid":"HWID-PC-001","product":"Rob Run"}'`;
  } else if(currentSnippetLang === 'cs'){
    txt = `using var client = new HttpClient();${hdrCs}\nvar payload = new { key = "Senza-Day-1234", hwid = hwid, product = "Rob Run" };\nvar res = await client.PostAsJsonAsync("${base}/api/verify", payload);\nvar json = await res.Content.ReadAsStringAsync();`;
  } else {
    txt = `// WinHTTP / cpr POST -> ${base}/api/verify\n// Headers: ${hdrCpp}\n// Body: {"key":"Senza-Day-1234","hwid":"HWID-PC-001","product":"Rob Run"}`;
  }
  document.getElementById('apiSnippetBox').textContent = txt;
}

async function saveConnectors(){
  const payload = {
    log_channel_id: document.getElementById('cfgLogChannel').value.trim(),
    webhook_url: document.getElementById('cfgWebhookUrl').value.trim(),
    customer_role_id: document.getElementById('cfgCustomerRoleId').value.trim(),
    api_shared_secret: document.getElementById('cfgApiSecret').value.trim(),
    notify_on_generate: document.getElementById('cfgNotifyGen').checked ? 'true' : 'false',
    notify_on_verify: document.getElementById('cfgNotifyVerify').checked ? 'true' : 'false',
    notify_on_hwid_mismatch: document.getElementById('cfgNotifyHwid').checked ? 'true' : 'false',
    notify_on_ban: document.getElementById('cfgNotifyBan').checked ? 'true' : 'false',
    auto_sync_role_on_assign: document.getElementById('cfgAutoRole').checked ? 'true' : 'false'
  };
  const res = await apiPost('/api/panel/connectors', payload);
  if(!res) return;
  toast(res.message || 'Conectores guardados');
  await loadConnectors();
}

async function testConnector(target){
  const res = await apiPost('/api/panel/connectors/test', { target });
  if(!res) return;
  toast(res.message || (res.ok ? 'Prueba enviada' : 'Error al probar conector'));
}

async function simulateVerify(){
  const key = document.getElementById('simKey').value.trim();
  const hwid = document.getElementById('simHwid').value.trim();
  const product = document.getElementById('simProd').value.trim();
  const res = await apiPost('/api/panel/connectors/simulate-verify', { key, hwid, product });
  if(!res) return;
  document.getElementById('simResult').textContent = JSON.stringify(res, null, 2);
}

async function loadBannedIps(){
  const r = await fetch('/api/panel/banned-ips', { cache: 'no-store' });
  if(!r.ok) return;
  const data = await r.json();
  bannedIpsData = data.ips || [];
  bannedIpsData.forEach(x => { if(x.ip && x.geo) geoCache[x.ip] = x.geo; });
  renderBannedIps();
  resolveMissingGeos(bannedIpsData.map(x => x.ip));
}

function renderBannedIps(){
  const body = document.getElementById('bannedIpsBody');
  if(!bannedIpsData.length){
    body.innerHTML = `<tr><td colspan='6' style='text-align:center;color:#94a3b8;padding:28px'>No hay IPs baneadas.</td></tr>`;
    return;
  }
  body.innerHTML = bannedIpsData.map(x => {
    const g = geoCache[x.ip];
    const loc = g ? (g.isPrivate ? '🏠 Red local' : `${countryFlag(g.countryCode)} ${[g.city, g.region, g.country].filter(Boolean).join(', ')}${g.isp ? ' · ' + g.isp : ''}`) : '⏳ Cargando...';
    const maps = g && g.googleMapsUrl
      ? `<a class='maps-link' href='${esc(g.googleMapsUrl)}' target='_blank' rel='noopener noreferrer'>📍 Abrir Google Maps</a>`
      : '—';
    return `<tr>
      <td><code style='cursor:pointer' onclick="copyText('${esc(x.ip)}')">${esc(x.ip)}</code></td>
      <td class='small'>${esc(loc)}</td>
      <td>${maps}</td>
      <td class='small'>${esc(x.reason || '—')}</td>
      <td class='small muted'>${fmtDate(x.bannedAtUtc)}</td>
      <td><button class='btn-green btn-sm' onclick="unbanIpDirect('${esc(x.ip)}')">Desbanear</button></td>
    </tr>`;
  }).join('');
}

async function banIpDirect(){
  const ip = document.getElementById('banIpInput').value.trim();
  const reason = document.getElementById('banIpReason').value.trim();
  if(!ip){ toast('Introduce una IP'); return; }
  const res = await apiPost('/api/panel/banned-ips', { action: 'ban', ip, reason });
  if(!res) return;
  toast(res.message || 'IP baneada');
  document.getElementById('banIpInput').value = '';
  document.getElementById('banIpReason').value = '';
  await loadBannedIps();
  await loadData();
}

async function unbanIpDirect(ip){
  const res = await apiPost('/api/panel/banned-ips', { action: 'unban', ip });
  if(!res) return;
  toast(res.message || 'IP desbaneada');
  await loadBannedIps();
  await loadData();
}

function suggestNextVersion(ver){
  const m = String(ver || '').match(/^(\d+)\.(\d+)\.(\d+)$/);
  return m ? `${m[1]}.${m[2]}.${parseInt(m[3], 10) + 1}` : '';
}

async function loadExes(){
  const body = document.getElementById('exeListBody');
  const r = await fetch('/api/panel/exes', { cache:'no-store' });
  if(r.status === 401){ location.href='/panel'; return; }
  const data = await r.json();
  const cur = data.current;
  const list = data.exes || [];

  const mainBadge = document.getElementById('mainExeBadge');
  const tabBadge = document.getElementById('tabExeBadge');
  const mainUrl = document.getElementById('mainExeUrl');
  if(cur){
    const txt = `Activa: v${cur.version} (${(cur.source || 'r2').toUpperCase()})`;
    if(mainBadge){ mainBadge.className = 'badge st-active'; mainBadge.textContent = txt; }
    if(tabBadge){ tabBadge.className = 'badge st-active'; tabBadge.textContent = txt; }
    if(mainUrl) mainUrl.innerHTML = `<a href='${esc(cur.url)}' target='_blank' rel='noopener noreferrer' style='color:#67e8f9;text-decoration:none'>${esc(cur.url)}</a>`;
    const next = suggestNextVersion(cur.version);
    const qv = document.getElementById('quickExeVersion');
    const tv = document.getElementById('tabExeVersion');
    if(next && qv && !qv.value) qv.placeholder = 'Sugerida: ' + next;
    if(next && tv && !tv.value) tv.placeholder = 'Sugerida: ' + next;
  } else {
    if(mainBadge){ mainBadge.className = 'badge st-unclaimed'; mainBadge.textContent = 'Sin versión publicada'; }
    if(tabBadge){ tabBadge.className = 'badge st-unclaimed'; tabBadge.textContent = 'Sin versión'; }
    if(mainUrl) mainUrl.textContent = '';
  }

  if(!body) return;
  if(!list.length){
    body.innerHTML = "<tr><td colspan='6' style='text-align:center;color:#94a3b8;padding:24px'>No hay exes registrados en SQLite todavía.</td></tr>";
    return;
  }
  body.innerHTML = list.map(x => {
    const ver = x.version || '';
    const isAct = cur && cur.version === ver;
    const sizeTxt = x.size > 0 ? (Math.round(x.size / 1024) + ' KB (DB)') : (x.downloadUrl ? 'R2 URL' : '—');
    return `<tr>
      <td><b>v${esc(ver)}</b> ${isAct ? "<span class='badge st-active'>Activa</span>" : ''}</td>
      <td>${esc(x.fileName || 'senza.exe')}</td>
      <td class='small'>${esc(sizeTxt)}</td>
      <td><code>${esc((x.sha256 || '').slice(0, 16) || 'R2')}</code></td>
      <td class='small muted'>${fmtDate(x.uploadedAtUtc)}</td>
      <td>
        <div class='actions'>
          ${!isAct ? `<button class='btn-cyan btn-xs' onclick="activateExe('${escJs(ver)}')">Activar</button>` : ''}
          <button class='btn-danger btn-xs' onclick="deleteExe('${escJs(ver)}')">Eliminar</button>
        </div>
      </td>
    </tr>`;
  }).join('');
}

function uploadExeUpdate(verId, fileId, msgId, btnId){
  const ver = (document.getElementById(verId).value || '').trim();
  const fileEl = document.getElementById(fileId);
  const file = fileEl.files && fileEl.files[0];
  const msg = document.getElementById(msgId);
  const btn = document.getElementById(btnId);

  if(!ver){ msg.textContent = '⚠ Indica el número de versión (ej: 1.0.8).'; toast('Pon la versión'); return; }
  if(!file){ msg.textContent = '⚠ Selecciona el archivo .exe.'; toast('Selecciona un .exe'); return; }

  const url = `/api/panel/exes/upload?version=${encodeURIComponent(ver)}&filename=${encodeURIComponent(file.name)}`;
  const xhr = new XMLHttpRequest();
  xhr.open('POST', url, true);
  xhr.setRequestHeader('X-CSRF-Token', csrf);
  xhr.setRequestHeader('Content-Type', 'application/octet-stream');

  btn.disabled = true;
  msg.textContent = `Subiendo ${file.name} (${Math.round(file.size / 1024)} KB)... 0%`;

  xhr.upload.onprogress = e => {
    if(e.lengthComputable){
      const pct = Math.round((e.loaded / e.total) * 100);
      msg.textContent = `Subiendo ${file.name}... ${pct}%`;
    }
  };
  xhr.onload = async () => {
    btn.disabled = false;
    try{
      const res = JSON.parse(xhr.responseText || '{}');
      if(xhr.status >= 200 && xhr.status < 300 && res.ok){
        msg.textContent = '✅ ' + (res.message || ('Actualizado a v' + ver));
        toast('Auto-update publicado: v' + ver);
        fileEl.value = '';
        await loadExes();
      } else {
        msg.textContent = '❌ ' + (res.error || 'Error al subir');
        toast(res.error || 'Error al subir');
      }
    }catch{
      msg.textContent = '❌ Respuesta inválida del servidor (HTTP ' + xhr.status + ')';
    }
  };
  xhr.onerror = () => {
    btn.disabled = false;
    msg.textContent = '❌ Error de red al subir el archivo.';
  };
  xhr.send(file);
}

async function activateExe(ver){
  const res = await apiPost('/api/panel/exes/activate', { version: ver });
  if(!res) return;
  toast(res.ok ? ('Versión activa cambiada a v' + ver) : (res.error || 'Error'));
  await loadExes();
}

async function registerExe(){
  const msg = document.getElementById('exeMsg');
  const ver = (document.getElementById('exeVersion').value||'').trim();
  const url = (document.getElementById('exeUrl').value||'').trim();
  if(!ver || !url){ msg.textContent = 'Pon versión y URL de R2.'; return; }
  msg.textContent = 'Registrando...';
  const fname = url.split('/').pop() || 'senza.exe';
  const res = await apiPost('/api/panel/exes/register', { version: ver, filename: fname, downloadUrl: url, size: 0 });
  if(!res) return;
  msg.textContent = res.ok ? ('✓ Registrado v' + ver + ' → ' + url) : ('Error: ' + (res.error||'failed'));
  if(res.ok){ toast('Exe registrado v' + ver); await loadExes(); }
}

async function deleteExe(ver){
  if(!confirm('¿Eliminar la versión v' + ver + '?')) return;
  await apiPost('/api/panel/exes/delete', { version: ver });
  toast('Versión eliminada');
  await loadExes();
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

document.addEventListener('keydown', e => {
  if(e.key === 'Escape' && activeModalCode){ closeModal(); return; }
  const tag = (document.activeElement && document.activeElement.tagName || '').toLowerCase();
  if(tag === 'input' || tag === 'textarea' || tag === 'select') return;
  if(e.key === '/' && activeTab === 'keys'){
    e.preventDefault();
    document.getElementById('searchInput').focus();
  }
});

loadData();
setInterval(() => {
  if(autoRefresh && !activeModalCode && document.visibilityState === 'visible') loadData();
}, 10000);
</script>
</body>
</html>
"""".Replace("__CSRF__", safeCsrf);
        }
    }
}
