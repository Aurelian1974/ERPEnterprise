using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Application.InUse;

/// <summary>
/// Validarea si stornarea darii in folosinta (02.15 M6 3.1, 4.4), comune comenzilor din ecran si portului din Stocuri: perioada, numarul, pozitiile
/// calculate in C#, evenimentul ObiectInventarDatInFolosinta cu nota 8035 (numai la OBF-BC) si auditul.
/// </summary>
public sealed class InUseIssueService(IInUseIssueStore store, IFixedAssetConfigurationStore configuration, INumberSeriesService numbers,
    OperationPeriodGuard periods, IPrecisionService precision, IOutbox outbox, ICurrentContext context, IAuditScope audit)
{
    /// <summary>Valideaza ciorna data (65751 inainte de numar), intoarce noua versiune.</summary>
    public async Task<byte[]> ValidateAsync(InUseIssueData document, byte[] rowVersion, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);
        var missing = document.Lines.FirstOrDefault(l => l.EmployeeId is null && l.LocationId is null);
        if (missing is not null)
        {
            throw new ErpException(ErpErrorKind.Validation, InUseErrorCodes.ReceiverRequired,
                $"Linia {missing.LineNumber} ({missing.ItemName}) nu are persoana primitoare și nici locația.");
        }

        await periods.EnsureOpenAsync(document.DocumentDate, ct).ConfigureAwait(false);
        var settings = await configuration.GetSettingsAsync(context.CompanyId, ct).ConfigureAwait(false);
        var info = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        var pieces = InUseCalculations.Pieces(document.Lines, settings?.InUseIndividualNumbers ?? false, v => precision.RoundAmount(v, info));
        var number = await numbers.NextAsync(context.CompanyId, FixedAssetDocumentTypes.InUseIssue, document.DocumentDate, ct).ConfigureAwait(false);
        var posted = await store.ValidateAsync(context.CompanyId, context.UserId, document.Id, rowVersion, number.Formatted, pieces, ct).ConfigureAwait(false);
        await EnqueueAsync(document, number.Formatted, posted.Positions, reversal: false, settings?.InUsePersonAnalytics ?? false, ct).ConfigureAwait(false);
        audit.Describe("FixedAssets.InUseIssue", document.Id,
            new { Validated = true, Number = number.Formatted, Positions = posted.Positions.Count, Value = posted.Positions.Sum(p => p.Value) });
        return posted.RowVersion;
    }

    /// <summary>Storneaza darea validata (65780 daca pozitiile s-au mutat), cu evenimentul de semn opus.</summary>
    public async Task ReverseAsync(InUseIssueData document, DateOnly date, string reason, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);
        await periods.EnsureOpenAsync(date, ct).ConfigureAwait(false);
        var settings = await configuration.GetSettingsAsync(context.CompanyId, ct).ConfigureAwait(false);
        var posted = await store.ReverseAsync(context.CompanyId, context.UserId, document.Id, date, reason, ct).ConfigureAwait(false);
        await EnqueueAsync(document, document.Number ?? string.Empty, posted.Positions, reversal: true, settings?.InUsePersonAnalytics ?? false, ct)
            .ConfigureAwait(false);
        audit.Describe("FixedAssets.InUseIssue", document.Id, new { Reversed = true, ReversalDate = date, Reason = reason });
    }

    private Task EnqueueAsync(InUseIssueData document, string number, IReadOnlyList<InUsePositionValue> positions, bool reversal, bool personAnalytics,
        CancellationToken ct)
    {
        var evt = new ObiectInventarDatInFolosinta(document.Id, number, document.TransactionCode, document.DocumentDate, document.SourceStockIssueId, reversal,
            positions)
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
            Accounting = document.PostsOffBalance
                ? InUseCalculations.Accounting(document.Id, number, document.DocumentDate, positions, reversal, personAnalytics)
                : null,
        };
        return outbox.EnqueueAsync(evt, ct);
    }
}

/// <summary>
/// Portul Stocurilor (Inventory.Contracts.IInUseIssuePort, 02.15 M6.2): la validarea bonului de consum, liniile obiectelor de inventar devin darea OBF-BC
/// (validata imediat cu AutoInUseFromStockIssue, altfel ciorna „De dat in folosinta”); la stornarea bonului, darea se storneaza sau ciorna se anuleaza.
/// Fara licenta, fara setarile firmei sau cu evidenta de folosinta oprita (InUseTracking = 0), nu face nimic.
/// </summary>
public sealed class InUseStockIssuePort(IInUseIssueStore store, IFixedAssetConfigurationStore configuration, InUseIssueService service,
    IPrecisionService precision, ICurrentContext context, ILicenseInfo license) : Erp.Inventory.Contracts.IInUseIssuePort
{
    public async Task IssueFromStockAsync(Erp.Inventory.Contracts.InUseFromStockRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var settings = await SettingsAsync(request.CompanyId, ct).ConfigureAwait(false);
        if (settings is null || request.Lines.Count == 0)
        {
            return;
        }

        var stock = await store.StockContextAsync(request.CompanyId, request.StockIssueId, [.. request.Lines.Select(l => l.ItemVariantId).Distinct()], ct)
            .ConfigureAwait(false);
        var lines = request.Lines.Where(l => stock.Items.ContainsKey(l.ItemVariantId) && l.Quantity > 0).ToList();
        if (lines.Count == 0)
        {
            return;
        }

        if (stock.TransactionTypeId is not { } transaction)
        {
            throw new ErpException(ErpErrorKind.Validation, InUseErrorCodes.Invalid,
                "Tranzacția de dare în folosință din bonul de consum (OBF-BC) nu este activă; obiectele de inventar nu se pot da în folosință.");
        }

        if (settings.AutoInUseFromStockIssue && lines.FirstOrDefault(l => l.EmployeeId is null && l.LocationId is null) is { } missing)
        {
            throw new ErpException(ErpErrorKind.Validation, InUseErrorCodes.ReceiverRequired,
                $"Linia bonului cu obiectul de inventar (varianta {missing.ItemVariantId}) nu are persoana primitoare și nici locația.");
        }

        var records = new List<InUseIssueLineRecord>(lines.Count);
        short number = 0;
        foreach (var l in lines)
        {
            var itemId = stock.Items[l.ItemVariantId];
            var info = await precision.ResolveAsync(request.CompanyId, itemId, null, ct).ConfigureAwait(false);
            records.Add(new InUseIssueLineRecord(++number, l.StockIssueLineId, itemId, l.ItemVariantId, l.Quantity,
                precision.RoundPrice(l.Amount / l.Quantity, info), l.Amount, l.EmployeeId, l.LocationId, l.CostCenterId, null));
        }

        var saved = await store.SaveAsync(new InUseIssueRecord(null, request.CompanyId, transaction, request.IssueDate, request.StockIssueId, request.Number,
            PostsOffBalance: true, null, records, null), context.UserId, ct).ConfigureAwait(false);
        if (settings.AutoInUseFromStockIssue)
        {
            var document = await store.GetAsync(request.CompanyId, saved.Id, ct).ConfigureAwait(false)
                ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Darea în folosință nu există în firma curentă.");
            await service.ValidateAsync(document, saved.RowVersion, ct).ConfigureAwait(false);
        }
    }

    public async Task ReverseAsync(int companyId, int stockIssueId, DateOnly reversalDate, CancellationToken ct)
    {
        if (!license.IsModuleActive(FixedAssetsModule.Code))
        {
            return;
        }

        var stock = await store.StockContextAsync(companyId, stockIssueId, [], ct).ConfigureAwait(false);
        if (stock.IssueId is not { } id || await store.GetAsync(companyId, id, ct).ConfigureAwait(false) is not { } document)
        {
            return;
        }

        if (document.Status == 1)
        {
            await store.CancelAsync(companyId, context.UserId, document.Id, document.RowVersion, ct, fromSource: true).ConfigureAwait(false);
            return;
        }

        await service.ReverseAsync(document, reversalDate, $"Stornarea bonului de consum {document.SourceNumber}", ct).ConfigureAwait(false);
    }

    private async Task<FixedAssetSettingsDto?> SettingsAsync(int companyId, CancellationToken ct)
    {
        if (!license.IsModuleActive(FixedAssetsModule.Code))
        {
            return null;
        }

        var settings = await configuration.GetSettingsAsync(companyId, ct).ConfigureAwait(false);
        return settings is { InUseTracking: 1 } ? settings : null;
    }
}
