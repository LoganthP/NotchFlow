using Microsoft.UI.Dispatching;
using Microsoft.Windows.AppLifecycle;
using Microsoft.UI.Xaml;

namespace NotchFlow.App;

/// <summary>
/// Custom entry point so a second launch (Start menu shortcut, "--exit", "--settings") is redirected to the
/// running instance instead of starting a duplicate process.
/// </summary>
public static class Program
{
    internal const string InstanceKey = "NotchFlow.Main";

    [STAThread]
    public static int Main(string[] args)
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();

        AppInstance? mainInstance = null;
        try
        {
            mainInstance = AppInstance.FindOrRegisterForKey(InstanceKey);
            if (!mainInstance.IsCurrent)
            {
                // Redirect on a worker thread: blocking the STA thread on the async call can deadlock.
                var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                Task.Run(async () =>
                {
                    try
                    {
                        await mainInstance.RedirectActivationToAsync(activation).AsTask(cts.Token).ConfigureAwait(false);
                    }
                    catch
                    {
                        // Best-effort redirect; avoid hanging secondary launcher processes.
                    }
                }).Wait(TimeSpan.FromSeconds(5));
                return 0;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"NotchFlow single-instance registration failed: {ex}");
        }

        Application.Start(_ =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            var app = new App(args);
            if (mainInstance is not null)
            {
                mainInstance.Activated += (_, e) => app.OnRedirectedActivation(e);
            }
        });
        return 0;
    }
}
