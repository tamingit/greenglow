using System.Text.RegularExpressions;

namespace GreenGlow.Extensions;

/// <summary>
/// What is wrong with a manifest, if anything. The server refuses to load an extension whose
/// manifest has any problem; an extension's own tests can run the same check.
/// </summary>
public static partial class ManifestCheck
{
    /// <summary>The keys an extension may declare: those that send an attention identifier, as a 5250 keyboard has.</summary>
    public static readonly IReadOnlySet<string> Keys = new HashSet<string>(
        new[] { "Enter", "Help", "RollUp", "RollDown", "Print", "RecordBackspace", "Clear" }
            .Concat(Enumerable.Range(1, 24).Select(n => $"F{n}")),
        StringComparer.Ordinal);

    [GeneratedRegex("^[a-z][a-z0-9-]{1,31}$")]
    private static partial Regex IdPattern();

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9-]{0,39}$")]
    private static partial Regex NamePattern();

    [GeneratedRegex(@"^[A-Z0-9_$#@]{1,10}\.[A-Z0-9_$#@]{1,128}$", RegexOptions.IgnoreCase)]
    private static partial Regex TablePattern();

    public static List<string> Problems(ExtensionManifest m)
    {
        var problems = new List<string>();
        void Check(bool ok, string problem)
        {
            if (!ok) problems.Add(problem);
        }

        Check(IdPattern().IsMatch(m.Id ?? ""), "id: lower case letters, digits and dashes, 2 to 32, starting with a letter");
        Check(!string.IsNullOrWhiteSpace(m.Name) && m.Name.Length <= 60, "name: 1 to 60 characters");
        Check(!string.IsNullOrWhiteSpace(m.Version), "version: required");
        Check(m.Assembly is { Length: > 4 } a && a.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
              && a.IndexOfAny(['/', '\\']) < 0, "assembly: a .dll file name beside the manifest");
        Check(!string.IsNullOrWhiteSpace(m.Type), "type: the class that implements IExtension");

        foreach (var (name, screen) in m.Screens)
        {
            Check(NamePattern().IsMatch(name), $"screens.{name}: a name of letters, digits and dashes");
            Check(screen.Match.Count > 0, $"screens.{name}: at least one condition to match");
            foreach (var c in screen.Match)
            {
                var placed = c.Row is not null || c.Column is not null;
                Check(c.Row is null == c.Column is null, $"screens.{name}: a row and a column together, or neither");
                Check(!placed || (c.Row >= 1 && c.Column >= 1), $"screens.{name}: rows and columns start at 1");
                Check(!string.IsNullOrEmpty(c.Text) || (placed && c.Length > 0),
                    $"screens.{name}: text to find, or a row, column and length that must not be blank");
            }
        }

        foreach (var t in m.Triggers)
        {
            Check(m.Screens.ContainsKey(t.Screen ?? ""), $"triggers: no screen called {t.Screen}");
            Check(!string.IsNullOrWhiteSpace(t.Description), $"triggers.{t.Screen}: a description of what it does");
        }

        foreach (var c in m.Changes)
        {
            Check(m.Screens.ContainsKey(c.Screen ?? ""), $"changes: no screen called {c.Screen}");
            Check(!string.IsNullOrWhiteSpace(c.Reason), $"changes.{c.Screen}: a reason");
            Check(c.Keys.Count + c.Fields.Count > 0, $"changes.{c.Screen}: a key or a field");
            foreach (var key in c.Keys) Check(Keys.Contains(key), $"changes.{c.Screen}: {key} isn't a key that may be declared");
            foreach (var f in c.Fields) Check(f.Row >= 1 && f.Column >= 1, $"changes.{c.Screen}: rows and columns start at 1");
        }

        if (m.Ifs is { } ifs)
            foreach (var path in ifs.Read.Concat(ifs.Write))
                Check(IsFolder(path), $"ifs: {path} isn't an absolute folder (no .., no backslashes)");

        foreach (var (name, q) in m.Queries)
        {
            Check(NamePattern().IsMatch(name), $"queries.{name}: a name of letters, digits and dashes");
            foreach (var problem in SqlProblems(q.Sql)) problems.Add($"queries.{name}: {problem}");
            Check(q.Tables is { Count: > 0 }, $"queries.{name}: the tables it reads");
            foreach (var table in q.Tables ?? [])
            {
                Check(TablePattern().IsMatch(table), $"queries.{name}: {table} isn't LIBRARY.TABLE");
                Check((q.Sql ?? "").Contains(table, StringComparison.OrdinalIgnoreCase), $"queries.{name}: {table} isn't in its SQL");
            }
        }
        return problems;
    }

    /// <summary>An absolute IFS folder with nothing that could climb out of it.</summary>
    public static bool IsFolder(string path) =>
        path.StartsWith('/') && path.Length < 256 && !path.Contains("..", StringComparison.Ordinal)
        && path.IndexOf('\\') < 0 && !path.Any(char.IsControl);

    /// <summary>One SELECT (or WITH ... SELECT): no other statement, no comments, parameters as ?.</summary>
    public static List<string> SqlProblems(string? sql)
    {
        var text = (sql ?? "").Trim().TrimEnd(';').Trim();
        var problems = new List<string>();
        if (!text.StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase) && !text.StartsWith("WITH ", StringComparison.OrdinalIgnoreCase))
            problems.Add("its SQL must be a SELECT");
        if (text.Contains(';')) problems.Add("its SQL must be one statement");
        if (text.Contains("--", StringComparison.Ordinal) || text.Contains("/*", StringComparison.Ordinal))
            problems.Add("its SQL must have no comments");
        return problems;
    }
}
