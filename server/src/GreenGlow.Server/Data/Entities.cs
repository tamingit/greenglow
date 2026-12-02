namespace GreenGlow.Server.Data;

/// <summary>A system setting an administrator can change, stored as text.</summary>
public sealed class Setting
{
    public required string Key { get; set; }
    public required string Value { get; set; }
}

/// <summary>Where a user's account is: which sign-in method lets them in.</summary>
public enum UserSource
{
    /// <summary>Entra ID (and the dev login and demo guests, which stand in for it).</summary>
    Entra,

    /// <summary>An account in this database, with a password an administrator set.</summary>
    Local,

    /// <summary>An IBM i user profile on the system chosen for sign-in.</summary>
    IbmI,

    /// <summary>The breakglass administrator: one row, made at first-run setup.</summary>
    Breakglass,
}

/// <summary>
/// Someone who has signed in at least once, or whom an administrator added: an Entra ID user,
/// a local account, an IBM i user profile, or the breakglass administrator.
/// </summary>
public sealed class AppUser
{
    /// <summary>The breakglass administrator's ID and name.</summary>
    public const string BreakglassId = "breakglass";

    /// <summary>The Entra object ID (oid claim); a UUID of the server's own for other sources.</summary>
    public required string Id { get; set; }

    /// <summary>What the user signs in as: an Entra UPN, a local user name, or an IBM i user profile.</summary>
    public required string Upn { get; set; }
    public string DisplayName { get; set; } = "";
    public bool IsAdmin { get; set; }

    /// <summary>
    /// An IBM i user an administrator because the IBM i says so (IbmAdmins), checked at each
    /// sign-in: it stops being one when the IBM i no longer says so. Administrators named on the
    /// admin page don't have it, and keep the role.
    /// </summary>
    public bool AdminFromIbmI { get; set; }

    public UserSource Source { get; set; }

    /// <summary>For local accounts and the breakglass administrator: the password, hashed (see PasswordHash).</summary>
    public string? PasswordHash { get; set; }

    /// <summary>A local account that must choose a new password at its next sign-in.</summary>
    public bool MustChangePassword { get; set; }

    /// <summary>An account an administrator switched off: it can't sign in, and is signed out at once.</summary>
    public bool Disabled { get; set; }

    /// <summary>A demo guest (Demo:Enabled): no account, removed some time after their last visit.</summary>
    public bool IsGuest { get; set; }

    public DateTimeOffset FirstSeenAt { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }

    /// <summary>The whole page light or dark ("light", "dark"), or null to follow the system's setting.</summary>
    public string? Appearance { get; set; }
}

/// <summary>An IBM i system users may open sessions on.</summary>
public sealed class HostConnection
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Lowercase letters, digits and dashes: what URLs and the API use.</summary>
    public required string Name { get; set; }
    public required string Label { get; set; }
    public required string Host { get; set; }
    public int Port { get; set; }

    /// <summary>tls:// (verified TLS) when true, tcp:// (plain Telnet, test systems only) when false.</summary>
    public bool Secure { get; set; }

    /// <summary>Most host sessions one user may hold open on this system at once.</summary>
    public int MaxSessionsPerUser { get; set; } = 3;

    /// <summary>A test system: automated tests may sign on here; never true for production.</summary>
    public bool IsTest { get; set; }

    /// <summary>A demo system (the fake IBM i, a public IBM i): the only kind demo mode allows.</summary>
    public bool IsDemo { get; set; }

    public bool Enabled { get; set; } = true;
    public int SortOrder { get; set; }

    /// <summary>
    /// Ask the IBM i's port mapper (port 449) where its host servers listen (sign-on, printer
    /// output), for a system whose ports were moved. Off: IBM's default ports.
    /// </summary>
    public bool UsePortMapper { get; set; }

    /// <summary>The system's colour (#rrggbb) on the page, or none; users may choose their own.</summary>
    public string? Color { get; set; }

    /// <summary>
    /// The theme a new session on it starts in (a built-in's name such as "green", or a
    /// ColorTheme's ID), or null for the page's default. A user may pick another per session.
    /// </summary>
    public string? Theme { get; set; }

    /// <summary>
    /// For tls://: a CA an administrator trusted for this connection only (PEM), as well as the
    /// server's own (Relay:CaPem). With one, a certificate that doesn't chain to a trusted CA is refused.
    /// </summary>
    public string? TrustedCaPem { get; set; }

    /// <summary>
    /// The name the certificate must have, when an administrator accepted one that doesn't name
    /// the host. Null: it must name the host.
    /// </summary>
    public string? TrustedName { get; set; }

    /// <summary>Who trusted the CA, and when.</summary>
    public string? TrustedBy { get; set; }
    public DateTimeOffset? TrustedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public List<ConnectionGrant> Grants { get; set; } = [];

    public string Url => $"{(Secure ? "tls" : "tcp")}://{(Host.Contains(':') ? $"[{Host}]" : Host)}:{Port}";
}

/// <summary>
/// An IBM i user a GreenGlow user signs on with at one system: a user may keep several per
/// system. The password is kept only when the user asked for it to be remembered, sealed
/// with a key that isn't in the database (Credentials:Key); otherwise it lives in the server's
/// memory while the user is signed in, and is asked for again after that.
/// </summary>
public sealed class IbmLogin
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string UserId { get; set; }
    public Guid ConnectionId { get; set; }
    public HostConnection? Connection { get; set; }

    /// <summary>The IBM i user profile, upper case; unique per user and connection.</summary>
    public required string IbmUser { get; set; }

    /// <summary>The remembered password, sealed (see CredentialSeal); null when it isn't remembered.</summary>
    public string? SealedPassword { get; set; }

    /// <summary>
    /// The login a session with none of its own uses for the IBM i's file, database and print
    /// servers: the one the user last signed on with for such a session. One per user and system.
    /// </summary>
    public bool IsDefault { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>A user's own colour for a connection, in place of the one an administrator set.</summary>
public sealed class UserConnectionColor
{
    public required string UserId { get; set; }
    public Guid ConnectionId { get; set; }
    public HostConnection? Connection { get; set; }

    /// <summary>#rrggbb.</summary>
    public required string Color { get; set; }
}

/// <summary>
/// A named colour theme an administrator added, next to the built-in ones (Themes/ThemeCatalog):
/// a base colour the page derives a light and a dark palette from, and colours fine-tuned in
/// either.
/// </summary>
public sealed class ColorTheme
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Unique, ignoring case, among these and the built-in themes.</summary>
    public required string Name { get; set; }

    /// <summary>#rrggbb.</summary>
    public required string Color { get; set; }

    /// <summary>Fine-tuned colours for the light palette: a JSON object of token to #rrggbb.</summary>
    public string Light { get; set; } = "{}";

    /// <summary>The same for the dark palette.</summary>
    public string Dark { get; set; } = "{}";

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// A session a user saved by name: the connection, how the session looks (theme, rule line,
/// screen size) and, optionally, one of their saved logins to sign on with.
/// </summary>
public sealed class SavedSession
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string UserId { get; set; }

    /// <summary>Unique per user, ignoring case.</summary>
    public required string Name { get; set; }

    public Guid ConnectionId { get; set; }
    public HostConnection? Connection { get; set; }

    /// <summary>The theme, as HostConnection.Theme names one; null for the connection's.</summary>
    public string? Theme { get; set; }

    /// <summary>off, crosshair, horizontal or vertical.</summary>
    public string RuleLine { get; set; } = "off";

    /// <summary>scale, stretch or fixed.</summary>
    public string ScreenSize { get; set; } = "scale";

    /// <summary>The font size, in pixels, for a fixed screen size.</summary>
    public int? FontSize { get; set; }

    /// <summary>
    /// One of the user's saved logins for the connection (IbmLogin) to sign on with, or none.
    /// Not a foreign key: a login removed later only means the session opens at the sign-on screen.
    /// </summary>
    public Guid? LoginId { get; set; }

    /// <summary>
    /// A macro the user may play (their own or one shared with them) to play once the session is
    /// past the sign-on screen, as if they had pressed play; or none. Not a foreign key: a macro
    /// removed or no longer shared later only means nothing plays.
    /// </summary>
    public Guid? MacroId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// An extension's package (a .ggx: a zip of its manifest and assemblies), one per extension,
/// uploaded on the admin page or imported from a node's Extensions__Directory. It is in the
/// database so every node of a cluster gets the same one, and loads it.
/// </summary>
public sealed class ExtensionPackage
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>The extension's id, from its manifest: one package per extension.</summary>
    public required string Extension { get; set; }

    public required string Version { get; set; }

    /// <summary>What an enabling is for (ExtensionCatalog.Fingerprint of its files).</summary>
    public required string Fingerprint { get; set; }

    public required byte[] Content { get; set; }

    /// <summary>Who or what put it here: an administrator's upload, or a node's folder.</summary>
    public string AddedBy { get; set; } = "";

    public DateTimeOffset AddedAt { get; set; }
}

/// <summary>
/// An extension enabled for a connection by an administrator, for this exact build of it (its
/// folder's fingerprint): a new build, which may declare more, waits until it is enabled again.
/// With no grants, it is for administrators only, as a connection is.
/// </summary>
public sealed class ExtensionEnablement
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>The extension's id, as its manifest gives it.</summary>
    public required string Extension { get; set; }

    public Guid ConnectionId { get; set; }
    public HostConnection? Connection { get; set; }

    /// <summary>The build that was reviewed (ExtensionCatalog.Fingerprint).</summary>
    public required string Fingerprint { get; set; }

    public string EnabledBy { get; set; } = "";
    public DateTimeOffset EnabledAt { get; set; }
    public List<ExtensionGrant> Grants { get; set; } = [];
}

/// <summary>A user or group an extension is enabled for, on one connection.</summary>
public sealed class ExtensionGrant
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid EnablementId { get; set; }
    public ExtensionEnablement? Enablement { get; set; }
    public PrincipalType PrincipalType { get; set; }

    /// <summary>The directory object ID of the user or group.</summary>
    public required string PrincipalId { get; set; }

    public string DisplayName { get; set; } = "";
}

public enum PrincipalType
{
    User,
    Group,
}

/// <summary>
/// Who may use a connection: an Entra user or group. A connection with no grants is open to
/// administrators only.
/// </summary>
public sealed class ConnectionGrant
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ConnectionId { get; set; }
    public HostConnection? Connection { get; set; }
    public PrincipalType PrincipalType { get; set; }

    /// <summary>The Entra object ID of the user or group.</summary>
    public required string PrincipalId { get; set; }

    /// <summary>The name shown in the admin UI: a UPN or a group name.</summary>
    public string DisplayName { get; set; } = "";
}

public enum LogKind
{
    /// <summary>A host session: the Telnet connection to the IBM i.</summary>
    Session,

    /// <summary>A browser attached to a host session.</summary>
    Frontend,

    /// <summary>An administrator trusted a connection's certificate, or stopped trusting it.</summary>
    Certificate,

    /// <summary>A print session: signed on to the IBM i's Network Print server (printer output).</summary>
    Printer,

    /// <summary>A file session: signed on to the IBM i's file server (the Files panel), with how many files were downloaded or uploaded.</summary>
    Files,

    /// <summary>An administrator drained, resumed or resynced a node (several servers).</summary>
    Node,

    /// <summary>
    /// A sign-in to GreenGlow with a password (a local account, an IBM i user profile, the
    /// breakglass administrator), accepted or refused, a password change, or a change to how
    /// people sign in.
    /// </summary>
    SignIn,
}

/// <summary>
/// The connection log: who connected, from where, to which system and when. Metadata only,
/// never screen contents or keystrokes. A row with no EndedAt is still open.
/// </summary>
public sealed class ConnectionLog
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>The node that wrote the row; only it changes the row.</summary>
    public int Node { get; set; }

    /// <summary>The row's sync version (hybrid logical clock), set by the database on every write.</summary>
    public string Version { get; set; } = "";

    public LogKind Kind { get; set; }
    public Guid SessionId { get; set; }
    public string? UserId { get; set; }
    public string? Upn { get; set; }
    public string? ClientIp { get; set; }
    public string ConnectionName { get; set; } = "";
    public string? DeviceName { get; set; }

    /// <summary>For frontends: owner, full or view.</summary>
    public string? Role { get; set; }

    /// <summary>For print sessions: the IBM i user signed on to the Network Print server.</summary>
    public string? IbmUser { get; set; }

    /// <summary>For print sessions: how many spooled files were opened. Never which ones.</summary>
    public int? FilesOpened { get; set; }

    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public string? EndReason { get; set; }
}

public enum ShareAccess
{
    ViewOnly,
    FullAccess,
}

/// <summary>A link to a live host session, shared with named users.</summary>
public sealed class SessionShare
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid SessionId { get; set; }
    public required string OwnerUserId { get; set; }

    /// <summary>The random part of the link; only people in Recipients can use it.</summary>
    public required string Token { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public List<ShareRecipient> Recipients { get; set; } = [];
}

public sealed class ShareRecipient
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ShareId { get; set; }
    public SessionShare? Share { get; set; }

    /// <summary>The Entra object ID when known (from a directory search).</summary>
    public string? UserId { get; set; }
    public required string Upn { get; set; }
    public string DisplayName { get; set; } = "";
    public ShareAccess Access { get; set; }
}

/// <summary>
/// A user's macro, kept as Host-on-Demand macro XML (the format ACS saves), so macros move
/// between ACS and GreenGlow unchanged. It holds keys and screen checks only: recording never
/// keeps what was typed into a nondisplay field.
/// </summary>
public sealed class Macro
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string OwnerUserId { get; set; }
    public required string OwnerUpn { get; set; }

    /// <summary>Unique among one owner's macros, ignoring case.</summary>
    public required string Name { get; set; }

    public string Description { get; set; } = "";

    /// <summary>The Host-on-Demand macro XML.</summary>
    public required string Content { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public List<MacroShare> Shares { get; set; } = [];
}

/// <summary>Someone a macro is shared with: an Entra user or group, who may play it but not change it.</summary>
public sealed class MacroShare
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid MacroId { get; set; }
    public Macro? Macro { get; set; }
    public PrincipalType PrincipalType { get; set; }

    /// <summary>The Entra object ID of the user or group.</summary>
    public required string PrincipalId { get; set; }

    /// <summary>A UPN or a group name, as the owner chose it.</summary>
    public string DisplayName { get; set; } = "";
}

/// <summary>A key combination a user gave a macro (their own, or one shared with them).</summary>
public sealed class MacroKey
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string UserId { get; set; }
    public Guid MacroId { get; set; }
    public Macro? Macro { get; set; }

    /// <summary>As the page names it, such as "Alt+Shift+1"; unique per user.</summary>
    public required string Keys { get; set; }
}

/// <summary>A key of the ASP.NET Data Protection key ring (sign-in cookies), synced so every node reads every cookie.</summary>
public sealed class SigningKey
{
    /// <summary>The key's friendly name, such as key-&lt;guid&gt;.</summary>
    public required string Name { get; set; }

    /// <summary>The key's XML as Data Protection writes it.</summary>
    public required string Xml { get; set; }
}
