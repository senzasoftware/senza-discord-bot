using System;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.Interactions;
using NiceTryBot.Services;

namespace NiceTryBot.Modules
{
    /* Customer-facing key commands, grouped as /key <subcommand>. */
    [Group("key", "Gestiona tu key")]
    public class KeyGroupModule : InteractionModuleBase<SocketInteractionContext>
    {
        private readonly KeyService _keyService;

        public KeyGroupModule(KeyService keyService)
        {
            _keyService = keyService ?? throw new ArgumentNullException(nameof(keyService));
        }

        [SlashCommand("reset", "Trial Support: resetea el HWID de cualquier key de customer")]
        public async Task ResetAsync(
            [Summary("key", "Código de la key del customer a resetear")] string keyCode)
        {
            var user = Context.User;

            /* This is a staff tool, not customer self-service. Owners already
             * have /keyreset; Trial Support gets this one with the same power. */
            if (!BotPermissions.IsTrialSupport(user) && !BotPermissions.IsFullStaff(user) &&
                !BotPermissions.HasFullAccess(user))
            {
                await RespondAsync("❌ Este comando es solo para Trial Support / Staff.", ephemeral: true);
                return;
            }

            var key = _keyService.GetKeyInfo(keyCode);
            if (key == null)
            {
                await RespondAsync("❌ Key no encontrada.", ephemeral: true);
                return;
            }
            if (!_keyService.ResetHWID(key.Code))
            {
                await RespondAsync("❌ No se pudo resetear la key.", ephemeral: true);
                return;
            }

            await RespondAsync(
                $"✅ HWID reseteado de la key **{key.Code}** ({key.Product} · {key.Duration}).\n" +
                "El customer debe volver a abrir el loader.",
                ephemeral: true);

            /* Always tell the owner who requested it, by DM. */
            try
            {
                var owner = await Context.Client.GetUserAsync(BotPermissions.CloseApproverUserId);
                if (owner != null)
                {
                    var dm = await owner.CreateDMChannelAsync();
                    var display = user is Discord.WebSocket.SocketGuildUser gu
                        ? (gu.DisplayName ?? gu.Username)
                        : user.Username;
                    var eb = new EmbedBuilder()
                        .WithTitle("🔑 Reseteo de key")
                        .WithDescription(
                            $"**{display}** ({user.Username}, ID `{user.Id}`) ha hecho `/key reset`.\n" +
                            $"Key: `{key.Code}` · Producto: {key.Product} · Plan: {key.Duration}")
                        .WithColor(new Color(0x89, 0x2B, 0xE2))
                        .WithFooter($"UTC {DateTime.UtcNow:yyyy-MM-dd HH:mm}")
                        .Build();
                    await dm.SendMessageAsync(embed: eb);
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"key reset DM failed: {ex.Message}");
            }
        }
    }
}
