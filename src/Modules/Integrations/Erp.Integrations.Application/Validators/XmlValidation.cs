using Erp.Core.Contracts;
using Erp.Integrations.Application.Inbox;
using Erp.Integrations.Contracts;
using FluentValidation;

namespace Erp.Integrations.Application.Validators;

// Integrari I4 (02.14, 4.5, 11): ecranul i4-01 „Validare XML”: validarea ANAF a unui XML e-Factura incarcat (FACT1 factura, FCN nota de credit) si
// PDF-ul lui. Interogari: apelul ANAF e sincron si nu scrie nimic.

/// <summary>Valideaza la ANAF un XML e-Factura (i4-01).</summary>
[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.ValidatorUse)]
public sealed record ValidateEInvoiceXml(EInvoiceStandard Standard, string Xml) : IQuery<EInvoiceValidation>;

/// <summary>PDF-ul ANAF al unui XML e-Factura (i4-01); <c>Validate</c> false = fara validare, doar pentru afisare.</summary>
[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.ValidatorUse)]
public sealed record GetEInvoiceXmlPdf(EInvoiceStandard Standard, string Xml, bool Validate) : IQuery<AnafFile>;

/// <summary>Limita ANAF pentru un fisier e-Factura: 10 MB.</summary>
public static class XmlValidationRules
{
    public const int MaxLength = 10 * 1024 * 1024;
}

public sealed class ValidateEInvoiceXmlValidator : AbstractValidator<ValidateEInvoiceXml>
{
    public ValidateEInvoiceXmlValidator()
    {
        RuleFor(x => x.Standard).IsInEnum();
        RuleFor(x => x.Xml).NotEmpty().WithMessage("Încărcați fișierul XML.").MaximumLength(XmlValidationRules.MaxLength)
            .WithMessage("Fișierul depășește limita ANAF de 10 MB.");
    }
}

public sealed class GetEInvoiceXmlPdfValidator : AbstractValidator<GetEInvoiceXmlPdf>
{
    public GetEInvoiceXmlPdfValidator()
    {
        RuleFor(x => x.Standard).IsInEnum();
        RuleFor(x => x.Xml).NotEmpty().WithMessage("Încărcați fișierul XML.").MaximumLength(XmlValidationRules.MaxLength)
            .WithMessage("Fișierul depășește limita ANAF de 10 MB.");
    }
}

internal sealed class ValidateEInvoiceXmlHandler(IEInvoiceXmlTools tools) : IQueryHandler<ValidateEInvoiceXml, EInvoiceValidation>
{
    public Task<EInvoiceValidation> Handle(ValidateEInvoiceXml request, CancellationToken cancellationToken) =>
        tools.ValidateAsync(request.Standard, request.Xml, cancellationToken);
}

internal sealed class GetEInvoiceXmlPdfHandler(IEInvoiceXmlTools tools) : IQueryHandler<GetEInvoiceXmlPdf, AnafFile>
{
    public async Task<AnafFile> Handle(GetEInvoiceXmlPdf request, CancellationToken cancellationToken)
    {
        var pdf = await tools.ToPdfAsync(request.Standard, request.Xml, request.Validate, cancellationToken).ConfigureAwait(false);
        return new AnafFile(request.Validate ? "factura.pdf" : "factura-nevalidata.pdf", "application/pdf", pdf);
    }
}
