using Erp.Core.Contracts;

namespace Erp.Finance.Contracts.Declarations;

/// <summary>Depunerea unei declaratii (C4 5.1): recipisa sau numarul de inregistrare. Consumatori: Raportare, calendarul fiscal.</summary>
public sealed record DeclaratieDepusa(int ReturnId, string FormCode, DateOnly PeriodFrom, DateOnly PeriodTo, string RegistrationNumber, decimal AmountDue,
    DateOnly? DueDate) : IntegrationEvent;

/// <summary>Fisierul final al unei declaratii a fost generat (C4 5.1). Kind: 1 initiala, 2 rectificativa. Consumatori: Notificari.</summary>
public sealed record DeclaratieGenerata(int ReturnId, string FormCode, DateOnly PeriodFrom, DateOnly PeriodTo, byte Kind, DateOnly? DueDate) : IntegrationEvent;

/// <summary>
/// O declaratie depusa cu suma de plata a creat obligatia (C4 5.1, 3.7). BudgetKind: 1 TVA, 2 impozit pe profit, 3 impozit pe dividende.
/// Consumatori: F5 (suma planificata, scrisa la depunere), F2 (propunerea de OP).
/// </summary>
public sealed record ObligatieFiscalaCreata(int ObligationId, int ReturnId, string FormCode, DateOnly PeriodFrom, byte BudgetKind, decimal Amount, DateOnly DueDate,
    string? RegistrationNumber) : IntegrationEvent;

/// <summary>Luna unei declaratii depuse s-a redeschis (C4 4.5, 5.1): declaratia e „De verificat”. Consumatori: notificarea Contabilului sef.</summary>
public sealed record DeclaratieDeVerificat(int ReturnId, string FormCode, DateOnly PeriodFrom, DateOnly PeriodTo, string Reason) : IntegrationEvent;
