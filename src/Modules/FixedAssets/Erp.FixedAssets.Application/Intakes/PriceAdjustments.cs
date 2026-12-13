using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.FixedAssets.Application.Behaviors;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Contracts;
using Erp.Purchasing.Contracts;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Erp.FixedAssets.Application.Intakes;

// Ajustarea de pret NIR -> factura (02.15 M2 3.4, pasul M2.4b) si generarea automata a intrarilor din achizitii (M1 3.11, IntakeFromInvoiceMode 2 si 3).

/// <summary>O fisa intrata (sau in ciorna) dintr-o linie sursa: intrarea, starea ei, linia si daca fisa are deja amortizare.</summary>
public sealed record SourcedAsset(long AssetIntakeId, byte IntakeStatus, long IntakeLineId, long AssetId, bool IsDepreciated);

/// <summary>Partea unei fise din diferenta de pret, cu linia facturii care a adus-o.</summary>
public sealed record PriceAdjustmentLine(long AssetId, decimal Amount, string SourceDocumentType, long SourceDocumentId, long SourceLineId);

/// <summary>Documentul MFI-ADJ de scris: numarul din seria intrarilor, data facturii, furnizorul si numarul facturii ca document sursa.</summary>
public sealed record PriceAdjustmentRecord(int CompanyId, int TransactionTypeId, string Number, DateOnly DocumentDate, int? PartnerId, string? SourceDocumentRef,
    IReadOnlyList<PriceAdjustmentLine> Lines);

/// <summary>Ajustarea scrisa: Id-ul, modul de obtinere si fisele cu sumele pe regim (pentru MijlocFixIntrat).</summary>
public sealed record PostedPriceAdjustment(long Id, string AcquisitionModeCode, IReadOnlyList<PostedIntakeAsset> Assets);

/// <summary>Portul ajustarilor (fa.usp_AssetIntake_SourceAssets, fa.usp_AssetIntakeLine_AdjustValue, fa.usp_AssetIntake_PriceAdjust).</summary>
public interface IAssetPriceAdjustmentStore
{
    Task<IReadOnlyList<SourcedAsset>> GetSourcedAssetsAsync(int companyId, string sourceDocumentType, long sourceLineId, CancellationToken ct);

    Task AdjustDraftLinesAsync(int companyId, int userId, IReadOnlyList<(long IntakeLineId, decimal Amount)> lines, CancellationToken ct);

    Task<PostedPriceAdjustment> SaveAsync(PriceAdjustmentRecord adjustment, int userId, CancellationToken ct);
}

public static class PriceAdjustments
{
    /// <summary>Ajustarea MFI-ADJ e document de sistem: se storneaza odata cu factura (stornarea trimite diferenta cu semn opus), nu din registru.</summary>
    public static void EnsureNotAdjustment(AssetIntakeData intake)
    {
        ArgumentNullException.ThrowIfNull(intake);
        if (intake.Behavior == IntakeOperations.PriceAdjustmentBehavior)
        {
            throw ErpException.Conflict("FA_INTAKE_STATUS",
                "Ajustarea de preț se corectează prin factura de furnizor: stornarea facturii trimite diferența cu semn opus.");
        }
    }

    /// <summary>
    /// Partea fiecarei fise din diferenta liniei NIR-ului: diferenta se imparte egal pe toate bucatile receptionate (qtyBase), rotunjit; daca toate bucatile sunt
    /// deja fise, prima primeste restul, ca suma sa fie exact diferenta. Bucatile inca nepreluate isi au partea in valoarea din coada.
    /// </summary>
    public static IReadOnlyList<decimal> Shares(decimal difference, decimal qtyBase, int assets, Func<decimal, decimal> round)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (assets <= 0 || qtyBase <= 0m)
        {
            return [];
        }

        var share = round(difference / qtyBase);
        var shares = Enumerable.Repeat(share, assets).ToArray();
        if (assets >= qtyBase)
        {
            shares[0] = difference - (share * (assets - 1));
        }

        return shares;
    }

    /// <summary>Blocul de contare al ajustarii: AssetCost pe fiecare fisa (regimul contabil), operatia SUPPLIER_INVOICE („21x = 231.PRL”, cu minus la scadere).</summary>
    public static AccountingPayload? Accounting(long id, string number, DateOnly date, int? partnerId, IReadOnlyList<PostedIntakeAsset> assets)
    {
        ArgumentNullException.ThrowIfNull(assets);
        var components = assets
            .Select(a => (Asset: a, Book: a.Books.FirstOrDefault(b => b.BookCode == AssetBooks.Book)))
            .Where(x => x.Book is not null && x.Book.GrossValue != 0m)
            .Select(x => new AccountingComponent("AssetCost", x.Book!.GrossValue, x.Book.GrossValue)
            {
                AssetGroupId = x.Asset.AssetGroupId, AssetId = x.Asset.AssetId, InventoryNumber = x.Asset.InventoryNumber,
                OperationTypeCode = IntakeOperations.SupplierInvoice, CostCenterId = x.Asset.CostCenterId, PartnerId = partnerId,
                SourceLineRef = x.Asset.AssetId.ToString(CultureInfo.InvariantCulture),
            })
            .ToList();
        return components.Count == 0
            ? null
            : new AccountingPayload(FixedAssetDocumentTypes.AssetIntake, number, date, date, "RON", 1m, [], components)
            {
                SourceModule = FixedAssetsModule.Code, DocumentId = id, PartnerId = partnerId,
            };
    }
}

/// <summary>
/// Consumatorul DiferentaPretFactura (M2 3.4): pe fiecare linie a facturii, fisele intrate din linia NIR-ului primesc partea lor din diferenta. Fisele validate primesc
/// un document MFI-ADJ (randuri ADJUST in jurnal, prospectiv daca fisa e deja amortizata) si nota „21x = 231.PRL”; fisele inca in ciorna isi cresc valoarea de intrare.
/// Linia nepreluata are diferenta in valoarea din coada. Ruleaza in tranzactia consumatorului, cu contextul de sistem al firmei.
/// </summary>
public sealed class AssetPriceAdjustment(IAssetPriceAdjustmentStore store, IAssetPurchaseLineReader purchases, ITransactionTypeService transactions,
    INumberSeriesService numbers, IPrecisionService precision, IOutbox outbox, ICurrentContext context)
{
    public async Task ApplyAsync(DiferentaPretFactura evt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(evt);
        var companyId = context.CompanyId;
        var info = await precision.ResolveAsync(companyId, null, null, ct).ConfigureAwait(false);
        decimal Round(decimal v) => precision.RoundAmount(v, info);

        var receiptLines = (await purchases.ListReceiptLinesAsync(companyId, [.. evt.Lines.Select(l => l.ReceiptLineId)], ct).ConfigureAwait(false))
            .ToDictionary(l => l.LineId);
        var drafts = new List<(long IntakeLineId, decimal Amount)>();
        var validated = new List<PriceAdjustmentLine>();
        foreach (var line in evt.Lines)
        {
            if (!receiptLines.TryGetValue(line.ReceiptLineId, out var receiptLine))
            {
                // NIR-ul stornat intre timp: diferenta ramane a facturii (nimic de ajustat in registru).
                continue;
            }

            var assets = await store.GetSourcedAssetsAsync(companyId, FixedAssetBehaviors.GoodsReceipt, line.ReceiptLineId, ct).ConfigureAwait(false);
            var shares = PriceAdjustments.Shares(line.DifferenceRon, receiptLine.QtyBase, assets.Count, Round);
            for (var i = 0; i < assets.Count; i++)
            {
                if (shares[i] == 0m)
                {
                    continue;
                }

                if (assets[i].IntakeStatus == 1)
                {
                    drafts.Add((assets[i].IntakeLineId, shares[i]));
                }
                else
                {
                    validated.Add(new PriceAdjustmentLine(assets[i].AssetId, shares[i], FixedAssetBehaviors.SupplierInvoice, evt.InvoiceId, line.InvoiceLineId));
                }
            }
        }

        if (drafts.Count > 0)
        {
            await store.AdjustDraftLinesAsync(companyId, context.UserId, drafts, ct).ConfigureAwait(false);
        }

        if (validated.Count == 0)
        {
            return;
        }

        var tx = (await transactions.ListForUserAsync(companyId, FixedAssetDocumentTypes.AssetIntake, ct).ConfigureAwait(false))
            .FirstOrDefault(t => t.Behavior == IntakeOperations.PriceAdjustmentBehavior)
            ?? throw ErpException.Conflict("FA_TRANSACTION_REQUIRED", "Tranzacția de sistem MFI-ADJ lipsește sau e inactivă.");
        var number = (await numbers.NextAsync(companyId, FixedAssetDocumentTypes.AssetIntake, evt.AccountingDate, ct).ConfigureAwait(false)).Formatted;
        var posted = await store.SaveAsync(new PriceAdjustmentRecord(companyId, tx.Id, number, evt.AccountingDate, evt.PartnerId, evt.Number, validated), context.UserId, ct)
            .ConfigureAwait(false);
        await outbox.EnqueueAsync(new MijlocFixIntrat(posted.Id, number, evt.AccountingDate, evt.AccountingDate, tx.Code, posted.AcquisitionModeCode, evt.PartnerId,
            evt.Number, false, [.. posted.Assets.Select(a => new AssetIntakeEventLine(a.AssetId, a.InventoryNumber, a.AssetGroupId, a.ClassificationId, a.ParentAssetId,
                a.CostCenterId, a.Books))])
        {
            CompanyId = companyId, CorrelationId = evt.CorrelationId,
            Accounting = PriceAdjustments.Accounting(posted.Id, number, evt.AccountingDate, evt.PartnerId, posted.Assets),
        }, ct).ConfigureAwait(false);
    }
}

/// <summary>
/// Generarea automata a intrarilor la validarea facturii sau a NIR-ului (M1 3.11, IntakeFromInvoiceMode): 2 = ciorne MFI-FF / MFI-NIR, 3 = ciorne validate pe loc.
/// Se iau doar liniile de mijloc fix ale documentului cu profil de imobilizare pe articol (grupa, clasa) si cu bucati intregi ramase; celelalte raman in coada.
/// La modul 3, o ciorna care nu trece regulile validarii (clasa lipsa, locul cerut de grupa, pragul) ramane ciorna, cu avertisment in jurnal; regulile se verifica
/// inainte de orice scriere a validarii.
/// </summary>
public sealed class AutoIntakeGeneration(IFixedAssetConfigurationStore config, IAssetPurchaseLineReader purchases, IDocumentLinkService links,
    IItemAssetProfileStore profiles, ITransactionTypeService transactions, IRequestHandler<GenerateAssetIntakesFromInvoices, GeneratedIntakes> generate,
    IRequestHandler<ValidateAssetIntake, SavedIntake> validate, ICurrentContext context, ILogger<AutoIntakeGeneration> log)
{
    public async Task RunAsync(string sourceDocumentType, long documentId, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var settings = await config.GetSettingsAsync(companyId, ct).ConfigureAwait(false);
        if (settings is null || settings.IntakeFromInvoiceMode < 2)
        {
            return;
        }

        var fromReceipt = sourceDocumentType == FixedAssetBehaviors.GoodsReceipt;
        var lines = (fromReceipt
                ? await purchases.ListReceiptLinesAsync(companyId, null, ct).ConfigureAwait(false)
                : await purchases.ListAsync(companyId, null, ct).ConfigureAwait(false))
            .Where(l => l.InvoiceId == documentId && l.NonStockAssetKind == 1).ToList();
        if (lines.Count == 0)
        {
            return;
        }

        var remaining = await PendingLines.RemainingAsync(links, lines, ct).ConfigureAwait(false);
        var byItem = (await profiles.ListAsync(companyId, [.. lines.Select(l => l.ItemId).Distinct()], ct).ConfigureAwait(false)).ToDictionary(p => p.ItemId);
        var picks = lines
            .Where(l => byItem.ContainsKey(l.ItemId) && remaining[PendingLines.Id(l)] is var left && left > 0m && left == decimal.Truncate(left))
            .Select(l => new PendingAssetLineInput(l.InvoiceId, l.LineId, (int)remaining[PendingLines.Id(l)], byItem[l.ItemId].AssetGroupId, byItem[l.ItemId].ClassificationId))
            .ToList();
        if (picks.Count == 0)
        {
            return;
        }

        var behavior = fromReceipt ? IntakeOperations.FromReceiptBehavior : IntakeOperations.FromSupplierInvoiceBehavior;
        var tx = (await transactions.ListForUserAsync(companyId, FixedAssetDocumentTypes.AssetIntake, ct).ConfigureAwait(false))
            .FirstOrDefault(t => t.Behavior == behavior && t.IsActive);
        if (tx is null)
        {
            log.LogWarning("Generarea automată a fișelor: tranzacția {Behavior} lipsește sau e inactivă în firma {CompanyId}.", behavior, companyId);
            return;
        }

        var generated = await generate.Handle(new GenerateAssetIntakesFromInvoices(tx.Id, picks, null, false, sourceDocumentType), ct).ConfigureAwait(false);
        if (settings.IntakeFromInvoiceMode < 3)
        {
            return;
        }

        foreach (var intake in generated.Intakes)
        {
            try
            {
                await validate.Handle(new ValidateAssetIntake(intake.Id, intake.RowVersion), ct).ConfigureAwait(false);
            }
            catch (ErpException ex) when (ex.Kind == ErpErrorKind.Validation)
            {
                // Regulile liniilor (clasa, locul, seria, pragul, durata) se verifica inainte de orice scriere: ciorna ramane de completat in registru.
                log.LogWarning("Intrarea generată automat {IntakeId} rămâne ciornă: {Code} {Message}", intake.Id, ex.Code, ex.Message);
            }
        }
    }
}
