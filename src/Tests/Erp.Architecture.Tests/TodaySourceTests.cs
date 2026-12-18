using System.Text.RegularExpressions;

namespace Erp.Architecture.Tests;

/// <summary>
/// NET-29: ziua de lucru vine din <c>RomaniaTime</c>, nu din data UTC si nici din ora serverului. Analizorul de API-uri interzise prinde
/// numai cautarea fusului orar; aici se citesc sursele si se refuza tiparele care scot o zi direct din ceas.
/// </summary>
public sealed partial class TodaySourceTests
{
    // Exceptiile din regula: ajutorul insusi si licenta (comuna cu installer-ul si generatorul, compara cu data locala a serverului).
    private static readonly string[] Allowed =
    [
        "src/Modules/Core/Erp.Core.Contracts/RomaniaTime.cs",
        "src/Modules/Core/Erp.Core.Infrastructure/Licensing/LicenseInfo.cs",
        "src/Modules/Core/Erp.Core.Infrastructure/Licensing/LicenseRefresher.cs",
        "src/Shared/Erp.Licensing/LicenseReader.cs",
        "src/Tools/Erp.LicenseGen.Core/GeneratorViewModel.cs",
        // Fisierul acesta, cu exemplele lui.
        "src/Tests/Erp.Architecture.Tests/TodaySourceTests.cs",
    ];

    // O zi scoasa din ceas: DateOnly.FromDateTime(...) peste ceasul UTC sau local, in aceeasi instructiune; .Date pe ceas.
    // Nu prinde: ziua scoasa printr-o variabila intermediara, .Year sau ToString("yyyy-MM-dd") pe ceas (raman la revizuire).
    [GeneratedRegex(@"DateOnly\.FromDateTime\((?:[^;](?!DateOnly\.FromDateTime\())*?(?:UtcNow|GetLocalNow|DateTime\.Now\b|DateTime\.Today\b)|Get(?:Utc|Local)Now\(\)\.(?:UtcDateTime\.|DateTime\.|LocalDateTime\.)?Date\b|DateTime\.(?:UtcNow|Now)\.Date\b",
        RegexOptions.CultureInvariant)]
    private static partial Regex ClockDay();

    internal static bool TakesTheDayFromTheClock(string source) => ClockDay().IsMatch(source);

    // In SQL: o zi scoasa din ceasul UTC sau din ora serverului. Ziua Romaniei se calculeaza cu SYSDATETIMEOFFSET() AT TIME ZONE;
    // momentele (ModifiedAt = SYSUTCDATETIME()) raman. Nu prinde: conversia implicita (DECLARE @d date = SYSUTCDATETIME()),
    // DATEADD peste ceas si SQL-ul scris in fisierele .cs (raman la revizuire).
    [GeneratedRegex(@"(?:CAST|CONVERT|YEAR|MONTH|DAY)\s*\(\s*(?:date\s*,\s*)?(?:SYSUTCDATETIME|GETUTCDATE|GETDATE|SYSDATETIME)\s*\(\s*\)",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SqlClockDay();

    internal static bool SqlTakesTheDayFromTheClock(string script) => SqlClockDay().IsMatch(script);

    [Theory]
    [Trait("Regula", "NET-29")]
    [InlineData("DECLARE @Today date = CAST(SYSUTCDATETIME() AS date);", true)]
    [InlineData("WHERE ValidTo >= CAST(GETDATE() AS date)", true)]
    [InlineData("IF @ValidTo < CONVERT(date, SYSDATETIME())", true)]
    [InlineData("SET @D = cast( getutcdate() as date)", true)]
    [InlineData("DECLARE @Year smallint = YEAR(SYSDATETIME());", true)]
    [InlineData("DECLARE @Year smallint = YEAR(CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date));", false)]
    [InlineData("DECLARE @Today date = CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date);", false)]
    [InlineData("SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId", false)]
    [InlineData("WHERE CAST(c.ReferenceAt AS date) = @Date", false)]
    public void A_day_taken_from_the_clock_in_sql_is_found(string script, bool expected) => Assert.Equal(expected, SqlTakesTheDayFromTheClock(script));

    [Fact]
    [Trait("Regula", "NET-29")]
    public void Sql_programmability_takes_today_from_the_romanian_day()
    {
        var root = RepositoryRoot();
        var offenders = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.sql", SearchOption.AllDirectories)
            .Select(path => (Path: path, Relative: Path.GetRelativePath(root, path).Replace('\\', '/')))
            // Migrarile si seed-urile livrate nu se editeaza (MIG-02); regula priveste obiectele recreate la fiecare versiune.
            .Where(f => f.Relative.Contains("/Database/Programmability/", StringComparison.Ordinal))
            .Where(f => SqlTakesTheDayFromTheClock(File.ReadAllText(f.Path)))
            .Select(f => f.Relative)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(offenders.Count == 0, "NET-29: in SQL ziua de lucru e ziua Romaniei (SYSDATETIMEOFFSET() AT TIME ZONE), nu ceasul UTC sau al serverului: "
            + string.Join(", ", offenders));
    }

    [Theory]
    [Trait("Regula", "NET-29")]
    [InlineData("var today = DateOnly.FromDateTime(DateTime.UtcNow);")]
    [InlineData("var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);")]
    [InlineData("var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);")]
    [InlineData("var today = DateOnly.FromDateTime(DateTime.Now);")]
    [InlineData("var d = DateOnly.FromDateTime(DateTime.Today);")]
    [InlineData("var d = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(2));")]
    [InlineData("var d = DateOnly.FromDateTime(\n    TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone));")]
    [InlineData("var d = clock.GetUtcNow().Date;")]
    [InlineData("var d = clock.GetUtcNow().UtcDateTime.Date;")]
    [InlineData("Assert.Equal(DateTime.UtcNow.Date, value);")]
    public void A_day_taken_from_the_clock_is_found(string source) => Assert.True(TakesTheDayFromTheClock(source));

    [Theory]
    [Trait("Regula", "NET-29")]
    [InlineData("var today = RomaniaTime.Today(time);")]
    [InlineData("var date = DateOnly.FromDateTime(row.ValidFrom);")]
    [InlineData("var sentAt = time.GetUtcNow().UtcDateTime;")]
    [InlineData("var date = DateOnly.FromDateTime(row.ValidFrom); var at = time.GetUtcNow().UtcDateTime;")]
    [InlineData("var today = DateOnly.FromDateTime(RomaniaTime.Now(time));")]
    public void The_common_helper_stored_dates_and_moments_are_allowed(string source) => Assert.False(TakesTheDayFromTheClock(source));

    [Fact]
    [Trait("Regula", "NET-29")]
    public void Today_comes_from_RomaniaTime_not_from_the_utc_or_server_date()
    {
        var root = RepositoryRoot();
        var offenders = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Select(path => (Path: path, Relative: Path.GetRelativePath(root, path).Replace('\\', '/')))
            .Where(f => !f.Relative.Split('/').Any(part => part is "bin" or "obj" or "node_modules"))
            .Where(f => !Allowed.Contains(f.Relative, StringComparer.Ordinal))
            .Where(f => TakesTheDayFromTheClock(File.ReadAllText(f.Path)))
            .Select(f => f.Relative)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(offenders.Count == 0, "NET-29: ziua de lucru vine din RomaniaTime.Today, nu din ceas: " + string.Join(", ", offenders));
    }

    [Fact]
    [Trait("Regula", "NET-29")]
    public void Sql_programmability_uses_one_time_zone_name_for_romania()
    {
        var root = RepositoryRoot();
        var offenders = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.sql", SearchOption.AllDirectories)
            .Select(path => (Path: path, Relative: Path.GetRelativePath(root, path).Replace('\\', '/')))
            .Where(f => f.Relative.Contains("/Database/Programmability/", StringComparison.Ordinal))
            // „E. Europe Standard Time” e fusul Chisinaului: acelasi decalaj, alta ora de trecere la ora de vara.
            .Where(f => File.ReadAllText(f.Path).Contains("E. Europe Standard Time", StringComparison.OrdinalIgnoreCase))
            .Select(f => f.Relative)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(offenders.Count == 0, "NET-29: in SQL fusul Romaniei e „GTB Standard Time”: " + string.Join(", ", offenders));
    }

    internal static string RepositoryRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Erp.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException("Radacina depozitului (Erp.slnx) nu a fost gasita pornind de la " + AppContext.BaseDirectory);
    }
}
