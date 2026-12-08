using System.Text;
using Erp.Core.Contracts;
using Erp.Integrations.Contracts;
using MediatR;

namespace Erp.Finance.Application.Declarations;

// C4 3.3, 4.1 pasul 4 si 02.14 4.5 (Integrari I4): XML-ul generat al declaratiei se valideaza cu validatorul oficial ANAF (DUKIntegrator) rulat de
// Integrari pe serverul aplicatiei; raportul validatorului (fisierul 2) si, fara erori, PDF-ul cu XML-ul atasat (fisierul 3) se pastreaza la declaratie.
// Validatorul nu poate fi rulat (Java sau DUKIntegrator neconfigurate): 51953.

/// <summary>Rezultatul validarii declaratiei: erorile si atentionarile pe randuri, fisierele pastrate.</summary>
public sealed record TaxReturnValidationDto(bool IsValid, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings, bool PdfCreated);

/// <summary>Valideaza XML-ul generat cu DUKIntegrator si pastreaza raportul si PDF-ul (C4 3.3). Interogare: procesul extern ruleaza fara tranzactie.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxGenerate)]
public sealed record ValidateTaxReturn(int Id) : IQuery<TaxReturnValidationDto>;

/// <summary>Pastreaza raportul validatorului si PDF-ul declaratiei (fisierele 2 si 3, inlocuite la o noua validare).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxGenerate)]
[Audited("Fin.Tax.Validate")]
public sealed record SaveTaxReturnValidation(int Id, string FormCode, string Report, byte[]? Pdf) : ICommand<bool>;

public static class TaxValidationErrors
{
    /// <summary>51953: DUKIntegrator nu poate fi rulat (C4, 9).</summary>
    public const string ValidatorUnavailable = "FIN_ANAF_VALIDATOR_UNAVAILABLE";

    public const string NotGenerated = "FIN_TAX_RETURN_NOT_GENERATED";

    public static ErpException Unavailable(string? detail = null) => new(ErpErrorKind.Unavailable, ValidatorUnavailable,
        "Validatorul ANAF (DUKIntegrator) nu poate fi rulat pe server" + (detail is null ? "." : $": {detail}"));
}

internal sealed class ValidateTaxReturnHandler(ITaxReturnStore store, IDeclarationValidator validator, ISender sender, ICurrentContext context)
    : IQueryHandler<ValidateTaxReturn, TaxReturnValidationDto>
{
    public async Task<TaxReturnValidationDto> Handle(ValidateTaxReturn request, CancellationToken cancellationToken)
    {
        var taxReturn = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "FIN_TAX_RETURN_NOT_FOUND", "Declarația nu există.");
        var xmlFiles = taxReturn.Files.Where(f => f.Kind == 1 && f.FileName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f.Id).ToList();
        if (taxReturn.Status < 3 || xmlFiles.Count == 0)
        {
            throw new ErpException(ErpErrorKind.Conflict, TaxValidationErrors.NotGenerated,
                "Validarea ANAF se face pe XML-ul generat: generați întâi declarația (formularele fără generator XML nu se pot valida).");
        }

        if (!await validator.IsConfiguredAsync(cancellationToken).ConfigureAwait(false))
        {
            throw TaxValidationErrors.Unavailable("calea Java sau folderul DUKIntegrator nu sunt configurate (Configurare › Integrări ANAF)");
        }

        // Fiecare fisier XML (segmentele D406) se valideaza; PDF-ul se face doar pentru o declaratie dintr-un singur fisier, fara erori.
        var errors = new List<string>();
        var warnings = new List<string>();
        var report = new StringBuilder();
        byte[]? pdf = null;
        try
        {
            foreach (var file in xmlFiles)
            {
                var content = await store.GetFileAsync(context.CompanyId, file.Id, cancellationToken).ConfigureAwait(false)
                    ?? throw new ErpException(ErpErrorKind.NotFound, "FIN_TAX_RETURN_NOT_FOUND", "Fișierul declarației nu există.");
                var result = await validator.ValidateAsync(taxReturn.FormCode, content.Content, taxReturn.PeriodTo, cancellationToken).ConfigureAwait(false);
                var prefix = xmlFiles.Count > 1 ? $"{file.FileName}: " : string.Empty;
                errors.AddRange(result.Errors.Select(e => prefix + e));
                warnings.AddRange(result.Warnings.Select(w => prefix + w));
                report.AppendLine(file.FileName).AppendLine(result.IsValid && result.Warnings.Count == 0 ? "ok" : string.Join(Environment.NewLine,
                    result.Errors.Concat(result.Warnings))).AppendLine();
                if (result.IsValid && xmlFiles.Count == 1)
                {
                    pdf = await validator.CreatePdfAsync(taxReturn.FormCode, content.Content, taxReturn.PeriodTo, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (ErpException ex) when (ex.Code == IDeclarationValidator.UnavailableCode)
        {
            throw TaxValidationErrors.Unavailable(ex.Message);
        }

        await sender.Send(new SaveTaxReturnValidation(request.Id, taxReturn.FormCode, report.ToString(), pdf), cancellationToken).ConfigureAwait(false);
        return new TaxReturnValidationDto(errors.Count == 0, errors, warnings, pdf is not null);
    }
}

internal sealed class SaveTaxReturnValidationHandler(ITaxReturnStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveTaxReturnValidation, bool>
{
    public async Task<bool> Handle(SaveTaxReturnValidation request, CancellationToken cancellationToken)
    {
        await store.SaveFileAsync(context.CompanyId, request.Id, 2, $"{request.FormCode}_raport_validare.txt", Encoding.UTF8.GetBytes(request.Report), context.UserId,
            cancellationToken).ConfigureAwait(false);
        if (request.Pdf is not null)
        {
            await store.SaveFileAsync(context.CompanyId, request.Id, 3, $"{request.FormCode}.pdf", request.Pdf, context.UserId, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Fin.TaxReturn", request.Id, new { Validated = true, Pdf = request.Pdf is not null });
        return true;
    }
}
