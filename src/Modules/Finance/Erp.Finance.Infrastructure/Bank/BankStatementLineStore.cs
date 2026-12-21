using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Finance.Application.Bank;
using Erp.Finance.Contracts.Treasury;
using Erp.Finance.Domain.Bank;

namespace Erp.Finance.Infrastructure.Bank;

/// <summary>Liniile de extras prin fin.usp_BankStatementLine_* (NET-06), in tranzactia pipeline-ului.</summary>
public sealed class BankStatementLineStore(IDbSession session) : IBankStatementLineStore
{
    public async Task<(IReadOnlyList<BankLineRow> Lines, IReadOnlyList<BankLinePartRow> Parts)> GetAsync(int companyId, IReadOnlyCollection<long> ids,
        CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_BankStatementLine_Get",
            new { CompanyId = companyId, Lines = Versions(ids.Select(id => new BankLineVersion(id, null!))) }, ct, commandTimeout: 120)).ConfigureAwait(false);
        var lines = (await grid.ReadAsync<LineRow>().ConfigureAwait(false)).Select(l => new BankLineRow(l.Id, l.BankStatementId, l.StatementNo, l.LineNumber,
            DateOnly.FromDateTime(l.BookingDate), l.ValueDate is { } v ? DateOnly.FromDateTime(v) : null, l.Amount, l.CounterpartyName, l.CounterpartyIban,
            l.RemittanceInfo, l.EndToEndId, l.BankReference, (BankLineMatchStatus)l.MatchStatus, l.PartnerId, l.PartnerName, l.TreasuryAccountId,
            (TreasuryAccountKind)l.AccountKind, l.CurrencyCode.Trim(), l.ValidatedAt, l.RowVersion) { ContinuityStatus = (ContinuityStatus)l.ContinuityStatus }).ToList();
        var parts = (await grid.ReadAsync<BankLinePartRow>().ConfigureAwait(false)).ToList();
        return (lines, parts);
    }

    public async Task<IReadOnlyList<BankSuggestionDto>> GetSuggestionsAsync(int companyId, long lineId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_BankStatementLine_Get",
            new { CompanyId = companyId, Lines = Versions([new BankLineVersion(lineId, null!)]) }, ct, commandTimeout: 120)).ConfigureAwait(false);
        await grid.ReadAsync().ConfigureAwait(false);
        await grid.ReadAsync().ConfigureAwait(false);
        return (await grid.ReadAsync<(long LineId, byte Kind, int? PaymentOrderId, int? PartnerId, decimal Amount, byte Score, string Description)>()
            .ConfigureAwait(false)).Select(m => new BankSuggestionDto(m.Kind, m.PaymentOrderId, m.PartnerId, Erp.Finance.Domain.Money.Format(m.Amount), m.Score,
            m.Description)).ToList();
    }

    public Task<byte[]> ExplainAsync(int companyId, long lineId, IReadOnlyList<BankLinePartRecord> parts, byte[] rowVersion, int userId, CancellationToken ct)
    {
        var table = Tvp.Create(("PartNumber", typeof(short)), ("TreasuryOperationTypeId", typeof(int)), ("Amount", typeof(decimal)),
            ("PartnerId", typeof(int)), ("EmployeeId", typeof(int)), ("SettlementRef", typeof(string)), ("PaymentOrderId", typeof(int)),
            ("CashDocumentId", typeof(int)), ("CounterTreasuryAccountId", typeof(int)), ("CardSettlementExpectedId", typeof(int)),
            ("BudgetObligationRef", typeof(string)), ("CostCenterId", typeof(int)), ("ProjectId", typeof(int)), ("Note", typeof(string)));
        foreach (var p in parts)
        {
            table.AddRow(p.PartNumber, p.OperationTypeId, p.Amount, p.PartnerId, p.EmployeeId,
                p.SettlementRef, p.PaymentOrderId, p.CashDocumentId, p.CounterTreasuryAccountId,
                p.CardSettlementExpectedId, p.BudgetObligationRef, p.CostCenterId, p.ProjectId,
                p.Note);
        }

        return session.Connection.ExecuteScalarAsync<byte[]>(session.Proc("fin.usp_BankStatementLine_Explain", new
        {
            CompanyId = companyId, BankStatementLineId = lineId, Parts = table.AsTableValuedParameter("fin.BankStatementLinePartList"), RowVersion = rowVersion,
            UserId = userId,
        }, ct, commandTimeout: 120))!;
    }

    public async Task<(IReadOnlyList<BankLineSaved> Saved, IReadOnlyList<PaymentOrderConfirmed> Confirmed,
        IReadOnlyList<(int PaymentOrderId, long BankStatementLineId)> Rejected)> ValidateAsync(int companyId, IReadOnlyList<BankLineVersion> lines,
        decimal cardFeeTolerancePercent, int userId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_BankStatementLine_Validate",
            new { CompanyId = companyId, Lines = Versions(lines), UserId = userId, CardFeeTolerancePercent = cardFeeTolerancePercent }, ct, commandTimeout: 120)).ConfigureAwait(false);
        var saved = (await grid.ReadAsync<(long Id, byte[] RowVersion)>().ConfigureAwait(false)).Select(r => new BankLineSaved(r.Id, r.RowVersion)).ToList();
        var confirmed = (await grid.ReadAsync<(int PaymentOrderId, long BankStatementLineId, decimal Amount, DateTime BookingDate)>().ConfigureAwait(false))
            .Select(c => new PaymentOrderConfirmed(c.PaymentOrderId, c.BankStatementLineId, c.Amount, DateOnly.FromDateTime(c.BookingDate))).ToList();
        var rejected = (await grid.ReadAsync<(int PaymentOrderId, long BankStatementLineId)>().ConfigureAwait(false)).ToList();
        return (saved, confirmed, rejected);
    }

    public Task<byte[]> UnvalidateAsync(int companyId, long lineId, byte[] rowVersion, int userId, CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<byte[]>(session.Proc("fin.usp_BankStatementLine_Unvalidate",
            new { CompanyId = companyId, BankStatementLineId = lineId, RowVersion = rowVersion, UserId = userId }, ct, commandTimeout: 120))!;

    private static SqlMapper.ICustomQueryParameter Versions(IEnumerable<BankLineVersion> lines)
    {
        var table = Tvp.Create(("Id", typeof(long)), ("RowVersion", typeof(byte[])));
        foreach (var l in lines)
        {
            table.AddRow(l.Id, l.RowVersion);
        }

        return table.AsTableValuedParameter("fin.BankLineVersionList");
    }

    private sealed record LineRow(long Id, int BankStatementId, string? StatementNo, int LineNumber, DateTime BookingDate, DateTime? ValueDate, decimal Amount,
        string? CounterpartyName, string? CounterpartyIban, string? RemittanceInfo, string? EndToEndId, string BankReference, byte MatchStatus, int? PartnerId,
        string? PartnerName, int TreasuryAccountId, byte AccountKind, string CurrencyCode, DateTime? ValidatedAt, byte[] RowVersion, byte ContinuityStatus);
}
