using System.Text;
using Erp.Core.Contracts;
using Erp.Sales.Application.Catalog;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Imports;

// Vanzari V3.3 (02.03, V3 3.10, 4.5): importul comenzilor (Excel, CSV cu profil, EDIFACT ORDERS, UBL Order) in comenzi CV-IMP in ciorna, potrivirea
// liniilor cu catalogul clientului (V1 4.4), dublurile, confirmarea automata si rezolvarea liniilor nepotrivite.

public enum ImportMessageStatus : byte
{
    Created = 1,
    Confirmed = 2,
    Duplicate = 3,
    Error = 4,
}

public enum ImportLineStatus : byte
{
    Certain = 1,
    Probable = 2,
    NoMatch = 3,
    NotListed = 4,
    Ignored = 5,
}

/// <summary>
/// Importa un fisier de comenzi (V3 3.10): fiecare mesaj devine o comanda CV-IMP in ciorna, clientul dupa GLN-ul punctului de livrare, CUI sau GLN-ul
/// cumparatorului (sau clientul profilului), liniile dupa cei 6 pasi din V1 4.4. Referinta deja folosita de client face mesajul dublura (fara comanda,
/// 52208). Cu ImportAutoConfirm, comenzile cu toate liniile sigure si fara diferente de pret peste ImportPriceTolerancePct se confirma.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderImport)]
[Audited("Sales.Order.Import")]
public sealed record ImportSalesOrders(OrderImportFormat Format, int? ProfileId, string FileName, byte[] Content) : ICommand<OrderImportResult>;

/// <summary>
/// Rezolva o linie importata a unei comenzi in ciorna: confirma articolul (si UM-ul) sau o ignora. Cu Learn, codul si denumirea clientului intra in
/// catalogul lui (sursa import). Comanda se reface (linia schimbata, adaugata sau scoasa) si se poate confirma cand nu mai are linii nerezolvate.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderImport)]
[Audited("Sales.Order.ResolveImportLine")]
public sealed record ResolveImportLine(long ImportLineId, bool Ignore, int? ItemVariantId, int? UomId, bool Learn) : ICommand<OrderImportMessageDto>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderImport)]
public sealed record GetSalesOrderImports(DateOnly? From) : IQuery<IReadOnlyList<OrderImportRow>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderImport)]
public sealed record GetSalesOrderImport(long Id) : IQuery<OrderImportDetail>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderImport)]
public sealed record GetOrderImportProfiles : IQuery<IReadOnlyList<OrderImportProfileDto>>;

/// <summary>Profilul CSV (V3 3.10): coloanele campurilor (JSON, numerotate de la 1), separatorul, antetul, zecimalele si formatul datei.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.SettingsManage)]
[Audited("Sales.OrderImportProfile.Save")]
public sealed record SaveOrderImportProfile(int? Id, string Code, string Name, int? PartnerId, string Delimiter, bool HasHeader, string DecimalSeparator,
    string DateFormat, string ColumnsJson, bool IsActive, byte[]? RowVersion) : ICommand<SalesSaved>;

public sealed record OrderImportResult(long ImportId, int Messages, int Orders, int Confirmed, int Duplicates, int Errors, int UnresolvedLines,
    IReadOnlyList<string> Warnings);

public sealed record OrderImportRow(long Id, OrderImportFormat Format, string FileName, DateTime ImportedAt, string ImportedByName, int Messages, int Orders,
    int Confirmed, int Duplicates, int Errors, int Unresolved);

public sealed record OrderImportLineDto(long Id, long MessageId, short LineNo, string? OurCode, string? Gtin, string? CustomerCode, string? Name, string? UomCode,
    decimal Qty, decimal? UnitPrice, DateOnly? RequestedDate, int? ItemVariantId, string? VariantCode, int? UomId, ImportLineStatus MatchStatus,
    CustomerMatchStep? MatchStep, decimal? PriceDiffPct, long? OrderLineId, DateTime? ResolvedAt);

public sealed record OrderImportMessageDto(long Id, short MessageNo, string? CustomerOrderRef, DateOnly? CustomerOrderDate, string? BuyerFiscalCode,
    string? BuyerGln, string? DeliveryGln, int? PartnerId, string? PartnerName, int? DeliveryPointId, DateOnly? RequestedDate, long? SalesOrderId,
    string? SalesOrderNumber, SalesOrderStatus? SalesOrderStatus, ImportMessageStatus Status, string? ErrorText, IReadOnlyList<OrderImportLineDto> Lines);

public sealed record OrderImportDetail(long Id, OrderImportFormat Format, int? ProfileId, string FileName, DateTime ImportedAt, string ImportedByName,
    IReadOnlyList<OrderImportMessageDto> Messages);

public sealed record OrderImportProfileDto(int Id, string Code, string Name, int? PartnerId, string? PartnerName, string Delimiter, bool HasHeader,
    string DecimalSeparator, string DateFormat, string ColumnsJson, bool IsActive, byte[] RowVersion);

// ---------- Ce scrie aplicatia ----------

public sealed record ImportLineWrite(short LineNo, string? OurCode, string? Gtin, string? CustomerCode, string? Name, string? UomCode, decimal Qty,
    decimal? UnitPrice, DateOnly? RequestedDate, int? ItemVariantId, int? UomId, ImportLineStatus MatchStatus, CustomerMatchStep? MatchStep);

public sealed record ImportMessageWrite(short MessageNo, string? CustomerOrderRef, DateOnly? CustomerOrderDate, string? BuyerFiscalCode, string? BuyerGln,
    string? DeliveryGln, int? PartnerId, int? DeliveryPointId, DateOnly? RequestedDate, ImportMessageStatus Status, string? ErrorText,
    IReadOnlyList<ImportLineWrite> Lines);

/// <summary>Legatura liniei de import cu linia comenzii (numarul ei) si rezolvarea: starea, varianta, UM-ul, diferenta de pret.</summary>
public sealed record ImportLineAttach(long ImportLineId, short? OrderLineNo, ImportLineStatus? MatchStatus, int? ItemVariantId, int? UomId, decimal? PriceDiffPct);

public interface IOrderImportStore
{
    Task<(int? PartnerId, int? DeliveryPointId)> FindCustomerAsync(int companyId, string? fiscalCode, string? buyerGln, string? deliveryGln, CancellationToken ct);

    Task<IReadOnlySet<int>> NotListedAsync(int companyId, int partnerId, DateOnly date, IReadOnlyCollection<int> variantIds, CancellationToken ct);

    /// <summary>Scrie importul; intoarce id-ul lui, mesajele (MessageNo → Id) si liniile ((MessageId, LineNo) → Id).</summary>
    Task<(long ImportId, IReadOnlyDictionary<short, long> Messages, IReadOnlyDictionary<(long MessageId, short LineNo), long> Lines)> SaveAsync(int companyId,
        OrderImportFormat format, int? profileId, string fileName, IReadOnlyList<ImportMessageWrite> messages, int userId, CancellationToken ct);

    Task AttachAsync(int companyId, long messageId, long? salesOrderId, ImportMessageStatus? status, IReadOnlyList<ImportLineAttach>? lines, int userId,
        CancellationToken ct);

    Task<OrderImportDetail?> GetAsync(int companyId, long? id, long? messageId, CancellationToken ct);

    Task<IReadOnlyList<OrderImportRow>> ListAsync(int companyId, DateOnly? from, CancellationToken ct);

    Task<IReadOnlyList<OrderImportProfileDto>> ListProfilesAsync(int companyId, int? id, CancellationToken ct);

    Task<SalesSaved> SaveProfileAsync(int companyId, SaveOrderImportProfile profile, int userId, CancellationToken ct);

    /// <summary>Mesajul liniei de import (pentru rezolvare), din firma data.</summary>
    Task<long?> MessageOfLineAsync(int companyId, long importLineId, CancellationToken ct);
}

/// <summary>Citirea fisierului in mesaje: CSV, UBL si EDIFACT in aplicatie, Excel in infrastructura (ClosedXML).</summary>
public interface IOrderFileReader
{
    IReadOnlyList<ImportedOrder> Read(OrderImportFormat format, byte[] content, ImportColumns? profile);
}

public sealed class ImportSalesOrdersValidator : AbstractValidator<ImportSalesOrders>
{
    public ImportSalesOrdersValidator()
    {
        RuleFor(x => x.FileName).NotEmpty().MaximumLength(260);
        RuleFor(x => x.Content).NotEmpty().Must(c => c.Length <= 10 * 1024 * 1024).WithMessage("Fișierul depășește 10 MB.");
        RuleFor(x => x.ProfileId).NotNull().When(x => x.Format == OrderImportFormat.Csv).WithMessage("Importul CSV cere un profil de coloane.");
    }
}

public sealed class ResolveImportLineValidator : AbstractValidator<ResolveImportLine>
{
    public ResolveImportLineValidator()
    {
        RuleFor(x => x.ItemVariantId).NotNull().When(x => !x.Ignore).WithMessage("Alegeți articolul liniei sau ignorați-o.");
    }
}

public sealed class SaveOrderImportProfileValidator : AbstractValidator<SaveOrderImportProfile>
{
    public SaveOrderImportProfileValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(20);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Delimiter).NotEmpty().Length(1);
        RuleFor(x => x.DecimalSeparator).Must(s => s is "," or ".").WithMessage("Separatorul zecimal este virgula sau punctul.");
        RuleFor(x => x.DateFormat).NotEmpty().MaximumLength(20);
        RuleFor(x => x.ColumnsJson).NotEmpty();
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null);
    }
}

/// <summary>Comanda CV-IMP dintr-un mesaj si legatura liniilor de import cu liniile ei (numarul liniei = pozitia in comanda).</summary>
public sealed class ImportOrderWriter(ISalesOrderStore orders, OrderBuilder builder, IOrderImportStore store, ICurrentContext context, TimeProvider time)
{
    /// <summary>
    /// Scrie comanda (noua sau existenta, in ciorna) cu liniile date, in ordine; leaga liniile de import si intoarce diferentele de pret (procente) fata de
    /// pretul comenzii.
    /// </summary>
    public async Task<(long OrderId, byte[] RowVersion, IReadOnlyList<string> Warnings)> WriteAsync(SaveSalesOrder order, int transactionTypeId, long messageId,
        IReadOnlyList<(long? ImportLineId, decimal? ImportPrice, ImportLineStatus? Status)> tags, IReadOnlyList<long> detachedImportLines,
        ImportMessageStatus? messageStatus, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var build = await builder.BuildAsync(order, transactionTypeId, null, null, ct).ConfigureAwait(false);
        var (orderId, rowVersion) = await orders.SaveAsync(companyId, build.Order, context.UserId, today, ct).ConfigureAwait(false);
        rowVersion = await builder.WritePricingAsync(build, orderId, ct).ConfigureAwait(false) ?? rowVersion;
        var saved = await orders.GetAsync(companyId, orderId, context.UserId, today, ct).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var attach = new List<ImportLineAttach>();
        for (var i = 0; i < tags.Count && i < saved.Lines.Count; i++)
        {
            if (tags[i].ImportLineId is not { } importLineId)
            {
                continue;
            }

            var line = saved.Lines[i];
            decimal? diff = tags[i].ImportPrice is { } imported && line.UnitPrice is { } ours && ours != 0
                ? Indicator.Round(Math.Abs(imported - ours) / ours * 100m, 4)
                : null;
            attach.Add(new ImportLineAttach(importLineId, line.LineNo, tags[i].Status, line.ItemVariantId, line.UomId, diff));
        }

        attach.AddRange(detachedImportLines.Select(id => new ImportLineAttach(id, null, null, null, null, null)));
        await store.AttachAsync(companyId, messageId, orderId, messageStatus, attach, context.UserId, ct).ConfigureAwait(false);
        return (orderId, saved.Header.RowVersion, build.Warnings);
    }
}

internal sealed class ImportSalesOrdersHandler(IOrderImportStore store, IOrderFileReader reader, ICustomerCatalogStore catalog, ISalesOrderStore orders,
    ITransactionTypeService transactions, ImportOrderWriter writer, OrderConfirmer confirmer, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : ICommandHandler<ImportSalesOrders, OrderImportResult>
{
    public async Task<OrderImportResult> Handle(ImportSalesOrders request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        ImportColumns? profile = null;
        int? profilePartner = null;
        if (request.ProfileId is { } profileId)
        {
            var p = (await store.ListProfilesAsync(companyId, profileId, cancellationToken).ConfigureAwait(false)).FirstOrDefault(x => x.IsActive)
                ?? throw SalesErrors.InvalidReference("Profilul de import nu există sau este inactiv.");
            profile = ImportColumns.FromJson(p.ColumnsJson, p.HasHeader, p.Delimiter[0], p.DecimalSeparator[0], p.DateFormat);
            profilePartner = p.PartnerId;
        }

        var parsed = reader.Read(request.Format, request.Content, profile);
        var transactionTypeId = await ImportTransaction.RequireAsync(transactions, companyId, cancellationToken).ConfigureAwait(false);
        var settings = await orders.LoadSettingsAsync(companyId, 0, cancellationToken).ConfigureAwait(false);

        // 1. Clientul, dublurile si potrivirea liniilor, pe fiecare mesaj.
        var messages = new List<ImportMessageWrite>();
        var seenRefs = new HashSet<(int, string)>();
        foreach (var m in parsed)
        {
            var (partnerId, pointId) = await store.FindCustomerAsync(companyId, m.BuyerFiscalCode, m.BuyerGln, m.DeliveryGln, cancellationToken).ConfigureAwait(false);
            partnerId ??= profilePartner;
            var rawLines = m.Lines.Select(l => new ImportLineWrite(l.LineNo, l.OurCode, l.Gtin, l.CustomerCode, l.Name, l.UomCode, l.Qty, l.UnitPrice,
                l.RequestedDate, null, null, ImportLineStatus.NoMatch, null)).ToList();
            if (partnerId is not { } customer)
            {
                messages.Add(Message(m, null, null, ImportMessageStatus.Error, "Clientul nu s-a găsit după GLN-ul punctului de livrare, CUI sau GLN-ul cumpărătorului.",
                    rawLines));
                continue;
            }

            if (m.Lines.Count == 0)
            {
                messages.Add(Message(m, customer, pointId, ImportMessageStatus.Error, "Mesajul nu are linii.", rawLines));
                continue;
            }

            var reference = m.CustomerOrderRef?.Trim();
            if (reference is not null && (!seenRefs.Add((customer, reference))
                || await orders.CountCustomerRefAsync(companyId, customer, reference, 0, cancellationToken).ConfigureAwait(false) > 0))
            {
                messages.Add(Message(m, customer, pointId, ImportMessageStatus.Duplicate,
                    $"Dublură: clientul are deja o comandă cu referința {reference} (52208); comanda nu s-a creat.", rawLines));
                continue;
            }

            var codes = m.Lines.SelectMany(l => new[] { l.OurCode, l.Gtin }).Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c!.Trim()).Distinct().ToList();
            var data = await catalog.LoadMatchDataAsync(companyId, customer, codes, cancellationToken).ConfigureAwait(false);
            var matched = m.Lines.Select(l => (Line: l, Match: CustomerMatcher.Match(new CustomerIncomingLine(l.OurCode, l.Gtin, l.CustomerCode, l.Name, l.UomCode,
                l.Qty, l.UnitPrice), data))).ToList();
            var deliveryDate = m.RequestedDate ?? today;
            var notListed = await store.NotListedAsync(companyId, customer, deliveryDate,
                [.. matched.Where(x => x.Match.ItemVariantId is not null).Select(x => x.Match.ItemVariantId!.Value).Distinct()], cancellationToken).ConfigureAwait(false);
            var lines = matched.Select(x =>
            {
                var status = x.Match.ItemVariantId is not { } variant ? ImportLineStatus.NoMatch
                    : notListed.Contains(variant) ? ImportLineStatus.NotListed
                    : x.Match.Confidence == CustomerMatchConfidence.Certain && !x.Match.UomToConfirm ? ImportLineStatus.Certain
                    : ImportLineStatus.Probable;
                return new ImportLineWrite(x.Line.LineNo, x.Line.OurCode, x.Line.Gtin, x.Line.CustomerCode, x.Line.Name, x.Line.UomCode, x.Line.Qty,
                    x.Line.UnitPrice, x.Line.RequestedDate, x.Match.ItemVariantId, x.Match.UomId, status, x.Match.Step);
            }).ToList();
            messages.Add(Message(m, customer, pointId, ImportMessageStatus.Created, null, lines));
        }

        var (importId, messageIds, lineIds) = await store.SaveAsync(companyId, request.Format, request.ProfileId, request.FileName.Trim(), messages, context.UserId,
            cancellationToken).ConfigureAwait(false);

        // 2. Comenzile CV-IMP in ciorna si confirmarea automata.
        var warnings = new List<string>();
        int created = 0, confirmed = 0;
        foreach (var m in messages.Where(m => m.Status == ImportMessageStatus.Created))
        {
            var messageId = messageIds[m.MessageNo];
            var withItem = m.Lines.Where(l => l.ItemVariantId is not null).ToList();
            var order = ImportOrders.Draft(m, transactionTypeId, today, withItem.Select(l => ImportOrders.Line(l, m.RequestedDate, today)).ToList());
            if (withItem.Count == 0)
            {
                warnings.Add($"Mesajul {m.MessageNo} ({m.CustomerOrderRef}): nicio linie potrivită; rezolvați liniile ca să se creeze comanda.");
                continue;
            }

            long orderId;
            byte[] rowVersion;
            try
            {
                (orderId, rowVersion, _) = await writer.WriteAsync(order, transactionTypeId, messageId,
                    [.. withItem.Select(l => ((long?)lineIds[(messageId, l.LineNo)], l.UnitPrice, (ImportLineStatus?)null))], [], ImportMessageStatus.Created,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (ErpException ex) when (ex.Kind is ErpErrorKind.Validation or ErpErrorKind.Forbidden)
            {
                await store.AttachAsync(companyId, messageId, null, ImportMessageStatus.Error, null, context.UserId, cancellationToken).ConfigureAwait(false);
                warnings.Add($"Mesajul {m.MessageNo} ({m.CustomerOrderRef}): {ex.Message}");
                continue;
            }

            created++;
            var detail = await store.GetAsync(companyId, null, messageId, cancellationToken).ConfigureAwait(false);
            var message = detail?.Messages.FirstOrDefault(x => x.Id == messageId);
            var clean = m.Lines.All(l => l.MatchStatus == ImportLineStatus.Certain)
                && message?.Lines.All(l => l.PriceDiffPct is null || l.PriceDiffPct <= settings.ImportPriceTolerancePct) == true;
            if (!settings.ImportAutoConfirm || !clean)
            {
                continue;
            }

            try
            {
                var result = await confirmer.ConfirmAsync(orderId, rowVersion, false, cancellationToken).ConfigureAwait(false);
                if (result.Status == SalesOrderStatus.Confirmed)
                {
                    confirmed++;
                    await store.AttachAsync(companyId, messageId, orderId, ImportMessageStatus.Confirmed, null, context.UserId, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (ErpException ex) when (ex.Kind is not ErpErrorKind.NotFound)
            {
                warnings.Add($"Comanda din mesajul {m.MessageNo} ({m.CustomerOrderRef}) rămâne în ciornă: {ex.Message}");
            }
        }

        var unresolved = messages.Where(m => m.Status == ImportMessageStatus.Created)
            .Sum(m => m.Lines.Count(l => l.MatchStatus is ImportLineStatus.Probable or ImportLineStatus.NoMatch or ImportLineStatus.NotListed));
        var result2 = new OrderImportResult(importId, messages.Count, created, confirmed, messages.Count(m => m.Status == ImportMessageStatus.Duplicate),
            messages.Count(m => m.Status == ImportMessageStatus.Error), unresolved, warnings);
        audit.Describe("Sales.OrderImport", importId, new { request.Format, request.FileName, result2.Messages, result2.Orders, result2.Confirmed, result2.Duplicates });
        return result2;
    }

    private static ImportMessageWrite Message(ImportedOrder m, int? partnerId, int? pointId, ImportMessageStatus status, string? error,
        IReadOnlyList<ImportLineWrite> lines) =>
        new(m.MessageNo, m.CustomerOrderRef?.Trim(), m.CustomerOrderDate, m.BuyerFiscalCode, m.BuyerGln, m.DeliveryGln, partnerId, pointId, m.RequestedDate, status,
            error, lines);
}

internal static class ImportTransaction
{
    public static async Task<int> RequireAsync(ITransactionTypeService transactions, int companyId, CancellationToken ct) =>
        (await transactions.ListForUserAsync(companyId, SalesDocumentTypes.Order, ct).ConfigureAwait(false))
        .Where(t => t.Behavior == "SalesOrder.Import").OrderByDescending(t => t.IsDefault).FirstOrDefault()?.Id
        ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_NO_ACTIVE_TRANSACTION", "Nu aveți o tranzacție activă pentru comenzile importate (CV-IMP).");
}

internal static class ImportOrders
{
    public static SalesOrderLineInput Line(ImportLineWrite l, DateOnly? messageDate, DateOnly today)
    {
        var date = l.RequestedDate ?? messageDate;
        IReadOnlyList<SalesOrderScheduleInput>? schedules = date is { } d && d != messageDate ? [new SalesOrderScheduleInput(d < today ? today : d, l.Qty)] : null;
        return new SalesOrderLineInput(null, QuoteLineKind.Item, l.ItemVariantId, l.UomId, l.Qty, null, null, 0m, null, null, null, schedules);
    }

    public static SaveSalesOrder Draft(ImportMessageWrite m, int transactionTypeId, DateOnly today, IReadOnlyList<SalesOrderLineInput> lines)
    {
        var requested = m.RequestedDate is { } r && r >= today ? r : (DateOnly?)null;
        return new SaveSalesOrder(null, transactionTypeId, today, m.PartnerId!.Value, m.DeliveryPointId, null, null, m.CustomerOrderRef, m.CustomerOrderDate, null,
            null, null, null, null, null, null, null, requested, null, null, null, null, null, $"Importată (mesajul {m.MessageNo}).", lines, null);
    }

    /// <summary>Comanda salvata, ca intrare de salvare: pretul ramane doar cel scris de mana, livrarile cu datele cerute si promisiunile manuale.</summary>
    public static (SaveSalesOrder Order, List<SalesOrderLineInput> Lines) FromDetail(SalesOrderDetail order)
    {
        var h = order.Header;
        var lines = order.Lines.Select(l => new SalesOrderLineInput(l.LineNo, l.Kind, l.ItemVariantId, l.UomId, l.Qty, l.Description,
            l.IsPriceOverridden ? l.UnitPrice : null, l.ManualDiscountPct, l.WarehouseId, l.MinShelfLifeDays, l.QuoteLineId,
            l.Schedules.Count == 0 ? null : [.. l.Schedules.Select(s => new SalesOrderScheduleInput(s.RequestedDate, s.Qty, s.IsPromiseManual ? s.PromisedDate : null))]))
            .ToList();
        var save = new SaveSalesOrder(h.Id, h.TransactionTypeId, h.DocDate, h.PartnerId, h.DeliveryPointId, h.SalesAgentId, h.SalesChannelId, h.CustomerOrderRef,
            h.CustomerOrderDate, h.CurrencyCode, h.PriceListId, h.PaymentTermDays, h.PaymentMethodId, h.ShippingMethodId, h.Incoterm, h.IncotermPlace, h.WarehouseId,
            h.RequestedDate, h.AllowPartialDelivery, h.ReservationPriority, h.AdvancePct, h.NoteToCustomer, h.NoteToWarehouse, h.InternalNote, lines, h.RowVersion);
        return (save, lines);
    }
}

/// <summary>
/// Rezolvarea unei linii importate (V3 3.10, 4.5): doar cat comanda mesajului e in ciorna (52201). Linia confirmata se scrie in comanda (schimbata sau
/// adaugata la sfarsit), cea ignorata se scoate din comanda; mesajul fara comanda (nicio linie potrivita la import) primeste comanda la prima linie confirmata.
/// </summary>
internal sealed class ResolveImportLineHandler(IOrderImportStore store, ISalesOrderStore orders, ICustomerCatalogStore catalog, ITransactionTypeService transactions,
    ImportOrderWriter writer, IOutbox outbox, ICurrentContext context, IAuditScope audit, TimeProvider time) : ICommandHandler<ResolveImportLine, OrderImportMessageDto>
{
    public async Task<OrderImportMessageDto> Handle(ResolveImportLine request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var messageId = await store.MessageOfLineAsync(companyId, request.ImportLineId, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Linia de import nu există în firmă.");
        var detail = await store.GetAsync(companyId, null, messageId, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Importul nu există în firmă.");
        var message = detail.Messages.First(m => m.Id == messageId);
        var target = message.Lines.First(l => l.Id == request.ImportLineId);
        if (message.Status is ImportMessageStatus.Duplicate or ImportMessageStatus.Error || message.PartnerId is not { } partnerId)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_DOCUMENT_LOCKED", "Mesajul nu are comandă: este dublură sau are o eroare.");
        }

        SaveSalesOrder order;
        List<SalesOrderLineInput> lines;
        List<(long? ImportLineId, decimal? ImportPrice, ImportLineStatus? Status)> tags;
        int transactionTypeId;
        if (message.SalesOrderId is { } orderId)
        {
            var current = await orders.GetAsync(companyId, orderId, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
            if (current.Header.Status != SalesOrderStatus.Draft)
            {
                throw OrderErrors.Locked("Liniile importate se rezolvă cât comanda este în ciornă.");
            }

            (order, lines) = ImportOrders.FromDetail(current);
            transactionTypeId = current.Header.TransactionTypeId;
            var byOrderLine = message.Lines.Where(l => l.OrderLineId is not null).ToDictionary(l => l.OrderLineId!.Value);
            tags = [.. current.Lines.Select(l => byOrderLine.TryGetValue(l.Id, out var il)
                ? ((long?)il.Id, il.UnitPrice, (ImportLineStatus?)null)
                : ((long?)null, (decimal?)null, (ImportLineStatus?)null))];
        }
        else
        {
            transactionTypeId = await ImportTransaction.RequireAsync(transactions, companyId, cancellationToken).ConfigureAwait(false);
            var write = new ImportMessageWrite(message.MessageNo, message.CustomerOrderRef, message.CustomerOrderDate, message.BuyerFiscalCode, message.BuyerGln,
                message.DeliveryGln, partnerId, message.DeliveryPointId, message.RequestedDate, message.Status, null, []);
            order = ImportOrders.Draft(write, transactionTypeId, today, []);
            lines = [];
            tags = [];
        }

        var index = tags.FindIndex(t => t.ImportLineId == target.Id);
        var detached = new List<long>();
        if (request.Ignore)
        {
            if (index >= 0)
            {
                lines.RemoveAt(index);
                tags.RemoveAt(index);
            }

            detached.Add(target.Id);
            await store.AttachAsync(companyId, messageId, null, null, [new ImportLineAttach(target.Id, null, ImportLineStatus.Ignored, null, null, null)],
                context.UserId, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var resolved = new ImportLineWrite(target.LineNo, target.OurCode, target.Gtin, target.CustomerCode, target.Name, target.UomCode, target.Qty,
                target.UnitPrice, target.RequestedDate, request.ItemVariantId, request.UomId, ImportLineStatus.Certain, target.MatchStep);
            var input = ImportOrders.Line(resolved, message.RequestedDate, today);
            if (index >= 0)
            {
                lines[index] = lines[index] with { ItemVariantId = request.ItemVariantId, UomId = request.UomId, UnitPrice = null };
                tags[index] = (target.Id, target.UnitPrice, ImportLineStatus.Certain);
            }
            else
            {
                lines.Add(input);
                tags.Add((target.Id, target.UnitPrice, ImportLineStatus.Certain));
            }
        }

        if (lines.Count > 0)
        {
            await writer.WriteAsync(order with { Lines = lines }, transactionTypeId, messageId, tags, detached, null, cancellationToken).ConfigureAwait(false);
        }

        if (!request.Ignore && request.Learn && (target.CustomerCode is not null || target.Name is not null))
        {
            var updated = await store.GetAsync(companyId, null, messageId, cancellationToken).ConfigureAwait(false);
            var uomId = request.UomId ?? updated?.Messages.First(m => m.Id == messageId).Lines.First(l => l.Id == target.Id).UomId;
            if (uomId is { } uom)
            {
                var learn = new LearnCustomerItem(partnerId, target.CustomerCode, target.Name, request.ItemVariantId!.Value, uom);
                var nameSearch = CustomerMatcher.Normalize(target.Name);
                var learned = await catalog.LearnAsync(companyId, learn, nameSearch.Length == 0 ? null : nameSearch, context.UserId, cancellationToken)
                    .ConfigureAwait(false);
                if (learned.Changed)
                {
                    await outbox.EnqueueAsync(new CatalogClientModificat(partnerId, learn.ItemVariantId, learn.CustomerCode, uom, false, true)
                        { CompanyId = companyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        audit.Describe("Sales.OrderImport", detail.Id, new { request.ImportLineId, request.Ignore, request.ItemVariantId, request.Learn });
        var after = await store.GetAsync(companyId, null, messageId, cancellationToken).ConfigureAwait(false);
        return after!.Messages.First(m => m.Id == messageId);
    }
}

internal sealed class GetSalesOrderImportsHandler(IOrderImportStore store, ICurrentContext context) : IQueryHandler<GetSalesOrderImports, IReadOnlyList<OrderImportRow>>
{
    public Task<IReadOnlyList<OrderImportRow>> Handle(GetSalesOrderImports request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.From, cancellationToken);
}

internal sealed class GetSalesOrderImportHandler(IOrderImportStore store, ICurrentContext context) : IQueryHandler<GetSalesOrderImport, OrderImportDetail>
{
    public async Task<OrderImportDetail> Handle(GetSalesOrderImport request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, null, cancellationToken).ConfigureAwait(false)
        ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Importul nu există în firmă.");
}

internal sealed class GetOrderImportProfilesHandler(IOrderImportStore store, ICurrentContext context)
    : IQueryHandler<GetOrderImportProfiles, IReadOnlyList<OrderImportProfileDto>>
{
    public Task<IReadOnlyList<OrderImportProfileDto>> Handle(GetOrderImportProfiles request, CancellationToken cancellationToken) =>
        store.ListProfilesAsync(context.CompanyId, null, cancellationToken);
}

internal sealed class SaveOrderImportProfileHandler(IOrderImportStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveOrderImportProfile, SalesSaved>
{
    public async Task<SalesSaved> Handle(SaveOrderImportProfile request, CancellationToken cancellationToken)
    {
        _ = ImportColumns.FromJson(request.ColumnsJson, request.HasHeader, request.Delimiter[0], request.DecimalSeparator[0], request.DateFormat);
        var saved = await store.SaveProfileAsync(context.CompanyId, request with { Code = request.Code.Trim().ToUpperInvariant(), Name = request.Name.Trim() },
            context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.OrderImportProfile", saved.Id, new { request.Code, request.PartnerId, request.ColumnsJson });
        return saved;
    }
}

/// <summary>Cititorul comun al formatelor text; Excel-ul il da infrastructura prin randuri.</summary>
public abstract class OrderFileReaderBase : IOrderFileReader
{
    public IReadOnlyList<ImportedOrder> Read(OrderImportFormat format, byte[] content, ImportColumns? profile)
    {
        ArgumentNullException.ThrowIfNull(content);
        return format switch
        {
            OrderImportFormat.Excel => OrderParsers.FromRows(ExcelRows(content), profile ?? ImportColumns.Template),
            OrderImportFormat.Csv => OrderParsers.FromCsv(Text(content), profile ?? throw OrderParsers.ProfileInvalid("Importul CSV cere un profil.")),
            OrderImportFormat.Ubl => OrderParsers.FromUbl(new MemoryStream(content, writable: false)),
            OrderImportFormat.Edifact => OrderParsers.FromEdifact(Text(content)),
            _ => throw OrderParsers.ProfileInvalid("Format de import necunoscut."),
        };
    }

    protected abstract IEnumerable<IReadOnlyList<string?>> ExcelRows(byte[] content);

    private static string Text(byte[] content)
    {
        using var reader = new StreamReader(new MemoryStream(content, writable: false), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}
