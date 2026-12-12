<img src="assets/icon.svg" width="64" height="64" alt="">

# Cancel Loading

Space Engineers (SE1) client plugin for [Pulsar](https://github.com/SpaceGT/Pulsar): abort a world or server
load from the loading screen and drop back to the main menu, for when you misclicked.

Status: **project set up, feature not implemented yet.**

## Development

Built from [CometWorks/client-plugin-template](https://github.com/CometWorks/client-plugin-template)
(commit `dd13b6e`). The template's full guide is kept in [Docs/TemplateGuide.md](Docs/TemplateGuide.md).

- Build: `dotnet build` (on Linux only `net10.0` is built).
- Local paths live in `Directory.Build.props.user` (not committed): `Bin64` points at the Steam game
  install and `Pulsar` at the Pulsar folder. Each successful build deploys to
  `<Pulsar>/Legacy/Local/CancelLoading/` (`Interim` is used instead once that folder exists).
- Plugin version: `Version.Build.props`. PluginHub registration: `CancelLoading.xml`.
- Harmony patches go in `ClientPlugin/Patches/` (the template's example patches are still there).

## Design notes

Checked against the decompiled game code (SE 1.211.018).

### How loading works

- `MySessionLoader.StartLoading` creates `MyGuiScreenLoading` with a fresh `MyGuiScreenGamePlay`
  as the screen to load.
- The constructor calls `MyInput.Static.EnableInput(false)`, and `OnClosed` re-enables it. `m_closeOnEsc`
  is `false`.
- **Phase 1, the blocking load.** On the first `Update()` after the screen opens, `RunLoad()` calls
  `m_screenToLoad.RunLoadingAction()` **synchronously on the main thread**. This covers definitions,
  script compilation, voxels and entities. The game loop does not tick during it, so `HandleInput` and
  `Update` don't run and an ordinary GUI button can't be clicked. The screen is only redrawn from the
  progress callbacks (`MySession.LoadingStep` → `SetProgress` → `DrawLoading()` on the main thread).
- **Phase 2, waiting.** After `RunLoad()` the screen stays open, ticking every frame, until
  `MySandboxGame.IsGameReady` is set, multiplayer streaming is done (`PendingReplicablesDone`, or the
  `STREAMING_TIMEOUT` of 900 frames) and `AreClipmapsReady` is set.

### The existing failure path

`RunLoad()` catches any exception thrown during the load and calls `OnLoadException`, which calls
`UnloadOnException(exitToMainMenu: true)`. That unloads the gameplay screen, resets the
`MySandboxGame` ready flags and calls `MySessionLoader.UnloadAndExitToMenu()`, then shows an error
message box. This is the same teardown the game uses for a corrupt world.

### Plan

1. **Phase 1:** patch the progress callback (for example `MyGuiScreenLoading.SetProgress`). On the
   main thread only, poll the cancel key directly through the platform's async key state
   (`IVRageInput2.GetAsyncKeyStates`, the same call `MyGuiLocalizedKeyboardState` uses), because
   `MyInput` is disabled and not updated. When the key is held, throw a dedicated
   `LoadingCancelledException`. `RunLoad()` catches it and takes the failure path above. Patch
   `OnLoadException` so this exception skips the error box, or shows a "Loading cancelled" note instead.
   - Cancelling happens between progress callbacks. A step that is already running, such as a voxel
     load or a script compile, finishes first.
2. **Phase 2:** postfix `MyGuiScreenLoading.Update` to poll the key. Here the session is already
   loaded, so a cancel has to call `MySessionLoader.UnloadAndExitToMenu()` itself. The unload must also
   drop the multiplayer connection, so this phase needs real testing.
3. Show a hint on the loading screen ("Hold <key> to cancel"), drawn in `DrawInternal`.
4. Config: a cancel keybind, plus a hold-to-cancel delay so the key can't be pressed by accident.

### Notes on the first analysis

- Confirmed: `MyGuiScreenLoading`, the `EnableInput(false)` call, `UnloadAndExitToMenu` as the failure
  path, the `LoadingProgress` steps, `MyEntityCreationThread` and `PendingReplicablesDone`.
- Correction: the main load is not background work that the screen sits on top of. It blocks the main
  thread, so the "add a cancel button" idea only works in phase 2. Phase 1 needs the progress-callback
  hook described above.
- `MyWorkshop.CancelToken` exists, but in `MySessionLoader` the blocking world-mod download
  (`DownloadWorldModsBlocking`) is only used by `LoadDedicatedSession`. It is not part of the client's
  loading screen.
