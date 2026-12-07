using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;
using FluentValidation;

namespace Erp.Finance.Application.Periods;

/// <summary>
/// Un pas din definitia listei de verificari (C3 3.3, macheta c3-02): livrat sau propriu clientului; Severity e a implementarii pasului livrat
/// (null la pasii proprii si la pasii modulelor neinstalate); CanDeactivate = pas propriu sau livrat neblocant.
/// </summary>
public sealed record CloseStepDefinitionDto(string Code, string Name, string? Description, int SortOrder, bool IsSystem, bool IsActive,
    CloseCheckSeverity? Severity, bool CanDeactivate, byte[] RowVersion);

/// <summary>Lista de verificari a instalarii si ziua inchiderii operative automate a firmei (C3 3.2, decizia 2; null = oprita).</summary>
public sealed record CloseChecklistDto(IReadOnlyList<CloseStepDefinitionDto> Steps, int? AutoSoftCloseDay);

public sealed record CloseStepDefinitionRecord(string Code, string Name, string? Description, int SortOrder, bool IsSystem, bool IsActive, byte[] RowVersion);

/// <summary>Un pas propriu activ si confirmarea lui pe luna (null = neconfirmat).</summary>
public sealed record ManualStepRecord(string Code, string Name, string? Description, string? Note, DateTime? ConfirmedAt, string? ConfirmedByName);

/// <summary>Definitiile pasilor, confirmarile pasilor proprii si setarea inchiderii operative automate (fin.usp_PeriodCloseStep_*, NET-06).</summary>
public interface ICloseChecklistStore
{
    Task<IReadOnlyList<CloseStepDefinitionRecord>> ListAsync(CancellationToken ct);

    Task SaveAsync(string code, string name, string? description, int sortOrder, bool isActive, byte[]? rowVersion, int userId, CancellationToken ct);

    Task<IReadOnlyList<ManualStepRecord>> ManualAsync(int companyId, int periodId, CancellationToken ct);

    Task ConfirmAsync(int companyId, int periodId, string stepCode, bool confirm, string? note, int userId, CancellationToken ct);

    Task<string?> SettingAsync(int companyId, string code, CancellationToken ct);

    Task SaveSettingAsync(int companyId, string code, string value, int userId, CancellationToken ct);
}

/// <summary>
/// Inchiderea operativa automata (C3 3.2, decizia 2): oprita implicit; cu ziua Z (1–28) setata, o luna deschisa se inchide operativ din ziua Z a
/// lunii urmatoare (sau oricand dupa, daca jobul a lipsit).
/// </summary>
public static class AutoSoftClose
{
    public const string Setting = "Fin.Period.AutoSoftCloseDay";

    public static int? ParseDay(string? value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var day) && day is >= 1 and <= 28 ? day : null;

    public static bool IsDue(DateOnly today, int day, DateOnly periodEnd)
    {
        var months = (today.Year * 12 + today.Month) - (periodEnd.Year * 12 + periodEnd.Month);
        return months > 1 || (months == 1 && today.Day >= day);
    }
}

/// <summary>Lista de verificari si setarea inchiderii operative automate (macheta c3-02).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PeriodView)]
public sealed record GetCloseChecklist : IQuery<CloseChecklistDto>;

/// <summary>
/// Adauga un pas propriu (fara RowVersion) sau modifica un pas (C3 3.3): la pasii proprii denumirea, descrierea, ordinea si activarea; la pasii
/// livrati doar activarea, si numai la cei neblocanti.
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PeriodManageChecklist)]
[Audited("Fin.Period.Checklist")]
public sealed record SaveCloseStep(string Code, string Name, string? Description, int SortOrder, bool IsActive, byte[]? RowVersion) : ICommand<CloseChecklistDto>;

internal sealed class SaveCloseStepValidator : AbstractValidator<SaveCloseStep>
{
    public SaveCloseStepValidator()
    {
        RuleFor(x => x.Code).NotEmpty().Matches("^[A-Z][A-Z0-9_]{2,39}$").WithMessage("Codul are 3–40 de majuscule, cifre sau „_” și începe cu o literă.");
        RuleFor(x => x.Name).NotEmpty().WithMessage("Scrieți denumirea pasului.").MaximumLength(200);
        RuleFor(x => x.Description).MaximumLength(500);
        RuleFor(x => x.SortOrder).InclusiveBetween(1, 10000);
    }
}

/// <summary>Ziua inchiderii operative automate a firmei (C3 3.2, decizia 2): 1–28, sau null pentru oprita.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PeriodManageChecklist)]
[Audited("Fin.Period.AutoSoftClose")]
public sealed record SaveAutoSoftCloseDay(int? Day) : ICommand<CloseChecklistDto>;

internal sealed class SaveAutoSoftCloseDayValidator : AbstractValidator<SaveAutoSoftCloseDay>
{
    public SaveAutoSoftCloseDayValidator() => RuleFor(x => x.Day).InclusiveBetween(1, 28).When(x => x.Day is not null);
}

/// <summary>Confirma (sau anuleaza confirmarea) unui pas propriu pe o luna (C3 3.3), cu nota; lista il socoteste indeplinit la rularea urmatoare.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PeriodSoftClose)]
[Audited("Fin.Period.StepConfirm")]
public sealed record ConfirmCloseStep(int PeriodId, string StepCode, bool Confirm, string? Note) : ICommand<bool>;

internal sealed class ConfirmCloseStepValidator : AbstractValidator<ConfirmCloseStep>
{
    public ConfirmCloseStepValidator()
    {
        RuleFor(x => x.StepCode).NotEmpty().MaximumLength(40);
        RuleFor(x => x.Note).MaximumLength(500);
    }
}

internal sealed class CloseChecklistHandlers(ICloseChecklistStore store, IEnumerable<IPeriodCloseCheck> checks, ICurrentContext context,
    IAuditScope audit) :
    IQueryHandler<GetCloseChecklist, CloseChecklistDto>, ICommandHandler<SaveCloseStep, CloseChecklistDto>, ICommandHandler<SaveAutoSoftCloseDay, CloseChecklistDto>,
    ICommandHandler<ConfirmCloseStep, bool>
{
    public Task<CloseChecklistDto> Handle(GetCloseChecklist request, CancellationToken cancellationToken) => ChecklistAsync(cancellationToken);

    public async Task<CloseChecklistDto> Handle(SaveCloseStep request, CancellationToken cancellationToken)
    {
        var shipped = checks.ToDictionary(c => c.Code, StringComparer.Ordinal);
        var existing = (await store.ListAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(s => s.Code == request.Code);
        if (request.RowVersion is null && (existing is not null || shipped.ContainsKey(request.Code)))
        {
            throw ErpException.Conflict("FIN_CLOSE_STEP_EXISTS", "Există deja un pas cu acest cod.");
        }

        if (existing is { IsSystem: true } && !request.IsActive && shipped.TryGetValue(existing.Code, out var check) && check.Severity == CloseCheckSeverity.Blocking)
        {
            throw ErpException.Conflict("FIN_CLOSE_STEP_REQUIRED", "Pașii blocanți livrați nu se opresc; se poate trece peste ei, cu motiv, la închidere.");
        }

        await store.SaveAsync(request.Code, request.Name.Trim(), string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            request.SortOrder, request.IsActive, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.PeriodCloseStep", 0, new { request.Code, request.Name, request.IsActive, Created = request.RowVersion is null });
        return await ChecklistAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<CloseChecklistDto> Handle(SaveAutoSoftCloseDay request, CancellationToken cancellationToken)
    {
        await store.SaveSettingAsync(context.CompanyId, AutoSoftClose.Setting,
            request.Day?.ToString(CultureInfo.InvariantCulture) ?? "0", context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.CompanySetting", context.CompanyId, new { Setting = AutoSoftClose.Setting, request.Day });
        return await ChecklistAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> Handle(ConfirmCloseStep request, CancellationToken cancellationToken)
    {
        await store.ConfirmAsync(context.CompanyId, request.PeriodId, request.StepCode, request.Confirm,
            string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(), context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.AccountingPeriod", request.PeriodId, new { request.StepCode, request.Confirm, request.Note });
        return true;
    }

    private async Task<CloseChecklistDto> ChecklistAsync(CancellationToken ct)
    {
        var shipped = checks.ToDictionary(c => c.Code, StringComparer.Ordinal);
        var steps = (await store.ListAsync(ct).ConfigureAwait(false)).Select(s =>
        {
            CloseCheckSeverity? severity = s.IsSystem && shipped.TryGetValue(s.Code, out var c) ? c.Severity : null;
            return new CloseStepDefinitionDto(s.Code, s.Name, s.Description, s.SortOrder, s.IsSystem, s.IsActive, severity,
                !s.IsSystem || severity != CloseCheckSeverity.Blocking, s.RowVersion);
        }).ToList();
        return new CloseChecklistDto(steps, AutoSoftClose.ParseDay(await store.SettingAsync(context.CompanyId, AutoSoftClose.Setting, ct).ConfigureAwait(false)));
    }
}
