using Erp.Setup.Tests.Sql;
using Microsoft.Data.SqlClient;

namespace Erp.Setup.Tests.DevDatabase;

/// <summary>
/// Interogarea de control build/check-company-references.sql (SP-25, R118), pe o baza cu toate modulele si datele demonstrative: gaseste referinta altei firme
/// si nu da alarme false. Ruleaza in testul care construieste deja baza completa (<see cref="DevDatabaseSyncIntegrationTests"/>).
/// </summary>
internal static class CompanyReferenceCheck
{
    /// <summary>
    /// Randuri stricate direct in baza, cum le-ar fi lasat o salvare veche: nota contabila (CompanyId propriu), linia fara CompanyId (firma vine de la decont), tabela de pe nivelul al doilea
    /// (membru -> comisie -> inventariere), coloana fara cheie straina (factura din Achizitii) si JSON-ul sablonului. Alaturi, referinte corecte.
    /// </summary>
    private const string BrokenRows = """
        SET XACT_ABORT ON;
        DECLARE @Own int, @Other int, @Employee int, @ForeignEmployee int, @Project int, @ForeignCostCenter int, @Report int, @Entry bigint, @Count bigint, @Committee int;
        SELECT @Own = MIN(Id), @Other = MAX(Id) FROM core.Company;
        INSERT INTO core.Employee (CompanyId, EmployeeNo, FirstName, LastName, IsActive, CreatedBy) VALUES (@Own, N'R118', N'Angajat', N'Test', 1, 1);
        SET @Employee = SCOPE_IDENTITY();
        INSERT INTO core.Employee (CompanyId, EmployeeNo, FirstName, LastName, IsActive, CreatedBy) VALUES (@Other, N'R118', N'Angajat', N'Test', 1, 1);
        SET @ForeignEmployee = SCOPE_IDENTITY();
        INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@Own, 'PROJECT', N'R118', N'Proiect', 1);
        SET @Project = SCOPE_IDENTITY();
        INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@Other, 'COST_CENTER', N'R118', N'Centru', 1);
        SET @ForeignCostCenter = SCOPE_IDENTITY();

        INSERT INTO fin.JournalEntry (CompanyId, JournalId, EntryDate, AccountingDate, PeriodYear, PeriodMonth, SourceKind, CreatedBy)
        SELECT @Own, MIN(Id), '2026-12-01', '2026-12-01', 2026, 12, 1, 1 FROM fin.Journal;
        SET @Entry = SCOPE_IDENTITY();
        INSERT INTO fin.JournalLine (EntryId, CompanyId, PeriodYear, PeriodMonth, LineNumber, AccountId, Side, AmountRon, CostCenterId, ProjectId)
        SELECT @Entry, @Own, 2026, 12, 1, MIN(Id), 1, 10, @ForeignCostCenter, @Project FROM fin.GlAccount;

        INSERT INTO fin.RecurringEntryTemplate (CompanyId, Name, JournalId, Periodicity, NextDate, Lines, CreatedBy)
        SELECT @Own, N'R118', MIN(Id), 1, '2026-12-31', CONCAT(N'[{"costCenterId":', @ForeignCostCenter, N',"projectId":', @Project, N'}]'), 1 FROM fin.Journal;

        INSERT INTO fin.ExpenseReport (CompanyId, EmployeeId, DocumentDate, CurrencyCode, CreatedBy) VALUES (@Own, @Employee, '2026-12-01', 'RON', 1);
        SET @Report = SCOPE_IDENTITY();
        INSERT INTO fin.ExpenseReportLine (ExpenseReportId, LineNumber, ExpenseTypeId, JustificationKind, Amount, SupplierInvoiceId, CostCenterId, ProjectId)
        SELECT @Report, 1, MIN(Id), 1, 10, 999999, @Project, @Project FROM fin.ExpenseType;

        INSERT INTO fa.AssetCount (CompanyId, TransactionTypeId, Number, CountDate, IncludeAssets, IncludeInUse, IncludeThirdParty, CreatedBy)
        SELECT @Own, MIN(Id), N'R118', '2026-12-01', 1, 0, 0, 1 FROM core.TransactionType;
        SET @Count = SCOPE_IDENTITY();
        INSERT INTO fa.AssetCountCommittee (AssetCountId, CommitteeNo, Name, IsCentral) VALUES (@Count, 1, N'R118', 1);
        SET @Committee = SCOPE_IDENTITY();
        INSERT INTO fa.AssetCountCommitteeMember (CommitteeId, EmployeeId, IsChair) VALUES (@Committee, @Employee, 1), (@Committee, @ForeignEmployee, 0);
        """;

    public static async Task VerifyAsync(SqlServerFixture sql, string database, CancellationToken ct)
    {
        var clean = await RunAsync(sql, database, ct);
        Assert.Empty(clean.Findings);
        // O tabela noua a carei firma nu se poate afla se vede aici: ori primeste CompanyId, ori scriptul invata drumul pana la firma.
        Assert.Empty(clean.Unchecked);

        await sql.ExecuteAsync(BrokenRows, database);
        var broken = await RunAsync(sql, database, ct);
        Assert.Equal(
            [
                "fa.AssetCountCommitteeMember.EmployeeId: Altă firmă",
                "fin.ExpenseReportLine.CostCenterId: Alt tip de dimensiune",
                "fin.ExpenseReportLine.SupplierInvoiceId: Rândul nu există",
                "fin.JournalLine.CostCenterId: Altă firmă",
                "fin.RecurringEntryTemplate.Lines.costCenterId: Altă firmă",
            ], broken.Findings);
    }

    private static async Task<(IReadOnlyList<string> Findings, IReadOnlyList<string> Unchecked)> RunAsync(SqlServerFixture sql, string database, CancellationToken ct)
    {
        var script = await File.ReadAllTextAsync(Path.Combine(TestPaths.RepositoryRoot(), "build", "check-company-references.sql"), ct);
        await using var connection = new SqlConnection(sql.ConnectionString(database));
        await connection.OpenAsync(ct);
        await using var command = new SqlCommand(script, connection) { CommandTimeout = 120 };
        await using var reader = await command.ExecuteReaderAsync(ct);
        List<string> findings = [], notChecked = [];
        while (await reader.ReadAsync(ct))
        {
            findings.Add($"{reader["Tabel"]}.{reader["Coloana"]}: {reader["Problema"]}");
        }

        Assert.True(await reader.NextResultAsync(ct));
        while (await reader.ReadAsync(ct))
        {
            notChecked.Add($"{reader["Tabel"]}.{reader["Coloana"]}");
        }

        return (findings, notChecked);
    }
}
