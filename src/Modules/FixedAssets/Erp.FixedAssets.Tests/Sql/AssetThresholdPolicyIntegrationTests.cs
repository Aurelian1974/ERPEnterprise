using Erp.FixedAssets.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>Pragul de incadrare pe datele livrate (02.15 M1 3.10, 6): IAssetThresholdPolicy si IAssetCatalogQueries.</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AssetThresholdPolicyIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly DateOnly Today = Erp.Core.Contracts.RomaniaTime.Today(TimeProvider.System);

    [Fact]
    [Trait("Criteriu", "02.15-M1-A7")]
    public async Task The_shipped_threshold_proposes_fixed_asset_inventory_object_and_the_it_group_policy()
    {
        var itGroupId = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = 'IT'", new { Database.CompanyId });
        AssetClassificationProposalDto above = null!, below = null!, belowIt = null!;
        decimal? threshold = null, before = null;
        await InTransaction(async services =>
        {
            var policy = services.GetRequiredService<IAssetThresholdPolicy>();
            threshold = await policy.GetThresholdAsync(Database.CompanyId, Today, Ct);
            // Pragul livrat incepe in ziua UTC a activarii (fa.usp_FixedAssetCompany_Ensure): „inainte” se socoteste fata de ea.
            before = await policy.GetThresholdAsync(Database.CompanyId, Erp.Testing.Sql.SqlServerDay.UtcToday.AddDays(-1), Ct);
            above = await policy.ProposeAsync(Request(5_890m, itGroupId), Ct);
            below = await policy.ProposeAsync(Request(4_990m, itGroupId), Ct);
        });

        Assert.Equal(5_000m, threshold);
        Assert.Null(before);
        Assert.Equal(AssetProposalKind.FixedAsset, above.Kind);
        Assert.Equal(itGroupId, above.AssetGroupId);
        Assert.NotNull(above.ClassificationId);
        Assert.Equal(AssetProposalKind.InventoryObject, below.Kind);
        Assert.Null(below.AssetGroupId);

        // Politica 2 pe firma si grupa IT care permite bunuri sub prag.
        await Execute("""
            UPDATE fa.FixedAssetSettings SET BelowThresholdPolicy = 2 WHERE CompanyId = @CompanyId;
            UPDATE fa.AssetGroup SET AllowBelowThreshold = 1 WHERE Id = @itGroupId;
            """, new { Database.CompanyId, itGroupId });
        try
        {
            await InTransaction(async services =>
                belowIt = await services.GetRequiredService<IAssetThresholdPolicy>().ProposeAsync(Request(4_990m, itGroupId), Ct));
        }
        finally
        {
            await Execute("""
                UPDATE fa.FixedAssetSettings SET BelowThresholdPolicy = 1 WHERE CompanyId = @CompanyId;
                UPDATE fa.AssetGroup SET AllowBelowThreshold = 0 WHERE Id = @itGroupId;
                """, new { Database.CompanyId, itGroupId });
        }

        Assert.Equal(AssetProposalKind.FixedAsset, belowIt.Kind);
        Assert.True(belowIt.BelowThreshold);
        Assert.Equal(itGroupId, belowIt.AssetGroupId);
    }

    [Fact]
    public async Task The_catalog_queries_return_the_company_groups_and_a_class()
    {
        IReadOnlyList<AssetGroupDto> groups = [];
        IReadOnlyList<AssetGroupDto> other = [];
        ClassificationDto? computers = null;
        var classId = await Query<int>("SELECT Id FROM fa.AssetClassification WHERE Code = '2.2.9'");
        await InTransaction(async services =>
        {
            var queries = services.GetRequiredService<IAssetCatalogQueries>();
            groups = await queries.GetGroupsAsync(Database.CompanyId, true, Ct);
            other = await queries.GetGroupsAsync(Database.OtherCompanyId, true, Ct);
            computers = await queries.GetClassificationAsync(classId, Ct);
        });

        Assert.Equal(11, groups.Count);
        Assert.Contains(groups, g => g.Code == "IT");
        Assert.DoesNotContain(groups, g => other.Any(o => o.Id == g.Id));
        Assert.NotNull(computers);
        Assert.Equal(2m, computers.MinLifeYears);
        Assert.Equal(4m, computers.MaxLifeYears);
        Assert.Equal(2, computers.FiscalCategory);
        Assert.True(computers.IsSelectable);
    }

    private AssetClassificationRequestDto Request(decimal value, int groupId) =>
        new(Database.CompanyId, Today, 1, null, value, 1m, null, groupId);
}
