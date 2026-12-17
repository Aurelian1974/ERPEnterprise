using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Import;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Import;

/// <summary>DVI-ul si ratele vamale prin purch.usp_CustomsDeclaration_* si purch.usp_CustomsDutyRate_* (02.04 A6 7).</summary>
public sealed class CustomsStore(IDbSession session) : ICustomsStore
{
    public async Task<CustomsInvoiceData?> GetInvoiceDataAsync(int companyId, long invoiceId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("purch.usp_CustomsDeclaration_InvoiceData",
            new { CompanyId = companyId, InvoiceId = invoiceId }, ct)).ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<InvoiceRow>().ConfigureAwait(false);
        var lines = (await grid.ReadAsync<CustomsInvoiceLine>().ConfigureAwait(false)).ToList();
        return h is null ? null : new CustomsInvoiceData(h.InvoiceId, h.PartnerId, h.CurrencyCode.Trim(), h.ExchangeRate, h.Status, h.VatOperationType, h.DispatchCountryCode, lines);
    }

    public async Task<IReadOnlyList<DutyRate>> GetDutyRatesAsync(IReadOnlyCollection<string> cnCodes, CancellationToken ct)
    {
        var codes = cnCodes.SelectMany(c => c.Length > 8 ? new[] { c, c[..8] } : [c]).Distinct().ToList();
        using var grid = await session.Connection.QueryMultipleAsync(Command("purch.usp_CustomsDutyRate_ForCodes",
            new { Codes = JsonSerializer.Serialize(codes) }, ct)).ConfigureAwait(false);
        var rates = (await grid.ReadAsync<RateRow>().ConfigureAwait(false)).ToList();
        var members = (await grid.ReadAsync<(int GroupId, string CountryCode)>().ConfigureAwait(false)).ToLookup(m => m.GroupId, m => m.CountryCode);
        return [.. rates.Select(r => new DutyRate(r.Id, r.CnCode, r.CountryCode, r.CountryGroupId, r.CountryGroupId is { } g ? [.. members[g]] : [], r.PreferenceCode,
            r.MeasureType, r.RatePct, r.ProofOfOriginType, DateOnly.FromDateTime(r.ValidFrom), r.ValidTo is { } to ? DateOnly.FromDateTime(to) : null))];
    }

    public async Task<(long Id, byte[] RowVersion)> SaveAsync(int companyId, CustomsSave save, int userId, CancellationToken ct)
    {
        var lines = save.Lines.Select(l => new
        {
            l.ItemNo, l.Input.NcCode, l.Input.OriginCountryCode, l.Input.PreferenceCode, l.Input.ProofOfOriginType, l.Input.ProofOfOriginNo, l.Input.NetMassKg,
            l.Input.SupplementaryQty, l.Input.InvoiceValueCurrency, l.Input.CustomsValueRon, l.ProposedDutyRatePct, l.ProposedDutyRon, l.ProposedAdditionalRon,
            l.ProposedVatRon, l.DutyRatePct, l.DutyRon, l.AdditionalDutyRatePct, l.AdditionalDutyRon, l.Input.ExciseRon, l.Input.OtherTaxesRon, l.VatBaseRon,
            l.Input.VatRatePct, l.VatRon, InvoiceLineIds = l.Input.InvoiceLineIds,
        });
        var row = await session.Connection.QuerySingleAsync<(long Id, byte[] RowVersion)>(Command("purch.usp_CustomsDeclaration_Save", new
        {
            save.Id, CompanyId = companyId, save.TransactionTypeId, save.PartnerId, save.Mrn, DeclarationDate = save.DeclarationDate.ToDateTime(TimeOnly.MinValue),
            save.CustomsOfficeCode, save.BrokerPartnerId, save.DispatchCountryCode, save.OriginCountryCode, save.PreferenceCode, save.ProofOfOriginType,
            save.ProofOfOriginNo, save.CustomsCurrencyCode, save.CustomsExchangeRate, save.CustomsRegime, VatPaymentMode = (byte)save.VatPaymentMode, save.Notes,
            Lines = JsonSerializer.Serialize(lines), save.RowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);
        return row;
    }

    public async Task<CustomsDeclarationDetail?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("purch.usp_CustomsDeclaration_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        if (h is null)
        {
            return null;
        }

        var lines = (await grid.ReadAsync<CustomsDeclarationLineDto>().ConfigureAwait(false)).ToList();
        var sources = (await grid.ReadAsync<CustomsSourceDto>().ConfigureAwait(false)).ToList();
        return new CustomsDeclarationDetail(new CustomsDeclarationHeaderDto(h.Id, h.Number, h.TransactionTypeId, h.PartnerId, h.PartnerName, h.Mrn,
            DateOnly.FromDateTime(h.DeclarationDate), h.CustomsOfficeCode, h.BrokerPartnerId, h.DispatchCountryCode, h.OriginCountryCode, h.PreferenceCode,
            h.ProofOfOriginType, h.ProofOfOriginNo, h.CustomsCurrencyCode.Trim(), h.CustomsExchangeRate, h.CustomsRegime, (ImportVatPaymentMode)h.VatPaymentMode,
            h.CustomsValueRon, h.DutyRon, h.ExciseRon, h.OtherTaxesRon, h.VatBaseRon, h.VatRon, (CustomsDeclarationStatus)h.Status, h.ReversalOfId, h.Notes, h.RowVersion),
            lines, sources);
    }

    public async Task<IReadOnlyList<CustomsDeclarationRow>> ListAsync(int companyId, DateOnly? from, DateOnly? to, CustomsDeclarationStatus? status, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<ListRow>(Command("purch.usp_CustomsDeclaration_List", new
            {
                CompanyId = companyId, From = from?.ToDateTime(TimeOnly.MinValue), To = to?.ToDateTime(TimeOnly.MinValue), Status = (byte?)status,
            }, ct)).ConfigureAwait(false))
            .Select(r => new CustomsDeclarationRow(r.Id, r.Number, r.Mrn, DateOnly.FromDateTime(r.DeclarationDate), r.PartnerId, r.PartnerName,
                (ImportVatPaymentMode)r.VatPaymentMode, r.CustomsValueRon, r.DutyRon, r.VatRon, (CustomsDeclarationStatus)r.Status))];

    public Task<byte[]> SetStatusAsync(long id, CustomsDeclarationStatus status, string? number, int userId, byte[] rowVersion, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("purch.usp_CustomsDeclaration_SetStatus",
            new { Id = id, Status = (byte)status, Number = number, UserId = userId, RowVersion = rowVersion }, ct));

    public Task<bool> IsConsumedByValidatedReceiptAsync(long id, CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<bool>(Command("purch.usp_CustomsDeclaration_IsConsumed", new { Id = id }, ct));

    public Task<int> SaveDutyRateAsync(int? id, string cnCode, string? countryCode, int? countryGroupId, string preferenceCode, byte measureType, decimal ratePct,
        string? proofOfOriginType, DateOnly validFrom, DateOnly? validTo, byte source, int userId, CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<int>(Command("purch.usp_CustomsDutyRate_Save", new
        {
            Id = id, CnCode = cnCode, CountryCode = countryCode, CountryGroupId = countryGroupId, PreferenceCode = preferenceCode, MeasureType = measureType,
            RatePct = ratePct, ProofOfOriginType = proofOfOriginType, ValidFrom = validFrom.ToDateTime(TimeOnly.MinValue), ValidTo = validTo?.ToDateTime(TimeOnly.MinValue),
            Source = source, UserId = userId,
        }, ct));

    public async Task<IReadOnlyList<DutyRateDto>> ListDutyRatesAsync(string? cnCode, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<RateRow>(Command("purch.usp_CustomsDutyRate_List", new { CnCode = cnCode }, ct)).ConfigureAwait(false))
            .Select(r => new DutyRateDto(r.Id, r.CnCode, r.CountryCode, r.CountryGroupId, r.PreferenceCode, r.MeasureType, r.RatePct, r.ProofOfOriginType,
                DateOnly.FromDateTime(r.ValidFrom), r.ValidTo is { } to ? DateOnly.FromDateTime(to) : null, r.Source))];

    public Task<int> SaveCountryGroupAsync(int? id, string code, string name, bool isActive, IReadOnlyList<string> countries, CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<int>(Command("purch.usp_CustomsCountryGroup_Save",
            new { Id = id, Code = code, Name = name, IsActive = isActive, Countries = JsonSerializer.Serialize(countries) }, ct));

    public async Task<IReadOnlyList<CountryGroupDto>> ListCountryGroupsAsync(CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("purch.usp_CustomsCountryGroup_List", null, ct)).ConfigureAwait(false);
        var groups = (await grid.ReadAsync<(int Id, string Code, string Name, bool IsActive)>().ConfigureAwait(false)).ToList();
        var members = (await grid.ReadAsync<(int GroupId, string CountryCode)>().ConfigureAwait(false)).ToLookup(m => m.GroupId, m => m.CountryCode);
        return [.. groups.Select(g => new CountryGroupDto(g.Id, g.Code, g.Name, g.IsActive, [.. members[g.Id]]))];
    }

    private CommandDefinition Command(string procedure, object? parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record InvoiceRow(long InvoiceId, int PartnerId, string CurrencyCode, decimal ExchangeRate, byte Status, string VatOperationType, string? DispatchCountryCode);

    private sealed record RateRow(int Id, string CnCode, string? CountryCode, int? CountryGroupId, string PreferenceCode, byte MeasureType, decimal RatePct,
        string? ProofOfOriginType, DateTime ValidFrom, DateTime? ValidTo, byte Source);

    private sealed record HeaderRow(long Id, string? Number, int TransactionTypeId, int PartnerId, string PartnerName, string Mrn, DateTime DeclarationDate,
        string? CustomsOfficeCode, int? BrokerPartnerId, string? DispatchCountryCode, string? OriginCountryCode, string PreferenceCode, string? ProofOfOriginType,
        string? ProofOfOriginNo, string CustomsCurrencyCode, decimal CustomsExchangeRate, string CustomsRegime, byte VatPaymentMode, decimal CustomsValueRon, decimal DutyRon,
        decimal ExciseRon, decimal OtherTaxesRon, decimal VatBaseRon, decimal VatRon, byte Status, long? ReversalOfId, string? Notes, byte[] RowVersion);

    private sealed record ListRow(long Id, string? Number, string Mrn, DateTime DeclarationDate, int PartnerId, string PartnerName, byte VatPaymentMode, decimal CustomsValueRon,
        decimal DutyRon, decimal VatRon, byte Status);
}

/// <summary>Componentele costului, consumul liniilor de cost, CA-NIR si dosarele de import prin purch.usp_ImportReceipt_*, purch.usp_LandedCost_*, purch.usp_ImportShipment_*.</summary>
public sealed class LandedCostStore(IDbSession session) : ILandedCostStore, IImportCostReader
{
    public async Task<ImportCostData?> GetImportCostDataAsync(int companyId, long receiptId, long? declarationId, IReadOnlyCollection<long> costLineIds, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("purch.usp_ImportReceipt_CostData", new
        {
            CompanyId = companyId, ReceiptId = receiptId, DeclarationId = declarationId, CostLineIds = JsonSerializer.Serialize(costLineIds),
        }, ct)).ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<(long ReceiptId, byte ReceiptStatus, byte? DeclarationStatus, decimal? CustomsExchangeRate)>().ConfigureAwait(false);
        var lines = (await grid.ReadAsync<ImportReceiptLine>().ConfigureAwait(false)).ToList();
        var duties = (await grid.ReadAsync<ImportDutyShare>().ConfigureAwait(false)).ToList();
        var costs = (await grid.ReadAsync<CostSourceLine>().ConfigureAwait(false)).ToList();
        return h.ReceiptId == 0 ? null : new ImportCostData(h.ReceiptId, h.ReceiptStatus, lines, declarationId, h.DeclarationStatus, h.CustomsExchangeRate, duties, costs);
    }

    public Task SaveImportCostsAsync(long receiptId, IReadOnlyList<ReceiptCostSave> costs, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_ImportReceipt_SaveCosts", new
        {
            ReceiptId = receiptId,
            Costs = JsonSerializer.Serialize(costs.Select(c => new
            {
                c.ReceiptLineId, Component = (byte)c.Component, c.SourceType, c.SourceLineId, c.AmountRon, Basis = (byte?)c.Basis, c.InvoiceValueRon,
            })),
        }, ct));

    public async Task<(bool HasCosts, decimal FxDifferenceRon, IReadOnlyList<byte> DeclarationStatuses)> RefreshReceiptCostsAsync(long receiptId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("purch.usp_ImportReceipt_RefreshCosts", new { ReceiptId = receiptId }, ct))
            .ConfigureAwait(false);
        var head = await grid.ReadSingleAsync<(bool HasCosts, decimal FxDifferenceRon)>().ConfigureAwait(false);
        var statuses = (await grid.ReadAsync<byte>().ConfigureAwait(false)).ToList();
        return (head.HasCosts, head.FxDifferenceRon, statuses);
    }

    public async Task<IReadOnlyList<LandedCostTargetData>> GetTargetsAsync(int companyId, IReadOnlyCollection<long> receiptIds, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("purch.usp_LandedCost_Targets",
            new { CompanyId = companyId, ReceiptIds = JsonSerializer.Serialize(receiptIds) }, ct)).ConfigureAwait(false);
        var lines = (await grid.ReadAsync<TargetRow>().ConfigureAwait(false)).ToList();
        var tracking = (await grid.ReadAsync<(long LineId, long TrackingId)>().ConfigureAwait(false)).ToLookup(t => t.LineId, t => t.TrackingId);
        return [.. lines.Select(l => new LandedCostTargetData(l.ReceiptId, l.ReceiptLineId, l.ReceiptStatus, l.IsReversed, l.ItemVariantId, l.AcceptedQtyBase, l.NetAmountRon,
            l.WeightKg, l.VolumeM3, [.. tracking[l.ReceiptLineId]]))];
    }

    public Task<long> SaveAllocationAsync(int companyId, int transactionTypeId, long invoiceId, DateOnly date, AllocationBasis basis, LandedCostComponent component,
        decimal amountRon, IReadOnlyList<(long InvoiceLineId, decimal AmountRon)> sources, IReadOnlyList<(long ReceiptLineId, decimal BasisValue, decimal AmountRon)> targets,
        int userId, CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<long>(Command("purch.usp_LandedCost_Save", new
        {
            CompanyId = companyId, TransactionTypeId = transactionTypeId, InvoiceId = invoiceId, AllocationDate = date.ToDateTime(TimeOnly.MinValue), Basis = (byte)basis,
            Component = (byte)component, AmountRon = amountRon,
            Sources = JsonSerializer.Serialize(sources.Select(s => new { s.InvoiceLineId, s.AmountRon })),
            Targets = JsonSerializer.Serialize(targets.Select(t => new { t.ReceiptLineId, t.BasisValue, t.AmountRon })), UserId = userId,
        }, ct));

    public Task SetAllocationValidatedAsync(long id, int? stockAdjustmentId, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_LandedCost_SetValidated", new { Id = id, StockAdjustmentId = stockAdjustmentId, UserId = userId }, ct));

    public async Task<LandedCostAllocationDto?> GetAllocationAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("purch.usp_LandedCost_Get", new { CompanyId = companyId, Id = id }, ct)).ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<AllocationRow>().ConfigureAwait(false);
        var targets = (await grid.ReadAsync<LandedCostTargetDto>().ConfigureAwait(false)).ToList();
        return h is null ? null : new LandedCostAllocationDto(h.Id, h.SourceDocumentId, DateOnly.FromDateTime(h.AllocationDate), (AllocationBasis)h.Basis,
            (LandedCostComponent)h.Component, h.AmountRon, h.Status, h.StockAdjustmentId, targets);
    }

    public async Task<IReadOnlyList<ReceiptLineCostDto>> GetReceiptLineCostsAsync(int companyId, long receiptId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<(long ReceiptLineId, byte Component, string SourceType, long SourceLineId, decimal AmountRon)>(Command(
                "purch.usp_ImportReceipt_Costs", new { CompanyId = companyId, ReceiptId = receiptId }, ct)).ConfigureAwait(false))
            .Select(r => new ReceiptLineCostDto(r.ReceiptLineId, (LandedCostComponent)r.Component, r.SourceType, r.SourceLineId, r.AmountRon))];

    public async Task<IReadOnlyList<(long ReceiptId, int WarehouseId)>> GetReceiptWarehousesAsync(int companyId, IReadOnlyCollection<long> receiptIds, CancellationToken ct)
    {
        using var ids = new DataTable();
        ids.Columns.Add("Id", typeof(long));
        foreach (var id in receiptIds)
        {
            ids.Rows.Add(id);
        }

        return [.. await session.Connection.QueryAsync<(long ReceiptId, int WarehouseId)>(Command("purch.usp_ImportReceipt_Warehouses",
            new { CompanyId = companyId, ReceiptIds = ids.AsTableValuedParameter("core.BigIdList") }, ct)).ConfigureAwait(false)];
    }

    public async Task<IReadOnlyList<IntrastatPurchaseValueDto>> GetIntrastatValuesAsync(int companyId, DateOnly month, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<IntrastatPurchaseValueDto>(Command("purch.usp_ImportCost_IntrastatValues",
            new { CompanyId = companyId, Month = new DateOnly(month.Year, month.Month, 1).ToDateTime(TimeOnly.MinValue) }, ct)).ConfigureAwait(false)];

    public Task<long> SaveShipmentAsync(int companyId, SaveImportShipment save, int userId, CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<long>(Command("purch.usp_ImportShipment_Save", new
        {
            save.Id, CompanyId = companyId, save.Number, save.PartnerId, save.Incoterm, save.IncotermPlace, save.TransportModeCode, save.ContainerOrVehicleNo, save.Uit,
            Etd = save.Etd?.ToDateTime(TimeOnly.MinValue), Eta = save.Eta?.ToDateTime(TimeOnly.MinValue), ArrivedAt = save.ArrivedAt?.ToDateTime(TimeOnly.MinValue),
            Status = (byte)save.Status, save.Notes,
            Documents = JsonSerializer.Serialize(save.Documents.Select(d => new { d.DocumentType, d.DocumentId })),
            ExpectedCosts = JsonSerializer.Serialize(save.ExpectedCosts.Select(c => new { Component = (byte)c.Component, c.Description, c.EstimatedRon, c.InvoiceId })),
            save.RowVersion, UserId = userId,
        }, ct));

    public async Task<ImportShipmentDto?> GetShipmentAsync(int companyId, long id, CancellationToken ct) =>
        (await Shipments(companyId, id, false, ct).ConfigureAwait(false)).FirstOrDefault();

    public Task<IReadOnlyList<ImportShipmentDto>> ListShipmentsAsync(int companyId, bool openOnly, CancellationToken ct) => Shipments(companyId, null, openOnly, ct);

    private async Task<IReadOnlyList<ImportShipmentDto>> Shipments(int companyId, long? id, bool openOnly, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("purch.usp_ImportShipment_List",
            new { CompanyId = companyId, Id = id, OpenOnly = openOnly }, ct)).ConfigureAwait(false);
        var rows = (await grid.ReadAsync<ShipmentRow>().ConfigureAwait(false)).ToList();
        var docs = (await grid.ReadAsync<(long ShipmentId, string DocumentType, long DocumentId, string? Number, byte? Status)>().ConfigureAwait(false))
            .ToLookup(d => d.ShipmentId);
        var costs = (await grid.ReadAsync<(long ShipmentId, long Id, byte Component, string Description, decimal? EstimatedRon, long? InvoiceId)>().ConfigureAwait(false))
            .ToLookup(c => c.ShipmentId);
        static DateOnly? D(DateTime? value) => value is { } v ? DateOnly.FromDateTime(v) : null;
        return [.. rows.Select(r => new ImportShipmentDto(r.Id, r.Number, r.PartnerId, r.PartnerName, r.Incoterm?.Trim(), r.IncotermPlace, r.TransportModeCode,
            r.ContainerOrVehicleNo, r.Uit, D(r.Etd), D(r.Eta), D(r.ArrivedAt), (ImportShipmentStatus)r.Status, r.Notes,
            [.. docs[r.Id].Select(d => new ShipmentDocumentDto(d.DocumentType, d.DocumentId, d.Number, d.Status))],
            [.. costs[r.Id].Select(c => new ShipmentExpectedCostDto(c.Id, (LandedCostComponent)c.Component, c.Description, c.EstimatedRon, c.InvoiceId))], r.RowVersion))];
    }

    private CommandDefinition Command(string procedure, object? parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record TargetRow(long ReceiptId, long ReceiptLineId, byte ReceiptStatus, bool IsReversed, int ItemVariantId, decimal AcceptedQtyBase, decimal NetAmountRon,
        decimal? WeightKg, decimal? VolumeM3);

    private sealed record AllocationRow(long Id, long SourceDocumentId, DateTime AllocationDate, byte Basis, byte Component, decimal AmountRon, byte Status, int? StockAdjustmentId);

    private sealed record ShipmentRow(long Id, string Number, int PartnerId, string PartnerName, string? Incoterm, string? IncotermPlace, string? TransportModeCode,
        string? ContainerOrVehicleNo, string? Uit, DateTime? Etd, DateTime? Eta, DateTime? ArrivedAt, byte Status, string? Notes, byte[] RowVersion);
}
