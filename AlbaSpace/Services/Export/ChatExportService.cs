using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using AlbaSpace.Models;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;

namespace AlbaSpace.Services;

/// <summary>Сервис экспорта копии чата в JSON, форматированного текста диалога и создания PNG-скриншотов ленты.</summary>
public static class ChatExportService
{
    public static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string BuildSuggestedJsonFileName(Chat chat)
    {
        var safeName = CharacterCardExporter.BuildSafeFileName(
            string.IsNullOrWhiteSpace(chat.CharacterName) ? chat.Title : chat.CharacterName);
        return $"{safeName}-chat-{DateTime.Now:yyyyMMdd-HHmm}.json";
    }

    public static string BuildSuggestedScreenshotFileName(Chat chat)
    {
        var safeName = CharacterCardExporter.BuildSafeFileName(
            string.IsNullOrWhiteSpace(chat.CharacterName) ? chat.Title : chat.CharacterName);
        return $"{safeName}-screenshot-{DateTime.Now:yyyyMMdd-HHmm}.png";
    }

    public static string ExportChatToJson(
        Chat chat,
        IReadOnlyList<Message> messages,
        string? activePersonaName)
    {
        var userName = string.IsNullOrWhiteSpace(activePersonaName) ? "Пользователь" : activePersonaName.Trim();
        var charName = string.IsNullOrWhiteSpace(chat.CharacterName) ? "Ассистент" : chat.CharacterName.Trim();

        var messageNodes = new JsonArray();
        foreach (var msg in messages.Where(m => m.Role != MessageRole.System))
        {
            var author = msg.IsUser ? userName : charName;
            messageNodes.Add(new JsonObject
            {
                ["id"] = msg.Id,
                ["sequence"] = msg.SequenceNumber,
                ["role"] = msg.Role == MessageRole.User ? "user" : "assistant",
                ["author"] = author,
                ["created_at"] = msg.CreatedAt.ToString("O"),
                ["tokens"] = msg.EstimatedTokenCount,
                ["content"] = msg.Content ?? string.Empty
            });
        }

        var root = new JsonObject
        {
            ["spec"] = "albaspace_chat",
            ["version"] = "1.0",
            ["exported_at"] = DateTime.UtcNow.ToString("O"),
            ["chat"] = new JsonObject
            {
                ["id"] = chat.Id,
                ["title"] = chat.Title,
                ["character_name"] = charName,
                ["user_name"] = userName,
                ["created_at"] = chat.CreatedAt.ToString("O"),
                ["updated_at"] = chat.UpdatedAt,
                ["bio"] = chat.Bio,
                ["character_description"] = chat.CharacterDescription,
                ["first_message"] = chat.FirstMessage,
                ["tags"] = chat.Tags,
                ["message_count"] = messageNodes.Count
            },
            ["messages"] = messageNodes
        };

        return root.ToJsonString(JsonOptions);
    }

    public static string ExportChatToPlainText(
        Chat chat,
        IReadOnlyList<Message> messages,
        string? activePersonaName)
    {
        var userName = string.IsNullOrWhiteSpace(activePersonaName) ? "Вы" : activePersonaName.Trim();
        var charName = string.IsNullOrWhiteSpace(chat.CharacterName) ? "Персонаж" : chat.CharacterName.Trim();

        var sb = new StringBuilder();
        sb.AppendLine($"=== Диалог: {chat.Title} ===");
        sb.AppendLine($"Персонаж: {charName}");
        sb.AppendLine($"Собеседник: {userName}");
        sb.AppendLine($"Дата экспорта: {DateTime.Now:dd.MM.yyyy HH:mm}");
        sb.AppendLine(new string('-', 40));
        sb.AppendLine();

        foreach (var msg in messages.Where(m => m.Role != MessageRole.System))
        {
            var author = msg.IsUser ? userName : charName;
            sb.AppendLine($"{author} [{msg.FormattedTime}]:");
            sb.AppendLine(msg.Content?.TrimEnd() ?? string.Empty);
            sb.AppendLine();
        }

        return sb.ToString().TrimEnd();
    }

    public static bool TryCaptureControlToPng(Control target, string destinationFilePath, double baseDpi = 96)
    {
        try
        {
            var bounds = target.Bounds;
            if (bounds.Width <= 0 || bounds.Height <= 0)
                return false;

            var topLevel = TopLevel.GetTopLevel(target);
            var scaling = topLevel?.RenderScaling ?? 1.0;
            var pixelWidth = Math.Max(1, (int)Math.Ceiling(bounds.Width * scaling));
            var pixelHeight = Math.Max(1, (int)Math.Ceiling(bounds.Height * scaling));

            var dpi = new Vector(baseDpi * scaling, baseDpi * scaling);
            using var rtb = new RenderTargetBitmap(new PixelSize(pixelWidth, pixelHeight), dpi);
            rtb.Render(target);

            var dir = Path.GetDirectoryName(destinationFilePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            using var stream = File.Create(destinationFilePath);
            rtb.Save(stream, PngBitmapEncoderOptions.Default);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
