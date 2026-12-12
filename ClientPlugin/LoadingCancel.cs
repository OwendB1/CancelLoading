using System;
using System.Diagnostics;
using ClientPlugin.Settings.Tools;
using VRage;
using VRage.Input;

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

/// <summary>Hold-to-cancel state of the current loading screen.</summary>
internal static class LoadingCancel
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static double holdStart = -1;

    /// <summary>True while MyGuiScreenLoading.RunLoad is on the stack, the only time throwing is safe.</summary>
    public static bool InRunLoad;

    /// <summary>Set once a cancel has fired for the current loading screen.</summary>
    public static bool Cancelled { get; private set; }

    /// <summary>How far the cancel key hold is, from 0 to 1.</summary>
    public static float HoldProgress { get; private set; }

    public static void Reset()
    {
        InRunLoad = false;
        Cancelled = false;
        holdStart = -1;
        HoldProgress = 0f;
    }

    /// <summary>Polls the cancel key, returns true exactly once when the cancel should fire.</summary>
    public static bool Poll()
    {
        var config = Config.Current;
        if (!config.Enabled || Cancelled)
            return false;

        if (!RawKeyboard.IsDown(config.CancelKey))
        {
            holdStart = -1;
            HoldProgress = 0f;
            return false;
        }

        var now = Clock.Elapsed.TotalSeconds;
        if (holdStart < 0)
            holdStart = now;

        var hold = Math.Max(0f, config.HoldSeconds);
        HoldProgress = hold <= 0f ? 1f : (float)Math.Min(1.0, (now - holdStart) / hold);
        if (HoldProgress < 1f)
            return false;

        Cancelled = true;
        return true;
    }
}

/// <summary>
/// Reads the keyboard straight from the platform. MyInput is disabled on the loading screen
/// and is not updated while the load blocks the main thread.
/// </summary>
internal static unsafe class RawKeyboard
{
    public static bool IsDown(Binding binding)
    {
        if (binding.Key == MyKeys.None)
            return false;

        var input = MyVRage.Platform?.Input2;
        if (input == null)
            return false;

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
