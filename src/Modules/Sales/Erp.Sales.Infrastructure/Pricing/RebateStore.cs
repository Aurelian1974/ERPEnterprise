using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Credits;
using Erp.Sales.Application.Pricing;
using Erp.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Sales.Infrastructure.Pricing;

/// <summary>Acordurile de rabat, rulajul, estimarea si deconturile prin sales.usp_RebateAgreement_*, usp_Rebate_Turnover si usp_RebateSettlement_*.</summary>
public sealed class RebateStore(IDbSession session) : IRebateStore
{
    public async Task<IReadOnlyList<RebateAgreementListItem>> ListAsync(int companyId, int? partnerId, RebateAgreementStatus? status, CancellationToken ct) =>
        (await session.Connection.QueryAsync<ListRow>(Command("sales.usp_RebateAgreement_List",
            new { CompanyId = companyId, PartnerId = partnerId, Status = (byte?)status }, ct)).ConfigureAwait(false))
        .Select(r => new RebateAgreementListItem(r.Id, r.Code, r.Name, r.PartnerId, r.PartnerName, (RebatePeriodKind)r.PeriodKind, (RebateBasis)r.Basis,
            r.IsRetroactive, Day(r.ValidFrom), Day(r.ValidTo), (RebateAgreementStatus)r.Status,
            r.PeriodStart is { } start
                ? new RebateAccrualDto(Day(start), Day(r.PeriodEnd!.Value), Day(r.AccrualDate!.Value), r.Turnover ?? 0m, r.TierPct ?? 0m, r.RebateAmount ?? 0m,
                    r.NextThreshold)
                : null)).ToList();

    public async Task<RebateAgreementDto?> GetAsync(int companyId, int id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_RebateAgreement_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var r = await grid.ReadSingleOrDefaultAsync<AgreementRow>().ConfigureAwait(false);
        if (r is null)
        {
            return null;
        }

        var targets = (await grid.ReadAsync<TargetRow>().ConfigureAwait(false)).Select(t => new DiscountTargetDto(t.TargetKind, t.TargetId, t.IsExcluded, t.TargetName))
            .ToList();
        var tiers = (await grid.ReadAsync<TierRow>().ConfigureAwait(false)).Select(t => new DiscountTier(t.Threshold, t.Value)).ToList();
        var accrual = await grid.ReadSingleOrDefaultAsync<AccrualRow>().ConfigureAwait(false);
        return new RebateAgreementDto(r.Id, r.Code, r.Name, r.PartnerId, r.PartnerName, (RebatePeriodKind)r.PeriodKind, (RebateBasis)r.Basis, r.IsRetroactive,
            Day(r.ValidFrom), Day(r.ValidTo), (RebateAgreementStatus)r.Status, r.Notes, r.RowVersion, targets, tiers,
            accrual is null ? null : new RebateAccrualDto(Day(accrual.PeriodStart), Day(accrual.PeriodEnd), Day(accrual.AccrualDate), accrual.Turnover,
                accrual.TierPct, accrual.RebateAmount, accrual.NextThreshold));
    }

    public async Task<SalesSaved> SaveAsync(int companyId, SaveRebateAgreement agreement, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(agreement);
        var targets = new DataTable();
        targets.Columns.Add("TargetKind", typeof(byte));
        targets.Columns.Add("TargetId", typeof(int));
        targets.Columns.Add("IsExcluded", typeof(bool));
        foreach (var t in agreement.Targets ?? [])
        {
            targets.Rows.Add(t.TargetKind, t.TargetId, t.IsExcluded);
        }

        var tiers = new DataTable();
        tiers.Columns.Add("Threshold", typeof(decimal));
        tiers.Columns.Add("Value", typeof(decimal));
        foreach (var t in agreement.Tiers ?? [])
        {
            tiers.Rows.Add(t.Threshold, t.Value);
        }

        var parameters = new DynamicParameters(new
        {
            CompanyId = companyId, agreement.Id, Code = agreement.Code.Trim(), Name = agreement.Name.Trim(), agreement.PartnerId,
            PeriodKind = (byte)agreement.PeriodKind, Basis = (byte)agreement.Basis, agreement.IsRetroactive, ValidFrom = Date(agreement.ValidFrom),
            ValidTo = Date(agreement.ValidTo), Notes = string.IsNullOrWhiteSpace(agreement.Notes) ? null : agreement.Notes.Trim(), agreement.RowVersion,
            UserId = userId,
        });
        parameters.Add("Targets", targets.AsTableValuedParameter("sales.DiscountTargetList"));
        parameters.Add("Tiers", tiers.AsTableValuedParameter("sales.DiscountTierList"));
        var r = await session.Connection.QuerySingleAsync<SavedRow>(Command("sales.usp_RebateAgreement_Save", parameters, ct)).ConfigureAwait(false);
        return new SalesSaved(r.Id, r.RowVersion);
    }

    public async Task<SalesSaved> SetStatusAsync(int companyId, int id, RebateAgreementStatus status, byte[] rowVersion, int userId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<SavedRow>(Command("sales.usp_RebateAgreement_SetStatus",
            new { CompanyId = companyId, Id = id, Status = (byte)status, RowVersion = rowVersion, UserId = userId }, ct)).ConfigureAwait(false);
        return new SalesSaved(r.Id, r.RowVersion);
    }

    public async Task<ActiveRebates> ActiveAsync(int companyId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_RebateAgreement_Active", new { CompanyId = companyId }, ct))
            .ConfigureAwait(false);
        var settings = await grid.ReadSingleAsync<SettingsRow>().ConfigureAwait(false);
        var agreements = (await grid.ReadAsync<ActiveRow>().ConfigureAwait(false)).ToList();
        var tiers = (await grid.ReadAsync<ActiveTierRow>().ConfigureAwait(false)).ToLookup(t => t.AgreementId);
        var settled = (await grid.ReadAsync<SettledRow>().ConfigureAwait(false)).ToLookup(s => s.AgreementId, s => Day(s.PeriodFrom));
        return new ActiveRebates(settings.RebateSettlementDay,
            [.. agreements.Select(a => new ActiveRebateAgreement(a.Id, a.Code, a.PartnerId, (RebatePeriodKind)a.PeriodKind, (RebateBasis)a.Basis, a.IsRetroactive,
                Day(a.ValidFrom), Day(a.ValidTo), [.. tiers[a.Id].Select(t => new DiscountTier(t.Threshold, t.Pct))], settled[a.Id].ToHashSet()))]);
    }

    public async Task<RebateTurnover> TurnoverAsync(int companyId, int agreementId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_Rebate_Turnover",
            new { CompanyId = companyId, AgreementId = agreementId, From = Date(from), To = Date(to) }, ct)).ConfigureAwait(false);
        var total = await grid.ReadSingleAsync<TurnoverRow>().ConfigureAwait(false);
        var bases = (await grid.ReadAsync<CreditPeriodBase>().ConfigureAwait(false)).ToList();
        return new RebateTurnover(total.NetAmountRon, total.QtyBase, total.AlreadyGranted, bases);
    }

    public Task WriteAccrualAsync(int companyId, int agreementId, RebateAccrualDto accrual, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(accrual);
        return session.Connection.ExecuteAsync(Command("sales.usp_RebateAccrual_Write", new
        {
            CompanyId = companyId, AgreementId = agreementId, PeriodStart = Date(accrual.PeriodStart), PeriodEnd = Date(accrual.PeriodEnd),
            AccrualDate = Date(accrual.AccrualDate), accrual.Turnover, accrual.TierPct, accrual.RebateAmount, accrual.NextThreshold,
        }, ct));
    }

    public async Task<SalesDocumentSaved> CalculateAsync(int companyId, int agreementId, DateOnly from, DateOnly to, DateOnly today, RebateTurnover turnover,
        RebateComputation computed, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(turnover);
        ArgumentNullException.ThrowIfNull(computed);
        var vat = new DataTable();
        vat.Columns.Add("VatRateId", typeof(int));
        vat.Columns.Add("VatPercent", typeof(decimal));
        vat.Columns.Add("VatCategoryCode", typeof(string));
        vat.Columns.Add("VatExemptionReasonId", typeof(int));
        vat.Columns.Add("BaseAmount", typeof(decimal));
        vat.Columns.Add("RebateAmount", typeof(decimal));
        foreach (var v in computed.Vat)
        {
            vat.Rows.Add(v.VatRateId, v.VatPercent, v.VatCategoryCode, (object?)v.VatExemptionReasonId ?? DBNull.Value, v.BaseAmount, v.RebateAmount);
        }

        var parameters = new DynamicParameters(new
        {
            CompanyId = companyId, AgreementId = agreementId, PeriodFrom = Date(from), PeriodTo = Date(to), Today = Date(today), TurnoverNet = computed.Measure,
            computed.TierPct, computed.RebateAmount, turnover.AlreadyGranted, UserId = userId,
        });
        parameters.Add("Vat", vat.AsTableValuedParameter("sales.RebateVatList"));
        return Saved(await session.Connection.QuerySingleAsync<SettlementSavedRow>(Command("sales.usp_RebateSettlement_Calculate", parameters, ct))
            .ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<RebateSettlementDto>> ListSettlementsAsync(int companyId, RebateSettlementStatus? status, int? agreementId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<SettlementRow>(Command("sales.usp_RebateSettlement_List",
            new { CompanyId = companyId, Status = (byte?)status, AgreementId = agreementId }, ct)).ConfigureAwait(false)).Select(r => Map(r, [])).ToList();

    public async Task<RebateSettlementDto?> GetSettlementAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_RebateSettlement_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var r = await grid.ReadSingleOrDefaultAsync<SettlementRow>().ConfigureAwait(false);
        return r is null ? null : Map(r, (await grid.ReadAsync<RebateVatDto>().ConfigureAwait(false)).ToList());
    }

    public async Task<SalesDocumentSaved> ApproveAsync(int companyId, long id, byte[] rowVersion, int userId, CancellationToken ct) =>
        Saved(await session.Connection.QuerySingleAsync<SettlementSavedRow>(Command("sales.usp_RebateSettlement_Approve",
            new { CompanyId = companyId, Id = id, RowVersion = rowVersion, UserId = userId }, ct)).ConfigureAwait(false));

    public async Task<byte[]> SetCreditNoteAsync(int companyId, long id, long creditNoteId, byte[] rowVersion, CancellationToken ct) =>
        await session.Connection.QuerySingleAsync<byte[]>(Command("sales.usp_RebateSettlement_SetCreditNote",
            new { CompanyId = companyId, Id = id, CreditNoteId = creditNoteId, RowVersion = rowVersion }, ct)).ConfigureAwait(false);

    private static RebateSettlementDto Map(SettlementRow r, IReadOnlyList<RebateVatDto> vat) =>
        new(r.Id, r.AgreementId, r.AgreementCode, r.AgreementName, r.PartnerId, r.PartnerName, (RebateBasis)r.Basis, Day(r.PeriodFrom), Day(r.PeriodTo),
            r.TurnoverNet, r.TierPct, r.RebateAmount, r.AlreadyGranted, r.ToGrant, (RebateSettlementStatus)r.Status, r.ApprovedAt, r.ApprovedByName, r.CreditNoteId,
            r.CreditNoteNumber, r.RowVersion, vat);

    private static SalesDocumentSaved Saved(SettlementSavedRow r) => new(r.Id, r.RowVersion, []);

    private static DateOnly Day(DateTime value) => DateOnly.FromDateTime(value);

    private static DateTime Date(DateOnly value) => value.ToDateTime(TimeOnly.MinValue);

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record ListRow(int Id, string Code, string Name, int PartnerId, string PartnerName, byte PeriodKind, byte Basis, bool IsRetroactive,
        DateTime ValidFrom, DateTime ValidTo, byte Status, DateTime? PeriodStart, DateTime? PeriodEnd, DateTime? AccrualDate, decimal? Turnover, decimal? TierPct,
        decimal? RebateAmount, decimal? NextThreshold);

    private sealed record AgreementRow(int Id, string Code, string Name, int PartnerId, string PartnerName, byte PeriodKind, byte Basis, bool IsRetroactive,
        DateTime ValidFrom, DateTime ValidTo, byte Status, string? Notes, byte[] RowVersion);

    private sealed record TargetRow(byte TargetKind, int TargetId, bool IsExcluded, string? TargetName);

    private sealed record TierRow(decimal Threshold, decimal Value);

    private sealed record AccrualRow(DateTime PeriodStart, DateTime PeriodEnd, DateTime AccrualDate, decimal Turnover, decimal TierPct, decimal RebateAmount,
        decimal? NextThreshold);

    private sealed record SettingsRow(byte RebateSettlementDay, bool RebateAccrualEnabled);

    private sealed record ActiveRow(int Id, string Code, int PartnerId, byte PeriodKind, byte Basis, bool IsRetroactive, DateTime ValidFrom, DateTime ValidTo);

    private sealed record ActiveTierRow(int AgreementId, decimal Threshold, decimal Pct);

    private sealed record SettledRow(int AgreementId, DateTime PeriodFrom);

    private sealed record TurnoverRow(decimal NetAmountRon, decimal QtyBase, decimal AlreadyGranted);

    private sealed record SettlementRow(long Id, int AgreementId, string AgreementCode, string AgreementName, int PartnerId, string PartnerName, byte Basis,
        DateTime PeriodFrom, DateTime PeriodTo, decimal TurnoverNet, decimal TierPct, decimal RebateAmount, decimal AlreadyGranted, decimal ToGrant, byte Status,
        DateTime? ApprovedAt, string? ApprovedByName, long? CreditNoteId, string? CreditNoteNumber, byte[] RowVersion);

    private sealed record SettlementSavedRow(long Id, byte[] RowVersion);

    private sealed record SavedRow(int Id, byte[] RowVersion);
}

/// <summary>
/// Jobul zilnic al rabaturilor (02.03, V2 3.11 si V6 3.5, la 00:20 ora Romaniei): pe fiecare firma cu setarile Vanzarilor, in contextul de sistem, scrie
/// estimarea perioadei curente a acordurilor active si calculeaza deconturile perioadelor incheiate, din ziua RebateSettlementDay.
/// </summary>
public sealed class RebateJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<RebateJob> log)
{
    public const string JobId = "sales-rebates";

    public const string Schedule = "20 0 * * *";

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
        var (accrued, settled) = (0, 0);
        foreach (var company in companies)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(company);
            var sender = scope.ServiceProvider.GetRequiredService<MediatR.ISender>();
            accrued += await sender.Send(new AccrueRebates(today), ct).ConfigureAwait(false);
            settled += await sender.Send(new CalculateRebateSettlements(today), ct).ConfigureAwait(false);
        }

        log.LogInformation("Rabaturile pe rulaj: {Accrued} estimări, {Settled} deconturi calculate.", accrued, settled);
        return accrued + settled;
    }
}
