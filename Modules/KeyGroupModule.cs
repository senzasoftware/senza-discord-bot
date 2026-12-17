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

        [SlashCommand("reset", "Resetea el HWID de tu key (para cambiar de PC / spoofer)")]
        public async Task ResetAsync(
            [Summary("key", "Código de key (solo Owner/Admin; customers lo dejan vacío)")] string? keyCode = null)
        {
            var user = Context.User;
            Models.Key? key = null;

            if (!string.IsNullOrWhiteSpace(keyCode))
            {
                if (!BotPermissions.HasFullAccess(user) && !BotPermissions.IsFullStaff(user) &&
                    !BotPermissions.IsTrialSupport(user))
                {
                    await RespondAsync("❌ Solo Staff / Trial Support pueden resetear la key de otro.", ephemeral: true);
                    return;
                }
                key = _keyService.GetKeyInfo(keyCode);
            }
            else
            {
                var keys = _keyService.GetKeysByUser(user.Id)
                    ?? _keyService.GetAllKeys().Where(k =>
                        k.CreatedByDiscordId == user.Id || k.ClaimedByDiscordId == user.Id).ToList();
                if (keys.Count == 0)
                {
                    /* Fallback: key assigned by Discord username. */
                    var name = user.Username;
                    keys = _keyService.GetAllKeys().Where(k =>
                        !string.IsNullOrWhiteSpace(k.ClaimedByUsername) &&
                        k.ClaimedByUsername.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
                }
                key = keys.FirstOrDefault(k => !k.Banned) ?? keys.FirstOrDefault();
            }

            if (key == null)
            {
                await RespondAsync("❌ No encontré tu key. Si es Owner/Admin, pasa el código: `/key reset key:SENZA-XXXX`.", ephemeral: true);
                return;
            }
            if (!_keyService.ResetHWID(key.Code))
            {
                await RespondAsync("❌ No se pudo resetear la key. Contacta con el owner.", ephemeral: true);
                return;
            }

            await RespondAsync(
                $"✅ HWID reseteado para tu key **{key.Code}** ({key.Product} · {key.Duration}).\n" +
                "Vuelve a abrir el loader y se vinculará a este PC.",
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
