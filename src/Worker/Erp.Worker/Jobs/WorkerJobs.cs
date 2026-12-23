using System.Linq.Expressions;
using Hangfire;

namespace Erp.Worker.Jobs;

/// <summary>Un job recurent al Erp.Worker: tipul pe care Hangfire il construieste la fiecare rulare si inregistrarea programarii lui.</summary>
internal sealed record WorkerJob(Type Type, string Id, Action<IRecurringJobManager> Register)
{
    /// <param name="timeZone">Fusul orar al programarii; fara el, cel implicit al Hangfire (UTC).</param>
    public static WorkerJob Of<T>(string id, Expression<Func<T, Task>> run, string schedule, TimeZoneInfo? timeZone = null) =>
        new(typeof(T), id, jobs =>
        {
            if (timeZone is null)
            {
                jobs.AddOrUpdate(id, run, schedule);
            }
            else
            {
                jobs.AddOrUpdate(id, run, schedule, new RecurringJobOptions { TimeZone = timeZone });
            }
        });
}

/// <summary>
/// Joburile recurente ale Erp.Worker, in ordinea inregistrarii. Lista e folosita de HangfireProcessingFactory.Start (programarea) si de
/// testul de pornire (WorkerStartupTests, R193), care construieste fiecare tip din container, ca Hangfire.
/// </summary>
internal static class WorkerJobs
{
    public static IReadOnlyList<WorkerJob> All { get; } =
    [
        // 02.01, 3.4: zilnic, imediat dupa miezul noptii Romaniei (ziua folosita si de autentificare, core.v_UserLoginStatus; NET-29).
        WorkerJob.Of<UserAccessExpirationJob>(UserAccessExpirationJob.Id, job => job.RunAsync(CancellationToken.None), "5 0 * * *", BnrRatesJob.Romania),
        // 02.01, 4.7 si 5: notificarile zilnice si rezumatul pe email la 07:00 ora Romaniei, mesajele outbox esuate din ora in ora.
        WorkerJob.Of<CoreNotificationsJob>(CoreNotificationsJob.DailyId, job => job.RunDailyAsync(CancellationToken.None), "0 7 * * *", BnrRatesJob.Romania),
        // 02.01, 3.5 (A4.3): rapoartele programate pe email, la fiecare 15 minute.
        WorkerJob.Of<ReportSchedulesJob>(ReportSchedulesJob.JobId, job => job.RunAsync(CancellationToken.None), ReportSchedulesJob.Schedule),
        // Retentia datelor tehnice (02.01, 4.9): pasii sunt in RetentionRunner.
        WorkerJob.Of<CoreRetentionJob>(CoreRetentionJob.Id, job => job.RunAsync(CancellationToken.None), CoreRetentionJob.Schedule, BnrRatesJob.Romania),
        WorkerJob.Of<CoreNotificationsJob>(CoreNotificationsJob.HourlyId, job => job.RunHourlyAsync(CancellationToken.None), "15 * * * *", TimeZoneInfo.Utc),
        // Versiunile de firma programate intra in vigoare in ziua lor, imediat dupa miezul noptii Romaniei (NET-29).
        WorkerJob.Of<CompanyVersionJob>(CompanyVersionJob.Id, job => job.RunAsync(CancellationToken.None), "2 0 * * *", BnrRatesJob.Romania),
        // 02.01, 4.3: cursurile BNR, in zilele lucratoare dupa ora publicarii (ora Romaniei).
        WorkerJob.Of<BnrRatesJob>(BnrRatesJob.Id, job => job.RunAsync(CancellationToken.None), BnrRatesJob.Schedule, BnrRatesJob.Romania),
        // 02.05, S3 3.5: recalcularea costului cheilor din coada, la 15 minute.
        WorkerJob.Of<Erp.Inventory.Infrastructure.Movements.CostRecalcJob>(Erp.Inventory.Infrastructure.Movements.CostRecalcJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Inventory.Infrastructure.Movements.CostRecalcJob.Schedule, BnrRatesJob.Romania),
        WorkerJob.Of<Erp.Purchasing.Infrastructure.Orders.PurchaseOrderFollowUpJob>(Erp.Purchasing.Infrastructure.Orders.PurchaseOrderFollowUpJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Purchasing.Infrastructure.Orders.PurchaseOrderFollowUpJob.Schedule, BnrRatesJob.Romania),
        // 02.04, A2 3.2 regula 6: reamintirea aprobarilor nedecise dupa ApprovalReminderHours, din ora in ora.
        WorkerJob.Of<Erp.Purchasing.Infrastructure.Orders.ApprovalReminderJob>(Erp.Purchasing.Infrastructure.Orders.ApprovalReminderJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Purchasing.Infrastructure.Orders.ApprovalReminderJob.Schedule, TimeZoneInfo.Utc),
        // 02.03, V2 3.3: modificarile de pret aprobate intra in vigoare, zilnic la 00:05 ora Romaniei.
        WorkerJob.Of<Erp.Sales.Infrastructure.Pricing.PriceChangeApplyJob>(Erp.Sales.Infrastructure.Pricing.PriceChangeApplyJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Sales.Infrastructure.Pricing.PriceChangeApplyJob.Schedule, BnrRatesJob.Romania),
        WorkerJob.Of<Erp.Sales.Infrastructure.Pricing.RebateJob>(Erp.Sales.Infrastructure.Pricing.RebateJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Sales.Infrastructure.Pricing.RebateJob.Schedule, BnrRatesJob.Romania),
        // 02.14, 4.1 pasul 4: reimprospatarea token-urilor ANAF si alerta de expirare, zilnic la 03:20 ora Romaniei.
        WorkerJob.Of<Erp.Integrations.Infrastructure.Connections.AnafTokenRefreshJob>(Erp.Integrations.Infrastructure.Connections.AnafTokenRefreshJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Integrations.Infrastructure.Connections.AnafTokenRefreshJob.Schedule, BnrRatesJob.Romania),
        // 02.14 I2, 4.3: e-Factura emisa, incarcarea cererilor din coada (la fiecare minut) si starea celor incarcate (la 2 minute).
        WorkerJob.Of<Erp.Integrations.Infrastructure.EInvoices.AnafEInvoiceJobs>(Erp.Integrations.Infrastructure.EInvoices.AnafEInvoiceJobs.SendJobId,
            job => job.SendAsync(CancellationToken.None), Erp.Integrations.Infrastructure.EInvoices.AnafEInvoiceJobs.SendSchedule, BnrRatesJob.Romania),
        WorkerJob.Of<Erp.Integrations.Infrastructure.EInvoices.AnafEInvoiceJobs>(Erp.Integrations.Infrastructure.EInvoices.AnafEInvoiceJobs.StatusJobId,
            job => job.StatusAsync(CancellationToken.None), Erp.Integrations.Infrastructure.EInvoices.AnafEInvoiceJobs.StatusSchedule, BnrRatesJob.Romania),
        // 02.14 I6, 4.7: e-Transport, incarcarea declaratiilor din coada (la fiecare minut) si starea celor incarcate (la 2 minute).
        WorkerJob.Of<Erp.Integrations.Infrastructure.ETransport.AnafETransportJobs>(Erp.Integrations.Infrastructure.ETransport.AnafETransportJobs.SendJobId,
            job => job.SendAsync(CancellationToken.None), Erp.Integrations.Infrastructure.ETransport.AnafETransportJobs.SendSchedule, BnrRatesJob.Romania),
        WorkerJob.Of<Erp.Integrations.Infrastructure.ETransport.AnafETransportJobs>(Erp.Integrations.Infrastructure.ETransport.AnafETransportJobs.StatusJobId,
            job => job.StatusAsync(CancellationToken.None), Erp.Integrations.Infrastructure.ETransport.AnafETransportJobs.StatusSchedule, BnrRatesJob.Romania),
        // 02.14 I3, 4.4: facturile primite si mesajele cumparatorilor din SPV, la fiecare ora.
        WorkerJob.Of<Erp.Integrations.Infrastructure.Inbox.AnafInboxJob>(Erp.Integrations.Infrastructure.Inbox.AnafInboxJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Integrations.Infrastructure.Inbox.AnafInboxJob.Schedule, BnrRatesJob.Romania),
        // 02.03, V7 3.3, 3.4: tintele atinse si extrasele de comision ale lunii trecute, zilnic la 00:40 ora Romaniei.
        WorkerJob.Of<Erp.Sales.Infrastructure.Analysis.SalesAnalysisJob>(Erp.Sales.Infrastructure.Analysis.SalesAnalysisJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Sales.Infrastructure.Analysis.SalesAnalysisJob.Schedule, BnrRatesJob.Romania),
        // 02.03, V3 3.2: ofertele trimise expira la valabilitate, cele acceptate se inchid, zilnic la 00:15 ora Romaniei.
        WorkerJob.Of<Erp.Sales.Infrastructure.Quotes.QuoteExpiryJob>(Erp.Sales.Infrastructure.Quotes.QuoteExpiryJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Sales.Infrastructure.Quotes.QuoteExpiryJob.Schedule, BnrRatesJob.Romania),
        // 02.03, V3 3.9: livrarile comenzilor confirmate intrate in orizont se rezerva ferm, zilnic la 06:00 ora Romaniei.
        WorkerJob.Of<Erp.Sales.Infrastructure.Orders.ReserveHorizonJob>(Erp.Sales.Infrastructure.Orders.ReserveHorizonJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Sales.Infrastructure.Orders.ReserveHorizonJob.Schedule, BnrRatesJob.Romania),
        // 02.03, V5 3.5–3.6: planurile recurente scadente zilnic la 06:00; facturarea in masa automata verificata din ora in ora (MassInvoicingTime).
        WorkerJob.Of<Erp.Sales.Infrastructure.BillingPlans.BillingPlansDueJob>(Erp.Sales.Infrastructure.BillingPlans.BillingPlansDueJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Sales.Infrastructure.BillingPlans.BillingPlansDueJob.Schedule, BnrRatesJob.Romania),
        WorkerJob.Of<Erp.Sales.Infrastructure.Invoices.MassInvoicingJob>(Erp.Sales.Infrastructure.Invoices.MassInvoicingJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Sales.Infrastructure.Invoices.MassInvoicingJob.Schedule, BnrRatesJob.Romania),
        // 02.03, V5 3.7: facturile netrimise sau respinse trecute de termenul e-Factura devin Intarziate, zilnic la 07:00.
        WorkerJob.Of<Erp.Sales.Infrastructure.EInvoices.EInvoiceLateJob>(Erp.Sales.Infrastructure.EInvoices.EInvoiceLateJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Sales.Infrastructure.EInvoices.EInvoiceLateJob.Schedule, BnrRatesJob.Romania),
        // 02.05, S1 3.2: contabilul de stocuri aflat de plecarea gestionarilor, zilnic la 00:10 ora Romaniei.
        WorkerJob.Of<Erp.Inventory.Infrastructure.Warehouses.KeeperLeavingJob>(Erp.Inventory.Infrastructure.Warehouses.KeeperLeavingJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Inventory.Infrastructure.Warehouses.KeeperLeavingJob.Schedule, BnrRatesJob.Romania),
        // 02.05, S4 3.2: expirarea loturilor si avertizarea, zilnic la 00:05 ora Romaniei.
        WorkerJob.Of<Erp.Inventory.Infrastructure.Lots.LotExpiryJob>(Erp.Inventory.Infrastructure.Lots.LotExpiryJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Inventory.Infrastructure.Lots.LotExpiryJob.Schedule, BnrRatesJob.Romania),
        // 02.15, M3 3.2 (pasul M3.6): ciorna amortizarii lunii anterioare, din ziua DepreciationRunDay, zilnic la 06:00 ora Romaniei (idempotent).
        WorkerJob.Of<Erp.FixedAssets.Infrastructure.Depreciation.DepreciationRunJob>(Erp.FixedAssets.Infrastructure.Depreciation.DepreciationRunJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.FixedAssets.Infrastructure.Depreciation.DepreciationRunJob.Schedule, BnrRatesJob.Romania),
        // 02.05, S5 3.2: expirarea rezervarilor si avertizarea, la fiecare ora.
        WorkerJob.Of<Erp.Inventory.Infrastructure.Reservations.ReservationExpiryJob>(Erp.Inventory.Infrastructure.Reservations.ReservationExpiryJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Inventory.Infrastructure.Reservations.ReservationExpiryJob.Schedule, BnrRatesJob.Romania),
        // 02.05, S7 3.3: concordanta stoc–contabilitate zilnica, la ora din StockSettings.ReconciliationTime (verificata la minutul 20 al fiecarei ore).
        WorkerJob.Of<Erp.Inventory.Infrastructure.Reports.StockReconciliationJob>(Erp.Inventory.Infrastructure.Reports.StockReconciliationJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Inventory.Infrastructure.Reports.StockReconciliationJob.Schedule, BnrRatesJob.Romania),
        // 02.05, S5 5.1: disponibilul public schimbat (DisponibilModificat), la 5 minute.
        WorkerJob.Of<Erp.Inventory.Infrastructure.Reservations.AvailabilityPublishJob>(Erp.Inventory.Infrastructure.Reservations.AvailabilityPublishJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Inventory.Infrastructure.Reservations.AvailabilityPublishJob.Schedule, TimeZoneInfo.Utc),
        // 02.02, F1 4.2: inchiderea automata a zilelor de casa, la 00:05 ora Romaniei.
        WorkerJob.Of<Erp.Finance.Infrastructure.Treasury.CashDayAutoClose>(Erp.Finance.Infrastructure.Treasury.CashDayAutoClose.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Finance.Infrastructure.Treasury.CashDayAutoClose.Schedule, BnrRatesJob.Romania),
        // 02.02, C4 4.3 (C4.5b): generarea in fundal a fisierelor D406 cerute, la fiecare minut.
        WorkerJob.Of<Erp.Finance.Infrastructure.Declarations.TaxReturnGenerationJob>(Erp.Finance.Infrastructure.Declarations.TaxReturnGenerationJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Finance.Infrastructure.Declarations.TaxReturnGenerationJob.Schedule, TimeZoneInfo.Utc),
        // 02.02, F2 4.1: importul automat al extraselor din folderele conturilor, la 15 minute.
        WorkerJob.Of<Erp.Finance.Infrastructure.Bank.BankFolderImport>(Erp.Finance.Infrastructure.Bank.BankFolderImport.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Finance.Infrastructure.Bank.BankFolderImport.Schedule, TimeZoneInfo.Utc),
        // 02.02, F1 4.4: avansurile spre decontare depasite, la 00:15 ora Romaniei.
        WorkerJob.Of<Erp.Finance.Infrastructure.Treasury.CashAdvanceOverdue>(Erp.Finance.Infrastructure.Treasury.CashAdvanceOverdue.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Finance.Infrastructure.Treasury.CashAdvanceOverdue.Schedule, BnrRatesJob.Romania),
        // 02.02, F5 3.4: istoricul de plata al clientilor pe intervale de intarziere, lunar pe 1 la 01:30 ora Romaniei.
        WorkerJob.Of<Erp.Finance.Infrastructure.Settlement.PaymentBehaviorRecalculation>(Erp.Finance.Infrastructure.Settlement.PaymentBehaviorRecalculation.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Finance.Infrastructure.Settlement.PaymentBehaviorRecalculation.Schedule, BnrRatesJob.Romania),
        // 02.02, F5 3.6, 3.7: instantaneul automat al prognozei lunea la 06:40 si alertele de cash-flow zilnic la 07:10, ora Romaniei.
        WorkerJob.Of<Erp.Finance.Infrastructure.Settlement.CashFlowJobs>(Erp.Finance.Infrastructure.Settlement.CashFlowJobs.SnapshotJobId,
            job => job.SnapshotsAsync(CancellationToken.None), Erp.Finance.Infrastructure.Settlement.CashFlowJobs.SnapshotSchedule, BnrRatesJob.Romania),
        WorkerJob.Of<Erp.Finance.Infrastructure.Settlement.CashFlowJobs>(Erp.Finance.Infrastructure.Settlement.CashFlowJobs.AlertJobId,
            job => job.AlertsAsync(CancellationToken.None), Erp.Finance.Infrastructure.Settlement.CashFlowJobs.AlertSchedule, BnrRatesJob.Romania),
        // 02.02, F5 4.2: reamintirea aprobatorilor propunerilor de plata care asteapta de 24 de ore, din ora in ora.
        WorkerJob.Of<Erp.Finance.Infrastructure.Settlement.ProposalReminderJob>(Erp.Finance.Infrastructure.Settlement.ProposalReminderJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Finance.Infrastructure.Settlement.ProposalReminderJob.Schedule, TimeZoneInfo.Utc),
        // 02.02, C4 3.7: termenele fiscale nedepuse (cu 5 zile lucratoare inainte si dupa termen), zilnic la 07:20 ora Romaniei.
        WorkerJob.Of<Erp.Finance.Infrastructure.Settlement.TaxDeadlineJob>(Erp.Finance.Infrastructure.Settlement.TaxDeadlineJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Finance.Infrastructure.Settlement.TaxDeadlineJob.Schedule, BnrRatesJob.Romania),
        // 02.02, C3 3.2 (decizia 2): inchiderea operativa automata a lunilor, la firmele cu ziua setata, zilnic la 00:40 ora Romaniei.
        WorkerJob.Of<Erp.Finance.Infrastructure.Periods.AutoSoftCloseJob>(Erp.Finance.Infrastructure.Periods.AutoSoftCloseJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Finance.Infrastructure.Periods.AutoSoftCloseJob.Schedule, BnrRatesJob.Romania),
        // 02.02, C3 3.1: anii financiari urmatori, cu 60 de zile inainte, zilnic la 00:20 ora Romaniei.
        WorkerJob.Of<Erp.Finance.Infrastructure.Periods.FiscalYearCreation>(Erp.Finance.Infrastructure.Periods.FiscalYearCreation.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Finance.Infrastructure.Periods.FiscalYearCreation.Schedule, BnrRatesJob.Romania),
        // 02.02, C2 4.4: coada „De contat” se reincearca la 15 minute (configurarea schimbata intre timp poate rezolva motivul).
        WorkerJob.Of<Erp.Finance.Infrastructure.Accounting.PostingQueueRetry>(Erp.Finance.Infrastructure.Accounting.PostingQueueRetry.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Finance.Infrastructure.Accounting.PostingQueueRetry.Schedule, BnrRatesJob.Romania),
        // 02.02, C2 3.8: ciornele notelor recurente scadente, zilnic la 00:40 ora Romaniei.
        WorkerJob.Of<Erp.Finance.Infrastructure.Accounting.RecurringEntryGeneration>(Erp.Finance.Infrastructure.Accounting.RecurringEntryGeneration.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Finance.Infrastructure.Accounting.RecurringEntryGeneration.Schedule, BnrRatesJob.Romania),
        // 02.02, C1 4.4: cererile de recalculare a maparii in planurile alternative, la fiecare minut.
        WorkerJob.Of<Erp.Finance.Infrastructure.Accounts.AltMappingRecalculationJob>(Erp.Finance.Infrastructure.Accounts.AltMappingRecalculationJob.JobId,
            job => job.RunAsync(CancellationToken.None), Erp.Finance.Infrastructure.Accounts.AltMappingRecalculationJob.Schedule, TimeZoneInfo.Utc),
    ];
}
