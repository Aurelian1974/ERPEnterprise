using Erp.Finance.Contracts.Accounting;

namespace Erp.Finance.Domain.Accounting;

/// <summary>De unde vine contul unei linii de nota (C2 3.4): afisat pe linie, ca utilizatorul sa stie ce sa schimbe.</summary>
public enum ResolvedFrom : byte
{
    Override = 1,
    Item = 2,
    ItemGroup = 3,
    ItemType = 4,
    Partner = 5,
    Treasury = 6,
    OperationType = 7,
    Role = 8,
    Default = 9,
    Warehouse = 10,
    AssetGroup = 11,
}

/// <summary>Motivul pentru care un eveniment intra in coada „De contat” (C2 3.7).</summary>
public enum PostingFailureReason : byte
{
    AccountNotFound = 1,
    AccountInvalid = 2,
    DimensionMissing = 3,
    ClosedPeriod = 4,
    ModelMissing = 5,
    Unbalanced = 6,
    Unexpected = 7,
}

/// <summary>O linie de model (C2 3.2): componenta, filtrul, partea, semnul, cheia de cont, contul implicit, dimensiunile copiate si gruparea.</summary>
public sealed record ModelLineDef(int LineNumber, string Component, byte Side, string AccountKey, string? DefaultAccountCode = null, int Sign = 1,
    string? FilterVatCategory = null, string? FilterOperationTypeCode = null, byte CopyDimensions = Dimensions.All, byte GroupBy = 1,
    string? DescriptionTemplate = null);

/// <summary>O varianta de model (C2 3.2): conditiile pe antet si liniile; prima potrivita in ordinea prioritatii castiga.</summary>
public sealed record VariantDef(int Id, int Priority, string Name, IReadOnlyList<string> RequiredFlags, IReadOnlyList<string> ForbiddenFlags,
    IReadOnlyList<ModelLineDef> Lines, DateOnly ValidFrom, DateOnly? ValidTo = null, byte? PartnerKind = null, string? DocumentType = null);

/// <summary>Modelul unui tip de eveniment (C2 3.2), cu jurnalul notei si variantele.</summary>
public sealed record PostingModelDef(string EventType, int JournalId, IReadOnlyList<VariantDef> Variants);

/// <summary>Dimensiunile copiate de o linie de model din componenta pe linia de nota (masca de biti).</summary>
public static class Dimensions
{
    public const byte Partner = 1;
    public const byte Employee = 2;
    public const byte CostCenter = 4;
    public const byte Project = 8;
    public const byte Warehouse = 16;
    public const byte Site = 32;
    public const byte All = 63;
}

/// <summary>
/// Datele de configurare din care se gasesc conturile (C2 3.3, 3.4), incarcate o data pe nota: rolurile (cu conditiile lor), contul fiecarui
/// cont de trezorerie, contul corespondent al tipurilor de operatiuni si de cheltuieli, tipul partenerilor si modul de moneda al conturilor.
/// </summary>
public sealed record ResolutionContext(Func<string, byte?, string?, string?> RoleAccount, IReadOnlyDictionary<int, string> TreasuryAccounts,
    IReadOnlyDictionary<string, string> OperationTypeAccounts, IReadOnlyDictionary<string, string> ExpenseTypeAccounts, Func<int, byte?> PartnerKind,
    Func<string, byte> AccountCurrencyMode, decimal MaxRoundingDiff = 0.05m)
{
    /// <summary>Contul unei chei (Revenue, Expense, Stock, CostOfSales) pe grupa articolului componentei, cautat in sus pe arborele grupelor.</summary>
    public Func<AccountingComponent, string, string?> ItemGroupAccount { get; init; } = (_, _) => null;

    /// <summary>Contul de stoc al gestiunii (dimensiunea WAREHOUSE) si daca e prioritar (357, 354, 8033) fata de grupa articolului.</summary>
    public Func<int, WarehouseAccountDef?> WarehouseAccount { get; init; } = _ => null;

    /// <summary>Contul unei chei de imobilizare pe grupa de mijloace fixe a componentei (02.15 M1 3.9).</summary>
    public Func<AccountingComponent, string, string?> AssetGroupAccount { get; init; } = (_, _) => null;

    /// <summary>
    /// Contul e in afara bilantului (clasa 8, C1 IsOffBalance): se inregistreaza in partida simpla (OMFP 1802), deci nu intra in echilibrul notei
    /// (de exemplu 8035 la darea in folosinta a obiectelor de inventar, 02.15 M6).
    /// </summary>
    public Func<string, bool> IsOffBalance { get; init; } = _ => false;
}

/// <summary>Contul de stoc al unei gestiuni (C2 3.3): IsOverride = castiga inaintea grupei articolului, altfel vine dupa ea.</summary>
public sealed record WarehouseAccountDef(string Code, bool IsOverride);

/// <summary>O linie de nota rezultata din contare, inca pe cod de cont.</summary>
public sealed record PostingLine(string AccountCode, byte Side, decimal AmountRon, string? CurrencyCode, decimal? AmountCurrency, int? PartnerId, int? EmployeeId,
    int? CostCenterId, int? ProjectId, int? WarehouseId, int? SiteId, string? VatRateCode, string? VatCategory, string? Description, ResolvedFrom ResolvedFrom,
    string? SourceLineRef);

/// <summary>
/// Rezultatul contarii: liniile si varianta, sau motivul de coada cu detaliile (cheia, lantul incercat) si, cand contul lipseste, ultimul rol
/// incercat din lant (MissingRole), pe care ecranul De contat il poate seta direct (macheta c2-04).
/// </summary>
public sealed record PostingResult(int? VariantId, IReadOnlyList<PostingLine> Lines, PostingFailureReason? Failure, string? Details, string? MissingRole = null)
{
    public bool Succeeded => Failure is null;
}

/// <summary>
/// Contarea unui eveniment dupa model (C2 4.1 pasii 2–4), ca functie pura: varianta dupa flaguri, tipul partenerului si documentul; fiecare
/// linie de model pe componentele potrivite, cu contul gasit pe lantul cheii; gruparea pe cont si dimensiuni; diferenta de rotunjire pe rolul
/// RoundingGain / RoundingLoss pana la prag, peste prag coada (Unbalanced). Simularea (IPostingPreview) si contarea reala folosesc aceeasi functie.
/// </summary>
public static class PostingEngine
{
    public const string RoundingGainRole = "RoundingGain";

    /// <summary>Intrarea materialelor recuperate la casarea mijloacelor fixe (miscarea Stocurilor) si rolul contului ei implicit (3028).</summary>
    public const string RecoveryIn = "RECOVERY_IN";
    public const string RecoveredMaterialStockRole = "RecoveredMaterialStock";
    public const string RoundingLossRole = "RoundingLoss";

    public static PostingResult Build(PostingModelDef? model, AccountingPayload payload, ResolutionContext ctx)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(ctx);
        if (model is null)
        {
            return Fail(PostingFailureReason.ModelMissing, $"Nu există model de contare activ pentru {payload.DocumentType}.");
        }

        var kind = payload.PartnerId is { } p ? ctx.PartnerKind(p) : null;
        var variant = model.Variants.OrderBy(v => v.Priority).FirstOrDefault(v =>
            v.ValidFrom <= payload.AccountingDate && (v.ValidTo is null || v.ValidTo >= payload.AccountingDate)
            && v.RequiredFlags.All(f => payload.Flags.Contains(f, StringComparer.OrdinalIgnoreCase))
            && !v.ForbiddenFlags.Any(f => payload.Flags.Contains(f, StringComparer.OrdinalIgnoreCase))
            && (v.PartnerKind is null || v.PartnerKind == kind)
            && (v.DocumentType is null || string.Equals(v.DocumentType, payload.DocumentType, StringComparison.OrdinalIgnoreCase)));
        if (variant is null)
        {
            return Fail(PostingFailureReason.ModelMissing, $"Nicio variantă a modelului {model.EventType} nu se potrivește documentului.");
        }

        var raw = new List<PostingLine>();
        foreach (var line in variant.Lines.OrderBy(l => l.LineNumber))
        {
            foreach (var c in payload.Components.Where(c => string.Equals(c.Component, line.Component, StringComparison.OrdinalIgnoreCase)
                         && (line.FilterVatCategory is null || string.Equals(line.FilterVatCategory, c.VatCategory, StringComparison.OrdinalIgnoreCase))
                         && (line.FilterOperationTypeCode is null || string.Equals(line.FilterOperationTypeCode, c.OperationTypeCode, StringComparison.OrdinalIgnoreCase))))
            {
                var partner = c.PartnerId ?? payload.PartnerId;
                var (code, from, tried) = Resolve(line, c, payload, partner, ctx);
                if (code is null)
                {
                    return Fail(PostingFailureReason.AccountNotFound,
                        $"Cheia {line.AccountKey} pentru componenta {c.Component} nu a dat niciun cont (încercat: {string.Join(" → ", tried)}).") with
                    {
                        MissingRole = tried.Where(t => t.StartsWith(RoleStep, StringComparison.Ordinal)).Select(t => t[RoleStep.Length..]).LastOrDefault(),
                    };
                }

                var amount = c.AmountRon * line.Sign;
                if (amount == 0)
                {
                    continue;
                }

                var foreign = !string.Equals(payload.CurrencyCode, "RON", StringComparison.OrdinalIgnoreCase) && ctx.AccountCurrencyMode(code) != 0;
                var d = line.CopyDimensions;
                raw.Add(new PostingLine(code, line.Side, amount, foreign ? payload.CurrencyCode : null, foreign ? c.Amount * line.Sign : null,
                    (d & Dimensions.Partner) != 0 ? partner : null, (d & Dimensions.Employee) != 0 ? c.EmployeeId ?? payload.EmployeeId : null,
                    (d & Dimensions.CostCenter) != 0 ? c.CostCenterId : null, (d & Dimensions.Project) != 0 ? c.ProjectId : null,
                    (d & Dimensions.Warehouse) != 0 ? c.WarehouseId : null, (d & Dimensions.Site) != 0 ? c.SiteId : null, c.VatRateCode, c.VatCategory,
                    Describe(line.DescriptionTemplate, payload), from, line.GroupBy == 0 ? c.SourceLineRef : null));
            }
        }

        var lines = Group(raw, variant.Lines).ToList();
        var balanced = lines.Where(l => !ctx.IsOffBalance(l.AccountCode)).ToList();
        var difference = balanced.Where(l => l.Side == 1).Sum(l => l.AmountRon) - balanced.Where(l => l.Side == 2).Sum(l => l.AmountRon);
        if (difference != 0)
        {
            if (Math.Abs(difference) > ctx.MaxRoundingDiff)
            {
                return Fail(PostingFailureReason.Unbalanced, string.Create(System.Globalization.CultureInfo.GetCultureInfo("ro-RO"), $"Nota ar fi dezechilibrată cu {difference:N2} lei (o componentă fără linie de model?)."));
            }

            var role = difference > 0 ? RoundingGainRole : RoundingLossRole;
            var account = ctx.RoleAccount(role, null, null);
            if (account is null)
            {
                return Fail(PostingFailureReason.AccountNotFound, $"Rolul {role} nu are cont pentru diferența de rotunjire.") with { MissingRole = role };
            }

            lines.Add(new PostingLine(account, difference > 0 ? (byte)2 : (byte)1, Math.Abs(difference), null, null, null, null, null, null, null, null, null, null,
                "Diferență de rotunjire", ResolvedFrom.Role, null));
        }

        return lines.Count == 0 ? Fail(PostingFailureReason.Unbalanced, "Documentul nu are nicio sumă de contat.")
            : new PostingResult(variant.Id, lines, null, null);
    }

    /// <summary>Lantul de cautare al unei chei (C2 3.3): primul nivel care da un cont castiga; intoarce si nivelurile incercate.</summary>
    public static (string? Code, ResolvedFrom From, IReadOnlyList<string> Tried) Resolve(ModelLineDef line, AccountingComponent c, AccountingPayload payload,
        int? partnerId, ResolutionContext ctx)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(ctx);
        var tried = new List<string>();
        var kind = partnerId is { } p ? ctx.PartnerKind(p) : null;
        string? Role(string role)
        {
            tried.Add(RoleStep + role);
            return ctx.RoleAccount(role, kind, payload.CurrencyCode);
        }

        (string?, ResolvedFrom) Override()
        {
            tried.Add("contul de pe linie");
            return (c.GlAccountOverride, ResolvedFrom.Override);
        }

        (string?, ResolvedFrom) ItemGroup(string key)
        {
            tried.Add("grupa articolului");
            return (ctx.ItemGroupAccount(c, key), ResolvedFrom.ItemGroup);
        }

        (string?, ResolvedFrom) Warehouse(bool overrideOnly)
        {
            tried.Add(overrideOnly ? "gestiunea (cont prioritar)" : "gestiunea");
            var w = c.WarehouseId is { } id ? ctx.WarehouseAccount(id) : null;
            return (w is not null && w.IsOverride == overrideOnly ? w.Code : null, ResolvedFrom.Warehouse);
        }

        (string?, ResolvedFrom) AssetGroup(string key)
        {
            tried.Add("grupa de mijloace fixe");
            return (c.AssetGroupId is null ? null : ctx.AssetGroupAccount(c, key), ResolvedFrom.AssetGroup);
        }

        (string?, ResolvedFrom) Found = line.AccountKey switch
        {
            "Treasury" => (Lookup(ctx.TreasuryAccounts, c.TreasuryAccountId, tried, "contul de trezorerie"), ResolvedFrom.Treasury),
            "TreasuryCounter" => First(Override(), (Lookup(ctx.OperationTypeAccounts, c.OperationTypeCode, tried, "tipul de operațiune"), ResolvedFrom.OperationType)),
            "Expense" => First(Override(), ItemGroup("Expense"),
                (Lookup(ctx.ExpenseTypeAccounts, c.ExpenseTypeCode, tried, "tipul de cheltuială"), ResolvedFrom.OperationType), (Role("PurchaseExpense"), ResolvedFrom.Role)),
            "Revenue" => First(Override(), ItemGroup("Revenue"), (Role("SalesRevenue"), ResolvedFrom.Role)),
            "CostOfSales" => First(Override(), ItemGroup("CostOfSales"), (Role("CostOfGoodsSold"), ResolvedFrom.Role)),
            // Materialele recuperate la casare (02.15 M5.2; raspunsul 3 al expertului contabil): contul articolului (grupa, de exemplu 3024 pentru
            // piese) → rolul RecoveredMaterialStock (3028 deseuri) → contul gestiunii; nu 371 (deseurile nu sunt marfuri), nici contul implicit al modelului.
            "Stock" when string.Equals(c.OperationTypeCode, RecoveryIn, StringComparison.Ordinal) => First(Override(), Warehouse(true), ItemGroup("Stock"),
                (Role(RecoveredMaterialStockRole), ResolvedFrom.Role), Warehouse(false)),
            "Stock" => First(Override(), Warehouse(true), ItemGroup("Stock"), Warehouse(false), (Role("StockAccount"), ResolvedFrom.Role)),
            "RetailMarkup" => First(Override(), (Role("RetailMarkup"), ResolvedFrom.Role)),
            "GoodsReceivedNotInvoiced" => First(Override(), (Role("SupplierInvoicesToReceive"), ResolvedFrom.Role)),
            "CustomerInvoicesToIssue" => First(Override(), (Role("CustomerInvoicesToIssue"), ResolvedFrom.Role)),
            // Fara contul de pe linie (C2 3.3): la diferenta de curs, componenta il poarta pentru cealalta parte a notei (EventAccount, 765 sau 665).
            "PartnerReceivable" => (Role("CustomerReceivable"), ResolvedFrom.Role),
            "PartnerPayable" => (Role("SupplierPayable"), ResolvedFrom.Role),
            "CustomerAdvance" => First(Override(), (Role("CustomerAdvance"), ResolvedFrom.Role)),
            "SupplierAdvance" => First(Override(), (Role("SupplierAdvance"), ResolvedFrom.Role)),
            "VatCollected" or "VatDeductible" or "VatPending" or "FxGain" or "FxLoss" or "IndexGain" or "IndexLoss" or "CashInTransit"
                => First(Override(), (Role(line.AccountKey), ResolvedFrom.Role)),
            "EventAccount" => Override(),
            // Cheile mijloacelor fixe (02.15 M1 3.9): override → grupa (cand cheia are cont pe grupa) → rol → implicit.
            _ when AssetAccountKeys.Roles.ContainsKey(line.AccountKey) || AssetAccountKeys.FromGroup.Contains(line.AccountKey) => First(Override(),
                AssetAccountKeys.FromGroup.Contains(line.AccountKey) ? AssetGroup(line.AccountKey) : (null, ResolvedFrom.AssetGroup),
                AssetAccountKeys.Roles.TryGetValue(line.AccountKey, out var role) ? (Role(role), ResolvedFrom.Role) : (null, ResolvedFrom.Role)),
            _ => (null, ResolvedFrom.Default),
        };
        if (Found.Item1 is { Length: > 0 } code)
        {
            return (Analytic(code, Found.Item2), Found.Item2, tried);
        }

        if (line.AccountKey == "Stock" && string.Equals(c.OperationTypeCode, RecoveryIn, StringComparison.Ordinal))
        {
            return (null, ResolvedFrom.Default, tried);
        }

        tried.Add("contul implicit al modelului");
        return (line.DefaultAccountCode is null ? null : Analytic(line.DefaultAccountCode, ResolvedFrom.Default), ResolvedFrom.Default, tried);

        // Analiticul de loc si gestiune al fisei (02.15 M4.1b): numai pe cheile 21x/28xx/29x si nu peste contul de pe linie.
        string Analytic(string account, ResolvedFrom from) =>
            from != ResolvedFrom.Override && !string.IsNullOrWhiteSpace(c.AccountAnalytic) && AssetAccountKeys.PlacementAnalytic.Contains(line.AccountKey)
                ? $"{account}.{c.AccountAnalytic.Trim()}"
                : account;
    }

    private static (string?, ResolvedFrom) First(params (string? Code, ResolvedFrom From)[] options) =>
        options.FirstOrDefault(o => !string.IsNullOrEmpty(o.Code)) is { Code: not null } hit ? hit : (null, ResolvedFrom.Default);

    private static string? Lookup(IReadOnlyDictionary<int, string> map, int? key, List<string> tried, string label)
    {
        tried.Add(label);
        return key is { } k && map.TryGetValue(k, out var code) ? code : null;
    }

    private static string? Lookup(IReadOnlyDictionary<string, string> map, string? key, List<string> tried, string label)
    {
        tried.Add(label);
        return key is not null && map.TryGetValue(key, out var code) ? code : null;
    }

    private static IEnumerable<PostingLine> Group(IReadOnlyList<PostingLine> lines, IReadOnlyList<ModelLineDef> model)
    {
        // Gruparea implicita (GroupBy 1): pe cont, parte si toate dimensiunile; liniile cu GroupBy 0 au SourceLineRef si raman separate.
        return lines.GroupBy(l => (l.AccountCode, l.Side, l.CurrencyCode, l.PartnerId, l.EmployeeId, l.CostCenterId, l.ProjectId, l.WarehouseId, l.SiteId,
                l.VatRateCode, l.SourceLineRef))
            .Select(g => g.First() with
            {
                AmountRon = g.Sum(l => l.AmountRon), AmountCurrency = g.First().AmountCurrency is null ? null : g.Sum(l => l.AmountCurrency),
            })
            .Where(l => l.AmountRon != 0);
    }

    private static string? Describe(string? template, AccountingPayload payload) =>
        template?.Replace("{DocumentType}", payload.DocumentType, StringComparison.Ordinal)
            .Replace("{DocumentNumber}", payload.DocumentNumber ?? "", StringComparison.Ordinal).Trim();

    private static PostingResult Fail(PostingFailureReason reason, string details) => new(null, [], reason, details);

    private const string RoleStep = "rolul ";
}
