namespace ProjectPantry.Core.Services;

/// <summary>Used by tests and by any host without a display request. Allocation-free.</summary>
public sealed class NoOpScreenAwakeService : IScreenAwakeService
{
    public static NoOpScreenAwakeService Instance { get; } = new();

    public IDisposable KeepAwake() => NullHandle.Instance;

    private sealed class NullHandle : IDisposable
    {
        public static NullHandle Instance { get; } = new();

        public void Dispose() { }
    }
}