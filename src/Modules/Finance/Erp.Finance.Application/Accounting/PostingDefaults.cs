using Erp.Core.Contracts;

namespace Erp.Finance.Application.Accounting;

/// <summary>Un centru de cost activ al firmei (core.DimensionValue), pentru alegerea centrului implicit.</summary>
public sealed record PostingCostCenterOptionDto(int Id, string Code, string Name);

/// <summary>
/// Valorile implicite ale contarii pe firma (C1 3.2): centrul de cost pus pe liniile de cheltuieli si venituri (clasele 6 si 7) pe care
/// documentul nu l-a dat (setarea Fin.Posting.DefaultCostCenterId), cu centrele de cost din care se alege.
/// </summary>
public sealed record PostingDefaultsDto(int? DefaultCostCenterId, IReadOnlyList<PostingCostCenterOptionDto> CostCenters);

/// <summary>Citirea valorilor implicite ale contarii (fin.usp_PostingDefaults_Get, NET-06).</summary>
public interface IPostingDefaultsStore
{
    Task<PostingDefaultsDto> GetAsync(int companyId, CancellationToken ct);
}

/// <summary>Contabilitate › Conturi implicite: centrul de cost implicit al firmei si centrele de cost active.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.AccountView)]
public sealed record GetPostingDefaults : IQuery<PostingDefaultsDto>;

/// <summary>Salveaza centrul de cost implicit al firmei (null = fara). Centrul trebuie sa fie un centru de cost activ al firmei curente.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.AccountManage)]
[Audited("Fin.Posting.Defaults.Save")]
public sealed record SavePostingDefaults(int? DefaultCostCenterId) : ICommand<PostingDefaultsDto>;

internal sealed class GetPostingDefaultsHandler(IPostingDefaultsStore store, ICurrentContext context) : IQueryHandler<GetPostingDefaults, PostingDefaultsDto>
{
    public Task<PostingDefaultsDto> Handle(GetPostingDefaults request, CancellationToken cancellationToken) =>
        store.GetAsync(context.CompanyId, cancellationToken);
}

internal sealed class SavePostingDefaultsHandler(IPostingDefaultsStore store, Bank.IFinanceSettings settings, IDimensionLookup dimensions,
    ICurrentContext context, IAuditScope audit) : ICommandHandler<SavePostingDefaults, PostingDefaultsDto>
{
    public async Task<PostingDefaultsDto> Handle(SavePostingDefaults request, CancellationToken cancellationToken)
    {
        if (request.DefaultCostCenterId is { } id)
        {
            var value = await dimensions.GetAsync(id, cancellationToken).ConfigureAwait(false);
            if (value is null || value.CompanyId != context.CompanyId || value.DimensionType != DimensionTypes.CostCenter || !value.IsActive)
            {
                throw new ErpValidationException(new Dictionary<string, string[]>
                {
                    ["defaultCostCenterId"] = ["Alegeți un centru de cost activ al firmei."],
                });
            }
        }

        var text = request.DefaultCostCenterId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
        await settings.SaveAsync(context.CompanyId, PostingService.DefaultCostCenterSetting, text, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.Settings", context.CompanyId, new { request.DefaultCostCenterId });
        return await store.GetAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
    }
}
