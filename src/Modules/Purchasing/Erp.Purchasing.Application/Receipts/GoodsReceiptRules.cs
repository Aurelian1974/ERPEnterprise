using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Receipts;

/// <summary>Reguli pure ale recepției (02.04, A4), fără acces la date (testate separat).</summary>
public static class GoodsReceiptRules
{
    /// <summary>
    /// Cât se poate prelua dintr-o linie sursă în NIR: disponibilul (care cuprinde deja ciorna proprie a NIR-ului, <paramref name="ownDraft"/>) plus toleranța tranzacției
    /// pe cantitatea liniei (A4 4.5, pasul 2; Nucleu 3.6.2). Cu <paramref name="limitsConsumption"/> false grupul e informativ și nu limitează.
    /// </summary>
    public static decimal? Ceiling(bool limitsConsumption, decimal total, decimal available, decimal ownDraft, decimal tolerancePct) =>
        limitsConsumption ? available + ownDraft + (total * tolerancePct / 100m) : null;

    /// <summary>Restul unei linii sursă se închide automat sub pragul UnderDeliveryAutoClosePct din cantitatea ei (A4 2, regula 5; A3 4.7).</summary>
    public static bool ShouldAutoClose(decimal rest, decimal total, decimal autoClosePct) => rest > 0m && autoClosePct > 0m && rest <= total * autoClosePct / 100m;

    // ---------- Diferențe, comisie, urmărire (A4.2) ----------

    /// <summary>Decizia implicită a unui tip de diferență (A4 3.4): lipsa se reclamă, plusul se acceptă (în toleranță), restul se refuză.</summary>
    public static DiscrepancyDecision DefaultDecision(DiscrepancyKind kind) => kind switch
    {
        DiscrepancyKind.Shortage => DiscrepancyDecision.Claimed,
        DiscrepancyKind.Surplus => DiscrepancyDecision.Accepted,
        _ => DiscrepancyDecision.Refused,
    };

    /// <summary>Deciziile permise pe fiecare tip (A4 3.4): „reclamat” doar la lipsă; articolul greșit doar se refuză (acceptarea ca linie nouă vine cu NIR-ul manual).</summary>
    public static bool DecisionAllowed(DiscrepancyKind kind, DiscrepancyDecision decision) => kind switch
    {
        DiscrepancyKind.Shortage => decision is DiscrepancyDecision.Accepted or DiscrepancyDecision.Claimed,
        DiscrepancyKind.WrongItem => decision == DiscrepancyDecision.Refused,
        _ => decision is DiscrepancyDecision.Accepted or DiscrepancyDecision.Refused,
    };

    /// <summary>Diferența cere motiv (53306) când e introdusă de gestionar (deteriorat, articol greșit) sau când decizia se abate de la cea implicită.</summary>
    public static bool NeedsReason(DiscrepancyKind kind, DiscrepancyDecision decision, bool isAuto) =>
        (!isAuto && kind is DiscrepancyKind.Damaged or DiscrepancyKind.WrongItem) || decision != DefaultDecision(kind);

    /// <summary>Cât din durata totală a lotului mai rămâne la recepție, în procente (A4 4.4); fără ambele date sau cu durată nulă nu se poate calcula.</summary>
    public static decimal? RemainingShelfLifePct(DateOnly receiptDate, DateOnly? production, DateOnly? expiry)
    {
        if (production is not { } p || expiry is not { } e || e <= p)
        {
            return null;
        }

        return Indicator.Round((decimal)(e.DayNumber - receiptDate.DayNumber) / (e.DayNumber - p.DayNumber) * 100m, 4);
    }

    /// <summary>
    /// Diferențele calculate ale unei linii (A4 4.5 pasul 1): lipsa și plusul față de documentul furnizorului, termenul prea scurt pe rândurile de urmărire sub procentul
    /// minim (cantitatea lor), fiecare cu decizia anterioară dacă există. Deteriorat și articol greșit nu se calculează: le introduce gestionarul.
    /// </summary>
    public static IReadOnlyList<ReceiptDiscrepancyDto> Compute(GoodsReceiptLineDto line, IReadOnlyList<ReceiptTrackingDto> tracking, DateOnly receiptDate, decimal minShelfLifePct,
        IReadOnlyList<ReceiptDiscrepancyDto> previous)
    {
        var rows = new List<ReceiptDiscrepancyDto>();
        ReceiptDiscrepancyDto Row(DiscrepancyKind kind, decimal qty)
        {
            var old = previous.FirstOrDefault(p => p.Kind == kind && p.IsAuto);
            var decision = old is not null && DecisionAllowed(kind, old.Decision) ? old.Decision : DefaultDecision(kind);
            return new ReceiptDiscrepancyDto(old?.Id ?? 0, line.Id, kind, qty, decision, old?.ReasonId, old?.Notes, true);
        }

        if (line.DocQty is { } doc)
        {
            if (line.CountedQty < doc)
            {
                rows.Add(Row(DiscrepancyKind.Shortage, doc - line.CountedQty));
            }
            else if (line.CountedQty > doc)
            {
                rows.Add(Row(DiscrepancyKind.Surplus, line.CountedQty - doc));
            }
        }

        if (minShelfLifePct > 0m)
        {
            var shortQty = tracking.Where(t => RemainingShelfLifePct(receiptDate, t.ProductionDate, t.ExpiryDate) is { } pct && pct < minShelfLifePct).Sum(t => t.Qty);

            // Refuzul unui lot cu termen scurt îi scoate rândul din urmărire, iar acceptarea ulterioară nu îl readuce: diferența și decizia rămân cât timp refuzul e aplicat
            // pe linie sau decizia e „acceptat” (care cere dreptul AcceptShortShelfLife la validare).
            var earlier = previous.FirstOrDefault(p => p.Kind == DiscrepancyKind.ShortShelfLife && p.IsAuto);
            if (shortQty == 0m && earlier is not null && (earlier.Decision == DiscrepancyDecision.Accepted || line.RefusedQty >= earlier.Qty))
            {
                shortQty = earlier.Qty;
            }

            if (shortQty > 0m)
            {
                rows.Add(Row(DiscrepancyKind.ShortShelfLife, shortQty));
            }
        }

        // Cantitatea refuzată pe care nicio altă diferență nu o explică e „deteriorat” (A4 3.4); păstrează motivul scris de gestionar.
        var explained = rows.Where(r => r.Decision == DiscrepancyDecision.Refused && r.Kind != DiscrepancyKind.Shortage).Sum(r => r.Qty)
            + previous.Where(p => !p.IsAuto && p.Decision == DiscrepancyDecision.Refused && p.Kind is DiscrepancyKind.Damaged or DiscrepancyKind.WrongItem).Sum(p => p.Qty);
        var remainder = line.RefusedQty - explained;
        if (remainder > 0m)
        {
            var old = previous.FirstOrDefault(p => p.Kind == DiscrepancyKind.Damaged && p.IsAuto);
            rows.Add(new ReceiptDiscrepancyDto(old?.Id ?? 0, line.Id, DiscrepancyKind.Damaged, remainder, DiscrepancyDecision.Refused, old?.ReasonId, old?.Notes, true));
        }

        rows.AddRange(previous.Where(p => !p.IsAuto));
        return rows;
    }

    /// <summary>Cantitatea refuzată a liniei = suma diferențelor refuzate, fără lipsă (A4 3.4); nu depășește cantitatea numărată.</summary>
    public static decimal RefusedFrom(IEnumerable<ReceiptDiscrepancyDto> rows, decimal counted) =>
        Math.Min(counted, rows.Where(r => r.Kind != DiscrepancyKind.Shortage && r.Decision == DiscrepancyDecision.Refused).Sum(r => r.Qty));

    /// <summary>Comisia se cere (A4 3.6): mod 1 la diferențe refuzate sau reclamate, mod 2 și peste pragul valoric (valoare fără TVA în lei).</summary>
    public static bool CommitteeRequired(byte mode, decimal? aboveRon, decimal netAmountRon, IEnumerable<ReceiptDiscrepancyDto> rows) =>
        mode switch
        {
            0 => false,
            _ => rows.Any(r => r.Decision is DiscrepancyDecision.Refused or DiscrepancyDecision.Claimed)
                || (mode == 2 && aboveRon is { } limit && netAmountRon > limit),
        };

    /// <summary>
    /// PV-ul îndeplinește cerința comisiei (A4 4.5 pasul 3): cel puțin doi membri ai comisiei gestiunii, dintre care președintele ei. Delegații externi nu se numără.
    /// </summary>
    public static bool CommitteeQuorum(IEnumerable<ReceiptReportMemberDto> reportMembers, IReadOnlyList<ReceiptCommitteeMemberDto> committee)
    {
        var present = reportMembers.Where(m => m.UserId is not null).Select(m => m.UserId!.Value).Distinct().ToHashSet();
        var counted = committee.Where(c => present.Contains(c.UserId)).ToList();
        return counted.Count >= 2 && counted.Any(c => c.Role == CommitteeRole.Chairperson);
    }

    /// <summary>
    /// Ce lipsește din urmărirea unui rând, după modul articolului (A4 4.4, 53304): termen la lot cu termen, serie unică pe rând de cantitate 1 la articole cu serie.
    /// Lotul lipsă îl refuză Stocurile (numerotare automată), deci aici nu se verifică; lotul sau seria la un articol care nu le urmărește se refuză, ca să nu se piardă.
    /// </summary>
    public static string? TrackingProblem(TrackingMode mode, string variantCode, IReadOnlyList<ReceiptTrackingDto> rows)
    {
        // Stocurile iau lotul doar la modurile cu lot (1, 2, 4) si seria doar la cele cu serie (3, 4); altfel il ignora fara avertizare, deci NIR-ul il refuza explicit.
        var lotAllowed = mode is TrackingMode.Lot or TrackingMode.LotAndExpiry or TrackingMode.SerialAndLot;
        var serialAllowed = mode is TrackingMode.Serial or TrackingMode.SerialAndLot;
        if (!lotAllowed && rows.Any(r => !string.IsNullOrWhiteSpace(r.LotCode)))
        {
            return $"Articolul {variantCode} nu se urmărește pe lot în Stocuri, deci lotul introdus nu s-ar păstra: setați urmărirea articolului în Stocuri sau ștergeți lotul.";
        }

        if (!serialAllowed && rows.Any(r => !string.IsNullOrWhiteSpace(r.SerialNo)))
        {
            return $"Articolul {variantCode} nu se urmărește pe serie în Stocuri, deci seria introdusă nu s-ar păstra: setați urmărirea articolului în Stocuri sau ștergeți seria.";
        }

        if (mode == TrackingMode.LotAndExpiry && rows.Any(r => !string.IsNullOrEmpty(r.LotCode) && r.ExpiryDate is null))
        {
            return $"Articolul {variantCode} se urmărește pe lot cu termen de valabilitate: completați termenul fiecărui lot.";
        }

        if (mode is TrackingMode.Serial or TrackingMode.SerialAndLot)
        {
            if (rows.Any(r => r.Qty != 1m || string.IsNullOrWhiteSpace(r.SerialNo)))
            {
                return $"Articolul {variantCode} se urmărește pe serie: un rând cu seria și cantitatea 1 pentru fiecare bucată.";
            }

            if (rows.Select(r => r.SerialNo!.Trim().ToUpperInvariant()).Distinct().Count() != rows.Count)
            {
                return $"Articolul {variantCode} are serii repetate pe NIR.";
            }
        }

        return null;
    }

    /// <summary>
    /// Potrivește rândurile de urmărire la o cantitate acceptată nouă (după decizii): rândurile de la coadă se reduc sau se scot, iar o cantitate mai mare se adaugă ultimului
    /// rând (A4 3.4). Rândurile cu serie (cantitate 1) nu cresc: lipsa lor o prinde validarea (53304).
    /// </summary>
    public static IReadOnlyList<ReceiptTrackingInput> TrimTracking(IReadOnlyList<ReceiptTrackingDto> rows, decimal accepted, Func<ReceiptTrackingDto, bool>? removeFirst = null)
    {
        var keep = rows.ToDictionary(r => r.Seq, r => r.Qty);
        var excess = keep.Values.Sum() - accepted;
        if (excess > 0m)
        {
            // Cantitatea în plus se scoate întâi din rândurile marcate (lotul cu termen prea scurt), apoi din coadă.
            foreach (var r in rows.OrderBy(r => removeFirst?.Invoke(r) == true ? 0 : 1).ThenByDescending(r => r.Seq))
            {
                var take = Math.Min(keep[r.Seq], excess);
                keep[r.Seq] -= take;
                excess -= take;
                if (excess <= 0m)
                {
                    break;
                }
            }
        }

        var result = rows.OrderBy(r => r.Seq).Where(r => keep[r.Seq] > 0m)
            .Select(r => new ReceiptTrackingInput(r.Seq, keep[r.Seq], r.LotCode, r.ProductionDate, r.ExpiryDate, r.SerialNo, r.Gs1Raw)).ToList();
        if (excess < 0m && result.Count > 0 && string.IsNullOrEmpty(result[^1].SerialNo))
        {
            result[^1] = result[^1] with { Qty = result[^1].Qty - excess };
        }

        return result;
    }

    /// <summary>
    /// Ascunde gestionarului ce nu trebuie să vadă cât numără (A4 4.3 pasul 1): cantitatea de pe document și cea așteptată, iar fără dreptul de prețuri și valorile; diferențele
    /// nu există încă. Un NIR care nu e „În numărare” se întoarce neschimbat.
    /// </summary>
    public static GoodsReceiptDetail MaskForCounting(GoodsReceiptDetail detail, bool canViewPrices)
    {
        if (detail.Header.Status != GoodsReceiptStatus.Counting)
        {
            return detail;
        }

        var header = canViewPrices ? detail.Header : detail.Header with { NetAmount = 0m, NetAmountRon = 0m, VatAmountRon = 0m };
        var lines = detail.Lines.Select(l =>
        {
            var hidden = l with { DocQty = null, ExpectedQty = null, PreviousCountedQty = null };
            return canViewPrices ? hidden : hidden with { UnitPrice = 0m, DiscountPct = 0m, NetAmount = 0m, NetAmountRon = 0m, VatAmountRon = 0m, UnitCostRon = 0m };
        }).ToList();
        return detail with { Header = header, Lines = lines, Discrepancies = [] };
    }

    /// <summary>Recepția oarbă a NIR-ului (A4 3.6): setarea explicită a tranzacției (DefaultsJson, „blindReceipt”) are întâietate, apoi cea a firmei.</summary>
    public static bool IsBlind(string? transactionDefaultsJson, bool companyBlind)
    {
        if (!string.IsNullOrWhiteSpace(transactionDefaultsJson))
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(transactionDefaultsJson);
                if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("blindReceipt", out var value) && value.ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False)
                {
                    return value.GetBoolean();
                }
            }
            catch (System.Text.Json.JsonException)
            {
                // Un JSON nevalid nu schimbă regula: rămâne setarea firmei.
            }
        }

        return companyBlind;
    }

    /// <summary>Textul emailului către furnizor cu procesul-verbal (A4 4.5 pasul 4): lipsurile reclamate și refuzurile, pe linii.</summary>
    public static string ReportBody(GoodsReceiptDetail receipt, ReceiptReportDto report)
    {
        var inv = CultureInfo.InvariantCulture;
        var lines = receipt.Lines.ToDictionary(l => l.Id);
        var sb = new System.Text.StringBuilder();
        sb.Append(inv, $"Stimați parteneri,\n\nVă transmitem procesul-verbal de constatare {report.Number} din {report.ReportDate:dd.MM.yyyy}, întocmit la recepția NIR {receipt.Header.Number}.\n\n");
        foreach (var d in (receipt.Discrepancies ?? []).Where(d => d.Decision is DiscrepancyDecision.Refused or DiscrepancyDecision.Claimed).OrderBy(d => lines[d.LineId].LineNumber))
        {
            var line = lines[d.LineId];
            var what = d.Kind switch
            {
                DiscrepancyKind.Shortage => "lipsă (reclamată)",
                DiscrepancyKind.Surplus => "plus refuzat",
                DiscrepancyKind.Damaged => "deteriorat, refuzat",
                DiscrepancyKind.WrongItem => "articol greșit, refuzat",
                _ => "termen de valabilitate prea scurt, refuzat",
            };
            sb.Append(inv, $"- {line.VariantCode} {line.VariantName}: {d.Qty:0.######} {line.UomCode}, {what}{(string.IsNullOrWhiteSpace(d.Notes) ? string.Empty : " (" + d.Notes + ")")}\n");
        }

        if (!string.IsNullOrWhiteSpace(report.Conclusion))
        {
            sb.Append(inv, $"\nConcluzie: {report.Conclusion}\n");
        }

        sb.Append("\nVă rugăm să completați livrarea sau să emiteți nota de credit pentru cantitățile de mai sus.\n");
        return sb.ToString();
    }

    /// <summary>Numărul de aviz comparat după cheia din SQL (fără spații, majuscule), pentru mesaje și teste ale dublurilor (A4 7, 53316).</summary>
    public static string SupplierDocKey(string number) => number.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();

    /// <summary>
    /// Blocul de contare al NIR-ului validat (A4 4.7; contractul C2 3.1). Mișcarea de stoc își trimite singură „371 = 408” (MiscareStocValidata); NIR-ul trimite doar
    /// TVA-ul de cumpărare al cantității nefacturate („4428 = 408”) și, fără Stocuri licențiat, valoarea mărfii („371 = 408”, componenta StockDirect). Sumele sunt în lei.
    /// NIR-ul de stornare (A4 4.10) trimite aceleași componente cu semn opus (<paramref name="sign"/> = −1) și originalul în ReversedDocumentId; el nu are surse, deci
    /// liniile lui a căror marfă a fost recepționată dintr-o factură vin în <paramref name="invoicedLines"/> (R218).
    /// </summary>
    public static AccountingPayload? Accounting(GoodsReceiptDetail receipt, string number, bool stockEnabled, decimal sign = 1m, long? reversedDocumentId = null,
        IReadOnlySet<long>? invoicedLines = null)
    {
        var h = receipt.Header;
        var components = new List<AccountingComponent>();
        foreach (var line in receipt.Lines.Where(l => l.AcceptedQty > 0m))
        {
            AccountingComponent Component(string name, decimal amountRon) => new(name, amountRon * sign, amountRon * sign)
            {
                PartnerId = h.PartnerId, WarehouseId = h.WarehouseId, CostCenterId = line.CostCenterId, ProjectId = line.ProjectId,
                SourceLineRef = line.Id.ToString(CultureInfo.InvariantCulture),
            };

            // TVA-ul de cumpărare stă pe 4428 doar pentru cantitatea încă nefacturată: linia luată dintr-o factură (NIR-FF, FF-REC) e deja facturată (A4 4.7).
            var invoiced = invoicedLines?.Contains(line.Id)
                ?? receipt.Sources.Any(s => s.LineId == line.Id && s.SourceDocumentType == PurchaseDocumentTypes.SupplierInvoice);
            if (line.VatAmountRon != 0m && !invoiced)
            {
                components.Add(Component("Vat", line.VatAmountRon));
            }

            if (!line.IsStockable && line.NetAmountRon != 0m)
            {
                // Confirmarea prestării (A4 4.9): cheltuiala serviciului pe 408, în luna prestării, pe centrul de cost al liniei. Mijlocul fix recepționat înaintea facturii
                // (02.15 M2.4b, NonStockAssetKind = 1) merge pe 231.PRL („AssetPending”, „231.PRL = 408”), de preluat în registru (MFI-NIR).
                components.Add(Component(line.NonStockAssetKind == 1 ? "AssetPending" : "Expense", line.NetAmountRon));
            }
            else if (!stockEnabled && line.NetAmountRon != 0m)
            {
                components.Add(Component("StockDirect", line.NetAmountRon));
            }
        }

        return components.Count == 0
            ? null
            : new AccountingPayload("Purchasing.GoodsReceipt", number, h.ReceiptDate, h.AccountingDate, "RON", 1m, [], components)
            {
                SourceModule = "Purchasing", DocumentId = h.Id, PartnerId = h.PartnerId, IsReversal = sign < 0m, ReversedDocumentId = reversedDocumentId,
            };
    }

    /// <summary>
    /// Evenimentul TvaReceptieNefacturata (A4 5.1; R218): TVA-ul liniilor unui NIR făcut din factură, când marfa redevine nefacturată (plus) sau când NIR-ul eliberat se
    /// stornează (minus). Null dacă liniile nu au TVA.
    /// </summary>
    public static TvaReceptieNefacturata? UninvoicedVat(long receiptId, string number, int partnerId, DateOnly date, IEnumerable<(long LineId, decimal VatAmountRon)> lines,
        int companyId, Guid correlationId)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var components = lines.Where(l => l.VatAmountRon != 0m).Select(l => new AccountingComponent("Vat", l.VatAmountRon, l.VatAmountRon)
        {
            PartnerId = partnerId, SourceLineRef = l.LineId.ToString(CultureInfo.InvariantCulture),
        }).ToList();
        return components.Count == 0
            ? null
            : new TvaReceptieNefacturata(receiptId, number, partnerId, date)
            {
                Accounting = new AccountingPayload(TvaReceptieNefacturata.DocumentType, number, date, date, "RON", 1m, [], components)
                {
                    SourceModule = "Purchasing", DocumentId = receiptId, PartnerId = partnerId,
                },
                CompanyId = companyId, CorrelationId = correlationId,
            };
    }

    /// <summary>Evenimentul ReceptieNIRStornata din NIR-ul de stornare (A4 5.1, 4.10): liniile stornate cu valori pozitive, blocul contabil cu semn opus.</summary>
    public static ReceptieNIRStornata ToReversalEvent(GoodsReceiptDetail reversal, bool fullyReversed, AccountingPayload? accounting, int companyId, Guid correlationId)
    {
        var h = reversal.Header;
        var tracking = reversal.Tracking.ToLookup(t => t.LineId);
        var lines = reversal.Lines.Select(l => new ReceiptEventLine(l.ItemVariantId, l.AcceptedQtyBase, 0m, l.UnitPrice, l.UnitCostRon, l.NetAmountRon, l.VatAmountRon,
            [.. tracking[l.Id].Where(t => !string.IsNullOrEmpty(t.LotCode)).Select(t => t.LotCode!).Distinct(StringComparer.Ordinal)])).ToList();
        return new ReceptieNIRStornata(h.ReversalOfId ?? 0, h.Id, h.Number ?? string.Empty, h.PartnerId, h.WarehouseId, h.ReceiptDate, fullyReversed, lines)
        {
            Accounting = accounting, CompanyId = companyId, CorrelationId = correlationId,
        };
    }

    /// <summary>Evenimentul ReceptieNIRValidata din NIR-ul validat (A4 5.1).</summary>
    public static ReceptieNIRValidata ToEvent(GoodsReceiptDetail receipt, string number, AccountingPayload? accounting, int companyId, Guid correlationId)
    {
        var h = receipt.Header;
        var tracking = receipt.Tracking.ToLookup(t => t.LineId);
        var lines = receipt.Lines.Select(l => new ReceiptEventLine(l.ItemVariantId, l.AcceptedQtyBase, l.RefusedQty * l.UomFactor, l.UnitPrice, l.UnitCostRon, l.NetAmountRon,
            l.VatAmountRon, [.. tracking[l.Id].Where(t => !string.IsNullOrEmpty(t.LotCode)).Select(t => t.LotCode!).Distinct(StringComparer.Ordinal)])).ToList();
        var sources = receipt.Sources.Select(s => new ReceiptEventSource(s.SourceDocumentType, s.SourceDocumentId)).Distinct().ToList();
        return new ReceptieNIRValidata(h.Id, number, h.PartnerId, h.WarehouseId, h.ReceiptDate, h.CurrencyCode, h.ExchangeRate, lines, sources)
        {
            Accounting = accounting, CompanyId = companyId, CorrelationId = correlationId,
        };
    }
}
