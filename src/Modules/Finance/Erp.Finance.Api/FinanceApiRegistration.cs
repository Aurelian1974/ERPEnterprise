using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Reporting;
using Erp.Finance.Application.Accounts;
using Erp.Finance.Application.Bank;
using Erp.Finance.Application.Declarations;
using Erp.Finance.Application.Fx;
using Erp.Finance.Application.Periods;
using Erp.Finance.Application.Planning;
using Erp.Finance.Domain.Planning;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Application.Treasury;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Api;

public static class FinanceApiRegistration
{
    /// <summary>Serviciile HTTP ale Finantelor: criptarea actului de identitate cu Data Protection-ul gazdei.</summary>
    public static IServiceCollection AddFinanceApi(this IServiceCollection services)
    {
        services.AddSingleton<IPersonIdProtector, PersonIdProtector>();
        return services;
    }

    /// <summary>Endpoint-urile Finantelor, subtiri (NET-03): cererea merge direct in MediatR; firma e cea curenta (antetul cererii).</summary>
    public static IEndpointRouteBuilder MapFinanceApi(this IEndpointRouteBuilder endpoints)
    {
        var finance = endpoints.MapGroup("/api/finance").WithTags("Finance");
        MapTreasuryAccounts(finance);
        MapCash(finance);
        MapCashRegister(finance);
        MapAdvances(finance);
        MapTreasurySettings(finance);
        MapBank(finance);
        return endpoints;
    }

    // Trezorerie › Conturi de trezorerie (02.02, F1 3.1; macheta f1-01).
    private static void MapTreasuryAccounts(RouteGroupBuilder finance)
    {
        finance.MapGet("/treasury-accounts", ([AsParameters] GetTreasuryAccounts query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetTreasuryAccounts").Produces<TreasuryAccountPageDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        finance.MapGet("/treasury-accounts/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetTreasuryAccount(id), ct))
            .WithName("GetTreasuryAccount").Produces<TreasuryAccountDetailDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        finance.MapGet("/treasury-accounts/{id:int}/history", (int id, ISender sender, CancellationToken ct) =>
                sender.Send(new GetTreasuryAccountHistory(id), ct))
            .WithName("GetTreasuryAccountHistory").Produces<IReadOnlyList<FinanceHistoryEntryDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        finance.MapPost("/treasury-accounts", (SaveTreasuryAccount body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateTreasuryAccount").Saves();
        finance.MapPut("/treasury-accounts/{id:int}", (int id, SaveTreasuryAccount body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("UpdateTreasuryAccount").Saves();
    }

    // Trezorerie › Casa si documentele de casa (02.02, F1 3.3 si 4.1; machetele f1-02, f1-03).
    private static void MapCash(RouteGroupBuilder finance)
    {
        finance.MapGet("/cash-desk", ([AsParameters] GetCashDesk query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetCashDesk").Produces<CashDeskDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        finance.MapGet("/cash-documents/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetCashDocument(id), ct))
            .WithName("GetCashDocument").Produces<CashDocumentDetailDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        finance.MapPost("/cash-documents", (SaveCashDocument body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateCashDocument").Saves();
        finance.MapPut("/cash-documents/{id:int}", (int id, SaveCashDocument body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("UpdateCashDocument").Saves();
        finance.MapPost("/cash-documents/{id:int}/delete", (int id, RowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new DeleteCashDocument(id, body.RowVersion), ct))
            .WithName("DeleteCashDocument").Produces<int>().Problems();
        finance.MapPost("/cash-documents/{id:int}/validate", (int id, ValidateCashBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new ValidateCashDocument(id, body.RowVersion, body.ConfirmWarnings), ct))
            .WithName("ValidateCashDocument").Produces<CashValidatedDto>().Problems();
        finance.MapPost("/cash-documents/{id:int}/reverse", (int id, RowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new ReverseCashDocument(id, body.RowVersion), ct))
            .WithName("ReverseCashDocument").Produces<CashValidatedDto>().Problems();
    }

    // Trezorerie › Registrul de casa: inchiderea si redeschiderea zilei (02.02, F1 3.4 si 4.2; macheta f1-04).
    private static void MapCashRegister(RouteGroupBuilder finance)
    {
        finance.MapGet("/cash-register/pdf", ([AsParameters] PrintCashRegister query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("PrintCashRegister").Produces<DownloadedFile>().Problems();
        finance.MapGet("/cash-register/day-pdf", ([AsParameters] DownloadCashDayRegister query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("DownloadCashDayRegister").Produces<DownloadedFile>().Problems();
        finance.MapGet("/cash-register", ([AsParameters] GetCashRegister query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetCashRegister").Produces<CashRegisterDto>().Problems();
        finance.MapPost("/cash-days/close", (CloseCashDay body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CloseCashDay").Produces<CashDayClosedDto>().Problems();
        finance.MapPost("/cash-days/reopen", (ReopenCashDay body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ReopenCashDay").Produces<IReadOnlyList<DateOnly>>().Problems();
    }

    // Trezorerie › Avansuri spre decontare si deconturi de cheltuieli (02.02, F1 3.5, 3.7, 4.4; machetele f1-05, f1-06).
    private static void MapAdvances(RouteGroupBuilder finance)
    {
        finance.MapGet("/cash-advances", ([AsParameters] GetCashAdvances query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetCashAdvances").Produces<CashAdvancePageDto>().Problems();
        finance.MapPost("/cash-advances", (CreateCashAdvance body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CreateCashAdvance").Produces<CashAdvanceCreatedDto>().Problems();
        finance.MapGet("/expense-reports", (ISender sender, CancellationToken ct) => sender.Send(new GetExpenseReports(), ct))
            .WithName("GetExpenseReports").Produces<ExpenseReportPageDto>().Problems();
        finance.MapGet("/expense-reports/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetExpenseReport(id), ct))
            .WithName("GetExpenseReport").Produces<ExpenseReportDetailDto>().Problems();
        finance.MapGet("/expense-reports/supplier-invoices", ([AsParameters] SearchExpenseReportInvoices query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("SearchExpenseReportInvoices").Produces<IReadOnlyList<ExpenseReportInvoiceDto>>().Problems();
        finance.MapPost("/expense-reports", (SaveExpenseReport body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateExpenseReport").Saves();
        finance.MapPut("/expense-reports/{id:int}", (int id, SaveExpenseReport body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("UpdateExpenseReport").Saves();
        // Bonurile atasate decontului (F1 7; RAMAS 2.2).
        finance.MapGet("/expense-reports/{id:int}/receipts", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetExpenseReportReceipts(id), ct))
            .WithName("GetExpenseReportReceipts").Produces<IReadOnlyList<ExpenseReportReceiptDto>>().Problems();
        finance.MapPost("/expense-reports/{id:int}/receipts", (int id, AttachExpenseReportReceipt body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("AttachExpenseReportReceipt").Produces<int>().Problems();
        finance.MapGet("/expense-reports/{id:int}/receipts/{attachmentId:int}", (int id, int attachmentId, ISender sender, CancellationToken ct) =>
                sender.Send(new DownloadExpenseReportReceipt(id, attachmentId), ct))
            .WithName("DownloadExpenseReportReceipt").Produces<DownloadedFile>().Problems();
        finance.MapPost("/expense-reports/{id:int}/submit", (int id, RowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new SubmitExpenseReport(id, body.RowVersion), ct))
            .WithName("SubmitExpenseReport").Saves();
        finance.MapPost("/expense-reports/{id:int}/approve", (int id, RowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new ApproveExpenseReport(id, body.RowVersion), ct))
            .WithName("ApproveExpenseReport").Saves();
        finance.MapPost("/expense-reports/{id:int}/reject", (int id, ReturnExpenseReportBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new RejectExpenseReport(id, body.Reason, body.RowVersion), ct))
            .WithName("RejectExpenseReport").Saves();
        finance.MapPost("/expense-reports/{id:int}/withdraw", (int id, ReturnExpenseReportBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new WithdrawExpenseReport(id, body.Reason, body.RowVersion), ct))
            .WithName("WithdrawExpenseReport").Saves();
        finance.MapPost("/expense-reports/{id:int}/validate", (int id, ValidateExpenseReportBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new ValidateExpenseReport(id, body.RowVersion, body.SettlementTreasuryAccountId), ct))
            .WithName("ValidateExpenseReport").Produces<ExpenseReportValidatedDto>().Problems();
    }

    // Configurare › Finante › Trezorerie (02.02, F1 3.2, 3.6, 3.7; machetele cf-01, cf-02, cf-03).
    private static void MapTreasurySettings(RouteGroupBuilder finance)
    {
        finance.MapGet("/operation-types", (ISender sender, CancellationToken ct) => sender.Send(new GetOperationTypes(), ct))
            .WithName("GetOperationTypes").Produces<IReadOnlyList<OperationTypeDto>>().Problems();
        finance.MapPost("/operation-types", (SaveOperationType body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateOperationType").Saves();
        finance.MapPut("/operation-types/{id:int}", (int id, SaveOperationType body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateOperationType").Saves();
        finance.MapGet("/expense-types", (ISender sender, CancellationToken ct) => sender.Send(new GetExpenseTypes(), ct))
            .WithName("GetExpenseTypes").Produces<IReadOnlyList<ExpenseTypeDto>>().Problems();
        finance.MapPost("/expense-types", (SaveExpenseType body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateExpenseType").Saves();
        finance.MapPut("/expense-types/{id:int}", (int id, SaveExpenseType body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateExpenseType").Saves();
        finance.MapGet("/cash-limits", (ISender sender, CancellationToken ct) => sender.Send(new GetCashLimitRules(), ct))
            .WithName("GetCashLimitRules").Produces<IReadOnlyList<CashLimitRuleDto>>().Problems();
        finance.MapPost("/cash-limits", (SaveCashLimitRule body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateCashLimitRule").Saves();
        finance.MapPut("/cash-limits/{id:int}", (int id, SaveCashLimitRule body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateCashLimitRule").Saves();
    }

    // Extrase bancare si profile de format (02.02, F2 3.1, 3.3, 4.1; machetele f2-01, f2-02, cf-04).
    private static void MapBank(RouteGroupBuilder finance)
    {
        finance.MapGet("/bank-statements", ([AsParameters] GetBankStatements query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetBankStatements").Produces<IReadOnlyList<BankStatementItemDto>>().Problems();
        finance.MapGet("/bank-statements/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetBankStatement(id), ct))
            .WithName("GetBankStatement").Produces<BankStatementDetailDto>().Problems();
        // Dupa import (tranzactia lui e inchisa), potrivirea automata ruleaza pe fiecare extras, in tranzactia ei (F2 4.1 pasul 5), daca
        // utilizatorul are dreptul de reconciliere.
        finance.MapPost("/bank-statements/import", async (ImportBankStatement body, ISender sender,
                [Microsoft.AspNetCore.Mvc.FromServices] Erp.Core.Contracts.ICurrentContext context, CancellationToken ct) =>
            {
                var result = await sender.Send(body, ct);
                if (context.HasPermission(FinancePermissions.BankStatementReconcile))
                {
                    foreach (var statement in result.Statements)
                    {
                        await sender.Send(new RunAutoMatching(statement.BankStatementId), ct);
                    }
                }

                return result;
            })
            .WithName("ImportBankStatement").Produces<BankImportResultDto>().Problems();
        finance.MapPost("/bank-statements/auto-match", (RunAutoMatching body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("RunAutoMatching").Produces<MatchingResultDto>().Problems();
        finance.MapGet("/matching-rules", (ISender sender, CancellationToken ct) => sender.Send(new GetMatchingRules(), ct))
            .WithName("GetMatchingRules").Produces<IReadOnlyList<MatchingRuleDto>>().Problems();
        finance.MapPost("/matching-rules", (SaveMatchingRule body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateMatchingRule").Saves();
        finance.MapPut("/matching-rules/{id:int}", (int id, SaveMatchingRule body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateMatchingRule").Saves();
        finance.MapPost("/matching-rules/reorder", (ReorderMatchingRules body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ReorderMatchingRules").Produces<bool>().Problems();
        // Decontari cu partenerii (F3 6, 8): solduri, partide deschise, alocari, litigii, blocari, profil financiar.
        finance.MapGet("/partners/{partnerId:int}/balance", (int partnerId, PartnerRole? role, DateOnly? asOf, ISender sender, CancellationToken ct) =>
                sender.Send(new GetPartnerBalance(partnerId, role, asOf), ct))
            .WithName("GetPartnerBalance").Produces<IReadOnlyList<PartnerBalanceDto>>().Problems();
        finance.MapGet("/partners/{partnerId:int}/open-items", (int partnerId, PartnerRole? role, bool? onlyOpen, DateOnly? from, DateOnly? to, ISender sender,
                CancellationToken ct) => sender.Send(new GetOpenItems(partnerId, role, onlyOpen ?? true, from, to), ct))
            .WithName("GetOpenItems").Produces<IReadOnlyList<OpenItemListDto>>().Problems();
        finance.MapGet("/partners/{partnerId:int}/allocations", (int partnerId, PartnerRole? role, ISender sender, CancellationToken ct) =>
                sender.Send(new GetPartnerAllocations(partnerId, role), ct))
            .WithName("GetPartnerAllocations").Produces<IReadOnlyList<PartnerAllocationDto>>().Problems();
        finance.MapPost("/payment-orders/from-invoices", (CreatePaymentOrdersFromInvoices body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CreatePaymentOrdersFromInvoices").Produces<IReadOnlyList<int>>().Problems();
        // Compensari (F3 3.4, 4.4; macheta f3-05).
        finance.MapGet("/compensations", (int? year, CompensationStatus? status, bool? withoutSigned, string? search, ISender sender, CancellationToken ct) =>
                sender.Send(new GetCompensations(year, status, withoutSigned ?? false, search), ct))
            .WithName("GetCompensations").Produces<IReadOnlyList<CompensationItemDto>>().Problems();
        finance.MapGet("/compensations/proposals", (ISender sender, CancellationToken ct) => sender.Send(new GetCompensationProposals(), ct))
            .WithName("GetCompensationProposals").Produces<IReadOnlyList<CompensationProposalDto>>().Problems();
        finance.MapGet("/compensations/propose", (int partnerId, string currencyCode, ISender sender, CancellationToken ct) =>
                sender.Send(new ProposeCompensation(partnerId, currencyCode), ct))
            .WithName("ProposeCompensation").Produces<IReadOnlyList<CompensationLineInput>>().Problems();
        finance.MapGet("/compensations/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetCompensation(id), ct))
            .WithName("GetCompensation").Produces<CompensationDetailDto>().Problems();
        finance.MapPost("/compensations", (SaveCompensation body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateCompensation").Saves();
        finance.MapPut("/compensations/{id:int}", (int id, SaveCompensation body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateCompensation").Saves();
        finance.MapPost("/compensations/{id:int}/delete", (int id, DeleteCompensation body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("DeleteCompensation").Produces<bool>().Problems();
        finance.MapPost("/compensations/{id:int}/validate", (int id, ValidateCompensation body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ValidateCompensation").Saves();
        finance.MapPost("/compensations/{id:int}/reverse", (int id, ReverseCompensation body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ReverseCompensation").Saves();
        finance.MapPost("/compensations/{id:int}/signed", (int id, AttachCompensationScan body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("AttachCompensationScan").Saves();
        finance.MapGet("/compensations/{id:int}/signed", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetCompensationScan(id), ct))
            .WithName("GetCompensationScan").Produces<DownloadedFile>().Problems();
        finance.MapGet("/compensations/{id:int}/pdf", (int id, ISender sender, CancellationToken ct) => sender.Send(new PrintCompensation(id), ct))
            .WithName("PrintCompensation").Produces<DownloadedFile>().Problems();
        // Confirmari de sold (F3 3.9, 4.6; macheta f3-07).
        finance.MapGet("/balance-confirmations", (int? batchId, ISender sender, CancellationToken ct) => sender.Send(new GetBalanceConfirmations(batchId), ct))
            .WithName("GetBalanceConfirmations").Produces<BalanceConfirmationsDto>().Problems();
        finance.MapPost("/balance-confirmations", (GenerateBalanceConfirmations body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("GenerateBalanceConfirmations").Produces<int>().Problems();
        finance.MapPost("/balance-confirmations/batches/{batchId:int}/send", (int batchId, SendBalanceConfirmations body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { BatchId = batchId }, ct))
            .WithName("SendBalanceConfirmations").Produces<BalanceConfirmationsSent>().Problems();
        finance.MapPost("/balance-confirmations/{id:int}/response", (int id, RecordBalanceConfirmationResponse body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("RecordBalanceConfirmationResponse").Saves();
        finance.MapGet("/balance-confirmations/{id:int}/pdf", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetBalanceConfirmationPdf(id), ct))
            .WithName("GetBalanceConfirmationPdf").Produces<DownloadedFile>().Problems();
        finance.MapGet("/balance-confirmations/{id:int}/response-file", (int id, ISender sender, CancellationToken ct) =>
                sender.Send(new GetBalanceConfirmationResponseFile(id), ct))
            .WithName("GetBalanceConfirmationResponseFile").Produces<DownloadedFile>().Problems();
        // Penalitati de intarziere si ratele de referinta (F3 3.10, 4.7; macheta f3-08).
        finance.MapGet("/penalties", (int? year, PenaltyStatus? status, ISender sender, CancellationToken ct) => sender.Send(new GetPenaltyCalculations(year, status), ct))
            .WithName("GetPenaltyCalculations").Produces<IReadOnlyList<PenaltyCalculationItemDto>>().Problems();
        finance.MapGet("/penalties/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetPenaltyCalculation(id), ct))
            .WithName("GetPenaltyCalculation").Produces<PenaltyCalculationDto>().Problems();
        finance.MapPost("/penalties", (CalculatePenalties body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CalculatePenalties").Saves();
        finance.MapPost("/penalties/{id:int}/recalculate", (int id, RecalculatePenalties body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("RecalculatePenalties").Saves();
        finance.MapPost("/penalties/{id:int}/remove-lines", (int id, RemovePenaltyLines body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("RemovePenaltyLines").Saves();
        finance.MapPost("/penalties/{id:int}/approve", (int id, ApprovePenaltyCalculation body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ApprovePenaltyCalculation").Saves();
        finance.MapPost("/penalties/{id:int}/cancel", (int id, CancelPenaltyCalculation body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("CancelPenaltyCalculation").Saves();
        finance.MapGet("/reference-rates", (ISender sender, CancellationToken ct) => sender.Send(new GetReferenceRates(), ct))
            .WithName("GetReferenceRates").Produces<IReadOnlyList<ReferenceRateDto>>().Problems();
        finance.MapPost("/reference-rates", (SaveReferenceRate body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveReferenceRate").Produces<bool>().Problems();
        // Soldurile initiale (F3 4.9; mecanismul de import 02.01, 4.8): sablon, incarcare si validare, confirmare in loturi, randuri cu erori.
        finance.MapGet("/opening-balances/template", (ISender sender, CancellationToken ct) => sender.Send(new GetOpeningBalanceTemplate(), ct))
            .WithName("GetOpeningBalanceTemplate").Produces<DownloadedFile>().Problems();
        finance.MapPost("/opening-balances", (UploadOpeningBalances body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("UploadOpeningBalances").Produces<OpeningImportDto>().Problems();
        finance.MapGet("/opening-balances/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetOpeningBalanceImport(id), ct))
            .WithName("GetOpeningBalanceImport").Produces<OpeningImportDto>().Problems();
        finance.MapGet("/opening-balances/{id:int}/errors", (int id, ISender sender, CancellationToken ct) => sender.Send(new DownloadOpeningBalanceErrors(id), ct))
            .WithName("DownloadOpeningBalanceErrors").Produces<DownloadedFile>().Problems();
        finance.MapPost("/opening-balances/{id:int}/cancel", (int id, ISender sender, CancellationToken ct) => sender.Send(new CancelOpeningBalanceImport(id), ct))
            .WithName("CancelOpeningBalanceImport").Produces<OpeningImportDto>().Problems();
        // Confirmarea: loturi de cate 500 de randuri, fiecare in tranzactia lui (02.01, 4.8 pasul 4); un lot esuat lasa importul partial.
        finance.MapPost("/opening-balances/{id:int}/confirm", async (int id, ISender sender, CancellationToken ct) =>
            {
                try
                {
                    while (!(await sender.Send(new ImportOpeningOpenItems(id), ct)).Done)
                    {
                    }
                }
                catch (ErpException ex) when (ex.Code is not ("CORE_IMPORT_NOT_PENDING" or "CORE_ENTITY_NOT_FOUND" or CoreErrorCodes.Forbidden))
                {
                    return await sender.Send(new FailOpeningBalanceImport(id, ex.Message), CancellationToken.None);
                }

                return await sender.Send(new GetOpeningBalanceImport(id), ct);
            })
            .WithName("ConfirmOpeningBalanceImport").Produces<OpeningImportDto>().Problems();
        // Propunerile de plata (F5 3.1–3.3, 4.1–4.3; machetele f5-01, f5-02, cf-09).
        finance.MapGet("/payment-proposals", (ProposalStatus? status, bool? pendingForMe, ISender sender, CancellationToken ct) =>
                sender.Send(new GetPaymentProposals(status, pendingForMe ?? false), ct))
            .WithName("GetPaymentProposals").Produces<IReadOnlyList<ProposalItemDto>>().Problems();
        finance.MapGet("/payment-proposals/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetPaymentProposal(id), ct))
            .WithName("GetPaymentProposal").Produces<ProposalDto>().Problems();
        finance.MapPost("/payment-proposals", (BuildPaymentProposal body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("BuildPaymentProposal").Saves();
        finance.MapPut("/payment-proposals/{id:int}", (int id, SavePaymentProposal body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("SavePaymentProposal").Saves();
        finance.MapPost("/payment-proposals/{id:int}/delete", (int id, DeletePaymentProposal body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("DeletePaymentProposal").Produces<bool>().Problems();
        finance.MapPost("/payment-proposals/{id:int}/submit", (int id, SubmitPaymentProposal body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("SubmitPaymentProposal").Saves();
        finance.MapPost("/payment-proposals/{id:int}/withdraw", (int id, WithdrawPaymentProposal body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("WithdrawPaymentProposal").Saves();
        finance.MapPost("/payment-proposals/{id:int}/decide", (int id, DecidePaymentProposal body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("DecidePaymentProposal").Saves();
        finance.MapPost("/payment-proposals/{id:int}/generate", (int id, ISender sender, CancellationToken ct) => sender.Send(new GeneratePaymentOrders(id), ct))
            .WithName("GeneratePaymentOrders").Produces<GeneratedOrdersDto>().Problems();
        finance.MapGet("/payment-approval-rules", (ISender sender, CancellationToken ct) => sender.Send(new GetPaymentApprovalRules(), ct))
            .WithName("GetPaymentApprovalRules").Produces<ApprovalRulesDto>().Problems();
        finance.MapPut("/payment-approval-rules", (SavePaymentApprovalRules body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SavePaymentApprovalRules").Produces<ApprovalRulesDto>().Problems();
        // Prognoza de cash-flow (F5 3.4, 3.5, 4.4; machetele f5-03, cf-10).
        finance.MapGet("/cash-flow/forecast", (DateOnly? from, DateOnly? to, Granularity? granularity, int? treasuryAccountId, string? currencyCode, bool? prudent,
                int? extraDays, ISender sender, CancellationToken ct) =>
                sender.Send(new GetCashFlowForecast(from, to, granularity ?? Granularity.Week, treasuryAccountId, currencyCode, prudent ?? false, extraDays ?? 0), ct))
            .WithName("GetCashFlowForecast").Produces<CashFlowForecastDto>().Problems();
        finance.MapGet("/cash-flow/categories", (ISender sender, CancellationToken ct) => sender.Send(new GetCashFlowCategories(), ct))
            .WithName("GetCashFlowCategories").Produces<IReadOnlyList<CashFlowCategoryDto>>().Problems();
        finance.MapGet("/cash-flow/plan-items", (bool? includeInactive, ISender sender, CancellationToken ct) =>
                sender.Send(new GetCashFlowPlanItems(includeInactive ?? false), ct))
            .WithName("GetCashFlowPlanItems").Produces<IReadOnlyList<CashFlowPlanItemDto>>().Problems();
        finance.MapPost("/cash-flow/plan-items", (SaveCashFlowPlanItem body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateCashFlowPlanItem").Produces<int>().Problems();
        finance.MapPut("/cash-flow/plan-items/{id:int}", (int id, SaveCashFlowPlanItem body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateCashFlowPlanItem").Produces<int>().Problems();
        finance.MapDelete("/cash-flow/plan-items/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new DeleteCashFlowPlanItem(id), ct))
            .WithName("DeleteCashFlowPlanItem").Produces<bool>().Problems();
        finance.MapGet("/cash-flow/delay-buckets", (ISender sender, CancellationToken ct) => sender.Send(new GetPaymentDelayBuckets(), ct))
            .WithName("GetPaymentDelayBuckets").Produces<IReadOnlyList<DelayBucketDto>>().Problems();
        finance.MapPut("/cash-flow/delay-buckets", (SavePaymentDelayBuckets body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SavePaymentDelayBuckets").Produces<IReadOnlyList<DelayBucketDto>>().Problems();
        finance.MapGet("/cash-flow/settings", (ISender sender, CancellationToken ct) => sender.Send(new GetForecastSettings(), ct))
            .WithName("GetForecastSettings").Produces<ForecastSettingsDto>().Problems();
        finance.MapPut("/cash-flow/settings", (SaveForecastSettings body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveForecastSettings").Produces<ForecastSettingsDto>().Problems();
        finance.MapPost("/cash-flow/payment-behavior/recalculate", (ISender sender, CancellationToken ct) => sender.Send(new RecalculatePaymentBehavior(), ct))
            .WithName("RecalculatePaymentBehavior").Produces<int>().Problems();
        finance.MapGet("/cash-flow/snapshots", (ISender sender, CancellationToken ct) => sender.Send(new GetCashFlowSnapshots(), ct))
            .WithName("GetCashFlowSnapshots").Produces<IReadOnlyList<CashFlowSnapshotItemDto>>().Problems();
        finance.MapPost("/cash-flow/snapshots", (TakeCashFlowSnapshot body, ISender sender, CancellationToken ct) => sender.Send(body with { IsAutomatic = false }, ct))
            .WithName("TakeCashFlowSnapshot").Produces<int>().Problems();
        finance.MapGet("/cash-flow/snapshots/{id:int}/vs-actual", (int id, ISender sender, CancellationToken ct) =>
                sender.Send(new GetCashFlowForecastVsActual(id), ct))
            .WithName("GetCashFlowForecastVsActual").Produces<CashFlowVsActualDto>().Problems();
        finance.MapGet("/cash-flow/snapshots/{id:int}/vs-actual/documents", (int id, DateOnly periodStart, int? categoryId, ISender sender, CancellationToken ct) =>
                sender.Send(new GetCashFlowActualDocuments(id, periodStart, categoryId), ct))
            .WithName("GetCashFlowActualDocuments").Produces<CashFlowActualDocumentsDto>().Problems();
        finance.MapGet("/cash-flow/alert-rules", (ISender sender, CancellationToken ct) => sender.Send(new GetCashFlowAlertRules(), ct))
            .WithName("GetCashFlowAlertRules").Produces<IReadOnlyList<CashFlowAlertRuleDto>>().Problems();
        finance.MapPut("/cash-flow/alert-rules", (SaveCashFlowAlertRules body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveCashFlowAlertRules").Produces<IReadOnlyList<CashFlowAlertRuleDto>>().Problems();
        // Planul de conturi (C1 3.1–3.3; macheta c1-01).
        finance.MapGet("/charts", (ISender sender, CancellationToken ct) => sender.Send(new GetCharts(), ct))
            .WithName("GetCharts").Produces<IReadOnlyList<ChartDto>>().Problems();
        finance.MapGet("/gl-accounts", (int? chartId, bool? includeInactive, ISender sender, CancellationToken ct) =>
                sender.Send(new GetGlAccounts(chartId, includeInactive ?? false), ct))
            .WithName("GetGlAccounts").Produces<IReadOnlyList<GlAccountItemDto>>().Problems();
        finance.MapGet("/gl-accounts/import-template", (ISender sender, CancellationToken ct) => sender.Send(new GetGlAccountImportTemplate(), ct))
            .WithName("GetGlAccountImportTemplate").Produces<DownloadedFile>().Problems();
        finance.MapPost("/gl-accounts/import", (ImportGlAccounts body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ImportGlAccounts").Produces<GlAccountImportDto>().Problems();
        finance.MapGet("/gl-accounts/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetGlAccount(id), ct))
            .WithName("GetGlAccount").Produces<GlAccountDetailDto>().Problems();
        finance.MapPost("/gl-accounts", (SaveGlAccount body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateGlAccount").Produces<FinanceSaved>().Problems();
        finance.MapPut("/gl-accounts/{id:int}", (int id, SaveGlAccount body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateGlAccount").Produces<FinanceSaved>().Problems();
        finance.MapPut("/gl-accounts/{id:int}/active", (int id, SetGlAccountActive body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("SetGlAccountActive").Produces<FinanceSaved>().Problems();
        finance.MapPost("/gl-accounts/{id:int}/split", (int id, SplitAccount body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { AccountId = id }, ct))
            .WithName("SplitGlAccount").Produces<AccountSplitResult>().Problems();
        finance.MapPut("/gl-accounts/{id:int}/dimension-rules", (int id, SaveGlAccountDimensionRules body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { AccountId = id }, ct))
            .WithName("SaveGlAccountDimensionRules").Produces<bool>().Problems();
        // Planurile alternative si regulile de mapare (C1 3.5, 4.2, 4.5; machetele c1-02…c1-04).
        finance.MapGet("/charts/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetAltChart(id), ct))
            .WithName("GetAltChart").Produces<AltChartDto>().Problems();
        finance.MapPost("/charts", (SaveAltChart body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateAltChart").Produces<FinanceSaved>().Problems();
        finance.MapPut("/charts/{id:int}", (int id, SaveAltChart body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateAltChart").Produces<FinanceSaved>().Problems();
        finance.MapPost("/charts/{id:int}/accounts", (int id, SaveAltGlAccount body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = null, ChartId = id }, ct))
            .WithName("CreateAltGlAccount").Produces<FinanceSaved>().Problems();
        finance.MapPut("/charts/{id:int}/accounts/{accountId:int}", (int id, int accountId, SaveAltGlAccount body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = accountId, ChartId = id }, ct))
            .WithName("UpdateAltGlAccount").Produces<FinanceSaved>().Problems();
        finance.MapPost("/charts/{id:int}/accounts/import", (int id, ImportAltGlAccounts body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { ChartId = id }, ct))
            .WithName("ImportAltGlAccounts").Produces<GlAccountImportDto>().Problems();
        finance.MapGet("/charts/rules/import-template", (ISender sender, CancellationToken ct) => sender.Send(new GetMappingRuleImportTemplate(), ct))
            .WithName("GetMappingRuleImportTemplate").Produces<DownloadedFile>().Problems();
        finance.MapPost("/charts/{id:int}/rules/import", (int id, ImportMappingRulesFromExcel body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { ChartId = id }, ct))
            .WithName("ImportMappingRulesFromExcel").Produces<GlAccountImportDto>().Problems();
        finance.MapGet("/charts/{id:int}/rules", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetMappingRules(id), ct))
            .WithName("GetMappingRules").Produces<IReadOnlyList<MappingRuleDto>>().Problems();
        finance.MapPost("/charts/{id:int}/rules", (int id, SaveMappingRule body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = null, ChartId = id }, ct))
            .WithName("CreateMappingRule").Produces<FinanceSaved>().Problems();
        finance.MapPut("/charts/{id:int}/rules/{ruleId:int}", (int id, int ruleId, SaveMappingRule body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = ruleId, ChartId = id }, ct))
            .WithName("UpdateMappingRule").Produces<FinanceSaved>().Problems();
        finance.MapPut("/charts/{id:int}/rules/order", (int id, ReorderMappingRules body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { ChartId = id }, ct))
            .WithName("ReorderMappingRules").Produces<bool>().Problems();
        finance.MapGet("/charts/{id:int}/simulate", (int id, string accountCode, byte? side, int? partnerId, int? costCenterId, int? projectId,
                int? warehouseId, int? siteId, int? itemGroupId, string? currencyCode, DateOnly? onDate, ISender sender, CancellationToken ct) =>
                sender.Send(new SimulateMapping(id, accountCode, side ?? 0, partnerId, costCenterId, projectId, warehouseId, siteId, itemGroupId, currencyCode,
                    onDate), ct))
            .WithName("SimulateMapping").Produces<SimulationDto>().Problems();
        finance.MapGet("/charts/{id:int}/check", (int id, ISender sender, CancellationToken ct) => sender.Send(new CheckMapping(id), ct))
            .WithName("CheckMapping").Produces<MappingCheckDto>().Problems();
        // Rezultatul maparii (C1 3.6, 4.4, 4.5): recalcularea (cerere pusa in coada jobului de fundal), inghetarea lunilor si nemapatele.
        finance.MapGet("/charts/{id:int}/recalculation", (int id, DateOnly from, DateOnly to, ISender sender, CancellationToken ct) =>
                sender.Send(new PreviewAltRecalculation(id, from, to), ct))
            .WithName("PreviewAltRecalculation").Produces<IReadOnlyList<AltMonthDto>>().Problems();
        finance.MapPost("/charts/{id:int}/recalculation", (int id, RecalculateAltMapping body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { ChartId = id }, ct))
            .WithName("RecalculateAltMapping").Produces<AltMappingRequestDto>().Problems();
        finance.MapGet("/charts/{id:int}/recalculation/requests", (int id, ISender sender, CancellationToken ct) =>
                sender.Send(new GetAltMappingRequests(id), ct))
            .WithName("GetAltMappingRequests").Produces<IReadOnlyList<AltMappingRequestDto>>().Problems();
        finance.MapPost("/charts/{id:int}/freeze", (int id, SetAltPeriodFrozen body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { ChartId = id }, ct))
            .WithName("SetAltPeriodFrozen").Produces<bool>().Problems();
        finance.MapGet("/charts/{id:int}/unmapped", (int id, DateOnly from, DateOnly to, ISender sender, CancellationToken ct) =>
                sender.Send(new GetUnmappedAccounts(id, from, to), ct))
            .WithName("GetUnmappedAccounts").Produces<IReadOnlyList<UnmappedAccountDto>>().Problems();
        finance.MapGet("/gl-account-roles", (ISender sender, CancellationToken ct) => sender.Send(new GetGlAccountRoles(), ct))
            .WithName("GetGlAccountRoles").Produces<IReadOnlyList<RoleAssignmentDto>>().Problems();
        finance.MapPut("/gl-account-roles", (SaveGlAccountRoles body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveGlAccountRoles").Produces<IReadOnlyList<RoleAssignmentDto>>().Problems();
        finance.MapPut("/gl-account-roles/{role}", (string role, SetGlAccountRole body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Role = role }, ct))
            .WithName("SetGlAccountRole").Produces<IReadOnlyList<RoleAssignmentDto>>().Problems();
        // Valorile implicite ale contarii (C1 3.2): centrul de cost implicit al firmei.
        finance.MapGet("/posting-defaults", (ISender sender, CancellationToken ct) => sender.Send(new GetPostingDefaults(), ct))
            .WithName("GetPostingDefaults").Produces<PostingDefaultsDto>().Problems();
        finance.MapPut("/posting-defaults", (SavePostingDefaults body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SavePostingDefaults").Produces<PostingDefaultsDto>().Problems();
        // Perioadele contabile (C3 3.1, 3.2; macheta c3-01).
        finance.MapGet("/periods", (ISender sender, CancellationToken ct) => sender.Send(new GetAccountingPeriods(), ct))
            .WithName("GetAccountingPeriods").Produces<IReadOnlyList<FiscalYearDto>>().Problems();
        finance.MapGet("/periods/{id:int}/history", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetPeriodHistory(id), ct))
            .WithName("GetPeriodHistory").Produces<IReadOnlyList<PeriodHistoryDto>>().Problems();
        finance.MapPost("/fiscal-years", (CreateFiscalYear body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CreateFiscalYear").Produces<int>().Problems();
        finance.MapPost("/periods/{id:int}/soft-close", (int id, SoftClosePeriod body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("SoftClosePeriod").Produces<FinanceSaved>().Problems();
        finance.MapPost("/periods/{id:int}/close", (int id, ClosePeriod body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("ClosePeriod").Produces<FinanceSaved>().Problems();
        finance.MapPost("/periods/{id:int}/reopen", (int id, ReopenPeriod body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("ReopenPeriod").Produces<FinanceSaved>().Problems();
        // Notele contabile (C2 3.5, 3.8, 4.3, 4.5; machetele c2-01, c2-02).
        finance.MapGet("/journals", (ISender sender, CancellationToken ct) => sender.Send(new GetJournals(), ct))
            .WithName("GetJournals").Produces<IReadOnlyList<JournalDto>>().Problems();
        finance.MapGet("/journal-entries", (DateOnly from, DateOnly to, int? journalId, EntrySourceKind? sourceKind, byte? status, string? accountCode,
                string? search, int? skip, int? take, ISender sender, CancellationToken ct) =>
                sender.Send(new SearchJournalEntries(from, to, journalId, sourceKind, status, accountCode, search, skip ?? 0, take ?? 100), ct))
            .WithName("SearchJournalEntries").Produces<JournalEntryPageDto>().Problems();
        // Registrul-jurnal in Excel si tab-urile fisei notei (macheta c2-01).
        finance.MapGet("/journal-register/export", (DateOnly from, DateOnly to, int? journalId, ISender sender, CancellationToken ct) =>
                sender.Send(new ExportJournalRegister(from, to, journalId), ct))
            .WithName("ExportJournalRegister").Produces<DownloadedFile>().Problems();
        finance.MapGet("/journal-entries/{id:long}/context", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetJournalEntryContext(id), ct))
            .WithName("GetJournalEntryContext").Produces<JournalEntryContextDto>().Problems();
        finance.MapGet("/journal-entries/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetJournalEntry(id), ct))
            .WithName("GetJournalEntry").Produces<JournalEntryDto>().Problems();
        finance.MapPost("/journal-entries", (SaveManualEntry body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateManualEntry").Produces<EntrySaved>().Problems();
        finance.MapPut("/journal-entries/{id:long}", (long id, SaveManualEntry body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateManualEntry").Produces<EntrySaved>().Problems();
        finance.MapPost("/journal-entries/{id:long}/validate", (long id, ValidateManualEntry body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ValidateManualEntry").Produces<EntrySaved>().Problems();
        finance.MapDelete("/journal-entries/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new DeleteManualEntry(id), ct))
            .WithName("DeleteManualEntry").Produces<bool>().Problems();
        finance.MapPost("/journal-entries/{id:long}/reverse", (long id, ReverseJournalEntry body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ReverseJournalEntry").Produces<EntrySaved>().Problems();
        // Coada „De contat” si recontarea (C2 3.7, 4.4, 4.6; macheta c2-04).
        finance.MapGet("/posting-queue", (byte? status, ISender sender, CancellationToken ct) => sender.Send(new GetPostingQueue(status), ct))
            .WithName("GetPostingQueue").Produces<IReadOnlyList<PostingQueueItemDto>>().Problems();
        finance.MapPost("/posting-queue/retry", (RetryPostingQueue body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("RetryPostingQueue").Produces<PostingRetryDto>().Problems();
        finance.MapGet("/posting-queue/in-transit", (ISender sender, CancellationToken ct) => sender.Send(new GetPostingInTransit(), ct))
            .WithName("GetPostingInTransit").Produces<PostingInTransitDto>().Problems();
        finance.MapPost("/posting-queue/post-now", (ISender sender, CancellationToken ct) => sender.Send(new PostInTransitNow(), ct))
            .WithName("PostInTransitNow").Produces<PostNowDto>().Problems();
        finance.MapPost("/posting-queue/{id:long}/ignore", (long id, IgnorePostingQueueItem body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("IgnorePostingQueueItem").Produces<bool>().Problems();
        finance.MapGet("/repost/preview", (DateOnly from, DateOnly to, string? eventType, ISender sender, CancellationToken ct) =>
                sender.Send(new PreviewRepost(from, to, eventType), ct))
            .WithName("PreviewRepost").Produces<IReadOnlyList<RepostChangeDto>>().Problems();
        finance.MapPost("/repost", (RepostEntries body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("RepostEntries").Produces<int>().Problems();
        // Modelele de contare (C2 3.2, 4.2; macheta c2-03).
        finance.MapGet("/posting-models", (ISender sender, CancellationToken ct) => sender.Send(new GetPostingModels(), ct))
            .WithName("GetPostingModels").Produces<IReadOnlyList<PostingModelItemDto>>().Problems();
        finance.MapGet("/posting-models/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetPostingModel(id), ct))
            .WithName("GetPostingModel").Produces<PostingModelDto>().Problems();
        finance.MapPost("/posting-models", (CreatePostingModel body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CreatePostingModel").Produces<int>().Problems();
        finance.MapPost("/posting-models/{id:int}/variants", (int id, CreatePostingVariant body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { ModelId = id }, ct))
            .WithName("CreatePostingVariant").Produces<int>().Problems();
        finance.MapPut("/posting-variants/{id:int}/lines", (int id, SavePostingVariantLines body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { VariantId = id }, ct))
            .WithName("SavePostingVariantLines").Produces<CreatedVariant>().Problems();
        // Conditiile, versiunile, oprirea si stergerea variantelor; exportul modelelor (macheta c2-03, Fin 1.23).
        finance.MapPut("/posting-variants/{id:int}", (int id, UpdatePostingVariant body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("UpdatePostingVariant").Produces<CreatedVariant>().Problems();
        finance.MapPut("/posting-variants/{id:int}/active", (int id, SetPostingVariantActive body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("SetPostingVariantActive").Produces<byte[]>().Problems();
        finance.MapPost("/posting-variants/{id:int}/delete", (int id, DeletePostingVariant body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("DeletePostingVariant").Produces<bool>().Problems();
        finance.MapGet("/posting-models/export", (ISender sender, CancellationToken ct) => sender.Send(new ExportPostingModels(), ct))
            .WithName("ExportPostingModels").Produces<DownloadedFile>().Problems();
        // Conturile pe grupe de articole si pe gestiuni (C2 3.3, macheta c2-05).
        finance.MapGet("/item-group-accounts", (ISender sender, CancellationToken ct) => sender.Send(new GetItemGroupAccounts(), ct))
            .WithName("GetItemGroupAccounts").Produces<IReadOnlyList<ItemGroupAccountDto>>().Problems();
        finance.MapPut("/item-group-accounts", (SaveItemGroupAccount body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveItemGroupAccount").Produces<IReadOnlyList<ItemGroupAccountDto>>().Problems();
        finance.MapGet("/warehouse-accounts", (ISender sender, CancellationToken ct) => sender.Send(new GetWarehouseAccounts(), ct))
            .WithName("GetWarehouseAccounts").Produces<IReadOnlyList<WarehouseAccountDto>>().Problems();
        finance.MapPut("/warehouse-accounts", (SaveWarehouseAccount body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveWarehouseAccount").Produces<IReadOnlyList<WarehouseAccountDto>>().Problems();
        finance.MapGet("/journal-entries/{id:long}/simulation", (long id, ISender sender, CancellationToken ct) => sender.Send(new SimulatePosting(id), ct))
            .WithName("SimulatePosting").Produces<PostingSimulationDto>().Problems();
        // Balanta, fisa contului si cartea mare (C5 3.2, 3.3; machetele c5-01, c5-02).
        finance.MapGet("/reports/trial-balance", (DateOnly from, DateOnly to, byte? level, int? chartId, bool? includeClosingEntries, string? accountFilter,
                bool? byPartner, bool? byCostCenter, bool? byProject, ISender sender, CancellationToken ct) =>
                sender.Send(new RunTrialBalance(from, to, level ?? 3, chartId, includeClosingEntries ?? true, accountFilter, byPartner ?? false, byCostCenter ?? false,
                    byProject ?? false), ct))
            .WithName("RunTrialBalance").Produces<TrialBalanceDto>().Problems();
        finance.MapGet("/reports/account-ledger", (string accountCode, DateOnly from, DateOnly to, int? partnerId, int? costCenterId, int? projectId,
                bool? includeClosingEntries, int? skip, int? take, ISender sender, CancellationToken ct) =>
                sender.Send(new GetAccountLedger(accountCode, from, to, partnerId, costCenterId, projectId, includeClosingEntries ?? true, skip ?? 0, take ?? 500), ct))
            .WithName("GetAccountLedger").Produces<AccountLedgerDto>().Problems();
        finance.MapGet("/reports/general-ledger", (int year, int month, ISender sender, CancellationToken ct) => sender.Send(new GetGeneralLedger(year, month), ct))
            .WithName("GetGeneralLedger").Produces<IReadOnlyList<GeneralLedgerAccountDto>>().Problems();
        // Exportul balantei, al fisei si al cartii mari (macheta c5-01, c5-02; Fin 1.24), prin motorul comun de rapoarte; balanta in valuta.
        finance.MapGet("/reports/trial-balance/export", async (DateOnly from, DateOnly to, ReportFormat? format, byte? level, int? chartId, bool? includeClosingEntries,
                string? accountFilter, bool? byPartner, bool? byCostCenter, bool? byProject, ISender sender, CancellationToken ct) =>
                File(await sender.Send(new ExportTrialBalance(from, to, format ?? ReportFormat.Excel, level ?? 3, chartId, includeClosingEntries ?? true, accountFilter,
                    byPartner ?? false, byCostCenter ?? false, byProject ?? false), ct)))
            .WithName("ExportTrialBalance").Produces(StatusCodes.Status200OK).Problems();
        finance.MapGet("/reports/account-ledger/export", async (string accountCode, DateOnly from, DateOnly to, ReportFormat? format, int? partnerId, int? costCenterId,
                int? projectId, bool? includeClosingEntries, ISender sender, CancellationToken ct) =>
                File(await sender.Send(new ExportAccountLedger(accountCode, from, to, format ?? ReportFormat.Excel, partnerId, costCenterId, projectId,
                    includeClosingEntries ?? true), ct)))
            .WithName("ExportAccountLedger").Produces(StatusCodes.Status200OK).Problems();
        finance.MapGet("/reports/general-ledger/export", async (int year, int month, ReportFormat? format, ISender sender, CancellationToken ct) =>
                File(await sender.Send(new ExportGeneralLedger(year, month, format ?? ReportFormat.Pdf), ct)))
            .WithName("ExportGeneralLedger").Produces(StatusCodes.Status200OK).Problems();
        finance.MapGet("/reports/currency-balance", (DateOnly from, DateOnly to, string? accountFilter, ISender sender, CancellationToken ct) =>
                sender.Send(new GetCurrencyBalance(from, to, accountFilter), ct))
            .WithName("GetCurrencyBalance").Produces<IReadOnlyList<CurrencyBalanceRowDto>>().Problems();
        finance.MapGet("/reports/currency-balance/export", async (DateOnly from, DateOnly to, ReportFormat? format, string? accountFilter, ISender sender,
                CancellationToken ct) => File(await sender.Send(new ExportCurrencyBalance(from, to, format ?? ReportFormat.Excel, accountFilter), ct)))
            .WithName("ExportCurrencyBalance").Produces(StatusCodes.Status200OK).Problems();
        // Lista de verificari la inchiderea lunii (C3 3.3, 4.1; macheta c3-02).
        finance.MapGet("/reconciliation", (DateOnly asOf, ISender sender, CancellationToken ct) => sender.Send(new GetReconciliation(asOf), ct))
            .WithName("GetReconciliation").Produces<IReadOnlyList<ReconciliationRowDto>>().Problems();
        // Inchiderea anului (C3 3.6, 4.3; macheta c3-05).
        finance.MapGet("/fiscal-years/{year:int}/close", (int year, ISender sender, CancellationToken ct) => sender.Send(new GetYearClose(year), ct))
            .WithName("GetYearClose").Produces<YearCloseDto>().Problems();
        finance.MapPost("/fiscal-years/{year:int}/legal-reserve", (int year, PostLegalReserve body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Year = year }, ct))
            .WithName("PostLegalReserve").Produces<bool>().Problems();
        finance.MapGet("/fiscal-years/{year:int}/close-steps", (int year, ISender sender, CancellationToken ct) => sender.Send(new GetYearCloseSteps(year), ct))
            .WithName("GetYearCloseSteps").Produces<YearCloseStepsDto>().Problems();
        // Repartizarea profitului dupa hotararea AGA (C3 3.6 pasul 6; Fin 1.27).
        finance.MapGet("/fiscal-years/{year:int}/profit-appropriations", (int year, ISender sender, CancellationToken ct) =>
                sender.Send(new GetProfitAppropriations(year), ct))
            .WithName("GetProfitAppropriations").Produces<IReadOnlyList<ProfitAppropriationDto>>().Problems();
        finance.MapPost("/fiscal-years/{year:int}/profit-appropriations", (int year, DraftProfitAppropriation body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Year = year }, ct))
            .WithName("DraftProfitAppropriation").Produces<ProfitAppropriationSaved>().Problems();
        finance.MapGet("/fiscal-years/{year:int}/profit-appropriations/{id:int}/decision", (int year, int id, ISender sender, CancellationToken ct) =>
                sender.Send(new GetProfitAppropriationDecision(year, id), ct))
            .WithName("GetProfitAppropriationDecision").Produces<DownloadedFile>().Problems();
        finance.MapPost("/fiscal-years/{year:int}/close", (int year, ISender sender, CancellationToken ct) => sender.Send(new CloseFiscalYear(year), ct))
            .WithName("CloseFiscalYear").Produces<bool>().Problems();
        finance.MapPost("/fiscal-years/{year:int}/lock", (int year, ISender sender, CancellationToken ct) => sender.Send(new LockFiscalYear(year), ct))
            .WithName("LockFiscalYear").Produces<bool>().Problems();
        finance.MapPost("/fiscal-years/{year:int}/unlock", (int year, UnlockFiscalYear body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Year = year }, ct))
            .WithName("UnlockFiscalYear").Produces<bool>().Problems();
        // Registrul si jurnalele de TVA (C4 3.1; macheta c4-03).
        finance.MapGet("/vat-journal", (int year, int month, byte direction, ISender sender, CancellationToken ct) =>
                sender.Send(new GetVatJournal(year, month, direction), ct))
            .WithName("GetVatJournal").Produces<VatJournalDto>().Problems();
        // Declaratiile si calendarul fiscal (C4 3.3, 3.7, 4.1; machetele c4-01, c4-02).
        finance.MapGet("/tax-calendar", (DateOnly from, DateOnly to, ISender sender, CancellationToken ct) => sender.Send(new GetTaxCalendar(from, to), ct))
            .WithName("GetTaxCalendar").Produces<IReadOnlyList<TaxCalendarItemDto>>().Problems();
        // Calendarul pe firmele grupului, exportul Excel, documentele randurilor, documentele care asteapta redeschiderea lunii si conturile cu
        // tratament fiscal special (C4.7b; machetele c4-01, c4-02, c4-03, c4-05).
        finance.MapGet("/tax-calendar/group", (DateOnly from, DateOnly to, ISender sender, CancellationToken ct) => sender.Send(new GetGroupTaxCalendar(from, to), ct))
            .WithName("GetGroupTaxCalendar").Produces<IReadOnlyList<GroupTaxCalendarItemDto>>().Problems();
        finance.MapGet("/tax-calendar/export", (DateOnly from, DateOnly to, bool? group, ISender sender, CancellationToken ct) =>
                sender.Send(new ExportTaxCalendar(from, to, group ?? false), ct))
            .WithName("ExportTaxCalendar").Produces<DownloadedFile>().Problems();
        finance.MapGet("/tax-returns/{id:int}/rows/{rowCode}/documents", (int id, string rowCode, ISender sender, CancellationToken ct) =>
                sender.Send(new GetTaxReturnRowDocuments(id, rowCode), ct))
            .WithName("GetTaxReturnRowDocuments").Produces<IReadOnlyList<TaxRowDocumentDto>>().Problems();
        finance.MapGet("/tax-waiting-documents", (DateOnly from, DateOnly to, ISender sender, CancellationToken ct) => sender.Send(new GetWaitingTaxDocuments(from, to), ct))
            .WithName("GetWaitingTaxDocuments").Produces<IReadOnlyList<WaitingDocumentDto>>().Problems();
        finance.MapGet("/tax-treatment-accounts", (ISender sender, CancellationToken ct) => sender.Send(new GetTaxTreatmentAccounts(), ct))
            .WithName("GetTaxTreatmentAccounts").Produces<IReadOnlyList<TaxTreatmentAccountDto>>().Problems();
        finance.MapPut("/tax-treatment-accounts/{id:int}", (int id, SetAccountTaxTreatment body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { AccountId = id }, ct))
            .WithName("SetAccountTaxTreatment").Produces<byte[]>().Problems();
        finance.MapPost("/tax-calendar", (GenerateTaxCalendar body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("GenerateTaxCalendar").Produces<int>().Problems();
        finance.MapPost("/tax-returns", (CalculateTaxReturn body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CalculateTaxReturn").Produces<int>().Problems();
        finance.MapGet("/tax-returns", (string formCode, DateOnly periodFrom, ISender sender, CancellationToken ct) => sender.Send(new FindTaxReturn(formCode, periodFrom), ct))
            .WithName("FindTaxReturn").Produces<int?>().Problems();
        finance.MapGet("/tax-returns/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetTaxReturn(id), ct))
            .WithName("GetTaxReturn").Produces<TaxReturnDto>().Problems();
        finance.MapPost("/tax-returns/{id:int}/verify", (int id, VerifyTaxReturn body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("VerifyTaxReturn").Produces<byte[]>().Problems();
        finance.MapPost("/tax-returns/{id:int}/generate", (int id, GenerateTaxReturn body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("GenerateTaxReturn").Produces<byte[]>().Problems();
        finance.MapPost("/tax-returns/{id:int}/submit", (int id, SubmitTaxReturn body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("SubmitTaxReturn").Produces<byte[]>().Problems();
        finance.MapPost("/tax-returns/{id:int}/validate", (int id, ISender sender, CancellationToken ct) => sender.Send(new ValidateTaxReturn(id), ct))
            .WithName("ValidateTaxReturn").Produces<TaxReturnValidationDto>().Problems().ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        finance.MapGet("/tax-returns/{id:int}/spv-invoices", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetTaxReturnSpvInvoices(id), ct))
            .WithName("GetTaxReturnSpvInvoices").Produces<TaxSpvInvoicesDto>().Problems();
        finance.MapPost("/tax-returns/{id:int}/precompleted", (int id, ImportPrecompletedVat body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ImportPrecompletedVat").Produces<IReadOnlyList<TaxComparisonDto>>().Problems();
        finance.MapPost("/tax-returns/{id:int}/explain", (int id, ExplainTaxDifference body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("ExplainTaxDifference").Produces<bool>().Problems();
        finance.MapPost("/tax-returns/{id:int}/manual-value", (int id, SetTaxReturnManualValue body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("SetTaxReturnManualValue").Produces<byte[]>().Problems();
        finance.MapPost("/tax-returns/{id:int}/corrective", (int id, ISender sender, CancellationToken ct) => sender.Send(new CreateCorrectiveTaxReturn(id), ct))
            .WithName("CreateCorrectiveTaxReturn").Produces<int>().Problems();
        finance.MapPost("/tax-returns/{id:int}/refund-option", (int id, SetVatRefundOption body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("SetVatRefundOption").Produces<byte[]>().Problems();
        finance.MapGet("/vat-settings", (ISender sender, CancellationToken ct) => sender.Send(new GetVatSettings(), ct))
            .WithName("GetVatSettings").Produces<VatSettingsDto>().Problems();
        finance.MapPut("/vat-settings", (SaveVatSettings body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveVatSettings").Produces<VatSettingsDto>().Problems();
        finance.MapGet("/tax-return-files/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new DownloadTaxReturnFile(id), ct))
            .WithName("DownloadTaxReturnFile").Produces<DownloadedFile>().Problems();
        // Descarcarea in flux (C4.5b): fisierele D406 mari, fara JSON si fara incarcarea in memorie.
        finance.MapGet("/tax-return-files/{id:int}/content", async (int id, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new OpenTaxReturnFile(id), ct).ConfigureAwait(false);
                return Results.Stream(file.Content, file.ContentType, file.FileName);
            })
            .WithName("OpenTaxReturnFile").Produces(StatusCodes.Status200OK, contentType: "application/octet-stream").Problems();
        finance.MapGet("/saft-checks", (DateOnly from, DateOnly to, ISender sender, CancellationToken ct) => sender.Send(new GetSaftChecks(from, to), ct))
            .WithName("GetSaftChecks").Produces<IReadOnlyList<SaftIssueDto>>().Problems();
        // Impozitul pe profit (C4 3.6, 4.4; macheta c4-05).
        finance.MapGet("/profit-tax/{year:int}/{quarter:int}", (int year, byte quarter, ISender sender, CancellationToken ct) =>
                sender.Send(new GetProfitTax(year, quarter), ct))
            .WithName("GetProfitTax").Produces<ProfitTaxDto>().Problems();
        finance.MapPost("/profit-tax/{year:int}/{quarter:int}/calculate", (int year, byte quarter, ISender sender, CancellationToken ct) =>
                sender.Send(new CalculateProfitTax(year, quarter), ct))
            .WithName("CalculateProfitTax").Produces<int>().Problems();
        finance.MapPost("/profit-tax/{year:int}/{quarter:int}/manual-row", (int year, byte quarter, SetProfitTaxManualRow body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Year = year, Quarter = quarter }, ct))
            .WithName("SetProfitTaxManualRow").Produces<int>().Problems();
        finance.MapPost("/profit-tax/{year:int}/{quarter:int}/post", (int year, byte quarter, ISender sender, CancellationToken ct) =>
                sender.Send(new PostProfitTax(year, quarter), ct))
            .WithName("PostProfitTax").Produces<long?>().Problems();
        finance.MapGet("/profit-tax/{year:int}/{quarter:int}/rows/{rowCode}/accounts", (int year, byte quarter, string rowCode, ISender sender, CancellationToken ct) =>
                sender.Send(new GetProfitTaxRowAccounts(year, quarter, rowCode), ct))
            .WithName("GetProfitTaxRowAccounts").Produces<IReadOnlyList<ProfitTaxRowAccountDto>>().Problems();
        // Regimul firmei si regulile versionate (C4.6b).
        finance.MapGet("/profit-tax/settings", (ISender sender, CancellationToken ct) => sender.Send(new GetProfitTaxSettings(), ct))
            .WithName("GetProfitTaxSettings").Produces<ProfitTaxSettingsDto>().Problems();
        finance.MapPost("/profit-tax/regimes", (SaveProfitTaxRegime body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveProfitTaxRegime").Produces<int>().Problems();
        // Rapoartele definite (C5 3.5; macheta c5-03).
        finance.MapGet("/report-definitions", (ISender sender, CancellationToken ct) => sender.Send(new GetReportDefinitions(), ct))
            .WithName("GetReportDefinitions").Produces<IReadOnlyList<ReportDefinitionItemDto>>().Problems();
        finance.MapGet("/report-definitions/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetReportDefinition(id), ct))
            .WithName("GetReportDefinition").Produces<ReportDefinitionDto>().Problems();
        finance.MapPost("/report-definitions", (SaveReportDefinition body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateReportDefinition").Produces<int>().Problems();
        finance.MapPut("/report-definitions/{id:int}", (int id, SaveReportDefinition body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateReportDefinition").Produces<int>().Problems();
        finance.MapGet("/report-definitions/{id:int}/run", (int id, DateOnly from, DateOnly to, DateOnly? previousFrom, DateOnly? previousTo, ISender sender,
                CancellationToken ct) => sender.Send(new RunReport(id, from, to, previousFrom, previousTo), ct))
            .WithName("RunReport").Produces<ReportResultDto>().Problems();
        // Detalierea celulei si exportul raportului definit (C5.1b).
        finance.MapGet("/report-definitions/{id:int}/cell", (int id, string rowCode, string? columnCode, DateOnly from, DateOnly to, DateOnly? previousFrom,
                DateOnly? previousTo, ISender sender, CancellationToken ct) =>
                sender.Send(new GetReportCellAccounts(id, rowCode, columnCode, from, to, previousFrom, previousTo), ct))
            .WithName("GetReportCellAccounts").Produces<IReadOnlyList<ReportCellAccountDto>>().Problems();
        finance.MapGet("/report-definitions/{id:int}/export", async (int id, DateOnly from, DateOnly to, ReportFormat? format, DateOnly? previousFrom,
                DateOnly? previousTo, ISender sender, CancellationToken ct) =>
                File(await sender.Send(new ExportReport(id, from, to, format ?? ReportFormat.Excel, previousFrom, previousTo), ct)))
            .WithName("ExportReport").Produces(StatusCodes.Status200OK).Problems();
        // Situatiile financiare (C5 3.6, 4.2; macheta c5-04).
        finance.MapGet("/financial-statements/{year:int}", (int year, byte? kind, ISender sender, CancellationToken ct) =>
                sender.Send(new GetFinancialStatements(year, kind ?? 1), ct))
            .WithName("GetFinancialStatements").Produces<FinancialStatementDto>().Problems();
        finance.MapPost("/financial-statements/{year:int}/calculate", (int year, byte? kind, ISender sender, CancellationToken ct) =>
                sender.Send(new CalculateFinancialStatements(year, kind ?? 1), ct))
            .WithName("CalculateFinancialStatements").Produces<int>().Problems();
        finance.MapPost("/financial-statements/{year:int}/category", (int year, ConfirmEntityCategory body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Year = year }, ct))
            .WithName("ConfirmEntityCategory").Produces<int>().Problems();
        finance.MapPut("/financial-statements/{year:int}/manual-values", (int year, SetStatementManualValue body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Year = year }, ct))
            .WithName("SetStatementManualValue").Produces<bool>().Problems();
        finance.MapPost("/financial-statements/{year:int}/generate", (int year, GenerateFinancialStatements body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Year = year }, ct))
            .WithName("GenerateFinancialStatements").Produces<byte[]>().Problems();
        finance.MapPost("/financial-statements/{year:int}/submit", (int year, SubmitFinancialStatements body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Year = year }, ct))
            .WithName("SubmitFinancialStatements").Produces<byte[]>().Problems();
        finance.MapGet("/financial-statements/{year:int}/file", (int year, byte? kind, ISender sender, CancellationToken ct) =>
                sender.Send(new DownloadFinancialStatements(year, kind ?? 1), ct))
            .WithName("DownloadFinancialStatements").Produces<DownloadedFile>().Problems();
        // Registrul inventar (C5 3.4).
        finance.MapGet("/inventory-register/{year:int}", (int year, ISender sender, CancellationToken ct) => sender.Send(new GetInventoryRegister(year), ct))
            .WithName("GetInventoryRegister").Produces<InventoryRegisterDto>().Problems();
        finance.MapPost("/inventory-register/{year:int}", (int year, ISender sender, CancellationToken ct) => sender.Send(new GenerateInventoryRegister(year), ct))
            .WithName("GenerateInventoryRegister").Produces<int>().Problems();
        finance.MapGet("/inventory-register/{year:int}/pdf", (int year, ISender sender, CancellationToken ct) => sender.Send(new DownloadInventoryRegister(year), ct))
            .WithName("DownloadInventoryRegister").Produces<DownloadedFile>().Problems();
        // Balanta de grup (C5 3.7, 4.3; macheta c5-05).
        finance.MapPost("/group-balance", (RunGroupBalance body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("RunGroupBalance").Produces<int>().Problems();
        finance.MapGet("/group-balance/{runId:int}", (int runId, ISender sender, CancellationToken ct) => sender.Send(new GetGroupBalance(runId), ct))
            .WithName("GetGroupBalance").Produces<GroupBalanceDto>().Problems();
        finance.MapGet("/group-balance/{runId:int}/export", async (int runId, ReportFormat? format, ISender sender, CancellationToken ct) =>
                File(await sender.Send(new ExportGroupBalance(runId, format ?? ReportFormat.Excel), ct)))
            .WithName("ExportGroupBalance").Produces(StatusCodes.Status200OK).Problems();
        finance.MapGet("/intercompany-differences", (int chartId, int year, int month, ISender sender, CancellationToken ct) =>
                sender.Send(new GetIntercompanyDifferences(chartId, year, month), ct))
            .WithName("GetIntercompanyDifferences").Produces<IReadOnlyList<IntercompanyDifferenceDto>>().Problems();
        finance.MapGet("/intercompany-differences/documents", (int chartId, int year, int month, int pairId, int firstCompanyId, int secondCompanyId,
                ISender sender, CancellationToken ct) =>
                sender.Send(new GetIntercompanyDifferenceDocuments(chartId, year, month, pairId, firstCompanyId, secondCompanyId), ct))
            .WithName("GetIntercompanyDifferenceDocuments").Produces<IReadOnlyList<IntercompanyDocumentDto>>().Problems();
        finance.MapPost("/intercompany-pairs", (SaveIntercompanyPair body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveIntercompanyPair").Produces<int>().Problems();
        // Soldurile initiale la punerea in functiune (C3 3.7).
        finance.MapGet("/gl-opening-balances", (ISender sender, CancellationToken ct) => sender.Send(new GetOpeningBalances(), ct))
            .WithName("GetOpeningBalances").Produces<OpeningBalanceImportDto>().Problems();
        finance.MapPost("/gl-opening-balances", (ImportOpeningBalances body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ImportOpeningBalances").Produces<int>().Problems();
        finance.MapGet("/gl-opening-balances/template", (ISender sender, CancellationToken ct) => sender.Send(new GetGlOpeningBalanceTemplate(), ct))
            .WithName("GetGlOpeningBalanceTemplate").Produces<DownloadedFile>().Problems();
        finance.MapPost("/gl-opening-balances/excel", (ImportOpeningBalancesFromExcel body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ImportOpeningBalancesFromExcel").Produces<int>().Problems();
        finance.MapPost("/gl-opening-balances/{id:int}/validate", (int id, ISender sender, CancellationToken ct) => sender.Send(new ValidateOpeningBalances(id), ct))
            .WithName("ValidateOpeningBalances").Produces<bool>().Problems();
        finance.MapPost("/gl-opening-balances/{id:int}/cancel", (int id, ISender sender, CancellationToken ct) => sender.Send(new CancelOpeningBalances(id), ct))
            .WithName("CancelOpeningBalances").Produces<bool>().Problems();
        finance.MapGet("/periods/{id:int}/closing-entries", (int id, ISender sender, CancellationToken ct) => sender.Send(new PreviewClosingEntries(id), ct))
            .WithName("PreviewClosingEntries").Produces<ClosingPreviewDto>().Problems();
        finance.MapGet("/periods/{id:int}/close-run", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetPeriodCloseRun(id), ct))
            .WithName("GetPeriodCloseRun").Produces<CloseRunDto>().Problems();
        finance.MapGet("/periods/{id:int}/close-report", async (int id, ReportFormat? format, ISender sender, CancellationToken ct) =>
                File(await sender.Send(new ExportCloseRun(id, format ?? ReportFormat.Pdf), ct)))
            .WithName("ExportCloseRun").Produces(StatusCodes.Status200OK, contentType: "application/octet-stream").Problems();
        finance.MapPost("/periods/{id:int}/close-run", (int id, ISender sender, CancellationToken ct) => sender.Send(new RunPeriodClose(id), ct))
            .WithName("RunPeriodClose").Produces<CloseRunDto>().Problems();
        finance.MapPost("/period-close-runs/{id:long}/override", (long id, OverrideCloseStep body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { RunId = id }, ct))
            .WithName("OverrideCloseStep").Produces<bool>().Problems();
        // Pasii listei (livrati si proprii), confirmarea pasilor proprii si inchiderea operativa automata (C3 3.2, 3.3; Fin 1.25).
        finance.MapGet("/close-checklist", (ISender sender, CancellationToken ct) => sender.Send(new GetCloseChecklist(), ct))
            .WithName("GetCloseChecklist").Produces<CloseChecklistDto>().Problems();
        finance.MapPut("/close-checklist/steps", (SaveCloseStep body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveCloseStep").Produces<CloseChecklistDto>().Problems();
        finance.MapPut("/close-checklist/auto-soft-close", (SaveAutoSoftCloseDay body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveAutoSoftCloseDay").Produces<CloseChecklistDto>().Problems();
        finance.MapPost("/periods/{id:int}/close-steps/confirm", (int id, ConfirmCloseStep body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { PeriodId = id }, ct))
            .WithName("ConfirmCloseStep").Produces<bool>().Problems();
        // Notele recurente (C2 3.8).
        finance.MapGet("/recurring-entries", (ISender sender, CancellationToken ct) => sender.Send(new GetRecurringTemplates(), ct))
            .WithName("GetRecurringTemplates").Produces<IReadOnlyList<RecurringTemplateDto>>().Problems();
        finance.MapPost("/recurring-entries", (SaveRecurringTemplate body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateRecurringTemplate").Produces<int>().Problems();
        finance.MapPut("/recurring-entries/{id:int}", (int id, SaveRecurringTemplate body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("UpdateRecurringTemplate").Produces<int>().Problems();
        finance.MapPost("/recurring-entries/{id:int}/active", (int id, SetRecurringTemplateActive body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("SetRecurringTemplateActive").Produces<bool>().Problems();
        finance.MapPost("/recurring-entries/generate", (GenerateRecurringEntries body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("GenerateRecurringEntries").Produces<int>().Problems();
        // Reevaluarea valutara (F4 3.6, 4.4, 4.5; macheta f4-01).
        finance.MapGet("/fx/revaluations", (int? year, ISender sender, CancellationToken ct) => sender.Send(new GetFxRevaluations(year), ct))
            .WithName("GetFxRevaluations").Produces<IReadOnlyList<FxRunItemDto>>().Problems();
        finance.MapGet("/fx/revaluations/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetFxRevaluation(id), ct))
            .WithName("GetFxRevaluation").Produces<FxRunDto>().Problems();
        finance.MapGet("/fx/differences", (DateOnly? from, DateOnly? to, byte? source, string? currencyCode, int? partnerId, string? search, ISender sender,
                CancellationToken ct) => sender.Send(new GetFxDifferences(from, to, source, currencyCode, partnerId, search), ct))
            .WithName("GetFxDifferences").Produces<FxDifferencesDto>().Problems();
        finance.MapGet("/fx/exposure", (DateOnly? asOf, bool? includeAdvances, ISender sender, CancellationToken ct) =>
                sender.Send(new GetFxExposure(asOf, includeAdvances), ct))
            .WithName("GetFxExposure").Produces<FxExposureDto>().Problems();
        // Exporturile f4-01…f4-03 (RAMAS 2.7): Excel / CSV / PDF prin motorul comun.
        finance.MapGet("/fx/revaluations/{id:int}/export", async (int id, ReportFormat? format, ISender sender, CancellationToken ct) =>
                File(await sender.Send(new ExportFxRevaluation(id, format ?? ReportFormat.Excel), ct)))
            .WithName("ExportFxRevaluation").Produces(StatusCodes.Status200OK).Problems();
        finance.MapGet("/fx/differences/export", async (ReportFormat? format, DateOnly? from, DateOnly? to, byte? source, string? currencyCode, int? partnerId,
                string? search, ISender sender, CancellationToken ct) =>
                File(await sender.Send(new ExportFxDifferences(format ?? ReportFormat.Excel, from, to, source, currencyCode, partnerId, search), ct)))
            .WithName("ExportFxDifferences").Produces(StatusCodes.Status200OK).Problems();
        finance.MapGet("/fx/exposure/export", async (ReportFormat? format, DateOnly? asOf, bool? includeAdvances, ISender sender, CancellationToken ct) =>
                File(await sender.Send(new ExportFxExposure(format ?? ReportFormat.Excel, asOf, includeAdvances), ct)))
            .WithName("ExportFxExposure").Produces(StatusCodes.Status200OK).Problems();
        finance.MapGet("/fx/settings", (ISender sender, CancellationToken ct) => sender.Send(new GetFxSettings(), ct))
            .WithName("GetFxSettings").Produces<FxSettingsDto>().Problems();
        finance.MapPut("/fx/settings", (SaveFxSettings body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveFxSettings").Produces<FxSettingsDto>().Problems();
        finance.MapGet("/fx/treasury-values", (DateOnly? asOf, int? treasuryAccountId, ISender sender, CancellationToken ct) =>
                sender.Send(new GetTreasuryFxValues(asOf, treasuryAccountId), ct))
            .WithName("GetTreasuryFxValues").Produces<IReadOnlyList<TreasuryRonValueDto>>().Problems();
        finance.MapPost("/fx/revaluations", (GenerateFxRevaluation body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("GenerateFxRevaluation").Produces<int>().Problems();
        finance.MapPost("/fx/revaluations/{id:int}/validate", (int id, ValidateFxRevaluation body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ValidateFxRevaluation").Saves();
        finance.MapPost("/fx/revaluations/{id:int}/reverse", (int id, ReverseFxRevaluation body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ReverseFxRevaluation").Saves();
        finance.MapPost("/fx/revaluations/{id:int}/delete", (int id, DeleteFxRevaluationDraft body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("DeleteFxRevaluationDraft").Produces<bool>().Problems();
        // Efecte comerciale (F3 3.5, 4.5; macheta f3-06).
        finance.MapGet("/commercial-papers", (PaperDirection? direction, bool? activeOnly, DateOnly? maturityTo, int? year, ISender sender, CancellationToken ct) =>
                sender.Send(new GetCommercialPapers(direction, activeOnly ?? false, maturityTo, year), ct))
            .WithName("GetCommercialPapers").Produces<CommercialPaperListDto>().Problems();
        finance.MapGet("/commercial-papers/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetCommercialPaper(id), ct))
            .WithName("GetCommercialPaper").Produces<CommercialPaperDetailDto>().Problems();
        finance.MapGet("/commercial-papers/{id:int}/deposit-slip", (int id, ISender sender, CancellationToken ct) => sender.Send(new PrintPaperDepositSlip(id), ct))
            .WithName("PrintPaperDepositSlip").Produces<DownloadedFile>().Problems();
        finance.MapPost("/commercial-papers", (RegisterCommercialPaper body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("RegisterCommercialPaper").Saves();
        finance.MapPost("/commercial-papers/{id:int}/status", (int id, ChangeCommercialPaperStatus body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ChangeCommercialPaperStatus").Saves();
        finance.MapGet("/due-schedule", (DateOnly? from, DateOnly? to, ISender sender, CancellationToken ct) => sender.Send(new GetDueSchedule(from, to), ct))
            .WithName("GetDueSchedule").Produces<DueScheduleDto>().Problems();
        finance.MapGet("/due-schedule/export", (DateOnly? from, DateOnly? to, ISender sender, CancellationToken ct) => sender.Send(new ExportDueSchedule(from, to), ct))
            .WithName("ExportDueSchedule").Produces<DownloadedFile>().Problems();
        finance.MapGet("/due-schedule/items", (PartnerRole role, DateOnly day, bool? overdue, ISender sender, CancellationToken ct) =>
                sender.Send(new GetDueItems(role, day, overdue ?? false), ct))
            .WithName("GetDueItems").Produces<IReadOnlyList<DueItemDto>>().Problems();
        finance.MapGet("/partner-balances", (DateOnly? asOf, PartnerRole? role, string? search, bool? onlyOverdue, bool? onlyUnallocated, bool? bothRoles,
                ISender sender, CancellationToken ct) =>
                sender.Send(new GetPartnerBalances(asOf, role, search, onlyOverdue ?? false, onlyUnallocated ?? false, bothRoles ?? false), ct))
            .WithName("GetPartnerBalances").Produces<PartnerBalanceListDto>().Problems();
        finance.MapGet("/partners/{partnerId:int}/finance-profile/{role}", (int partnerId, PartnerRole role, ISender sender, CancellationToken ct) =>
                sender.Send(new GetPartnerFinanceProfile(partnerId, role), ct))
            .WithName("GetPartnerFinanceProfile").Produces<PartnerFinanceProfileDto>().Problems();
        finance.MapPut("/partners/{partnerId:int}/finance-profile/{role}", (int partnerId, PartnerRole role, SavePartnerFinanceProfile body, ISender sender,
                CancellationToken ct) => sender.Send(body with { PartnerId = partnerId, Role = role }, ct))
            .WithName("SavePartnerFinanceProfile").Produces<byte[]>().Problems();
        finance.MapPost("/allocations", (AllocateManually body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("AllocateManually").Produces<AllocationsCreatedDto>().Problems();
        finance.MapGet("/write-offs/threshold", async (ISender sender, CancellationToken ct) =>
                Results.Json(await sender.Send(new GetWriteOffThreshold(), ct).ConfigureAwait(false)))
            .WithName("GetWriteOffThreshold").Produces<string>().Problems();
        finance.MapPost("/write-offs", (CreateWriteOffs body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CreateWriteOffs").Produces<IReadOnlyList<int>>().Problems();
        finance.MapPost("/allocations/{id:long}/undo", (long id, UndoAllocation body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { AllocationId = id }, ct))
            .WithName("UndoAllocation").Produces<bool>().Problems();
        finance.MapPost("/open-items/{id:long}/dispute", (long id, SetOpenItemDispute body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { OpenItemId = id }, ct))
            .WithName("SetOpenItemDispute").Produces<byte[]>().Problems();
        finance.MapPost("/open-items/{id:long}/payment-block", (long id, SetOpenItemPaymentBlock body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { OpenItemId = id }, ct))
            .WithName("SetOpenItemPaymentBlock").Produces<byte[]>().Problems();
        finance.MapPost("/matching-rules/test", (TestMatchingRule body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("TestMatchingRule").Produces<MatchingRuleTestDto>().Problems();
        finance.MapPost("/bank-statement-lines/{id:long}/remember", (long id, RememberMatchingRule body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { BankStatementLineId = id }, ct))
            .WithName("RememberMatchingRule").Saves();
        finance.MapGet("/card-acquirers", (ISender sender, CancellationToken ct) => sender.Send(new GetCardAcquirers(), ct))
            .WithName("GetCardAcquirers").Produces<IReadOnlyList<CardAcquirerDto>>().Problems();
        finance.MapPost("/card-acquirers", (SaveCardAcquirer body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateCardAcquirer").Saves();
        finance.MapPut("/card-acquirers/{id:int}", (int id, SaveCardAcquirer body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateCardAcquirer").Saves();
        finance.MapGet("/card-settlements", ([AsParameters] GetCardSettlements query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetCardSettlements").Produces<IReadOnlyList<CardSettlementDto>>().Problems();
        finance.MapPost("/card-settlements", (RegisterCardSettlement body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("RegisterCardSettlement").Produces<int>().Problems();
        finance.MapPost("/card-settlements/{id:int}/resolve", (int id, ResolveCardBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new ResolveCardSettlement(id, body.Note, body.RowVersion), ct))
            .WithName("ResolveCardSettlement").Produces<byte[]>().Problems();
        finance.MapGet("/transit-items", ([AsParameters] GetTransitItems query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetTransitItems").Produces<IReadOnlyList<TransitItemDto>>().Problems();
        finance.MapPost("/bank-statements/{id:int}/accept-gap", (int id, AcceptGapBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new AcceptStatementGap(id, body.Reason, body.RowVersion), ct))
            .WithName("AcceptStatementGap").Produces<byte[]>().Problems();
        finance.MapGet("/bank-lookups", (ISender sender, CancellationToken ct) => sender.Send(new GetBankLookups(), ct))
            .WithName("GetBankLookups").Produces<BankLookupsDto>().Problems();
        finance.MapGet("/bank-accounts", (ISender sender, CancellationToken ct) => sender.Send(new GetBankAccounts(), ct))
            .WithName("GetBankAccounts").Produces<IReadOnlyList<BankAccountLookupDto>>().Problems();
        finance.MapGet("/bank-reconciliation/{accountId:int}", (int accountId, ISender sender, CancellationToken ct) =>
                sender.Send(new GetBankReconciliation(accountId), ct))
            .WithName("GetBankReconciliation").Produces<BankReconciliationDto>().Problems();
        finance.MapGet("/bank-statement-lines/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetBankStatementLine(id), ct))
            .WithName("GetBankStatementLine").Produces<BankLineDetailDto>().Problems();
        finance.MapPut("/bank-statement-lines/{id:long}/explanation", (long id, ExplainLineBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new ExplainBankStatementLine(id, body.Parts, body.RowVersion), ct))
            .WithName("ExplainBankStatementLine").Produces<BankLineSaved>().Problems();
        finance.MapPost("/bank-statement-lines/validate", (ValidateBankStatementLines body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ValidateBankStatementLines").Produces<IReadOnlyList<BankLineValidationResult>>().Problems();
        finance.MapPost("/bank-statement-lines/{id:long}/unvalidate", (long id, AcceptGapBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new UnvalidateBankStatementLine(id, body.Reason, body.RowVersion), ct))
            .WithName("UnvalidateBankStatementLine").Produces<BankLineSaved>().Problems();
        finance.MapGet("/payment-orders", ([AsParameters] GetPaymentOrders query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetPaymentOrders").Produces<IReadOnlyList<PaymentOrderItemDto>>().Problems();
        finance.MapGet("/payment-orders/counters", ([AsParameters] GetPaymentOrderCounters query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetPaymentOrderCounters").Produces<IReadOnlyList<ListCounter>>().Problems();
        finance.MapGet("/payment-orders/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetPaymentOrder(id), ct))
            .WithName("GetPaymentOrder").Produces<PaymentOrderDetailDto>().Problems();
        finance.MapPost("/payment-orders", (SavePaymentOrder body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreatePaymentOrder").Saves();
        finance.MapPut("/payment-orders/{id:int}", (int id, SavePaymentOrder body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdatePaymentOrder").Saves();
        finance.MapPost("/payment-orders/{id:int}/delete", (int id, RowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new DeletePaymentOrder(id, body.RowVersion), ct))
            .WithName("DeletePaymentOrder").Produces<bool>().Problems();
        finance.MapPost("/payment-orders/{id:int}/validate", (int id, ValidateOrderBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new ValidatePaymentOrder(id, body.RowVersion, body.ConfirmAnafInactive, body.ConfirmWarnings), ct))
            .WithName("ValidatePaymentOrder").Saves();
        finance.MapPost("/payment-orders/{id:int}/reverse", (int id, RowVersionBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new ReversePaymentOrder(id, body.RowVersion), ct))
            .WithName("ReversePaymentOrder").Saves();
        finance.MapPost("/payment-orders/approve", (ApprovePaymentOrders body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ApprovePaymentOrders").Produces<IReadOnlyList<PaymentOrderVersion>>().Problems();
        finance.MapPost("/payment-orders/unapprove", (UnapprovePaymentOrders body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("UnapprovePaymentOrders").Produces<IReadOnlyList<PaymentOrderVersion>>().Problems();
        finance.MapGet("/payment-batches", ([AsParameters] GetPaymentBatches query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetPaymentBatches").Produces<IReadOnlyList<PaymentBatchItemDto>>().Problems();
        finance.MapGet("/payment-batches/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetPaymentBatch(id), ct))
            .WithName("GetPaymentBatch").Produces<PaymentBatchDetailDto>().Problems();
        finance.MapGet("/payment-batches/{id:int}/file", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetPaymentBatchFile(id), ct))
            .WithName("GetPaymentBatchFile").Produces<PaymentBatchFileDto>().Problems();
        finance.MapPost("/payment-batches", (SavePaymentBatch body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreatePaymentBatch").Saves();
        finance.MapPut("/payment-batches/{id:int}", (int id, SavePaymentBatch body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdatePaymentBatch").Saves();
        finance.MapPost("/payment-batches/{id:int}/export", (int id, ExportBatchBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new ExportPaymentBatch(id, body.RowVersion, body.ReExportReason), ct))
            .WithName("ExportPaymentBatch").Produces<PaymentBatchFileDto>().Problems();
        finance.MapPost("/payment-batches/{id:int}/cancel", (int id, AcceptGapBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new CancelPaymentBatch(id, body.Reason, body.RowVersion), ct))
            .WithName("CancelPaymentBatch").Produces<byte[]>().Problems();
        finance.MapPost("/bank-statement-lines/{id:long}/payment-order", (long id, CreatePaymentOrderFromStatementLine body, ISender sender,
                CancellationToken ct) => sender.Send(body with { BankStatementLineId = id }, ct))
            .WithName("CreatePaymentOrderFromStatementLine").Saves();
        finance.MapGet("/settings", (ISender sender, CancellationToken ct) => sender.Send(new GetFinanceSettings(), ct))
            .WithName("GetFinanceSettings").Produces<FinanceSettingsDto>().Problems();
        finance.MapPut("/settings", (SaveFinanceSettings body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveFinanceSettings").Produces<FinanceSettingsDto>().Problems();
        finance.MapGet("/bank-format-profiles", (ISender sender, CancellationToken ct) => sender.Send(new GetBankFormatProfiles(), ct))
            .WithName("GetBankFormatProfiles").Produces<IReadOnlyList<BankFormatProfileDto>>().Problems();
        finance.MapPost("/bank-format-profiles", (SaveBankFormatProfile body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateBankFormatProfile").Saves();
        finance.MapPut("/bank-format-profiles/{id:int}", (int id, SaveBankFormatProfile body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("UpdateBankFormatProfile").Saves();
        finance.MapPut("/treasury-accounts/{id:int}/bank-format", (int id, BankFormatBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new SetTreasuryAccountBankFormat(id, body.BankFormatProfileId, body.ImportFolder), ct))
            .WithName("SetTreasuryAccountBankFormat").Produces<bool>().Problems();
    }

    private static IResult File(ExportedFile file) => Results.File(file.Content, file.ContentType, file.FileName);

    private static RouteHandlerBuilder Problems(this RouteHandlerBuilder builder) => builder
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);

    private static RouteHandlerBuilder Saves(this RouteHandlerBuilder builder) => builder
        .Produces<FinanceSaved>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);
}

/// <summary>Corpul unei actiuni pe document: versiunea vazuta de utilizator.</summary>
public sealed record RowVersionBody(byte[] RowVersion);

/// <summary>Corpul validarii unui document de casa: versiunea si confirmarea avertizarilor de plafon.</summary>
public sealed record ValidateCashBody(byte[] RowVersion, bool ConfirmWarnings);

/// <summary>Corpul intoarcerii decontului in ciorna (respingere sau retragere): motivul si versiunea vazuta.</summary>
public sealed record ReturnExpenseReportBody(string Reason, byte[] RowVersion);

/// <summary>Corpul validarii decontului: versiunea si casa in care se inchide diferenta.</summary>
public sealed record ValidateExpenseReportBody(byte[] RowVersion, int? SettlementTreasuryAccountId);

/// <summary>O actiune cu motiv (acceptarea golului, desfacerea validarii): motivul si versiunea vazuta.</summary>
public sealed record AcceptGapBody(string Reason, byte[] RowVersion);

/// <summary>Explicatia unei decontari de card cu diferenta.</summary>
public sealed record ResolveCardBody(string Note, byte[] RowVersion);

/// <summary>Exportul unui lot: versiunea si, la reexport, motivul.</summary>
public sealed record ExportBatchBody(byte[] RowVersion, string? ReExportReason = null);

/// <summary>Validarea unui OP: versiunea si confirmarile platii catre un partener inactiv la ANAF si a unei facturi neprimite in SPV sau in litigiu.</summary>
public sealed record ValidateOrderBody(byte[] RowVersion, bool ConfirmAnafInactive = false, bool ConfirmWarnings = false);

/// <summary>Explicatia unei linii de extras: partile si versiunea liniei.</summary>
public sealed record ExplainLineBody(IReadOnlyList<BankLinePartInput> Parts, byte[] RowVersion);

/// <summary>Profilul bancar si folderul de import ale unui cont.</summary>
public sealed record BankFormatBody(int? BankFormatProfileId, string? ImportFolder);
