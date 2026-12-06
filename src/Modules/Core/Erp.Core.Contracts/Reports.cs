namespace Erp.Core.Contracts;

// Motorul comun de rapoarte (02.01, 3.5; A4.2): modulele isi construiesc rezultatul ca tabel (titlu, coloane, randuri deja formatate), iar exportul in
// Excel, CSV sau PDF il face Nucleul, o singura data, cu aceleasi reguli (antetul firmei, formatul, protectia fata de formule).

/// <summary>Formatul unui export de raport.</summary>
public enum ReportFormat
{
    Excel = 1,
    Csv = 2,
    Pdf = 3,
}

/// <param name="Numeric">Coloana numerica: aliniata la dreapta in PDF.</param>
public sealed record ReportColumn(string Key, string Header, bool Numeric = false);

/// <summary>
/// Un raport gata de export. Randurile contin valorile deja formatate de modul, in ordinea coloanelor; Filters = liniile care descriu
/// filtrele aplicate (perioada, grupare), tiparite sub titlu in PDF.
/// </summary>
public sealed record ReportTable(string Title, string SheetName, IReadOnlyList<ReportColumn> Columns, IReadOnlyList<IReadOnlyList<string?>> Rows,
    IReadOnlyList<string>? Filters = null);

public sealed record ExportedFile(string FileName, string ContentType, byte[] Content);

/// <summary>Exportul unui raport in formatul cerut, in firma curenta; PDF-ul poarta antetul firmei de la data data.</summary>
public interface IReportExporter
{
    Task<ExportedFile> ExportAsync(ReportTable table, ReportFormat format, string fileBaseName, DateOnly date, CancellationToken ct);
}

/// <summary>
/// Un raport pe care motorul il poate rula fara ecran (trimiterea programata, A4.3). Modulul il implementeaza trimitand comanda raportului prin MediatR:
/// rularea are loc in contextul destinatarului, deci permisiunile si filtrele de vizibilitate ale modulului se aplica lui; un destinatar fara drept
/// primeste ErpException (Forbidden), iar motorul il omite. <see cref="ReportCode"/> e codul vizualizarilor salvate (de exemplu purch.Spend).
/// </summary>
public interface IReportSource
{
    string ReportCode { get; }

    /// <param name="filtersJson">Filtrele vizualizarii salvate (JSON-ul ecranului raportului), sau null.</param>
    Task<ReportTable> RunAsync(string? filtersJson, DateOnly today, CancellationToken ct);
}
