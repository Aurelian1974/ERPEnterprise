using System.IO.Compression;
using System.Text;
using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.EInvoices;
using Erp.Sales.Contracts;

namespace Erp.Sales.Infrastructure.EInvoices;

// Raspunsurile e-Factura ale Integrarilor (02.14, 4.3 si 5): starea incercarii facturii, prin acelasi punct de intrare ca inregistrarea manuala
// (EInvoiceResponses). Doar documentele Vanzarilor; idempotente (acelasi raspuns de doua ori nu schimba nimic, sales.usp_EInvoice_SaveResponse).

/// <summary>EFacturaTrimisa: incercarea trece in „Trimisa” cu indexul de incarcare.</summary>
public sealed class SaveEInvoiceUploaded(IDbSession session, EInvoiceResponses responses) : IIntegrationEventHandler<EFacturaTrimisa>
{
    public Task HandleAsync(EFacturaTrimisa evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        return evt.SourceModule != SalesModule.Code ? Task.CompletedTask
            : responses.ApplyAsync(evt.SourceDocumentId, evt.SourceAttempt, SalesEInvoiceStatus.Sent, evt.UploadIndex, null, null, null, ct);
    }
}

/// <summary>EFacturaValidata: „Validata”, cu id-ul de descarcare si semnatura MF din ZIP-ul raspunsului atasata facturii.</summary>
public sealed class SaveEInvoiceValidated(IDbSession session, EInvoiceResponses responses, IAttachmentStore attachments) : IIntegrationEventHandler<EFacturaValidata>
{
    public async Task HandleAsync(EFacturaValidata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        if (evt.SourceModule != SalesModule.Code)
        {
            return;
        }

        var signature = await EInvoiceZip.SignatureAsync(attachments, evt.SignedZipAttachmentId, ct).ConfigureAwait(false);
        await responses.ApplyAsync(evt.SourceDocumentId, evt.SourceAttempt, SalesEInvoiceStatus.Valid, evt.UploadIndex, evt.DownloadId, null, signature, ct)
            .ConfigureAwait(false);
    }
}

/// <summary>EFacturaRespinsa: „Respinsa” cu mesajele ANAF (corectia si retrimiterea raman ale utilizatorului, V5 3.7).</summary>
public sealed class SaveEInvoiceRejected(IDbSession session, EInvoiceResponses responses) : IIntegrationEventHandler<EFacturaRespinsa>
{
    public Task HandleAsync(EFacturaRespinsa evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        return evt.SourceModule != SalesModule.Code ? Task.CompletedTask
            : responses.ApplyAsync(evt.SourceDocumentId, evt.SourceAttempt, SalesEInvoiceStatus.Rejected, evt.UploadIndex, null,
                evt.Messages.Count > 0 ? evt.Messages : ["ANAF a respins factura fără mesaj."], null, ct);
    }
}

/// <summary>EFacturaEroareTransmitere: „Eroare de transmitere” (starea 5); Integrarile reiau singure incarcarea pana la abandon.</summary>
public sealed class SaveEInvoiceTransmissionError(IDbSession session, EInvoiceResponses responses) : IIntegrationEventHandler<EFacturaEroareTransmitere>
{
    public Task HandleAsync(EFacturaEroareTransmitere evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        if (evt.SourceModule != SalesModule.Code)
        {
            return Task.CompletedTask;
        }

        var message = evt.Abandoned
            ? $"Transmiterea a fost abandonată după {evt.Attempts} încercări: {evt.Error} Verificați în SPV și retrimiteți sau înregistrați răspunsul."
            : $"Transmiterea către ANAF a eșuat ({evt.Error}); se reia automat.";
        return responses.ApplyAsync(evt.SourceDocumentId, evt.SourceAttempt, SalesEInvoiceStatus.TransmissionError, null, null, [message], null, ct);
    }
}

/// <summary>ZIP-ul raspunsului ANAF: factura trimisa (&lt;index&gt;.xml) si semnatura MF (semnatura_&lt;index&gt;.xml).</summary>
internal static class EInvoiceZip
{
    public static async Task<string?> SignatureAsync(IAttachmentStore attachments, int attachmentId, CancellationToken ct)
    {
        await using var stream = await attachments.OpenAsync(attachmentId, ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct).ConfigureAwait(false);
        buffer.Position = 0;
        using var zip = new ZipArchive(buffer, ZipArchiveMode.Read);
        var entry = zip.Entries.FirstOrDefault(e => e.Name.StartsWith("semnatura", StringComparison.OrdinalIgnoreCase)
            && e.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            return null;
        }

        await using var content = entry.Open();
        using var reader = new StreamReader(content, Encoding.UTF8);
        return await reader.ReadToEndAsync(ct).ConfigureAwait(false);
    }
}
