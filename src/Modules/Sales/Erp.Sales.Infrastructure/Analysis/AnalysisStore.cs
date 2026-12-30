using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Finance.Contracts.Settlement;
using Erp.Inventory.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Analysis;
using Erp.Sales.Contracts;
using Erp.Sales.Infrastructure.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Sales.Infrastructure.Analysis;

/// <summary>Rapoartele, tintele, faptul de vanzare, jurnalul de exceptii si drumul documentului prin procedurile sales.usp_Report_*, usp_Fact_* si celelalte V7.</summary>
public sealed class AnalysisStore(IDbSession session) : ISalesAnalysisStore
{
    public async Task<(IReadOnlyList<SalesMarginData> Rows, IReadOnlyList<MarginCostChange> Changes)> GetMarginAsync(int companyId, DateOnly from, DateOnly to,
        byte groupBy, AnalysisScope scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("sales.usp_Report_SalesMargin",
            new { CompanyId = companyId, From = from, To = to, GroupBy = groupBy, scope.AgentId, scope.Team }, ct)).ConfigureAwait(false);
        var rows = (await grid.ReadAsync<SalesMarginData>().ConfigureAwait(false)).ToList();
        var changes = (await grid.ReadAsync<MarginCostChange>().ConfigureAwait(false)).ToList();
        return (rows, changes);
    }

    public async Task<IReadOnlyList<SalesTargetRow>> GetTargetsAsync(int companyId, int year, int month, AnalysisScope scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return (await session.Connection.QueryAsync<TargetRow>(session.Proc("sales.usp_Report_Targets",
                new { CompanyId = companyId, Year = (short)year, Month = (byte)month, scope.AgentId, scope.Team }, ct)).ConfigureAwait(false))
            .Select(r => new SalesTargetRow(r.Id, r.Dimension, r.DimensionId, r.Name, r.Measure, r.TargetValue, r.Realized, null, r.ReachedOn)).ToList();
    }

    public Task SaveTargetsAsync(int companyId, int year, int month, IReadOnlyList<SalesTargetInput> targets, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("sales.usp_SalesTarget_Save",
            new { CompanyId = companyId, Year = (short)year, Month = (byte)month, Targets = JsonSerializer.Serialize(targets), UserId = userId }, ct));

    public Task<int> GenerateTargetsAsync(int companyId, int year, int month, byte dimension, decimal growthPct, int userId, CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<int>(session.Proc("sales.usp_SalesTarget_Generate",
            new { CompanyId = companyId, Year = (short)year, Month = (byte)month, Dimension = dimension, GrowthPct = growthPct, UserId = userId }, ct));

    public async Task<IReadOnlyDictionary<int, int?>> ResolveTargetCodesAsync(int companyId, IReadOnlyList<(int Row, byte Dimension, string Code)> codes,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(codes);
        if (codes.Count == 0)
        {
            return new Dictionary<int, int?>();
        }

        var table = Tvp.Create(("RowNo", typeof(int)), ("Dimension", typeof(byte)), ("Code", typeof(string)));
        foreach (var (row, dimension, code) in codes)
        {
            table.AddRow(row, dimension, code);
        }

        var rows = await session.Connection.QueryAsync<(int RowNo, int? DimensionId)>(session.Proc("sales.usp_SalesTarget_ResolveCodes",
            new { CompanyId = companyId, Codes = table.AsTableValuedParameter("sales.TargetCodeList") }, ct)).ConfigureAwait(false);
        return rows.ToDictionary(r => r.RowNo, r => r.DimensionId);
    }

    public async Task<bool> MarkTargetReachedAsync(int companyId, int id, DateOnly today, CancellationToken ct) =>
        await session.Connection.ExecuteScalarAsync<int>(session.Proc("sales.usp_SalesTarget_MarkReached", new { CompanyId = companyId, Id = id, Today = today }, ct))
            .ConfigureAwait(false) > 0;

    public Task RefreshServiceAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("sales.usp_Service_Update", new { CompanyId = companyId, From = from, To = to }, ct));

    public async Task<(ServiceLevelData Summary, IReadOnlyList<LostSaleRow> Lost, IReadOnlyList<ServiceCustomerData> Customers)> GetServiceLevelAsync(int companyId, DateOnly from, DateOnly to, AnalysisScope scope,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("sales.usp_Report_ServiceLevel",
            new { CompanyId = companyId, From = from, To = to, scope.AgentId, scope.Team }, ct)).ConfigureAwait(false);
        var summary = await grid.ReadSingleAsync<ServiceLevelData>().ConfigureAwait(false);
        var lost = (await grid.ReadAsync<LostSaleRow>().ConfigureAwait(false)).ToList();
        var customers = (await grid.ReadAsync<ServiceCustomerData>().ConfigureAwait(false)).ToList();
        return (summary, lost, customers);
    }

    public async Task<DashboardSource> GetDashboardAsync(int companyId, DateOnly today, AnalysisScope scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("sales.usp_Report_Dashboard",
            new { CompanyId = companyId, Today = today, scope.AgentId, scope.Team }, ct)).ConfigureAwait(false);
        var data = await grid.ReadSingleAsync<DashboardData>().ConfigureAwait(false);
        var months = (await grid.ReadAsync<DashboardMonthData>().ConfigureAwait(false)).ToList();
        var top = (await grid.ReadAsync<DashboardCustomerData>().ConfigureAwait(false)).ToList();
        var agents = (await grid.ReadAsync<DashboardAgentData>().ConfigureAwait(false)).ToList();
        var year = (await grid.ReadAsync<CustomerSalesData>().ConfigureAwait(false)).ToList();
        return new DashboardSource(data, months, top, agents, year);
    }

    public Task<int> FinalizeAsync(int companyId, int year, int month, CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<int>(session.Proc("sales.usp_Fact_Finalize", new { CompanyId = companyId, Year = (short)year, Month = (byte)month }, ct));

    public Task<int> ReassignAsync(int companyId, int fromAgentId, int toAgentId, DateOnly from, DateOnly to, int? partnerId, string reason, int userId,
        CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<int>(session.Proc("sales.usp_Fact_Reassign", new
        {
            CompanyId = companyId, FromAgentId = fromAgentId, ToAgentId = toAgentId, From = from, To = to, PartnerId = partnerId, Reason = reason,
            UserId = userId,
        }, ct));

    public Task<int> ApplyCostAdjustmentAsync(int companyId, Guid eventId, byte adjustmentKind, DateOnly accountingDate, IReadOnlyList<CostAdjustmentShare> lines,
        CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<int>(session.Proc("sales.usp_Fact_ApplyCostAdjustment", new
        {
            CompanyId = companyId, EventId = eventId, AdjustmentKind = adjustmentKind, AccountingDate = accountingDate, Lines = JsonSerializer.Serialize(lines),
        }, ct));

    public Task ApplyCollectionAsync(int companyId, long allocationId, long invoiceId, decimal amountRon, DateOnly collectedOn, bool isUndo, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("sales.usp_Fact_ApplyCollection", new
        {
            CompanyId = companyId, AllocationId = allocationId, InvoiceId = invoiceId, AmountRon = amountRon, CollectedOn = collectedOn, IsUndo = isUndo,
        }, ct));

    public Task LockInvoiceAsync(int companyId, long invoiceId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Sql(
            "SELECT Id FROM sales.SalesInvoice WITH (UPDLOCK, ROWLOCK) WHERE Id = @invoiceId AND CompanyId = @companyId;", new { companyId, invoiceId }, ct));

    public Task<int> SetCollectedAsync(int companyId, IReadOnlyList<InvoiceCollected> invoices, bool onlyMissing, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(invoices);
        var items = Tvp.Create(("InvoiceId", typeof(long)), ("CollectedAmount", typeof(decimal)));
        foreach (var invoice in invoices)
        {
            items.AddRow(invoice.InvoiceId, invoice.Amount);
        }

        return session.Connection.QuerySingleAsync<int>(session.Proc("sales.usp_Invoice_SetCollected",
            new { CompanyId = companyId, Items = items.AsTableValuedParameter("sales.InvoiceCollectedList"), OnlyMissing = onlyMissing }, ct));
    }

    public async Task<IReadOnlyList<long>> ListUncheckedInvoicesAsync(int companyId, int take, CancellationToken ct) =>
        (await session.Connection.QueryAsync<long>(session.Sql(
            "SELECT TOP (@take) Id FROM sales.SalesInvoice WHERE CompanyId = @companyId AND CollectedAmount IS NULL ORDER BY Id;", new { companyId, take }, ct))
            .ConfigureAwait(false)).ToList();

    public Task WriteExceptionAsync(SalesExceptionDto exception, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return session.Connection.ExecuteAsync(session.Proc("sales.usp_ExceptionLog_Write", new
        {
            exception.CompanyId, exception.ExceptionCode, exception.DocType, exception.DocId, exception.DocLineId, exception.PartnerId, exception.AgentId,
            exception.AmountRon, exception.Details, exception.RequestedBy, exception.ApprovedBy, exception.Reason,
            exception.ReasonId,
        }, ct));
    }

    public async Task<IReadOnlyList<SalesExceptionRow>> ListExceptionsAsync(int companyId, DateOnly from, DateOnly to, string? code, int? approvedBy, int? partnerId,
        int skip, int take, CancellationToken ct) =>
        (await session.Connection.QueryAsync<SalesExceptionRow>(session.Proc("sales.usp_ExceptionLog_List", new
        {
            CompanyId = companyId, From = from, To = to,
            ExceptionCode = new DbString { Value = string.IsNullOrWhiteSpace(code) ? null : code, IsAnsi = true, Length = 40 }, ApprovedBy = approvedBy,
            PartnerId = partnerId, Skip = skip, Take = take,
        }, ct)).ConfigureAwait(false)).ToList();

    public async Task<(IReadOnlyList<SalesTraceNodeData> Nodes, IReadOnlyList<SalesTraceAttached> Attached)> GetTraceNodesAsync(int companyId,
        IReadOnlyCollection<(string DocType, long DocId)> docs, DateOnly today, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("sales.usp_Document_Trace", new
        {
            CompanyId = companyId, Docs = JsonSerializer.Serialize(docs.Select(d => new { d.DocType, d.DocId })), Today = today,
        }, ct)).ConfigureAwait(false);
        var nodes = (await grid.ReadAsync<SalesTraceNodeData>().ConfigureAwait(false)).ToList();
        var attached = (await grid.ReadAsync<SalesTraceAttached>().ConfigureAwait(false)).ToList();
        return (nodes, attached);
    }

    public async Task<IReadOnlyList<SalesTraceAttached>> ListCreditSourcesAsync(int companyId, long creditNoteId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<SalesTraceAttached>(session.Proc("sales.usp_CreditNote_Sources", new { CompanyId = companyId, Id = creditNoteId }, ct))
            .ConfigureAwait(false)).ToList();

    public async Task<(SalesOrderLineQuantities Quantities, IReadOnlyList<SalesOrderLineInvoice> Invoices)> GetOrderLineAsync(int companyId, long orderLineId,
        CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("sales.usp_OrderLine_Trace", new { CompanyId = companyId, OrderLineId = orderLineId }, ct))
            .ConfigureAwait(false);
        var quantities = await grid.ReadSingleAsync<SalesOrderLineQuantities>().ConfigureAwait(false);
        var invoices = (await grid.ReadAsync<SalesOrderLineInvoice>().ConfigureAwait(false)).ToList();
        return (quantities, invoices);
    }

    public async Task<ReportSettingsDto> GetSettingsAsync(int companyId, CancellationToken ct) =>
        await session.Connection.QuerySingleOrDefaultAsync<ReportSettingsDto>(session.Proc("sales.usp_ReportSettings_Get", new { CompanyId = companyId }, ct))
            .ConfigureAwait(false)
        ?? throw SalesNotInitialized.Error();

    public async Task<SalesSaved> SaveSettingsAsync(int companyId, SaveReportSettings settings, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var parameters = new DynamicParameters(new
        {
            CompanyId = companyId, settings.ServiceCompleteTolerancePct, settings.ServiceOnTimeLateDays, settings.CommissionCalcDay, settings.InactiveCustomerDays,
            settings.DecliningCustomerPct, settings.ClassAPct, settings.ClassBPct, UserId = userId,
        });
        parameters.Add("RowVersion", settings.RowVersion, DbType.Binary, size: 8);
        var saved = await session.Connection.QuerySingleAsync<SavedRow>(session.Proc("sales.usp_ReportSettings_Save", parameters, ct)).ConfigureAwait(false);
        return new SalesSaved(saved.Id, saved.RowVersion);
    }

    public async Task<CustomerSalesSummaryDto> GetCustomerSummaryAsync(int companyId, int partnerId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<SummaryRow>(session.Proc("sales.usp_CustomerSales_Summary",
            new { CompanyId = companyId, PartnerId = partnerId, From = from, To = to }, ct)).ConfigureAwait(false);
        return new CustomerSalesSummaryDto(partnerId, r.NetAmountRon, r.QtyBase, r.Invoices, r.LastInvoiceDate);
    }

    private sealed record TargetRow(int Id, byte Dimension, int DimensionId, byte Measure, decimal TargetValue, DateOnly? ReachedOn, string? Name, decimal Realized);

    private sealed record SummaryRow(decimal NetAmountRon, decimal QtyBase, int Invoices, DateOnly? LastInvoiceDate);

    private sealed record SavedRow(int Id, byte[] RowVersion);
}

/// <summary>Schemele si extrasele de comision prin sales.usp_CommissionScheme_*, usp_Commission_* si usp_CommissionStatement_*.</summary>
public sealed class CommissionStore(IDbSession session) : ICommissionStore
{
    public async Task<IReadOnlyList<CommissionSchemeDto>> ListSchemesAsync(int companyId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("sales.usp_CommissionScheme_List", new { CompanyId = companyId }, ct)).ConfigureAwait(false);
        var schemes = (await grid.ReadAsync<SchemeRow>().ConfigureAwait(false)).ToList();
        var tiers = (await grid.ReadAsync<TierRow>().ConfigureAwait(false)).ToLookup(t => t.SchemeId);
        var excluded = (await grid.ReadAsync<ExcludedRow>().ConfigureAwait(false)).ToLookup(e => e.SchemeId);
        return schemes.Select(s => new CommissionSchemeDto(s.Id, s.Code, s.Name, s.Basis, s.RatePct, s.TargetBonusPct, s.TargetBonusBasis, s.LateCollectionDays,
            s.ValidFrom, s.ValidTo, s.IsActive, s.RowVersion, s.AgentCount, s.IsLocked,
            [.. tiers[s.Id].Select(t => new CommissionTierDto(t.FromAchievementPct, t.RatePct))],
            [.. excluded[s.Id].Select(e => new CommissionExcludedGroupDto(e.ItemGroupId, e.ItemGroupName))])).ToList();
    }

    public async Task<SalesSaved> SaveSchemeAsync(int companyId, SaveCommissionScheme scheme, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scheme);
        var parameters = new DynamicParameters(new
        {
            CompanyId = companyId, scheme.Id, Code = (scheme.Code ?? string.Empty).Trim(), Name = (scheme.Name ?? string.Empty).Trim(), scheme.Basis, scheme.RatePct,
            scheme.TargetBonusPct, scheme.TargetBonusBasis, scheme.LateCollectionDays, ValidFrom = scheme.ValidFrom,
            ValidTo = scheme.ValidTo, scheme.IsActive,
            Tiers = JsonSerializer.Serialize(scheme.Tiers ?? []), ExcludedGroups = JsonSerializer.Serialize(scheme.ExcludedGroupIds ?? []), UserId = userId,
        });
        parameters.Add("RowVersion", scheme.RowVersion, DbType.Binary, size: 8);
        var saved = await session.Connection.QuerySingleAsync<SavedRow>(session.Proc("sales.usp_CommissionScheme_Save", parameters, ct)).ConfigureAwait(false);
        return new SalesSaved(saved.Id, saved.RowVersion);
    }

    public Task SetAgentSchemeAsync(int companyId, int agentId, int? schemeId, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("sales.usp_SalesAgent_SetCommissionScheme",
            new { CompanyId = companyId, AgentId = agentId, SchemeId = schemeId, UserId = userId }, ct));

    public async Task<CommissionSource> GetSourceAsync(int companyId, int year, int month, int? agentId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("sales.usp_Commission_Source",
            new { CompanyId = companyId, Year = (short)year, Month = (byte)month, AgentId = agentId }, ct)).ConfigureAwait(false);
        var agents = (await grid.ReadAsync<CommissionAgent>().ConfigureAwait(false)).ToList();
        var invoices = (await grid.ReadAsync<CommissionInvoice>().ConfigureAwait(false)).ToList();
        var tiers = (await grid.ReadAsync<TierRow>().ConfigureAwait(false)).GroupBy(t => t.SchemeId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<CommissionTierDto>)[.. g.Select(t => new CommissionTierDto(t.FromAchievementPct, t.RatePct))]);
        return new CommissionSource(agents, invoices, tiers);
    }

    public async Task<SalesDocumentSaved> WriteStatementAsync(int companyId, int agentId, int year, int month, int schemeId, CommissionResult result, DateOnly today,
        int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(result);
        var saved = await session.Connection.QuerySingleAsync<StatementSavedRow>(session.Proc("sales.usp_Commission_Calculate", new
        {
            CompanyId = companyId, AgentId = agentId, Year = (short)year, Month = (byte)month, SchemeId = schemeId, result.RatePct, result.AchievementPct,
            result.BaseAmountRon, result.CommissionRon, result.BonusRon, Lines = JsonSerializer.Serialize(result.Lines), Today = today, UserId = userId,
        }, ct)).ConfigureAwait(false);
        return new SalesDocumentSaved(saved.Id, saved.RowVersion, []);
    }

    public async Task<IReadOnlyList<CommissionStatementItem>> ListStatementsAsync(int companyId, int year, int? month, int? agentUserId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<StatementRow>(session.Proc("sales.usp_CommissionStatement_List",
            new { CompanyId = companyId, Year = (short)year, Month = (byte?)month, AgentUserId = agentUserId }, ct)).ConfigureAwait(false)).Select(Map).ToList();

    public async Task<CommissionStatementDetail?> GetStatementAsync(int companyId, long id, int? agentUserId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("sales.usp_CommissionStatement_List",
            new { CompanyId = companyId, Year = (short)0, AgentUserId = agentUserId, Id = id }, ct)).ConfigureAwait(false);
        var statement = await grid.ReadSingleOrDefaultAsync<StatementRow>().ConfigureAwait(false);
        if (statement is null)
        {
            return null;
        }

        var lines = (await grid.ReadAsync<CommissionStatementLineDto>().ConfigureAwait(false)).ToList();
        return new CommissionStatementDetail(Map(statement), lines);
    }

    public async Task<SalesDocumentSaved> SetStatementStatusAsync(int companyId, long id, byte status, byte[] rowVersion, int userId, CancellationToken ct)
    {
        var parameters = new DynamicParameters(new { CompanyId = companyId, Id = id, Status = status, UserId = userId });
        parameters.Add("RowVersion", rowVersion, DbType.Binary, size: 8);
        var saved = await session.Connection.QuerySingleAsync<StatementSavedRow>(session.Proc("sales.usp_CommissionStatement_SetStatus", parameters, ct)).ConfigureAwait(false);
        return new SalesDocumentSaved(saved.Id, saved.RowVersion, []);
    }

    public async Task<byte> GetCalcDayAsync(int companyId, CancellationToken ct) =>
        (await session.Connection.QuerySingleOrDefaultAsync<ReportSettingsDto>(session.Proc("sales.usp_ReportSettings_Get", new { CompanyId = companyId }, ct))
            .ConfigureAwait(false))?.CommissionCalcDay ?? 3;

    private static CommissionStatementItem Map(StatementRow s) => new(s.Id, s.Number, s.AgentId, s.AgentName, s.EmployeeId, s.AgentPartnerId, s.AgentKind, s.Year,
        s.Month, s.SchemeId, s.SchemeCode, s.SchemeName, s.Basis, s.RatePct, s.AchievementPct, s.BaseAmountRon, s.CommissionRon, s.BonusRon, s.AdjustmentRon, s.TotalRon,
        s.Status, s.CalculatedAt, s.ApprovedAt, s.ApprovedByName, s.ExportedAt, s.RowVersion);

    private sealed record SchemeRow(int Id, string Code, string Name, byte Basis, decimal? RatePct, decimal? TargetBonusPct, byte? TargetBonusBasis,
        short LateCollectionDays, DateOnly ValidFrom, DateOnly? ValidTo, bool IsActive, byte[] RowVersion, int AgentCount, bool IsLocked);

    private sealed record TierRow(int SchemeId, decimal FromAchievementPct, decimal RatePct);

    private sealed record ExcludedRow(int SchemeId, int ItemGroupId, string? ItemGroupName);

    private sealed record StatementRow(long Id, string Number, int AgentId, string AgentName, int? EmployeeId, int? AgentPartnerId, byte AgentKind, short Year,
        byte Month, int SchemeId, string SchemeCode, string SchemeName, byte Basis, decimal RatePct, decimal? AchievementPct, decimal BaseAmountRon,
        decimal CommissionRon, decimal BonusRon, decimal AdjustmentRon, decimal TotalRon, byte Status, DateTime CalculatedAt, DateTime? ApprovedAt,
        string? ApprovedByName, DateTime? ExportedAt, byte[] RowVersion);

    private sealed record StatementSavedRow(long Id, byte[] RowVersion);

    private sealed record SavedRow(int Id, byte[] RowVersion);
}

/// <summary>
/// Consumatorii faptului de vanzare (02.03, V7 5.2): CostStocAjustat corecteaza costul randurilor (provizorii) sau scrie randuri de ajustare (definitive);
/// AlocareInregistrata trece incasarea pe randurile facturii si suma incasata, cu starea care vine din ea, pe factura (V5 3.1). Idempotenti: evenimentul,
/// respectiv alocarea, nu se aplica de doua ori, iar suma incasata e cea din Finante din clipa prelucrarii, oricare ar fi ordinea mesajelor.
/// </summary>
public sealed class SalesFactEvents(IDbSession session, ISalesAnalysisStore store, IOpenItemAllocationQuery allocations)
    : IIntegrationEventHandler<CostStocAjustat>, IIntegrationEventHandler<AlocareInregistrata>
{
    public async Task HandleAsync(CostStocAjustat evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        // Costul vanzarii: la felurile 1 si 2 liniile poarta schimbarea valorii stocului, deci costul se schimba invers; la 3 si 4, numai liniile de cheltuiala.
        var stockChange = evt.AdjustmentKind is 1 or 2;
        var lines = evt.Lines.Where(l => l.SourceMovementId is not null && l.Amount != 0m && (stockChange || l.TargetKind == "Expense"))
            .GroupBy(l => l.SourceMovementId!.Value).Select(g => new CostAdjustmentShare(g.Key, g.Sum(l => stockChange ? -l.Amount : l.Amount))).ToList();
        if (lines.Count > 0)
        {
            await store.ApplyCostAdjustmentAsync(evt.CompanyId, evt.EventId, evt.AdjustmentKind, evt.AccountingDate, lines, ct).ConfigureAwait(false);
        }
    }

    public async Task HandleAsync(AlocareInregistrata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        if (evt.Role != PartnerRole.Customer)
        {
            return;
        }

        foreach (var (item, amount) in new[] { (evt.DebitOpenItem, evt.AmountRonDebit), (evt.CreditOpenItem, evt.AmountRonCredit) })
        {
            if (item.SourceDocumentType is SalesDocumentTypes.Invoice or SalesDocumentTypes.CreditNote)
            {
                // Blocata pana la sfarsitul tranzactiei: suma citita mai jos e si cea scrisa, chiar daca alt mesaj al ei lucreaza in paralel.
                await store.LockInvoiceAsync(evt.CompanyId, item.SourceDocumentId, ct).ConfigureAwait(false);
                await store.ApplyCollectionAsync(evt.CompanyId, evt.AllocationId, item.SourceDocumentId, amount, evt.AllocationDate, evt.IsUndo, ct).ConfigureAwait(false);
                var collected = await allocations.GetAllocatedAmountAsync(evt.CompanyId, item.SourceDocumentType, item.SourceDocumentId, ct).ConfigureAwait(false);
                await store.SetCollectedAsync(evt.CompanyId, [new InvoiceCollected(item.SourceDocumentId, collected)], onlyMissing: false, ct).ConfigureAwait(false);
            }
        }
    }
}

/// <summary>
/// Jobul zilnic al analizelor (02.03, V7 3.3, 3.4, la 00:40 ora Romaniei): pe fiecare firma cu setarile Vanzarilor, in contextul de sistem, marcheaza tintele
/// atinse (TintaDepasita) si, din ziua CommissionCalcDay, calculeaza extrasele de comision ale lunii trecute care lipsesc. Intai, facturile dinaintea sumei
/// incasate isi iau suma si starea din Finante (V5 3.1, R261), in loturi; dupa prima rulare nu mai e niciuna.
/// </summary>
public sealed class SalesAnalysisJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<SalesAnalysisJob> log)
{
    public const string JobId = "sales-analysis";

    public const string Schedule = "40 0 * * *";

    public async Task<int> RunAsync(CancellationToken ct)
    {
        IReadOnlyList<int> companies;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var session = scope.ServiceProvider.GetRequiredService<IDbSession>();
            companies = (await session.Connection.QueryAsync<int>(session.Sql("SELECT CompanyId FROM sales.SalesSettings", null, ct)).ConfigureAwait(false)).ToList();
        }

        var today = SalesDays.Today(time);
        var (targets, statements, invoices) = (0, 0, 0);
        foreach (var company in companies)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(company);
            var sender = scope.ServiceProvider.GetRequiredService<MediatR.ISender>();
            var store = scope.ServiceProvider.GetRequiredService<ISalesAnalysisStore>();
            while ((await store.ListUncheckedInvoicesAsync(company, 1, ct).ConfigureAwait(false)).Count > 0)
            {
                invoices += await sender.Send(new CheckOlderInvoicesCollected(), ct).ConfigureAwait(false);
            }

            targets += await sender.Send(new CheckSalesTargets(today), ct).ConfigureAwait(false);
            statements += await sender.Send(new CalculateDueCommissionStatements(today), ct).ConfigureAwait(false);
        }

        log.LogInformation("Analizele vânzărilor: {Targets} ținte atinse, {Statements} extrase de comision calculate, {Invoices} facturi vechi verificate.", targets,
            statements, invoices);
        return targets + statements + invoices;
    }
}

/// <summary>
/// Inchiderea lunii in Stocuri (LunaStocInchisa, S3 5.1): randurile faptului de vanzare ale lunii si ale celor dinainte devin definitive
/// (02.03, V7 regula 3 si 5.2). Dupa inchidere corectiile de cost intra in prima luna deschisa (S3 regula 6), ca randuri de ajustare.
/// Idempotent: randurile deja definitive sunt sarite.
/// </summary>
public sealed class FinalizeSalesFactOnClose(IDbSession session, ISalesAnalysisStore store) : IIntegrationEventHandler<LunaStocInchisa>
{
    public async Task HandleAsync(LunaStocInchisa evt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(evt);
        session.RequireTransaction();
        await store.FinalizeAsync(evt.CompanyId, evt.Year, evt.Month, ct).ConfigureAwait(false);
    }
}
