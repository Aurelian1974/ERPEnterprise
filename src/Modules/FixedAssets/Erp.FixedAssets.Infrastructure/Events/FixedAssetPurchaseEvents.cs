using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.FixedAssets.Application.Behaviors;
using Erp.FixedAssets.Application.Intakes;
using Erp.Purchasing.Contracts;

namespace Erp.FixedAssets.Infrastructure.Events;

/// <summary>Diferenta de pret NIR -> factura pe liniile de mijloc fix (DiferentaPretFactura, 02.15 M2 3.4): ajustarea fiselor (MFI-ADJ) sau a ciornelor lor.</summary>
public sealed class AdjustAssetsOnPriceDifference(AssetPriceAdjustment adjustment) : IIntegrationEventHandler<DiferentaPretFactura>
{
    public Task HandleAsync(DiferentaPretFactura evt, CancellationToken ct) => adjustment.ApplyAsync(evt, ct);
}

/// <summary>Generarea automata a fiselor din factura validata (FacturaFurnizorValidata; IntakeFromInvoiceMode 2 si 3, M1 3.11).</summary>
public sealed class GenerateIntakesOnInvoice(AutoIntakeGeneration generation) : IIntegrationEventHandler<FacturaFurnizorValidata>
{
    public Task HandleAsync(FacturaFurnizorValidata evt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return generation.RunAsync(FixedAssetBehaviors.SupplierInvoice, evt.InvoiceId, ct);
    }
}

/// <summary>Generarea automata a fiselor din NIR-ul validat cu linii de mijloc fix (ReceptieNIRValidata; IntakeFromInvoiceMode 2 si 3, M2.4b).</summary>
public sealed class GenerateIntakesOnReceipt(AutoIntakeGeneration generation) : IIntegrationEventHandler<ReceptieNIRValidata>
{
    public Task HandleAsync(ReceptieNIRValidata evt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return generation.RunAsync(FixedAssetBehaviors.GoodsReceipt, evt.ReceiptId, ct);
    }
}
