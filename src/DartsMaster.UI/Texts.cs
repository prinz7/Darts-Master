using System.Globalization;
using System.Text.RegularExpressions;
using DartsMaster.Application;
using DartsMaster.Application.Games;
using DartsMaster.Application.Statistics;
using DartsMaster.Domain;
using DartsMaster.Domain.Play;
using DartsMaster.Domain.Statistics;
using DartsMaster.UI.Resources;

namespace DartsMaster.UI;

/// <summary>Texts with composed keys, and number formats.</summary>
public static partial class Texts
{
    public static Language Language { get; private set; } = Language.Find(null);

    /// <summary>
    /// Set explicitly everywhere, because the current culture of .NET belongs to the
    /// running async method and a change would be lost when it returns.
    /// </summary>
    public static CultureInfo Culture { get; private set; } = Language.Culture;

    /// <summary>Applies to all texts created from now on. Pages already shown have to be built again.</summary>
    public static void Use(Language language)
    {
        Language = language;
        Culture = language.Culture;
        Strings.Culture = Culture;
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = Culture;
        if (Avalonia.Application.Current is { } app)
        {
            // Context menu of the text boxes.
            app.Resources["StringTextFlyoutCutText"] = Strings.Edit_Cut;
            app.Resources["StringTextFlyoutCopyText"] = Strings.Edit_Copy;
            app.Resources["StringTextFlyoutPasteText"] = Strings.Edit_Paste;
        }
    }

    public static string Get(string key) => Strings.ResourceManager.GetString(key, Culture) ?? key;

    public static string Format(string template, params object?[] args) => string.Format(Culture, template, args);

    public static string Mode(string modeKey) => Get("Mode_" + modeKey.Replace('.', '_'));

    public static string Metric(string key) => Get("Metric_" + key);

    public static string Number(double? value, MetricFormat format) => value is not { } number ? "–" : Ltr(format switch
    {
        MetricFormat.Integer => number.ToString("0", Culture),
        MetricFormat.Decimal => number.ToString("0.0", Culture),
        MetricFormat.Percent => (number * 100).ToString("0.0", Culture) + (Language.Code is "de" or "fr" or "es" ? " %" : "%"),
        _ => number.ToString("0.0", Culture) + " s",
    });

    /// <summary>Rate with the absolute numbers, for example "75.0% (3/4)".</summary>
    public static string Number(double? value, MetricFormat format, Ratio? ratio) =>
        ratio is null ? Number(value, format) : Ltr($"{Number(value, format)} ({ratio})");

    /// <summary>Name of a player. Simulated opponents are told apart by their average.</summary>
    public static string Player(PlayerName player) => Player(player.Name, player.Bot);

    public static string Player(string name, BotLevel? bot) => bot is null ? name : Format(Strings.Player_BotName, bot.Average);

    /// <summary>
    /// Keeps darts, paths and values with signs in their usual order within right-to-left
    /// text. Uses the invisible Unicode characters LRI and PDI.
    /// </summary>
    public static string Ltr(string text) => Culture.TextInfo.IsRightToLeft ? $"\u2066{text}\u2069" : text;

    /// <summary>Makes stored darts readable, even within a longer text: S20 becomes 20, D25 becomes Bull.</summary>
    public static string Darts(string text) => SingleDart().Replace(text, "$1").Replace("D25", "Bull", StringComparison.Ordinal);

    /// <summary>Whether the app is normally used with a keyboard, so that hints about keys make sense.</summary>
    public static bool HasKeyboard { get; } = !OperatingSystem.IsAndroid();

    /// <summary>Label of a button that names its key in brackets, without the key on a phone.</summary>
    public static string WithKey(string label) => HasKeyboard ? label : WithoutBrackets(label);

    /// <summary>Label without an explanation in brackets at its end.</summary>
    public static string WithoutBrackets(string label) =>
        label.LastIndexOfAny(['(', '（']) is > 0 and var start ? label[..start].TrimEnd() : label;

    /// <summary>Readable text for expected errors, otherwise null.</summary>
    public static string? Error(Exception exception) => exception switch
    {
        AppException e => Format(Get("Error_" + e.Error), Ltr(e.Detail ?? "")),
        GameRuleException e => Get("Rule_" + e.Rule),
        _ => null,
    };

    [GeneratedRegex(@"\bS(\d{1,2})\b")]
    private static partial Regex SingleDart();
}

/// <summary>Option with a label.</summary>
public sealed record Option<T>(T Value, string Label)
{
    public override string ToString() => Label;
}
