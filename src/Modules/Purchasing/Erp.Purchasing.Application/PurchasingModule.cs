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
    public const string OrderView = "Purch.Order.View";
    public const string OrderManage = "Purch.Order.Manage";
    public const string OrderSend = "Purch.Order.Send";
    public const string OrderCancel = "Purch.Order.Cancel";
    public const string OrderEditVat = "Purch.Order.EditVat";
    public const string ApprovalManage = "Purch.Approval.Manage";
    public const string DeliveryNoteManage = "Purch.DeliveryNote.Manage";
    public const string ReceiptView = "Purch.Receipt.View";
    public const string ReceiptEdit = "Purch.Receipt.Edit";
    public const string ReceiptValidate = "Purch.Receipt.Validate";
    public const string ReceiptReverse = "Purch.Receipt.Reverse";
    public const string ReceiptEditPrice = "Purch.Receipt.EditPrice";
    public const string ReceiptAcceptOverTolerance = "Purch.Receipt.AcceptOverTolerance";
    public const string ReceiptAcceptShortShelfLife = "Purch.Receipt.AcceptShortShelfLife";
    public const string ReceiptNoSupplierDoc = "Purch.Receipt.NoSupplierDoc";
    public const string ReceiptCommitteeManage = "Purch.ReceiptCommittee.Manage";
    public const string ReturnEdit = "Purch.Return.Edit";
    public const string ReturnValidate = "Purch.Return.Validate";
    public const string ReturnManual = "Purch.Return.Manual";
    public const string InboxView = "Purch.Inbox.View";
    public const string InboxProcess = "Purch.Inbox.Process";
    public const string InvoiceView = "Purch.Invoice.View";
    public const string InvoiceEdit = "Purch.Invoice.Edit";
    public const string InvoiceValidate = "Purch.Invoice.Validate";
    public const string InvoiceReverse = "Purch.Invoice.Reverse";
    public const string InvoiceDecideDifferences = "Purch.Invoice.DecideDifferences";
    public const string InvoiceEditVat = "Purch.Invoice.EditVat";
    public const string InvoiceValidateWithoutSpv = "Purch.Invoice.ValidateWithoutSpv";
    public const string InvoiceValidateBeforeApproval = "Purch.Invoice.ValidateBeforeApproval";
    public const string CostSplitTemplateManage = "Purch.CostSplitTemplate.Manage";
    public const string CustomsView = "Purch.Customs.View";
    public const string CustomsEdit = "Purch.Customs.Edit";
    public const string CustomsValidate = "Purch.Customs.Validate";
    public const string CustomsReverse = "Purch.Customs.Reverse";
    public const string CustomsTariffManage = "Purch.CustomsTariff.Manage";
    public const string LandedCostEdit = "Purch.LandedCost.Edit";
    public const string LandedCostValidate = "Purch.LandedCost.Validate";
    public const string ImportShipmentManage = "Purch.ImportShipment.Manage";
    public const string RequestCreate = "Purch.Request.Create";
    public const string RequestViewAll = "Purch.Request.ViewAll";
    public const string NeedManage = "Purch.Need.Manage";
    public const string RfqManage = "Purch.Rfq.Manage";
    public const string QuotationAward = "Purch.Quotation.Award";
    public const string ReportView = "Purch.Report.View";
    public const string ReportViewValue = "Purch.Report.ViewValue";
    public const string PerformanceView = "Purch.Performance.View";
    public const string PerformanceSettings = "Purch.Performance.Settings";
    public const string EvaluationEdit = "Purch.SupplierEvaluation.Edit";
    public const string EvaluationApprove = "Purch.SupplierEvaluation.Approve";
    public const string EvaluationCampaign = "Purch.SupplierEvaluation.Campaign";
    public const string LeadTimeAccept = "Purch.LeadTime.Accept";
    public const string ExceptionLogView = "Purch.ExceptionLog.View";
    public const string DashboardView = "Purch.Dashboard.View";
}

/// <summary>Rezultatul unei salvari: identificatorul si versiunea noua (SQL-19).</summary>
public sealed record PurchasingSaved(int Id, byte[] RowVersion);

/// <summary>Rezultatul salvarii unei comenzi (identificator bigint) cu avertizarile care nu blocheaza (A3 4.1).</summary>
public sealed record PurchaseOrderSaved(long Id, byte[] RowVersion, IReadOnlyList<string> Warnings);

/// <summary>Assembly-ul cazurilor de utilizare, dat pipeline-ului comun (AddErpMediator) de gazda.</summary>
public static class PurchasingApplication
{
    public static System.Reflection.Assembly Assembly => typeof(PurchasingApplication).Assembly;
}
