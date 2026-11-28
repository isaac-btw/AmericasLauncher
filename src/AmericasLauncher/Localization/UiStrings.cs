// SPDX-License-Identifier: GPL-2.0-only
using System.Globalization;
using System.Resources;
using System.Windows.Markup;

namespace AmericasLauncher.Localization;

internal static class UiStrings
{
    private static readonly ResourceManager Resources = new(
        "AmericasLauncher.Localization.Strings", typeof(UiStrings).Assembly);

    internal sealed record LanguageOption(string Code, string Name);

    internal static IReadOnlyList<LanguageOption> Languages { get; } =
        [new("en", "English"), new("ru", "Русский")];

    private static CultureInfo _culture = CultureInfo.GetCultureInfo("en");

    internal static string Language => _culture.Name;

    internal static void SetLanguage(string? code)
    {
        var language = Languages.FirstOrDefault(option =>
            string.Equals(option.Code, code, StringComparison.OrdinalIgnoreCase));
        _culture = CultureInfo.GetCultureInfo((language ?? Languages[0]).Code);
    }

    internal static string? Find(string key) => Resources.GetString(key, _culture);

    internal static string Get(string key) => Find(key) ?? key;

    internal static string Get(string key, params object?[] args) =>
        string.Format(_culture, Get(key), args);
}

[MarkupExtensionReturnType(typeof(string))]
public sealed class TextExtension(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => UiStrings.Get(key);
}
