using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Receipts;

/// <summary>Comisia de recepție, procesele-verbale și setările recepției prin purch.usp_ReceiptCommittee_*, usp_ReceiptReport_*, usp_ReceiptSettings_* (A4 3.4, 3.6).</summary>
public sealed class ReceiptCommitteeStore(IDbSession session) : IReceiptCommitteeStore
{
    public async Task<IReadOnlyList<ReceiptCommitteeMemberDto>> GetCommitteeAsync(int companyId, int warehouseId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<CommitteeRow>(Command("purch.usp_ReceiptCommittee_Get", new { CompanyId = companyId, WarehouseId = warehouseId }, ct)).ConfigureAwait(false))
            .Select(r => new ReceiptCommitteeMemberDto(r.UserId, (CommitteeRole)r.Role))];

    public Task SaveCommitteeAsync(int companyId, int warehouseId, IReadOnlyList<ReceiptCommitteeMemberDto> members, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_ReceiptCommittee_Save", new
        {
            CompanyId = companyId, WarehouseId = warehouseId, ActorId = userId, Members = JsonSerializer.Serialize(members.Select(m => new { m.UserId, Role = (byte)m.Role })),
        }, ct));

    public async Task<ReceiptReportDto?> GetReportAsync(int companyId, long receiptId, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(Command("purch.usp_ReceiptReport_Get", new { CompanyId = companyId, ReceiptId = receiptId }, ct)).ConfigureAwait(false);
        var h = await sets.ReadSingleOrDefaultAsync<ReportRow>().ConfigureAwait(false);
        var members = (await sets.ReadAsync<MemberRow>().ConfigureAwait(false)).ToList();
        return h is null
            ? null
            : new ReceiptReportDto(h.Id, h.ReceiptId, h.Number, DateOnly.FromDateTime(h.ReportDate), h.Conclusion, h.SentToSupplierAt,
                [.. members.Select(m => new ReceiptReportMemberDto(m.UserId, m.ExternalName, m.ExternalDocument, m.ExternalCapacity, (CommitteeRole)m.Role, m.Signed))], h.RowVersion);
    }

    public Task<byte[]> SaveReportAsync(int companyId, long receiptId, DateOnly reportDate, string? conclusion, IReadOnlyList<ReceiptReportMemberDto> members, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("purch.usp_ReceiptReport_Save", new
        {
            CompanyId = companyId, ReceiptId = receiptId, ReportDate = reportDate.ToDateTime(TimeOnly.MinValue), Conclusion = conclusion, ActorId = userId,
            Members = JsonSerializer.Serialize(members.Select(m => new { m.UserId, m.ExternalName, m.ExternalDocument, m.ExternalCapacity, Role = (byte)m.Role, m.Signed })),
        }, ct));

    public Task SetReportNumberAsync(int companyId, long receiptId, string number, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_ReceiptReport_SetNumber", new { CompanyId = companyId, ReceiptId = receiptId, Number = number }, ct));

    public Task MarkReportSentAsync(int companyId, long receiptId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_ReceiptReport_MarkSent", new { CompanyId = companyId, ReceiptId = receiptId }, ct));

    public async Task<ReceiptSettingsDto> GetSettingsAsync(int companyId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<SettingsRow>(Command("purch.usp_ReceiptSettings_Get", new { CompanyId = companyId }, ct)).ConfigureAwait(false);
        return new ReceiptSettingsDto(r.BlindReceipt, r.BlindRecountAllowed, r.ReceiptCommitteeMode, r.ReceiptCommitteeAboveRon, r.ReceiptMinShelfLifePct, r.RowVersion);
    }

    public Task<byte[]> SaveSettingsAsync(int companyId, ReceiptSettingsDto s, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("purch.usp_ReceiptSettings_Save", new
        {
            CompanyId = companyId, s.BlindReceipt, s.BlindRecountAllowed, s.ReceiptCommitteeMode, s.ReceiptCommitteeAboveRon, s.ReceiptMinShelfLifePct, s.RowVersion, UserId = userId,
        }, ct));

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record CommitteeRow(int UserId, byte Role);

    private sealed record ReportRow(long Id, long ReceiptId, string? Number, DateTime ReportDate, string? Conclusion, DateTime? SentToSupplierAt, byte[] RowVersion);

    private sealed record MemberRow(int? UserId, string? ExternalName, string? ExternalDocument, string? ExternalCapacity, byte Role, bool Signed);

    private sealed record SettingsRow(bool BlindReceipt, bool BlindRecountAllowed, byte ReceiptCommitteeMode, decimal? ReceiptCommitteeAboveRon, decimal ReceiptMinShelfLifePct,
        byte[] RowVersion);
}
