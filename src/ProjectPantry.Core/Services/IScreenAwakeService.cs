namespace ProjectPantry.Core.Services;

/// <summary>
/// Keeps the display on while the user is cooking. Hands are busy and the screen timing out
/// mid-step is the most predictable complaint this view could generate.
/// </summary>
public interface IScreenAwakeService
{
    /// <summary>
    /// Requests that the display stay on until the returned handle is disposed. Implementations
    /// must never throw: a failure here is logged and ignored, because cooking is still usable
    /// with a screen that dims. Nested requests are reference-counted.
    /// </summary>
    IDisposable KeepAwake();
}