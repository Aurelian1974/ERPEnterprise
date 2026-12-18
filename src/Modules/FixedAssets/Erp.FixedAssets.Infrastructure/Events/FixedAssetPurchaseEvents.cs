using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.FixedAssets.Application.Behaviors;
using Erp.FixedAssets.Application.Intakes;
using Erp.Purchasing.Contracts;

namespace Erp.FixedAssets.Infrastructure.Events;

/// <summary>Diferenta de pret NIR -> factura pe liniile de mijloc fix (DiferentaPretFactura, 02.15 M2 3.4): ajustarea fiselor (MFI-ADJ) sau a ciornelor lor.</summary>
public sealed class AdjustAssetsOnPriceDifference(IDbSession session, AssetPriceAdjustment adjustment) : IIntegrationEventHandler<DiferentaPretFactura>
{
    public Task HandleAsync(DiferentaPretFactura evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return adjustment.ApplyAsync(evt, ct);
    }
}

/// <summary>
/// Factura validata (FacturaFurnizorValidata): intai legarea facturii de grup de MFI-GRP (M5.8), ca liniile ei sa nu mai fie generate, apoi generarea automata a
/// fiselor (IntakeFromInvoiceMode 2 si 3, M1 3.11).
/// </summary>
public sealed class GenerateIntakesOnInvoice(IDbSession session, GroupInvoiceMatching matching, AutoIntakeGeneration generation) : IIntegrationEventHandler<FacturaFurnizorValidata>
{
    public async Task HandleAsync(FacturaFurnizorValidata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        await matching.OnInvoiceValidatedAsync(evt.InvoiceId, ct).ConfigureAwait(false);
        await generation.RunAsync(FixedAssetBehaviors.SupplierInvoice, evt.InvoiceId, ct).ConfigureAwait(false);
    }
}

/// <summary>Generarea automata a fiselor din NIR-ul validat cu linii de mijloc fix (ReceptieNIRValidata; IntakeFromInvoiceMode 2 si 3, M2.4b).</summary>
public sealed class GenerateIntakesOnReceipt(IDbSession session, AutoIntakeGeneration generation) : IIntegrationEventHandler<ReceptieNIRValidata>
{
    public Task HandleAsync(ReceptieNIRValidata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        return generation.RunAsync(FixedAssetBehaviors.GoodsReceipt, evt.ReceiptId, ct);
    }
}
