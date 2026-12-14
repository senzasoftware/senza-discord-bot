using Discord;
using Discord.Commands;
using NiceTryBot.Services;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace NiceTryBot.Modules
{
    public class JsonEmbedModule : ModuleBase<SocketCommandContext>
    {
        private static readonly HttpClient s_http = new HttpClient();

        [Command("json")]
        [Summary("Envía un embed desde JSON de Discohook y borra tu mensaje.")]
        [RequireFullAccessCmd]
        public async Task JsonAsync([Remainder] string? rawInput = null)
        {
            string? jsonText = rawInput;

            // Si no pegó texto o subió un archivo .json/.txt adjunto, leer el adjunto
            if (string.IsNullOrWhiteSpace(jsonText) && Context.Message.Attachments.Count > 0)
            {
                foreach (var att in Context.Message.Attachments)
                {
                    if (att.Size <= 512 * 1024)
                    {
                        jsonText = await s_http.GetStringAsync(att.Url);
                        break;
                    }
                }
            }

            // Borrar el mensaje original del usuario aunque luego falle o tenga éxito
            try
            {
                await Context.Message.DeleteAsync();
            }
            catch
            {
                // Ignorar si falta permiso ManageMessages o ya fue borrado
            }

            if (string.IsNullOrWhiteSpace(jsonText))
            {
                await SendTempErrorAsync("❌ Pega el JSON de Discohook después de `!json` (o adjunta un `.json`).");
                return;
            }

            jsonText = StripCodeFence(jsonText);

            try
            {
                using var doc = JsonDocument.Parse(jsonText);
                var root = doc.RootElement;

                if (root.ValueKind != JsonValueKind.Object)
                {
                    await SendTempErrorAsync("❌ El JSON debe ser un objeto válido de Discohook.");
                    return;
                }

                string? content = null;
                if (root.TryGetProperty("content", out var contentProp) && contentProp.ValueKind == JsonValueKind.String)
                {
                    content = contentProp.GetString();
                }

                var embeds = new List<Embed>();
                if (root.TryGetProperty("embeds", out var embedsProp) && embedsProp.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in embedsProp.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.Object) continue;
                        if (embeds.Count >= 10) break;
                        embeds.Add(BuildEmbed(item));
                    }
                }
                else if (LooksLikeSingleEmbed(root))
                {
                    embeds.Add(BuildEmbed(root));
                }

                if (string.IsNullOrWhiteSpace(content) && embeds.Count == 0)
                {
                    await SendTempErrorAsync("❌ El JSON no contiene ni `content` ni `embeds` válidos.");
                    return;
                }

                await Context.Channel.SendMessageAsync(
                    text: string.IsNullOrWhiteSpace(content) ? null : content,
                    embeds: embeds.Count > 0 ? embeds.ToArray() : null
                );
            }
            catch (Exception ex)
            {
                bool cutOff = jsonText.Length >= 1900 &&
                    ex.Message.Contains("end of data", StringComparison.OrdinalIgnoreCase);
                string msg = cutOff
                    ? "❌ Discord cortó el mensaje a 2000 caracteres y el JSON quedó a medias. Manda `!json` con el archivo `.json` adjunto."
                    : $"❌ JSON inválido: `{ex.Message}`";
                await SendTempErrorAsync(msg);
            }
        }

        private async Task SendTempErrorAsync(string msg)
        {
            var err = await Context.Channel.SendMessageAsync(msg);
            _ = Task.Run(async () =>
            {
                await Task.Delay(20000);
                try { await err.DeleteAsync(); } catch { }
            });
        }

        private static string StripCodeFence(string text)
        {
            var trimmed = text.Trim();
            if (trimmed.StartsWith("```"))
            {
                int firstNewLine = trimmed.IndexOf('\n');
                if (firstNewLine >= 0)
                {
                    trimmed = trimmed.Substring(firstNewLine + 1);
                }
                else
                {
                    trimmed = trimmed.TrimStart('`');
                }
                int lastFence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
                if (lastFence >= 0)
                {
                    trimmed = trimmed.Substring(0, lastFence);
                }
            }
            return trimmed.Trim();
        }

        private static bool LooksLikeSingleEmbed(JsonElement obj)
        {
            return obj.TryGetProperty("title", out _) ||
                   obj.TryGetProperty("description", out _) ||
                   obj.TryGetProperty("fields", out _) ||
                   obj.TryGetProperty("image", out _) ||
                   obj.TryGetProperty("thumbnail", out _) ||
                   obj.TryGetProperty("author", out _) ||
                   obj.TryGetProperty("footer", out _);
        }

        private static Embed BuildEmbed(JsonElement el)
        {
            var eb = new EmbedBuilder()
                .WithColor(new Color(0x89, 0x2B, 0xE2)); 

            if (TryGetString(el, "title", out var title)) eb.WithTitle(title);
            if (TryGetString(el, "description", out var desc)) eb.WithDescription(desc);
            if (TryGetString(el, "url", out var url)) eb.WithUrl(url);

            if (TryGetString(el, "timestamp", out var tsStr) && DateTimeOffset.TryParse(tsStr, out var dto))
            {
                eb.WithTimestamp(dto);
            }

            if (el.TryGetProperty("footer", out var footer) && footer.ValueKind == JsonValueKind.Object)
            {
                TryGetString(footer, "text", out var fText);
                TryGetString(footer, "icon_url", out var fIcon);
                if (!string.IsNullOrWhiteSpace(fText) || !string.IsNullOrWhiteSpace(fIcon))
                    eb.WithFooter(fText ?? string.Empty, fIcon);
            }

            if (el.TryGetProperty("author", out var author) && author.ValueKind == JsonValueKind.Object)
            {
                TryGetString(author, "name", out var aName);
                TryGetString(author, "icon_url", out var aIcon);
                TryGetString(author, "url", out var aUrl);
                if (!string.IsNullOrWhiteSpace(aName))
                    eb.WithAuthor(aName, aIcon, aUrl);
            }

            if (el.TryGetProperty("thumbnail", out var thumb) && thumb.ValueKind == JsonValueKind.Object &&
                TryGetString(thumb, "url", out var tUrl) && !string.IsNullOrWhiteSpace(tUrl))
            {
                eb.WithThumbnailUrl(tUrl);
            }

            if (el.TryGetProperty("image", out var image) && image.ValueKind == JsonValueKind.Object &&
                TryGetString(image, "url", out var iUrl) && !string.IsNullOrWhiteSpace(iUrl))
            {
                eb.WithImageUrl(iUrl);
            }

            if (el.TryGetProperty("fields", out var fields) && fields.ValueKind == JsonValueKind.Array)
            {
                foreach (var f in fields.EnumerateArray())
                {
                    if (f.ValueKind != JsonValueKind.Object) continue;
                    TryGetString(f, "name", out var fname);
                    TryGetString(f, "value", out var fval);
                    bool finline = f.TryGetProperty("inline", out var inlProp) && inlProp.ValueKind == JsonValueKind.True;
                    if (!string.IsNullOrWhiteSpace(fname) && !string.IsNullOrWhiteSpace(fval))
                        eb.AddField(fname, fval, finline);
                }
            }

            return eb.Build();
        }

        private static bool TryGetString(JsonElement obj, string propName, out string? value)
        {
            value = null;
            if (obj.TryGetProperty(propName, out var prop) && prop.ValueKind == JsonValueKind.String)
            {
                value = prop.GetString();
                return !string.IsNullOrEmpty(value);
            }
            return false;
        }
    }
}
