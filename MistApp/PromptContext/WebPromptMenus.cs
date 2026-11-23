// Author: AAmistAI
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using MistUi.PromptContext;

namespace MistApp.PromptContext;

// Keep WebView2-specific plumbing in the shell. Pages supply their own fields and actions.
internal static class WebPromptMenus
{
    private static readonly Lazy<string> Script = new(() => File.ReadAllText(
        Path.Combine(AppContext.BaseDirectory, "WebContent", "prompt-context.js")));

    public static async Task InstallAsync(CoreWebView2 web, Window window, string origin)
    {
        try { await web.AddScriptToExecuteOnDocumentCreatedAsync(Script.Value); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or COMException)
        {
            Trace.TraceWarning($"Web prompt menu could not start: {error.GetType().Name}");
            return;
        }
        var commands = new Dictionary<string, CoreWebView2ContextMenuItem>();
        var currentActions = new Dictionary<CoreWebView2ContextMenuItem, Action>();
        web.ContextMenuRequested += async (_, request) =>
        {
            currentActions.Clear();
            var target = request.ContextMenuTarget;
            // Some runtimes report false for an editable element in the top document.
            // Accept its exact page URI as the fallback, never an unrelated frame.
            // Only the top document can prepare the single-use JS context.
            if (!target.PageUri.StartsWith(origin, StringComparison.Ordinal) ||
                (!target.IsRequestedForMainFrame && !string.Equals(target.FrameUri, target.PageUri, StringComparison.Ordinal))) return;

            using var deferral = request.GetDeferral();
            try
            {
                using var doc = JsonDocument.Parse(await web.ExecuteScriptAsync(
                    "window.mistPromptContext?.take() ?? null").WaitAsync(TimeSpan.FromMilliseconds(750)));
                if (doc.RootElement.ValueKind == JsonValueKind.Null) return;
                var context = doc.RootElement;
                var token = JsonSerializer.Serialize(context.GetProperty("token").GetString());
                var payload = Format(window, context.GetProperty("fields"));

                var actions = context.GetProperty("actions");
                for (var i = 0; i < Math.Min(12, actions.GetArrayLength()); i++)
                {
                    var action = actions[i];
                    var command = $"window.mistPromptContext?.run({token}, {i})";
                    Append(action.GetProperty("label").GetString() ?? "", action.GetProperty("enabled").GetBoolean(), async () =>
                    {
                        try { await web.ExecuteScriptAsync(command); }
                        catch (Exception error) when (error is InvalidOperationException or COMException)
                        { Trace.TraceWarning($"Web context action unavailable: {error.GetType().Name}"); }
                    });
                }
                Append(PromptFields.MenuLabel, true, () => PromptMenus.Copy(payload));
            }
            catch (Exception error) when (error is InvalidOperationException or COMException or JsonException or KeyNotFoundException or TimeoutException)
            {
                Trace.TraceWarning($"Web prompt context unavailable: {error.GetType().Name}");
            }

            void Append(string label, bool enabled, Action run)
            {
                if (string.IsNullOrWhiteSpace(label)) return;
                if (!commands.TryGetValue(label, out var item))
                {
                    if (commands.Count >= 32 && label != PromptFields.MenuLabel) return;
                    item = web.Environment.CreateContextMenuItem(label, null, CoreWebView2ContextMenuItemKind.Command);
                    var command = item;
                    command.CustomItemSelected += (_, _) =>
                    {
                        if (currentActions.Remove(command, out var selected))
                            window.Dispatcher.BeginInvoke(selected);
                    };
                    commands.Add(label, item);
                }
                if (!currentActions.TryAdd(item, run)) return;
                item.IsEnabled = enabled;
                request.MenuItems.Add(item);
            }
        };
    }

    // Canvas editors use their own menu API, but still use the shared clipboard format.
    public static bool TryCopy(string? kind, JsonElement message, Window window, string source, string origin)
    {
        if (kind != "mist.copyForPrompt") return false;
        if (source.StartsWith(origin, StringComparison.Ordinal) &&
            message.TryGetProperty("fields", out var fields) && fields.ValueKind == JsonValueKind.Array)
            PromptMenus.Copy(Format(window, fields));
        return true;
    }

    private static string Format(Window window, JsonElement entries)
    {
        var fields = new PromptFields();
        fields.Add("Window", window.Title);
        foreach (var entry in entries.EnumerateArray().Take(28))
            if (entry.ValueKind == JsonValueKind.Array && entry.GetArrayLength() == 2 &&
                entry[0].ValueKind == JsonValueKind.String && entry[1].ValueKind == JsonValueKind.String)
                fields.Add(entry[0].GetString()!, entry[1].GetString());
        return fields.ToString();
    }
}
