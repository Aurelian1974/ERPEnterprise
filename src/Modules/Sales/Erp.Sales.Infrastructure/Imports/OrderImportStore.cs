using System.Data;
using System.Globalization;
using System.Text.Json;
using ClosedXML.Excel;
using Dapper;
using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Imports;
using Erp.Sales.Contracts;

namespace Erp.Sales.Infrastructure.Imports;

/// <summary>Importul comenzilor prin sales.usp_OrderImport_* si profilurile prin sales.usp_OrderImportProfile_* (V3 3.10).</summary>
public sealed class OrderImportStore(IDbSession session) : IOrderImportStore
{
    public async Task<(int? PartnerId, int? DeliveryPointId)> FindCustomerAsync(int companyId, string? fiscalCode, string? buyerGln, string? deliveryGln,
        CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<PartyRow>(Command("sales.usp_OrderImport_Lookup", new
        {
            CompanyId = companyId, Mode = (byte)1, FiscalCode = fiscalCode, BuyerGln = buyerGln, DeliveryGln = deliveryGln,
        }, ct)).ConfigureAwait(false);
        return (r.PartnerId, r.DeliveryPointId);
    }

    public async Task<IReadOnlySet<int>> NotListedAsync(int companyId, int partnerId, DateOnly date, IReadOnlyCollection<int> variantIds, CancellationToken ct)
    {
        if (variantIds.Count == 0)
        {
            return new HashSet<int>();
        }

        var ids = await session.Connection.QueryAsync<int>(Command("sales.usp_OrderImport_Lookup", new
        {
            CompanyId = companyId, Mode = (byte)2, PartnerId = partnerId, Date = date.ToDateTime(TimeOnly.MinValue), VariantIds = JsonSerializer.Serialize(variantIds),
        }, ct)).ConfigureAwait(false);
        return ids.ToHashSet();
    }

    public async Task<(long ImportId, IReadOnlyDictionary<short, long> Messages, IReadOnlyDictionary<(long MessageId, short LineNo), long> Lines)> SaveAsync(
        int companyId, OrderImportFormat format, int? profileId, string fileName, IReadOnlyList<ImportMessageWrite> messages, int userId, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(messages.Select(m => new
        {
            m.MessageNo, m.CustomerOrderRef, m.CustomerOrderDate, m.BuyerFiscalCode, m.BuyerGln, m.DeliveryGln, m.PartnerId, m.DeliveryPointId, m.RequestedDate,
            Status = (byte)m.Status, m.ErrorText,
            Lines = m.Lines.Select(l => new
            {
                l.LineNo, l.OurCode, l.Gtin, l.CustomerCode, l.Name, l.UomCode, l.Qty, l.UnitPrice, l.RequestedDate, l.ItemVariantId, l.UomId,
                MatchStatus = (byte)l.MatchStatus, MatchStep = (byte?)l.MatchStep,
            }),
        }));
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_OrderImport_Save", new
        {
            CompanyId = companyId, Format = (byte)format, ProfileId = profileId, FileName = fileName, Messages = payload, UserId = userId,
        }, ct)).ConfigureAwait(false);
        var importId = await grid.ReadSingleAsync<long>().ConfigureAwait(false);
        var messageIds = (await grid.ReadAsync<(long Id, short MessageNo)>().ConfigureAwait(false)).ToDictionary(m => m.MessageNo, m => m.Id);
        var lineIds = (await grid.ReadAsync<(long Id, long MessageId, short LineNo)>().ConfigureAwait(false)).ToDictionary(l => (l.MessageId, l.LineNo), l => l.Id);
        return (importId, messageIds, lineIds);
    }

    public Task AttachAsync(int companyId, long messageId, long? salesOrderId, ImportMessageStatus? status, IReadOnlyList<ImportLineAttach>? lines, int userId,
        CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("sales.usp_OrderImport_Attach", new
        {
            CompanyId = companyId, MessageId = messageId, SalesOrderId = salesOrderId, Status = (byte?)status,
            Lines = lines is null ? null : JsonSerializer.Serialize(lines.Select(l => new
            {
                l.ImportLineId, l.OrderLineNo, MatchStatus = (byte?)l.MatchStatus, l.ItemVariantId, l.UomId, l.PriceDiffPct,
            })),
            UserId = userId,
        }, ct));

    public async Task<OrderImportDetail?> GetAsync(int companyId, long? id, long? messageId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_OrderImport_Get", new { CompanyId = companyId, Id = id, MessageId = messageId },
            ct)).ConfigureAwait(false);
        var head = (await grid.ReadAsync<ImportRow>().ConfigureAwait(false)).SingleOrDefault();
        var messages = (await grid.ReadAsync<MessageRow>().ConfigureAwait(false)).ToList();
        var lines = (await grid.ReadAsync<LineRow>().ConfigureAwait(false)).ToLookup(l => l.MessageId);
        if (head is null)
        {
            return null;
        }

        return new OrderImportDetail(head.Id, (OrderImportFormat)head.Format, head.ProfileId, head.FileName, head.ImportedAt, head.ImportedByName,
        [
            .. messages.Select(m => new OrderImportMessageDto(m.Id, m.MessageNo, m.CustomerOrderRef, Day(m.CustomerOrderDate), m.BuyerFiscalCode, m.BuyerGln,
                m.DeliveryGln, m.PartnerId, m.PartnerName, m.DeliveryPointId, Day(m.RequestedDate), m.SalesOrderId, m.SalesOrderNumber,
                (SalesOrderStatus?)m.SalesOrderStatus, (ImportMessageStatus)m.Status, m.ErrorText,
                [.. lines[m.Id].Select(l => new OrderImportLineDto(l.Id, l.MessageId, l.LineNo, l.OurCode, l.Gtin, l.CustomerCode, l.Name, l.UomCode, l.Qty,
                    l.UnitPrice, Day(l.RequestedDate), l.ItemVariantId, l.VariantCode, l.UomId, (ImportLineStatus)l.MatchStatus, (CustomerMatchStep?)l.MatchStep,
                    l.PriceDiffPct, l.OrderLineId, l.ResolvedAt))])),
        ]);
    }

    public async Task<IReadOnlyList<OrderImportRow>> ListAsync(int companyId, DateOnly? from, CancellationToken ct) =>
        (await session.Connection.QueryAsync<ListRow>(Command("sales.usp_OrderImport_List",
            new { CompanyId = companyId, From = from?.ToDateTime(TimeOnly.MinValue) }, ct)).ConfigureAwait(false))
        .Select(r => new OrderImportRow(r.Id, (OrderImportFormat)r.Format, r.FileName, r.ImportedAt, r.ImportedByName, r.Messages, r.Orders, r.Confirmed,
            r.Duplicates, r.Errors, r.Unresolved)).ToList();

    public async Task<IReadOnlyList<OrderImportProfileDto>> ListProfilesAsync(int companyId, int? id, CancellationToken ct) =>
        (await session.Connection.QueryAsync<ProfileRow>(Command("sales.usp_OrderImportProfile_List", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false)).Select(r => new OrderImportProfileDto(r.Id, r.Code, r.Name, r.PartnerId, r.PartnerName, r.Delimiter, r.HasHeader,
            r.DecimalSeparator, r.DateFormat, r.ColumnsJson, r.IsActive, r.RowVersion)).ToList();

    public async Task<SalesSaved> SaveProfileAsync(int companyId, SaveOrderImportProfile profile, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var r = await session.Connection.QuerySingleAsync<SavedRow>(Command("sales.usp_OrderImportProfile_Save", new
        {
            CompanyId = companyId, profile.Id, profile.Code, profile.Name, profile.PartnerId, profile.Delimiter, profile.HasHeader, profile.DecimalSeparator,
            profile.DateFormat, profile.ColumnsJson, profile.IsActive, profile.RowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);
        return new SalesSaved(r.Id, r.RowVersion);
    }

    public Task<long?> MessageOfLineAsync(int companyId, long importLineId, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<long?>(new CommandDefinition("""
            SELECT l.MessageId FROM sales.SalesOrderImportLine AS l
            JOIN sales.SalesOrderImportMessage AS m ON m.Id = l.MessageId
            JOIN sales.SalesOrderImport AS i ON i.Id = m.ImportId
            WHERE l.Id = @Id AND i.CompanyId = @CompanyId
            """, new { Id = importLineId, CompanyId = companyId }, session.Transaction, cancellationToken: ct));

    private static DateOnly? Day(DateTime? d) => d is { } v ? DateOnly.FromDateTime(v) : null;

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record PartyRow(int? PartnerId, int? DeliveryPointId);

    private sealed record SavedRow(int Id, byte[] RowVersion);

    private sealed record ImportRow(long Id, byte Format, int? ProfileId, string FileName, int? AttachmentId, DateTime ImportedAt, int ImportedBy, string ImportedByName);

    private sealed record MessageRow(long Id, short MessageNo, string? CustomerOrderRef, DateTime? CustomerOrderDate, string? BuyerFiscalCode, string? BuyerGln,
        string? DeliveryGln, int? PartnerId, string? PartnerName, int? DeliveryPointId, DateTime? RequestedDate, long? SalesOrderId, string? SalesOrderNumber,
        byte? SalesOrderStatus, byte Status, string? ErrorText);

    private sealed record LineRow(long Id, long MessageId, short LineNo, string? OurCode, string? Gtin, string? CustomerCode, string? Name, string? UomCode, decimal Qty,
        decimal? UnitPrice, DateTime? RequestedDate, int? ItemVariantId, string? VariantCode, int? UomId, byte MatchStatus, byte? MatchStep, decimal? PriceDiffPct,
        long? OrderLineId, DateTime? ResolvedAt);

    private sealed record ListRow(long Id, byte Format, string FileName, DateTime ImportedAt, string ImportedByName, int Messages, int Orders, int Confirmed,
        int Duplicates, int Errors, int Unresolved);

    private sealed record ProfileRow(int Id, string Code, string Name, int? PartnerId, string? PartnerName, string Delimiter, bool HasHeader, string DecimalSeparator,
        string DateFormat, string ColumnsJson, bool IsActive, byte[] RowVersion);
}

/// <summary>
/// Cititorul fisierelor de comenzi: sablonul Excel (prima foaie, antet pe randul 1, coloanele in ordinea campurilor din ImportColumns.Template) cu
/// ClosedXML; datele si numerele din celule se dau ca text in formatul sablonului. Celelalte formate le citeste aplicatia.
/// </summary>
public sealed class OrderFileReader : OrderFileReaderBase
{
    protected override IEnumerable<IReadOnlyList<string?>> ExcelRows(byte[] content)
    {
        XLWorkbook book;
        try
        {
            book = new XLWorkbook(new MemoryStream(content, writable: false));
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IOException or NotSupportedException)
        {
            throw OrderParsers.ProfileInvalid("Fișierul nu este un registru Excel (.xlsx) valid.");
        }

        using (book)
        {
            var sheet = book.Worksheets.First();
            var last = sheet.LastColumnUsed()?.ColumnNumber() ?? 0;
            var rows = new List<IReadOnlyList<string?>>();
            foreach (var row in sheet.RowsUsed())
            {
                rows.Add([.. Enumerable.Range(1, last).Select(c => Cell(row.Cell(c)))]);
            }

            return rows;
        }
    }

    private static string? Cell(IXLCell cell)
    {
        if (cell.IsEmpty())
        {
            return null;
        }

        return cell.DataType switch
        {
            XLDataType.DateTime => cell.GetDateTime().ToString("dd.MM.yyyy", CultureInfo.InvariantCulture),
            XLDataType.Number => cell.GetDouble().ToString("0.######", CultureInfo.GetCultureInfo("ro-RO")),
            _ => cell.GetFormattedString(),
        };
    }
}
