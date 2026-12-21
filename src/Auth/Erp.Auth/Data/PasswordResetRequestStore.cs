using Dapper;
using Erp.Core.Contracts;
using Erp.Data;

namespace Erp.Auth.Data;

/// <summary>Cererile de recuperare a parolei (ids.PasswordResetRequest), pentru limita pe ora a fiecarui cont (02.01, 11.2).</summary>
public sealed class PasswordResetRequestStore(IDbSession session)
{
    /// <summary>Inregistreaza cererea, in tranzactia apelantului; false = contul a atins limita pe ora.</summary>
    public Task<bool> RegisterAsync(int userAccountId, int maxPerHour, CancellationToken ct)
    {
        session.RequireTransaction();
        return session.Connection.QuerySingleAsync<bool>(session.Proc("ids.usp_PasswordResetRequest_Register",
            new { UserAccountId = userAccountId, MaxPerHour = maxPerHour }, ct));
    }
}
