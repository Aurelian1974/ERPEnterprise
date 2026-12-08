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
}

public static class FixedAssetsApplication
{
    public static System.Reflection.Assembly Assembly => typeof(FixedAssetsApplication).Assembly;
}
