using Erp.Core.Contracts;
using Erp.Sales.Application.Orders;
using Erp.Sales.Contracts;
using FluentValidation;
using MediatR;

namespace Erp.Sales.Application.Invoices;

// Emiterea facturii FV-MF cu dreptul ingust Sales.Invoice.AssetSale (02.15 M5, Precizare D3; plan 5.1, D3): contabilul de mijloace fixe intocmeste,
// valideaza si sterge numai facturile de vanzare a mijloacelor fixe, fara drepturile facturilor Vanzarilor (Sales.Invoice.View/Edit/Validate). Comenzile
// de mai jos trec prin pipeline-ul comun (licenta, dreptul ingust, validare, tranzactie, audit) si refolosesc handler-ele facturii, apelate direct, dupa
// ce verifica tranzactia FV-MF (comportamentul Invoice.AssetSale). Liniile cer in continuare dreptul Sales.Invoice.AssetLine (AssetSaleInvoicing).

/// <summary>Facturile FV-MF (lista pentru dreptul ingust), cu aceleasi filtre ca lista facturilor.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceAssetSale)]
public sealed record GetAssetSaleInvoices(SalesInvoiceStatus? Status = null, int? PartnerId = null, string? Search = null, DateOnly? From = null,
    DateOnly? To = null) : IQuery<IReadOnlyList<SalesInvoiceRow>>;

/// <summary>Factura FV-MF (fisa pentru dreptul ingust); alta factura raspunde 404.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceAssetSale)]
public sealed record GetAssetSaleInvoice(long Id) : IQuery<SalesInvoiceDetail>;

/// <summary>PDF-ul facturii FV-MF.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceAssetSale)]
public sealed record GetAssetSaleInvoicePdf(long Id) : IQuery<SalesOrderPdf>;

/// <summary>Ciorna facturii FV-MF (ca SaveInvoice, numai pe o tranzactie FV-MF).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceAssetSale)]
[Audited("Sales.Invoice.Save")]
public sealed record SaveAssetSaleInvoice(SaveInvoice Invoice) : ICommand<SalesDocumentSaved>;

/// <summary>Validarea facturii FV-MF (ca ValidateInvoice: numarul fiscal, iesirea IMF-VZ, coada e-Factura, FacturaEmisa).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceAssetSale)]
[Audited("Sales.Invoice.Validate")]
public sealed record ValidateAssetSaleInvoice(long Id, byte[] RowVersion) : ICommand<InvoiceState>;

/// <summary>Stergerea ciornei FV-MF (elibereaza fisele).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceAssetSale)]
[Audited("Sales.Invoice.Delete")]
public sealed record DeleteAssetSaleInvoice(long Id, byte[] RowVersion) : ICommand<bool>;

public sealed class SaveAssetSaleInvoiceValidator : AbstractValidator<SaveAssetSaleInvoice>
{
    public SaveAssetSaleInvoiceValidator()
    {
        RuleFor(x => x.Invoice).NotNull().SetValidator(new SaveInvoiceValidator());
    }
}

/// <summary>Verificarea comuna: factura sau tranzactia aleasa este FV-MF.</summary>
public sealed class AssetSaleScope(IInvoiceStore store, ITransactionTypeService transactions, ICurrentContext context, TimeProvider time)
{
    public async Task EnsureInvoiceAsync(long id, CancellationToken ct)
    {
        var invoice = await store.GetAsync(context.CompanyId, id, context.UserId, SalesDays.Today(time), ct).ConfigureAwait(false);
        if (invoice is null || !AssetSaleInvoicing.IsAssetSale(invoice.Header.Behavior))
        {
            throw InvoiceErrors.NotFound();
        }
    }

    /// <summary>Tranzactia ciornei noi: cea aleasa, daca e FV-MF, altfel refuzul; fara alegere, tranzactia FV-MF implicita a utilizatorului.</summary>
    public async Task<int> TransactionAsync(int? transactionTypeId, CancellationToken ct)
    {
        if (transactionTypeId is { } id)
        {
            return AssetSaleInvoicing.IsAssetSale((await transactions.GetForCompanyAsync(id, context.CompanyId, ct).ConfigureAwait(false)).Behavior) ? id : throw NotAssetSale();
        }

        return (await VisibleAsync(ct).ConfigureAwait(false)).OrderByDescending(t => t.IsDefault).Select(t => (int?)t.Id).FirstOrDefault()
            ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_NO_ACTIVE_TRANSACTION", "Nu aveți o tranzacție activă pentru acest tip de factură.");
    }

    public async Task<IReadOnlySet<string>> CodesAsync(CancellationToken ct) =>
        (await VisibleAsync(ct).ConfigureAwait(false)).Select(t => t.Code).ToHashSet(StringComparer.Ordinal);

    private async Task<IEnumerable<TransactionTypeDto>> VisibleAsync(CancellationToken ct) =>
        (await transactions.ListForUserAsync(context.CompanyId, SalesDocumentTypes.Invoice, ct).ConfigureAwait(false))
            .Where(t => AssetSaleInvoicing.IsAssetSale(t.Behavior));

    public static ErpException NotAssetSale() => new(ErpErrorKind.Forbidden, "SALES_INV_ASSET_SALE_ONLY",
        "Dreptul de emitere a facturii de vânzare a mijloacelor fixe acoperă numai tranzacția FV-MF.");
}

internal sealed class GetAssetSaleInvoicesHandler(IRequestHandler<GetInvoices, IReadOnlyList<SalesInvoiceRow>> inner, AssetSaleScope scope)
    : IQueryHandler<GetAssetSaleInvoices, IReadOnlyList<SalesInvoiceRow>>
{
    public async Task<IReadOnlyList<SalesInvoiceRow>> Handle(GetAssetSaleInvoices request, CancellationToken cancellationToken)
    {
        var codes = await scope.CodesAsync(cancellationToken).ConfigureAwait(false);
        if (codes.Count == 0)
        {
            return [];
        }

        var rows = await inner.Handle(new GetInvoices(request.Status, request.PartnerId, request.Search, request.From, request.To, Credit: false),
            cancellationToken).ConfigureAwait(false);
        return [.. rows.Where(r => codes.Contains(r.TransactionCode))];
    }
}

internal sealed class GetAssetSaleInvoiceHandler(IRequestHandler<GetInvoice, SalesInvoiceDetail> inner, AssetSaleScope scope)
    : IQueryHandler<GetAssetSaleInvoice, SalesInvoiceDetail>
{
    public async Task<SalesInvoiceDetail> Handle(GetAssetSaleInvoice request, CancellationToken cancellationToken)
    {
        await scope.EnsureInvoiceAsync(request.Id, cancellationToken).ConfigureAwait(false);
        return await inner.Handle(new GetInvoice(request.Id), cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class GetAssetSaleInvoicePdfHandler(IRequestHandler<GetInvoicePdf, SalesOrderPdf> inner, AssetSaleScope scope)
    : IQueryHandler<GetAssetSaleInvoicePdf, SalesOrderPdf>
{
    public async Task<SalesOrderPdf> Handle(GetAssetSaleInvoicePdf request, CancellationToken cancellationToken)
    {
        await scope.EnsureInvoiceAsync(request.Id, cancellationToken).ConfigureAwait(false);
        return await inner.Handle(new GetInvoicePdf(request.Id), cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class SaveAssetSaleInvoiceHandler(IRequestHandler<SaveInvoice, SalesDocumentSaved> inner, AssetSaleScope scope)
    : ICommandHandler<SaveAssetSaleInvoice, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(SaveAssetSaleInvoice request, CancellationToken cancellationToken)
    {
        var invoice = request.Invoice;
        if (invoice.Id is { } id)
        {
            await scope.EnsureInvoiceAsync(id, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            invoice = invoice with { TransactionTypeId = await scope.TransactionAsync(invoice.TransactionTypeId, cancellationToken).ConfigureAwait(false) };
        }

        return await inner.Handle(invoice, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class ValidateAssetSaleInvoiceHandler(IRequestHandler<ValidateInvoice, InvoiceState> inner, AssetSaleScope scope)
    : ICommandHandler<ValidateAssetSaleInvoice, InvoiceState>
{
    public async Task<InvoiceState> Handle(ValidateAssetSaleInvoice request, CancellationToken cancellationToken)
    {
        await scope.EnsureInvoiceAsync(request.Id, cancellationToken).ConfigureAwait(false);
        return await inner.Handle(new ValidateInvoice(request.Id, request.RowVersion), cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class DeleteAssetSaleInvoiceHandler(IRequestHandler<DeleteInvoice, bool> inner, AssetSaleScope scope)
    : ICommandHandler<DeleteAssetSaleInvoice, bool>
{
    public async Task<bool> Handle(DeleteAssetSaleInvoice request, CancellationToken cancellationToken)
    {
        await scope.EnsureInvoiceAsync(request.Id, cancellationToken).ConfigureAwait(false);
        return await inner.Handle(new DeleteInvoice(request.Id, request.RowVersion), cancellationToken).ConfigureAwait(false);
    }
}
