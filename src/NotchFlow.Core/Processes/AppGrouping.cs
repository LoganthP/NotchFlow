using NotchFlow.Core.Metrics;

namespace NotchFlow.Core.Processes;

public enum AppKind
{
    AiAssistant,
    Editor,
    Terminal,
    Browser,
    Containers,
    Runtime,
    Database,
    DevTool,
    Other,
}

/// <summary>Recognises an application by its executable names (case-insensitive, without ".exe").</summary>
public sealed record AppDefinition(string Id, string Name, AppKind Kind, string Glyph, IReadOnlyList<string> Executables);

public static class AppCatalog
{
    public static IReadOnlyList<AppDefinition> Known { get; } =
    [
        new("claude", "Claude", AppKind.AiAssistant, "\uE99A", ["claude"]),
        new("chatgpt", "ChatGPT", AppKind.AiAssistant, "\uE99A", ["chatgpt"]),
        new("cursor", "Cursor", AppKind.Editor, "\uE943", ["cursor"]),
        new("vscode", "Visual Studio Code", AppKind.Editor, "\uE943", ["code", "code - insiders"]),
        new("visualstudio", "Visual Studio", AppKind.Editor, "\uE943", ["devenv", "servicehub.host.dotnet.x64", "msbuild"]),
        new("jetbrains", "JetBrains IDE", AppKind.Editor, "\uE943", ["idea64", "rider64", "pycharm64", "webstorm64", "goland64", "clion64", "datagrip64", "phpstorm64", "rubymine64"]),
        new("antigravity", "Antigravity", AppKind.Editor, "\uE943", ["antigravity", "antigravity ide"]),
        new("terminal", "Windows Terminal", AppKind.Terminal, "\uE756", ["windowsterminal", "openconsole"]),
        new("powershell", "PowerShell", AppKind.Terminal, "\uE756", ["pwsh", "powershell"]),
        new("cmd", "Command Prompt", AppKind.Terminal, "\uE756", ["cmd"]),
        new("wsl", "WSL", AppKind.Terminal, "\uE756", ["wsl", "wslhost", "wslservice", "vmmem", "vmmemwsl"]),
        new("docker", "Docker Desktop", AppKind.Containers, "\uE7B8", ["docker desktop", "com.docker.backend", "com.docker.build", "dockerd", "docker"]),
        new("chrome", "Google Chrome", AppKind.Browser, "\uE774", ["chrome"]),
        new("edge", "Microsoft Edge", AppKind.Browser, "\uE774", ["msedge", "msedgewebview2"]),
        new("firefox", "Firefox", AppKind.Browser, "\uE774", ["firefox"]),
        new("brave", "Brave", AppKind.Browser, "\uE774", ["brave"]),
        new("githubdesktop", "GitHub Desktop", AppKind.DevTool, "\uE8AD", ["githubdesktop"]),
        new("postman", "Postman", AppKind.DevTool, "\uE968", ["postman"]),
        new("node", "Node.js", AppKind.Runtime, "\uE7C3", ["node"]),
        new("python", "Python", AppKind.Runtime, "\uE7C3", ["python", "pythonw", "python3"]),
        new("java", "Java", AppKind.Runtime, "\uE7C3", ["java", "javaw"]),
        new("dotnet", ".NET", AppKind.Runtime, "\uE7C3", ["dotnet"]),
        new("postgres", "PostgreSQL", AppKind.Database, "\uE1D3", ["postgres", "pg_ctl"]),
        new("mysql", "MySQL", AppKind.Database, "\uE1D3", ["mysqld"]),
        new("redis", "Redis", AppKind.Database, "\uE1D3", ["redis-server"]),
        new("mongodb", "MongoDB", AppKind.Database, "\uE1D3", ["mongod"]),
        new("ollama", "Ollama", AppKind.AiAssistant, "\uE99A", ["ollama", "ollama app"]),
    ];

    private static readonly Dictionary<string, AppDefinition> ByExe = Known
        .SelectMany(d => d.Executables.Select(e => (e, d)))
        .ToDictionary(x => x.e, x => x.d, StringComparer.OrdinalIgnoreCase);

    public static AppDefinition? Match(string processName) => ByExe.GetValueOrDefault(Normalize(processName));

    public static string Normalize(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
}

public sealed record ProcessUsage(int Pid, string Name, double CpuPercent, long PrivateBytes, bool HasWindow);

/// <summary>An application-level card: one app and all its processes.</summary>
public sealed record AppGroup(
    string Id,
    string Name,
    AppKind Kind,
    string Glyph,
    bool IsKnown,
    string? ExecutablePath,
    int ProcessCount,
    double CpuPercent,
    long PrivateBytes,
    bool HasWindow,
    DateTime? StartedAt,
    IReadOnlyList<ProcessUsage> Processes);

public sealed record ProcessReport(DateTimeOffset Timestamp, int ProcessCount, IReadOnlyList<AppGroup> Groups, IReadOnlyList<ProcessUsage> TopByCpu, IReadOnlyList<ProcessUsage> TopByMemory);

/// <summary>
/// Computes per-process CPU from successive cumulative CPU times and groups processes into apps.
/// A process is identified by (pid, start time) so a reused pid never inherits another process's CPU time.
/// The first time a process is seen its CPU is unknown and counted as 0, never guessed.
/// </summary>
public sealed class AppGrouper
{
    private Dictionary<(int Pid, DateTime? Start), TimeSpan> _previous = [];
    private DateTimeOffset? _previousTime;

    /// <param name="normalizeToAllCores">True: 100% = every core busy (Task Manager style). False: 100% = one core.</param>
    public ProcessReport Update(IReadOnlyList<ProcessSample> samples, DateTimeOffset now, int logicalProcessors, bool normalizeToAllCores, ISet<string>? watched = null, bool includeOthers = true, int maxGroups = 12)
    {
        var elapsed = _previousTime is { } t ? (now - t).TotalSeconds : 0;
        var divisor = elapsed * (normalizeToAllCores ? Math.Max(1, logicalProcessors) : 1);
        var next = new Dictionary<(int, DateTime?), TimeSpan>(samples.Count);
        var usages = new List<(ProcessSample Sample, ProcessUsage Usage)>(samples.Count);

        foreach (var s in samples)
        {
            var key = (s.Pid, s.StartTime);
            double cpu = 0;
            if (s.CpuTime is { } cpuTime)
            {
                next[key] = cpuTime;
                if (divisor > 0 && _previous.TryGetValue(key, out var before) && cpuTime >= before)
                {
                    cpu = Math.Clamp((cpuTime - before).TotalSeconds / divisor * 100, 0, normalizeToAllCores ? 100 : 100 * Math.Max(1, logicalProcessors));
                }
            }
            usages.Add((s, new ProcessUsage(s.Pid, AppCatalog.Normalize(s.Name), cpu, s.PrivateBytes, s.HasMainWindow)));
        }

        _previous = next;
        _previousTime = now;

        var groups = usages
            .GroupBy(u => AppCatalog.Match(u.Sample.Name)?.Id ?? ("exe:" + AppCatalog.Normalize(u.Sample.Name).ToLowerInvariant()))
            .Select(g =>
            {
                var def = AppCatalog.Match(g.First().Sample.Name);
                var processes = g.Select(x => x.Usage).OrderByDescending(p => p.CpuPercent).ThenByDescending(p => p.PrivateBytes).ToList();
                var name = def?.Name ?? g.First().Usage.Name;
                return new AppGroup(
                    def?.Id ?? g.Key,
                    name,
                    def?.Kind ?? AppKind.Other,
                    def?.Glyph ?? "\uE7C4",
                    def is not null,
                    g.Select(x => x.Sample.ExecutablePath).FirstOrDefault(p => p is not null),
                    processes.Count,
                    processes.Sum(p => p.CpuPercent),
                    processes.Sum(p => p.PrivateBytes),
                    processes.Any(p => p.HasWindow),
                    g.Select(x => x.Sample.StartTime).Where(d => d is not null).DefaultIfEmpty().Min(),
                    processes);
            })
            .Where(g => watched is { Count: > 0 } ? watched.Contains(g.Id) || (includeOthers && !g.IsKnown && g.HasWindow) : g.IsKnown || (includeOthers && g.HasWindow))
            .OrderByDescending(g => g.IsKnown)
            .ThenByDescending(g => g.CpuPercent)
            .ThenByDescending(g => g.PrivateBytes)
            .Take(maxGroups)
            .ToList();

        var all = usages.Select(u => u.Usage).ToList();
        return new ProcessReport(now, samples.Count, groups,
            [.. all.OrderByDescending(p => p.CpuPercent).Take(5)],
            [.. all.OrderByDescending(p => p.PrivateBytes).Take(5)]);
    }
}
