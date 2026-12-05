using Microsoft.Data.SqlClient;

namespace Erp.DevDatabase.Sync;

/// <summary>
/// Loginul SQL al mediului de dezvoltare din Docker (build/test-e2e.ps1), aceleasi variabile ca Erp.Hosting.DevSqlLogin: ERP_DEV_SQL_PASSWORD
/// (si ERP_DEV_SQL_USER, implicit sa). Fara variabila, conexiunea ramane a dezvoltatorului (Windows authentication).
/// </summary>
public static class DevSqlConnection
{
    public static Action<SqlConnectionStringBuilder>? FromEnvironment() =>
        Environment.GetEnvironmentVariable("ERP_DEV_SQL_PASSWORD") is { Length: > 0 } password
            ? builder =>
            {
                builder.IntegratedSecurity = false;
                builder.UserID = Environment.GetEnvironmentVariable("ERP_DEV_SQL_USER") is { Length: > 0 } user ? user : "sa";
                builder.Password = password;
            }
            : null;
}
