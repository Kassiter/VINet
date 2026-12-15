# VINet

[![license: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

**A .NET script host for GTA VI**, in the spirit of ScriptHookVDotNet for GTA V: write mods in C# (.NET
Framework 4.8), rebuild while the game runs, and the scripts reload by themselves.

VINet runs on top of [ScriptHookVI](https://github.com/nanoeray/ScriptHookVI). ScriptHookVI finds the game's
natives and runs `.asi` mods on the game's script thread; VINet is one such `.asi` that starts the .NET runtime
and gives C# scripts a typed way to call natives.

> **Status: early groundwork.** VINet works in game for a small set of natives and is meant as a base to build
> on together, not as a finished modding platform. Expect breaking changes. See [Status](#status).

## Status

Tested on GTA VI **1.0.2.1** (Xbox title build **930.048.020**) under **larp**, with ScriptHookVI v0.8.1.

What works in game:

- .NET Framework 4.8 starts inside the game and runs C# scripts every tick.
- **Hot reload**: rebuild `VINet.dll` while the game runs and the scripts reload (or press **Insert**).
  Scripts get `OnUnload` to clean up first.
- **Native calls** with typed argument layouts (`managed/Natives.cs`): about 110 natives, each marked
  *Confirmed* (called in game), *Observed* (hash in the game's table, layout read from the handler) or *Guess*.
  At start-up VINet logs any hash the game doesn't have.
- A small SHVDN-style API: `Game.PlayerPed`, `Ped`, `GameEntity`, `World.GetClosestPed`,
  `World.GetClosestVehicle`, ped tasks, relationship groups, groups, combat settings, model loading.
- **Coroutines**: write a scene as an iterator that yields what it waits for (`StartCoroutine`, `Wait.Ms`).
- **Async ped spawn as one call**: `World.RequestPed` loads the model, spawns, places and shows the ped.
- **Entity data**: key/value pairs on an entity handle, dropped when the entity goes away.
- **Weapons**: give a weapon to a ped and put it in hand (`WeaponGiver`).
- **Context prompt**: extra actions shown next to the game's own ped interaction prompt.
- **Script DLLs**: any `.dll` in `mods\VINet\scripts\` that references `VINet.Api` is loaded, and reloads with VINet.
- **Ped spawning.** GTA VI has no synchronous `CREATE_PED`; VINet calls the game's own ped request with its own
  callbacks (see [docs/ped-spawning.md](docs/ped-spawning.md)). Spawned peds are visible and act normally.
- An **overlay** (notifications, status panel) drawn in a click-through window over the game.
- An **offline test**: a fake ScriptHookVI drives VINet without the game (`build.bat test`).

Known gaps:

- Only one game build. Ped spawning and the memory helpers use addresses for build 930.048.020; VINet checks
  the code bytes at every address first and refuses (instead of crashing) on any other build.
- The API is tiny next to SHVDN's. Most natives have no layout yet.
- Deleting peds made by the async spawn is limited: `EntityDeleter` only uses the safe path by default
  (the direct game calls crashed in tests), so such peds are handed back to the game instead.
- No releases yet: build from source.

## Requirements

- Your own copy of the game, running on Windows under [larp](https://github.com/gamingwithhomie/larp) (or
  another runtime ScriptHookVI supports). This repository contains **no game files, code or assets**.
- [ScriptHookVI](https://github.com/nanoeray/ScriptHookVI) installed in the game folder (see its README).
- .NET Framework 4.8 (part of Windows 10/11).
- To build: Visual Studio 2022 with the C++ desktop workload (MSVC x64), and a **built** ScriptHookVI checkout
  (VINet links against its `sdk\main.h` and `out\ScriptHookVI.lib`).

## Build

```bat
git clone https://github.com/nanoeray/ScriptHookVI
cd ScriptHookVI && build.bat && cd ..
git clone https://github.com/Kassiter/VINet
cd VINet
build.bat            :: out\VINet.asi, out\VINet.Host.dll, out\VINet.dll
build.bat test       :: also builds and runs the offline test (prints PASS)
```

`build.bat` looks for ScriptHookVI in `..\ScriptHookVI`; set `SHVI_DIR` to use another folder.

## Install

Copy the build into its own mod folder, following ScriptHookVI's `mods\<ModName>\` rule:

```
<game>\mods\VINet\VINet.asi        native host (loaded by ScriptHookVI)
<game>\mods\VINet\VINet.Host.dll   stays loaded; owns the hot reload
<game>\mods\VINet\VINet.dll        the API and your scripts (hot-reloadable)
<game>\mods\VINet\VINet.pdb        optional: line numbers in error logs
```

Or let the build do it: `set VINET_MODDIR=<game>\mods\VINet` then `build.bat install`. With the game running,
only `VINet.dll`/`VINet.pdb` are replaced (they reload); a changed `VINet.asi` or `VINet.Host.dll` needs the
game closed.

In game, a notification *"VINet scripts loaded"* appears once you are in the world. VINet logs to
`mods\VINet\VINet.log` and to ScriptHookVI's log.

## Writing a script

```csharp
using VINet;

public sealed class Hello : Script
{
    public override void OnTick()
    {
        if (!Keys.JustPressed(0x7B)) return;                    // F12
        Ped me = Game.PlayerPed;
        UI.Notify("I am at " + me.Position);
        Ped near = World.GetClosestPed(me.Position, 10f);
        if (near != null && !near.IsPlayer) near.Task.FollowToOffsetOf(me, new Vector3(1.5f, -1.5f, 0), 2f, 1f);
    }

    public override void OnUnload() { /* delete what you created */ }
}
```

Put the file in `managed\` (or `managed\Samples\`), add it in `Runtime.Start`, and run `build.bat install`.
`managed/Samples/Samples.cs` has worked examples (position logger, ped spawn test on F9/F10/F11, follower
test on F7/F8).

Calling a native that has no wrapper yet:

```csharp
// layout: one code per argument, '>' then the return code (see the top of Natives.cs)
var MY_NATIVE = new NativeInfo("MY_NATIVE", 0x0123456789ABCDEF, "eb>i", Confidence.Guess);
int value = Native.Invoke(MY_NATIVE, me.Handle, true).Int;
```

GTA VI entity handles are **16 bytes** (`Entity`), and vectors usually take two slots. Get a layout wrong and
the game can crash, so new natives start as `Guess` and VINet logs each call's name before making it.

## How it works

```
ScriptHookVI ──loads──> mods\VINet\VINet.asi ──starts .NET──> VINet.Host.dll ──AppDomain──> VINet.dll
                        (native, C++)                         (stays loaded)                 (API + scripts)
```

- **Threads.** ScriptHookVI runs mods on a fiber that hops between the game's script threads, and the CLR
  cannot run on such a fiber. So managed code runs on VINet's own thread, and the script fiber serves it:
  each tick it wakes the managed thread, then runs every native the managed side asks for on the game
  thread until the tick is done. The game thread waits meanwhile, so natives are still only called from
  the game's script thread. Details at the top of `native/VINet.cpp`.
- **Hot reload.** `VINet.Host.dll` loads `VINet.dll` from a copy of its bytes into a child AppDomain, so the
  file is never locked. When it changes (or on Insert), the host calls `OnUnload`, unloads the domain and
  loads the new one.
- **Ped spawning** and the `Mem` helpers call into the game's own code at fixed addresses; see
  [docs/ped-spawning.md](docs/ped-spawning.md). Native notes: [docs/natives.md](docs/natives.md).

## Contributing

Help is very welcome: natives and their layouts, API wrappers, a script loader, other game builds, docs.
Read [CONTRIBUTING.md](CONTRIBUTING.md) first; in short, no game files, no data copied from unlicensed
sources, and test in game before marking a native Confirmed.

## Credits

- [ScriptHookVI](https://github.com/nanoeray/ScriptHookVI) (MIT) by nanoeray and contributors: the script hook
  VINet is built on, and the model for its overlay and vehicle-spawn approach.
- [ScriptHookVDotNet](https://github.com/scripthookvdotnet/scripthookvdotnet): the idea and the API shape.
- The modpapi NativeDB (CC BY 4.0): names for many of the natives in `managed/Natives.cs`; every hash is
  checked against the game's own table and layouts are read from the game's handlers.
- [larp](https://github.com/gamingwithhomie/larp) / [VIctory](https://github.com/Marvisak/VIctory): the runtime
  VINet is tested on.

## Disclaimer

VINet is a fan-made, single-player modding tool. It is not affiliated with or endorsed by Rockstar Games or
Take-Two Interactive. It contains no game files, code or assets, and you need your own copy of the game. Don't
use it online.

## Licence

MIT. See [LICENSE](LICENSE).
