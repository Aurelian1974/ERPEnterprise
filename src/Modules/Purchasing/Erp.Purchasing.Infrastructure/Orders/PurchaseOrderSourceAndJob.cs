using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Purchasing.Infrastructure.Orders;

/// <summary>
/// Comanda ca document sursa pentru legaturi (02.04, A3 6; Nucleu 3.6.2): NIR-ul, avizul si factura o consuma pe linie (QtyBase), iar Nucleul citeste liniile prin aceasta
/// implementare, doar pentru firma ceruta. Cautarea documentelor cu disponibil alimenteaza asistentul de generare.
/// </summary>
public sealed class PurchaseOrderLinkSource(IDbSession session) : ILinkableDocumentSource
{
    public string Module => PurchaseDocumentTypes.Module;

    public string DocumentType => PurchaseDocumentTypes.PurchaseOrder;

    public async Task<IReadOnlyList<SourceDocumentRow>> FindAvailableAsync(SourceQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var rows = await session.Connection.QueryAsync<FindRow>(Command(new
        {
            CompanyId = query.CompanyId, Mode = (byte)1, Statuses = JsonSerializer.Serialize(query.Statuses), query.PartnerId, query.WarehouseId, query.CurrencyCode,
        }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new SourceDocumentRow(r.DocumentId, r.Number, DateOnly.FromDateTime(r.DocDate), r.Status, r.PartnerId, r.PartnerName, r.CurrencyCode.Trim()))];
    }

    public async Task<IReadOnlyList<SourceLineRow>> GetLinesAsync(int companyId, IReadOnlyCollection<long> documentIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(documentIds);
        var rows = await session.Connection.QueryAsync<LineRow>(Command(new { CompanyId = companyId, Mode = (byte)2, Ids = JsonSerializer.Serialize(documentIds) }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new SourceLineRow(r.DocumentId, r.LineId, r.DocumentStatus, r.Qty, null, null, r.Label, r.Unit))];
    }

    private CommandDefinition Command(object parameters, CancellationToken ct) =>
        new("purch.usp_PurchaseOrder_Source", parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record FindRow(long DocumentId, string Number, DateTime DocDate, byte Status, int PartnerId, string PartnerName, string CurrencyCode);

    private sealed record LineRow(long DocumentId, long LineId, byte DocumentStatus, decimal Qty, string Label, string Unit);
}

/// <summary>Cate comenzi au fost create cu o tranzactie: o tranzactie folosita nu-si schimba comportamentul (Nucleu 3.6.1, 50047).</summary>
public sealed class PurchaseOrderUsageProbe(IDbSession session) : ITransactionUsageProbe
{
    public Task<int> CountDocumentsAsync(int transactionTypeId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(new CommandDefinition("purch.usp_PurchaseOrder_Source", new { CompanyId = 0, Mode = (byte)3, Ids = transactionTypeId.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));
}

/// <summary>
/// Jobul zilnic de urmarire a comenzilor (02.04, A3 4.5): pe fiecare firma cu setarile Achizitiilor, in contextul de sistem, trimite comanda
/// RunPurchaseOrderFollowUp (reamintiri de confirmare si de intarziere, o singura data pe comanda si zi).
/// </summary>
public sealed class PurchaseOrderFollowUpJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<PurchaseOrderFollowUpJob> log)
{
    public const string JobId = "purch-order-followup";

    public const string Schedule = "30 7 * * *";

    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Bucharest");

    public async Task<int> RunAsync(CancellationToken ct)
    {
        IReadOnlyList<int> companies;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var session = scope.ServiceProvider.GetRequiredService<IDbSession>();
            companies = (await session.Connection.QueryAsync<int>(new CommandDefinition("SELECT CompanyId FROM purch.PurchaseSettings", transaction: session.Transaction,
                cancellationToken: ct)).ConfigureAwait(false)).ToList();
        }

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), Zone).DateTime);
        var reminders = 0;
        foreach (var company in companies)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(company);
            var sender = scope.ServiceProvider.GetRequiredService<MediatR.ISender>();
            var run = await sender.Send(new RunPurchaseOrderFollowUp(today), ct).ConfigureAwait(false);
            reminders += run.Reminders;

            // Cererile de oferta cu termenul depasit: furnizorii fara raspuns (A2 4.4 pasul 5).
            await sender.Send(new Application.Quotations.ExpireRfqResponses(), ct).ConfigureAwait(false);

            // Performanta furnizorilor: luna curenta si cea anterioara, cat nu e inghetata (A7 4.1).
            await sender.Send(new Application.Analysis.BuildSupplierPerformance(), ct).ConfigureAwait(false);
        }

        log.LogInformation("Urmărirea comenzilor: {Count} reamintiri înregistrate.", reminders);
        return reminders;
    }
}

/// <summary>
/// Retrimiterea notificarilor de aprobare (A2 3.2 regula 6): din ora in ora, pe fiecare firma cu setarile Achizitiilor, in contextul de sistem,
/// trimite comanda RemindPurchaseApprovals (documentele nedecise de ApprovalReminderHours; escaladare la de trei ori mai mult).
/// </summary>
public sealed class ApprovalReminderJob(IServiceScopeFactory scopes, ILogger<ApprovalReminderJob> log)
{
    public const string JobId = "purch-approval-reminders";

    /// <summary>In minutul 35 al fiecarei ore, UTC.</summary>
    public const string Schedule = "35 * * * *";

    public async Task<int> RunAsync(CancellationToken ct)
    {
        IReadOnlyList<int> companies;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var session = scope.ServiceProvider.GetRequiredService<IDbSession>();
            companies = (await session.Connection.QueryAsync<int>(new CommandDefinition("SELECT CompanyId FROM purch.PurchaseSettings", transaction: session.Transaction,
                cancellationToken: ct)).ConfigureAwait(false)).ToList();
        }

        var reminded = 0;
        foreach (var company in companies)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(company);
                reminded += await scope.ServiceProvider.GetRequiredService<MediatR.ISender>().Send(new RemindPurchaseApprovals(), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Reamintirea aprobărilor a eșuat pentru firma {CompanyId}.", company);
            }
        }

        log.LogInformation("Reamintiri de aprobare în Achiziții: {Count}.", reminded);
        return reminded;
    }
}
