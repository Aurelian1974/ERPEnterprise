namespace Erp.Integrations.Domain;

/// <summary>Mediul conexiunii ANAF (02.14, 3.1, regula 6): adresele /test/ sau /prod/ ale serviciilor.</summary>
public enum AnafEnvironment : byte
{
    Test = 1,
    Production = 2,
}

/// <summary>Starea conexiunii ANAF (02.14, 3.1).</summary>
public enum AnafConnectionStatus : byte
{
    Unauthorized = 1,
    Active = 2,
    ExpiringSoon = 3,
    Expired = 4,
    Disabled = 5,
}

/// <summary>Regulile token-urilor OAuth ANAF (02.14, 3.1, 4.1, 9.1): cand se reimprospateaza si ce stare are conexiunea dupa expirarea refresh-ului.</summary>
public static class AnafTokenRules
{
    /// <summary>Durata token-ului de acces cand raspunsul ANAF nu o da (9.1: 90 de zile).</summary>
    public static readonly TimeSpan DefaultAccessLifetime = TimeSpan.FromDays(90);

    /// <summary>Durata token-ului de reimprospatare (9.1: 365 de zile); raspunsul ANAF nu o da.</summary>
    public static readonly TimeSpan RefreshLifetime = TimeSpan.FromDays(365);

    /// <summary>Starea „state” a autorizarii e valabila 10 minute (4.1, cazuri: 55002).</summary>
    public static readonly TimeSpan StateLifetime = TimeSpan.FromMinutes(10);

    /// <summary>Starea conexiunii autorizate dupa expirarea refresh-ului: expirata, expira curand (sub alertDays) sau activa.</summary>
    public static AnafConnectionStatus StatusFor(DateTime refreshExpiresAt, DateTime now, int alertDays) =>
        refreshExpiresAt <= now ? AnafConnectionStatus.Expired
        : refreshExpiresAt < now.AddDays(alertDays) ? AnafConnectionStatus.ExpiringSoon
        : AnafConnectionStatus.Active;

    /// <summary>Token-ul de acces se reimprospateaza cand mai are sub refreshDays (implicit 14) sau lipseste.</summary>
    public static bool AccessNeedsRefresh(DateTime? accessExpiresAt, DateTime now, int refreshDays) =>
        accessExpiresAt is null || accessExpiresAt.Value < now.AddDays(refreshDays);

    /// <summary>Conexiunea poate trimite: activa sau expira curand (6, porturile).</summary>
    public static bool CanCall(AnafConnectionStatus status) => status is AnafConnectionStatus.Active or AnafConnectionStatus.ExpiringSoon;
}
