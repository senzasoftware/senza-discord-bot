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
        [RequireFullAccessCmd]
        public async Task SendVerify()
        {
            if (VerifiedChannels.Contains(Context.Channel.Id))
            {
                await ReplyAsync("⚠️ Ya existe un mensaje de verify en este canal.");
                return;
            }

            var embed = new EmbedBuilder()
                .WithTitle("Verify")
                .WithUrl("https://verify.guildmergers.com/zenoservices/1472645123786543248")
                .WithDescription(
                    "Click the **Verify Here** button to get access to the rest of the server.\n" +
                    "Before verifying make sure you have read and understood Senza's terms of service, " +
                    "as stated in [Terms of Service](https://discord.com/channels/1472645123786543248/1473090434715877466)."
                )
                .WithColor(new Color(0x89, 0x2B, 0xE2))
                .WithFooter("Senza Support",
                    "https://media.discordapp.net/attachments/1460339796609204224/1473086210443317288/IMG_3298.png")
                .WithImageUrl("https://media.discordapp.net/attachments/1460339796609204224/1477087317335474207/welcomezenosolution.jpeg?ex=69a37c43&is=69a22ac3&hm=2c3dd8d8f78936f1105ad345c71b175aee22c94fe6ee617e5facfe077c3fb277&=&format=webp&width=1296&height=864")
                .WithThumbnailUrl("https://media.discordapp.net/attachments/1460339796609204224/1473827540715180186/IMG_3298-removebg-preview_1.png")
                .Build();

            var buttons = new ComponentBuilder()
                .WithButton("Why Verify?", "why_verify", ButtonStyle.Secondary)
                .WithButton("Verify Here", style: ButtonStyle.Link,
                    url: "https://verify.guildmergers.com/zenoservices/1472645123786543248")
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
            if (component.Data.CustomId == "why_verify")
            {
                var embed = new EmbedBuilder()
                    .WithTitle("Why Verify?")
                    .WithDescription(
                        "Due to repeated Discord limitations, Senza uses this system to safeguard and reconnect with our community.\n\n" +
                        "By verifying, you authorize us to re-add you to Senza if our server is ever removed.\n" +
                        "You will never be added to any other server.\n\n" +
                        "If verification fails, please contact an admin for manual assistance.\n\n" +
                        "We do not log any data or have access to your Discord."
                    )
                    .WithColor(new Color(0x89, 0x2B, 0xE2))
                    .WithFooter("Senza Support",
                        "https://media.discordapp.net/attachments/1460339796609204224/1473086210443317288/IMG_3298.png")
                    .WithImageUrl("https://media.discordapp.net/attachments/1460339796609204224/1477087317335474207/welcomezenosolution.jpeg?ex=69a37c43&is=69a22ac3&hm=2c3dd8d8f78936f1105ad345c71b175aee22c94fe6ee617e5facfe077c3fb277&=&format=webp&width=1296&height=864")
                    .Build();

                await component.RespondAsync(embed: embed, ephemeral: true);
            }
        }
    }
}