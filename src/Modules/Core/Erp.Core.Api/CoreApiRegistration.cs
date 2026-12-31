using Erp.Core.Application.Audit;
using Erp.Core.Application.Dimensions;
using Erp.Core.Application.ExchangeRates;
using Erp.Core.Application.Licensing;
using Erp.Core.Application.Me;
using Erp.Core.Application.Notifications;
using Erp.Core.Application.Reports;
using Erp.Core.Application.NumberSeries;
using Erp.Core.Application.Organization;
using Erp.Core.Application.Partners;
using Erp.Core.Application.Documents;
using Erp.Core.Application.Precision;
using Erp.Core.Application.Anaf;
using Erp.Core.Application.Settings;
using Erp.Core.Application.Properties;
using Erp.Core.Application.Integration;
using Erp.Core.Application.Items;
using Erp.Core.Application.Users;
using Erp.Core.Application.Employees;
using Erp.Core.Contracts;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.Core.Api;

public static class CoreApiRegistration
{
    /// <summary>Contextul cererii si ProblemDetails, comune tuturor modulelor.</summary>
    public static IServiceCollection AddErpApi(this IServiceCollection services)
    {
        services.AddScoped<HttpCurrentContext>();
        services.AddScoped<ICurrentContext>(sp => sp.GetRequiredService<HttpCurrentContext>());
        services.AddScoped<ICurrentUserProfile>(sp => sp.GetRequiredService<HttpCurrentContext>());
        services.AddSingleton<IPersonalDataProtector, PersonalDataProtector>();
        services.AddProblemDetails();
        services.AddExceptionHandler<ErpExceptionHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Transient<Microsoft.AspNetCore.Mvc.ApiExplorer.IApiDescriptionProvider, BadRequestResponses>());
        // Cererile care nu se pot citi ajung la ErpExceptionHandler in orice mediu (400 ProblemDetails cu cod), nu doar in Development.
        services.Configure<Microsoft.AspNetCore.Routing.RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
        // Numerele JSON stricte: contractul OpenAPI are tipuri exacte; sumele si cantitatile circula ca siruri (UI, bani).
        services.ConfigureHttpJsonOptions(json =>
        {
            json.SerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict;
            // Zecimalele modulelor trecute se scriu si se citesc ca text (NET-25, DecimalText).
            json.SerializerOptions.TypeInfoResolver = System.Text.Json.Serialization.Metadata.JsonTypeInfoResolver.WithAddedModifier(
                json.SerializerOptions.TypeInfoResolver ?? new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(), DecimalText.Apply);
            // Listele si obiectele obligatorii lipsa si elementele null ale listelor sunt 400 pe campul lor, nu 500 (NET-10, RequiredValues).
            json.SerializerOptions.TypeInfoResolver = System.Text.Json.Serialization.Metadata.JsonTypeInfoResolver.WithAddedModifier(
                json.SerializerOptions.TypeInfoResolver, RequiredValues.Apply);
        });
        return services;
    }

    /// <summary>Tratarea erorilor si contextul cererii; dupa autentificare, inainte de endpoint-uri.</summary>
    public static IApplicationBuilder UseErpApi(this IApplicationBuilder app)
    {
        app.UseExceptionHandler();
        app.UseMiddleware<CurrentContextMiddleware>();
        return app;
    }

    /// <summary>Endpoint-urile Nucleului, subtiri (NET-03): cererea merge direct in MediatR.</summary>
    public static IEndpointRouteBuilder MapCoreApi(this IEndpointRouteBuilder endpoints)
    {
        var core = endpoints.MapGroup("/api/core").WithTags("Core");
        core.MapGet("/me", (ISender sender, CancellationToken ct) => sender.Send(new GetCurrentUser(), ct))
            .WithName("GetCurrentUser")
            .Produces<CurrentUserDto>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);
        MapOrganization(core);
        MapPartners(core);
        MapSettings(core);
        MapItems(core);
        MapUsers(core);
        MapRoles(core);
        MapExchangeRates(core);
        MapNotifications(core);
        MapReportViews(core);
        MapApproverSubstitutes(core);
        MapDimensions(core);
        MapPrecision(core);
        MapTransactionTypes(core);
        MapAudit(core);
        MapEmployees(core);
        MapLicense(core);
        return endpoints;
    }

    // Administrare › Configurare › Licenta (08, 4.1; macheta 07j din 02.01). Fisierul .lic vine in Base64 (cateva sute de octeti).
    private static void MapLicense(RouteGroupBuilder core)
    {
        core.MapGet("/license", (ISender sender, CancellationToken ct) => sender.Send(new GetLicense(), ct))
            .WithName("GetLicense").Produces<LicenseDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPost("/license", (UploadLicense body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("UploadLicense").Produces<LicenseDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    // Structura organizatorica (macheta 03) si seriile de numerotare (macheta 07c). Antetul X-Company-Id alege firma pe
    // care se verifica permisiunile; 0 = nivelul instalarii (grupuri si firme noi).
    private static void MapOrganization(RouteGroupBuilder core)
    {
        core.MapGet("/cities", ([AsParameters] SearchCities query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("SearchCities").Produces<IReadOnlyList<CityOptionDto>>();
        core.MapGet("/addresses/unresolved/organization", (ISender sender, CancellationToken ct) => sender.Send(new ListUnresolvedOrganizationAddresses(), ct))
            .WithName("ListUnresolvedOrganizationAddresses").Produces<IReadOnlyList<UnresolvedAddressDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/addresses/unresolved/partners", (ISender sender, CancellationToken ct) => sender.Send(new ListUnresolvedPartnerAddresses(), ct))
            .WithName("ListUnresolvedPartnerAddresses").Produces<IReadOnlyList<UnresolvedAddressDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPut("/addresses/organization-city", (SetOrganizationAddressCity body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SetOrganizationAddressCity").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        core.MapPut("/addresses/partner-city", (SetPartnerAddressCity body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SetPartnerAddressCity").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        core.MapGet("/org/tree", (ISender sender, CancellationToken ct) => sender.Send(new GetOrgTree(), ct))
            .WithName("GetOrgTree").Produces<OrgTreeDto>();
        core.MapGet("/org/lookups", (ISender sender, CancellationToken ct) => sender.Send(new GetOrgLookups(), ct))
            .WithName("GetOrgLookups").Produces<OrgLookupsDto>();

        core.MapPost("/groups", (SaveCompanyGroup body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateCompanyGroup").Saves();
        core.MapPut("/groups/{id:int}", (int id, SaveCompanyGroup body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateCompanyGroup").Saves();

        core.MapGet("/companies/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetCompany(id), ct))
            .WithName("GetCompany").Produces<CompanyDetailDto>().ProducesProblem(StatusCodes.Status404NotFound);
        core.MapPost("/companies", (SaveCompany body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateCompany").Saves();
        core.MapPut("/companies/{id:int}", (int id, SaveCompany body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateCompany").Saves();

        core.MapPost("/companies/{companyId:int}/branches", (int companyId, SaveBranch body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = null, CompanyId = companyId }, ct))
            .WithName("CreateBranch").Saves();
        core.MapPut("/companies/{companyId:int}/branches/{id:int}", (int companyId, int id, SaveBranch body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id, CompanyId = companyId }, ct))
            .WithName("UpdateBranch").Saves();

        // Participatiile la capitalul firmei (02.01, 3.1.1); filialele si participatiile detinute vin in arborele /org/tree.
        core.MapPost("/companies/{companyId:int}/shareholdings", (int companyId, SaveCompanyShareholding body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = null, HeldCompanyId = companyId }, ct))
            .WithName("CreateCompanyShareholding").Saves();
        core.MapPut("/companies/{companyId:int}/shareholdings/{id:int}",
                (int companyId, int id, SaveCompanyShareholding body, ISender sender, CancellationToken ct) =>
                    sender.Send(body with { Id = id, HeldCompanyId = companyId }, ct))
            .WithName("UpdateCompanyShareholding").Saves();
        core.MapPost("/companies/{companyId:int}/shareholdings/{id:int}/delete",
                (int companyId, int id, DeleteCompanyShareholdingBody body, ISender sender, CancellationToken ct) =>
                    sender.Send(new DeleteCompanyShareholding(id, companyId, body.RowVersion), ct))
            .WithName("DeleteCompanyShareholding").Saves();

        core.MapPost("/companies/{companyId:int}/locations", (int companyId, SaveLocation body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = null, CompanyId = companyId }, ct))
            .WithName("CreateLocation").Saves();
        core.MapPut("/companies/{companyId:int}/locations/{id:int}", (int companyId, int id, SaveLocation body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id, CompanyId = companyId }, ct))
            .WithName("UpdateLocation").Saves();

        core.MapPost("/companies/{companyId:int}/bank-accounts", (int companyId, SaveCompanyBankAccount body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = null, CompanyId = companyId }, ct))
            .WithName("CreateCompanyBankAccount").Saves();
        core.MapPut("/companies/{companyId:int}/bank-accounts/{id:int}",
                (int companyId, int id, SaveCompanyBankAccount body, ISender sender, CancellationToken ct) =>
                    sender.Send(body with { Id = id, CompanyId = companyId }, ct))
            .WithName("UpdateCompanyBankAccount").Saves();

        core.MapPost("/companies/{companyId:int}/addresses", (int companyId, SaveCompanyAddress body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = null, CompanyId = companyId }, ct))
            .WithName("CreateCompanyAddress").Saves();
        core.MapPut("/companies/{companyId:int}/addresses/{id:int}",
                (int companyId, int id, SaveCompanyAddress body, ISender sender, CancellationToken ct) =>
                    sender.Send(body with { Id = id, CompanyId = companyId }, ct))
            .WithName("UpdateCompanyAddress").Saves();

        core.MapPost("/companies/{companyId:int}/contacts", (int companyId, SaveCompanyContact body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = null, CompanyId = companyId }, ct))
            .WithName("CreateCompanyContact").Saves();
        core.MapPut("/companies/{companyId:int}/contacts/{id:int}",
                (int companyId, int id, SaveCompanyContact body, ISender sender, CancellationToken ct) =>
                    sender.Send(body with { Id = id, CompanyId = companyId }, ct))
            .WithName("UpdateCompanyContact").Saves();

        core.MapPost("/address-types", (SaveAddressType body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateAddressType").Saves();
        core.MapPut("/address-types/{id:int}", (int id, SaveAddressType body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateAddressType").Saves();

        core.MapGet("/companies/{companyId:int}/number-series", (int companyId, short? year, ISender sender, CancellationToken ct) =>
                sender.Send(new ListNumberSeries(companyId, year), ct))
            .WithName("ListNumberSeries").Produces<IReadOnlyList<NumberSeriesDto>>();
        core.MapPost("/companies/{companyId:int}/number-series", (int companyId, SaveNumberSeries body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = null, CompanyId = companyId }, ct))
            .WithName("CreateNumberSeries").Saves();
        core.MapPut("/companies/{companyId:int}/number-series/{id:int}",
                (int companyId, int id, SaveNumberSeries body, ISender sender, CancellationToken ct) =>
                    sender.Send(body with { Id = id, CompanyId = companyId }, ct))
            .WithName("UpdateNumberSeries").Saves();
        core.MapGet("/companies/{companyId:int}/number-series-rules", (int companyId, ISender sender, CancellationToken ct) =>
                sender.Send(new ListNumberSeriesRules(companyId), ct))
            .WithName("ListNumberSeriesRules").Produces<NumberSeriesRulePageDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPost("/companies/{companyId:int}/number-series-rules", (int companyId, SaveNumberSeriesRule body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = null, CompanyId = companyId }, ct))
            .WithName("CreateNumberSeriesRule").Saves();
        core.MapPut("/companies/{companyId:int}/number-series-rules/{id:int}",
                (int companyId, int id, SaveNumberSeriesRule body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id, CompanyId = companyId }, ct))
            .WithName("UpdateNumberSeriesRule").Saves();
        core.MapGet("/number-series/options", ([AsParameters] GetNumberSeriesOptions query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetNumberSeriesOptions").Produces<NumberSeriesOptions>();
        core.MapPost("/companies/{companyId:int}/number-series/{id:int}/close",
                (int companyId, int id, CloseNumberSeriesBody body, ISender sender, CancellationToken ct) =>
                    sender.Send(new CloseNumberSeries(id, companyId, body.RowVersion), ct))
            .WithName("CloseNumberSeries").Saves();
    }

    // Configurare › Setari (macheta 07f) si interogarea ANAF a unui CUI („Preia de la ANAF” pe fisa partenerului).
    private static void MapSettings(RouteGroupBuilder core)
    {
        // Email SMTP (02.01, 4.7; macheta 07f): setarile instalarii, parola criptata, emailul de test.
        core.MapGet("/settings/smtp", (ISender sender, CancellationToken ct) => sender.Send(new GetSmtpSettings(), ct))
            .WithName("GetSmtpSettings").Produces<SmtpSettingsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPut("/settings/smtp", (SaveSmtpSettings body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveSmtpSettings").Produces<SmtpSettingsDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        core.MapPost("/settings/smtp/test", (SendTestEmail body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SendTestEmail").Produces<SmtpTestResultDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        // Retentia datelor tehnice (02.01, 4.9): duratele folosite de jobul zilnic din Worker.
        core.MapGet("/settings/retention", (ISender sender, CancellationToken ct) => sender.Send(new GetRetentionSettings(), ct))
            .WithName("GetRetentionSettings").Produces<RetentionSettingsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPut("/settings/retention", (SaveRetentionSettings body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveRetentionSettings").Produces<RetentionSettingsDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        core.MapGet("/settings", (ISender sender, CancellationToken ct) => sender.Send(new GetInstallationSettings(), ct))
            .WithName("GetInstallationSettings").Produces<InstallationSettingsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPut("/settings", (SaveInstallationSettings body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveInstallationSettings").Produces<InstallationSettingsDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        core.MapGet("/property-definitions", (string entityType, ISender sender, CancellationToken ct) => sender.Send(new ListPropertyDefinitions(entityType), ct))
            .WithName("ListPropertyDefinitions").Produces<IReadOnlyList<PropertyDefinitionAdminDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPost("/property-definitions", (SavePropertyDefinition body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreatePropertyDefinition").Saves();
        core.MapPut("/property-definitions/{id:int}", (int id, SavePropertyDefinition body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("UpdatePropertyDefinition").Saves();
        MapImport(core);
        core.MapGet("/anaf/companies/{fiscalCode}", (string fiscalCode, ISender sender, CancellationToken ct) => sender.Send(new LookupAnafCompany(fiscalCode), ct))
            .WithName("LookupAnafCompany").Produces<AnafCompanyDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
    }

    // Parteneri (macheta 04): nomenclator la nivelul instalarii; permisiunile se verifica pe firma curenta (X-Company-Id).
    private static void MapPartners(RouteGroupBuilder core)
    {
        // Modalitatile de plata si codurile UNCL 4461 (02.03, V1 3.8; Nucleu 3.5), comune modulelor.
        core.MapGet("/payment-methods", (ISender sender, CancellationToken ct) => sender.Send(new GetPaymentMethods(), ct))
            .WithName("GetPaymentMethods").Produces<PaymentMethodsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPost("/payment-methods", (SavePaymentMethod body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreatePaymentMethod").Saves();
        core.MapPut("/payment-methods/{id:int}", (int id, SavePaymentMethod body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdatePaymentMethod").Saves();
        // Proprietarii posibili (comun, firma curenta, punctele ei de lucru si locatiile; 21.11.2026) pentru Item sau Partner.
        core.MapGet("/owner-options/{entity}", (string entity, ISender sender, CancellationToken ct) => sender.Send(new GetOwnerOptions(entity), ct))
            .WithName("GetOwnerOptions").Produces<OwnerOptionsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/partners", ([AsParameters] SearchPartners query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("SearchPartners").Produces<PartnerPageDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/partners/export", async ([AsParameters] ExportPartners query, ISender sender, CancellationToken ct) =>
                File(await sender.Send(query, ct)))
            .WithName("ExportPartners").Produces<byte[]>(StatusCodes.Status200OK, FileDto.Xlsx).ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/partners/lookups", (ISender sender, CancellationToken ct) => sender.Send(new GetPartnerLookups(), ct))
            .WithName("GetPartnerLookups").Produces<PartnerLookupsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/partners/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetPartner(id), ct))
            .WithName("GetPartner").Produces<PartnerDetailDto>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        core.MapGet("/partners/{id:int}/history", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetPartnerHistory(id), ct))
            .WithName("GetPartnerHistory").Produces<IReadOnlyList<PartnerHistoryEntryDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/duplicates/{entityType:int}", (byte entityType, ISender sender, CancellationToken ct) => sender.Send(new FindDuplicates(entityType), ct))
            .WithName("FindDuplicates").Produces<IReadOnlyList<DuplicatePairDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPost("/duplicates/1/merge", (MergePartners body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("MergePartners").Saves();
        core.MapPost("/duplicates/2/merge", (MergeItems body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("MergeItems").Saves();
        core.MapPost("/duplicates/1/ignore", (IgnorePartnerDuplicate body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("IgnorePartnerDuplicate").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPost("/duplicates/2/ignore", (IgnoreItemDuplicate body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("IgnoreItemDuplicate").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/partners/{id:int}/block", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetPartnerBlock(id), ct))
            .WithName("GetPartnerBlock").Produces<PartnerBlockDto>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        core.MapPut("/partners/{id:int}/block", (int id, SetPartnerBlock body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { PartnerId = id }, ct))
            .WithName("SetPartnerBlock").Saves();
        core.MapGet("/value-lists", (ISender sender, CancellationToken ct) => sender.Send(new ListValueLists(), ct))
            .WithName("ListValueLists").Produces<IReadOnlyList<ValueListDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/value-lists/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetValueList(id), ct))
            .WithName("GetValueList").Produces<ValueListDetailDto>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        core.MapPost("/value-lists", (SaveValueList body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateValueList").Saves();
        core.MapPut("/value-lists/{id:int}", (int id, SaveValueList body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateValueList").Saves();
        core.MapPost("/value-lists/{id:int}/groups", (int id, SaveValueListGroup body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null, ValueListId = id }, ct))
            .WithName("CreateValueListGroup").Saves();
        core.MapPut("/value-lists/{id:int}/groups/{groupId:int}", (int id, int groupId, SaveValueListGroup body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = groupId, ValueListId = id }, ct))
            .WithName("UpdateValueListGroup").Saves();
        core.MapPost("/value-lists/{id:int}/values", (int id, SaveValueListValue body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null, ValueListId = id }, ct))
            .WithName("CreateValueListValue").Saves();
        core.MapPut("/value-lists/{id:int}/values/{valueId:int}", (int id, int valueId, SaveValueListValue body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = valueId, ValueListId = id }, ct))
            .WithName("UpdateValueListValue").Saves();
        core.MapGet("/item-attributes", (ISender sender, CancellationToken ct) => sender.Send(new ListItemAttributeDefinitions(), ct))
            .WithName("ListItemAttributeDefinitions").Produces<IReadOnlyList<ItemAttributeDefinitionDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPost("/item-attributes", (SaveItemAttributeDefinition body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateItemAttributeDefinition").Saves();
        core.MapPut("/item-attributes/{id:int}", (int id, SaveItemAttributeDefinition body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateItemAttributeDefinition").Saves();
        core.MapGet("/items/{id:int}/model", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetItemModel(id), ct))
            .WithName("GetItemModel").Produces<ItemModelDto>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        core.MapPut("/items/{id:int}/model", (int id, SaveItemModel body, ISender sender, CancellationToken ct) => sender.Send(body with { ItemId = id }, ct))
            .WithName("SaveItemModel").Saves();
        core.MapGet("/item-groups/{id:int}/palette", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetItemGroupPalette(id), ct))
            .WithName("GetItemGroupPalette").Produces<IReadOnlyList<ItemGroupPaletteValueDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPut("/item-groups/{id:int}/palette", (int id, SaveItemGroupPalette body, ISender sender, CancellationToken ct) => sender.Send(body with { ItemGroupId = id }, ct))
            .WithName("SaveItemGroupPalette").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/variants", ([AsParameters] SearchItemVariants query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("SearchItemVariants").Produces<IReadOnlyList<ItemVariantOptionDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/items/{id:int}/variants", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetItemVariants(id), ct))
            .WithName("GetItemVariants").Produces<ItemVariantPageDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPost("/items/{id:int}/variants/generate", (int id, ISender sender, CancellationToken ct) => sender.Send(new GenerateItemVariants(id), ct))
            .WithName("GenerateItemVariants").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPost("/items/{id:int}/variants/ensure", (int id, EnsureItemVariant body, ISender sender, CancellationToken ct) => sender.Send(body with { ItemId = id }, ct))
            .WithName("EnsureItemVariant").Produces<EnsuredVariant>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPut("/items/{id:int}/variants/{variantId:int}", (int id, int variantId, SaveItemVariant body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = variantId, ItemId = id }, ct))
            .WithName("UpdateItemVariant").Saves();
        core.MapGet("/items/{id:int}/references", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetItemReferences(id), ct))
            .WithName("GetItemReferences").Produces<IReadOnlyList<ItemReferenceItemDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPost("/items/{id:int}/references", (int id, SaveItemReference body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = null, ItemId = id }, ct))
            .WithName("CreateItemReference").Saves();
        core.MapPut("/items/{id:int}/references/{referenceId:int}", (int id, int referenceId, SaveItemReference body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = referenceId, ItemId = id }, ct))
            .WithName("UpdateItemReference").Saves();
        core.MapGet("/items/{id:int}/translations", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetItemTranslations(id), ct))
            .WithName("GetItemTranslations").Produces<IReadOnlyList<ItemTranslationDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPut("/items/{id:int}/translations", (int id, SaveItemTranslations body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { ItemId = id }, ct))
            .WithName("SaveItemTranslations").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/items/{id:int}/block", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetItemBlock(id), ct))
            .WithName("GetItemBlock").Produces<ItemBlockDto>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        core.MapPut("/items/{id:int}/block", (int id, SetItemBlock body, ISender sender, CancellationToken ct) => sender.Send(body with { ItemId = id }, ct))
            .WithName("SetItemBlock").Saves();
        core.MapPost("/partners/{id:int}/personal-id", (int id, ISender sender, CancellationToken ct) => sender.Send(new RevealPartnerPersonalId(id), ct))
            .WithName("RevealPartnerPersonalId").Produces<PartnerPersonalIdDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);

        core.MapPost("/partners", (SavePartner body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreatePartner").Saves();
        core.MapPut("/partners/{id:int}", (int id, SavePartner body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdatePartner").Saves();

        core.MapPost("/partners/{partnerId:int}/addresses", (int partnerId, SavePartnerAddress body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = null, PartnerId = partnerId }, ct))
            .WithName("CreatePartnerAddress").Saves();
        core.MapPut("/partners/{partnerId:int}/addresses/{id:int}", (int partnerId, int id, SavePartnerAddress body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id, PartnerId = partnerId }, ct))
            .WithName("UpdatePartnerAddress").Saves();

        core.MapPost("/partners/{partnerId:int}/bank-accounts", (int partnerId, SavePartnerBankAccount body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = null, PartnerId = partnerId }, ct))
            .WithName("CreatePartnerBankAccount").Saves();
        core.MapPut("/partners/{partnerId:int}/bank-accounts/{id:int}",
                (int partnerId, int id, SavePartnerBankAccount body, ISender sender, CancellationToken ct) =>
                    sender.Send(body with { Id = id, PartnerId = partnerId }, ct))
            .WithName("UpdatePartnerBankAccount").Saves();

        core.MapPost("/partners/{partnerId:int}/contacts", (int partnerId, SavePartnerContact body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = null, PartnerId = partnerId }, ct))
            .WithName("CreatePartnerContact").Saves();
        core.MapPut("/partners/{partnerId:int}/contacts/{id:int}", (int partnerId, int id, SavePartnerContact body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id, PartnerId = partnerId }, ct))
            .WithName("UpdatePartnerContact").Saves();

        core.MapPost("/partner-groups", (SavePartnerGroup body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreatePartnerGroup").Saves();
        core.MapPut("/partner-groups/{id:int}", (int id, SavePartnerGroup body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdatePartnerGroup").Saves();
    }

    // Articole (macheta 05/05b) si nomenclatoarele lor (Configurare › Nomenclatoare, macheta 07).
    private static void MapItems(RouteGroupBuilder core)
    {
        core.MapGet("/items", ([AsParameters] SearchItems query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("SearchItems").Produces<ItemPageDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/items/export", async ([AsParameters] ExportItems query, ISender sender, CancellationToken ct) => File(await sender.Send(query, ct)))
            .WithName("ExportItems").Produces<byte[]>(StatusCodes.Status200OK, FileDto.Xlsx).ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/items/lookups", (ISender sender, CancellationToken ct) => sender.Send(new GetItemLookups(), ct))
            .WithName("GetItemLookups").Produces<ItemLookupsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/items/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetItem(id), ct))
            .WithName("GetItem").Produces<ItemDetailDto>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        core.MapGet("/items/{id:int}/history", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetItemHistory(id), ct))
            .WithName("GetItemHistory").Produces<IReadOnlyList<PartnerHistoryEntryDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPost("/items", (SaveItem body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateItem").Saves();
        core.MapPut("/items/{id:int}", (int id, SaveItem body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateItem").Saves();
        core.MapPost("/items/{itemId:int}/barcodes", (int itemId, SaveItemBarcode body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = null, ItemId = itemId }, ct))
            .WithName("CreateItemBarcode").Saves();
        core.MapPut("/items/{itemId:int}/barcodes/{id:int}", (int itemId, int id, SaveItemBarcode body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id, ItemId = itemId }, ct))
            .WithName("UpdateItemBarcode").Saves();

        // Nomenclatoarele INS de comert exterior (02.04 A6 3.6 si 3.7; ecranele a6-06, a6-08, a6-09).
        core.MapGet("/cn-codes", ([AsParameters] SearchCnCodes query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("SearchCnCodes").Produces<IReadOnlyList<CnCodeDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/cn-codes/{key}/history", (string key, ISender sender, CancellationToken ct) => sender.Send(new GetCnCodeHistory(key), ct))
            .WithName("GetCnCodeHistory").Produces<IReadOnlyList<CnCodeVersionDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/cn-codes/review", (ISender sender, CancellationToken ct) => sender.Send(new ListCnCodesToReview(), ct))
            .WithName("ListCnCodesToReview").Produces<IReadOnlyList<CnReviewRowDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/trade-nomenclatures", (ISender sender, CancellationToken ct) => sender.Send(new GetTradeNomenclatures(), ct))
            .WithName("GetTradeNomenclatures").Produces<TradeNomenclaturesDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPut("/trade-nomenclatures/delivery-terms/{code}", (string code, SaveDeliveryTermFlags body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Code = code }, ct))
            .WithName("SaveDeliveryTermFlags").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        core.MapPost("/trade-nomenclatures/imports", (AnalyzeNomenclatureImport body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("AnalyzeNomenclatureImport").Produces<NomenclatureImportBatchDto>().ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/trade-nomenclatures/imports/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetNomenclatureImport(id), ct))
            .WithName("GetNomenclatureImport").Produces<NomenclatureImportBatchDto>().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        core.MapPost("/trade-nomenclatures/imports/{id:int}/decisions", (int id, DecideNomenclatureImport body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { BatchId = id }, ct))
            .WithName("DecideNomenclatureImport").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        core.MapPost("/trade-nomenclatures/imports/{id:int}/apply", (int id, ISender sender, CancellationToken ct) =>
                sender.Send(new ApplyNomenclatureImport(id), ct))
            .WithName("ApplyNomenclatureImport").Produces<NomenclatureImportBatchDto>().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        core.MapGet("/item-families", (ISender sender, CancellationToken ct) => sender.Send(new ListItemFamilies(), ct))
            .WithName("ListItemFamilies").Produces<IReadOnlyList<ItemFamilyDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/item-families/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetItemFamily(id), ct))
            .WithName("GetItemFamily").Produces<ItemFamilyDetailDto>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        core.MapPut("/item-families", (SaveItemFamily body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveItemFamily").Produces<ItemFamilySaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        core.MapGet("/item-families/{id:int}/cn-preview", (int id, string? cnCode, ISender sender, CancellationToken ct) => sender.Send(new PreviewItemFamilyCnCode(id, cnCode), ct))
            .WithName("PreviewItemFamilyCnCode").Produces<ItemFamilyCnPreviewDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPut("/items/{id:int}/family", (int id, SetItemFamily body, ISender sender, CancellationToken ct) => sender.Send(body with { ItemId = id }, ct))
            .WithName("SetItemFamily").Produces<ItemFamilyChanged>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        core.MapPut("/items/{id:int}/trade-info", (int id, SaveItemTradeInfo body, ISender sender, CancellationToken ct) => sender.Send(body with { ItemId = id }, ct))
            .WithName("SaveItemTradeInfo").Produces<SavedEntity>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        core.MapPut("/item-variants/{id:int}/cn-code", (int id, SetItemVariantCnCode body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { VariantId = id }, ct))
            .WithName("SetItemVariantCnCode").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        // Nomenclatoarele e-Factura (02.03 V5 3.7, 3.8; pasul V5.5): sarbatorile legale, codurile UN/ECE si CPV, CPV-ul articolului.
        core.MapGet("/public-holidays", ([AsParameters] ListPublicHolidays query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("ListPublicHolidays").Produces<IReadOnlyList<PublicHolidayDto>>().ProducesValidationProblem();
        core.MapPut("/public-holidays", (SavePublicHoliday body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SavePublicHoliday").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapDelete("/public-holidays/{date}", (DateOnly date, ISender sender, CancellationToken ct) => sender.Send(new DeletePublicHoliday(date), ct))
            .WithName("DeletePublicHoliday").Produces<int>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        core.MapGet("/unece-units", ([AsParameters] SearchUneceUnits query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("SearchUneceUnits").Produces<IReadOnlyList<UneceUnitDto>>();
        core.MapGet("/cpv-codes", ([AsParameters] SearchCpvCodes query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("SearchCpvCodes").Produces<IReadOnlyList<CpvCodeDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPut("/items/{id:int}/cpv-code", (int id, SetItemCpvCode body, ISender sender, CancellationToken ct) => sender.Send(body with { ItemId = id }, ct))
            .WithName("SetItemCpvCode").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        core.MapPut("/vat-rates", (SaveVatRates body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveVatRates").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        core.MapPut("/units-of-measure", (SaveUnitsOfMeasure body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveUnitsOfMeasure").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        core.MapPost("/uom-sets", (SaveUomSet body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateUomSet").Saves();
        core.MapPut("/uom-sets/{id:int}", (int id, SaveUomSet body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateUomSet").Saves();
        core.MapPost("/item-groups", (SaveItemGroup body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateItemGroup").Saves();
        core.MapPut("/item-groups/{id:int}", (int id, SaveItemGroup body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateItemGroup").Saves();
    }

    // Utilizatori (machetele 06, 06b, 06c): conturile din Nucleu si cele de autentificare; Core.User.Manage la nivelul instalarii.
    private static void MapUsers(RouteGroupBuilder core)
    {
        core.MapGet("/users", ([AsParameters] SearchUsers query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("SearchUsers").Produces<UserPageDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/users/lookups", (ISender sender, CancellationToken ct) => sender.Send(new GetUserLookups(), ct))
            .WithName("GetUserLookups").Produces<UserLookupsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/users/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetUser(id), ct))
            .WithName("GetUser").Produces<UserDetailDto>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        core.MapGet("/users/{id:int}/history", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetUserHistory(id), ct))
            .WithName("GetUserHistory").Produces<IReadOnlyList<PartnerHistoryEntryDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/users/{id:int}/sessions", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetUserSessions(id), ct))
            .WithName("GetUserSessions").Produces<IReadOnlyList<IdentityAccountSession>>()
            .ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);

        core.MapPost("/users", (SaveUser body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateUser").SavesUser();
        core.MapPut("/users/{id:int}", (int id, SaveUser body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateUser").SavesUser();
        core.MapPost("/users/{id:int}/reset-password", (int id, ISender sender, CancellationToken ct) => sender.Send(new ResetUserPassword(id), ct))
            .WithName("ResetUserPassword").Produces<TemporaryPasswordDto>().SecurityAction();
        core.MapPost("/users/{id:int}/unlock", (int id, ISender sender, CancellationToken ct) => sender.Send(new UnlockUser(id), ct))
            .WithName("UnlockUser").Produces<bool>().SecurityAction();
        core.MapPost("/users/{id:int}/reset-two-factor", (int id, ISender sender, CancellationToken ct) => sender.Send(new ResetUserTwoFactor(id), ct))
            .WithName("ResetUserTwoFactor").Produces<bool>().SecurityAction();
        core.MapPost("/users/{id:int}/revoke-sessions", (int id, RevokeUserSessionsBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new RevokeUserSessions(id, body.SessionId), ct))
            .WithName("RevokeUserSessions").Produces<bool>().SecurityAction();
    }

    // Configurare › Precizie (02.01, 3.5; macheta 07d): politicile de zecimale si precizia unui articol pe firma curenta.
    private static void MapPrecision(RouteGroupBuilder core)
    {
        core.MapGet("/precision-policies", (ISender sender, CancellationToken ct) => sender.Send(new GetPrecisionPolicies(), ct))
            .WithName("GetPrecisionPolicies").Produces<PrecisionPageDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/precision", ([AsParameters] ResolvePrecision query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("ResolvePrecision").Produces<PrecisionInfo>().ProducesValidationProblem();
        core.MapPost("/precision-policies", (SavePrecisionPolicy body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreatePrecisionPolicy").Saves();
        core.MapPut("/precision-policies/{id:int}", (int id, SavePrecisionPolicy body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("UpdatePrecisionPolicy").Saves();
    }

    // Configurare › Documente › Tranzactii (02.01, 3.6; a1-01) si asistentul de generare comun (3.6.4; a1-02).
    private static void MapTransactionTypes(RouteGroupBuilder core)
    {
        core.MapGet("/transaction-types", (ISender sender, CancellationToken ct) => sender.Send(new GetTransactionTypes(), ct))
            .WithName("GetTransactionTypes").Produces<TransactionsPageDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPost("/transaction-types", (SaveTransactionType body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CopyTransactionType").Saves();
        core.MapPut("/transaction-types/{id:int}", (int id, SaveTransactionType body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id, CopiedFromId = null }, ct))
            .WithName("UpdateTransactionType").Saves();

        core.MapGet("/document-generation/transactions", ([AsParameters] ListTransactionsForDocument query, ISender sender, CancellationToken ct) =>
                sender.Send(query, ct))
            .WithName("ListTransactionsForDocument").Produces<IReadOnlyList<TransactionTypeDto>>().ProducesValidationProblem();
        core.MapGet("/document-generation/transactions/{id:int}", (int id, ISender sender, CancellationToken ct) =>
                sender.Send(new GetTransactionForGeneration(id), ct))
            .WithName("GetTransactionForGeneration").Produces<TransactionTypeDto>().ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict).ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/document-generation/sources", ([AsParameters] FindGenerationSources query, ISender sender, CancellationToken ct) =>
                sender.Send(query, ct))
            .WithName("FindGenerationSources").Produces<IReadOnlyList<SourceDocumentRow>>().ProducesProblem(StatusCodes.Status409Conflict);
        core.MapPost("/document-generation/lines", (GetGenerationLines body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("GetGenerationLines").Produces<IReadOnlyList<GenerationLineDto>>().ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        core.MapPost("/document-generation/excess-preview", (PreviewGenerationExcess body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("PreviewGenerationExcess").Produces<IReadOnlyList<GenerationExcessPercent>>().ProducesValidationProblem();

        // Drumul documentului (panoul „Legaturi”, a1-03): amonte si aval, pe firma curenta.
        core.MapGet("/document-links/trail", ([AsParameters] GetDocumentTrail query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetDocumentTrail").Produces<DocumentTrail>().ProducesValidationProblem();
    }

    // Configurare › Audit (02.01, 11; macheta 07h): jurnalul de audit si de autentificari, doar citire; Istoricul fisei firmei.
    private static void MapAudit(RouteGroupBuilder core)
    {
        // Monitorul de integrari (02.01, 4.5; macheta 07i): contoarele, lista mesajelor outbox, detaliul si reluarea celor esuate.
        core.MapGet("/outbox/summary", (ISender sender, CancellationToken ct) => sender.Send(new GetOutboxSummary(), ct))
            .WithName("GetOutboxSummary").Produces<OutboxSummaryDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/outbox", ([AsParameters] SearchOutbox query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("SearchOutbox").Produces<OutboxPageDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/outbox/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetOutboxMessage(id), ct))
            .WithName("GetOutboxMessage").Produces<OutboxMessageDetailDto>().ProducesProblem(StatusCodes.Status404NotFound);
        core.MapPost("/outbox/retry", (RetryOutboxMessages body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("RetryOutboxMessages").Produces<OutboxRetryResultDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status409Conflict);
        core.MapGet("/audit", ([AsParameters] SearchAudit query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("SearchAudit").Produces<AuditPageDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/audit/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetAuditEntry(id), ct))
            .WithName("GetAuditEntry").Produces<AuditEntryDetailDto>().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        core.MapGet("/audit/logins", ([AsParameters] SearchLoginEvents query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("SearchLoginEvents").Produces<LoginEventPageDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/companies/{id:int}/versions", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetCompanyVersions(id), ct))
            .WithName("GetCompanyVersions").Produces<IReadOnlyList<CompanyVersionDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/companies/{id:int}/history", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetCompanyHistory(id), ct))
            .WithName("GetCompanyHistory").Produces<IReadOnlyList<PartnerHistoryEntryDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
    }

    // Configurare › Dimensiuni (02.01, 3.5; macheta 07k): centre de cost, proiecte, gestiuni, santiere.
    private static void MapDimensions(RouteGroupBuilder core)
    {
        core.MapPost("/dimension-types", (SaveDimensionType body, ISender sender, CancellationToken ct) => sender.Send(body with { IsNew = true }, ct))
            .WithName("CreateDimensionType").Saves();
        core.MapPut("/dimension-types/{code}", (string code, SaveDimensionType body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Code = code, IsNew = false }, ct))
            .WithName("UpdateDimensionType").Saves();
        core.MapGet("/default-dimensions/{source:int}/{sourceId:int}", (byte source, int sourceId, ISender sender, CancellationToken ct) =>
                sender.Send(new GetDefaultDimensions(source, sourceId), ct))
            .WithName("GetDefaultDimensions").Produces<DefaultDimensionPageDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPut("/default-dimensions/{source:int}/{sourceId:int}", (byte source, int sourceId, SaveDefaultDimensions body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Source = source, SourceId = sourceId }, ct))
            .WithName("SaveDefaultDimensions").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/dimension-combinations", (ISender sender, CancellationToken ct) => sender.Send(new GetDimensionCombinations(), ct))
            .WithName("GetDimensionCombinations").Produces<IReadOnlyList<DimensionCombinationDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPost("/dimension-combinations", (SaveDimensionCombination body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CreateDimensionCombination").Saves();
        core.MapDelete("/dimension-combinations/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new DeleteDimensionCombination(id), ct))
            .WithName("DeleteDimensionCombination").Produces<int>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        core.MapGet("/dimensions", ([AsParameters] GetDimensions query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetDimensions").Produces<DimensionPageDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPost("/dimensions", (SaveDimensionValue body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateDimensionValue").Saves();
        core.MapPut("/dimensions/{id:int}", (int id, SaveDimensionValue body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateDimensionValue").Saves();
    }

    // Configurare › Cursuri valutare (02.01, 4.3; macheta 07b): valutele, cursurile BNR (doar citire) si cele manuale.
    private sealed record ActiveBody(bool IsActive);

    private static void MapApproverSubstitutes(RouteGroupBuilder core)
    {
        core.MapGet("/approver-substitutes", ([AsParameters] ListApproverSubstitutes query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("ListApproverSubstitutes").Produces<IReadOnlyList<ApproverSubstituteDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPut("/approver-substitutes", (SaveApproverSubstitute command, ISender sender, CancellationToken ct) => sender.Send(command, ct))
            .WithName("SaveApproverSubstitute").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        core.MapDelete("/approver-substitutes/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new DeleteApproverSubstitute(id), ct))
            .WithName("DeleteApproverSubstitute").Produces<bool>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static void MapReportViews(RouteGroupBuilder core)
    {
        core.MapGet("/report-views", ([AsParameters] ListReportViews query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("ListReportViews").Produces<IReadOnlyList<ReportViewDto>>();
        core.MapPut("/report-views", (SaveReportView command, ISender sender, CancellationToken ct) => sender.Send(command, ct))
            .WithName("SaveReportView").Produces<ReportViewSaved>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        core.MapGet("/report-schedules", ([AsParameters] ListReportSchedules query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("ListReportSchedules").Produces<IReadOnlyList<ReportScheduleDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPut("/report-schedules", (SaveReportSchedule command, ISender sender, CancellationToken ct) => sender.Send(command, ct))
            .WithName("SaveReportSchedule").Produces<int>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        core.MapPost("/report-schedules/{id:int}/active", (int id, ActiveBody body, ISender sender, CancellationToken ct) => sender.Send(new SetReportScheduleActive(id, body.IsActive), ct))
            .WithName("SetReportScheduleActive").Produces<bool>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        core.MapDelete("/report-schedules/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new DeleteReportSchedule(id), ct))
            .WithName("DeleteReportSchedule").Produces<bool>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        core.MapDelete("/report-views/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new DeleteReportView(id), ct))
            .WithName("DeleteReportView").Produces<bool>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static void MapNotifications(RouteGroupBuilder core)
    {
        core.MapGet("/notifications", ([AsParameters] GetMyNotifications query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetMyNotifications").Produces<NotificationListDto>().ProducesValidationProblem();
        core.MapPost("/notifications/{id:long}/read", (long id, ISender sender, CancellationToken ct) => sender.Send(new MarkNotificationRead(id), ct))
            .WithName("MarkNotificationRead").Produces<bool>();
        core.MapPost("/notifications/read-all", (ISender sender, CancellationToken ct) => sender.Send(new MarkAllNotificationsRead(), ct))
            .WithName("MarkAllNotificationsRead").Produces<bool>();
    }

    private static void MapExchangeRates(RouteGroupBuilder core)
    {
        core.MapGet("/exchange-rates", ([AsParameters] GetExchangeRates query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetExchangeRates").Produces<ExchangeRatesDto>().ProducesValidationProblem();
        core.MapGet("/currencies", (ISender sender, CancellationToken ct) => sender.Send(new GetCurrencies(), ct))
            .WithName("GetCurrencies").Produces<IReadOnlyList<CurrencyDto>>();
        core.MapGet("/exchange-rates/rate", ([AsParameters] GetExchangeRate query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetExchangeRate").Produces<ExchangeRateDto>().ProducesProblem(StatusCodes.Status409Conflict);
        core.MapPost("/exchange-rates/manual", (SaveManualExchangeRate body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateManualExchangeRate").Saves();
        core.MapPut("/exchange-rates/manual/{id:int}", (int id, SaveManualExchangeRate body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("UpdateManualExchangeRate").Saves();
        core.MapPost("/exchange-rates/import-bnr", (ISender sender, CancellationToken ct) => sender.Send(new ImportBnrRates(), ct))
            .WithName("ImportBnrRates").Produces<BnrImportResultDto>().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        core.MapPut("/currencies/{code}/active", (string code, SetCurrencyActiveBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new SetCurrencyActive(code, body.IsActive, body.RowVersion), ct))
            .WithName("SetCurrencyActive").Produces<byte[]>().ProducesValidationProblem().SecurityAction();
    }

    // Configurare › Roluri (02.01, 8; macheta 07e si vederea „Roluri și utilizatori”): Core.Role.Manage.
    private static void MapRoles(RouteGroupBuilder core)
    {
        core.MapGet("/roles/matrix", ([AsParameters] GetRoleMatrix query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetRoleMatrix").Produces<RoleMatrixDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/companies/{id:int}/access", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetCompanyAccess(id), ct))
            .WithName("GetCompanyAccess").Produces<RoleMatrixDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPost("/roles", (SaveRole body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateRole").Saves();
        core.MapPut("/roles/{id:int}", (int id, SaveRole body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateRole").Saves();
        core.MapPost("/roles/{id:int}/delete", (int id, DeleteRoleBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new DeleteRole(id, body.RowVersion), ct))
            .WithName("DeleteRole").Produces<bool>().SecurityAction();
        core.MapPut("/users/{id:int}/permission-overrides", (int id, SaveUserPermissionOverridesBody body, ISender sender, CancellationToken ct) =>
                sender.Send(new SaveUserPermissionOverrides(id, body.CompanyId, body.Overrides), ct))
            .WithName("SaveUserPermissionOverrides").Produces<bool>().ProducesValidationProblem().SecurityAction();
    }

    // Angajati: fisa minima din Nucleu (02.01, 3.4), de care se leaga utilizatorii angajati; modulul HR o extinde.
    private static void MapEmployees(RouteGroupBuilder core)
    {
        core.MapGet("/employees", ([AsParameters] SearchEmployees query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("SearchEmployees").Produces<EmployeePageDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/employees/lookups", (ISender sender, CancellationToken ct) => sender.Send(new GetEmployeeLookups(), ct))
            .WithName("GetEmployeeLookups").Produces<EmployeeLookupsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/employees/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetEmployee(id), ct))
            .WithName("GetEmployee").Produces<EmployeeDetailDto>().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        core.MapGet("/employees/{id:int}/history", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetEmployeeHistory(id), ct))
            .WithName("GetEmployeeHistory").Produces<IReadOnlyList<PartnerHistoryEntryDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPost("/employees", (SaveEmployee body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null }, ct))
            .WithName("CreateEmployee").Saves();
        core.MapPut("/employees/{id:int}", (int id, SaveEmployee body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateEmployee").Saves();
    }

    // Configurare › Import (macheta 07g; fluxul 02.01, 4.8): sablon, incarcare si validare, confirmare in loturi, randuri cu erori.
    private static void MapImport(RouteGroupBuilder core)
    {
        core.MapGet("/import/partners/template", async (ISender sender, CancellationToken ct) => File(await sender.Send(new GetPartnerImportTemplate(), ct)))
            .WithName("GetPartnerImportTemplate").Produces<byte[]>(StatusCodes.Status200OK, FileDto.Xlsx).ProducesProblem(StatusCodes.Status403Forbidden);

        // Analiza (cu verificarea ANAF optionala) ruleaza in afara tranzactiei; jobul se salveaza apoi, in tranzactia lui.
        core.MapPost("/import/partners", async (UploadPartnerImport body, ISender sender, CancellationToken ct) =>
            {
                var analysis = await sender.Send(new AnalyzePartnerImport(body.FileName, body.FileBase64, body.AnafCheck), ct);
                return await sender.Send(new CreatePartnerImportJob(analysis), ct);
            })
            .WithName("UploadPartnerImport").Produces<ImportJobDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        core.MapGet("/import/items/template", async (ISender sender, CancellationToken ct) => File(await sender.Send(new GetItemImportTemplate(), ct)))
            .WithName("GetItemImportTemplate").Produces<byte[]>(StatusCodes.Status200OK, FileDto.Xlsx).ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapPost("/import/items", async (UploadItemImport body, ISender sender, CancellationToken ct) =>
            {
                var analysis = await sender.Send(new AnalyzeItemImport(body.FileName, body.FileBase64), ct);
                return await sender.Send(new CreateItemImportJob(analysis), ct);
            })
            .WithName("UploadItemImport").Produces<ImportJobDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        // Confirmarea: loturi de cate 500 de randuri, fiecare in tranzactia lui (4.8 pasul 4). Un lot esuat lasa importul partial.
        core.MapPost("/import/{id:int}/confirm", async (int id, ISender sender, CancellationToken ct) =>
            {
                try
                {
                    var entityType = (await sender.Send(new GetImportJob(id), ct)).EntityType;
                    while (!(entityType == "Item"
                        ? await sender.Send(new ImportItemBatch(id), ct)
                        : await sender.Send(new ImportPartnerBatch(id), ct)).Done)
                    {
                    }
                }
                catch (ErpException ex) when (ex.Code is not ("CORE_IMPORT_NOT_PENDING" or "CORE_ENTITY_NOT_FOUND" or CoreErrorCodes.Forbidden))
                {
                    return await sender.Send(new FailImportJob(id, ex.Message), CancellationToken.None);
                }

                return await sender.Send(new GetImportJob(id), ct);
            })
            .WithName("ConfirmImport").Produces<ImportJobDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        core.MapPost("/import/{id:int}/cancel", (int id, ISender sender, CancellationToken ct) => sender.Send(new CancelImportJob(id), ct))
            .WithName("CancelImport").Produces<ImportJobDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        core.MapGet("/import/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetImportJob(id), ct))
            .WithName("GetImport").Produces<ImportJobDto>().ProducesProblem(StatusCodes.Status404NotFound);
        core.MapGet("/import", (string? entityType, ISender sender, CancellationToken ct) => sender.Send(new ListImportJobs(entityType), ct))
            .WithName("ListImports").Produces<IReadOnlyList<ImportJobDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        core.MapGet("/import/{id:int}/errors", async (int id, ISender sender, CancellationToken ct) => File(await sender.Send(new DownloadImportErrors(id), ct)))
            .WithName("DownloadImportErrors").Produces<byte[]>(StatusCodes.Status200OK, FileDto.Xlsx).ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static IResult File(FileDto file) => Results.File(file.Content, file.ContentType, file.FileName);

    private static RouteHandlerBuilder SavesUser(this RouteHandlerBuilder builder) => builder
        .Produces<UserSavedDto>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);

    private static RouteHandlerBuilder SecurityAction(this RouteHandlerBuilder builder) => builder
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);

    private static RouteHandlerBuilder Saves(this RouteHandlerBuilder builder) => builder
        .Produces<SavedEntity>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);
}

/// <summary>Fisierul de import: numele si continutul .xlsx in Base64; AnafCheck = completarea datelor dupa CUI de la ANAF.</summary>
public sealed record UploadPartnerImport(string FileName, string FileBase64, bool AnafCheck);

/// <summary>Fisierul de import articole: numele si continutul .xlsx in Base64.</summary>
public sealed record UploadItemImport(string FileName, string FileBase64);

/// <summary>Corpul cererii de inchidere a unei serii: versiunea vazuta de utilizator.</summary>
public sealed record CloseNumberSeriesBody(byte[] RowVersion);

/// <summary>Corpul cererii de inchidere a sesiunilor unui utilizator: o sesiune anume sau toate (null).</summary>
public sealed record RevokeUserSessionsBody(Guid? SessionId);
