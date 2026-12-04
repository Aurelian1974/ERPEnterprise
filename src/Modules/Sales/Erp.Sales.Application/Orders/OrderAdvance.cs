using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Orders;

/// <summary>
/// Elibereaza comanda oprita pentru avans fara incasare (V3 3.6, V3.3), cu motivul scris in comanda; publica ComandaVanzareModificata. Doar comanda
/// confirmata cu AdvanceHold (52201); fara motiv 52013.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.OrderReleaseAdvanceHold)]
[Audited("Sales.Order.ReleaseAdvanceHold")]
public sealed record ReleaseAdvanceHold(long Id, string Reason, byte[] RowVersion) : ICommand<SalesOrderState>;

public sealed class ReleaseAdvanceHoldValidator : AbstractValidator<ReleaseAdvanceHold>
{
    public ReleaseAdvanceHoldValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

internal sealed class ReleaseAdvanceHoldHandler(ISalesOrderStore store, IOutbox outbox, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : ICommandHandler<ReleaseAdvanceHold, SalesOrderState>
{
    public async Task<SalesOrderState> Handle(ReleaseAdvanceHold request, CancellationToken cancellationToken)
    {
        var today = SalesDays.Today(time);
        _ = await store.GetAsync(context.CompanyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        var state = await store.ReleaseAdvanceAsync(context.CompanyId, request.Id, request.Reason.Trim(), request.RowVersion, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        var order = await store.GetAsync(context.CompanyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw OrderErrors.NotFound();
        await OrderEvents.ModifiedAsync(outbox, context, order, "AdvanceReleased", cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Order", request.Id, new { AdvanceReleased = true, request.Reason });
        return state;
    }
}
