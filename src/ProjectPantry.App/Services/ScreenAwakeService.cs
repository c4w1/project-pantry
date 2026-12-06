// src\ProjectPantry.App\Services\ScreenAwakeService.cs
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Windows.System.Display;
using ProjectPantry.Core.Services;

namespace ProjectPantry.App.Services;

/// <summary>
/// Wraps <see cref="DisplayRequest"/>. <c>RequestActive</c> and <c>RequestRelease</c> must be
/// called on the UI thread and must be balanced, so both go through the dispatcher queue captured
/// at construction and the count is guarded.
/// </summary>
public sealed class ScreenAwakeService : IScreenAwakeService
{
    private readonly ILogger<ScreenAwakeService> _logger;
    private readonly DispatcherQueue? _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly object _gate = new();

    private DisplayRequest? _request;
    private int _count;

    public ScreenAwakeService(ILogger<ScreenAwakeService> logger) => _logger = logger;

    public IDisposable KeepAwake()
    {
        Acquire();
        return new Handle(this);
    }

    private void Acquire()
    {
        lock (_gate)
        {
            if (_count++ > 0)
            {
                return;
            }
        }

        Run(() =>
        {
            _request ??= new DisplayRequest();
            _request.RequestActive();
        });
    }

    private void Release()
    {
        lock (_gate)
        {
            if (_count == 0 || --_count > 0)
            {
                return;
            }
        }

        Run(() => _request?.RequestRelease());
    }

    private void Run(Action action)
    {
        try
        {
            if (_dispatcher is null || _dispatcher.HasThreadAccess)
            {
                action();
            }
            else
            {
                _dispatcher.TryEnqueue(() => Run(action));
            }
        }
        catch (Exception ex)
        {
            // Never let a display request break cooking.
            _logger.LogWarning(ex, "Could not change the display request state");
        }
    }

    /// <summary>Idempotent: a double dispose must not unbalance the count.</summary>
    private sealed class Handle : IDisposable
    {
        private ScreenAwakeService? _owner;

        public Handle(ScreenAwakeService owner) => _owner = owner;

        public void Dispose()
        {
            var owner = Interlocked.Exchange(ref _owner, null);
            owner?.Release();
        }
    }
}