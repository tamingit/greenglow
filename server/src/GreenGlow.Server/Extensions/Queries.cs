using System.Data;
using System.Data.Odbc;
using GreenGlow.Server.Configuration;
using GreenGlow.Server.Logins;

namespace GreenGlow.Server.Extensions;

/// <summary>Runs an extension's declared query against the session's IBM i, as the user, read only.</summary>
public interface IQueryRunner
{
    Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> RunAsync(Target target, IbmCredential credential, string sql,
        IReadOnlyList<object?> parameters, CancellationToken cancel);
}

/// <summary>
/// Through IBM i Access ODBC (the driver is in the server's image), on a read-only connection
/// (CONNTYPE=2: the database refuses anything but a query), with the user's own authority, the
/// SQL as declared and its parameters bound, never spliced in. At most MaxRows rows.
/// </summary>
public sealed class OdbcQueryRunner : IQueryRunner
{
    public const int MaxRows = 10_000;
    private const string Driver = "IBM i Access ODBC Driver";

    public async Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> RunAsync(Target target, IbmCredential credential, string sql,
        IReadOnlyList<object?> parameters, CancellationToken cancel)
    {
        var connection = new OdbcConnectionStringBuilder
        {
            ["DRIVER"] = Driver,
            ["SYSTEM"] = target.Host,
            ["UID"] = credential.User,
            ["PWD"] = credential.Password,
            // Read only: SELECT and nothing else, whatever the SQL says.
            ["CONNTYPE"] = "2",
            ["NAM"] = "0",
            ["CMT"] = "0",
            // tls:// systems are reached over TLS here too.
            ["SSL"] = target.Secure ? "1" : "0",
        };
        await using var db = new OdbcConnection(connection.ConnectionString);
        await db.OpenAsync(cancel);
        await using var command = db.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 60;
        foreach (var value in parameters) command.Parameters.Add(new OdbcParameter { Value = value ?? DBNull.Value });
        await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, cancel);
        var rows = new List<IReadOnlyDictionary<string, object?>>();
        while (rows.Count < MaxRows && await reader.ReadAsync(cancel))
        {
            var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < reader.FieldCount; i++) row[reader.GetName(i)] = await reader.IsDBNullAsync(i, cancel) ? null : reader.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }
}
