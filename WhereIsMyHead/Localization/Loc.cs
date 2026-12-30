using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;

namespace WhereIsMyHead.Localization;

// Lightweight embedded JSON localization bound strictly to Dalamud UiLanguage.
// No manual Korean override is exposed because Dalamud's font atlas depends on UiLanguage.
internal static class Loc
{
    private const string EnResourceName = "WhereIsMyHead.Localization.en.json";
    private const string KoResourceName = "WhereIsMyHead.Localization.ko.json";

    private static readonly IReadOnlyDictionary<string, string> English = LoadEmbedded(EnResourceName);
    private static readonly IReadOnlyDictionary<string, string> Korean = LoadEmbedded(KoResourceName);
    private static volatile IReadOnlyDictionary<string, string> active = English;
    private static volatile string currentLanguage = "en";

    public static string CurrentLanguage => currentLanguage;

    public static void Apply(string? dalamudUiLanguage)
    {
        var normalized = NormalizeLanguageCode(dalamudUiLanguage);
        currentLanguage = normalized;
        active = normalized == "ko" ? Korean : English;
    }

    public static string NormalizeLanguageCode(string? dalamudUiLanguage)
    {
        if (string.IsNullOrWhiteSpace(dalamudUiLanguage))
            return "en";

        var trimmed = dalamudUiLanguage.Trim();
        if (trimmed.StartsWith("ko", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Korean", StringComparison.OrdinalIgnoreCase))
            return "ko";

        return "en";
    }

    public static string T(string key)
    {
        if (active.TryGetValue(key, out var localized))
            return localized;
        if (English.TryGetValue(key, out var fallback))
            return fallback;
        return key;
    }

    public static string Tf(string key, params object[] args)
    {
        var format = T(key);
        try
        {
            return string.Format(format, args);
        }
        catch (FormatException)
        {
            return format;
        }
    }

    internal static IReadOnlyDictionary<string, string> LoadDictionary(string languageCode) =>
        NormalizeLanguageCode(languageCode) == "ko" ? Korean : English;

    private static IReadOnlyDictionary<string, string> LoadEmbedded(string resourceName)
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
            return new Dictionary<string, string>(StringComparer.Ordinal);

        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
            ?? new Dictionary<string, string>(StringComparer.Ordinal);
    }
}
