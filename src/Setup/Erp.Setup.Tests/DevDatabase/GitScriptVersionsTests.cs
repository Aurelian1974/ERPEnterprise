using System.Diagnostics;
using Erp.DevDatabase.Sync;
using Erp.Setup.Sql.Database;
using Serilog;

namespace Erp.Setup.Tests.DevDatabase;

/// <summary>
/// Versiunea din Git in baza de dezvoltare: aceeasi regula ca Get-KitScriptVersions din build/KitBuilder.psm1 (testata cu
/// Pester), ca o procedura sa aiba acelasi numar in ERP_DEV si la client.
/// </summary>
public sealed class GitScriptVersionsTests : IDisposable
{
    private const string Procedure = "src/Modules/Core/Erp.Core.Infrastructure/Database/Programmability/Procedures/core.usp_Add_Orice.sql";

    private readonly string repo = Path.Combine(Path.GetTempPath(), "erp-git-versions-" + Guid.NewGuid().ToString("N"));

    public GitScriptVersionsTests()
    {
        Directory.CreateDirectory(repo);
        Git("init", "-q");
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(repo, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(repo, recursive: true);
    }

    private void Git(params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = repo, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        process.OutputDataReceived += static (_, _) => { };
        process.BeginOutputReadLine();
        var errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, errors);
    }

    private void Commit(string message)
    {
        Git("add", "-A");
        Git("-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", message);
    }

    private void Write(string content)
    {
        var path = Path.Combine(repo, Procedure);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private int Version()
    {
        var script = new RepositoryScript(ScriptKind.Programmability, "core/Procedures/core.usp_Add_Orice.sql",
            "programmability/core/Procedures/core.usp_Add_Orice.sql", Path.Combine(repo, Procedure));
        return GitScriptVersions.Compute(repo, [script], new LoggerConfiguration().CreateLogger())[script.JournalName];
    }

    [Fact]
    public void Adding_is_version_1_and_each_committed_change_adds_one()
    {
        Write("CREATE OR ALTER PROCEDURE core.usp_Add_Orice AS SELECT 1;");
        Commit("adaug");
        Assert.Equal(1, Version());

        Write("CREATE OR ALTER PROCEDURE core.usp_Add_Orice AS SELECT 2;");
        Commit("modific");
        Assert.Equal(2, Version());
    }

    [Fact]
    public void An_uncommitted_change_already_has_the_next_version()
    {
        Write("CREATE OR ALTER PROCEDURE core.usp_Add_Orice AS SELECT 1;");
        Assert.Equal(1, Version());

        Commit("adaug");
        Write("CREATE OR ALTER PROCEDURE core.usp_Add_Orice AS SELECT 2;");
        Assert.Equal(2, Version());
    }

    [Fact]
    public void Many_scripts_get_their_own_version_including_renamed_new_and_changed_ones()
    {
        // Fisierul i are i % 3 + 1 commit-uri; continutul lui nu seamana cu al altuia, ca --follow sa nu-l ia drept copie.
        string Content(int i, int change) => string.Join('\n', Enumerable.Range(0, 20).Select(line => $"-- {i * 7919 + line * 104729}")) + $"\nSELECT {change};";
        string FilePath(string name) => Path.Combine(repo, Path.GetDirectoryName(Procedure)!, name + ".sql");
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath("x"))!);
        for (var change = 0; change < 3; change++)
        {
            for (var i = change; i < 40; i++)
            {
                if (i % 3 >= change)
                {
                    File.WriteAllText(FilePath($"core.usp_{i}"), Content(i, change));
                }
            }

            Commit($"schimbarea {change}");
        }

        var expected = Enumerable.Range(0, 40).ToDictionary(i => $"core.usp_{i}", i => i % 3 + 1);
        // Redenumit si comis: istoricul continua (--follow). Necomise: unul modificat, unul nou, unul redenumit in index.
        Git("mv", FilePath("core.usp_2"), FilePath("core.usp_Redenumit"));
        Commit("redenumesc");
        expected.Remove("core.usp_2");
        expected["core.usp_Redenumit"] = 4;
        File.AppendAllText(FilePath("core.usp_3"), "\n-- schimbat");
        expected["core.usp_3"]++;
        File.WriteAllText(FilePath("core.usp_Nou"), Content(99, 0));
        expected["core.usp_Nou"] = 1;
        Git("mv", FilePath("core.usp_4"), FilePath("core.usp_InIndex"));
        expected.Remove("core.usp_4");
        expected["core.usp_InIndex"] = 1;

        var scripts = expected.Keys.Select(name => new RepositoryScript(ScriptKind.Programmability, name, name, FilePath(name)));
        var versions = GitScriptVersions.Compute(repo, scripts, new LoggerConfiguration().CreateLogger());
        Assert.Equal(expected.OrderBy(v => v.Key, StringComparer.Ordinal), versions.OrderBy(v => v.Key, StringComparer.Ordinal));
    }

    [Fact]
    public void Outside_a_git_repository_there_are_no_versions()
    {
        var outside = Directory.CreateTempSubdirectory("erp-no-git-");
        try
        {
            var script = new RepositoryScript(ScriptKind.Programmability, "a", "a", Path.Combine(outside.FullName, "a.sql"));
            Assert.Empty(GitScriptVersions.Compute(outside.FullName, [script], new LoggerConfiguration().CreateLogger()));
        }
        finally
        {
            outside.Delete(recursive: true);
        }
    }
}
