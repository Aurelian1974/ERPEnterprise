namespace Erp.FixedAssets.Application;

/// <summary>Codul modulului in licenta (pachetul „Active”, 02.15 M1 decizia 13) si in [Module].</summary>
public static class FixedAssetsModule
{
    public const string Code = "FixedAssets";
}

/// <summary>Permisiunile Mijloacelor fixe (02.15 M1 8); aceleasi coduri ca in seed-ul fa (core.Permission, ModuleCode „FixedAssets”).</summary>
public static class FixedAssetsPermissions
{
    public const string ConfigurationView = "FixedAssets.Configuration.View";
    public const string ConfigurationManage = "FixedAssets.Configuration.Manage";
    public const string ClassificationManage = "FixedAssets.Classification.Manage";
    public const string NomenclatureManage = "FixedAssets.Nomenclature.Manage";
    public const string UsefulLifeOutOfRange = "FixedAssets.UsefulLife.OutOfRange";
    public const string BookIfrs = "FixedAssets.Book.Ifrs";

    // M2 Registrul si intrarile (M2 8).
    public const string AssetView = "FixedAssets.Asset.View";
    public const string AssetViewValues = "FixedAssets.Asset.ViewValues";
    public const string AssetEditDescriptive = "FixedAssets.Asset.EditDescriptive";
    public const string IntakeCreate = "FixedAssets.Intake.Create";
    public const string IntakeValidate = "FixedAssets.Intake.Validate";
    public const string IntakeReverse = "FixedAssets.Intake.Reverse";
    public const string CommissioningManage = "FixedAssets.Commissioning.Manage";
    public const string ConstructionManage = "FixedAssets.Construction.Manage";
    public const string OpeningImport = "FixedAssets.Opening.Import";
    public const string LabelPrint = "FixedAssets.Label.Print";

    // M3 Amortizarea (M3 8).
    public const string DepreciationView = "FixedAssets.Depreciation.View";
    public const string DepreciationGenerate = "FixedAssets.Depreciation.Generate";
    public const string DepreciationValidate = "FixedAssets.Depreciation.Validate";
    public const string DepreciationReverse = "FixedAssets.Depreciation.Reverse";
    public const string UsageReadingEnter = "FixedAssets.UsageReading.Enter";
    public const string ForecastView = "FixedAssets.Forecast.View";

    // M4 Operatiile (M4 8).
    public const string TransferCreate = "FixedAssets.Transfer.Create";
    public const string TransferValidate = "FixedAssets.Transfer.Validate";
    public const string TransferConfirmReceipt = "FixedAssets.Transfer.ConfirmReceipt";
    public const string ValueChangeCreate = "FixedAssets.ValueChange.Create";
    public const string ValueChangeValidate = "FixedAssets.ValueChange.Validate";
    public const string RevaluationImport = "FixedAssets.Revaluation.Import";
    public const string ConservationManage = "FixedAssets.Conservation.Manage";
    public const string RestructureCreate = "FixedAssets.Restructure.Create";
    public const string RestructureValidate = "FixedAssets.Restructure.Validate";
    public const string OperationReverse = "FixedAssets.Operation.Reverse";

    // M5 Iesirile (M5 8).
    public const string DisposalCreate = "FixedAssets.Disposal.Create";
    public const string DisposalApprove = "FixedAssets.Disposal.Approve";
    public const string DisposalValidate = "FixedAssets.Disposal.Validate";
    public const string DisposalReverse = "FixedAssets.Disposal.Reverse";

    // M6 Obiectele de inventar in folosinta (M6 8).
    public const string InUseView = "FixedAssets.InUse.View";
    public const string InUseIssue = "FixedAssets.InUse.Issue";
    public const string InUseTransfer = "FixedAssets.InUse.Transfer";
    public const string InUseReturn = "FixedAssets.InUse.Return";
    public const string InUseWriteOff = "FixedAssets.InUse.WriteOff";
    public const string InUseConfirmReceipt = "FixedAssets.InUse.ConfirmReceipt";
    public const string HandoverManage = "FixedAssets.Handover.Manage";
    public const string ThirdPartyManage = "FixedAssets.ThirdParty.Manage";

    // M7 Inventarierea si rapoartele (M7 8).
    public const string CountView = "FixedAssets.Count.View";
    public const string CountCreate = "FixedAssets.Count.Create";
    public const string CountStart = "FixedAssets.Count.Start";
    public const string CountScan = "FixedAssets.Count.Scan";
    public const string CountResolve = "FixedAssets.Count.Resolve";
    public const string CountValidate = "FixedAssets.Count.Validate";

    /// <summary>Validarea inventarului cu locatii neincheiate, cu motiv obligatoriu (plan 5.3, punctul 6).</summary>
    public const string CountForceUnfinished = "FixedAssets.Count.ForceUnfinished";
    public const string ReportsView = "FixedAssets.Reports.View";
    public const string ReportsStatutory = "FixedAssets.Reports.Statutory";
}

public static class FixedAssetsApplication
{
    public static System.Reflection.Assembly Assembly => typeof(FixedAssetsApplication).Assembly;
}
