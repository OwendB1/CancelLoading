using System;
using HarmonyLib;
using Sandbox;
using Sandbox.Game.Gui;

namespace ClientPlugin;

/// <summary>Carries out a cancel: back to the main menu through the game's own failed-load path.</summary>
internal static class CancelActions
{
    private static Action<MyGuiScreenLoading, bool> unloadOnException;

    /// <summary>Resolves MyGuiScreenLoading.UnloadOnException, returns false if a game update removed it.</summary>
    public static bool Init()
    {
        var method = AccessTools.Method(typeof(MyGuiScreenLoading), "UnloadOnException", new[] { typeof(bool) });
        if (method == null)
            return false;

        unloadOnException = AccessTools.MethodDelegate<Action<MyGuiScreenLoading, bool>>(method);
        return true;
    }

    public static void ExitToMenu(MyGuiScreenLoading loadingScreen, string reason)
    {
        MySandboxGame.Log.WriteLine($"CancelLoading: {reason}, returning to the main menu");
        LoadingCancel.CancelCarriedOut = true;
        LoadingCancel.Disarm();
        LastSessionGuard.Restore();

        // Unloads the session, closes every screen and opens the main menu,
        // the same as MyGuiScreenLoading does for a broken save
        unloadOnException(loadingScreen, true);
    }
}
