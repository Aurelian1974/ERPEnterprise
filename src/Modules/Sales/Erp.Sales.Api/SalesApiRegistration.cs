using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Agents;
using Erp.Sales.Application.Analysis;
using Erp.Sales.Application.Approvals;
using Erp.Sales.Application.BillingPlans;
using Erp.Sales.Application.Catalog;
using Erp.Sales.Application.Consignment;
using Erp.Sales.Application.Credit;
using Erp.Sales.Application.Customers;
using Erp.Sales.Application.DeliveryNotes;
using Erp.Sales.Application.DeliveryOrders;
using Erp.Sales.Application.DeliveryPlans;
using Erp.Sales.Application.Credits;
using Erp.Sales.Application.EInvoices;
using Erp.Sales.Application.ETransport;
using Erp.Sales.Application.Imports;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Application.Returns;
using Erp.Sales.Application.Nomenclatures;
using Erp.Sales.Application.Pricing;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Proformas;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Erp.Sales.Api;

public static class SalesApiRegistration
{
    /// <summary>Endpoint-urile Vanzarilor, subtiri (NET-03): cererea merge direct in MediatR; firma e cea curenta (antetul cererii).</summary>
    public static IEndpointRouteBuilder MapSalesApi(this IEndpointRouteBuilder endpoints)
    {
        var sales = endpoints.MapGroup("/api/sales").WithTags("Sales");
        MapSettings(sales);
        MapNomenclatures(sales);
        MapCustomers(sales);
        MapAgents(sales);
        MapPricing(sales);
        MapQuotes(sales);
        MapOrders(sales);
        MapApprovals(sales);
        MapProformas(sales);
        MapDeliveryNotes(sales);
        MapInvoices(sales);
        MapInvoicingV52(sales);
        MapReturnsAndCredits(sales);
        MapEInvoices(sales);
        MapDeliveryOrders(sales);
        MapDeliveryPlans(sales);
        MapETransport(sales);
        MapConsignment(sales);
        MapImports(sales);
        MapAnalysis(sales);
        return endpoints;
    }

    // Configurare › Vânzări (02.03, V1 3.9; macheta v1-06).
    private static void MapSettings(RouteGroupBuilder sales)
    {
        sales.MapGet("/settings", (ISender sender, CancellationToken ct) => sender.Send(new GetSalesSettings(), ct))
            .WithName("GetSalesSettings").Produces<SalesSettingsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPut("/settings", (SaveSalesSettings body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveSalesSettings").Saves();
        sales.MapGet("/document-settings", (ISender sender, CancellationToken ct) => sender.Send(new GetSalesDocumentSettings(), ct))
            .WithName("GetSalesDocumentSettings").Produces<SalesDocumentSettingsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPut("/document-settings", (SaveSalesDocumentSettings body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveSalesDocumentSettings").Saves();
        sales.MapGet("/delivery-settings", (ISender sender, CancellationToken ct) => sender.Send(new GetSalesDeliverySettings(), ct))
            .WithName("GetSalesDeliverySettings").Produces<SalesDeliverySettingsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPut("/delivery-settings", (SaveSalesDeliverySettings body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveSalesDeliverySettings").Saves();
        sales.MapGet("/invoicing-settings", (ISender sender, CancellationToken ct) => sender.Send(new GetSalesInvoicingSettings(), ct))
            .WithName("GetSalesInvoicingSettings").Produces<SalesInvoicingSettingsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPut("/invoicing-settings", (SaveSalesInvoicingSettings body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveSalesInvoicingSettings").Saves();
        // V5.5: regulile e-Factura pe data si sabloanele de scadente (macheta v5-09).
        sales.MapGet("/e-invoice/scope-rules", (ISender sender, CancellationToken ct) => sender.Send(new GetEInvoiceScopeRules(), ct))
            .WithName("GetEInvoiceScopeRules").Produces<IReadOnlyList<EInvoiceScopeRuleDto>>();
        sales.MapPost("/e-invoice/scope-rules", (SaveEInvoiceScopeRule body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateEInvoiceScopeRule").Saves();
        sales.MapPut("/e-invoice/scope-rules/{id:int}", (int id, SaveEInvoiceScopeRule body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("UpdateEInvoiceScopeRule").Saves();
        sales.MapGet("/payment-schedule-templates", (ISender sender, CancellationToken ct) => sender.Send(new GetPaymentScheduleTemplates(), ct))
            .WithName("GetPaymentScheduleTemplates").Produces<IReadOnlyList<PaymentScheduleTemplateDto>>();
        sales.MapPost("/payment-schedule-templates", (SavePaymentScheduleTemplate body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = null }, ct))
            .WithName("CreatePaymentScheduleTemplate").Saves();
        sales.MapPut("/payment-schedule-templates/{id:int}", (int id, SavePaymentScheduleTemplate body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("UpdatePaymentScheduleTemplate").Saves();
    }

    // Configurare › Nomenclatoare › Vânzări (V1 3.8; macheta v1-08).
    private static void MapNomenclatures(RouteGroupBuilder sales)
    {
        sales.MapGet("/nomenclatures/{kind}", (SalesNomenclatureKind kind, ISender sender, CancellationToken ct) => sender.Send(new GetSalesNomenclature(kind), ct))
            .WithName("GetSalesNomenclature").Produces<IReadOnlyList<SalesNomenclatureRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/nomenclatures", (SaveSalesNomenclature body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateSalesNomenclature").Saves();
        sales.MapPut("/nomenclatures/{id:int}", (int id, SaveSalesNomenclature body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateSalesNomenclature").Saves();
    }

    // Fisa partenerului › tab-ul Vânzări: condițiile, punctele de livrare, catalogul clientului (V1 3.4–3.6; machetele v1-03, v1-04).
    private static void MapCustomers(RouteGroupBuilder sales)
    {
        sales.MapGet("/customers", (bool? onlyBlocked, int? agentId, ISender sender, CancellationToken ct) =>
                sender.Send(new GetCustomerTermsList(onlyBlocked ?? false, agentId), ct))
            .WithName("GetCustomerTermsList").Produces<IReadOnlyList<CustomerTermsListItem>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/customers/former-credit-limits", (ISender sender, CancellationToken ct) => sender.Send(new GetFormerCreditLimits(), ct))
            .WithName("GetFormerCreditLimits").Produces<IReadOnlyList<FormerCreditLimit>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/customers/{partnerId:int}/terms", (int partnerId, ISender sender, CancellationToken ct) => sender.Send(new GetCustomerTerms(partnerId), ct))
            .WithName("GetCustomerTerms").Produces<CustomerTermsDetail>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPut("/customers/{partnerId:int}/terms", (int partnerId, SaveCustomerTerms body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { PartnerId = partnerId }, ct))
            .WithName("SaveCustomerTerms").Saves<SalesSavedWithWarnings>();
        sales.MapGet("/customers/{partnerId:int}/delivery-points", (int partnerId, ISender sender, CancellationToken ct) => sender.Send(new GetDeliveryPoints(partnerId), ct))
            .WithName("GetDeliveryPoints").Produces<IReadOnlyList<DeliveryPointDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/customers/{partnerId:int}/delivery-points", (int partnerId, SaveDeliveryPoint body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = null, PartnerId = partnerId }, ct))
            .WithName("CreateDeliveryPoint").Saves();
        sales.MapPut("/customers/{partnerId:int}/delivery-points/{id:int}", (int partnerId, int id, SaveDeliveryPoint body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id, PartnerId = partnerId }, ct))
            .WithName("UpdateDeliveryPoint").Saves();
        sales.MapGet("/customers/{partnerId:int}/exposure", (int partnerId, ISender sender, CancellationToken ct) => sender.Send(new GetCustomerExposure(partnerId), ct))
            .WithName("GetCustomerExposure").Produces<CreditExposure>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/credit-releases", (int? partnerId, bool? onlyOpen, ISender sender, CancellationToken ct) =>
                sender.Send(new GetCreditReleases(partnerId, onlyOpen ?? false), ct))
            .WithName("GetCreditReleases").Produces<IReadOnlyList<CreditReleaseDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/credit-releases", (GrantCreditRelease body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("GrantCreditRelease").Produces<long>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/credit-releases/{id:long}/revoke", (long id, RevokeCreditRelease body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("RevokeCreditRelease").Produces<long>().ProducesProblem(StatusCodes.Status409Conflict);
        sales.MapGet("/customer-items", (int? partnerId, int? itemVariantId, bool? onlyListed, ISender sender, CancellationToken ct) =>
                sender.Send(new GetCustomerItems(partnerId, itemVariantId, onlyListed ?? false), ct))
            .WithName("GetCustomerItems").Produces<IReadOnlyList<CustomerItemDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/customer-items", (SaveCustomerItem body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateCustomerItem").Saves();
        sales.MapPut("/customer-items/{id:int}", (int id, SaveCustomerItem body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateCustomerItem").Saves();
        sales.MapPost("/customer-items/learn", (LearnCustomerItem body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("LearnCustomerItem").Produces<CustomerItemLearned>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        sales.MapPost("/customer-items/match", (MatchCustomerLines body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("MatchCustomerLines").Produces<IReadOnlyList<CustomerMatchResult>>().ProducesValidationProblem();
    }

    // Vânzări › Agenți și zone (V1 3.7; macheta v1-05).
    private static void MapAgents(RouteGroupBuilder sales)
    {
        sales.MapGet("/zones", (ISender sender, CancellationToken ct) => sender.Send(new GetSalesZones(), ct))
            .WithName("GetSalesZones").Produces<IReadOnlyList<SalesZoneDto>>();
        sales.MapPost("/zones", (SaveSalesZone body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateSalesZone").Saves();
        sales.MapPut("/zones/{id:int}", (int id, SaveSalesZone body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateSalesZone").Saves();
        sales.MapGet("/agents", (ISender sender, CancellationToken ct) => sender.Send(new GetSalesAgents(), ct))
            .WithName("GetSalesAgents").Produces<IReadOnlyList<SalesAgentDto>>();
        sales.MapPost("/agents", (SaveSalesAgent body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateSalesAgent").Saves();
        sales.MapPut("/agents/{id:int}", (int id, SaveSalesAgent body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateSalesAgent").Saves();
        sales.MapGet("/portfolio", (int? agentId, int? partnerId, ISender sender, CancellationToken ct) => sender.Send(new GetAgentPortfolio(agentId, partnerId), ct))
            .WithName("GetAgentPortfolio").Produces<IReadOnlyList<AgentPortfolioDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/portfolio", (SaveAgentPortfolio body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateAgentPortfolio").Saves();
        sales.MapPut("/portfolio/{id:int}", (int id, SaveAgentPortfolio body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateAgentPortfolio").Saves();
        sales.MapPost("/portfolio/reassign", (ReassignAgentPortfolio body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ReassignAgentPortfolio").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        sales.MapGet("/agents/proposal", (int partnerId, int? deliveryPointId, DateOnly? onDate, ISender sender, CancellationToken ct) =>
                sender.Send(new GetAgentProposal(partnerId, deliveryPointId, onDate), ct))
            .WithName("GetAgentProposal").Produces<AgentProposal>();
    }

    // Vânzări › Prețuri: listele, liniile și istoricul, modificările de preț, regulile de rotunjire, prețul pas cu pas (V2 3.1–3.4; v2-01, v2-02, v2-06, v2-10).
    private static void MapPricing(RouteGroupBuilder sales)
    {
        sales.MapGet("/rounding-rules", (ISender sender, CancellationToken ct) => sender.Send(new GetPriceRoundingRules(), ct))
            .WithName("GetPriceRoundingRules").Produces<IReadOnlyList<PriceRoundingRuleDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/rounding-rules", (SavePriceRoundingRule body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreatePriceRoundingRule").Saves();
        sales.MapPut("/rounding-rules/{id:int}", (int id, SavePriceRoundingRule body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdatePriceRoundingRule").Saves();

        sales.MapGet("/price-lists", (int? partnerId, ISender sender, CancellationToken ct) => sender.Send(new GetPriceLists(partnerId), ct))
            .WithName("GetPriceLists").Produces<IReadOnlyList<PriceListDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/price-lists/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetPriceList(id), ct))
            .WithName("GetPriceList").Produces<PriceListDto>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/price-lists", (SavePriceList body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreatePriceList").Saves();
        sales.MapPut("/price-lists/{id:int}", (int id, SavePriceList body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdatePriceList").Saves();
        sales.MapPost("/price-lists/assign", (AssignPriceList body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("AssignPriceList").Saves();

        // Regulile de discount si setarile de pret (V2 3.6, 3.10).
        sales.MapGet("/discount-rules", (string? search, ISender sender, CancellationToken ct) => sender.Send(new GetDiscountRules(search), ct))
            .WithName("GetDiscountRules").Produces<IReadOnlyList<DiscountRuleListItem>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/discount-rules/free-goods-simulation", (SimulateFreeGoods body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SimulateFreeGoods").Produces<IReadOnlyList<FreeGoodsSimulationRow>>().ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/discount-rules/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetDiscountRule(id), ct))
            .WithName("GetDiscountRule").Produces<DiscountRuleDto>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/discount-rules", (SaveDiscountRule body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateDiscountRule").Saves();
        sales.MapPut("/discount-rules/{id:int}", (int id, SaveDiscountRule body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateDiscountRule").Saves();
        sales.MapPost("/discount-rules/{id:int}/status", (int id, SetDiscountRuleStatus body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("SetDiscountRuleStatus").Saves();
        sales.MapGet("/discount-roles", (ISender sender, CancellationToken ct) => sender.Send(new GetDiscountRoles(), ct))
            .WithName("GetDiscountRoles").Produces<IReadOnlyList<DiscountRoleDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/price-settings", (ISender sender, CancellationToken ct) => sender.Send(new GetPriceSettings(), ct))
            .WithName("GetPriceSettings").Produces<PriceSettingsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPut("/price-settings", (SavePriceSettings body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SavePriceSettings").Saves();

        // Acordurile de rabat pe rulaj si deconturile lor (V2 3.11, V6 3.5).
        sales.MapGet("/rebate-agreements", (int? partnerId, RebateAgreementStatus? status, ISender sender, CancellationToken ct) =>
                sender.Send(new GetRebateAgreements(partnerId, status), ct))
            .WithName("GetRebateAgreements").Produces<IReadOnlyList<RebateAgreementListItem>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/rebate-agreements/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetRebateAgreement(id), ct))
            .WithName("GetRebateAgreement").Produces<RebateAgreementDto>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/rebate-agreements", (SaveRebateAgreement body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateRebateAgreement").Saves();
        sales.MapPut("/rebate-agreements/{id:int}", (int id, SaveRebateAgreement body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("UpdateRebateAgreement").Saves();
        sales.MapPost("/rebate-agreements/{id:int}/status", (int id, SetRebateAgreementStatus body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("SetRebateAgreementStatus").Saves();
        sales.MapGet("/rebate-settlements", (RebateSettlementStatus? status, int? agreementId, ISender sender, CancellationToken ct) =>
                sender.Send(new GetRebateSettlements(status, agreementId), ct))
            .WithName("GetRebateSettlements").Produces<IReadOnlyList<RebateSettlementDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/rebate-settlements/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetRebateSettlement(id), ct))
            .WithName("GetRebateSettlement").Produces<RebateSettlementDto>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/rebate-settlements", (CalculateRebateSettlement body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CalculateRebateSettlement").Saves<SalesDocumentSaved>();
        sales.MapPost("/rebate-settlements/{id:long}/approve", (long id, ApproveRebateSettlement body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ApproveRebateSettlement").Saves<SalesDocumentSaved>();
        sales.MapPost("/rebate-settlements/{id:long}/credit-note", (long id, CreateRebateCredit body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { SettlementId = id }, ct))
            .WithName("CreateRebateCredit").Saves<SalesDocumentSaved>();

        sales.MapGet("/price-list-lines", (int? priceListId, int? itemVariantId, int? itemId, string? search, PriceLineView? view, ISender sender,
                CancellationToken ct) => sender.Send(new GetPriceListLines(priceListId, itemVariantId, itemId, search, view ?? PriceLineView.CurrentAndFuture), ct))
            .WithName("GetPriceListLines").Produces<IReadOnlyList<SalesPriceListLineDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/price-lists/{priceListId:int}/lines", (int priceListId, SavePriceListLine body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = null, PriceListId = priceListId }, ct))
            .WithName("CreatePriceListLine").Saves<SalesLineSaved>();
        sales.MapPut("/price-lists/{priceListId:int}/lines/{id:long}", (int priceListId, long id, SavePriceListLine body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id, PriceListId = priceListId }, ct))
            .WithName("UpdatePriceListLine").Saves<SalesLineSaved>();
        sales.MapPost("/price-lists/{priceListId:int}/lines/{id:long}/delete", (int priceListId, long id, DeletePriceListLine body, ISender sender,
                CancellationToken ct) => sender.Send(body with { Id = id, PriceListId = priceListId }, ct))
            .WithName("DeletePriceListLine").Saves<SalesLineSaved>();

        sales.MapGet("/price-quote", (int? partnerId, int? priceListId, int itemVariantId, int? uomId, decimal? qty, DateOnly? date, string? currencyCode,
                ISender sender, CancellationToken ct) =>
                sender.Send(new GetPriceQuote(partnerId, priceListId, itemVariantId, uomId, qty ?? 1m, date, currencyCode), ct))
            .WithName("GetPriceQuote").Produces<PriceQuote>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);

        sales.MapGet("/price-changes", (int? priceListId, PriceChangeStatus? status, ISender sender, CancellationToken ct) =>
                sender.Send(new GetPriceChanges(priceListId, status), ct))
            .WithName("GetPriceChanges").Produces<IReadOnlyList<PriceChangeDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/price-changes/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetPriceChange(id), ct))
            .WithName("GetPriceChange").Produces<PriceChangeDetail>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/price-changes/preview", (PreviewPriceChange body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("PreviewPriceChange").Produces<IReadOnlyList<PriceChangeLineDto>>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/price-changes/variations", (PreviewPriceVariations body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("PreviewPriceVariations").Produces<IReadOnlyList<PriceVariation>>().ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/price-changes", (SavePriceChange body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreatePriceChange").Saves();
        sales.MapPut("/price-changes/{id:int}", (int id, SavePriceChange body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdatePriceChange").Saves();
        sales.MapPost("/price-changes/{id:int}/submit", (int id, SubmitPriceChange body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("SubmitPriceChange").Saves();
        sales.MapPost("/price-changes/{id:int}/return", (int id, ReturnPriceChange body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("ReturnPriceChange").Saves();
        sales.MapPost("/price-changes/{id:int}/approve", (int id, ApprovePriceChange body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("ApprovePriceChange").Saves();
        sales.MapPost("/price-changes/{id:int}/cancel", (int id, CancelPriceChange body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("CancelPriceChange").Saves();
    }

    // Ofertele (V3 3.1–3.3, 3.7, 4.1–4.3).
    private static void MapQuotes(RouteGroupBuilder sales)
    {
        sales.MapGet("/quotes", (QuoteStatus? status, int? partnerId, int? salesAgentId, string? search, bool? expiringSoon, bool? unanswered, ISender sender,
                CancellationToken ct) => sender.Send(new GetQuotes(status, partnerId, salesAgentId, search, expiringSoon ?? false, unanswered ?? false), ct))
            .WithName("GetQuotes").Produces<IReadOnlyList<QuoteRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/quotes/counters", (ISender sender, CancellationToken ct) => sender.Send(new GetQuoteCounters(), ct))
            .WithName("GetQuoteCounters").Produces<IReadOnlyList<ListCounter>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/quotes/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetQuote(id), ct))
            .WithName("GetQuote").Produces<QuoteDetail>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/quotes", (SaveQuote body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateQuote").Saves<SalesDocumentSaved>();
        sales.MapPut("/quotes/{id:long}", (long id, SaveQuote body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateQuote").Saves<SalesDocumentSaved>();
        sales.MapPost("/quotes/{id:long}/delete", (long id, DeleteQuote body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("DeleteQuote").Saves<bool>();
        sales.MapPost("/quotes/{id:long}/submit", (long id, SubmitQuote body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("SubmitQuote").Saves<QuoteState>();
        sales.MapPost("/quotes/{id:long}/send", (long id, SendQuote body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("SendQuote").Saves<QuoteState>();
        sales.MapPost("/quotes/{id:long}/revise", (long id, ReviseQuote body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("ReviseQuote").Saves<QuoteState>();
        sales.MapPost("/quotes/{id:long}/accept", (long id, RecordQuoteAcceptance body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("AcceptQuote").Saves<QuoteState>();
        sales.MapPost("/quotes/{id:long}/lost", (long id, MarkQuoteLost body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("MarkQuoteLost").Saves<QuoteState>();
        sales.MapPost("/quotes/{id:long}/cancel", (long id, CancelQuote body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("CancelQuote").Saves<QuoteState>();
        sales.MapGet("/quotes/{id:long}/pdf", async (long id, ISender sender, CancellationToken ct) =>
            {
                var pdf = await sender.Send(new GetQuotePdf(id), ct).ConfigureAwait(false);
                return Results.File(pdf.Content, "application/pdf", pdf.FileName);
            })
            .WithName("GetQuotePdf").Produces(StatusCodes.Status200OK, contentType: "application/pdf").ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapGet("/quotes/{id:long}/revisions", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetQuoteRevisions(id), ct))
            .WithName("GetQuoteRevisions").Produces<IReadOnlyList<SalesRevisionRow>>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapGet("/quotes/{id:long}/revisions/{revision:int}", async (long id, short revision, ISender sender, CancellationToken ct) =>
                Results.Content(await sender.Send(new GetQuoteRevisionSnapshot(id, revision), ct).ConfigureAwait(false), "application/json"))
            .WithName("GetQuoteRevisionSnapshot").Produces(StatusCodes.Status200OK, contentType: "application/json").ProducesProblem(StatusCodes.Status404NotFound);
    }

    // Comenzile de la clienti (02.03, V3 3.4–3.9, 4.4, 4.7–4.8; machetele v3-04, v3-05).
    private static void MapOrders(RouteGroupBuilder sales)
    {
        sales.MapGet("/orders", (SalesOrderStatus? status, int? partnerId, int? salesAgentId, string? search, bool? onlyHolds, SalesOrderAttention? attention,
                ISender sender, CancellationToken ct) =>
                sender.Send(new GetSalesOrders(status, partnerId, salesAgentId, search, onlyHolds ?? false, attention), ct))
            .WithName("GetSalesOrders").Produces<IReadOnlyList<SalesOrderRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/orders/counters", (ISender sender, CancellationToken ct) => sender.Send(new GetSalesOrderCounters(), ct))
            .WithName("GetSalesOrderCounters").Produces<IReadOnlyList<ListCounter>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/orders/{id:long}/lines/{lineId:long}/promise", (long id, long lineId, ISender sender, CancellationToken ct) =>
                sender.Send(new GetSalesOrderLinePromise(id, lineId), ct))
            .WithName("GetSalesOrderLinePromise").Produces<SalesOrderLinePromiseDto>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapGet("/proformas/{id:long}/pricing", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetProformaPricing(id), ct))
            .WithName("GetProformaPricing").Produces<OrderPricingDto>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/proformas/{id:long}/price-justify", (long id, JustifyProformaPrice body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("JustifyProformaPrice").Saves<SalesDocumentSaved>();
        sales.MapPost("/proformas/{id:long}/price-approval", (long id, ISender sender, CancellationToken ct) =>
                sender.Send(new RequestProformaPriceApproval(id), ct))
            .WithName("RequestProformaPriceApproval").Saves<SalesDocumentSaved>();
        sales.MapGet("/invoices/{id:long}/pricing", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetInvoicePricing(id), ct))
            .WithName("GetInvoicePricing").Produces<OrderPricingDto>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/invoices/{id:long}/price-justify", (long id, JustifyInvoicePrice body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("JustifyInvoicePrice").Saves<SalesDocumentSaved>();
        sales.MapPost("/invoices/{id:long}/price-approval", (long id, ISender sender, CancellationToken ct) =>
                sender.Send(new RequestInvoicePriceApproval(id), ct))
            .WithName("RequestInvoicePriceApproval").Saves<SalesDocumentSaved>();
        sales.MapGet("/quotes/{id:long}/pricing", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetQuotePricing(id), ct))
            .WithName("GetQuotePricing").Produces<OrderPricingDto>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/quotes/{id:long}/price-justify", (long id, JustifyQuotePrice body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("JustifyQuotePrice").Saves<SalesDocumentSaved>();
        sales.MapGet("/orders/{id:long}/pricing", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetOrderPricing(id), ct))
            .WithName("GetOrderPricing").Produces<OrderPricingDto>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/orders/{id:long}/price-justify", (long id, JustifyOrderPrice body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("JustifyOrderPrice").Saves<SalesDocumentSaved>();
        sales.MapGet("/orders/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetSalesOrder(id), ct))
            .WithName("GetSalesOrder").Produces<SalesOrderDetail>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/orders", (SaveSalesOrder body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateSalesOrder").Saves<SalesDocumentSaved>();
        sales.MapPut("/orders/{id:long}", (long id, SaveSalesOrder body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateSalesOrder").Saves<SalesDocumentSaved>();
        sales.MapPost("/orders/from-quote", (CreateSalesOrderFromQuote body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CreateSalesOrderFromQuote").Saves<SalesDocumentSaved>();
        sales.MapPost("/orders/{id:long}/delete", (long id, DeleteSalesOrder body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("DeleteSalesOrder").Saves<bool>();
        sales.MapPost("/orders/{id:long}/confirm", (long id, ConfirmSalesOrder body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("ConfirmSalesOrder").Saves<SalesOrderConfirmation>();
        sales.MapPost("/orders/{id:long}/revise", (long id, ReviseSalesOrder body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id, Order = body.Order with { Id = id } }, ct))
            .WithName("ReviseSalesOrder").Saves<SalesOrderConfirmation>();
        sales.MapPost("/orders/{id:long}/close-lines", (long id, CloseSalesOrderLines body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("CloseSalesOrderLines").Saves<SalesOrderState>();
        sales.MapPost("/orders/{id:long}/reopen-line", (long id, ReopenSalesOrderLine body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ReopenSalesOrderLine").Saves<SalesOrderState>();
        sales.MapPost("/orders/{id:long}/cancel", (long id, CancelSalesOrder body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("CancelSalesOrder").Saves<SalesOrderState>();
        sales.MapPost("/orders/recheck-credit", (RecheckCreditHolds body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("RecheckSalesOrderCredit").Saves<int>();
        sales.MapGet("/orders/{id:long}/revisions", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetSalesOrderRevisions(id), ct))
            .WithName("GetSalesOrderRevisions").Produces<IReadOnlyList<SalesRevisionRow>>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapGet("/orders/{id:long}/revisions/{revision:int}", async (long id, short revision, ISender sender, CancellationToken ct) =>
                Results.Content(await sender.Send(new GetSalesOrderRevisionSnapshot(id, revision), ct).ConfigureAwait(false), "application/json"))
            .WithName("GetSalesOrderRevisionSnapshot").Produces(StatusCodes.Status200OK, contentType: "application/json")
            .ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/orders/{id:long}/send", (long id, SendOrderConfirmation body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("SendSalesOrderConfirmation").Saves<SalesOrderState>();
        sales.MapGet("/orders/{id:long}/pdf", async (long id, ISender sender, CancellationToken ct) =>
            {
                var pdf = await sender.Send(new GetSalesOrderPdf(id), ct).ConfigureAwait(false);
                return Results.File(pdf.Content, "application/pdf", pdf.FileName);
            })
            .WithName("GetSalesOrderPdf").Produces(StatusCodes.Status200OK, contentType: "application/pdf").ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapGet("/orders/{id:long}/sends", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetSalesOrderSends(id), ct))
            .WithName("GetSalesOrderSends").Produces<IReadOnlyList<SalesDocumentSendDto>>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/orders/{id:long}/release-advance", (long id, ReleaseAdvanceHold body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ReleaseSalesOrderAdvanceHold").Saves<SalesOrderState>();
    }

    // Aprobarea pe valoare a ofertelor si comenzilor (V3 3.10; macheta v3-06).
    private static void MapApprovals(RouteGroupBuilder sales)
    {
        sales.MapPost("/approvals/decide", (DecideSalesApproval body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("DecideSalesApproval").Saves<ApprovalDecisionState>();
        sales.MapGet("/approvals/history", (SalesDocumentType documentType, long id, ISender sender, CancellationToken ct) =>
                sender.Send(new GetSalesApprovalHistory(documentType, id), ct))
            .WithName("GetSalesApprovalHistory").Produces<IReadOnlyList<ApprovalEntryDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/approvals/context", (SalesDocumentType documentType, long id, ISender sender, CancellationToken ct) =>
                sender.Send(new GetSalesApprovalContext(documentType, id), ct))
            .WithName("GetSalesApprovalContext").Produces<SalesApprovalContextDto>().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapGet("/approval-rules", (byte? kind, ISender sender, CancellationToken ct) => sender.Send(new GetSalesApprovalRules(kind), ct))
            .WithName("GetSalesApprovalRules").Produces<IReadOnlyList<SalesApprovalRuleDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/approval-rules", (SaveSalesApprovalRule body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateSalesApprovalRule").Saves();
        sales.MapPut("/approval-rules/{id:int}", (int id, SaveSalesApprovalRule body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateSalesApprovalRule").Saves();
    }

    // Proformele (V3 3.11; macheta v3-07).
    private static void MapProformas(RouteGroupBuilder sales)
    {
        sales.MapGet("/proformas", (ProformaStatus? status, int? partnerId, long? salesOrderId, string? search, ISender sender, CancellationToken ct) =>
                sender.Send(new GetProformas(status, partnerId, salesOrderId, search), ct))
            .WithName("GetProformas").Produces<IReadOnlyList<ProformaRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/proformas/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetProforma(id), ct))
            .WithName("GetProforma").Produces<ProformaDetail>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/proformas", (SaveProforma body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateProforma").Saves<SalesDocumentSaved>();
        sales.MapPut("/proformas/{id:long}", (long id, SaveProforma body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateProforma").Saves<SalesDocumentSaved>();
        sales.MapPost("/proformas/{id:long}/issue", (long id, IssueProforma body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("IssueProforma").Saves<ProformaState>();
        sales.MapPost("/proformas/{id:long}/send", (long id, SendProforma body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("SendProforma").Saves<ProformaState>();
        sales.MapPost("/proformas/{id:long}/cancel", (long id, CancelProforma body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("CancelProforma").Saves<ProformaState>();
        sales.MapPost("/proformas/{id:long}/payments", (long id, LinkProformaPayment body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("LinkProformaPayment").Saves<ProformaState>();
        sales.MapPost("/proformas/{id:long}/payments/{paymentId:long}/unlink", (long id, long paymentId, ISender sender, CancellationToken ct) =>
                sender.Send(new UnlinkProformaPayment(id, paymentId), ct))
            .WithName("UnlinkProformaPayment").Saves<ProformaState>();
        sales.MapGet("/proformas/{id:long}/pdf", async (long id, ISender sender, CancellationToken ct) =>
            {
                var pdf = await sender.Send(new GetProformaPdf(id), ct).ConfigureAwait(false);
                return Results.File(pdf.Content, "application/pdf", pdf.FileName);
            })
            .WithName("GetProformaPdf").Produces(StatusCodes.Status200OK, contentType: "application/pdf").ProducesProblem(StatusCodes.Status404NotFound);
    }

    // Avizele (V4 3.2, 3.3, 3.8; machetele v4-03, v4-04, v4-06): din comanda (generarea), fara comanda (ciorna), validarea, stergerea ciornei si stornarea.
    private static void MapDeliveryNotes(RouteGroupBuilder sales)
    {
        sales.MapGet("/delivery-notes", (SalesDeliveryNoteStatus? status, int? partnerId, long? salesOrderId, string? search, long? deliveryOrderId,
                long? deliveryPlanId, ISender sender, CancellationToken ct) =>
                sender.Send(new GetDeliveryNotes(status, partnerId, salesOrderId, search, deliveryOrderId, deliveryPlanId), ct))
            .WithName("GetDeliveryNotes").Produces<IReadOnlyList<SalesDeliveryNoteRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/delivery-notes/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetDeliveryNote(id), ct))
            .WithName("GetDeliveryNote").Produces<SalesDeliveryNoteDetail>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/delivery-notes/generate", (GenerateDeliveryNote body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("GenerateDeliveryNote").Saves<SalesDocumentSaved>();
        sales.MapPost("/delivery-notes", (SaveDeliveryNote body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateDeliveryNote").Saves<SalesDocumentSaved>();
        sales.MapPut("/delivery-notes/{id:long}", (long id, SaveDeliveryNote body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateDeliveryNote").Saves<SalesDocumentSaved>();
        sales.MapPost("/delivery-notes/{id:long}/delete", (long id, DeleteDeliveryNote body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("DeleteDeliveryNote").Saves<bool>();
        sales.MapPost("/delivery-notes/{id:long}/validate", (long id, ValidateDeliveryNote body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ValidateDeliveryNote").Saves<DeliveryNoteState>();
        sales.MapPost("/delivery-notes/reverse", (ReverseDeliveryNote body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ReverseDeliveryNote").Saves<DeliveryNoteState>();
        sales.MapPost("/delivery-notes/{id:long}/dispatch", (long id, DispatchDeliveryNote body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("DispatchDeliveryNote").Saves<DeliveryNoteState>();
        sales.MapPost("/delivery-notes/{id:long}/confirm", (long id, ConfirmDeliveryNote body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ConfirmDeliveryNote").Saves<DeliveryNoteState>();
        sales.MapPut("/delivery-notes/{id:long}/transport", (long id, SetDeliveryNoteTransport body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("SetDeliveryNoteTransport").Saves<SalesDocumentSaved>();
        sales.MapGet("/delivery-notes/uninvoiced", (int? partnerId, DateOnly? upToDate, ISender sender, CancellationToken ct) =>
                sender.Send(new GetUninvoicedDeliveryNotes(partnerId, upToDate), ct))
            .WithName("GetUninvoicedDeliveryNotes").Produces<IReadOnlyList<UninvoicedDeliveryDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
    }

    // Facturile (V5 3.1, 3.2; machetele v5-01, v5-02): din avize sau din comanda (generarea), fara sursa si cu livrare (ciorna), validarea, stergerea ciornei.
    /// <summary>V6.1: returul de la client (3.1, 3.2), politica de retur (3.6) si notele de credit (3.3–3.5, 3.8).</summary>
    private static void MapReturnsAndCredits(RouteGroupBuilder sales)
    {
        sales.MapGet("/returns", (CustomerReturnStatus? status, int? partnerId, string? search, DateOnly? from, DateOnly? to, bool? pending,
                ISender sender, CancellationToken ct) => sender.Send(new GetReturns(status, partnerId, search, from, to, pending ?? false), ct))
            .WithName("GetReturns").Produces<IReadOnlyList<CustomerReturnRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/returns/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetReturn(id), ct))
            .WithName("GetReturn").Produces<CustomerReturnDetail>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/returns", (SaveReturn body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateReturn").Saves<SalesDocumentSaved>();
        sales.MapPut("/returns/{id:long}", (long id, SaveReturn body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateReturn").Saves<SalesDocumentSaved>();
        sales.MapPost("/returns/{id:long}/approve", (long id, ApproveReturn body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("ApproveReturn").Saves<ReturnState>();
        sales.MapPost("/returns/{id:long}/cancel", (long id, CancelReturn body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("CancelReturn").Saves<ReturnState>();
        sales.MapPost("/returns/{id:long}/receive", (long id, ReceiveReturn body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("ReceiveReturn").Saves<ReturnState>();
        sales.MapPost("/returns/{id:long}/disposition", (long id, RecordReturnDisposition body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("RecordReturnDisposition").Saves<ReturnState>();
        sales.MapPost("/returns/{id:long}/credit-note", (long id, CreateCreditFromReturn body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { ReturnId = id }, ct))
            .WithName("CreateCreditFromReturn").Saves<SalesDocumentSaved>();

        sales.MapGet("/return-settings", (ISender sender, CancellationToken ct) => sender.Send(new GetReturnSettings(), ct))
            .WithName("GetReturnSettings").Produces<ReturnSettingsDto>();
        sales.MapPut("/return-settings", (SaveReturnSettings body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveReturnSettings").Saves<SalesSaved>();
        sales.MapGet("/return-policies", (int? partnerId, ISender sender, CancellationToken ct) => sender.Send(new GetReturnPolicies(partnerId), ct))
            .WithName("GetReturnPolicies").Produces<IReadOnlyList<ReturnPolicyDto>>();
        sales.MapPost("/return-policies", (SaveReturnPolicy body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateReturnPolicy").Saves<int>();
        sales.MapPut("/return-policies/{id:int}", (int id, SaveReturnPolicy body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateReturnPolicy").Saves<int>();

        sales.MapPost("/invoices/{id:long}/reversal", (long id, CreateInvoiceReversal body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { InvoiceId = id }, ct))
            .WithName("CreateInvoiceReversal").Saves<SalesDocumentSaved>();
        sales.MapPost("/invoices/{id:long}/price-difference/preview", (long id, PreviewPriceDifference body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { InvoiceId = id }, ct))
            .WithName("PreviewPriceDifference").Produces<PriceDifferencePreview>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/invoices/{id:long}/price-difference", (long id, CreatePriceDifferenceCredit body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { InvoiceId = id }, ct))
            .WithName("CreatePriceDifferenceCredit").Saves<SalesDocumentSaved>();
        sales.MapPost("/invoices/{id:long}/reverse-and-reinvoice", (long id, ReverseAndReinvoice body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { InvoiceId = id }, ct))
            .WithName("ReverseAndReinvoice").Saves<ReinvoiceResult>();
        sales.MapPost("/invoices/{id:long}/reinvoice", (long id, ISender sender, CancellationToken ct) => sender.Send(new ReinvoiceReversed(id), ct))
            .WithName("ReinvoiceReversed").Saves<SalesDocumentSaved>();
        sales.MapPost("/credit-notes/value", (CreateValueCredit body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CreateValueCredit").Saves<SalesDocumentSaved>();
        sales.MapPost("/credit-notes/{id:long}/submit", (long id, SubmitCreditForApproval body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("SubmitCreditForApproval").Saves<CreditApprovalState>();
        sales.MapPost("/credit-notes/{id:long}/decide", (long id, DecideCreditApproval body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("DecideCreditApproval").Saves<CreditApprovalState>();
    }

    private static void MapInvoices(RouteGroupBuilder sales)
    {
        sales.MapGet("/invoices", (SalesInvoiceStatus? status, int? partnerId, string? search, DateOnly? from, DateOnly? to, SalesInvoiceKind? kind,
                bool? credit, SalesCreditApprovalStatus? approval, ISender sender, CancellationToken ct) =>
                sender.Send(new GetInvoices(status, partnerId, search, from, to, kind) { Credit = credit, Approval = approval }, ct))
            .WithName("GetInvoices").Produces<IReadOnlyList<SalesInvoiceRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        // Factura FV-MF (02.15 M5 3.2, pasul M5.3): fisele de vandut, panoul fisei si concordanta ASSET_SALES.
        sales.MapGet("/invoices/assets", (string? search, long? invoiceId, ISender sender, CancellationToken ct) =>
                sender.Send(new GetInvoiceAssets(search, invoiceId), ct))
            .WithName("GetInvoiceAssets").Produces<IReadOnlyList<InvoiceAssetDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/invoices/assets/{assetId:long}/preview", (long assetId, DateOnly docDate, decimal netPrice, decimal? discountPct, ISender sender,
                CancellationToken ct) => sender.Send(new GetInvoiceAssetPreview(assetId, docDate, netPrice, discountPct), ct))
            .WithName("GetInvoiceAssetPreview").Produces<InvoiceAssetPreviewDto>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapGet("/invoices/asset-sales-check", (DateOnly from, DateOnly to, ISender sender, CancellationToken ct) =>
                sender.Send(new GetAssetSalesCheck(from, to), ct))
            .WithName("GetAssetSalesCheck").Produces<IReadOnlyList<AssetSaleGapDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/invoices/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetInvoice(id), ct))
            .WithName("GetInvoice").Produces<SalesInvoiceDetail>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/invoices/generate", (GenerateInvoice body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("GenerateInvoice").Saves<SalesDocumentSaved>();
        sales.MapPost("/invoices", (SaveInvoice body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateInvoice").Saves<SalesDocumentSaved>();
        sales.MapPut("/invoices/{id:long}", (long id, SaveInvoice body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateInvoice").Saves<SalesDocumentSaved>();
        sales.MapPost("/invoices/{id:long}/delete", (long id, DeleteInvoice body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("DeleteInvoice").Saves<bool>();
        sales.MapPost("/invoices/{id:long}/validate", (long id, ValidateInvoice body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ValidateInvoice").Saves<InvoiceState>();
        // Factura FV-MF cu dreptul ingust Sales.Invoice.AssetSale (02.15 M5, Precizare D3): numai facturile de vanzare a mijloacelor fixe.
        sales.MapGet("/asset-sale-invoices", (SalesInvoiceStatus? status, int? partnerId, string? search, DateOnly? from, DateOnly? to, ISender sender,
                CancellationToken ct) => sender.Send(new GetAssetSaleInvoices(status, partnerId, search, from, to), ct))
            .WithName("GetAssetSaleInvoices").Produces<IReadOnlyList<SalesInvoiceRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/asset-sale-invoices/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetAssetSaleInvoice(id), ct))
            .WithName("GetAssetSaleInvoice").Produces<SalesInvoiceDetail>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapGet("/asset-sale-invoices/{id:long}/pdf", async (long id, ISender sender, CancellationToken ct) =>
            {
                var pdf = await sender.Send(new GetAssetSaleInvoicePdf(id), ct).ConfigureAwait(false);
                return Results.File(pdf.Content, "application/pdf", pdf.FileName);
            })
            .WithName("GetAssetSaleInvoicePdf").Produces(StatusCodes.Status200OK, contentType: "application/pdf").ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/asset-sale-invoices", (SaveInvoice body, ISender sender, CancellationToken ct) =>
                sender.Send(new SaveAssetSaleInvoice(body with { Id = null }), ct))
            .WithName("CreateAssetSaleInvoice").Saves<SalesDocumentSaved>();
        sales.MapPut("/asset-sale-invoices/{id:long}", (long id, SaveInvoice body, ISender sender, CancellationToken ct) =>
                sender.Send(new SaveAssetSaleInvoice(body with { Id = id }), ct))
            .WithName("UpdateAssetSaleInvoice").Saves<SalesDocumentSaved>();
        sales.MapPost("/asset-sale-invoices/{id:long}/delete", (long id, DeleteInvoice body, ISender sender, CancellationToken ct) =>
                sender.Send(new DeleteAssetSaleInvoice(id, body.RowVersion), ct))
            .WithName("DeleteAssetSaleInvoice").Saves<bool>();
        sales.MapPost("/asset-sale-invoices/{id:long}/validate", (long id, ValidateInvoice body, ISender sender, CancellationToken ct) =>
                sender.Send(new ValidateAssetSaleInvoice(id, body.RowVersion), ct))
            .WithName("ValidateAssetSaleInvoice").Saves<InvoiceState>();
        sales.MapPost("/invoices/{id:long}/send", (long id, SendInvoiceEmail body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("SendInvoiceEmail").Saves<InvoiceState>();
        sales.MapGet("/invoices/{id:long}/pdf", async (long id, ISender sender, CancellationToken ct) =>
            {
                var pdf = await sender.Send(new GetInvoicePdf(id), ct).ConfigureAwait(false);
                return Results.File(pdf.Content, "application/pdf", pdf.FileName);
            })
            .WithName("GetInvoicePdf").Produces(StatusCodes.Status200OK, contentType: "application/pdf").ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapGet("/invoices/{id:long}/sends", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetInvoiceSends(id), ct))
            .WithName("GetInvoiceSends").Produces<IReadOnlyList<SalesDocumentSendDto>>().ProducesProblem(StatusCodes.Status404NotFound);
    }

    // V5.2 (V5 3.3–3.6; machetele v5-03, v5-04, v5-05): avansul si regularizarea, factura de consignatie, facturarea in masa, planurile recurente.
    private static void MapInvoicingV52(RouteGroupBuilder sales)
    {
        sales.MapPost("/invoices/advance", (IssueAdvanceInvoice body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("IssueAdvanceInvoice").Saves<SalesDocumentSaved>();
        sales.MapPost("/invoices/{id:long}/settle-advances", (long id, SettleAdvances body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { InvoiceId = id }, ct))
            .WithName("SettleAdvances").Saves<SalesDocumentSaved>();
        sales.MapGet("/partners/{partnerId:int}/open-advances", (int partnerId, ISender sender, CancellationToken ct) =>
                sender.Send(new GetOpenAdvances(partnerId), ct))
            .WithName("GetOpenAdvances").Produces<IReadOnlyList<AdvanceBalanceDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/invoices/consignment", (GenerateConsignmentInvoice body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("GenerateConsignmentInvoice").Saves<SalesDocumentSaved>();

        sales.MapPost("/mass-invoicing/preview", (PreviewMassInvoicing body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("PreviewMassInvoicing").Produces<MassInvoicingPreview>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/mass-invoicing/runs", (MassInvoicingRunRequest body, MassInvoicingRunner runner, CancellationToken ct) =>
                runner.RunAsync(body.Filter, body.GroupKeys, body.AutoValidate, false, ct))
            .WithName("RunMassInvoicing").Saves<MassInvoicingRunDto>();
        sales.MapGet("/mass-invoicing/runs", (ISender sender, CancellationToken ct) => sender.Send(new GetMassInvoicingRuns(), ct))
            .WithName("GetMassInvoicingRuns").Produces<IReadOnlyList<MassInvoicingRunDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/mass-invoicing/runs/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetMassInvoicingRun(id), ct))
            .WithName("GetMassInvoicingRun").Produces<MassInvoicingRunDto>().ProducesProblem(StatusCodes.Status404NotFound);

        sales.MapGet("/billing-plans", (BillingPlanStatus? status, int? partnerId, string? search, ISender sender, CancellationToken ct) =>
                sender.Send(new GetBillingPlans(status, partnerId, search), ct))
            .WithName("GetBillingPlans").Produces<IReadOnlyList<BillingPlanRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/billing-plans/preview", (PreviewBillingPlanAmount body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("PreviewBillingPlanAmount").Produces<BillingPlanAmount>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/billing-plans/forecast", (DateOnly from, DateOnly to, ISender sender, CancellationToken ct) =>
                sender.Send(new GetBillingPlanForecast(from, to), ct))
            .WithName("GetBillingPlanForecast").Produces<IReadOnlyList<BillingPlanForecastRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/consumer-price-indexes", (ISender sender, CancellationToken ct) => sender.Send(new GetConsumerPriceIndexes(), ct))
            .WithName("GetConsumerPriceIndexes").Produces<IReadOnlyList<ConsumerPriceIndexDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPut("/consumer-price-indexes/{year:int}", (short year, SaveConsumerPriceIndex body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Year = year }, ct))
            .WithName("SaveConsumerPriceIndex").Saves<ConsumerPriceIndexDto>();
        sales.MapGet("/billing-plans/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetBillingPlan(id), ct))
            .WithName("GetBillingPlan").Produces<BillingPlanDetail>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/billing-plans", (SaveBillingPlan body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateBillingPlan").Saves<SalesDocumentSaved>();
        sales.MapPut("/billing-plans/{id:long}", (long id, SaveBillingPlan body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateBillingPlan").Saves<SalesDocumentSaved>();
        sales.MapPost("/billing-plans/{id:long}/activate", (long id, ActivateBillingPlan body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ActivateBillingPlan").Saves<SalesDocumentSaved>();
        sales.MapPost("/billing-plans/{id:long}/suspend", (long id, SuspendBillingPlan body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("SuspendBillingPlan").Saves<SalesDocumentSaved>();
        sales.MapPost("/billing-plans/{id:long}/close", (long id, CloseBillingPlan body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("CloseBillingPlan").Saves<SalesDocumentSaved>();
        sales.MapPost("/billing-plans/{id:long}/index", (long id, IndexBillingPlan body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("IndexBillingPlan").Saves<SalesDocumentSaved>();
        sales.MapPost("/billing-plans/{id:long}/delete", (long id, DeleteBillingPlan body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("DeleteBillingPlan").Saves<bool>();
        sales.MapPost("/billing-plans/run-due", (BillingRunRequest body, BillingPlansRunner runner, TimeProvider time, CancellationToken ct) =>
                runner.RunDueAsync(body.OnDate ?? SalesDays.Today(time), ct))
            .WithName("RunDueBillingPlans").Saves<BillingRunSummary>();
    }

    // e-Factura emisa (V5 3.7; machetele v5-02, v5-07): XML-ul UBL CIUS-RO, trimiterea ca incercare noua, raspunsul SPV, corectia dupa respingere, problemele.
    private static void MapEInvoices(RouteGroupBuilder sales)
    {
        sales.MapGet("/invoices/{id:long}/e-invoice/xml", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetEInvoiceXml(id), ct))
            .WithName("GetEInvoiceXml").Produces<EInvoiceXml>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/invoices/{id:long}/e-invoice/anaf-validation", (long id, ISender sender, CancellationToken ct) =>
                sender.Send(new ValidateEInvoiceAtAnaf(id), ct))
            .WithName("ValidateEInvoiceAtAnaf").Produces<Erp.Integrations.Contracts.EInvoiceValidation>().ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        sales.MapGet("/invoices/{id:long}/e-invoice/submissions", (long id, ISender sender, CancellationToken ct) =>
                sender.Send(new GetEInvoiceSubmissions(id), ct))
            .WithName("GetEInvoiceSubmissions").Produces<IReadOnlyList<EInvoiceSubmissionDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/invoices/{id:long}/e-invoice/submissions/{attempt:int}", (long id, short attempt, ISender sender, CancellationToken ct) =>
                sender.Send(new GetEInvoiceSubmission(id, attempt), ct))
            .WithName("GetEInvoiceSubmission").Produces<EInvoiceSubmissionDto>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/invoices/{id:long}/e-invoice/submit", (long id, ISender sender, CancellationToken ct) => sender.Send(new SubmitEInvoice(id), ct))
            .WithName("SubmitEInvoice").Saves<EInvoiceState>();
        sales.MapPost("/invoices/{id:long}/e-invoice/response", (long id, RecordEInvoiceResponse body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { InvoiceId = id }, ct))
            .WithName("RecordEInvoiceResponse").Saves<EInvoiceState>();
        sales.MapPost("/invoices/{id:long}/e-invoice/correct", (long id, CorrectEInvoice body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { InvoiceId = id }, ct))
            .WithName("CorrectEInvoice").Saves<SalesDocumentSaved>();
        sales.MapGet("/e-invoice/issues", (ISender sender, CancellationToken ct) => sender.Send(new GetEInvoiceIssues(), ct))
            .WithName("GetEInvoiceIssues").Produces<IReadOnlyList<EInvoiceIssueDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
    }

    // Dispozitiile de livrare (02.03, V4 3.1; machetele v4-01, v4-02).
    private static void MapDeliveryOrders(RouteGroupBuilder sales)
    {
        sales.MapGet("/delivery-orders", (DeliveryOrderStatus? status, int? warehouseId, DateOnly? plannedDate, string? search, ISender sender,
                CancellationToken ct) => sender.Send(new GetDeliveryOrders(status, warehouseId, plannedDate, search), ct))
            .WithName("GetDeliveryOrders").Produces<IReadOnlyList<DeliveryOrderRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/delivery-orders/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetDeliveryOrder(id), ct))
            .WithName("GetDeliveryOrder").Produces<DeliveryOrderDetail>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/delivery-orders/generate", (GenerateDeliveryOrder body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("GenerateDeliveryOrder").Saves<SalesDocumentSaved>();
        sales.MapPut("/delivery-orders/{id:long}", (long id, SaveDeliveryOrder body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("SaveDeliveryOrder").Saves<SalesDocumentSaved>();
        sales.MapPost("/delivery-orders/{id:long}/delete", (long id, DeleteDeliveryOrder body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("DeleteDeliveryOrder").Saves<bool>();
        sales.MapPost("/delivery-orders/{id:long}/release", (long id, ReleaseDeliveryOrder body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ReleaseDeliveryOrder").Saves<SalesDocumentSaved>();
        sales.MapPost("/delivery-orders/{id:long}/withdraw", (long id, WithdrawDeliveryOrder body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("WithdrawDeliveryOrder").Saves<SalesDocumentSaved>();
        sales.MapPost("/delivery-orders/{id:long}/cancel", (long id, CancelDeliveryOrder body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("CancelDeliveryOrder").Saves<SalesDocumentSaved>();
        sales.MapPost("/delivery-orders/{id:long}/pick", (long id, RecordDeliveryOrderPick body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("RecordDeliveryOrderPick").Saves<SalesDocumentSaved>();
        sales.MapPost("/delivery-orders/{id:long}/complete", (long id, CompleteDeliveryOrderPicking body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("CompleteDeliveryOrderPicking").Saves<SalesDocumentSaved>();
        sales.MapPost("/delivery-orders/{id:long}/reopen", (long id, ReopenDeliveryOrder body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ReopenDeliveryOrder").Saves<SalesDocumentSaved>();
        sales.MapPost("/delivery-orders/{id:long}/notes", (long id, GenerateDeliveryNotesFromOrder body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("GenerateDeliveryNotesFromOrder").Saves<IReadOnlyList<long>>();
    }

    // Planul de livrare si vehiculele (02.03, V4 3.4; macheta v4-05).
    private static void MapDeliveryPlans(RouteGroupBuilder sales)
    {
        sales.MapGet("/vehicles", (string? search, ISender sender, CancellationToken ct) => sender.Send(new GetVehicles(search), ct))
            .WithName("GetVehicles").Produces<IReadOnlyList<VehicleDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/vehicles", (SaveVehicle body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateVehicle").Saves();
        sales.MapPut("/vehicles/{id:int}", (int id, SaveVehicle body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateVehicle").Saves();
        sales.MapGet("/delivery-plans", (DateOnly? fromDate, DateOnly? toDate, int? warehouseId, DeliveryPlanStatus? status, ISender sender,
                CancellationToken ct) => sender.Send(new GetDeliveryPlans(fromDate, toDate, warehouseId, status), ct))
            .WithName("GetDeliveryPlans").Produces<IReadOnlyList<DeliveryPlanRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/delivery-plans/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetDeliveryPlan(id), ct))
            .WithName("GetDeliveryPlan").Produces<DeliveryPlanDetail>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/delivery-plans", (SaveDeliveryPlan body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateDeliveryPlan").Saves<SalesDocumentSaved>();
        sales.MapPut("/delivery-plans/{id:long}", (long id, SaveDeliveryPlan body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateDeliveryPlan").Saves<SalesDocumentSaved>();
        sales.MapPost("/delivery-plans/{id:long}/load", (long id, LoadDeliveryPlan body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("LoadDeliveryPlan").Saves<SalesDocumentSaved>();
        sales.MapPost("/delivery-plans/{id:long}/dispatch", (long id, DispatchDeliveryPlan body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("DispatchDeliveryPlan").Saves<SalesDocumentSaved>();
        sales.MapPost("/delivery-plans/{id:long}/complete", (long id, CompleteDeliveryPlan body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("CompleteDeliveryPlan").Saves<SalesDocumentSaved>();
    }

    // e-Transport (02.03, V4 3.7; macheta v4-06).
    private static void MapETransport(RouteGroupBuilder sales)
    {
        sales.MapGet("/etransport/rules", (DateOnly? onDate, bool? activeOnly, ISender sender, CancellationToken ct) =>
                sender.Send(new GetETransportRules(onDate, activeOnly ?? false), ct))
            .WithName("GetETransportRules").Produces<IReadOnlyList<ETransportRuleDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/etransport/rules", (SaveETransportRule body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateETransportRule").Saves();
        sales.MapPut("/etransport/rules/{id:int}", (int id, SaveETransportRule body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateETransportRule").Saves();
        sales.MapGet("/delivery-notes/{id:long}/etransport", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetETransportDeclarations(id), ct))
            .WithName("GetETransportDeclarations").Produces<IReadOnlyList<ETransportDeclarationRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/delivery-notes/{id:long}/etransport/request", (long id, RequestETransportUit body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { DeliveryNoteId = id }, ct))
            .WithName("RequestETransportUit").Saves<byte>();
        sales.MapPost("/delivery-notes/{id:long}/etransport/uit", (long id, RecordETransportUit body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { DeliveryNoteId = id }, ct))
            .WithName("RecordETransportUit").Saves<byte>();
    }

    // Consignatia (02.03, V4 3.10; macheta v4-08).
    private static void MapConsignment(RouteGroupBuilder sales)
    {
        sales.MapGet("/consignment/reports", (int? partnerId, ConsignmentReportStatus? status, ISender sender, CancellationToken ct) =>
                sender.Send(new GetConsignmentReports(partnerId, status), ct))
            .WithName("GetConsignmentReports").Produces<IReadOnlyList<ConsignmentReportRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/consignment/reports/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetConsignmentReport(id), ct))
            .WithName("GetConsignmentReport").Produces<ConsignmentReportDetail>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/consignment/reports", (SaveConsignmentReport body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateConsignmentReport").Saves<SalesDocumentSaved>();
        sales.MapPut("/consignment/reports/{id:long}", (long id, SaveConsignmentReport body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("UpdateConsignmentReport").Saves<SalesDocumentSaved>();
        sales.MapPost("/consignment/reports/{id:long}/validate", (long id, ValidateConsignmentReport body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ValidateConsignmentReport").Saves<SalesDocumentSaved>();
        sales.MapPost("/consignment/reports/{id:long}/delete", (long id, DeleteConsignmentReport body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("DeleteConsignmentReport").Saves<bool>();
        sales.MapGet("/consignment/stock/{warehouseId:int}", (int warehouseId, DateOnly? onDate, ISender sender, CancellationToken ct) =>
                sender.Send(new GetConsignmentStock(warehouseId, onDate), ct))
            .WithName("GetConsignmentStock").Produces<IReadOnlyList<ConsignmentStockDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
    }

    // Importul comenzilor (V3 3.12; macheta v3-08). Fisierul vine in corp ca base64.
    private static void MapImports(RouteGroupBuilder sales)
    {
        sales.MapPost("/order-imports", (ImportSalesOrders body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ImportSalesOrders").Saves<OrderImportResult>();
        sales.MapGet("/order-imports", (DateOnly? from, ISender sender, CancellationToken ct) => sender.Send(new GetSalesOrderImports(from), ct))
            .WithName("GetSalesOrderImports").Produces<IReadOnlyList<OrderImportRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/order-imports/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetSalesOrderImport(id), ct))
            .WithName("GetSalesOrderImport").Produces<OrderImportDetail>().ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/order-import-lines/{id:long}/resolve", (long id, ResolveImportLine body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { ImportLineId = id }, ct))
            .WithName("ResolveImportLine").Saves<OrderImportMessageDto>();
        sales.MapGet("/order-import-profiles", (ISender sender, CancellationToken ct) => sender.Send(new GetOrderImportProfiles(), ct))
            .WithName("GetOrderImportProfiles").Produces<IReadOnlyList<OrderImportProfileDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/order-import-profiles", (SaveOrderImportProfile body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateOrderImportProfile").Saves();
        sales.MapPut("/order-import-profiles/{id:int}", (int id, SaveOrderImportProfile body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateOrderImportProfile").Saves();
    }
    // Rapoartele, tintele, comisioanele, jurnalul de exceptii si drumul documentului (V7).
    private const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private static void MapAnalysis(RouteGroupBuilder sales)
    {
        sales.MapGet("/reports/dashboard", (ISender sender, CancellationToken ct) => sender.Send(new GetSalesDashboard(), ct))
            .WithName("GetSalesDashboard").Produces<SalesDashboard>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/reports/sales-margin", (DateOnly from, DateOnly to, byte? groupBy, ISender sender, CancellationToken ct) =>
                sender.Send(new GetSalesMargin(from, to, groupBy ?? 1), ct))
            .WithName("GetSalesMargin").Produces<SalesMarginReport>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/reports/sales-margin/export", async (DateOnly from, DateOnly to, byte? groupBy, ISender sender, CancellationToken ct) =>
            {
                var csv = await sender.Send(new ExportSalesMargin(from, to, groupBy ?? 1), ct).ConfigureAwait(false);
                return Results.File(System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv", "vanzari-marja.csv");
            })
            .WithName("ExportSalesMargin").Produces(StatusCodes.Status200OK, contentType: "text/csv").ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/reports/sales-margin/export-xlsx", async (DateOnly from, DateOnly to, byte? groupBy, ISender sender, CancellationToken ct) =>
                Results.File(await sender.Send(new ExportSalesMarginExcel(from, to, groupBy ?? 1), ct).ConfigureAwait(false), Xlsx, "vanzari-marja.xlsx"))
            .WithName("ExportSalesMarginExcel").Produces(StatusCodes.Status200OK, contentType: Xlsx).ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/targets/template", async (ISender sender, CancellationToken ct) =>
                Results.File(await sender.Send(new GetSalesTargetTemplate(), ct).ConfigureAwait(false), Xlsx, "tinte.xlsx"))
            .WithName("GetSalesTargetTemplate").Produces(StatusCodes.Status200OK, contentType: Xlsx).ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/targets/import", (ImportSalesTargets body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ImportSalesTargets").Produces<TargetImportDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/reports/service-level", (DateOnly from, DateOnly to, ISender sender, CancellationToken ct) => sender.Send(new GetServiceLevel(from, to), ct))
            .WithName("GetSalesServiceLevel").Produces<ServiceLevelReport>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/reports/order-book", (ISender sender, CancellationToken ct) => sender.Send(new GetOrderBook(), ct))
            .WithName("GetSalesOrderBook").Produces<OrderBookReport>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/reports/delivered-not-invoiced", (ISender sender, CancellationToken ct) => sender.Send(new GetDeliveredNotInvoiced(), ct))
            .WithName("GetSalesDeliveredNotInvoiced").Produces<DeliveredNotInvoicedReport>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/reports/customer-abc", (DateOnly from, DateOnly to, ISender sender, CancellationToken ct) => sender.Send(new GetCustomerAbc(from, to), ct))
            .WithName("GetSalesCustomerAbc").Produces<CustomerAbcReport>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/reports/customer-activity", (DateOnly from, DateOnly to, ISender sender, CancellationToken ct) =>
                sender.Send(new GetCustomerActivity(from, to), ct))
            .WithName("GetSalesCustomerActivity").Produces<CustomerActivityReport>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/reports/price-history", (int partnerId, DateOnly from, DateOnly to, int? itemVariantId, ISender sender, CancellationToken ct) =>
                sender.Send(new GetCustomerPriceHistory(partnerId, from, to, itemVariantId), ct))
            .WithName("GetSalesCustomerPriceHistory").Produces<PriceHistoryReport>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/reports/promotions", (DateOnly from, DateOnly to, ISender sender, CancellationToken ct) => sender.Send(new GetPromotionsReport(from, to), ct))
            .WithName("GetSalesPromotions").Produces<PromotionsReport>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/reports/trace/find", (string documentType, string number, ISender sender, CancellationToken ct) =>
                sender.Send(new FindSalesDocument(documentType, number), ct))
            .WithName("FindSalesDocument").Produces<IReadOnlyList<SalesDocumentFound>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/reports/lot-trace", (string lotCode, ISender sender, CancellationToken ct) => sender.Send(new GetSalesLotTrace(lotCode), ct))
            .WithName("GetSalesLotTrace").Produces<LotTraceReport>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/reports/trace", (string documentType, long documentId, ISender sender, CancellationToken ct) =>
                sender.Send(new GetSalesDocumentTrace(documentType, documentId), ct))
            .WithName("GetSalesDocumentTrace").Produces<SalesDocumentTraceDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/reports/order-line-trace/{orderLineId:long}", (long orderLineId, ISender sender, CancellationToken ct) =>
                sender.Send(new GetSalesOrderLineTrace(orderLineId), ct))
            .WithName("GetSalesOrderLineTrace").Produces<SalesOrderLineTraceDto>().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapGet("/exception-log", (DateOnly from, DateOnly to, string? exceptionCode, int? approvedBy, int? partnerId, int? skip, int? take, ISender sender,
                CancellationToken ct) => sender.Send(new ListSalesExceptionLog(from, to, exceptionCode, approvedBy, partnerId, skip ?? 0, take ?? 200), ct))
            .WithName("ListSalesExceptionLog").Produces<IReadOnlyList<SalesExceptionRow>>().ProducesProblem(StatusCodes.Status403Forbidden);

        sales.MapGet("/targets", (int year, int month, ISender sender, CancellationToken ct) => sender.Send(new GetSalesTargets(year, month), ct))
            .WithName("GetSalesTargets").Produces<IReadOnlyList<SalesTargetRow>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPut("/targets", (SaveSalesTargets body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveSalesTargets").Saves<int>();
        sales.MapPost("/targets/generate", (GenerateSalesTargets body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("GenerateSalesTargets").Saves<int>();

        sales.MapPost("/fact/finalize", (FinalizeSalesFact body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("FinalizeSalesFact").Saves<int>();
        sales.MapPost("/fact/reassign", (ReassignSales body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ReassignSales").Saves<int>();

        sales.MapGet("/commission-schemes", (ISender sender, CancellationToken ct) => sender.Send(new GetCommissionSchemes(), ct))
            .WithName("GetCommissionSchemes").Produces<IReadOnlyList<CommissionSchemeDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPost("/commission-schemes", (SaveCommissionScheme body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateCommissionScheme").Saves();
        sales.MapPut("/commission-schemes/{id:int}", (int id, SaveCommissionScheme body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("UpdateCommissionScheme").Saves();
        sales.MapPut("/agents/{agentId:int}/commission-scheme", (int agentId, SetAgentCommissionScheme body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { AgentId = agentId }, ct))
            .WithName("SetAgentCommissionScheme").Saves<int>();
        sales.MapGet("/commission-statements", (int year, int? month, ISender sender, CancellationToken ct) => sender.Send(new GetCommissionStatements(year, month), ct))
            .WithName("GetCommissionStatements").Produces<IReadOnlyList<CommissionStatementItem>>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapGet("/commission-statements/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetCommissionStatement(id), ct))
            .WithName("GetCommissionStatement").Produces<CommissionStatementDetail>().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        sales.MapPost("/commission-statements/calculate", (CalculateCommissionStatements body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CalculateCommissionStatements").Saves<int>();
        sales.MapPost("/commission-statements/{id:long}/approve", (long id, ApproveCommissionStatement body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ApproveCommissionStatement").Saves<SalesDocumentSaved>();
        sales.MapPost("/commission-statements/{id:long}/export", (long id, ExportCommissionStatement body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ExportCommissionStatement").Saves<SalesDocumentSaved>();

        sales.MapGet("/report-settings", (ISender sender, CancellationToken ct) => sender.Send(new GetReportSettings(), ct))
            .WithName("GetSalesReportSettings").Produces<ReportSettingsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        sales.MapPut("/report-settings", (SaveReportSettings body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveSalesReportSettings").Saves();
    }

    private static RouteHandlerBuilder Saves(this RouteHandlerBuilder builder) => builder.Saves<SalesSaved>();

    private static RouteHandlerBuilder Saves<TResult>(this RouteHandlerBuilder builder) => builder
        .Produces<TResult>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);
}

/// <summary>Cererea de rulare a facturarii in masa din ecran (propunerile alese prin GroupKeys sau toate).</summary>
public sealed record MassInvoicingRunRequest(MassInvoicingFilter Filter, IReadOnlyList<string>? GroupKeys, bool? AutoValidate);

/// <summary>Cererea de rulare a planurilor scadente (implicit azi).</summary>
public sealed record BillingRunRequest(DateOnly? OnDate);
