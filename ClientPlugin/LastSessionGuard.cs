using System;
using System.IO;
using Sandbox;
using Sandbox.Engine.Networking;
using Sandbox.Game.World;
using VRage.Utils;

namespace ClientPlugin;

/// <summary>
/// Keeps the main menu's Continue target when a load is cancelled.
///
/// The game records the "last session" (LastSession.sbl, optionally mirrored to Steam Cloud)
/// near the end of a single player load, and when the player clicks Join on a server, before
/// loading starts. The file is snapshotted before the first such write, then restored if the
/// load is cancelled, or dropped once a load finishes without a cancel.
/// </summary>
internal static class LastSessionGuard
{
    private static bool pending;
    private static byte[] previous;

    /// <summary>Called before MyLocalCache.SaveLastSessionInfo writes.</summary>
    public static void BeforeSave()
    {
        if (!Config.Current.Enabled)
            return;

        // Saving the game while playing also records the last session; that is not a load
        if (MySession.Static != null && !LoadingCancel.InRunLoad)
            return;

        // Keep the value from before the first write of this load attempt
        if (pending)
            return;

        try
        {
            var path = MyLocalCache.LastSessionPath;
            previous = File.Exists(path) ? File.ReadAllBytes(path) : null;
            pending = true;
        }
        catch (Exception e)
        {
            MyLog.Default.WriteLine($"CancelLoading: could not snapshot the last session: {e}");
        }
    }

    /// <summary>The load went through (or failed on its own): keep what the game recorded.</summary>
    public static void Confirm()
    {
        pending = false;
        previous = null;
    }

    /// <summary>The load was cancelled: put the previous Continue target back.</summary>
    public static void Restore()
    {
        if (!pending)
            return;

        var snapshot = previous;
        Confirm();

        try
        {
            var path = MyLocalCache.LastSessionPath;
            var cloud = MySandboxGame.Config.UseCloudToSaveLastSession;
            if (snapshot != null)
            {
                File.WriteAllBytes(path, snapshot);
                if (cloud)
                    MyGameService.SaveToCloud(MyLocalCache.LastSessionCloudPath, snapshot);
            }
            else
            {
                if (File.Exists(path))
                    File.Delete(path);
                if (cloud)
                    MyGameService.DeleteFromCloud(MyLocalCache.LastSessionCloudPath);
            }

            MyLog.Default.WriteLine("CancelLoading: restored the previous Continue target");
        }
        catch (Exception e)
        {
            MyLog.Default.WriteLine($"CancelLoading: could not restore the last session: {e}");
        }
    }
}
