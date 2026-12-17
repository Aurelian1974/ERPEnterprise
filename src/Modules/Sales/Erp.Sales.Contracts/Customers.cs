namespace Erp.Sales.Contracts;

// Contractele V1.2 (02.03, V1 3.4–3.7, 4.4, 5.1): agentii, conditiile clientului, catalogul clientului si potrivirea liniilor primite.

/// <summary>Felul agentului (V1 3.7).</summary>
public enum AgentKind : byte
{
    Field = 1,
    KeyAccount = 2,
    Telesales = 3,
    External = 4,
}

/// <summary>De unde vine un rand din catalogul clientului (V1 3.6).</summary>
public enum CustomerItemSource : byte
{
    Manual = 1,
    Import = 2,
    Learned = 3,
}

/// <summary>Increderea potrivirii unei linii primite (V1 4.4): sigura se aplica, probabila doar se propune.</summary>
public enum CustomerMatchConfidence : byte
{
    None = 0,
    Probable = 1,
    Certain = 2,
}

/// <summary>Pasul care a gasit varianta (V1 4.4), afisat langa linie.</summary>
public enum CustomerMatchStep : byte
{
    OurCode = 1,
    Gtin = 2,
    CustomerCodeAndUom = 3,
    CustomerCode = 4,
    CatalogName = 5,
    CatalogNamePartial = 6,
}

/// <summary>De unde vine agentul propus pe un document nou (V1 3.7).</summary>
public enum AgentProposalSource : byte
{
    None = 0,
    CurrentUser = 1,
    Customer = 2,
    Zone = 3,
    CustomerGroup = 4,
}

/// <summary>O linie primita de la client (import Excel, EDI, portal): codul nostru, GTIN-ul, codul si denumirea clientului, UM-ul (cod UN/ECE).</summary>
public sealed record CustomerIncomingLine(string? OurCode, string? Gtin, string? CustomerCode, string? Name, string? UomCode, decimal Qty, decimal? UnitPrice);

/// <summary>Rezultatul potrivirii: varianta, UM-ul, increderea, pasul si randul de catalog folosit; UomToConfirm la pasul 4 cand UM-ul nu se deduce.</summary>
public sealed record CustomerMatchResult(int? ItemVariantId, int? UomId, CustomerMatchConfidence Confidence, CustomerMatchStep? Step, int? CustomerItemId,
    bool UomToConfirm = false);

/// <summary>Agentul propus pe un document nou: titularul, inlocuitorul care il preia in perioada lui (HandledByAgentId) si sursa propunerii.</summary>
public sealed record AgentProposal(int? AgentId, int? HandledByAgentId, AgentProposalSource Source);

/// <summary>
/// Conditiile efective ale clientului in firma, cu precedenta aplicata (client, grupa, firma), pentru documentele celorlalte parti.
/// IsBlocked = blocat in conditiile firmei sau la vanzare, pe fisa partenerului (comun tuturor firmelor).
/// </summary>
public sealed record EffectiveCustomerTerms(int PartnerId, bool HasTerms, int? CustomerGroupId, int? PriceListId, string CurrencyCode, short PaymentTermDays,
    int? PaymentMethodId, decimal? CreditLimitAmount, CreditCheckMode CreditCheckMode, short OverdueBlockDays, bool CashOnly, int? PayerPartnerId,
    int? SalesAgentId, int? SalesZoneId, int? ShippingMethodId, int? DefaultWarehouseId, InvoiceGrouping InvoiceGrouping, bool RequiresCustomerOrderRef,
    bool RequiresCustomerItemCodes, bool AllowPartialDelivery, bool IsBlocked, string? BlockReason);

/// <summary>Conditiile clientului si potrivirea liniilor primite, citite de V3–V6 (comenzi, import, livrare, facturare).</summary>
public interface ICustomerTermsProvider
{
    Task<EffectiveCustomerTerms> GetEffectiveAsync(int companyId, int partnerId, CancellationToken ct);
}

/// <summary>Salvarea conditiilor unui client in firma (V1 5.1). Consumatori: POS, CRM, Raportare.</summary>
public sealed record ConditiiClientModificate(int PartnerId, int CustomerGroupId, int? PriceListId, short? PaymentTermDays, decimal? CreditLimitAmount,
    int? SalesAgentId, bool IsBlocked) : Erp.Core.Contracts.IntegrationEvent;

/// <summary>Blocarea sau deblocarea clientului in firma (V1 5.1). Consumatori: Finante (avertizare la compensari), CRM, POS.</summary>
public sealed record ClientBlocat(int PartnerId, bool IsBlocked, string? BlockReason) : Erp.Core.Contracts.IntegrationEvent;

/// <summary>Salvarea, importul sau invatarea unui rand din catalogul clientului (V1 5.1). Consumatori: Integrari (EDI), Raportare.</summary>
public sealed record CatalogClientModificat(int PartnerId, int ItemVariantId, string? CustomerCode, int OrderUomId, bool IsListed, bool IsActive)
    : Erp.Core.Contracts.IntegrationEvent;

/// <summary>Schimbarea agentului principal pe un client, o zona sau o grupa (V1 5.1). Consumatori: CRM (proprietarul contului), Raportare.</summary>
public sealed record PortofoliuAgentModificat(int AgentId, int? PartnerId, int? SalesZoneId, int? CustomerGroupId, DateOnly ValidFrom)
    : Erp.Core.Contracts.IntegrationEvent;
