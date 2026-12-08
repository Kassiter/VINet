# Contributing to VINet

Thanks for helping. VINet is young, so almost everything is open: natives, API, tooling, docs.

## Ground rules

1. **No game files.** Never commit anything from the game: executables, `.rpf` contents, dumps, decompiled or
   disassembled code, scripts, models, textures, audio. Addresses, offsets, hashes and short code-byte
   signatures (used only to check the build) are fine.
2. **No data copied from unlicensed sources.** Several community native lists (for example the
   gta6-modding-sdk index) have no licence, and some native databases have unclear terms. You can *read* them
   as a reference, but don't paste their tables, names lists, descriptions or generated files into this
   repository. Work out what you add yourself (handler code, ScriptHookVI's trace, testing in game) and say
   how in the pull request. Code from a licensed project needs a compatible licence and its notice kept.
3. **Single player only.** Nothing that touches online play, anti-cheat or other players.
4. **Game hashes only.** Use the hash the game's own handler stores (what ScriptHookVI looks up). Some lists
   use other hashes for the same native; VINet logs `native missing: ...` at the first tick for any hash the
   game's table doesn't have.

## Adding a native

1. Add a `NativeInfo` to `managed/Natives.cs` (name, game hash, layout, confidence) and to `N.All`.
2. Start at `Confidence.Guess` or `Observed`. Mark it `Confirmed` only after calling it in game and seeing
   the effect you expect. Say in the pull request what you tested and on which build.
3. Wrap it in the API (`managed/VINet.cs`) if scripts will want it, SHVDN-style where that fits.

Layout codes are listed at the top of `Natives.cs`. Entity handles are 16 bytes (`e`), vectors usually two
slots (`w`); a wrong layout can crash the game, so keep `Native.TraceCalls` on while testing.

## Building and testing

- `build.bat test` must print `PASS` (it needs no game). If you add natives the samples call, teach
  `test/fake_shvi.cpp` about them when it makes sense.
- Test in game when you change anything that calls into the game. Include the relevant part of `VINet.log`
  in the pull request.
- Changes to `native/VINet.cpp` or `host/Host.cs` need a game restart; `managed/` changes hot-reload.

## Code style

- Keep to what's there: C# 7.3 for .NET Framework 4.8 (built with `csc`, no project files yet), C++17 with
  MSVC, static CRT.
- Explain *why* in comments, especially for game internals (which function, which build, how you found it).
- Game addresses go through the build check in `native/VINet.cpp` (`g_pedSigs`): add the address and its
  first bytes there, so other builds refuse instead of crashing.
- Small pull requests with one topic each are easiest to review.

## Good first issues

- A `scripts\` folder loader: find `Script` subclasses in DLLs or `.cs` files instead of listing them in
  `Runtime.Start`.
- More API wrappers for natives already in `Natives.cs` (vehicles, models, visibility).
- Confirm *Observed* natives in game and promote them.
- Make `Delete` actually remove spawned peds; find the facing that matches `GET_ENTITY_HEADING`.
- A project file (`.csproj` / `.vcxproj`) next to `build.bat` for IDE users.

## Reporting bugs

Open an issue with: game build, runtime (larp version), ScriptHookVI version, what you did, and
`mods\VINet\VINet.log` plus `mods\ScriptHookVI\ScriptHookVI.log`. Remove anything personal from logs first.

By contributing you agree that your contribution is licensed under this repository's licence.
