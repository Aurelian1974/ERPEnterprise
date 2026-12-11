namespace Erp.FixedAssets.Contracts;

/// <summary>
/// Tipurile de documente ale Mijloacelor fixe (02.15 M1 3.1): acelasi cod in core.NumberSeries, core.TransactionType, core.DocumentLink si
/// AccountingPayload. Prefixul modulului urmeaza convenția celorlalte module (planul, decizia de pornire 1).
/// </summary>
public static class FixedAssetDocumentTypes
{
    /// <summary>Schema modulului, folosita ca „Module” in core.TransactionType si core.DocumentLink.</summary>
    public const string Module = "fa";

    public const string AssetIntake = "FixedAssets.AssetIntake";
    public const string ConstructionInProgress = "FixedAssets.ConstructionInProgress";

    /// <summary>Costul investitiei in curs, ca sursa a notei manoperei proprii (precizare M2.5): stornarea costului isi gaseste nota dupa el; nu are serie.</summary>
    public const string ConstructionCost = "FixedAssets.ConstructionCost";

    public const string AssetCommissioning = "FixedAssets.AssetCommissioning";
    public const string DepreciationRun = "FixedAssets.DepreciationRun";
    public const string AssetTransfer = "FixedAssets.AssetTransfer";

    /// <summary>Repartizarea soldurilor pe analiticele de loc si gestiune (M4.1c), fara serie: referinta notei e REP-&lt;Id&gt;.</summary>
    public const string AnalyticAllocation = "FixedAssets.AnalyticAllocation";
    public const string AssetValueChange = "FixedAssets.AssetValueChange";
    public const string AssetConservation = "FixedAssets.AssetConservation";
    public const string AssetRestructure = "FixedAssets.AssetRestructure";
    public const string AssetDisposal = "FixedAssets.AssetDisposal";
    public const string InUseIssue = "FixedAssets.InUseIssue";
    public const string InUseTransfer = "FixedAssets.InUseTransfer";
    public const string InUseReturn = "FixedAssets.InUseReturn";
    public const string InUseWriteOff = "FixedAssets.InUseWriteOff";
    public const string AssetCount = "FixedAssets.AssetCount";
    public const string EmployeeHandover = "FixedAssets.EmployeeHandover";
    public const string ThirdPartyAsset = "FixedAssets.ThirdPartyAsset";
}

/// <summary>Grupurile de consum ale Mijloacelor fixe (02.15 M1 3.3).</summary>
public static class FixedAssetConsumptionGroups
{
    public const string AssetIn = "ASSET_IN";
    public const string CipIn = "CIP_IN";
    public const string SettleCip = "SETTLE_CIP";
    public const string Commission = "COMMISSION";
    public const string Impairment = "IMPAIRMENT";
    public const string Conservation = "CONSERVATION";
    public const string Dispose = "DISPOSE";
    public const string CountDiff = "COUNT_DIFF";
    public const string GroupTransfer = "GROUP_TRANSFER";
    public const string InUse = "IN_USE";
}

/// <summary>Regimurile de amortizare (02.15 M1 3.6): doar BOOK e contat.</summary>
public static class AssetBooks
{
    public const string Book = "BOOK";
    public const string Tax = "TAX";
    public const string Ifrs = "IFRS";
}
