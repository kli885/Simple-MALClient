using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;

namespace SimpleMALClient.Services;

/// <summary>
/// The UI thread's usual "run this on the UI thread" context, but one that doesn't handle window messages while
/// .NET waits for a lock, and that runs nothing more once the window has closed.
/// </summary>
/// <remarks>
/// Works around a crash (exit code 0xC000027B, nothing in crash.log). WinUI's .NET layer guards its event
/// bookkeeping with a lock, used both when a card is created and when the garbage collector cleans up cards from
/// a page you've left. If the two collide, the UI thread waits; by default .NET handles window messages during
/// such a wait, and WinUI shuts the app down if a message arrives while it's in the middle of building a card.
///
/// The second part is for closing the window while a page is still loading: the rest of the page's code would
/// then run on controls that are gone, which also makes WinUI shut the app down with that exit code.
/// </remarks>
public sealed partial class QuietWaitContext : SynchronizationContext
{
    /// <summary>Longest wait without handling messages, in case the other thread needs the UI thread to finish.</summary>
    private const int MaxQuietMs = 1000;
    private const int WaitTimeout = 0x102;

    /// <summary>Only used on the UI thread.</summary>
    private static bool _windowClosed;

    private readonly SynchronizationContext _inner;

    private QuietWaitContext(SynchronizationContext inner)
    {
        _inner = inner;
        SetWaitNotificationRequired(); // makes .NET call Wait below
    }

    /// <summary>Call on the UI thread, once, at startup.</summary>
    public static void Install() => SetSynchronizationContext(new QuietWaitContext(
        Current ?? new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread())));

    /// <summary>Call when the main window closes.</summary>
    public static void WindowClosed() => _windowClosed = true;

    public override void Post(SendOrPostCallback d, object? state)
    {
        try
        {
            // Checked when it's d's turn, not here: it may already be waiting in line when the window closes.
            _inner.Post(s =>
            {
                if (!_windowClosed) d(s);
            }, state);
        }
        catch (InvalidOperationException)
        {
            // The UI thread has stopped taking work: the app is exiting. (d's own errors don't end up here.)
        }
    }

    public override void Send(SendOrPostCallback d, object? state) => _inner.Send(d, state);
    public override SynchronizationContext CreateCopy() => new QuietWaitContext(_inner.CreateCopy());

    public override int Wait(IntPtr[] waitHandles, bool waitAll, int millisecondsTimeout)
    {
        var quiet = millisecondsTimeout < 0 ? MaxQuietMs : Math.Min(millisecondsTimeout, MaxQuietMs);
        var result = WaitForMultipleObjectsEx(waitHandles.Length, waitHandles, waitAll, quiet, false);
        if (result != WaitTimeout || quiet == millisecondsTimeout) return result;
        return WaitHelper(waitHandles, waitAll, millisecondsTimeout < 0 ? millisecondsTimeout : millisecondsTimeout - quiet);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern int WaitForMultipleObjectsEx(int count, IntPtr[] handles, bool waitAll, int milliseconds, bool alertable);
}
