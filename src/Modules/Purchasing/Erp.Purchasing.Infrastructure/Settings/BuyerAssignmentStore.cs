using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Buyers;

namespace Erp.Purchasing.Infrastructure.Settings;

/// <summary>Achizitorii responsabili prin purch.usp_BuyerAssignment_* (A1 3.8).</summary>
public sealed class BuyerAssignmentStore(IDbSession session) : IBuyerAssignmentStore
{
    public async Task<IReadOnlyList<BuyerAssignmentDto>> ListAsync(int companyId, int? partnerId, int? itemGroupId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<Row>(new CommandDefinition("purch.usp_BuyerAssignment_List",
            new { CompanyId = companyId, PartnerId = partnerId, ItemGroupId = itemGroupId }, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false))
        .Select(r => new BuyerAssignmentDto(r.Id, r.UserId, r.UserName, r.PartnerId, r.PartnerName, r.ItemGroupId, r.ItemGroupName, r.IsPrimary,
            r.SubstituteUserId, r.SubstituteUserName, r.ValidFrom is { } from ? DateOnly.FromDateTime(from) : null,
            r.ValidTo is { } to ? DateOnly.FromDateTime(to) : null, r.RowVersion))
        .ToList();

    public Task<PurchasingSaved> SaveAsync(int companyId, SaveBuyerAssignment a, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<PurchasingSaved>(new CommandDefinition("purch.usp_BuyerAssignment_Save", new
        {
            a.Id, CompanyId = companyId, a.UserId, a.PartnerId, a.ItemGroupId, a.IsPrimary, a.SubstituteUserId,
            ValidFrom = a.ValidFrom?.ToDateTime(TimeOnly.MinValue), ValidTo = a.ValidTo?.ToDateTime(TimeOnly.MinValue), a.RowVersion, ActorId = userId,
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));

    public Task DeleteAsync(int companyId, int id, CancellationToken ct) =>
        session.Connection.ExecuteAsync(new CommandDefinition("purch.usp_BuyerAssignment_Delete", new { CompanyId = companyId, Id = id },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));

    private sealed record Row(int Id, int UserId, string UserName, int? PartnerId, string? PartnerName, int? ItemGroupId, string? ItemGroupName,
        bool IsPrimary, int? SubstituteUserId, string? SubstituteUserName, DateTime? ValidFrom, DateTime? ValidTo, byte[] RowVersion);
}
