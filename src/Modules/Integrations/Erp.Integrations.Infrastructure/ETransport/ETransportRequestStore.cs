using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Integrations.Application.ETransport;
using Erp.Integrations.Domain;

namespace Erp.Integrations.Infrastructure.ETransport;

/// <summary>UIT-ul cererilor e-Transport prin intg.usp_AnafRequest_SetUit si intg.usp_AnafRequest_ETransport (02.14, 4.7).</summary>
public sealed class ETransportRequestStore(IDbSession session) : IETransportRequestStore
{
    public Task SetUitAsync(long id, string uit, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("intg.usp_AnafRequest_SetUit", new { Id = id, Uit = uit }, ct));

    public Task<ETransportRequestInfo?> GetAsync(long id, CancellationToken ct) => ReadAsync(new { Id = id }, ct);

    public Task<ETransportRequestInfo?> LatestAsync(int companyId, string uit, CancellationToken ct) => ReadAsync(new { CompanyId = companyId, Uit = uit }, ct);

    private async Task<ETransportRequestInfo?> ReadAsync(object parameters, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleOrDefaultAsync<Row>(Command("intg.usp_AnafRequest_ETransport", parameters, ct)).ConfigureAwait(false);
        return r is null ? null : new ETransportRequestInfo(r.Id, r.RequestId, r.CompanyId, (AnafRequestKind)r.Kind, r.SourceModule, r.SourceDocumentType,
            r.SourceDocumentId, r.Uit, r.UitValidUntil is { } d ? DateOnly.FromDateTime(d) : null, r.PayloadAttachmentId);
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record Row(long Id, Guid RequestId, int CompanyId, byte Kind, string SourceModule, string SourceDocumentType, long SourceDocumentId, string? Uit,
        DateTime? UitValidUntil, int? PayloadAttachmentId);
}
