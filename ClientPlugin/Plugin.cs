using System;
using System.Reflection;
using ClientPlugin.Patches;
using ClientPlugin.Settings;
using ClientPlugin.Settings.Layouts;
using HarmonyLib;
using Sandbox.Graphics.GUI;
using VRage.Plugins;
using VRage.Utils;

// Define assembly version when compiled by Pulsar
#if !LOCAL_BUILD
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

#endif
namespace ClientPlugin;

// ReSharper disable once UnusedType.Global
public class Plugin : IPlugin
{
    public const string Name = "CancelLoading";
    public static Plugin Instance { get; private set; }
    private SettingsGenerator settingsGenerator;

    [System.Runtime.CompilerServices.MethodImpl(
        System.Runtime.CompilerServices.MethodImplOptions.NoInlining
    )]
    public void Init(object gameInstance)
    {
        Instance = this;
        Instance.settingsGenerator = new SettingsGenerator();

        ApplyPatches(new Harmony(Name));
    }

    // Patches one feature at a time, so a game update that breaks one hook only turns off that
    // feature instead of the whole plugin. Failures are written to the game log.
    internal static void ApplyPatches(Harmony harmony)
    {
        bool Patch(Type patchClass)
        {
            try
            {
                harmony.CreateClassProcessor(patchClass).Patch();
                return true;
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLine($"{Name}: patch {patchClass.Name} failed, that feature is disabled: {e}");
                return false;
            }
        }

        // Everything depends on knowing when a world loading screen opens and closes
        if (!Patch(typeof(LoadingScreenLifecyclePatch)))
        {
            harmony.UnpatchAll(harmony.Id);
            return;
        }

        if (!CancelActions.Init())
        {
            MyLog.Default.WriteLine($"{Name}: MyGuiScreenLoading.UnloadOnException not found, cancelling is disabled");
            harmony.UnpatchAll(harmony.Id);
            return;
        }

        // Only throw into the load if the handler that catches the cancel is in place
        if (Patch(typeof(LoadPhaseCancelPatch)))
            Patch(typeof(LoadPhaseThrowPatch));

        Patch(typeof(WaitPhaseCancelPatch));
        Patch(typeof(CancelHintPatch));
        Patch(typeof(LastSessionPatch));
    }

    public void Dispose()
    {
        // IMPORTANT: Do NOT call harmony.UnpatchAll() here! It may break other plugins.
        LoadingCancel.Dispose();
        Instance = null;
    }

    public void Update() { }

    // ReSharper disable once UnusedMember.Global
    public void OpenConfigDialog()
    {
        Instance.settingsGenerator.SetLayout<Simple>();
        MyGuiSandbox.AddScreen(Instance.settingsGenerator.Dialog);
    }
}
