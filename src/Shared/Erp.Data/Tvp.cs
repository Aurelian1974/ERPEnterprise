using System.Data;
using Dapper;

namespace Erp.Data;

/// <summary>
/// Parametrii de tip tabel (NET-08, SP-07), construiti intr-un singur loc. Coloanele se dau in ordinea din <c>CREATE TYPE</c>;
/// tabelul se trimite cu <c>AsTableValuedParameter("schema.Tip")</c>.
/// </summary>
public static class Tvp
{
    /// <summary>Tabelul gol cu coloanele tipului, de exemplu <c>Tvp.Create(("RowNo", typeof(int)), ("Qty", typeof(decimal)))</c>.</summary>
    public static DataTable Create(params (string Name, Type Type)[] columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        if (columns.Length == 0)
        {
            throw new ArgumentException("Tipul tabel cere cel puțin o coloană.", nameof(columns));
        }

        var table = new DataTable();
        foreach (var (name, type) in columns)
        {
            table.Columns.Add(name, Nullable.GetUnderlyingType(type) ?? type);
        }

        return table;
    }

    /// <summary>Adauga un rand cu valorile in ordinea coloanelor; <c>null</c> se trimite ca <see cref="DBNull"/>, iar un <see cref="DateOnly"/> intr-o coloana <see cref="DateTime"/> ca miezul noptii.</summary>
    public static DataTable AddRow(this DataTable table, params object?[] values)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(values);
        if (values.Length != table.Columns.Count)
        {
            throw new ArgumentException($"Rândul are {values.Length} valori, tipul tabel are {table.Columns.Count} coloane.", nameof(values));
        }

        var row = new object[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            // O zi (DateOnly) intr-o coloana DateTime pleaca la miezul noptii, ca ToDateTime(TimeOnly.MinValue) scris de mana.
            row[i] = values[i] is DateOnly day && table.Columns[i].DataType == typeof(DateTime)
                ? day.ToDateTime(TimeOnly.MinValue)
                : values[i] ?? DBNull.Value;
        }

        table.Rows.Add(row);
        return table;
    }

    /// <summary>
    /// O lista de identificatori <c>int</c> pentru un tip cu o singura coloana <c>Id int NOT NULL PRIMARY KEY</c> (<c>core.IdList</c>,
    /// <c>inv.IdList</c>...). Dublurile se elimina: cheia primara a tipului ar refuza lista.
    /// </summary>
    public static SqlMapper.ICustomQueryParameter Ids(IEnumerable<int> ids, string typeName) =>
        IdTable(ids).AsTableValuedParameter(typeName);

    /// <summary>La fel, pentru tipurile cu <c>Id bigint NOT NULL PRIMARY KEY</c> (<c>core.BigIdList</c>, <c>fa.AssetIdList</c>...).</summary>
    public static SqlMapper.ICustomQueryParameter Ids(IEnumerable<long> ids, string typeName) =>
        IdTable(ids).AsTableValuedParameter(typeName);

    /// <summary>Tabelul listei de identificatori, fara dubluri; public pentru teste.</summary>
    public static DataTable IdTable<T>(IEnumerable<T> ids)
        where T : struct
    {
        ArgumentNullException.ThrowIfNull(ids);
        var table = Create(("Id", typeof(T)));
        foreach (var id in ids.Distinct())
        {
            table.Rows.Add(id);
        }

        return table;
    }
}
