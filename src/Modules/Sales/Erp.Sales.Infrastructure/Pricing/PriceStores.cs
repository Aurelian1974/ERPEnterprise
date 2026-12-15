using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Pricing;
using Erp.Sales.Contracts;
using Erp.Sales.Infrastructure.Customers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Sales.Infrastructure.Pricing;

/// <summary>Regulile de rotunjire, listele si liniile lor prin sales.usp_PriceRoundingRule_*, usp_PriceList_*, usp_PriceListLine_* (V2 3.1–3.2).</summary>
public sealed class PriceListStore(IDbSession session) : IPriceListStore
{
    public async Task<IReadOnlyList<PriceRoundingRuleDto>> ListRoundingRulesAsync(CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<RuleRow>(Command("sales.usp_PriceRoundingRule_List", null, ct)).ConfigureAwait(false);
        return rows.Select(r => new PriceRoundingRuleDto(r.Id, r.Code, r.Name, r.Step, r.Ending, (RoundingDirection)r.Direction, r.IsSystem, r.IsActive, r.IsUsed,
            r.RowVersion)).ToList();
    }

    public Task<SalesSaved> SaveRoundingRuleAsync(SavePriceRoundingRule r, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SalesSaved>(Command("sales.usp_PriceRoundingRule_Save", new
        {
            r.Id, r.Code, r.Name, r.Step, r.Ending, Direction = (byte)r.Direction, r.IsActive, r.RowVersion, UserId = userId,
        }, ct));

    public async Task<IReadOnlyList<PriceListDto>> ListAsync(int companyId, int? id, int? partnerId, DateOnly today, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ListRow>(Command("sales.usp_PriceList_List",
            new { CompanyId = companyId, Id = id, PartnerId = partnerId, Today = today.ToDateTime(TimeOnly.MinValue) }, ct)).ConfigureAwait(false);
        return rows.Select(r => new PriceListDto(r.Id, r.Code, r.Name, (PriceListKind)r.Kind, r.CurrencyCode, r.PricesIncludeVat, r.ParentPriceListId,
            r.ParentCode, r.ParentAdjustPct, r.RoundingRuleId, r.RoundingCode, r.PrecisionPolicyId, r.RequiresApproval, DateOnly.FromDateTime(r.ValidFrom),
            Dates.Of(r.ValidTo), r.PartnerId, r.PartnerName, r.IsDefault, r.IsActive, r.Notes, r.LineCount, r.CustomerCount, r.GroupCount, r.ChildCount,
            r.IsUsed, r.RowVersion)).ToList();
    }

    public Task<SalesSaved> SaveAsync(int companyId, SavePriceList l, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SalesSaved>(Command("sales.usp_PriceList_Save", new
        {
            CompanyId = companyId, l.Id, l.Code, l.Name, Kind = (byte)l.Kind, l.CurrencyCode, l.PricesIncludeVat, l.ParentPriceListId, l.ParentAdjustPct,
            l.RoundingRuleId, l.PrecisionPolicyId, l.RequiresApproval, ValidFrom = l.ValidFrom.ToDateTime(TimeOnly.MinValue), ValidTo = Dates.To(l.ValidTo),
            l.PartnerId, l.IsDefault, l.IsActive, l.Notes, l.RowVersion, UserId = userId,
        }, ct));

    public Task<SalesSaved> AssignAsync(int companyId, AssignPriceList a, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SalesSaved>(Command("sales.usp_PriceList_Assign",
            new { CompanyId = companyId, a.PartnerId, a.CustomerGroupId, a.PriceListId, UserId = userId }, ct));

    public async Task<IReadOnlyList<SalesPriceListLineDto>> ListLinesAsync(int companyId, GetPriceListLines q, DateOnly today, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<LineRow>(Command("sales.usp_PriceListLine_List", new
        {
            CompanyId = companyId, q.PriceListId, q.ItemVariantId, q.ItemId, q.Search, View = (byte)q.View, Today = today.ToDateTime(TimeOnly.MinValue),
        }, ct)).ConfigureAwait(false);
        return rows.Select(r => new SalesPriceListLineDto(r.Id, r.PriceListId, r.PriceListCode, r.ItemVariantId, r.VariantCode, r.VariantName, r.ItemId, r.ItemCode,
            r.ItemName, (PriceTargetKind)r.TargetKind, r.MinQty, r.Price, r.MinPrice, DateOnly.FromDateTime(r.ValidFrom), Dates.Of(r.ValidTo), r.IsTemporary,
            r.PriceChangeId, r.PriceChangeNumber, r.ReasonCodeId, r.ReasonCode, r.Notes, r.CreatedAt, r.CreatedByName, r.IsInEffect, r.RowVersion)).ToList();
    }

    public async Task<SavedPriceLine> SaveLineAsync(int companyId, SavePriceListLine l, bool delete, DateOnly today, int userId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<SavedRow>(Command("sales.usp_PriceListLine_Save", new
        {
            CompanyId = companyId, l.PriceListId, l.Id, l.ItemVariantId, l.ItemId, l.MinQty, l.Price, l.MinPrice,
            ValidFrom = delete ? (DateTime?)null : l.ValidFrom.ToDateTime(TimeOnly.MinValue), ValidTo = Dates.To(l.ValidTo), l.IsTemporary, l.ReasonCodeId,
            l.Notes, Delete = delete, Today = today.ToDateTime(TimeOnly.MinValue), l.RowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);
        return new SavedPriceLine(r.Id, r.RowVersion, r.ItemVariantId, r.ItemId, r.MinQty, r.Price, DateOnly.FromDateTime(r.ValidFrom), Dates.Of(r.ValidTo),
            r.IsTemporary, (PriceListKind)r.Kind);
    }

    private CommandDefinition Command(string procedure, object? parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record RuleRow(int Id, string Code, string Name, decimal Step, decimal? Ending, byte Direction, bool IsSystem, bool IsActive, bool IsUsed,
        byte[] RowVersion);

    private sealed record ListRow(int Id, string Code, string Name, byte Kind, string CurrencyCode, bool PricesIncludeVat, int? ParentPriceListId,
        string? ParentCode, decimal ParentAdjustPct, int? RoundingRuleId, string? RoundingCode, int? PrecisionPolicyId, bool RequiresApproval, DateTime ValidFrom,
        DateTime? ValidTo, int? PartnerId, string? PartnerName, bool IsDefault, bool IsActive, string? Notes, int LineCount, int CustomerCount, int GroupCount,
        int ChildCount, bool IsUsed, byte[] RowVersion);

    private sealed record LineRow(long Id, int PriceListId, string PriceListCode, int? ItemVariantId, string? VariantCode, string? VariantName, int ItemId,
        string ItemCode, string ItemName, byte TargetKind, decimal MinQty, decimal Price, decimal? MinPrice, DateTime ValidFrom, DateTime? ValidTo,
        bool IsTemporary, int? PriceChangeId, string? PriceChangeNumber, int? ReasonCodeId, string? ReasonCode, string? Notes, DateTime CreatedAt,
        string? CreatedByName, bool IsInEffect, byte[] RowVersion);

    private sealed record SavedRow(long Id, byte[] RowVersion, int? ItemVariantId, int? ItemId, decimal MinQty, decimal Price, DateTime ValidFrom,
        DateTime? ValidTo, bool IsTemporary, byte Kind);
}

/// <summary>Citirile motorului de pret: sales.usp_Price_Resolve (TVP, un apel pentru toate liniile) si usp_PriceList_ResolveForDocument.</summary>
public sealed class PriceStore(IDbSession session) : IPriceStore
{
    public async Task<PriceResolution> ResolveAsync(int companyId, int priceListId, IReadOnlyList<PriceLookup> lines, CancellationToken ct)
    {
        var table = new DataTable();
        table.Columns.Add("LineKey", typeof(int));
        table.Columns.Add("ItemVariantId", typeof(int));
        table.Columns.Add("UomId", typeof(int));
        table.Columns.Add("Qty", typeof(decimal));
        table.Columns.Add("PriceDate", typeof(DateTime));
        foreach (var l in lines)
        {
            table.Rows.Add(l.LineKey, l.ItemVariantId, (object?)l.UomId ?? DBNull.Value, l.Qty, l.PriceDate.ToDateTime(TimeOnly.MinValue));
        }

        var parameters = new DynamicParameters(new { CompanyId = companyId, PriceListId = priceListId });
        parameters.Add("Lines", table.AsTableValuedParameter("sales.PriceRequestLineList"));
        using var grid = await session.Connection.QueryMultipleAsync(new CommandDefinition("sales.usp_Price_Resolve", parameters, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        var resolved = (await grid.ReadAsync<ResolvedPriceLine>().ConfigureAwait(false)).ToList();
        var chain = (await grid.ReadAsync<PriceChainLevel>().ConfigureAwait(false)).ToList();
        return new PriceResolution(resolved, chain);
    }

    public Task<int?> ResolvePriceListAsync(int companyId, int partnerId, string currencyCode, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int?>(new CommandDefinition("sales.usp_PriceList_ResolveForDocument",
            new { CompanyId = companyId, PartnerId = partnerId, CurrencyCode = currencyCode }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct));
}

/// <summary>Modificarile de pret prin sales.usp_PriceChange_* (V2 3.3).</summary>
public sealed class PriceChangeStore(IDbSession session) : IPriceChangeStore
{
    public async Task<IReadOnlyList<PriceChangeCandidate>> CandidatesAsync(int companyId, int priceListId, DateOnly onDate, int? sourcePriceListId,
        int? filterItemGroupId, int? filterItemId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<PriceChangeCandidate>(Command("sales.usp_PriceChange_Candidates", new
        {
            CompanyId = companyId, PriceListId = priceListId, OnDate = onDate.ToDateTime(TimeOnly.MinValue), SourcePriceListId = sourcePriceListId,
            FilterItemGroupId = filterItemGroupId, FilterItemId = filterItemId,
        }, ct)).ConfigureAwait(false)).ToList();

    public async Task<IReadOnlyList<PriceChangeDto>> ListAsync(int companyId, int? priceListId, PriceChangeStatus? status, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<HeaderRow>(Command("sales.usp_PriceChange_List",
            new { CompanyId = companyId, PriceListId = priceListId, Status = (byte?)status }, ct)).ConfigureAwait(false);
        return rows.Select(ToDto).ToList();
    }

    public async Task<PriceChangeDetail?> GetAsync(int companyId, int id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_PriceChange_List", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var header = (await grid.ReadAsync<HeaderRow>().ConfigureAwait(false)).SingleOrDefault();
        if (header is null)
        {
            return null;
        }

        var lines = (await grid.ReadAsync<PriceChangeLineDto>().ConfigureAwait(false)).ToList();
        return new PriceChangeDetail(ToDto(header), lines);
    }

    public Task<SalesSaved> SaveAsync(int companyId, SavePriceChange c, string? number, DateOnly today, int userId, CancellationToken ct)
    {
        var table = new DataTable();
        table.Columns.Add("ItemVariantId", typeof(int));
        table.Columns.Add("ItemId", typeof(int));
        table.Columns.Add("MinQty", typeof(decimal));
        table.Columns.Add("OldPrice", typeof(decimal));
        table.Columns.Add("CalculatedPrice", typeof(decimal));
        table.Columns.Add("NewPrice", typeof(decimal));
        table.Columns.Add("MinPrice", typeof(decimal));
        table.Columns.Add("UnitCostRon", typeof(decimal));
        table.Columns.Add("IsExcluded", typeof(bool));
        foreach (var l in c.Lines)
        {
            table.Rows.Add((object?)l.ItemVariantId ?? DBNull.Value, (object?)l.ItemId ?? DBNull.Value, l.MinQty, (object?)l.OldPrice ?? DBNull.Value,
                (object?)l.CalculatedPrice ?? DBNull.Value, l.NewPrice, (object?)l.MinPrice ?? DBNull.Value, DBNull.Value, l.IsExcluded);
        }

        var parameters = new DynamicParameters(new
        {
            CompanyId = companyId, c.Id, Number = number, c.PriceListId, c.Name, EffectiveFrom = c.EffectiveFrom.ToDateTime(TimeOnly.MinValue),
            EffectiveTo = Dates.To(c.EffectiveTo), Method = (byte)c.Method, c.Value, c.SourcePriceListId, c.RoundingRuleId, c.FilterItemGroupId, c.FilterItemId,
            c.Notes, Today = today.ToDateTime(TimeOnly.MinValue), c.RowVersion, UserId = userId,
        });
        parameters.Add("Lines", table.AsTableValuedParameter("sales.PriceChangeLineList"));
        return session.Connection.QuerySingleAsync<SalesSaved>(Command("sales.usp_PriceChange_Save", parameters, ct));
    }

    public Task<SalesSaved> SetStatusAsync(int companyId, int id, byte action, byte[] rowVersion, DateOnly today, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SalesSaved>(Command("sales.usp_PriceChange_SetStatus", new
        {
            CompanyId = companyId, Id = id, Action = action, Today = today.ToDateTime(TimeOnly.MinValue), RowVersion = rowVersion, UserId = userId,
        }, ct));

    public async Task<(SalesSaved Saved, PriceChangeStatus Status)> ApproveAsync(int companyId, int id, byte[] rowVersion, DateOnly today, int userId,
        CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<ApprovedRow>(Command("sales.usp_PriceChange_Approve", new
        {
            CompanyId = companyId, Id = id, Today = today.ToDateTime(TimeOnly.MinValue), RowVersion = rowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);
        return (new SalesSaved(r.Id, r.RowVersion), (PriceChangeStatus)r.Status);
    }

    public async Task<IReadOnlyList<int>> ApplyDueAsync(int companyId, DateOnly today, CancellationToken ct) =>
        (await session.Connection.QueryAsync<int>(Command("sales.usp_PriceChange_ApplyDue",
            new { CompanyId = companyId, Today = today.ToDateTime(TimeOnly.MinValue) }, ct)).ConfigureAwait(false)).ToList();

    public async Task<AppliedPriceChange?> PricesAsync(int companyId, int priceChangeId, CancellationToken ct)
    {
        var rows = (await session.Connection.QueryAsync<PriceRow>(Command("sales.usp_PriceChange_Prices",
            new { CompanyId = companyId, PriceChangeId = priceChangeId }, ct)).ConfigureAwait(false)).ToList();
        if (rows.Count == 0)
        {
            return null;
        }

        return new AppliedPriceChange(rows[0].PriceListId, (PriceListKind)rows[0].Kind, DateOnly.FromDateTime(rows[0].EffectiveFrom),
            [.. rows.Select(r => new PriceChangedItem(r.ItemVariantId, r.ItemId, r.MinQty, r.Price, Dates.Of(r.ValidTo)))]);
    }

    private static PriceChangeDto ToDto(HeaderRow r) => new(r.Id, r.Number, r.PriceListId, r.PriceListCode, r.PriceListName, (PriceListKind)r.PriceListKind,
        r.CurrencyCode, r.Name, DateOnly.FromDateTime(r.EffectiveFrom), Dates.Of(r.EffectiveTo), (PriceChangeMethod)r.Method, r.Value, r.SourcePriceListId,
        r.SourcePriceListCode, r.RoundingRuleId, r.FilterItemGroupId, r.FilterItemId, (PriceChangeStatus)r.Status, r.PreparedBy, r.PreparedByName,
        r.SubmittedAt, r.ApprovedBy, r.ApprovedByName, r.ApprovedAt, r.AppliedAt, r.CancelledAt, r.Notes, r.CreatedAt, r.LineCount, r.RowVersion);

    private CommandDefinition Command(string procedure, object? parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record HeaderRow(int Id, string Number, int PriceListId, string PriceListCode, string PriceListName, byte PriceListKind, string CurrencyCode,
        string Name, DateTime EffectiveFrom, DateTime? EffectiveTo, byte Method, decimal? Value, int? SourcePriceListId, string? SourcePriceListCode,
        int? RoundingRuleId, int? FilterItemGroupId, int? FilterItemId, byte Status, int PreparedBy, string PreparedByName, DateTime? SubmittedAt,
        int? ApprovedBy, string? ApprovedByName, DateTime? ApprovedAt, DateTime? AppliedAt, DateTime? CancelledAt, string? Notes, DateTime CreatedAt,
        int LineCount, byte[] RowVersion);

    private sealed record ApprovedRow(int Id, byte[] RowVersion, byte Status);

    private sealed record PriceRow(int PriceListId, byte Kind, DateTime EffectiveFrom, int? ItemVariantId, int? ItemId, decimal MinQty, decimal Price,
        DateTime? ValidTo);
}

/// <summary>Listele de preturi pentru celelalte module (Stocuri, POS): datele listei, pretul de lista si exportul preturilor in vigoare.</summary>
public sealed class PriceListQueries(IDbSession session, PriceEngine engine) : IPriceListQueries
{
    public async Task<PriceListInfo?> GetAsync(int companyId, int priceListId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleOrDefaultAsync<InfoRow>(new CommandDefinition("sales.usp_PriceList_Info", new { CompanyId = companyId, Id = priceListId },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        return r is null ? null : new PriceListInfo(r.Id, r.CompanyId, r.Code, r.Name, (PriceListKind)r.Kind, r.CurrencyCode, r.PricesIncludeVat, r.IsActive);
    }

    public async Task<decimal?> GetListPriceAsync(int companyId, int priceListId, int itemVariantId, DateOnly date, CancellationToken ct)
    {
        if (await GetAsync(companyId, priceListId, ct).ConfigureAwait(false) is not { } list)
        {
            return null;
        }

        var result = await engine.PriceAsync(new PriceRequest(list.CompanyId, 0, null, SalesDocumentType.SalesOrder, 0, priceListId, date, list.CurrencyCode, null,
            null, 0, null, [], [new PriceRequestLine(1, itemVariantId, null, 0m, null, null, null, null, [])], list.PricesIncludeVat), ct).ConfigureAwait(false);
        return result.Lines[0].ListPrice;
    }

    public async Task<IReadOnlyList<PriceListExportRow>> ExportAsync(int companyId, int priceListId, DateOnly date, CancellationToken ct)
    {
        if (await GetAsync(companyId, priceListId, ct).ConfigureAwait(false) is null)
        {
            return [];
        }

        var rows = await session.Connection.QueryAsync<ExportRow>(new CommandDefinition("sales.usp_PriceList_Export",
            new { PriceListId = priceListId, OnDate = date.ToDateTime(TimeOnly.MinValue) }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct)).ConfigureAwait(false);
        return rows.Select(r => new PriceListExportRow(r.ItemVariantId, r.Sku, r.MinQty, r.Price, r.CurrencyCode, r.PricesIncludeVat,
            DateOnly.FromDateTime(r.ValidFrom), Dates.Of(r.ValidTo))).ToList();
    }

    private sealed record InfoRow(int Id, int CompanyId, string Code, string Name, byte Kind, string CurrencyCode, bool PricesIncludeVat, bool IsActive);

    private sealed record ExportRow(int ItemVariantId, string Sku, decimal MinQty, decimal Price, string CurrencyCode, bool PricesIncludeVat, DateTime ValidFrom,
        DateTime? ValidTo);
}

/// <summary>
/// Jobul zilnic al preturilor (02.03, V2 3.3, la 00:05 ora Romaniei): pe fiecare firma cu setarile Vanzarilor, in contextul de sistem, modificarile
/// aprobate cu data azi intra in vigoare si preturile lor noi se publica (PreturiVanzareModificate).
/// </summary>
public sealed class PriceChangeApplyJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<PriceChangeApplyJob> log)
{
    public const string JobId = "sales-price-changes";

    public const string Schedule = "5 0 * * *";

    public async Task<int> RunAsync(CancellationToken ct)
    {
        IReadOnlyList<int> companies;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var session = scope.ServiceProvider.GetRequiredService<IDbSession>();
            companies = (await session.Connection.QueryAsync<int>(new CommandDefinition("SELECT CompanyId FROM sales.SalesSettings", transaction: session.Transaction,
                cancellationToken: ct)).ConfigureAwait(false)).ToList();
        }

        var today = SalesDays.Today(time);
        var applied = 0;
        foreach (var company in companies)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(company);
            applied += await scope.ServiceProvider.GetRequiredService<MediatR.ISender>().Send(new ApplyDuePriceChanges(today), ct).ConfigureAwait(false);
        }

        log.LogInformation("Prețurile de vânzare: {Count} modificări intrate în vigoare.", applied);
        return applied;
    }
}
