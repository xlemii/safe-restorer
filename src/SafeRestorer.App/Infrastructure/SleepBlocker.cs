using System.Runtime.InteropServices;

namespace SafeRestorer.App.Infrastructure;

/// <summary>
/// Keeps Windows from going to sleep while a backup or restore runs (the screen may still turn off).
/// Must be disposed on the same thread that started it.
/// </summary>
public static class SleepBlocker
{
    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;

    public static IDisposable Begin()
    {
        _ = SetThreadExecutionState(EsContinuous | EsSystemRequired);
        return new Releaser();
    }

    private sealed class Releaser : IDisposable
    {
        private bool _released;

        public void Dispose()
        {
            if (_released) return;
            _released = true;
            _ = SetThreadExecutionState(EsContinuous); // back to normal power behaviour
        }
    }

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint esFlags);
}
