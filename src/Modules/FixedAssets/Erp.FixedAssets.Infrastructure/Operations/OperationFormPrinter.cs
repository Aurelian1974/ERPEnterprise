using System.Globalization;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Operations;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Erp.FixedAssets.Infrastructure.Operations;

/// <summary>
/// Formularele M4 (02.15 M4 3.1, 3.3, 3.4; pasul M4.10), cu QuestPDF. Bonul de miscare urmeaza modelul 14-2-3A din anexa 3 la OMFP 2634/2015: numarul,
/// data, predatorul si primitorul (locurile de folosinta), textul predarii-primirii „in baza” motivului, liniile (nr. crt., denumirea si caracteristicile,
/// numarul de inventar, bucati, valoarea de inventar) si semnaturile predatorului, primitorului si „Aprobat”. Procesele-verbale de conservare si de
/// compunere/descompunere nu au model tipizat: firma, documentul, fisele, efectul si semnaturile comisiei; la fel procesul-verbal de reevaluare (E12).
/// </summary>
public sealed class OperationFormPrinter : IOperationFormPrinter
{
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");
    private static readonly string[] Books = ["BOOK", "TAX", "IFRS"];

    public byte[] Transfer(AssetTransferDto transfer, IReadOnlyDictionary<long, decimal>? values, CompanySnapshotDto company)
    {
        ArgumentNullException.ThrowIfNull(transfer);
        ArgumentNullException.ThrowIfNull(company);
        var from = Join(transfer.Lines.Select(l => l.FromLocationName));
        var to = Join(transfer.Lines.Select(l => l.LocationName ?? l.FromLocationName));
        var basis = string.Join(", ", new[] { transfer.ReasonName, transfer.Notes }.Where(s => !string.IsNullOrWhiteSpace(s)));

        return Page(company, "BON DE MIȘCARE A MIJLOACELOR FIXE", "Cod 14-2-3A", transfer.Number, transfer.DocumentDate, transfer.Status, c =>
        {
            c.Item().Row(r =>
            {
                r.RelativeItem().Text(t => { t.Span("Predător: ").Bold(); t.Span(Or(from)); });
                r.RelativeItem().Text(t => { t.Span("Primitor: ").Bold(); t.Span(Or(to)); });
            });
            c.Item().Text($"Subsemnații din partea {Or(from)} și din partea {Or(to)} am procedat la predarea-primirea mijloacelor fixe în baza " +
                $"{Or(basis)} din {Day(transfer.DocumentDate)}.");
            c.Item().Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.ConstantColumn(32);
                    cols.RelativeColumn(5);
                    cols.RelativeColumn(2);
                    cols.ConstantColumn(40);
                    cols.RelativeColumn(2);
                });
                Header(table, "Nr. crt.", "Denumirea și caracteristicile tehnice", "Nr. de inventar", "Buc.", "Valoarea de inventar");
                var i = 0;
                foreach (var l in transfer.Lines)
                {
                    Cell(table, (++i).ToString(CultureInfo.InvariantCulture));
                    Cell(table, l.AssetName);
                    Cell(table, l.InventoryNumber ?? "—");
                    Cell(table, "1", right: true);
                    Cell(table, values is not null && values.TryGetValue(l.AssetId, out var v) ? Money(v) : string.Empty, right: true);
                }
            });
            if (transfer.FromEmployeeName is not null || transfer.ToEmployeeName is not null)
            {
                c.Item().Text($"Predat de: {Or(transfer.FromEmployeeName)} · Primit de: {Or(transfer.ToEmployeeName)}");
            }

            Signatures(c, ["Predător (numele, semnătura)", "Primitor (numele, semnătura)", "Aprobat (data, semnătura)"]);
        });
    }

    public byte[] Conservation(AssetConservationData conservation, bool showValues, CompanySnapshotDto company)
    {
        ArgumentNullException.ThrowIfNull(conservation);
        ArgumentNullException.ThrowIfNull(company);
        var start = conservation.ConservationKind == ConservationKinds.Start;
        var title = start ? "PROCES-VERBAL DE PUNERE ÎN CONSERVARE" : "PROCES-VERBAL DE REPUNERE ÎN FUNCȚIUNE";
        var month = conservation.EffectiveMonth.ToString("MM.yyyy", CultureInfo.InvariantCulture);
        var books = start && conservation.Status == 1
            ? BookNames((conservation.SettingsSuspendBook ? 1 + 4 : 0) + (conservation.SettingsSuspendTax ? 2 : 0))
            : BookNames(conservation.Lines.Select(l => (int)(l.SuspendedBooks ?? 0)).DefaultIfEmpty(0).Max());

        return Page(company, title, null, conservation.Number, conservation.DocumentDate, conservation.Status, c =>
        {
            c.Item().Text(start
                ? $"Comisia constată oprirea temporară din folosință a mijloacelor fixe de mai jos și trecerea lor în conservare. Amortizarea se suspendă din " +
                  $"luna {month} pe regimurile: {Or(books)}."
                : $"Comisia constată repunerea în funcțiune a mijloacelor fixe de mai jos, aflate în conservare" +
                  $"{(conservation.SourceNumber is null ? string.Empty : $" prin {conservation.SourceNumber}")}. Amortizarea se reia din luna {month}, " +
                  "iar durata se prelungește cu lunile suspendate.");
            if (conservation.ReasonName is not null)
            {
                c.Item().Text(t => { t.Span("Motivul: ").Bold(); t.Span(conservation.ReasonName); });
            }

            if (conservation.ExpectedEndDate is { } expected)
            {
                c.Item().Text(t => { t.Span("Data estimată a repunerii: ").Bold(); t.Span(Day(expected)); });
            }

            c.Item().Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.ConstantColumn(32);
                    cols.RelativeColumn(2);
                    cols.RelativeColumn(5);
                    cols.RelativeColumn(2);
                    cols.RelativeColumn(2);
                });
                Header(table, "Nr. crt.", "Nr. de inventar", "Denumirea", "Valoarea brută", start ? "Suspendat din" : "Luni suspendate");
                var i = 0;
                foreach (var l in conservation.Lines)
                {
                    Cell(table, (++i).ToString(CultureInfo.InvariantCulture));
                    Cell(table, l.InventoryNumber);
                    Cell(table, l.AssetName);
                    Cell(table, showValues ? Money(l.GrossValue) : string.Empty, right: true);
                    Cell(table, start
                        ? (l.SuspendedFrom ?? conservation.EffectiveMonth).ToString("MM.yyyy", CultureInfo.InvariantCulture)
                        : (l.SuspendedMonths ?? 0).ToString(CultureInfo.InvariantCulture), right: !start);
                }
            });
            Notes(c, conservation.Notes);
            Commission(c);
        });
    }

    public byte[] Restructure(AssetRestructureData restructure, bool showValues, CompanySnapshotDto company)
    {
        ArgumentNullException.ThrowIfNull(restructure);
        ArgumentNullException.ThrowIfNull(company);
        var merge = restructure.RestructureKind == RestructureKinds.Merge;
        var month = restructure.EffectiveMonth.ToString("MM.yyyy", CultureInfo.InvariantCulture);

        return Page(company, merge ? "PROCES-VERBAL DE COMPUNERE A MIJLOACELOR FIXE" : "PROCES-VERBAL DE DESCOMPUNERE A MIJLOACELOR FIXE", null,
            restructure.Number, restructure.DocumentDate, restructure.Status, c =>
        {
            c.Item().Text(merge
                ? $"Comisia constată că mijloacele fixe de mai jos funcționează împreună ca un singur obiect și le compune într-o fișă nouă, cu efect din luna {month}. " +
                  "Fișa nouă preia valoarea, amortizarea, deprecierea și rezerva lor; numerele de inventar ale surselor nu se refolosesc."
                : $"Comisia constată împărțirea mijlocului fix de mai jos în fișele rezultate, cu efect din luna {month}. Amortizarea, deprecierea și rezerva " +
                  "urmează aceeași proporție pe fiecare regim.");
            c.Item().Text(merge ? "Fișele sursă" : "Fișa sursă").Bold();
            c.Item().Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.RelativeColumn(2);
                    cols.RelativeColumn(5);
                    cols.RelativeColumn(1);
                    cols.RelativeColumn(2);
                });
                Header(table, "Nr. de inventar", "Denumirea", "Grupa", "Valoarea brută înainte");
                foreach (var s in restructure.Sources)
                {
                    Cell(table, s.InventoryNumber);
                    Cell(table, s.AssetName);
                    Cell(table, s.AssetGroupCode);
                    Cell(table, showValues ? Money(restructure.Status == 3 ? s.GrossValue + (Out(restructure, s.AssetId) ?? 0m) : s.GrossValue) : string.Empty, right: true);
                }
            });
            c.Item().Text("Fișele rezultate").Bold();
            c.Item().Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.RelativeColumn(2);
                    cols.RelativeColumn(5);
                    cols.RelativeColumn(2);
                    cols.RelativeColumn(2);
                    cols.RelativeColumn(2);
                });
                Header(table, "Nr. de inventar", "Denumirea", "Partea", "Locul", "Valoarea brută");
                foreach (var t in restructure.Targets)
                {
                    Cell(table, t.InventoryNumber ?? "(la validare)");
                    Cell(table, t.KeepsSource ? $"{t.Name} (rămâne sursa)" : t.Name ?? string.Empty);
                    Cell(table, t.SharePercent is { } p ? $"{p.ToString("0.######", Romanian)} %" : t.GrossAmount is { } g ? Money(g) : merge ? "100 %" : string.Empty);
                    Cell(table, t.LocationName ?? "ca la sursă");
                    Cell(table, showValues && t.AssetId is { } id ? In(restructure, id, t.KeepsSource) : string.Empty, right: true);
                }
            });
            Notes(c, restructure.Notes);
            Commission(c);
        });
    }

    public byte[] Disposal(Application.Disposals.AssetDisposalData disposal, bool showValues, string? warehouseName, CompanySnapshotDto company)
    {
        ArgumentNullException.ThrowIfNull(disposal);
        ArgumentNullException.ThrowIfNull(company);
        var findings = string.Join(" ", new[] { disposal.ReasonName is null ? null : $"Motivul: {disposal.ReasonName}.", disposal.Notes }
            .Where(s => !string.IsNullOrWhiteSpace(s)));

        return Page(company, "PROCES-VERBAL DE SCOATERE DIN FUNCȚIUNE A MIJLOACELOR FIXE / DE DECLASARE A UNOR BUNURI MATERIALE", "Cod 14-2-3/aA",
            disposal.Number, disposal.DocumentDate, disposal.Status, c =>
        {
            c.Item().Text("I. CONSTATĂRILE ȘI CONCLUZIILE COMISIEI").Bold();
            c.Item().Text(string.IsNullOrWhiteSpace(findings)
                ? "Comisia a verificat starea mijloacelor fixe de mai jos și propune scoaterea lor din funcțiune."
                : findings);
            if (disposal.ApprovedAt is { } approved)
            {
                c.Item().Text($"Propunerea a fost aprobată de {Or(disposal.ApprovedByName)} la {Day(DateOnly.FromDateTime(approved))}.");
            }

            // Starea fiecarui bun constatata de comisie (plan 5.1, M5.1).
            foreach (var l in disposal.Lines.Where(l => !string.IsNullOrWhiteSpace(l.ConditionNote)))
            {
                c.Item().Text($"{l.InventoryNumber} {l.AssetName}: {l.ConditionNote}");
            }

            c.Item().Text("II. MIJLOACELE FIXE SCOASE DIN FUNCȚIUNE").Bold();
            c.Item().Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.ConstantColumn(28);
                    cols.RelativeColumn(5);
                    cols.RelativeColumn(2);
                    cols.ConstantColumn(30);
                    cols.ConstantColumn(40);
                    cols.RelativeColumn(2);
                    cols.RelativeColumn(2);
                    cols.RelativeColumn(2);
                });
                Header(table, "Nr. crt.", "Denumirea (nr. de inventar)", "Cod", "U/M", "Cant.", "Preț unitar", "Valoarea", "Amortizarea până la scoaterea din funcțiune");
                var i = 0;
                foreach (var l in disposal.Lines)
                {
                    var book = disposal.Books.FirstOrDefault(b => b.LineId == l.Id && b.BookCode == "BOOK");
                    var gross = showValues && book is not null ? Money(book.GrossValue) : string.Empty;
                    Cell(table, (++i).ToString(CultureInfo.InvariantCulture));
                    Cell(table, $"{l.InventoryNumber} {l.AssetName}{(l.ParentInventoryNumber is null ? string.Empty : $" (componentă a {l.ParentInventoryNumber})")}");
                    Cell(table, l.AssetGroupCode);
                    Cell(table, "buc");
                    Cell(table, "1", right: true);
                    Cell(table, gross, right: true);
                    Cell(table, gross, right: true);
                    Cell(table, showValues && book is not null ? Money(book.AccumulatedDepreciation) : string.Empty, right: true);
                }
            });

            c.Item().Text("III. ANSAMBLE, SUBANSAMBLE, PIESE, COMPONENTE ȘI MATERIALE REZULTATE").Bold();
            if (disposal.Recoveries.Count == 0)
            {
                c.Item().Text("Nu au rezultat materiale recuperabile.");
            }
            else
            {
                c.Item().Text(t =>
                {
                    t.Span("Documentul: ").Bold();
                    t.Span($"{disposal.RecoveryStockNumber ?? "(la validare)"} din {Day(disposal.DocumentDate)} · Predător: comisia de casare · Primitor: {Or(warehouseName)}");
                });
                c.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(28);
                        cols.RelativeColumn(5);
                        cols.RelativeColumn(2);
                        cols.ConstantColumn(34);
                        cols.RelativeColumn(2);
                        cols.RelativeColumn(2);
                        cols.RelativeColumn(2);
                    });
                    Header(table, "Nr. crt.", "Denumirea", "Cod", "U/M", "Cantitatea", "Preț unitar", "Valoarea");
                    var i = 0;
                    foreach (var r in disposal.Recoveries)
                    {
                        Cell(table, (++i).ToString(CultureInfo.InvariantCulture));
                        Cell(table, r.VariantName);
                        Cell(table, r.VariantCode);
                        Cell(table, r.UomCode);
                        Cell(table, r.Qty.ToString("0.######", Romanian), right: true);
                        Cell(table, r.UnitPrice.ToString("#,##0.00####", Romanian), right: true);
                        Cell(table, Money(r.Amount), right: true);
                    }
                });
            }

            c.Item().PaddingTop(8).Text("Comisia (numele și prenumele, semnătura)").Bold();
            var names = disposal.Members.Select(m => m.IsChairman ? $"{m.EmployeeName} (președinte)" : m.EmployeeName).ToList();
            Signatures(c, names.Count > 0 ? names : ["Președinte", "Membru", "Membru"]);
            c.Item().PaddingTop(10).Row(r =>
            {
                r.RelativeItem().Text("Delegați la dezmembrare (numele, semnătura)");
                r.RelativeItem().AlignRight().Text("Primit în gestiune (numele, semnătura)");
            });
        });
    }

    public byte[] InUseWriteOff(Application.InUse.InUseOperationData operation, string? warehouseName, CompanySnapshotDto company)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(company);
        var shortage = operation.Kind == Application.InUse.InUseOperationKinds.Shortage;
        var findings = string.Join(" ", new[] { operation.Reason is null ? null : $"Motivul: {operation.Reason}.", operation.Notes }
            .Where(s => !string.IsNullOrWhiteSpace(s)));

        return Page(company, "PROCES-VERBAL DE SCOATERE DIN FOLOSINȚĂ A OBIECTELOR DE INVENTAR", null, operation.Number, operation.DocumentDate,
            operation.Status, c =>
        {
            c.Item().Text("I. CONSTATĂRILE ȘI CONCLUZIILE COMISIEI").Bold();
            c.Item().Text(string.IsNullOrWhiteSpace(findings)
                ? shortage
                    ? "Comisia a constatat lipsa obiectelor de inventar de mai jos, cu tratamentul hotărât pentru fiecare."
                    : "Comisia a verificat starea obiectelor de inventar de mai jos și propune scoaterea lor din folosință."
                : findings);

            c.Item().Text("II. OBIECTELE DE INVENTAR SCOASE DIN FOLOSINȚĂ").Bold();
            c.Item().Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.ConstantColumn(28);
                    cols.RelativeColumn(5);
                    cols.RelativeColumn(3);
                    cols.ConstantColumn(34);
                    cols.ConstantColumn(44);
                    cols.RelativeColumn(2);
                    cols.RelativeColumn(3);
                });
                Header(table, "Nr. crt.", "Denumirea (nr. individual)", "Persoana / locul", "U/M", "Cant.", "Valoarea", shortage ? "Tratamentul" : "Observații");
                var i = 0;
                foreach (var l in operation.Lines)
                {
                    Cell(table, (++i).ToString(CultureInfo.InvariantCulture));
                    Cell(table, l.IndividualNumber is null ? $"{l.ItemCode} {l.ItemName}" : $"{l.ItemCode} {l.ItemName} ({l.IndividualNumber})");
                    Cell(table, string.Join(" · ", new[] { l.FromEmployeeName, l.FromLocationName }.Where(s => !string.IsNullOrWhiteSpace(s))));
                    Cell(table, l.UomCode);
                    Cell(table, l.Quantity.ToString("0.######", Romanian), right: true);
                    Cell(table, l.Value is { } v ? Money(v) : string.Empty, right: true);
                    Cell(table, shortage ? Treatment(l) : l.Notes ?? string.Empty);
                }
            });

            if (!shortage)
            {
                c.Item().Text("III. MATERIALE REZULTATE").Bold();
                if (operation.Recoveries.Count == 0)
                {
                    c.Item().Text("Nu au rezultat materiale recuperabile.");
                }
                else
                {
                    c.Item().Text($"Documentul: {operation.RecoveryStockNumber ?? "(la validare)"} din {Day(operation.DocumentDate)} · Primitor: {Or(warehouseName)}");
                    c.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.ConstantColumn(28);
                            cols.RelativeColumn(5);
                            cols.RelativeColumn(2);
                            cols.RelativeColumn(2);
                            cols.RelativeColumn(2);
                            cols.RelativeColumn(2);
                        });
                        Header(table, "Nr. crt.", "Denumirea", "Cod", "Cantitatea", "Preț unitar", "Valoarea");
                        var i = 0;
                        foreach (var r in operation.Recoveries)
                        {
                            Cell(table, (++i).ToString(CultureInfo.InvariantCulture));
                            Cell(table, r.ItemName);
                            Cell(table, r.VariantCode);
                            Cell(table, r.Qty.ToString("0.######", Romanian), right: true);
                            Cell(table, r.UnitPrice.ToString("#,##0.00####", Romanian), right: true);
                            Cell(table, Money(r.Amount), right: true);
                        }
                    });
                }
            }

            c.Item().PaddingTop(8).Text("Comisia (numele și prenumele, semnătura)").Bold();
            var names = operation.Members.Select(m => m.IsChairman ? $"{m.EmployeeName} (președinte)" : m.EmployeeName).ToList();
            Signatures(c, names.Count > 0 ? names : ["Președinte", "Membru", "Membru"]);
        });

        static string Treatment(Application.InUse.InUseOperationLineData l) => l.Treatment switch
        {
            1 => $"Imputată: {Or(l.ChargeEmployeeName ?? l.ChargePartnerName)}, {(l.ChargeAmount is { } a ? Money(a) : string.Empty)} lei"
                + (l.DecisionRef is null ? string.Empty : $" ({l.DecisionRef})"),
            2 => "Neimputabilă",
            3 => "Acoperită de asigurare",
            _ => string.Empty,
        };
    }

    /// <summary>Brutul BOOK mutat de pe sursa (din efectul validarii), pozitiv.</summary>
    public byte[] ChargeDecision(Application.Disposals.AssetDisposalData disposal, CompanySnapshotDto company)
    {
        ArgumentNullException.ThrowIfNull(disposal);
        ArgumentNullException.ThrowIfNull(company);
        var lineOf = disposal.Lines.GroupBy(l => l.AssetId).ToDictionary(g => g.Key, g => g.First());
        // O decizie pe persoana imputata (angajat sau tert), cu bunurile ei; sumele sunt cele din ieșire (fără TVA).
        var people = disposal.Charges
            .Where(c => c.Treatment == Application.Disposals.ShortageTreatments.Imputed && c.Amount is > 0m)
            .GroupBy(c => (c.EmployeeId, c.PartnerId, Name: c.EmployeeName ?? c.PartnerName ?? "…"))
            .ToList();
        return Page(company, "DECIZIE DE IMPUTARE", null, disposal.Number, disposal.DocumentDate, disposal.Status, c =>
        {
            var first = true;
            foreach (var person in people)
            {
                if (!first)
                {
                    c.Item().PageBreak();
                }

                first = false;
                var charges = person.ToList();
                var acts = Join(charges.Select(x => x.DecisionRef));
                c.Item().Text(t =>
                {
                    t.Span("Persoana căreia i se impută: ").Bold();
                    t.Span($"{person.Key.Name}{(person.Key.EmployeeId is null ? " (terț)" : " (angajat)")}");
                });
                if (acts.Length > 0)
                {
                    c.Item().Text(t => { t.Span("Actul de imputare: ").Bold(); t.Span(acts); });
                }

                c.Item().Text($"Pe baza constatării lipsei la inventar, consemnată în documentul {disposal.TransactionCode} {disposal.Number ?? "(ciornă)"} din " +
                    $"{Day(disposal.DocumentDate)}{(disposal.ReasonName is null ? string.Empty : $" ({disposal.ReasonName})")}, se impută persoanei de mai sus " +
                    "contravaloarea bunurilor lipsă, după cum urmează:");
                c.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(32);
                        cols.RelativeColumn(2);
                        cols.RelativeColumn(5);
                        cols.RelativeColumn(2);
                        cols.RelativeColumn(2);
                    });
                    Header(table, "Nr. crt.", "Nr. de inventar", "Denumirea", "Suma imputată", "Scadența");
                    var i = 0;
                    foreach (var charge in charges)
                    {
                        var line = lineOf.GetValueOrDefault(charge.AssetId);
                        Cell(table, (++i).ToString(CultureInfo.InvariantCulture));
                        Cell(table, line?.InventoryNumber ?? string.Empty);
                        Cell(table, line?.AssetName ?? string.Empty);
                        Cell(table, Money(charge.Amount ?? 0m), right: true);
                        Cell(table, charge.DueDate is { } due ? Day(due) : string.Empty);
                    }
                });
                c.Item().Text(t =>
                {
                    t.Span("Total imputat: ").Bold();
                    t.Span($"{Money(charges.Sum(x => x.Amount ?? 0m))} lei");
                });
                Notes(c, disposal.Notes);
                c.Item().PaddingTop(16).Row(r =>
                {
                    r.RelativeItem().Column(s =>
                    {
                        s.Item().Text("Conducătorul unității").Bold();
                        s.Item().PaddingTop(30).Text("....................................");
                    });
                    r.RelativeItem().Column(s =>
                    {
                        s.Item().Text("Am luat la cunoștință (numele, data, semnătura)").Bold();
                        s.Item().PaddingTop(30).Text("....................................");
                    });
                });
            }
        });
    }

    public byte[] Revaluation(AssetValueChangeData revaluation, IReadOnlyList<RevaluationReportLine> lines, string? policyText, CompanySnapshotDto company)
    {
        ArgumentNullException.ThrowIfNull(revaluation);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(company);
        var month = revaluation.EffectiveMonth.ToString("MM.yyyy", CultureInfo.InvariantCulture);
        return Page(company, "PROCES-VERBAL DE REEVALUARE", null, revaluation.Number, revaluation.DocumentDate, revaluation.Status, c =>
        {
            c.Item().Text($"Comisia constată valoarea justă a mijloacelor fixe de mai jos, din raportul de evaluare, și efectul reevaluării, cu efect din " +
                $"luna {month}.{(revaluation.Status == 1 ? " Efectul este calculat pe ciornă, înainte de validare." : string.Empty)}");
            if (revaluation.ReasonName is not null)
            {
                c.Item().Text(t => { t.Span("Motivul: ").Bold(); t.Span(revaluation.ReasonName); });
            }

            c.Item().Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.ConstantColumn(26);
                    cols.RelativeColumn(2);
                    cols.RelativeColumn(4);
                    cols.RelativeColumn(1.3f);
                    cols.RelativeColumn(2);
                    cols.RelativeColumn(2);
                    cols.RelativeColumn(2);
                    cols.RelativeColumn(2);
                    cols.RelativeColumn(2);
                    cols.RelativeColumn(2);
                });
                Header(table, "Nr. crt.", "Nr. de inventar", "Denumirea", "Regim", "Valoarea netă înainte", "Valoarea justă", "Modificarea brută",
                    "Amortizarea și deprecierea", "Rezerva (105)", "Venit (+) / cheltuială (−)");
                var i = 0;
                foreach (var l in lines)
                {
                    Cell(table, (++i).ToString(CultureInfo.InvariantCulture));
                    Cell(table, l.InventoryNumber);
                    Cell(table, l.ReplacementCost is { } cost ? $"{l.AssetName} (cost de înlocuire {Money(cost)})" : l.AssetName);
                    Cell(table, BookName(l.BookCode));
                    Cell(table, Money(l.NetBefore), right: true);
                    Cell(table, Money(l.FairValue), right: true);
                    Cell(table, Money(l.GrossDelta), right: true);
                    Cell(table, Money(l.DepreciationDelta + l.ImpairmentDelta), right: true);
                    Cell(table, Money(l.ReserveDelta), right: true);
                    Cell(table, Money(l.Result), right: true);
                }
            });

            var book = lines.Where(l => l.BookCode == "BOOK").ToList();
            c.Item().Text(t =>
            {
                t.Span("Total contabil: ").Bold();
                t.Span($"valoarea netă înainte {Money(book.Sum(l => l.NetBefore))}, valoarea justă {Money(book.Sum(l => l.FairValue))}, rezerva " +
                    $"{Money(book.Sum(l => l.ReserveDelta))}, rezultatul {Money(book.Sum(l => l.Result))}.");
            });

            // Raspunsul 6: la fisele cu valoarea neta zero, regula aplicata e cea din politica contabila (textul setarii firmei).
            var zero = lines.Where(l => l.ZeroNet).Select(l => l.InventoryNumber).Distinct(StringComparer.Ordinal).ToList();
            if (zero.Count > 0)
            {
                c.Item().Text(t =>
                {
                    t.Span("Fișe cu valoarea netă zero: ").Bold();
                    t.Span(string.Join(", ", zero) + ".");
                });
                if (!string.IsNullOrWhiteSpace(policyText))
                {
                    c.Item().Border(0.5f).Padding(6).Text(t => { t.Span("Politica contabilă: ").Bold(); t.Span(policyText); });
                }
            }

            Notes(c, revaluation.Notes);
            Commission(c);
        });
    }

    private static string BookName(string bookCode) => bookCode switch { "BOOK" => "contabil", "TAX" => "fiscal", _ => bookCode };

    private static decimal? Out(AssetRestructureData r, long assetId)
    {
        var rows = r.Effects.Where(e => e.AssetId == assetId && e.BookCode == "BOOK" && e.MovementType.EndsWith("_OUT", StringComparison.Ordinal)).ToList();
        return rows.Count == 0 ? null : -rows.Sum(e => e.GrossDelta);
    }

    /// <summary>Brutul BOOK primit de o fisa noua; sursa care ramane: brutul ei de dupa (sursa minus ce a iesit).</summary>
    private static string In(AssetRestructureData r, long assetId, bool keepsSource)
    {
        if (keepsSource)
        {
            var source = r.Sources.FirstOrDefault(s => s.AssetId == assetId);
            return source is null ? string.Empty : Money(source.GrossValue);
        }

        var rows = r.Effects.Where(e => e.AssetId == assetId && e.BookCode == "BOOK" && e.MovementType.EndsWith("_IN", StringComparison.Ordinal)).ToList();
        return rows.Count == 0 ? string.Empty : Money(rows.Sum(e => e.GrossDelta));
    }

    private static byte[] Page(CompanySnapshotDto company, string title, string? code, string? number, DateOnly date, byte status, Action<ColumnDescriptor> body) =>
        Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(36);
            page.DefaultTextStyle(t => t.FontSize(10));
            page.Header().Column(c =>
            {
                c.Item().Row(r =>
                {
                    r.RelativeItem().Column(h =>
                    {
                        h.Item().Text(company.Name).Bold().FontSize(12);
                        h.Item().Text($"CUI {company.FiscalCode} · {company.TradeRegisterNo} · {company.Address}, {company.City}");
                    });
                    if (code is not null)
                    {
                        r.ConstantItem(90).AlignRight().Text(code).FontSize(8);
                    }
                });
                c.Item().PaddingTop(16).AlignCenter().Text(title).Bold().FontSize(14);
                c.Item().AlignCenter().Text($"nr. {number ?? "(ciornă)"} din {Day(date)}{(status == 8 ? " · STORNAT" : status == 9 ? " · ANULAT" : string.Empty)}");
            });
            page.Content().PaddingTop(16).Column(c =>
            {
                c.Spacing(10);
                body(c);
            });
            page.Footer().AlignRight().Text(t => { t.Span("Pagina "); t.CurrentPageNumber(); t.Span(" din "); t.TotalPages(); });
        })).GeneratePdf();

    private static void Header(TableDescriptor table, params string[] heads) => table.Header(h =>
    {
        foreach (var head in heads)
        {
            h.Cell().Border(0.5f).Background(Colors.Grey.Lighten3).Padding(3).Text(head).Bold().FontSize(9);
        }
    });

    private static void Cell(TableDescriptor table, string text, bool right = false)
    {
        var cell = table.Cell().Border(0.5f).Padding(3);
        (right ? cell.AlignRight() : cell).Text(text);
    }

    private static void Notes(ColumnDescriptor c, string? notes)
    {
        if (!string.IsNullOrWhiteSpace(notes))
        {
            c.Item().Text(t => { t.Span("Constatări: ").Bold(); t.Span(notes); });
        }
    }

    private static void Commission(ColumnDescriptor c)
    {
        c.Item().PaddingTop(8).Text("Comisia (numele, funcția, semnătura)").Bold();
        Signatures(c, ["Președinte", "Membru", "Membru"]);
        c.Item().PaddingTop(10).AlignRight().Text("Aprobat (data, semnătura)");
    }

    private static void Signatures(ColumnDescriptor c, IReadOnlyList<string> roles) => c.Item().PaddingTop(24).Row(r =>
    {
        foreach (var role in roles)
        {
            r.RelativeItem().Column(s =>
            {
                s.Item().Text(role).Bold();
                s.Item().PaddingTop(30).Text("....................................");
            });
        }
    });

    private static string BookNames(int mask) =>
        string.Join(", ", Books.Where((_, i) => (mask & (1 << i)) != 0).Select(b => b switch { "BOOK" => "contabil", "TAX" => "fiscal", _ => "IFRS" }));

    private static string Join(IEnumerable<string?> names) => string.Join(", ", names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.Ordinal));

    private static string Or(string? text) => string.IsNullOrWhiteSpace(text) ? "…" : text;

    private static string Day(DateOnly d) => d.ToString("dd.MM.yyyy", Romanian);

    private static string Money(decimal v) => decimal.Round(v, 2, MidpointRounding.AwayFromZero).ToString("N2", Romanian);
}
