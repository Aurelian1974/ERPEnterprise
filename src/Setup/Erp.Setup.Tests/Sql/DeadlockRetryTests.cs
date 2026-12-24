using System.Reflection;
using Erp.Setup.Sql;
using Erp.Setup.Sql.Database;
using Microsoft.Data.SqlClient;

namespace Erp.Setup.Tests.Sql;

/// <summary>Reincercarea la deadlock a setarilor bazei (08, 5.6; R191, R199).</summary>
public sealed class DeadlockRetryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>SqlException nu are constructor public; se construieste cu numerele de eroare date, in ordinea lor.</summary>
    private static SqlSetupException SqlFailure(params int[] numbers)
    {
        const BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        var errors = (SqlErrorCollection)Activator.CreateInstance(typeof(SqlErrorCollection), nonPublic: true)!;
        var add = typeof(SqlErrorCollection).GetMethod("Add", any, [typeof(SqlError)])!;
        var constructor = typeof(SqlError).GetConstructors(any).OrderBy(c => c.GetParameters().Length).First();
        foreach (var number in numbers)
        {
            var arguments = constructor.GetParameters().Select(p => p.Name switch
            {
                "infoNumber" => number,
                _ when p.ParameterType == typeof(string) => "test",
                _ => p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null,
            }).ToArray();
            add.Invoke(errors, [constructor.Invoke(arguments)]);
        }

        var create = typeof(SqlException).GetMethod("CreateException", any, [typeof(SqlErrorCollection), typeof(string)])!;
        return new SqlSetupException("test", inner: (SqlException)create.Invoke(null, [errors, "16.0"])!);
    }

    private static async Task<(int Calls, List<(int Attempt, double Seconds)> Retries, List<double> Waited, Exception? Error)> RunAsync(Func<int, Exception?> outcome)
    {
        var calls = 0;
        var retries = new List<(int Attempt, double Seconds)>();
        var time = new ImmediateTime();
        var error = await Record.ExceptionAsync(() => DeadlockRetry.RunAsync(
            () => outcome(++calls) is { } failure ? Task.FromException(failure) : Task.CompletedTask,
            (attempt, delay) => retries.Add((attempt, delay.TotalSeconds)), time, Ct));
        return (calls, retries, time.Waited, error);
    }

    [Theory]
    [InlineData(1205)]
    [InlineData(1205, 5069)]
    [InlineData(5069, 1205)]
    public async Task A_deadlock_anywhere_in_the_error_list_is_retried(params int[] numbers)
    {
        var (calls, retries, waited, error) = await RunAsync(call => call == 1 ? SqlFailure(numbers) : null);

        Assert.Null(error);
        Assert.Equal(2, calls);
        Assert.Equal([(1, 1d)], retries);
        Assert.Equal([1d], waited);
    }

    [Fact]
    public async Task A_deadlock_at_every_attempt_fails_after_the_last_one()
    {
        var (calls, retries, waited, error) = await RunAsync(_ => SqlFailure(1205, 5069));

        Assert.IsType<SqlSetupException>(error);
        Assert.Equal(DeadlockRetry.MaxAttempts, calls);
        Assert.Equal([(1, 1d), (2, 2d), (3, 4d), (4, 8d)], retries);
        Assert.Equal([1d, 2d, 4d, 8d], waited);
    }

    [Fact]
    public async Task Another_error_stops_at_once()
    {
        var (calls, retries, waited, error) = await RunAsync(_ => SqlFailure(5061, 5069));

        Assert.IsType<SqlSetupException>(error);
        Assert.Equal(1, calls);
        Assert.Empty(retries);
        Assert.Empty(waited);
    }

    /// <summary>Pauzele se incheie imediat, dar duratele cerute se retin.</summary>
    private sealed class ImmediateTime : TimeProvider
    {
        public List<double> Waited { get; } = [];

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Waited.Add(dueTime.TotalSeconds);
            return base.CreateTimer(callback, state, TimeSpan.Zero, period);
        }
    }
}
