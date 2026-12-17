using Discord;
using Discord.Commands;
using Discord.Interactions;
using Discord.WebSocket;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace NiceTryBot.Services
{
    public static class BotPermissions
    {
        public const ulong OwnerRoleId = 1579626406747447497UL;
        public const ulong AdminRoleId = 1579627337597722776UL;
        public const ulong SupportRoleId = 1579667582938517594UL;
        public const ulong TrialSupportRoleId = 1571606456170582136UL;
        public const ulong LimitedStaffRoleId = 1571135319120674886UL;
        public const ulong CloseApproverUserId = 1420498394329124894UL;

        public static readonly ulong[] AllowedUserIds = new ulong[]
        {
            272526440824832000UL,
            1420498394329124894UL,
        };

        public static bool HasFullAccess(IUser? user)
        {
            if (user == null) return false;
            return AllowedUserIds.Contains(user.Id);
        }

        public static bool IsFullStaff(IUser? user)
        {
            if (HasFullAccess(user)) return true;
            if (user is IGuildUser guildUser)
            {
                return guildUser.RoleIds.Any(id =>
                    id == OwnerRoleId ||
                    id == AdminRoleId ||
                    id == SupportRoleId ||
                    id == LimitedStaffRoleId);
            }
            return false;
        }

        public static bool IsTrialSupport(IUser? user)
        {
            return user is IGuildUser guildUser &&
                   guildUser.RoleIds.Contains(TrialSupportRoleId);
        }

        public static bool CanAccessTickets(IUser? user)
        {
            return IsFullStaff(user) || IsTrialSupport(user);
        }

        public static bool CanUseLimitedStaffCommands(IUser? user)
        {
            if (HasFullAccess(user)) return true;
            if (user is IGuildUser guildUser)
                return guildUser.RoleIds.Contains(LimitedStaffRoleId);
            return false;
        }

        public static bool IsStaff(IUser? user)
        {
            return CanAccessTickets(user);
        }

        public static async Task NotifyOwnerActionAsync(
            IDiscordClient client,
            IUser actor,
            string title,
            string details)
        {
            var display = actor is SocketGuildUser gu && !string.IsNullOrWhiteSpace(gu.DisplayName)
                ? gu.DisplayName
                : actor.Username;

            var eb = new EmbedBuilder()
                .WithTitle(title)
                .WithDescription($"**{display}** ({actor.Username}, ID `{actor.Id}`)\n{details}")
                .WithColor(new Color(0x89, 0x2B, 0xE2))
                .WithFooter($"UTC {DateTime.UtcNow:yyyy-MM-dd HH:mm}")
                .Build();

            foreach (var ownerId in AllowedUserIds)
            {
                try
                {
                    var owner = await client.GetUserAsync(ownerId);
                    if (owner == null) continue;
                    var dm = await owner.CreateDMChannelAsync();
                    await dm.SendMessageAsync(embed: eb);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"owner DM notify failed ({ownerId}): {ex.Message}");
                }
            }
        }
    }

    public sealed class RequireFullAccessCmdAttribute : Discord.Commands.PreconditionAttribute
    {
        public override Task<Discord.Commands.PreconditionResult> CheckPermissionsAsync(
            ICommandContext context,
            CommandInfo command,
            IServiceProvider services)
        {
            return Task.FromResult(BotPermissions.HasFullAccess(context.User)
                ? Discord.Commands.PreconditionResult.FromSuccess()
                : Discord.Commands.PreconditionResult.FromError("❌ No tienes permisos (requiere rol Owner, Admin o Administrador)."));
        }
    }

    public sealed class RequireFullAccessSlashAttribute : Discord.Interactions.PreconditionAttribute
    {
        public override Task<Discord.Interactions.PreconditionResult> CheckRequirementsAsync(
            IInteractionContext context,
            ICommandInfo commandInfo,
            IServiceProvider services)
        {
            return Task.FromResult(BotPermissions.HasFullAccess(context.User)
                ? Discord.Interactions.PreconditionResult.FromSuccess()
                : Discord.Interactions.PreconditionResult.FromError("❌ No tienes permisos (requiere rol Owner, Admin o Administrador)."));
        }
    }

    public sealed class RequireLimitedStaffSlashAttribute : Discord.Interactions.PreconditionAttribute
    {
        public override Task<Discord.Interactions.PreconditionResult> CheckRequirementsAsync(
            IInteractionContext context,
            ICommandInfo commandInfo,
            IServiceProvider services)
        {
            return Task.FromResult(BotPermissions.CanUseLimitedStaffCommands(context.User)
                ? Discord.Interactions.PreconditionResult.FromSuccess()
                : Discord.Interactions.PreconditionResult.FromError("❌ No tienes permisos para usar este comando."));
        }
    }
}
