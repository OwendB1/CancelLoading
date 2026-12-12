<img src="assets/icon.svg" width="64" height="64" alt="">

# Cancel Loading

Space Engineers (SE1) client plugin for [Pulsar](https://github.com/SpaceGT/Pulsar): abort a world or server
load from the loading screen and drop back to the main menu, for when you misclicked.

Status: **implemented, not yet tested in game.**

## Usage

On the loading screen, hold **Escape** for two seconds to cancel and return to the main menu.
A hint at the bottom of the loading screen shows the key and the hold progress.

Settings (Pulsar plugin list → Cancel Loading → config):

| Option | Default | Meaning |
|---|---|---|
| Enabled | on | Turn the feature on or off |
| Cancel key | Escape | Key (with optional Ctrl/Alt/Shift) to hold |
| Hold time | 2 s | How long to hold the key; 0 cancels on the first press |
| Show hint | on | Show the hint text on the loading screen |

While the world itself loads, the key is only checked between loading steps (see below), so a
cancel can take a moment to land. Keep holding the key until the screen changes.

## Development

Built from [CometWorks/client-plugin-template](https://github.com/CometWorks/client-plugin-template)
(commit `dd13b6e`). The template's full guide is kept in [Docs/TemplateGuide.md](Docs/TemplateGuide.md).

- Build: `dotnet build` (on Linux only `net10.0` is built).
- Local paths live in `Directory.Build.props.user` (not committed): `Bin64` points at the Steam game
  install and `Pulsar` at the Pulsar folder. Each successful build deploys to
  `<Pulsar>/Legacy/Local/CancelLoading/` (`Interim` is used instead once that folder exists).
- Plugin version: `Version.Build.props`. PluginHub registration: `CancelLoading.xml`.
- Code: `ClientPlugin/LoadingCancel.cs` (hold-to-cancel state and raw key polling) and
  `ClientPlugin/Patches/MyGuiScreenLoadingPatch.cs` (all Harmony patches). The template's example
  patches were removed.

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

### Implementation

1. **Phase 1:** a postfix on the private `MyGuiScreenLoading.SetProgress(float)`, which every progress
   callback ends in, polls the cancel key directly through the platform's async key state
   (`MyVRage.Platform.Input2.GetAsyncKeyStates`, the same call `MyGuiLocalizedKeyboardState` uses),
   because `MyInput` is disabled and not updated. When the hold completes it throws
   `LoadingCancelledException`. `RunLoad()` catches it and takes the failure path above. A prefix on
   `OnLoadException` recognises the exception and runs `UnloadOnException(true)` without the error box.
   - It only throws on the main thread and only while `RunLoad()` is on the stack, tracked with a
     prefix and finalizer on `RunLoad`. The game reports `PROGRESS_STEP10` right after `RunLoad()`
     returns, outside its try/catch, so throwing there would crash.
   - `MySession.Load` marks the session `LoadFailed` and logs "Error during loading session" with the
     cancel exception before rethrowing. That is expected.
   - Cancelling happens between progress callbacks. A step that is already running, such as a voxel
     load or a script compile, finishes first.
2. **Phase 2:** a postfix on `MyGuiScreenLoading.Update` polls the key every frame after `RunLoad()`
   has ended, and calls the same `UnloadOnException(true)`. `MySessionLoader.Unload` also disposes
   `MyMultiplayer.Static`, which drops the server connection.
3. A postfix on `DrawInternal` draws the hint below the progress percentage.
4. The hold state resets in a postfix on the loading screen's constructor.

### Testing checklist

- [ ] Single player: cancel early (0–20%), mid-load, and while waiting at 100%.
- [ ] Multiplayer: cancel during the load and while waiting for streaming; check that rejoining works.
- [ ] After a cancel: load another world in the same game session and check that it loads cleanly
      (audio, HUD fade, input).
- [ ] A short tap of Escape does not cancel; Escape pressed in another window while the game loads.
- [ ] Hint text placement at 16:9 and ultrawide.

### Notes on the first analysis

- Confirmed: `MyGuiScreenLoading`, the `EnableInput(false)` call, `UnloadAndExitToMenu` as the failure
  path, the `LoadingProgress` steps, `MyEntityCreationThread` and `PendingReplicablesDone`.
- Correction: the main load is not background work that the screen sits on top of. It blocks the main
  thread, so the "add a cancel button" idea only works in phase 2. Phase 1 needs the progress-callback
  hook described above.
- `MyWorkshop.CancelToken` exists, but in `MySessionLoader` the blocking world-mod download
  (`DownloadWorldModsBlocking`) is only used by `LoadDedicatedSession`. It is not part of the client's
  loading screen.
