using System.Globalization;
using Erp.Core.Contracts;
using Erp.Sales.Contracts;
using MediatR;

namespace Erp.Sales.Application.Invoices;

// Vanzari V5.2 (02.03, V5 3.5, 4.2, decizia 4): facturarea in masa a avizelor validate si nefacturate, grupate pe client, platitor, moneda si luna dupa
// gruparea clientului; previzualizarea cu problemele si cu avizele ramase pe dinafara; generarea si validarea fiecarei facturi in tranzactia ei (o eroare nu
// opreste restul), cu rularea si rezultatul pe factura.

/// <summary>Filtrele rularii: avizele pana la data data, optional pe gestiune, agent, zona sau client.</summary>
public sealed record MassInvoicingFilter(DateOnly UpTo, int? WarehouseId = null, int? SalesAgentId = null, int? SalesZoneId = null, int? PartnerId = null);

/// <summary>Un aviz candidat (sales.usp_MassInvoicing_Candidates): restul de facturat, gruparea clientului si datele pentru probleme.</summary>
public sealed record MassInvoicingCandidate(long DeliveryNoteId, string? Number, DateOnly DocDate, int PartnerId, string PartnerName, int? PayerPartnerId,
    string CurrencyCode, long? SalesOrderId, InvoiceGrouping Grouping, string? SplitDays, string? FiscalCode, byte PartnerType, bool Delivered,
    bool PodRequired, bool HasInvoiceEmail, decimal OpenAmount);

/// <summary>O factura propusa: grupul, avizele, valoarea (cu TVA, in moneda avizelor) si problemele (nu opresc rularea; validarea le poate refuza).</summary>
public sealed record MassInvoicingProposal(string GroupKey, int PartnerId, string PartnerName, string CurrencyCode, DateOnly PeriodEnd, IReadOnlyList<long> NoteIds,
    IReadOnlyList<string> NoteNumbers, decimal Amount, IReadOnlyList<string> Issues);

/// <summary>Un aviz care nu se factureaza acum si motivul.</summary>
public sealed record MassInvoicingExcluded(long DeliveryNoteId, string? Number, string PartnerName, string Reason);

public sealed record MassInvoicingPreview(IReadOnlyList<MassInvoicingProposal> Proposals, IReadOnlyList<MassInvoicingExcluded> Excluded)
{
    public decimal TotalAmount => Proposals.Sum(p => p.Amount);
}

public enum MassInvoicingItemStatus : byte
{
    Planned = 1,
    Created = 2,
    Validated = 3,
    Failed = 5,
}

public sealed record MassInvoicingRunItemDto(long Id, int Seq, string GroupKey, int PartnerId, string PartnerName, string CurrencyCode, int NoteCount,
    decimal Amount, long? InvoiceId, string? InvoiceNumber, MassInvoicingItemStatus Status, string? ErrorCode, string? ErrorMessage);

public sealed record MassInvoicingRunDto(long Id, DateOnly UpToDate, string? Filters, bool AutoValidate, bool IsAutomatic, bool IsFinished, int InvoiceCount,
    int FailedCount, decimal TotalAmountRon, DateTime StartedAt, string StartedByName, DateTime? FinishedAt, IReadOnlyList<MassInvoicingRunItemDto> Items);

/// <summary>Starea unei facturi propuse a rularii, cum o citeste generarea.</summary>
public sealed record MassInvoicingItemState(long Id, long RunId, MassInvoicingItemStatus Status, IReadOnlyList<long> NoteIds, bool AutoValidate, long? InvoiceId);

/// <summary>Rularea pornita: facturile propuse, in ordine.</summary>
public sealed record MassInvoicingRunStarted(long RunId, IReadOnlyList<long> ItemIds);

/// <summary>Accesul la date al facturarii in masa (sales.usp_MassInvoicing_*).</summary>
public interface IMassInvoicingStore
{
    Task<IReadOnlyList<MassInvoicingCandidate>> CandidatesAsync(int companyId, MassInvoicingFilter filter, int userId, DateOnly today, CancellationToken ct);

    /// <summary>Fara autoValidate, rularea ia setarea firmei (MassInvoicingAutoValidate).</summary>
    Task<MassInvoicingRunStarted> StartAsync(int companyId, MassInvoicingFilter filter, bool? autoValidate, bool isAutomatic,
        IReadOnlyList<MassInvoicingProposal> proposals, int userId, CancellationToken ct);

    Task<MassInvoicingItemState?> GetItemAsync(int companyId, long itemId, CancellationToken ct);

    Task SetItemAsync(int companyId, long itemId, MassInvoicingItemStatus status, long? invoiceId, string? errorCode, string? errorMessage, CancellationToken ct);

    /// <summary>Incheie rularea: numara facturile create si esuate si totalul lor in lei.</summary>
    Task FinishAsync(int companyId, long runId, CancellationToken ct);

    Task<IReadOnlyList<MassInvoicingRunDto>> ListAsync(int companyId, CancellationToken ct);

    Task<MassInvoicingRunDto?> GetAsync(int companyId, long runId, CancellationToken ct);
}

/// <summary>
/// Gruparea avizelor in facturi (V5 3.5 pasul 2, regula 2): pe client, platitor, moneda si luna, apoi dupa gruparea clientului (pe aviz, pe comanda, pe zi,
/// pe saptamana, pe luna cu decadele clientului); saptamana si decada se taie la granita lunii. Un grup se factureaza dupa incheierea perioadei lui (sfarsitul
/// saptamanii, al decadei, al lunii) pana la data rularii. Avizele fara confirmarea livrarii ceruta de setari raman pe dinafara (52367).
/// </summary>
public static class MassInvoicingPlanner
{
    public static MassInvoicingPreview Plan(IReadOnlyList<MassInvoicingCandidate> candidates, DateOnly upTo,
        IReadOnlySet<int>? partnersWithAdvances = null)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        var excluded = new List<MassInvoicingExcluded>();
        var ready = new List<(MassInvoicingCandidate Note, string Key, DateOnly End)>();
        foreach (var c in candidates.Where(c => c.OpenAmount != 0m).OrderBy(c => c.DocDate).ThenBy(c => c.DeliveryNoteId))
        {
            if (c.PodRequired && !c.Delivered)
            {
                excluded.Add(new MassInvoicingExcluded(c.DeliveryNoteId, c.Number, c.PartnerName, "Livrarea nu e confirmată, iar setările cer confirmarea înainte de facturare."));
                continue;
            }

            var (bucket, end) = Bucket(c);
            if (end > upTo)
            {
                excluded.Add(new MassInvoicingExcluded(c.DeliveryNoteId, c.Number, c.PartnerName,
                    string.Create(CultureInfo.InvariantCulture, $"Perioada de grupare a clientului se încheie pe {end:dd.MM.yyyy}, după {upTo:dd.MM.yyyy}.")));
                continue;
            }

            var key = string.Create(CultureInfo.InvariantCulture, $"{c.PartnerId}|{c.PayerPartnerId}|{c.CurrencyCode}|{c.DocDate:yyyy-MM}|{bucket}");
            ready.Add((c, key, end));
        }

        var proposals = ready.GroupBy(r => r.Key).Select(g =>
        {
            var first = g.First().Note;
            var issues = new List<string>();
            if (first.PartnerType != 4 && string.IsNullOrWhiteSpace(first.FiscalCode))
            {
                issues.Add("Clientul nu are cod fiscal; validarea va refuza factura.");
            }

            if (!first.HasInvoiceEmail)
            {
                issues.Add("Clientul nu are adresă de email pentru facturi.");
            }

            if (partnersWithAdvances?.Contains(first.PartnerId) == true)
            {
                issues.Add("Clientul are avansuri neregularizate; regularizați-le pe factură înainte de validare.");
            }

            return new MassInvoicingProposal(g.Key, first.PartnerId, first.PartnerName, first.CurrencyCode, g.Max(r => r.End), [.. g.Select(r => r.Note.DeliveryNoteId)],
                [.. g.Select(r => r.Note.Number ?? string.Empty)], g.Sum(r => r.Note.OpenAmount), issues);
        }).OrderBy(p => p.PartnerName, StringComparer.Ordinal).ThenBy(p => p.PeriodEnd).ToList();
        return new MassInvoicingPreview(proposals, excluded);
    }

    /// <summary>Cheia gruparii si sfarsitul perioadei ei, taiat la sfarsitul lunii avizului.</summary>
    public static (string Bucket, DateOnly End) Bucket(MassInvoicingCandidate note)
    {
        ArgumentNullException.ThrowIfNull(note);
        var d = note.DocDate;
        var monthEnd = new DateOnly(d.Year, d.Month, DateTime.DaysInMonth(d.Year, d.Month));
        switch (note.Grouping)
        {
            case InvoiceGrouping.PerOrder:
                return (note.SalesOrderId is { } o ? $"O{o}" : $"N{note.DeliveryNoteId}", d);
            case InvoiceGrouping.Daily:
                return (string.Create(CultureInfo.InvariantCulture, $"D{d:yyyyMMdd}"), d);
            case InvoiceGrouping.Weekly:
            {
                var monday = d.AddDays(-(((int)d.DayOfWeek + 6) % 7));
                var sunday = monday.AddDays(6);
                return (string.Create(CultureInfo.InvariantCulture, $"W{monday:yyyyMMdd}"), sunday < monthEnd ? sunday : monthEnd);
            }

            case InvoiceGrouping.Monthly:
            {
                var end = monthEnd;
                foreach (var split in SplitDays(note.SplitDays))
                {
                    if (d.Day <= split && split < monthEnd.Day)
                    {
                        end = new DateOnly(d.Year, d.Month, split);
                        break;
                    }
                }

                return (string.Create(CultureInfo.InvariantCulture, $"M{end:yyyyMMdd}"), end);
            }

            default:
                return ($"N{note.DeliveryNoteId}", d);
        }
    }

    /// <summary>Zilele de taiere ale lunii („10,20”), crescator, intre 1 si 27.</summary>
    public static IReadOnlyList<int> SplitDays(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? []
            : [.. value.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)
                .Select(v => int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0)
                .Where(n => n is >= 1 and <= 27).Distinct().Order()];
}

// ---------- Cereri ----------

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceMass)]
public sealed record PreviewMassInvoicing(MassInvoicingFilter Filter) : IQuery<MassInvoicingPreview>;

/// <summary>Porneste rularea: refacerea propunerii si salvarea facturilor propuse (cele alese prin GroupKeys sau toate).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceMass)]
[Audited("Sales.MassInvoicing.Start")]
public sealed record StartMassInvoicingRun(MassInvoicingFilter Filter, IReadOnlyList<string>? GroupKeys, bool? AutoValidate, bool IsAutomatic = false)
    : ICommand<MassInvoicingRunStarted>;

/// <summary>Creeaza (si, daca rularea cere, valideaza) factura unei propuneri, intr-o singura tranzactie.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceMass)]
[Audited("Sales.MassInvoicing.Item")]
public sealed record RunMassInvoicingItem(long ItemId) : ICommand<MassInvoicingItemStatus>;

/// <summary>Noteaza eroarea unei propuneri (dupa ce tranzactia ei s-a anulat).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceMass)]
public sealed record FailMassInvoicingItem(long ItemId, string ErrorCode, string ErrorMessage) : ICommand<bool>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceMass)]
public sealed record FinishMassInvoicingRun(long RunId) : ICommand<MassInvoicingRunDto>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceView)]
public sealed record GetMassInvoicingRuns : IQuery<IReadOnlyList<MassInvoicingRunDto>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceView)]
public sealed record GetMassInvoicingRun(long Id) : IQuery<MassInvoicingRunDto>;

public sealed class MassInvoicingPreviewer(IMassInvoicingStore store, ISalesInvoiceQueries invoices, ICurrentContext context, TimeProvider time)
{
    public async Task<MassInvoicingPreview> PreviewAsync(MassInvoicingFilter filter, CancellationToken ct)
    {
        var candidates = await store.CandidatesAsync(context.CompanyId, filter, context.UserId, SalesDays.Today(time), ct).ConfigureAwait(false);
        var withAdvances = new HashSet<int>();
        foreach (var partnerId in candidates.Select(c => c.PartnerId).Distinct())
        {
            if ((await invoices.GetOpenAdvancesAsync(context.CompanyId, partnerId, ct).ConfigureAwait(false)).Count > 0)
            {
                withAdvances.Add(partnerId);
            }
        }

        return MassInvoicingPlanner.Plan(candidates, filter.UpTo, withAdvances);
    }
}

internal sealed class PreviewMassInvoicingHandler(MassInvoicingPreviewer previewer) : IQueryHandler<PreviewMassInvoicing, MassInvoicingPreview>
{
    public Task<MassInvoicingPreview> Handle(PreviewMassInvoicing request, CancellationToken cancellationToken) =>
        previewer.PreviewAsync(request.Filter, cancellationToken);
}

internal sealed class StartMassInvoicingRunHandler(MassInvoicingPreviewer previewer, IMassInvoicingStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<StartMassInvoicingRun, MassInvoicingRunStarted>
{
    public async Task<MassInvoicingRunStarted> Handle(StartMassInvoicingRun request, CancellationToken cancellationToken)
    {
        var preview = await previewer.PreviewAsync(request.Filter, cancellationToken).ConfigureAwait(false);
        var keys = request.GroupKeys?.ToHashSet(StringComparer.Ordinal);
        var chosen = preview.Proposals.Where(p => keys is null || keys.Contains(p.GroupKey)).ToList();
        var started = await store.StartAsync(context.CompanyId, request.Filter, request.AutoValidate, request.IsAutomatic, chosen, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Sales.MassInvoicingRun", started.RunId, new { request.Filter.UpTo, Invoices = chosen.Count, request.AutoValidate });
        return started;
    }
}

internal sealed class RunMassInvoicingItemHandler(IMassInvoicingStore store, IInvoiceStore invoices, ITransactionTypeService transactions,
    IRequestHandler<GenerateInvoice, SalesDocumentSaved> generate, IRequestHandler<ValidateInvoice, InvoiceState> validate, ICurrentContext context,
    TimeProvider time) : ICommandHandler<RunMassInvoicingItem, MassInvoicingItemStatus>
{
    public async Task<MassInvoicingItemStatus> Handle(RunMassInvoicingItem request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var item = await store.GetItemAsync(companyId, request.ItemId, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Propunerea de factură nu există în firmă.");
        if (item.Status != MassInvoicingItemStatus.Planned)
        {
            return item.Status;
        }

        // Liniile avizelor cu rest de facturat, alese pe linie (asistentul comun cere alegeri pe linie, cu cantitate).
        var sources = await invoices.GetDeliverySourcesAsync(companyId, item.NoteIds, [], null, cancellationToken).ConfigureAwait(false);
        var picks = sources.Where(s => s.OpenQtyBase > 0m)
            .Select(s => new GenerationPick(SalesDocumentTypes.DeliveryNote, s.DeliveryNoteId, s.LineId, s.OpenQtyBase, null, null)).ToList();
        if (picks.Count == 0)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_INV_SOURCE_INVOICED", "Avizele propunerii au fost facturate între timp.");
        }

        var transaction = await InvoiceTransactions.ChooseAsync(transactions, companyId, InvoiceBuilder.FromDeliveryNotesBehavior, null, cancellationToken)
            .ConfigureAwait(false);
        var saved = await generate.Handle(new GenerateInvoice(transaction.Id, picks, SalesDays.Today(time)), cancellationToken).ConfigureAwait(false);
        var status = MassInvoicingItemStatus.Created;
        if (item.AutoValidate && context.HasPermission(SalesPermissions.InvoiceValidate))
        {
            await validate.Handle(new ValidateInvoice(saved.Id, saved.RowVersion), cancellationToken).ConfigureAwait(false);
            status = MassInvoicingItemStatus.Validated;
        }

        await store.SetItemAsync(companyId, item.Id, status, saved.Id, null, null, cancellationToken).ConfigureAwait(false);
        return status;
    }
}

internal sealed class FailMassInvoicingItemHandler(IMassInvoicingStore store, ICurrentContext context) : ICommandHandler<FailMassInvoicingItem, bool>
{
    public async Task<bool> Handle(FailMassInvoicingItem request, CancellationToken cancellationToken)
    {
        var message = request.ErrorMessage.Length > 500 ? request.ErrorMessage[..500] : request.ErrorMessage;
        await store.SetItemAsync(context.CompanyId, request.ItemId, MassInvoicingItemStatus.Failed, null, request.ErrorCode, message, cancellationToken)
            .ConfigureAwait(false);
        return true;
    }
}

internal sealed class FinishMassInvoicingRunHandler(IMassInvoicingStore store, ICurrentContext context) : ICommandHandler<FinishMassInvoicingRun, MassInvoicingRunDto>
{
    public async Task<MassInvoicingRunDto> Handle(FinishMassInvoicingRun request, CancellationToken cancellationToken)
    {
        await store.FinishAsync(context.CompanyId, request.RunId, cancellationToken).ConfigureAwait(false);
        return await store.GetAsync(context.CompanyId, request.RunId, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Rularea nu există în firmă.");
    }
}

internal sealed class GetMassInvoicingRunsHandler(IMassInvoicingStore store, ICurrentContext context) : IQueryHandler<GetMassInvoicingRuns, IReadOnlyList<MassInvoicingRunDto>>
{
    public Task<IReadOnlyList<MassInvoicingRunDto>> Handle(GetMassInvoicingRuns request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, cancellationToken);
}

internal sealed class GetMassInvoicingRunHandler(IMassInvoicingStore store, ICurrentContext context) : IQueryHandler<GetMassInvoicingRun, MassInvoicingRunDto>
{
    public async Task<MassInvoicingRunDto> Handle(GetMassInvoicingRun request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
        ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Rularea nu există în firmă.");
}

/// <summary>
/// Rularea facturarii in masa (V5 3.5 pasii 4–5): pornirea, apoi fiecare factura in tranzactia ei (RunMassInvoicingItem); o eroare se noteaza pe propunere si
/// rularea continua; numerele se dau in ordinea validarii. Folosita de ecran si de jobul de seara.
/// </summary>
public sealed class MassInvoicingRunner(ISender sender)
{
    public async Task<MassInvoicingRunDto> RunAsync(MassInvoicingFilter filter, IReadOnlyList<string>? groupKeys, bool? autoValidate, bool isAutomatic,
        CancellationToken ct)
    {
        var started = await sender.Send(new StartMassInvoicingRun(filter, groupKeys, autoValidate, isAutomatic), ct).ConfigureAwait(false);
        foreach (var itemId in started.ItemIds)
        {
            try
            {
                await sender.Send(new RunMassInvoicingItem(itemId), ct).ConfigureAwait(false);
            }
            catch (ErpValidationException ex)
            {
                await sender.Send(new FailMassInvoicingItem(itemId, "VALIDATION_FAILED", string.Join(" ", ex.Errors.SelectMany(e => e.Value))), ct)
                    .ConfigureAwait(false);
            }
            catch (ErpException ex)
            {
                await sender.Send(new FailMassInvoicingItem(itemId, ex.Code, ex.Message), ct).ConfigureAwait(false);
            }
        }

        return await sender.Send(new FinishMassInvoicingRun(started.RunId), ct).ConfigureAwait(false);
    }
}
