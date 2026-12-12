using System;
using System.Diagnostics;
using System.Threading;
using ClientPlugin.Settings.Tools;
using VRage;
using VRage.Input;
using VRage.Utils;

namespace ClientPlugin;

/// <summary>Thrown from a loading progress callback to abort the load through the game's own failure path.</summary>
public class LoadingCancelledException : Exception
{
    public LoadingCancelledException()
        : base("Loading cancelled by the player") { }

    public static bool IsCancel(Exception e)
    {
        for (; e != null; e = e.InnerException)
        {
            if (e is LoadingCancelledException)
                return true;
        }

        return false;
    }
}

/// <summary>
/// Hold-to-cancel state of the current world loading screen.
///
/// While the loading screen is up the game turns its input off and runs the load on the
/// main thread, so no game update reads the keyboard. A timer thread reads the raw key
/// state instead and measures the hold continuously. Once the hold completes it sets
/// <see cref="Requested"/>, and the main thread carries out the cancel at the next safe point.
///
/// The raw key state and window focus stay current during the load: on Windows they come
/// from GetAsyncKeyState and the foreground window, with Linux compat from the SDL thread.
/// </summary>
internal static class LoadingCancel
{
    private const int PollIntervalMs = 30;

    private static readonly object Sync = new();
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static Timer timer;
    private static double holdStart = -1;
    private static volatile float holdProgress;

    /// <summary>A world loading screen is open and the cancel key is being watched.</summary>
    public static volatile bool Armed;

    /// <summary>The player held the cancel key long enough (set by the timer thread).</summary>
    public static volatile bool Requested;

    /// <summary>The cancel exception was thrown into the load (main thread).</summary>
    public static volatile bool Thrown;

    /// <summary>True while MyGuiScreenLoading.RunLoad is on the stack, the only time throwing is safe.</summary>
    public static volatile bool InRunLoad;

    /// <summary>The open loading screen loads a world (set even when cancelling is turned off).</summary>
    public static bool WorldLoad;

    /// <summary>The current load was cancelled and the game is returning to the main menu.</summary>
    public static bool CancelCarriedOut;

    /// <summary>How far the cancel key hold is, from 0 to 1.</summary>
    public static float HoldProgress => holdProgress;

    public static void Arm()
    {
        var config = Config.Current;
        lock (Sync)
        {
            Reset();
            if (!config.Enabled || config.CancelKey.Key == MyKeys.None)
                return;

            Armed = true;
            timer ??= new Timer(Poll, null, Timeout.Infinite, Timeout.Infinite);
            timer.Change(PollIntervalMs, PollIntervalMs);
        }
    }

    public static void Disarm()
    {
        lock (Sync)
        {
            timer?.Change(Timeout.Infinite, Timeout.Infinite);
            Reset();
        }
    }

    public static void Dispose()
    {
        lock (Sync)
        {
            timer?.Dispose();
            timer = null;
            Reset();
        }
    }

    private static void Reset()
    {
        Armed = false;
        Requested = false;
        Thrown = false;
        InRunLoad = false;
        holdStart = -1;
        holdProgress = 0f;
    }

    private static void Poll(object _)
    {
        // Skip a tick instead of overlapping with a slow one, or with Arm/Disarm
        if (!Monitor.TryEnter(Sync))
            return;

        try
        {
            if (!Armed || Requested)
                return;

            var config = Config.Current;
            if (!IsGameWindowActive() || !RawKeyboard.IsDown(config.CancelKey))
            {
                holdStart = -1;
                holdProgress = 0f;
                return;
            }

            var now = Clock.Elapsed.TotalSeconds;
            if (holdStart < 0)
                holdStart = now;

            var hold = Math.Max(0f, config.HoldSeconds);
            var progress = hold <= 0f ? 1f : (float)Math.Min(1.0, (now - holdStart) / hold);
            holdProgress = progress;

            if (progress >= 1f)
            {
                Requested = true;
                MyLog.Default.WriteLine("CancelLoading: cancel key held, cancelling at the next safe point");
            }
        }
        catch (Exception e)
        {
            // Never let the timer thread take the game down
            Armed = false;
            MyLog.Default.WriteLine($"CancelLoading: key watcher failed, cancelling is off for this load: {e}");
        }
        finally
        {
            Monitor.Exit(Sync);
        }
    }

    // Keys pressed in another window must not cancel the load
    private static bool IsGameWindowActive()
    {
        try
        {
            var window = MyVRage.Platform?.Windows?.Window;
            return window == null || window.IsActive;
        }
        catch
        {
            return true;
        }
    }
}

/// <summary>Reads the keyboard straight from the platform, bypassing the disabled MyInput.</summary>
internal static unsafe class RawKeyboard
{
    public static bool IsDown(Binding binding)
    {
        if (binding.Key == MyKeys.None)
            return false;

        var input = MyVRage.Platform?.Input2;
        if (input == null)
            return false;

        // One bit per key, 256 keys (same layout as MyKeyboardBuffer)
        var buffer = stackalloc byte[32];
        for (var i = 0; i < 32; i++)
            buffer[i] = 0;
        input.GetAsyncKeyStates(buffer);

        var ctrl = Down(buffer, MyKeys.Control) || Down(buffer, MyKeys.LeftControl) || Down(buffer, MyKeys.RightControl);
        var alt = Down(buffer, MyKeys.Alt) || Down(buffer, MyKeys.LeftAlt) || Down(buffer, MyKeys.RightAlt);
        var shift = Down(buffer, MyKeys.Shift) || Down(buffer, MyKeys.LeftShift) || Down(buffer, MyKeys.RightShift);

        return Down(buffer, binding.Key)
            && ctrl == binding.Ctrl
            && alt == binding.Alt
            && shift == binding.Shift;
    }

    private static bool Down(byte* buffer, MyKeys key)
    {
        var code = (int)key;
        return (buffer[code >> 3] & (1 << (code & 7))) != 0;
    }
}
