using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.Core.Application.Organization;

// Inlocuitorii aprobatorilor pe perioada (02.01, 3.4; A2): in intervalul dat, inlocuitorul poate decide in locul aprobatorului in fluxurile de aprobare ale
// modulelor (Achizitii, Finante), care intreaba functia SQL core.fn_ActingUsers. Fiecare utilizator isi gestioneaza propriii inlocuitori; ai altora cere
// Core.ApproverSubstitute.Manage.

/// <param name="IsCurrent">Perioada include ziua de azi.</param>
public sealed record ApproverSubstituteDto(int Id, int UserId, string UserName, int SubstituteUserId, string SubstituteName, DateOnly ValidFrom, DateOnly ValidTo, string? Reason,
    bool IsCurrent, string RowVersion);

/// <summary>Inlocuitorii utilizatorului dat (implicit ai utilizatorului curent; cu Manage, fara UserId, ai tuturor din firma). Pentru altcineva cere Manage.</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.ApproverSubstituteManageOwn)]
public sealed record ListApproverSubstitutes(int? UserId = null, bool All = false) : IQuery<IReadOnlyList<ApproverSubstituteDto>>;

/// <summary>Creeaza (Id gol) sau modifica o inlocuire; RowVersion e obligatoriu la modificare. Intoarce Id-ul.</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.ApproverSubstituteManageOwn)]
[Audited("Core.ApproverSubstitute.Save")]
public sealed record SaveApproverSubstitute(int? Id, int UserId, int SubstituteUserId, DateOnly ValidFrom, DateOnly ValidTo, string? Reason, string? RowVersion) : ICommand<int>;

[Module("Core")]
[RequiresPermission(CorePermissions.ApproverSubstituteManageOwn)]
[Audited("Core.ApproverSubstitute.Delete")]
public sealed record DeleteApproverSubstitute(int Id) : ICommand<bool>;

public interface IApproverSubstituteStore
{
    Task<IReadOnlyList<ApproverSubstituteDto>> ListAsync(int companyId, int? userId, DateOnly today, CancellationToken ct);

    Task<int> SaveAsync(int companyId, int actorId, SaveApproverSubstitute substitute, CancellationToken ct);

    /// <summary>Aprobatorul inlocuit de o inlocuire (null daca nu exista), ca sa se stie cine are voie s-o schimbe.</summary>
    Task<int?> OwnerAsync(int companyId, int id, CancellationToken ct);

    Task DeleteAsync(int companyId, int id, CancellationToken ct);
}

internal static class SubstituteAccess
{
    /// <summary>Propriile inlocuiri le gestioneaza utilizatorul; ale altora cer Core.ApproverSubstitute.Manage.</summary>
    public static void Require(ICurrentContext context, int userId)
    {
        if (userId != context.UserId && !context.HasPermission(CorePermissions.ApproverSubstituteManage))
        {
            throw new ErpException(ErpErrorKind.Forbidden, CoreErrorCodes.Forbidden, "Inlocuitorii altui utilizator cer dreptul Core.ApproverSubstitute.Manage.");
        }
    }
}

internal sealed class ListApproverSubstitutesHandler(IApproverSubstituteStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<ListApproverSubstitutes, IReadOnlyList<ApproverSubstituteDto>>
{
    public Task<IReadOnlyList<ApproverSubstituteDto>> Handle(ListApproverSubstitutes request, CancellationToken cancellationToken)
    {
        int? target = request.All ? null : request.UserId ?? context.UserId;
        if (target is null)
        {
            SubstituteAccess.Require(context, -1);
        }
        else
        {
            SubstituteAccess.Require(context, target.Value);
        }

        return store.ListAsync(context.CompanyId, target, DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime), cancellationToken);
    }
}

internal sealed class SaveApproverSubstituteHandler(IApproverSubstituteStore store, ICurrentContext context) : ICommandHandler<SaveApproverSubstitute, int>
{
    public async Task<int> Handle(SaveApproverSubstitute request, CancellationToken cancellationToken)
    {
        SubstituteAccess.Require(context, request.UserId);
        if (request.Id is { } id)
        {
            // Si inlocuirea existenta trebuie sa fie a unui aprobator pe care actorul il poate gestiona (nu o muta pe numele lui).
            var owner = await store.OwnerAsync(context.CompanyId, id, cancellationToken).ConfigureAwait(false)
                ?? throw ErpException.NotFound("CORE_APPROVER_SUBSTITUTE_NOT_FOUND", "Înlocuirea nu există.");
            SubstituteAccess.Require(context, owner);
        }

        return await store.SaveAsync(context.CompanyId, context.UserId, request, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class DeleteApproverSubstituteHandler(IApproverSubstituteStore store, ICurrentContext context) : ICommandHandler<DeleteApproverSubstitute, bool>
{
    public async Task<bool> Handle(DeleteApproverSubstitute request, CancellationToken cancellationToken)
    {
        var owner = await store.OwnerAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound("CORE_APPROVER_SUBSTITUTE_NOT_FOUND", "Înlocuirea nu există.");
        SubstituteAccess.Require(context, owner);
        await store.DeleteAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false);
        return true;
    }
}

internal sealed class SaveApproverSubstituteValidator : AbstractValidator<SaveApproverSubstitute>
{
    public SaveApproverSubstituteValidator()
    {
        RuleFor(x => x.SubstituteUserId).NotEqual(x => x.UserId).WithMessage("Înlocuitorul trebuie să fie alt utilizator.");
        RuleFor(x => x.ValidTo).GreaterThanOrEqualTo(x => x.ValidFrom).WithMessage("Sfârșitul perioadei nu poate fi înaintea începutului.");
        RuleFor(x => x.Reason).MaximumLength(200).WithMessage("Motivul are cel mult 200 de caractere.");
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}
