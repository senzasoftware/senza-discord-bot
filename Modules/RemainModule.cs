using System;
using System.IO;
using System.Threading.Tasks;
using Discord;
using Discord.Commands;
using Discord.Interactions;
using NiceTryBot.Services;

namespace NiceTryBot.Modules
{
    public class RemainTextCommandModule : ModuleBase<SocketCommandContext>
    {
        [Command("remain")]
        [RequireFullAccessCmd]
        public async Task PostRemainPanelAsync()
        {
            try { await Context.Message.DeleteAsync(); } catch { }

            var embed = RemainInteractionModule.BuildRemainEmbed();
            var components = RemainInteractionModule.BuildRemainButtons();

            if (File.Exists(RemainInteractionModule.BannerPath))
            {
                await Context.Channel.SendFileAsync(
                    RemainInteractionModule.BannerPath,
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

    public class RemainKeyModal : IModal
    {
        public string Title => "Remain Time / Tiempo Restante";

        [InputLabel("License Key / Key")]
        [ModalTextInput("license_key", TextInputStyle.Short, "Senza-Day-1234", maxLength: 64)]
        public string LicenseKey { get; set; } = string.Empty;
    }

    public class RemainInteractionModule : InteractionModuleBase<SocketInteractionContext>
    {
        internal static readonly string BannerPath = Path.Combine(AppContext.BaseDirectory, "Assets", "remain_banner.jpg");
        private const string BannerUrl = "attachment://remain_banner.jpg";
        private readonly KeyService _keyService;

        public RemainInteractionModule(KeyService keyService)
        {
            _keyService = keyService;
        }

        internal static Embed BuildRemainEmbed()
        {
            return new EmbedBuilder()
                .WithTitle("Remain Time / Tiempo Restante")
                .WithDescription(
                    "Click the button below to **check your key's remaining time**.\n" +
                    "This feature is available for **all of our products**.\n\n" +
                    "────────────────────\n\n" +
                    "Pulsa el botón de abajo para **ver el tiempo restante de tu key**.\n" +
                    "Esta función está disponible para **todos nuestros productos**."
                )
                .WithImageUrl(BannerUrl)
                .WithFooter("Senza")
                .WithColor(new Color(0x89, 0x2B, 0xE2))
                .Build();
        }

        internal static MessageComponent BuildRemainButtons()
        {
            return new ComponentBuilder()
                .WithButton("Enter Key / Introducir Key", "remain_enter_key", ButtonStyle.Primary)
                .Build();
        }

        [ComponentInteraction("remain_enter_key")]
        public async Task OpenModalAsync()
        {
            await RespondWithModalAsync<RemainKeyModal>("remain_key_modal");
        }

        [ModalInteraction("remain_key_modal")]
        public async Task HandleKeyModalAsync(RemainKeyModal modal)
        {
            await DeferAsync(ephemeral: true);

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

            TimeSpan? life = key.Duration.ToUpperInvariant() switch
            {
                "DAY" => TimeSpan.FromDays(1),
                "3DAYS" or "3DAY" => TimeSpan.FromDays(3),
                "WEEK" => TimeSpan.FromDays(7),
                "MONTH" => TimeSpan.FromDays(30),
                "LFT" => null,
                _ => null
            };

            string remainEn;
            string remainEs;
            if (!life.HasValue)
            {
                remainEn = "Lifetime (Never expires)";
                remainEs = "Permanente (No caduca)";
            }
            else if (key.ActivatedAtUtc == null)
            {
                remainEn = $"Not activated yet ({key.Duration} — starts on first loader login)";
                remainEs = $"Aún no activada ({key.Duration} — empieza al iniciar sesión en el loader)";
            }
            else
            {
                DateTime expiresAt = key.ActivatedAtUtc.Value + life.Value;
                TimeSpan left = expiresAt - DateTime.UtcNow;
                if (left <= TimeSpan.Zero)
                {
                    remainEn = "Expired";
                    remainEs = "Caducada";
                }
                else
                {
                    string fmt = $"{(int)left.TotalDays}d {left.Hours}h {left.Minutes}m";
                    remainEn = $"{fmt} (expires <t:{new DateTimeOffset(expiresAt).ToUnixTimeSeconds()}:R>)";
                    remainEs = $"{fmt} (caduca <t:{new DateTimeOffset(expiresAt).ToUnixTimeSeconds()}:R>)";
                }
            }

            var embed = new EmbedBuilder()
                .WithTitle("License Status / Estado de la Key")
                .AddField("Product / Producto", key.Product, true)
                .AddField("Plan", key.Duration, true)
                .AddField("HWID", string.IsNullOrWhiteSpace(key.HWID) ? "Unbound / Sin vincular" : "Locked / Vinculado", true)
                .WithDescription(
                    $"**Remaining Time:** {remainEn}\n\n" +
                    $"────────────────────\n\n" +
                    $"**Tiempo Restante:** {remainEs}"
                )
                .WithColor(new Color(0x89, 0x2B, 0xE2))
                .Build();

            await FollowupAsync(embed: embed, ephemeral: true);
        }
    }
}
