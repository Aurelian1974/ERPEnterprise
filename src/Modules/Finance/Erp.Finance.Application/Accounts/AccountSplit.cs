using Erp.Core.Contracts;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Treasury;
using Erp.Finance.Contracts.Accounting;
using FluentValidation;

namespace Erp.Finance.Application.Accounts;

/// <summary>Contul de impartit (C1 3.4): codul, nivelul si starea.</summary>
public sealed record SplitSourceAccount(int Id, string Code, byte Level, bool IsActive, int? CompanyId, bool IsPostable);

/// <summary>Un analitic direct al contului, cu starea lui la data impartirii.</summary>
public sealed record SplitChildAccount(int Id, string Code, bool IsActive, bool IsPostable, DateOnly? ValidFrom, DateOnly? ValidTo, int? CompanyId);

/// <summary>Soldul contului pe o combinatie de dimensiuni si moneda: NetRon = debit − credit, NetCurrency cu semn (debit +).</summary>
public sealed record SplitBalanceRow(int? PartnerId, int? EmployeeId, int? CostCenterId, int? ProjectId, int? WarehouseId, int? SiteId, string? CurrencyCode,
    decimal NetRon, decimal NetCurrency);

public sealed record SplitInfo(SplitSourceAccount? Account, IReadOnlyList<SplitChildAccount> Children, IReadOnlyList<SplitBalanceRow> Balances);

/// <summary>Datele asistentului „Imparte contul” prin fin.usp_Account_SplitInfo (NET-06).</summary>
public interface IAccountSplitStore
{
    Task<SplitInfo> LoadAsync(int companyId, int accountId, DateOnly splitDate, CancellationToken ct);
}

/// <summary>Un analitic tinta si partea lui din sold, in procente (suma lor face 100).</summary>
public sealed record SplitTargetInput(int AccountId, string Percent);

/// <summary>Rezultatul: ciorna notei de reclasificare (se valideaza de om ca orice nota manuala) si cate linii a primit.</summary>
public sealed record AccountSplitResult(long EntryId, byte[] RowVersion, int LineCount, string MovedRon);

/// <summary>
/// „Imparte contul” (C1 3.4, C1-A4): muta soldul unui cont care are rulaj pe analiticele lui noi, printr-o nota de reclasificare datata la
/// <see cref="SplitDate"/> (data de la care analiticele sunt in vigoare). Soldul se ia din notele validate de pana la acea data, pe fiecare
/// combinatie de dimensiuni si moneda, si se imparte pe tinte dupa procente. Se creeaza o ciorna; lunile inchise nu se modifica.
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.AccountManage)]
[Audited("Fin.GlAccount.Split")]
public sealed record SplitAccount(int AccountId, DateOnly SplitDate, int JournalId, IReadOnlyList<SplitTargetInput> Targets, string? Description = null)
    : ICommand<AccountSplitResult>;

internal sealed class SplitAccountValidator : AbstractValidator<SplitAccount>
{
    public SplitAccountValidator()
    {
        RuleFor(x => x.Description).MaximumLength(400);
        RuleFor(x => x.Targets).NotEmpty().WithMessage("Alegeți cel puțin un analitic în care trece soldul.")
            .Must(t => t.Count <= 50).WithMessage("Soldul se împarte în cel mult 50 de analitice.");
        RuleFor(x => x.Targets).Must(t => t.Select(x => x.AccountId).Distinct().Count() == t.Count).WithMessage("Un analitic apare o singură dată.");
        RuleForEach(x => x.Targets).ChildRules(t =>
            t.RuleFor(x => x.Percent).Must(p => Percent(p) is > 0 and <= 100).WithMessage("Procentul e între 0 și 100."));
        RuleFor(x => x.Targets).Must(t => t.Sum(x => Percent(x.Percent) ?? 0) == 100m).WithMessage("Procentele analiticelor fac împreună 100.");
    }

    internal static decimal? Percent(string? value) =>
        decimal.TryParse(value, System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var p)
        && DecimalScale.Fits(p, 4) ? p : null;
}

internal sealed class SplitAccountHandler(IAccountSplitStore store, IJournalEntryStore entries, IPrecisionService precision, ICurrentContext context,
    TimeProvider time, IAuditScope audit) : ICommandHandler<SplitAccount, AccountSplitResult>
{
    public async Task<AccountSplitResult> Handle(SplitAccount request, CancellationToken cancellationToken)
    {
        if (!context.HasPermission(FinancePermissions.ManualEntryCreate))
        {
            throw new ErpException(ErpErrorKind.Forbidden, "FIN_SPLIT_NO_ENTRY_PERMISSION", "Împărțirea contului creează o notă de reclasificare: cere dreptul Fin.ManualEntry.Create.");
        }

        var info = await store.LoadAsync(context.CompanyId, request.AccountId, request.SplitDate, cancellationToken).ConfigureAwait(false);
        var account = info.Account ?? throw new ErpException(ErpErrorKind.NotFound, "FIN_ACCOUNT_NOT_FOUND", "Contul nu există.");
        if (!account.IsActive || account.Level < 3)
        {
            throw new ErpException(ErpErrorKind.Validation, "FIN_SPLIT_ACCOUNT", "Se împarte un cont sintetic activ al planului.");
        }

        var children = info.Children.ToDictionary(c => c.Id);
        foreach (var target in request.Targets)
        {
            if (!children.TryGetValue(target.AccountId, out var child) || !child.IsActive || !child.IsPostable
                || child.ValidFrom is not { } from || from > request.SplitDate || (child.ValidTo is { } to && to < request.SplitDate))
            {
                throw new ErpException(ErpErrorKind.Validation, "FIN_SPLIT_TARGET",
                    "Tinta e un analitic direct al contului, activ, fără alți descendenți și în vigoare la data împărțirii (data de la care e valabil e cel mult data aleasă).");
            }
        }

        var policy = await precision.ResolveAsync(context.CompanyId, null, null, cancellationToken).ConfigureAwait(false);
        var lines = new List<JournalLineRecord>();
        var moved = 0m;
        foreach (var row in info.Balances)
        {
            var side = row.NetRon > 0 ? (byte)1 : (byte)2;
            var other = side == 1 ? (byte)2 : (byte)1;
            var ron = Math.Abs(row.NetRon);
            var currency = Math.Abs(row.NetCurrency);
            var leftRon = ron;
            var leftCurrency = currency;
            for (var i = 0; i < request.Targets.Count; i++)
            {
                var target = request.Targets[i];
                var last = i == request.Targets.Count - 1;
                var share = SplitAccountValidator.Percent(target.Percent)!.Value / 100m;
                var shareRon = last ? leftRon : precision.RoundAmount(ron * share, policy);
                var shareCurrency = last ? leftCurrency : precision.RoundAmount(currency * share, policy);
                leftRon -= shareRon;
                leftCurrency -= shareCurrency;
                if (shareRon == 0)
                {
                    continue;
                }

                var code = row.CurrencyCode is not null && shareCurrency != 0 ? row.CurrencyCode : null;
                var amountCurrency = code is null ? (decimal?)null : shareCurrency;
                lines.Add(new JournalLineRecord(target.AccountId, side, shareRon, code, amountCurrency, row.PartnerId, row.EmployeeId, row.CostCenterId,
                    row.ProjectId, row.WarehouseId, row.SiteId, null));
                lines.Add(new JournalLineRecord(request.AccountId, other, shareRon, code, amountCurrency, row.PartnerId, row.EmployeeId, row.CostCenterId,
                    row.ProjectId, row.WarehouseId, row.SiteId, null));
                moved += shareRon;
            }
        }

        if (lines.Count == 0)
        {
            throw new ErpException(ErpErrorKind.Validation, "FIN_SPLIT_NO_BALANCE", "Contul nu are sold de mutat până la data aleasă.");
        }

        var saved = await entries.SaveDraftAsync(null, context.CompanyId, request.JournalId, Treasury.BusinessDay.Today(time), request.SplitDate,
            EntrySourceKind.Reclassification, request.Description?.Trim() is { Length: > 0 } d ? d : $"Împărțirea contului {account.Code} pe analitice",
            $"Împarte {account.Code}", lines, null, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.GlAccount", request.AccountId, request with { Description = request.Description });
        return new AccountSplitResult(saved.Id, saved.RowVersion, lines.Count, moved.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
    }
}
