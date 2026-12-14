using System.Data;
using Dapper;
using Erp.Core.Contracts;

namespace Erp.Inventory.Infrastructure.Items;

/// <summary>
/// Veto-ul Stocurilor la unificarea articolelor (02.01, 5, decizia D6; N5.3): articolul eliminat nu are voie sa aiba stoc sau rezervari
/// in nicio gestiune; mesajul numeste gestiunile de golit intai prin transfer sau inventar.
/// </summary>
public sealed class ItemMergeCheck(IDbSession session) : IMergeCheck
{
    public const string Code = "INV_ITEM_MERGE_HAS_STOCK";

    private const int Shown = 10;

    public async Task<MergeRefusal?> CheckAsync(MergeEntity entity, int keepId, int removeId, CancellationToken ct)
    {
        if (entity != MergeEntity.Item)
        {
            return null;
        }

        var warehouses = (await session.Connection.QueryAsync<(string Code, string Name)>(new CommandDefinition("inv.usp_Item_MergeCheck",
            new { ItemId = removeId }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)).ToList();
        if (warehouses.Count == 0)
        {
            return null;
        }

        var listed = string.Join(", ", warehouses.Take(Shown).Select(w => $"{w.Code} {w.Name}"));
        var more = warehouses.Count > Shown ? $" și încă {warehouses.Count - Shown}" : string.Empty;
        return new MergeRefusal(Code,
            $"Articolul eliminat are stoc sau rezervări în gestiunile: {listed}{more}. Goliți-le întâi prin transfer sau inventar, apoi unificați articolele.");
    }
}
