using System.Buffers.Text;
using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Finance.Application.Periods;
using Erp.Finance.Domain;
using Erp.Finance.Domain.Declarations;
using Erp.FixedAssets.Contracts;
using FluentValidation;

namespace Erp.Finance.Application.Declarations;

/// <summary>Un rand al declaratiei; la rectificativa, OriginalValue e valoarea din declaratia corectata (diferentele afisate, C4 regula 6).</summary>
public sealed record TaxReturnLineDto(string RowCode, string ColumnCode, string Label, bool IsManual, string CalculatedValue, string? ManualValue, string? ManualReason,
    string? OriginalValue = null);

/// <summary>Obligatia de plata a unei declaratii depuse (C4 3.7, C4.2b): suma, scadenta, cat s-a platit, cand s-a stins, OP-ul propus.</summary>
public sealed record TaxObligationDto(int Id, byte BudgetKind, string Amount, DateOnly DueDate, string PaidAmount, DateOnly? PaidAt, int? PaymentOrderId);

/// <summary>Un rand al comparatiei cu P300 (macheta c4-02): valoarea declarata, cea precompletata, diferenta, marcajul peste prag, explicatia.</summary>
public sealed record TaxComparisonDto(string RowCode, string ColumnCode, string Declared, string Precompleted, string Difference, bool IsOverThreshold,
    string? Explanation);

public sealed record PrecompletedValue(string RowCode, string ColumnCode, string Value);

/// <summary>O linie pe partener a D394 / D390 (macheta c4-02).</summary>
public sealed record PartnerLineDto(string Section, int? PartnerId, string? PartnerFiscalCode, string? PartnerCountryCode, string? PartnerName, decimal VatRatePercent,
    int Documents, string BaseRon, string VatRon, string? Issue, byte PartnerKind = 1, string? CorrectionPeriod = null);

/// <summary>Seria facturilor emise a unui D394 (C4.4b): plaja, emise, anulate si numerele lipsa.</summary>
public sealed record InvoiceSeriesDto(string Series, long FirstNumber, long LastNumber, int Issued, int Cancelled, string? CancelledNumbers, int Missing,
    string? MissingNumbers);

/// <summary>
/// Calculul unei declaratii: randurile, amprenta datelor, la declaratiile informative liniile pe partener si, la D300, versiunea formularului
/// dupa care s-a calculat (C4.3b).
/// </summary>
public sealed record TaxReturnCalculation(TaxComputation Computation, int Hash, IReadOnlyList<PartnerLine>? PartnerLines, int? FormVersionId = null,
    IReadOnlyList<InvoiceSeriesLine>? Series = null);

/// <summary>Datele pasului VAT_CLOSING (C4.3b): daca luna incheie perioada de TVA, inceputul ei si soldurile 4427 / 4426 de regularizat.</summary>
public sealed record VatClosingLedger(bool IsVatPeriodEnd, DateOnly VatFrom, decimal Collected, decimal Deductible);

public sealed record TaxReturnFileDto(int Id, byte Kind, string FileName, long Size, DateTime CreatedAt);

/// <summary>O declaratie (machetele c4-01, c4-02). Status: 1 ciorna, 2 verificata, 3 generata, 4 depusa, 5 inlocuita.</summary>
public sealed record TaxReturnDto(int Id, string FormCode, string FormName, DateOnly PeriodFrom, DateOnly PeriodTo, byte Kind, byte Status, bool NeedsReview,
    DateOnly? DueDate, DateTime? CalculatedAt, DateTime? GeneratedAt, DateTime? SubmittedAt, string? RegistrationNumber, string AmountDue, string AmountRefundable,
    DateTime? PrecompletedAt, byte[] RowVersion, IReadOnlyList<TaxReturnLineDto> Lines, IReadOnlyList<TaxReturnFileDto> Files,
    IReadOnlyList<TaxComparisonDto> Comparison, IReadOnlyList<PartnerLineDto> PartnerLines, string? FormVersion = null, bool RefundRequested = false,
    int? CorrectsReturnId = null, string? CorrectsRegistrationNumber = null, IReadOnlyList<TaxObligationDto>? Obligations = null,
    IReadOnlyList<InvoiceSeriesDto>? InvoiceSeries = null, TaxReturnGenerationDto? Generation = null);

/// <summary>Continutul unui fisier al declaratiei, citit in flux din baza (C4.5b); fluxul se inchide dupa trimitere.</summary>
public sealed record TaxReturnFileStream(string FileName, string ContentType, Stream Content);

/// <summary>Un termen al calendarului fiscal (macheta c4-01), cu declaratia perioadei si starea ei.</summary>
public sealed record TaxCalendarItemDto(string FormCode, string FormName, DateOnly PeriodFrom, DateOnly PeriodTo, DateOnly DueDate, int? ReturnId, byte? Status,
    bool NeedsReview, string? AmountDue);

/// <summary>Starea dupa un pas al declaratiei; la depunerea cu suma de plata, obligatia creata (pentru ObligatieFiscalaCreata).</summary>
public sealed record TaxReturnState(int Id, string FormCode, DateOnly PeriodFrom, DateOnly PeriodTo, byte Status, decimal AmountDue, DateOnly? DueDate, byte[] RowVersion,
    byte Kind = 1, int? ObligationId = null, byte? BudgetKind = null, decimal? ObligationAmount = null, DateOnly? ObligationDueDate = null);

public sealed record TaxFile(string FileName, byte[] Content);

/// <summary>Declaratiile prin fin.usp_TaxReturn_*, fin.usp_TaxCalendar_*, fin.usp_VatRegister_Summary (NET-06).</summary>
public interface ITaxReturnStore
{
    Task<(IReadOnlyList<VatSummaryRow> Rows, int Hash)> VatSummaryAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct);

    Task<IReadOnlyList<PartnerVatRow>> VatByPartnerAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct);

    Task SavePartnerLinesAsync(int companyId, int id, IReadOnlyList<PartnerLine> lines, IReadOnlyList<InvoiceSeriesLine>? series, CancellationToken ct);

    /// <summary>Numerele facturilor emise din registru, pentru seriile D394 (fin.usp_VatRegister_InvoiceNumbers, C4.4b).</summary>
    Task<IReadOnlyList<InvoiceNumber>> InvoiceNumbersAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct);

    Task<int> SaveAsync(int companyId, string formCode, DateOnly from, DateOnly to, DateOnly? dueDate, TaxComputation computation, int hash, int userId,
        int? formVersionId, CancellationToken ct);

    /// <summary>Versiunea formularului in vigoare la data si maparea randurilor ei (fin.usp_TaxFormMapping_Get; 51949 fara versiune).</summary>
    Task<TaxFormMapping> FormMappingAsync(string formCode, DateOnly date, CancellationToken ct);

    /// <summary>Soldul de rambursat al ultimului D300 depus inaintea datei, daca nu s-a cerut rambursarea (fin.usp_TaxReturn_CarriedRefund).</summary>
    Task<decimal> CarriedRefundAsync(int companyId, DateOnly before, CancellationToken ct);

    Task<string?> SettingAsync(int companyId, string code, CancellationToken ct);

    Task<byte[]> SetRefundOptionAsync(int companyId, int id, byte[] rowVersion, bool requestRefund, int userId, CancellationToken ct);

    Task<VatClosingLedger> VatClosingAsync(int companyId, DateOnly start, DateOnly end, CancellationToken ct);

    Task<TaxReturnDto?> GetAsync(int companyId, int id, CancellationToken ct);

    Task<int?> FindAsync(int companyId, string formCode, DateOnly periodFrom, CancellationToken ct);

    Task<TaxReturnState> TransitionAsync(int companyId, int id, byte[] rowVersion, string action, int? hash, string? registrationNumber, int userId,
        CancellationToken ct);

    Task SaveComparisonAsync(int companyId, int id, IReadOnlyList<PrecompletedDifference> rows, bool imported, int userId, CancellationToken ct);

    Task ExplainAsync(int companyId, int id, string rowCode, string columnCode, string explanation, int userId, CancellationToken ct);

    Task SaveFileAsync(int companyId, int id, byte kind, string fileName, byte[] content, int userId, CancellationToken ct);

    Task<TaxFile?> GetFileAsync(int companyId, int fileId, CancellationToken ct);

    /// <summary>Salveaza fisierul declaratiei din flux (D406, C4.5b); append = segment adaugat, altfel inlocuieste fisierul generat anterior.</summary>
    Task SaveFileStreamAsync(int companyId, int id, string fileName, Stream content, bool append, int userId, CancellationToken ct);

    /// <summary>Continutul unui fisier, in flux (null daca nu exista).</summary>
    Task<(string FileName, Stream Content)?> OpenFileAsync(int companyId, int fileId, CancellationToken ct);

    Task<IReadOnlyList<(int Id, string FormCode, DateOnly From, DateOnly To, int? Hash)>> MarkReviewAsync(int companyId, DateOnly from, DateOnly to, bool reopened,
        CancellationToken ct);

    Task ClearReviewAsync(int companyId, int id, CancellationToken ct);

    Task SaveCalendarAsync(int companyId, IReadOnlyList<TaxDeadline> items, CancellationToken ct);

    /// <summary>Rectificativa declaratiei depuse (fin.usp_TaxReturn_CreateCorrective; 51948 daca nu e depusa in vigoare); intoarce Id-ul ei.</summary>
    Task<int> CreateCorrectiveAsync(int companyId, int id, int userId, CancellationToken ct);

    /// <summary>Valoarea unui rand manual, cu motiv (fin.usp_TaxReturn_SetManualValue; 51945 rand calculat, 51946 fara motiv).</summary>
    Task SetManualValueAsync(int companyId, int id, byte[] rowVersion, string rowCode, string columnCode, decimal? value, string? reason, int userId,
        CancellationToken ct);

    Task<IReadOnlyList<TaxCalendarItemDto>> CalendarAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct);
}

/// <summary>Fisierul final al unei declaratii (C4.3+): XML-ul formularului ANAF. Lipsind, se pastreaza instantaneul calculului (JSON).</summary>
public interface ITaxReturnFileGenerator
{
    string FormCode { get; }

    Task<TaxFile> GenerateAsync(int companyId, TaxReturnDto taxReturn, CancellationToken ct);
}

/// <summary>
/// Declaratiile (C4 3.3, 4.1): calculul ciornei din registru (D300 acum; celelalte formulare vin cu pasii lor), verificarea, generarea doar pe
/// lunile inchise si cu datele neschimbate de la calcul (decizia 3), depunerea cu numarul de inregistrare si recipisa (decizia 1), obligatia de
/// plata in prognoza F5, marcajul „De verificat” la redeschidere (C4-A11).
/// </summary>
public sealed class TaxReturnService(ITaxReturnStore store, ISaftStore saft, IProfitTaxStore profitTax, IEnumerable<ITaxReturnFileGenerator> generators,
    IEnumerable<IStreamingTaxFileGenerator> streaming, IOutbox outbox, IEnumerable<ISaftAssetsQuery> assets)
{
    private static readonly JsonSerializerOptions SnapshotJson = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static readonly string[] SupportedForms = ["D300", "D394", "D390", "D406", "D406A", "D100", "D101"];

    public Task<TaxReturnCalculation> ComputeAsync(int companyId, string formCode, DateOnly from, DateOnly to, CancellationToken ct) =>
        ComputeAsync(companyId, formCode, from, to, null, ct);

    /// <summary>Valorile manuale ale unei declaratii in lucru (randurile pur declarative, C4.2b), pentru recalcularea ei.</summary>
    public static IReadOnlyDictionary<(string Row, string Column), decimal>? Manual(TaxReturnDto? taxReturn) =>
        taxReturn?.Lines.Where(l => l.IsManual && l.ManualValue is not null)
            .ToDictionary(l => (l.RowCode, l.ColumnCode), l => Money.ParseOptional(l.ManualValue) ?? 0) is { Count: > 0 } manual ? manual : null;

    public async Task<TaxReturnCalculation> ComputeAsync(int companyId, string formCode, DateOnly from, DateOnly to,
        IReadOnlyDictionary<(string Row, string Column), decimal>? manual, CancellationToken ct)
    {
        if (!SupportedForms.Contains(formCode))
        {
            throw new ErpException(ErpErrorKind.Conflict, "FIN_TAX_FORM_VERSION_MISSING", $"Formularul {formCode} nu se calculează încă.");
        }

        if (formCode is "D100" or "D101")
        {
            var sheet = await profitTax.GetAsync(companyId, null, null, to, ct).ConfigureAwait(false)
                ?? throw new ErpException(ErpErrorKind.Conflict, "FIN_PROFIT_TAX_MISSING", "Calculați întâi fișa impozitului pe profit a perioadei.");
            var lines = sheet.Lines.Select((l, i) => new TaxLine(l.RowCode, "VALUE", l.Label, i + 1, Money.ParseOptional(l.Amount) ?? 0)).ToList();
            return new TaxReturnCalculation(new TaxComputation(lines, Money.ParseOptional(sheet.TaxDue) ?? 0, 0), sheet.Hash, null);
        }

        if (formCode == "D406A")
        {
            // D406 active (02.15 M7.6): rezumatul sectiunii de active din Mijloace fixe; fara modulul lor declaratia nu se poate calcula.
            var query = assets.FirstOrDefault()
                ?? throw new ErpException(ErpErrorKind.Conflict, "FIN_TAX_FORM_VERSION_MISSING", "D406 active cere modulul Mijloace fixe.");
            return new TaxReturnCalculation(SaftAssetsComputation.Lines(await query.GetAsync(companyId, from, to, ct).ConfigureAwait(false), out var assetsHash),
                assetsHash, null);
        }

        if (formCode == "D406")
        {
            var summary = await saft.SummaryAsync(companyId, from, to, ct).ConfigureAwait(false);
            return new TaxReturnCalculation(SaftComputation.Lines(summary), summary.Hash, null);
        }

        var (rows, hash) = await store.VatSummaryAsync(companyId, from, to, ct).ConfigureAwait(false);
        if (formCode == "D300")
        {
            // C4.3b: versiunea formularului, soldul de rambursat reportat din D300 depus anterior si pro-rata firmei intra in calcul si in amprenta.
            var mapping = await store.FormMappingAsync(formCode, from, ct).ConfigureAwait(false);
            var carried = await store.CarriedRefundAsync(companyId, from, ct).ConfigureAwait(false);
            var prorata = Money.ParseOptional(await store.SettingAsync(companyId, VatSettings.ProrataSetting, ct).ConfigureAwait(false));
            var fingerprint = carried == 0 && prorata is null ? hash
                : unchecked((hash * 31) + decimal.ToInt32(decimal.Remainder(carried * 100, int.MaxValue)) + (prorata is { } p ? decimal.ToInt32(p * 100) * 17 : 0));
            foreach (var m in (manual ?? new Dictionary<(string Row, string Column), decimal>()).OrderBy(m => m.Key.Row, StringComparer.Ordinal)
                .ThenBy(m => m.Key.Column, StringComparer.Ordinal))
            {
                fingerprint = unchecked((fingerprint * 31) + StringComparer.Ordinal.GetHashCode(m.Key.Row + "/" + m.Key.Column)
                    + decimal.ToInt32(decimal.Remainder(m.Value * 100, int.MaxValue)));
            }

            return new TaxReturnCalculation(D300.Compute(rows, carried, prorata, manual), fingerprint, null, mapping.VersionId);
        }

        var byPartner = await store.VatByPartnerAsync(companyId, from, to, ct).ConfigureAwait(false);
        if (formCode == "D394")
        {
            var series = InvoiceSeriesCheck.Compute(await store.InvoiceNumbersAsync(companyId, from, to, ct).ConfigureAwait(false));
            var d394 = InformativeReturns.ComputeD394(byPartner, series);
            return new TaxReturnCalculation(d394.Summary, hash, d394.Lines, null, series);
        }

        var d390 = InformativeReturns.ComputeD390(byPartner);
        return new TaxReturnCalculation(d390.Summary, hash, d390.Lines);
    }

    /// <summary>Compara randurile calculate ale declaratiei, pe randurile versiunii formularului, cu valorile P300 (RO e-TVA, decizia 5).</summary>
    public static IReadOnlyList<PrecompletedDifference> Compare(IEnumerable<TaxReturnLineDto> lines, TaxFormMapping mapping,
        IReadOnlyDictionary<(string Row, string Column), decimal> precompleted)
    {
        var declared = PrecompletedVatComparison.Declared(lines.Select(l => new TaxLine(l.RowCode, l.ColumnCode, l.Label, 0,
            Money.ParseOptional(l.ManualValue ?? l.CalculatedValue) ?? 0)), mapping);
        return PrecompletedVatComparison.Compare(declared, precompleted);
    }

    /// <summary>Generatorul in flux al formularului (D406), care se ruleaza in fundal (C4.5b); null pentru celelalte formulare.</summary>
    public IStreamingTaxFileGenerator? Streaming(string formCode) => streaming.FirstOrDefault(g => g.FormCode == formCode);

    /// <summary>Scrie si salveaza fisierul final al declaratiei din generatorul formularului (JSON in lipsa lui); D406 se genereaza in fundal.</summary>
    public async Task<string> WriteFileAsync(int companyId, TaxReturnDto taxReturn, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(taxReturn);
        var file = await GenerateAsync(companyId, taxReturn, ct).ConfigureAwait(false);
        await store.SaveFileAsync(companyId, taxReturn.Id, 1, file.FileName, file.Content, userId, ct).ConfigureAwait(false);
        return file.FileName;
    }

    public async Task<TaxFile> GenerateAsync(int companyId, TaxReturnDto taxReturn, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(taxReturn);
        var generator = generators.FirstOrDefault(g => g.FormCode == taxReturn.FormCode);
        if (generator is not null)
        {
            return await generator.GenerateAsync(companyId, taxReturn, ct).ConfigureAwait(false);
        }

        var snapshot = JsonSerializer.SerializeToUtf8Bytes(new { taxReturn.FormCode, taxReturn.PeriodFrom, taxReturn.PeriodTo, taxReturn.AmountDue, taxReturn.AmountRefundable,
            Lines = taxReturn.Lines.Select(l => new { l.RowCode, l.ColumnCode, Value = l.ManualValue ?? l.CalculatedValue }) },
            SnapshotJson);
        return new TaxFile($"{taxReturn.FormCode}_{taxReturn.PeriodFrom:yyyy-MM}.json", snapshot);
    }

    /// <summary>La reinchiderea unei luni (C4-A11): declaratiile „De verificat” ale caror date nu s-au schimbat isi pierd marcajul.</summary>
    public async Task RecheckAsync(int companyId, DateOnly from, DateOnly to, bool reopened, CancellationToken ct)
    {
        var marked = await store.MarkReviewAsync(companyId, from, to, reopened, ct).ConfigureAwait(false);
        if (reopened)
        {
            // C4 5.1: fiecare declaratie depusa a lunii redeschise anunta Contabilul sef (DeclaratieDeVerificat).
            foreach (var r in marked)
            {
                await outbox.EnqueueAsync(new Contracts.Declarations.DeclaratieDeVerificat(r.Id, r.FormCode, r.From, r.To,
                    $"Luna {from:MM.yyyy} a fost redeschisă după depunere.") { CompanyId = companyId }, ct).ConfigureAwait(false);
            }

            return;
        }

        foreach (var r in marked.Where(m => SupportedForms.Contains(m.FormCode)))
        {
            var submitted = await store.GetAsync(companyId, r.Id, ct).ConfigureAwait(false);
            var calculation = await ComputeAsync(companyId, r.FormCode, r.From, r.To, Manual(submitted), ct).ConfigureAwait(false);
            if (calculation.Hash == r.Hash)
            {
                await store.ClearReviewAsync(companyId, r.Id, ct).ConfigureAwait(false);
            }
        }
    }

    public async Task PublishSubmittedAsync(int companyId, TaxReturnState state, string registrationNumber, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(state);
        await outbox.EnqueueAsync(new Contracts.Declarations.DeclaratieDepusa(state.Id, state.FormCode, state.PeriodFrom, state.PeriodTo, registrationNumber,
            state.AmountDue, state.DueDate)
        {
            CompanyId = companyId,
        }, ct).ConfigureAwait(false);
        if (state is { ObligationId: { } obligation, BudgetKind: { } budget, ObligationAmount: { } amount, ObligationDueDate: { } due })
        {
            await outbox.EnqueueAsync(new Contracts.Declarations.ObligatieFiscalaCreata(obligation, state.Id, state.FormCode, state.PeriodFrom, budget, amount, due,
                registrationNumber) { CompanyId = companyId }, ct).ConfigureAwait(false);
        }
    }

    public Task PublishGeneratedAsync(int companyId, TaxReturnDto taxReturn, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(taxReturn);
        return outbox.EnqueueAsync(new Contracts.Declarations.DeclaratieGenerata(taxReturn.Id, taxReturn.FormCode, taxReturn.PeriodFrom, taxReturn.PeriodTo,
            taxReturn.Kind, taxReturn.DueDate) { CompanyId = companyId }, ct);
    }
}

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxView)]
public sealed record GetTaxReturn(int Id) : IQuery<TaxReturnDto>;

/// <summary>Declaratia unui formular pentru perioada care incepe la data data (null daca nu s-a calculat).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxView)]
public sealed record FindTaxReturn(string FormCode, DateOnly PeriodFrom) : IQuery<int?>;

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxView)]
public sealed record GetTaxCalendar(DateOnly From, DateOnly To) : IQuery<IReadOnlyList<TaxCalendarItemDto>>;

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxView)]
public sealed record DownloadTaxReturnFile(int FileId) : IQuery<Settlement.DownloadedFile>;

/// <summary>Descarcarea in flux a unui fisier al declaratiei (C4.5b): fisierele D406 mari nu trec prin memorie si nici prin JSON.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxView)]
public sealed record OpenTaxReturnFile(int FileId) : IQuery<TaxReturnFileStream>;

/// <summary>Genereaza calendarul fiscal al unui an (C4 3.7) din anul financiar si periodicitatea de TVA a firmei.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxPrepare)]
public sealed record GenerateTaxCalendar(int Year) : ICommand<int>;

/// <summary>Calculeaza (sau recalculeaza) ciorna unei declaratii pentru perioada (C4 4.1 pasul 1); randurile calculate nu se editeaza.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxPrepare)]
[Audited("Fin.Tax.Calculate")]
public sealed record CalculateTaxReturn(string FormCode, DateOnly PeriodFrom, DateOnly PeriodTo) : ICommand<int>;

internal sealed class CalculateTaxReturnValidator : AbstractValidator<CalculateTaxReturn>
{
    public CalculateTaxReturnValidator()
    {
        RuleFor(x => x.FormCode).NotEmpty().MaximumLength(10);
        RuleFor(x => x.PeriodTo).GreaterThanOrEqualTo(x => x.PeriodFrom);
    }
}

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxPrepare)]
[Audited("Fin.Tax.Verify")]
public sealed record VerifyTaxReturn(int Id, byte[] RowVersion) : ICommand<byte[]>;

/// <summary>Genereaza fisierul declaratiei (C4 4.1 pasul 4): doar pe lunile inchise (51943) si cu datele neschimbate de la calcul (51944).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxGenerate)]
[Audited("Fin.Tax.Generate")]
public sealed record GenerateTaxReturn(int Id, byte[] RowVersion) : ICommand<byte[]>;

/// <summary>Inregistreaza depunerea (C4 4.1 pasul 5, decizia 1): numarul de inregistrare si, optional, recipisa; obligatia de plata merge in F5.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxSubmit)]
[Audited("Fin.Tax.Submit")]
public sealed record SubmitTaxReturn(int Id, byte[] RowVersion, string RegistrationNumber, string? ReceiptFileName = null, string? ReceiptBase64 = null)
    : ICommand<byte[]>;

internal sealed class SubmitTaxReturnValidator : AbstractValidator<SubmitTaxReturn>
{
    public SubmitTaxReturnValidator()
    {
        RuleFor(x => x.RegistrationNumber).NotEmpty().WithMessage("Scrieți numărul de înregistrare din recipisă.").MaximumLength(50);
        // C4.7b: recipisa incarcata din ecran e un PDF de cel mult 10 MB.
        RuleFor(x => x.ReceiptFileName).Must(n => n is not null && n.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            .When(x => !string.IsNullOrEmpty(x.ReceiptBase64)).WithMessage("Recipisa se încarcă în format PDF.");
        RuleFor(x => x.ReceiptBase64).Must(b => b!.Length <= 14_000_000).When(x => x.ReceiptBase64 is not null)
            .WithMessage("Recipisa are cel mult 10 MB.");
        RuleFor(x => x.ReceiptBase64).Must(b => Base64.IsValid(b)).When(x => !string.IsNullOrWhiteSpace(x.ReceiptBase64))
            .WithMessage("Fișierul recipisei nu e codat Base64.");
    }
}

/// <summary>Preia decontul precompletat P300 (C4 3.4): valorile pe randurile formularului, din SPV prin Integrari sau incarcate de contabil.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxPrepare)]
[Audited("Fin.Tax.Precompleted")]
public sealed record ImportPrecompletedVat(int Id, IReadOnlyList<PrecompletedValue> Rows) : ICommand<IReadOnlyList<TaxComparisonDto>>;

internal sealed class ImportPrecompletedVatValidator : AbstractValidator<ImportPrecompletedVat>
{
    public ImportPrecompletedVatValidator() => RuleForEach(x => x.Rows).Must(r => !string.IsNullOrWhiteSpace(r.RowCode) && Money.TryParse(r.Value, out _))
        .WithMessage("Fiecare rând P300 are cod și valoare cu cel mult două zecimale.");
}

/// <summary>Explica o diferenta fata de P300 (decizia 5); explicatia ramane la recalculare.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxPrepare)]
[Audited("Fin.Tax.Explain")]
public sealed record ExplainTaxDifference(int Id, string RowCode, string ColumnCode, string Explanation) : ICommand<bool>;

internal sealed class ExplainTaxDifferenceValidator : AbstractValidator<ExplainTaxDifference>
{
    public ExplainTaxDifferenceValidator() => RuleFor(x => x.Explanation).NotEmpty().WithMessage("Scrieți explicația diferenței.").MaximumLength(1000);
}

/// <summary>
/// Valoarea unui rand pur declarativ (C4 regula 5, decizia 4; C4.2b): regularizarile cerute de lege, soldul reportat. Randurile calculate nu se
/// editeaza (51945); valoarea cere motiv (51946); fara valoare, randul revine la propunerea calculata. Declaratia se recalculeaza (Ciorna).
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxPrepare)]
[Audited("Fin.Tax.ManualRow")]
public sealed record SetTaxReturnManualValue(int Id, byte[] RowVersion, string RowCode, string ColumnCode, string? Value, string? Reason) : ICommand<byte[]>;

internal sealed class SetTaxReturnManualValueValidator : AbstractValidator<SetTaxReturnManualValue>
{
    public SetTaxReturnManualValueValidator()
    {
        RuleFor(x => x.Value).Must(v => string.IsNullOrWhiteSpace(v) || Money.TryParse(v, out _))
            .WithMessage("Valoarea are cel mult două zecimale.");
        RuleFor(x => x.Reason).NotEmpty().When(x => !string.IsNullOrWhiteSpace(x.Value)).WithMessage("Scrieți motivul valorii introduse manual.")
            .MaximumLength(500);
    }
}

/// <summary>
/// Rectificativa unei declaratii depuse (C4 4.5, regula 6; C4.2b): Kind 2, legata de cea corectata, recalculata din datele de acum, cu
/// diferentele fata de cea depusa. La depunere, declaratia corectata devine Inlocuita.
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxSubmit)]
[Audited("Fin.Tax.Corrective")]
public sealed record CreateCorrectiveTaxReturn(int Id) : ICommand<int>;

internal sealed class TaxReturnHandlers(TaxReturnService service, ITaxReturnStore store, ITaxReturnGenerationStore generations, IAccountingPeriodStore periods,
    ICurrentContext context, IAuditScope audit) :
    IQueryHandler<GetTaxReturn, TaxReturnDto>, IQueryHandler<FindTaxReturn, int?>, IQueryHandler<GetTaxCalendar, IReadOnlyList<TaxCalendarItemDto>>, IQueryHandler<DownloadTaxReturnFile, Settlement.DownloadedFile>,
    IQueryHandler<OpenTaxReturnFile, TaxReturnFileStream>,
    ICommandHandler<GenerateTaxCalendar, int>, ICommandHandler<CalculateTaxReturn, int>, ICommandHandler<VerifyTaxReturn, byte[]>,
    ICommandHandler<GenerateTaxReturn, byte[]>, ICommandHandler<SubmitTaxReturn, byte[]>,
    ICommandHandler<ImportPrecompletedVat, IReadOnlyList<TaxComparisonDto>>, ICommandHandler<ExplainTaxDifference, bool>,
    ICommandHandler<SetTaxReturnManualValue, byte[]>, ICommandHandler<CreateCorrectiveTaxReturn, int>
{
    public async Task<byte[]> Handle(SetTaxReturnManualValue request, CancellationToken cancellationToken)
    {
        var value = string.IsNullOrWhiteSpace(request.Value) ? (decimal?)null : Money.ParseOptional(request.Value);
        await store.SetManualValueAsync(context.CompanyId, request.Id, request.RowVersion, request.RowCode, request.ColumnCode, value, request.Reason?.Trim(),
            context.UserId, cancellationToken).ConfigureAwait(false);
        var current = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw NotFound();
        await RecalculateAsync(current.FormCode, current.PeriodFrom, current.PeriodTo, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.TaxReturn", request.Id, new { request.RowCode, request.ColumnCode, Value = value, request.Reason });
        return (await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false))!.RowVersion;
    }

    public async Task<int> Handle(CreateCorrectiveTaxReturn request, CancellationToken cancellationToken)
    {
        var id = await store.CreateCorrectiveAsync(context.CompanyId, request.Id, context.UserId, cancellationToken).ConfigureAwait(false);
        var corrective = await store.GetAsync(context.CompanyId, id, cancellationToken).ConfigureAwait(false) ?? throw NotFound();
        await RecalculateAsync(corrective.FormCode, corrective.PeriodFrom, corrective.PeriodTo, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.TaxReturn", id, new { CorrectsReturnId = request.Id });
        return id;
    }

    public async Task<IReadOnlyList<TaxComparisonDto>> Handle(ImportPrecompletedVat request, CancellationToken cancellationToken)
    {
        var current = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw NotFound();
        var precompleted = request.Rows.GroupBy(r => (r.RowCode.Trim(), r.ColumnCode.Trim()))
            .ToDictionary(g => g.Key, g => g.Sum(r => Money.ParseOptional(r.Value) ?? 0));
        var mapping = await store.FormMappingAsync(current.FormCode, current.PeriodFrom, cancellationToken).ConfigureAwait(false);
        var rows = TaxReturnService.Compare(current.Lines, mapping, precompleted);
        await store.SaveComparisonAsync(context.CompanyId, request.Id, rows, true, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.TaxReturn", request.Id, new { Rows = request.Rows.Count, Over = rows.Count(r => r.IsOverThreshold) });
        return (await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false))!.Comparison;
    }

    public async Task<bool> Handle(ExplainTaxDifference request, CancellationToken cancellationToken)
    {
        await store.ExplainAsync(context.CompanyId, request.Id, request.RowCode, request.ColumnCode, request.Explanation.Trim(), context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Fin.TaxReturn", request.Id, new { request.RowCode, request.ColumnCode });
        return true;
    }

    public async Task<TaxReturnDto> Handle(GetTaxReturn request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw NotFound();

    public Task<int?> Handle(FindTaxReturn request, CancellationToken cancellationToken) =>
        store.FindAsync(context.CompanyId, request.FormCode, request.PeriodFrom, cancellationToken);

    public Task<IReadOnlyList<TaxCalendarItemDto>> Handle(GetTaxCalendar request, CancellationToken cancellationToken) =>
        store.CalendarAsync(context.CompanyId, request.From, request.To, cancellationToken);

    public async Task<Settlement.DownloadedFile> Handle(DownloadTaxReturnFile request, CancellationToken cancellationToken)
    {
        var f = await store.GetFileAsync(context.CompanyId, request.FileId, cancellationToken).ConfigureAwait(false) ?? throw NotFound();
        return new Settlement.DownloadedFile(f.FileName, ContentType(f.FileName), f.Content);
    }

    public async Task<TaxReturnFileStream> Handle(OpenTaxReturnFile request, CancellationToken cancellationToken)
    {
        var f = await store.OpenFileAsync(context.CompanyId, request.FileId, cancellationToken).ConfigureAwait(false) ?? throw NotFound();
        return new TaxReturnFileStream(f.FileName, ContentType(f.FileName), f.Content);
    }

    private static string ContentType(string fileName) =>
        fileName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ? "application/xml"
            : fileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? "application/pdf" : "application/json";

    public async Task<int> Handle(GenerateTaxCalendar request, CancellationToken cancellationToken)
    {
        var year = (await periods.ListAsync(context.CompanyId, cancellationToken).ConfigureAwait(false)).SingleOrDefault(y => y.Year == request.Year)
            ?? throw new ErpException(ErpErrorKind.NotFound, "FIN_PERIOD_NOT_FOUND", "Anul financiar nu există.");
        var items = TaxCalendar.ForYear(year.StartDate, year.EndDate, year.VatPeriodicity);
        await store.SaveCalendarAsync(context.CompanyId, items, cancellationToken).ConfigureAwait(false);
        return items.Count;
    }

    public async Task<int> Handle(CalculateTaxReturn request, CancellationToken cancellationToken)
    {
        var (id, computation) = await RecalculateAsync(request.FormCode, request.PeriodFrom, request.PeriodTo, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.TaxReturn", id, new { request.FormCode, request.PeriodFrom, computation.AmountDue, computation.AmountRefundable });
        return id;
    }

    /// <summary>
    /// Calculul declaratiei in lucru a perioadei (initiala sau rectificativa, C4.2b), cu valorile manuale ale randurilor declarative, apoi
    /// comparatia cu P300 refacuta. Fara declaratie in lucru, o perioada depusa cere rectificativa (51947).
    /// </summary>
    private async Task<(int Id, TaxComputation Computation)> RecalculateAsync(string formCode, DateOnly periodFrom, DateOnly periodTo, CancellationToken cancellationToken)
    {
        var existing = await store.FindAsync(context.CompanyId, formCode, periodFrom, cancellationToken).ConfigureAwait(false) is { } existingId
            ? await store.GetAsync(context.CompanyId, existingId, cancellationToken).ConfigureAwait(false) : null;
        var manual = existing is { Status: < 4 } ? TaxReturnService.Manual(existing) : null;
        var calculation = await service.ComputeAsync(context.CompanyId, formCode, periodFrom, periodTo, manual, cancellationToken).ConfigureAwait(false);
        var (computation, hash) = (calculation.Computation, calculation.Hash);
        var due = (await store.CalendarAsync(context.CompanyId, periodTo, periodTo.AddYears(1), cancellationToken).ConfigureAwait(false))
            .FirstOrDefault(c => c.FormCode == formCode && c.PeriodFrom == periodFrom)?.DueDate;
        var id = await store.SaveAsync(context.CompanyId, formCode, periodFrom, periodTo, due, computation, hash, context.UserId,
            calculation.FormVersionId, cancellationToken).ConfigureAwait(false);
        if (calculation.PartnerLines is { } partnerLines)
        {
            await store.SavePartnerLinesAsync(context.CompanyId, id, partnerLines, calculation.Series, cancellationToken).ConfigureAwait(false);
        }

        var saved = await store.GetAsync(context.CompanyId, id, cancellationToken).ConfigureAwait(false);
        if (saved is { PrecompletedAt: not null })
        {
            var precompleted = saved.Comparison.ToDictionary(c => (c.RowCode, c.ColumnCode), c => Money.ParseOptional(c.Precompleted) ?? 0);
            var mapping = await store.FormMappingAsync(saved.FormCode, saved.PeriodFrom, cancellationToken).ConfigureAwait(false);
            await store.SaveComparisonAsync(context.CompanyId, id, TaxReturnService.Compare(saved.Lines, mapping, precompleted).Where(r => r.Precompleted != 0 || r.Declared != 0)
                .ToList(), false, context.UserId, cancellationToken).ConfigureAwait(false);
        }

        return (id, computation);
    }

    public async Task<byte[]> Handle(VerifyTaxReturn request, CancellationToken cancellationToken) =>
        (await store.TransitionAsync(context.CompanyId, request.Id, request.RowVersion, "Verify", null, null, context.UserId, cancellationToken).ConfigureAwait(false))
        .RowVersion;

    public async Task<byte[]> Handle(GenerateTaxReturn request, CancellationToken cancellationToken)
    {
        var current = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw NotFound();
        var hash = (await service.ComputeAsync(context.CompanyId, current.FormCode, current.PeriodFrom, current.PeriodTo, TaxReturnService.Manual(current),
            cancellationToken).ConfigureAwait(false)).Hash;
        if (service.Streaming(current.FormCode) is { } streaming)
        {
            // D406 (C4 4.3 pasul 2; C4.5b): verificarile blocante acum, fisierul in fundal (jobul din Worker), cu progresul pe declaratie.
            await streaming.CheckAsync(context.CompanyId, current, cancellationToken).ConfigureAwait(false);
            var generation = await generations.QueueAsync(context.CompanyId, request.Id, request.RowVersion, hash, context.UserId, cancellationToken)
                .ConfigureAwait(false);
            audit.Describe("Fin.TaxReturn", request.Id, new { GenerationId = generation });
            return current.RowVersion;
        }

        var state = await store.TransitionAsync(context.CompanyId, request.Id, request.RowVersion, "Generate", hash, null, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        var fileName = await service.WriteFileAsync(context.CompanyId, current, context.UserId, cancellationToken).ConfigureAwait(false);
        await service.PublishGeneratedAsync(context.CompanyId, current, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.TaxReturn", request.Id, new { FileName = fileName });
        return state.RowVersion;
    }

    public async Task<byte[]> Handle(SubmitTaxReturn request, CancellationToken cancellationToken)
    {
        var state = await store.TransitionAsync(context.CompanyId, request.Id, request.RowVersion, "Submit", null, request.RegistrationNumber.Trim(), context.UserId,
            cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(request.ReceiptBase64))
        {
            await store.SaveFileAsync(context.CompanyId, request.Id, 4, request.ReceiptFileName ?? "recipisa.pdf", Convert.FromBase64String(request.ReceiptBase64),
                context.UserId, cancellationToken).ConfigureAwait(false);
        }

        await service.PublishSubmittedAsync(context.CompanyId, state, request.RegistrationNumber.Trim(), cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.TaxReturn", request.Id, new { request.RegistrationNumber });
        return state.RowVersion;
    }

    private static ErpException NotFound() => new(ErpErrorKind.NotFound, "FIN_TAX_RETURN_NOT_FOUND", "Declarația nu există.");
}
