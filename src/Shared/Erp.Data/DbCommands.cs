using System.Data;
using Dapper;
using Erp.Core.Contracts;

namespace Erp.Data;

/// <summary>
/// Comenzile Dapper ale claselor de acces (NET-07): mereu pe tranzactia curenta din <see cref="IDbSession"/>, cu procedura ca
/// <see cref="CommandType.StoredProcedure"/> si cu anularea cererii. Inlocuiesc ajutoarele <c>Command(...)</c> copiate in fiecare store.
/// </summary>
public static class DbCommands
{
    /// <summary>Apelul unei proceduri stocate, de exemplu <c>session.Connection.ExecuteAsync(session.Proc("inv.usp_Depot_Save", new { ... }, ct))</c>.</summary>
    public static CommandDefinition Proc(this IDbSession session, string procedure, object? parameters, CancellationToken ct, int? commandTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(procedure);
        return new CommandDefinition(procedure, parameters, session.Transaction, commandTimeout, CommandType.StoredProcedure, cancellationToken: ct);
    }

    /// <summary>O interogare text parametrizata, pentru citiri; scrierile trec prin proceduri (SP-01).</summary>
    public static CommandDefinition Sql(this IDbSession session, string sql, object? parameters, CancellationToken ct, int? commandTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        return new CommandDefinition(sql, parameters, session.Transaction, commandTimeout, CommandType.Text, cancellationToken: ct);
    }
}
