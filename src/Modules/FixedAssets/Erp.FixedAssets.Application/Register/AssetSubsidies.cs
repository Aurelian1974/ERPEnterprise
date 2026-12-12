using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.FixedAssets.Application.Register;

// Subventiile pentru investitii pe fisa (02.15 M7.8, raspunsul 14 al expertului contabil): partea din subventie (4751, 4752, 4758) care finanteaza
// fisa. Intra in soldul de reluat pe 7584 (fa.tvf_AssetGrant, linia GRANT_RELEASE din AML si reluarea la iesire) si in InvestmentSupport din D406.

/// <summary>Contul subventiei: 4751 guvernamentala, 4752 imprumut nerambursabil, 4758 alte sume.</summary>
public static class SubsidyAccounts
{
    public static IReadOnlyList<string> All { get; } = ["4751", "4752", "4758"];
}

public sealed record AssetSubsidyDto(long Id, string SubsidyAccount, string Amount, DateOnly GrantDate, string DocumentRef, string? Notes);

/// <summary>Subventiile fisei si restul de reluat al tuturor surselor ei (donatie, plus, subventii), ca text invariant.</summary>
public sealed record AssetSubsidiesDto(IReadOnlyList<AssetSubsidyDto> Items, string Remaining);

public sealed record AssetSubsidyRow(long Id, string SubsidyAccount, decimal Amount, DateTime GrantDate, string DocumentRef, string? Notes);

public interface IAssetSubsidyStore
{
    Task<long> AddAsync(int companyId, int userId, long assetId, string account, decimal amount, DateOnly grantDate, string documentRef, string? notes,
        CancellationToken ct);

    Task<long> DeleteAsync(int companyId, long id, CancellationToken ct);

    Task<(IReadOnlyList<AssetSubsidyRow> Rows, decimal Remaining)> ListAsync(int companyId, long assetId, CancellationToken ct);
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record GetAssetSubsidies(long AssetId) : IQuery<AssetSubsidiesDto>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.IntakeValidate)]
[Audited("FixedAssets.Asset.AddSubsidy")]
public sealed record AddAssetSubsidy(long AssetId, string SubsidyAccount, decimal Amount, DateOnly GrantDate, string DocumentRef, string? Notes = null)
    : ICommand<long>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.IntakeValidate)]
[Audited("FixedAssets.Asset.DeleteSubsidy")]
public sealed record DeleteAssetSubsidy(long Id) : ICommand<long>;

internal sealed class AddAssetSubsidyValidator : AbstractValidator<AddAssetSubsidy>
{
    public AddAssetSubsidyValidator()
    {
        RuleFor(x => x.SubsidyAccount).Must(a => SubsidyAccounts.All.Contains(a, StringComparer.Ordinal)).WithName("subsidyAccount")
            .WithMessage("Contul subvenției este 4751, 4752 sau 4758.");
        RuleFor(x => x.Amount).Must(a => a > 0m && decimal.Round(a, 2) == a).WithName("amount")
            .WithMessage("Suma subvenției este pozitivă, cu cel mult două zecimale.");
        RuleFor(x => x.DocumentRef).NotEmpty().MaximumLength(100).WithName("documentRef")
            .WithMessage("Documentul de acordare (contractul de finanțare) este obligatoriu, cel mult 100 de caractere.");
        RuleFor(x => x.Notes).MaximumLength(400).WithName("notes").WithMessage("Observațiile au cel mult 400 de caractere.");
    }
}

internal sealed class AssetSubsidyHandlers(IAssetSubsidyStore store, ICurrentContext context, IAuditScope audit)
    : IQueryHandler<GetAssetSubsidies, AssetSubsidiesDto>, ICommandHandler<AddAssetSubsidy, long>, ICommandHandler<DeleteAssetSubsidy, long>
{
    public async Task<AssetSubsidiesDto> Handle(GetAssetSubsidies request, CancellationToken cancellationToken)
    {
        var (rows, remaining) = await store.ListAsync(context.CompanyId, request.AssetId, cancellationToken).ConfigureAwait(false);
        return new AssetSubsidiesDto([.. rows.Select(r => new AssetSubsidyDto(r.Id, r.SubsidyAccount, RegisterMoney.Text(r.Amount, true)!,
            DateOnly.FromDateTime(r.GrantDate), r.DocumentRef, r.Notes))], RegisterMoney.Text(remaining, true)!);
    }

    public async Task<long> Handle(AddAssetSubsidy request, CancellationToken cancellationToken)
    {
        var id = await store.AddAsync(context.CompanyId, context.UserId, request.AssetId, request.SubsidyAccount, request.Amount, request.GrantDate,
            request.DocumentRef.Trim(), string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(), cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.Asset", request.AssetId, new { SubsidyId = id, request.SubsidyAccount, request.Amount, request.GrantDate, request.DocumentRef });
        return id;
    }

    public async Task<long> Handle(DeleteAssetSubsidy request, CancellationToken cancellationToken)
    {
        var assetId = await store.DeleteAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.Asset", assetId, new { DeletedSubsidyId = request.Id });
        return assetId;
    }
}
