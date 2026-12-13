using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.FixedAssets.Application.InUse;

/// <summary>Seria unei pozitii in folosinta, salvata.</summary>
public sealed record SavedInUseSerialNumber(long Id, string? SerialNumber);

/// <summary>
/// Seria unei pozitii in folosinta (02.15 M7 4.3, pasul M7.7a; plan 5.1, E9; decizia responsabilului proiectului din 13.12.2026): cautarea etichetei
/// deteriorate dupa serie la scanare si in lista obiectelor in folosinta. Gol = fara serie.
/// </summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseIssue)]
[Audited("FixedAssets.InUseRecord.SetSerialNumber")]
public sealed record SetInUseSerialNumber(long Id, string? SerialNumber) : ICommand<SavedInUseSerialNumber>;

internal sealed class SetInUseSerialNumberValidator : AbstractValidator<SetInUseSerialNumber>
{
    public SetInUseSerialNumberValidator() =>
        RuleFor(x => x.SerialNumber).MaximumLength(100).WithName("serialNumber").WithMessage("Seria are cel mult 100 de caractere.");
}

internal sealed class SetInUseSerialNumberHandler(IInUseIssueStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SetInUseSerialNumber, SavedInUseSerialNumber>
{
    public async Task<SavedInUseSerialNumber> Handle(SetInUseSerialNumber request, CancellationToken cancellationToken)
    {
        var serial = string.IsNullOrWhiteSpace(request.SerialNumber) ? null : request.SerialNumber.Trim();
        await store.SetSerialNumberAsync(context.CompanyId, request.Id, serial, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.InUseRecord", request.Id, new { SerialNumber = serial });
        return new SavedInUseSerialNumber(request.Id, serial);
    }
}
