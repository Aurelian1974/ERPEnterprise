using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Domain;
using Erp.Finance.Domain.Accounting;

namespace Erp.Finance.Application.Accounting;

/// <summary>Un rol de cont in vigoare (C1 3.3), cu conditiile lui; CompanyId null = al instalarii.</summary>
public sealed record RoleRow(string Role, byte? PartnerKind, string? CurrencyCode, int? CompanyId, string Code);

/// <summary>Datele de rezolvare a conturilor unei note (C2 3.4), cum vin din fin.usp_AccountResolution_LoadContext.</summary>
public sealed record ResolutionData(IReadOnlyList<RoleRow> Roles, IReadOnlyDictionary<int, string> TreasuryAccounts,
    IReadOnlyDictionary<string, string> OperationTypeAccounts, IReadOnlyDictionary<string, string> ExpenseTypeAccounts,
    IReadOnlyDictionary<int, byte> PartnerKinds, IReadOnlyDictionary<string, byte> CurrencyModes)
{
    /// <summary>Cotele TVA ale Nucleului, pentru registrul de TVA (C4 3.1).</summary>
    public IReadOnlyList<Domain.Declarations.VatRateInfo> VatRates { get; init; } = [];

    /// <summary>Grupa articolelor notei, dupa Id-ul articolului si dupa Id-ul variantei (C2 3.3).</summary>
    public IReadOnlyDictionary<int, int> ItemGroups { get; init; } = new Dictionary<int, int>();

    public IReadOnlyDictionary<int, int> VariantGroups { get; init; } = new Dictionary<int, int>();

    /// <summary>Parintele fiecarei grupe care are parinte: contul se cauta in sus pe arbore.</summary>
    public IReadOnlyDictionary<int, int> GroupParents { get; init; } = new Dictionary<int, int>();

    /// <summary>Conturile firmei pe grupe, dupa (grupa, cheie).</summary>
    public IReadOnlyDictionary<(int Group, string Key), string> GroupAccounts { get; init; } = new Dictionary<(int, string), string>();

    /// <summary>Conturile de stoc ale firmei pe gestiuni.</summary>
    public IReadOnlyDictionary<int, WarehouseAccountDef> WarehouseAccounts { get; init; } = new Dictionary<int, WarehouseAccountDef>();

    /// <summary>Conturile in afara bilantului ale planului romanesc (cod cu majuscule), inregistrate in partida simpla.</summary>
    public IReadOnlySet<string> OffBalanceAccounts { get; init; } = new HashSet<string>();

    /// <summary>Conturile grupelor de mijloace fixe ale notei, dupa (grupa, cheie) (02.15 M1 3.9), de la modulul Mijloace fixe.</summary>
    public IReadOnlyDictionary<(int AssetGroupId, string Key), string> AssetGroupAccounts { get; init; } = new Dictionary<(int, string), string>();

    /// <summary>Contul cheii pe grupa componentei (data de document, altfel aflata din articol sau varianta), urcand pe arborele grupelor.</summary>
    public string? GroupAccount(AccountingComponent component, string key)
    {
        ArgumentNullException.ThrowIfNull(component);
        var group = component.ItemGroupId
            ?? (component.ItemId is { } item && ItemGroups.TryGetValue(item, out var g) ? g : (int?)null)
            ?? (component.ItemVariantId is { } variant && VariantGroups.TryGetValue(variant, out var vg) ? vg : (int?)null);
        for (var depth = 0; group is { } current && depth < 20; depth++)
        {
            if (GroupAccounts.TryGetValue((current, key), out var code))
            {
                return code;
            }

            group = GroupParents.TryGetValue(current, out var parent) ? parent : (int?)null;
        }

        return null;
    }

    /// <summary>
    /// Contextul motorului: rolul cel mai specific castiga (al firmei inaintea celui al instalarii, apoi tipul partenerului, apoi moneda);
    /// randurile vin deja in aceasta ordine din procedura.
    /// </summary>
    public ResolutionContext ToContext(decimal maxRoundingDiff) => new(
        (role, kind, currency) => Roles.FirstOrDefault(r => string.Equals(r.Role, role, StringComparison.OrdinalIgnoreCase)
            && (r.PartnerKind is null || r.PartnerKind == kind)
            && (r.CurrencyCode is null || string.Equals(r.CurrencyCode.Trim(), currency, StringComparison.OrdinalIgnoreCase)))?.Code,
        TreasuryAccounts, OperationTypeAccounts, ExpenseTypeAccounts,
        id => PartnerKinds.TryGetValue(id, out var k) ? k : null,
        code => CurrencyModes.TryGetValue(code.ToUpperInvariant(), out var m) ? m : (byte)0,
        maxRoundingDiff)
    {
        ItemGroupAccount = GroupAccount,
        WarehouseAccount = id => WarehouseAccounts.TryGetValue(id, out var w) ? w : null,
        AssetGroupAccount = (component, key) => component.AssetGroupId is { } g && AssetGroupAccounts.TryGetValue((g, key), out var a) ? a : null,
        IsOffBalance = code => OffBalanceAccounts.Contains(code.ToUpperInvariant()),
    };
}

/// <summary>Rezultatul scrierii unei note automate: 0 sau codul motivului (518xx), mesajul si antetul notei scrise (sau deja existente).</summary>
public sealed record PostingInsertResult(int ErrorCode, string? ErrorMessage, JournalEntryHeader? Header);

/// <summary>Un eveniment de contat: identitatea lui (idempotenta, coada), tipul (alege modelul), firma si contractul de contare.</summary>
public sealed record PostingRequest(Guid EventId, string EventType, int CompanyId, AccountingPayload Payload);

/// <summary>Rezultatul contarii unui eveniment: nota scrisa, sau motivul pentru care evenimentul a intrat in coada.</summary>
/// <summary>Un rand din coada de reincercat: evenimentul si contractul lui pastrat.</summary>
public sealed record QueuedEvent(long Id, Guid EventId, string EventType, int CompanyId, AccountingPayload Payload);

/// <summary>Ce randuri din coada se reincearca: unul, ale unei firme pe motiv sau pe interval, ori cele vechi (jobul).</summary>
public sealed record QueueFilter(int? CompanyId = null, long? Id = null, PostingFailureReason? Reason = null, DateOnly? From = null, DateOnly? To = null,
    DateTime? OlderThan = null, bool SkipClosedPeriod = false, int Take = 500);

/// <summary>Un rand al cozii „De contat” (macheta c2-04). Status: 1 in asteptare, 2 rezolvat, 3 ignorat.</summary>
public sealed record PostingQueueItemDto(long Id, Guid EventId, string EventType, string? SourceDocumentType, long? SourceDocumentId,
    string? SourceDocumentNumber, DateOnly AccountingDate, PostingFailureReason Reason, string? Details, byte Status, int Attempts, DateTime LastAttemptAt,
    long? ResolvedEntryId, string? IgnoreReason, byte[] RowVersion, string? MissingRole = null);

/// <summary>O linie existenta a unei note, pe cod de cont, pentru comparatia de la recontare.</summary>
public sealed record ExistingLine(string AccountCode, byte Side, decimal AmountRon, int? PartnerId, int? EmployeeId, int? CostCenterId, int? ProjectId,
    int? WarehouseId, int? SiteId);

/// <summary>O nota automata care se poate reconta: contractul pastrat si liniile de acum.</summary>
public sealed record RepostCandidate(long Id, string JournalCode, int Number, DateOnly AccountingDate, string EventType, AccountingPayload Payload,
    byte[] RowVersion, IReadOnlyList<ExistingLine> Lines);

public sealed record PostingOutcome(long? EntryId, PostingFailureReason? Reason, string? Details)
{
    public bool Posted => EntryId is not null;
}

/// <summary>Documentul necontat inca dupa care asteapta TVA-ul la incasare devenit exigibil, cu motivul cu care se pune si acesta in coada.</summary>
public sealed record PendingInvoice(string DocumentNo, PostingFailureReason Reason);

/// <summary>Contarea prin fin.usp_PostingModel_Load, fin.usp_AccountResolution_LoadContext, fin.usp_JournalEntry_Insert, fin.usp_PostingQueue_* (NET-06).</summary>
public interface IPostingStore
{
    Task<PostingModelDef?> LoadModelAsync(string eventType, DateOnly onDate, CancellationToken ct);

    Task<ResolutionData> LoadContextAsync(int companyId, DateOnly onDate, IReadOnlyCollection<int> partnerIds, IReadOnlyCollection<int> itemIds,
        IReadOnlyCollection<int> variantIds, CancellationToken ct);

    Task<PostingInsertResult> InsertAsync(PostingRequest request, int journalId, int? variantId, IReadOnlyList<PostingLine> lines, CancellationToken ct);

    /// <summary>Nota de storno a notei documentului original (C2 4.2); ErrorCode -1 daca originalul nu are nota.</summary>
    Task<PostingInsertResult> ReverseFromEventAsync(PostingRequest request, long originalDocumentId, bool black, CancellationToken ct);

    /// <summary>Motivul pentru care documentul asteapta in coada, fara desfacerile lui (pot avea acelasi document cu originalul).</summary>
    Task<byte?> PendingReasonAsync(int companyId, string documentType, long documentId, CancellationToken ct);

    /// <summary>Factura cu TVA la incasare sau nota ei de credit care nu e contata inca; null daca toate sunt.</summary>
    Task<PendingInvoice?> PendingInvoiceAsync(int companyId, string documentType, long documentId, CancellationToken ct);

    /// <summary>Nota automata a documentului e stornata intreaga si nu are alta in loc.</summary>
    Task<bool> IsReversedAsync(int companyId, string documentType, long documentId, CancellationToken ct);

    /// <summary>Inchide randul din coada al unui eveniment care nu mai are ce conta; fara efect daca evenimentul nu e in coada.</summary>
    Task CloseQueuedAsync(int companyId, Guid eventId, string details, CancellationToken ct);

    /// <summary>Pune evenimentul in coada; true la primul esec.</summary>
    Task<bool> QueueAsync(PostingRequest request, PostingFailureReason reason, string? details, string? missingRole, CancellationToken ct);

    Task<IReadOnlyList<QueuedEvent>> DueAsync(QueueFilter filter, CancellationToken ct);

    Task<IReadOnlyList<PostingQueueItemDto>> ListQueueAsync(int companyId, byte? status, CancellationToken ct);

    Task IgnoreAsync(int companyId, long id, string reason, byte[] rowVersion, int userId, CancellationToken ct);

    Task<IReadOnlyList<RepostCandidate>> RepostCandidatesAsync(int companyId, DateOnly from, DateOnly to, string? eventType, CancellationToken ct);

    Task<(int OldVersion, decimal OldTotal, decimal NewTotal)> RepostAsync(int companyId, long entryId, byte[] rowVersion, int? variantId,
        IReadOnlyList<PostingLine> lines, string reason, int userId, CancellationToken ct);

    Task<string?> SettingAsync(int companyId, string code, CancellationToken ct);

    /// <summary>Randurile registrului de TVA ale unui document, odata cu nota (C4 3.1).</summary>
    Task WriteVatAsync(int companyId, long entryId, AccountingPayload payload, byte direction, bool vatOnCollection,
        IReadOnlyList<Domain.Declarations.VatRow> rows, CancellationToken ct);

    /// <summary>Articolele facturii pentru D406 (C4.5b), inlocuind liniile documentului.</summary>
    Task WriteInvoiceItemsAsync(int companyId, AccountingPayload payload, CancellationToken ct);

    /// <summary>
    /// Partea exigibila a unei facturi cu TVA la incasare (C4 3.1, C4-A3), pe cotele din InvoiceVatLines (R207); fara ele, impartita proportional.
    /// </summary>
    Task WriteExigibleVatAsync(PostingRequest request, long entryId, decimal baseRon, decimal vatRon, CancellationToken ct);

    /// <summary>
    /// Evenimentul fara TVA exigibil, deci fara nota: baza lui in registru si randul lui din coada inchis, cu <paramref name="details"/>. Oprelistile notei
    /// raman: 51848 luna inchisa, 51849 eveniment deja tratat.
    /// </summary>
    Task<PostingInsertResult> WriteExigibleBaseAsync(PostingRequest request, decimal baseRon, string details, CancellationToken ct);

    /// <summary>
    /// Documentul fara nicio suma de contat, dar cu randuri de TVA (importul scutit fara taxe vamale, R211): randurile lui in registru, fara nota, si randul din
    /// coada inchis, cu <paramref name="details"/>. La stornare, numai daca documentul stornat mai are baza in registru. Oprelistile notei raman: 51848 si 51849.
    /// </summary>
    Task<PostingInsertResult> WriteVatWithoutEntryAsync(PostingRequest request, byte direction, IReadOnlyList<Domain.Declarations.VatRow> rows, string details,
        CancellationToken ct);
}

/// <summary>
/// Contarea automata (C2 4.1): modelul tipului de eveniment, contextul de rezolvare, motorul pur, centrul de cost implicit pe clasele 6 si 7,
/// apoi nota validata (cu NotaContabilaValidata) sau coada „De contat” cu motivul. Evenimentul nu se pierde si nu blocheaza inbox-ul: doar
/// erorile neasteptate (baza de date cazuta) arunca, iar procesatorul outbox-ului reincearca.
/// </summary>
public sealed class PostingService(IPostingStore store, IOutbox outbox, IEnumerable<IAssetGroupAccountSource>? assetGroupSources = null)
{
    public const string ReversalStyleSetting = "Fin.Posting.ReversalStyle";
    public const string MaxRoundingSetting = "Fin.Posting.MaxRoundingDiff";
    public const string DefaultCostCenterSetting = "Fin.Posting.DefaultCostCenterId";

    public async Task<PostingOutcome> PostAsync(PostingRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        request = request with { Payload = WithoutCollectionAtZeroTotal(request.EventType, request.Payload) };
        var p = request.Payload;
        if (p.IsReversal && p.ReversedDocumentId is { } original)
        {
            // Stornarea la sursa (C2 4.2): nota de storno a notei originale, cu conturile ei, nu o contare cu modelul de azi.
            var black = string.Equals(await store.SettingAsync(request.CompanyId, ReversalStyleSetting, ct).ConfigureAwait(false), "Black",
                StringComparison.OrdinalIgnoreCase);
            var reversed = await store.ReverseFromEventAsync(request, original, black, ct).ConfigureAwait(false);
            if (reversed.ErrorCode == 0 && p.Items is { Count: > 0 })
            {
                await store.WriteInvoiceItemsAsync(request.CompanyId, p, ct).ConfigureAwait(false);
            }

            if (reversed.ErrorCode != -1)
            {
                return await Written(request, reversed, ct).ConfigureAwait(false);
            }

            if (await store.PendingReasonAsync(request.CompanyId, p.DocumentType, original, ct).ConfigureAwait(false) is { } pending)
            {
                return await QueueAsync(request, (PostingFailureReason)pending, "Documentul stornat așteaptă și el contarea; se rezolvă împreună.", null, ct)
                    .ConfigureAwait(false);
            }

            if (p.Components.Count == 0 ? p.InvoiceVatLines is not { Count: > 0 } : request.EventType == "DVIStornat")
            {
                // Stornarea pura (fara sume proprii: document de trezorerie, efect, reevaluare) si stornarea declaratiei vamale cu taxe sau TVA (mereu intreaga, R211)
                // a unui document fara nota: nu e nimic de inversat, nici in coada, daca a asteptat acolo dupa originalul ignorat intre timp.
                const string nothing = "Documentul stornat nu are notă contabilă de inversat.";
                await store.CloseQueuedAsync(request.CompanyId, request.EventId, nothing, ct).ConfigureAwait(false);
                return new PostingOutcome(null, null, nothing);
            }
        }

        if (p.PartOfDocumentType is { } wholeType && p.PartOfDocumentId is { } whole
            && await store.IsReversedAsync(request.CompanyId, wholeType, whole, ct).ConfigureAwait(false))
        {
            return await QueueAsync(request, PostingFailureReason.Unexpected,
                "Nota documentului din care scade acesta (avizul) e deja stornată întreagă, deci și partea lui; contat, ar scădea-o a doua oară. Verificați soldul "
                + "clientului pe 418, corectați-l cu o notă manuală dacă e nevoie, apoi ignorați acest rând.", null, ct).ConfigureAwait(false);
        }

        if ((SupplierInvoiceVatError(request) ?? CustomsVatError(request)) is { } vatError)
        {
            return await QueueAsync(request, PostingFailureReason.Unexpected, vatError, null, ct).ConfigureAwait(false);
        }

        if (request.EventType is "DVIValidat" or "DVIStornat" && p.Components.Count == 0)
        {
            // Importul scutit fara taxe vamale (R211): nu e nimic de contat, dar baza lui intra in jurnalul de cumparari si in D300; stornarea o scoate de acolo.
            var noEntry = p.IsReversal ? "Stornarea unei declarații vamale fără taxe și fără TVA nu are notă contabilă."
                : "Declarația vamală nu are taxe și nici TVA, deci nu are notă contabilă; baza ei e în jurnalul de cumpărări.";
            var rows = Domain.Declarations.VatRegister.FromSupplierInvoice(p.InvoiceVatLines!, p.Flags, p.AccountingDate, []);
            var registered = await store.WriteVatWithoutEntryAsync(request, Domain.Declarations.VatRegister.Purchases, rows, noEntry, ct).ConfigureAwait(false);
            return registered.ErrorCode == 0 ? new PostingOutcome(null, null, noEntry) : await Written(request, registered, ct).ConfigureAwait(false);
        }

        if (request.EventType == "TvaLaIncasareExigibil"
            && await store.PendingInvoiceAsync(request.CompanyId, p.DocumentType, p.DocumentId, ct).ConfigureAwait(false) is { } invoice)
        {
            // Partea exigibila se scrie pe randurile din registru ale facturii si ale notelor ei de credit, care apar abia la contarea lor (R209).
            return await QueueAsync(request, invoice.Reason, $"Documentul {invoice.DocumentNo} (factura sau nota ei de credit) nu este contat încă; TVA-ul devenit "
                + "exigibil se contează după el, ca să intre și în jurnalul de TVA.", null, ct).ConfigureAwait(false);
        }

        if (request.EventType == "TvaLaIncasareExigibil" && ComponentRon(p, "Vat") == 0m)
        {
            // Plata care nu mai face exigibil niciun TVA (nota de credit l-a epuizat, sau suma e prea mica) si nota furnizorului care il epuizeaza exact: nu e nimic
            // de contat, dar registrul primeste baza platii, respectiv se socoteste din nou.
            const string noVat = "Niciun TVA devenit exigibil, deci nu are notă contabilă.";
            var baseOnly = await store.WriteExigibleBaseAsync(request, ComponentRon(p, "Base"), noVat, ct).ConfigureAwait(false);
            return baseOnly.ErrorCode == 0 ? new PostingOutcome(null, null, noVat) : await Written(request, baseOnly, ct).ConfigureAwait(false);
        }

        var (model, result, data) = await BuildAsync(request.CompanyId, request.EventType, request.Payload, ct).ConfigureAwait(false);
        if (!result.Succeeded || model is null)
        {
            return await QueueAsync(request, result.Failure ?? PostingFailureReason.ModelMissing, result.Details, result.MissingRole, ct).ConfigureAwait(false);
        }

        var written = await store.InsertAsync(request, model.JournalId, result.VariantId, result.Lines, ct).ConfigureAwait(false);
        if (written.ErrorCode == 0)
        {
            await RegisterVatAsync(request, written.Header!.Id, data, ct).ConfigureAwait(false);
        }

        return await Written(request, written, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// TVA-ul facturii de furnizor, verificat inainte de nota (R209): fara randurile pe tip de operatiune si cota, sau cu ele altfel decat nota, factura nu se
    /// conteaza, altfel 4426 si jurnalul de cumparari (D300, D394) ar diferi.
    /// </summary>
    private static string? SupplierInvoiceVatError(PostingRequest request)
    {
        if (request.EventType != "FacturaFurnizorValidata")
        {
            return null;
        }

        var ro = System.Globalization.CultureInfo.GetCultureInfo("ro-RO");
        if (request.Payload.InvoiceVatLines is not { } lines)
        {
            return "Factura a fost trimisă de Achiziții fără TVA-ul pe tip de operațiune și cotă (versiune mai veche), deci nu poate intra în jurnalul de cumpărări. "
                + "Stornați-o în Achiziții, înregistrați-o din nou, apoi ignorați aici întâi rândul stornării și abia după el rândul facturii.";
        }

        return Domain.Declarations.VatRegister.InvoiceTotalDifference(lines, request.Payload.Components) is { } total
            ? string.Create(ro, $"Baza și TVA-ul pe tip de operațiune și cotă ({total.Lines:N2} lei) diferă de totalul facturii ({total.Total:N2} lei).")
            : DeductedVatError(lines, request.Payload.Components);
    }

    /// <summary>TVA-ul declaratiei vamale, verificat inainte de nota (R211), ca al facturii de furnizor: altfel 4426, 4427 si jurnalul de cumparari ar diferi.</summary>
    private static string? CustomsVatError(PostingRequest request)
    {
        if (request.EventType != "DVIValidat")
        {
            return null;
        }

        return request.Payload.InvoiceVatLines is { } lines
            ? DeductedVatError(lines, request.Payload.Components)
            : "Declarația vamală a fost trimisă de Achiziții fără TVA-ul pe tip de operațiune și cotă (versiune mai veche), deci nu poate intra în jurnalul de "
                + "cumpărări. Stornați-o în Achiziții (dacă un NIR i-a preluat taxele, întâi NIR-ul), înregistrați-o din nou, apoi ignorați aici rândul declarației; "
                + "rândul stornării se închide singur la reîncercare.";
    }

    private static string? DeductedVatError(IReadOnlyList<SupplierInvoiceVatLine> lines, IReadOnlyList<AccountingComponent> components) =>
        Domain.Declarations.VatRegister.DeductedVatDifference(lines, components) is { } vat
            ? string.Create(System.Globalization.CultureInfo.GetCultureInfo("ro-RO"),
                $"TVA-ul dedus pe tip de operațiune și cotă ({vat.Lines:N2} lei) diferă de TVA-ul din nota contabilă ({vat.Posted:N2} lei).")
            : null;

    /// <summary>
    /// Registrul de TVA odata cu nota (C4 3.1, decizia 2): facturile de vanzare, de furnizor si declaratiile vamale scriu randurile pe cota si tip de operatiune; TVA
    /// la incasare devenita exigibila scrie partea exigibila a facturii. Stornarea la sursa le copiaza cu semn schimbat (in SQL).
    /// </summary>
    private async Task RegisterVatAsync(PostingRequest request, long entryId, ResolutionData data, CancellationToken ct)
    {
        var p = request.Payload;
        if (request.EventType == "TvaLaIncasareExigibil")
        {
            await store.WriteExigibleVatAsync(request, entryId, ComponentRon(p, "Base"), ComponentRon(p, "Vat"), ct).ConfigureAwait(false);
            return;
        }

        byte direction = request.EventType switch
        {
            "FacturaEmisa" => Domain.Declarations.VatRegister.Sales,
            "FacturaFurnizorValidata" or "DecontCheltuieliValidat" or "DVIValidat" => Domain.Declarations.VatRegister.Purchases,
            _ => 0,
        };
        if (direction == 0 || (request.EventType == "DecontCheltuieliValidat" && p.VatLines is null))
        {
            // Un decont contat inainte de C4.1b (fara randurile de TVA in contract) nu primeste randuri ghicite din componente.
            return;
        }

        IReadOnlyList<Domain.Declarations.VatRow> rows;
        if (p.VatLines is { } vatLines)
        {
            // Decontul de cheltuieli (C4.1b): un rand pe linie, cu furnizorul si bonul ei; cota dupa raportul TVA / baza, ca la facturile pe totaluri.
            rows = [.. vatLines.SelectMany(l => Domain.Declarations.VatRegister.Build(direction, p.Flags, 1,
                    [new AccountingComponent("Net", l.BaseRon, l.BaseRon), new AccountingComponent("Vat", l.VatRon, l.VatRon)], l.DocumentDate ?? p.AccountingDate,
                    data.VatRates)
                .Select(r => r with
                {
                    DeductionPercent = l.DeductionPercent, PartnerFiscalCode = l.PartnerFiscalCode, DocumentNumber = l.DocumentNumber, DocumentDate = l.DocumentDate,
                }))];
        }
        else
        {
            rows = InvoiceVatRows.Build(direction, request, data);
        }

        if (direction == Domain.Declarations.VatRegister.Purchases && rows.Count > 0 && p.Flags.Contains("Prorata", StringComparer.OrdinalIgnoreCase)
            && Money.ParseOptional(await store.SettingAsync(request.CompanyId, Declarations.VatSettings.ProrataSetting, ct).ConfigureAwait(false)) is { } prorata)
        {
            // Achizitia folosita si pentru operatiuni scutite fara drept de deducere: se deduce dupa pro-rata firmei (art. 300 Cod fiscal, C4.3b).
            rows = [.. rows.Select(r => r with { DeductionPercent = prorata, IsProrata = true })];
        }

        if (rows.Count > 0)
        {
            await store.WriteVatAsync(request.CompanyId, entryId, p, direction, p.Flags.Contains("VatOnCollection", StringComparer.OrdinalIgnoreCase), rows, ct)
                .ConfigureAwait(false);
        }

        if (p.Items is { Count: > 0 })
        {
            // Articolele facturii pentru D406 (C4.5b): liniile facturilor si produsele din SAF-T.
            await store.WriteInvoiceItemsAsync(request.CompanyId, p, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Factura cu total 0 (avansul regularizat integral) nu are ce incasa, deci TVA-ul ei nu se amana: e exigibil la data facturii, cu orice semn si pe orice
    /// cota (F3 3.7, R207). La client si la furnizor.
    /// </summary>
    private static AccountingPayload WithoutCollectionAtZeroTotal(string eventType, AccountingPayload payload) =>
        eventType is "FacturaEmisa" or "FacturaFurnizorValidata" && payload.Components.Any(c => c.Component == "Total")
            && payload.Components.Where(c => c.Component == "Total").Sum(c => c.Amount) == 0m
            ? payload with { Flags = [.. payload.Flags.Where(f => !string.Equals(f, "VatOnCollection", StringComparison.OrdinalIgnoreCase))] }
            : payload;

    private static decimal ComponentRon(AccountingPayload payload, string component) =>
        payload.Components.Where(c => c.Component == component).Sum(c => c.AmountRon);

    /// <summary>Reincercarea unui rand din coada (C2 4.4), din contractul pastrat.</summary>
    public Task<PostingOutcome> RetryAsync(QueuedEvent queued, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(queued);
        return PostAsync(new PostingRequest(queued.EventId, queued.EventType, queued.CompanyId, queued.Payload), ct);
    }

    private async Task<PostingOutcome> Written(PostingRequest request, PostingInsertResult written, CancellationToken ct)
    {
        switch (written.ErrorCode)
        {
            case 0:
                await outbox.EnqueueAsync(JournalEntryNumbers.Event(written.Header!) with { CompanyId = request.CompanyId }, ct).ConfigureAwait(false);
                return new PostingOutcome(written.Header!.Id, null, null);
            case 51849:
                return new PostingOutcome(written.Header?.Id, null, null);
            default:
                return await QueueAsync(request, ReasonOf(written.ErrorCode), written.ErrorMessage, null, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Simularea (C2 4.2, IPostingPreview) si recontarea (4.6): aceeasi functie ca la contarea reala, fara scriere. Contractul e cel pastrat cu nota: factura cu
    /// total 0 contata inainte de R207 ramane pe 4428, ca randurile ei din registrul de TVA, pe care recontarea nu le schimba.
    /// </summary>
    public async Task<PostingResult> PreviewAsync(int companyId, string eventType, AccountingPayload payload, CancellationToken ct) =>
        (await BuildAsync(companyId, eventType, payload, ct).ConfigureAwait(false)).Result;

    /// <summary>Codul de eroare al scrierii (518xx) tradus in motivul de coada (C2 3.7).</summary>
    public static PostingFailureReason ReasonOf(int sqlError) => sqlError switch
    {
        51843 => PostingFailureReason.Unbalanced,
        51844 or 51847 => PostingFailureReason.AccountInvalid,
        51845 or 51846 => PostingFailureReason.DimensionMissing,
        51848 => PostingFailureReason.ClosedPeriod,
        _ => PostingFailureReason.Unexpected,
    };

    private async Task<(PostingModelDef? Model, PostingResult Result, ResolutionData Data)> BuildAsync(int companyId, string eventType, AccountingPayload payload, CancellationToken ct)
    {
        var model = await store.LoadModelAsync(eventType, payload.AccountingDate, ct).ConfigureAwait(false);
        var partners = payload.Components.Select(c => c.PartnerId).Append(payload.PartnerId).OfType<int>().Distinct().ToList();
        var items = payload.Components.Where(c => c.ItemGroupId is null).Select(c => c.ItemId).OfType<int>().Distinct().ToList();
        var variants = payload.Components.Where(c => c.ItemGroupId is null && c.ItemId is null).Select(c => c.ItemVariantId).OfType<int>().Distinct().ToList();
        var data = await store.LoadContextAsync(companyId, payload.AccountingDate, partners, items, variants, ct).ConfigureAwait(false);
        var assetGroups = payload.Components.Select(c => c.AssetGroupId).OfType<int>().Distinct().ToList();
        if (assetGroups.Count > 0 && assetGroupSources?.FirstOrDefault() is { } source)
        {
            data = data with { AssetGroupAccounts = await source.GetAccountsAsync(companyId, assetGroups, ct).ConfigureAwait(false) };
        }

        var maxDiff = Money.ParseOptional(await store.SettingAsync(companyId, MaxRoundingSetting, ct).ConfigureAwait(false)) ?? 0.05m;
        var result = PostingEngine.Build(model, payload, data.ToContext(maxDiff));
        if (result.Succeeded && int.TryParse(await store.SettingAsync(companyId, DefaultCostCenterSetting, ct).ConfigureAwait(false), out var costCenter) && costCenter > 0)
        {
            // Liniile de cheltuieli si venituri fara centru de cost (documentul nu l-a dat) primesc centrul implicit al firmei (C1 3.2).
            result = result with
            {
                Lines = result.Lines.Select(l => l.CostCenterId is null && l.AccountCode.Length > 0 && l.AccountCode[0] is '6' or '7'
                    ? l with { CostCenterId = costCenter } : l).ToList(),
            };
        }

        return (model, result, data);
    }

    private async Task<PostingOutcome> QueueAsync(PostingRequest request, PostingFailureReason reason, string? details, string? missingRole, CancellationToken ct)
    {
        if (await store.QueueAsync(request, reason, details, missingRole, ct).ConfigureAwait(false))
        {
            var p = request.Payload;
            await outbox.EnqueueAsync(new ContareEsuata(request.EventId, request.EventType, (byte)reason, p.DocumentType, p.DocumentId == 0 ? null : p.DocumentId,
                p.DocumentNumber, p.AccountingDate) { CompanyId = request.CompanyId }, ct).ConfigureAwait(false);
        }

        return new PostingOutcome(null, reason, details);
    }
}

/// <summary>Portul de contare pentru evenimentele altor module (C2 4.1): acelasi PostingService ca pentru evenimentele Finantelor.</summary>
public sealed class EventAccountingPort(PostingService posting) : IEventAccountingPort
{
    public Task PostAsync(Guid eventId, string eventType, int companyId, AccountingPayload payload, CancellationToken ct) =>
        posting.PostAsync(new PostingRequest(eventId, eventType, companyId, payload), ct);
}
