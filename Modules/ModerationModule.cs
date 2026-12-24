using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using NiceTryBot.Services;
using System;
using System.Threading.Tasks;

namespace NiceTryBot.Modules
{
    public class ModerationModule : InteractionModuleBase<SocketInteractionContext>
    {
        // ─────────────────────────────────────────────────────────────
        //  /banearip  — ban permanente de IP (ban de Discord del usuario)
        // ─────────────────────────────────────────────────────────────
        [SlashCommand("banearip", "Banea permanentemente a un usuario del servidor")]
        [RequireLimitedStaffSlash]
        public async Task BanearIpAsync(
            [Summary("usuario", "Menciona al usuario a banear")] SocketGuildUser objetivo,
            [Summary("razon", "Motivo del ban")] string razon = "Sin motivo especificado")
        {
            await DeferAsync(ephemeral: true);

            if (Context.Guild == null)
            {
                await FollowupAsync("❌ Este comando solo se puede usar en un servidor.", ephemeral: true);
                return;
            }

            // Protección: no puede banearse a sí mismo ni al bot
            if (objetivo.Id == Context.User.Id)
            {
                await FollowupAsync("❌ No puedes banearte a ti mismo.", ephemeral: true);
                return;
            }
            if (objetivo.IsBot && objetivo.Id == Context.Client.CurrentUser.Id)
            {
                await FollowupAsync("❌ No puedes banear al bot.", ephemeral: true);
                return;
            }

            try
            {
                // Intentar avisar al usuario por DM antes del ban
                try
                {
                    var dmChannel = await objetivo.CreateDMChannelAsync();
                    var dmEmbed = new EmbedBuilder()
                        .WithTitle("🔨 Has sido baneado")
                        .WithDescription($"Has sido **baneado permanentemente** del servidor **{Context.Guild.Name}**.\n\n**Motivo:** {razon}")
                        .WithColor(new Color(0xFF, 0x00, 0x00))
                        .WithFooter($"UTC {DateTime.UtcNow:yyyy-MM-dd HH:mm}")
                        .Build();
                    await dmChannel.SendMessageAsync(embed: dmEmbed);
                }
                catch { /* Si no se puede enviar DM, continuamos igual */ }

                await Context.Guild.AddBanAsync(objetivo, 0, razon);

                await FollowupAsync(
                    $"✅ **{objetivo.Username}** (`{objetivo.Id}`) ha sido baneado.\n**Motivo:** {razon}",
                    ephemeral: true);

                await BotPermissions.NotifyOwnerActionAsync(
                    Context.Client,
                    Context.User,
                    "🔨 Ban ejecutado (/banearip)",
                    $"Usuario baneado: **{objetivo.Username}** (`{objetivo.Id}`)\n**Motivo:** {razon}\nServidor: {Context.Guild.Name}");
            }
            catch (Exception ex)
            {
                await FollowupAsync($"❌ No se pudo banear al usuario: `{ex.Message}`", ephemeral: true);
            }
        }

        // ─────────────────────────────────────────────────────────────
        //  /tempban  — ban temporal con duración en horas
        // ─────────────────────────────────────────────────────────────
        [SlashCommand("tempban", "Banea temporalmente a un usuario (en horas)")]
        [RequireLimitedStaffSlash]
        public async Task TempBanAsync(
            [Summary("usuario", "Menciona al usuario a banear temporalmente")] SocketGuildUser objetivo,
            [Summary("horas", "Duración del ban en horas (ej: 24)")] int horas,
            [Summary("razon", "Motivo del ban temporal")] string razon = "Sin motivo especificado")
        {
            await DeferAsync(ephemeral: true);

            if (Context.Guild == null)
            {
                await FollowupAsync("❌ Este comando solo se puede usar en un servidor.", ephemeral: true);
                return;
            }

            if (horas <= 0)
            {
                await FollowupAsync("❌ Las horas deben ser un número mayor que 0.", ephemeral: true);
                return;
            }

            if (objetivo.Id == Context.User.Id)
            {
                await FollowupAsync("❌ No puedes banearte a ti mismo.", ephemeral: true);
                return;
            }

            var expiraUtc = DateTime.UtcNow.AddHours(horas);
            var targetId  = objetivo.Id;
            var guildId   = Context.Guild.Id;
            var client    = Context.Client;
            var actor     = Context.User;
            var guildName = Context.Guild.Name;

            try
            {
                // DM antes del ban
                try
                {
                    var dmChannel = await objetivo.CreateDMChannelAsync();
                    var dmEmbed = new EmbedBuilder()
                        .WithTitle("⏳ Has sido baneado temporalmente")
                        .WithDescription(
                            $"Has sido **baneado temporalmente** del servidor **{Context.Guild.Name}** durante **{horas} hora(s)**.\n\n" +
                            $"**Motivo:** {razon}\n" +
                            $"**Expira:** {expiraUtc:yyyy-MM-dd HH:mm} UTC")
                        .WithColor(new Color(0xFF, 0xA5, 0x00))
                        .WithFooter($"UTC {DateTime.UtcNow:yyyy-MM-dd HH:mm}")
                        .Build();
                    await dmChannel.SendMessageAsync(embed: dmEmbed);
                }
                catch { }

                await Context.Guild.AddBanAsync(objetivo, 0, razon);

                await FollowupAsync(
                    $"✅ **{objetivo.Username}** (`{objetivo.Id}`) baneado por **{horas}h**.\n**Motivo:** {razon}\n**Expira:** {expiraUtc:yyyy-MM-dd HH:mm} UTC",
                    ephemeral: true);

                await BotPermissions.NotifyOwnerActionAsync(
                    client,
                    actor,
                    "⏳ Tempban ejecutado (/tempban)",
                    $"Usuario: **{objetivo.Username}** (`{objetivo.Id}`)\n**Duración:** {horas}h\n**Motivo:** {razon}\n**Expira:** {expiraUtc:yyyy-MM-dd HH:mm} UTC\nServidor: {guildName}");

                // Desbanear automáticamente tras las horas indicadas
                _ = Task.Run(async () =>
                {
                    await Task.Delay(TimeSpan.FromHours(horas));
                    try
                    {
                        var guild = client.GetGuild(guildId);
                        if (guild != null)
                        {
                            await guild.RemoveBanAsync(targetId);
                            await BotPermissions.NotifyOwnerActionAsync(
                                client,
                                actor,
                                "✅ Tempban expirado — usuario desbaneado",
                                $"Usuario ID: `{targetId}` desbaneado automáticamente tras {horas}h.\nServidor: {guildName}");
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"[TempBan] No se pudo desbanear {targetId}: {ex.Message}");
                    }
                });
            }
            catch (Exception ex)
            {
                await FollowupAsync($"❌ No se pudo banear al usuario: `{ex.Message}`", ephemeral: true);
            }
        }
    }
}
