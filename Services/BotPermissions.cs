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

        private static readonly ulong[] AllowedUserIds = new ulong[]
        {
            272526440824832000UL,
            1420498394329124894UL,
        };

        public static bool HasFullAccess(IUser? user)
        {
            if (user == null) return false;
            return AllowedUserIds.Contains(user.Id);
        }

        public static bool IsStaff(IUser? user)
        {
            if (user == null) return false;
            return AllowedUserIds.Contains(user.Id);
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
}
