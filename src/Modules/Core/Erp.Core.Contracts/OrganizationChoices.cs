namespace Erp.Core.Contracts;

/// <summary>Angajat ales pe un document (numai identificatorul si numele).</summary>
public sealed record EmployeeChoice(int Id, string Name);

/// <summary>Locatie aleasa pe un document.</summary>
public sealed record LocationChoice(int Id, string Code, string Name);

/// <summary>
/// Listele de alegere din structura firmei pentru documentele celorlalte module (de exemplu primitorii bonului de consum, 02.15 M6.2): angajatii
/// activi si locatiile active ale firmei date, fara alte date personale. Dreptul il verifica modulul apelant pe cererea lui; listele nu cer
/// drepturile Nucleului (gestionarul care completeaza bonul nu are Core.Employee.View).
/// </summary>
public interface IOrganizationChoices
{
    /// <summary>Cel mult <paramref name="take"/> angajati activi, cautati prefix dupa nume, prenume sau marca; fara cautare, primii in ordinea numelui.</summary>
    Task<IReadOnlyList<EmployeeChoice>> SearchEmployeesAsync(int companyId, string? search, int take, CancellationToken ct);

    /// <summary>Locatiile active ale firmei, in ordinea codului.</summary>
    Task<IReadOnlyList<LocationChoice>> ActiveLocationsAsync(int companyId, CancellationToken ct);
}
