using System;
using System.Threading;
using HarmonyLib;
using Sandbox;
using Sandbox.Engine.Networking;
using Sandbox.Game.Gui;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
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
//
// The cancel key itself is watched by a timer thread, see LoadingCancel.
//
// Each class is one feature and is patched on its own by Plugin.Init, so a game update that
// breaks one hook only turns off that feature.
// ReSharper disable UnusedMember.Local, UnusedType.Global, InconsistentNaming

/// <summary>Arms the cancel for world loading screens. Everything else depends on it.</summary>
[HarmonyPatch(typeof(MyGuiScreenLoading))]
internal static class LoadingScreenLifecyclePatch
{
    // Only world loads; the main menu also uses a loading screen for its inventory scene
    [HarmonyPostfix]
    [HarmonyPatch(MethodType.Constructor, typeof(MyGuiScreenBase), typeof(MyGuiScreenGamePlay), typeof(string), typeof(string))]
    private static void ConstructorPostfix(MyGuiScreenBase screenToLoad)
    {
        LoadingCancel.WorldLoad = screenToLoad is MyGuiScreenGamePlay;
        LoadingCancel.CancelCarriedOut = false;

        if (LoadingCancel.WorldLoad)
            LoadingCancel.Arm();
        else
            LoadingCancel.Disarm();
    }

    [HarmonyPostfix]
    [HarmonyPatch("OnClosed")]
    private static void OnClosedPostfix()
    {
        if (LoadingCancel.WorldLoad && !LoadingCancel.CancelCarriedOut)
            LastSessionGuard.Confirm();

        LoadingCancel.WorldLoad = false;
        LoadingCancel.Disarm();
    }
}

/// <summary>Phase 1: tracks RunLoad and turns the cancel exception into a quiet return to the menu.</summary>
[HarmonyPatch(typeof(MyGuiScreenLoading))]
internal static class LoadPhaseCancelPatch
{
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

    // Unload and return to the main menu like any failed load, but without the error box.
    // Some callbacks run inside game code that catches the exception and throws its own instead
    // (entity loading reports "error loading entities"), so any failure after the throw is the cancel.
    [HarmonyPrefix]
    [HarmonyPatch("OnLoadException")]
    private static bool OnLoadExceptionPrefix(MyGuiScreenLoading __instance, Exception e)
    {
        if (!LoadingCancelledException.IsCancel(e) && !LoadingCancel.Thrown)
            return true;

        CancelActions.ExitToMenu(__instance, "load cancelled");
        return false;
    }
}

/// <summary>
/// Phase 1: throws the cancel into the load. Only patched if <see cref="LoadPhaseCancelPatch"/>
/// is in place, otherwise the player would get the game's error box.
/// </summary>
[HarmonyPatch(typeof(MyGuiScreenLoading))]
internal static class LoadPhaseThrowPatch
{
    // Every progress callback ends in this private overload.
    // The game also reports a final step right after RunLoad() returns, outside its try/catch,
    // so throwing is only allowed while RunLoad() is running.
    [HarmonyPostfix]
    [HarmonyPatch("SetProgress", typeof(float))]
    private static void SetProgressPostfix()
    {
        if (!LoadingCancel.InRunLoad || !LoadingCancel.Armed || !LoadingCancel.Requested || LoadingCancel.Thrown)
            return;

        if (MyUtils.MainThread != Thread.CurrentThread)
            return;

        LoadingCancel.Thrown = true;
        MySandboxGame.Log.WriteLine("CancelLoading: cancelling the load");
        throw new LoadingCancelledException();
    }
}

/// <summary>
/// Phase 2: the session is loaded and the screen waits for the game to get ready.
/// Also covers a cancel that was requested or thrown during the load but swallowed by game code.
/// </summary>
[HarmonyPatch(typeof(MyGuiScreenLoading))]
internal static class WaitPhaseCancelPatch
{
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

        if (!LoadingCancel.Armed || !LoadingCancel.Requested || __instance.State != MyGuiScreenState.OPENED)
            return;

        CancelActions.ExitToMenu(__instance, "cancelled after the load");
    }
}

/// <summary>The "Hold Escape to cancel loading" hint.</summary>
[HarmonyPatch(typeof(MyGuiScreenLoading))]
internal static class CancelHintPatch
{
    // DrawInternal is also called by DrawLoading, so the hint updates during the blocking load
    [HarmonyPostfix]
    [HarmonyPatch("DrawInternal")]
    private static void DrawInternalPostfix(float ___m_transitionAlpha)
    {
        var config = Config.Current;
        if (!LoadingCancel.Armed || !config.ShowHint)
            return;

        string text;
        if (LoadingCancel.Requested)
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

/// <summary>Snapshots the Continue target before the game overwrites it, see <see cref="LastSessionGuard"/>.</summary>
[HarmonyPatch(typeof(MyLocalCache))]
internal static class LastSessionPatch
{
    [HarmonyPrefix]
    [HarmonyPatch(nameof(MyLocalCache.SaveLastSessionInfo),
        typeof(string), typeof(bool), typeof(bool), typeof(string), typeof(string), typeof(int))]
    private static void SaveWithPortPrefix() => LastSessionGuard.BeforeSave();

    [HarmonyPrefix]
    [HarmonyPatch(nameof(MyLocalCache.SaveLastSessionInfo),
        typeof(string), typeof(bool), typeof(bool), typeof(string), typeof(string))]
    private static void SaveWithConnectionStringPrefix() => LastSessionGuard.BeforeSave();
}
