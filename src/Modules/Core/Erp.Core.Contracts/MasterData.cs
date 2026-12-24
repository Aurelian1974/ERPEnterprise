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
    Blocked,
}

/// <summary>Rezultatul verificarii unui articol: Blocked = documentul nu se poate valida (Code: CORE_ITEM_BLOCKED, CORE_ITEM_INACTIVE).</summary>
public sealed record BlockCheckResult(BlockLevel Level, string? Code, string? Message)
{
    public static readonly BlockCheckResult Ok = new(BlockLevel.None, null, null);
}

/// <summary>Un partener blocat, cu numele lui si motivul gata de afisat.</summary>
public sealed record BlockedPartnerInfo(int PartnerId, string Name, string Reason);

/// <summary>Intrebarea pentru un singur partener.</summary>
public static class MasterDataBlockCheckExtensions
{
    /// <returns>Motivul blocarii; null = neblocat pentru scopul dat.</returns>
    public static async Task<string?> GetPartnerBlockAsync(this IMasterDataBlockCheck blocks, int partnerId, BlockPurpose purpose, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        return (await blocks.GetBlockedPartnersAsync([partnerId], purpose, ct).ConfigureAwait(false)).GetValueOrDefault(partnerId);
    }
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
/// Verificarea blocarilor, apelata de module la adaugarea partenerului sau articolului pe un document si la validare (02.01, 6).
/// Blocarea e comuna tuturor firmelor. Limita de credit o tin si o verifica Vanzarile (ICreditCheck, 02.03 V1 4.3).
/// </summary>
public interface IMasterDataBlockCheck
{
    /// <summary>
    /// Partenerii blocati pentru scopul dat (dintre cei ceruti), cu motivul gata de afisat; cei neblocati lipsesc. Un partener unit in altul
    /// are blocarea celui pastrat. Modulul o aplica in aceleasi locuri ca blocarea lui pe firma, cu codul lui de eroare.
    /// </summary>
    Task<IReadOnlyDictionary<int, string>> GetBlockedPartnersAsync(IReadOnlyCollection<int> partnerIds, BlockPurpose purpose, CancellationToken ct);

    /// <summary>Aceiasi parteneri blocati, cu numele, in ordinea numelui: pentru mesajele care privesc mai multi parteneri.</summary>
    Task<IReadOnlyList<BlockedPartnerInfo>> ListBlockedPartnersAsync(IReadOnlyCollection<int> partnerIds, BlockPurpose purpose, CancellationToken ct);

    Task<BlockCheckResult> CheckItemAsync(int itemId, BlockPurpose purpose, CancellationToken ct);
}

/// <summary>
/// Limitele de credit completate pe fisa partenerului cat timp Nucleul avea limita lui (pana la 17.12.2026). Nu se mai verifica si nu se mai
/// modifica; Vanzarile le arata, ca sa fie trecute de utilizator in conditiile clientului. Partenerul unit in altul apare la cel pastrat.
/// </summary>
public interface IFormerCreditLimits
{
    Task<IReadOnlyList<FormerCreditLimit>> ListAsync(int companyId, CancellationToken ct);
}

public sealed record FormerCreditLimit(int PartnerId, string PartnerCode, string PartnerName, string? FiscalCode, decimal CreditLimit, bool BlocksOverLimit);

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
