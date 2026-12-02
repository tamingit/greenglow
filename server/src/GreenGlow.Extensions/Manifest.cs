// An extension's manifest (manifest.json beside its assembly): everything it may do, which an
// administrator reviews when enabling it for a connection, and which the server enforces on
// every call. Screens are recognised from what the 5250 stream carries alone.

using System.Text.Json.Serialization;

namespace GreenGlow.Extensions;

public sealed record ExtensionManifest
{
    /// <summary>Lower case letters, digits and dashes: its name in settings and logs.</summary>
    public required string Id { get; init; }

    public required string Name { get; init; }
    public required string Version { get; init; }
    public string Description { get; init; } = "";

    /// <summary>The assembly file beside the manifest, and the class in it that implements <see cref="IExtension"/>.</summary>
    public required string Assembly { get; init; }

    public required string Type { get; init; }

    /// <summary>The screens it works with, by a name of its own.</summary>
    public Dictionary<string, ScreenFilter> Screens { get; init; } = [];

    /// <summary>What makes it act: a screen appearing.</summary>
    public List<TriggerDeclaration> Triggers { get; init; } = [];

    /// <summary>What it may do to a screen: keys it presses, fields it fills.</summary>
    public List<ScreenChangeDeclaration> Changes { get; init; } = [];

    /// <summary>The IFS folders it may read and write, as the user. None when absent.</summary>
    public IfsDeclaration? Ifs { get; init; }

    /// <summary>The read-only queries it may run, as the user, by a name of its own.</summary>
    public Dictionary<string, QueryDeclaration> Queries { get; init; } = [];
}

/// <summary>A screen, recognised when every condition holds.</summary>
public sealed record ScreenFilter
{
    public string Description { get; init; } = "";
    public List<ScreenCondition> Match { get; init; } = [];
}

/// <summary>
/// Text on the screen: at a row and column (1-based), or anywhere when they are absent.
/// `Hidden`: under a nondisplay attribute, outside input fields. With no `Text`, any text that
/// isn't blank, `Length` characters from the row and column.
/// </summary>
public sealed record ScreenCondition
{
    public string? Text { get; init; }
    public int? Row { get; init; }
    public int? Column { get; init; }
    public int Length { get; init; }
    public bool Hidden { get; init; }
}

/// <summary>When `Screen` appears, the extension acts; `Description` says what it does.</summary>
public sealed record TriggerDeclaration
{
    public required string Screen { get; init; }
    public required string Description { get; init; }
}

/// <summary>Keys the extension may press and input fields it may fill on a screen, and why.</summary>
public sealed record ScreenChangeDeclaration
{
    public required string Screen { get; init; }
    public List<string> Keys { get; init; } = [];
    public List<FieldDeclaration> Fields { get; init; } = [];
    public required string Reason { get; init; }
}

/// <summary>An input field, by where its first character is (1-based).</summary>
public sealed record FieldDeclaration
{
    public required int Row { get; init; }
    public required int Column { get; init; }
    public string Description { get; init; } = "";
}

/// <summary>IFS folders: everything under each may be read, or written.</summary>
public sealed record IfsDeclaration
{
    public List<string> Read { get; init; } = [];
    public List<string> Write { get; init; } = [];
}

/// <summary>One SELECT with ? parameters, and the tables it reads (LIBRARY.TABLE).</summary>
public sealed record QueryDeclaration
{
    public required string Sql { get; init; }
    public required List<string> Tables { get; init; }
    public string Description { get; init; } = "";
}

/// <summary>Reads manifest.json, with every list that was left out empty rather than null.</summary>
public static class Manifests
{
    public static ExtensionManifest? Parse(string json)
    {
        var m = System.Text.Json.JsonSerializer.Deserialize(json, ManifestJson.Default.ExtensionManifest);
        if (m is null) return null;
        return m with
        {
            Screens = (m.Screens ?? []).ToDictionary(s => s.Key, s => s.Value with { Match = s.Value.Match ?? [] }),
            Triggers = m.Triggers ?? [],
            Changes = (m.Changes ?? []).Select(c => c with { Keys = c.Keys ?? [], Fields = c.Fields ?? [] }).ToList(),
            Ifs = m.Ifs is null ? null : m.Ifs with { Read = m.Ifs.Read ?? [], Write = m.Ifs.Write ?? [] },
            Queries = (m.Queries ?? []).ToDictionary(q => q.Key, q => q.Value with { Tables = q.Value.Tables ?? [] }),
        };
    }
}

[JsonSerializable(typeof(ExtensionManifest))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
public sealed partial class ManifestJson : JsonSerializerContext;
