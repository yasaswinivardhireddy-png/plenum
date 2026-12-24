using System.Data;
using System.Data.Common;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Plenum.Data;

/// <summary>The tenant that the current request or message belongs to.</summary>
public interface ITenant
{
    string Id { get; }
}

public static partial class Sql
{
    /// <summary>Opens a connection on which SQL Server shows one tenant only.</summary>
    public static async Task<SqlConnection> OpenAsync(string connectionString, string tenantId, CancellationToken stop)
    {
        var connection = new SqlConnection(connectionString);
        try
        {
            await connection.OpenAsync(stop);
            await SetTenantAsync(connection, tenantId, stop);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    internal static async Task SetTenantAsync(DbConnection connection, string tenantId, CancellationToken stop)
    {
        // Read-only: nothing on this connection can switch to another tenant until the pool resets it.
        await using var command = Command(connection, "EXEC sys.sp_set_session_context N'tenant', @tenant, @read_only = 1;", ("@tenant", tenantId));
        await command.ExecuteNonQueryAsync(stop);
    }

    public static DbCommand Command(DbConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }
        return command;
    }

    /// <summary>Creates the database if it is missing and runs the scripts that have not run yet.</summary>
    public static async Task MigrateAsync(string connectionString, CancellationToken stop = default)
    {
        var target = new SqlConnectionStringBuilder(connectionString);
        var database = target.InitialCatalog;
        await using (var master = new SqlConnection(new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" }.ToString()))
        {
            await master.OpenAsync(stop);
            await using var create = Command(master,
                "IF DB_ID(@name) IS NULL BEGIN DECLARE @sql nvarchar(300) = N'CREATE DATABASE ' + QUOTENAME(@name); EXEC (@sql); END",
                ("@name", database));
            await create.ExecuteNonQueryAsync(stop);
        }

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(stop);
        await using (var prepare = Command(connection, """
            IF OBJECT_ID(N'dbo.SchemaVersions') IS NULL
                CREATE TABLE dbo.SchemaVersions (Script varchar(100) NOT NULL PRIMARY KEY, AppliedAt datetime2(3) NOT NULL DEFAULT SYSUTCDATETIME());
            EXEC sys.sp_getapplock @Resource = N'plenum-schema', @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 60000;
            """))
            await prepare.ExecuteNonQueryAsync(stop);

        var assembly = Assembly.GetExecutingAssembly();
        foreach (var resource in assembly.GetManifestResourceNames().Where(name => name.EndsWith(".sql", StringComparison.Ordinal)).Order())
        {
            await using var known = Command(connection, "SELECT COUNT(*) FROM dbo.SchemaVersions WHERE Script = @script;", ("@script", resource));
            if ((int)(await known.ExecuteScalarAsync(stop))! > 0) continue;

            using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
            var script = await reader.ReadToEndAsync(stop);
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, stop);
            foreach (var batch in BatchSeparator().Split(script).Where(batch => !string.IsNullOrWhiteSpace(batch)))
            {
                await using var command = Command(connection, batch);
                command.Transaction = transaction;
                await command.ExecuteNonQueryAsync(stop);
            }
            await using var done = Command(connection, "INSERT dbo.SchemaVersions (Script) VALUES (@script);", ("@script", resource));
            done.Transaction = transaction;
            await done.ExecuteNonQueryAsync(stop);
            await transaction.CommitAsync(stop);
        }
    }

    [GeneratedRegex(@"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex BatchSeparator();
}

/// <summary>Sets the tenant on every connection that Entity Framework opens.</summary>
public sealed class TenantConnectionInterceptor(ITenant tenant) : DbConnectionInterceptor
{
    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default) =>
        Sql.SetTenantAsync(connection, tenant.Id, cancellationToken);

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) =>
        throw new NotSupportedException("Use the async methods of the DbContext.");
}
