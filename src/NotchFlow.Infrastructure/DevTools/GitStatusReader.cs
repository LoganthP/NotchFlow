using System.Diagnostics;
using System.Globalization;

namespace NotchFlow.Infrastructure.DevTools;

public sealed record GitRepoStatus(string Path, string Name, bool Available, string? Branch, int Ahead, int Behind, int Staged, int Modified, int Untracked, int Conflicts, string? Error)
{
    public int Uncommitted => Staged + Modified + Untracked + Conflicts;
}

public sealed record GitReport(DateTimeOffset Timestamp, IReadOnlyList<GitRepoStatus> Repositories);

/// <summary>
/// Reads branch and working-tree status for repositories the user listed, by running
/// <c>git status --porcelain=v2 --branch</c> with fixed arguments. It never scans the disk for repositories.
/// </summary>
public static class GitStatusReader
{
    public static async Task<GitReport> ReadAsync(IReadOnlyList<string> repositories, CancellationToken ct)
    {
        var results = new List<GitRepoStatus>(repositories.Count);
        foreach (var repo in repositories)
        {
            results.Add(await ReadOneAsync(repo, ct).ConfigureAwait(false));
        }
        return new GitReport(DateTimeOffset.UtcNow, results);
    }

    public static async Task<GitRepoStatus> ReadOneAsync(string path, CancellationToken ct)
    {
        var name = System.IO.Path.GetFileName(path.TrimEnd('\\', '/'));
        if (!Directory.Exists(path) || !(Directory.Exists(System.IO.Path.Combine(path, ".git")) || File.Exists(System.IO.Path.Combine(path, ".git"))))
        {
            return new GitRepoStatus(path, name, false, null, 0, 0, 0, 0, 0, 0, "Not a git repository");
        }

        var psi = new ProcessStartInfo("git")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-C");
        psi.ArgumentList.Add(path);
        psi.ArgumentList.Add("--no-optional-locks"); // never take the index lock or rewrite files
        psi.ArgumentList.Add("status");
        psi.ArgumentList.Add("--porcelain=v2");
        psi.ArgumentList.Add("--branch");

        try
        {
            using var p = Process.Start(psi) ?? throw new InvalidOperationException("git could not start.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            var output = await p.StandardOutput.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
            await p.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            if (p.ExitCode != 0)
            {
                return new GitRepoStatus(path, name, false, null, 0, 0, 0, 0, 0, 0, "git status failed");
            }
            return Parse(path, name, output);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return new GitRepoStatus(path, name, false, null, 0, 0, 0, 0, 0, 0, "git is not installed or not on PATH");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new GitRepoStatus(path, name, false, null, 0, 0, 0, 0, 0, 0, "git status timed out");
        }
    }

    public static GitRepoStatus Parse(string path, string name, string porcelain)
    {
        string? branch = null;
        int ahead = 0, behind = 0, staged = 0, modified = 0, untracked = 0, conflicts = 0;
        foreach (var raw in porcelain.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("# branch.head ", StringComparison.Ordinal))
            {
                branch = line["# branch.head ".Length..];
                if (branch == "(detached)") branch = "detached HEAD";
            }
            else if (line.StartsWith("# branch.ab ", StringComparison.Ordinal))
            {
                var parts = line["# branch.ab ".Length..].Split(' ');
                if (parts.Length == 2)
                {
                    _ = int.TryParse(parts[0].TrimStart('+'), NumberStyles.Integer, CultureInfo.InvariantCulture, out ahead);
                    _ = int.TryParse(parts[1].TrimStart('-'), NumberStyles.Integer, CultureInfo.InvariantCulture, out behind);
                }
            }
            else if (line.StartsWith("1 ", StringComparison.Ordinal) || line.StartsWith("2 ", StringComparison.Ordinal))
            {
                // "1 XY ..." X = staged state, Y = worktree state; '.' means unchanged.
                var xy = line.Length > 3 ? line.Substring(2, 2) : "..";
                if (xy[0] != '.') staged++;
                if (xy[1] != '.') modified++;
            }
            else if (line.StartsWith("u ", StringComparison.Ordinal))
            {
                conflicts++;
            }
            else if (line.StartsWith("? ", StringComparison.Ordinal))
            {
                untracked++;
            }
        }
        return new GitRepoStatus(path, name, true, branch, ahead, behind, staged, modified, untracked, conflicts, null);
    }
}
