using Discord;
using Discord.Commands;
using Discord.Interactions;
using Discord.WebSocket;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NiceTryBot.Services;
using NiceTryBot.Modules;

namespace NiceTryBot
{
    internal class Program
    {
        private DiscordSocketClient _client;
        private InteractionService _interactions;
        private CommandService _commands;
        private IServiceProvider _services;

        public static async Task Main(string[] args)
        {
            using var singleInstance = new Mutex(true, "Local\\NiceTryBot_SingleInstance", out var createdNew);
            if (!createdNew) return;

            try
            {
                await new Program().RunAsync();
            }
            catch (Exception ex)
            {
                await LogAsync(new LogMessage(LogSeverity.Critical, "Main", "Fatal crash", ex));
            }
        }

        public async Task RunAsync()
        {
            var intents = GatewayIntents.Guilds
                        | GatewayIntents.GuildMembers
                        | GatewayIntents.GuildMessages
                        | GatewayIntents.DirectMessages
                        | GatewayIntents.MessageContent;
            if (string.Equals(Environment.GetEnvironmentVariable("ENABLE_PRESENCE_INTENT"), "true", StringComparison.OrdinalIgnoreCase))
            {
                intents |= GatewayIntents.GuildPresences;
            }

            _client = new DiscordSocketClient(new DiscordSocketConfig
            {
                LogLevel = LogSeverity.Verbose,
                GatewayIntents = intents
            });

            ForbiddenWordModule.Register(_client);

            _interactions = new InteractionService(_client.Rest, new InteractionServiceConfig
            {
                DefaultRunMode = Discord.Interactions.RunMode.Async
            });
            _commands = new CommandService();

            _services = new ServiceCollection()
                .AddSingleton(_client)
                .AddSingleton(_interactions)
                .AddSingleton(_commands)
                .AddSingleton<KeyService>()
                .AddSingleton<DatabaseService>()
                .AddSingleton<GeoIpService>()
                .AddSingleton<LicenseApiService>()
                .AddSingleton<VerifyApiService>(sp => new VerifyApiService(
                    sp.GetRequiredService<DiscordSocketClient>(),
                    NiceTryBot.Services.BotPermissions.CloseApproverUserId))
                .AddSingleton<WelcomeService>()
                .BuildServiceProvider();

            var port = int.TryParse(Environment.GetEnvironmentVariable("PORT"), out var railwayPort)
                ? railwayPort
                : 5055;
            _services.GetRequiredService<LicenseApiService>().Start(port);
            _services.GetRequiredService<VerifyApiService>().Start(port);

            _client.Log += LogAsync;
            _client.Disconnected += ex => LogAsync(new LogMessage(LogSeverity.Error, "Gateway", "Disconnected event", ex));
            _interactions.Log += LogAsync;
            _interactions.SlashCommandExecuted += async (_, ctx, res) =>
            {
                if (!res.IsSuccess && !ctx.Interaction.HasResponded)
                {
                    var msg = string.IsNullOrWhiteSpace(res.ErrorReason)
                        ? "❌ No se pudo ejecutar el comando."
                        : res.ErrorReason;
                    try { await ctx.Interaction.RespondAsync(msg, ephemeral: true); } catch { }
                }
            };
            _interactions.ComponentCommandExecuted += async (_, ctx, res) =>
            {
                if (!res.IsSuccess && !ctx.Interaction.HasResponded)
                {
                    var msg = string.IsNullOrWhiteSpace(res.ErrorReason)
                        ? "❌ No tienes permisos para esta acción."
                        : res.ErrorReason;
                    try { await ctx.Interaction.RespondAsync(msg, ephemeral: true); } catch { }
                }
            };
            _commands.Log += LogAsync;
            _client.Ready += ReadyAsync;
            var db = _services.GetRequiredService<DatabaseService>();
            var welcome = _services.GetRequiredService<WelcomeService>();
            _client.UserJoined += async user =>
            {
                try
                {
                    await welcome.SendAsync(user);
                }
                catch (Exception ex)
                {
                    await LogAsync(new LogMessage(LogSeverity.Error, "Welcome",
                        $"Could not send welcome in guild {user.Guild.Id}.", ex));
                }
            };
            _client.UserLeft += (guild, user) =>
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await TicketInteractionModule.CloseOpenTicketsOnUserLeftAsync(db, guild, user);
                    }
                    catch (Exception ex)
                    {
                        await LogAsync(new LogMessage(LogSeverity.Error, "Tickets",
                            $"Could not close open tickets for user {user.Id} leaving guild {guild.Id}.", ex));
                    }
                });
                return Task.CompletedTask;
            };
            _client.InteractionCreated += HandleInteraction;
            _client.MessageReceived += HandleCommandAsync;
            _client.ButtonExecuted += HandleButtonAsync;

            await _commands.AddModulesAsync(Assembly.GetEntryAssembly(), _services);
            await _interactions.AddModulesAsync(Assembly.GetEntryAssembly(), _services);

            var token = Environment.GetEnvironmentVariable("DISCORD_BOT_TOKEN");
            if (string.IsNullOrWhiteSpace(token))
                throw new InvalidOperationException("Set DISCORD_BOT_TOKEN in the service environment.");
            await _client.LoginAsync(TokenType.Bot, token);
            await _client.StartAsync();

            await Task.Delay(-1);
        }

        private static Task LogAsync(LogMessage msg)
        {
            var line = $"[{DateTime.Now:HH:mm:ss}] [{msg.Severity}] {msg.Source}: {msg.Message} {msg.Exception}";
            Console.WriteLine(line);
            try { File.AppendAllText("bot.log", line + Environment.NewLine); } catch { }
            return Task.CompletedTask;
        }

        private async Task ReadyAsync()
        {
            try
            {
                await _interactions.RegisterCommandsGloballyAsync();
            }
            catch (Exception ex)
            {
                await LogAsync(new LogMessage(LogSeverity.Error, "Ready", "Error registering interactions", ex));
            }

            try
            {
                var db = _services.GetRequiredService<DatabaseService>();
                await Modules.TicketInteractionModule.SyncTrialSupportOverwritesAsync(_client, db);
            }
            catch (Exception ex)
            {
                await LogAsync(new LogMessage(LogSeverity.Error, "Ready", "Error syncing ticket overwrites", ex));
            }

            await LogAsync(new LogMessage(LogSeverity.Info, "Bot", "Senza Support Bot listo."));
        }

        private async Task HandleInteraction(SocketInteraction interaction)
        {
            var context = new SocketInteractionContext(_client, interaction);
            await _interactions.ExecuteCommandAsync(context, _services);
        }

        private async Task HandleCommandAsync(SocketMessage messageParam)
        {
            var message = messageParam as SocketUserMessage;
            if (message == null) return;
            if (message.Author.IsBot) return;

            int argPos = 0;
            if (!message.HasCharPrefix('!', ref argPos)) return;

            var context = new SocketCommandContext(_client, message);
            var result = await _commands.ExecuteAsync(context, argPos, _services);
            if (!result.IsSuccess && result.Error != CommandError.UnknownCommand)
            {
                await LogAsync(new LogMessage(LogSeverity.Warning, "Command", $"!{message.Content} -> {result.ErrorReason}"));
            }
        }

        private async Task HandleButtonAsync(SocketMessageComponent component)
        {
            await VerifyModule.HandleButton(component);
        }

    }
}
