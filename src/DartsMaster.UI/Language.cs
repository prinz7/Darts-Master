using System.Globalization;
using Avalonia.Media;

namespace DartsMaster.UI;

/// <summary>Language of the user interface. A new one needs an entry here, a Strings.xx.resx and a flag.</summary>
/// <param name="Code">Two-letter language code.</param>
/// <param name="Name">Name in the language itself, so that everyone finds their own.</param>
/// <param name="Font">Bundled font for characters that Inter does not contain.</param>
/// <param name="DefaultCulture">Number and date formats, unless the system has a regional variant of the language.</param>
public sealed record Language(string Code, string Name, string DefaultCulture, string? Font = null)
{
    /// <summary>Settings of the system, captured before the app changes them.</summary>
    private static readonly CultureInfo SystemTexts = CultureInfo.CurrentUICulture;
    private static readonly CultureInfo SystemFormats = CultureInfo.CurrentCulture;

    public static IReadOnlyList<Language> All { get; } =
    [
        new("de", "Deutsch", "de-DE"),
        new("en", "English", "en-GB"),
        new("fr", "Français", "fr-FR"),
        new("es", "Español", "es-ES"),
        new("it", "Italiano", "it-IT"),
        new("pt", "Português", "pt-PT"),
        new("hi", "हिन्दी", "hi-IN", AppFonts.Devanagari),
        new("zh", "简体中文", "zh-CN", AppFonts.Chinese),
        new("ar", "العربية", "ar-AE", AppFonts.Arabic),
        new("ja", "日本語", "ja-JP", AppFonts.Japanese),
    ];

    /// <summary>For example de-AT or en-US if the system is set to it.</summary>
    public CultureInfo Culture
    {
        get
        {
            var culture = !SystemFormats.IsNeutralCulture && SystemFormats.TwoLetterISOLanguageName == Code
                ? SystemFormats
                : CultureInfo.GetCultureInfo(DefaultCulture);
            if (!culture.TextInfo.IsRightToLeft)
            {
                return culture;
            }

            // Arabic date formats contain invisible direction marks that would garble dates in left-to-right places such as the chart.
            culture = (CultureInfo)culture.Clone();
            var format = culture.DateTimeFormat;
            format.ShortDatePattern = format.ShortDatePattern.Replace("\u200F", "", StringComparison.Ordinal);
            format.DateSeparator = format.DateSeparator.Replace("\u200F", "", StringComparison.Ordinal);
            return culture;
        }
    }

    /// <summary>The chosen language, otherwise that of the system, otherwise English.</summary>
    public static Language Find(string? code) =>
        All.FirstOrDefault(l => l.Code == code)
        ?? All.FirstOrDefault(l => l.Code == SystemTexts.TwoLetterISOLanguageName)
        ?? All.First(l => l.Code == "en");

    public FlowDirection FlowDirection => Culture.TextInfo.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    /// <summary>Chinese and Japanese share characters with different shapes, so the font of the language comes before all others.</summary>
    public FontFamily FontFamily => new(Font is null ? AppFonts.Inter : $"{AppFonts.Inter}, {Font}");

    public override string ToString() => Name;
}
