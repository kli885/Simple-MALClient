using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;

namespace MalClient.Services;

/// <summary>
/// The UI thread's usual "run this on the UI thread" context, but one that doesn't handle window messages while
/// .NET waits for a lock.
/// </summary>
/// <remarks>
/// Works around a crash (exit code 0xC000027B, nothing in crash.log). WinUI's .NET layer guards its event
/// bookkeeping with a lock, used both when a card is created and when the garbage collector cleans up cards from
/// a page you've left. If the two collide, the UI thread waits; by default .NET handles window messages during
/// such a wait, and WinUI shuts the app down if a message arrives while it's in the middle of building a card.
/// </remarks>
public sealed partial class QuietWaitContext : SynchronizationContext
{
    /// <summary>Longest wait without handling messages, in case the other thread needs the UI thread to finish.</summary>
    private const int MaxQuietMs = 1000;
    private const int WaitTimeout = 0x102;

    private readonly SynchronizationContext _inner;

    private QuietWaitContext(SynchronizationContext inner)
    {
        _inner = inner;
        SetWaitNotificationRequired(); // makes .NET call Wait below
    }

    /// <summary>Call on the UI thread, once, at startup.</summary>
    public static void Install() => SetSynchronizationContext(new QuietWaitContext(
        Current ?? new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread())));

    public override void Post(SendOrPostCallback d, object? state) => _inner.Post(d, state);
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
