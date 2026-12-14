using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.Commands;
using Discord.Interactions;
using Discord.WebSocket;
using NiceTryBot.Services;

namespace NiceTryBot.Modules
{
    public class CustomerTextCommandModule : ModuleBase<SocketCommandContext>
    {
        [Command("customer")]
        [RequireFullAccessCmd]
        public async Task PostCustomerPanelAsync()
        {
            try { await Context.Message.DeleteAsync(); } catch { }

            var embed = CustomerInteractionModule.BuildCustomerEmbed();
            var components = CustomerInteractionModule.BuildCustomerButtons();

            if (File.Exists(CustomerInteractionModule.BannerPath))
            {
                await Context.Channel.SendFileAsync(
                    CustomerInteractionModule.BannerPath,
                    embed: embed,
                    components: components
                );
            }
            else
            {
                await Context.Channel.SendMessageAsync(embed: embed, components: components);
            }
        }
    }

    public class CustomerKeyModal : IModal
    {
        public string Title => "Claim Customer Role / Reclamar Rol";

        [InputLabel("License Key / Key")]
        [ModalTextInput("license_key", TextInputStyle.Short, "Senza-Day-1234", maxLength: 64)]
        public string LicenseKey { get; set; } = string.Empty;
    }

    public class CustomerInteractionModule : InteractionModuleBase<SocketInteractionContext>
    {
        internal static readonly string BannerPath = Path.Combine(AppContext.BaseDirectory, "Assets", "customer_banner.jpg");
        private const string BannerUrl = "attachment://customer_banner.jpg";
        private const ulong CustomerRoleId = 1571134904618717244UL;
        private readonly KeyService _keyService;

        public CustomerInteractionModule(KeyService keyService)
        {
            _keyService = keyService;
        }

        internal static Embed BuildCustomerEmbed()
        {
            return new EmbedBuilder()
                .WithTitle("Customer Role / Rol Customer")
                .WithDescription(
                    $"Click the button below to get the <@&{CustomerRoleId}> role. You need a valid **Key** generated for your purchase.\n\n" +
                    "────────────────────\n\n" +
                    $"Pulsa el botón de abajo para obtener el rol <@&{CustomerRoleId}>. Necesitas una **Key** válida generada por tu compra."
                )
                .WithImageUrl(BannerUrl)
                .WithFooter("Senza")
                .WithColor(new Color(0x89, 0x2B, 0xE2))
                .Build();
        }

        internal static MessageComponent BuildCustomerButtons()
        {
            return new ComponentBuilder()
                .WithButton("Enter Key / Introducir Key", "customer_enter_key", ButtonStyle.Primary)
                .Build();
        }

        [ComponentInteraction("customer_enter_key")]
        public async Task OpenModalAsync()
        {
            await RespondWithModalAsync<CustomerKeyModal>("customer_key_modal");
        }

        [ModalInteraction("customer_key_modal")]
        public async Task HandleKeyModalAsync(CustomerKeyModal modal)
        {
            await DeferAsync(ephemeral: true);

            if (Context.Guild == null || Context.User is not SocketGuildUser guildUser)
            {
                await FollowupAsync("❌ Only available in a server. / Solo disponible en un servidor.", ephemeral: true);
                return;
            }

            string rawKey = modal.LicenseKey?.Trim() ?? string.Empty;
            var key = _keyService.GetKeyInfo(rawKey);
            if (key == null)
            {
                await FollowupAsync("❌ Invalid key. / Key inválida.", ephemeral: true);
                return;
            }

            if (key.Banned)
            {
                await FollowupAsync("❌ This key is banned. / Esta key está baneada.", ephemeral: true);
                return;
            }

            if (key.ClaimedByDiscordId != 0 && key.ClaimedByDiscordId != Context.User.Id)
            {
                await FollowupAsync("❌ This key has already been claimed by another Discord account. / Esta key ya fue reclamada por otra cuenta de Discord.", ephemeral: true);
                return;
            }

            var customerRole = Context.Guild.GetRole(CustomerRoleId)
                ?? Context.Guild.Roles.FirstOrDefault(r =>
                    string.Equals(r.Name, "Customer", StringComparison.OrdinalIgnoreCase));
            if (customerRole == null)
            {
                await FollowupAsync("❌ Role `@Customer` not found in this server. / No se encontró el rol `@Customer`.", ephemeral: true);
                return;
            }

            try
            {
                if (!guildUser.Roles.Any(r => r.Id == customerRole.Id))
                {
                    await guildUser.AddRoleAsync(customerRole);
                }

                var avatarUrl = Context.User.GetAvatarUrl(ImageFormat.Png, 128) ?? Context.User.GetDefaultAvatarUrl();
                var globalName = !string.IsNullOrWhiteSpace(Context.User.GlobalName)
                    ? Context.User.GlobalName
                    : Context.User.Username;

                if (key.ClaimedByDiscordId == 0 || string.IsNullOrWhiteSpace(key.ClaimedByUsername))
                {
                    key.ClaimedByDiscordId = Context.User.Id;
                    key.OwnerId = Context.User.Id;
                    key.ClaimedByUsername = Context.User.Username;
                    key.ClaimedByGlobalName = globalName;
                    key.ClaimedByAvatarUrl = avatarUrl;
                    _keyService.UpdateKey(key);
                }

                await FollowupAsync(
                    $"✅ You have received the {customerRole.Mention} role! Your key is now linked to your Discord account.\n" +
                    $"*¡Has recibido el rol {customerRole.Mention}! Tu key ha quedado vinculada a tu cuenta de Discord.*",
                    ephemeral: true
                );
            }
            catch (Exception ex)
            {
                await FollowupAsync($"❌ Could not assign role: {ex.Message}", ephemeral: true);
            }
        }
    }
}
