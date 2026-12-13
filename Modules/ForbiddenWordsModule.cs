using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using NiceTryBot.Services;
using System.Text;
using System.Text.RegularExpressions;

namespace NiceTryBot.Modules
{
    public class ForbiddenWordModule : InteractionModuleBase<SocketInteractionContext>
    {
        private static List<string> ForbiddenWords = new List<string>()
        {
            "cheats",
            "spoofer",
            "nigga"
        };

        private static readonly HashSet<ulong> ExemptUserIds = new()
        {
            1420498394329124894UL,
            272526440824832000UL
        };

        public static void Register(DiscordSocketClient client)
        {
            client.MessageReceived += async (message) =>
            {
                if (message.Author.IsBot) return;
                if (ExemptUserIds.Contains(message.Author.Id)) return;
                if (message is not SocketUserMessage msg) return;
                if (msg.Channel is not SocketGuildChannel) return;

                string contentLower = msg.Content.ToLower();

                var usedWords = ForbiddenWords
                    .Where(word => contentLower.Contains(word.ToLower()))
                    .ToList();

                if (!usedWords.Any()) return;

                await msg.DeleteAsync();

                var embed = new EmbedBuilder()
                    .WithColor(new Color(0x89, 0x2B, 0xE2))
                    .WithAuthor(msg.Author.Username, msg.Author.GetAvatarUrl())
                    .WithDescription(
                        $"**Forbidden Word(s) Used**\n\n{BuildCensoredMessage(msg.Content)}"
                    )
                    .WithTimestamp(DateTimeOffset.Now)
                    .Build();

                await msg.Channel.SendMessageAsync(embed: embed);
            };
        }

        private static string BuildCensoredMessage(string content)
        {
            string result = content;

            foreach (var word in ForbiddenWords)
            {
                var regex = new System.Text.RegularExpressions.Regex(word,
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);

                result = regex.Replace(result, match =>
                {
                    string w = match.Value;

                    if (w.Length <= 1)
                        return $"`{w}`";

                    string censored = w[0] + new string('*', w.Length - 1);

                    return $"`{censored}`";
                });
            }

            return result;
        }

        // 🔮 SOLO ADMINS PUEDEN USARLO
        [SlashCommand("wordcreate", "Add a forbidden word")]
        [RequireFullAccessSlash]
        public async Task AddWord(string palabra)
        {
            palabra = palabra.ToLower();

            if (ForbiddenWords.Contains(palabra))
            {
                await RespondAsync("❌ That word already exists.", ephemeral: true);
                return;
            }

            ForbiddenWords.Add(palabra);

            await RespondAsync($"✅ Word `{palabra}` added.", ephemeral: true);
        }
    }
}