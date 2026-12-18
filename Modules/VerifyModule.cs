using Discord;
using Discord.Commands;
using NiceTryBot.Services;
using Discord.WebSocket;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace NiceTryBot.Modules
{
    public class VerifyModule : ModuleBase<SocketCommandContext>
    {
        private static HashSet<ulong> VerifiedChannels = new();

        // =====================================================
        // !verify -> Envía panel
        // =====================================================
        [Command("verify")]
        public async Task SendVerify()
        {
            if (VerifiedChannels.Contains(Context.Channel.Id))
            {
                await ReplyAsync("⚠️ Ya existe un mensaje de verify en este canal.");
                return;
            }

            var embed = new EmbedBuilder()
                .WithTitle("Verify")
                .WithUrl(Services.VerifyApiService.VerifyUrl)
                .WithDescription(
                    "Click the **Verify Here** button to get access to the rest of the server.\n" +
                    "Before verifying make sure you have read and understood Senza's terms of service, " +
                    "as stated in [Terms of Service](https://discord.com/channels/1472645123786543248/1473090434715877466)."
                )
                .WithColor(new Color(0x89, 0x2B, 0xE2))
                .WithFooter("Senza Support")
                .WithImageUrl(Services.VerifyApiService.VerifyUrl.Replace("/verify", "/verify/banner"))
                .Build();

            var buttons = new ComponentBuilder()
                .WithButton("Why Verify?", "why_verify", ButtonStyle.Secondary)
                .WithButton("Verify Here", style: ButtonStyle.Link,
                    url: Services.VerifyApiService.VerifyUrl)
                .Build();

            await Context.Message.DeleteAsync(); // 🔥 Borra !verify

            await Context.Channel.SendMessageAsync(embed: embed, components: buttons);

            VerifiedChannels.Add(Context.Channel.Id);
        }

        // =====================================================
        // MANEJO DE BOTONES
        // =====================================================
        public static async Task HandleButton(SocketMessageComponent component)
        {
            if (component.Data.CustomId != "why_verify") return;

            /* Defer immediately: building the response can outlive Discord's
             * 3-second interaction window and produce
             * "ComponentCommandInfo not found". */
            await component.DeferAsync(ephemeral: true);

            var embed = new EmbedBuilder()
                .WithTitle("Why Verify?")
                .WithDescription(
                    "Verificarse es obligatorio para entrar en la comunidad.\n\n" +
                    "Al hacerlo, enlazas tu cuenta de Discord mediante OAuth2 y registramos: " +
                    "**ID de Discord, nombre, email, IP, User-Agent y datos básicos del navegador** " +
                    "(núcleos, RAM, resolución, zona horaria y GPU).\n\n" +
                    "Esto sirve para impedir raids: si alguien causa problemas, podemos banearle por IP " +
                    "aunque nunca abra el loader.\n\n" +
                    "No pedimos contraseñas ni accedemos a tus mensajes de Discord.")
                .WithColor(new Color(0x89, 0x2B, 0xE2))
                .WithFooter("Senza Support")
                .Build();

            await component.FollowupAsync(embed: embed, ephemeral: true);
        }
    }
}