using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Constructions;
using Erp.FixedAssets.Application.Counts;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Application.Disposals;
using Erp.FixedAssets.Application.InUse;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Application.Reports;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Erp.FixedAssets.Api;

public static class FixedAssetsApiRegistration
{
    /// <summary>Endpoint-urile Mijloacelor fixe (02.15, 11), subtiri (NET-03): cererea merge direct in MediatR; firma e cea curenta.</summary>
    public static IEndpointRouteBuilder MapFixedAssetsApi(this IEndpointRouteBuilder endpoints)
    {
        var fa = endpoints.MapGroup("/api/fixed-assets").WithTags("FixedAssets");
        MapConfiguration(fa);
        MapIntakes(fa);
        MapCommissionings(fa);
        MapConstructions(fa);
        MapRegister(fa);
        MapReports(fa);
        MapDepreciation(fa);
        MapTransfers(fa);
        return endpoints;
    }

    // Configurarea (M1 3.4–3.11; ecranele m1-02..m1-06).
    private static void MapConfiguration(RouteGroupBuilder fa)
    {
        fa.MapGet("/settings", (ISender sender, CancellationToken ct) => sender.Send(new GetFixedAssetSettings(), ct))
            .WithName("GetFixedAssetSettings").Produces<FixedAssetSettingsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapPut("/settings", (FixedAssetSettingsDto body, ISender sender, CancellationToken ct) => sender.Send(new SaveFixedAssetSettings(body), ct))
            .WithName("SaveFixedAssetSettings").Saves<byte[]>();

        fa.MapGet("/thresholds", (ISender sender, CancellationToken ct) => sender.Send(new GetAssetThresholds(), ct))
            .WithName("GetAssetThresholds").Produces<IReadOnlyList<AssetThresholdDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapPost("/thresholds", (AddAssetThreshold body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("AddAssetThreshold").Saves<int>();

        fa.MapGet("/depreciation-profiles", (ISender sender, CancellationToken ct) => sender.Send(new GetDepreciationProfiles(), ct))
            .WithName("GetDepreciationProfiles").Produces<IReadOnlyList<DepreciationProfileDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapPost("/depreciation-profiles", (DepreciationProfileDto body, ISender sender, CancellationToken ct) =>
            sender.Send(new SaveDepreciationProfile(body with { Id = null, RowVersion = null }), ct)).WithName("CreateDepreciationProfile").Saves<SavedItem>();
        fa.MapPut("/depreciation-profiles/{id:int}", (int id, DepreciationProfileDto body, ISender sender, CancellationToken ct) =>
            sender.Send(new SaveDepreciationProfile(body with { Id = id }), ct)).WithName("UpdateDepreciationProfile").Saves<SavedItem>();
        fa.MapGet("/depreciation-profiles/{id:int}/preview", (int id, decimal value, short lifeMonths, ISender sender, CancellationToken ct) =>
            sender.Send(new PreviewDepreciationPlan(id, value, lifeMonths), ct)).WithName("PreviewDepreciationPlan").Produces<DepreciationPreviewDto>()
            .ProducesValidationProblem().ProducesProblem(StatusCodes.Status404NotFound);

        fa.MapGet("/groups", (ISender sender, CancellationToken ct) => sender.Send(new GetAssetGroups(), ct))
            .WithName("GetAssetGroups").Produces<IReadOnlyList<AssetGroupListItemDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/groups/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetAssetGroup(id), ct))
            .WithName("GetAssetGroup").Produces<AssetGroupEditDto>().ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapPost("/groups", (AssetGroupEditDto body, ISender sender, CancellationToken ct) =>
            sender.Send(new SaveAssetGroup(body with { Id = null, RowVersion = null }), ct)).WithName("CreateAssetGroup").Saves<SavedItem>();
        fa.MapPut("/groups/{id:int}", (int id, AssetGroupEditDto body, ISender sender, CancellationToken ct) =>
            sender.Send(new SaveAssetGroup(body with { Id = id }), ct)).WithName("UpdateAssetGroup").Saves<SavedItem>();

        fa.MapGet("/classifications", (ISender sender, CancellationToken ct) => sender.Send(new GetAssetClassifications(), ct))
            .WithName("GetAssetClassifications").Produces<IReadOnlyList<ClassificationNodeDto>>().ProducesProblem(StatusCodes.Status403Forbidden);

        fa.MapGet("/nomenclatures", (ISender sender, CancellationToken ct) => sender.Send(new GetFixedAssetNomenclatures(), ct))
            .WithName("GetFixedAssetNomenclatures").Produces<FixedAssetNomenclaturesDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapPost("/nomenclatures", (NomenclatureItemDto body, ISender sender, CancellationToken ct) =>
            sender.Send(new SaveFixedAssetNomenclature(body with { Id = null, RowVersion = null }), ct)).WithName("CreateFixedAssetNomenclature")
            .Saves<SavedItem>();
        fa.MapPut("/nomenclatures/{id:int}", (int id, NomenclatureItemDto body, ISender sender, CancellationToken ct) =>
            sender.Send(new SaveFixedAssetNomenclature(body with { Id = id }), ct)).WithName("UpdateFixedAssetNomenclature").Saves<SavedItem>();
        // Formatele de eticheta si seriile numerelor de inventar (M1 3.10; pasul M7.7b).
        fa.MapGet("/label-formats/preview", async (string symbology, decimal widthMm, decimal heightMm, string? fields, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new PreviewLabelFormat(symbology, widthMm, heightMm, fields), ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("PreviewLabelFormat").Produces(StatusCodes.Status200OK).ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapPost("/label-formats", (LabelFormatDto body, ISender sender, CancellationToken ct) =>
            sender.Send(new SaveLabelFormat(body with { Id = 0, RowVersion = null }), ct)).WithName("CreateLabelFormat").Saves<SavedItem>();
        fa.MapPut("/label-formats/{id:int}", (int id, LabelFormatDto body, ISender sender, CancellationToken ct) =>
            sender.Send(new SaveLabelFormat(body with { Id = id }), ct)).WithName("UpdateLabelFormat").Saves<SavedItem>();
        fa.MapPost("/inventory-number-series", (InventoryNumberSeriesDto body, ISender sender, CancellationToken ct) =>
            sender.Send(new SaveInventoryNumberSeries(body with { Id = 0, RowVersion = null }), ct)).WithName("CreateInventoryNumberSeries")
            .Saves<SavedItem>();
        fa.MapPut("/inventory-number-series/{id:int}", (int id, InventoryNumberSeriesDto body, ISender sender, CancellationToken ct) =>
            sender.Send(new SaveInventoryNumberSeries(body with { Id = id }), ct)).WithName("UpdateInventoryNumberSeries").Saves<SavedItem>();
    }

    // Intrarile (M2 3.4; ecranul m2-04).
    private static void MapIntakes(RouteGroupBuilder fa)
    {
        fa.MapGet("/intakes", (byte? status, DateOnly? dateFrom, DateOnly? dateTo, ISender sender, CancellationToken ct) =>
            sender.Send(new GetAssetIntakes(status, dateFrom, dateTo), ct)).WithName("GetAssetIntakes").Produces<IReadOnlyList<AssetIntakeListItemDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/intakes/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetAssetIntake(id), ct))
            .WithName("GetAssetIntake").Produces<AssetIntakeDto>().ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapPost("/intakes", (SaveAssetIntake body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null, RowVersion = null }, ct))
            .WithName("CreateAssetIntake").Saves<SavedIntake>();
        fa.MapPut("/intakes/{id:long}", (long id, SaveAssetIntake body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateAssetIntake").Saves<SavedIntake>();
        fa.MapPut("/intakes/{id:long}/details", (long id, SaveAssetIntakeDetails body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("SaveAssetIntakeDetails").Saves<SavedIntake>();
        fa.MapGet("/intakes/{id:long}/group-transfer-lives", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetGroupTransferLives(id), ct))
            .WithName("GetGroupTransferLives").Produces<IReadOnlyList<GroupTransferLifeDto>>().ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapGet("/intakes/{id:long}/group-transfer-origin", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetGroupTransferOrigin(id), ct))
            .WithName("GetGroupTransferOrigin").Produces<IReadOnlyList<GroupTransferOriginDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/group-invoice-matches", (long? invoiceId, ISender sender, CancellationToken ct) => sender.Send(new GetGroupInvoiceMatches(invoiceId), ct))
            .WithName("GetGroupInvoiceMatches").Produces<IReadOnlyList<GroupInvoiceMatchDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapPost("/intakes/{id:long}/validate", (long id, ValidateAssetIntake body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ValidateAssetIntake").Saves<SavedIntake>();
        fa.MapPost("/intakes/{id:long}/reverse", (long id, ReverseAssetIntake body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ReverseAssetIntake").Saves<SavedIntake>();
        fa.MapPost("/intakes/{id:long}/cancel", (long id, CancelAssetIntake body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("CancelAssetIntake").Saves<SavedIntake>();

        // Coada „Imobilizari de preluat” (M2 3.3, ecranul m2-03): liniile facturilor cu ramas, generarea MFI-FF si „Nu e imobilizare”.
        fa.MapGet("/pending-intakes", (byte? kind, ISender sender, CancellationToken ct) => sender.Send(new GetPendingAssetIntakes(kind), ct))
            .WithName("GetPendingAssetIntakes").Produces<IReadOnlyList<PendingAssetIntakeDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapPost("/pending-intakes/generate", (GenerateAssetIntakesFromInvoices body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("GenerateAssetIntakesFromInvoices").Saves<GeneratedIntakes>();
        fa.MapPost("/pending-intakes/release", (ReleasePendingAssetLine body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ReleasePendingAssetLine").Saves<bool>();

        // Profilul de imobilizare al articolului (M2.4b): grupa si clasa propuse liniilor de achizitie ale articolului (propunerea NonStockAssetKind, generarea automata).
        fa.MapGet("/item-asset-profiles", (int? itemId, ISender sender, CancellationToken ct) => sender.Send(new GetItemAssetProfiles(itemId), ct))
            .WithName("GetItemAssetProfiles").Produces<IReadOnlyList<ItemAssetProfileDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapPut("/item-asset-profiles/{itemId:int}", (int itemId, SaveItemAssetProfile body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { ItemId = itemId }, ct)).WithName("SaveItemAssetProfile").Saves<bool>();

        // Preluarea initiala (M2 3.8, M2.6; ecranul m2-07): sablonul, importul in ciorne MFI-INI (Confirm = false doar verifica) si verificarea OPENING_ASSETS.
        fa.MapGet("/opening-assets/template", (ISender sender, CancellationToken ct) => sender.Send(new GetOpeningAssetTemplate(), ct))
            .WithName("GetOpeningAssetTemplate").Produces<ExportedFile>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapPost("/opening-assets/import", (ImportOpeningAssets body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ImportOpeningAssets").Saves<OpeningAssetImportDto>();
        fa.MapGet("/opening-assets/check", (DateOnly openingDate, ISender sender, CancellationToken ct) => sender.Send(new GetOpeningAssetsCheck(openingDate), ct))
            .WithName("GetOpeningAssetsCheck").Produces<OpeningAssetsCheckDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
    }

    // PIF-urile (M2 3.7; ecranul m2-06). Generarea din intrari trece prin asistentul Nucleului (tranzactia PIF-MFI si liniile alese).
    private static void MapTransfers(RouteGroupBuilder fa)
    {
        // Bonul de miscare (M4 3.1; pasul M4.1).
        fa.MapGet("/transfers", (byte? status, DateOnly? dateFrom, DateOnly? dateTo, bool? unconfirmed, ISender sender, CancellationToken ct) =>
            sender.Send(new GetAssetTransfers(status, dateFrom, dateTo, unconfirmed ?? false), ct)).WithName("GetAssetTransfers")
            .Produces<IReadOnlyList<AssetTransferListItemDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/transfers/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetAssetTransfer(id), ct))
            .WithName("GetAssetTransfer").Produces<AssetTransferDto>().ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapGet("/transfers/candidates", (DateOnly date, int? employeeId, int? locationId, long? assetId, ISender sender, CancellationToken ct) =>
            sender.Send(new GetTransferCandidates(date, employeeId, locationId, assetId), ct)).WithName("GetTransferCandidates")
            .Produces<IReadOnlyList<TransferCandidateDto>>().ProducesProblem(StatusCodes.Status400BadRequest);
        fa.MapPost("/transfers", (CreateAssetTransfer body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CreateAssetTransfer").Saves<SavedAssetTransfer>();
        fa.MapPut("/transfers/{id:long}", (long id, SaveAssetTransfer body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("SaveAssetTransfer").Saves<SavedAssetTransfer>();
        fa.MapPost("/transfers/{id:long}/validate", (long id, ValidateAssetTransfer body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ValidateAssetTransfer").Saves<SavedAssetTransfer>();
        fa.MapPost("/transfers/{id:long}/receipt", (long id, ConfirmAssetTransferReceipt body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ConfirmAssetTransferReceipt").Saves<ReceiptConfirmed>();
        fa.MapPost("/transfers/{id:long}/reverse", (long id, ReverseAssetTransfer body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ReverseAssetTransfer").Saves<SavedAssetTransfer>();
        fa.MapPost("/transfers/{id:long}/cancel", (long id, CancelAssetTransfer body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("CancelAssetTransfer").Saves<SavedAssetTransfer>();

        // Conservarea (M4.7, m4-06).
        fa.MapGet("/conservations", (byte? status, bool? open, ISender sender, CancellationToken ct) =>
            sender.Send(new GetAssetConservations(status, open ?? false), ct)).WithName("GetAssetConservations")
            .Produces<IReadOnlyList<AssetConservationListItemDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/conservations/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetAssetConservation(id), ct))
            .WithName("GetAssetConservation").Produces<AssetConservationDto>().ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapPost("/conservations", (CreateAssetConservation body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CreateAssetConservation").Saves<SavedAssetConservation>();
        fa.MapPost("/conservations/{id:long}/end", (long id, CreateConservationEnd body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { SourceConservationId = id }, ct)).WithName("CreateConservationEnd").Saves<SavedAssetConservation>();
        fa.MapPut("/conservations/{id:long}", (long id, SaveAssetConservation body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("SaveAssetConservation").Saves<SavedAssetConservation>();
        fa.MapPost("/conservations/{id:long}/validate", (long id, ValidateAssetConservation body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ValidateAssetConservation").Saves<SavedAssetConservation>();
        fa.MapPost("/conservations/{id:long}/reverse", (long id, ReverseAssetConservation body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ReverseAssetConservation").Saves<SavedAssetConservation>();
        fa.MapPost("/conservations/{id:long}/cancel", (long id, CancelAssetConservation body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("CancelAssetConservation").Saves<SavedAssetConservation>();
        // Obiectele de inventar in folosinta (M6.1, m6-01 si m6-02): pozitiile la data, darile in folosinta, articolele de tip obiect de inventar.
        fa.MapGet("/in-use/records", (DateOnly? atDate, int? employeeId, int? locationId, int? itemId, string? search, int? skip, int? take, ISender sender,
            CancellationToken ct) => sender.Send(new GetInUseRecords(atDate, employeeId, locationId, itemId, search, skip ?? 0, take ?? 100), ct))
            .WithName("GetInUseRecords").Produces<InUseRecordPage>().ProducesProblem(StatusCodes.Status403Forbidden);
        // Seria pozitiei in folosinta (plan 5.1, E9).
        fa.MapPost("/in-use/records/{id:long}/serial-number", (long id, SetInUseSerialNumber body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("SetInUseSerialNumber").Saves<SavedInUseSerialNumber>();
        fa.MapGet("/in-use/items", (string? search, ISender sender, CancellationToken ct) => sender.Send(new SearchInUseItems(search), ct))
            .WithName("SearchInUseItems").Produces<IReadOnlyList<InUseItemOption>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/in-use/issues", (byte? status, bool? pending, ISender sender, CancellationToken ct) =>
            sender.Send(new GetInUseIssues(status, pending ?? false), ct)).WithName("GetInUseIssues")
            .Produces<IReadOnlyList<InUseIssueListItemDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/in-use/issues/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetInUseIssue(id), ct))
            .WithName("GetInUseIssue").Produces<InUseIssueDto>().ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapPost("/in-use/issues", (CreateInUseIssue body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CreateInUseIssue").Saves<SavedInUseIssue>();
        fa.MapPut("/in-use/issues/{id:long}", (long id, SaveInUseIssue body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("SaveInUseIssue").Saves<SavedInUseIssue>();
        fa.MapPost("/in-use/issues/{id:long}/validate", (long id, ValidateInUseIssue body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ValidateInUseIssue").Saves<SavedInUseIssue>();
        fa.MapPost("/in-use/issues/{id:long}/cancel", (long id, CancelInUseIssue body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("CancelInUseIssue").Saves<SavedInUseIssue>();
        // Preluarea initiala (M6.4): importul CSV in ciorna OBF-INI si comparatia cu soldul 8035 (65790).
        fa.MapPost("/in-use/opening-import", (ImportInUseOpening body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ImportInUseOpening").Saves<InUseOpeningImportDto>();
        // Fisa pe persoana sau locatie la data, tiparita, si „Bunurile mele” cu confirmarea primirii (M6 3.4, pasul M6.5; m6-03).
        fa.MapGet("/in-use/sheet", (int? employeeId, int? locationId, DateOnly? date, DateOnly? from, bool? includeAssets, bool? showValues,
            bool? includeThirdParty, ISender sender, CancellationToken ct) =>
                sender.Send(new GetInUseSheet(employeeId, locationId, date, from, includeAssets ?? false, showValues ?? true, includeThirdParty ?? false), ct))
            .WithName("GetInUseSheet").Produces<InUseSheetDto>().ProducesValidationProblem();
        fa.MapGet("/in-use/sheet/print", async (int? employeeId, int? locationId, DateOnly? date, DateOnly? from, bool? includeAssets, bool? showValues,
            bool? includeThirdParty, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new PrintInUseSheet(employeeId, locationId, date, from, includeAssets ?? false, showValues ?? true,
                    includeThirdParty ?? false), ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            }).WithName("PrintInUseSheet").Produces(StatusCodes.Status200OK, contentType: "application/pdf").ProducesValidationProblem();
        fa.MapGet("/in-use/unconfirmed", (DateOnly? date, ISender sender, CancellationToken ct) => sender.Send(new GetUnconfirmedReceipts(date), ct))
            .WithName("GetUnconfirmedReceipts").Produces<IReadOnlyList<UnconfirmedReceiptDto>>();
        fa.MapGet("/in-use/mine", (ISender sender, CancellationToken ct) => sender.Send(new GetMyInUseItems(), ct))
            .WithName("GetMyInUseItems").Produces<InUseSheetDto>().ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapPost("/in-use/mine/confirm", (ConfirmInUseReceipt body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("ConfirmInUseReceipt").Saves<InUseReceiptConfirmed>();
        // Predarea la plecare (M6 3.5, pasul M6.6; m6-04): lista, fisa, deschiderea, rezolvarea pozitiei, inchiderea, anularea, tiparirea.
        fa.MapGet("/handovers", (byte? status, ISender sender, CancellationToken ct) => sender.Send(new GetEmployeeHandovers(status), ct))
            .WithName("GetEmployeeHandovers").Produces<IReadOnlyList<EmployeeHandoverListItemDto>>();
        fa.MapGet("/handovers/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetEmployeeHandover(id), ct))
            .WithName("GetEmployeeHandover").Produces<EmployeeHandoverDto>().ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapPost("/handovers", (OpenEmployeeHandover body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("OpenEmployeeHandover").Saves<SavedEmployeeHandover>();
        fa.MapPost("/handovers/{id:long}/resolve", (long id, ResolveEmployeeHandoverItem body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ResolveEmployeeHandoverItem").Saves<SavedEmployeeHandover>();
        fa.MapPost("/handovers/{id:long}/close", (long id, CloseEmployeeHandover body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("CloseEmployeeHandover").Saves<ClosedEmployeeHandover>();
        // Acordul scris sau titlul executoriu al retinerii (plan 5.3, punctul 1, D1).
        fa.MapGet("/handovers/{id:long}/attachments", (long id, ISender sender, CancellationToken ct) =>
            sender.Send(new GetHandoverAttachments(id), ct)).WithName("GetHandoverAttachments")
            .Produces<IReadOnlyList<HandoverAttachmentDto>>().ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapPost("/handovers/{id:long}/attachments", (long id, AttachHandoverDocument body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("AttachHandoverDocument").Saves<int>();
        fa.MapGet("/handovers/{id:long}/attachments/{attachmentId:int}", async (long id, int attachmentId, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new DownloadHandoverAttachment(id, attachmentId), ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("DownloadHandoverAttachment").Produces(StatusCodes.Status200OK).ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapGet("/minimum-wages", (ISender sender, CancellationToken ct) => sender.Send(new GetMinimumGrossWages(), ct))
            .WithName("GetMinimumGrossWages").Produces<IReadOnlyList<MinimumGrossWageDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapPost("/minimum-wages", (AddMinimumGrossWage body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("AddMinimumGrossWage").Saves<int>();
        fa.MapPost("/handovers/{id:long}/refresh", (long id, RefreshEmployeeHandover body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("RefreshEmployeeHandover").Saves<RefreshedEmployeeHandover>();
        fa.MapPost("/handovers/{id:long}/cancel", (long id, CancelEmployeeHandover body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("CancelEmployeeHandover").Saves<SavedEmployeeHandover>();
        fa.MapGet("/handovers/{id:long}/print", async (long id, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new PrintEmployeeHandover(id), ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            }).WithName("PrintEmployeeHandover").Produces(StatusCodes.Status200OK, contentType: "application/pdf")
            .ProducesProblem(StatusCodes.Status404NotFound);
        // Inventarierea (M7 3.1, 3.4; pasul M7.1; m7-01): lista, documentul, liniile, ciorna, pornirea cu instantaneul, reimprospatarea, anularea,
        // listele tiparite si inventarele in desfasurare pe locatii (avertismentul miscarilor).
        fa.MapGet("/asset-counts", (byte? status, ISender sender, CancellationToken ct) => sender.Send(new GetAssetCounts(status), ct))
            .WithName("GetAssetCounts").Produces<IReadOnlyList<AssetCountListItemDto>>();
        fa.MapGet("/asset-counts/running", (int[]? locationIds, ISender sender, CancellationToken ct) =>
            sender.Send(new GetRunningAssetCounts(locationIds ?? []), ct)).WithName("GetRunningAssetCounts").Produces<IReadOnlyList<RunningAssetCountDto>>();
        fa.MapGet("/asset-counts/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetAssetCount(id), ct))
            .WithName("GetAssetCount").Produces<AssetCountDto>().ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapGet("/asset-counts/{id:long}/lines", (long id, int? locationId, byte? lineKind, ISender sender, CancellationToken ct) =>
            sender.Send(new GetAssetCountLines(id, locationId, lineKind), ct)).WithName("GetAssetCountLines").Produces<IReadOnlyList<AssetCountLineDto>>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapPost("/asset-counts", (SaveAssetCount body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveAssetCount").Saves<SavedAssetCount>();
        fa.MapPost("/asset-counts/{id:long}/start", (long id, StartAssetCount body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("StartAssetCount").Saves<StartedAssetCount>();
        fa.MapPost("/asset-counts/{id:long}/refresh", (long id, RefreshAssetCount body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("RefreshAssetCount").Saves<RefreshedAssetCount>();
        fa.MapPost("/asset-counts/{id:long}/cancel", (long id, CancelAssetCount body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("CancelAssetCount").Saves<SavedAssetCount>();
        fa.MapPost("/asset-counts/{id:long}/decision", (long id, AttachAssetCountDecision body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("AttachAssetCountDecision").Saves<SavedAssetCount>();
        fa.MapGet("/asset-counts/{id:long}/decision", async (long id, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new DownloadAssetCountDecision(id), ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("DownloadAssetCountDecision").Produces(StatusCodes.Status200OK).ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapGet("/asset-counts/{id:long}/lists", async (long id, int? locationId, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new PrintAssetCountLists(id, locationId), ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            }).WithName("PrintAssetCountLists").Produces(StatusCodes.Status200OK, contentType: "application/pdf")
            .ProducesProblem(StatusCodes.Status404NotFound);
        // Etichetele locatiilor inventarului (M7.2; plan 5.1, E20): codul locatiei scanat de pagina de scanare.
        fa.MapGet("/asset-counts/{id:long}/location-labels", async (long id, int? labelFormatId, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new PrintAssetCountLocationLabels(id, labelFormatId), ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            }).WithName("PrintAssetCountLocationLabels").Produces(StatusCodes.Status200OK, contentType: "application/pdf")
            .ProducesProblem(StatusCodes.Status404NotFound);
        // Diferentele, validarea si inchiderea inventarului (M7 3.3, 3.4, pasul M7.3; m7-03): rezolvarile, ciornele generate, procesul-verbal, rezultatul.
        fa.MapGet("/asset-counts/{id:long}/differences", (long id, ISender sender, CancellationToken ct) =>
            sender.Send(new GetAssetCountDifferences(id), ct)).WithName("GetAssetCountDifferences").Produces<IReadOnlyList<AssetCountDifferenceDto>>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapPost("/asset-counts/{id:long}/resolutions", (long id, SaveAssetCountResolutions body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("SaveAssetCountResolutions").Saves<ResolvedAssetCount>();
        fa.MapPost("/asset-counts/{id:long}/validate", (long id, ValidateAssetCount body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ValidateAssetCount").Saves<ValidatedAssetCount>();
        fa.MapPost("/asset-counts/{id:long}/close", (long id, CloseAssetCount body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("CloseAssetCount").Saves<ResolvedAssetCount>();
        fa.MapGet("/asset-counts/{id:long}/result", (long id, ISender sender, CancellationToken ct) =>
            sender.Send(new GetAssetCountResult(id), ct)).WithName("GetAssetCountResult").Produces<IReadOnlyList<AssetCountResultRowDto>>()
            .ProducesProblem(StatusCodes.Status409Conflict);
        fa.MapGet("/asset-counts/{id:long}/report", async (long id, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new PrintAssetCountReport(id), ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            }).WithName("PrintAssetCountReport").Produces(StatusCodes.Status200OK, contentType: "application/pdf")
            .ProducesProblem(StatusCodes.Status404NotFound);
        // Scanarea inventarului (M7 3.2, pasul M7.2; m7-02): locatiile comisiei, lista locatiei, loturile de scanari (deduplicate pe ScanId) si poza.
        fa.MapGet("/asset-counts/scan-scope", (ISender sender, CancellationToken ct) => sender.Send(new GetAssetCountScanScope(), ct))
            .WithName("GetAssetCountScanScope").Produces<IReadOnlyList<AssetCountScopeDto>>();
        fa.MapGet("/asset-counts/{id:long}/scan-list", (long id, int locationId, ISender sender, CancellationToken ct) =>
            sender.Send(new GetAssetCountScanList(id, locationId), ct)).WithName("GetAssetCountScanList").Produces<AssetCountScanListDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        fa.MapGet("/asset-counts/{id:long}/scan-search", (long id, string text, ISender sender, CancellationToken ct) =>
            sender.Send(new SearchAssetCountLines(id, text), ct)).WithName("SearchAssetCountLines").Produces<IReadOnlyList<AssetCountScanSearchDto>>()
            .ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        fa.MapPost("/asset-counts/{id:long}/scans", (long id, RecordAssetCountScans body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("RecordAssetCountScans").Saves<IReadOnlyList<AssetCountScanResultDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapPost("/asset-counts/{id:long}/scans/{scanId:guid}/photo", (long id, Guid scanId, AttachAssetCountScanPhoto body, ISender sender,
            CancellationToken ct) => sender.Send(body with { Id = id, ScanId = scanId }, ct)).WithName("AttachAssetCountScanPhoto").Saves<int>();
        // Pasul M7.7a: „Incheie locatia” (m7-02) si coada etichetelor de reinnoit (eticheta deteriorata, M7 4.3).
        fa.MapPost("/asset-counts/{id:long}/locations/{locationId:int}/finish", (long id, int locationId, ISender sender, CancellationToken ct) =>
            sender.Send(new FinishAssetCountLocation(id, locationId), ct)).WithName("FinishAssetCountLocation").Saves<AssetCountLocationFinishDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/asset-counts/label-renewals", (long? assetCountId, ISender sender, CancellationToken ct) =>
            sender.Send(new GetAssetLabelRenewals(assetCountId), ct)).WithName("GetAssetLabelRenewals").Produces<IReadOnlyList<AssetLabelRenewalDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden);
        // Bunurile tertilor (M6 3.6, pasul M6.7; m6-05): lista si raportul expirarilor, inregistrarea, restituirea sau anularea.
        fa.MapGet("/third-party-assets", (byte? status, int? ownerPartnerId, int? employeeId, int? expiringDays, ISender sender, CancellationToken ct) =>
            sender.Send(new GetThirdPartyAssets(status, ownerPartnerId, employeeId, expiringDays), ct))
            .WithName("GetThirdPartyAssets").Produces<IReadOnlyList<ThirdPartyAssetDto>>();
        fa.MapPost("/third-party-assets", (SaveThirdPartyAsset body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveThirdPartyAsset").Saves<SavedThirdPartyAsset>();
        fa.MapPost("/third-party-assets/{id:long}/close", (long id, CloseThirdPartyAsset body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("CloseThirdPartyAsset").Saves<SavedThirdPartyAsset>();
        fa.MapGet("/in-use/opening-check", (DateOnly date, long? issueId, ISender sender, CancellationToken ct) =>
            sender.Send(new GetInUseOpeningCheck(date, issueId), ct)).WithName("GetInUseOpeningCheck").Produces<InUseOpeningCheckDto>();
        // Miscarile si iesirile din folosinta (M6.3): transferul, restituirea, casarea si lipsa, cu procesul-verbal de scoatere din folosinta.
        fa.MapGet("/in-use/operations", (byte? kind, byte? status, ISender sender, CancellationToken ct) =>
            sender.Send(new GetInUseOperations(kind, status), ct)).WithName("GetInUseOperations")
            .Produces<IReadOnlyList<InUseOperationListItemDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/in-use/operations/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetInUseOperation(id), ct))
            .WithName("GetInUseOperation").Produces<InUseOperationDto>().ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapPost("/in-use/operations", (CreateInUseOperation body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CreateInUseOperation").Saves<SavedInUseOperation>();
        fa.MapPut("/in-use/operations/{id:long}", (long id, SaveInUseOperation body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("SaveInUseOperation").Saves<SavedInUseOperation>();
        fa.MapPost("/in-use/operations/{id:long}/validate", (long id, ValidateInUseOperation body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ValidateInUseOperation").Saves<SavedInUseOperation>();
        fa.MapPost("/in-use/operations/{id:long}/cancel", (long id, CancelInUseOperation body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("CancelInUseOperation").Saves<SavedInUseOperation>();
        fa.MapPost("/in-use/operations/{id:long}/reverse", (long id, ReverseInUseOperation body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ReverseInUseOperation").Saves<SavedInUseOperation>();
        fa.MapGet("/in-use/operations/{id:long}/print", async (long id, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new PrintInUseOperation(id), ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            }).WithName("PrintInUseOperation").Produces(StatusCodes.Status200OK, contentType: "application/pdf")
            .ProducesProblem(StatusCodes.Status404NotFound);
        // Iesirile (M5.1): lista, fisa, ciorna, aprobarea, validarea, stornarea, anularea.
        fa.MapGet("/disposals", (byte? status, string? kind, ISender sender, CancellationToken ct) =>
            sender.Send(new GetAssetDisposals(status, kind), ct)).WithName("GetAssetDisposals")
            .Produces<IReadOnlyList<AssetDisposalListItemDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/disposals/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetAssetDisposal(id), ct))
            .WithName("GetAssetDisposal").Produces<AssetDisposalDto>().ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapPost("/disposals", (CreateAssetDisposal body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CreateAssetDisposal").Saves<SavedAssetDisposal>();
        fa.MapPut("/disposals/{id:long}", (long id, SaveAssetDisposal body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("SaveAssetDisposal").Saves<SavedAssetDisposal>();
        fa.MapPost("/disposals/{id:long}/approve", (long id, ApproveAssetDisposal body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ApproveAssetDisposal").Saves<SavedAssetDisposal>();
        fa.MapPost("/disposals/{id:long}/validate", (long id, ValidateAssetDisposal body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ValidateAssetDisposal").Saves<SavedAssetDisposal>();
        fa.MapPost("/disposals/{id:long}/reverse", (long id, ReverseAssetDisposal body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ReverseAssetDisposal").Saves<SavedAssetDisposal>();
        fa.MapPost("/disposals/{id:long}/cancel", (long id, CancelAssetDisposal body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("CancelAssetDisposal").Saves<SavedAssetDisposal>();
        fa.MapGet("/disposals/recovery-variants", (string? search, ISender sender, CancellationToken ct) => sender.Send(new GetRecoveryVariants(search), ct))
            .WithName("GetRecoveryVariants").Produces<IReadOnlyList<RecoveryVariantDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/disposals/recovery-warehouses", (ISender sender, CancellationToken ct) => sender.Send(new GetRecoveryWarehouses(), ct))
            .WithName("GetRecoveryWarehouses").Produces<IReadOnlyList<RecoveryWarehouseDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/disposals/{id:long}/pdf", async (long id, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new PrintAssetDisposal(id), ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("PrintAssetDisposal").Produces(StatusCodes.Status200OK).ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapGet("/disposals/{id:long}/charge-decision", async (long id, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new PrintChargeDecision(id), ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("PrintChargeDecision").Produces(StatusCodes.Status200OK).ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapGet("/transfers/{id:long}/pdf", async (long id, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new PrintAssetTransfer(id), ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("PrintAssetTransfer").Produces(StatusCodes.Status200OK).ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapGet("/conservations/{id:long}/pdf", async (long id, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new PrintAssetConservation(id), ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("PrintAssetConservation").Produces(StatusCodes.Status200OK).ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapGet("/restructures/{id:long}/pdf", async (long id, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new PrintAssetRestructure(id), ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("PrintAssetRestructure").Produces(StatusCodes.Status200OK).ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapGet("/restructures", (byte? status, ISender sender, CancellationToken ct) => sender.Send(new GetAssetRestructures(status), ct))
            .WithName("GetAssetRestructures").Produces<IReadOnlyList<AssetRestructureListItemDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/restructures/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetAssetRestructure(id), ct))
            .WithName("GetAssetRestructure").Produces<AssetRestructureDto>().ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapPost("/restructures", (CreateAssetRestructure body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CreateAssetRestructure").Saves<SavedAssetRestructure>();
        fa.MapPut("/restructures/{id:long}", (long id, SaveAssetRestructure body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("SaveAssetRestructure").Saves<SavedAssetRestructure>();
        fa.MapPost("/restructures/{id:long}/validate", (long id, ValidateAssetRestructure body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ValidateAssetRestructure").Saves<SavedAssetRestructure>();
        fa.MapPost("/restructures/{id:long}/reverse", (long id, ReverseAssetRestructure body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ReverseAssetRestructure").Saves<SavedAssetRestructure>();
        fa.MapPost("/restructures/{id:long}/cancel", (long id, CancelAssetRestructure body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("CancelAssetRestructure").Saves<SavedAssetRestructure>();

        // Repartizarea soldurilor pe analitice (M4.1c).
        fa.MapGet("/analytic-allocations/preview", (DateOnly date, ISender sender, CancellationToken ct) =>
            sender.Send(new GetAnalyticAllocationPreview(date), ct)).WithName("GetAnalyticAllocationPreview")
            .Produces<IReadOnlyList<AnalyticAllocationPreviewLineDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/analytic-allocations", (ISender sender, CancellationToken ct) => sender.Send(new GetAnalyticAllocations(), ct))
            .WithName("GetAnalyticAllocations").Produces<IReadOnlyList<AnalyticAllocationDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapPost("/analytic-allocations", (CreateAnalyticAllocation body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CreateAnalyticAllocation").Saves<SavedAnalyticAllocation>();
        fa.MapPost("/analytic-allocations/{id:long}/reverse", (long id, ReverseAnalyticAllocation body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ReverseAnalyticAllocation").Saves<SavedAnalyticAllocation>();

        // Documentul de modificare a valorii (M4 3.2; pasul M4.2, modernizarea).
        fa.MapGet("/value-changes", (string? changeKind, byte? status, DateOnly? dateFrom, DateOnly? dateTo, ISender sender, CancellationToken ct) =>
            sender.Send(new GetAssetValueChanges(changeKind, status, dateFrom, dateTo), ct)).WithName("GetAssetValueChanges")
            .Produces<IReadOnlyList<AssetValueChangeListItemDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/value-changes/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetAssetValueChange(id), ct))
            .WithName("GetAssetValueChange").Produces<AssetValueChangeDto>().ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapPost("/value-changes", (CreateAssetValueChange body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CreateAssetValueChange").Saves<SavedAssetValueChange>();
        fa.MapPut("/value-changes/{id:long}", (long id, SaveAssetValueChange body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("SaveAssetValueChange").Saves<SavedAssetValueChange>();
        fa.MapPost("/value-changes/{id:long}/validate", (long id, ValidateAssetValueChange body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ValidateAssetValueChange").Saves<SavedAssetValueChange>();
        fa.MapPost("/value-changes/{id:long}/reverse", (long id, ReverseAssetValueChange body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ReverseAssetValueChange").Saves<SavedAssetValueChange>();
        fa.MapPost("/value-changes/{id:long}/cancel", (long id, CancelAssetValueChange body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("CancelAssetValueChange").Saves<SavedAssetValueChange>();
        // Documentele justificative (M4 2 regula 6, pasul M4.3).
        fa.MapGet("/value-changes/{id:long}/attachments", (long id, ISender sender, CancellationToken ct) =>
            sender.Send(new GetValueChangeAttachments(id), ct)).WithName("GetValueChangeAttachments")
            .Produces<IReadOnlyList<ValueChangeAttachmentDto>>().ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapPost("/value-changes/{id:long}/attachments", (long id, AttachValueChangeDocument body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("AttachValueChangeDocument").Saves<int>();
        fa.MapGet("/value-changes/{id:long}/attachments/{attachmentId:int}", async (long id, int attachmentId, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new DownloadValueChangeAttachment(id, attachmentId), ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("DownloadValueChangeAttachment").Produces(StatusCodes.Status200OK).ProducesProblem(StatusCodes.Status404NotFound);
        // Reevaluarea in masa (M4.5): ciorna din filtru, importul raportului si previzualizarea.
        fa.MapPost("/value-changes/mass-revaluation", (CreateMassRevaluation body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("CreateMassRevaluation").Saves<SavedAssetValueChange>();
        fa.MapPost("/value-changes/{id:long}/revaluation-import", (long id, ImportRevaluationReport body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ImportRevaluationReport").Saves<RevaluationImportResultDto>();
        fa.MapGet("/value-changes/{id:long}/revaluation-preview", (long id, ISender sender, CancellationToken ct) =>
            sender.Send(new GetRevaluationPreview(id), ct)).WithName("GetRevaluationPreview").Produces<RevaluationPreviewDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapGet("/value-changes/{id:long}/revaluation-report", async (long id, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new PrintRevaluationReport(id), ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("PrintRevaluationReport").Produces(StatusCodes.Status200OK).ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static void MapCommissionings(RouteGroupBuilder fa)
    {
        fa.MapGet("/commissionings", (byte? status, DateOnly? dateFrom, DateOnly? dateTo, ISender sender, CancellationToken ct) =>
            sender.Send(new GetAssetCommissionings(status, dateFrom, dateTo), ct)).WithName("GetAssetCommissionings")
            .Produces<IReadOnlyList<AssetCommissioningListItemDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/commissionings/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetAssetCommissioning(id), ct))
            .WithName("GetAssetCommissioning").Produces<AssetCommissioningDto>().ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapPost("/commissionings", (GenerateAssetCommissioning body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("GenerateAssetCommissioning").Saves<SavedCommissioning>();
        fa.MapPut("/commissionings/{id:long}", (long id, SaveAssetCommissioning body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("SaveAssetCommissioning").Saves<SavedCommissioning>();
        fa.MapPost("/commissionings/{id:long}/validate", (long id, ValidateAssetCommissioning body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ValidateAssetCommissioning").Saves<SavedCommissioning>();
        fa.MapPost("/commissionings/{id:long}/reverse", (long id, ReverseAssetCommissioning body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("ReverseAssetCommissioning").Saves<SavedCommissioning>();
        fa.MapPost("/commissionings/{id:long}/cancel", (long id, CancelAssetCommissioning body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("CancelAssetCommissioning").Saves<SavedCommissioning>();
    }

    // Investitiile in curs (M2 3.5; ecranul m2-05): fisa, costurile (factura din coada, manopera proprie), stornarea costului si decontarea MFI-INC.
    private static void MapConstructions(RouteGroupBuilder fa)
    {
        fa.MapGet("/constructions", (byte? status, ISender sender, CancellationToken ct) => sender.Send(new GetConstructions(status), ct))
            .WithName("GetConstructions").Produces<IReadOnlyList<ConstructionListItemDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/constructions/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetConstruction(id), ct))
            .WithName("GetConstruction").Produces<ConstructionDto>().ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapPost("/constructions", (SaveConstruction body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = null, RowVersion = null }, ct))
            .WithName("CreateConstruction").Saves<SavedConstruction>();
        fa.MapPut("/constructions/{id:long}", (long id, SaveConstruction body, ISender sender, CancellationToken ct) => sender.Send(body with { Id = id }, ct))
            .WithName("UpdateConstruction").Saves<SavedConstruction>();
        fa.MapPost("/constructions/{id:long}/cancel", (long id, CancelConstruction body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("CancelConstruction").Saves<SavedConstruction>();
        fa.MapPost("/constructions/{id:long}/labor", (long id, AddConstructionLabor body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { ConstructionId = id }, ct)).WithName("AddConstructionLabor").Saves<ConstructionCostsAdded>();
        fa.MapPost("/constructions/{id:long}/interest", (long id, AddConstructionInterest body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { ConstructionId = id }, ct)).WithName("AddConstructionInterest").Saves<ConstructionCostsAdded>();
        fa.MapPost("/constructions/{id:long}/invoices", (long id, AddInvoicesToConstruction body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { ConstructionId = id }, ct)).WithName("AddInvoicesToConstruction").Saves<ConstructionCostsAdded>();
        fa.MapGet("/constructions/{id:long}/stock-issues", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetConstructionStockIssues(id), ct))
            .WithName("GetConstructionStockIssues").Produces<IReadOnlyList<ConstructionStockIssueDto>>().ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapPost("/constructions/{id:long}/stock-issues", (long id, AddStockIssuesToConstruction body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { ConstructionId = id }, ct)).WithName("AddStockIssuesToConstruction").Saves<ConstructionCostsAdded>();
        fa.MapPost("/construction-costs/{costId:long}/reverse", (long costId, ReverseConstructionCost body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { CostId = costId }, ct)).WithName("ReverseConstructionCost").Saves<SavedConstruction>();
        fa.MapPost("/constructions/{id:long}/settle", (long id, SettleConstruction body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { ConstructionId = id }, ct)).WithName("SettleConstruction").Saves<SavedIntake>();
    }

    // Registrul (M2 3.1, 11; ecranele m2-01 si m2-02, M2.7a): lista paginata pe server, fisa cu tab-urile si campurile descriptive.
    private static void MapRegister(RouteGroupBuilder fa)
    {
        fa.MapGet("/assets", ([AsParameters] GetAssets query, ISender sender, CancellationToken ct) => sender.Send(query, ct))
            .WithName("GetAssets").Produces<AssetPageDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/assets/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetAsset(id), ct))
            .WithName("GetAsset").Produces<AssetDetailDto>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapGet("/assets/{id:long}/subsidies", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetAssetSubsidies(id), ct))
            .WithName("GetAssetSubsidies").Produces<AssetSubsidiesDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapPost("/assets/{id:long}/subsidies", (long id, AddAssetSubsidy body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { AssetId = id }, ct)).WithName("AddAssetSubsidy").Saves<long>();
        fa.MapDelete("/asset-subsidies/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new DeleteAssetSubsidy(id), ct))
            .WithName("DeleteAssetSubsidy").Saves<long>();
        fa.MapGet("/document-lookups", (ISender sender, CancellationToken ct) => sender.Send(new GetFixedAssetDocumentLookups(), ct))
            .WithName("GetFixedAssetDocumentLookups").Produces<FixedAssetDocumentLookupsDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapPut("/assets/{id:long}/descriptive", (long id, SaveAssetDescriptive body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("SaveAssetDescriptive").Saves<byte[]>();
        // Clasificarea imobilului pentru regimul TVA la vanzare (M5.3, raspunsul 13).
        fa.MapPut("/assets/{id:long}/property-vat", (long id, SaveAssetPropertyVat body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("SaveAssetPropertyVat").Saves<byte[]>();
        // Datele tehnice ale fisei (M2.7e): proprietatile Nucleului cu EntityType = Asset, inlocuite toate, cu versiunea fisei.
        // Etichetele (M2 3.10, M2.7g): PDF sau ZPL in formatul grupei, cu jurnalul tiparirii pe fisa.
        fa.MapPost("/assets/labels", async (PrintAssetLabels body, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(body, ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("PrintAssetLabels").Produces(StatusCodes.Status200OK).ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        // Etichetele obiectelor de inventar in folosinta, acelasi format (plan 5.1, E9b).
        fa.MapPost("/in-use/labels", async (PrintInUseLabels body, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(body, ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("PrintInUseLabels").Produces(StatusCodes.Status200OK).ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        fa.MapGet("/assets/{id:long}/labels", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetAssetLabelHistory(id), ct))
            .WithName("GetAssetLabelHistory").Produces<IReadOnlyList<AssetLabelPrintDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapPut("/assets/{id:long}/technical-data", (long id, SaveAssetTechnicalData body, ISender sender, CancellationToken ct) =>
            sender.Send(body with { Id = id }, ct)).WithName("SaveAssetTechnicalData").Saves<byte[]>();
    }

    // Rapoartele partii M2 (M2 10, M2.7f): fisele fara PIF, garantiile care expira, intrarile in perioada si exportul lor prin motorul comun.
    private static void MapReports(RouteGroupBuilder fa)
    {
        fa.MapGet("/reports/without-commissioning", (int? minAgeDays, ISender sender, CancellationToken ct) =>
            sender.Send(new GetAssetsWithoutCommissioning(minAgeDays ?? 0), ct)).WithName("GetAssetsWithoutCommissioning")
            .Produces<IReadOnlyList<AssetWithoutCommissioningDto>>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/reports/warranty-expiring", (int? days, ISender sender, CancellationToken ct) => sender.Send(new GetExpiringWarranties(days ?? 60), ct))
            .WithName("GetExpiringWarranties").Produces<IReadOnlyList<ExpiringWarrantyDto>>().ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/reports/intakes", (DateOnly? from, DateOnly? to, ISender sender, CancellationToken ct) => sender.Send(new GetAssetIntakeSummary(from, to), ct))
            .WithName("GetAssetIntakeSummary").Produces<AssetIntakeSummaryDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/reports/depreciation-month", (DateOnly periodMonth, string? bookCode, ISender sender, CancellationToken ct) =>
                sender.Send(new GetDepreciationMonthReport(periodMonth, bookCode ?? "BOOK"), ct))
            .WithName("GetDepreciationMonthReport").Produces<DepreciationMonthReportDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/reports/fully-depreciated", (string? bookCode, ISender sender, CancellationToken ct) =>
                sender.Send(new GetFullyDepreciatedAssets(bookCode ?? "BOOK"), ct))
            .WithName("GetFullyDepreciatedAssets").Produces<IReadOnlyList<FullyDepreciatedAssetDto>>().ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/reports/by-responsible", (int employeeId, DateOnly? atDate, ISender sender, CancellationToken ct) =>
                sender.Send(new GetAssetsByResponsible(employeeId, atDate), ct))
            .WithName("GetAssetsByResponsible").Produces<IReadOnlyList<AssetByResponsibleDto>>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/reports/movements", (DateOnly? from, DateOnly? to, ISender sender, CancellationToken ct) => sender.Send(new GetAssetMovements(from, to), ct))
            .WithName("GetAssetMovements").Produces<IReadOnlyList<AssetMovementDto>>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/reports/value-changes", (int? year, int? assetGroupId, ISender sender, CancellationToken ct) =>
                sender.Send(new GetValueChangeReport(year, assetGroupId), ct))
            .WithName("GetValueChangeReport").Produces<IReadOnlyList<AssetValueChangeReportDto>>().ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/reports/impairments", (ISender sender, CancellationToken ct) => sender.Send(new GetActiveImpairments(), ct))
            .WithName("GetActiveImpairments").Produces<IReadOnlyList<ActiveImpairmentDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/reports/conservations", (ISender sender, CancellationToken ct) => sender.Send(new GetConservedAssets(), ct))
            .WithName("GetConservedAssets").Produces<IReadOnlyList<ConservedAssetReportDto>>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/reports/disposals", (DateOnly? from, DateOnly? to, int? transactionTypeId, int? assetGroupId, ISender sender, CancellationToken ct) =>
                sender.Send(new GetDisposalRegister(from, to, transactionTypeId, assetGroupId), ct))
            .WithName("GetDisposalRegister").Produces<DisposalRegisterDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/reports/disposal-results", (int? year, ISender sender, CancellationToken ct) => sender.Send(new GetDisposalResults(year), ct))
            .WithName("GetDisposalResults").Produces<DisposalResultDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/reports/charges", (DateOnly? from, DateOnly? to, int? employeeId, ISender sender, CancellationToken ct) =>
                sender.Send(new GetDisposalCharges(from, to, employeeId), ct))
            .WithName("GetDisposalCharges").Produces<IReadOnlyList<DisposalChargeReportDto>>().ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/reports/recovered-materials", (DateOnly? from, DateOnly? to, ISender sender, CancellationToken ct) =>
                sender.Send(new GetRecoveredMaterials(from, to), ct))
            .WithName("GetRecoveredMaterials").Produces<IReadOnlyList<RecoveredMaterialReportDto>>().ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/reports/dashboard", (DateOnly? asOf, ISender sender, CancellationToken ct) => sender.Send(new GetFixedAssetDashboard(asOf), ct))
            .WithName("GetFixedAssetDashboard").Produces<FixedAssetDashboardDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/reports/group-balance", (DateOnly? fromMonth, DateOnly? toMonth, string? bookCode, bool? estimateFromPlan, ISender sender,
                CancellationToken ct) => sender.Send(new GetAssetGroupBalance(fromMonth, toMonth, bookCode ?? "BOOK", estimateFromPlan ?? false), ct))
            .WithName("GetAssetGroupBalance").Produces<AssetGroupBalanceDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/reports/depreciation-statement", (DateOnly periodMonth, string? bookCode, int? assetGroupId, ISender sender, CancellationToken ct) =>
                sender.Send(new GetDepreciationStatement(periodMonth, bookCode ?? "BOOK", assetGroupId), ct))
            .WithName("GetDepreciationStatement").Produces<DepreciationStatementDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/reports/number-register", (string? search, bool? includeDisposed, bool? includeCancelled, bool? includeComponents, int? offset, int? take,
                ISender sender, CancellationToken ct) => sender.Send(new GetInventoryNumberRegister(search, includeDisposed ?? true, includeCancelled ?? true,
                    includeComponents ?? true, offset ?? 0, take ?? 100), ct))
            .WithName("GetInventoryNumberRegister").Produces<NumberRegisterDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/reports/number-register/print", async (string? search, bool? includeDisposed, bool? includeCancelled, bool? includeComponents,
                ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new PrintInventoryNumberRegister(search, includeDisposed ?? true, includeCancelled ?? true,
                    includeComponents ?? true), ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("PrintInventoryNumberRegister").Produces(StatusCodes.Status200OK).ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/reports/in-use-grouped", (DateOnly? asOf, byte? groupBy, ISender sender, CancellationToken ct) =>
                sender.Send(new GetInUseGroupedReport(asOf, groupBy ?? InUseGroupings.ItemGroup), ct))
            .WithName("GetInUseGroupedReport").Produces<InUseGroupedDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/assets/{id:long}/sheet", async (long id, string? bookCode, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new PrintAssetSheet(id, bookCode ?? "BOOK"), ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("PrintAssetSheet").Produces(StatusCodes.Status200OK).ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapGet("/reports/{code}/export", async (string code, int? minAgeDays, int? days, DateOnly? from, DateOnly? to, ReportFormat? format, DateOnly? periodMonth,
            long? assetId, string? bookCode, int? year, int? employeeId, int? assetGroupId, int? transactionTypeId, byte? status, int? partnerId, ISender sender,
            CancellationToken ct) =>
            {
                var file = await sender.Send(new ExportFixedAssetReport(code, minAgeDays, days, from, to, format ?? ReportFormat.Excel, periodMonth, assetId, bookCode, year,
                    employeeId, assetGroupId, transactionTypeId, status, partnerId), ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("ExportFixedAssetReport").Produces(StatusCodes.Status200OK).ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
    }

    // Amortizarea (M3; ecranele m3-01..m3-05).
    private static void MapDepreciation(RouteGroupBuilder fa)
    {
        fa.MapGet("/assets/{id:long}/depreciation-plan", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetAssetDepreciationPlan(id), ct))
            .WithName("GetAssetDepreciationPlan").Produces<AssetDepreciationPlanDto>().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapPost("/depreciation/complete-plans", (ISender sender, CancellationToken ct) => sender.Send(new CompleteDepreciationPlans(), ct))
            .WithName("CompleteDepreciationPlans").Saves<int>();
        fa.MapGet("/usage-readings", (DateOnly periodMonth, ISender sender, CancellationToken ct) => sender.Send(new GetUsageReadings(periodMonth), ct))
            .WithName("GetUsageReadings").Produces<IReadOnlyList<UsageReadingRowDto>>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapPost("/usage-readings", (SaveUsageReadings body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("SaveUsageReadings").Saves<int>();
        fa.MapGet("/depreciation-runs", (int? year, ISender sender, CancellationToken ct) => sender.Send(new GetDepreciationRuns(year), ct))
            .WithName("GetDepreciationRuns").Produces<IReadOnlyList<DepreciationRunListItemDto>>().ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/depreciation-runs/{id:long}", (long id, ISender sender, CancellationToken ct) => sender.Send(new GetDepreciationRun(id), ct))
            .WithName("GetDepreciationRun").Produces<DepreciationRunDto>().ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        fa.MapGet("/depreciation-runs/simulate", (DateOnly periodMonth, ISender sender, CancellationToken ct) =>
                sender.Send(new SimulateDepreciation(periodMonth), ct))
            .WithName("SimulateDepreciation").Produces<DepreciationRunDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapPost("/depreciation-runs", (GenerateDepreciationRun body, ISender sender, CancellationToken ct) => sender.Send(body, ct))
            .WithName("GenerateDepreciationRun").Saves<long>();
        fa.MapPost("/depreciation-runs/{id:long}/cancel", (long id, CancelDepreciationRun body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("CancelDepreciationRun").Saves<byte[]>();
        fa.MapPost("/depreciation-runs/{id:long}/validate", (long id, ValidateDepreciationRun body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ValidateDepreciationRun").Saves<byte[]>();
        fa.MapPost("/depreciation-runs/{id:long}/reverse", (long id, ReverseDepreciationRun body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("ReverseDepreciationRun").Saves<ReversedDepreciationRun>();
        fa.MapGet("/tax-depreciation", (int year, int? throughMonth, ISender sender, CancellationToken ct) =>
                sender.Send(new GetTaxDepreciationDifferences(year, throughMonth ?? 12), ct))
            .WithName("GetTaxDepreciationDifferences").Produces<TaxDepreciationDifferencesDto>().ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapGet("/depreciation-forecast", (DateOnly fromMonth, int years, string bookCode, bool includeConstructions, ISender sender, CancellationToken ct) =>
                sender.Send(new GetDepreciationForecast(fromMonth, years, bookCode, includeConstructions), ct))
            .WithName("GetDepreciationForecast").Produces<DepreciationForecastDto>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status403Forbidden);
        fa.MapPost("/constructions/{id:long}/estimated-commissioning", (long id, SetConstructionEstimatedCommissioning body, ISender sender, CancellationToken ct) =>
                sender.Send(body with { Id = id }, ct))
            .WithName("SetConstructionEstimatedCommissioning").Saves<long>();
    }

    private static RouteHandlerBuilder Saves<TResult>(this RouteHandlerBuilder builder) => builder
        .Produces<TResult>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);
}
