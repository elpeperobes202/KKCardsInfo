using System.Windows.Input;

namespace KKCardsInfo.Wpf.Services;

public static class BusyCursor
{
    private static bool _busy;
    private static int _suppressionDepth;

    public static void SetBusy(bool busy)
    {
        _busy = busy;
        Apply();
    }

    public static IDisposable Suppress()
    {
        _suppressionDepth++;
        Apply();
        return new Scope();
    }

    public static void Reset()
    {
        _busy = false;
        _suppressionDepth = 0;
        Apply();
    }

    private static void Apply()
    {
        Mouse.OverrideCursor = _busy && _suppressionDepth == 0 ? Cursors.Wait : null;
    }

    private sealed class Scope : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _suppressionDepth = Math.Max(0, _suppressionDepth - 1);
            Apply();
        }
    }
}
