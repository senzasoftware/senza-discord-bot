// PurgeModule.cs
using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using NiceTryBot.Services;
using System.Linq;
using System.Threading.Tasks;

namespace NiceTryBot.Modules
{
    public class PurgeModule : InteractionModuleBase<SocketInteractionContext>
    {
        [SlashCommand("purge", "Elimina mensajes del canal")]
        [RequireLimitedStaffSlash]
        public async Task PurgeAsync([Summary("tipo", "Qué purgar")] string tipo)
        {
            await DeferAsync(ephemeral: true);

            var channel = Context.Channel as ITextChannel;
            if (channel == null)
            {
                await FollowupAsync("❌ No se pudo acceder al canal.", ephemeral: true);
                return;
            }

            if (!string.Equals(tipo, "all", StringComparison.OrdinalIgnoreCase))
            {
                await FollowupAsync("❌ Solo se admite `all` por ahora.", ephemeral: true);
                return;
            }

            var messages = (await channel.GetMessagesAsync(100).FlattenAsync()).ToList();
            if (messages.Count == 0)
            {
                await FollowupAsync("No hay mensajes que borrar.", ephemeral: true);
                return;
            }

            // Bulk delete rejects the whole batch if any message is 14 days or older.
            var cutoff = DateTimeOffset.UtcNow.AddDays(-14).AddMinutes(1);
            var recent = messages.Where(m => m.Timestamp >= cutoff).ToList();
            var old = messages.Where(m => m.Timestamp < cutoff).ToList();

            int deleted = 0;
            int failed = 0;

            if (recent.Count == 1)
            {
                try { await recent[0].DeleteAsync(); deleted++; }
                catch { failed++; }
            }
            else if (recent.Count > 1)
            {
                try
                {
                    await channel.DeleteMessagesAsync(recent);
                    deleted += recent.Count;
                }
                catch
                {
                    failed += recent.Count;
                }
            }

            foreach (var message in old)
            {
                try
                {
                    await message.DeleteAsync();
                    deleted++;
                }
                catch
                {
                    failed++;
                }

                await Task.Delay(400);
            }

            await FollowupAsync(
                $"Listo. Borrados: `{deleted}`. Fallos: `{failed}`.",
                ephemeral: true);

            await BotPermissions.NotifyOwnerActionAsync(
                Context.Client,
                Context.User,
                "🧹 Purge ejecutado (/purge)",
                $"Canal: <#{channel.Id}> (`#{channel.Name}`)\nTipo: `{tipo}` · Borrados: `{deleted}` · Fallos: `{failed}`");
        }
    }
}