using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Contracts.Accounting;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Machetele c2-03 si c2-05 (02.02, C2 3.2, 3.3; Fin 1.23): versiunile unei variante folosite, conditiile modificate pe loc, oprirea si stergerea
/// variantelor, exportul modelelor si conturile pe grupe de articole (urcand pe arbore) si pe gestiuni (prioritar inaintea grupei).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class PostingModelMaintenanceIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    private static readonly DateOnly Day = new(2026, 11, 10);

    public PostingModelMaintenanceIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.PostingModelView, FinancePermissions.PostingModelManage, FinancePermissions.AccountView,
            FinancePermissions.AccountManage, FinancePermissions.JournalEntryView]);

    [Fact]
    [Trait("Criteriu", "02.02-C2-3.2")]
    public async Task A_used_variant_gets_a_dated_version_and_is_stopped_not_deleted()
    {
        var center = await CostCenter();
        var eventType = "Test" + Unique("V");
        var modelId = await Send(new CreatePostingModel(eventType, "Model de test", "DV", "Standard", Lines("628", "401")));
        var first = (await Send(new GetPostingModel(modelId))).Variants.Single();

        // Varianta produce o nota; apoi nu se mai sterge (51861) si, fiind singura activa, nici nu se opreste (51860).
        Assert.NotNull((await Post(eventType, Day, 100m, center)).EntryId);
        first = (await Send(new GetPostingModel(modelId))).Variants.Single();
        Assert.Equal(1, first.EntryCount);
        Assert.Equal("FIN_POSTING_VARIANT_IN_USE", (await Assert.ThrowsAsync<ErpException>(() => Send(new DeletePostingVariant(first.Id, first.RowVersion)))).Code);
        Assert.Equal("FIN_POSTING_VARIANT_LAST_ACTIVE",
            (await Assert.ThrowsAsync<ErpException>(() => Send(new SetPostingVariantActive(first.Id, false, first.RowVersion)))).Code);

        // Liniile noi de la 01.12 intra intr-o versiune noua; cea veche se inchide pe 30.11 si ramane cu nota ei.
        var december = new DateOnly(2026, 12, 1);
        Assert.Equal("FIN_POSTING_VARIANT_VERSION_DATE", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new SavePostingVariantLines(first.Id, Lines("6022", "401"), first.RowVersion, first.ValidFrom)))).Code);
        var version = await Send(new SavePostingVariantLines(first.Id, Lines("6022", "401"), first.RowVersion, december));
        Assert.NotEqual(first.Id, version.Id);
        var model = await Send(new GetPostingModel(modelId));
        var old = model.Variants.Single(v => v.Id == first.Id);
        var current = model.Variants.Single(v => v.Id == version.Id);
        Assert.Equal(new DateOnly(2026, 11, 30), old.ValidTo);
        Assert.Equal((first.Id, december, (DateOnly?)null), (current.PreviousVariantId!.Value, current.ValidFrom, current.ValidTo));
        Assert.Equal(["6022", "401"], current.Lines.Select(l => l.DefaultAccountCode!));
        Assert.Equal(["628", "401"], old.Lines.Select(l => l.DefaultAccountCode!));

        // Versiunea noua nefolosita se poate sterge: cea veche isi recapata valabilitatea deschisa.
        Assert.True(await Send(new DeletePostingVariant(current.Id, current.RowVersion)));
        old = (await Send(new GetPostingModel(modelId))).Variants.Single();
        Assert.Null(old.ValidTo);

        // Din nou versiunea, apoi conditiile ei modificate pe loc (nefolosita) si notele pe fiecare versiune dupa data contabila.
        version = await Send(new SavePostingVariantLines(old.Id, Lines("6022", "401"), old.RowVersion, december));
        var renamed = await Send(new UpdatePostingVariant(version.Id, 90, "Standard din decembrie", null, null, null, null, null, null, version.RowVersion));
        Assert.Equal(version.Id, renamed.Id);
        var novemberEntry = (await Post(eventType, Day, 50m, center)).EntryId;
        var decemberEntry = (await Post(eventType, december.AddDays(4), 70m, center)).EntryId;
        Assert.Equal(old.Id, await Query<int>("SELECT PostingModelVariantId FROM fin.JournalEntry WHERE Id = @Id", new { Id = novemberEntry }));
        Assert.Equal(version.Id, await Query<int>("SELECT PostingModelVariantId FROM fin.JournalEntry WHERE Id = @Id", new { Id = decemberEntry }));
        Assert.Equal("6022", await Query<string>("""
            SELECT a.Code FROM fin.JournalLine AS l JOIN fin.GlAccount AS a ON a.Id = l.AccountId WHERE l.EntryId = @Id AND l.Side = 1
            """, new { Id = decemberEntry }));

        // A doua varianta activa permite oprirea celei vechi; exportul are cate un rand pe linie.
        var other = await Send(new CreatePostingVariant(modelId, 10, "Alta", null, null, null, "Test.Other", Day, null, Lines("628", "401")));
        var oldNow = (await Send(new GetPostingModel(modelId))).Variants.Single(v => v.Id == old.Id);
        await Send(new SetPostingVariantActive(oldNow.Id, false, oldNow.RowVersion));
        Assert.False((await Send(new GetPostingModel(modelId))).Variants.Single(v => v.Id == old.Id).IsActive);
        Assert.True(other > 0);
        var export = await Send(new ExportPostingModels());
        Assert.EndsWith(".xlsx", export.FileName, StringComparison.Ordinal);
        Assert.True(export.Content.Length > 0);
    }

    [Fact]
    [Trait("Criteriu", "02.02-C2-3.3")]
    public async Task Item_group_and_warehouse_accounts_are_used_by_the_posting_chain()
    {
        var center = await CostCenter();
        var (parent, child) = await ItemGroups();
        var consignment = await Warehouse();
        await Send(new SaveItemGroupAccount(parent, "Revenue", "704"));
        await Send(new SaveItemGroupAccount(child, "Stock", "371"));
        var warehouses = await Send(new SaveWarehouseAccount(consignment, "357", true));
        Assert.Contains(warehouses, w => w is { AccountCode: "357", IsOverride: true } && w.WarehouseId == consignment);
        Assert.Equal("FIN_ITEM_GROUP_NOT_FOUND", (await Assert.ThrowsAsync<ErpException>(() => Send(new SaveItemGroupAccount(int.MaxValue, "Revenue", "704")))).Code);

        var eventType = "Test" + Unique("G");
        await Send(new CreatePostingModel(eventType, "Model pe grupe", "DV", "Standard",
        [
            new("Amount", null, null, 1, 1, "Stock", "378"), new("Amount", null, null, 2, 1, "Revenue", "707"),
        ]));

        // Venitul vine de pe grupa parinte (704), stocul de pe gestiunea de consignatie, prioritara fata de grupa (357).
        var entry = (await Post(eventType, Day, 80m, center, c => c with { ItemGroupId = child, WarehouseId = consignment })).EntryId;
        var accounts = await QueryList<(string Code, byte Side)>("""
            SELECT a.Code, l.Side FROM fin.JournalLine AS l JOIN fin.GlAccount AS a ON a.Id = l.AccountId WHERE l.EntryId = @Id ORDER BY l.Side
            """, new { Id = entry });
        Assert.Equal([("357", (byte)1), ("704", (byte)2)], accounts);

        // Pe o gestiune fara cont propriu, stocul vine de pe grupa (371; contul cere gestiunea pe linie).
        var plain = await Warehouse();
        var grouped = await Post(eventType, Day, 30m, center, c => c with { ItemGroupId = child, WarehouseId = plain });
        Assert.True(grouped.Posted, grouped.Details);
        var byGroup = grouped.EntryId;
        Assert.Equal("371", await Query<string>("SELECT a.Code FROM fin.JournalLine AS l JOIN fin.GlAccount AS a ON a.Id = l.AccountId WHERE l.EntryId = @Id AND l.Side = 1",
            new { Id = byGroup }));
        Assert.DoesNotContain(await Send(new SaveItemGroupAccount(parent, "Revenue", null)), a => a.ItemGroupId == parent);
    }

    private static List<PostingModelLineInput> Lines(string debit, string credit) =>
        [new("Amount", null, null, 1, 1, "Fixed", debit), new("Amount", null, null, 2, 1, "Fixed", credit)];

    private Task<PostingOutcome> Post(string eventType, DateOnly day, decimal amount, int center, Func<AccountingComponent, AccountingComponent>? change = null)
    {
        var component = new AccountingComponent("Amount", amount, amount) { CostCenterId = center, PartnerId = null };
        var payload = new AccountingPayload("Test.Document", Unique("T-"), day, day, "RON", 1m, [], [change is null ? component : change(component)])
        {
            SourceModule = "Finance", DocumentId = Random.Shared.Next(1, int.MaxValue),
        };
        return InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(new PostingRequest(Guid.NewGuid(), eventType, Database.CompanyId, payload), Ct));
    }

    private async Task<int> CostCenter()
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@Company, 'COST_CENTER', @Code, N'Sediu', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Company = Database.CompanyId, Code = Unique("SD") });
    }

    private async Task<int> Warehouse()
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@Company, 'WAREHOUSE', @Code, N'Consignație', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Company = Database.CompanyId, Code = Unique("GC") });
    }

    private async Task<(int Parent, int Child)> ItemGroups()
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        var parent = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.ItemGroup (Code, Name, CreatedBy) VALUES (@Code, N'Mărfuri', 1); SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = Unique("GP") });
        var child = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.ItemGroup (Code, Name, ParentId, CreatedBy) VALUES (@Code, N'Mărfuri de import', @Parent, 1); SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = Unique("GF"), Parent = parent });
        return (parent, child);
    }
}
