using Erp.Core.Application.Organization;
using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.Core.Application.Reports;

// Vizualizarile salvate ale motorului comun de rapoarte (02.01, 3.5; A4.1). Continutul (filtre, coloane, sortare) e JSON opac pentru Nucleu: il interpreteaza
// ecranul raportului; Nucleul il pastreaza, il partajeaza pe rol si il leaga de utilizator, firma si cod de raport (<modul>.<raport>).

/// <param name="IsOwner">Doar proprietarul modifica sau sterge; cei cu rolul de partajare doar citesc si folosesc vizualizarea.</param>
public sealed record ReportViewDto(int Id, string ReportCode, string Name, string? FiltersJson, string? ColumnsJson, string? SortJson, int? SharedWithRoleId, bool IsDefault,
    bool IsOwner, string OwnerName, byte[] RowVersion);

/// <summary>Vizualizarile utilizatorului curent (proprii si partajate pe rolurile lui), eventual ale unui singur raport; implicita proprie prima.</summary>
[Module("Core")]
[AuthenticatedUser]
public sealed record ListReportViews(string? ReportCode = null) : IQuery<IReadOnlyList<ReportViewDto>>;

/// <param name="FormerDefault">Vizualizarea care era implicita la acelasi raport si nu mai e: salvarea ii schimba si ei versiunea.</param>
public sealed record ReportViewSaved(int Id, byte[] RowVersion, SavedEntity? FormerDefault);

/// <summary>Creeaza (Id gol) sau modifica o vizualizare proprie; RowVersion e obligatoriu la modificare. Intoarce Id-ul si versiunea noua.</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.ReportViewManageOwn)]
public sealed record SaveReportView(int? Id, string ReportCode, string Name, string? FiltersJson, string? ColumnsJson, string? SortJson, int? SharedWithRoleId,
    bool IsDefault, byte[]? RowVersion) : ICommand<ReportViewSaved>;

[Module("Core")]
[RequiresPermission(CorePermissions.ReportViewManageOwn)]
public sealed record DeleteReportView(int Id) : ICommand<bool>;

public interface IReportViewStore
{
    Task<IReadOnlyList<ReportViewDto>> ListAsync(int userId, int companyId, string? reportCode, CancellationToken ct);

    Task<ReportViewSaved> SaveAsync(int userId, int companyId, SaveReportView view, CancellationToken ct);

    Task DeleteAsync(int userId, int companyId, int id, CancellationToken ct);
}

internal sealed class ListReportViewsHandler(IReportViewStore store, ICurrentContext context) : IQueryHandler<ListReportViews, IReadOnlyList<ReportViewDto>>
{
    public Task<IReadOnlyList<ReportViewDto>> Handle(ListReportViews request, CancellationToken cancellationToken) =>
        store.ListAsync(context.UserId, context.CompanyId, request.ReportCode, cancellationToken);
}

internal sealed class SaveReportViewHandler(IReportViewStore store, ICurrentContext context) : ICommandHandler<SaveReportView, ReportViewSaved>
{
    public Task<ReportViewSaved> Handle(SaveReportView request, CancellationToken cancellationToken) =>
        store.SaveAsync(context.UserId, context.CompanyId, request, cancellationToken);
}

internal sealed class DeleteReportViewHandler(IReportViewStore store, ICurrentContext context) : ICommandHandler<DeleteReportView, bool>
{
    public async Task<bool> Handle(DeleteReportView request, CancellationToken cancellationToken)
    {
        await store.DeleteAsync(context.UserId, context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false);
        return true;
    }
}

internal sealed class SaveReportViewValidator : AbstractValidator<SaveReportView>
{
    public SaveReportViewValidator()
    {
        RuleFor(x => x.ReportCode).NotEmpty().WithMessage("Raportul este obligatoriu.")
            .Matches(@"^[a-z]+\.[A-Za-z0-9_.]{1,70}$").WithMessage("Codul raportului are forma modul.Raport.");
        RuleFor(x => x.Name).NotEmpty().WithMessage("Denumirea este obligatorie.").MaximumLength(100).WithMessage("Denumirea are cel mult 100 de caractere.");
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}
