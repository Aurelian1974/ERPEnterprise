using System.Data;
using System.Data.Common;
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
        DapperTypes.Register();
        return new CommandDefinition(procedure, parameters, session.Transaction, commandTimeout, CommandType.StoredProcedure, cancellationToken: ct);
    }

    /// <summary>O interogare text parametrizata, pentru citiri; scrierile trec prin proceduri (SP-01).</summary>
    public static CommandDefinition Sql(this IDbSession session, string sql, object? parameters, CancellationToken ct, int? commandTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        DapperTypes.Register();
        return new CommandDefinition(sql, parameters, session.Transaction, commandTimeout, CommandType.Text, cancellationToken: ct);
    }

    /// <summary>
    /// Apelul unei proceduri pe o conexiune proprie, in afara <see cref="IDbSession"/>: lucrul de fundal cu scope si tranzactie proprii
    /// (dispecerul outbox-ului, joburile, licenta, NET-27). <paramref name="transaction"/> e tranzactia deschisa de apelant sau <c>null</c>.
    /// </summary>
    public static CommandDefinition Proc(string procedure, object? parameters, DbTransaction? transaction, CancellationToken ct, int? commandTimeout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(procedure);
        DapperTypes.Register();
        return new CommandDefinition(procedure, parameters, transaction, commandTimeout, CommandType.StoredProcedure, cancellationToken: ct);
    }

    /// <summary>O interogare text pe o conexiune proprie, ca <see cref="Proc(string, object?, DbTransaction?, CancellationToken, int?)"/>.</summary>
    public static CommandDefinition Sql(string sql, object? parameters, DbTransaction? transaction, CancellationToken ct, int? commandTimeout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        DapperTypes.Register();
        return new CommandDefinition(sql, parameters, transaction, commandTimeout, CommandType.Text, cancellationToken: ct);
    }
}
