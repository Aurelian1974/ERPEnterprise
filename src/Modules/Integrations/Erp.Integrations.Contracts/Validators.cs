namespace Erp.Integrations.Contracts;

/// <summary>Standardul validatorului ANAF e-Factura (02.14, 4.5): FACT1 factura UBL/CII, FCN nota de credit UBL 381 (CreditNote).</summary>
public enum EInvoiceStandard : byte
{
    Fact1 = 1,
    Fcn = 2,
}

/// <summary>Rezultatul validarii ANAF: valid sau mesajele de eroare, asa cum le intoarce serviciul.</summary>
public sealed record EInvoiceValidation(bool IsValid, IReadOnlyList<string> Messages);

/// <summary>
/// Serviciile publice ANAF pentru XML-ul e-Factura (02.14, 4.5; I4): validarea si PDF-ul, sincron. Se apeleaza doar din interogari sau actiuni fara
/// tranzactie de scriere (previzualizare, „Valideaza la ANAF”), niciodata in validarea documentului. Indisponibil: ErpException Unavailable.
/// </summary>
public interface IEInvoiceXmlTools
{
    Task<EInvoiceValidation> ValidateAsync(EInvoiceStandard standard, string xml, CancellationToken ct);

    /// <summary>PDF-ul facturii (transformare); <paramref name="validate"/> false = fara validare (doar pentru afisare, cu avertismentul ANAF).</summary>
    Task<byte[]> ToPdfAsync(EInvoiceStandard standard, string xml, bool validate, CancellationToken ct);
}

/// <summary>Rezultatul DUKIntegrator: valid (fara erori) si mesajele pe randuri, erorile si atentionarile separat.</summary>
public sealed record DeclarationValidation(bool IsValid, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings);

/// <summary>
/// Validatorul oficial al declaratiilor (DUKIntegrator, 02.14 4.5; I4), rulat pe serverul aplicatiei cu Java si folderul configurate in setarile
/// Integrarilor. Neconfigurat sau imposibil de rulat: ErpException Unavailable cu <see cref="UnavailableCode"/> (Finantele raspund 51953).
/// </summary>
public interface IDeclarationValidator
{
    /// <summary>Codul erorii cand validatorul nu poate fi rulat (55301 intern).</summary>
    public const string UnavailableCode = "INTG_DECLARATION_VALIDATOR_UNAVAILABLE";

    /// <summary>Java si DUKIntegrator sunt configurate si exista pe server (setarile se citesc din baza, de aceea asincron).</summary>
    Task<bool> IsConfiguredAsync(CancellationToken ct);

    /// <summary>Validarea XML-ului formularului (<c>-v</c>); <paramref name="formCode"/> e tipul declaratiei DUKIntegrator (de exemplu D300).</summary>
    Task<DeclarationValidation> ValidateAsync(string formCode, byte[] xml, DateOnly periodEnd, CancellationToken ct);

    /// <summary>Validarea si PDF-ul cu XML-ul atasat (<c>-p</c>); un XML cu erori nu produce PDF (ErpException Validation cu erorile).</summary>
    Task<byte[]> CreatePdfAsync(string formCode, byte[] xml, DateOnly periodEnd, CancellationToken ct);
}
