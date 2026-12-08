using System.Net;
using System.Text;
using Erp.Core.Contracts;
using Erp.Integrations.Application;
using Erp.Integrations.Application.Settings;
using Erp.Integrations.Contracts;
using Erp.Integrations.Infrastructure.Anaf;
using Erp.Integrations.Infrastructure.Validators;
using Microsoft.Extensions.Logging.Abstractions;

namespace Erp.Integrations.Tests;

/// <summary>Validatoarele (02.14, 4.5; I4): serviciile publice ANAF FACT1/FCN si DUKIntegrator rulat cu un validator de test.</summary>
public sealed class ValidatorsTests : IDisposable
{
    private const string CreditNote = """
        <?xml version="1.0" encoding="UTF-8"?>
        <CreditNote xmlns="urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"><cbc:CreditNoteTypeCode xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">381</cbc:CreditNoteTypeCode></CreditNote>
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly StubAnafHandler anaf = new();
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("erp-duk-test-");

    public void Dispose() => folder.Delete(recursive: true);

    [Fact]
    [Trait("Criteriu", "02.14-I4-A2")]
    public async Task The_credit_note_is_validated_with_fcn_and_the_anaf_messages_are_returned()
    {
        var tools = Tools();
        anaf.RespondJson("""{"stare":"nok","Messages":[{"message":"E: validari globale  eroare: [BR-RO-020] tip document"}],"trace_id":"x"}""");
        var rejected = await tools.ValidateAsync(EInvoiceStandard.Fcn, CreditNote, Ct);
        Assert.Equal(new[] { "E: validari globale  eroare: [BR-RO-020] tip document" }, rejected.Messages);
        Assert.False(rejected.IsValid);
        var call = Assert.Single(anaf.Requests);
        Assert.Equal((HttpMethod.Post, "https://webservicesp.anaf.ro/prod/FCTEL/rest/validare/FCN", CreditNote), (call.Method, call.Uri.ToString(), call.Body));

        anaf.RespondJson("""{"stare":"ok","trace_id":"y"}""");
        Assert.True((await tools.ValidateAsync(EInvoiceStandard.Fact1, "<Invoice/>", Ct)).IsValid);
        Assert.EndsWith("/validare/FACT1", anaf.Requests.Last().Uri.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_pdf_comes_from_transformare_and_errors_or_outages_are_reported()
    {
        var tools = Tools();
        anaf.Respond(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent("%PDF-1.7 test"u8.ToArray()) });
        Assert.Equal("%PDF-1.7 test"u8.ToArray(), await tools.ToPdfAsync(EInvoiceStandard.Fcn, CreditNote, validate: false, Ct));
        Assert.Equal("/prod/FCTEL/rest/transformare/FCN/DA", anaf.Requests.Last().Uri.AbsolutePath);

        anaf.RespondJson("""{"stare":"nok","Messages":[{"message":"E: eroare"}]}""");
        Assert.Equal(IntegrationsErrors.EInvoiceInvalid,
            (await Assert.ThrowsAsync<ErpException>(() => tools.ToPdfAsync(EInvoiceStandard.Fact1, "<Invoice/>", validate: true, Ct))).Code);

        anaf.Respond(_ => new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("<html/>") });
        var outage = await Assert.ThrowsAsync<ErpException>(() => tools.ValidateAsync(EInvoiceStandard.Fact1, "<Invoice/>", Ct));
        Assert.Equal((ErpErrorKind.Unavailable, IntegrationsErrors.AnafUnavailable), (outage.Kind, outage.Code));
    }

    [Fact]
    [Trait("Criteriu", "02.14-I4-A1")]
    public async Task Without_java_or_dukintegrator_the_validator_is_unavailable()
    {
        var unconfigured = new DukIntegratorValidator(new Settings(null, null), NullLogger<DukIntegratorValidator>.Instance);
        Assert.False(await unconfigured.IsConfiguredAsync(Ct));
        Assert.Equal(IDeclarationValidator.UnavailableCode,
            (await Assert.ThrowsAsync<ErpException>(() => unconfigured.ValidateAsync("D300", [1], new DateOnly(2026, 11, 30), Ct))).Code);

        // Java configurat, dar folderul fara DUKIntegrator.jar.
        var noJar = new DukIntegratorValidator(new Settings(FakeJava(), folder.FullName), NullLogger<DukIntegratorValidator>.Instance);
        Assert.False(await noJar.IsConfiguredAsync(Ct));
    }

    [Fact]
    [Trait("Criteriu", "02.14-I4-A1")]
    public async Task With_the_test_validator_the_errors_and_warnings_come_back_on_lines()
    {
        await File.WriteAllBytesAsync(Path.Combine(folder.FullName, DukIntegratorValidator.JarName), [], Ct);
        var validator = new DukIntegratorValidator(new Settings(FakeJava(), folder.FullName), NullLogger<DukIntegratorValidator>.Instance);
        Assert.True(await validator.IsConfiguredAsync(Ct));

        var invalid = await validator.ValidateAsync("D300", Encoding.UTF8.GetBytes("<declaratie300/>"), new DateOnly(2026, 11, 30), Ct);
        Assert.False(invalid.IsValid);
        Assert.Equal(["E: R1 eroare de test"], invalid.Errors);
        Assert.Equal(["A: atentionare de test"], invalid.Warnings);
        Assert.Equal(IntegrationsErrors.DeclarationInvalid,
            (await Assert.ThrowsAsync<ErpException>(() => validator.CreatePdfAsync("D300", Encoding.UTF8.GetBytes("<declaratie300/>"), default, Ct))).Code);

        var valid = await validator.ValidateAsync("D300", Encoding.UTF8.GetBytes("<declaratie300><ok/></declaratie300>"), new DateOnly(2026, 11, 30), Ct);
        Assert.Equal((true, 0, 0), (valid.IsValid, valid.Errors.Count, valid.Warnings.Count));
        Assert.Equal("%PDF-test", Encoding.ASCII.GetString(await validator.CreatePdfAsync("D300", Encoding.UTF8.GetBytes("<declaratie300><ok/></declaratie300>"),
            default, Ct)).Trim());

        // Codul formularului intra in linia de comanda: doar litere si cifre.
        await Assert.ThrowsAsync<ErpException>(() => validator.ValidateAsync("D300 & del", [1], default, Ct));
    }

    [Fact]
    public void The_result_file_ok_means_valid()
    {
        Assert.True(DukIntegratorValidator.Parse(["ok"]).IsValid);
        var parsed = DukIntegratorValidator.Parse(["W: atentie", "", "Eroare la R12"], ["A: din fisierul wrn", "ok"]);
        Assert.False(parsed.IsValid);
        Assert.Equal(["Eroare la R12"], parsed.Errors);
        Assert.Equal(["W: atentie", "A: din fisierul wrn"], parsed.Warnings);
    }

    private AnafXmlTools Tools() => new(new AnafHttp(new AnafHttpHandler(anaf)), AnafOptions.Default, NullLogger<AnafXmlTools>.Instance);

    /// <summary>
    /// „Java” de test: un script care primeste argumentele DUKIntegrator (-jar jar -v|-p tip xml rezultat optiune [zip pdf]) si scrie rezultatul: „ok”
    /// pentru un XML cu &lt;ok/&gt; (si PDF-ul la -p), altfel o eroare si o atentionare.
    /// </summary>
    private string FakeJava()
    {
        if (OperatingSystem.IsWindows())
        {
            var script = Path.Combine(folder.FullName, "java.cmd");
            File.WriteAllText(script, """
                @echo off
                set "RESULT=%~6"
                if "%RESULT:~0,1%"=="!" set "RESULT=%RESULT:~1%"
                findstr /c:"<ok/>" "%~5" >nul
                if errorlevel 1 (
                  > "%RESULT%" echo E: R1 eroare de test
                  >> "%RESULT%" echo A: atentionare de test
                ) else (
                  > "%RESULT%" echo ok
                  if "%~3"=="-p" > "%~9" echo %%PDF-test
                )
                """.Replace("\n", "\r\n", StringComparison.Ordinal));
            return script;
        }

        var sh = Path.Combine(folder.FullName, "java.sh");
        File.WriteAllText(sh, """
            #!/bin/sh
            RESULT="$6"
            case "$RESULT" in !*) RESULT="${RESULT#!}";; esac
            if grep -q "<ok/>" "$5"; then
              echo ok > "$RESULT"
              if [ "$3" = "-p" ]; then echo "%PDF-test" > "$9"; fi
            else
              printf 'E: R1 eroare de test\nA: atentionare de test\n' > "$RESULT"
            fi
            """);
        File.SetUnixFileMode(sh, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return sh;
    }

    private sealed class Settings(string? java, string? duk) : IIntegrationSettingsStore
    {
        public Task<IntegrationSettingsDto> GetAsync(CancellationToken ct) => Task.FromResult(new IntegrationSettingsDto(500, 14, 30, 24, java, duk, 30, [1]));

        public Task SaveAsync(SaveIntegrationSettings settings, int userId, CancellationToken ct) => throw new NotSupportedException();
    }
}
