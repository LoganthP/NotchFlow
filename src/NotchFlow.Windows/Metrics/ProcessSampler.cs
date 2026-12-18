using System.ComponentModel;
using System.Diagnostics;
using NotchFlow.Core.Metrics;
using NotchFlow.Core.Processes;
using NotchFlow.Windows.Apps;

namespace NotchFlow.Windows.Metrics;

/// <summary>
/// Reads the process list with CPU time and private memory. Protected processes that deny access report no CPU
/// time (shown as unknown) rather than failing the whole sample. Executable paths are read only for recognised
/// apps and windowed processes, to keep the per-sample cost low. Nothing is kept beyond the current sample.
/// </summary>
public sealed class ProcessSampler : IProcessSampler
{
    private readonly Dictionary<(int, DateTime?), string?> _paths = [];

    public IReadOnlyList<ProcessSample> Sample()
    {
        var processes = Process.GetProcesses();
        var result = new List<ProcessSample>(processes.Length);
        var seen = new HashSet<(int, DateTime?)>();
        foreach (var p in processes)
        {
            using (p)
            {
                try
                {
                    if (p.Id is 0 or 4)
                    {
                        continue; // Idle and System
                    }
                    TimeSpan? cpu = null;
                    DateTime? start = null;
                    try
                    {
                        cpu = p.TotalProcessorTime;
                        start = p.StartTime;
                    }
                    catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                    {
                    }

                    var hasWindow = false;
                    try
                    {
                        hasWindow = p.MainWindowHandle != 0;
                    }
                    catch (InvalidOperationException)
                    {
                    }

                    var key = (p.Id, start);
                    seen.Add(key);
                    if (!_paths.TryGetValue(key, out var path))
                    {
                        path = AppCatalog.Match(p.ProcessName) is not null || hasWindow ? RunningApplicationsService.ImagePath((uint)p.Id) : null;
                        _paths[key] = path;
                    }

                    result.Add(new ProcessSample(p.Id, p.ProcessName, path, cpu, SafePrivate(p), SafeWorkingSet(p), start, hasWindow));
                }
                catch (InvalidOperationException)
                {
                    // exited while being read
                }
            }
        }

        foreach (var stale in _paths.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _paths.Remove(stale);
        }
        return result;
    }

    private static long SafePrivate(Process p)
    {
        try
        {
            return p.PrivateMemorySize64;
        }
        catch (InvalidOperationException)
        {
            return 0;
        }
    }

    private static long SafeWorkingSet(Process p)
    {
        try
        {
            return p.WorkingSet64;
        }
        catch (InvalidOperationException)
        {
            return 0;
        }
    }
}
