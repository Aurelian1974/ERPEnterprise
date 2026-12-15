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
        // Ziua UTC a serverului SQL, pentru testele procedurilor care inca o folosesc (R85); si fisierul acesta, cu exemplele lui.
        "src/Tests/Erp.Testing.Sql/SqlServerDay.cs",
        "src/Tests/Erp.Architecture.Tests/TodaySourceTests.cs",
    ];

    // O zi scoasa din ceas: DateOnly.FromDateTime(...) peste ceasul UTC sau local, in aceeasi instructiune; .Date pe ceas.
    // Nu prinde: ziua scoasa printr-o variabila intermediara, .Year sau ToString("yyyy-MM-dd") pe ceas (raman la revizuire).
    [GeneratedRegex(@"DateOnly\.FromDateTime\((?:[^;](?!DateOnly\.FromDateTime\())*?(?:UtcNow|GetLocalNow|DateTime\.Now\b|DateTime\.Today\b)|Get(?:Utc|Local)Now\(\)\.(?:UtcDateTime\.|DateTime\.|LocalDateTime\.)?Date\b|DateTime\.(?:UtcNow|Now)\.Date\b",
        RegexOptions.CultureInvariant)]
    private static partial Regex ClockDay();

    internal static bool TakesTheDayFromTheClock(string source) => ClockDay().IsMatch(source);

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

    private static string RepositoryRoot()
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
