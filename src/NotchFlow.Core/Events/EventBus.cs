using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace NotchFlow.Core.Events;

/// <summary>In-process, strongly typed publish/subscribe channel shared by services and modules.</summary>
public interface IEventBus
{
    /// <summary>Subscribes a handler. Dispose the returned token to unsubscribe.</summary>
    IDisposable Subscribe<TEvent>(Action<TEvent> handler);

    /// <summary>Delivers the event synchronously to current subscribers on the calling thread.</summary>
    void Publish<TEvent>(TEvent message);
}

public sealed class EventBus(ILogger<EventBus>? logger = null) : IEventBus
{
    private readonly Lock _gate = new();
    private readonly Dictionary<Type, List<Delegate>> _handlers = [];
    private readonly ILogger _logger = logger ?? NullLogger<EventBus>.Instance;

    public IDisposable Subscribe<TEvent>(Action<TEvent> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_gate)
        {
            if (!_handlers.TryGetValue(typeof(TEvent), out var list))
            {
                list = [];
                _handlers[typeof(TEvent)] = list;
            }
            list.Add(handler);
        }
        return new Subscription(() =>
        {
            lock (_gate)
            {
                if (_handlers.TryGetValue(typeof(TEvent), out var list))
                {
                    list.Remove(handler);
                }
            }
        });
    }

    public void Publish<TEvent>(TEvent message)
    {
        Delegate[] snapshot;
        lock (_gate)
        {
            if (!_handlers.TryGetValue(typeof(TEvent), out var list) || list.Count == 0)
            {
                return;
            }
            snapshot = [.. list];
        }

        foreach (var handler in snapshot)
        {
            try
            {
                ((Action<TEvent>)handler)(message);
            }
            catch (Exception ex)
            {
                // One faulty subscriber must not break delivery to the rest.
                _logger.LogError(ex, "Event handler for {EventType} threw", typeof(TEvent).Name);
            }
        }
    }

    private sealed class Subscription(Action onDispose) : IDisposable
    {
        private Action? _onDispose = onDispose;
        public void Dispose() => Interlocked.Exchange(ref _onDispose, null)?.Invoke();
    }
}
