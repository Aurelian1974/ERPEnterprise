using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.Core.Application.Organization;

/// <summary>
/// Participatia la capitalul firmei HeldCompanyId (02.01, 3.1.1): detinatorul e o firma din instalare (HolderCompanyId) sau o
/// societate din afara grupului (ExternalHolderName si ExternalHolderCountryCode, codul fiscal optional). Procentul: sir zecimal
/// invariant cu cel mult 2 zecimale, de exemplu „70.00”. Se lucreaza pe firma detinuta (antetul X-Company-Id).
/// </summary>
[Module("Core")]
[RequiresPermission(CorePermissions.CompanyManage)]
[Audited("Core.CompanyShareholding.Save")]
public sealed record SaveCompanyShareholding(int? Id, int HeldCompanyId, int? HolderCompanyId, string? ExternalHolderName,
    string? ExternalHolderCountryCode, string? ExternalHolderFiscalCode, string CapitalPercent, byte[]? RowVersion) : ICommand<SavedEntity>;

[Module("Core")]
[RequiresPermission(CorePermissions.CompanyManage)]
[Audited("Core.CompanyShareholding.Delete")]
public sealed record DeleteCompanyShareholding(int Id, int HeldCompanyId, byte[] RowVersion) : ICommand<SavedEntity>;

/// <summary>Corpul cererii de stergere: versiunea participatiei (concurenta optimista, SQL-18).</summary>
public sealed record DeleteCompanyShareholdingBody(byte[] RowVersion);

internal sealed class SaveCompanyShareholdingValidator : AbstractValidator<SaveCompanyShareholding>
{
    public SaveCompanyShareholdingValidator()
    {
        RuleFor(x => x.HeldCompanyId).GreaterThan(0);
        RuleFor(x => x.CapitalPercent).Must(Shareholding.IsPercent)
            .WithMessage("Procentul din capital este un număr între 0,01 și 100, cu cel mult 2 zecimale.");
        RuleFor(x => x.HolderCompanyId).Must((x, holder) => holder != x.HeldCompanyId).When(x => x.HolderCompanyId is not null)
            .WithMessage("O firmă nu își poate deține propriile părți sociale în această evidență.");
        RuleFor(x => x).Must(x => x.HolderCompanyId is not null ^ !string.IsNullOrWhiteSpace(x.ExternalHolderName))
            .WithMessage("Alegeți o firmă din grup sau completați societatea din afara grupului.").OverridePropertyName("HolderCompanyId");
        RuleFor(x => x.ExternalHolderName).MaximumLength(200).WithMessage("Denumirea are cel mult 200 de caractere.");
        RuleFor(x => x.ExternalHolderCountryCode).NotEmpty().Matches("^[A-Z]{2}$").When(x => x.HolderCompanyId is null)
            .WithMessage("Țara societății din afara grupului este obligatorie.");
        RuleFor(x => x.ExternalHolderFiscalCode).MaximumLength(30).WithMessage("Codul fiscal are cel mult 30 de caractere.");
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class SaveCompanyShareholdingHandler(IOrganizationStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveCompanyShareholding, SavedEntity>
{
    public async Task<SavedEntity> Handle(SaveCompanyShareholding request, CancellationToken cancellationToken)
    {
        CompanyScope.Ensure(context, request.HeldCompanyId);
        static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        var external = request.HolderCompanyId is null;
        var command = request with
        {
            ExternalHolderName = external ? Clean(request.ExternalHolderName) : null,
            ExternalHolderCountryCode = external ? Clean(request.ExternalHolderCountryCode) : null,
            ExternalHolderFiscalCode = external ? Clean(request.ExternalHolderFiscalCode)?.ToUpperInvariant() : null,
        };
        var saved = await store.SaveShareholdingAsync(command, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core.CompanyShareholding", saved.Id, new
        {
            command.HeldCompanyId, command.HolderCompanyId, Name = command.ExternalHolderName, command.ExternalHolderCountryCode,
            command.ExternalHolderFiscalCode, command.CapitalPercent,
        });
        return saved;
    }
}

internal sealed class DeleteCompanyShareholdingHandler(IOrganizationStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<DeleteCompanyShareholding, SavedEntity>
{
    public async Task<SavedEntity> Handle(DeleteCompanyShareholding request, CancellationToken cancellationToken)
    {
        CompanyScope.Ensure(context, request.HeldCompanyId);
        await store.DeleteShareholdingAsync(request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core.CompanyShareholding", request.Id, new { request.HeldCompanyId });
        return new SavedEntity(request.Id, []);
    }
}

internal static class Shareholding
{
    public static bool IsPercent(string? value) =>
        value is not null
        && System.Text.RegularExpressions.Regex.IsMatch(value, "^[0-9]{1,3}(\\.[0-9]{1,2})?$")
        && decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture) is > 0m and <= 100m;
}
