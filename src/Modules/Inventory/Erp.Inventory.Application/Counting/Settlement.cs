using Erp.Core.Contracts;
using Erp.Inventory.Domain;
using FluentValidation;

namespace Erp.Inventory.Application.Counting;

/// <summary>Totalurile stabilirii (macheta s6-03), la cost: plusuri, minusuri, pe moduri, nestabilit; pragul si aprobarea.</summary>
public sealed record SettlementSummaryDto(long Id, InventoryCountStatus Status, byte[] RowVersion, DateTime? SettledAt, DateTime? ApprovedAt, string PlusValue,
    string MinusValue, string NetMinusValue, string ShrinkageValue, string CompensatedValue, string LotCorrectionValue, string ChargeableValue,
    string NonChargeableValue, string UnsettledValue, int UnsettledLines, string? ApprovalThreshold, bool NeedsApproval);

/// <summary>Perisabilitatea unui articol (macheta s6-04): norma, baza din perioada, admisul, minusul si perisabilitatea aplicata.</summary>
public sealed record ShrinkageRowDto(int ItemVariantId, string VariantCode, string VariantName, int? ShrinkageNormId, string? Percent, byte? Base,
    string? LegalReference, DateOnly? FromDate, string BaseQty, string AdmittedQty, string MinusQty, string ShrinkageQty);

/// <summary>O pereche minus ↔ plus: 1 compensare (cu diferenta de valoare imputabila), 2 corectie de lot.</summary>
public sealed record SettlementPairDto(int Id, byte Kind, long MinusDifferenceId, string MinusVariantCode, string? MinusLotCode, long PlusDifferenceId,
    string PlusVariantCode, string? PlusLotCode, string? ConfusableGroupCode, string Qty, string MinusUnitCost, string PlusUnitCost, string ValueDiff,
    bool IsProposed);

/// <summary>O imputare: partea unei persoane din imputabilul unei diferente sau din diferenta de valoare a unei compensari, cu TVA.</summary>
public sealed record ImputationDto(int Id, long? InventoryDifferenceId, int? InventoryCompensationId, int? EmployeeId, int? PartnerId, string? PersonName,
    string SharePct, string Amount, string VatPercent, string VatAmount);

public sealed record InventorySettlementDto(SettlementSummaryDto Summary, IReadOnlyList<ShrinkageRowDto> Shrinkage, IReadOnlyList<SettlementPairDto> Pairs,
    IReadOnlyList<ImputationDto> Imputations);

public sealed record SettlementProposed(int LotCorrections, int Compensations, int ShrinkageLines, int UnsettledLines);

public sealed record SettlementChanged(long Id, string Number, byte[] RowVersion, InventoryCountStatus Status, bool NeedsApproval, bool IsApproved);

public sealed record DifferenceSettled(long Id, byte[] RowVersion);

/// <summary>Partea unei persoane (angajat sau partener) din imputabil, in procente.</summary>
public sealed record ImputationInput(int? EmployeeId, int? PartnerId, string SharePct);

public sealed record ShrinkageNormDto(int Id, int? ItemGroupId, string? ItemGroupName, int? ItemId, string? ItemCode, string? ItemName, byte? WarehouseKind,
    string Percent, byte Base, string? LegalReference, DateOnly ValidFrom, DateOnly? ValidTo, byte[] RowVersion);

public sealed record ConfusableGroupItemDto(int ItemVariantId, string VariantCode, string VariantName);

public sealed record ConfusableGroupDto(int Id, string Code, string Name, string? DecisionNo, DateOnly? DecisionDate, DateOnly ValidFrom, DateOnly? ValidTo,
    byte[] RowVersion, IReadOnlyList<ConfusableGroupItemDto> Items);

public sealed record DifferenceSettlement(long InventoryCountId, long Id, decimal ShrinkageQty, decimal ChargeableQty, decimal NonChargeableQty,
    string? NonChargeableReason, decimal? ReplacementPrice, IReadOnlyList<(int? EmployeeId, int? PartnerId, decimal SharePct)> Imputations, byte[] RowVersion);

/// <summary>Accesul la date al stabilirii diferentelor (inv.usp_InventoryCount_ProposeSettlement, _Settlement*, inv.usp_InventoryDifference_Settle, …).</summary>
public interface IInventorySettlementStore
{
    Task<InventorySettlementDto?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<SettlementProposed> ProposeAsync(int companyId, long id, int userId, CancellationToken ct);

    Task<DifferenceSettled> SettleAsync(int companyId, DifferenceSettlement settlement, int userId, CancellationToken ct);

    Task<int> SavePairAsync(int companyId, long countId, byte kind, long minusId, long plusId, decimal qty, int? employeeId, int userId, CancellationToken ct);

    Task DeletePairAsync(int companyId, long countId, int id, int userId, CancellationToken ct);

    Task<SettlementChanged> ChangeAsync(int companyId, long id, byte action, byte[] rowVersion, int userId, CancellationToken ct);

    Task<IReadOnlyList<ShrinkageNormDto>> NormsAsync(int companyId, CancellationToken ct);

    Task<InventorySaved> SaveNormAsync(int companyId, SaveShrinkageNorm norm, int userId, CancellationToken ct);

    Task<IReadOnlyList<ConfusableGroupDto>> GroupsAsync(int companyId, CancellationToken ct);

    Task<InventorySaved> SaveGroupAsync(int companyId, SaveConfusableGroup group, int userId, CancellationToken ct);
}

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountView)]
public sealed record GetInventorySettlement(long Id) : IQuery<InventorySettlementDto>;

/// <summary>Propunerea automata a cauzelor (S6 3.5–3.8); rescrie stabilirea existenta.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountSettle)]
[Audited("Inv.Count.ProposeSettlement")]
public sealed record ProposeSettlement(long Id) : ICommand<SettlementProposed>;

/// <summary>Stabilirea unei diferente: perisabilitatea, imputabilul (persoanele, pretul de inlocuire) si neimputabilul (motivul); cantitatile ca text.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountSettle)]
[Audited("Inv.Count.SettleDifference")]
public sealed record SettleDifference(long InventoryCountId, long Id, string ShrinkageQty, string ChargeableQty, string NonChargeableQty,
    string? NonChargeableReason, string? ReplacementPrice, IReadOnlyList<ImputationInput> Imputations, byte[] RowVersion) : ICommand<DifferenceSettled>;

/// <summary>O pereche minus ↔ plus: 1 compensare in grupa de confuzie, 2 corectie de lot; diferenta de valoare se impută angajatului dat sau gestionarului.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountSettle)]
[Audited("Inv.Count.SavePair")]
public sealed record SaveSettlementPair(long InventoryCountId, byte Kind, long MinusDifferenceId, long PlusDifferenceId, string Qty, int? EmployeeId = null)
    : ICommand<int>;

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountSettle)]
[Audited("Inv.Count.DeletePair")]
public sealed record DeleteSettlementPair(long InventoryCountId, int Id) : ICommand<bool>;

/// <summary>Incheierea stabilirii (regula 7): toate minusurile au cauze, perisabilitatea in norma, imputarile complete.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountSettle)]
[Audited("Inv.Count.CompleteSettlement")]
public sealed record CompleteSettlement(long Id, byte[] RowVersion) : ICommand<SettlementChanged>;

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountSettle)]
[Audited("Inv.Count.ReopenSettlement")]
public sealed record ReopenSettlement(long Id, byte[] RowVersion) : ICommand<SettlementChanged>;

/// <summary>Aprobarea directorului economic cand minusul net depaseste pragul (S6 3.7).</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountApprove)]
[Audited("Inv.Count.Approve")]
public sealed record ApproveInventoryCount(long Id, byte[] RowVersion) : ICommand<SettlementChanged>;

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountView)]
public sealed record GetShrinkageNorms : IQuery<IReadOnlyList<ShrinkageNormDto>>;

/// <summary>O norma de perisabilitate (S6 3.5): pe articol sau pe grupa, procentul (ca text) din iesiri (1) sau din stocul mediu (2).</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountNorms)]
[Audited("Inv.ShrinkageNorm.Save")]
public sealed record SaveShrinkageNorm(int? Id, int? ItemGroupId, int? ItemId, byte? WarehouseKind, string Percent, byte Base, string? LegalReference,
    DateOnly ValidFrom, DateOnly? ValidTo, byte[]? RowVersion) : ICommand<InventorySaved>;

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountView)]
public sealed record GetConfusableGroups : IQuery<IReadOnlyList<ConfusableGroupDto>>;

/// <summary>O grupa de sortimente confundabile (S6 3.6), aprobata prin decizie, cu cel putin doua articole.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountNorms)]
[Audited("Inv.ConfusableGroup.Save")]
public sealed record SaveConfusableGroup(int? Id, string Code, string Name, string? DecisionNo, DateOnly? DecisionDate, DateOnly ValidFrom, DateOnly? ValidTo,
    IReadOnlyList<int> ItemVariantIds, byte[]? RowVersion) : ICommand<InventorySaved>;

internal sealed class SettleDifferenceValidator : AbstractValidator<SettleDifference>
{
    public SettleDifferenceValidator()
    {
        RuleFor(x => x.ShrinkageQty).Must(Quantity.IsValidOptional).WithMessage("Perisabilitatea e un număr pozitiv sau zero.");
        RuleFor(x => x.ChargeableQty).Must(Quantity.IsValidOptional).WithMessage("Imputabilul e un număr pozitiv sau zero.");
        RuleFor(x => x.NonChargeableQty).Must(Quantity.IsValidOptional).WithMessage("Neimputabilul e un număr pozitiv sau zero.");
        RuleFor(x => x.ReplacementPrice).Must(Quantity.IsValidOptional).WithMessage("Prețul de înlocuire e un număr pozitiv.");
        RuleFor(x => x.NonChargeableReason).NotEmpty().When(x => Quantity.ParseOptional(x.NonChargeableQty) > 0)
            .WithMessage("Neimputabilul cere motivul (dosarul de furt, procesul-verbal de calamitate).").MaximumLength(400);
        RuleForEach(x => x.Imputations).Must(i => (i.EmployeeId is null) != (i.PartnerId is null) && Quantity.ParseOptional(i.SharePct) is > 0 and <= 100)
            .WithMessage("Fiecare imputare are un angajat sau un partener și un procent între 0 și 100.");
    }
}

internal sealed class SaveSettlementPairValidator : AbstractValidator<SaveSettlementPair>
{
    public SaveSettlementPairValidator()
    {
        RuleFor(x => x.Kind).InclusiveBetween((byte)1, (byte)2).WithMessage("Perechea e o compensare sau o corecție de lot.");
        RuleFor(x => x.Qty).Must(q => Quantity.ParseOptional(q) is > 0).WithMessage("Cantitatea perechii e pozitivă.");
    }
}

internal sealed class SaveShrinkageNormValidator : AbstractValidator<SaveShrinkageNorm>
{
    public SaveShrinkageNormValidator()
    {
        RuleFor(x => x).Must(x => (x.ItemGroupId is null) != (x.ItemId is null)).WithMessage("Norma se definește pe un articol sau pe o grupă.");
        RuleFor(x => x.Percent).Must(p => Quantity.ParseOptional(p) is > 0 and <= 100).WithMessage("Procentul normei e între 0 și 100.");
        RuleFor(x => x.Base).InclusiveBetween((byte)1, (byte)2).WithMessage("Baza e ieșirile din perioadă sau stocul mediu.");
        RuleFor(x => x.WarehouseKind).Must(k => k is null or 1 or 2).WithMessage("Tipul gestiunii e depozit sau magazin.");
        RuleFor(x => x.ValidTo).Must((x, to) => to is null || to >= x.ValidFrom).WithMessage("Sfârșitul valabilității e după început.");
        RuleFor(x => x.LegalReference).MaximumLength(400);
    }
}

internal sealed class SaveConfusableGroupValidator : AbstractValidator<SaveConfusableGroup>
{
    public SaveConfusableGroupValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(20).WithMessage("Codul grupei este obligatoriu (cel mult 20 de caractere).");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200).WithMessage("Denumirea grupei este obligatorie.");
        RuleFor(x => x.ItemVariantIds).Must(v => v.Distinct().Count() >= 2).WithMessage("Grupa de confuzie are cel puțin două articole.");
        RuleFor(x => x.ValidTo).Must((x, to) => to is null || to >= x.ValidFrom).WithMessage("Sfârșitul valabilității e după început.");
        RuleFor(x => x.DecisionNo).MaximumLength(40);
    }
}

internal sealed class InventorySettlementHandler(IInventorySettlementStore store, IInventoryCountStore counts, ICurrentContext context, IAuditScope audit)
    : IQueryHandler<GetInventorySettlement, InventorySettlementDto>, ICommandHandler<ProposeSettlement, SettlementProposed>,
    ICommandHandler<SettleDifference, DifferenceSettled>, ICommandHandler<SaveSettlementPair, int>, ICommandHandler<DeleteSettlementPair, bool>,
    ICommandHandler<CompleteSettlement, SettlementChanged>, ICommandHandler<ReopenSettlement, SettlementChanged>,
    ICommandHandler<ApproveInventoryCount, SettlementChanged>, IQueryHandler<GetShrinkageNorms, IReadOnlyList<ShrinkageNormDto>>,
    ICommandHandler<SaveShrinkageNorm, InventorySaved>, IQueryHandler<GetConfusableGroups, IReadOnlyList<ConfusableGroupDto>>,
    ICommandHandler<SaveConfusableGroup, InventorySaved>
{
    private async Task EnsureAsync(long id, string permission, CancellationToken ct)
    {
        if (await counts.GetAsync(context.CompanyId, id, ct).ConfigureAwait(false) is not { } count
            || !context.HasPermission(permission, new DimensionRef(DimensionTypes.Warehouse, count.WarehouseDimensionId)))
        {
            throw ErpException.NotFound("INV_COUNT_NOT_FOUND", "Inventarul nu există în firma curentă sau în gestiunile dumneavoastră.");
        }
    }

    public async Task<InventorySettlementDto> Handle(GetInventorySettlement request, CancellationToken cancellationToken)
    {
        await EnsureAsync(request.Id, InventoryPermissions.CountView, cancellationToken).ConfigureAwait(false);
        return await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound("INV_COUNT_NOT_FOUND", "Inventarul nu există în firma curentă.");
    }

    public async Task<SettlementProposed> Handle(ProposeSettlement request, CancellationToken cancellationToken)
    {
        await EnsureAsync(request.Id, InventoryPermissions.CountSettle, cancellationToken).ConfigureAwait(false);
        var proposed = await store.ProposeAsync(context.CompanyId, request.Id, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Inv.InventoryCount", request.Id, proposed);
        return proposed;
    }

    public async Task<DifferenceSettled> Handle(SettleDifference request, CancellationToken cancellationToken)
    {
        await EnsureAsync(request.InventoryCountId, InventoryPermissions.CountSettle, cancellationToken).ConfigureAwait(false);
        var settled = await store.SettleAsync(context.CompanyId, new DifferenceSettlement(request.InventoryCountId, request.Id,
            Quantity.ParseOptional(request.ShrinkageQty) ?? 0, Quantity.ParseOptional(request.ChargeableQty) ?? 0, Quantity.ParseOptional(request.NonChargeableQty) ?? 0,
            string.IsNullOrWhiteSpace(request.NonChargeableReason) ? null : request.NonChargeableReason.Trim(), Quantity.ParseOptional(request.ReplacementPrice),
            request.Imputations.Select(i => (i.EmployeeId, i.PartnerId, Quantity.ParseOptional(i.SharePct) ?? 0)).ToList(), request.RowVersion),
            context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Inv.InventoryDifference", request.Id, request with { RowVersion = [] });
        return settled;
    }

    public async Task<int> Handle(SaveSettlementPair request, CancellationToken cancellationToken)
    {
        await EnsureAsync(request.InventoryCountId, InventoryPermissions.CountSettle, cancellationToken).ConfigureAwait(false);
        var id = await store.SavePairAsync(context.CompanyId, request.InventoryCountId, request.Kind, request.MinusDifferenceId, request.PlusDifferenceId,
            Quantity.ParseOptional(request.Qty) ?? 0, request.EmployeeId, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Inv.InventoryCount", request.InventoryCountId, new { Pair = id, request.Kind, request.MinusDifferenceId, request.PlusDifferenceId, request.Qty });
        return id;
    }

    public async Task<bool> Handle(DeleteSettlementPair request, CancellationToken cancellationToken)
    {
        await EnsureAsync(request.InventoryCountId, InventoryPermissions.CountSettle, cancellationToken).ConfigureAwait(false);
        await store.DeletePairAsync(context.CompanyId, request.InventoryCountId, request.Id, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Inv.InventoryCount", request.InventoryCountId, new { DeletedPair = request.Id });
        return true;
    }

    private async Task<SettlementChanged> ChangeAsync(long id, byte action, byte[] rowVersion, string permission, CancellationToken ct)
    {
        await EnsureAsync(id, permission, ct).ConfigureAwait(false);
        var changed = await store.ChangeAsync(context.CompanyId, id, action, rowVersion, context.UserId, ct).ConfigureAwait(false);
        audit.Describe("Inv.InventoryCount", id, new { Action = action, changed.Status, changed.NeedsApproval, changed.IsApproved });
        return changed;
    }

    public Task<SettlementChanged> Handle(CompleteSettlement request, CancellationToken cancellationToken) =>
        ChangeAsync(request.Id, 1, request.RowVersion, InventoryPermissions.CountSettle, cancellationToken);

    public Task<SettlementChanged> Handle(ReopenSettlement request, CancellationToken cancellationToken) =>
        ChangeAsync(request.Id, 2, request.RowVersion, InventoryPermissions.CountSettle, cancellationToken);

    public Task<SettlementChanged> Handle(ApproveInventoryCount request, CancellationToken cancellationToken) =>
        ChangeAsync(request.Id, 3, request.RowVersion, InventoryPermissions.CountApprove, cancellationToken);

    public Task<IReadOnlyList<ShrinkageNormDto>> Handle(GetShrinkageNorms request, CancellationToken cancellationToken) =>
        store.NormsAsync(context.CompanyId, cancellationToken);

    public async Task<InventorySaved> Handle(SaveShrinkageNorm request, CancellationToken cancellationToken)
    {
        var saved = await store.SaveNormAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Inv.ShrinkageNorm", saved.Id, request with { RowVersion = null });
        return saved;
    }

    public Task<IReadOnlyList<ConfusableGroupDto>> Handle(GetConfusableGroups request, CancellationToken cancellationToken) =>
        store.GroupsAsync(context.CompanyId, cancellationToken);

    public async Task<InventorySaved> Handle(SaveConfusableGroup request, CancellationToken cancellationToken)
    {
        var saved = await store.SaveGroupAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Inv.ConfusableGroup", saved.Id, request with { RowVersion = null });
        return saved;
    }
}
