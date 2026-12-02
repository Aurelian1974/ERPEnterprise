using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Buyers;

/// <summary>
/// Un achizitor responsabil (A1 3.8): pe un furnizor sau pe o grupa de articole (si subgrupele ei), cu inlocuitor pe perioade.
/// Exact unul din PartnerId si ItemGroupId; cel mult un responsabil principal pe furnizor si pe grupa (53012).
/// </summary>
public sealed record BuyerAssignmentDto(int Id, int UserId, string UserName, int? PartnerId, string? PartnerName, int? ItemGroupId, string? ItemGroupName,
    bool IsPrimary, int? SubstituteUserId, string? SubstituteUserName, DateOnly? ValidFrom, DateOnly? ValidTo, byte[] RowVersion);

public interface IBuyerAssignmentStore
{
    Task<IReadOnlyList<BuyerAssignmentDto>> ListAsync(int companyId, int? partnerId, int? itemGroupId, CancellationToken ct);

    Task<PurchasingSaved> SaveAsync(int companyId, SaveBuyerAssignment assignment, int userId, CancellationToken ct);

    Task DeleteAsync(int companyId, int id, CancellationToken ct);
}

/// <summary>Achizitorii responsabili ai firmei curente, filtrati pe furnizor sau pe grupa.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.SupplierTermsView)]
public sealed record GetBuyerAssignments(int? PartnerId = null, int? ItemGroupId = null) : IQuery<IReadOnlyList<BuyerAssignmentDto>>;

/// <summary>Salveaza (Id gol = nou) un achizitor responsabil. Utilizatorul trebuie sa aiba rolul Achizitor sau Sef achizitii in firma.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.BuyerManage)]
[Audited("Purch.BuyerAssignment.Save")]
public sealed record SaveBuyerAssignment(int? Id, int UserId, int? PartnerId, int? ItemGroupId, bool IsPrimary, int? SubstituteUserId, DateOnly? ValidFrom,
    DateOnly? ValidTo, byte[]? RowVersion) : ICommand<PurchasingSaved>;

/// <summary>Sterge o alocare (nu e referita de documente; perioada se poate inchide si cu ValidTo).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.BuyerManage)]
[Audited("Purch.BuyerAssignment.Delete")]
public sealed record DeleteBuyerAssignment(int Id) : ICommand<bool>;

internal sealed class SaveBuyerAssignmentValidator : AbstractValidator<SaveBuyerAssignment>
{
    public SaveBuyerAssignmentValidator()
    {
        RuleFor(x => x.UserId).GreaterThan(0).WithMessage("Alegeți achizitorul.");
        RuleFor(x => x).Must(x => (x.PartnerId is null) != (x.ItemGroupId is null))
            .WithMessage("Alegeți exact unul: furnizorul sau grupa de articole.").OverridePropertyName("PartnerId");
        RuleFor(x => x).Must(x => x.ValidFrom is null || x.ValidTo is null || x.ValidTo >= x.ValidFrom)
            .WithMessage("Sfârșitul perioadei nu poate fi înaintea începutului.").OverridePropertyName("ValidTo");
        RuleFor(x => x.SubstituteUserId).Must((x, s) => s != x.UserId).When(x => x.SubstituteUserId is not null)
            .WithMessage("Înlocuitorul trebuie să fie altcineva decât achizitorul.");
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class GetBuyerAssignmentsHandler(IBuyerAssignmentStore store, ICurrentContext context)
    : IQueryHandler<GetBuyerAssignments, IReadOnlyList<BuyerAssignmentDto>>
{
    public Task<IReadOnlyList<BuyerAssignmentDto>> Handle(GetBuyerAssignments request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.PartnerId, request.ItemGroupId, cancellationToken);
}

internal sealed class SaveBuyerAssignmentHandler(IBuyerAssignmentStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveBuyerAssignment, PurchasingSaved>
{
    public async Task<PurchasingSaved> Handle(SaveBuyerAssignment request, CancellationToken cancellationToken)
    {
        var saved = await store.SaveAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.BuyerAssignment", saved.Id, request with { RowVersion = null });
        return saved;
    }
}

internal sealed class DeleteBuyerAssignmentHandler(IBuyerAssignmentStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<DeleteBuyerAssignment, bool>
{
    public async Task<bool> Handle(DeleteBuyerAssignment request, CancellationToken cancellationToken)
    {
        await store.DeleteAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.BuyerAssignment", request.Id, new { Deleted = true });
        return true;
    }
}
