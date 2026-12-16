namespace Erp.Sales.Contracts;

// Contractele V1.3 (02.03, V1 4.3, 3.7, 5.1): expunerea si verificarea creditului, deblocarile unice, vizibilitatea pe portofoliu.

/// <summary>Rezultatul verificarii creditului: trece, trece cu avertizare sau se opreste (CreditHold la comanda, refuz la livrare).</summary>
public enum CreditCheckOutcome : byte
{
    Passed = 0,
    Warning = 1,
    Hold = 2,
}

/// <summary>Starea unei deblocari unice.</summary>
public enum CreditReleaseState : byte
{
    Open = 1,
    Consumed = 2,
    Revoked = 3,
    Expired = 4,
}

/// <summary>
/// Expunerea clientului in lei la momentul verificarii (V1 4.3): soldul de incasat din F3 (facturi deschise minus incasari nealocate), avizele
/// nefacturate, restul comenzilor confirmate (daca setarea o cere) si partea documentului curent care nu e deja inclusa.
/// </summary>
public sealed record CreditExposure(int PartnerId, decimal BalanceRon, decimal OverdueRon, int MaxOverdueDays, decimal UninvoicedDeliveriesRon,
    decimal OpenOrdersRon, decimal CurrentDocumentRon, decimal TotalRon, decimal? CreditLimitAmount, CreditCheckMode Mode, short OverdueBlockDays,
    bool IsBlocked, string? BlockReason)
{
    /// <summary>Cat la suta din limita e folosit, rotunjit la intreg; null fara limita.</summary>
    public decimal? ExposurePct =>
        CreditLimitAmount is { } limit && limit > 0m ? decimal.Round(TotalRon / limit * 100m, 0, MidpointRounding.AwayFromZero) : null;
}

/// <summary>
/// O verificare de credit: punctul (confirmarea comenzii, dispozitia, livrarea), valoarea documentului in lei cu TVA si daca ea e deja in expunere
/// (avizul din comanda confirmata). Cu ConsumeRelease, deblocarea care acopera documentul se consuma in tranzactia lui.
/// </summary>
public sealed record CreditCheckRequest(int PartnerId, CreditCheckPoint Point, decimal DocumentAmountRon, bool AmountAlreadyInExposure, string DocumentType,
    long DocumentId, bool ConsumeRelease);

/// <summary>Rezultatul verificarii: motivele (texte pentru utilizator), codul erorii la oprire (52004–52006) si deblocarea folosita.</summary>
public sealed record CreditCheckResult(CreditCheckOutcome Outcome, CreditExposure Exposure, IReadOnlyList<string> Reasons, string? ErrorCode, long? ReleaseId);

/// <summary>Verificarea creditului, ceruta de comenzi (V3), dispozitii si avize (V4) si facturile cu livrare (V5), in tranzactia documentului.</summary>
public interface ICreditCheck
{
    Task<CreditExposure> GetExposureAsync(int companyId, int partnerId, decimal currentDocumentRon, CancellationToken ct);

    Task<CreditCheckResult> CheckAsync(int companyId, CreditCheckRequest request, CancellationToken ct);
}

/// <summary>O deblocare unica acordata sau consumata (V1 5.1). Consumatori: Raportare (jurnalul de exceptii, V7).</summary>
public sealed record DeblocareCreditAcordata(int PartnerId, string? DocumentRef, decimal Amount, DateTime ValidUntil, string ReasonCode, int GrantedBy, bool Consumed)
    : Erp.Core.Contracts.IntegrationEvent;
