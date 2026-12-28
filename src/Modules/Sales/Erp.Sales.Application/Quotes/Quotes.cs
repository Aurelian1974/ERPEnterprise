using Erp.Core.Contracts;
using Erp.Sales.Application.Orders;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Quotes;

// Vanzari V3.1 (02.03, V3 3.1–3.3, 3.7, 4.1–4.3): oferta catre client cu liniile, alternativele, optionalele si livrarile cerute, numerotarea la iesirea din
// ciorna, trimiterea (PDF, email, jurnal), reviziile cu instantaneu, acceptarea totala sau partiala, pierderea, anularea si expirarea zilnica.

/// <summary>Felul liniei ofertei (V3 3.3): articol sau text (fara articol, cantitate sau pret; conditii sau descrieri pe PDF).</summary>
public enum QuoteLineKind : byte
{
    Item = 1,
    Text = 2,
}

/// <summary>Sursa cererii de oferta a clientului (V3 3.1).</summary>
public enum RfqSource : byte
{
    Email = 1,
    Phone = 2,
    Visit = 3,
    PublicTender = 4,
    B2bPortal = 5,
}

/// <summary>Canalul unei trimiteri (V3 3.7).</summary>
public enum SendChannel : byte
{
    Email = 1,
    Edi = 2,
    Manual = 3,
}

public sealed record QuoteScheduleInput(DateOnly RequestedDate, decimal Qty);

/// <summary>
/// O linie a ofertei, cum o scrie agentul: articolul (varianta si UM-ul; gol = UM-ul de comanda din catalogul clientului, altfel UM-ul de baza), cantitatea,
/// grupul de alternative (o litera) si alternativa principala, linia optionala, pretul scris de mana (cere Sales.Price.Override) sau discountul manual,
/// termenul in text si livrarile cerute (goale = o livrare la data ceruta din antet). LineNo leaga linia de cea salvata (revizii si rezervari).
/// </summary>
public sealed record QuoteLineInput(short? LineNo, QuoteLineKind Kind, int? ItemVariantId, int? UomId, decimal? Qty, string? Description, string? AlternativeGroup,
    bool IsPrincipal, bool IsOptional, decimal? UnitPrice, decimal ManualDiscountPct, string? LeadTimeText, IReadOnlyList<QuoteScheduleInput>? Schedules);

/// <summary>
/// Salveaza ciorna ofertei (V3 3.1, 4.1): conditiile goale se propun din conditiile clientului (V1), lista si data pretului din motorul de pret (V2),
/// valabilitatea din setari. O oferta aprobata modificata revine in ciorna; dupa trimitere se modifica doar prin revizie (52201).
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.QuoteEdit)]
[Audited("Sales.Quote.Save")]
public sealed record SaveQuote(long? Id, int? TransactionTypeId, QuoteKind Kind, DateOnly DocDate, int PartnerId, int? ContactId, string? QuoteEmail,
    int? DeliveryPointId, int? SalesAgentId, int? SalesChannelId, string? CustomerRfqRef, DateOnly? CustomerRfqDate, RfqSource? RfqSource, string? CurrencyCode,
    int? PriceListId, short? PaymentTermDays, int? PaymentMethodId, int? ShippingMethodId, string? Incoterm, string? IncotermPlace, int? WarehouseId,
    DateOnly? RequestedDate, DateOnly? ValidUntil, bool TentativeReserve, DateOnly? NextFollowUpDate, string? NoteToCustomer, string? InternalNote,
    IReadOnlyList<QuoteLineInput> Lines, byte[]? RowVersion) : ICommand<SalesDocumentSaved>;

/// <summary>Sterge o ciorna care n-a primit numar (V3 3.2).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.QuoteEdit)]
[Audited("Sales.Quote.Delete")]
public sealed record DeleteQuote(long Id, byte[] RowVersion) : ICommand<bool>;

/// <summary>
/// Scoate oferta din ciorna (V3 4.2): primeste numarul din seria OV si devine Aprobata (aprobarea pe valoare vine in V3.3); cu QuoteSendOnApproval si o adresa
/// de email, pleaca direct la client.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.QuoteEdit)]
[Audited("Sales.Quote.Submit")]
public sealed record SubmitQuote(long Id, byte[] RowVersion) : ICommand<QuoteState>;

/// <summary>
/// Trimite oferta aprobata (sau retrimite pe cea trimisa): PDF-ul atasat documentului, emailul prin outbox-ul Nucleului (cu adresa) sau predarea manuala,
/// jurnalul trimiterii, rezervarea provizorie si OfertaTrimisa. Oferta expirata nu se trimite (52200).
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.QuoteSend)]
[Audited("Sales.Quote.Send")]
public sealed record SendQuote(long Id, SendChannel? Channel, string? Recipient, byte[] RowVersion) : ICommand<QuoteState>;

/// <summary>
/// Revizia unei oferte trimise, pierdute (in valabilitate) sau expirate (V3 3.7, 4.2–4.3): instantaneul versiunii anterioare, Revision + 1, continutul nou si
/// retrimiterea. Preturile liniilor existente raman cele trimise, afara de RecalculatePrices (prelungirea „recalculeaza la noua data”). Clientul, moneda si
/// gestiunea nu se schimba (52214); fara motiv: 52223.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.QuoteEdit)]
[Audited("Sales.Quote.Revise")]
public sealed record ReviseQuote(long Id, string Reason, bool RecalculatePrices, SaveQuote Quote) : ICommand<QuoteState>;

public sealed record QuoteAcceptanceLine(long LineId, bool IsAccepted, decimal? AcceptedQty);

/// <summary>
/// Acceptarea clientului (V3 4.3, macheta v3-03): data, persoana, referinta si, pe linie, daca e acceptata si cantitatea (implicit cea ofertata). Cel mult o
/// alternativa pe grup (52217); oferta expirata nu se accepta (52200).
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.QuoteEdit)]
[Audited("Sales.Quote.Accept")]
public sealed record RecordQuoteAcceptance(long Id, DateOnly? AcceptedAt, string? AcceptedByContact, string? AcceptanceRef, IReadOnlyList<QuoteAcceptanceLine> Lines,
    byte[] RowVersion) : ICommand<QuoteState>;

/// <summary>Oferta pierduta (V3 4.3): motivul de tip 1 obligatoriu (52204), concurentul si pretul lui optionale; rezervarea provizorie se elibereaza.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.QuoteEdit)]
[Audited("Sales.Quote.Lost")]
public sealed record MarkQuoteLost(long Id, int ReasonId, string? CompetitorName, string? CompetitorPriceNote, byte[] RowVersion) : ICommand<QuoteState>;

/// <summary>Anuleaza oferta (V3 3.2), cu motiv de tip 7; rezervarea provizorie se elibereaza.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.QuoteCancel)]
[Audited("Sales.Quote.Cancel")]
public sealed record CancelQuote(long Id, int ReasonId, string? Note, byte[] RowVersion) : ICommand<QuoteState>;

/// <summary>
/// Jobul zilnic al unei firme (V3 3.2, ExpireQuotes la 00:15): ofertele trimise cu valabilitatea depasita devin Expirate (rezervarile provizorii se elibereaza),
/// iar cele acceptate ajunse la valabilitate se inchid. Rulat de QuoteExpiryJob in contextul de sistem.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.QuoteEdit)]
public sealed record ExpireQuotes(DateOnly Today) : ICommand<int>;

/// <summary>Lista ofertelor vizibile utilizatorului (V3 11, macheta v3-01), cu filtrele „expira curand” si „fara raspuns”.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.QuoteView)]
public sealed record GetQuotes(QuoteStatus? Status = null, int? PartnerId = null, int? SalesAgentId = null, string? Search = null, bool ExpiringSoon = false,
    bool Unanswered = false) : IQuery<IReadOnlyList<QuoteRow>>;

/// <summary>Vederile cu contor ale listei de oferte (macheta v3-01), in ordinea cardurilor; conditiile lor stau in sales.usp_Quote_Counters.</summary>
public enum QuoteCounter : byte
{
    ToApprove = 1,
    ExpiringSoon = 2,
    Unanswered = 3,
}

/// <summary>Contoarele din capul listei de oferte (V3 11), din toate ofertele vizibile utilizatorului; vederea e un <see cref="QuoteCounter"/>.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.QuoteView)]
public sealed record GetQuoteCounters : IQuery<IReadOnlyList<ListCounter>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.QuoteView)]
public sealed record GetQuote(long Id) : IQuery<QuoteDetail>;

/// <summary>PDF-ul ofertei, asa cum ar pleca acum (previzualizare).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.QuoteView)]
public sealed record GetQuotePdf(long Id) : IQuery<QuotePdf>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.QuoteView)]
public sealed record GetQuoteRevisions(long Id) : IQuery<IReadOnlyList<SalesRevisionRow>>;

/// <summary>Instantaneul (JSON) versiunii inlocuite de revizia data, pentru comparatie (macheta v3-09).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.QuoteView)]
public sealed record GetQuoteRevisionSnapshot(long Id, short Revision) : IQuery<string>;

// ---------- DTO-uri ----------

/// <summary>Oferta dupa o operatie de stare.</summary>
public sealed record QuoteState(long Id, string? Number, QuoteStatus Status, short Revision, byte[] RowVersion);

public sealed record QuoteRow(long Id, string? Number, DateOnly DocDate, QuoteKind Kind, int PartnerId, string PartnerName, bool IsProspect, int? SalesAgentId,
    string? SalesAgentName, string CurrencyCode, decimal NetAmount, decimal MaxNetAmount, DateOnly ValidUntil, QuoteStatus Status, short Revision,
    string? CustomerRfqRef, DateTime? SentAt, DateOnly? NextFollowUpDate, int? DaysToExpiry, int? DaysWithoutAnswer, bool ExpiringSoon);

public sealed record QuoteHeaderDto(long Id, string? Number, DateOnly DocDate, int TransactionTypeId, string TransactionCode, QuoteKind Kind, int PartnerId,
    string PartnerName, bool IsProspect, int? ContactId, string? ContactName, string? QuoteEmail, int? DeliveryPointId, int? SalesAgentId, string? SalesAgentName,
    int? SalesChannelId, string? CustomerRfqRef, DateOnly? CustomerRfqDate, RfqSource? RfqSource, string CurrencyCode, int? PriceListId, string? PriceListCode,
    DateOnly PriceDate, short PaymentTermDays, int? PaymentMethodId, int? ShippingMethodId, string? Incoterm, string? IncotermPlace, int? WarehouseId,
    DateOnly? RequestedDate, DateOnly ValidUntil, bool TentativeReserve, QuoteStatus Status, short Revision, decimal ListAmount, decimal DiscountAmount,
    decimal NetAmount, decimal VatAmount, decimal TotalAmount, decimal NetAmountRon, decimal MaxNetAmount, decimal MaxNetAmountRon, DateTime? SentAt,
    DateOnly? AcceptedAt, string? AcceptedByContact, string? AcceptanceRef, DateTime? LostAt, int? LostReasonId, string? LostReasonName, string? CompetitorName,
    string? CompetitorPriceNote, DateTime? CancelledAt, int? CancelReasonId, string? CancelNote, DateOnly? NextFollowUpDate, string? NoteToCustomer,
    string? InternalNote, int CreatedBy, string CreatedByName, byte[] RowVersion);

public sealed record QuoteScheduleDto(long Id, short Seq, DateOnly RequestedDate, decimal Qty);

public sealed record QuoteLineDto(long Id, short LineNo, QuoteLineKind Kind, int? ItemVariantId, string? VariantCode, string? VariantName, bool IsStockable, int? UomId, string? UomCode,
    decimal? Qty, decimal? QtyBase, string? Description, string? AlternativeGroup, bool IsPrincipal, bool IsOptional, decimal? ListPrice, decimal? UnitPrice,
    decimal ManualDiscountPct, bool IsPriceOverridden, int? VatRateId, decimal? VatPercent, decimal NetAmount, decimal VatAmount, string? CustomerItemCode,
    string? LeadTimeText, bool? IsAccepted, decimal? AcceptedQty, IReadOnlyList<QuoteScheduleDto> Schedules);

public sealed record SalesSendDto(long Id, short Revision, SendChannel Channel, string? Recipient, DateTime SentAt, string SentByName, int? AttachmentId);

public sealed record SalesRevisionRow(long Id, short Revision, DateTime ChangedAt, string ChangedByName, string Reason, decimal NetAmountRonBefore,
    decimal NetAmountRonAfter, bool RequiredReapproval);

public sealed record QuoteDetail(QuoteHeaderDto Header, IReadOnlyList<QuoteLineDto> Lines, IReadOnlyList<SalesSendDto> Sends);

public sealed record QuotePdf(string FileName, byte[] Content);

// ---------- Ce scrie aplicatia in baza ----------

public sealed record QuoteScheduleSave(short Seq, DateOnly RequestedDate, decimal Qty);

public sealed record QuoteLineSave(short LineNo, QuoteLineKind LineKind, int? ItemVariantId, int? UomId, decimal? Qty, decimal? QtyBase, string? Description,
    string? AlternativeGroup, bool IsPrincipal, bool IsOptional, decimal? ListPrice, int? PriceListId, long? PriceListLineId, decimal? UnitPrice,
    decimal ManualDiscountPct, bool IsPriceOverridden, int? VatRateId, decimal? VatPercent, decimal NetAmount, decimal VatAmount, string? CustomerItemCode,
    string? LeadTimeText, IReadOnlyList<QuoteScheduleSave> Schedules);

public sealed record QuoteSave(long? Id, int TransactionTypeId, QuoteKind Kind, DateOnly DocDate, int PartnerId, int? ContactId, string? QuoteEmail,
    int? DeliveryPointId, int? SalesAgentId, int? SalesChannelId, string? CustomerRfqRef, DateOnly? CustomerRfqDate, RfqSource? RfqSource, string CurrencyCode,
    int? PriceListId, DateOnly PriceDate, short PaymentTermDays, int? PaymentMethodId, int? ShippingMethodId, string? Incoterm, string? IncotermPlace,
    int? WarehouseId, DateOnly? RequestedDate, DateOnly ValidUntil, bool TentativeReserve, DateOnly? NextFollowUpDate, string? NoteToCustomer, string? InternalNote,
    QuoteTotals Totals, IReadOnlyList<QuoteLineSave> Lines, byte[]? RowVersion);

/// <summary>Totalurile ofertei (V3 3.1, regula 4): liniile principale fara optionale; valoarea maxima posibila si valorile in lei la cursul zilei ofertei.</summary>
public sealed record QuoteTotals(decimal ListAmount, decimal DiscountAmount, decimal NetAmount, decimal VatAmount, decimal TotalAmount, decimal MaxNetAmount,
    decimal NetAmountRon, decimal MaxNetAmountRon);

/// <summary>Datele unei variante pentru linii (sales.usp_Quote_LineData): articolul, UM-ul ales si factorul lui, cota de TVA la data ofertei, codul clientului.</summary>
public sealed record QuoteItemData(int ItemVariantId, int? RequestedUomId, int ItemId, string VariantCode, bool IsActive, bool IsStockable, int UomId,
    decimal? FactorToBase, int VatRateId, decimal VatPercent, string? CustomerItemCode);

public sealed record QuoteSettings(short QuoteValidityDays, short QuoteMaxValidityDays, bool QuoteSendOnApproval, short QuoteFollowUpDays,
    short QuoteExpiryReminderDays, int? DefaultDeliveryWarehouseId, int? DefaultPaymentMethodId);

public sealed record QuotePartner(string Name, bool IsCustomer, bool IsActive, string? Email);

public sealed record QuoteContact(int Id, string Name, string? Email, bool IsActive);

public sealed record QuoteLineData(IReadOnlyList<QuoteItemData> Items, QuoteSettings Settings, QuotePartner? Partner, IReadOnlyList<QuoteContact> Contacts);

/// <summary>O oferta schimbata de job: cele expirate (rezervarile provizorii se elibereaza, OfertaInchisa) si cele acceptate inchise la valabilitate.</summary>
public sealed record QuoteExpired(long Id, string? Number, QuoteStatus NewStatus, decimal NetAmountRon, decimal MaxNetAmountRon, long? OpportunityId);

/// <summary>Accesul la date al ofertelor (sales.usp_Quote_*).</summary>
public interface IQuoteStore
{
    Task<QuoteLineData> LoadLineDataAsync(int companyId, int partnerId, DateOnly docDate, IReadOnlyList<(int ItemVariantId, int? UomId)> items, CancellationToken ct);

    Task<(long Id, byte[] RowVersion)> SaveAsync(int companyId, QuoteSave quote, int userId, DateOnly today, CancellationToken ct);

    Task<QuoteDetail?> GetAsync(int companyId, long id, int userId, DateOnly today, CancellationToken ct);

    Task<IReadOnlyList<QuoteRow>> ListAsync(int companyId, GetQuotes query, int userId, DateOnly today, CancellationToken ct);

    /// <summary>Contoarele vederilor, din toate documentele vizibile utilizatorului (R258).</summary>
    Task<IReadOnlyList<ListCounter>> CountersAsync(int companyId, int userId, DateOnly today, CancellationToken ct);

    Task DeleteAsync(int companyId, long id, byte[] rowVersion, CancellationToken ct);

    Task<QuoteState> SubmitAsync(int companyId, long id, string? number, byte[] rowVersion, Approvals.ApprovalNeed? approval, int userId, CancellationToken ct);

    Task<QuoteState> MarkSentAsync(int companyId, long id, SendChannel channel, string? recipient, int? attachmentId, DateOnly today, byte[]? rowVersion, int userId,
        CancellationToken ct);

    Task<QuoteState> ReviseAsync(int companyId, long id, string reason, QuoteSave quote, Approvals.ApprovalNeed? approval, int userId, DateOnly today,
        CancellationToken ct);

    Task<QuoteState> AcceptAsync(int companyId, RecordQuoteAcceptance acceptance, DateOnly today, int userId, CancellationToken ct);

    Task<QuoteState> MarkLostAsync(int companyId, MarkQuoteLost lost, int userId, CancellationToken ct);

    Task<QuoteState> CancelAsync(int companyId, CancelQuote cancel, int userId, CancellationToken ct);

    Task<IReadOnlyList<QuoteExpired>> ExpireAsync(int companyId, DateOnly today, CancellationToken ct);

    Task<IReadOnlyList<SalesRevisionRow>> ListRevisionsAsync(int companyId, long id, CancellationToken ct);

    Task<string?> GetRevisionSnapshotAsync(int companyId, long id, short revision, CancellationToken ct);
}

/// <summary>PDF-ul ofertei (QuestPDF, in Infrastructure).</summary>
public interface IQuotePrinter
{
    byte[] Print(QuoteDetail quote, CompanySnapshotDto company);
}

// ---------- Validari ----------

internal sealed class SaveQuoteValidator : AbstractValidator<SaveQuote>
{
    public SaveQuoteValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0).WithMessage("Alegeți clientul.");
        RuleFor(x => x.Kind).IsInEnum().WithMessage("Tipul ofertei nu este valid.");
        RuleFor(x => x.RfqSource).IsInEnum().When(x => x.RfqSource is not null).WithMessage("Sursa cererii nu este validă.");
        RuleFor(x => x.CustomerRfqRef).MaximumLength(50).WithMessage("Referința cererii are cel mult 50 de caractere.");
        RuleFor(x => x.QuoteEmail).MaximumLength(254).Must(EmailAddresses.IsValid).When(x => !string.IsNullOrWhiteSpace(x.QuoteEmail))
            .WithMessage("Adresa de email a ofertei nu este validă.");
        RuleFor(x => x.CurrencyCode).Length(3).When(x => x.CurrencyCode is not null).WithMessage("Moneda are 3 litere.");
        RuleFor(x => x.PaymentTermDays).InclusiveBetween((short)0, (short)365).When(x => x.PaymentTermDays is not null)
            .WithMessage("Termenul de plată este între 0 și 365 de zile.");
        RuleFor(x => x.Incoterm).Length(3).When(x => x.Incoterm is not null).WithMessage("Codul Incoterm are 3 litere.");
        RuleFor(x => x.IncotermPlace).MaximumLength(100);
        RuleFor(x => x.NoteToCustomer).MaximumLength(2000);
        RuleFor(x => x.InternalNote).MaximumLength(2000);
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Oferta trebuie să aibă cel puțin o linie.");
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.Kind).IsInEnum();
            line.RuleFor(l => l.ItemVariantId).NotNull().GreaterThan(0).When(l => l.Kind == QuoteLineKind.Item).WithMessage("Alegeți articolul liniei.");
            line.RuleFor(l => l.Qty).NotNull().GreaterThan(0m).When(l => l.Kind == QuoteLineKind.Item).WithMessage("Cantitatea trebuie să fie pozitivă.");
            line.RuleFor(l => l.Description).NotEmpty().When(l => l.Kind == QuoteLineKind.Text).WithMessage("Linia de text are nevoie de text.");
            line.RuleFor(l => l.Description).MaximumLength(1000);
            line.RuleFor(l => l.AlternativeGroup).MaximumLength(2).Matches("^[A-Za-z]{1,2}$").When(l => !string.IsNullOrWhiteSpace(l.AlternativeGroup))
                .WithMessage("Grupul de alternative este o literă (A, B…).");
            line.RuleFor(l => l.UnitPrice).GreaterThanOrEqualTo(0m).When(l => l.UnitPrice is not null).WithMessage("Prețul nu poate fi negativ.");
            line.RuleFor(l => l.ManualDiscountPct).InclusiveBetween(0m, 100m).WithMessage("Discountul este între 0 și 100 %.");
            line.RuleFor(l => l.LeadTimeText).MaximumLength(200);
            line.RuleForEach(l => l.Schedules).ChildRules(s => s.RuleFor(x => x.Qty).GreaterThan(0m).WithMessage("Cantitatea unei livrări trebuie să fie pozitivă."));
        });
    }
}

public sealed class SendQuoteValidator : AbstractValidator<SendQuote>
{
    public SendQuoteValidator() => RuleFor(x => x.Recipient).OptionalRecipient();
}

internal sealed class ReviseQuoteValidator : AbstractValidator<ReviseQuote>
{
    public ReviseQuoteValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500).WithMessage("Motivul reviziei este obligatoriu (cel mult 500 de caractere).");
        RuleFor(x => x.Quote).SetValidator(new SaveQuoteValidator());
    }
}

internal sealed class RecordQuoteAcceptanceValidator : AbstractValidator<RecordQuoteAcceptance>
{
    public RecordQuoteAcceptanceValidator()
    {
        RuleFor(x => x.AcceptedByContact).MaximumLength(150);
        RuleFor(x => x.AcceptanceRef).MaximumLength(50);
        RuleFor(x => x.Lines).Must(l => l.Any(x => x.IsAccepted)).WithMessage("Acceptarea are cel puțin o linie acceptată.");
        RuleForEach(x => x.Lines).ChildRules(l => l.RuleFor(x => x.AcceptedQty).GreaterThan(0m).When(x => x.IsAccepted && x.AcceptedQty is not null)
            .WithMessage("Cantitatea acceptată trebuie să fie pozitivă."));
    }
}

internal sealed class MarkQuoteLostValidator : AbstractValidator<MarkQuoteLost>
{
    public MarkQuoteLostValidator()
    {
        RuleFor(x => x.CompetitorName).MaximumLength(150);
        RuleFor(x => x.CompetitorPriceNote).MaximumLength(500);
    }
}

internal sealed class CancelQuoteValidator : AbstractValidator<CancelQuote>
{
    public CancelQuoteValidator() => RuleFor(x => x.Note).MaximumLength(500);
}
