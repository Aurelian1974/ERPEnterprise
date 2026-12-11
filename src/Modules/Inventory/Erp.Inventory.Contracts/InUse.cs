namespace Erp.Inventory.Contracts;

/// <summary>
/// Darea in folosinta din bonul de consum (02.15 M6 3.1, 6; pasul M6.2), implementat de Mijloace fixe si apelat de Stocuri in tranzactia validarii si a
/// stornarii bonului (sesiunea comuna). Fara modul (nicio implementare) bonul nu creeaza nimic. Portul e definit in Stocuri, ca IConstructionProjectCheck,
/// ca Stocurile sa nu depinda de Mijloace fixe.
/// </summary>
public interface IInUseIssuePort
{
    /// <summary>
    /// Liniile obiectelor de inventar (articolele de tip 9) ale bonului validat devin darea OBF-BC: validata imediat cu setarea AutoInUseFromStockIssue
    /// (o linie fara persoana si fara locatie e refuzata, 65751, si anuleaza validarea bonului), altfel ciorna din lista „De dat in folosinta”.
    /// </summary>
    Task IssueFromStockAsync(InUseFromStockRequest request, CancellationToken ct);

    /// <summary>Stornarea bonului storneaza darea (sau anuleaza ciorna); refuzata daca pozitiile au fost mutate intre timp (65780).</summary>
    Task ReverseAsync(int companyId, int stockIssueId, DateOnly reversalDate, CancellationToken ct);
}

/// <summary>Bonul de consum validat: numarul, data si liniile cu costul de iesire inregistrat.</summary>
public sealed record InUseFromStockRequest(int CompanyId, int StockIssueId, string Number, DateOnly IssueDate, IReadOnlyList<InUseFromStockLine> Lines);

/// <summary>O linie a bonului: varianta, cantitatea de baza, costul de iesire (valoarea liniei), primitorul si centrul de cost.</summary>
public sealed record InUseFromStockLine(long StockIssueLineId, int ItemVariantId, decimal Quantity, decimal Amount, int? EmployeeId, int? LocationId,
    int? CostCenterId);
