using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using Erp.FixedAssets.Application.Operations;
using FluentValidation;

namespace Erp.FixedAssets.Application.InUse;

// Bunurile tertilor folosite de firma (02.15 M6 3.6, 10; decizia 9; pasul M6.7; ecranul m6-05): inregistrarea cu nota „8031” sau „8033” debit in partida
// simpla, restituirea (credit), anularea unei inregistrari gresite (suma cu semn opus); lista si raportul pe proprietar, contract si expirare.

public static class ThirdPartyKinds
{
    public const byte Rented = 1;
    public const byte Custody = 2;
}

public sealed record ThirdPartyAssetData(long Id, byte Kind, string OffBalanceAccountCode, string? InventoryNumber, string Name, int OwnerPartnerId,
    string OwnerName, string? ContractNumber, DateOnly? ContractStart, DateOnly? ContractEnd, decimal DeclaredValue, int LocationId, string LocationName,
    int? EmployeeId, string? EmployeeName, DateOnly ReceivedOn, DateOnly? ReturnedOn, byte Status, string? Notes, byte[] RowVersion);

public sealed record SavedThirdPartyAsset(long Id, byte[] RowVersion);

public sealed record ThirdPartyAssetRecord(long? Id, byte Kind, string? InventoryNumber, string Name, int OwnerPartnerId, string? ContractNumber,
    DateOnly? ContractStart, DateOnly? ContractEnd, decimal DeclaredValue, int LocationId, int? EmployeeId, DateOnly ReceivedOn, string? Notes,
    byte[]? RowVersion, bool AllocateNumber = false);

/// <summary>Portul bunurilor tertilor (fa.usp_ThirdPartyAsset_*).</summary>
public interface IThirdPartyAssetStore
{
    Task<IReadOnlyList<ThirdPartyAssetData>> ListAsync(int companyId, byte? status, int? ownerPartnerId, int? employeeId, DateOnly? expiringBy, long? id,
        CancellationToken ct);

    Task<(SavedThirdPartyAsset Saved, bool IsNew)> SaveAsync(int companyId, int userId, ThirdPartyAssetRecord record, CancellationToken ct);

    Task<byte[]> CloseAsync(int companyId, int userId, long id, byte status, DateOnly? returnedOn, byte[] rowVersion, CancellationToken ct);
}

/// <summary>Lista (filtrata pe stare, proprietar, persoana) sau raportul expirarilor: contractele active care expira in urmatoarele ExpiringDays zile.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseView)]
public sealed record GetThirdPartyAssets(byte? Status = null, int? OwnerPartnerId = null, int? EmployeeId = null, int? ExpiringDays = null)
    : IQuery<IReadOnlyList<ThirdPartyAssetDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ThirdPartyManage)]
[Audited("FixedAssets.ThirdPartyAsset.Save")]
// AllocateNumber: fara numar scris, se ia urmatorul numar din seria implicita a obiectelor de inventar (plan 5.1).
public sealed record SaveThirdPartyAsset(long? Id, byte Kind, string? InventoryNumber, string Name, int OwnerPartnerId, string? ContractNumber,
    DateOnly? ContractStart, DateOnly? ContractEnd, decimal DeclaredValue, int LocationId, int? EmployeeId, DateOnly ReceivedOn, string? Notes,
    byte[]? RowVersion, bool AllocateNumber = false) : ICommand<SavedThirdPartyAsset>;

/// <summary>Restituirea proprietarului (Cancel = false, cu data) sau anularea inregistrarii gresite (Cancel = true).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ThirdPartyManage)]
[Audited("FixedAssets.ThirdPartyAsset.Close")]
public sealed record CloseThirdPartyAsset(long Id, bool Cancel, DateOnly? ReturnedOn, byte[] RowVersion) : ICommand<SavedThirdPartyAsset>;

public sealed class SaveThirdPartyAssetValidator : AbstractValidator<SaveThirdPartyAsset>
{
    public SaveThirdPartyAssetValidator()
    {
        RuleFor(x => x.Kind).InclusiveBetween((byte)1, (byte)2).WithMessage("Alegeți felul: chirie sau custodie.");
        RuleFor(x => x.Name).NotEmpty().WithMessage("Denumirea este obligatorie.").MaximumLength(200);
        RuleFor(x => x.InventoryNumber).MaximumLength(30);
        RuleFor(x => x.ContractNumber).MaximumLength(60);
        RuleFor(x => x.Notes).MaximumLength(500);
        RuleFor(x => x.OwnerPartnerId).GreaterThan(0).WithMessage("Alegeți proprietarul.");
        RuleFor(x => x.LocationId).GreaterThan(0).WithMessage("Alegeți locul.");
        RuleFor(x => x.DeclaredValue).GreaterThanOrEqualTo(0).WithMessage("Valoarea declarată nu poate fi negativă.");
        RuleFor(x => x.ContractEnd).Must((x, end) => end is null || x.ContractStart is null || end >= x.ContractStart)
            .WithMessage("Sfârșitul contractului este înaintea începutului.");
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null);
    }
}

public sealed class CloseThirdPartyAssetValidator : AbstractValidator<CloseThirdPartyAsset>
{
    public CloseThirdPartyAssetValidator()
    {
        RuleFor(x => x.ReturnedOn).NotNull().When(x => !x.Cancel).WithMessage("Data restituirii este obligatorie.");
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

internal sealed class ThirdPartyAssetHandlers(IThirdPartyAssetStore store, IOutbox outbox, OperationPeriodGuard periods, ICurrentContext context,
    IAuditScope audit, TimeProvider time)
    : IQueryHandler<GetThirdPartyAssets, IReadOnlyList<ThirdPartyAssetDto>>, ICommandHandler<SaveThirdPartyAsset, SavedThirdPartyAsset>,
    ICommandHandler<CloseThirdPartyAsset, SavedThirdPartyAsset>
{
    public async Task<IReadOnlyList<ThirdPartyAssetDto>> Handle(GetThirdPartyAssets request, CancellationToken cancellationToken)
    {
        DateOnly? by = request.ExpiringDays is { } days ? BusinessDay.Today(time).AddDays(Math.Clamp(days, 0, 3660)) : null;
        var assets = await store.ListAsync(context.CompanyId, request.Status, request.OwnerPartnerId, request.EmployeeId, by, null, cancellationToken)
            .ConfigureAwait(false);
        return [.. assets.Select(a => a.ToDto())];
    }

    public async Task<SavedThirdPartyAsset> Handle(SaveThirdPartyAsset request, CancellationToken cancellationToken)
    {
        if (request.Id is null)
        {
            await periods.EnsureOpenAsync(request.ReceivedOn, cancellationToken).ConfigureAwait(false);
        }

        var (saved, isNew) = await store.SaveAsync(context.CompanyId, context.UserId, new ThirdPartyAssetRecord(request.Id, request.Kind,
            request.InventoryNumber, request.Name, request.OwnerPartnerId, request.ContractNumber, request.ContractStart, request.ContractEnd,
            request.DeclaredValue, request.LocationId, request.EmployeeId, request.ReceivedOn, request.Notes, request.RowVersion, request.AllocateNumber), cancellationToken)
            .ConfigureAwait(false);
        if (isNew)
        {
            var asset = await LoadAsync(saved.Id, cancellationToken).ConfigureAwait(false);
            await PublishAsync(asset, "IN", asset.ReceivedOn, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("FixedAssets.ThirdPartyAsset", saved.Id, new { request.Kind, request.Name, request.DeclaredValue, New = isNew });
        return saved;
    }

    public async Task<SavedThirdPartyAsset> Handle(CloseThirdPartyAsset request, CancellationToken cancellationToken)
    {
        var asset = await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false);
        var date = request.Cancel ? asset.ReceivedOn : request.ReturnedOn ?? asset.ReceivedOn;
        await periods.EnsureOpenAsync(request.Cancel ? BusinessDay.Today(time) : date, cancellationToken).ConfigureAwait(false);
        var version = await store.CloseAsync(context.CompanyId, context.UserId, request.Id, request.Cancel ? (byte)9 : (byte)2, request.ReturnedOn,
            request.RowVersion, cancellationToken).ConfigureAwait(false);
        await PublishAsync(asset, request.Cancel ? "CANCEL" : "OUT", date, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.ThirdPartyAsset", request.Id, new { request.Cancel, request.ReturnedOn });
        return new SavedThirdPartyAsset(request.Id, version);
    }

    private async Task<ThirdPartyAssetData> LoadAsync(long id, CancellationToken ct) =>
        (await store.ListAsync(context.CompanyId, null, null, null, null, id, ct).ConfigureAwait(false)).SingleOrDefault()
        ?? throw ErpException.NotFound(Configuration.FixedAssetErrorCodes.NotFound, "Bunul terțului nu există în firma curentă.");

    private Task PublishAsync(ThirdPartyAssetData asset, string movement, DateOnly date, CancellationToken ct)
    {
        var reference = asset.InventoryNumber ?? $"BT-{asset.Id.ToString(CultureInfo.InvariantCulture)}";
        var evt = new BunTertMiscat(asset.Id, reference, asset.Name, asset.OwnerPartnerId, asset.Kind, movement, date, asset.DeclaredValue, asset.LocationId,
            asset.EmployeeId)
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
            Accounting = ThirdPartyAccounting.Payload(asset.Id, reference, asset.Kind, movement, date, asset.DeclaredValue, asset.OwnerPartnerId),
        };
        return outbox.EnqueueAsync(evt, ct);
    }
}

/// <summary>Nota bunului tertului: componenta pe fel si miscare; fara valoare, fara nota.</summary>
public static class ThirdPartyAccounting
{
    public static AccountingPayload? Payload(long id, string reference, byte kind, string movement, DateOnly date, decimal value, int ownerPartnerId)
    {
        if (value == 0)
        {
            return null;
        }

        var prefix = kind == ThirdPartyKinds.Rented ? "ThirdPartyRented" : "ThirdPartyCustody";
        var (component, amount) = movement switch
        {
            "OUT" => (prefix + "Out", value),
            "CANCEL" => (prefix + "In", -value),
            _ => (prefix + "In", value),
        };
        return new AccountingPayload(FixedAssetDocumentTypes.ThirdPartyAsset, reference, date, date, "RON", 1m, [],
            [new AccountingComponent(component, amount, amount) { PartnerId = ownerPartnerId, SourceLineRef = id.ToString(CultureInfo.InvariantCulture) }])
        {
            SourceModule = FixedAssetsModule.Code, DocumentId = id, IsReversal = movement == "CANCEL", ReversedDocumentId = movement == "CANCEL" ? id : null,
            PartnerId = ownerPartnerId,
        };
    }
}
