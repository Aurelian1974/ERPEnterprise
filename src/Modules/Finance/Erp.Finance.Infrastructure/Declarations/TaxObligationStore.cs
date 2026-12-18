using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application.Declarations;
using Erp.Finance.Contracts.Declarations;
using Erp.Finance.Contracts.Treasury;

namespace Erp.Finance.Infrastructure.Declarations;

/// <summary>Obligatiile fiscale prin fin.usp_TaxObligation_Get, _LinkPaymentOrder, _Pay, _Unpay (C4.2b).</summary>
public sealed class TaxObligationStore(IDbSession session) : ITaxObligationStore
{
    public async Task<TaxObligationInfo?> GetAsync(int companyId, int id, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleOrDefaultAsync<Row>(Command("fin.usp_TaxObligation_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        return r is null ? null : new TaxObligationInfo(r.Id, r.ReturnId, r.BudgetKind, r.Amount, DateOnly.FromDateTime(r.DueDate), r.PaidAmount, r.PaymentOrderId,
            r.FormCode, DateOnly.FromDateTime(r.PeriodFrom), r.RegistrationNumber, r.OperationTypeId);
    }

    public Task LinkPaymentOrderAsync(int companyId, int id, int paymentOrderId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("fin.usp_TaxObligation_LinkPaymentOrder", new { CompanyId = companyId, Id = id, PaymentOrderId = paymentOrderId }, ct));

    public Task PayAsync(int companyId, int id, string documentType, int documentId, decimal amount, DateOnly date, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("fin.usp_TaxObligation_Pay", new
        {
            CompanyId = companyId, Id = id, DocumentType = documentType, DocumentId = documentId, Amount = amount, PaymentDate = date.ToDateTime(TimeOnly.MinValue),
        }, ct));

    public Task UnpayAsync(int companyId, string? documentType, int documentId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("fin.usp_TaxObligation_Unpay", new { CompanyId = companyId, DocumentType = documentType, DocumentId = documentId }, ct));

    private CommandDefinition Command(string name, object parameters, CancellationToken ct) =>
        new(name, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record Row(int Id, int ReturnId, byte BudgetKind, decimal Amount, DateTime DueDate, decimal PaidAmount, int? PaymentOrderId, string FormCode,
        DateTime PeriodFrom, string? RegistrationNumber, int? OperationTypeId);
}

/// <summary>Obligatia creata la depunere (C4 5.1): propunerea de OP in F2 si notificarea Contabilului sef (C4.2b).</summary>
public sealed class ProposeTaxPayment(IDbSession session, TaxObligationService service) : IIntegrationEventHandler<ObligatieFiscalaCreata>
{
    public Task HandleAsync(ObligatieFiscalaCreata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return service.ProposePaymentAsync(evt, ct);
    }
}

/// <summary>Plata cu referinta „TAX:{obligatie}” stinge obligatia; stornarea platii o redeschide (C4 3.7, C4.2b).</summary>
public sealed class SettleTaxObligations(IDbSession session, TaxObligationService service) : IIntegrationEventHandler<PlataInregistrata>, IIntegrationEventHandler<DocumentTrezorerieStornat>
{
    public Task HandleAsync(PlataInregistrata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return service.PayAsync(evt, ct);
    }

    public Task HandleAsync(DocumentTrezorerieStornat evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return service.UnpayAsync(evt, ct);
    }
}
