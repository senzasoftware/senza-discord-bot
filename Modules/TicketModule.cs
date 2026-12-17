using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Discord;
using Discord.Commands;
using Discord.Interactions;
using Discord.WebSocket;
using NiceTryBot.Models;
using NiceTryBot.Services;

namespace NiceTryBot.Modules
{
    public class TicketTextCommandModule : ModuleBase<SocketCommandContext>
    {
        [Command("tickets")]
        [RequireFullAccessCmd]
        public async Task PostTicketPanelAsync()
        {
            // Intentar borrar el mensaje de comando inmediatamente
            var msgToDelete = Context.Message;
            _ = Task.Run(async () =>
            {
                try { await msgToDelete.DeleteAsync(); } catch { }
            });

            var embed = TicketInteractionModule.BuildPanelEmbed();
            var components = TicketInteractionModule.BuildPanelComponents();

            if (File.Exists(TicketInteractionModule.BannerPath))
            {
                await Context.Channel.SendFileAsync(
                    TicketInteractionModule.BannerPath,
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

    public class TicketInteractionModule : InteractionModuleBase<SocketInteractionContext>
    {
        internal static readonly string BannerPath = Path.Combine(AppContext.BaseDirectory, "Assets", "ticket_banner.jpg");
        private const string BannerUrl = "attachment://ticket_banner.jpg";

        // Static emojis are <:. Animated ones only render as <a:.
        // Siren is announcement. Ballistic is balistic_info. Staff is staffteam65.
        private static readonly Emote EmojiSirena    = Emote.Parse("<a:announcement:1571543410438053949>");
        private static readonly Emote EmojiSparkles  = Emote.Parse("<a:sparkles:1571543393526620400>");
        private static readonly Emote EmojiCoin      = Emote.Parse("<:goldcoin52:1571543432911134761>");
        private static readonly Emote EmojiStaff     = Emote.Parse("<:staffteam65:1571543430440423677>");
        private static readonly Emote EmojiBallistic = Emote.Parse("<a:balistic_info:1571543420894445688>");

        private readonly DatabaseService _db;

        // Pending close approvals requested by trial support: channelId -> (requesterId, utc ticks)
        private static readonly ConcurrentDictionary<ulong, (ulong requester, long atUtc)> s_pendingClose = new();

        public TicketInteractionModule(DatabaseService db)
        {
            _db = db;
        }

        /* Tickets created before the Trial Support role existed kept the old
         * permission overwrites. Re-apply the role on every open ticket at boot
         * so existing threads become visible to trial support too. */
        internal static async Task SyncTrialSupportOverwritesAsync(DiscordSocketClient client, DatabaseService db)
        {
            int applied = 0;
            var staffPerms = new OverwritePermissions(
                viewChannel: PermValue.Allow,
                sendMessages: PermValue.Allow,
                attachFiles: PermValue.Allow,
                readMessageHistory: PermValue.Allow,
                manageMessages: PermValue.Allow);

            foreach (var t in db.GetAllTickets().Where(x => x.IsOpen))
            {
                try
                {
                    var guild = client.GetGuild(t.GuildId);
                    var channel = guild?.GetTextChannel(t.ChannelId);
                    if (guild == null || channel == null) continue;

                    bool touched = false;
                    var trialRole = guild.GetRole(BotPermissions.TrialSupportRoleId);
                    if (trialRole != null)
                    {
                        await channel.AddPermissionOverwriteAsync(trialRole, staffPerms);
                        touched = true;
                    }
                    var staffRole = guild.GetRole(BotPermissions.LimitedStaffRoleId);
                    if (staffRole != null)
                    {
                        await channel.AddPermissionOverwriteAsync(staffRole, staffPerms);
                        touched = true;
                    }
                    if (touched) applied++;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"ticket role overwrite {t.ChannelId}: {ex.Message}");
                }
            }
            Console.WriteLine($"Staff/Trial Support overwrites applied to {applied} open tickets.");
        }

        internal static Embed BuildPanelEmbed()
        {
            return new EmbedBuilder()
                .WithTitle($"{EmojiSirena} Senza Support — Open a Ticket")
                .WithDescription(
                    $"{EmojiSparkles} Choose a category from the menu below to open a ticket.\n\n" +
                    $"{EmojiCoin} **Buy** — Purchase cheats, software & products\n" +
                    $"{EmojiStaff} **Partner** — Business partnerships & collaborations\n" +
                    $"{EmojiBallistic} **Assistance** — Technical support, questions & reports\n\n" +
                    "Every trade is protected by our **auto middleman**: payment is held by the bot and " +
                    "released to the seller only after you confirm delivery."
                )
                .WithImageUrl(BannerUrl)
                .WithFooter("Senza Cheats • #1 Software Provider")
                .WithColor(new Color(0x89, 0x2B, 0xE2))
                .Build();
        }

        internal static MessageComponent BuildPanelComponents()
        {
            var menu = new SelectMenuBuilder()
                .WithCustomId("ticket_create")
                .WithPlaceholder("Select what you need")
                .WithMinValues(1)
                .WithMaxValues(1)
                .AddOption(
                    "Buy",
                    "buy",
                    "Purchase cheats, software & products",
                    EmojiCoin
                )
                .AddOption(
                    "Partner",
                    "partner",
                    "Business partnerships & collaborations",
                    EmojiStaff
                )
                .AddOption(
                    "Assistance",
                    "assistance",
                    "Technical support, questions & reports",
                    EmojiBallistic
                );

            return new ComponentBuilder()
                .WithButton("My Tickets", "ticket_my", ButtonStyle.Success, Emoji.Parse("💬"), row: 0)
                .WithSelectMenu(menu, row: 1)
                .Build();
        }

        [SlashCommand("purgetickets", "Borra todos los tickets del servidor")]
        [RequireFullAccessSlash]
        public async Task PurgeTicketsAsync()
        {
            await DeferAsync(ephemeral: true);

            if (Context.Guild == null)
            {
                await FollowupAsync("Solo disponible en un servidor.", ephemeral: true);
                return;
            }

            var guild = Context.Guild;
            var all = guild.Channels.Cast<IGuildChannel>().ToList();

            var ticketCategories = all
                .OfType<ICategoryChannel>()
                .Where(c => IsTicketCategoryName(c.Name))
                .ToList();
            var ticketCategoryIds = new HashSet<ulong>(ticketCategories.Select(c => c.Id));

            var channels = new List<IGuildChannel>();
            var seen = new HashSet<ulong>();

            foreach (var ch in all)
            {
                if (ch is ICategoryChannel)
                    continue;
                bool inTicketCategory = ch is INestedChannel nested
                    && nested.CategoryId.HasValue
                    && ticketCategoryIds.Contains(nested.CategoryId.Value);
                if (!inTicketCategory && !IsTicketChannelName(ch.Name))
                    continue;
                if (seen.Add(ch.Id))
                    channels.Add(ch);
            }

            foreach (var rec in _db.GetOpenTickets(guild.Id))
            {
                if (!seen.Add(rec.ChannelId))
                    continue;
                var cached = guild.GetChannel(rec.ChannelId);
                if (cached != null)
                    channels.Add(cached);
            }

            int deleted = 0;
            int failed = 0;
            int catsDeleted = 0;
            int closed = 0;

            await FollowupAsync(
                $"Borrando `{channels.Count}` canales y `{ticketCategories.Count}` categorías.",
                ephemeral: true);

            try
            {
                foreach (var ch in channels)
                {
                    if (await DeleteChannelRetry(ch))
                        deleted++;
                    else
                        failed++;
                }

                foreach (var cat in ticketCategories)
                {
                    if (await DeleteChannelRetry(cat))
                        catsDeleted++;
                    else
                        failed++;
                }

                closed = _db.CloseAllOpenTickets(guild.Id);
            }
            catch (Exception ex)
            {
                await FollowupAsync(
                    $"Se paró a medias. Canales borrados: `{deleted}`. Error: `{ex.Message}`",
                    ephemeral: true);
                return;
            }

            await FollowupAsync(
                $"Listo. Canales borrados: `{deleted}`. Categorías borradas: `{catsDeleted}`. Registros cerrados: `{closed}`. Fallos: `{failed}`.",
                ephemeral: true);
        }

        [SlashCommand("changeticket", "Staff / Trial Support: cambia el nombre del canal del ticket actual")]
        public async Task ChangeTicketAsync(
            [Discord.Interactions.Summary("nombre", "Nuevo nombre para este ticket")] string nombre)
        {
            if (Context.Guild == null || Context.Channel is not SocketTextChannel textCh)
            {
                await RespondAsync("❌ Solo disponible en un canal de texto del servidor.", ephemeral: true);
                return;
            }

            if (!BotPermissions.CanAccessTickets(Context.User) &&
                !BotPermissions.CanUseLimitedStaffCommands(Context.User))
            {
                await RespondAsync("❌ Este comando es solo para Staff / Trial Support.", ephemeral: true);
                return;
            }

            var ticket = _db.GetTicketByChannel(textCh.Id);
            bool inTicketCategory = textCh.Category?.Name.EndsWith(" tickets", StringComparison.OrdinalIgnoreCase) == true;
            if (ticket == null && !inTicketCategory && !IsTicketChannelName(textCh.Name))
            {
                await RespondAsync("❌ Este comando solo se puede usar dentro de un canal de ticket.", ephemeral: true);
                return;
            }

            string cleanName = SanitizeTicketChannelName(nombre);
            if (string.IsNullOrEmpty(cleanName))
            {
                await RespondAsync("❌ Nombre no válido. Usa letras, números o guiones.", ephemeral: true);
                return;
            }

            await DeferAsync(ephemeral: true);

            string oldName = textCh.Name;
            try
            {
                await textCh.ModifyAsync(props => props.Name = cleanName);
                await FollowupAsync($"✅ Ticket renombrado de `{oldName}` a **`{cleanName}`**.", ephemeral: true);
                await textCh.SendMessageAsync($"✏️ Ticket renombrado de `{oldName}` a **`{cleanName}`** por <@{Context.User.Id}>.");
            }
            catch (Exception ex)
            {
                await FollowupAsync($"❌ No se pudo cambiar el nombre del ticket: `{ex.Message}`", ephemeral: true);
            }
        }

        [ComponentInteraction("ticket_my")]
        public async Task MyTicketsAsync()
        {
            if (Context.Guild == null)
            {
                await RespondAsync("❌ Only available in a server. / Solo disponible en un servidor.", ephemeral: true);
                return;
            }

            var tickets = _db.GetUserTickets(Context.Guild.Id, Context.User.Id);
            var openList = tickets.Where(t => t.IsOpen).ToList();
            int closedCount = tickets.Count(t => !t.IsOpen);

            var sb = new StringBuilder();
            if (openList.Count == 0)
            {
                sb.AppendLine("You have no open tickets. / *No tienes tickets abiertos.*");
            }
            else
            {
                sb.AppendLine("**Open Tickets / Tickets abiertos:**");
                foreach (var t in openList)
                {
                    sb.AppendLine($"- **{FormatSubject(t.Subject)}** → <#{t.ChannelId}>");
                }
            }
            sb.AppendLine($"\nClosed tickets / Tickets cerrados: `{closedCount}`");

            var embed = new EmbedBuilder()
                .WithTitle("My Tickets / Mis Tickets")
                .WithDescription(sb.ToString())
                .WithColor(new Color(0x89, 0x2B, 0xE2))
                .Build();

            await RespondAsync(embed: embed, ephemeral: true);
        }

        [ComponentInteraction("ticket_create")]
        public async Task CreateTicketAsync(string[] selectedValues)
        {
            await DeferAsync(ephemeral: true);

            if (Context.Guild == null)
            {
                await FollowupAsync("❌ Only available in a server. / Solo disponible en un servidor.", ephemeral: true);
                return;
            }

            string subject = (selectedValues != null && selectedValues.Length > 0)
                ? selectedValues[0].ToLowerInvariant()
                : "support";

            // Comprobar si ya tiene un ticket abierto para ese tema
            var existing = _db.GetOpenTicketBySubject(Context.Guild.Id, Context.User.Id, subject);
            if (existing != null)
            {
                var liveCh = Context.Guild.GetTextChannel(existing.ChannelId);
                if (liveCh != null)
                {
                    await FollowupAsync(
                        $"⚠️ You already have an open **{FormatSubject(subject)}** ticket: <#{liveCh.Id}> / Ya tienes un ticket abierto para ese tema: <#{liveCh.Id}>.",
                        ephemeral: true
                    );
                    return;
                }
                existing.IsOpen = false;
                existing.ClosedAtUtc = DateTime.UtcNow;
                _db.UpdateTicket(existing);
            }

            try
            {
                string catName = $"{subject} tickets";
                var existingCat = Context.Guild.CategoryChannels.FirstOrDefault(c =>
                    string.Equals(c.Name, catName, StringComparison.OrdinalIgnoreCase));

                ulong categoryId;
                if (existingCat != null)
                {
                    categoryId = existingCat.Id;
                }
                else
                {
                    var catOverwrites = new List<Overwrite>
                    {
                        new Overwrite(Context.Guild.EveryoneRole.Id, PermissionTarget.Role,
                            new OverwritePermissions(viewChannel: PermValue.Deny)),
                        new Overwrite(Context.Client.CurrentUser.Id, PermissionTarget.User,
                            new OverwritePermissions(viewChannel: PermValue.Allow, manageChannel: PermValue.Allow))
                    };
                    if (Context.Guild.GetRole(BotPermissions.OwnerRoleId) != null)
                    {
                        catOverwrites.Add(new Overwrite(BotPermissions.OwnerRoleId, PermissionTarget.Role,
                            new OverwritePermissions(viewChannel: PermValue.Allow)));
                    }
                    if (Context.Guild.GetRole(BotPermissions.AdminRoleId) != null)
                    {
                        catOverwrites.Add(new Overwrite(BotPermissions.AdminRoleId, PermissionTarget.Role,
                            new OverwritePermissions(viewChannel: PermValue.Allow)));
                    }
                    if (Context.Guild.GetRole(BotPermissions.SupportRoleId) != null)
                    {
                        catOverwrites.Add(new Overwrite(BotPermissions.SupportRoleId, PermissionTarget.Role,
                            new OverwritePermissions(viewChannel: PermValue.Allow)));
                    }
                    if (Context.Guild.GetRole(BotPermissions.TrialSupportRoleId) != null)
                    {
                        catOverwrites.Add(new Overwrite(BotPermissions.TrialSupportRoleId, PermissionTarget.Role,
                            new OverwritePermissions(viewChannel: PermValue.Allow)));
                    }
                    if (Context.Guild.GetRole(BotPermissions.LimitedStaffRoleId) != null)
                    {
                        catOverwrites.Add(new Overwrite(BotPermissions.LimitedStaffRoleId, PermissionTarget.Role,
                            new OverwritePermissions(viewChannel: PermValue.Allow)));
                    }

                    var newCat = await Context.Guild.CreateCategoryChannelAsync(catName, props =>
                    {
                        props.PermissionOverwrites = catOverwrites;
                    });
                    categoryId = newCat.Id;
                }

                string safeUser = SanitizeChannelSlug(Context.User.Username);
                string channelName = $"{subject}-{safeUser}";

                var overwrites = new List<Overwrite>
                {
                    new Overwrite(Context.Guild.EveryoneRole.Id, PermissionTarget.Role,
                        new OverwritePermissions(viewChannel: PermValue.Deny)),
                    new Overwrite(Context.User.Id, PermissionTarget.User,
                        new OverwritePermissions(viewChannel: PermValue.Allow, sendMessages: PermValue.Allow, attachFiles: PermValue.Allow, readMessageHistory: PermValue.Allow)),
                    new Overwrite(Context.Client.CurrentUser.Id, PermissionTarget.User,
                        new OverwritePermissions(viewChannel: PermValue.Allow, sendMessages: PermValue.Allow, manageChannel: PermValue.Allow, manageMessages: PermValue.Allow, attachFiles: PermValue.Allow, readMessageHistory: PermValue.Allow))
                };

                if (Context.Guild.GetRole(BotPermissions.OwnerRoleId) != null)
                {
                    overwrites.Add(new Overwrite(BotPermissions.OwnerRoleId, PermissionTarget.Role,
                        new OverwritePermissions(viewChannel: PermValue.Allow, sendMessages: PermValue.Allow, attachFiles: PermValue.Allow, readMessageHistory: PermValue.Allow, manageMessages: PermValue.Allow)));
                }
                if (Context.Guild.GetRole(BotPermissions.AdminRoleId) != null)
                {
                    overwrites.Add(new Overwrite(BotPermissions.AdminRoleId, PermissionTarget.Role,
                        new OverwritePermissions(viewChannel: PermValue.Allow, sendMessages: PermValue.Allow, attachFiles: PermValue.Allow, readMessageHistory: PermValue.Allow, manageMessages: PermValue.Allow)));
                }
                if (Context.Guild.GetRole(BotPermissions.SupportRoleId) != null)
                {
                    overwrites.Add(new Overwrite(BotPermissions.SupportRoleId, PermissionTarget.Role,
                        new OverwritePermissions(viewChannel: PermValue.Allow, sendMessages: PermValue.Allow, attachFiles: PermValue.Allow, readMessageHistory: PermValue.Allow, manageMessages: PermValue.Allow)));
                }
                if (Context.Guild.GetRole(BotPermissions.TrialSupportRoleId) != null)
                {
                    overwrites.Add(new Overwrite(BotPermissions.TrialSupportRoleId, PermissionTarget.Role,
                        new OverwritePermissions(viewChannel: PermValue.Allow, sendMessages: PermValue.Allow, attachFiles: PermValue.Allow, readMessageHistory: PermValue.Allow, manageMessages: PermValue.Allow)));
                }
                if (Context.Guild.GetRole(BotPermissions.LimitedStaffRoleId) != null)
                {
                    overwrites.Add(new Overwrite(BotPermissions.LimitedStaffRoleId, PermissionTarget.Role,
                        new OverwritePermissions(viewChannel: PermValue.Allow, sendMessages: PermValue.Allow, attachFiles: PermValue.Allow, readMessageHistory: PermValue.Allow, manageMessages: PermValue.Allow)));
                }

                var created = await Context.Guild.CreateTextChannelAsync(channelName, props =>
                {
                    props.CategoryId = categoryId;
                    props.PermissionOverwrites = overwrites;
                    props.Topic = $"Ticket {FormatSubject(subject)} | {Context.User.Username} ({Context.User.Id})";
                });

                _db.AddTicket(new TicketRecord
                {
                    GuildId = Context.Guild.Id,
                    ChannelId = created.Id,
                    UserId = Context.User.Id,
                    Subject = subject,
                    IsOpen = true,
                    CreatedAtUtc = DateTime.UtcNow
                });

                var welcomeEmbed = new EmbedBuilder()
                    .WithTitle($"Ticket: {FormatSubject(subject)}")
                    .WithDescription(
                        $"Welcome <@{Context.User.Id}>! Please explain your request below and our team will assist you shortly.\n\n" +
                        "━━━━━━━━━━━━━━━━━━━━━━━━━━\n\n" +
                        $"¡Bienvenido <@{Context.User.Id}>! Explica tu consulta abajo y nuestro equipo te atenderá en breve.\n\n" +
                        $"Staff: {OwnerMention(Context.Guild)} · Trial Support: <@&{BotPermissions.TrialSupportRoleId}>"
                    )
                    .WithColor(new Color(0x89, 0x2B, 0xE2))
                    .WithFooter($"User ID: {Context.User.Id}")
                    .Build();

                var ticketBtns = new ComponentBuilder()
                    .WithButton("Claim / Reclamar", "ticket_claim", ButtonStyle.Secondary, Emoji.Parse("✋"))
                    .WithButton("Close / Cerrar", "ticket_close", ButtonStyle.Danger, Emoji.Parse("🔒"))
                    .Build();

                await created.SendMessageAsync(
                    text: $"<@{Context.User.Id}> {OwnerMention(Context.Guild)} <@&{BotPermissions.TrialSupportRoleId}>",
                    embed: welcomeEmbed,
                    components: ticketBtns
                );

                await FollowupAsync(
                    $"✅ Ticket created / Ticket creado: <#{created.Id}>",
                    ephemeral: true
                );
            }
            catch (Exception ex)
            {
                await FollowupAsync($"❌ Could not create ticket: {ex.Message}", ephemeral: true);
            }
        }

        [ComponentInteraction("ticket_claim")]
        public async Task ClaimTicketAsync()
        {
            if (!BotPermissions.IsStaff(Context.User))
            {
                await RespondAsync("❌ Only staff can claim tickets. / Solo el staff puede reclamar tickets.", ephemeral: true);
                return;
            }

            var ticket = _db.GetTicketByChannel(Context.Channel.Id);
            if (ticket != null)
            {
                ticket.ClaimedByUserId = Context.User.Id;
                _db.UpdateTicket(ticket);
            }

            var embed = new EmbedBuilder()
                .WithDescription($"✋ Claimed by <@{Context.User.Id}> / *Reclamado por <@{Context.User.Id}>*")
                .WithColor(new Color(0x89, 0x2B, 0xE2))
                .Build();

            await RespondAsync(embed: embed);
        }

        private void MarkTicketClosed(ulong channelId)
        {
            var ticket = _db.GetTicketByChannel(channelId);
            if (ticket == null) return;
            ticket.IsOpen = false;
            ticket.ClosedAtUtc = DateTime.UtcNow;
            _db.UpdateTicket(ticket);
        }

        private void ScheduleChannelDeletion(SocketTextChannel textCh)
        {
            var guild = textCh.Guild;
            _ = Task.Run(async () =>
            {
                await Task.Delay(5000);
                await DeleteTicketChannelAndEmptyCategoryAsync(guild, textCh);
            });
        }

        [ComponentInteraction("ticket_close")]
        public async Task CloseTicketAsync()
        {
            var ticket = _db.GetTicketByChannel(Context.Channel.Id);
            bool isOwner = ticket != null && ticket.UserId == Context.User.Id;
            bool fullStaff = BotPermissions.IsFullStaff(Context.User);
            bool trial = BotPermissions.IsTrialSupport(Context.User);

            if (!isOwner && !fullStaff && !trial)
            {
                await RespondAsync("❌ Only the ticket creator or staff can close it. / Solo el creador o el staff puede cerrarlo.", ephemeral: true);
                return;
            }

            /* Trial support can read/claim/work tickets, but closing needs the
             * owner's explicit approval through a DM. Staff (including LimitedStaffRoleId)
             * closes directly without approval. */
            if (trial && !isOwner && !fullStaff)
            {
                await DeferAsync(ephemeral: true);

                var chId = Context.Channel.Id;
                var chName = Context.Channel.Name;
                var requester = Context.User;
                s_pendingClose[chId] = (requester.Id, DateTime.UtcNow.Ticks);

                var ask = new EmbedBuilder()
                    .WithTitle("⏳ Cierre de ticket pendiente")
                    .WithDescription(
                        $"Trial support <@{requester.Id}> ({requester.Username}) quiere cerrar el ticket <#{chId}> (`#{chName}`).\n" +
                        "Confirma con **CONFIRMAR** o rechaza con **NO**.")
                    .WithColor(new Color(0x89, 0x2B, 0xE2))
                    .WithFooter($"UTC {DateTime.UtcNow:yyyy-MM-dd HH:mm}")
                    .Build();
                var buttons = new ComponentBuilder()
                    .WithButton("CONFIRMAR", $"ticket_close_approve_{chId}", ButtonStyle.Success)
                    .WithButton("NO", $"ticket_close_deny_{chId}", ButtonStyle.Danger)
                    .Build();

                foreach (var ownerId in BotPermissions.AllowedUserIds)
                {
                    try
                    {
                        var owner = await Context.Client.GetUserAsync(ownerId);
                        if (owner == null) continue;
                        var dm = await owner.CreateDMChannelAsync();
                        await dm.SendMessageAsync(embed: ask, components: buttons);
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"close approval DM failed ({ownerId}): {ex.Message}");
                    }
                }

                await FollowupAsync("⏳ Solicitud enviada al owner. El ticket sigue abierto hasta que confirme / Request sent to owner, ticket stays open.", ephemeral: true);
                return;
            }

            var embed = new EmbedBuilder()
                .WithDescription("🔒 Closing ticket in 5 seconds... / *Cerrando ticket en 5 segundos...*")
                .WithColor(new Color(0x89, 0x2B, 0xE2))
                .Build();
            await RespondAsync(embed: embed);

            MarkTicketClosed(Context.Channel.Id);

            if (Context.Channel is SocketTextChannel textCh) ScheduleChannelDeletion(textCh);

            var client = Context.Client;
            var actor = Context.User;
            var closedChId = Context.Channel.Id;
            var closedChName = Context.Channel.Name;
            var creatorLine = ticket != null ? $"\nCreador del ticket: <@{ticket.UserId}> · Tema: **{FormatSubject(ticket.Subject)}**" : string.Empty;
            var roleTag = BotPermissions.HasFullAccess(actor)
                ? "Owner"
                : (fullStaff ? "Staff" : "Creador");

            _ = Task.Run(() => BotPermissions.NotifyOwnerActionAsync(
                client,
                actor,
                "🔒 Ticket cerrado",
                $"Cerrado por **{roleTag}** sin necesidad de aprobación.\nCanal: <#{closedChId}> (`#{closedChName}`){creatorLine}"));
        }

        [ComponentInteraction("ticket_close_approve_*")]
        public async Task ApproveCloseAsync(string channelIdRaw)
        {
            if (!BotPermissions.HasFullAccess(Context.User))
            {
                await RespondAsync("❌ Solo el owner puede confirmar.", ephemeral: true);
                return;
            }

            await DeferAsync(ephemeral: true);

            if (!ulong.TryParse(channelIdRaw, out var channelId) ||
                !s_pendingClose.TryRemove(channelId, out var pending) ||
                DateTime.UtcNow.Ticks - pending.atUtc > TimeSpan.FromMinutes(30).Ticks)
            {
                await FollowupAsync("❌ Solicitud caducada o inexistente.", ephemeral: true);
                return;
            }

            var ticket = _db.GetTicketByChannel(channelId);
            MarkTicketClosed(channelId);
            string chName = channelId.ToString();
            if (Context.Client.GetChannel(channelId) is SocketTextChannel textCh)
            {
                chName = textCh.Name;
                try
                {
                    await textCh.SendMessageAsync($"🔒 Ticket cerrado por <@{pending.requester}> con la aprobación de <@{Context.User.Id}>.");
                    ScheduleChannelDeletion(textCh);
                }
                catch { }
            }
            await FollowupAsync($"✅ Ticket <#{channelId}> confirmado. Se cerrará en 5 segundos.", ephemeral: true);

            var client = Context.Client;
            var approver = Context.User;
            var creatorLine = ticket != null ? $"\nCreador del ticket: <@{ticket.UserId}> · Tema: **{FormatSubject(ticket.Subject)}**" : string.Empty;
            _ = Task.Run(() => BotPermissions.NotifyOwnerActionAsync(
                client,
                approver,
                "🔒 Ticket cerrado (Trial Support aprobado)",
                $"Solicitado por Trial Support <@{pending.requester}> y aprobado por <@{approver.Id}>.\nCanal: <#{channelId}> (`#{chName}`){creatorLine}"));
        }

        [ComponentInteraction("ticket_close_deny_*")]
        public async Task DenyCloseAsync(string channelIdRaw)
        {
            if (!BotPermissions.HasFullAccess(Context.User))
            {
                await RespondAsync("❌ Solo el owner puede rechazar.", ephemeral: true);
                return;
            }
            await DeferAsync(ephemeral: true);
            if (ulong.TryParse(channelIdRaw, out var channelId))
                s_pendingClose.TryRemove(channelId, out _);
            await FollowupAsync($"❌ Cierre rechazado para <#{channelIdRaw}>. El ticket sigue abierto.", ephemeral: true);
        }

        internal static async Task CloseOpenTicketsOnUserLeftAsync(DatabaseService db, SocketGuild guild, SocketUser user)
        {
            var openTickets = db.GetUserTickets(guild.Id, user.Id)
                .Where(t => t.IsOpen)
                .ToList();

            var handledChannelIds = new HashSet<ulong>();
            foreach (var ticket in openTickets)
            {
                ticket.IsOpen = false;
                ticket.ClosedAtUtc = DateTime.UtcNow;
                db.UpdateTicket(ticket);
                handledChannelIds.Add(ticket.ChannelId);

                var ch = guild.GetTextChannel(ticket.ChannelId);
                if (ch != null)
                {
                    try
                    {
                        var embed = new EmbedBuilder()
                            .WithDescription($"🔒 <@{user.Id}> (`{user.Username}`) left the server — closing ticket automatically.\n🔒 <@{user.Id}> (`{user.Username}`) salió del servidor — cerrando ticket automáticamente.")
                            .WithColor(new Color(0x89, 0x2B, 0xE2))
                            .Build();
                        await ch.SendMessageAsync(embed: embed);
                    }
                    catch { }

                    await Task.Delay(2000);
                    await DeleteTicketChannelAndEmptyCategoryAsync(guild, ch);
                }
            }

            // Fallback: close any untrackable ticket channel whose topic mentions this user ID
            string idMarker = $"({user.Id})";
            foreach (var ch in guild.TextChannels.ToList())
            {
                if (handledChannelIds.Contains(ch.Id)) continue;
                if (IsTicketChannelName(ch.Name) &&
                    !string.IsNullOrEmpty(ch.Topic) &&
                    ch.Topic.Contains(idMarker, StringComparison.Ordinal))
                {
                    await DeleteTicketChannelAndEmptyCategoryAsync(guild, ch);
                }
            }
        }

        private static async Task DeleteTicketChannelAndEmptyCategoryAsync(SocketGuild? guild, SocketTextChannel textCh)
        {
            ulong? catId = textCh.CategoryId;
            ulong closedChId = textCh.Id;

            try { await textCh.DeleteAsync(); } catch { }

            if (catId.HasValue && guild != null)
            {
                try
                {
                    var cat = guild.GetCategoryChannel(catId.Value);
                    if (cat != null && cat.Name.EndsWith(" tickets", StringComparison.OrdinalIgnoreCase))
                    {
                        bool hasOtherChannels = cat.Channels.Any(c => c.Id != closedChId);
                        if (!hasOtherChannels)
                        {
                            await cat.DeleteAsync();
                        }
                    }
                }
                catch { }
            }
        }

        private static string OwnerMention(SocketGuild guild)
        {
            var role = guild.Roles.FirstOrDefault(r =>
                r.Name.Equals("Owner", StringComparison.OrdinalIgnoreCase));
            return role != null ? role.Mention : $"<@&{BotPermissions.OwnerRoleId}>";
        }

        private static readonly string[] TicketPrefixes =
        {
            "buy-", "partner-", "assistance-", "payment-",
            "support-", "reseller-", "media-", "cp-"
        };

        private static readonly string[] TicketCategoryNames =
        {
            "buy", "partner", "assistance", "payment",
            "support", "reseller", "media", "cp"
        };

        private static bool IsTicketChannelName(string? name)
        {
            if (string.IsNullOrEmpty(name))
                return false;
            foreach (var prefix in TicketPrefixes)
            {
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static bool IsTicketCategoryName(string? name)
        {
            if (string.IsNullOrEmpty(name))
                return false;
            if (name.Contains("ticket", StringComparison.OrdinalIgnoreCase))
                return true;
            foreach (var subject in TicketCategoryNames)
            {
                if (name.Equals(subject, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static async Task<bool> DeleteChannelRetry(IGuildChannel channel)
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    await channel.DeleteAsync();
                    await Task.Delay(400);
                    return true;
                }
                catch (Discord.Net.HttpException ex) when ((int)ex.HttpCode == 429)
                {
                    await Task.Delay(2000);
                }
                catch
                {
                    return false;
                }
            }
            return false;
        }

        private static string FormatSubject(string subject) => subject switch
        {
            "buy" => "Buy",
            "partner" => "Partner",
            "assistance" => "Assistance",
            "payment" => "Payment",
            "support" => "Support",
            "reseller" => "Reseller",
            "media" => "Media",
            _ => subject
        };

        private static string SanitizeChannelSlug(string raw)
        {
            var sb = new StringBuilder();
            foreach (char c in raw.ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(c)) sb.Append(c);
                else if (c == '-' || c == '_') sb.Append('-');
                if (sb.Length >= 16) break;
            }
            return sb.Length > 0 ? sb.ToString() : "user";
        }

        private static string SanitizeTicketChannelName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var sb = new StringBuilder();
            bool prevDash = false;
            foreach (char c in raw.Trim().ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(c))
                {
                    sb.Append(c);
                    prevDash = false;
                }
                else if (c == ' ' || c == '-' || c == '_')
                {
                    if (!prevDash && sb.Length > 0)
                    {
                        sb.Append('-');
                        prevDash = true;
                    }
                }
                if (sb.Length >= 64) break;
            }
            return sb.ToString().Trim('-');
        }
    }
}
