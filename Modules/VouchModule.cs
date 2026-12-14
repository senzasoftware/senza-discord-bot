using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using NiceTryBot.Models;
using NiceTryBot.Services;

namespace SenzaSupport.Modules
{
    public class VouchModule : InteractionModuleBase<SocketInteractionContext>
    {
        private const ulong VOUCH_CHANNEL_ID = 1473092172696912014;
        private static readonly HttpClient s_http = new();
        private static readonly ConcurrentDictionary<ulong, (int stars, string message, string? imageUrl, string? imageName)> _storage = new();
        private static readonly Random _random = new();
        private readonly DatabaseService _db;

        public VouchModule(DatabaseService db)
        {
            _db = db;
        }

        [SlashCommand("vouch", "Leave a vouch / Deja una reseña")]
        public async Task VouchAsync(
            [Choice("⭐", 1)]
            [Choice("⭐⭐", 2)]
            [Choice("⭐⭐⭐", 3)]
            [Choice("⭐⭐⭐⭐", 4)]
            [Choice("⭐⭐⭐⭐⭐", 5)]
            int stars,
            string message,
            [Summary("image", "Optional image / Imagen opcional")] IAttachment? image = null)
        {
            string? imageUrl = null;
            string? imageName = null;
            if (image != null)
            {
                bool isImg = (image.ContentType != null && image.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) ||
                             image.Filename.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                             image.Filename.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                             image.Filename.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                             image.Filename.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) ||
                             image.Filename.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);

                if (!isImg)
                {
                    await RespondAsync("❌ Only image files are allowed (PNG, JPG, WEBP, GIF). / Solo se permiten imágenes.", ephemeral: true);
                    return;
                }
                if (image.Size > 8 * 1024 * 1024)
                {
                    await RespondAsync("❌ Image must be under 8 MB. / La imagen debe pesar menos de 8 MB.", ephemeral: true);
                    return;
                }
                imageUrl = image.Url;
                imageName = string.IsNullOrWhiteSpace(image.Filename) ? "vouch.png" : image.Filename;
            }

            _storage[Context.User.Id] = (stars, message, imageUrl, imageName);

            var buttons = new ComponentBuilder()
                .WithButton("Anonymous", "vouch_anon", ButtonStyle.Secondary)
                .WithButton("Public", "vouch_public", ButtonStyle.Primary)
                .Build();

            await RespondAsync("Choose how to send your vouch: / Elige cómo enviar tu vouch:", components: buttons, ephemeral: true);
        }

        [ComponentInteraction("vouch_anon")]
        public async Task AnonymousAsync()
        {
            await DeferAsync(ephemeral: true);

            if (!_storage.TryRemove(Context.User.Id, out var data))
            {
                await FollowupAsync("❌ No vouch found. Run `/vouch` again.", ephemeral: true);
                return;
            }

            try
            {
                const string chars = "0123456789abcdef";
                var randomIdArr = new char[6];
                for (int i = 0; i < 6; i++)
                    randomIdArr[i] = chars[_random.Next(chars.Length)];
                var anonCode = new string(randomIdArr);

                var eb = new EmbedBuilder()
                    .WithAuthor("Anonymous")
                    .WithDescription($"{new string('⭐', data.stars)}\n{data.message}")
                    .WithFooter($"{anonCode} • {DateTime.Now:dd/MM/yyyy HH:mm}")
                    .WithColor(new Color(0x89, 0x2B, 0xE2));

                var button = new ComponentBuilder()
                    .WithButton("Why is this Anonymous?", "why_anonymous", ButtonStyle.Secondary)
                    .Build();

                var channel = ResolveVouchChannel();
                if (channel == null)
                {
                    await FollowupAsync("❌ Vouch channel not found or missing permissions.", ephemeral: true);
                    return;
                }

                var sentMsg = await SendVouchMessageAsync(channel, eb, button, data.imageUrl, data.imageName);

                _db.AddVouch(new VouchRecord
                {
                    UserId = Context.User.Id,
                    Username = Context.User.Username,
                    Stars = data.stars,
                    Message = data.message,
                    IsAnonymous = true,
                    AnonymousCode = anonCode,
                    ImageUrl = data.imageUrl,
                    ChannelId = channel.Id,
                    MessageId = sentMsg.Id,
                    CreatedAtUtc = DateTime.UtcNow
                });

                await FollowupAsync("✅ Your anonymous vouch has been sent! / ¡Tu vouch anónimo ha sido enviado!", ephemeral: true);
            }
            catch (Exception ex)
            {
                await FollowupAsync($"❌ Could not send vouch: {ex.Message}", ephemeral: true);
            }
        }

        [ComponentInteraction("why_anonymous")]
        public async Task WhyAnonymousAsync()
        {
            var embed = new EmbedBuilder()
                .WithTitle("Why Anonymous? / ¿Por qué es anónimo?")
                .WithDescription(
                    "All reviews are written by real customers, but they have the option to keep their identity private if they choose to.\n" +
                    "*Todas las reseñas están escritas por clientes reales, pero tienen la opción de mantener su identidad en privado si lo prefieren.*"
                )
                .WithColor(new Color(0x89, 0x2B, 0xE2))
                .Build();

            await RespondAsync(embed: embed, ephemeral: true);
        }

        [ComponentInteraction("vouch_public")]
        public async Task PublicAsync()
        {
            await DeferAsync(ephemeral: true);

            if (!_storage.TryRemove(Context.User.Id, out var data))
            {
                await FollowupAsync("❌ No vouch found. Run `/vouch` again.", ephemeral: true);
                return;
            }

            try
            {
                var guildUser = Context.User as SocketGuildUser;
                var authorName = guildUser?.DisplayName ?? Context.User.Username;
                var avatarUrl = Context.User.GetAvatarUrl() ?? Context.User.GetDefaultAvatarUrl();

                var eb = new EmbedBuilder()
                    .WithAuthor(authorName, avatarUrl)
                    .WithDescription($"{new string('⭐', data.stars)}\n{data.message}")
                    .WithFooter($"{Context.User.Username} • {DateTime.Now:dd/MM/yyyy HH:mm}")
                    .WithColor(new Color(0x89, 0x2B, 0xE2));

                var channel = ResolveVouchChannel();
                if (channel == null)
                {
                    await FollowupAsync("❌ Vouch channel not found or missing permissions.", ephemeral: true);
                    return;
                }

                var sentMsg = await SendVouchMessageAsync(channel, eb, null, data.imageUrl, data.imageName);

                _db.AddVouch(new VouchRecord
                {
                    UserId = Context.User.Id,
                    Username = Context.User.Username,
                    Stars = data.stars,
                    Message = data.message,
                    IsAnonymous = false,
                    AnonymousCode = null,
                    ImageUrl = data.imageUrl,
                    ChannelId = channel.Id,
                    MessageId = sentMsg.Id,
                    CreatedAtUtc = DateTime.UtcNow
                });

                await FollowupAsync("✅ Your public vouch has been sent! / ¡Tu vouch público ha sido enviado!", ephemeral: true);
            }
            catch (Exception ex)
            {
                await FollowupAsync($"❌ Could not send vouch: {ex.Message}", ephemeral: true);
            }
        }

        private static async Task<IUserMessage> SendVouchMessageAsync(
            IMessageChannel channel,
            EmbedBuilder eb,
            MessageComponent? components,
            string? imageUrl,
            string? imageName)
        {
            if (!string.IsNullOrWhiteSpace(imageUrl) && !string.IsNullOrWhiteSpace(imageName))
            {
                try
                {
                    var bytes = await s_http.GetByteArrayAsync(imageUrl);
                    using var ms = new MemoryStream(bytes);
                    eb.WithImageUrl($"attachment://{imageName}");
                    return await channel.SendFileAsync(ms, imageName, embed: eb.Build(), components: components);
                }
                catch
                {
                    eb.WithImageUrl(imageUrl);
                }
            }

            return await channel.SendMessageAsync(embed: eb.Build(), components: components);
        }

        private IMessageChannel? ResolveVouchChannel()
        {
            if (Context.Client is DiscordSocketClient client &&
                client.GetChannel(VOUCH_CHANNEL_ID) is IMessageChannel fixedCh)
            {
                return fixedCh;
            }

            var guildCh = Context.Guild?.TextChannels.FirstOrDefault(c =>
                c.Name.Contains("vouch", StringComparison.OrdinalIgnoreCase));
            if (guildCh != null)
                return guildCh;

            return Context.Channel as IMessageChannel;
        }
    }
}
