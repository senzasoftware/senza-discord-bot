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
    }
}
