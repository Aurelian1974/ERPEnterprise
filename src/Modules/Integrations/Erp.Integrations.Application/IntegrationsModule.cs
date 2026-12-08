namespace Erp.Integrations.Application;

/// <summary>Codul modulului in licenta (08, 4.3) si in [Module].</summary>
public static class IntegrationsModule
{
    public const string Code = "Integrations";
}

/// <summary>
/// Permisiunile Integrarilor ANAF (02.14, 8); aceleasi coduri ca in seed-ul intg (core.Permission, ModuleCode „Intg”). Codul modulului din licenta
/// ramane „Integrations”.
/// </summary>
public static class IntegrationsPermissions
{
    public const string ConnectionView = "Intg.Connection.View";
    public const string ConnectionManage = "Intg.Connection.Manage";
    public const string MessageView = "Intg.Message.View";
    public const string MessageRetry = "Intg.Message.Retry";
    public const string ValidatorUse = "Intg.Validator.Use";
}

/// <summary>Codurile de eroare ale Integrarilor din cod (02.14, plaja 55000–55999); cele din SQL sunt in IntegrationsSqlErrors.</summary>
public static class IntegrationsErrors
{
    /// <summary>55002: „state” lipsa, alterat, expirat (10 minute) sau al altui utilizator.</summary>
    public const string OAuthStateInvalid = "INTG_OAUTH_STATE_INVALID";

    /// <summary>55003: ANAF a refuzat codul de autorizare sau token-ul de reimprospatare.</summary>
    public const string OAuthRefused = "INTG_OAUTH_REFUSED";

    /// <summary>55004: conexiunea a expirat, e dezactivata sau ANAF refuza token-ul si dupa reimprospatare.</summary>
    public const string ConnectionExpired = "INTG_CONNECTION_EXPIRED";

    /// <summary>55009: ANAF nu raspunde (retea, 5xx, 429) dupa reincercari.</summary>
    public const string AnafUnavailable = "INTG_ANAF_UNAVAILABLE";

    public const string ConnectionNotFound = "INTG_CONNECTION_NOT_FOUND";

    /// <summary>55104: incarcarea s-a intrerupt dupa trimiterea corpului (timeout, 5xx); nu se stie daca ANAF a primit fisierul.</summary>
    public const string AnafOutcomeUnknown = "INTG_ANAF_OUTCOME_UNKNOWN";

    /// <summary>55301: Java sau DUKIntegrator nu sunt configurate ori nu pot fi rulate (Finantele raspund 51953).</summary>
    public const string DeclarationValidatorUnavailable = Contracts.IDeclarationValidator.UnavailableCode;

    /// <summary>55302: declaratia are erori de validare, deci DUKIntegrator nu creeaza PDF-ul.</summary>
    public const string DeclarationInvalid = "INTG_DECLARATION_INVALID";

    /// <summary>55303: XML-ul e-Factura are erori, deci ANAF nu creeaza PDF-ul validat.</summary>
    public const string EInvoiceInvalid = "INTG_EINVOICE_INVALID";

    /// <summary>55501: data transportului e la mai mult de 3 zile calendaristice in viitor (cererea nu ajunge la ANAF).</summary>
    public const string ETransportDateWindow = Domain.ETransportRules.DateWindowCode;

    /// <summary>55502: declaratia nu are datele cerute de schema v2 (judet, vehicul, punct de frontiera, linii).</summary>
    public const string ETransportIncomplete = Domain.ETransportRules.IncompleteCode;

    /// <summary>55503: UIT-ul nu a fost obtinut prin integrare (fara declaratia lui nu se poate corecta, sterge sau confirma).</summary>
    public const string ETransportUitUnknown = "INTG_ETRANSPORT_UIT_UNKNOWN";
}

public static class IntegrationsApplication
{
    public static System.Reflection.Assembly Assembly => typeof(IntegrationsApplication).Assembly;
}
