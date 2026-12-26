using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Fonts;

namespace DartsMaster.UI;

/// <summary>
/// Fonts delivered with the app, so that every language is readable even if the
/// system has no font for it. See tools/build-fonts.py.
/// </summary>
public static class AppFonts
{
    public const string Inter = "fonts:Inter#Inter";
    public const string Arabic = Collection + "#Noto Sans Arabic";
    public const string Devanagari = Collection + "#Noto Sans Devanagari";
    public const string Chinese = Collection + "#Noto Sans CJK SC";
    public const string Japanese = Collection + "#Noto Sans CJK JP";

    private const string Collection = "fonts:DartsMaster";

    public static AppBuilder WithAppFonts(this AppBuilder builder) => builder
        .WithInterFont()
        .ConfigureFonts(m => m.AddFontCollection(new EmbeddedFontCollection(new Uri(Collection), new Uri("avares://DartsMaster.UI/Assets/Fonts"))))
        .With(new FontManagerOptions
        {
            DefaultFamilyName = Inter,

            // For the names in the language selection and for profile names in another script.
            FontFallbacks = [.. new[] { Arabic, Devanagari, Chinese, Japanese }.Select(f => new FontFallback { FontFamily = new FontFamily(f) })],
        });
}
