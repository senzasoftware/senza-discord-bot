// DatabaseContext.cs
using Microsoft.EntityFrameworkCore;
using System;
using System.IO;

namespace NiceTryBot.Models
{
    public class DatabaseContext : DbContext
    {
        public DbSet<Key> Keys { get; set; }
        public DbSet<VouchRecord> Vouches { get; set; }
        public DbSet<TicketRecord> Tickets { get; set; }

        public static string ResolveDatabasePath()
        {
            var configuredPath = Environment.GetEnvironmentVariable("DATABASE_PATH");
            return string.IsNullOrWhiteSpace(configuredPath)
                ? Path.GetFullPath("NiceTryBotDatabase.db")
                : Path.GetFullPath(configuredPath);
        }

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            var configuredPath = Environment.GetEnvironmentVariable("DATABASE_PATH");
            var databasePath = ResolveDatabasePath();

            if (!string.IsNullOrWhiteSpace(configuredPath))
            {
                var directory = Path.GetDirectoryName(databasePath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

                var allowCreate = string.Equals(
                    Environment.GetEnvironmentVariable("ALLOW_CREATE_DATABASE"), "true", StringComparison.OrdinalIgnoreCase);
                if (!File.Exists(databasePath) && !allowCreate)
                    throw new InvalidOperationException(
                        $"Database file not found at '{databasePath}'. Upload the existing database first. " +
                        "Set ALLOW_CREATE_DATABASE=true only when intentionally creating a new database.");
            }

            optionsBuilder.UseSqlite($"Data Source={databasePath}");
        }
    }
}
