using System.Data;
using System.Data.Common;
using Erp.Core.Contracts;
using Erp.Data;

namespace Erp.Core.Tests.Data;

/// <summary>Ajutoarele comune Dapper din Erp.Data (NET-07, NET-08), fara baza: forma comenzii si a tabelului trimis.</summary>
public sealed class DataHelpersTests
{
    [Fact]
    [Trait("Regula", "NET-07")]
    public void Proc_uses_the_current_transaction_the_procedure_type_and_the_cancellation()
    {
        using var cts = new CancellationTokenSource();
        var transaction = new FakeTransaction();
        var parameters = new { CompanyId = 1 };

        var command = new FakeSession(transaction).Proc("inv.usp_Depot_Save", parameters, cts.Token);

        Assert.Equal("inv.usp_Depot_Save", command.CommandText);
        Assert.Equal(CommandType.StoredProcedure, command.CommandType);
        Assert.Same(transaction, command.Transaction);
        Assert.Same(parameters, command.Parameters);
        Assert.Equal(cts.Token, command.CancellationToken);
        Assert.Null(command.CommandTimeout);
    }

    [Fact]
    [Trait("Regula", "NET-07")]
    public void Sql_is_a_text_command_on_the_current_transaction_with_an_optional_timeout()
    {
        var transaction = new FakeTransaction();

        var command = new FakeSession(transaction).Sql("SELECT 1;", null, CancellationToken.None, commandTimeout: 300);

        Assert.Equal(CommandType.Text, command.CommandType);
        Assert.Same(transaction, command.Transaction);
        Assert.Equal(300, command.CommandTimeout);
    }

    [Fact]
    [Trait("Regula", "NET-07")]
    public void Without_a_transaction_the_command_runs_outside_one()
    {
        var command = new FakeSession(null).Proc("inv.usp_Depot_List", null, CancellationToken.None);

        Assert.Null(command.Transaction);
    }

    [Fact]
    [Trait("Regula", "NET-07")]
    public void The_static_forms_use_the_transaction_given_by_background_code()
    {
        var transaction = new FakeTransaction();

        var proc = DbCommands.Proc("core.usp_Outbox_Complete", null, transaction, CancellationToken.None, commandTimeout: 120);
        var sql = DbCommands.Sql("SELECT 1;", null, null, CancellationToken.None);

        Assert.Equal(CommandType.StoredProcedure, proc.CommandType);
        Assert.Same(transaction, proc.Transaction);
        Assert.Equal(120, proc.CommandTimeout);
        Assert.Equal(CommandType.Text, sql.CommandType);
        Assert.Null(sql.Transaction);
    }

    [Fact]
    [Trait("Regula", "NET-08")]
    public void Create_keeps_the_column_order_and_maps_nullable_types_to_their_base_type()
    {
        using var table = Tvp.Create(("RowNo", typeof(int)), ("LotId", typeof(int?)), ("Code", typeof(string)));

        Assert.Equal(["RowNo", "LotId", "Code"], table.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
        Assert.Equal(typeof(int), table.Columns["LotId"]!.DataType);
    }

    [Fact]
    [Trait("Regula", "NET-08")]
    public void AddRow_sends_null_as_db_null_and_refuses_a_row_of_another_width()
    {
        using var table = Tvp.Create(("RowNo", typeof(int)), ("LotId", typeof(int)), ("Code", typeof(string)));

        table.AddRow(1, null, "A");

        Assert.Equal(DBNull.Value, table.Rows[0]["LotId"]);
        Assert.Equal("A", table.Rows[0]["Code"]);
        Assert.Throws<ArgumentException>(() => table.AddRow(2, 3));
    }

    [Fact]
    [Trait("Regula", "NET-08")]
    public void AddRow_sends_a_day_as_midnight_in_a_date_time_column_and_keeps_it_in_a_date_only_column()
    {
        var day = new DateOnly(2026, 12, 21);
        using var table = Tvp.Create(("Moment", typeof(DateTime?)), ("Day", typeof(DateOnly)));

        table.AddRow(day, day);

        Assert.Equal(new DateTime(2026, 12, 21, 0, 0, 0, DateTimeKind.Unspecified), table.Rows[0]["Moment"]);
        Assert.Equal(day, table.Rows[0]["Day"]);
    }

    [Fact]
    [Trait("Regula", "NET-08")]
    public void An_id_list_has_one_id_column_without_duplicates()
    {
        using var ints = Tvp.IdTable(new[] { 3, 1, 3 });
        using var longs = Tvp.IdTable(new[] { 5L, 5L });

        Assert.Equal("Id", ints.Columns[0].ColumnName);
        Assert.Equal(typeof(int), ints.Columns[0].DataType);
        Assert.Equal([3, 1], ints.Rows.Cast<DataRow>().Select(r => (int)r["Id"]));
        Assert.Equal(typeof(long), longs.Columns[0].DataType);
        Assert.Single(longs.Rows.Cast<DataRow>());
    }

    [Fact]
    [Trait("Regula", "NET-08")]
    public void Create_refuses_a_type_without_columns() => Assert.Throws<ArgumentException>(() => Tvp.Create());

    private sealed class FakeSession(DbTransaction? transaction) : IDbSession
    {
        public DbConnection Connection => throw new NotSupportedException();

        public DbTransaction? Transaction => transaction;
    }

    private sealed class FakeTransaction : DbTransaction
    {
        public override IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;

        protected override DbConnection? DbConnection => null;

        public override void Commit()
        {
        }

        public override void Rollback()
        {
        }
    }
}
