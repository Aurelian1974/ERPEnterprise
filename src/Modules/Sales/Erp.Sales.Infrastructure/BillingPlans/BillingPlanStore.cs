using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Sales.Application.BillingPlans;
using Erp.Sales.Contracts;

namespace Erp.Sales.Infrastructure.BillingPlans;

/// <summary>Planurile de facturare recurenta prin sales.usp_BillingPlan_* (V5 3.6).</summary>
public sealed class BillingPlanStore(IDbSession session) : IBillingPlanStore
{
    public async Task<IReadOnlyList<BillingPlanRow>> ListAsync(int companyId, BillingPlanStatus? status, int? partnerId, string? search, DateOnly onDate,
        CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_BillingPlan_List",
            new { CompanyId = companyId, Status = (byte?)status, PartnerId = partnerId, Search = search, OnDate = Day(onDate) }, ct)).ConfigureAwait(false);
        var plans = (await grid.ReadAsync<ListRow>().ConfigureAwait(false)).ToList();
        var lines = (await grid.ReadAsync<ListLineRow>().ConfigureAwait(false))
            .ToLookup(l => l.PlanId, l => new BillingPlanAmountLine(l.Qty, l.UnitPrice, OfN(l.ValidFrom), OfN(l.ValidTo)));
        return [.. plans.Select(r => new BillingPlanRow(r.Id, r.Number, r.PartnerId, r.PartnerName, r.ContractRef, r.CurrencyCode.Trim(), (BillingFrequency)r.Frequency,
                r.IntervalCount, Of(r.StartDate), OfN(r.EndDate), OfN(r.NextBillingDate), (BillingPlanStatus)r.Status,
                BillingIndexation.PeriodAmount(Of(r.NextPeriodStart ?? r.StartDate), lines[r.Id]), r.AutoValidate, r.Indexation, OfN(r.NextIndexationDate), r.IndexationDue))];
    }

    public async Task<BillingPlanDetail?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_BillingPlan_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var h = (await grid.ReadAsync<HeaderRow>().ConfigureAwait(false)).SingleOrDefault();
        if (h is null)
        {
            return null;
        }

        var header = new BillingPlanHeaderDto(h.Id, h.Number, h.PartnerId, h.PartnerName, h.ContractRef, h.CurrencyCode.Trim(), (BillingFrequency)h.Frequency,
            h.IntervalCount, h.BillingDay, h.BillingMode, Of(h.StartDate), OfN(h.EndDate), OfN(h.NextPeriodStart), OfN(h.NextBillingDate),
            OfN(h.LastBilledPeriodEnd), h.Indexation, h.IndexationPct, OfN(h.NextIndexationDate), h.AutoValidate, h.PaymentTermDays, h.PaymentMethodId,
            h.CostCenterId, h.ProjectId, h.Notes, h.SuspendReason, (BillingPlanStatus)h.Status, h.CreatedAt, h.RowVersion, h.IndexationCurrency?.Trim(),
            h.IndexationBaseRate);
        var lines = (await grid.ReadAsync<LineRow>().ConfigureAwait(false)).Select(l => new BillingPlanLineDto(l.Id, l.LineNo, l.ItemVariantId, l.VariantCode,
            l.VariantName, l.LineText, l.UomId, l.UomCode.Trim(), l.Qty, l.UnitPrice, l.VatRateId, OfN(l.ValidFrom), OfN(l.ValidTo), l.CostCenterId, l.ProjectId))
            .ToList();
        var indexations = (await grid.ReadAsync<IndexRow>().ConfigureAwait(false))
            .Select(i => new BillingPlanIndexationDto(Of(i.EffectiveFrom), i.Pct, i.Source, i.AmountBefore, i.AmountAfter, i.CreatedAt, i.Reference)).ToList();
        var invoices = (await grid.ReadAsync<InvoiceRow>().ConfigureAwait(false)).Select(i => new BillingPlanInvoiceDto(i.InvoiceId, i.Number, Of(i.DocDate),
            Of(i.PeriodFrom), Of(i.PeriodTo), i.TotalAmount, (SalesInvoiceStatus)i.Status)).ToList();
        return new BillingPlanDetail(header, lines, indexations, invoices);
    }

    public async Task<(long Id, byte[] RowVersion)> SaveAsync(int companyId, SaveBillingPlan plan, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var r = await session.Connection.QuerySingleAsync<SavedRow>(Command("sales.usp_BillingPlan_Save", new
        {
            CompanyId = companyId, Header = JsonSerializer.Serialize(plan with { Lines = [], RowVersion = null }), Lines = JsonSerializer.Serialize(plan.Lines),
            plan.RowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);
        return (r.Id, r.RowVersion);
    }

    public Task<byte[]> SetScheduleAsync(int companyId, long id, BillingPlanSchedule schedule, byte[]? rowVersion, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        return session.Connection.QuerySingleAsync<byte[]>(Command("sales.usp_BillingPlan_SetSchedule", new
        {
            CompanyId = companyId, Id = id, Status = (byte)schedule.Status, NextPeriodStart = Day(schedule.NextPeriodStart),
            NextBillingDate = Day(schedule.NextBillingDate), LastBilledPeriodEnd = Day(schedule.LastBilledPeriodEnd),
            NextIndexationDate = Day(schedule.NextIndexationDate), schedule.SuspendReason, Number = schedule.Number?.Formatted, schedule.Number?.Prefix,
            Year = (short?)schedule.Number?.Year, schedule.IndexationBaseRate, RowVersion = rowVersion, UserId = userId,
        }, ct));
    }

    public Task<byte[]> IndexAsync(int companyId, long id, DateOnly effectiveFrom, decimal pct, byte source, string? reference, decimal? baseRate, int userId,
        CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("sales.usp_BillingPlan_Index", new
        {
            CompanyId = companyId, Id = id, EffectiveFrom = Day(effectiveFrom), Pct = pct, Source = source, UserId = userId, Reference = reference,
            BaseRate = baseRate,
        }, ct));

    public Task DeleteAsync(int companyId, long id, byte[] rowVersion, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("sales.usp_BillingPlan_Delete", new { CompanyId = companyId, Id = id, RowVersion = rowVersion }, ct));

    public async Task<IReadOnlyList<long>> DueAsync(int companyId, DateOnly onDate, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<long>(Command("sales.usp_BillingPlan_Due", new { CompanyId = companyId, OnDate = Day(onDate) }, ct))
            .ConfigureAwait(false)];

    public async Task<IReadOnlyList<BillingForecastPlan>> ForecastAsync(int companyId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_BillingPlan_Forecast", new { CompanyId = companyId }, ct))
            .ConfigureAwait(false);
        var plans = (await grid.ReadAsync<ForecastRow>().ConfigureAwait(false)).ToList();
        var lines = (await grid.ReadAsync<ForecastLineRow>().ConfigureAwait(false)).ToLookup(l => l.PlanId);
        return [.. plans.Select(p => new BillingForecastPlan(p.Id, p.Number, p.PartnerId, p.CurrencyCode.Trim(), (BillingFrequency)p.Frequency, p.IntervalCount,
            p.BillingDay, p.BillingMode, OfN(p.EndDate), Of(p.NextPeriodStart), p.Indexation, p.IndexationPct, OfN(p.NextIndexationDate), p.PaymentTermDays,
            [.. lines[p.Id].Select(l => new BillingForecastLine(l.Qty, l.UnitPrice, l.VatPercent, OfN(l.ValidFrom), OfN(l.ValidTo)))]))];
    }

    private static DateTime Day(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    private static DateTime? Day(DateOnly? d) => d?.ToDateTime(TimeOnly.MinValue);

    private static DateOnly Of(DateTime d) => DateOnly.FromDateTime(d);

    private static DateOnly? OfN(DateTime? d) => d is { } v ? DateOnly.FromDateTime(v) : null;

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record SavedRow(long Id, byte[] RowVersion);

    private sealed record ListRow(long Id, string? Number, int PartnerId, string PartnerName, string? ContractRef, string CurrencyCode, byte Frequency,
        byte IntervalCount, DateTime StartDate, DateTime? EndDate, DateTime? NextBillingDate, byte Status, DateTime? NextPeriodStart, bool AutoValidate,
        byte Indexation, DateTime? NextIndexationDate, bool IndexationDue);

    private sealed record ListLineRow(long PlanId, decimal Qty, decimal UnitPrice, DateTime? ValidFrom, DateTime? ValidTo);

    private sealed record HeaderRow(long Id, string? Number, int PartnerId, string PartnerName, string? ContractRef, string CurrencyCode, byte Frequency,
        byte IntervalCount, byte BillingDay, byte BillingMode, DateTime StartDate, DateTime? EndDate, DateTime? NextPeriodStart, DateTime? NextBillingDate,
        DateTime? LastBilledPeriodEnd, byte Indexation, decimal? IndexationPct, DateTime? NextIndexationDate, bool AutoValidate, short? PaymentTermDays,
        int? PaymentMethodId, int? CostCenterId, int? ProjectId, string? Notes, string? SuspendReason, byte Status, DateTime CreatedAt, byte[] RowVersion,
        string? IndexationCurrency, decimal? IndexationBaseRate);

    private sealed record LineRow(long Id, short LineNo, int? ItemVariantId, string? VariantCode, string? VariantName, string? LineText, int UomId, string UomCode,
        decimal Qty, decimal UnitPrice, int VatRateId, DateTime? ValidFrom, DateTime? ValidTo, int? CostCenterId, int? ProjectId);

    private sealed record IndexRow(DateTime EffectiveFrom, decimal Pct, byte Source, decimal AmountBefore, decimal AmountAfter, DateTime CreatedAt, string? Reference);

    private sealed record ForecastRow(long Id, string? Number, int PartnerId, string CurrencyCode, byte Frequency, byte IntervalCount, byte BillingDay,
        byte BillingMode, DateTime? EndDate, DateTime NextPeriodStart, byte Indexation, decimal? IndexationPct, DateTime? NextIndexationDate,
        short PaymentTermDays);

    private sealed record ForecastLineRow(long PlanId, decimal Qty, decimal UnitPrice, decimal VatPercent, DateTime? ValidFrom, DateTime? ValidTo);

    private sealed record InvoiceRow(long InvoiceId, string? Number, DateTime DocDate, DateTime PeriodFrom, DateTime PeriodTo, decimal TotalAmount, byte Status);
}

/// <summary>Indicii preturilor de consum prin sales.usp_ConsumerPriceIndex_* (V5 3.6).</summary>
public sealed class ConsumerPriceIndexStore(IDbSession session) : IConsumerPriceIndexStore
{
    public async Task<IReadOnlyList<ConsumerPriceIndexDto>> ListAsync(CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<ConsumerPriceIndexDto>(new CommandDefinition("sales.usp_ConsumerPriceIndex_List", null, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)];

    public Task<ConsumerPriceIndexDto> SaveAsync(short year, decimal pct, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<ConsumerPriceIndexDto>(new CommandDefinition("sales.usp_ConsumerPriceIndex_Save",
            new { Year = year, Pct = pct, UserId = userId }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));
}
