using Erp.Core.Contracts;

namespace Erp.Inventory.Domain.Costing;

/// <summary>Metoda de evaluare a cheii (S1 3.4): identificarea directa se comporta ca FIFO, pentru ca lotul face parte din cheie.</summary>
public enum CostMethod : byte
{
    Fifo = 1,
    Average = 2,
    Lifo = 3,
    SpecificIdentification = 4,
}

/// <summary>
/// Un strat de cost (S3 2, inv.CostLayer): existent (Id) sau creat in calculul curent (Ref). Stratul negativ (S3 3.4) are cantitatea ramasa
/// negativa si tine miscarea de iesire care l-a creat, pentru regularizare.
/// </summary>
public sealed class CostLayerState
{
    public long? Id { get; init; }

    public int? Ref { get; init; }

    public DateOnly LayerDate { get; init; }

    public long Seq { get; init; }

    public decimal QtyIn { get; init; }

    public decimal QtyRemaining { get; set; }

    public decimal ValueRemaining { get; set; }

    public decimal UnitCost { get; init; }

    public bool IsNegative { get; init; }

    /// <summary>Miscarea care a creat stratul (intrarea sau, la stratul negativ, iesirea): Id-ul existent sau randul din calculul curent.</summary>
    public long? MovementId { get; init; }

    public int? MovementRow { get; init; }

    public long? OriginLayerId { get; init; }

    public bool Changed { get; set; }
}

/// <summary>Starea unei chei de cost (gestiune, depozit, varianta, lot): cantitatea, valoarea, straturile deschise si costurile de rezerva.</summary>
public sealed class CostKeyState
{
    public CostMethod Method { get; set; }

    public decimal Qty { get; set; }

    public decimal Value { get; set; }

    public decimal? LastUnitCost { get; set; }

    /// <summary>Costul de rezerva pentru iesirea pe minus fara cost cunoscut: media variantei in firma, apoi costul standard (S3 3.4).</summary>
    public decimal? FallbackUnitCost { get; init; }

    public List<CostLayerState> Layers { get; init; } = [];

    /// <summary>
    /// Iesirea care a lasat cheia pe minus: la CMP primeste regularizarea (S3 3.4 punctul 4). Cat cheia e pe minus, e ultima ei iesire, la orice metoda (cheia poate
    /// trece intre timp la CMP): miscarea existenta (citita odata cu starea) sau randul din calculul curent.
    /// </summary>
    public long? LastNegativeMovementId { get; set; }

    public int? LastNegativeRow { get; set; }

    /// <summary>Urmatorul numar de strat nou; apelantul da fiecarei chei a unui apel o plaja proprie, ca numerele sa fie unice in apel.</summary>
    public int NextRef { get; set; }
}

/// <summary>O parte consumata dintr-un strat (S3 3.2, inv.CostLayerConsumption).</summary>
public sealed record CostConsumption(CostLayerState Layer, decimal Qty, decimal Value);

/// <summary>
/// O ajustare de valoare, fara cantitate (S3 2, inv.CostAdjustment), atasata unei miscari existente sau unui rand din calculul curent. Kind: 1 recalculare
/// (diferenta costului impus al unei iesiri), 2 regularizarea iesirii pe minus.
/// </summary>
public sealed record CostAdjustmentResult(long? MovementId, int? MovementRow, decimal Amount, byte Kind = CostEngine.NegativeRegularizationKind);

/// <summary>Perechea de iesire a unei intrari dintr-un transfer: consumurile ei (straturile se muta cu data lor) sau, la CMP, valoarea ei.</summary>
public sealed record CostCounter(decimal Amount, IReadOnlyList<CostCounterPart> Parts);

/// <summary>O parte a iesirii pereche: cantitatea, valoarea si data originala a stratului consumat.</summary>
public sealed record CostCounterPart(decimal Qty, decimal Value, DateOnly LayerDate, long Seq, long? LayerId);

/// <summary>Stornarea unei miscari: valoarea originalului si fie consumurile iesirii stornate (se pun inapoi), fie stratul intrarii stornate (se scoate).</summary>
public sealed record CostReversal(decimal OriginalAmount, IReadOnlyList<(CostLayerState Layer, decimal Qty, decimal Value)> Consumptions,
    IReadOnlyList<CostLayerState> InboundLayers)
{
    public CostReversal(decimal originalAmount, IReadOnlyList<(CostLayerState Layer, decimal Qty, decimal Value)> consumptions, CostLayerState? inboundLayer)
        : this(originalAmount, consumptions, inboundLayer is null ? [] : [inboundLayer])
    {
    }

    /// <summary>Ajustarea din stoc a iesirii stornate (costul impus al returului, regularizarea negativului): se intoarce odata cu ea.</summary>
    public decimal OriginalAdjustment { get; init; }
}

/// <summary>
/// O miscare de costat: cantitatea cu semn, data, ordinea, costul intrarii din sursa si, dupa caz, perechea transferului sau stornarea.
/// InboundAmount fixeaza valoarea intrarii (la recalculare, valoarea scrisa, eventual cu costul adaugat al unui document CA, S3 3.3) sau a iesirii cu cost impus.
/// </summary>
public sealed record CostLine(int Row, decimal Qty, DateOnly Date, long Seq, decimal? InboundUnitCost, CostCounter? Counter = null, CostReversal? Reversal = null,
    decimal? InboundAmount = null);

/// <summary>Costul unei miscari si efectele lui: consumurile, stratul creat (sau straturile, la transfer) si regularizarile.</summary>
public sealed record CostLineResult(int Row, decimal UnitCost, decimal Amount, IReadOnlyList<CostConsumption> Consumptions, IReadOnlyList<CostLayerState> CreatedLayers,
    IReadOnlyList<CostAdjustmentResult> Adjustments, bool WentNegative);

/// <summary>Stornarea unei intrari al carei strat a fost consumat intre timp (S3 3.2; 54302).</summary>
public sealed class CostLayerConsumedException(string message) : Exception(message);

/// <summary>
/// Motorul de cost al Stocurilor (02.05, S3 3.1–3.4), pur si secvential pe o cheie: aceeasi functie costa miscarile la inregistrare si le reface
/// la recalculare (S3 3.5). Valorile se rotunjesc la 2 zecimale, costul unitar la 6; cand cheia se goleste, iesirea ia toata valoarea ramasa
/// (S3 regula 3). Valoarea cheii = suma valorilor miscarilor + regularizarile (S3 regula 2).
/// </summary>
public static class CostEngine
{
    public const byte RecalculationKind = 1;

    public const byte NegativeRegularizationKind = 2;

    public static CostLineResult Apply(CostKeyState key, CostLine line, PrecisionInfo amounts)
    {
        if (line.Qty > 0)
        {
            return In(key, line, amounts);
        }

        var result = Out(key, line, amounts);
        if (key.Qty < 0)
        {
            key.LastNegativeMovementId = null;
            key.LastNegativeRow = line.Row;
        }

        return result;
    }

    /// <summary>
    /// Schimbarea metodei de evaluare la o data (S1 4.5), fara schimbarea valorii cheii: spre CMP straturile deschise se inchid (valoarea ramane in
    /// medie); dinspre CMP stocul devine un singur strat (negativ, daca cheia e pe minus), la costul mediu, cu data schimbarii si legat de ultima
    /// miscare a cheii (lastRow); intre FIFO, LIFO si identificare directa straturile raman, se schimba doar ordinea de consum.
    /// </summary>
    public static IReadOnlyList<CostLayerState> ChangeMethod(CostKeyState key, CostMethod method, DateOnly date, long seq, int? lastRow)
    {
        ArgumentNullException.ThrowIfNull(key);
        var created = new List<CostLayerState>();
        if (key.Method == method)
        {
            return created;
        }

        if (method == CostMethod.Average)
        {
            foreach (var layer in key.Layers.Where(l => l.QtyRemaining != 0 || l.ValueRemaining != 0))
            {
                layer.QtyRemaining = 0;
                layer.ValueRemaining = 0;
                layer.Changed = true;
            }
        }
        else if (key.Method == CostMethod.Average && (key.Qty != 0 || key.Value != 0) && lastRow is not null)
        {
            var negative = key.Qty < 0;
            var layer = new CostLayerState
            {
                Ref = key.NextRef++, LayerDate = date, Seq = seq, QtyIn = negative ? 0 : key.Qty, QtyRemaining = key.Qty, ValueRemaining = key.Value,
                UnitCost = Unit(key.Value, key.Qty), IsNegative = negative, MovementRow = lastRow, Changed = true,
            };
            key.Layers.Add(layer);
            created.Add(layer);
        }

        key.Method = method;
        return created;
    }

    // Valoarea cantitate × cost unitar, cu precizia firmei (NET-14). Se rotunjeste marimea, iar semnul miscarii se pune dupa, ca intrarea si iesirea
    // aceleiasi cantitati sa dea aceeasi valoare si pe modurile cu directie (3, 4); procedurile Stocurilor fac la fel cu core.fn_RoundAmount (R112).
    private static decimal Money(decimal value, PrecisionInfo amounts) => PrecisionRounding.Amount(value, amounts);

    private static decimal Unit(decimal amount, decimal qty) => qty == 0 ? 0 : PrecisionRounding.Stored(Math.Abs(amount) / Math.Abs(qty));

    private static bool Layered(CostKeyState key) => key.Method != CostMethod.Average;

    private static decimal CurrentUnit(CostKeyState key) =>
        key.LastUnitCost ?? (key.Qty > 0 ? Unit(key.Value, key.Qty) : (decimal?)null) ?? key.FallbackUnitCost ?? 0;

    private static CostLineResult In(CostKeyState key, CostLine line, PrecisionInfo amounts)
    {
        var qty = line.Qty;
        if (line.Reversal is { } reversal)
        {
            // Stornarea unei iesiri: cantitatile se pun inapoi in straturile din care au iesit, la valoarea lor (S3 3.2).
            foreach (var (layer, q, v) in reversal.Consumptions)
            {
                layer.QtyRemaining += q;
                layer.ValueRemaining += v;
                layer.Changed = true;
                if (!key.Layers.Contains(layer))
                {
                    key.Layers.Add(layer);
                }
            }

            // Fara ajustarea originalului, cheia ar ramane cu diferenta dintre costul impus si valoarea pusa inapoi in straturi.
            var amount = -reversal.OriginalAmount;
            var adjustment = -reversal.OriginalAdjustment;
            key.Qty += qty;
            key.Value += amount + adjustment;
            return new CostLineResult(line.Row, Unit(amount, qty), amount, [], [],
                adjustment == 0 ? [] : [new CostAdjustmentResult(null, line.Row, adjustment, RecalculationKind)], false);
        }

        var parts = line.Counter is { } counter
            ? (Layered(key) && counter.Parts.Count > 0
                ? counter.Parts.Select(p => (p.Qty, p.Value, p.LayerDate, p.Seq, p.LayerId)).ToList()
                : [(qty, counter.Amount, line.Date, line.Seq, (long?)null)])
            : [(qty, line.InboundAmount ?? Money(qty * (line.InboundUnitCost ?? CurrentUnit(key)), amounts), line.Date, line.Seq, null)];
        var total = parts.Sum(p => p.Item2);
        var unit = line.Counter is null && line.InboundUnitCost is { } given ? given : Unit(total, qty);
        var adjustments = new List<CostAdjustmentResult>();
        var created = new List<CostLayerState>();

        if (!Layered(key))
        {
            if (key.Qty < 0)
            {
                // CMP pe minus: partea acoperita se regularizeaza la costul intrarii (S3 3.4 punctul 4).
                var covered = Math.Min(-key.Qty, qty);
                var provisional = covered == -key.Qty ? -key.Value : Money(covered * Unit(key.Value, key.Qty), amounts);
                var actual = covered == qty ? total : Money(covered * unit, amounts);
                if (provisional != actual)
                {
                    adjustments.Add(new CostAdjustmentResult(key.LastNegativeMovementId, key.LastNegativeRow, provisional - actual));
                }
            }

            key.Qty += qty;
            key.Value += total + adjustments.Sum(a => a.Amount);
            key.LastUnitCost = unit;
            return new CostLineResult(line.Row, unit, total, [], [], adjustments, false);
        }

        foreach (var (partQty, partValue, partDate, partSeq, partLayer) in parts)
        {
            var remainingQty = partQty;
            var remainingValue = partValue;
            // Intai straturile negative, cele mai vechi intai; diferenta fata de costul provizoriu e regularizarea iesirii pe minus (S3 3.4).
            foreach (var negative in key.Layers.Where(l => l.IsNegative && l.QtyRemaining < 0).OrderBy(l => l.LayerDate).ThenBy(l => l.Seq).ToList())
            {
                if (remainingQty == 0)
                {
                    break;
                }

                var covered = Math.Min(-negative.QtyRemaining, remainingQty);
                var provisional = covered == -negative.QtyRemaining ? -negative.ValueRemaining : Money(covered * negative.UnitCost, amounts);
                var actual = covered == remainingQty ? remainingValue : Money(covered * Unit(partValue, partQty), amounts);
                negative.QtyRemaining += covered;
                negative.ValueRemaining += provisional;
                negative.Changed = true;
                remainingQty -= covered;
                remainingValue -= actual;
                if (provisional != actual)
                {
                    adjustments.Add(new CostAdjustmentResult(negative.MovementId, negative.MovementRow, provisional - actual));
                }
            }

            if (remainingQty > 0)
            {
                var layer = new CostLayerState
                {
                    Ref = key.NextRef++, LayerDate = partDate, Seq = partSeq, QtyIn = remainingQty, QtyRemaining = remainingQty, ValueRemaining = remainingValue,
                    UnitCost = Unit(remainingValue, remainingQty), MovementRow = line.Row, OriginLayerId = partLayer, Changed = true,
                };
                key.Layers.Add(layer);
                created.Add(layer);
            }
        }

        key.Qty += qty;
        key.Value += total + adjustments.Sum(a => a.Amount);
        key.LastUnitCost = unit;
        return new CostLineResult(line.Row, unit, total, [], created, adjustments, false);
    }

    private static CostLineResult Out(CostKeyState key, CostLine line, PrecisionInfo amounts)
    {
        var qty = -line.Qty;
        if (line.Reversal is { InboundLayers.Count: > 0 } reversal)
        {
            // Stornarea unei intrari scoate straturile ei (unul, sau cate unul pe strat mutat la transfer), neatinse; consumate intre timp,
            // stornarea e refuzata (S3 3.2; 54302).
            if (reversal.InboundLayers.Any(l => l.QtyRemaining != l.QtyIn) || reversal.InboundLayers.Sum(l => l.QtyIn) != qty)
            {
                throw new CostLayerConsumedException("Stratul intrării stornate a fost consumat între timp; stornarea nu se poate face.");
            }

            var left = reversal.OriginalAmount;
            for (var i = 0; i < reversal.InboundLayers.Count; i++)
            {
                var layer = reversal.InboundLayers[i];
                var value = i == reversal.InboundLayers.Count - 1 ? left : layer.ValueRemaining;
                left -= value;
                layer.QtyRemaining = 0;
                layer.ValueRemaining -= value;
                layer.Changed = true;
            }

            var reversed = -reversal.OriginalAmount;
            key.Qty -= qty;
            key.Value += reversed;
            return new CostLineResult(line.Row, Unit(reversed, qty), reversed, [], [], [], false);
        }

        if (line.Reversal is { } plain)
        {
            var reversed = -plain.OriginalAmount;
            key.Qty -= qty;
            key.Value += reversed;
            return new CostLineResult(line.Row, Unit(reversed, qty), reversed, [], [], [], key.Qty < 0);
        }

        if (line.InboundUnitCost is { } imposed && line.Counter is null)
        {
            return ImposedOut(key, line, qty, imposed, amounts);
        }

        if (!Layered(key))
        {
            decimal amount;
            var negative = false;
            if (key.Qty > 0 && key.Qty == qty)
            {
                amount = -key.Value;
            }
            else if (key.Qty > 0 && key.Qty > qty)
            {
                amount = -Money(qty * Unit(key.Value, key.Qty), amounts);
            }
            else
            {
                // Pe minus: stocul ramas la medie, restul la ultimul cost cunoscut (S3 3.4).
                var covered = Math.Max(key.Qty, 0);
                var coveredValue = covered > 0 ? key.Value : 0;
                amount = -(coveredValue + Money((qty - covered) * (key.LastUnitCost ?? (covered > 0 ? Unit(key.Value, key.Qty) : key.FallbackUnitCost ?? 0)), amounts));
                negative = true;
            }

            key.Qty -= qty;
            key.Value += amount;
            if (key.Qty == 0 && key.Value != 0)
            {
                amount -= key.Value;
                key.Value = 0;
            }

            return new CostLineResult(line.Row, Unit(amount, qty), amount, [], [], [], negative);
        }

        var consumptions = new List<CostConsumption>();
        var created = new List<CostLayerState>();
        var remaining = qty;
        var open = key.Layers.Where(l => !l.IsNegative && l.QtyRemaining > 0).ToList();
        // Straturile existente la data iesirii, apoi (la iesirile cu data in trecut) restul; FIFO cel mai vechi, LIFO cel mai nou (S3 3.2).
        var ordered = key.Method == CostMethod.Lifo
            ? open.OrderBy(l => l.LayerDate > line.Date).ThenByDescending(l => l.LayerDate).ThenByDescending(l => l.Seq)
            : open.OrderBy(l => l.LayerDate > line.Date).ThenBy(l => l.LayerDate).ThenBy(l => l.Seq);
        foreach (var layer in ordered.ToList())
        {
            if (remaining == 0)
            {
                break;
            }

            var take = Math.Min(remaining, layer.QtyRemaining);
            var value = take == layer.QtyRemaining ? layer.ValueRemaining : Money(take * layer.UnitCost, amounts);
            layer.QtyRemaining -= take;
            layer.ValueRemaining -= value;
            layer.Changed = true;
            consumptions.Add(new CostConsumption(layer, take, value));
            remaining -= take;
        }

        var went = false;
        if (remaining > 0)
        {
            // Stratul negativ, la ultimul cost cunoscut (S3 3.4 punctele 1–2).
            var unit = key.LastUnitCost ?? key.FallbackUnitCost ?? 0;
            var layer = new CostLayerState
            {
                Ref = key.NextRef++, LayerDate = line.Date, Seq = line.Seq, QtyIn = 0, QtyRemaining = -remaining, ValueRemaining = -Money(remaining * unit, amounts),
                UnitCost = unit, IsNegative = true, MovementRow = line.Row, Changed = true,
            };
            key.Layers.Add(layer);
            created.Add(layer);
            went = true;
        }

        var total = -(consumptions.Sum(c => c.Value) - created.Sum(c => c.ValueRemaining));
        key.Qty -= qty;
        key.Value += total;
        if (key.Qty == 0 && key.Value != 0 && consumptions.Count > 0)
        {
            // Restul de rotunjire merge pe iesirea care goleste cheia (S3 regula 3), pe ultimul consum.
            var last = consumptions[^1];
            var fixedValue = last.Value + key.Value;
            last.Layer.ValueRemaining -= key.Value;
            consumptions[^1] = last with { Value = fixedValue };
            total -= key.Value;
            key.Value = 0;
        }

        return new CostLineResult(line.Row, Unit(total, qty), total, consumptions, created, [], went);
    }

    /// <summary>
    /// Iesirea cu cost impus (S3 3.2, precizarea din Achizitii A4 4.11): returul la furnizor iese la costul liniei NIR-ului, ca valoarea scazuta din stoc sa fie
    /// egala cu ce se cere furnizorului. La CMP e o intrare negativa (media se recalculeaza); cand cheia se goleste, restul valorii ramane ajustare de
    /// recalculare pe iesire. La straturi se consuma straturile in ordinea metodei (lotul NIR-ului e in cheie), iar diferenta dintre costul impus si valoarea
    /// straturilor consumate e ajustare de recalculare; partea fara stoc devine strat negativ la costul impus.
    /// </summary>
    private static CostLineResult ImposedOut(CostKeyState key, CostLine line, decimal qty, decimal imposedUnit, PrecisionInfo amounts)
    {
        var amount = -(line.InboundAmount ?? Money(qty * imposedUnit, amounts));
        var adjustments = new List<CostAdjustmentResult>();
        if (!Layered(key))
        {
            var negative = key.Qty < qty;
            key.Qty -= qty;
            key.Value += amount;
            if (key.Qty == 0 && key.Value != 0)
            {
                // Valoarea ramasa fara cantitate nu poate sta in medie: devine ajustare pe iesire, iar iesirea pastreaza costul impus.
                adjustments.Add(new CostAdjustmentResult(null, line.Row, -key.Value, RecalculationKind));
                key.Value = 0;
            }

            return new CostLineResult(line.Row, imposedUnit, amount, [], [], adjustments, negative);
        }

        var consumptions = new List<CostConsumption>();
        var created = new List<CostLayerState>();
        var remaining = qty;
        var open = key.Layers.Where(l => !l.IsNegative && l.QtyRemaining > 0).ToList();
        var ordered = key.Method == CostMethod.Lifo
            ? open.OrderBy(l => l.LayerDate > line.Date).ThenByDescending(l => l.LayerDate).ThenByDescending(l => l.Seq)
            : open.OrderBy(l => l.LayerDate > line.Date).ThenBy(l => l.LayerDate).ThenBy(l => l.Seq);
        foreach (var layer in ordered.ToList())
        {
            if (remaining == 0)
            {
                break;
            }

            var take = Math.Min(remaining, layer.QtyRemaining);
            var value = take == layer.QtyRemaining ? layer.ValueRemaining : Money(take * layer.UnitCost, amounts);
            layer.QtyRemaining -= take;
            layer.ValueRemaining -= value;
            layer.Changed = true;
            consumptions.Add(new CostConsumption(layer, take, value));
            remaining -= take;
        }

        var went = false;
        decimal negativeValue = 0;
        if (remaining > 0)
        {
            negativeValue = remaining == qty ? amount : -Money(remaining * imposedUnit, amounts);
            var layer = new CostLayerState
            {
                Ref = key.NextRef++, LayerDate = line.Date, Seq = line.Seq, QtyIn = 0, QtyRemaining = -remaining, ValueRemaining = negativeValue,
                UnitCost = imposedUnit, IsNegative = true, MovementRow = line.Row, Changed = true,
            };
            key.Layers.Add(layer);
            created.Add(layer);
            went = true;
        }

        // Valoarea scoasa din straturi (cu partea pe minus); diferenta fata de costul impus ramane in cheie ca ajustare pe iesire (S3 regula 2).
        var fromLayers = -(consumptions.Sum(c => c.Value) - negativeValue);
        var difference = fromLayers - amount;
        if (difference != 0)
        {
            adjustments.Add(new CostAdjustmentResult(null, line.Row, difference, RecalculationKind));
        }

        key.Qty -= qty;
        key.Value += fromLayers;
        return new CostLineResult(line.Row, imposedUnit, amount, consumptions, created, adjustments, went);
    }
}
