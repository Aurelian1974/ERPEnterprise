namespace Erp.Purchasing.Application;

/// <summary>Codul modulului in licenta (08, 4.3) si in [Module].</summary>
public static class PurchasingModule
{
    public const string Code = "Purchasing";
}

/// <summary>
/// Permisiunile Achizitiilor (02.04, A1 8); aceleasi coduri ca in seed-ul purch (core.Permission, ModuleCode „Purch”). Prefixul „Purch.”
/// e cel din specificatia validata; codul modulului din licenta ramane „Purchasing”.
/// </summary>
public static class PurchasingPermissions
{
    public const string SupplierTermsView = "Purch.SupplierTerms.View";
    public const string SupplierTermsManage = "Purch.SupplierTerms.Manage";
    public const string SupplierBlock = "Purch.Supplier.Block";
    public const string SupplierItemManage = "Purch.SupplierItem.Manage";
    public const string PriceListView = "Purch.PriceList.View";
    public const string PriceListManage = "Purch.PriceList.Manage";
    public const string SettingsManage = "Purch.Settings.Manage";
    public const string BuyerManage = "Purch.Buyer.Manage";
}

/// <summary>Rezultatul unei salvari: identificatorul si versiunea noua (SQL-19).</summary>
public sealed record PurchasingSaved(int Id, byte[] RowVersion);

/// <summary>Assembly-ul cazurilor de utilizare, dat pipeline-ului comun (AddErpMediator) de gazda.</summary>
public static class PurchasingApplication
{
    public static System.Reflection.Assembly Assembly => typeof(PurchasingApplication).Assembly;
}
