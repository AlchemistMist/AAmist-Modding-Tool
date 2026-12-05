// Author: AAmistAI
using System.Collections.Concurrent;
using System.Globalization;
using System.Resources;

namespace MistCore.Localisation;

/// <summary>Culture-aware app text only. Never use resource keys as persisted IDs.</summary>
public static class UiText
{
    private static readonly ConcurrentDictionary<string, ResourceManager> Resources = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, byte> MissingScopes = new(StringComparer.Ordinal);

    public static string Get(string key) => GetOrDefault(key, key);

    public static string GetOrDefault(string key, string fallback)
    {
        var dot = key.IndexOf('.');
        if (dot < 1) return fallback;
        var scope = key[..dot];
        if (MissingScopes.ContainsKey(scope)) return fallback;
        var manager = Resources.GetOrAdd(scope,
            static name => new ResourceManager($"MistCore.Localisation.Resources.{name}", typeof(UiText).Assembly));
        try { return manager.GetString(key, CultureInfo.CurrentUICulture) ?? fallback; }
        catch (MissingManifestResourceException)
        {
            MissingScopes.TryAdd(scope, 0);
            return fallback;
        }
    }

    public static string Format(string key, params object?[] args)
        => string.Format(CultureInfo.CurrentUICulture, Get(key), args);
}
