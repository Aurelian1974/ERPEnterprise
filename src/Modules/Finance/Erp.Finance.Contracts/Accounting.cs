using Erp.Core.Contracts;

namespace Erp.Finance.Contracts.Accounting;

/// <summary>Sursa unei note contabile (C2 3.5): eveniment, manuala, reclasificare, inchidere, deschidere, storno.</summary>
public enum EntrySourceKind : byte
{
    Event = 1,
    Manual = 2,
    Reclassification = 3,
    Closing = 4,
    Opening = 5,
    Reversal = 6,
}

/// <summary>Validarea oricarei note: automata, manuala, storno (C2 5.1). Consumatori: Raportare, C4 (SAF-T incremental), C1.</summary>
public sealed record NotaContabilaValidata(long EntryId, string JournalCode, int Number, DateOnly AccountingDate, EntrySourceKind SourceKind,
    string? SourceDocumentType, long? SourceDocumentId, decimal TotalRon) : IntegrationEvent;

/// <summary>
/// O componenta de suma a unui document (C2 3.1): ce suma e (Net, Vat, Total, Amount, FxDifference...), valorile in moneda documentului si in
/// lei si atributele din care se gaseste contul. PartnerId pe componenta (extensie a contractului v1): documentele cu mai multi parteneri
/// (compensarile) il dau pe fiecare suma; altfel se ia din antet.
/// </summary>
public sealed record AccountingComponent(string Component, decimal Amount, decimal AmountRon)
{
    public int? PartnerId { get; init; }

    /// <summary>
    /// Angajatul sumei (extensie a contractului v1, ca PartnerId): documentele cu mai multi angajati (imputarile, analiticul 8035 pe persoana, 02.15 M5.6,
    /// M6.1) il dau pe fiecare suma; altfel se ia din antet (AccountingPayload.EmployeeId).
    /// </summary>
    public int? EmployeeId { get; init; }
    public int? ItemId { get; init; }

    /// <summary>Varianta articolului (documentele lucreaza pe variante); contarea afla din ea grupa articolului, pentru conturile pe grupe (C2 3.3).</summary>
    public int? ItemVariantId { get; init; }
    public int? ItemGroupId { get; init; }
    public string? ItemType { get; init; }
    public string? VatRateCode { get; init; }

    /// <summary>
    /// Procentul cotei de pe linia documentului (aditiv, R207): acelasi cod poate avea alt procent pe alta perioada, iar nota de credit pastreaza cota facturii,
    /// nu pe cea de la data ei. Lipsa: procentul codului la data contabila.
    /// </summary>
    public decimal? VatRatePercent { get; init; }
    public string? VatCategory { get; init; }
    public int? TreasuryAccountId { get; init; }
    public string? OperationTypeCode { get; init; }
    public string? ExpenseTypeCode { get; init; }
    public int? WarehouseId { get; init; }
    public int? CostCenterId { get; init; }
    public int? ProjectId { get; init; }
    public int? SiteId { get; init; }
    public string? GlAccountOverride { get; init; }

    /// <summary>Grupa de mijloace fixe a bunului (02.15 M1 3.9): conturile cheilor de imobilizare se iau din ea, inaintea rolului.</summary>
    public int? AssetGroupId { get; init; }

    /// <summary>Fisa mijlocului fix si numarul de inventar, pentru urmarirea liniei (02.15 M1 3.9); nu schimba contul.</summary>
    public long? AssetId { get; init; }
    public string? InventoryNumber { get; init; }
    public string? SourceLineRef { get; init; }

    /// <summary>
    /// Analiticul de loc si gestiune al fisei (02.15 M4 3.1, pasul M4.1b), de exemplu „CJ.G01”: la cheile din AssetAccountKeys.PlacementAnalytic,
    /// contul gasit pe grupa sau rol primeste sufixul „.CJ.G01”. Gol = contul grupei; contul de pe linie (override) nu se schimba.
    /// </summary>
    public string? AccountAnalytic { get; init; }
}

/// <summary>
/// Contractul de contare v1 (C2 3.1): ce trimite un modul pentru a fi contat. Modulele nu stiu de conturi; trimit componente cu atribute.
/// Flags: caracteristicile documentului care aleg varianta modelului (VatOnCollection, ReverseCharge, IntraCommunity, Export, Customer,
/// Supplier, Gain, Loss...).
/// </summary>
public sealed record AccountingPayload(string DocumentType, string? DocumentNumber, DateOnly DocumentDate, DateOnly AccountingDate, string CurrencyCode,
    decimal ExchangeRate, IReadOnlyList<string> Flags, IReadOnlyList<AccountingComponent> Components)
{
    public string SourceModule { get; init; } = "Finance";
    public long DocumentId { get; init; }
    public int? PartnerId { get; init; }
    public int? EmployeeId { get; init; }
    public bool IsReversal { get; init; }

    /// <summary>
    /// Nota e o reclasificare (SourceKind 3, C1 3.4): poate atinge un cont care are analitice in vigoare, ca sa mute soldul de pe el pe analitice
    /// (repartizarea soldurilor mijloacelor fixe pe analiticele de loc si gestiune, 02.15 M4.1c). Stornarea la sursa o gaseste ca pe o nota automata.
    /// </summary>
    public bool IsReclassification { get; init; }
    public long? ReversedDocumentId { get; init; }

    /// <summary>
    /// Factura pe care o scade nota de credit (aditiv, R207), pusa de adaptor din eveniment: registrul de TVA afla din ea daca TVA-ul la incasare e pe cote sau
    /// proportional si cand nota se conteaza inaintea partidei ei. Nu inseamna stornare la sursa (ReversedDocumentId).
    /// </summary>
    public long? CreditedInvoiceId { get; init; }

    /// <summary>
    /// Partile notei de credit pe mai multe facturi cu TVA la incasare (aditiv, R160), puse de adaptor din eveniment: registrul de TVA afla din ele cat din baza fara
    /// TVA a notei scade fiecare factura. Null la celelalte documente.
    /// </summary>
    public IReadOnlyList<Settlement.CreditNotePart>? CreditedInvoices { get; init; }

    /// <summary>
    /// Momentul evenimentului (UTC). Incasarile si platile (casa, banca, ordine de plata) il au toate; stornarea, numai cand documentul ramane acelasi si se
    /// poate valida din nou (linia de extras desfacuta): nota se face mai tarziu decat evenimentul, deci numai el spune care nota e cea desfacuta.
    /// Lipseste la celelalte documente si la notele dinaintea lui R266.
    /// </summary>
    public DateTime? OccurredAtUtc { get; init; }

    /// <summary>
    /// Documentul din a carui nota scade aceasta numai o parte (returul nefacturat sau stornarea partiala a unui aviz). Daca nota lui e deja stornata intreaga,
    /// partea a iesit odata cu ea, deci evenimentul asteapta in „De contat” hotararea contabilului.
    /// </summary>
    public string? PartOfDocumentType { get; init; }

    public long? PartOfDocumentId { get; init; }

    /// <summary>Statusul e-Factura al facturii pentru registrul de TVA (C4 3.1, C4.1b): 1 in e-Factura, 2 lipsa din e-Factura, null nu se aplica.</summary>
    public byte? EInvoiceStatus { get; init; }

    /// <summary>
    /// Cota de deducere a TVA a achizitiei (C4.1b). Nu se mai citeste (R209): la factura de furnizor TVA-ul dedus vine din InvoiceVatLines, iar la decont, din
    /// VatLines. Ramane in contract (NET-24).
    /// </summary>
    public decimal? VatDeductionPercent { get; init; }

    /// <summary>
    /// Randurile registrului de TVA cu furnizorul si documentul pe linie (deconturile de cheltuieli, C4.1b): baza, TVA-ul integral si cota de
    /// deducere; inlocuiesc gruparea pe cota din componente.
    /// </summary>
    public IReadOnlyList<VatDocumentLine>? VatLines { get; init; }

    /// <summary>
    /// TVA-ul facturii de furnizor pe tip de operatiune si cota (C4 3.1, R209), pus de Finante din FacturaFurnizorValidata.VatLines; pastrat aici ca sa ramana si
    /// in coada „De contat”. Singura sursa a randurilor ei din registrul de TVA. La fel la declaratia vamala (DVIValidat, DVIStornat; R211), unde il pun Achizitiile,
    /// si la TVA-ul devenit exigibil (TvaLaIncasareExigibil.Components, R207), unde sunt numai partile exigibile.
    /// </summary>
    public IReadOnlyList<SupplierInvoiceVatLine>? InvoiceVatLines { get; init; }

    /// <summary>
    /// Articolele facturii (C4 3.5, D406; C4.5b), trimise de modulul emitent pentru liniile facturilor si nomenclatorul de produse din SAF-T; nu
    /// intra in contare. Lipsind, D406 arata factura pe randurile registrului de TVA.
    /// </summary>
    public IReadOnlyList<AccountingItemLine>? Items { get; init; }
}

/// <summary>
/// Un articol al facturii (C4.5b): codul (varianta), denumirea, cantitatea si unitatea, pretul unitar din document, valoarea fara TVA si TVA-ul in
/// lei, cota.
/// </summary>
public sealed record AccountingItemLine(int LineNumber, string? ItemCode, string Description, decimal Quantity, string UomCode, decimal UnitPrice,
    decimal AmountRon, string? VatRateCode, decimal VatPercent, decimal VatAmountRon);

/// <summary>Un rand de registru de TVA cu furnizorul si documentul lui (bonul sau factura din decont, C4.1b).</summary>
public sealed record VatDocumentLine(string? PartnerFiscalCode, string? DocumentNumber, DateOnly? DocumentDate, decimal BaseRon, decimal VatRon,
    decimal DeductionPercent);

/// <summary>
/// TVA-ul unei facturi de furnizor pe un tip de operatiune si o cota (C4 3.1, 3.2; R209), adunat din liniile ei, in lei, cu semnul facturii (negativ pe nota de
/// credit): BaseRon e valoarea fara TVA, VatRon tot TVA-ul (la taxarea inversa, cel autolichidat), DeductibleVatRon partea dedusa, adica exact cat trece nota
/// contabila pe 4426 sau pe 4428 (fara partea nedeductibila, care e cost). La declaratia vamala (R211): baza si TVA-ul de import din declaratie, cu semn opus la
/// stornare. La TVA-ul devenit exigibil (TvaLaIncasareExigibil.Components, R207), si al facturii de vanzare: partea exigibila, iar DeductibleVatRon = cat iese
/// de pe 4428.
/// </summary>
public sealed record SupplierInvoiceVatLine(string OperationTypeCode, string VatRateCode, decimal VatRatePercent, decimal BaseRon, decimal VatRon, decimal DeductibleVatRon);

/// <summary>Un eveniment care poarta blocul de contare (modulele Vanzari, Achizitii, Stocuri, HR, Mijloace fixe).</summary>
public interface IAccountable
{
    AccountingPayload? Accounting { get; }
}

/// <summary>Un eveniment a intrat in coada „De contat” (C2 5.1), la primul esec. Consumator: notificarea rolului Contabil sef.</summary>
public sealed record ContareEsuata(Guid SourceEventId, string EventType, byte Reason, string? SourceDocumentType, long? SourceDocumentId,
    string? SourceDocumentNumber, DateOnly AccountingDate) : IntegrationEvent;

/// <summary>Recontarea unei note automate (C2 4.6, 5.1): versiunea veche din istoric si totalurile. Consumator: Raportare.</summary>
public sealed record NotaContabilaRecontata(long EntryId, int OldVersion, decimal OldTotalRon, decimal NewTotalRon) : IntegrationEvent;

/// <summary>
/// Contarea unui eveniment al altui modul (C2 4.1), pentru consumatorii modulelor de deasupra Finantelor (Stocuri, Vanzari...): evenimentul isi
/// trimite blocul de contare, iar C2 il conteaza cu modelul tipului de eveniment, idempotent pe EventId, sau il pune in coada „De contat”.
/// </summary>
public interface IEventAccountingPort
{
    Task PostAsync(Guid eventId, string eventType, int companyId, AccountingPayload payload, CancellationToken ct);
}

/// <summary>
/// Conturile grupelor de mijloace fixe ale firmei pe cheile de contare (02.15 M1 3.9), puse la dispozitie de modulul Mijloace fixe; Finantele le
/// folosesc in lantul cheii (override → grupa → rol → implicit). Fara modulul instalat nu exista nicio implementare.
/// </summary>
public interface IAssetGroupAccountSource
{
    /// <summary>Contul fiecarei chei pe grupa: (AssetGroupId, cheie) → cod de cont; cheile fara cont pe grupa lipsesc.</summary>
    Task<IReadOnlyDictionary<(int AssetGroupId, string Key), string>> GetAccountsAsync(int companyId, IReadOnlyCollection<int> assetGroupIds,
        CancellationToken ct);
}

/// <summary>Cheile de cont ale mijloacelor fixe (02.15 M1 3.9), adaugate in C2.</summary>
public static class AssetAccountKeys
{
    public const string FixedAsset = "FixedAsset";
    public const string AccumulatedDepreciation = "AccumulatedDepreciation";
    public const string DepreciationExpense = "DepreciationExpense";
    public const string ImpairmentAllowance = "ImpairmentAllowance";
    public const string ImpairmentExpense = "ImpairmentExpense";
    public const string ImpairmentReversalIncome = "ImpairmentReversalIncome";
    public const string RevaluationReserve = "RevaluationReserve";
    public const string RealizedRevaluationSurplus = "RealizedRevaluationSurplus";
    public const string RevaluationLoss = "RevaluationLoss";
    public const string RevaluationGain = "RevaluationGain";
    public const string AssetDisposalExpense = "AssetDisposalExpense";
    public const string AssetSaleIncome = "AssetSaleIncome";
    public const string ConstructionInProgress = "ConstructionInProgress";
    public const string OwnProductionAssetIncome = "OwnProductionAssetIncome";
    public const string AssetSupplierPayable = "AssetSupplierPayable";
    public const string AssetPendingIntake = "AssetPendingIntake";
    public const string LeaseLiability = "LeaseLiability";
    public const string InventoryObjectInUse = "InventoryObjectInUse";
    public const string ThirdPartyAssetsRented = "ThirdPartyAssetsRented";
    public const string ThirdPartyAssetsCustody = "ThirdPartyAssetsCustody";
    public const string ContributionInKind = "ContributionInKind";
    public const string DonationReceived = "DonationReceived";

    /// <summary>Plusul la inventar de natura imobilizarilor (4754) si venitul din reluarea donatiilor si plusurilor (7584), M7.8.</summary>
    public const string InventorySurplusReceived = "InventorySurplusReceived";
    public const string InvestmentSubsidyIncome = "InvestmentSubsidyIncome";

    /// <summary>Venitul din materialele recuperate la casare (7588), contrapartida intrarii NIR-REC (M5.2).</summary>
    public const string RecoveredMaterialIncome = "RecoveredMaterialIncome";

    /// <summary>Donatia unui mijloc fix (6582), valoarea neta (M5.5).</summary>
    public const string DonationExpense = "DonationExpense";

    /// <summary>Titlurile primite pentru aport (265 implicit; contul ales pe document ca override, 261-265), M5.5.</summary>
    public const string ContributedInvestment = "ContributedInvestment";

    /// <summary>Diferenta favorabila la aport (768) si cea nefavorabila (668), M5.5.</summary>
    public const string AssetContributionGain = "AssetContributionGain";
    public const string AssetContributionLoss = "AssetContributionLoss";

    /// <summary>Lipsa imputata (M5.6): creanta asupra angajatului (4282) sau a tertului (461) si venitul din imputare (7581), fara TVA.</summary>
    public const string ChargeReceivableEmployee = "ChargeReceivableEmployee";
    public const string ChargeReceivableThirdParty = "ChargeReceivableThirdParty";
    public const string ChargeIncome = "ChargeIncome";

    /// <summary>Trecerea in obiecte de inventar (M5 3.7, raspunsul 2): „303 = 21x”, apoi „603 = 303” sau, la eroarea din exercitii anterioare, „1174 = 303”.</summary>
    public const string InventoryObjectStock = "InventoryObjectStock";
    public const string InventoryObjectExpense = "InventoryObjectExpense";
    public const string PriorYearsErrorCorrection = "PriorYearsErrorCorrection";

    /// <summary>Subventiile pentru investitii trecute pe fisa (M7.8, raspunsul 14), reluate pe 7584: 4751, 4752, 4758.</summary>
    public const string GovernmentSubsidy = "GovernmentSubsidy";
    public const string SubsidyLoan = "SubsidyLoan";
    public const string OtherSubsidy = "OtherSubsidy";

    /// <summary>Cheile care primesc analiticul de loc si gestiune al fisei (21x, 28xx, 29x; M4.1b).</summary>
    public static IReadOnlyList<string> PlacementAnalytic { get; } = [FixedAsset, AccumulatedDepreciation, ImpairmentAllowance];

    /// <summary>Cheile care se pot lua din grupa (contul ei), apoi din rol.</summary>
    public static IReadOnlyList<string> FromGroup { get; } =
        [FixedAsset, AccumulatedDepreciation, DepreciationExpense, ImpairmentAllowance, RevaluationReserve, ConstructionInProgress];

    /// <summary>Rolul de cont al fiecarei chei (C1 3.2); FixedAsset, AccumulatedDepreciation si ImpairmentAllowance vin doar din grupa.</summary>
    public static IReadOnlyDictionary<string, string> Roles { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [DepreciationExpense] = "DepreciationExpense",
        [ImpairmentExpense] = "ImpairmentExpense",
        [ImpairmentReversalIncome] = "ImpairmentReversal",
        [RevaluationReserve] = "RevaluationReserve",
        [RealizedRevaluationSurplus] = "RealizedRevaluationSurplus",
        [RevaluationLoss] = "RevaluationLoss",
        [RevaluationGain] = "RevaluationGain",
        [AssetDisposalExpense] = "AssetDisposalExpense",
        [AssetSaleIncome] = "AssetSaleIncome",
        [ConstructionInProgress] = "ConstructionInProgress",
        [OwnProductionAssetIncome] = "OwnProductionAssetIncome",
        [AssetSupplierPayable] = "AssetSupplierPayable",
        [AssetPendingIntake] = "AssetPendingIntake",
        [LeaseLiability] = "LeaseLiability",
        [InventoryObjectInUse] = "InventoryObjectInUse",
        [ThirdPartyAssetsRented] = "ThirdPartyAssetsRented",
        [ThirdPartyAssetsCustody] = "ThirdPartyAssetsCustody",
        [ContributionInKind] = "ContributionInKind",
        [DonationReceived] = "DonationReceived",
        [InventorySurplusReceived] = "InventorySurplusReceived",
        [InvestmentSubsidyIncome] = "InvestmentSubsidyIncome",
        [RecoveredMaterialIncome] = "RecoveredMaterialIncome",
        [DonationExpense] = "DonationExpense",
        [ContributedInvestment] = "ContributedInvestment",
        [AssetContributionGain] = "AssetContributionGain",
        [AssetContributionLoss] = "AssetContributionLoss",
        [ChargeReceivableEmployee] = "ChargeReceivableEmployee",
        [ChargeReceivableThirdParty] = "ChargeReceivableThirdParty",
        [ChargeIncome] = "ChargeIncome",
        [InventoryObjectStock] = "InventoryObjectStock",
        [InventoryObjectExpense] = "InventoryObjectExpense",
        [PriorYearsErrorCorrection] = "PriorYearsErrorCorrection",
        [GovernmentSubsidy] = "GovernmentSubsidy",
        [SubsidyLoan] = "SubsidyLoan",
        [OtherSubsidy] = "OtherSubsidy",
    };
}