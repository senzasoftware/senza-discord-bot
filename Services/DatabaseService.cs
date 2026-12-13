// DatabaseService.cs
using System;
using System.Collections.Generic;
using System.Linq;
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

            try { _context.Database.ExecuteSqlRaw("ALTER TABLE Keys ADD COLUMN ClaimedByDiscordId INTEGER NOT NULL DEFAULT 0;"); } catch { }
            try { _context.Database.ExecuteSqlRaw("ALTER TABLE Keys ADD COLUMN ActivatedAtUtc TEXT NULL;"); } catch { }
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
    }
}
