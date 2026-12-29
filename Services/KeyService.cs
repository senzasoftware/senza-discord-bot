// KeyService.cs
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using NiceTryBot.Models;

namespace NiceTryBot.Services
{
    public class KeyService
    {
        private const string KeysFrozenSetting = "keys_frozen";
        private const string KeysFrozenAtSetting = "keys_frozen_at_utc";
        public const string KeysFrozenError = "Keys are temporarily stopped for an update. Try again soon.";

        private readonly DatabaseService _db;

        public KeyService(DatabaseService db)
        {
            _db = db;
        }

        public bool AreKeysFrozen()
            => string.Equals(_db.GetSetting(KeysFrozenSetting), "1", StringComparison.Ordinal);

        public string? GetKeysFrozenAtUtc()
            => _db.GetSetting(KeysFrozenAtSetting);

        public void SetKeysFrozen(bool frozen)
        {
            _db.SetSetting(KeysFrozenSetting, frozen ? "1" : "0");
            _db.SetSetting(KeysFrozenAtSetting, frozen ? DateTime.UtcNow.ToString("O") : string.Empty);
        }

        public static TimeSpan? GetDurationLife(string duration)
        {
            return duration.Trim().ToUpperInvariant() switch
            {
                "DAY" => TimeSpan.FromDays(1),
                "3DAYS" or "3DAY" => TimeSpan.FromDays(3),
                "WEEK" => TimeSpan.FromDays(7),
                "MONTH" => TimeSpan.FromDays(30),
                "LFT" => null,
                _ => null
            };
        }

        public string GenerateUniqueCode(string product, string duration)
        {
            bool isTempSpoofer = string.Equals(product.Trim(), "Spoofer", StringComparison.OrdinalIgnoreCase);
            string normalizedDuration = duration.Trim();
            while (true)
            {
                var digits = RandomNumberGenerator.GetInt32(0, 10000).ToString("D4");
                var candidate = isTempSpoofer
                    ? $"Senza-Temp-{digits}"
                    : $"Senza-{normalizedDuration}-{digits}";
                if (!_db.KeyExists(candidate))
                    return candidate;
            }
        }

        public void UpdateKey(Key key)
        {
            _db.UpdateKey(key);
        }

        public Key GenerateKeyWithCode(
            string code,
            string product,
            string duration,
            ulong createdByDiscordId = 0,
            string createdByName = "",
            ulong assignDiscordId = 0,
            string assignUsername = "",
            string assignGlobalName = "",
            string assignAvatarUrl = "",
            string notes = "",
            bool resellerKey = false)
        {
            var key = new Key
            {
                Code = code.Trim(),
                Product = product.Trim(),
                Duration = duration.Trim(),
                HWID = string.Empty,
                CreatedAt = DateTime.UtcNow,
                CreatedByDiscordId = createdByDiscordId,
                CreatedByName = createdByName ?? string.Empty,
                ResellerKey = resellerKey,
                OwnerId = assignDiscordId,
                ClaimedByDiscordId = assignDiscordId,
                ClaimedByUsername = assignUsername ?? string.Empty,
                ClaimedByGlobalName = assignGlobalName ?? string.Empty,
                ClaimedByAvatarUrl = assignAvatarUrl ?? string.Empty,
                Notes = notes ?? string.Empty
            };
            _db.AddKey(key);
            return key;
        }

        public bool BanKey(string code, out ulong claimedUserId)
            => SetKeyBanned(code, true, out claimedUserId);

        public bool SetKeyBanned(string code, bool banned, out ulong claimedUserId)
        {
            claimedUserId = 0;
            var key = _db.GetKey(code.Trim());
            if (key == null) return false;
            claimedUserId = key.ClaimedByDiscordId != 0 ? key.ClaimedByDiscordId : key.OwnerId;
            key.Banned = banned;
            key.BannedAtUtc = banned ? DateTime.UtcNow : null;
            _db.UpdateKey(key);
            return true;
        }

        public bool DeleteKey(string code, out ulong claimedUserId)
        {
            claimedUserId = 0;
            var key = _db.GetKey(code.Trim());
            if (key == null) return false;
            claimedUserId = key.ClaimedByDiscordId != 0 ? key.ClaimedByDiscordId : key.OwnerId;
            _db.RemoveKey(key);
            return true;
        }

        public Key? GetKeyInfo(string code)
            => _db.GetKey(code.Trim());

        public List<Key> GetAllKeys()
            => _db.GetAllKeys();

        public List<Key> GetKeysByUser(ulong discordUserId)
            => _db.GetKeysByUser(discordUserId);

        public bool ResetHWID(string code)
        {
            var key = _db.GetKey(code.Trim());
            if (key == null) return false;
            key.HWID = string.Empty;
            _db.UpdateKey(key);
            return true;
        }

        public bool ResetActivation(string code)
        {
            var key = _db.GetKey(code.Trim());
            if (key == null) return false;
            key.ActivatedAtUtc = null;
            _db.UpdateKey(key);
            return true;
        }

        public bool SetCustomer(string code, ulong discordId, string username, string globalName, string avatarUrl)
        {
            var key = _db.GetKey(code.Trim());
            if (key == null) return false;
            key.ClaimedByDiscordId = discordId;
            key.OwnerId = discordId;
            key.ClaimedByUsername = discordId == 0 ? string.Empty : (username ?? string.Empty);
            key.ClaimedByGlobalName = discordId == 0 ? string.Empty : (globalName ?? string.Empty);
            key.ClaimedByAvatarUrl = discordId == 0 ? string.Empty : (avatarUrl ?? string.Empty);
            _db.UpdateKey(key);
            return true;
        }

        // Admin panel toggle for keys minted before the reseller flag existed, or to
        // revoke the bypass on a specific key without regenerating it.
        public bool SetResellerKey(string code, bool resellerKey)
        {
            var key = _db.GetKey(code.Trim());
            if (key == null) return false;
            key.ResellerKey = resellerKey;
            _db.UpdateKey(key);
            return true;
        }

        public bool UpdateNotes(string code, string notes)
        {
            var key = _db.GetKey(code.Trim());
            if (key == null) return false;
            key.Notes = notes ?? string.Empty;
            _db.UpdateKey(key);
            return true;
        }

        public bool AddTime(string code, int days, int hours, out string message)
        {
            var key = _db.GetKey(code.Trim());
            if (key == null)
            {
                message = "Key not found. / Key no encontrada.";
                return false;
            }
            if (string.Equals(key.Duration, "LFT", StringComparison.OrdinalIgnoreCase))
            {
                message = "Key is already Lifetime. / La key ya es Lifetime.";
                return false;
            }
            if (days == 0 && hours == 0)
            {
                message = "Specify days or hours != 0. / Indica días u horas distintos de 0.";
                return false;
            }

            if (key.ActivatedAtUtc == null)
            {
                key.ActivatedAtUtc = DateTime.UtcNow;
            }
            key.ActivatedAtUtc = key.ActivatedAtUtc.Value.AddDays(days).AddHours(hours);
            _db.UpdateKey(key);
            message = $"Updated time by **{days}d {hours}h** on `{key.Code}` ✅";
            return true;
        }

        public bool IsIpBanned(string ip) => _db.IsIpBanned(ip);
        public void BanIp(string ip, string reason = "") => _db.BanIp(ip, reason);
        public void UnbanIp(string ip) => _db.UnbanIp(ip);
        public HashSet<string> GetBannedIps() => _db.GetBannedIps();

        private static void RecordIpTelemetry(Key key, string? clientIp)
        {
            key.LastVerifiedAtUtc = DateTime.UtcNow;
            if (string.IsNullOrWhiteSpace(clientIp)) return;

            var ip = clientIp.Trim();
            key.LastIp = ip;

            var stamp = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm");
            var entries = (key.IpHistory ?? string.Empty)
                .Split('|', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => !s.StartsWith(ip + " ", StringComparison.OrdinalIgnoreCase) && !string.Equals(s, ip, StringComparison.OrdinalIgnoreCase))
                .ToList();
            entries.Insert(0, $"{ip} ({stamp})");
            if (entries.Count > 10) entries = entries.Take(10).ToList();
            key.IpHistory = string.Join(" | ", entries);
        }

        public bool VerifyAndBindHwid(string code, string hwid, string? expectedProduct, out string error, out Key? outKey, string? clientIp = null)
        {
            error = string.Empty;
            outKey = null;
            if (AreKeysFrozen())
            {
                error = KeysFrozenError;
                return false;
            }
            if (!string.IsNullOrWhiteSpace(clientIp) && _db.IsIpBanned(clientIp))
            {
                error = "Access denied (IP banned).";
                return false;
            }
            if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(hwid))
            {
                error = "Missing key or HWID.";
                return false;
            }

            var key = _db.GetKey(code.Trim());
            if (key == null)
            {
                error = "Invalid key.";
                return false;
            }
            if (key.Banned)
            {
                RecordIpTelemetry(key, clientIp);
                _db.UpdateKey(key);
                error = "Key is banned.";
                return false;
            }
            // Admin/bot-generated keys must be claimed by a Discord account through
            // the Customer role flow. Reseller-panel keys validate directly: their
            // buyers don't have to claim the role in the Discord server.
            if (key.ClaimedByDiscordId == 0 && !key.ResellerKey)
            {
                RecordIpTelemetry(key, clientIp);
                _db.UpdateKey(key);
                error = "Key valid, but need customer role.";
                return false;
            }
            if (!string.IsNullOrWhiteSpace(expectedProduct) &&
                !string.Equals(key.Product, expectedProduct, StringComparison.OrdinalIgnoreCase))
            {
                error = $"Key is for {key.Product}, not {expectedProduct}.";
                return false;
            }

            if (key.ActivatedAtUtc == null)
            {
                key.ActivatedAtUtc = DateTime.UtcNow;
            }

            TimeSpan? life = GetDurationLife(key.Duration);
            if (life.HasValue && DateTime.UtcNow > key.ActivatedAtUtc.Value + life.Value)
            {
                RecordIpTelemetry(key, clientIp);
                _db.UpdateKey(key);
                error = "Key has expired.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(key.HWID))
            {
                key.HWID = hwid.Trim();
            }
            else if (!string.Equals(key.HWID, hwid.Trim(), StringComparison.Ordinal))
            {
                RecordIpTelemetry(key, clientIp);
                _db.UpdateKey(key);
                error = "HWID mismatch (key locked to another PC).";
                return false;
            }

            RecordIpTelemetry(key, clientIp);
            _db.UpdateKey(key);

            outKey = key;
            return true;
        }

        public bool RecordHeartbeat(string code, string hwid, string? clientIp, out string error)
        {
            error = string.Empty;
            if (AreKeysFrozen())
            {
                error = KeysFrozenError;
                return false;
            }
            if (!string.IsNullOrWhiteSpace(clientIp) && _db.IsIpBanned(clientIp))
            {
                error = "Access denied (IP banned).";
                return false;
            }
            var key = _db.GetKey(code.Trim());
            if (key == null || key.Banned)
            {
                error = "Key invalid or banned.";
                return false;
            }
            if (!string.IsNullOrWhiteSpace(key.HWID) &&
                !string.Equals(key.HWID, hwid.Trim(), StringComparison.Ordinal))
            {
                error = "HWID mismatch.";
                return false;
            }
            TimeSpan? life = GetDurationLife(key.Duration);
            if (life.HasValue && key.ActivatedAtUtc.HasValue && DateTime.UtcNow > key.ActivatedAtUtc.Value + life.Value)
            {
                error = "Key has expired.";
                return false;
            }

            RecordIpTelemetry(key, clientIp);
            _db.UpdateKey(key);
            return true;
        }
    }
}
