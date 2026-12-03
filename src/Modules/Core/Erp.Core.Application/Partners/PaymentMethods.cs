using Erp.Core.Application.Organization;
using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.Core.Application.Partners;

/// <summary>Modalitatea de plata (02.03, V1 3.8; Nucleu 3.5), comuna Vanzarilor, Achizitiilor si Finantelor.</summary>
public sealed record PaymentMethodDto(int Id, string Code, string Name, string PaymentMeansCode, string PaymentMeansName, byte Kind,
    bool RequiresImmediatePayment, bool IsSystem, bool IsActive, int SortOrder, byte[] RowVersion);

/// <summary>Un cod UNCL 4461 acceptat de e-Factura (CIUS-RO).</summary>
public sealed record PaymentMeansCodeDto(string Code, string NameRo, string NameEn);

public sealed record PaymentMethodsDto(IReadOnlyList<PaymentMethodDto> Methods, IReadOnlyList<PaymentMeansCodeDto> MeansCodes);

public interface IPaymentMethodStore
{
    Task<PaymentMethodsDto> ListAsync(CancellationToken ct);

    Task<SavedEntity> SaveAsync(SavePaymentMethod method, int userId, CancellationToken ct);
}

/// <summary>Modalitatile de plata si codurile UNCL; le citesc toate ecranele care propun o modalitate (conditiile clientului, ale furnizorului, setarile).</summary>
[Module("Core")]
[AuthenticatedUser]
public sealed record GetPaymentMethods : IQuery<PaymentMethodsDto>;

/// <summary>Salveaza o modalitate de plata; Kind: 1 numerar · 2 banca · 3 card · 4 compensare · 5 efect comercial · 6 ramburs · 7 altul.</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.NomenclatureManage)]
[Audited("Core.PaymentMethod.Save")]
public sealed record SavePaymentMethod(int? Id, string Code, string Name, string PaymentMeansCode, byte Kind, bool RequiresImmediatePayment, bool IsActive,
    int SortOrder, byte[]? RowVersion) : ICommand<SavedEntity>;

internal sealed class SavePaymentMethodValidator : AbstractValidator<SavePaymentMethod>
{
    public SavePaymentMethodValidator()
    {
        RuleFor(x => x.Code).NotEmpty().Matches("^[A-Za-z0-9_-]{1,20}$").WithMessage("Codul are 1–20 litere, cifre, „-” sau „_”.");
        RuleFor(x => x.Name).NotEmpty().WithMessage("Denumirea este obligatorie.").MaximumLength(100);
        RuleFor(x => x.PaymentMeansCode).NotEmpty().WithMessage("Alegeți codul UNCL 4461 pentru e-Factura.").MaximumLength(3);
        RuleFor(x => x.Kind).InclusiveBetween((byte)1, (byte)7).WithMessage("Alegeți felul modalității de plată.");
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class GetPaymentMethodsHandler(IPaymentMethodStore store) : IQueryHandler<GetPaymentMethods, PaymentMethodsDto>
{
    public Task<PaymentMethodsDto> Handle(GetPaymentMethods request, CancellationToken cancellationToken) => store.ListAsync(cancellationToken);
}

internal sealed class SavePaymentMethodHandler(IPaymentMethodStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SavePaymentMethod, SavedEntity>
{
    public async Task<SavedEntity> Handle(SavePaymentMethod request, CancellationToken cancellationToken)
    {
        var method = request with { Code = request.Code.Trim().ToUpperInvariant(), Name = request.Name.Trim(), PaymentMeansCode = request.PaymentMeansCode.Trim() };
        var saved = await store.SaveAsync(method, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core.PaymentMethod", saved.Id, method with { RowVersion = null });
        return saved;
    }
}
