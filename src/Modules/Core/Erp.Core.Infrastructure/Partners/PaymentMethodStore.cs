using System.Data;
using Dapper;
using Erp.Core.Application.Abstractions;
using Erp.Core.Application.Organization;
using Erp.Core.Application.Partners;
using Erp.Core.Contracts;

namespace Erp.Core.Infrastructure.Partners;

/// <summary>Modalitatile de plata prin core.usp_PaymentMethod_* (02.03, V1 3.8).</summary>
public sealed class PaymentMethodStore(IDbSession session) : IPaymentMethodStore
{
    public async Task<PaymentMethodsDto> ListAsync(CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(new CommandDefinition("core.usp_PaymentMethod_List", null, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        var methods = (await grid.ReadAsync<PaymentMethodDto>().ConfigureAwait(false)).ToList();
        var codes = (await grid.ReadAsync<PaymentMeansCodeDto>().ConfigureAwait(false)).ToList();
        return new PaymentMethodsDto(methods, codes);
    }

    public Task<SavedEntity> SaveAsync(SavePaymentMethod m, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SavedEntity>(new CommandDefinition("core.usp_PaymentMethod_Save", new
        {
            m.Id, m.Code, m.Name, m.PaymentMeansCode, m.Kind, m.RequiresImmediatePayment, m.IsActive, m.SortOrder, m.RowVersion, UserId = userId,
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));
}
