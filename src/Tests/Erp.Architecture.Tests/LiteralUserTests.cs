using System.Text.RegularExpressions;

namespace Erp.Architecture.Tests;

/// <summary>
/// NET-23: utilizatorul vine din <c>ICurrentContext</c> sau din eveniment, iar unde nu exista context, din <c>SystemUser.Id</c> (Nucleu), constanta
/// utilizatorului „system”. Se citesc sursele si se refuza valorile literale.
/// </summary>
public sealed partial class LiteralUserTests
{
    // Exceptie: installer-ul nu are referinta la Nucleu si scrie licenta inainte de primul utilizator, deci isi tine constanta lui.
    private static readonly string[] Allowed =
        ["src/Modules/Core/Erp.Core.Contracts/SystemUser.cs", "src/Setup/Erp.Setup.Sql/Licensing/LicenseInstaller.cs"];

    // Exceptie: procedurile installer-ului ruleaza inaintea oricarui utilizator autentificat, in numele utilizatorului „system”.
    private static bool IsInstallerProcedure(string path) =>
        path.EndsWith("_EmergencyReset.sql", StringComparison.Ordinal) || path.EndsWith("/core.usp_User_CreateInitialAdmin.sql", StringComparison.Ordinal);

    // UserId = 1, CreatedBy: 1, „== 0 ? 1 :”, „?? 1” dupa un utilizator, o constanta proprie si 1 dat ca argument langa campul evenimentului.
    // Nu prinde: 1 dat ca argument pozitional in alt loc (ramane la revizuire).
    [GeneratedRegex(@"\b\w*(?:UserId|CreatedBy|ModifiedBy|MergedBy)\s*(?:=|:)\s*1\b|\bUserId\s*(?:==|>)\s*0\s*\?[^;]*?\b1\b|\b(?:UserId|CreatedBy|ModifiedBy|MergedBy)\s*\?\?\s*1\b|\bSystemUserId\b|\bevt\.\w+,\s*1,\s*ct\b",
        RegexOptions.CultureInvariant)]
    private static partial Regex LiteralUser();

    // In SQL: coloana de autor primita literal si autorul din audit, a doua coloana a lui core.AuditEntry (joburile dau @UserId).
    // Nu prinde: 1 dat pozitional in INSERT-ul altui tabel (ramane la revizuire).
    [GeneratedRegex(@"\b(?:CreatedBy|ModifiedBy)\s*=\s*1\b|\bcore\.AuditEntry\s*\([^)]*\)\s*(?:SELECT|VALUES\s*\()[^,]+,\s*1\s*,", RegexOptions.CultureInvariant)]
    private static partial Regex SqlLiteralUser();

    internal static bool HasLiteralUser(string source) => LiteralUser().IsMatch(source);

    [Theory]
    [Trait("Regula", "NET-23")]
    [InlineData("new { y.CompanyId, UserId = 1 }", true)]
    [InlineData("public const int SystemUserId = 1;", true)]
    [InlineData("UserId = context.UserId == 0 ? 1 : context.UserId,", true)]
    [InlineData("UserId = evt.MergedBy ?? 1", true)]
    [InlineData("return settings.EnsureAsync(evt.CompanyId, 1, ct);", true)]
    [InlineData("UserId = context.UserId > 0 ? context.UserId : 1,", true)]
    [InlineData("return settings.EnsureAsync(evt.CompanyId, context.UserId, ct);", false)]
    [InlineData("new { Today = today, UserId = SystemUser.Id }", false)]
    [InlineData("UserId = 12, Level = 1", false)]
    public void A_literal_user_is_found(string source, bool expected) => Assert.Equal(expected, HasLiteralUser(source));

    [Theory]
    [Trait("Regula", "NET-23")]
    [InlineData("SET IsActive = 0, ModifiedAt = @Now, ModifiedBy = 1", true)]
    [InlineData("INSERT INTO core.AuditEntry (OccurredAt, UserId, CompanyId)\n    SELECT @Now, 1, NULL", true)]
    [InlineData("INSERT INTO core.AuditEntry (OccurredAt, UserId, CompanyId)\n    VALUES (SYSUTCDATETIME(), 1, NULL)", true)]
    [InlineData("INSERT INTO core.AuditEntry (OccurredAt, UserId, CompanyId)\n    SELECT @Now, @UserId, NULL", false)]
    [InlineData("SET ModifiedBy = @UserId, Level = 1", false)]
    public void A_literal_author_is_found_in_sql(string source, bool expected) => Assert.Equal(expected, SqlLiteralUser().IsMatch(source));

    [Fact]
    [Trait("Regula", "NET-23")]
    public void The_user_comes_from_the_context_or_from_the_single_system_constant()
    {
        var root = TodaySourceTests.RepositoryRoot();
        var files = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.*", SearchOption.AllDirectories)
            .Select(path => (Path: path, Relative: Path.GetRelativePath(root, path).Replace('\\', '/')))
            .Where(f => !f.Relative.Contains("/obj/", StringComparison.Ordinal) && !f.Relative.Contains("/bin/", StringComparison.Ordinal)
                && !f.Relative.Contains("/node_modules/", StringComparison.Ordinal) && !f.Relative.Contains("Tests/", StringComparison.Ordinal))
            .ToList();
        var offenders = files.Where(f => f.Relative.EndsWith(".cs", StringComparison.Ordinal) && !Allowed.Contains(f.Relative, StringComparer.Ordinal)
                && HasLiteralUser(File.ReadAllText(f.Path)))
            .Concat(files.Where(f => f.Relative.Contains("/Database/Programmability/", StringComparison.Ordinal) && !IsInstallerProcedure(f.Relative)
                && SqlLiteralUser().IsMatch(File.ReadAllText(f.Path))))
            .Select(f => f.Relative)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(offenders.Count == 0, "NET-23: utilizatorul vine din ICurrentContext, din eveniment sau, fara context, din SystemUser.Id: " + string.Join(", ", offenders));
    }
}
