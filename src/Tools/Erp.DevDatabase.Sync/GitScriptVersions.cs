using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using Serilog;

namespace Erp.DevDatabase.Sync;

/// <summary>
/// Versiunea scripturilor din istoricul Git, cu aceeasi regula ca build/KitBuilder.psm1 (Get-KitScriptVersions, 08 5.9):
/// de cate ori s-a schimbat fisierul (git log --follow), plus 1 daca are modificari necomise. Asa, o procedura modificata
/// local are deja versiunea pe care o va avea dupa commit. Fara Git, scripturile primesc versiunea 0, cu avertisment.
/// </summary>
public static class GitScriptVersions
{
    public static IReadOnlyDictionary<string, int> Compute(string repoRoot, IEnumerable<RepositoryScript> scripts, ILogger log)
    {
        // Un depozit fara niciun commit nu are istoric: git log ar esua, deci toate fisierele au 0 commit-uri.
        var hasCommits = Git(repoRoot, log: null, "rev-parse", "--verify", "-q", "HEAD") is not null;
        // Starea tuturor fisierelor intr-o singura comanda; istoricul cere --follow, care merge numai pe cate un fisier, deci comenzile ruleaza in paralel.
        if (Git(repoRoot, log, "status", "--porcelain", "-z", "--untracked-files=all", "--", "*.sql") is not { } status)
        {
            return new Dictionary<string, int>(StringComparer.Ordinal);
        }

        // Cu -z, o intrare e „XY cale”; la redenumire urmeaza calea veche, fara stare.
        var pending = status.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(entry => entry.Length > 3 && entry[2] == ' ' ? entry[3..] : entry)
            .ToHashSet(StringComparer.Ordinal);
        var versions = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        var result = Parallel.ForEach(scripts, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, (script, state) =>
        {
            var path = Path.GetRelativePath(repoRoot, script.SourcePath).Replace('\\', '/');
            if ((hasCommits ? Git(repoRoot, log, "log", "--follow", "--format=%H", "--", path) : string.Empty) is not { } commits)
            {
                state.Stop();
                return;
            }

            versions[script.JournalName] = Lines(commits) + (pending.Contains(path) ? 1 : 0);
        });

        return result.IsCompleted ? versions : new Dictionary<string, int>(StringComparer.Ordinal);
    }

    private static int Lines(string output) => output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;

    /// <param name="log">Null cand un cod de iesire nenul e un raspuns asteptat (rev-parse fara commit-uri), nu o problema.</param>
    private static string? Git(string repoRoot, ILogger? log, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = repoRoot, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(start)!;
            // Cele doua fluxuri se citesc deodata: altfel multe avertismente umplu stderr, iar Git si citirea se asteapta una pe alta.
            process.ErrorDataReceived += static (_, _) => { };
            process.BeginErrorReadLine();
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode == 0)
            {
                return output;
            }

            log?.Warning("Git a întors codul {ExitCode}; versiunile scripturilor rămân 0 la această sincronizare.", process.ExitCode);
            return null;
        }
        catch (Win32Exception)
        {
            log?.Warning("Git nu este disponibil; versiunile scripturilor rămân 0 la această sincronizare.");
            return null;
        }
    }
}
