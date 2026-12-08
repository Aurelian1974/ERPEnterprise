using Erp.Integrations.Contracts;

namespace Erp.Finance.Infrastructure.Declarations;

/// <summary>
/// Validatorul declaratiilor fara modulul Integrari (02.14, 4.5): neconfigurat, deci validarea raspunde 51953. Integrarile il inlocuiesc cu
/// DUKIntegrator (AddScoped dupa acest TryAddScoped).
/// </summary>
public sealed class UnavailableDeclarationValidator : IDeclarationValidator
{
    public Task<bool> IsConfiguredAsync(CancellationToken ct) => Task.FromResult(false);

    public Task<DeclarationValidation> ValidateAsync(string formCode, byte[] xml, DateOnly periodEnd, CancellationToken ct) => throw Unavailable();

    public Task<byte[]> CreatePdfAsync(string formCode, byte[] xml, DateOnly periodEnd, CancellationToken ct) => throw Unavailable();

    private static Erp.Core.Contracts.ErpException Unavailable() =>
        new(Erp.Core.Contracts.ErpErrorKind.Unavailable, IDeclarationValidator.UnavailableCode, "Modulul Integrări ANAF nu este instalat.");
}
