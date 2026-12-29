using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.Interactions;
using NiceTryBot.Services;

namespace NiceTryBot.Modules
{
    public class KeyModule : InteractionModuleBase<SocketInteractionContext>
    {
        private readonly KeyService _keyService;
        private static readonly Random _rand = new();
        private static readonly ConcurrentDictionary<ulong, string> _selectedProduct = new();

        public KeyModule(KeyService keyService)
        {
            _keyService = keyService ?? throw new ArgumentNullException(nameof(keyService));
        }

        private static string Random4Digits()
        {
            return _rand.Next(0, 10000).ToString("D4");
        }

        [SlashCommand("generatekey", "Generate a new key (Owner/Admin)")]
        [RequireLimitedStaffSlash]
        public async Task GenerateKeyAsync()
        {
            var menu = new SelectMenuBuilder()
                .WithCustomId("key_type_select")
                .WithPlaceholder("Select product")
                .AddOption("Rob Run", "Rob Run")
                .AddOption("Temp Spoofer", "Spoofer")
                .AddOption("Emu", "Emu");

            await RespondAsync("Choose product: / Elige producto:", components: new ComponentBuilder()
                .WithSelectMenu(menu).Build(), ephemeral: true);
        }

        [ComponentInteraction("key_type_select")]
        [RequireLimitedStaffSlash]
        public async Task KeyTypeSelected(string[] values)
        {
            if (values.Length == 0) { await RespondAsync("No selection.", ephemeral: true); return; }
            var product = values[0];
            _selectedProduct[Context.User.Id] = product;

            var menu = new SelectMenuBuilder()
                .WithCustomId("key_duration_select")
                .WithPlaceholder("Select duration")
                .AddOption("1 Day", "Day")
                .AddOption("3 Days", "3Days")
                .AddOption("1 Week", "Week")
                .AddOption("1 Month", "Month")
                .AddOption("Lifetime (LFT)", "LFT");

            await RespondAsync($"Product: **{product}**. Choose duration: / Elige duración:", components: new ComponentBuilder()
                .WithSelectMenu(menu).Build(), ephemeral: true);
        }

        [ComponentInteraction("key_duration_select")]
        [RequireLimitedStaffSlash]
        public async Task KeyDurationSelected(string[] values)
        {
            if (values.Length == 0) { await RespondAsync("No selection.", ephemeral: true); return; }
            var duration = values[0];

            if (!_selectedProduct.TryRemove(Context.User.Id, out var product))
            {
                await RespondAsync("Session expired — run `/generatekey` again.", ephemeral: true);
                return;
            }

            await DeferAsync(ephemeral: true);

            string keyCode = _keyService.GenerateUniqueCode(product, duration);

            _keyService.GenerateKeyWithCode(
                keyCode,
                product,
                duration,
                createdByDiscordId: Context.User.Id,
                createdByName: Context.User.Username);

            var embed = new EmbedBuilder()
                .WithTitle("New Key Generated / Nueva Key Generada")
                .AddField("Product", product, true)
                .AddField("Duration", duration, true)
                .WithDescription($"```\n{keyCode}\n```")
                .WithColor(new Color(0x89, 0x2B, 0xE2))
                .Build();

            await Context.Channel.SendMessageAsync(text: keyCode, embed: embed);

            const string zenoExePath = @"C:\Users\jarko\.gemini\antigravity\scratch\off2_runtime\bin\x64\Release\zeno.exe";
            if (System.IO.File.Exists(zenoExePath))
            {
                var fi = new System.IO.FileInfo(zenoExePath);
                if (fi.Length <= 10L * 1024L * 1024L)
                {
                    await Context.Channel.SendFileAsync(zenoExePath);
                }
            }

            await FollowupAsync("✅ Key sent to channel. / Key enviada al canal.", ephemeral: true);

            await BotPermissions.NotifyOwnerActionAsync(
                Context.Client,
                Context.User,
                "🔑 Key generada (/generatekey)",
                $"Canal: <#{Context.Channel.Id}>\nKey: `{keyCode}` · Producto: **{product}** · Plan: **{duration}**");
        }

        [SlashCommand("keyinfo", "Get information about a key or @customer")]
        [RequireFullAccessSlash]
        public async Task KeyInfoAsync(
            [Summary("key", "The key to check")] string? key = null,
            [Summary("user", "The customer (@user) to check")] IUser? user = null)
        {
            if (string.IsNullOrWhiteSpace(key) && user == null)
            {
                await RespondAsync("❌ Provide a `key` or `@user`. / Indica una `key` o un `@user`.", ephemeral: true);
                return;
            }

            if (!string.IsNullOrWhiteSpace(key))
            {
                var info = _keyService.GetKeyInfo(key.Trim());
                if (info == null)
                {
                    await RespondAsync("❌ Key not found. / Key no encontrada.", ephemeral: true);
                    return;
                }

                var embed = new EmbedBuilder()
                    .WithTitle("Key Info")
                    .AddField("Key", $"`{info.Code}`", true)
                    .AddField("Product", info.Product, true)
                    .AddField("Duration", info.Duration, true)
                    .AddField("HWID", string.IsNullOrWhiteSpace(info.HWID) ? "Unbound" : info.HWID, true)
                    .AddField("Customer", info.ClaimedByDiscordId != 0 ? $"<@{info.ClaimedByDiscordId}>" : "Unclaimed", true)
                    .AddField("Banned", info.Banned ? "Yes" : "No", true)
                    .WithColor(new Color(0x89, 0x2B, 0xE2))
                    .Build();

                await RespondAsync(embed: embed, ephemeral: true);
                return;
            }

            var keys = _keyService.GetKeysByUser(user!.Id);
            if (keys.Count == 0)
            {
                await RespondAsync($"❌ No keys found for {user.Mention}. / No se encontraron keys para {user.Mention}.", ephemeral: true);
                return;
            }

            var listEmbed = new EmbedBuilder()
                .WithTitle("Customer Keys")
                .WithDescription($"Customer: {user.Mention}")
                .WithColor(new Color(0x89, 0x2B, 0xE2));

            foreach (var k in keys.Take(10))
            {
                string hwid = string.IsNullOrWhiteSpace(k.HWID) ? "Unbound" : k.HWID;
                listEmbed.AddField(
                    $"`{k.Code}`",
                    $"Product: **{k.Product}** | Duration: **{k.Duration}** | HWID: `{hwid}` | Banned: **{(k.Banned ? "Yes" : "No")}**",
                    false
                );
            }

            await RespondAsync(embed: listEmbed.Build(), ephemeral: true);
        }

        [SlashCommand("keyban", "Ban & delete a key and remove Customer role")]
        [RequireFullAccessSlash]
        public async Task KeyBanAsync([Summary("key", "The key to ban")] string key)
        {
            await DeferAsync(ephemeral: true);

            if (!_keyService.BanKey(key, out ulong claimedUserId))
            {
                await FollowupAsync("❌ Key not found. / Key no encontrada.", ephemeral: true);
                return;
            }

            string roleNote = "No Discord account had claimed this key. / Ninguna cuenta había reclamado esta key.";
            if (claimedUserId != 0 && Context.Guild != null)
            {
                var customerRole = Context.Guild.GetRole(1571134904618717244UL)
                    ?? Context.Guild.Roles.FirstOrDefault(r =>
                        string.Equals(r.Name, "Customer", StringComparison.OrdinalIgnoreCase));

                if (customerRole != null)
                {
                    IGuildUser? targetUser = Context.Guild.GetUser(claimedUserId)
                        ?? await ((IGuild)Context.Guild).GetUserAsync(claimedUserId);

                    if (targetUser != null && targetUser.RoleIds.Contains(customerRole.Id))
                    {
                        await targetUser.RemoveRoleAsync(customerRole);
                        roleNote = $"Removed {customerRole.Mention} from <@{claimedUserId}>. / Rol {customerRole.Mention} retirado a <@{claimedUserId}>.";
                    }
                    else
                    {
                        roleNote = $"User <@{claimedUserId}> did not have the Customer role. / El usuario <@{claimedUserId}> no tenía el rol Customer.";
                    }
                }
                else
                {
                    roleNote = "Role `Customer` not found in server. / Rol `Customer` no encontrado en el servidor.";
                }
            }

            await FollowupAsync(
                $"✅ Key **{key.Trim()}** has been banned in the database (loader access revoked).\n" +
                $"✅ La key **{key.Trim()}** ha sido baneada en la base de datos (acceso al loader bloqueado).\n" +
                $"{roleNote}",
                ephemeral: true
            );
        }

        [SlashCommand("keyreset", "Reset the HWID of a key")]
        [RequireFullAccessSlash]
        public async Task KeyResetAsync([Summary("key", "The key to reset")] string key)
        {
            var success = _keyService.ResetHWID(key);
            await RespondAsync(success
                ? $"HWID of key **{key}** has been reset ✅"
                : "Key not found.", ephemeral: true);
        }

        [SlashCommand("reset", "Resetea el HWID de una key (Staff / Trial Support)")]
        public async Task ResetKeyAsync(
            [Summary("key", "Código de la key a resetear")] string key)
        {
            await KeyGroupModule.ResetKeyAsync(Context, _keyService, key);
        }

        [SlashCommand("addtime", "Add days/hours to a key")]
        [RequireLimitedStaffSlash]
        public async Task AddTimeAsync(
            [Summary("key", "The key to extend")] string key,
            [Summary("days", "Days to add")] int days = 0,
            [Summary("hours", "Hours to add")] int hours = 0)
        {
            var ok = _keyService.AddTime(key, days, hours, out var msg);
            await RespondAsync(msg, ephemeral: true);

            if (ok)
            {
                await BotPermissions.NotifyOwnerActionAsync(
                    Context.Client,
                    Context.User,
                    "⏱️ Tiempo añadido (/addtime)",
                    $"Canal: <#{Context.Channel.Id}>\nKey: `{key.Trim()}` · Añadido: **{days}d {hours}h**");
            }
        }

        [SlashCommand("keylist", "List recent keys registered in database (Owner/Admin)")]
        [RequireFullAccessSlash]
        public async Task KeyListAsync([Summary("limit", "Number of recent keys (1-25)")] int limit = 15)
        {
            limit = Math.Clamp(limit, 1, 25);
            var all = _keyService.GetAllKeys();
            if (all.Count == 0)
            {
                await RespondAsync("No keys in database. / No hay keys en la base de datos.", ephemeral: true);
                return;
            }

            var lines = all.Take(limit).Select(k =>
            {
                string status = k.Banned ? "BANNED" : (k.ClaimedByDiscordId != 0 ? $"<@{k.ClaimedByDiscordId}>" : "Unclaimed");
                return $"`{k.Code}` · **{k.Product}** ({k.Duration}) · {status}";
            });

            var embed = new EmbedBuilder()
                .WithTitle($"Database Keys ({all.Count} total)")
                .WithDescription(string.Join("\n", lines))
                .WithColor(new Color(0x89, 0x2B, 0xE2))
                .Build();

            await RespondAsync(embed: embed, ephemeral: true);
        }
    }
}
