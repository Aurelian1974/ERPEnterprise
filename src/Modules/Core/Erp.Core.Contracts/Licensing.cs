namespace Erp.Core.Contracts;

/// <summary>Limitele licentei din <see cref="LicentaActualizata"/>: firme (CUI-uri), utilizatori, salariati, case POS.</summary>
public sealed record LicentaLimite(int Companies, int Users, int PayrollEmployees, int PosTerminals);

/// <summary>
/// O licenta noua a fost incarcata (02.01, 5; 4.4): modulele, valabilitatea, limitele si starea ei la incarcare. Consumatorii isi reincarca
/// licenta din baza (de exemplu Worker-ul, care altfel o vede la cel mult 5 minute). Evenimentul instalarii, fara firma (CompanyId = 0).
/// </summary>
public sealed record LicentaActualizata(string LicenseId, IReadOnlyList<string> Modules, DateOnly? ValidUntil, LicentaLimite Limits, LicenseState State)
    : IntegrationEvent;
