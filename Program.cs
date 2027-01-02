using Avalonia;
using System;
using System.Linq;
using System.Threading;

namespace MuLinuxLauncher;

internal sealed class Program
{
    private const string SingleInstanceMutexName = "MuLinuxLauncher_SingleInstance_v1";
    private static Mutex? _instanceMutex;
    private static bool _ownsMutex;

    [STAThread]
    public static void Main(string[] args)
    {
        bool isRestarting = args.Any(a => string.Equals(a, "--restarting", StringComparison.OrdinalIgnoreCase));
        if (!TryAcquireSingleInstanceLock(isRestarting))
        {
            return;
        }

        try
        {
            BuildAvaloniaApp()
                .StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            ReleaseSingleInstanceLock();
        }
    }

    private static bool TryAcquireSingleInstanceLock(bool waitForPreviousExit)
    {
        try
        {
            _instanceMutex = new Mutex(initiallyOwned: false, name: SingleInstanceMutexName);
            var timeout = waitForPreviousExit ? TimeSpan.FromSeconds(8) : TimeSpan.Zero;
            try
            {
                _ownsMutex = _instanceMutex.WaitOne(timeout, exitContext: false);
            }
            catch (AbandonedMutexException)
            {
                // Previous instance exited unexpectedly; we now own the mutex.
                _ownsMutex = true;
            }

            if (!_ownsMutex)
            {
                _instanceMutex.Dispose();
                _instanceMutex = null;
                return false;
            }

            return true;
        }
        catch
        {
            // If the OS cannot create a named mutex (e.g. restricted sandbox), don't block startup.
            _instanceMutex?.Dispose();
            _instanceMutex = null;
            _ownsMutex = false;
            return true;
        }
    }

    public static void ReleaseSingleInstanceLock()
    {
        var mutex = _instanceMutex;
        if (mutex == null)
        {
            return;
        }

        if (_ownsMutex)
        {
            try
            {
                mutex.ReleaseMutex();
            }
            catch
            {
                // Ignore if already released or called from another thread
            }

            _ownsMutex = false;
        }

        try
        {
            mutex.Dispose();
        }
        catch
        {
            // ignore
        }

        _instanceMutex = null;
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
