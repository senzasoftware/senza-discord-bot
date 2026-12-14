using Discord;
using Discord.Commands;
using Discord.Interactions;
using Discord.WebSocket;
using NiceTryBot.Services;
using System.Text.Json;

namespace SenzaTicketBot.Modules
{
    public class StatusModule : InteractionModuleBase<SocketInteractionContext>
    {
        private static ulong StatusChannelId = 1473090293736935424;
        internal static readonly string BannerPath = Path.Combine(AppContext.BaseDirectory, "Assets", "status_banner.jpg");
        private const string BannerUrl = "attachment://status_banner.jpg";

        private static readonly string SubscribersFile = Path.Combine(AppContext.BaseDirectory, "subscribers.json");
        private static readonly string PanelFile = Path.Combine(AppContext.BaseDirectory, "status_panel.json");
        private static HashSet<ulong> Subscribers = LoadSubscribers();

        private static ulong StatusMessageId;
        private static (ulong ChannelId, ulong MessageId) LoadPanel()
        {
            try
            {
                if (!File.Exists(PanelFile)) return (0, 0);
                var panel = JsonSerializer.Deserialize<PanelReference>(File.ReadAllText(PanelFile));
                return panel == null ? (0, 0) : (panel.ChannelId, panel.MessageId);
            }
            catch { return (0, 0); }
        }
        private sealed record PanelReference(ulong ChannelId, ulong MessageId);

        private const string EmojiUndetected = "<:ud:1580372118145605662>";
        private const string EmojiUpdating = "<:updating:1580372570505478314>";

        private static readonly Dictionary<string, string> ProductStatus = new()
        {
            { "Rob Run", "Undetected" },
            { "Spoofer", "Updating" }
        };

        private static readonly Dictionary<string, DateTime> ProductLastUpdated = new()
        {
            { "Rob Run", DateTime.UtcNow },
            { "Spoofer", DateTime.UtcNow }
        };

        static StatusModule()
        {
            var panel = LoadPanel();
            StatusChannelId = panel.ChannelId == 0 ? StatusChannelId : panel.ChannelId;
            StatusMessageId = panel.MessageId;
        }

        // =====================================================
        // /status
        // =====================================================
        [SlashCommand("status", "View the status embed (shows main info)")]
        public async Task CmdShowStatus()
        {
            var embed = BuildProductsEmbed(BotAvatarUrl());
            await RespondAsync(embed: embed, ephemeral: true);
        }

        // =====================================================
        // /status_panel
        // =====================================================
        [SlashCommand("status_panel", "Send the status panel to the fixed channel")]
        public async Task CmdStatusPanel()
        {
            var channel = Context.Guild?.GetTextChannel(StatusChannelId);

            if (channel == null)
            {
                await RespondAsync("Status channel not found. Check StatusChannelId.", ephemeral: true);
                return;
            }

            await UpsertPanelAsync(channel);

            await RespondAsync("Status panel posted.", ephemeral: true);
        }

        // =====================================================
        // Botones de suscripción
        // =====================================================
        [ComponentInteraction("status_sub")]
        public async Task Subscribe()
        {
            if (Subscribers.Add(Context.User.Id))
            {
                SaveSubscribers();
                await UpdatePanelMessage();
                await RespondAsync("🔔 Subscribed to DM status updates. / Suscrito a avisos por MD.", ephemeral: true);
            }
            else
            {
                await RespondAsync("⚠️ You are already subscribed. / Ya estabas suscrito.", ephemeral: true);
            }
        }

        [ComponentInteraction("status_unsub")]
        public async Task Unsubscribe()
        {
            if (Subscribers.Remove(Context.User.Id))
            {
                SaveSubscribers();
                await UpdatePanelMessage();
                await RespondAsync("🔕 Unsubscribed from DM updates. / Te has desuscrito de los avisos.", ephemeral: true);
            }
            else
            {
                await RespondAsync("⚠️ You were not subscribed. / No estabas suscrito.", ephemeral: true);
            }
        }

        [ComponentInteraction("status_current")]
        public async Task CurrentStatus()
        {
            await RespondAsync(embed: BuildProductsEmbed(BotAvatarUrl()), ephemeral: true);
        }

        // =====================================================
        // /update_status
        // =====================================================
        [SlashCommand("update_status", "Start update flow")]
        [RequireFullAccessSlash]
        public async Task UpdateStatus()
        {
            var cb = new ComponentBuilder();
            foreach (var prod in ProductStatus.Keys)
                cb.WithButton(prod, $"select_{prod}", ButtonStyle.Primary);

            await RespondAsync(
                embed: new EmbedBuilder()
                    .WithTitle("Update status")
                    .WithDescription("Choose the product:")
                    .WithColor(new Color(0x89, 0x2B, 0xE2))
                    .Build(),
                components: cb.Build(),
                ephemeral: true
            );
        }

        [ComponentInteraction("select_*")]
        public async Task SelectProduct(string customId)
        {
            var product = customId.Replace("select_", "");

            if (!ProductStatus.ContainsKey(product))
            {
                await RespondAsync("Unknown product.", ephemeral: true);
                return;
            }

            await RespondAsync(
                embed: new EmbedBuilder()
                    .WithTitle($"Update {product}")
                    .WithDescription($"Choose new state for **{product}**:")
                    .WithColor(new Color(0x89, 0x2B, 0xE2))
                    .Build(),
                components: new ComponentBuilder()
                    .WithButton("Set Updating", $"set_{product}_Updating", ButtonStyle.Primary, Emote.Parse(EmojiUpdating))
                    .WithButton("Set Undetected", $"set_{product}_Undetected", ButtonStyle.Secondary, Emote.Parse(EmojiUndetected))
                    .Build(),
                ephemeral: true
            );
        }

        [ComponentInteraction("set_*_*")]
        public async Task SetState(string product, string state)
        {
            if (!ProductStatus.ContainsKey(product))
            {
                await RespondAsync("Unknown product.", ephemeral: true);
                return;
            }

            var oldState = ProductStatus[product];

            if (oldState == state)
            {
                await RespondAsync($"No change: {product} already {state}.", ephemeral: true);
                return;
            }

            ProductStatus[product] = state;
            ProductLastUpdated[product] = DateTime.UtcNow;

            // Notificar y actualizar embed
            await UpdatePanelMessage();
            await NotifySubscribers(product, oldState, state);

            await RespondAsync($"✅ {product} set to {state}.", ephemeral: true);
        }

        // =====================================================
        // Format status change for subscribers
        // =====================================================
        private static string GetStatusEmoji(string state)
        {
            return state.ToLower() switch
            {
                "undetected" => EmojiUndetected,
                "updating" => EmojiUpdating,
                _ => "❔"
            };
        }

        private string FormatStatusChange(string oldState, string newState)
        {
            var oldEmoji = GetStatusEmoji(oldState);
            var newEmoji = GetStatusEmoji(newState);
            return $"{oldEmoji} {oldState} → {newEmoji} {newState}";
        }

        // =====================================================
        // Update panel message
        // =====================================================
        private async Task UpdatePanelMessage()
        {
            if (StatusMessageId == 0) return;

            var channel = Context.Client.GetChannel(StatusChannelId) as IMessageChannel;
            if (channel == null) return;

            var message = await channel.GetMessageAsync(StatusMessageId) as IUserMessage;
            if (message == null) return;

            await message.ModifyAsync(m =>
            {
                m.Embed = BuildMainEmbed();
                m.Components = BuildPanelButtons();
            });
        }

        // =====================================================
        // Notify subscribers
        // =====================================================
        private async Task NotifySubscribers(string product, string oldState, string newState)
        {
            var unix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var statusChangeText = FormatStatusChange(oldState, newState);

            var embed = new EmbedBuilder()
                .WithTitle("**Status Changed / Cambio de estado**")
                .WithDescription($"**{product}**\n\n{statusChangeText}")
                .WithColor(new Color(0x89, 0x2B, 0xE2))
                .WithImageUrl(BannerUrl)
                .Build();

            foreach (var id in Subscribers.ToList())
            {
                try
                {
                    var user = await Context.Client.GetUserAsync(id);
                    if (user != null)
                    {
                        if (File.Exists(BannerPath))
                            await user.SendFileAsync(BannerPath, embed: embed);
                        else
                            await user.SendMessageAsync(embed: embed);
                    }
                }
                catch { }
            }
        }

        // =====================================================
        // EMBEDS
        // =====================================================
        internal static void RegisterPanelMessage(ulong channelId, ulong messageId)
        {
            StatusChannelId = channelId;
            StatusMessageId = messageId;
            SavePanel();
        }

        internal static async Task UpsertPanelAsync(IMessageChannel channel)
        {
            if (StatusChannelId == channel.Id && StatusMessageId != 0)
            {
                try
                {
                    var existing = await channel.GetMessageAsync(StatusMessageId) as IUserMessage;
                    if (existing != null)
                    {
                        await existing.ModifyAsync(m =>
                        {
                            m.Embed = BuildMainEmbed();
                            m.Components = BuildPanelButtons();
                        });
                        return;
                    }
                }
                catch { }
            }

            var sent = File.Exists(BannerPath)
                ? await channel.SendFileAsync(BannerPath, embed: BuildMainEmbed(), components: BuildPanelButtons())
                : await channel.SendMessageAsync(embed: BuildMainEmbed(), components: BuildPanelButtons());
            RegisterPanelMessage(channel.Id, sent.Id);
        }

        private static void SavePanel()
        {
            try { File.WriteAllText(PanelFile, JsonSerializer.Serialize(new PanelReference(StatusChannelId, StatusMessageId))); }
            catch { }
        }

        internal static Embed BuildMainEmbed()
        {
            var b = new EmbedBuilder()
            {
                Title = "Status / Estado",
                Color = new Color(0x89, 0x2B, 0xE2),
                ImageUrl = BannerUrl,
                Description =
                    "You can use **Current Status** below or **/status** to view the current product status anywhere.\n\n" +
                    "### Tired of missing update announcements?\n" +
                    "- Just subscribe to DM notifications by clicking the **Subscribe** button below.\n" +
                    "- That way you will always be notified of new status changes.\n\n" +
                    "### Status F.A.Q.\n" +
                    "- All updates are without an ETA meaning we can't tell you when they will be done.\n" +
                    "- Generally all lost time will be compensated after the update automatically.\n" +
                    "*Don't open a ticket to ask for status updates. You can find them right here.*\n\n" +
                    "────────────────────\n\n" +
                    "Puedes usar **Current Status** abajo o **/status** para ver el estado actual en cualquier momento.\n\n" +
                    "### ¿Cansado de perderte avisos?\n" +
                    "- Suscríbete a las notificaciones por MD pulsando **Subscribe** abajo.\n" +
                    "- Así recibirás aviso siempre que haya un cambio de estado.\n\n" +
                    "### Preguntas frecuentes\n" +
                    "- Las actualizaciones no tienen hora estimada; no podemos decir cuándo terminarán.\n" +
                    "- Por lo general, el tiempo perdido se compensa automáticamente tras la actualización.\n" +
                    "*No abras ticket para preguntar por el estado; puedes verlo aquí mismo.*\n\n" +
                    $"**Subscribed Users / Usuarios suscritos**\n`{Subscribers.Count}`"
            };

            return b.Build();
        }

        private string BotAvatarUrl()
        {
            return Context.Client.CurrentUser.GetAvatarUrl()
                ?? Context.Client.CurrentUser.GetDefaultAvatarUrl();
        }

        private static Embed BuildProductsEmbed(string? thumbnailUrl = null)
        {
            var b = new EmbedBuilder()
                .WithTitle("Current Status")
                .WithColor(new Color(0x89, 0x2B, 0xE2));

            if (!string.IsNullOrWhiteSpace(thumbnailUrl))
                b.WithThumbnailUrl(thumbnailUrl);

            foreach (var product in ProductStatus.Keys)
            {
                var state = ProductStatus[product];
                var last = ProductLastUpdated[product];
                var lastText = $"<t:{((DateTimeOffset)last).ToUnixTimeSeconds()}:R>";
                var emoji = GetStatusEmoji(state);

                b.AddField(product, $"{emoji} {state}\nLast updated: {lastText}", true);
            }

            return b.Build();
        }

        internal static MessageComponent BuildPanelButtons()
        {
            return new ComponentBuilder()
                .WithButton("Subscribe", "status_sub", ButtonStyle.Success)
                .WithButton("Unsubscribe", "status_unsub", ButtonStyle.Danger)
                .WithButton("Current Status", "status_current", ButtonStyle.Primary)
                .Build();
        }

        // =====================================================
        // Persistence
        // =====================================================
        private static HashSet<ulong> LoadSubscribers()
        {
            try
            {
                if (!File.Exists(SubscribersFile))
                    return new HashSet<ulong>();
                var json = File.ReadAllText(SubscribersFile);
                return new HashSet<ulong>(JsonSerializer.Deserialize<List<ulong>>(json) ?? new());
            }
            catch
            {
                return new HashSet<ulong>();
            }
        }

        private static void SaveSubscribers()
        {
            try
            {
                File.WriteAllText(SubscribersFile,
                    JsonSerializer.Serialize(Subscribers.ToList()));
            }
            catch { }
        }
    }

    public class StatusTextCommandModule : ModuleBase<SocketCommandContext>
    {
        [Command("status")]
        [RequireFullAccessCmd]
        public async Task PostStatusPanelAsync()
        {
            try { await Context.Message.DeleteAsync(); } catch { }

            await StatusModule.UpsertPanelAsync(Context.Channel);
        }
    }
}
