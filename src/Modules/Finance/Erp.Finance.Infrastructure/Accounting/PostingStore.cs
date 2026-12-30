using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Domain.Accounting;

namespace Erp.Finance.Infrastructure.Accounting;

/// <summary>Contarea prin fin.usp_PostingModel_Load, fin.usp_AccountResolution_LoadContext, fin.usp_JournalEntry_Insert, fin.usp_PostingQueue_Upsert (NET-06).</summary>
public sealed class PostingStore(IDbSession session, ICurrentContext context) : IPostingStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<PostingModelDef?> LoadModelAsync(string eventType, DateOnly onDate, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_PostingModel_Load", new { EventType = eventType, OnDate = onDate }, ct))
            .ConfigureAwait(false);
        var model = (await grid.ReadAsync<ModelRow>().ConfigureAwait(false)).SingleOrDefault();
        var variants = (await grid.ReadAsync<VariantRow>().ConfigureAwait(false)).ToList();
        var lines = (await grid.ReadAsync<LineRow>().ConfigureAwait(false)).ToLookup(l => l.VariantId);
        if (model is null)
        {
            return null;
        }

        return new PostingModelDef(model.EventType, model.JournalId, variants.Select(v => new VariantDef(v.Id, v.Priority, v.Name, Flags(v.RequiredFlags),
            Flags(v.ForbiddenFlags), lines[v.Id].Select(l => new ModelLineDef(l.LineNumber, l.Component, l.Side, l.AccountKey, l.DefaultAccountCode, l.Sign,
                l.FilterVatCategory, l.FilterOperationTypeCode, l.CopyDimensions, l.GroupBy, l.DescriptionTemplate)).ToList(),
            v.ValidFrom, v.ValidTo, v.PartnerKind, v.DocumentType)).ToList());
    }

    public async Task<ResolutionData> LoadContextAsync(int companyId, DateOnly onDate, IReadOnlyCollection<int> partnerIds, IReadOnlyCollection<int> itemIds,
        IReadOnlyCollection<int> variantIds, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_AccountResolution_LoadContext", new
        {
            CompanyId = companyId, OnDate = onDate, Partners = JsonSerializer.Serialize(partnerIds), Items = JsonSerializer.Serialize(itemIds),
            Variants = JsonSerializer.Serialize(variantIds),
        }, ct)).ConfigureAwait(false);
        var roles = (await grid.ReadAsync<RoleRow>().ConfigureAwait(false)).ToList();
        var treasury = (await grid.ReadAsync<(int Id, string Code)>().ConfigureAwait(false)).ToDictionary(x => x.Id, x => x.Code);
        var operations = (await grid.ReadAsync<(string Code, string Account)>().ConfigureAwait(false))
            .ToDictionary(x => x.Code, x => x.Account, StringComparer.OrdinalIgnoreCase);
        var expenses = (await grid.ReadAsync<(string Code, string Account)>().ConfigureAwait(false))
            .ToDictionary(x => x.Code, x => x.Account, StringComparer.OrdinalIgnoreCase);
        var partners = (await grid.ReadAsync<(int Id, byte Kind)>().ConfigureAwait(false)).ToDictionary(x => x.Id, x => x.Kind);
        var currency = (await grid.ReadAsync<(string Code, byte Mode)>().ConfigureAwait(false)).ToDictionary(x => x.Code.ToUpperInvariant(), x => x.Mode);
        var rates = (await grid.ReadAsync<(string Code, decimal Percent, string Category, DateOnly ValidFrom, DateOnly? ValidTo)>().ConfigureAwait(false))
            .Select(r => new Domain.Declarations.VatRateInfo(r.Code, r.Percent, r.Category.Trim(), r.ValidFrom,
                r.ValidTo)).ToList();
        var itemGroups = (await grid.ReadAsync<(byte Kind, int Id, int ItemGroupId)>().ConfigureAwait(false)).ToList();
        var parents = (await grid.ReadAsync<(int Id, int ParentId)>().ConfigureAwait(false)).ToDictionary(x => x.Id, x => x.ParentId);
        var groupAccounts = (await grid.ReadAsync<(int ItemGroupId, string AccountKey, string Code)>().ConfigureAwait(false))
            .ToDictionary(x => (x.ItemGroupId, x.AccountKey), x => x.Code);
        var warehouses = (await grid.ReadAsync<(int WarehouseId, string Code, bool IsOverride)>().ConfigureAwait(false))
            .ToDictionary(x => x.WarehouseId, x => new Domain.Accounting.WarehouseAccountDef(x.Code, x.IsOverride));
        var offBalance = (await grid.ReadAsync<string>().ConfigureAwait(false)).Select(c => c.ToUpperInvariant()).ToHashSet(StringComparer.Ordinal);
        return new ResolutionData(roles, treasury, operations, expenses, partners, currency)
        {
            VatRates = rates, ItemGroups = itemGroups.Where(x => x.Kind == 1).ToDictionary(x => x.Id, x => x.ItemGroupId),
            VariantGroups = itemGroups.Where(x => x.Kind == 2).ToDictionary(x => x.Id, x => x.ItemGroupId), GroupParents = parents, GroupAccounts = groupAccounts,
            WarehouseAccounts = warehouses, OffBalanceAccounts = offBalance,
        };
    }

    public async Task<PostingInsertResult> InsertAsync(PostingRequest request, int journalId, int? variantId, IReadOnlyList<PostingLine> lines, CancellationToken ct)
    {
        var p = request.Payload;
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_JournalEntry_Insert", new
        {
            request.CompanyId, JournalId = journalId, AccountingDate = p.AccountingDate, DocumentDate = p.DocumentDate, p.SourceModule,
            SourceDocumentType = p.DocumentType, SourceDocumentId = p.DocumentId == 0 ? (long?)null : p.DocumentId, SourceDocumentNumber = p.DocumentNumber,
            SourceEventId = request.EventId, VariantId = variantId, Description = Description(p), UserId = context.UserId,
            request.EventType, Payload = JsonSerializer.Serialize(p, Json),
            Lines = LinesJson(lines), p.IsReclassification,
        }, ct)).ConfigureAwait(false);
        return await Written(grid).ConfigureAwait(false);
    }

    public async Task<PostingInsertResult> ReverseFromEventAsync(PostingRequest request, long originalDocumentId, bool black, CancellationToken ct)
    {
        var p = request.Payload;
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_JournalEntry_ReverseFromEvent", new
        {
            request.CompanyId, OriginalDocumentType = p.DocumentType, OriginalDocumentId = originalDocumentId, SourceEventId = request.EventId,
            AccountingDate = p.AccountingDate, SourceDocumentId = p.DocumentId == 0 ? (long?)null : p.DocumentId, SourceDocumentNumber = p.DocumentNumber,
            Black = black, UserId = context.UserId, ReversedAt = p.OccurredAtUtc,
        }, ct)).ConfigureAwait(false);
        return await Written(grid).ConfigureAwait(false);
    }

    public Task<byte?> PendingReasonAsync(int companyId, string documentType, long documentId, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<byte?>(session.Proc("fin.usp_PostingQueue_PendingFor", new
        {
            CompanyId = companyId, SourceDocumentType = documentType, SourceDocumentId = documentId,
        }, ct));

    public Task<PendingInvoice?> PendingInvoiceAsync(int companyId, string documentType, long documentId, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<PendingInvoice?>(session.Proc("fin.usp_PostingQueue_PendingInvoice", new
        {
            CompanyId = companyId, SourceDocumentType = documentType, SourceDocumentId = documentId,
        }, ct));

    public Task CloseQueuedAsync(int companyId, Guid eventId, string details, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("fin.usp_PostingQueue_Close", new
        {
            CompanyId = companyId, EventId = eventId, Details = details,
        }, ct));

    public Task<bool> IsReversedAsync(int companyId, string documentType, long documentId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<bool>(session.Proc("fin.usp_JournalEntry_IsReversed", new
        {
            CompanyId = companyId, SourceDocumentType = documentType, SourceDocumentId = documentId,
        }, ct));

    public async Task<IReadOnlyList<QueuedEvent>> DueAsync(QueueFilter filter, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var rows = await session.Connection.QueryAsync<(long Id, Guid EventId, string EventType, int CompanyId, string Payload)>(session.Proc(
            "fin.usp_PostingQueue_Due", new
            {
                filter.CompanyId, filter.Id, Reason = (byte?)filter.Reason, From = filter.From,
                To = filter.To, filter.OlderThan, filter.SkipClosedPeriod, filter.Take,
            }, ct)).ConfigureAwait(false);
        return rows.Select(r => new QueuedEvent(r.Id, r.EventId, r.EventType, r.CompanyId, Payload(r.Payload))).ToList();
    }

    public async Task<IReadOnlyList<PostingQueueItemDto>> ListQueueAsync(int companyId, byte? status, CancellationToken ct) =>
        (await session.Connection.QueryAsync<QueueRow>(session.Proc("fin.usp_PostingQueue_List", new { CompanyId = companyId, Status = status }, ct))
            .ConfigureAwait(false))
        .Select(q => new PostingQueueItemDto(q.Id, q.EventId, q.EventType, q.SourceDocumentType, q.SourceDocumentId, q.SourceDocumentNumber,
            q.AccountingDate, (PostingFailureReason)q.Reason, q.Details, q.Status, q.Attempts, q.LastAttemptAt, q.ResolvedEntryId,
            q.IgnoreReason, q.RowVersion, q.MissingRole)).ToList();

    public Task IgnoreAsync(int companyId, long id, string reason, byte[] rowVersion, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("fin.usp_PostingQueue_Ignore", new
        {
            CompanyId = companyId, Id = id, Reason = reason, RowVersion = rowVersion, UserId = userId,
        }, ct));

    public async Task<IReadOnlyList<RepostCandidate>> RepostCandidatesAsync(int companyId, DateOnly from, DateOnly to, string? eventType, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_JournalEntry_RepostCandidates", new
        {
            CompanyId = companyId, From = from, To = to, EventType = eventType,
        }, ct)).ConfigureAwait(false);
        var entries = (await grid.ReadAsync<CandidateRow>().ConfigureAwait(false)).ToList();
        var lines = (await grid.ReadAsync<CandidateLineRow>().ConfigureAwait(false)).ToLookup(l => l.EntryId);
        return entries.Select(e => new RepostCandidate(e.Id, e.JournalCode, e.Number, e.AccountingDate, e.EventType, Payload(e.Payload),
            e.RowVersion, lines[e.Id].Select(l => new ExistingLine(l.AccountCode, l.Side, l.AmountRon, l.PartnerId, l.EmployeeId, l.CostCenterId, l.ProjectId,
                l.WarehouseId, l.SiteId)).ToList())).ToList();
    }

    public async Task<(int OldVersion, decimal OldTotal, decimal NewTotal)> RepostAsync(int companyId, long entryId, byte[] rowVersion, int? variantId,
        IReadOnlyList<PostingLine> lines, string reason, int userId, CancellationToken ct) =>
        await session.Connection.QuerySingleAsync<(int, decimal, decimal)>(session.Proc("fin.usp_JournalEntry_Repost", new
        {
            CompanyId = companyId, Id = entryId, RowVersion = rowVersion, VariantId = variantId, Lines = LinesJson(lines), Reason = reason, UserId = userId,
        }, ct)).ConfigureAwait(false);

    public async Task<bool> QueueAsync(PostingRequest request, PostingFailureReason reason, string? details, string? missingRole, CancellationToken ct) =>
        await session.Connection.QuerySingleAsync<bool>(session.Proc("fin.usp_PostingQueue_Upsert", new
        {
            request.EventId, request.EventType, request.CompanyId, SourceDocumentType = request.Payload.DocumentType,
            SourceDocumentId = request.Payload.DocumentId == 0 ? (long?)null : request.Payload.DocumentId, SourceDocumentNumber = request.Payload.DocumentNumber,
            AccountingDate = request.Payload.AccountingDate, Reason = (byte)reason, Details = details is { Length: > 2000 } ? details[..2000] : details,
            Payload = JsonSerializer.Serialize(request.Payload, Json), MissingRole = missingRole,
        }, ct)).ConfigureAwait(false);

    public Task WriteInvoiceItemsAsync(int companyId, AccountingPayload payload, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("fin.usp_InvoiceItemLine_Write", new
        {
            CompanyId = companyId, SourceDocumentType = payload.DocumentType, SourceDocumentId = payload.DocumentId,
            DocumentDate = payload.DocumentDate,
            Items = JsonSerializer.Serialize((payload.Items ?? []).Select(i => new
            {
                lineNumber = i.LineNumber, itemCode = i.ItemCode, description = i.Description.Length > 500 ? i.Description[..500] : i.Description,
                quantity = i.Quantity, uomCode = i.UomCode, unitPrice = i.UnitPrice, amountRon = i.AmountRon, vatRateCode = i.VatRateCode,
                vatPercent = i.VatPercent, vatAmountRon = i.VatAmountRon,
            })),
        }, ct));

    public Task WriteVatAsync(int companyId, long entryId, AccountingPayload payload, byte direction, bool vatOnCollection,
        IReadOnlyList<Domain.Declarations.VatRow> rows, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("fin.usp_VatEntry_Write", new
        {
            CompanyId = companyId, EntryId = entryId, SourceDocumentType = payload.DocumentType, SourceDocumentId = payload.DocumentId,
            DocumentNumber = payload.DocumentNumber, DocumentDate = payload.DocumentDate, Direction = direction, payload.PartnerId,
            ExigibilityDate = payload.AccountingDate, IsVatOnCollection = vatOnCollection, payload.EInvoiceStatus,
            Rows = VatRowsJson(rows), payload.CreditedInvoiceId,
        }, ct));

    private static string VatRowsJson(IReadOnlyList<Domain.Declarations.VatRow> rows) => JsonSerializer.Serialize(rows.Select(r => new
    {
        operationTypeCode = r.OperationTypeCode, vatRateCode = r.VatRateCode, vatRatePercent = r.VatRatePercent, baseRon = r.BaseRon, vatRon = r.VatRon,
        deductionPercent = r.DeductionPercent, deductibleVatRon = r.DeductibleVatRon, isVatOnCollection = r.IsVatOnCollection, isProrata = r.IsProrata,
        isSpecialRegime = r.IsSpecialRegime, partnerFiscalCode = r.PartnerFiscalCode, documentNumber = r.DocumentNumber,
        documentDate = r.DocumentDate is { } d ? d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : null,
        creditedBases = r.CreditedBases?.Select(b => new { invoiceId = b.InvoiceId, baseRon = b.BaseRon }),
    }));

    public async Task<PostingInsertResult> WriteVatWithoutEntryAsync(PostingRequest request, byte direction, IReadOnlyList<Domain.Declarations.VatRow> rows, string details,
        CancellationToken ct)
    {
        var p = request.Payload;
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_VatEntry_WriteWithoutEntry", new
        {
            request.CompanyId, request.EventId, SourceDocumentType = p.DocumentType, SourceDocumentId = p.DocumentId,
            ReversedDocumentId = p.IsReversal ? p.ReversedDocumentId : null, p.DocumentNumber, p.DocumentDate, Direction = direction, p.PartnerId,
            ExigibilityDate = p.AccountingDate, Details = details, Rows = VatRowsJson(rows),
        }, ct)).ConfigureAwait(false);
        return await Written(grid).ConfigureAwait(false);
    }

    public async Task<PostingInsertResult> WriteExigibleBaseAsync(PostingRequest request, decimal baseRon, string details, CancellationToken ct)
    {
        var p = request.Payload;
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_VatEntry_WriteExigibleBase", new
        {
            request.CompanyId, request.EventId, SourceDocumentType = p.DocumentType, SourceDocumentId = p.DocumentId, ExigibilityDate = p.AccountingDate, BaseRon = baseRon,
            Details = details, Components = Components(p),
        }, ct)).ConfigureAwait(false);
        return await Written(grid).ConfigureAwait(false);
    }

    public Task WriteExigibleVatAsync(PostingRequest request, long entryId, decimal baseRon, decimal vatRon, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("fin.usp_VatEntry_WriteExigible", new
        {
            request.CompanyId, EntryId = entryId, SourceDocumentType = request.Payload.DocumentType, SourceDocumentId = request.Payload.DocumentId,
            ExigibilityDate = request.Payload.AccountingDate, BaseRon = baseRon, VatRon = vatRon, Components = Components(request.Payload),
        }, ct));

    /// <summary>Partea exigibila pe cote (R207); fara randuri la partidele proportionale.</summary>
    private static SqlMapper.ICustomQueryParameter Components(AccountingPayload payload) =>
        VatRateAmountTable.Create((payload.InvoiceVatLines ?? []).Select(l => (l.OperationTypeCode, l.VatRateCode, l.VatRatePercent, l.BaseRon, l.VatRon, l.DeductibleVatRon)));

    public Task<string?> SettingAsync(int companyId, string code, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<string?>(session.Proc("fin.usp_CompanySetting_Get", new { CompanyId = companyId, Code = code }, ct));

    private static string LinesJson(IReadOnlyList<PostingLine> lines) => JsonSerializer.Serialize(lines.Select(l => new
    {
        accountCode = l.AccountCode, side = l.Side, amountRon = l.AmountRon, currencyCode = l.CurrencyCode, amountCurrency = l.AmountCurrency,
        partnerId = l.PartnerId, employeeId = l.EmployeeId, costCenterId = l.CostCenterId, projectId = l.ProjectId, warehouseId = l.WarehouseId,
        siteId = l.SiteId, vatRateCode = l.VatRateCode, vatCategory = l.VatCategory, description = l.Description, resolvedFrom = (byte)l.ResolvedFrom,
        sourceLineRef = l.SourceLineRef,
    }));

    private static AccountingPayload Payload(string json) =>
        JsonSerializer.Deserialize<AccountingPayload>(json, Json) ?? throw new InvalidOperationException("Contractul de contare păstrat e gol.");

    private static async Task<PostingInsertResult> Written(SqlMapper.GridReader grid)
    {
        var status = await grid.ReadSingleAsync<(int ErrorCode, string? ErrorMessage)>().ConfigureAwait(false);
        var header = grid.IsConsumed ? null : (await grid.ReadAsync<HeaderRow>().ConfigureAwait(false)).SingleOrDefault();
        return new PostingInsertResult(status.ErrorCode, status.ErrorMessage, header is null ? null
            : new JournalEntryHeader(header.Id, header.CompanyId, header.JournalCode, header.Number, header.AccountingDate,
                (EntrySourceKind)header.SourceKind, header.SourceDocumentType, header.SourceDocumentId, header.TotalDebit, header.RowVersion));
    }

    private static string Description(AccountingPayload p) => p.DocumentNumber is { Length: > 0 } n ? $"{p.DocumentType} {n}" : p.DocumentType;

    private static IReadOnlyList<string> Flags(string? csv) =>
        string.IsNullOrWhiteSpace(csv) ? [] : csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private sealed record QueueRow(long Id, Guid EventId, string EventType, string? SourceDocumentType, long? SourceDocumentId, string? SourceDocumentNumber,
        DateOnly AccountingDate, byte Reason, string? Details, byte Status, int Attempts, DateTime LastAttemptAt, long? ResolvedEntryId, string? IgnoreReason,
        string Payload, byte[] RowVersion, string? MissingRole);

    private sealed record CandidateRow(long Id, string JournalCode, int Number, DateOnly AccountingDate, string EventType, string Payload, byte[] RowVersion);

    private sealed record CandidateLineRow(long EntryId, string AccountCode, byte Side, decimal AmountRon, int? PartnerId, int? EmployeeId, int? CostCenterId,
        int? ProjectId, int? WarehouseId, int? SiteId);

    private sealed record ModelRow(int Id, string EventType, int JournalId);

    private sealed record VariantRow(int Id, int Priority, string Name, string? RequiredFlags, string? ForbiddenFlags, byte? PartnerKind, string? DocumentType,
        DateOnly ValidFrom, DateOnly? ValidTo);

    private sealed record LineRow(int VariantId, int LineNumber, string Component, string? FilterVatCategory, string? FilterOperationTypeCode, byte Side, short Sign,
        string AccountKey, string? DefaultAccountCode, byte CopyDimensions, byte GroupBy, string? DescriptionTemplate);

    private sealed record HeaderRow(long Id, int CompanyId, string JournalCode, int Number, DateOnly AccountingDate, byte SourceKind,
        string? SourceDocumentType, long? SourceDocumentId, decimal TotalDebit, byte[] RowVersion);
}
