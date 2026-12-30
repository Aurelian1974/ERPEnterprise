namespace Erp.Core.Contracts;

// Tipuri de tranzactii, legaturi intre documente si istoricul starilor (02.01, 3.6). Achizitiile sunt primul utilizator;
// Vanzarile, Stocurile si Productia le folosesc la fel.

/// <summary>1 Manuala (fara sursa) · 2 Generata din sursa (3.6.1).</summary>
public enum TransactionMode : byte
{
    Manual = 1,
    FromSource = 2,
}

/// <summary>1 Pe linie (conteaza liniile si cantitatile) · 2 Pe antet (conteaza valoarea).</summary>
public enum LinkLevel : byte
{
    Line = 1,
    Header = 2,
}

/// <summary>Masura disponibilului pe sursa: 1 cantitate, 2 valoare in moneda documentului, 3 valoare in lei.</summary>
public enum LinkMeasure : byte
{
    Quantity = 1,
    Amount = 2,
    AmountRon = 3,
}

/// <summary>0 Inactiva (destinatia anulata sau stornata) · 1 In ciorna (rezerva disponibilul) · 2 Activa.</summary>
public enum LinkState : byte
{
    Inactive = 0,
    Draft = 1,
    Active = 2,
}

/// <summary>O sursa a tranzactiei (core.TransactionTypeSource); AllowedStatuses gol = orice stare.</summary>
public sealed record TransactionSourceDto(string SourceDocumentType, bool IsPrimary, LinkLevel Level, LinkMeasure Measure,
    IReadOnlyList<byte> AllowedStatuses, string? FilterCode, bool IsRequired);

/// <summary>
/// O tranzactie (3.6.1). IsDefault: implicita utilizatorului pe tipul de document (doar in ListForUserAsync).
/// Sources: completat doar de GetAsync.
/// </summary>
public sealed record TransactionTypeDto(int Id, int? CompanyId, string Module, string DocumentType, string Behavior,
    string Code, string Name, TransactionMode Mode, string? ConsumptionGroup, decimal OverTolerancePct,
    bool AllowManualLines, bool AllowCostCenter, IReadOnlyList<string> PostingFlags, bool IsActive,
    bool LimitsConsumption, string? DefaultsJson, bool IsDefault, IReadOnlyList<TransactionSourceDto> Sources);

/// <summary>Tipul sursei pe care il permite un comportament: nivelul, masura, starile implicite si filtrele din lista livrata.</summary>
public sealed record SourceSpec(string SourceDocumentType, bool IsPrimary, LinkLevel Level, LinkMeasure Measure,
    IReadOnlyList<byte> DefaultStatuses, IReadOnlyList<string> AllowedFilters);

/// <summary>
/// Un comportament definit in cod (3.6, regula 2), declarat de modul la pornire (inregistrare in DI ca ITransactionBehavior).
/// Fixeaza sursele, maparea sursa → destinatie si efectul asupra stocului; clientul doar creeaza tranzactii pe el.
/// </summary>
public interface ITransactionBehavior
{
    string Module { get; }

    string DocumentType { get; }

    /// <summary>Cod fix, unic in instalare, de exemplu „GoodsReceipt.FromPurchaseOrder”.</summary>
    string Behavior { get; }

    TransactionMode Mode { get; }

    string? ConsumptionGroup { get; }

    IReadOnlyList<SourceSpec> Sources { get; }

    /// <summary>Cheile permise in DefaultsJson.</summary>
    IReadOnlyList<string> AllowedDefaults { get; }

    /// <summary>Toleranta e mereu 0 (de exemplu la storno), oricare ar fi tranzactia.</summary>
    bool ForbidsTolerance { get; }

    /// <summary>false = grup informativ: legaturile se scriu, dar depasirea nu ridica 50045 (A2, 26.11.2026).</summary>
    bool LimitsConsumption { get; }
}

/// <summary>O cantitate (sau valoare) preluata dintr-o linie sursa; LineId gol pentru sursele pe antet.</summary>
public sealed record GenerationPick(string SourceDocumentType, long SourceDocumentId, long? SourceLineId, decimal? Qty, decimal? Amount, decimal? AmountRon);

/// <summary>Comanda de generare a unui document din surse: tranzactia aleasa si ce se preia din ce (lista din pasul 3 al asistentului).</summary>
public interface IGenerateFromSources
{
    int TransactionTypeId { get; }

    IReadOnlyList<GenerationPick> Picks { get; }

    /// <summary>
    /// true = cantitatile alese sunt in UM-ul liniei sursa, nu in UM de baza: validarea comuna nu le compara cu disponibilul (in UM de baza);
    /// handler-ul le transforma si trebuie sa cheme <see cref="IDocumentLinkService.ConsumeAsync"/> in aceeasi tranzactie, singura limita comuna
    /// ramasa (50045); validatorul comenzii limiteaza marimea cantitatii (NET-10).
    /// </summary>
    bool PicksInSourceUom => false;
}

/// <summary>
/// Baza comenzilor de generare ale modulelor destinatie (3.6.5): <c>record GenerateGoodsReceipt(...) : GenerateFromSourcesCommand&lt;SavedDocument&gt;</c>.
/// Validarea comuna (tranzactia, sursele, starile, cantitatile) o face pipeline-ul Nucleului, in tranzactia comenzii; handler-ul modulului primeste doar cereri
/// valide, mapeaza liniile si cere <see cref="IDocumentLinkService.ConsumeAsync"/>. O comanda care isi deduce alegerile din alte campuri nu deriva de aici
/// (clientul ar putea trimite si <c>Picks</c>, diferite de ele): implementeaza explicit <see cref="IGenerateFromSources"/>.
/// </summary>
public abstract record GenerateFromSourcesCommand<TDest>(int TransactionTypeId, IReadOnlyList<GenerationPick> Picks)
    : ICommand<TDest>, IGenerateFromSources;

/// <summary>Cautarea documentelor sursa cu disponibil (asistentul de generare, 3.6.4).</summary>
public sealed record SourceQuery(int CompanyId, string ConsumptionGroup, IReadOnlyList<byte> Statuses, string? FilterCode,
    int? PartnerId = null, int? WarehouseId = null, string? CurrencyCode = null);

/// <summary>Un document sursa propus in asistent.</summary>
public sealed record SourceDocumentRow(long DocumentId, string Number, DateOnly DocumentDate, byte Status, int? PartnerId, string? PartnerName,
    string? CurrencyCode);

/// <summary>
/// O linie a documentului sursa, cu starea documentului: cantitatea (UM de baza) si valorile din care se calculeaza disponibilul.
/// Pentru sursele pe antet, LineId e gol si randul poarta valorile documentului. Label (cod si denumire) si Unit sunt pentru asistentul de
/// generare (3.6.4, pasul 3).
/// </summary>
public sealed record SourceLineRow(long DocumentId, long? LineId, byte DocumentStatus, decimal? Qty, decimal? Amount, decimal? AmountRon,
    string? Label = null, string? Unit = null)
{
    /// <summary>
    /// Cantitatea liniei pe grupurile de consum la care difera de <see cref="Qty"/>. Exemplu: din linia de imobilizare a unei facturi creditate in parte, nota de
    /// credit pleaca de la toata cantitatea, iar registrul de imobilizari numai de la bucatile necreditate (R214). Grupul care lipseste foloseste Qty.
    /// </summary>
    public IReadOnlyDictionary<string, decimal>? GroupQty { get; init; }

    public decimal? QtyFor(string? consumptionGroup) =>
        consumptionGroup is not null && GroupQty is not null && GroupQty.TryGetValue(consumptionGroup, out var qty) ? qty : Qty;
}

/// <summary>Implementat de modulul care detine documentul sursa (3.6.2): cantitatea liniei sursa nu sta in core.</summary>
public interface ILinkableDocumentSource
{
    /// <summary>Modulul care detine documentul (ca in SourceLineKey.Module), de exemplu „purch”.</summary>
    string Module { get; }

    string DocumentType { get; }

    Task<IReadOnlyList<SourceDocumentRow>> FindAvailableAsync(SourceQuery query, CancellationToken ct);

    /// <summary>Liniile documentelor date ale firmei; documentele altei firme lipsesc din rezultat.</summary>
    Task<IReadOnlyList<SourceLineRow>> GetLinesAsync(int companyId, IReadOnlyCollection<long> documentIds, CancellationToken ct);
}

/// <summary>Comportamentele declarate de module (3.6, regula 2), dupa codul lor.</summary>
public interface ITransactionBehaviorCatalog
{
    ITransactionBehavior? Find(string behavior);

    IReadOnlyCollection<ITransactionBehavior> All { get; }
}

/// <summary>
/// Spune daca un modul are documente create cu o tranzactie. Nucleul stie doar de legaturile (core.DocumentLink); documentele fara sursa
/// (NIR manual) sunt in schemele modulelor, deci fiecare modul isi inregistreaza proba. O tranzactie folosita nu-si schimba comportamentul (50047).
/// </summary>
public interface ITransactionUsageProbe
{
    /// <summary>Numarul documentelor modulului create cu tranzactia data.</summary>
    Task<int> CountDocumentsAsync(int transactionTypeId, CancellationToken ct);
}

public interface ITransactionTypeService
{
    /// <summary>Tranzactiile active ale utilizatorului curent pe tipul de document, cu implicita lui.</summary>
    Task<IReadOnlyList<TransactionTypeDto>> ListForUserAsync(int companyId, string documentType, CancellationToken ct);

    /// <summary>Tranzactia cu sursele ei; CORE_ENTITY_NOT_FOUND daca nu exista.</summary>
    Task<TransactionTypeDto> GetAsync(int id, CancellationToken ct);
}

public static class TransactionTypeServiceExtensions
{
    /// <summary>
    /// Tranzactia aleasa in cerere, refuzata daca e a altei firme (acelasi cod ca 50041, Nucleu 3.6.5; SP-25). Tranzactiile comune, fara firma,
    /// trec. Nu verifica activitatea: un document existent poate avea o tranzactie dezactivata intre timp.
    /// </summary>
    public static async Task<TransactionTypeDto> GetForCompanyAsync(this ITransactionTypeService transactions, int id, int companyId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(transactions);
        var transaction = await transactions.GetAsync(id, ct).ConfigureAwait(false);
        return transaction.CompanyId is { } owner && owner != companyId
            ? throw ErpException.Conflict(DocumentLinkErrorCodes.TransactionTypeInactive, $"Tranzacția {transaction.Code} nu aparține firmei curente.")
            : transaction;
    }
}

public sealed record DocumentRef(string Module, string DocumentType, long DocumentId);

/// <summary>O linie sursa pe un grup de consum; LineId gol pentru sursele pe antet.</summary>
public sealed record SourceLineKey(string Module, string DocumentType, long DocumentId, long? LineId, string ConsumptionGroup);

/// <summary>O legatura ceruta: sursa, linia destinatie si cantitatea sau valoarea preluata (in masura sursei).</summary>
public sealed record LinkRequest(SourceLineKey Source, long? DestLineId, decimal? Qty, decimal? Amount, decimal? AmountRon);

/// <summary>Disponibilul unei linii sursa: total − in ciorna − consumat (activ) − inchis manual.</summary>
public sealed record AvailableLine(SourceLineKey Line, decimal Total, decimal InDraft, decimal Consumed, decimal Closed, decimal Available);

/// <summary>O pereche de documente pe drum: Direction −1 = in amonte (sursele), 1 = in aval (generate din el); Depth 1–10.</summary>
public sealed record TrailLink(int Direction, int Depth, DocumentRef Source, DocumentRef Dest, string ConsumptionGroup, int TransactionTypeId,
    string TransactionCode, string TransactionName, LinkState State, decimal? Qty, decimal? Amount, decimal? AmountRon);

public sealed record DocumentTrail(DocumentRef Document, IReadOnlyList<TrailLink> Links);

/// <summary>O linie sursa pe care legaturile de reactivat nu mai au loc: cantitatea lor si disponibilul ramas (alt document a luat-o intre timp).</summary>
public sealed record ReactivationShortfall(SourceLineKey Line, decimal Requested, decimal Available);

public interface IDocumentLinkService
{
    /// <summary>
    /// Blocheaza documentele sursa pana la sfarsitul tranzactiei, in ordinea cheilor, cu aceeasi blocare ca <see cref="ConsumeAsync"/>. Se cheama la inceputul
    /// comenzii cand scrierea destinatiei blocheaza si altceva inaintea consumului (de exemplu numarul documentului furnizorului, verificat unic): sursele se
    /// iau intai in toate comenzile (SP-16).
    /// </summary>
    Task LockSourcesAsync(IEnumerable<(string DocumentType, long DocumentId)> sources, CancellationToken ct);

    /// <summary>
    /// In tranzactia documentului destinatie: blocheaza sursele, citeste liniile lor (ILinkableDocumentSource), verifica tranzactia,
    /// drepturile, starile si disponibilul si scrie legaturile. links e setul complet al legaturilor destinatiei: cele in ciorna se inlocuiesc.
    /// </summary>
    /// <param name="allowOverConsumption">
    /// true: nu se verifica depasirea disponibilului (nici cu toleranta). Doar apelantul care a verificat dreptul de a accepta peste toleranta (de exemplu
    /// Purch.Receipt.AcceptOverTolerance la NIR, A4 4.5) si a pastrat motivul; implicit false.
    /// </param>
    Task ConsumeAsync(int companyId, DocumentRef dest, int transactionTypeId, IReadOnlyList<LinkRequest> links, LinkState state, CancellationToken ct,
        bool allowOverConsumption = false);

    /// <summary>La validarea destinatiei.</summary>
    Task ActivateAsync(DocumentRef dest, CancellationToken ct);

    /// <summary>
    /// La anularea ciornei sau stornarea destinatiei; cantitatea redevine disponibila. Cu <paramref name="destLineIds"/> se dezactiveaza doar legaturile liniilor date
    /// (stornarea partiala a unui document), nu ale intregului document. <paramref name="deactivatedBy"/> e documentul care dezactiveaza, cand nu e chiar
    /// destinatia (nota de credit care elibereaza liniile unei facturi): numai legaturile lui se pot reactiva cu <see cref="ReactivateAsync"/>.
    /// </summary>
    Task DeactivateAsync(DocumentRef dest, CancellationToken ct, IReadOnlyCollection<long>? destLineIds = null, DocumentRef? deactivatedBy = null);

    /// <summary>
    /// In tranzactia stornarii documentului care a dezactivat legaturi: blocheaza sursele lor (aceeasi blocare si ordine ca la consum) si intoarce liniile
    /// sursa pe care legaturile nu mai au loc; lista goala = reactivarea e posibila. Nu scrie nimic.
    /// </summary>
    Task<IReadOnlyList<ReactivationShortfall>> CheckReactivationAsync(DocumentRef deactivatedBy, CancellationToken ct);

    /// <summary>
    /// In aceeasi tranzactie: reactiveaza toate legaturile dezactivate de document, ori niciuna (CORE_LINK_QTY_EXCEEDED daca disponibilul nu ajunge), si le
    /// goleste datele dezactivarii. Intoarce numarul legaturilor reactivate.
    /// </summary>
    Task<int> ReactivateAsync(DocumentRef deactivatedBy, CancellationToken ct);

    Task<IReadOnlyList<AvailableLine>> GetAvailableAsync(IReadOnlyCollection<SourceLineKey> lines, CancellationToken ct);

    /// <summary>Drumul in ambele sensuri, cel mult 10 niveluri.</summary>
    Task<DocumentTrail> GetTrailAsync(DocumentRef document, CancellationToken ct, bool includeInactive = false);

    /// <summary>Inchide manual restul unei linii sursa (cel mult restul), cu motiv.</summary>
    Task CloseLineAsync(SourceLineKey line, decimal closedQty, string reason, CancellationToken ct);

    /// <summary>Redeschide o linie inchisa manual; fara inchidere deschisa nu face nimic.</summary>
    Task ReopenLineAsync(SourceLineKey line, CancellationToken ct);

    /// <summary>
    /// Regula 6: refuza (CORE_SOURCE_LINE_LOCKED) modificarea sau stergerea liniilor date ori, cu lineIds gol, anularea documentului sursa
    /// daca are legaturi in ciorna sau active. In tranzactia modificarii.
    /// </summary>
    Task EnsureSourceFreeAsync(DocumentRef source, IReadOnlyCollection<long>? lineIds, CancellationToken ct);
}

/// <summary>Istoricul starilor (3.6.3), scris in tranzactia schimbarii de stare, pe firma si utilizatorul curent.</summary>
public interface IDocumentStatusLog
{
    Task WriteAsync(DocumentRef document, byte? fromStatus, byte toStatus, string? reason, CancellationToken ct);
}

/// <summary>Codurile API ale tranzactiilor si legaturilor (3.6.6).</summary>
public static class DocumentLinkErrorCodes
{
    public const string TransactionTypeInactive = "CORE_TRANSACTION_TYPE_INACTIVE";
    public const string TransactionNotAllowed = "CORE_TRANSACTION_NOT_ALLOWED";
    public const string SourceTypeNotAllowed = "CORE_SOURCE_TYPE_NOT_ALLOWED";
    public const string SourceStatusInvalid = "CORE_SOURCE_STATUS_INVALID";
    public const string LinkQtyExceeded = "CORE_LINK_QTY_EXCEEDED";
    public const string SourceLineLocked = "CORE_SOURCE_LINE_LOCKED";
    public const string TransactionBehaviorLocked = "CORE_TRANSACTION_BEHAVIOR_LOCKED";
    public const string TransactionDefaultDuplicate = "CORE_TRANSACTION_DEFAULT_DUPLICATE";
}
