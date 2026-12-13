namespace Erp.FixedAssets.Domain;

/// <summary>Metodele de amortizare (02.15 M1 3.6), aceleasi valori ca fa.DepreciationProfile.Method.</summary>
public enum DepreciationMethod : byte
{
    Linear = 1,
    Degressive = 2,
    Accelerated = 3,
    UnitsOfProduction = 4,
    None = 5,
}

/// <summary>Categoria fiscala a clasei din catalog (02.15 M1 3.4), care decide metodele permise pe regimul TAX.</summary>
public enum FiscalCategory : byte
{
    Buildings = 1,
    TechnologicalEquipment = 2,
    OtherDepreciable = 3,
    NonDepreciable = 4,
}

/// <summary>Natura grupei de mijloace fixe (02.15 M1 3.5).</summary>
/// <summary>Felul necorporalei pe grupa (Codul fiscal art. 28 alin. (9)): regula fiscala a metodelor si, la programe, durata de 3 ani.</summary>
public enum IntangibleKind : byte
{
    Other = 0,
    Patent = 1,
    Software = 2,
}

public enum AssetNature : byte
{
    Tangible = 1,
    Intangible = 2,
    Land = 3,
    Construction = 4,
    InventoryObject = 5,
}
