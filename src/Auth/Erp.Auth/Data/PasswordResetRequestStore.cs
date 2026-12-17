using System.Data;
using Dapper;
using Erp.Core.Contracts;

namespace Erp.Auth.Data;

/// <summary>Cererile de recuperare a parolei (ids.PasswordResetRequest), pentru limita pe ora a fiecarui cont (02.01, 11.2).</summary>
public sealed class PasswordResetRequestStore(IDbSession session)
{
    /// <summary>Inregistreaza cererea, in tranzactia apelantului; false = contul a atins limita pe ora.</summary>
    public Task<bool> RegisterAsync(int userAccountId, int maxPerHour, CancellationToken ct)
    {
        var transaction = session.RequireTransaction();
        return session.Connection.QuerySingleAsync<bool>(new CommandDefinition("ids.usp_PasswordResetRequest_Register",
            new { UserAccountId = userAccountId, MaxPerHour = maxPerHour }, transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));
    }
}
