// KeyService.cs
using System;
using NiceTryBot.Models;

namespace NiceTryBot.Services
{
    public class KeyService
    {
        private readonly DatabaseService _db;

        public KeyService(DatabaseService db)
        {
            _db = db;
        }

        public void UpdateKey(Key key)
        {
            _db.UpdateKey(key);
        }

        public Key GenerateKeyWithCode(string code, string product, string duration)
        {
            var key = new Key
            {
                Code = code,
                Product = product,
                Duration = duration,
                HWID = string.Empty,
                CreatedAt = DateTime.UtcNow
            };
            _db.AddKey(key);
            return key;
        }

        public bool BanKey(string code, out ulong claimedUserId)
        {
            claimedUserId = 0;
            var key = _db.GetKey(code.Trim());
            if (key == null) return false;
            claimedUserId = key.ClaimedByDiscordId != 0 ? key.ClaimedByDiscordId : key.OwnerId;
            _db.RemoveKey(key);
            return true;
        }

        public Key? GetKeyInfo(string code)
            => _db.GetKey(code);

        public System.Collections.Generic.List<Key> GetAllKeys()
            => _db.GetAllKeys();

        public System.Collections.Generic.List<Key> GetKeysByUser(ulong discordUserId)
            => _db.GetKeysByUser(discordUserId);

        public bool ResetHWID(string code)
        {
            var key = _db.GetKey(code);
            if (key == null) return false;
            key.HWID = string.Empty;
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
            if (days <= 0 && hours <= 0)
            {
                message = "Specify days or hours > 0. / Indica días u horas > 0.";
                return false;
            }

            if (key.ActivatedAtUtc == null)
            {
                key.ActivatedAtUtc = DateTime.UtcNow;
            }
            key.ActivatedAtUtc = key.ActivatedAtUtc.Value.AddDays(days).AddHours(hours);
            _db.UpdateKey(key);
            message = $"Added **{days}d {hours}h** to `{key.Code}` ✅";
            return true;
        }

        public bool VerifyAndBindHwid(string code, string hwid, string? expectedProduct, out string error, out Key? outKey)
        {
            error = string.Empty;
            outKey = null;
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
                error = "Key is banned.";
                return false;
            }
            if (key.ClaimedByDiscordId == 0)
            {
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

            TimeSpan? life = key.Duration.ToUpperInvariant() switch
            {
                "DAY" => TimeSpan.FromDays(1),
                "WEEK" => TimeSpan.FromDays(7),
                "MONTH" => TimeSpan.FromDays(30),
                "LFT" => null,
                _ => null
            };
            if (life.HasValue && DateTime.UtcNow > key.ActivatedAtUtc.Value + life.Value)
            {
                error = "Key has expired.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(key.HWID))
            {
                key.HWID = hwid.Trim();
                _db.UpdateKey(key);
            }
            else if (!string.Equals(key.HWID, hwid.Trim(), StringComparison.Ordinal))
            {
                error = "HWID mismatch (key locked to another PC).";
                return false;
            }
            else
            {
                _db.UpdateKey(key);
            }

            outKey = key;
            return true;
        }
    }
}
