using Microsoft.Data.SqlClient;

namespace Erp.Hosting;

/// <summary>
/// Autentificarea SQL pentru mediul de dezvoltare din Docker (build/test-e2e.ps1): containerul Linux nu are Windows authentication. Exista doar in
/// build-ul Debug si doar cu ERP_DEV_SQL_PASSWORD setat (ERP_DEV_SQL_USER, implicit sa); kitul de productie (Release) foloseste numai Windows
/// authentication (R5, D3).
/// </summary>
public static class DevSqlLogin
{
    public const string UserVariable = "ERP_DEV_SQL_USER";
    public const string PasswordVariable = "ERP_DEV_SQL_PASSWORD";

    /// <summary>Inlocuieste Windows authentication cu loginul SQL dat in mediu; fara variabila (sau in Release) nu schimba nimic.</summary>
    public static void Apply(SqlConnectionStringBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
#if DEBUG
        if (Environment.GetEnvironmentVariable(PasswordVariable) is { Length: > 0 } password)
        {
            builder.IntegratedSecurity = false;
            builder.UserID = Environment.GetEnvironmentVariable(UserVariable) is { Length: > 0 } user ? user : "sa";
            builder.Password = password;
        }
#endif
    }
}
