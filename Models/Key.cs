// Key.cs
using System;
using System.ComponentModel.DataAnnotations;

namespace NiceTryBot.Models
{
    public class Key
    {
        [Key]
        public string Code { get; set; } = string.Empty;
        public string Product { get; set; } = string.Empty;
        public string Duration { get; set; } = string.Empty;
        public string? HWID { get; set; } = string.Empty;
        public bool Banned { get; set; } = false;
        public ulong OwnerId { get; set; } = 0;
        public ulong ClaimedByDiscordId { get; set; } = 0;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? ActivatedAtUtc { get; set; } = null;

        public ulong CreatedByDiscordId { get; set; } = 0;
        public string CreatedByName { get; set; } = string.Empty;
        public string ClaimedByUsername { get; set; } = string.Empty;
        public string ClaimedByGlobalName { get; set; } = string.Empty;
        public string ClaimedByAvatarUrl { get; set; } = string.Empty;
        public string Notes { get; set; } = string.Empty;
        public DateTime? BannedAtUtc { get; set; } = null;
        public DateTime? LastVerifiedAtUtc { get; set; } = null;
        public string LastIp { get; set; } = string.Empty;
        public string IpHistory { get; set; } = string.Empty;
    }
}
