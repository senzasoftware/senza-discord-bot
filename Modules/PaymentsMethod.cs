using Discord;
using Discord.Commands;
using System.Threading.Tasks;

namespace NiceTryBot.Modules
{
    public class PaymentsModule : ModuleBase<SocketCommandContext>
    {
        [Command("payments")]
        public async Task SendPaymentsEmbed()
        {
            var embed = new EmbedBuilder()
                .WithTitle("Payment Methods")
                .WithDescription(
                    "### <:crypto:1474600246356082903> Crypto (-5% Discount)\n" +
                    "<#1473090663250792510>\n" +
                    
                    "### <:pp:1477480225322569748> PayPal (+10%)\n" +
                    "<#1473090663250792510>\n" +
                     
                    "### <:cc:1477480675438366962> Credit / Debit Card (+7,5%)\n" +
                    "<#1473090663250792510>\n" +
                     
                    "### <:applepay:1474600541463117884> Apple Pay (+10%)\n" +
                    "<#1473090663250792510>\n" +
                     
                    "### <:googlepay:1474600296859701432> Google Pay (+10%)\n" +
                    "<#1473090663250792510>\n" +
                     
                    "### <:ltc:1474600194367553847> LTC, <:solana:1477480879034204190> SOL, <:eth:1477480433695457381> ETH (-5% Discount)\n" +
                    "<#1473090663250792510>\n" +

                    "### <:cashapp:1474601535592988813> Cashapp (+10%)\n" +
                    "<#1473090663250792510>\n" +

                    "### <:venmo:1477483553024376832> Venmo (+10%)\n" +
                    "<#1473090663250792510>\n" +

                    "### <:Zelle:1474599944705937650> Zelle (+10%)\n" +
                    "<#1473090663250792510>\n" +

                    "### <:gc:1477479940856484012> Gift cards (+10%)\n" +
                    "<#1473090663250792510>\n" +

                    "### <:binance:1474600514522976448> Binance (+10%)\n" +
                    "<#1473090663250792510>\n" +

                    "### <:paysafe:1474600142920483011> PaySafeCard (+10-20%)\n" +
                    "<#1473090663250792510>\n" +

                    "## Info\n" +
                    "For **additional** payment options or purchases, open a ticket in <#1473090663250792510>.\n\n" +

                    "**Open Ticket: **[Click Here](https://discord.com/channels/1472645123786543248/1473090663250792510)"
                )
                .WithColor(new Color(0x89, 0x2B, 0xE2))
                .WithImageUrl("https://media.discordapp.net/attachments/1460339796609204224/1477087315934445600/paymentzenosolution.png?ex=69a4cdc3&is=69a37c43&hm=cb163c09e2f17c138224beffc74b08023a461821953e114561bade9c2229b09a&=&format=webp&quality=lossless&width=1296&height=864")
                .Build();

            await Context.Channel.SendMessageAsync(embed: embed);
        }
    }
}