namespace Erp.Core.Contracts;

/// <summary>Scopul pentru care se foloseste un partener sau un articol pe un document (02.01, 3.6 punctul 6).</summary>
public enum BlockPurpose : byte
{
    Sales = 1,
    Purchases = 2,
    Payments = 4,
}

public enum BlockLevel
{
    None,
    Warning,
    Blocked,
}

/// <summary>
/// Rezultatul verificarii: Blocked = documentul nu se poate valida (Code: CORE_PARTNER_BLOCKED, CORE_ITEM_BLOCKED,
/// CORE_PARTNER_INACTIVE, CORE_ITEM_INACTIVE, CORE_CREDIT_LIMIT_EXCEEDED); Warning = se afiseaza, utilizatorul confirma.
/// </summary>
public sealed record BlockCheckResult(BlockLevel Level, string? Code, string? Message)
{
    public static readonly BlockCheckResult Ok = new(BlockLevel.None, null, null);
}

/// <summary>Ce se unifica (02.01, 3.6 punctul 7): partenerii sau articolele.</summary>
public enum MergeEntity : byte
{
    Partner = 1,
    Item = 2,
}

/// <summary>Refuzul unificarii de catre un modul: codul stabil al modulului si mesajul pentru utilizator (ce trebuie facut intai).</summary>
public sealed record MergeRefusal(string Code, string Message);

/// <summary>
/// Dreptul de veto al modulelor la unificarea dublurilor (02.01, 5, decizia D6; N5.3): Nucleul le intreaba pe toate inainte de orice scriere,
/// in tranzactia comenzii, si refuza unificarea daca unul raspunde. De exemplu, Stocurile refuza articolul eliminat care are stoc sau rezervari.
/// Modulele le descopera prin IEnumerable (NET-05).
/// </summary>
public interface IMergeCheck
{
    /// <returns>null daca modulul nu are nimic impotriva.</returns>
    Task<MergeRefusal?> CheckAsync(MergeEntity entity, int keepId, int removeId, CancellationToken ct);
}

/// <summary>
/// Verificarea blocarilor si a limitei de credit, apelata de module la adaugarea partenerului sau articolului pe un document si
/// la validare (02.01, 6). Blocarea partenerului e comuna tuturor firmelor; limita de credit e a firmei.
/// </summary>
public interface IMasterDataBlockCheck
{
    /// <param name="additionalAmount">Valoarea documentului curent (lei), adunata la soldul clientului pentru limita de credit.</param>
    Task<BlockCheckResult> CheckPartnerAsync(int companyId, int partnerId, BlockPurpose purpose, decimal additionalAmount, CancellationToken ct);

    Task<BlockCheckResult> CheckItemAsync(int itemId, BlockPurpose purpose, CancellationToken ct);
}

/// <summary>
/// Expunerea clientului pe firma (sold neincasat plus comenzi nefacturate), in lei; o implementeaza modulul care tine soldurile
/// (Vanzarile, cu soldul din Finante). Fara ele Nucleul foloseste 0, deci limita se verifica doar fata de documentul curent.
/// </summary>
public interface IPartnerExposureProvider
{
    Task<decimal> GetExposureAsync(int companyId, int partnerId, CancellationToken ct);
}

/// <summary>Codul unui articol la un client (ReferenceType 1) sau furnizor (2), cu denumirea si UM de la el (02.01, 3.6 punctul 11).</summary>
public sealed record ItemReferenceDto(int ItemId, int PartnerId, byte ReferenceType, string Code, string? Description, int? UomId);

/// <summary>
/// Catalogul articolelor pentru documente: articolul dupa codul furnizorului (receptii, import de facturi e-Factura), codul clientului
/// de tiparit pe factura (BuyersItemIdentification) si denumirea in limba documentelor partenerului (3.6 punctul 12).
/// </summary>
public interface IItemCatalog
{
    Task<ItemReferenceDto?> FindByPartnerCodeAsync(int partnerId, byte referenceType, string code, CancellationToken ct);

    Task<ItemReferenceDto?> GetPartnerCodeAsync(int itemId, int partnerId, byte referenceType, CancellationToken ct);

    /// <summary>Traducerea in limba data (ISO 639-1), altfel denumirea in romana; language null sau „ro” = romana.</summary>
    Task<string> GetItemNameAsync(int itemId, string? language, CancellationToken ct);
}

/// <summary>Codul NC8 efectiv al unei variante (al ei, altfel al articolului), daca e in vigoare, si UM suplimentara ceruta de cod.</summary>
public sealed record EffectiveCnCode(string? CnCode, bool IsValid, string? SupplementaryUom);

/// <summary>Termenul de livrare cu marcajele ERP-ului: transportul principal si asigurarea sunt in pretul vanzatorului (02.04 A6 3.7).</summary>
/// <summary>Un cod NC8 asa cum era in vigoare la o data (istoricul nomenclaturii, PLAN-NUCLEU N1.5).</summary>
public sealed record CnCodeAtDate(string Code, string NameRo, string NameEn, string? SupplementaryUom, DateOnly ValidFrom, DateOnly? ValidTo);

public sealed record DeliveryTermInfo(string Code, bool MainCarriagePaidBySeller, bool InsurancePaidBySeller, bool IsActive);

/// <summary>
/// Nomenclatoarele INS de comert exterior pentru celelalte module (02.04 A6 3.6 si 3.7): codul NC8 efectiv al variantelor (copiat pe
/// liniile documentelor), validitatea unui cod la o data (DVI-ul, Intrastat) si marcajele termenului de livrare (valoarea in vama si
/// valoarea statistica).
/// </summary>
public interface ITradeNomenclatureQuery
{
    Task<IReadOnlyDictionary<int, EffectiveCnCode>> GetEffectiveCnCodesAsync(IReadOnlyCollection<int> variantIds, CancellationToken ct);

    Task<bool> IsValidCnCodeAsync(string code, DateOnly date, CancellationToken ct);

    /// <summary>Denumirea si UM suplimentara a codului la data data (Intrastat); null daca nu era in vigoare.</summary>
    Task<CnCodeAtDate?> GetCnCodeAtDateAsync(string code, DateOnly date, CancellationToken ct);

    Task<DeliveryTermInfo?> GetDeliveryTermAsync(string code, CancellationToken ct);
}

/// <summary>
/// Calendarul zilelor lucratoare al Nucleului (02.03 V5 3.7): sambetele, duminicile si sarbatorile legale (core.PublicHoliday) nu sunt zile
/// lucratoare. Folosit la termenul e-Factura si la celelalte termene in zile lucratoare.
/// </summary>
public interface IWorkingCalendar
{
    /// <summary>Sarbatorile legale din intervalul inchis [from, to].</summary>
    Task<IReadOnlySet<DateOnly>> GetHolidaysAsync(DateOnly from, DateOnly to, CancellationToken ct);
}
