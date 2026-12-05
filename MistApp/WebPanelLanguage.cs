// Author: AAmistAI
using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace MistApp;

internal static class WebPanelLanguage
{
    public static async Task ConfigureAsync(CoreWebView2 browser)
    {
        var culture = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        var language = culture is "fr" or "de" ? culture : "en";
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "WebContent", "web-language.js");
        var script = await File.ReadAllTextAsync(scriptPath);
        await browser.AddScriptToExecuteOnDocumentCreatedAsync(
            $"globalThis.mistAppLanguage = {JsonSerializer.Serialize(language)};\n{script}");
    }
}
