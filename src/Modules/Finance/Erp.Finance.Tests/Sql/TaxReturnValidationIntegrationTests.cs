using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Declarations;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Settlement;
using Erp.Integrations.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Validarea declaratiei generate cu DUKIntegrator prin Integrari (C4 3.3, 02.14 4.5; I4): fara validator configurat 51953, cu validatorul de test
/// erorile pe randuri si raportul pastrat, fara erori si PDF-ul cu XML-ul atasat. Baza proprie (decontul unei luni intregi).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class TaxReturnValidationIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    private static long sequence = 987_000;

    private readonly TestValidator validator = new();

    public TaxReturnValidationIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.TaxView, FinancePermissions.TaxPrepare, FinancePermissions.TaxGenerate, FinancePermissions.PeriodView,
            FinancePermissions.FiscalYearClose]);

    protected override void Configure(IServiceCollection services) => services.AddSingleton<IDeclarationValidator>(validator);

    [Fact]
    [Trait("Criteriu", "02.14-I4-A1")]
    [Trait("Criteriu", "02.02-C4-A6")]
    public async Task The_generated_xml_is_validated_by_dukintegrator_with_the_report_and_pdf_kept()
    {
        var partner = await Setup();
        Assert.True((await Post(PostingAdapters.SalesInvoice(Sale(partner, 1210m, 210m, new DateOnly(2026, 10, 10))))).Posted);
        var id = await Send(new CalculateTaxReturn("D300", new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31)));

        // Ciorna nu are XML de validat.
        Assert.Equal(TaxValidationErrors.NotGenerated, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateTaxReturn(id)))).Code);

        var version = await Send(new VerifyTaxReturn(id, (await Send(new GetTaxReturn(id))).RowVersion));
        await Query<int>("UPDATE fin.AccountingPeriod SET Status = 3 WHERE CompanyId = @Company AND StartDate = '2026-10-01'; SELECT @@ROWCOUNT;",
            new { Company = Database.CompanyId });
        await Send(new GenerateTaxReturn(id, version));

        // Fara Java sau DUKIntegrator configurate: 51953 (FIN_ANAF_VALIDATOR_UNAVAILABLE, 503); la fel cand validatorul nu poate fi rulat.
        var missing = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateTaxReturn(id)));
        Assert.Equal((ErpErrorKind.Unavailable, TaxValidationErrors.ValidatorUnavailable), (missing.Kind, missing.Code));
        validator.Configured = true;
        validator.Broken = true;
        Assert.Equal(TaxValidationErrors.ValidatorUnavailable, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateTaxReturn(id)))).Code);
        validator.Broken = false;

        // Cu erori: randurile se intorc si raportul se pastreaza (fisierul 2), fara PDF.
        validator.Errors = ["E: R9 valoare incorectă", "E: R10 lipsă"];
        var invalid = await Send(new ValidateTaxReturn(id));
        Assert.Equal((false, false), (invalid.IsValid, invalid.PdfCreated));
        Assert.Equal(["E: R9 valoare incorectă", "E: R10 lipsă"], invalid.Errors);
        Assert.Equal(["A: atenționare"], invalid.Warnings);
        Assert.Equal("D300", validator.Forms.Last());
        Assert.StartsWith("<?xml", System.Text.Encoding.UTF8.GetString(validator.Xml!).TrimStart('﻿'), StringComparison.Ordinal);
        var files = (await Send(new GetTaxReturn(id))).Files;
        Assert.Single(files, f => f.Kind == 2);
        Assert.DoesNotContain(files, f => f.Kind == 3);

        // Fara erori: PDF-ul cu XML-ul atasat (fisierul 3); raportul se inlocuieste.
        validator.Errors = [];
        var valid = await Send(new ValidateTaxReturn(id));
        Assert.Equal((true, true), (valid.IsValid, valid.PdfCreated));
        files = (await Send(new GetTaxReturn(id))).Files;
        Assert.Equal(("D300_raport_validare.txt", "D300.pdf"), (files.Single(f => f.Kind == 2).FileName, files.Single(f => f.Kind == 3).FileName));
        var pdf = await Send(new DownloadTaxReturnFile(files.Single(f => f.Kind == 3).Id));
        Assert.Equal("%PDF-test"u8.ToArray(), pdf.Content);
    }

    private async Task<int> Setup()
    {
        await Send(new Application.Periods.CreateFiscalYear(2026));
        var center = await Query<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@Company, 'COST_CENTER', @Code, N'Vânzări', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Company = Database.CompanyId, Code = Unique("VD") });
        await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM fin.CompanySetting WHERE CompanyId = @Company AND Code = @Code)
                INSERT INTO fin.CompanySetting (CompanyId, Code, Value, ModifiedBy) VALUES (@Company, @Code, @Value, 1);
            SELECT 0;
            """,
            new { Company = Database.CompanyId, Code = PostingService.DefaultCostCenterSetting, Value = center.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        return await Query<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, N'Partener validare SRL', 1, @Fiscal, 1, 1, 1, N'Str. Lungă 7', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = Unique("VD-"), Fiscal = Unique("RO8") });
    }

    private Task<PostingOutcome> Post(PostingRequest request) => InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(request, Ct));

    private FacturaEmisa Sale(int partner, decimal total, decimal vat, DateOnly date)
    {
        var id = Interlocked.Increment(ref sequence);
        return new FacturaEmisa(id, partner, $"FV-{id}", date, date, "RON", 1m, total, total, vat, vat, false, false, null, false,
            [new InvoiceDueDate(date.AddDays(30), total)], null, null, EInvoiceStatus.Accepted, null) { CompanyId = Database.CompanyId };
    }

    /// <summary>Validatorul de test: neconfigurat la inceput; intoarce erorile date si o atentionare; fara erori, un PDF.</summary>
    private sealed class TestValidator : IDeclarationValidator
    {
        public bool Configured { get; set; }

        public bool Broken { get; set; }

        public IReadOnlyList<string> Errors { get; set; } = [];

        public List<string> Forms { get; } = [];

        public byte[]? Xml { get; private set; }

        public Task<bool> IsConfiguredAsync(CancellationToken ct) => Task.FromResult(Configured);

        public Task<DeclarationValidation> ValidateAsync(string formCode, byte[] xml, DateOnly periodEnd, CancellationToken ct)
        {
            if (Broken)
            {
                throw new ErpException(ErpErrorKind.Unavailable, IDeclarationValidator.UnavailableCode, "Java nu pornește.");
            }

            Forms.Add(formCode);
            Xml = xml;
            return Task.FromResult(new DeclarationValidation(Errors.Count == 0, Errors, Errors.Count == 0 ? [] : ["A: atenționare"]));
        }

        public Task<byte[]> CreatePdfAsync(string formCode, byte[] xml, DateOnly periodEnd, CancellationToken ct) => Task.FromResult("%PDF-test"u8.ToArray());
    }
}
