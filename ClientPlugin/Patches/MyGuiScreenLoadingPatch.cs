using System;
using System.Threading;
using HarmonyLib;
using Sandbox;
using Sandbox.Game.Gui;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRage.Input;
using VRage.Utils;
using VRageMath;

namespace ClientPlugin.Patches;

// The loading screen runs in two phases:
// 1. RunLoad() loads the session synchronously on the main thread, inside the first Update().
//    The game loop does not tick, only the progress callbacks run (and redraw the screen).
//    A cancel here throws from the progress callback, so RunLoad() catches it and takes the
//    game's own failure path: OnLoadException -> UnloadOnException(true) -> UnloadAndExitToMenu.
// 2. After RunLoad() the screen keeps updating every frame while it waits for the game,
//    multiplayer streaming and clipmaps to get ready. A cancel here calls UnloadOnException(true).
// ReSharper disable UnusedMember.Local, InconsistentNaming
[HarmonyPatch(typeof(MyGuiScreenLoading))]
public static class MyGuiScreenLoadingPatch
{
    private static readonly Action<MyGuiScreenLoading, bool> UnloadOnException =
        AccessTools.MethodDelegate<Action<MyGuiScreenLoading, bool>>(
            AccessTools.Method(typeof(MyGuiScreenLoading), "UnloadOnException", new[] { typeof(bool) }));

    [HarmonyPostfix]
    [HarmonyPatch(MethodType.Constructor, typeof(MyGuiScreenBase), typeof(MyGuiScreenGamePlay), typeof(string), typeof(string))]
    private static void ConstructorPostfix() => LoadingCancel.Reset();

    [HarmonyPrefix]
    [HarmonyPatch("RunLoad")]
    private static void RunLoadPrefix() => LoadingCancel.InRunLoad = true;

    [HarmonyFinalizer]
    [HarmonyPatch("RunLoad")]
    private static Exception RunLoadFinalizer(Exception __exception)
    {
        LoadingCancel.InRunLoad = false;
        return __exception;
    }

    // Phase 1: every progress callback ends in this private overload.
    // The game also reports a final step right after RunLoad() returns, outside its try/catch,
    // so throwing is only allowed while RunLoad() is running.
    [HarmonyPostfix]
    [HarmonyPatch("SetProgress", typeof(float))]
    private static void SetProgressPostfix()
    {
        if (!LoadingCancel.InRunLoad || MyUtils.MainThread != Thread.CurrentThread)
            return;

        if (!LoadingCancel.Poll())
            return;

        MySandboxGame.Log.WriteLine("CancelLoading: cancelling the load");
        throw new LoadingCancelledException();
    }

    // Phase 1: unload and return to the main menu like any failed load, but without the error box.
    [HarmonyPrefix]
    [HarmonyPatch("OnLoadException")]
    private static bool OnLoadExceptionPrefix(MyGuiScreenLoading __instance, Exception e)
    {
        if (!LoadingCancelledException.IsCancel(e))
            return true;

        MySandboxGame.Log.WriteLine("CancelLoading: load cancelled, returning to the main menu");
        UnloadOnException(__instance, true);
        return false;
    }

    // Phase 2: the session is loaded, the screen is waiting for the game to get ready.
    [HarmonyPostfix]
    [HarmonyPatch(nameof(MyGuiScreenLoading.Update))]
    private static void UpdatePostfix(
        MyGuiScreenLoading __instance,
        bool __result,
        bool ___m_runLoadEnded,
        bool ___m_closed,
        bool ___m_exceptionDuringLoad)
    {
        if (!__result || !___m_runLoadEnded || ___m_closed || ___m_exceptionDuringLoad)
            return;

        if (__instance.State != MyGuiScreenState.OPENED || !LoadingCancel.Poll())
            return;

        MySandboxGame.Log.WriteLine("CancelLoading: cancelled while waiting for the world, returning to the main menu");
        UnloadOnException(__instance, true);
    }

    [HarmonyPostfix]
    [HarmonyPatch("DrawInternal")]
    private static void DrawInternalPostfix(float ___m_transitionAlpha)
    {
        var config = Config.Current;
        if (!config.Enabled || !config.ShowHint || config.CancelKey.Key == MyKeys.None)
            return;

        string text;
        if (LoadingCancel.Cancelled)
            text = "Cancelling...";
        else if (LoadingCancel.HoldProgress > 0f)
            text = $"Cancelling... {(int)(LoadingCancel.HoldProgress * 100f)}%";
        else if (config.HoldSeconds > 0f)
            text = $"Hold {config.CancelKey} to cancel loading";
        else
            text = $"Press {config.CancelKey} to cancel loading";

        MyGuiManager.DrawString(
            "White",
            text,
            new Vector2(0.5f, 0.97f),
            MyGuiSandbox.GetDefaultTextScaleWithLanguage() * 0.8f,
            new Color(new Vector4(1f, 1f, 1f, 0.75f) * ___m_transitionAlpha),
            MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_BOTTOM);
    }
}
