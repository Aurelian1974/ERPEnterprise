using Erp.Core.Application;
using Erp.Core.Infrastructure;
using Erp.Data;
using Erp.Finance.Infrastructure;
using Erp.Inventory.Infrastructure;
using Erp.FixedAssets.Infrastructure;
using Erp.Integrations.Infrastructure;
using Erp.Purchasing.Infrastructure;
using Erp.Sales.Infrastructure;
using Erp.Core.Infrastructure.Messaging;
using Erp.Hosting;
using Erp.Worker.Jobs;
using Hangfire;
using Hangfire.SqlServer;
using Microsoft.Data.SqlClient;

// Erp.Worker (8.12): serviciu Windows, procesarea Hangfire pornita doar cu baza compatibila si fara mentenanta (10.4, 10.5).
// In mediul Development, fara --instance-dir, configurarea vine din appsettings.Development.json / user-secrets.
// DateOnly citit si trimis direct prin Dapper (Erp.Data, NET-07), inainte de orice comanda.
DapperTypes.Register();
var builder = Host.CreateApplicationBuilder(args);
var development = builder.Environment.IsDevelopment();
// AddErpMediator inregistreaza toti handlerii modulelor, dar Worker-ul trimite doar comenzile joburilor. Handlerii ecranelor depind de servicii
// care exista doar in Erp.Host (Identity, profilul utilizatorului, protectia datelor personale din straturile Api), deci validarea la pornire
// (implicita in Development) ar opri Worker-ul pentru handleri pe care nu ii ruleaza; scope-urile raman verificate.
builder.ConfigureContainer(new DefaultServiceProviderFactory(new ServiceProviderOptions { ValidateScopes = development, ValidateOnBuild = false }));
var instanceDirectory = builder.Configuration["instance-dir"];
if (instanceDirectory is not null)
{
    builder.Configuration.AddErpInstallation(instanceDirectory);
}
else if (!development)
{
    throw new InvalidOperationException("Argumentul --instance-dir lipsește (8.12).");
}

var instance = builder.Configuration["Erp:Instance"] ?? throw new InvalidOperationException("Erp:Instance lipsește din configurare.");

builder.Services.AddWindowsService(options => options.ServiceName = $"ErpWorker-{instance}");

var build = ErpBuildInfo.From(typeof(Program).Assembly);
builder.AddErpTelemetry("Erp.Worker", build);
var connectionString = InstallationConfiguration.ConnectionString(builder.Configuration, "Worker");

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(build);
builder.Services.AddSingleton<ISchemaVersionSource>(new SchemaVersionReader(() => new SqlConnection(connectionString)));
builder.Services.AddSingleton(sp => new SchemaVersionGuard(sp.GetRequiredService<ISchemaVersionSource>(), build,
    sp.GetRequiredService<ILogger<SchemaVersionGuard>>(), TimeProvider.System, allowUnversionedBuild: development));
builder.Services.AddHostedService(sp => sp.GetRequiredService<SchemaVersionGuard>());
builder.Services.AddSingleton(new MaintenanceFlag(builder.Configuration["Erp:MaintenanceFlagPath"], TimeProvider.System));
// Documentele PDF (QuestPDF): licenta din configurarea instalarii, implicit Community.
Erp.Pdf.PdfSetup.Configure(builder.Configuration[Erp.Pdf.PdfSetup.ConfigurationKey]);

// Acelasi inel de chei Data Protection ca Erp.Host (08, 5.12): Worker-ul citeste secretele criptate (de exemplu parola SMTP).
builder.Services.AddErpDataProtection(builder.Configuration, () => new SqlConnection(connectionString), development);

// Tabelele Hangfire vin din migrarile hangfire/ (8.5), deci PrepareSchemaIfNecessary = false.
GlobalConfiguration.Configuration.SetDataCompatibilityLevel(CompatibilityLevel.Version_180);
var storage = new SqlServerStorage(() => new SqlConnection(connectionString), new SqlServerStorageOptions
{
    SchemaName = "hangfire",
    PrepareSchemaIfNecessary = false,
});
builder.Services.AddSingleton<JobStorage>(storage);
builder.Services.AddSingleton<Func<SqlConnection>>(() => new SqlConnection(connectionString));
builder.Services.AddTransient<UserAccessExpirationJob>();
builder.Services.AddTransient<CoreNotificationsJob>();
builder.Services.AddTransient<ReportSchedulesJob>();
builder.Services.AddTransient<CoreRetentionJob>();
builder.Services.AddSingleton<LicensedJobFilter>();
// Pipeline-ul comenzilor, ca in Erp.Host, pentru joburile care trimit comenzi in numele utilizatorului de sistem (de exemplu importul
// extraselor din folder): licenta, validare, tranzactie, audit, outbox. Contextul e cel de sistem (AddOutboxDispatcher, mai jos).
builder.Services.AddErpMediator(Erp.Finance.Application.FinanceApplication.Assembly, Erp.Inventory.Application.InventoryApplication.Assembly,
    Erp.Purchasing.Application.PurchasingApplication.Assembly,
    Erp.Sales.Application.SalesApplication.Assembly, Erp.Integrations.Application.IntegrationsApplication.Assembly,
    Erp.FixedAssets.Application.FixedAssetsApplication.Assembly);
builder.Services.AddCoreInfrastructure(connectionString, new Erp.Core.Infrastructure.Licensing.LicenseOptions(development));
// Finante (02.02): inchiderea automata a zilelor de casa, avansurile depasite, importul extraselor din folder.
builder.Services.AddFinanceInfrastructure(connectionString);
builder.Services.AddInventoryInfrastructure();
// Achizitii (02.04): store-urile modulului, comportamentele tranzactiilor si codurile lui de eroare SQL.
builder.Services.AddPurchasingInfrastructure();
builder.Services.AddSalesInfrastructure();
// Integrari ANAF (02.14): joburile conexiunilor si ale cozii, aceleasi adrese ca Erp.Host (Integrations:Anaf).
builder.Services.AddIntegrationsInfrastructure(Erp.Integrations.Infrastructure.Anaf.AnafOptions.FromConfiguration(builder.Configuration));
// Mijloace fixe (02.15): initializarea firmelor noi, comportamentele tranzactiilor.
builder.Services.AddFixedAssetsInfrastructure();
builder.Services.AddTransient<CompanyVersionJob>();
// Cursurile BNR (02.01, 4.3): aceleasi adrese ca Erp.Host (Bnr:DailyUrl), clientul HTTP partajat.
builder.Services.AddSingleton(new Erp.Bnr.BnrOptions(
    new Uri(builder.Configuration["Bnr:DailyUrl"] ?? Erp.Bnr.BnrOptions.Default.DailyUrl.ToString()),
    new Uri(builder.Configuration["Bnr:TenDaysUrl"] ?? Erp.Bnr.BnrOptions.Default.TenDaysUrl.ToString())));
builder.Services.AddSingleton(_ => new Erp.Bnr.BnrRatesClient(new HttpClient { Timeout = TimeSpan.FromSeconds(30) }));
builder.Services.AddTransient<BnrRatesJob>();
// Procesatorul outbox-ului (02.01, 4.5): consumatorii modulelor se inregistreaza cu AddIntegrationEventHandler.
builder.Services.AddOutboxDispatcher(connectionString);
// Finante (02.02, F1 5.2; F3 5.2): atribuirile la case ale utilizatorului dezactivat se inchid; facturile din Vanzari si Achizitii devin partide.
// Emailul din aplicatie (02.01, 4.7): mesajele puse in outbox pleaca prin serverul SMTP al instalarii.
builder.Services.AddIntegrationEventHandler<Erp.Core.Contracts.EmailCerut, Erp.Core.Infrastructure.Data.SendEmail>();
builder.Services.AddIntegrationEventHandler<Erp.Core.Contracts.UtilizatorBlocat, Erp.Core.Infrastructure.Notifications.NotifyAccountLocked>();
// Licenta noua (02.01, 5): Worker-ul o reincarca imediat, nu la urmatoarea reincarcare periodica.
builder.Services.AddIntegrationEventHandler<Erp.Core.Contracts.LicentaActualizata, Erp.Core.Infrastructure.Licensing.ReloadLicenseOnUpdate>();
builder.Services.AddIntegrationEventHandler<Erp.Core.Contracts.UtilizatorDezactivat, Erp.Finance.Infrastructure.Events.CloseCashierAssignments>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Treasury.RegistruCasaInchis, Erp.Finance.Infrastructure.Treasury.AttachCashRegisterPdf>();
builder.Services.AddIntegrationEventHandler<Erp.Core.Contracts.UtilizatorDezactivat, Erp.Purchasing.Infrastructure.Events.ApprovalsOnUserDeactivated>();
builder.Services.AddIntegrationEventHandler<Erp.Core.Contracts.ArticolModificat, Erp.Purchasing.Infrastructure.Events.PostponeNeedLinesOnItemChanged>();
builder.Services.AddIntegrationEventHandler<Erp.Purchasing.Contracts.ComandaFurnizorEmisa, Erp.Purchasing.Infrastructure.Events.NotifyRequestersOnOrderIssued>();
builder.Services.AddIntegrationEventHandler<Erp.Purchasing.Contracts.ReceptieNIRValidata, Erp.Purchasing.Infrastructure.Events.NotifyRequestersOnReceipt>();
builder.Services.AddIntegrationEventHandler<Erp.Core.Contracts.FirmaModificata, Erp.Inventory.Infrastructure.Events.InitializeCompanyStock>();
builder.Services.AddIntegrationEventHandler<Erp.Core.Contracts.FirmaModificata, Erp.Purchasing.Infrastructure.Events.InitializeCompanyPurchasing>();
builder.Services.AddIntegrationEventHandler<Erp.Core.Contracts.FirmaModificata, Erp.Sales.Infrastructure.Events.InitializeCompanySales>();
builder.Services.AddIntegrationEventHandler<Erp.Core.Contracts.PartenerUnificat, Erp.Sales.Infrastructure.Events.MergePartnerSales>();
builder.Services.AddIntegrationEventHandler<Erp.Core.Contracts.PartenerUnificat, Erp.Purchasing.Infrastructure.Events.MergePartnerPurchasing>();
builder.Services.AddIntegrationEventHandler<Erp.Core.Contracts.PartenerUnificat, Erp.Finance.Infrastructure.Events.MergePartnerFinance>();
builder.Services.AddIntegrationEventHandler<Erp.Core.Contracts.CursValutarActualizat, Erp.Finance.Infrastructure.Events.MarkFxRevaluationStale>();
builder.Services.AddIntegrationEventHandler<Erp.Core.Contracts.PartenerUnificat, Erp.Inventory.Infrastructure.Events.MergePartnerInventory>();
builder.Services.AddIntegrationEventHandler<Erp.Core.Contracts.PartenerUnificat, Erp.FixedAssets.Infrastructure.Events.MergePartnerFixedAssets>();
builder.Services.AddIntegrationEventHandler<Erp.Core.Contracts.ArticolUnificat, Erp.Sales.Infrastructure.Events.MergeItemSales>();
builder.Services.AddIntegrationEventHandler<Erp.Core.Contracts.ArticolUnificat, Erp.Purchasing.Infrastructure.Events.MergeItemPurchasing>();
builder.Services.AddIntegrationEventHandler<Erp.Core.Contracts.ArticolUnificat, Erp.Inventory.Infrastructure.Events.MergeItemInventory>();
builder.Services.AddIntegrationEventHandler<Erp.Core.Contracts.FirmaModificata, Erp.FixedAssets.Infrastructure.Setup.InitializeCompanyFixedAssets>();
// Contarea intrarilor de mijloace fixe (02.15 M2 5.1): blocul Accounting prin IEventAccountingPort.
builder.Services.AddIntegrationEventHandler<Erp.FixedAssets.Contracts.MijlocFixIntrat, Erp.FixedAssets.Infrastructure.Events.PostFixedAssetEvents>();
builder.Services.AddIntegrationEventHandler<Erp.FixedAssets.Contracts.MijlocFixAnulat, Erp.FixedAssets.Infrastructure.Events.PostFixedAssetEvents>();
builder.Services.AddIntegrationEventHandler<Erp.FixedAssets.Contracts.InvestitieCostAdaugat, Erp.FixedAssets.Infrastructure.Events.PostFixedAssetEvents>();
builder.Services.AddIntegrationEventHandler<Erp.FixedAssets.Contracts.InvestitieCostStornat, Erp.FixedAssets.Infrastructure.Events.PostFixedAssetEvents>();
builder.Services.AddIntegrationEventHandler<Erp.FixedAssets.Contracts.AmortizareCalculata, Erp.FixedAssets.Infrastructure.Events.PostFixedAssetEvents>();
builder.Services.AddIntegrationEventHandler<Erp.FixedAssets.Contracts.AmortizareStornata, Erp.FixedAssets.Infrastructure.Events.PostFixedAssetEvents>();
builder.Services.AddIntegrationEventHandler<Erp.FixedAssets.Contracts.MijlocFixModificat, Erp.FixedAssets.Infrastructure.Events.PostFixedAssetEvents>();
builder.Services.AddIntegrationEventHandler<Erp.FixedAssets.Contracts.MijlocFixMutat, Erp.FixedAssets.Infrastructure.Events.PostFixedAssetEvents>();
builder.Services.AddIntegrationEventHandler<Erp.FixedAssets.Contracts.MijloaceFixeRepartizate, Erp.FixedAssets.Infrastructure.Events.PostFixedAssetEvents>();
builder.Services.AddIntegrationEventHandler<Erp.FixedAssets.Contracts.MijlocFixIesit, Erp.FixedAssets.Infrastructure.Events.PostFixedAssetEvents>();
builder.Services.AddIntegrationEventHandler<Erp.FixedAssets.Contracts.ObiectInventarDatInFolosinta, Erp.FixedAssets.Infrastructure.Events.PostFixedAssetEvents>();
builder.Services.AddIntegrationEventHandler<Erp.FixedAssets.Contracts.BunTertMiscat, Erp.FixedAssets.Infrastructure.Events.PostFixedAssetEvents>();
builder.Services.AddIntegrationEventHandler<Erp.FixedAssets.Contracts.ObiectInventarScosDinFolosinta, Erp.FixedAssets.Infrastructure.Events.PostFixedAssetEvents>();
builder.Services.AddIntegrationEventHandler<Erp.FixedAssets.Contracts.ObiectInventarMutat, Erp.FixedAssets.Infrastructure.Events.PostFixedAssetEvents>();
// Mijloace fixe M2.4b: diferenta de pret NIR -> factura (MFI-ADJ) si generarea automata a fiselor din factura sau NIR (IntakeFromInvoiceMode 2 si 3).
builder.Services.AddIntegrationEventHandler<Erp.Purchasing.Contracts.DiferentaPretFactura, Erp.FixedAssets.Infrastructure.Events.AdjustAssetsOnPriceDifference>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Settlement.FacturaFurnizorValidata, Erp.FixedAssets.Infrastructure.Events.GenerateIntakesOnInvoice>();
builder.Services.AddIntegrationEventHandler<Erp.Purchasing.Contracts.ReceptieNIRValidata, Erp.FixedAssets.Infrastructure.Events.GenerateIntakesOnReceipt>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Settlement.FacturaAchitata, Erp.Sales.Infrastructure.Orders.RecheckCreditOnPayment>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Settlement.FacturaAchitata, Erp.Purchasing.Infrastructure.Events.RecordSupplierInvoicePayment>();
// 02.04, A7 5.2: loturile respinse din carantina si retragerile cu sursa furnizorul intra in nota de calitate a furnizorului.
builder.Services.AddIntegrationEventHandler<Erp.Inventory.Contracts.LotStareSchimbata, Erp.Purchasing.Infrastructure.Events.RecordRejectedLot>();
builder.Services.AddIntegrationEventHandler<Erp.Inventory.Contracts.RetragereValidata, Erp.Purchasing.Infrastructure.Events.RecordSupplierRecall>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Settlement.PenalitatiCalculate, Erp.Sales.Infrastructure.Invoices.CreatePenaltyInvoices>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Treasury.IncasareInregistrata, Erp.Sales.Infrastructure.Proformas.LinkProformaOnReceipt>();
builder.Services.AddIntegrationEventHandler<Erp.Inventory.Contracts.RezervareNeacoperita, Erp.Sales.Infrastructure.Orders.RecalculateRiskOnReservation>();
builder.Services.AddIntegrationEventHandler<Erp.Inventory.Contracts.RezervareAlocata, Erp.Sales.Infrastructure.Orders.RecalculateRiskOnReservation>();
builder.Services.AddIntegrationEventHandler<Erp.Inventory.Contracts.RezervareModificata, Erp.Sales.Infrastructure.Orders.RecalculateRiskOnReservation>();
builder.Services.AddIntegrationEventHandler<Erp.Inventory.Contracts.RezervarePreluata, Erp.Sales.Infrastructure.Orders.NotifyOrderAgent>();
builder.Services.AddIntegrationEventHandler<Erp.Inventory.Contracts.RezervareAlocata, Erp.Sales.Infrastructure.Orders.NotifyOrderAgent>();
builder.Services.AddIntegrationEventHandler<Erp.Inventory.Contracts.RezervareNeacoperita, Erp.Sales.Infrastructure.Orders.NotifyOrderAgent>();
builder.Services.AddIntegrationEventHandler<Erp.Inventory.Contracts.RezervariAproapeDeExpirare, Erp.Sales.Infrastructure.Orders.NotifyOrderAgent>();
// Contarea avizului si a stornarii lui (02.03, V4 3.3, 3.8): 418 = 707 + 4428 prin C2.
builder.Services.AddIntegrationEventHandler<Erp.Sales.Contracts.LivrareEfectuata, Erp.Sales.Infrastructure.DeliveryNotes.PostDeliveryEvents>();
builder.Services.AddIntegrationEventHandler<Erp.Sales.Contracts.AvizStornat, Erp.Sales.Infrastructure.DeliveryNotes.PostDeliveryEvents>();
// Livrarea (02.03, V4 3.1, 3.7): raspunsul e-Transport (UIT sau erori) si dispozitia de refacut cand rezervarea specifica a unei alegeri ramane fara marfa.
builder.Services.AddIntegrationEventHandler<Erp.Sales.Contracts.ETransportRaspuns, Erp.Sales.Infrastructure.DeliveryOrders.SaveETransportResponse>();
builder.Services.AddIntegrationEventHandler<Erp.Sales.Contracts.EFacturaTrimisa, Erp.Sales.Infrastructure.EInvoices.SaveEInvoiceUploaded>();
builder.Services.AddIntegrationEventHandler<Erp.Sales.Contracts.EFacturaValidata, Erp.Sales.Infrastructure.EInvoices.SaveEInvoiceValidated>();
builder.Services.AddIntegrationEventHandler<Erp.Sales.Contracts.EFacturaRespinsa, Erp.Sales.Infrastructure.EInvoices.SaveEInvoiceRejected>();
builder.Services.AddIntegrationEventHandler<Erp.Sales.Contracts.EFacturaEroareTransmitere, Erp.Sales.Infrastructure.EInvoices.SaveEInvoiceTransmissionError>();
builder.Services.AddIntegrationEventHandler<Erp.Integrations.Contracts.MesajCumparatorSPV, Erp.Sales.Infrastructure.EInvoices.NotifyBuyerMessage>();
builder.Services.AddIntegrationEventHandler<Erp.Integrations.Contracts.FacturaDescarcataSPV, Erp.Purchasing.Infrastructure.Events.ImportSpvInvoice>();
builder.Services.AddIntegrationEventHandler<Erp.Inventory.Contracts.RezervareNeacoperita, Erp.Sales.Infrastructure.DeliveryOrders.ReworkDeliveryOrderOnReservation>();
// Vanzari V7 (5.2): corectia de cost si incasarea trec pe randurile de vanzare.
builder.Services.AddIntegrationEventHandler<Erp.Inventory.Contracts.CostStocAjustat, Erp.Sales.Infrastructure.Analysis.SalesFactEvents>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Settlement.AlocareInregistrata, Erp.Sales.Infrastructure.Analysis.SalesFactEvents>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Periods.PerioadaContabilaInchisa, Erp.Inventory.Infrastructure.Events.PublishStockMonthClosed>();
builder.Services.AddIntegrationEventHandler<Erp.Inventory.Contracts.LunaStocInchisa, Erp.Sales.Infrastructure.Analysis.FinalizeSalesFactOnClose>();
builder.Services.AddIntegrationEventHandler<Erp.Core.Contracts.PartenerModificat, Erp.Purchasing.Infrastructure.Events.DeactivateCatalogForPartner>();
// Contarea documentelor Achizitiilor (02.04, A4 4.7): NIR-ul, NIR-ul de stornare si returul trimit TVA-ul nefacturat (si, fara Stocuri, marfa) la C2.
builder.Services.AddIntegrationEventHandler<Erp.Purchasing.Contracts.ReceptieNIRValidata, Erp.Purchasing.Infrastructure.Receipts.PostReceiptEvents>();
builder.Services.AddIntegrationEventHandler<Erp.Purchasing.Contracts.DVIValidat, Erp.Purchasing.Infrastructure.Import.PostCustomsEvents>();
// Inchiderea lunii ingheata instantaneele de performanta ale furnizorilor (02.04 A7 4.1).
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Periods.PerioadaContabilaInchisa, Erp.Purchasing.Infrastructure.Analysis.FreezeSupplierPerformance>();
builder.Services.AddIntegrationEventHandler<Erp.Purchasing.Contracts.DVIStornat, Erp.Purchasing.Infrastructure.Import.PostCustomsReversalEvents>();
builder.Services.AddIntegrationEventHandler<Erp.Purchasing.Contracts.ReceptieNIRStornata, Erp.Purchasing.Infrastructure.Receipts.PostReceiptReversalEvents>();
builder.Services.AddIntegrationEventHandler<Erp.Purchasing.Contracts.ReturFurnizorValidat, Erp.Purchasing.Infrastructure.Returns.PostReturnEvents>();
builder.Services.AddIntegrationEventHandler<Erp.Purchasing.Contracts.DiferentaFacturaFurnizorAcceptata, Erp.Purchasing.Infrastructure.Invoices.PostInvoiceDifferenceEvents>();
builder.Services.AddIntegrationEventHandler<Erp.Purchasing.Contracts.ImobilizareReincadrata, Erp.Purchasing.Infrastructure.Invoices.PostAssetReleaseEvents>();
builder.Services.AddIntegrationEventHandler<Erp.Core.Contracts.ArticolModificat, Erp.Inventory.Infrastructure.Events.EnsureItemStockSettings>();
builder.Services.AddIntegrationEventHandler<Erp.Inventory.Contracts.BonuriPOSSincronizate, Erp.Inventory.Infrastructure.Events.PostPosReceipts>();
builder.Services.AddIntegrationEventHandler<Erp.Sales.Contracts.PreturiVanzareModificate, Erp.Inventory.Infrastructure.Events.CreateRetailPriceChanges>();
// Contarea evenimentelor Stocurilor (02.05, S3 3.6): blocul de contare trece la C2 prin IEventAccountingPort.
builder.Services.AddIntegrationEventHandler<Erp.Inventory.Contracts.MiscareStocValidata, Erp.Inventory.Infrastructure.Events.PostStockEvents>();
builder.Services.AddIntegrationEventHandler<Erp.Inventory.Contracts.CostStocAjustat, Erp.Inventory.Infrastructure.Events.PostStockEvents>();
builder.Services.AddIntegrationEventHandler<Erp.Inventory.Contracts.DescarcareAmanuntValidata, Erp.Inventory.Infrastructure.Events.PostStockEvents>();
builder.Services.AddIntegrationEventHandler<Erp.Inventory.Contracts.ModificarePretAmanuntValidata, Erp.Inventory.Infrastructure.Events.PostStockEvents>();
// Notificarile Finantelor (02.01, 4.7).
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Accounting.ContareEsuata, Erp.Finance.Infrastructure.Events.NotifyPostingFailed>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Planning.AlertaCashFlow, Erp.Finance.Infrastructure.Events.NotifyCashFlowAlert>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Treasury.ZiDeCasaLasataDeschisa, Erp.Finance.Infrastructure.Events.NotifyCashDayLeftOpen>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Settlement.FacturaEmisa, Erp.Finance.Infrastructure.Events.RegisterInvoices>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Settlement.FacturaFurnizorValidata, Erp.Finance.Infrastructure.Events.RegisterInvoices>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Settlement.PlataFacturiiFurnizorBlocata, Erp.Finance.Infrastructure.Events.RegisterInvoices>();
// Contarea automata (02.02, C2 4.1): evenimentele cu model de contare devin note validate sau intra in coada „De contat”.
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Settlement.FacturaEmisa, Erp.Finance.Infrastructure.Events.PostEvents>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Settlement.FacturaFurnizorValidata, Erp.Finance.Infrastructure.Events.PostEvents>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Treasury.IncasareInregistrata, Erp.Finance.Infrastructure.Events.PostEvents>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Treasury.PlataInregistrata, Erp.Finance.Infrastructure.Events.PostEvents>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Settlement.TvaLaIncasareExigibil, Erp.Finance.Infrastructure.Events.PostEvents>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Settlement.DiferentaCursInregistrata, Erp.Finance.Infrastructure.Events.PostEvents>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Settlement.CompensareValidata, Erp.Finance.Infrastructure.Events.PostEvents>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Treasury.DecontCheltuieliValidat, Erp.Finance.Infrastructure.Events.PostEvents>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Periods.PerioadaContabilaRedeschisa, Erp.Finance.Infrastructure.Accounting.RetryQueueOnReopen>();
// Declaratiile (02.02, C4 4.1): redeschiderea lunii marcheaza declaratiile depuse „De verificat”; reinchiderea fara schimbari sterge marcajul.
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Periods.PerioadaContabilaRedeschisa, Erp.Finance.Infrastructure.Declarations.MarkTaxReturnsOnReopen>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Periods.PerioadaContabilaInchisa, Erp.Finance.Infrastructure.Declarations.RecheckTaxReturnsOnClose>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Declarations.DeclaratieGenerata, Erp.Finance.Infrastructure.Events.NotifyTaxReturnGenerated>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Declarations.DeclaratieDeVerificat, Erp.Finance.Infrastructure.Events.NotifyTaxReturnReview>();
// Situatiile financiare depuse (02.02, C5 5.1): C3 propune Contabilului sef blocarea anului.
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Reporting.SituatiiFinanciareDepuse, Erp.Finance.Infrastructure.Events.ProposeYearLockOnStatementsSubmitted>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Declarations.ObligatieFiscalaCreata, Erp.Finance.Infrastructure.Declarations.ProposeTaxPayment>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Treasury.PlataInregistrata, Erp.Finance.Infrastructure.Declarations.SettleTaxObligations>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Treasury.DocumentTrezorerieStornat, Erp.Finance.Infrastructure.Declarations.SettleTaxObligations>();
// Soldurile lunare ale stocurilor (02.05, S7 3.2): inchiderea operativa le construieste, redeschiderea le marcheaza de refacut.
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Periods.PerioadaContabilaInchisaOperativ, Erp.Inventory.Infrastructure.Events.StockMonthlyBalanceEvents>();
builder.Services.AddIntegrationEventHandler<Erp.Finance.Contracts.Periods.PerioadaContabilaRedeschisa, Erp.Inventory.Infrastructure.Events.StockMonthlyBalanceEvents>();
builder.Services.AddSingleton(sp => new OutboxProcessorLoop(sp.GetRequiredService<OutboxDispatcher>(),
    TimeSpan.FromSeconds(int.TryParse(builder.Configuration["Outbox:IntervalSeconds"], out var seconds) && seconds > 0 ? seconds : 2),
    sp.GetRequiredService<ILogger<OutboxProcessorLoop>>()));
builder.Services.AddSingleton<IBackgroundProcessingFactory>(sp => new HangfireProcessingFactory(sp.GetRequiredService<JobStorage>(), instance,
    sp.GetRequiredService<IServiceScopeFactory>(), sp.GetRequiredService<OutboxProcessorLoop>()));
builder.Services.AddHostedService(sp => new BackgroundProcessingLifecycle(
    sp.GetRequiredService<IBackgroundProcessingFactory>(),
    sp.GetRequiredService<SchemaVersionGuard>(),
    sp.GetRequiredService<MaintenanceFlag>(),
    sp.GetRequiredService<ILogger<BackgroundProcessingLifecycle>>(),
    TimeProvider.System));

var host = builder.Build();
// Joburile modulelor nelicentiate nu ruleaza (02.01, 4.4 pasul 3): filtrul verifica licenta la fiecare executie.
GlobalJobFilters.Filters.Add(host.Services.GetRequiredService<LicensedJobFilter>());
host.Run();

internal sealed class HangfireProcessingFactory(JobStorage storage, string instance, IServiceScopeFactory scopes, OutboxProcessorLoop outbox)
    : IBackgroundProcessingFactory
{
    // Joburile recurente se inregistreaza la pornirea procesarii, deci numai cu baza compatibila si fara mentenanta (10.4, 10.5).
    public IAsyncDisposable Start()
    {
        var jobs = new RecurringJobManager(storage);
        foreach (var job in WorkerJobs.All)
        {
            job.Register(jobs);
        }

        return new Running(new BackgroundJobServer(
            new BackgroundJobServerOptions
            {
                ServerName = $"ErpWorker-{instance}:{Environment.MachineName}",
                Activator = new ServiceProviderJobActivator(scopes),
            }, storage), outbox.Start());
    }

    private sealed class Running(BackgroundJobServer server, IAsyncDisposable outbox) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await outbox.DisposeAsync().ConfigureAwait(false);
            server.SendStop();
            server.Dispose();
        }
    }
}
