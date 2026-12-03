using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Sales.Application.Credit;
using Erp.Sales.Contracts;

namespace Erp.Sales.Infrastructure.Customers;

/// <summary>Vizibilitatea, sumele deschise din vanzari si deblocarile creditului prin sales.usp_DataScope_Get, usp_Credit_*, usp_CreditRelease_* (V1 3.7, 4.3).</summary>
public sealed class SalesCreditStore(IDbSession session) : ISalesCreditStore
{
    public async Task<SalesVisibility> GetVisibilityAsync(int companyId, int userId, DateOnly onDate, int? partnerId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<(byte Scope, int? AgentId, bool SeesPartner)>(Command("sales.usp_DataScope_Get",
            new { CompanyId = companyId, UserId = userId, OnDate = onDate.ToDateTime(TimeOnly.MinValue), PartnerId = partnerId }, ct)).ConfigureAwait(false);
        return new SalesVisibility((SalesDataScope)r.Scope, r.AgentId, r.SeesPartner);
    }

    public Task<SalesOpenAmounts> GetOpenAmountsAsync(int companyId, int partnerId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SalesOpenAmounts>(Command("sales.usp_Credit_OpenAmounts", new { CompanyId = companyId, PartnerId = partnerId }, ct));

    public Task<long> GrantAsync(int companyId, GrantCreditRelease r, DateTime validUntil, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<long>(Command("sales.usp_CreditRelease_Grant", new
        {
            CompanyId = companyId, r.PartnerId, r.DocumentType, r.DocumentId, r.DocumentRef, r.Amount, ValidUntil = validUntil, r.ReasonCodeId, r.Note,
            ActorId = userId,
        }, ct));

    public Task<int> RevokeAsync(int companyId, long id, string? note, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(Command("sales.usp_CreditRelease_Revoke", new { CompanyId = companyId, Id = id, Note = note, ActorId = userId }, ct));

    public async Task<IReadOnlyList<CreditReleaseDto>> ListAsync(int companyId, int? partnerId, bool onlyOpen, DateTime now, int userId, DateOnly onDate,
        CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<Row>(Command("sales.usp_CreditRelease_List", new
        {
            CompanyId = companyId, PartnerId = partnerId, OnlyOpen = onlyOpen, Now = now, UserId = userId, OnDate = onDate.ToDateTime(TimeOnly.MinValue),
        }, ct)).ConfigureAwait(false);
        return rows.Select(r => new CreditReleaseDto(r.Id, r.PartnerId, r.PartnerName, r.DocumentType, r.DocumentId, r.DocumentRef, r.Amount, r.ValidUntil,
            r.ReasonCodeId, r.ReasonCode, r.Note, r.GrantedBy, r.GrantedByName, r.GrantedAt, r.ConsumedAt, r.ConsumedDocumentType, r.ConsumedDocumentId,
            r.RevokedAt, (CreditReleaseState)r.State)).ToList();
    }

    public Task<long?> FindReleaseAsync(int companyId, int partnerId, string documentType, long documentId, decimal amount, DateTime now, bool consume,
        CancellationToken ct) =>
        session.Connection.QuerySingleAsync<long?>(Command("sales.usp_CreditRelease_Consume", new
        {
            CompanyId = companyId, PartnerId = partnerId, DocumentType = documentType, DocumentId = documentId, Amount = amount, Now = now, Consume = consume,
        }, ct));

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record Row(long Id, int PartnerId, string PartnerName, string? DocumentType, long? DocumentId, string? DocumentRef, decimal Amount,
        DateTime ValidUntil, int ReasonCodeId, string ReasonCode, string? Note, int GrantedBy, string GrantedByName, DateTime GrantedAt, DateTime? ConsumedAt,
        string? ConsumedDocumentType, long? ConsumedDocumentId, DateTime? RevokedAt, byte State);
}
