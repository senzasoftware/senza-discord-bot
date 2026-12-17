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
        public async Task ResetAsync()
        {
            var user = Context.User;
            var keys = _keyService.GetKeysByUser(user.Id);
            if (keys == null || keys.Count == 0)
            {
                await RespondAsync("❌ No tienes ninguna key reclamada. Usa /keyinfo primero.", ephemeral: true);
                return;
            }

            var key = keys.FirstOrDefault(k => !k.Banned) ?? keys.First();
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
