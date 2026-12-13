using Discord;
using Discord.Commands;
using NiceTryBot.Services;
using Discord.WebSocket;
using System.Threading.Tasks;

namespace NiceTryBot.Modules
{
    public class Updates : ModuleBase<SocketCommandContext>
    {
        // Perm Spoofer
        [Command("perm")]
        [RequireFullAccessCmd]
        public async Task PermUpdate()
        {
            var embed = new EmbedBuilder()
                 .WithTitle("Update")
                 .WithDescription(
                     "https://discord.com/channels/1472645123786543248/1473091045624647824 **updated**\n\n" +
                     "**•**\u00A0\u00A0 Updated for latest game patch\n" +
                     "**•**\u00A0\u00A0 Lost time has been compensated\n" +
                     "\n_Open loader to automatically update._\n" +
                     "\n**Open Ticket:** [**Click Here**](https://discord.com/channels/1472645123786543248/1473090663250792510)\n" +
                     "**Website:** [**Click Here**](https://blackswipe.xyz/)"
                 )
                 .WithColor(new Color(0x89, 0x2B, 0xE2))
                 .WithImageUrl("https://media.discordapp.net/attachments/1460339796609204224/1477117978418872462/bannerzenosolution_1.jpg")
                 .WithThumbnailUrl("https://media.discordapp.net/attachments/1460339796609204224/1477114752311230535/removed_background_zeno.png")
                 .WithFooter("Senza Support")
                 .Build();

            await Context.Channel.SendMessageAsync(
                "||@everyone||",
                embed: embed,
                allowedMentions: AllowedMentions.All
            );

            await Context.Message.DeleteAsync();
        }

        // Temp Spoofer
        [Command("temp")]
        [RequireFullAccessCmd]
        public async Task TempUpdate()
        {
            var embed = new EmbedBuilder()
                 .WithTitle("Update")
                 .WithDescription(
                     "https://discord.com/channels/1472645123786543248/1476881000809234506 **updated**\n\n" +
                     "**•**\u00A0\u00A0 Updated for latest game patch\n" +
                     "**•**\u00A0\u00A0 Lost time has been compensated\n" +
                     "\n_Open loader to automatically update._\n" +
                     "\n**Open Ticket:** [**Click Here**](https://discord.com/channels/1472645123786543248/1473090663250792510)\n" +
                     "**Website:** [**Click Here**](https://blackswipe.xyz/)"
                 )
                 .WithColor(new Color(0x89, 0x2B, 0xE2))
                 .WithImageUrl("https://media.discordapp.net/attachments/1460339796609204224/1477117978418872462/bannerzenosolution_1.jpg")
                 .WithThumbnailUrl("https://media.discordapp.net/attachments/1460339796609204224/1477114752311230535/removed_background_zeno.png")
                 .WithFooter("Senza Support")
                 .Build();

            await Context.Channel.SendMessageAsync(
                "||@everyone||",
                embed: embed,
                allowedMentions: AllowedMentions.All
            );

            await Context.Message.DeleteAsync();
        }

        // Surge
        [Command("surge")]
        [RequireFullAccessCmd]
        public async Task SurgeUpdate()
        {
            var embed = new EmbedBuilder()
                .WithTitle("Update")
                .WithDescription(
                    "https://discord.com/channels/1472645123786543248/1473090775439900852 **updated**\n\n" +
                    "**•**\u00A0\u00A0 Updated for latest game patch\n" +
                    "**•**\u00A0\u00A0 Lost time has been compensated\n" +
                    "\n_Open loader to automatically update._\n" +
                    "\n**Open Ticket:** [**Click Here**](https://discord.com/channels/1472645123786543248/1473090663250792510)\n" +
                    "**Website:** [**Click Here**](https://blackswipe.xyz/)"
                )
                .WithColor(new Color(0x89, 0x2B, 0xE2))
                .WithImageUrl("https://media.discordapp.net/attachments/1460339796609204224/1477117978418872462/bannerzenosolution_1.jpg")
                .WithThumbnailUrl("https://media.discordapp.net/attachments/1460339796609204224/1477114752311230535/removed_background_zeno.png")
                .WithFooter("Senza Support")
                .Build();

            await Context.Channel.SendMessageAsync(
                "||@everyone||",
                embed: embed,
                allowedMentions: AllowedMentions.All
            );

            await Context.Message.DeleteAsync();
        }
    }
}