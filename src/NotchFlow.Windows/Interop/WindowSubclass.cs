using System.Runtime.InteropServices;

namespace NotchFlow.Windows.Interop;

/// <summary>
/// Hooks a window's message procedure with SetWindowSubclass (comctl32), the documented way to observe
/// messages of a window we own. Handlers return a value to consume a message, or null to pass it on.
/// Must be created and disposed on the window's thread.
/// </summary>
public sealed unsafe class WindowSubclass : IDisposable
{
    public delegate nint? MessageHandler(uint message, nint wParam, nint lParam);

    private static nuint _nextId = 0x4E46; // "NF"
    private readonly nint _hwnd;
    private readonly nuint _id;
    private readonly List<MessageHandler> _handlers = [];
    private GCHandle _self;
    private bool _disposed;

    public WindowSubclass(nint hwnd)
    {
        _hwnd = hwnd;
        _id = _nextId++;
        _self = GCHandle.Alloc(this);
        if (!NativeMethods.SetWindowSubclass(hwnd, &Callback, _id, (nuint)(nint)GCHandle.ToIntPtr(_self)))
        {
            _self.Free();
            throw new InvalidOperationException("SetWindowSubclass failed.");
        }
    }

    public nint Hwnd => _hwnd;

    public void Add(MessageHandler handler) => _handlers.Add(handler);

    public void Remove(MessageHandler handler) => _handlers.Remove(handler);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        NativeMethods.RemoveWindowSubclass(_hwnd, &Callback, _id);
        if (_self.IsAllocated)
        {
            _self.Free();
        }
    }

    [UnmanagedCallersOnly]
    private static nint Callback(nint hwnd, uint msg, nint wParam, nint lParam, nuint id, nuint refData)
    {
        try
        {
            if (GCHandle.FromIntPtr((nint)refData).Target is WindowSubclass self && !self._disposed)
            {
                // Copy: handlers may unsubscribe while being invoked.
                foreach (var h in self._handlers.ToArray())
                {
                    if (h(msg, wParam, lParam) is { } handled)
                    {
                        return handled;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            // Exceptions must never cross the native boundary.
            System.Diagnostics.Debug.WriteLine($"NotchFlow subclass handler failed: {ex}");
        }
        return NativeMethods.DefSubclassProc(hwnd, msg, wParam, lParam);
    }
}
