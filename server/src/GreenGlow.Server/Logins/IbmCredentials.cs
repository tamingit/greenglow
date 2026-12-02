using GreenGlow.Server.Auth;
using GreenGlow.Server.Configuration;
using GreenGlow.Server.Sessions;

namespace GreenGlow.Server.Logins;

/// <summary>An IBM i user and password, to sign on to the IBM i's servers with. Never logged or sent to a browser.</summary>
public sealed record IbmCredential(Guid Login, string User, string Password);

/// <summary>
/// The IBM i credential a session uses for the IBM i's file, database and print servers: its own
/// login (a saved session's), else the user's default for the system, the one they last signed on
/// with for a session without one. Its password is in memory while the user is signed in, and in
/// the database only when they ticked "remember" (IbmLogins).
/// </summary>
public sealed class IbmCredentials(IbmLogins logins)
{
    /// <summary>
    /// The credential, or null when its password isn't to hand. `Wanted` names the IBM i user to
    /// ask for: the session's own login's, or null for whoever the user signs on as.
    /// </summary>
    public async Task<(IbmCredential? Credential, string? Wanted)> ForAsync(string userId, Target target, Guid? sessionLogin)
    {
        var login = sessionLogin ?? await logins.DefaultAsync(userId, target);
        if (login is null) return (null, null);
        if (await logins.CredentialsAsync(userId, target, login.Value) is not { } found)
            // The session's own login is gone: ask for anyone.
            return (null, null);
        return found.Password is { } password
            ? (new IbmCredential(found.Id, found.IbmUser, password), found.IbmUser)
            : (null, sessionLogin is null ? null : found.IbmUser);
    }

    /// <summary>
    /// For the Printer and Files panels: the credential of the tab's session (one of the user's own
    /// on that system, by its ID), else the user's default for the system.
    /// </summary>
    public Task<(IbmCredential? Credential, string? Wanted)> ForPanelAsync(CurrentUser user, Target target, Guid? sessionId,
        SessionManager sessions)
    {
        var session = sessionId is { } id ? sessions.Find(id) : null;
        var login = session is not null && session.Owner.Id == user.Id && session.Target.Name == target.Name ? session.LoginId : null;
        return ForAsync(user.Id, target, login);
    }
}
