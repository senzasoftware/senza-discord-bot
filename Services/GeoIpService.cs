using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Tasks;

namespace NiceTryBot.Services
{
    public sealed record IpGeoInfo(
        string Ip,
        bool Success,
        bool IsPrivate,
        string Country,
        string CountryCode,
        string Region,
        string City,
        string District,
        string Postal,
        double? Latitude,
        double? Longitude,
        string Timezone,
        string Isp,
        string Org,
        string Asn,
        bool IsProxy,
        bool IsHosting,
        bool IsMobile,
        string GoogleMapsUrl,
        string Provider,
        DateTime CachedAtUtc,
        string Error);

    public class GeoIpService
    {
        private static readonly TimeSpan SuccessCacheTtl = TimeSpan.FromHours(24);
        private static readonly TimeSpan ErrorCacheTtl = TimeSpan.FromMinutes(10);
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(6) };

        private readonly ConcurrentDictionary<string, IpGeoInfo> _cache = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, Task<IpGeoInfo>> _inflight = new(StringComparer.OrdinalIgnoreCase);

        public static string NormalizeIp(string? rawIp)
        {
            if (string.IsNullOrWhiteSpace(rawIp)) return string.Empty;
            var s = rawIp.Trim();

            if (s.StartsWith("[") && s.Contains(']'))
            {
                var end = s.IndexOf(']');
                s = s.Substring(1, end - 1);
            }
            else if (s.Count(c => c == ':') == 1)
            {
                s = s.Split(':')[0];
            }

            if (!IPAddress.TryParse(s, out var addr))
                return string.Empty;

            if (addr.IsIPv4MappedToIPv6)
                addr = addr.MapToIPv4();

            return addr.ToString();
        }

        public static bool IsPrivateOrReserved(IPAddress addr)
        {
            if (addr.IsIPv4MappedToIPv6)
                addr = addr.MapToIPv4();

            if (IPAddress.IsLoopback(addr)) return true;

            if (addr.AddressFamily == AddressFamily.InterNetwork)
            {
                var b = addr.GetAddressBytes();
                if (b[0] == 10) return true;
                if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
                if (b[0] == 192 && b[1] == 168) return true;
                if (b[0] == 127) return true;
                if (b[0] == 169 && b[1] == 254) return true;
                if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true;
                if (b[0] == 0) return true;
                if (b[0] >= 224) return true;
                return false;
            }

            if (addr.AddressFamily == AddressFamily.InterNetworkV6)
            {
                if (addr.Equals(IPAddress.IPv6None) || addr.Equals(IPAddress.IPv6Any)) return true;
                if (addr.IsIPv6LinkLocal || addr.IsIPv6SiteLocal || addr.IsIPv6Multicast) return true;
                var b = addr.GetAddressBytes();
                if ((b[0] & 0xFE) == 0xFC) return true; // fc00::/7 ULA
                return false;
            }

            return true;
        }

        public IpGeoInfo? TryGetCached(string? rawIp)
        {
            var ip = NormalizeIp(rawIp);
            if (string.IsNullOrEmpty(ip)) return null;

            if (_cache.TryGetValue(ip, out var cached))
            {
                var ttl = cached.Success ? SuccessCacheTtl : ErrorCacheTtl;
                if (DateTime.UtcNow - cached.CachedAtUtc < ttl)
                    return cached;
            }
            return null;
        }

        public Task<IpGeoInfo> LookupAsync(string? rawIp)
        {
            var ip = NormalizeIp(rawIp);
            if (string.IsNullOrEmpty(ip))
            {
                return Task.FromResult(new IpGeoInfo(
                    rawIp?.Trim() ?? string.Empty,
                    false,
                    false,
                    "", "", "", "", "", "",
                    null, null, "", "", "", "",
                    false, false, false,
                    "",
                    "none",
                    DateTime.UtcNow,
                    "IP inválida"));
            }

            var cached = TryGetCached(ip);
            if (cached != null) return Task.FromResult(cached);

            if (IPAddress.TryParse(ip, out var parsed) && IsPrivateOrReserved(parsed))
            {
                var priv = new IpGeoInfo(
                    ip,
                    true,
                    true,
                    "Red local / Privada",
                    "LOCAL",
                    "",
                    "Localhost / LAN",
                    "", "",
                    null, null, "", "Red privada", "", "",
                    false, false, false,
                    "",
                    "local",
                    DateTime.UtcNow,
                    "");
                _cache[ip] = priv;
                return Task.FromResult(priv);
            }

            return _inflight.GetOrAdd(ip, key => FetchAndCacheAsync(key));
        }

        public void WarmInBackground(IEnumerable<string?> rawIps, int maxToWarm = 12)
        {
            var targets = rawIps
                .Select(NormalizeIp)
                .Where(ip => !string.IsNullOrEmpty(ip) && TryGetCached(ip) == null)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(maxToWarm)
                .ToList();

            if (targets.Count == 0) return;

            _ = Task.Run(async () =>
            {
                foreach (var ip in targets)
                {
                    try
                    {
                        await LookupAsync(ip);
                        await Task.Delay(120);
                    }
                    catch { }
                }
            });
        }

        private async Task<IpGeoInfo> FetchAndCacheAsync(string ip)
        {
            try
            {
                var result = await QueryIpApiComAsync(ip) ?? await QueryIpWhoIsAsync(ip);
                if (result == null)
                {
                    result = new IpGeoInfo(
                        ip,
                        false,
                        false,
                        "", "", "", "", "", "",
                        null, null, "", "", "", "",
                        false, false, false,
                        $"https://www.google.com/maps/search/{Uri.EscapeDataString(ip)}",
                        "unavailable",
                        DateTime.UtcNow,
                        "No se pudo consultar el proveedor GeoIP");
                }
                _cache[ip] = result;
                return result;
            }
            finally
            {
                _inflight.TryRemove(ip, out _);
            }
        }

        private static string BuildMapsUrl(double? lat, double? lon, string city, string region, string country)
        {
            if (lat.HasValue && lon.HasValue)
            {
                var latStr = lat.Value.ToString("0.######", CultureInfo.InvariantCulture);
                var lonStr = lon.Value.ToString("0.######", CultureInfo.InvariantCulture);
                return $"https://www.google.com/maps?q={latStr},{lonStr}";
            }

            var parts = new[] { city, region, country }.Where(s => !string.IsNullOrWhiteSpace(s));
            var q = string.Join(", ", parts);
            return string.IsNullOrWhiteSpace(q)
                ? string.Empty
                : $"https://www.google.com/maps/search/?api=1&query={Uri.EscapeDataString(q)}";
        }

        private static async Task<IpGeoInfo?> QueryIpApiComAsync(string ip)
        {
            try
            {
                var url = $"http://ip-api.com/json/{Uri.EscapeDataString(ip)}?fields=status,message,country,countryCode,regionName,city,district,zip,lat,lon,timezone,isp,org,as,mobile,proxy,hosting,query";
                using var res = await Http.GetAsync(url);
                if (!res.IsSuccessStatusCode) return null;
                var json = await res.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);
                var r = doc.RootElement;

                var status = r.TryGetProperty("status", out var stEl) ? stEl.GetString() : null;
                if (!string.Equals(status, "success", StringComparison.OrdinalIgnoreCase))
                    return null;

                string Str(string name) => r.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? (el.GetString() ?? "") : "";
                bool Flag(string name) => r.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.True;
                double? Num(string name) => r.TryGetProperty(name, out var el) && el.TryGetDouble(out var v) ? v : null;

                var country = Str("country");
                var countryCode = Str("countryCode");
                var region = Str("regionName");
                var city = Str("city");
                var district = Str("district");
                var postal = Str("zip");
                var lat = Num("lat");
                var lon = Num("lon");

                return new IpGeoInfo(
                    ip,
                    true,
                    false,
                    country,
                    countryCode,
                    region,
                    city,
                    district,
                    postal,
                    lat,
                    lon,
                    Str("timezone"),
                    Str("isp"),
                    Str("org"),
                    Str("as"),
                    Flag("proxy"),
                    Flag("hosting"),
                    Flag("mobile"),
                    BuildMapsUrl(lat, lon, city, region, country),
                    "ip-api.com",
                    DateTime.UtcNow,
                    "");
            }
            catch
            {
                return null;
            }
        }

        private static async Task<IpGeoInfo?> QueryIpWhoIsAsync(string ip)
        {
            try
            {
                var url = $"https://ipwho.is/{Uri.EscapeDataString(ip)}";
                using var res = await Http.GetAsync(url);
                if (!res.IsSuccessStatusCode) return null;
                var json = await res.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);
                var r = doc.RootElement;

                if (r.TryGetProperty("success", out var okEl) && okEl.ValueKind == JsonValueKind.False)
                    return null;

                string Str(string name) => r.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? (el.GetString() ?? "") : "";
                double? Num(string name) => r.TryGetProperty(name, out var el) && el.TryGetDouble(out var v) ? v : null;

                var country = Str("country");
                var countryCode = Str("country_code");
                var region = Str("region");
                var city = Str("city");
                var postal = Str("postal");
                var lat = Num("latitude");
                var lon = Num("longitude");

                string tz = "";
                if (r.TryGetProperty("timezone", out var tzObj) && tzObj.ValueKind == JsonValueKind.Object &&
                    tzObj.TryGetProperty("id", out var tzId) && tzId.ValueKind == JsonValueKind.String)
                {
                    tz = tzId.GetString() ?? "";
                }

                string isp = "", org = "", asn = "";
                if (r.TryGetProperty("connection", out var connObj) && connObj.ValueKind == JsonValueKind.Object)
                {
                    if (connObj.TryGetProperty("isp", out var ispEl) && ispEl.ValueKind == JsonValueKind.String) isp = ispEl.GetString() ?? "";
                    if (connObj.TryGetProperty("org", out var orgEl) && orgEl.ValueKind == JsonValueKind.String) org = orgEl.GetString() ?? "";
                    if (connObj.TryGetProperty("asn", out var asnEl)) asn = asnEl.ToString();
                }

                return new IpGeoInfo(
                    ip,
                    true,
                    false,
                    country,
                    countryCode,
                    region,
                    city,
                    "",
                    postal,
                    lat,
                    lon,
                    tz,
                    isp,
                    org,
                    string.IsNullOrWhiteSpace(asn) ? "" : $"AS{asn}",
                    false,
                    false,
                    false,
                    BuildMapsUrl(lat, lon, city, region, country),
                    "ipwho.is",
                    DateTime.UtcNow,
                    "");
            }
            catch
            {
                return null;
            }
        }
    }
}
