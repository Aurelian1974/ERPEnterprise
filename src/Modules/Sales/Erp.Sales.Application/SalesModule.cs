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
    public const string ReturnView = "Sales.Return.View";
    public const string ReturnEdit = "Sales.Return.Edit";
    public const string ReturnApprove = "Sales.Return.Approve";
    public const string ReturnReceive = "Sales.Return.Receive";
    public const string ReturnPolicyOverride = "Sales.Return.PolicyOverride";
    public const string ReturnDisposition = "Sales.Return.Disposition";
    public const string CreditNoteEdit = "Sales.Credit.Edit";
    public const string CreditNoteValidate = "Sales.Credit.Validate";
    public const string CreditNoteApprove = "Sales.Credit.Approve";
    public const string RebateSettle = "Sales.Rebate.Settle";
    public const string RebateManage = "Sales.Rebate.Manage";
    public const string DiscountView = "Sales.Discount.View";
    public const string DiscountManage = "Sales.Discount.Manage";

    // V7.1: rapoartele, tintele, comisioanele, faptul de vanzare si jurnalul de exceptii (V7 8).
    public const string ReportView = "Sales.Report.View";
    public const string ReportViewMargin = "Sales.Report.ViewMargin";
    public const string TargetManage = "Sales.Target.Manage";
    public const string CommissionView = "Sales.Commission.View";
    public const string CommissionManage = "Sales.Commission.Manage";
    public const string CommissionApprove = "Sales.Commission.Approve";
    public const string FactReassign = "Sales.Fact.Reassign";
    public const string ExceptionLogView = "Sales.ExceptionLog.View";

    public const string NomenclatureManage = "Sales.Nomenclature.Manage";
    public const string SettingsManage = "Sales.Settings.Manage";

    // V2.1: preturile (V2 8).
    public const string PriceListView = "Sales.PriceList.View";
    public const string PriceListManage = "Sales.PriceList.Manage";
    public const string PriceChangePrepare = "Sales.PriceChange.Prepare";
    public const string PriceChangeApprove = "Sales.PriceChange.Approve";
    public const string PriceOverride = "Sales.Price.Override";
    public const string PriceChangeList = "Sales.Price.ChangeList";
    public const string PriceViewCost = "Sales.Price.ViewCost";

    // V3.1: ofertele (V3 8).
    public const string QuoteView = "Sales.Quote.View";
    public const string QuoteEdit = "Sales.Quote.Edit";
    public const string QuoteSend = "Sales.Quote.Send";
    public const string QuoteCancel = "Sales.Quote.Cancel";
    public const string QuoteReserve = "Sales.Quote.Reserve";

    // V3.2: comenzile (V3 8).
    public const string OrderView = "Sales.Order.View";
    public const string OrderEdit = "Sales.Order.Edit";
    public const string OrderConfirm = "Sales.Order.Confirm";
    public const string OrderCancel = "Sales.Order.Cancel";
    public const string OrderCloseLine = "Sales.Order.CloseLine";
    public const string OrderPromiseOverride = "Sales.Order.PromiseOverride";

    // V3.3: importul, avansul, aprobarea pe valoare si proformele (V3 8).
    public const string OrderImport = "Sales.Order.Import";
    public const string OrderReleaseAdvanceHold = "Sales.Order.ReleaseAdvanceHold";
    public const string ApprovalValue = "Sales.Approval.Value";
    public const string ProformaView = "Sales.Proforma.View";
    public const string ProformaEdit = "Sales.Proforma.Edit";
    public const string ProformaIssue = "Sales.Proforma.Issue";
    public const string ProformaCancel = "Sales.Proforma.Cancel";
    public const string ProformaLinkPayment = "Sales.Proforma.LinkPayment";

    // Avizul (V4 8): consultarea, ciorna, validarea cu iesirea din stoc si stornarea avizului nefacturat.
    public const string DeliveryNoteView = "Sales.DeliveryNote.View";
    public const string DeliveryNoteEdit = "Sales.DeliveryNote.Edit";
    public const string DeliveryNoteValidate = "Sales.DeliveryNote.Validate";
    public const string DeliveryNoteReverse = "Sales.DeliveryNote.Reverse";
    public const string DeliveryNoteConfirm = "Sales.DeliveryNote.Confirm";
    public const string DeliveryOrderView = "Sales.DeliveryOrder.View";
    public const string DeliveryOrderEdit = "Sales.DeliveryOrder.Edit";
    public const string DeliveryOrderRelease = "Sales.DeliveryOrder.Release";
    public const string DeliveryOrderPick = "Sales.DeliveryOrder.Pick";
    public const string DeliveryPlanManage = "Sales.DeliveryPlan.Manage";
    public const string ETransportManage = "Sales.ETransport.Manage";
    public const string ConsignmentManage = "Sales.Consignment.Manage";
    public const string InvoiceView = "Sales.Invoice.View";
    public const string InvoiceEdit = "Sales.Invoice.Edit";
    public const string InvoiceValidate = "Sales.Invoice.Validate";
    public const string InvoiceMass = "Sales.Invoice.Mass";
    public const string InvoiceAdvance = "Sales.Invoice.Advance";
    public const string InvoiceWithDelivery = "Sales.Invoice.WithDelivery";
    public const string InvoiceViewCost = "Sales.Invoice.ViewCost";
    public const string InvoiceAssetLine = "Sales.Invoice.AssetLine";
    /// <summary>Dreptul ingust al contabilului de mijloace fixe: emite numai factura FV-MF (02.15 M5, Precizare D3).</summary>
    public const string InvoiceAssetSale = "Sales.Invoice.AssetSale";
    public const string BillingPlanManage = "Sales.BillingPlan.Manage";
    public const string EInvoiceView = "Sales.EInvoice.View";
    public const string EInvoiceResubmit = "Sales.EInvoice.Resubmit";
    public const string EInvoiceCorrect = "Sales.EInvoice.Correct";
}

/// <summary>Rezultatul unei salvari: identificatorul si versiunea noua (SQL-19).</summary>
public sealed record SalesSaved(int Id, byte[] RowVersion);

/// <summary>Rezultatul salvarii unei linii (identificator bigint), de exemplu o linie de lista de preturi.</summary>
public sealed record SalesLineSaved(long Id, byte[] RowVersion);

/// <summary>Rezultatul salvarii unui document (identificator bigint) cu avertizarile care nu blocheaza.</summary>
public sealed record SalesDocumentSaved(long Id, byte[] RowVersion, IReadOnlyList<string> Warnings);

/// <summary>Rezultatul unei salvari cu avertizarile care nu blocheaza (de exemplu termenul de plata peste prag, V1 3.4).</summary>
public sealed record SalesSavedWithWarnings(int Id, byte[] RowVersion, IReadOnlyList<string> Warnings);

/// <summary>Ziua calendaristica din Romania (NET-15), pentru perioadele portofoliilor si propunerea agentului.</summary>
public static class SalesDays
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Bucharest");

    public static DateOnly Today(TimeProvider time) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), Zone).DateTime);
}

/// <summary>Erorile de validare ale vanzarilor care nu vin din SQL (referinte verificate prin contractele altor module).</summary>
internal static class SalesErrors
{
    public static Erp.Core.Contracts.ErpException InvalidReference(string message) =>
        new(Erp.Core.Contracts.ErpErrorKind.Validation, "SALES_INVALID_REFERENCE", message);
}

/// <summary>Gestiunile propuse de vanzari sunt ale Stocurilor (fara cheie straina): a firmei curente si activa.</summary>
internal static class SalesWarehouses
{
    public static async Task EnsureAsync(Erp.Inventory.Contracts.IWarehouseLookup warehouses, int? warehouseId, int companyId, string label, CancellationToken ct)
    {
        if (warehouseId is not { } id)
        {
            return;
        }

        var warehouse = await warehouses.GetAsync(id, ct).ConfigureAwait(false);
        if (warehouse is null || warehouse.CompanyId != companyId || !warehouse.IsActive)
        {
            throw SalesErrors.InvalidReference($"{label} nu există în firmă sau este inactivă.");
        }
    }
}

/// <summary>Assembly-ul cazurilor de utilizare, dat pipeline-ului comun (AddErpMediator) de gazda.</summary>
public static class SalesApplication
{
    public static System.Reflection.Assembly Assembly => typeof(SalesApplication).Assembly;
}
