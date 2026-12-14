// UpdateHelper.cs
using Discord;

namespace NiceTryBot.Modules
{
    public static class UpdateHelper
    {
        private static readonly Color LilaColor = new Color(155, 89, 182); // #9B59B6 lila morado

        // CAMBIA ESTAS URLs POR TUS IMÁGENES REALES
        private const string ThumbnailUrl = "https://media.discordapp.net/attachments/.../tu-logo-pequeno-purple-80x80.png";
        private const string ImageUrl = "https://media.discordapp.net/attachments/.../tu-imagen-grande-sysinfo-negro.png";
        private const string FooterIconUrl = "https://media.discordapp.net/attachments/.../tu-corazon-morado-pequeno.png";

        private const string TicketLink = "https://discord.com/channels/1472645123786543248/1473090663250792510"; // CAMBIA EL ID DEL CANAL DE TICKETS
        private const string WebsiteLink = "https://sys-info.xyz/";

        // Canales específicos
        private const string ProChannelLink = "https://discord.com/channels/1472645123786543248/1473090775439900852";
        private const string PermChannelMention = "<#1473091045624647824>"; // ID del canal Perm → se ve como #perm

        private static EmbedBuilder GetBaseBuilder()
        {
            return new EmbedBuilder()
                .WithTitle("Update")
                .WithColor(new Color(0x89, 0x2B, 0xE2))
                .WithThumbnailUrl(ThumbnailUrl)
                .WithImageUrl(ImageUrl)
                .WithFooter(footer =>
                {
                    footer.Text = "Senza Support";
                    footer.IconUrl = FooterIconUrl;
                })
                .WithCurrentTimestamp();
        }

        public static Embed BuildProEmbed()
        {
            return GetBaseBuilder()
                .WithDescription(
                    $"# ⭐ | Pro Updated\n\n" +
                    "• Updated for latest game patch\n" +
                    "• Lost time was compensated\n\n" +
                    "*Download latest loader from instructions*\n\n" +
                    $"**Canal Pro:** [Click Here]({ProChannelLink})\n" +
                    $"Open Ticket: [Click Here]({TicketLink})\n" +
                    $"Website: [Click Here]({WebsiteLink})"
                )
                .Build();
        }

        public static Embed BuildPermEmbed()
        {
            return GetBaseBuilder()
                .WithDescription(
                    $"{PermChannelMention} **Updated**\n" +
                    $"# ⭐ | Perm Updated\n\n" +
                    "• Updated for latest game patch\n" +
                    "• Lost time was compensated\n\n" +
                    "*Download latest loader from instructions*\n\n" +
                    $"**Canal Perm:** {PermChannelMention}\n" +
                    $"Open Ticket: [Click Here]({TicketLink})\n" +
                    $"Website: [Click Here]({WebsiteLink})"
                )
                .Build();
        }
    }
}