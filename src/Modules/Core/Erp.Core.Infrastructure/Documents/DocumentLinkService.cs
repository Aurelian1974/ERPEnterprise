using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Data;

namespace Erp.Core.Infrastructure.Documents;

/// <summary>Comportamentele declarate de module (02.01, 3.6 regula 2), dupa codul lor; un cod declarat de doua ori e o eroare de pornire.</summary>
public sealed class TransactionBehaviorCatalog : ITransactionBehaviorCatalog
{
    private readonly Dictionary<string, ITransactionBehavior> behaviors;

    public TransactionBehaviorCatalog(IEnumerable<ITransactionBehavior> declared)
    {
        behaviors = new Dictionary<string, ITransactionBehavior>(StringComparer.Ordinal);
        foreach (var behavior in declared)
        {
            if (!behaviors.TryAdd(behavior.Behavior, behavior))
            {
                throw new InvalidOperationException($"Comportamentul {behavior.Behavior} e declarat de două ori.");
            }
        }
    }

    public ITransactionBehavior? Find(string behavior) => behaviors.GetValueOrDefault(behavior);

    public IReadOnlyCollection<ITransactionBehavior> All => behaviors.Values;
}

/// <summary>Tranzactiile (core.usp_TransactionType_*, NET-06).</summary>
public sealed class TransactionTypeService(IDbSession session, ICurrentContext context) : ITransactionTypeService
{
    public async Task<IReadOnlyList<TransactionTypeDto>> ListForUserAsync(int companyId, string documentType, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<TransactionTypeRow>(session.Proc("core.usp_TransactionType_ListForUser", new
        {
            CompanyId = companyId, context.UserId, DocumentType = DocumentLinkSql.Ansi(documentType, 40),
        }, ct)).ConfigureAwait(false);
        return rows.Select(r => r.ToDto([])).ToList();
    }

    public async Task<TransactionTypeDto> GetAsync(int id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("core.usp_TransactionType_Get", new { Id = id }, ct)).ConfigureAwait(false);
        var row = await grid.ReadSingleOrDefaultAsync<TransactionTypeRow>().ConfigureAwait(false)
            ?? throw ErpException.NotFound("CORE_ENTITY_NOT_FOUND", "Tranzacția nu există.");
        var sources = (await grid.ReadAsync<SourceRow>().ConfigureAwait(false))
            .Select(s => new TransactionSourceDto(s.SourceDocumentType, s.IsPrimary, (LinkLevel)s.Level, (LinkMeasure)s.Measure,
                DocumentLinkSql.JsonList<byte>(s.AllowedStatuses), s.FilterCode, s.IsRequired))
            .ToList();
        return row.ToDto(sources);
    }

    private sealed record SourceRow(string SourceDocumentType, bool IsPrimary, byte Level, byte Measure, string? AllowedStatuses, string? FilterCode,
        bool IsRequired);
}

/// <summary>
/// Legaturile intre documente (core.usp_DocumentLink_*, 02.01 3.6.2). Ordinea la consum: blocarea surselor, citirea liniilor lor din modulul
/// care le detine, apoi verificarea si scrierea in SQL, toate in tranzactia documentului destinatie.
/// </summary>
public sealed class DocumentLinkService(
    IDbSession session,
    ICurrentContext context,
    ITransactionTypeService transactionTypes,
    TransactionBehaviorCatalog behaviors,
    IEnumerable<ILinkableDocumentSource> sources) : IDocumentLinkService
{
    public async Task ConsumeAsync(int companyId, DocumentRef dest, int transactionTypeId, IReadOnlyList<LinkRequest> links, LinkState state,
        CancellationToken ct, bool allowOverConsumption = false)
    {
        RequireTransaction();
        var transaction = await transactionTypes.GetAsync(transactionTypeId, ct).ConfigureAwait(false);
        var behavior = behaviors.Find(transaction.Behavior)
            ?? throw ErpException.Conflict(DocumentLinkErrorCodes.TransactionTypeInactive,
                $"Comportamentul {transaction.Behavior} al tranzacției {transaction.Code} nu e cunoscut de această versiune.");

        await LockAsync(links.Select(l => l.Source), ct).ConfigureAwait(false);
        var lines = await ReadSourceLinesAsync(companyId, links.Select(l => l.Source), ct).ConfigureAwait(false);

        var table = DocumentLinkSql.LineTable();
        foreach (var link in links)
        {
            var source = lines[(link.Source.DocumentType, link.Source.DocumentId, link.Source.LineId)];
            DocumentLinkSql.AddLine(table, link.Source, source, link.DestLineId, link.Qty, link.Amount, link.AmountRon, consumptionGroup: null,
                source.QtyFor(transaction.ConsumptionGroup));
        }

        await session.Connection.ExecuteAsync(session.Proc("core.usp_DocumentLink_Consume", new
        {
            CompanyId = companyId, context.UserId, DestModule = DocumentLinkSql.Ansi(dest.Module, 10),
            DestDocumentType = DocumentLinkSql.Ansi(dest.DocumentType, 40), DestDocumentId = dest.DocumentId, TransactionTypeId = transactionTypeId,
            State = (byte)state, IgnoreTolerance = behavior.ForbidsTolerance, AllowOver = allowOverConsumption, Lines = table.AsTableValuedParameter("core.DocumentLinkLineList"),
        }, ct)).ConfigureAwait(false);
    }

    public Task ActivateAsync(DocumentRef dest, CancellationToken ct) => SetStateAsync(dest, LinkState.Active, ct);

    public Task DeactivateAsync(DocumentRef dest, CancellationToken ct, IReadOnlyCollection<long>? destLineIds = null, DocumentRef? deactivatedBy = null) =>
        SetStateAsync(dest, LinkState.Inactive, ct, destLineIds, deactivatedBy);

    public async Task<IReadOnlyList<ReactivationShortfall>> CheckReactivationAsync(DocumentRef deactivatedBy, CancellationToken ct)
    {
        RequireTransaction();
        var (parameters, keys) = await ReactivationAsync(deactivatedBy, checkOnly: true, ct).ConfigureAwait(false);
        var rows = await session.Connection.QueryAsync<ShortfallRow>(session.Proc(ReactivateProcedure, parameters, ct)).ConfigureAwait(false);
        return rows.Select(r => new ReactivationShortfall(keys.First(k => string.Equals(k.DocumentType, r.SourceDocumentType, StringComparison.Ordinal)
            && k.DocumentId == r.SourceDocumentId && k.LineId == r.SourceLineId && string.Equals(k.ConsumptionGroup, r.ConsumptionGroup, StringComparison.Ordinal)),
            r.Requested, r.Available)).ToList();
    }

    public async Task<int> ReactivateAsync(DocumentRef deactivatedBy, CancellationToken ct)
    {
        RequireTransaction();
        var (parameters, _) = await ReactivationAsync(deactivatedBy, checkOnly: false, ct).ConfigureAwait(false);
        return await session.Connection.ExecuteScalarAsync<int>(session.Proc(ReactivateProcedure, parameters, ct)).ConfigureAwait(false);
    }

    /// <summary>
    /// Parametrii core.usp_DocumentLink_Reactivate: legaturile dezactivate de document, sursele lor blocate ca la consum, cantitatile liniilor sursa citite de la
    /// modulele lor si tranzactiile al caror comportament interzice toleranta.
    /// </summary>
    private async Task<(object Parameters, List<SourceLineKey> Keys)> ReactivationAsync(DocumentRef deactivatedBy, bool checkOnly, CancellationToken ct)
    {
        var links = (await session.Connection.QueryAsync<DeactivatedRow>(session.Proc("core.usp_DocumentLink_DeactivatedBy", new
        {
            context.CompanyId, DeactivatedByDocumentType = DocumentLinkSql.Ansi(deactivatedBy.DocumentType, 40), DeactivatedByDocumentId = deactivatedBy.DocumentId,
        }, ct)).ConfigureAwait(false)).ToList();
        var keys = links.Select(l => new SourceLineKey(l.SourceModule, l.SourceDocumentType, l.SourceDocumentId, l.SourceLineId, l.ConsumptionGroup)).Distinct().ToList();
        await LockAsync(keys, ct).ConfigureAwait(false);
        var lines = await ReadSourceLinesAsync(context.CompanyId, keys, ct).ConfigureAwait(false);
        var table = DocumentLinkSql.LineTable();
        foreach (var key in keys)
        {
            var source = lines[(key.DocumentType, key.DocumentId, key.LineId)];
            DocumentLinkSql.AddLine(table, key, source, null, null, null, null, key.ConsumptionGroup, source.QtyFor(key.ConsumptionGroup));
        }

        var noTolerance = new List<int>();
        foreach (var typeId in links.Select(l => l.TransactionTypeId).Distinct())
        {
            var transaction = await transactionTypes.GetAsync(typeId, ct).ConfigureAwait(false);
            if (behaviors.Find(transaction.Behavior)?.ForbidsTolerance != false)
            {
                noTolerance.Add(typeId);
            }
        }

        return (new
        {
            context.CompanyId, DeactivatedByDocumentType = DocumentLinkSql.Ansi(deactivatedBy.DocumentType, 40), DeactivatedByDocumentId = deactivatedBy.DocumentId,
            CheckOnly = checkOnly, NoToleranceTypes = Tvp.Ids(noTolerance, "core.IdList"), Lines = table.AsTableValuedParameter("core.DocumentLinkLineList"),
        }, keys);
    }

    private const string ReactivateProcedure = "core.usp_DocumentLink_Reactivate";

    public async Task<IReadOnlyList<AvailableLine>> GetAvailableAsync(IReadOnlyCollection<SourceLineKey> lines, CancellationToken ct)
    {
        if (lines.Count == 0)
        {
            return [];
        }

        var sourceLines = await ReadSourceLinesAsync(context.CompanyId, lines, ct).ConfigureAwait(false);
        var table = DocumentLinkSql.LineTable();
        foreach (var line in lines.Distinct())
        {
            var source = sourceLines[(line.DocumentType, line.DocumentId, line.LineId)];
            DocumentLinkSql.AddLine(table, line, source, null, null, null, null, line.ConsumptionGroup, source.QtyFor(line.ConsumptionGroup));
        }

        var rows = await session.Connection.QueryAsync<AvailableRow>(session.Proc("core.usp_DocumentLink_Available", new
        {
            Lines = table.AsTableValuedParameter("core.DocumentLinkLineList"),
        }, ct)).ConfigureAwait(false);
        return rows.Select(r => new AvailableLine(new SourceLineKey(r.SourceModule, r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId,
            r.ConsumptionGroup), r.Total, r.InDraft, r.Consumed, r.Closed, r.Available)).ToList();
    }

    public async Task<DocumentTrail> GetTrailAsync(DocumentRef document, CancellationToken ct, bool includeInactive = false)
    {
        var rows = await session.Connection.QueryAsync<TrailRow>(session.Proc("core.usp_DocumentLink_Trail", new
        {
            DocumentType = DocumentLinkSql.Ansi(document.DocumentType, 40), document.DocumentId, IncludeInactive = includeInactive, context.CompanyId,
        }, ct)).ConfigureAwait(false);
        return new DocumentTrail(document, rows.Select(r => new TrailLink(r.Direction, r.Depth,
            new DocumentRef(r.SourceModule, r.SourceDocumentType, r.SourceDocumentId), new DocumentRef(r.DestModule, r.DestDocumentType, r.DestDocumentId),
            r.ConsumptionGroup, r.TransactionTypeId, r.TransactionCode, r.TransactionName, (LinkState)r.State, r.Qty, r.Amount, r.AmountRon)).ToList());
    }

    public async Task CloseLineAsync(SourceLineKey line, decimal closedQty, string reason, CancellationToken ct)
    {
        RequireTransaction();
        if (line.LineId is null)
        {
            throw new ErpException(ErpErrorKind.Validation, "CORE_INVALID_REFERENCE", "Se închide doar o linie, nu un antet.");
        }

        await LockAsync([line], ct).ConfigureAwait(false);
        var source = (await ReadSourceLinesAsync(context.CompanyId, [line], ct).ConfigureAwait(false))[(line.DocumentType, line.DocumentId, line.LineId)];
        await session.Connection.ExecuteAsync(session.Proc("core.usp_DocumentLine_Close", new
        {
            context.CompanyId, context.UserId, SourceModule = DocumentLinkSql.Ansi(line.Module, 10),
            SourceDocumentType = DocumentLinkSql.Ansi(line.DocumentType, 40), SourceDocumentId = line.DocumentId, SourceLineId = line.LineId,
            ConsumptionGroup = DocumentLinkSql.Ansi(line.ConsumptionGroup, 20), SourceQty = source.QtyFor(line.ConsumptionGroup) ?? 0m, ClosedQty = closedQty, Reason = reason,
        }, ct)).ConfigureAwait(false);
    }

    public Task ReopenLineAsync(SourceLineKey line, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("core.usp_DocumentLine_Reopen", new
        {
            context.UserId, SourceDocumentType = DocumentLinkSql.Ansi(line.DocumentType, 40), SourceLineId = line.LineId,
            ConsumptionGroup = DocumentLinkSql.Ansi(line.ConsumptionGroup, 20),
        }, ct));

    public Task EnsureSourceFreeAsync(DocumentRef source, IReadOnlyCollection<long>? lineIds, CancellationToken ct)
    {
        RequireTransaction();
        return session.Connection.ExecuteAsync(session.Proc("core.usp_DocumentLink_EnsureSourceFree", new
        {
            SourceDocumentType = DocumentLinkSql.Ansi(source.DocumentType, 40), SourceDocumentId = source.DocumentId,
            AllLines = lineIds is null || lineIds.Count == 0, LineIds = Tvp.Ids((lineIds ?? []), "core.BigIdList"),
        }, ct));
    }

    private Task SetStateAsync(DocumentRef dest, LinkState state, CancellationToken ct, IReadOnlyCollection<long>? destLineIds = null, DocumentRef? deactivatedBy = null)
    {
        RequireTransaction();
        return session.Connection.ExecuteAsync(session.Proc("core.usp_DocumentLink_SetState", new
        {
            DestDocumentType = DocumentLinkSql.Ansi(dest.DocumentType, 40), DestDocumentId = dest.DocumentId, State = (byte)state, context.UserId,
            DestLineIds = destLineIds is null ? null : System.Text.Json.JsonSerializer.Serialize(destLineIds),
            DeactivatedByDocumentType = deactivatedBy?.DocumentType, DeactivatedByDocumentId = deactivatedBy?.DocumentId,
        }, ct));
    }

    private Task LockAsync(IEnumerable<SourceLineKey> lines, CancellationToken ct) => LockSourcesAsync(lines.Select(l => (l.DocumentType, l.DocumentId)), ct);

    public Task LockSourcesAsync(IEnumerable<(string DocumentType, long DocumentId)> sources, CancellationToken ct)
    {
        RequireTransaction();
        var table = Tvp.Create(("SourceDocumentType", typeof(string)), ("SourceDocumentId", typeof(long)));
        foreach (var (type, id) in sources.Distinct())
        {
            table.AddRow(type, id);
        }

        return table.Rows.Count == 0
            ? Task.CompletedTask
            : session.Connection.ExecuteAsync(session.Proc("core.usp_DocumentLink_Lock", new
            {
                Sources = table.AsTableValuedParameter("core.SourceDocumentList"),
            }, ct));
    }

    /// <summary>Liniile sursa cerute, citite de la modulele care le detin; o linie lipsa (alta firma, stearsa) e o referinta invalida.</summary>
    private async Task<Dictionary<(string Type, long DocumentId, long? LineId), SourceLineRow>> ReadSourceLinesAsync(int companyId,
        IEnumerable<SourceLineKey> keys, CancellationToken ct)
    {
        var requested = keys.ToList();
        var result = new Dictionary<(string, long, long?), SourceLineRow>();
        foreach (var group in requested.GroupBy(k => k.DocumentType, StringComparer.Ordinal))
        {
            var source = sources.FirstOrDefault(s => string.Equals(s.DocumentType, group.Key, StringComparison.Ordinal))
                ?? throw ErpException.Conflict(DocumentLinkErrorCodes.SourceTypeNotAllowed,
                    $"Documentele de tipul {group.Key} nu pot fi preluate: modulul lor nu le expune ca surse.");
            var rows = await source.GetLinesAsync(companyId, group.Select(k => k.DocumentId).Distinct().ToList(), ct).ConfigureAwait(false);
            foreach (var row in rows)
            {
                result[(group.Key, row.DocumentId, row.LineId)] = row;
            }
        }

        var missing = requested.FirstOrDefault(k => !result.ContainsKey((k.DocumentType, k.DocumentId, k.LineId)));
        if (missing is not null)
        {
            throw new ErpException(ErpErrorKind.Validation, "CORE_INVALID_REFERENCE",
                $"Linia sursă {missing.LineId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "antet"} a documentului " +
                $"{missing.DocumentType} {missing.DocumentId} nu există în firma curentă.");
        }

        return result;
    }

    private void RequireTransaction()
    {
        if (session.Transaction is null)
        {
            throw new InvalidOperationException("Legăturile între documente se scriu doar în tranzacția documentului (02.01, 3.6.2).");
        }
    }

    private sealed record DeactivatedRow(long Id, string SourceModule, string SourceDocumentType, long SourceDocumentId, long? SourceLineId, string DestModule,
        string DestDocumentType, long DestDocumentId, long? DestLineId, int TransactionTypeId, string ConsumptionGroup, decimal? Qty, decimal? Amount, decimal? AmountRon);

    private sealed record ShortfallRow(string SourceDocumentType, long SourceDocumentId, long? SourceLineId, string ConsumptionGroup, decimal Requested, decimal Available);

    private sealed record AvailableRow(string SourceModule, string SourceDocumentType, long SourceDocumentId, long? SourceLineId,
        string ConsumptionGroup, decimal Total, decimal InDraft, decimal Consumed, decimal Closed, decimal Available);

    private sealed record TrailRow(short Direction, byte Depth, string SourceModule, string SourceDocumentType, long SourceDocumentId,
        string DestModule, string DestDocumentType, long DestDocumentId, string ConsumptionGroup, int TransactionTypeId, string TransactionCode,
        string TransactionName, byte State, decimal? Qty, decimal? Amount, decimal? AmountRon);
}

/// <summary>Istoricul starilor (core.usp_DocumentStatusLog_Write, 3.6.3).</summary>
public sealed class DocumentStatusLog(IDbSession session, ICurrentContext context) : IDocumentStatusLog
{
    public Task WriteAsync(DocumentRef document, byte? fromStatus, byte toStatus, string? reason, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("core.usp_DocumentStatusLog_Write", new
        {
            context.CompanyId, Module = DocumentLinkSql.Ansi(document.Module, 10), DocumentType = DocumentLinkSql.Ansi(document.DocumentType, 40),
            document.DocumentId, FromStatus = fromStatus, ToStatus = toStatus, Reason = reason, context.UserId, context.CorrelationId,
        }, ct));
}

internal sealed class TransactionTypeRow
{
    public int Id { get; init; }

    public int? CompanyId { get; init; }

    public string Module { get; init; } = string.Empty;

    public string DocumentType { get; init; } = string.Empty;

    public string Behavior { get; init; } = string.Empty;

    public string Code { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public byte Mode { get; init; }

    public string? ConsumptionGroup { get; init; }

    public decimal OverTolerancePct { get; init; }

    public bool LimitsConsumption { get; init; }

    public bool AllowManualLines { get; init; }

    public bool AllowCostCenter { get; init; }

    public string? PostingFlags { get; init; }

    public string? DefaultsJson { get; init; }

    public bool IsActive { get; init; }

    public bool IsDefault { get; init; }

    public TransactionTypeDto ToDto(IReadOnlyList<TransactionSourceDto> sources) => new(Id, CompanyId, Module, DocumentType, Behavior, Code, Name,
        (TransactionMode)Mode, ConsumptionGroup, OverTolerancePct, AllowManualLines, AllowCostCenter, DocumentLinkSql.JsonList<string>(PostingFlags),
        IsActive, LimitsConsumption, DefaultsJson, IsDefault, sources);
}

internal static class DocumentLinkSql
{
    /// <summary>
    /// Parametru varchar: coloanele de coduri tehnice sunt varchar, iar un nvarchar ar forta conversia coloanei si scanarea. Valoarea care lipseste se
    /// trimite aici, ca null: parametrul insusi nu poate fi null (Dapper il refuza).
    /// </summary>
    public static DbString Ansi(string? value, int length) => new() { Value = value, Length = length, IsAnsi = true };

    public static IReadOnlyList<T> JsonList<T>(string? json) =>
        string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<T>>(json) ?? [];

    /// <summary>core.DocumentLinkLineList, cu coloanele in ordinea tipului.</summary>
    public static DataTable LineTable()
    {
        var table = Tvp.Create(("SourceModule", typeof(string)), ("SourceDocumentType", typeof(string)), ("SourceDocumentId", typeof(long)),
            ("SourceLineId", typeof(long)), ("ConsumptionGroup", typeof(string)), ("SourceStatus", typeof(byte)), ("SourceQty", typeof(decimal)),
            ("SourceAmount", typeof(decimal)), ("SourceAmountRon", typeof(decimal)), ("DestLineId", typeof(long)), ("Qty", typeof(decimal)),
            ("Amount", typeof(decimal)), ("AmountRon", typeof(decimal)));
        return table;
    }

    public static void AddLine(DataTable table, SourceLineKey key, SourceLineRow source, long? destLineId, decimal? qty, decimal? amount,
        decimal? amountRon, string? consumptionGroup, decimal? sourceQty) =>
        table.AddRow(key.Module, key.DocumentType, key.DocumentId, key.LineId, consumptionGroup, source.DocumentStatus, sourceQty,
            source.Amount, source.AmountRon, destLineId, qty, amount, amountRon);
}
