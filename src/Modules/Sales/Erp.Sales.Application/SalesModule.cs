namespace Erp.Sales.Application;

/// <summary>Codul modulului in licenta (08, 4.3) si in [Module].</summary>
public static class SalesModule
{
    public const string Code = "Sales";
}

/// <summary>
/// Permisiunile Vanzarilor (02.03, V1 8); aceleasi coduri ca in seed-ul sales (core.Permission, ModuleCode „Sales”). Permisiunile partilor V2–V7 se
/// adauga cu partile lor.
/// </summary>
public static class SalesPermissions
{
    public const string CustomerTermsView = "Sales.CustomerTerms.View";
    public const string CustomerTermsManage = "Sales.CustomerTerms.Manage";
    public const string CustomerBlock = "Sales.Customer.Block";
    public const string CreditRelease = "Sales.Credit.Release";
    public const string CreditViewExposure = "Sales.Credit.ViewExposure";
    public const string CustomerItemManage = "Sales.CustomerItem.Manage";
    public const string AgentManage = "Sales.Agent.Manage";
    public const string DocumentChangeAgent = "Sales.Document.ChangeAgent";
    public const string ReturnWithoutSource = "Sales.Return.WithoutSource";
    public const string NomenclatureManage = "Sales.Nomenclature.Manage";
    public const string SettingsManage = "Sales.Settings.Manage";
}

/// <summary>Rezultatul unei salvari: identificatorul si versiunea noua (SQL-19).</summary>
public sealed record SalesSaved(int Id, byte[] RowVersion);

/// <summary>Rezultatul salvarii unui document (identificator bigint) cu avertizarile care nu blocheaza.</summary>
public sealed record SalesDocumentSaved(long Id, byte[] RowVersion, IReadOnlyList<string> Warnings);

/// <summary>Assembly-ul cazurilor de utilizare, dat pipeline-ului comun (AddErpMediator) de gazda.</summary>
public static class SalesApplication
{
    public static System.Reflection.Assembly Assembly => typeof(SalesApplication).Assembly;
}
