using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using NiceTryBot.Services;

namespace NiceTryBot.Modules;

[Group("welcome", "Herramientas de bienvenida")]
[CommandContextType(InteractionContextType.Guild)]
public sealed class WelcomeModule(WelcomeService welcome) : InteractionModuleBase<SocketInteractionContext>
{
    [SlashCommand("preview", "Muestra una vista previa privada de la bienvenida")]
    public async Task PreviewAsync()
    {
        if (!BotPermissions.HasFullAccess(Context.User) || Context.User is not SocketGuildUser member)
        {
            await RespondAsync("Solo el equipo autorizado puede previsualizar la bienvenida.", ephemeral: true);
            return;
        }

        await DeferAsync(ephemeral: true);
        using var banner = welcome.OpenPreviewBanner(member.Guild);
        var message = welcome.BuildMessage(member, banner is not null);
        if (banner is not null)
            await FollowupWithFileAsync(banner, WelcomeService.BannerName, embed: message.Embed,
                components: message.Buttons, allowedMentions: AllowedMentions.None, ephemeral: true);
        else
            await FollowupAsync(embed: message.Embed, components: message.Buttons,
                allowedMentions: AllowedMentions.None, ephemeral: true);
    }

    [SlashCommand("status", "Revisa el canal, el banner y los permisos de la bienvenida")]
    public async Task StatusAsync()
    {
        var status = BotPermissions.HasFullAccess(Context.User) && Context.Guild is { } guild
            ? welcome.GetStatus(guild)
            : "Solo el equipo autorizado puede consultar la configuración.";
        await RespondAsync(status, allowedMentions: AllowedMentions.None, ephemeral: true);
    }
}
