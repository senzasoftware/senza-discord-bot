using Discord;
using Discord.WebSocket;

namespace NiceTryBot.Services;

public sealed class WelcomeService
{
    internal const string BannerName = "welcome_banner.png";
    private const ulong DefaultChannelId = 1571516841304653924UL;
    private static readonly string BannerPath = Path.Combine(AppContext.BaseDirectory, "Assets", BannerName);

    private readonly string? _configuredChannel = Environment.GetEnvironmentVariable("WELCOME_CHANNEL_ID");
    private readonly ulong? _rulesChannelId = ReadChannelId("WELCOME_RULES_CHANNEL_ID");
    private readonly ulong? _verifyChannelId = ReadChannelId("WELCOME_VERIFY_CHANNEL_ID");
    private readonly ulong? _supportChannelId = ReadChannelId("WELCOME_SUPPORT_CHANNEL_ID");

    private ulong? ChannelId => string.IsNullOrWhiteSpace(_configuredChannel)
        ? DefaultChannelId
        : ulong.TryParse(_configuredChannel, out var id) ? id : null;

    public async Task SendAsync(SocketGuildUser user)
    {
        if (user.IsBot || user.IsWebhook || GetChannel(user.Guild) is not { } channel)
            return;

        var permissions = user.Guild.CurrentUser.GetPermissions(channel);
        if (!permissions.ViewChannel || !permissions.SendMessages)
            throw new InvalidOperationException($"Missing View Channel or Send Messages in channel {channel.Id}.");

        using var banner = permissions.EmbedLinks && permissions.AttachFiles ? OpenBanner() : null;
        var message = BuildMessage(user, banner is not null);
        if (banner is not null)
        {
            await channel.SendFileAsync(banner, BannerName, embed: message.Embed,
                components: message.Buttons, allowedMentions: AllowedMentions.None);
        }
        else
        {
            await channel.SendMessageAsync(
                text: permissions.EmbedLinks ? null : message.Text,
                embed: permissions.EmbedLinks ? message.Embed : null,
                components: message.Buttons, allowedMentions: AllowedMentions.None);
        }
    }

    public string GetStatus(SocketGuild guild)
    {
        if (ChannelId is null)
            return "WELCOME_CHANNEL_ID no es un ID válido. La bienvenida está desactivada.";
        if (ChannelId == 0)
            return "La bienvenida está desactivada mediante WELCOME_CHANNEL_ID.";
        if (GetChannel(guild) is not { } channel)
            return $"El canal de bienvenida (`{ChannelId}`) no se encuentra en este servidor.";

        var permissions = guild.CurrentUser.GetPermissions(channel);
        if (!permissions.ViewChannel || !permissions.SendMessages)
            return $"El bot necesita los permisos Ver canal y Enviar mensajes en {channel.Mention}.";
        if (!permissions.EmbedLinks)
            return $"La bienvenida está activa en {channel.Mention} en texto. Dale al bot el permiso Insertar enlaces para mostrar la tarjeta.";
        if (!permissions.AttachFiles)
            return $"La bienvenida está activa en {channel.Mention}. Dale al bot el permiso Adjuntar archivos para mostrar el banner.";

        using var banner = OpenBanner();
        return banner is null
            ? $"La bienvenida está activa en {channel.Mention}. El archivo {BannerName} no está disponible."
            : $"La bienvenida está activa en {channel.Mention} con el banner.";
    }

    internal FileStream? OpenPreviewBanner(SocketGuild guild)
    {
        if (GetChannel(guild) is { } channel)
        {
            var permissions = guild.CurrentUser.GetPermissions(channel);
            if (!permissions.EmbedLinks || !permissions.AttachFiles)
                return null;
        }

        return OpenBanner();
    }

    internal (Embed Embed, string Text, MessageComponent? Buttons) BuildMessage(SocketGuildUser user, bool attachBanner)
    {
        var guild = user.Guild;
        var buttons = new ComponentBuilder();
        var addedChannels = new HashSet<ulong>();

        AddLink("Reglas / Rules", _rulesChannelId is { } rulesId ? guild.GetTextChannel(rulesId) : guild.RulesChannel);
        if (_verifyChannelId is { } verifyId)
            AddLink("Verificación / Verify", guild.GetTextChannel(verifyId));
        if (_supportChannelId is { } supportId)
            AddLink("Soporte / Support", guild.GetTextChannel(supportId));

        var description = $"**¡Qué bueno tenerte aquí, {user.Mention}!**\n" +
                          "Welcome to the Senza community!";
        if (addedChannels.Count > 0)
            description += "\n\nUsa los botones para empezar. / Use the buttons to get started.";

        const string title = "Bienvenido a Senza / Welcome to Senza";
        var memberCount = guild.MemberCount.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("es-ES"));
        var embed = new EmbedBuilder()
            .WithTitle(title)
            .WithDescription(description)
            .WithThumbnailUrl(user.GetGuildAvatarUrl() ?? user.GetAvatarUrl() ?? user.GetDefaultAvatarUrl())
            .WithColor(new Color(0x89, 0x2B, 0xE2))
            .WithFooter($"Senza Support • {memberCount} miembros / members", guild.IconUrl)
            .WithCurrentTimestamp();

        if (attachBanner)
            embed.WithImageUrl($"attachment://{BannerName}");

        return (embed.Build(), $"**{title}**\n{description}\n\n{memberCount} miembros / members",
            addedChannels.Count > 0 ? buttons.Build() : null);

        void AddLink(string label, SocketTextChannel? target)
        {
            if (target is null || target.Id == ChannelId || !user.GetPermissions(target).ViewChannel ||
                !addedChannels.Add(target.Id))
                return;

            buttons.WithButton(label, style: ButtonStyle.Link, url: $"https://discord.com/channels/{guild.Id}/{target.Id}");
        }
    }

    private SocketTextChannel? GetChannel(SocketGuild guild) =>
        ChannelId is > 0 and { } id && guild.GetTextChannel(id) is { } channel && channel is not SocketThreadChannel
            ? channel
            : null;

    private static ulong? ReadChannelId(string variable) =>
        ulong.TryParse(Environment.GetEnvironmentVariable(variable), out var id) && id > 0 ? id : null;

    private static FileStream? OpenBanner()
    {
        try
        {
            return File.OpenRead(BannerPath);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
