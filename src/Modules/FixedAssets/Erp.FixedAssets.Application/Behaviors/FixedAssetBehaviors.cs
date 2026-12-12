using Erp.Core.Contracts;
using D = Erp.FixedAssets.Contracts.FixedAssetDocumentTypes;
using G = Erp.FixedAssets.Contracts.FixedAssetConsumptionGroups;

namespace Erp.FixedAssets.Application.Behaviors;

/// <summary>
/// Un comportament al Mijloacelor fixe (02.15 M1 3.2), declarat in cod si inregistrat in DI ca ITransactionBehavior (Nucleu 3.6, regula 2).
/// Toleranta e mereu 0: bunurile se iau pe bucata sau pe valoare exacta.
/// </summary>
public sealed record FixedAssetBehavior(string Behavior, string DocumentType, TransactionMode Mode, string? ConsumptionGroup,
    IReadOnlyList<SourceSpec> Sources, IReadOnlyList<string> AllowedDefaults) : ITransactionBehavior
{
    public string Module => D.Module;

    public bool ForbidsTolerance => true;

    public bool LimitsConsumption => true;
}

/// <summary>O tranzactie livrata (M1 3.2): codul, denumirea, comportamentul si daca are linii manuale sau centru de cost.</summary>
public sealed record ShippedTransaction(string Code, string Name, string Behavior, bool AllowManualLines = false, bool AllowCostCenter = false);

/// <summary>
/// Cele 43 de comportamente si 44 de tranzactii livrate ale Mijloacelor fixe (M1 3.2; INV-ANUAL si INV-PARTIAL impart Count.Standard).
/// Starile surselor: 3 Validat in Achizitii, Vanzari (si 4 Incasata) si in modul; 2 Validat la bonul de consum al Stocurilor; investitia in curs 1 Activa si
/// 2 Decontata partial.
/// </summary>
public static class FixedAssetBehaviors
{
    public const string SupplierInvoice = "Purchasing.SupplierInvoice";
    public const string GoodsReceipt = "Purchasing.GoodsReceipt";
    public const string SalesInvoice = "Sales.Invoice";
    public const string StockIssue = "Inventory.Consumption";

    private static readonly string[] None = [];
    private static readonly string[] Reason = ["reason"];
    private static readonly string[] Placement = ["location", "responsible", "costCenter"];

    // Bonul de miscare: locul implicit si confirmarea primitorului (M4 3.1, decizia 3; pasul M4.1).
    private static readonly string[] TransferDefaults = ["location", "responsible", "costCenter", "requireReceiverConfirmation"];

    private static SourceSpec Line(string type, byte[] statuses, bool primary = true, params string[] filters) =>
        new(type, primary, LinkLevel.Line, LinkMeasure.Quantity, statuses, filters);

    private static SourceSpec Header(string type, byte[] statuses, bool primary = true) =>
        new(type, primary, LinkLevel.Header, LinkMeasure.Amount, statuses, []);

    private static FixedAssetBehavior Manual(string behavior, string document, string[] defaults) =>
        new(behavior, document, TransactionMode.Manual, null, [], defaults);

    private static FixedAssetBehavior From(string behavior, string document, string group, SourceSpec source, string[] defaults) =>
        new(behavior, document, TransactionMode.FromSource, group, [source], defaults);

    /// <summary>Comportamentele, in ordinea din M1 3.2.</summary>
    public static IReadOnlyList<FixedAssetBehavior> All { get; } =
    [
        // Intrari (M2): MFI-FF si MFI-NIR consuma aceeasi linie de achizitie in ASSET_IN (nota la 3.2).
        From("Intake.FromSupplierInvoice", D.AssetIntake, G.AssetIn, Line(SupplierInvoice, [3], filters: "ASSET_LINES_ONLY"), Placement),
        From("Intake.FromReceipt", D.AssetIntake, G.AssetIn, Line(GoodsReceipt, [3], filters: "ASSET_LINES_ONLY"), Placement),
        // Investitia in curs se deconteaza cat e activa (1) sau decontata partial (2) (precizare M2.5).
        From("Intake.FromConstruction", D.AssetIntake, G.SettleCip, Header(D.ConstructionInProgress, [1, 2]), Placement),
        Manual("Intake.OwnProduction", D.AssetIntake, Placement),
        Manual("Intake.Contribution", D.AssetIntake, Placement),
        Manual("Intake.Donation", D.AssetIntake, Placement),
        Manual("Intake.FinanceLease", D.AssetIntake, Placement),
        From("Intake.CountSurplus", D.AssetIntake, G.CountDiff, Line(D.AssetCount, [3]), Placement),
        From("Intake.IntraGroup", D.AssetIntake, G.GroupTransfer, Line(D.AssetDisposal, [3]), Placement),
        Manual("Intake.OpeningBalance", D.AssetIntake, Placement),
        // Ajustarea de pret NIR -> factura (M2.4b): document de sistem, creat de consumatorul DiferentaPretFactura, fara linii manuale.
        Manual("Intake.PriceAdjustment", D.AssetIntake, None),
        // Investitia in curs (M2).
        Manual("Construction.Manual", D.ConstructionInProgress, None),
        // Costul adaugat e destinatia legaturii CIP_IN (precizare M2.5): investitia, activa luni de zile, nu-si poate schimba legaturile dupa prima activare.
        From("Construction.AddInvoice", D.ConstructionCost, G.CipIn, Line(SupplierInvoice, [3], filters: "CONSTRUCTION_LINES_ONLY"), None),
        From("Construction.AddStockIssue", D.ConstructionCost, G.CipIn, Line(StockIssue, [2]), None),
        // PIF (M2) si amortizarea (M3).
        // Intrarea validata are starea 2 (M2.3).
        // PIF-ul ia si tinta compunerii fiselor nepuse in functiune (raspunsul 10, plan 5.1), sursa secundara.
        new("Commissioning.FromIntake", D.AssetCommissioning, TransactionMode.FromSource, G.Commission,
            [Line(D.AssetIntake, [2]), Line(D.AssetRestructure, [3], primary: false)], None),
        Manual("Depreciation.Monthly", D.DepreciationRun, None),
        // Operatii (M4).
        Manual("Transfer.Manual", D.AssetTransfer, TransferDefaults),
        From("ValueChange.ImprovementFromInvoice", D.AssetValueChange, G.AssetIn, Line(SupplierInvoice, [3], filters: "ASSET_LINES_ONLY"), Reason),
        // Modernizarea manuala poate deconta o investitie in curs (sursa optionala), deci are grupul SETTLE_CIP si linii manuale.
        new("ValueChange.Improvement", D.AssetValueChange, TransactionMode.FromSource, G.SettleCip, [Header(D.ConstructionInProgress, [1, 2], primary: false)],
            Reason),
        Manual("ValueChange.Impairment", D.AssetValueChange, Reason),
        From("ValueChange.ImpairmentReversal", D.AssetValueChange, G.Impairment, Line(D.AssetValueChange, [3]), Reason),
        Manual("ValueChange.Revaluation", D.AssetValueChange, Reason),
        Manual("ValueChange.MassRevaluation", D.AssetValueChange, Reason),
        Manual("ValueChange.UsefulLife", D.AssetValueChange, Reason),
        Manual("ValueChange.Reclassification", D.AssetValueChange, Reason),
        Manual("Conservation.Start", D.AssetConservation, Reason),
        From("Conservation.End", D.AssetConservation, G.Conservation, Line(D.AssetConservation, [3]), None),
        Manual("Restructure.Merge", D.AssetRestructure, None),
        Manual("Restructure.Split", D.AssetRestructure, None),
        // Iesiri (M5): vanzarea porneste din factura FV-MF a Vanzarilor, in aceeasi tranzactie (IAssetDisposalPort).
        From("Disposal.Sale", D.AssetDisposal, G.Dispose, Line(SalesInvoice, [3, 4], filters: "ASSET_LINES_ONLY"), Reason),
        Manual("Disposal.Scrap", D.AssetDisposal, Reason),
        From("Disposal.CountShortage", D.AssetDisposal, G.CountDiff, Line(D.AssetCount, [3]), Reason),
        Manual("Disposal.Donation", D.AssetDisposal, Reason),
        Manual("Disposal.Contribution", D.AssetDisposal, Reason),
        // Transferul in grup (M5.4): ca vanzarea, din linia cu fisa a facturii FV-MF catre o firma a grupului.
        From("Disposal.IntraGroup", D.AssetDisposal, G.Dispose, Line(SalesInvoice, [3, 4], filters: "ASSET_LINES_ONLY"), Reason),
        Manual("Disposal.ToInventoryObject", D.AssetDisposal, Reason),
        // Obiecte de inventar in folosinta (M6).
        From("InUse.FromStockIssue", D.InUseIssue, G.InUse, Line(StockIssue, [2], filters: "INVENTORY_OBJECT_LINES_ONLY"), Placement),
        Manual("InUse.OpeningBalance", D.InUseIssue, Placement),
        From("InUse.FromAsset", D.InUseIssue, G.InUse, Line(D.AssetDisposal, [3]), Placement),
        Manual("InUse.Transfer", D.InUseTransfer, Placement),
        Manual("InUse.Return", D.InUseReturn, None),
        Manual("InUse.WriteOff", D.InUseWriteOff, Reason),
        From("InUse.Shortage", D.InUseWriteOff, G.CountDiff, Line(D.AssetCount, [3]), Reason),
        // Inventarierea (M7).
        Manual("Count.Standard", D.AssetCount, None),
        Manual("Count.Handover", D.AssetCount, None),
    ];

    /// <summary>Tranzactiile livrate, cu denumirile din M1 3.2; seed-ul (Seed/06_TransactionTypes.sql) trebuie sa le contina pe toate.</summary>
    public static IReadOnlyList<ShippedTransaction> Shipped { get; } =
    [
        new("MFI-FF", "Intrare din factura de furnizor", "Intake.FromSupplierInvoice"),
        new("MFI-NIR", "Intrare din NIR (bunuri recepționate înaintea facturii)", "Intake.FromReceipt"),
        new("MFI-INC", "Decontarea investiției în curs", "Intake.FromConstruction"),
        new("MFI-PRD", "Intrare din producție proprie", "Intake.OwnProduction", AllowManualLines: true, AllowCostCenter: true),
        new("MFI-APT", "Intrare prin aport la capital", "Intake.Contribution", AllowManualLines: true, AllowCostCenter: true),
        new("MFI-DON", "Intrare cu titlu gratuit (donație, sponsorizare primită)", "Intake.Donation", AllowManualLines: true, AllowCostCenter: true),
        new("MFI-LSG", "Intrare în leasing financiar", "Intake.FinanceLease", AllowManualLines: true, AllowCostCenter: true),
        new("MFI-PLS", "Plus la inventar", "Intake.CountSurplus"),
        new("MFI-GRP", "Intrare prin transfer din altă firmă a grupului", "Intake.IntraGroup"),
        new("MFI-INI", "Preluare inițială (implementare), cu amortizarea deja calculată", "Intake.OpeningBalance", AllowManualLines: true, AllowCostCenter: true),
        new("MFI-ADJ", "Ajustarea valorii de intrare (diferență de preț NIR → factură)", "Intake.PriceAdjustment"),
        new("INC-MAN", "Investiție în curs", "Construction.Manual", AllowManualLines: true, AllowCostCenter: true),
        new("INC-FF", "Adăugare factură la investiția în curs", "Construction.AddInvoice"),
        new("INC-BC", "Adăugare consum din stoc la investiția în curs", "Construction.AddStockIssue"),
        new("PIF-MFI", "Punere în funcțiune din intrare", "Commissioning.FromIntake"),
        new("AML-LUN", "Amortizarea lunii", "Depreciation.Monthly"),
        new("BMF-MAN", "Bon de mișcare", "Transfer.Manual", AllowManualLines: true, AllowCostCenter: true),
        new("MVM-MOD", "Modernizare din factură", "ValueChange.ImprovementFromInvoice"),
        new("MVM-MODM", "Modernizare manuală (din producție proprie sau din investiție)", "ValueChange.Improvement", AllowManualLines: true),
        new("MVM-DEP", "Depreciere (ajustare pentru depreciere)", "ValueChange.Impairment", AllowManualLines: true),
        new("MVM-DEPR", "Reluarea deprecierii", "ValueChange.ImpairmentReversal"),
        new("MVM-REV", "Reevaluare ocazională", "ValueChange.Revaluation", AllowManualLines: true),
        new("MVM-REVM", "Reevaluare în masă (pe filtre)", "ValueChange.MassRevaluation", AllowManualLines: true),
        new("MVM-DNU", "Schimbarea duratei de amortizare", "ValueChange.UsefulLife", AllowManualLines: true),
        new("MVM-RCL", "Reclasificare în altă grupă", "ValueChange.Reclassification", AllowManualLines: true),
        new("CNS-PUN", "Punere în conservare", "Conservation.Start", AllowManualLines: true),
        new("CNS-REP", "Repunere în funcțiune", "Conservation.End"),
        new("CDM-CMP", "Compunere", "Restructure.Merge", AllowManualLines: true),
        new("CDM-DSC", "Descompunere", "Restructure.Split", AllowManualLines: true),
        new("IMF-VZ", "Ieșire prin vânzare", "Disposal.Sale"),
        new("IMF-CAS", "Casare (scoatere din funcțiune)", "Disposal.Scrap", AllowManualLines: true),
        new("IMF-LIP", "Lipsă la inventar", "Disposal.CountShortage"),
        new("IMF-DON", "Ieșire prin donație sau sponsorizare", "Disposal.Donation", AllowManualLines: true),
        new("IMF-APT", "Ieșire prin aport la capitalul altei societăți", "Disposal.Contribution", AllowManualLines: true),
        new("IMF-GRP", "Transfer în altă firmă a grupului", "Disposal.IntraGroup"),
        new("IMF-OB", "Trecere în obiecte de inventar", "Disposal.ToInventoryObject", AllowManualLines: true),
        new("OBF-BC", "Dare în folosință din bonul de consum", "InUse.FromStockIssue"),
        new("OBF-INI", "Preluare inițială în folosință", "InUse.OpeningBalance", AllowManualLines: true),
        new("OBF-MF", "Dare în folosință din mijloc fix", "InUse.FromAsset"),
        new("OBT-MAN", "Transfer între persoane sau locații", "InUse.Transfer", AllowManualLines: true),
        new("OBR-MAN", "Restituire în magazie", "InUse.Return", AllowManualLines: true),
        new("OBC-MAN", "Casare de obiecte de inventar", "InUse.WriteOff", AllowManualLines: true),
        new("OBC-LIP", "Lipsă de obiecte de inventar (imputată sau neimputabilă)", "InUse.Shortage"),
        new("INV-ANUAL", "Inventarierea anuală", "Count.Standard", AllowManualLines: true),
        new("INV-PARTIAL", "Inventariere parțială în cursul anului", "Count.Standard", AllowManualLines: true),
        new("INV-PREDARE", "Inventariere la schimbarea responsabilului de loc", "Count.Handover", AllowManualLines: true),
    ];
}
