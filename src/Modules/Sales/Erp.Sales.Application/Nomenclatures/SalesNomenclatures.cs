using Erp.Core.Contracts;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Nomenclatures;

/// <summary>
/// O valoare dintr-un nomenclator al vanzarilor (V1 3.8), in forma comuna a ecranului v1-08. Coloanele proprii unui nomenclator (motivul, felul livrarii,
/// valorile implicite ale grupei) sunt goale la celelalte. IsSystem = livrata prin seed (codul nu se schimba, 52014).
/// </summary>
public sealed record SalesNomenclatureRow(int Id, SalesNomenclatureKind Kind, string Code, string Name, bool IsSystem, bool IsActive, ReasonKind? ReasonKind,
    bool? RequiresNote, ShippingKind? ShippingKind, bool? RequiresVehicle, short? PaymentTermDays, CreditCheckMode? CreditCheckMode, int? PaymentMethodId,
    bool IsUsed, byte[] RowVersion);

public interface ISalesNomenclatureStore
{
    Task<IReadOnlyList<SalesNomenclatureRow>> ListAsync(SalesNomenclatureKind kind, CancellationToken ct);

    Task<SalesSaved> SaveAsync(SaveSalesNomenclature value, int userId, CancellationToken ct);
}

/// <summary>Valorile unui nomenclator al vanzarilor; le citesc toate ecranele care le propun (conditiile clientului, documentele).</summary>
[Module(SalesModule.Code)]
[AuthenticatedUser]
public sealed record GetSalesNomenclature(SalesNomenclatureKind Kind) : IQuery<IReadOnlyList<SalesNomenclatureRow>>;

/// <summary>Salveaza o valoare de nomenclator (V1 3.8); nimic nu se sterge, o valoare se dezactiveaza (SQL-20).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.NomenclatureManage)]
[Audited("Sales.Nomenclature.Save")]
public sealed record SaveSalesNomenclature(SalesNomenclatureKind Kind, int? Id, string Code, string Name, bool IsActive, ReasonKind? ReasonKind = null,
    bool? RequiresNote = null, ShippingKind? ShippingKind = null, bool? RequiresVehicle = null, short? PaymentTermDays = null,
    CreditCheckMode? CreditCheckMode = null, int? PaymentMethodId = null, byte[]? RowVersion = null) : ICommand<SalesSaved>;

internal sealed class SaveSalesNomenclatureValidator : AbstractValidator<SaveSalesNomenclature>
{
    public SaveSalesNomenclatureValidator()
    {
        RuleFor(x => x.Kind).IsInEnum().WithMessage("Nomenclatorul vânzărilor nu există.");
        RuleFor(x => x.Code).NotEmpty().Matches("^[A-Za-z0-9_-]{1,20}$").WithMessage("Codul are 1–20 litere, cifre, „-” sau „_”.");
        RuleFor(x => x.Name).NotEmpty().WithMessage("Denumirea este obligatorie.").MaximumLength(150);
        RuleFor(x => x.ReasonKind).NotNull().IsInEnum().When(x => x.Kind == SalesNomenclatureKind.ReasonCode).WithMessage("Alegeți tipul motivului.");
        RuleFor(x => x.ShippingKind).NotNull().IsInEnum().When(x => x.Kind == SalesNomenclatureKind.ShippingMethod)
            .WithMessage("Alegeți felul modului de livrare.");
        RuleFor(x => x.PaymentTermDays).InclusiveBetween((short)0, (short)365).When(x => x.PaymentTermDays is not null)
            .WithMessage("Termenul de plată este între 0 și 365 de zile.");
        RuleFor(x => x.CreditCheckMode).IsInEnum().When(x => x.CreditCheckMode is not null).WithMessage("Alegeți modul de verificare a creditului.");
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class GetSalesNomenclatureHandler(ISalesNomenclatureStore store) : IQueryHandler<GetSalesNomenclature, IReadOnlyList<SalesNomenclatureRow>>
{
    public Task<IReadOnlyList<SalesNomenclatureRow>> Handle(GetSalesNomenclature request, CancellationToken cancellationToken) =>
        store.ListAsync(request.Kind, cancellationToken);
}

internal sealed class SaveSalesNomenclatureHandler(ISalesNomenclatureStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveSalesNomenclature, SalesSaved>
{
    public async Task<SalesSaved> Handle(SaveSalesNomenclature request, CancellationToken cancellationToken)
    {
        // Codurile sunt tehnice: majuscule, fara spatii (comparate prin CodeKey, SQL-24); doar campurile nomenclatorului ales ajung in SQL.
        var value = request with
        {
            Code = request.Code.Trim().ToUpperInvariant(),
            Name = request.Name.Trim(),
            ReasonKind = request.Kind == SalesNomenclatureKind.ReasonCode ? request.ReasonKind : null,
            RequiresNote = request.Kind == SalesNomenclatureKind.ReasonCode ? request.RequiresNote ?? false : null,
            ShippingKind = request.Kind == SalesNomenclatureKind.ShippingMethod ? request.ShippingKind : null,
            RequiresVehicle = request.Kind == SalesNomenclatureKind.ShippingMethod ? request.RequiresVehicle ?? false : null,
            PaymentTermDays = request.Kind == SalesNomenclatureKind.CustomerGroup ? request.PaymentTermDays : null,
            CreditCheckMode = request.Kind == SalesNomenclatureKind.CustomerGroup ? request.CreditCheckMode : null,
            PaymentMethodId = request.Kind == SalesNomenclatureKind.CustomerGroup ? request.PaymentMethodId : null,
        };
        var saved = await store.SaveAsync(value, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Nomenclature." + value.Kind, saved.Id, value with { RowVersion = null });
        return saved;
    }
}
