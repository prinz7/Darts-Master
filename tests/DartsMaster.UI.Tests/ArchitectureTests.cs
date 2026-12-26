using System.Reflection;
using System.Text.RegularExpressions;
using DartsMaster.Application;
using DartsMaster.Application.Statistics;
using DartsMaster.Domain;
using DartsMaster.UI.Resources;

namespace DartsMaster.UI.Tests;

public sealed class ArchitectureTests
{
    [Theory]
    [InlineData("DartsMaster.Domain", "")]
    [InlineData("DartsMaster.Application", "DartsMaster.Domain")]
    [InlineData("DartsMaster.UI", "DartsMaster.Application DartsMaster.Domain")]
    [InlineData("DartsMaster.Storage", "DartsMaster.Application DartsMaster.Domain")]
    [InlineData("DartsMaster.Server", "DartsMaster.Application DartsMaster.Domain")]
    [InlineData("DartsMaster.RemoteClient", "DartsMaster.Application DartsMaster.Domain")]
    public void Projects_only_use_allowed_projects(string name, string allowed)
    {
        var used = Assembly.Load(name).GetReferencedAssemblies().Select(a => a.Name!).Where(a => a.StartsWith("DartsMaster", StringComparison.Ordinal));
        Assert.Empty(used.Except(allowed.Split(' ')));
    }

    [Fact]
    public void Every_composed_text_key_exists()
    {
        var keys = Enum.GetNames<AppError>().Select(e => "Error_" + e)
            .Concat(Enum.GetNames<GameRule>().Select(r => "Rule_" + r))
            .Concat(typeof(ModeKeys).GetFields().Where(f => f.IsLiteral).Select(f => "Mode_" + ((string)f.GetRawConstantValue()!).Replace('.', '_')))
            .Concat(StatisticsKeys());
        var missing = keys.Where(k => Strings.ResourceManager.GetString(k) is null).ToList();
        Assert.True(missing.Count == 0, string.Join(", ", missing));
    }

    /// <summary>Reads the keys from the source code so that new metrics do not end up without a text.</summary>
    private static IEnumerable<string> StatisticsKeys()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DartsMaster.slnx")))
        {
            root = Path.GetDirectoryName(root)!;
        }

        var source = File.ReadAllText(Path.Combine(root, "src/DartsMaster.Application/Statistics/StatisticsService.cs"));
        foreach (Match match in Regex.Matches(source, @"(new|Count|ByDay)\(""(\w+)"", [^\[]"))
        {
            yield return "Metric_" + match.Groups[2].Value;
        }

        foreach (Match match in Regex.Matches(source, @"new\(""(\w+)"", \[([^\]]*)\]"))
        {
            yield return "Table_" + match.Groups[1].Value;
            foreach (Match column in Regex.Matches(match.Groups[2].Value, @"""(\w+)"""))
            {
                yield return "Column_" + column.Groups[1].Value;
            }
        }
    }
}
