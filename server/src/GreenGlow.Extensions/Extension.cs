// What an extension implements, and what the server gives it when it acts. Every call is checked
// against what the manifest declares and the administrator enabled; a call outside it throws
// ExtensionDeniedException. Extensions are trusted code: the checks keep them to what was
// reviewed, not out of the server.

namespace GreenGlow.Extensions;

public interface IExtension
{
    /// <summary>A trigger fired: the screen it names appeared in the session owner's tab.</summary>
    Task OnTriggerAsync(ITrigger trigger, CancellationToken cancel);
}

/// <summary>One firing of a trigger, in one session, for its owner.</summary>
public interface ITrigger
{
    /// <summary>The name of the screen that appeared, as the manifest names it.</summary>
    string Screen { get; }

    /// <summary>The connection's name.</summary>
    string Connection { get; }

    /// <summary>The screen as it is now.</summary>
    IScreen Current { get; }

    /// <summary>Presses a key the manifest declares for this screen (Enter, F3...), while it shows.</summary>
    Task PressAsync(string key, CancellationToken cancel);

    /// <summary>Types into an input field the manifest declares for this screen, while it shows.</summary>
    Task FillAsync(int row, int column, string text, CancellationToken cancel);

    /// <summary>The IFS, as the user, under the folders enabled.</summary>
    IIfs Ifs { get; }

    /// <summary>The declared read-only queries, as the user.</summary>
    IDatabase Database { get; }

    /// <summary>Gives the user a document: a PDF opens in a new tab, anything else downloads.</summary>
    Task GiveAsync(string name, string contentType, byte[] data, CancellationToken cancel);

    /// <summary>A line in the owner's session log. Never business data.</summary>
    void Log(string message);
}

/// <summary>
/// The screen, 1-based. Hidden text is readable outside input fields only: what was typed into a
/// hidden input field (a password) never is.
/// </summary>
public interface IScreen
{
    int Rows { get; }
    int Columns { get; }

    /// <summary>`length` characters from a row and column, as displayed (hidden text as blanks).</summary>
    string Text(int row, int column, int length);

    /// <summary>The same, with hidden text outside input fields shown.</summary>
    string Hidden(int row, int column, int length);
}

public interface IIfs
{
    Task<byte[]> ReadAsync(string path, CancellationToken cancel);
    Task WriteAsync(string path, byte[] data, CancellationToken cancel);
}

public interface IDatabase
{
    /// <summary>Runs a declared query with its parameters; each row maps column names to values.</summary>
    Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> QueryAsync(string query, IReadOnlyList<object?> parameters,
        CancellationToken cancel);
}

/// <summary>A call outside what was declared and enabled.</summary>
public sealed class ExtensionDeniedException(string message) : Exception(message);

/// <summary>The IBM i user's credential isn't to hand: the user was asked, and the trigger can't go on now.</summary>
public sealed class SignOnNeededException(string message) : Exception(message);
