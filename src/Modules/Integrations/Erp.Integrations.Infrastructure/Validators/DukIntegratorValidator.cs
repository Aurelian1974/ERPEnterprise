using System.Diagnostics;
using System.Text;
using Erp.Core.Contracts;
using Erp.Integrations.Application;
using Erp.Integrations.Application.Settings;
using Erp.Integrations.Contracts;
using Microsoft.Extensions.Logging;

namespace Erp.Integrations.Infrastructure.Validators;

/// <summary>
/// DUKIntegrator pe serverul aplicatiei (02.14, 4.5; deciziile 7-8): Java si folderul <c>dist</c> (cu <c>DUKIntegrator.jar</c> si validatoarele
/// formularelor in <c>lib</c>) sunt setari ale instalarii. Modul linie de comanda din instructiunile ANAF (dist/doc/Instructiuni.txt):
/// <c>java -jar DUKIntegrator.jar -v tipDeclaratie fisierXML fisierRezultat optiuneValidare</c> si
/// <c>-p tipDeclaratie fisierXML fisierRezultat optiuneValidare fisierZIP fisierPDF</c> (fisierZIP 0 = fara ZIP atasat). Fisierul rezultat contine „ok”
/// sau erorile si atentionarile, cate una pe rand; prefixul „!” pastreaza atentionarile in fisierul „.wrn.” cand PDF-ul se creeaza.
/// Fiecare rulare are folderul ei temporar, sters la sfarsit; peste timpul maxim procesul se opreste.
/// </summary>
public sealed class DukIntegratorValidator(IIntegrationSettingsStore settings, ILogger<DukIntegratorValidator> log) : IDeclarationValidator
{
    public const string JarName = "DUKIntegrator.jar";

    public async Task<bool> IsConfiguredAsync(CancellationToken ct) => Configured(await settings.GetAsync(ct).ConfigureAwait(false)) is not null;

    public async Task<DeclarationValidation> ValidateAsync(string formCode, byte[] xml, DateOnly periodEnd, CancellationToken ct)
    {
        var run = await RunAsync("-v", formCode, xml, ct).ConfigureAwait(false);
        return run.Validation;
    }

    public async Task<byte[]> CreatePdfAsync(string formCode, byte[] xml, DateOnly periodEnd, CancellationToken ct)
    {
        var run = await RunAsync("-p", formCode, xml, ct).ConfigureAwait(false);
        if (!run.Validation.IsValid || run.Pdf is null)
        {
            throw new ErpException(ErpErrorKind.Validation, IntegrationsErrors.DeclarationInvalid,
                "DUKIntegrator nu a creat PDF-ul: " + string.Join(" ", run.Validation.Errors.DefaultIfEmpty("fișierul PDF lipsește.")));
        }

        return run.Pdf;
    }

    /// <summary>Randurile fisierului rezultat: „ok” (singur sau la sfarsit) = fara erori; randurile de atentionare incep cu „A:”/„W:” sau contin „atentionare”.</summary>
    public static DeclarationValidation Parse(IEnumerable<string> lines, IEnumerable<string>? warningLines = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var errors = new List<string>();
        var warnings = new List<string>();
        foreach (var line in lines.Select(l => l.Trim()).Where(l => l.Length > 0 && !string.Equals(l, "ok", StringComparison.OrdinalIgnoreCase)))
        {
            (IsWarning(line) ? warnings : errors).Add(line);
        }

        warnings.AddRange((warningLines ?? []).Select(l => l.Trim()).Where(l => l.Length > 0 && !string.Equals(l, "ok", StringComparison.OrdinalIgnoreCase)));
        return new DeclarationValidation(errors.Count == 0, errors, warnings);
    }

    private static bool IsWarning(string line) =>
        line.StartsWith("A:", StringComparison.OrdinalIgnoreCase) || line.StartsWith("W:", StringComparison.OrdinalIgnoreCase)
        || line.Contains("atentionare", StringComparison.OrdinalIgnoreCase) || line.Contains("atenționare", StringComparison.OrdinalIgnoreCase);

    private static (string Java, string Jar, string Folder, TimeSpan Timeout)? Configured(IntegrationSettingsDto s)
    {
        if (string.IsNullOrWhiteSpace(s.JavaPath) || string.IsNullOrWhiteSpace(s.DukIntegratorFolder) || !File.Exists(s.JavaPath))
        {
            return null;
        }

        var jar = Path.Combine(s.DukIntegratorFolder, JarName);
        return File.Exists(jar) ? (s.JavaPath, jar, s.DukIntegratorFolder, TimeSpan.FromSeconds(s.DukTimeoutSeconds)) : null;
    }

    private async Task<(DeclarationValidation Validation, byte[]? Pdf)> RunAsync(string option, string formCode, byte[] xml, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (string.IsNullOrWhiteSpace(formCode) || !formCode.All(char.IsAsciiLetterOrDigit))
        {
            throw new ErpException(ErpErrorKind.Validation, IntegrationsErrors.DeclarationInvalid, "Tipul declarației nu este valid.");
        }

        var config = Configured(await settings.GetAsync(ct).ConfigureAwait(false)) ?? throw Unavailable(
            "Validatorul ANAF (DUKIntegrator) nu este configurat pe server: completați calea Java și folderul DUKIntegrator în Configurare › Integrări ANAF.");
        var work = Directory.CreateTempSubdirectory("erp-duk-");
        try
        {
            var input = Path.Combine(work.FullName, $"{formCode}.xml");
            var result = Path.Combine(work.FullName, $"{formCode}.err.txt");
            var pdf = Path.Combine(work.FullName, $"{formCode}.pdf");
            await File.WriteAllBytesAsync(input, xml, ct).ConfigureAwait(false);
            var arguments = option == "-p"
                ? new[] { "-jar", config.Jar, option, formCode, input, "!" + result, "0", "0", pdf }
                : new[] { "-jar", config.Jar, option, formCode, input, result, "0" };
            var exit = await StartAsync(config.Java, config.Folder, arguments, config.Timeout, ct).ConfigureAwait(false);
            if (!File.Exists(result))
            {
                log.LogWarning("DUKIntegrator ({Form}) s-a oprit cu codul {Exit} fără fișierul de rezultat.", formCode, exit);
                throw Unavailable($"DUKIntegrator nu a produs rezultatul validării (cod {exit}). Verificați versiunea Java și validatorul formularului {formCode}.");
            }

            var warningsFile = result.Replace(".err.", ".wrn.", StringComparison.Ordinal);
            var validation = Parse(await File.ReadAllLinesAsync(result, Encoding.UTF8, ct).ConfigureAwait(false),
                File.Exists(warningsFile) ? await File.ReadAllLinesAsync(warningsFile, Encoding.UTF8, ct).ConfigureAwait(false) : null);
            return (validation, option == "-p" && validation.IsValid && File.Exists(pdf) ? await File.ReadAllBytesAsync(pdf, ct).ConfigureAwait(false) : null);
        }
        finally
        {
            try
            {
                work.Delete(recursive: true);
            }
            catch (IOException ex)
            {
                log.LogWarning(ex, "Folderul temporar DUKIntegrator {Folder} nu s-a putut șterge.", work.FullName);
            }
        }
    }

    private async Task<int> StartAsync(string java, string folder, IEnumerable<string> arguments, TimeSpan timeout, CancellationToken ct)
    {
        var start = new ProcessStartInfo(java)
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            log.LogWarning(ex, "Java ({Java}) nu a pornit.", java);
            throw Unavailable("Java nu poate fi pornit de pe calea configurată în Configurare › Integrări ANAF.");
        }

        // Iesirile se golesc ca procesul sa nu se blocheze pe un buffer plin; nu se pastreaza (pot contine date din declaratie).
        var output = process.StandardOutput.ReadToEndAsync(ct);
        var error = process.StandardError.ReadToEndAsync(ct);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            await Task.WhenAll(output, error).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            if (ct.IsCancellationRequested)
            {
                throw;
            }

            throw Unavailable($"DUKIntegrator nu a terminat în {timeout.TotalSeconds:0} de secunde; validarea a fost oprită.");
        }

        return process.ExitCode;
    }

    private static ErpException Unavailable(string message) => new(ErpErrorKind.Unavailable, IntegrationsErrors.DeclarationValidatorUnavailable, message);
}
