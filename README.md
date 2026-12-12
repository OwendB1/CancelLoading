<img src="assets/icon.svg" width="64" height="64" alt="">

# Cancel Loading

Space Engineers (SE1) client plugin for [Pulsar](https://github.com/SpaceGT/Pulsar): abort a world or server
load from the loading screen and drop back to the main menu, for when you misclicked.

Status: **implemented, not yet tested in game.**

## Usage

On the loading screen, hold **Escape** for one second to cancel and return to the main menu.
A hint at the bottom of the loading screen shows the key and the hold progress.

Settings (Pulsar plugin list → Cancel Loading → config):

| Option | Default | Meaning |
|---|---|---|
| Enabled | on | Turn the feature on or off |
| Cancel key | Escape | Key (with optional Ctrl/Alt/Shift) to hold |
| Hold time | 1 s | How long to hold the key; 0 cancels on the first press |
| Show hint | on | Show the hint text on the loading screen |

Key presses only count while the game window is focused. You can let go of the key once the hint
says "Cancelling...".

### What happens when you cancel

The game loads a world in one go and can only be stopped between steps, so when the cancel lands
depends on what is loading at that moment:

| What is loading when the hold completes | What happens |
|---|---|
| Mods, definitions, scripts, planets and voxels | Back to the menu after the current step (one mod's scripts, one planet) |
| Entities (grids, characters, floating objects) | Entity loading runs in parallel and can't be stopped, so it finishes first, then back to the menu |
| Final setup after entities | Back to the menu at the next step |
| 100%, waiting for the world, the server or terrain | Back to the menu right away |

In every case:

- **The world is not saved.** Nothing you cancel writes to the save.
- **Continue is kept.** The main menu's Continue button still opens the world or server you played
  before the misclick. See [Limitations](#limitations).
- **Multiplayer:** the connection to the server is dropped, like a normal disconnect.

## Limitations

- A step that is already running can't be interrupted: one mod's script compile, one planet or voxel
  map, or the entity load. Big worlds and heavy mod lists can take a while to reach the next step.
- Only the loading screen is covered. Connecting to a server and downloading its world happen earlier,
  on the game's own screens, which have their own Cancel button.
- The hold only counts while the game window is focused.
- During the blocking part of the load the screen only redraws when the percentage changes, so the
  hint's hold progress can jump.
- Restoring Continue also updates the Steam Cloud copy when "save last session to cloud" is on. If
  Steam is offline, the cloud copy may keep the cancelled world (written to the game log).
- Text is English only.

## Development

Started from [CometWorks/client-plugin-template](https://github.com/CometWorks/client-plugin-template)
(commit `dd13b6e`), with the unused parts (preloader, transpiler and publicizer tooling, setup script,
examples) removed. See the template for its full guide.

- Build: `dotnet build` (on Linux only `net10.0` is built).
- Game path: `Bin64` is auto-detected from Steam. To override it, create `Directory.Build.props.user`
  (not committed) with `<Project><PropertyGroup><Bin64>...</Bin64></PropertyGroup></Project>`.
- Testing: add the repository as a Pulsar dev folder (start Pulsar with `-sources`, Sources button,
  `CancelLoading.xml`), so Pulsar compiles it from source on game start. Setting `<Pulsar>` in
  `Directory.Build.props.user` makes each build copy the DLL into Pulsar's `Local` folder instead;
  don't enable both, or the patches run twice.
- Plugin version: `Version.Build.props`. PluginHub registration: `CancelLoading.xml`.
- Code:
  - `ClientPlugin/LoadingCancel.cs`: hold-to-cancel state and the key-watching timer thread
  - `ClientPlugin/CancelActions.cs`: carries out a cancel
  - `ClientPlugin/LastSessionGuard.cs`: keeps the Continue target
  - `ClientPlugin/Patches/LoadingScreenPatches.cs`: the Harmony patches, one class per feature
  - `ClientPlugin/Plugin.cs`: applies the patches, `ClientPlugin/Config.cs`: settings
  - `ClientPlugin/Settings/`: the template's settings dialog generator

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

1. **Key watching:** while a world loading screen is open, a 30 ms timer thread reads the cancel key
   directly through the platform's async key state (`MyVRage.Platform.Input2.GetAsyncKeyStates`, the
   same call `MyGuiLocalizedKeyboardState` uses), because `MyInput` is disabled and the main thread is
   blocked. It measures the hold continuously and sets a `Requested` flag once it completes.
   - Keys only count while `MyVRage.Platform.Windows.Window.IsActive`. On Windows the key state is
     global (`GetAsyncKeyState`) and focus comes from the foreground window. With Linux compat both come
     from the SDL render thread, which keeps processing events while the main thread is blocked.
   - Only screens loading a `MyGuiScreenGamePlay` are watched. The main menu's inventory scene also
     uses a loading screen and is skipped. Watching starts in a constructor postfix and stops in
     `OnClosed`.
2. **Phase 1:** a postfix on the private `MyGuiScreenLoading.SetProgress(float)`, which every progress
   callback ends in, throws `LoadingCancelledException` once a cancel is requested. `RunLoad()` catches
   it and takes the failure path above. A prefix on `OnLoadException` runs `UnloadOnException(true)`
   without the error box.
   - It only throws on the main thread and only while `RunLoad()` is on the stack, tracked with a
     prefix and finalizer on `RunLoad`. The game reports `PROGRESS_STEP10` right after `RunLoad()`
     returns, outside its try/catch, so throwing there would crash.
   - During entity loading the callback runs inside a parallel task. `MyEntities.Load` catches the
     exception and the game throws "error loading entities" instead. So once the cancel has been
     thrown, `OnLoadException` treats any load failure as the cancel.
   - `MySession.Load` marks the session `LoadFailed` and logs "Error during loading session" with the
     cancel exception before rethrowing. That is expected.
   - A step that is already running, such as a voxel load or a script compile, finishes first.
   - Cancelling before `MySession.Load` reaches `SaveLastSessionInfo` keeps the "Continue" target on the
     previous world.
3. **Phase 2:** a postfix on `MyGuiScreenLoading.Update` calls the same `UnloadOnException(true)` when a
   cancel is requested after `RunLoad()` has ended. It also catches a cancel the game swallowed during
   the load. `MySessionLoader.Unload` disposes `MyMultiplayer.Static`, which drops the server connection.
4. A postfix on `DrawInternal`, which `DrawLoading` also calls, draws the hint below the progress
   percentage, so it updates during the blocking load as well.
5. **Continue target:** the game writes `LastSession.sbl` (and its Steam Cloud copy) near the end of
   `MySession.Load` for single player, and in `MyGuiScreenJoinGame` / `MyGuiScreenServerConnect` when
   the player clicks Join, before loading starts. A prefix on both `MyLocalCache.SaveLastSessionInfo`
   overloads snapshots the file before the first write of a load attempt. A cancel writes the snapshot
   back, or deletes the file if there was none. Closing a world loading screen without a cancel drops the
   snapshot. Writes while playing (saving the game) are ignored.
6. **Per-feature patching:** each patch class is one feature, and `Plugin.ApplyPatches` patches them one
   by one with a try/catch, so a game update that breaks one hook only turns off that feature (logged).
   - Without `LoadingScreenLifecyclePatch` or `UnloadOnException` nothing can work, so the plugin
     removes its own patches.
   - `LoadPhaseThrowPatch` is only applied if `LoadPhaseCancelPatch` is, so the cancel exception never
     reaches the player as an error box.

### Testing checklist

- [ ] Single player: cancel early (0–20%), mid-load, and while waiting at 100%.
- [ ] Multiplayer: cancel during the load and while waiting for streaming; check that rejoining works.
- [ ] After a cancel: load another world in the same game session and check that it loads cleanly
      (audio, HUD fade, input).
- [ ] A short tap of Escape does not cancel.
- [ ] Holding Escape in another window (game unfocused) does not cancel, on Windows and on Linux.
- [ ] Cancel during entity loading of a large world: no error box.
- [ ] Main menu inventory scene: no hint, Escape does nothing.
- [ ] Continue after a cancelled single player load (early, and at 100%): opens the previous world.
- [ ] Continue after a cancelled server join: opens the previous world or server.
- [ ] Continue after a load that went through: opens the new world.
- [ ] Hint text placement at 16:9 and ultrawide.

### Notes on the first analysis

- Confirmed: `MyGuiScreenLoading`, the `EnableInput(false)` call, `UnloadAndExitToMenu` as the failure
  path, the `LoadingProgress` steps, `MyEntityCreationThread` and `PendingReplicablesDone`.
- Correction: the main load is not background work that the screen sits on top of. It blocks the main
  thread, so the "add a cancel button" idea only works in phase 2. Phase 1 needs the hooks described
  above.
- `MyWorkshop.CancelToken` exists, but in `MySessionLoader` the blocking world-mod download
  (`DownloadWorldModsBlocking`) is only used by `LoadDedicatedSession`. It is not part of the client's
  loading screen.
