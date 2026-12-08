using Erp.Core.Contracts;

namespace Erp.Integrations.Contracts;

/// <summary>
/// Token-ul de reimprospatare al conexiunii ANAF expira curand sau a expirat (02.14, 4.8): administratorii trebuie sa reautorizeze aplicatia cu
/// certificatul SPV. Publicat la trecerea conexiunii in „Expira curand” sau „Expirata” (jobul intg-token-refresh sau reimprospatarea). Consumator: Notificarile.
/// </summary>
public sealed record ConexiuneAnafExpira(int ConnectionId, DateTime RefreshTokenExpiresAt) : IntegrationEvent;

/// <summary>
/// O factura primita in SPV a fost descarcata (02.14, 4.4 pasul 3; decizia 5): ZIP-ul (factura si semnatura MF) e atasamentul mesajului. Consumator:
/// Achizitiile, care o pun in inbox (A5) prin aceeasi prelucrare ca incarcarea manuala; idempotent pe AnafId.
/// </summary>
public sealed record FacturaDescarcataSPV(long AnafId, long? UploadIndex, string IssuerCif, int ZipAttachmentId, DateTime CreatedAtAnaf) : IntegrationEvent;

/// <summary>Un mesaj al cumparatorului catre emitent (tipul R) a fost descarcat (02.14, 4.4). Consumator: Vanzarile (notificare).</summary>
public sealed record MesajCumparatorSPV(long AnafId, long? UploadIndex, int ZipAttachmentId) : IntegrationEvent;
