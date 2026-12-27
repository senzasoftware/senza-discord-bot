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
            await ResetKeyAsync(Context, _keyService, keyCode);
        }

        /* Shared by /key reset and the top-level /reset alias. */
        internal static async Task ResetKeyAsync(IInteractionContext context, KeyService keyService, string keyCode)
        {
            var user = context.User;

            /* This is a staff tool, not customer self-service. Owners already
             * have /keyreset; Trial Support gets this one with the same power. */
            if (!BotPermissions.IsTrialSupport(user) && !BotPermissions.IsFullStaff(user) &&
                !BotPermissions.HasFullAccess(user))
            {
                await context.Interaction.RespondAsync("❌ Este comando es solo para Trial Support / Staff.", ephemeral: true);
                return;
            }

            var key = keyService.GetKeyInfo(keyCode);
            if (key == null)
            {
                await context.Interaction.RespondAsync("❌ Key no encontrada.", ephemeral: true);
                return;
            }
            if (!keyService.ResetHWID(key.Code))
            {
                await context.Interaction.RespondAsync("❌ No se pudo resetear la key.", ephemeral: true);
                return;
            }

            await context.Interaction.RespondAsync(
                $"✅ HWID reseteado de la key **{key.Code}** ({key.Product} · {key.Duration}).\n" +
                "El customer debe volver a abrir el loader.",
                ephemeral: true);

            /* Always tell the owner who requested it, by DM. */
            await BotPermissions.NotifyOwnerActionAsync(
                context.Client,
                user,
                "🔑 Reseteo de key",
                $"Ha hecho `/key reset`.\nKey: `{key.Code}` · Producto: {key.Product} · Plan: {key.Duration}");
        }
    }
}
