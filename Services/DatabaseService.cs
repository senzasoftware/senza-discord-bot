// DatabaseService.cs
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NiceTryBot.Models;

namespace NiceTryBot.Services
{
    public class DatabaseService
    {
        private readonly DatabaseContext _context;
        private readonly object _dbLock = new();

        public DatabaseService()
        {
            _context = new DatabaseContext();
            _context.Database.EnsureCreated();
            EnsureExtraTables();
        }

        private void EnsureExtraTables()
        {
            _context.Database.ExecuteSqlRaw(@"
                CREATE TABLE IF NOT EXISTS Vouches (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    UserId INTEGER NOT NULL,
                    Username TEXT NOT NULL,
                    Stars INTEGER NOT NULL,
                    Message TEXT NOT NULL,
                    IsAnonymous INTEGER NOT NULL,
                    AnonymousCode TEXT NULL,
                    ImageUrl TEXT NULL,
                    ChannelId INTEGER NOT NULL,
                    MessageId INTEGER NOT NULL,
                    CreatedAtUtc TEXT NOT NULL
                );");

            _context.Database.ExecuteSqlRaw(@"
                CREATE TABLE IF NOT EXISTS Tickets (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    GuildId INTEGER NOT NULL,
                    ChannelId INTEGER NOT NULL,
                    UserId INTEGER NOT NULL,
                    Subject TEXT NOT NULL,
                    IsOpen INTEGER NOT NULL,
                    ClaimedByUserId INTEGER NULL,
                    CreatedAtUtc TEXT NOT NULL,
                    ClosedAtUtc TEXT NULL
                );");

            string[] alterStatements =
            {
                "ALTER TABLE Keys ADD COLUMN ClaimedByDiscordId INTEGER NOT NULL DEFAULT 0;",
                "ALTER TABLE Keys ADD COLUMN ActivatedAtUtc TEXT NULL;",
                "ALTER TABLE Keys ADD COLUMN CreatedByDiscordId INTEGER NOT NULL DEFAULT 0;",
                "ALTER TABLE Keys ADD COLUMN CreatedByName TEXT NOT NULL DEFAULT '';",
                "ALTER TABLE Keys ADD COLUMN ClaimedByUsername TEXT NOT NULL DEFAULT '';",
                "ALTER TABLE Keys ADD COLUMN ClaimedByGlobalName TEXT NOT NULL DEFAULT '';",
                "ALTER TABLE Keys ADD COLUMN ClaimedByAvatarUrl TEXT NOT NULL DEFAULT '';",
                "ALTER TABLE Keys ADD COLUMN Notes TEXT NOT NULL DEFAULT '';",
                "ALTER TABLE Keys ADD COLUMN BannedAtUtc TEXT NULL;",
                "ALTER TABLE Keys ADD COLUMN LastVerifiedAtUtc TEXT NULL;",
                "ALTER TABLE Keys ADD COLUMN LastIp TEXT NOT NULL DEFAULT '';",
                "ALTER TABLE Keys ADD COLUMN IpHistory TEXT NOT NULL DEFAULT '';"
            };

            _context.Database.ExecuteSqlRaw(@"
                CREATE TABLE IF NOT EXISTS BannedIps (
                    Ip TEXT PRIMARY KEY,
                    Reason TEXT NOT NULL DEFAULT '',
                    BannedAtUtc TEXT NOT NULL
                );");

            _context.Database.ExecuteSqlRaw(@"
                CREATE TABLE IF NOT EXISTS PanelSettings (
                    SettingKey TEXT PRIMARY KEY,
                    SettingValue TEXT NOT NULL DEFAULT '',
                    UpdatedAtUtc TEXT NOT NULL
                );");

            _context.Database.ExecuteSqlRaw(@"
                CREATE TABLE IF NOT EXISTS VerifyEvents (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    TimestampUtc TEXT NOT NULL,
                    EventType TEXT NOT NULL,
                    KeyCode TEXT NOT NULL,
                    Product TEXT NOT NULL,
                    Hwid TEXT NOT NULL,
                    Ip TEXT NOT NULL,
                    Success INTEGER NOT NULL,
                    Message TEXT NOT NULL
                );");

            _context.Database.ExecuteSqlRaw(@"
                CREATE TABLE IF NOT EXISTS AppExes (
                    Version TEXT PRIMARY KEY,
                    FileName TEXT NOT NULL DEFAULT 'senza.exe',
                    Sha256 TEXT NOT NULL DEFAULT '',
                    Bytes BLOB NULL,
                    DownloadUrl TEXT NULL,
                    UploadedAtUtc TEXT NOT NULL
                );");

            foreach (var sql in alterStatements)
            {
                try { _context.Database.ExecuteSqlRaw(sql); } catch { }
            }
        }

        public void AddKey(Key key)
        {
            lock (_dbLock)
            {
                _context.Keys.Add(key);
                _context.SaveChanges();
            }
        }

        public Key? GetKey(string code)
        {
            lock (_dbLock)
            {
                return _context.Keys.FirstOrDefault(k => k.Code == code);
            }
        }

        public List<Key> GetAllKeys()
        {
            lock (_dbLock)
            {
                return _context.Keys.OrderByDescending(k => k.CreatedAt).ToList();
            }
        }

        public List<Key> GetKeysByUser(ulong discordUserId)
        {
            lock (_dbLock)
            {
                return _context.Keys
                    .Where(k => k.ClaimedByDiscordId == discordUserId || k.OwnerId == discordUserId)
                    .ToList();
            }
        }

        public void RemoveKey(Key key)
        {
            lock (_dbLock)
            {
                _context.Keys.Remove(key);
                _context.SaveChanges();
            }
        }

        public void UpdateKey(Key key)
        {
            lock (_dbLock)
            {
                _context.Keys.Update(key);
                _context.SaveChanges();
            }
        }

        public bool KeyExists(string code)
        {
            lock (_dbLock)
            {
                return _context.Keys.Any(k => k.Code == code);
            }
        }

        public void AddVouch(VouchRecord record)
        {
            lock (_dbLock)
            {
                _context.Vouches.Add(record);
                _context.SaveChanges();
            }
        }

        public List<VouchRecord> GetAllVouches()
        {
            lock (_dbLock)
            {
                return _context.Vouches.OrderByDescending(v => v.Id).ToList();
            }
        }

        public List<TicketRecord> GetAllTickets()
        {
            lock (_dbLock)
            {
                return _context.Tickets.OrderByDescending(t => t.Id).ToList();
            }
        }

        public TicketRecord? GetOpenTicketBySubject(ulong guildId, ulong userId, string subject)
        {
            lock (_dbLock)
            {
                return _context.Tickets.FirstOrDefault(t =>
                    t.GuildId == guildId &&
                    t.UserId == userId &&
                    t.Subject == subject &&
                    t.IsOpen);
            }
        }

        public List<TicketRecord> GetUserTickets(ulong guildId, ulong userId)
        {
            lock (_dbLock)
            {
                return _context.Tickets
                    .Where(t => t.GuildId == guildId && t.UserId == userId)
                    .OrderByDescending(t => t.Id)
                    .ToList();
            }
        }

        public List<TicketRecord> GetOpenTickets(ulong guildId)
        {
            lock (_dbLock)
            {
                return _context.Tickets
                    .Where(t => t.GuildId == guildId && t.IsOpen)
                    .ToList();
            }
        }

        public int CloseAllOpenTickets(ulong guildId)
        {
            lock (_dbLock)
            {
                var open = _context.Tickets
                    .Where(t => t.GuildId == guildId && t.IsOpen)
                    .ToList();
                var now = DateTime.UtcNow;
                foreach (var ticket in open)
                {
                    ticket.IsOpen = false;
                    ticket.ClosedAtUtc = now;
                }
                if (open.Count > 0)
                    _context.SaveChanges();
                return open.Count;
            }
        }

        public TicketRecord? GetTicketByChannel(ulong channelId)
        {
            lock (_dbLock)
            {
                return _context.Tickets.FirstOrDefault(t => t.ChannelId == channelId && t.IsOpen);
            }
        }

        public void AddTicket(TicketRecord ticket)
        {
            lock (_dbLock)
            {
                _context.Tickets.Add(ticket);
                _context.SaveChanges();
            }
        }

        public void UpdateTicket(TicketRecord ticket)
        {
            lock (_dbLock)
            {
                _context.Tickets.Update(ticket);
                _context.SaveChanges();
            }
        }

        public (int imported, int skipped, int importedVouches, int importedTickets) ImportKeysFromSqliteBytes(byte[] dbBytes)
        {
            if (dbBytes.Length < 100 || dbBytes.Length > 25 * 1024 * 1024)
                throw new InvalidOperationException("Invalid SQLite file size.");

            var header = System.Text.Encoding.ASCII.GetString(dbBytes, 0, 16);
            if (!string.Equals(header, "SQLite format 3\0", StringComparison.Ordinal))
                throw new InvalidOperationException("File is not a valid SQLite 3 database.");

            var tempPath = Path.Combine(Path.GetTempPath(), $"ntb_import_{Guid.NewGuid():N}.db");
            try
            {
                File.WriteAllBytes(tempPath, dbBytes);
                var incoming = new List<Key>();
                var incomingVouches = new List<VouchRecord>();
                var incomingTickets = new List<TicketRecord>();

                using (var src = new SqliteConnection($"Data Source={tempPath};Mode=ReadOnly"))
                {
                    src.Open();
                    HashSet<string> GetCols(string table)
                    {
                        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        using var pragma = src.CreateCommand();
                        pragma.CommandText = $"PRAGMA table_info({table});";
                        using var pr = pragma.ExecuteReader();
                        while (pr.Read()) set.Add(pr.GetString(1));
                        return set;
                    }

                    var cols = GetCols("Keys");
                    if (!cols.Contains("Code"))
                        throw new InvalidOperationException("No Keys table found in uploaded database.");

                    using (var cmd = src.CreateCommand())
                    {
                        cmd.CommandText = "SELECT * FROM Keys;";
                        using var r = cmd.ExecuteReader();

                        string GetStr(string name) => cols.Contains(name) && !r.IsDBNull(r.GetOrdinal(name))
                            ? Convert.ToString(r.GetValue(r.GetOrdinal(name))) ?? string.Empty
                            : string.Empty;
                        ulong GetUlong(string name) => cols.Contains(name) && !r.IsDBNull(r.GetOrdinal(name))
                            ? Convert.ToUInt64(r.GetValue(r.GetOrdinal(name)))
                            : 0UL;
                        bool GetBool(string name) => cols.Contains(name) && !r.IsDBNull(r.GetOrdinal(name))
                            && Convert.ToInt64(r.GetValue(r.GetOrdinal(name))) != 0;
                        DateTime? GetDate(string name)
                        {
                            if (!cols.Contains(name) || r.IsDBNull(r.GetOrdinal(name))) return null;
                            var val = Convert.ToString(r.GetValue(r.GetOrdinal(name)));
                            return DateTime.TryParse(val, out var dt) ? dt : null;
                        }

                        while (r.Read())
                        {
                            var code = GetStr("Code").Trim();
                            if (string.IsNullOrWhiteSpace(code)) continue;
                            incoming.Add(new Key
                            {
                                Code = code,
                                Product = GetStr("Product"),
                                Duration = GetStr("Duration"),
                                HWID = GetStr("HWID"),
                                Banned = GetBool("Banned"),
                                OwnerId = GetUlong("OwnerId"),
                                ClaimedByDiscordId = GetUlong("ClaimedByDiscordId"),
                                CreatedAt = GetDate("CreatedAt") ?? DateTime.UtcNow,
                                ActivatedAtUtc = GetDate("ActivatedAtUtc"),
                                CreatedByDiscordId = GetUlong("CreatedByDiscordId"),
                                CreatedByName = GetStr("CreatedByName"),
                                ClaimedByUsername = GetStr("ClaimedByUsername"),
                                ClaimedByGlobalName = GetStr("ClaimedByGlobalName"),
                                ClaimedByAvatarUrl = GetStr("ClaimedByAvatarUrl"),
                                Notes = GetStr("Notes"),
                                BannedAtUtc = GetDate("BannedAtUtc"),
                                LastVerifiedAtUtc = GetDate("LastVerifiedAtUtc"),
                                LastIp = GetStr("LastIp"),
                                IpHistory = GetStr("IpHistory")
                            });
                        }
                    }

                    var vCols = GetCols("Vouches");
                    if (vCols.Contains("UserId"))
                    {
                        using var vCmd = src.CreateCommand();
                        vCmd.CommandText = "SELECT * FROM Vouches;";
                        using var vr = vCmd.ExecuteReader();
                        while (vr.Read())
                        {
                            incomingVouches.Add(new VouchRecord
                            {
                                UserId = Convert.ToUInt64(vr.GetValue(vr.GetOrdinal("UserId"))),
                                Username = Convert.ToString(vr.GetValue(vr.GetOrdinal("Username"))) ?? "",
                                Stars = Convert.ToInt32(vr.GetValue(vr.GetOrdinal("Stars"))),
                                Message = Convert.ToString(vr.GetValue(vr.GetOrdinal("Message"))) ?? "",
                                IsAnonymous = Convert.ToInt64(vr.GetValue(vr.GetOrdinal("IsAnonymous"))) != 0,
                                AnonymousCode = vr.IsDBNull(vr.GetOrdinal("AnonymousCode")) ? null : Convert.ToString(vr.GetValue(vr.GetOrdinal("AnonymousCode"))),
                                ImageUrl = vr.IsDBNull(vr.GetOrdinal("ImageUrl")) ? null : Convert.ToString(vr.GetValue(vr.GetOrdinal("ImageUrl"))),
                                ChannelId = Convert.ToUInt64(vr.GetValue(vr.GetOrdinal("ChannelId"))),
                                MessageId = Convert.ToUInt64(vr.GetValue(vr.GetOrdinal("MessageId"))),
                                CreatedAtUtc = DateTime.TryParse(Convert.ToString(vr.GetValue(vr.GetOrdinal("CreatedAtUtc"))), out var vdt) ? vdt : DateTime.UtcNow
                            });
                        }
                    }

                    var tCols = GetCols("Tickets");
                    if (tCols.Contains("ChannelId"))
                    {
                        using var tCmd = src.CreateCommand();
                        tCmd.CommandText = "SELECT * FROM Tickets;";
                        using var tr = tCmd.ExecuteReader();
                        while (tr.Read())
                        {
                            incomingTickets.Add(new TicketRecord
                            {
                                GuildId = Convert.ToUInt64(tr.GetValue(tr.GetOrdinal("GuildId"))),
                                ChannelId = Convert.ToUInt64(tr.GetValue(tr.GetOrdinal("ChannelId"))),
                                UserId = Convert.ToUInt64(tr.GetValue(tr.GetOrdinal("UserId"))),
                                Subject = Convert.ToString(tr.GetValue(tr.GetOrdinal("Subject"))) ?? "",
                                IsOpen = Convert.ToInt64(tr.GetValue(tr.GetOrdinal("IsOpen"))) != 0,
                                ClaimedByUserId = tr.IsDBNull(tr.GetOrdinal("ClaimedByUserId")) ? null : Convert.ToUInt64(tr.GetValue(tr.GetOrdinal("ClaimedByUserId"))),
                                CreatedAtUtc = DateTime.TryParse(Convert.ToString(tr.GetValue(tr.GetOrdinal("CreatedAtUtc"))), out var cdt) ? cdt : DateTime.UtcNow,
                                ClosedAtUtc = tr.IsDBNull(tr.GetOrdinal("ClosedAtUtc")) ? null : (DateTime.TryParse(Convert.ToString(tr.GetValue(tr.GetOrdinal("ClosedAtUtc"))), out var cldt) ? cldt : null)
                            });
                        }
                    }
                }

                int imported = 0, skipped = 0, importedVouches = 0, importedTickets = 0;
                lock (_dbLock)
                {
                    foreach (var k in incoming)
                    {
                        if (_context.Keys.Any(x => x.Code == k.Code))
                        {
                            skipped++;
                            continue;
                        }
                        _context.Keys.Add(k);
                        imported++;
                    }
                    foreach (var v in incomingVouches)
                    {
                        if (!_context.Vouches.Any(x => x.MessageId == v.MessageId))
                        {
                            _context.Vouches.Add(v);
                            importedVouches++;
                        }
                    }
                    foreach (var t in incomingTickets)
                    {
                        if (!_context.Tickets.Any(x => x.ChannelId == t.ChannelId))
                        {
                            _context.Tickets.Add(t);
                            importedTickets++;
                        }
                    }
                    if (imported > 0 || importedVouches > 0 || importedTickets > 0)
                        _context.SaveChanges();
                }

                return (imported, skipped, importedVouches, importedTickets);
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            }
        }

        public bool IsIpBanned(string ip)
        {
            if (string.IsNullOrWhiteSpace(ip)) return false;
            var cleanIp = ip.Trim();
            lock (_dbLock)
            {
                var conn = _context.Database.GetDbConnection();
                if (conn.State != System.Data.ConnectionState.Open) conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT COUNT(1) FROM BannedIps WHERE Ip = @ip;";
                var p = cmd.CreateParameter();
                p.ParameterName = "@ip";
                p.Value = cleanIp;
                cmd.Parameters.Add(p);
                var count = Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
                return count > 0;
            }
        }

        public void BanIp(string ip, string reason = "")
        {
            if (string.IsNullOrWhiteSpace(ip)) return;
            var cleanIp = ip.Trim();
            lock (_dbLock)
            {
                var conn = _context.Database.GetDbConnection();
                if (conn.State != System.Data.ConnectionState.Open) conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT OR REPLACE INTO BannedIps (Ip, Reason, BannedAtUtc) VALUES (@ip, @reason, @at);";
                void AddParam(string name, object val)
                {
                    var p = cmd.CreateParameter();
                    p.ParameterName = name;
                    p.Value = val;
                    cmd.Parameters.Add(p);
                }
                AddParam("@ip", cleanIp);
                AddParam("@reason", reason ?? string.Empty);
                AddParam("@at", DateTime.UtcNow.ToString("O"));
                cmd.ExecuteNonQuery();
            }
        }

        public void UnbanIp(string ip)
        {
            if (string.IsNullOrWhiteSpace(ip)) return;
            var cleanIp = ip.Trim();
            lock (_dbLock)
            {
                var conn = _context.Database.GetDbConnection();
                if (conn.State != System.Data.ConnectionState.Open) conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "DELETE FROM BannedIps WHERE Ip = @ip;";
                var p = cmd.CreateParameter();
                p.ParameterName = "@ip";
                p.Value = cleanIp;
                cmd.Parameters.Add(p);
                cmd.ExecuteNonQuery();
            }
        }

        public HashSet<string> GetBannedIps()
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            lock (_dbLock)
            {
                var conn = _context.Database.GetDbConnection();
                if (conn.State != System.Data.ConnectionState.Open) conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT Ip FROM BannedIps;";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    if (!reader.IsDBNull(0)) result.Add(reader.GetString(0));
                }
            }
            return result;
        }

        public sealed record BannedIpRow(string Ip, string Reason, string BannedAtUtc);
        public sealed record VerifyEventRow(long Id, string TimestampUtc, string EventType, string KeyCode, string Product, string Hwid, string Ip, bool Success, string Message);

        public List<BannedIpRow> GetBannedIpDetails()
        {
            var result = new List<BannedIpRow>();
            lock (_dbLock)
            {
                var conn = _context.Database.GetDbConnection();
                if (conn.State != System.Data.ConnectionState.Open) conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT Ip, Reason, BannedAtUtc FROM BannedIps ORDER BY BannedAtUtc DESC;";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    result.Add(new BannedIpRow(
                        reader.IsDBNull(0) ? "" : reader.GetString(0),
                        reader.IsDBNull(1) ? "" : reader.GetString(1),
                        reader.IsDBNull(2) ? "" : reader.GetString(2)));
                }
            }
            return result;
        }

        public Dictionary<string, string> GetAllPanelSettings()
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            lock (_dbLock)
            {
                var conn = _context.Database.GetDbConnection();
                if (conn.State != System.Data.ConnectionState.Open) conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT SettingKey, SettingValue FROM PanelSettings;";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    if (!reader.IsDBNull(0))
                        result[reader.GetString(0)] = reader.IsDBNull(1) ? "" : reader.GetString(1);
                }
            }
            return result;
        }

        public string? GetPanelSetting(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return null;
            lock (_dbLock)
            {
                var conn = _context.Database.GetDbConnection();
                if (conn.State != System.Data.ConnectionState.Open) conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT SettingValue FROM PanelSettings WHERE SettingKey = @k;";
                var p = cmd.CreateParameter();
                p.ParameterName = "@k";
                p.Value = key.Trim();
                cmd.Parameters.Add(p);
                var val = cmd.ExecuteScalar();
                return val == null || val == DBNull.Value ? null : Convert.ToString(val);
            }
        }

        public void SetPanelSettings(Dictionary<string, string> settings)
        {
            if (settings.Count == 0) return;
            lock (_dbLock)
            {
                var conn = _context.Database.GetDbConnection();
                if (conn.State != System.Data.ConnectionState.Open) conn.Open();
                using var tx = conn.BeginTransaction();
                var now = DateTime.UtcNow.ToString("O");
                foreach (var kv in settings)
                {
                    using var cmd = conn.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = "INSERT OR REPLACE INTO PanelSettings (SettingKey, SettingValue, UpdatedAtUtc) VALUES (@k, @v, @t);";
                    void AddP(string name, object val)
                    {
                        var p = cmd.CreateParameter();
                        p.ParameterName = name;
                        p.Value = val;
                        cmd.Parameters.Add(p);
                    }
                    AddP("@k", kv.Key.Trim());
                    AddP("@v", kv.Value ?? string.Empty);
                    AddP("@t", now);
                    cmd.ExecuteNonQuery();
                }
                tx.Commit();
            }
        }

        public void AddVerifyEvent(string eventType, string keyCode, string product, string hwid, string ip, bool success, string message)
        {
            lock (_dbLock)
            {
                var conn = _context.Database.GetDbConnection();
                if (conn.State != System.Data.ConnectionState.Open) conn.Open();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                        INSERT INTO VerifyEvents (TimestampUtc, EventType, KeyCode, Product, Hwid, Ip, Success, Message)
                        VALUES (@ts, @et, @kc, @pr, @hw, @ip, @ok, @msg);";
                    void AddP(string name, object val)
                    {
                        var p = cmd.CreateParameter();
                        p.ParameterName = name;
                        p.Value = val;
                        cmd.Parameters.Add(p);
                    }
                    AddP("@ts", DateTime.UtcNow.ToString("O"));
                    AddP("@et", eventType ?? "verify");
                    AddP("@kc", keyCode ?? "");
                    AddP("@pr", product ?? "");
                    AddP("@hw", hwid ?? "");
                    AddP("@ip", ip ?? "");
                    AddP("@ok", success ? 1 : 0);
                    AddP("@msg", message ?? "");
                    cmd.ExecuteNonQuery();
                }

                using (var trimCmd = conn.CreateCommand())
                {
                    trimCmd.CommandText = "DELETE FROM VerifyEvents WHERE Id NOT IN (SELECT Id FROM VerifyEvents ORDER BY Id DESC LIMIT 400);";
                    trimCmd.ExecuteNonQuery();
                }
            }
        }

        public List<VerifyEventRow> GetRecentVerifyEvents(int limit = 100)
        {
            limit = Math.Clamp(limit, 1, 400);
            var list = new List<VerifyEventRow>();
            lock (_dbLock)
            {
                var conn = _context.Database.GetDbConnection();
                if (conn.State != System.Data.ConnectionState.Open) conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = $"SELECT Id, TimestampUtc, EventType, KeyCode, Product, Hwid, Ip, Success, Message FROM VerifyEvents ORDER BY Id DESC LIMIT {limit};";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    list.Add(new VerifyEventRow(
                        reader.GetInt64(0),
                        reader.IsDBNull(1) ? "" : reader.GetString(1),
                        reader.IsDBNull(2) ? "" : reader.GetString(2),
                        reader.IsDBNull(3) ? "" : reader.GetString(3),
                        reader.IsDBNull(4) ? "" : reader.GetString(4),
                        reader.IsDBNull(5) ? "" : reader.GetString(5),
                        reader.IsDBNull(6) ? "" : reader.GetString(6),
                        !reader.IsDBNull(7) && reader.GetInt64(7) != 0,
                        reader.IsDBNull(8) ? "" : reader.GetString(8)));
                }
            }
            return list;
        }

        public byte[] ExportDatabaseSnapshotBytes()
        {
            lock (_dbLock)
            {
                var sourcePath = DatabaseContext.ResolveDatabasePath();
                var tempPath = Path.Combine(Path.GetTempPath(), $"ntb_backup_{Guid.NewGuid():N}.db");
                try
                {
                    using (var src = new SqliteConnection($"Data Source={sourcePath}"))
                    using (var dst = new SqliteConnection($"Data Source={tempPath}"))
                    {
                        src.Open();
                        dst.Open();
                        src.BackupDatabase(dst);
                    }
                    return File.ReadAllBytes(tempPath);
                }
                finally
                {
                    try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                }
            }
        }

        public sealed class AppExeInfo
        {
            public string Version { get; set; } = "";
            public string FileName { get; set; } = "";
            public string Sha256 { get; set; } = "";
            public long Size { get; set; }
            public string DownloadUrl { get; set; } = "";
            public string UploadedAtUtc { get; set; } = "";
        }

        private void EnsureAppExeDownloadUrlColumn(System.Data.Common.DbConnection conn)
        {
            using var checkCmd = conn.CreateCommand();
            checkCmd.CommandText = "PRAGMA table_info(AppExes)";
            bool hasUrlColumn = false;
            using (var r = checkCmd.ExecuteReader())
            {
                while (r.Read())
                {
                    if (r.GetString(1) == "DownloadUrl") { hasUrlColumn = true; break; }
                }
            }
            if (!hasUrlColumn)
            {
                using var alterCmd = conn.CreateCommand();
                alterCmd.CommandText = "ALTER TABLE AppExes ADD COLUMN DownloadUrl TEXT";
                alterCmd.ExecuteNonQuery();
            }
        }

        private static string Sha256Hex(byte[] bytes)
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            var h = sha.ComputeHash(bytes);
            return Convert.ToHexString(h).ToLowerInvariant();
        }

        public void SetAppExeUrl(string version, string fileName, string downloadUrl, string sha256, long size)
        {
            lock (_dbLock)
            {
                var conn = _context.Database.GetDbConnection();
                if (conn.State != System.Data.ConnectionState.Open) conn.Open();

                EnsureAppExeDownloadUrlColumn(conn);

                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
                    INSERT INTO AppExes (Version, FileName, Sha256, Bytes, DownloadUrl, UploadedAtUtc)
                    VALUES ($v, $f, $h, NULL, $url, $t)
                    ON CONFLICT(Version) DO UPDATE SET
                        FileName=excluded.FileName, Sha256=excluded.Sha256,
                        DownloadUrl=excluded.DownloadUrl, UploadedAtUtc=excluded.UploadedAtUtc;";
                void AddP(string n, object val)
                {
                    var p = cmd.CreateParameter();
                    p.ParameterName = n;
                    p.Value = val;
                    cmd.Parameters.Add(p);
                }
                AddP("$v", version);
                AddP("$f", fileName);
                AddP("$h", sha256);
                AddP("$url", downloadUrl);
                AddP("$t", DateTime.UtcNow.ToString("o"));
                cmd.ExecuteNonQuery();
            }
        }

        public void SetAppExe(string version, string fileName, byte[] bytes)
        {
            lock (_dbLock)
            {
                var conn = _context.Database.GetDbConnection();
                if (conn.State != System.Data.ConnectionState.Open) conn.Open();
                EnsureAppExeDownloadUrlColumn(conn);
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
                    INSERT INTO AppExes (Version, FileName, Sha256, Bytes, DownloadUrl, UploadedAtUtc)
                    VALUES ($v, $f, $h, $b, NULL, $t)
                    ON CONFLICT(Version) DO UPDATE SET
                        FileName=excluded.FileName, Sha256=excluded.Sha256,
                        Bytes=excluded.Bytes, DownloadUrl=NULL, UploadedAtUtc=excluded.UploadedAtUtc;";
                void AddP(string n, object val)
                {
                    var p = cmd.CreateParameter();
                    p.ParameterName = n;
                    p.Value = val;
                    cmd.Parameters.Add(p);
                }
                AddP("$v", version);
                AddP("$f", fileName);
                AddP("$h", Sha256Hex(bytes));
                AddP("$b", bytes);
                AddP("$t", DateTime.UtcNow.ToString("o"));
                cmd.ExecuteNonQuery();
            }
        }

        public List<AppExeInfo> ListAppExes()
        {
            lock (_dbLock)
            {
                var list = new List<AppExeInfo>();
                var conn = _context.Database.GetDbConnection();
                if (conn.State != System.Data.ConnectionState.Open) conn.Open();
                EnsureAppExeDownloadUrlColumn(conn);
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"SELECT Version, FileName, Sha256, COALESCE(length(Bytes), 0), COALESCE(DownloadUrl, ''), UploadedAtUtc FROM AppExes ORDER BY UploadedAtUtc DESC;";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    list.Add(new AppExeInfo
                    {
                        Version = r.IsDBNull(0) ? "" : r.GetString(0),
                        FileName = r.IsDBNull(1) ? "" : r.GetString(1),
                        Sha256 = r.IsDBNull(2) ? "" : r.GetString(2),
                        Size = r.IsDBNull(3) ? 0L : r.GetInt64(3),
                        DownloadUrl = r.IsDBNull(4) ? "" : r.GetString(4),
                        UploadedAtUtc = r.IsDBNull(5) ? "" : r.GetString(5)
                    });
                }
                return list;
            }
        }

        public bool TouchAppExe(string version)
        {
            lock (_dbLock)
            {
                var conn = _context.Database.GetDbConnection();
                if (conn.State != System.Data.ConnectionState.Open) conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"UPDATE AppExes SET UploadedAtUtc=$t WHERE Version=$v;";
                var pt = cmd.CreateParameter(); pt.ParameterName = "$t"; pt.Value = DateTime.UtcNow.ToString("o"); cmd.Parameters.Add(pt);
                var pv = cmd.CreateParameter(); pv.ParameterName = "$v"; pv.Value = version; cmd.Parameters.Add(pv);
                return cmd.ExecuteNonQuery() > 0;
            }
        }

        public (string version, string sha256, string fileName, byte[]? bytes, string? downloadUrl)? GetCurrentAppExe()
        {
            lock (_dbLock)
            {
                var conn = _context.Database.GetDbConnection();
                if (conn.State != System.Data.ConnectionState.Open) conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"SELECT Version, Sha256, FileName, Bytes, DownloadUrl FROM AppExes ORDER BY UploadedAtUtc DESC LIMIT 1;";
                using var r = cmd.ExecuteReader();
                if (!r.Read()) return null;

                byte[]? bytes = r.IsDBNull(3) ? null : (byte[])r[3];
                string? downloadUrl = r.IsDBNull(4) ? null : r.GetString(4);

                return (r.GetString(0), r.GetString(1), r.GetString(2), bytes, downloadUrl);
            }
        }

        public bool DeleteAppExe(string version)
        {
            lock (_dbLock)
            {
                var conn = _context.Database.GetDbConnection();
                if (conn.State != System.Data.ConnectionState.Open) conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"DELETE FROM AppExes WHERE Version=$v;";
                var pv = cmd.CreateParameter(); pv.ParameterName = "$v"; pv.Value = version; cmd.Parameters.Add(pv);
                return cmd.ExecuteNonQuery() > 0;
            }
        }
    }
}
