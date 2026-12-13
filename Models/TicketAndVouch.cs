using System;

namespace NiceTryBot.Models
{
    public class VouchRecord
    {
        public int Id { get; set; }
        public ulong UserId { get; set; }
        public string Username { get; set; } = string.Empty;
        public int Stars { get; set; }
        public string Message { get; set; } = string.Empty;
        public bool IsAnonymous { get; set; }
        public string? AnonymousCode { get; set; }
        public string? ImageUrl { get; set; }
        public ulong ChannelId { get; set; }
        public ulong MessageId { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public class TicketRecord
    {
        public int Id { get; set; }
        public ulong GuildId { get; set; }
        public ulong ChannelId { get; set; }
        public ulong UserId { get; set; }
        public string Subject { get; set; } = string.Empty;
        public bool IsOpen { get; set; } = true;
        public ulong? ClaimedByUserId { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? ClosedAtUtc { get; set; }
    }
}
