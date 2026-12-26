using System.Globalization;
using System.Text.RegularExpressions;
using DartsMaster.Application;
using DartsMaster.Application.Statistics;
using DartsMaster.Domain;
using DartsMaster.UI.Resources;

namespace DartsMaster.UI;

/// <summary>Texts with composed keys, and number formats.</summary>
public static partial class Texts
{
    public static string Get(string key) => Strings.ResourceManager.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    public static string Format(string template, params object?[] args) => string.Format(CultureInfo.CurrentCulture, template, args);

    public static string Mode(string modeKey) => Get("Mode_" + modeKey.Replace('.', '_'));

    public static string Metric(string key) => Get("Metric_" + key);

    public static string Number(double? value, MetricFormat format) => value is not { } number ? "–" : format switch
    {
        MetricFormat.Integer => number.ToString("0", CultureInfo.CurrentCulture),
        MetricFormat.Decimal => number.ToString("0.0", CultureInfo.CurrentCulture),
        MetricFormat.Percent => (number * 100).ToString("0.0", CultureInfo.CurrentCulture) + " %",
        _ => number.ToString("0.0", CultureInfo.CurrentCulture) + " s",
    };

    /// <summary>Makes stored darts readable, even within a longer text: S20 becomes 20, D25 becomes Bull.</summary>
    public static string Darts(string text) => SingleDart().Replace(text, "$1").Replace("D25", "Bull", StringComparison.Ordinal);

    /// <summary>Readable text for expected errors, otherwise null.</summary>
    public static string? Error(Exception exception) => exception switch
    {
        AppException e => Format(Get("Error_" + e.Error), e.Detail),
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
