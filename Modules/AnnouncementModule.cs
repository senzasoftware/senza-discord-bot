// AnnouncementModule.cs
using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using NiceTryBot.Services;

namespace NiceTryBot.Modules
{
    public class AnnouncementModule : InteractionModuleBase
    {
        [SlashCommand("announce", "Envía un anuncio")]
        [RequireFullAccessSlash]
        public async Task Announce(
            ITextChannel canal,
            string titulo,
            string descripcion,
            string bannerUrl = null)
        {
            if (!BotPermissions.HasFullAccess(Context.User))
            {
                await RespondAsync("❌ Solo admins pueden usar este comando.", ephemeral: true);
                return;
            }

            var embed = new EmbedBuilder()
                .WithTitle(titulo)
                .WithDescription(descripcion)
                .WithColor(new Color(0x89, 0x2B, 0xE2))
                .WithFooter("NiceTryBot");

            if (!string.IsNullOrEmpty(bannerUrl))
                embed.WithImageUrl(bannerUrl);

            await canal.SendMessageAsync(embed: embed.Build());
            await RespondAsync("✅ Anuncio enviado correctamente.", ephemeral: true);
        }
    }
}