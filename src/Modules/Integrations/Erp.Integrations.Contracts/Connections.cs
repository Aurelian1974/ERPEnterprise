using Erp.Core.Contracts;

namespace Erp.Integrations.Contracts;

/// <summary>
/// Token-ul de reimprospatare al conexiunii ANAF expira curand sau a expirat (02.14, 4.8): administratorii trebuie sa reautorizeze aplicatia cu
/// certificatul SPV. Publicat la trecerea conexiunii in „Expira curand” sau „Expirata” (jobul intg-token-refresh sau reimprospatarea). Consumator: Notificarile.
/// </summary>
public sealed record ConexiuneAnafExpira(int ConnectionId, DateTime RefreshTokenExpiresAt) : IntegrationEvent;
