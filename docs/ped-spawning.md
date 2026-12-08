# Spawning peds in GTA VI (findings, build 1.0.2.1 / title 930.048.020)

## Short version

GTA VI has no synchronous `CREATE_PED`. Every entity-creating script native found so far is
**asynchronous**: it takes a script callback (a function in the calling script's own program) and
returns a request/promise id; the entity arrives later through the callback. A mod has no script
program, so it can't supply that callback and can't use these natives. ScriptHookVI's trainer hit
the same wall for vehicles and calls the game's internal request function instead, with its own
callbacks. Peds need the same approach.

## The ped create native (game hash C66E5C39D8F38065)

Handler 0x144bf31a0 -> command 0x144c0c590. Slots:

| slot | read as | meaning (best reading) |
|---|---|---|
| 0-1 | 16 bytes, passed by pointer | an **entity**: converted by 0x140d35050 (handle -> entity); its transform (`[ent+0x40..0x70]`) places the new ped. "Create ped at/in entity". |
| 2 | u32 | **spec hash**, looked up in table 0x1401a3430; the record's first field is the model hash. |
| 3 | int | unknown (seat or variation?) |
| 4, 5, 6 | bool | flags |
| 7 | qword | promise/callback data |
| 8 | int | **script function** of the calling script (resolved against the current script thread's program by 0x14192d3c0) - the completion callback. This is what a mod cannot supply. |

Returns 8 bytes: the request/promise id.

Inside, the async branch builds a descriptor (init 0x1409ac2e0; `[d]=1 (word)`, `[d+4]=7`,
`[d+8]=6` = entity type ped, flags at +0x60/61/64/69/6d, model info at +0x98, +0xa0, +0x154,
+0x158) and three closures (done / fail / still-wanted), then calls the **ped request function**:

    int 0x140c4ff40(Closure* done, Closure* fail, Closure* wanted, Desc* d, short 1, void* zeros32)
    -> request id, or -1

and records the id in the script-promise table (global 0x14aad3cd0, insert 0x141dfada0).

The vehicle path (ScriptHookVI trainer, `SpawnVehicle`) is the same shape:
`0x1407920b0(done, fail, desc, wanted)`.

## Other async creators (same callback design)

Found by "reaches the script-promise table": `_CREATE_GUARD_ZONE_FOR_ENTITY`, perschar natives near
`_DELETE_PERSCHAR` (`84FAC91ED5FE7B56`, `C3A8018F37C83A00`: id, position, heading, flags, callback,
...), and five more unnamed ones. Model/spec loading natives are synchronous and usable (see
natives.md).

## Result (2026-12-07): working

`World`/`SpawnTest` (managed/Samples) experiment 0 ("async request") spawns visible, working peds:

1. `vnSpawnPedAsync` (VINet.asi) builds the descriptor as the command above does (+0x60/61/64/69/6d,
   appearance at +0x98, spec at +0xa0, script-thread value at +0x154) and calls 0x140c4ff40 with our
   own closures: done (records the ped; ctx copied by 0x145f18a20), fail, wanted (always true; ctx
   copied by 0x141b7b630). Destroy = 0x140004380 (`ret`). The game calls "done" 1-7 ticks later.
2. Managed code polls `vnSpawnPedPoll`, which turns the ped into a handle (0x1402a6520).
3. The request places the ped **at the reference entity** (the player), ignoring our transform, so
   the ped is moved with SET_ENTITY_COORDS afterwards.
4. **The ped is hidden until the camera looks away** (no pop-in): bit 0x40 of byte +0x19 of the
   entity record (the 0x100-byte record from 0x1404372d0). Clearing it shows the ped at once. This
   was the whole "invisible ped" problem - the peds were fine, just created in view.

Other findings on the way:

- 0x140d35050 is handle -> **vehicle** (0x1404372d0 + a type check). C66E5C39D8F38065 is "create
  ped inside vehicle"; slot 0-1 is the vehicle. 0x1404372d0 is the generic handle -> entity record.
- Entity record (0x100 bytes, pooled): +0x00 vtable, +0x19 flags (0x40 = hidden until off-screen),
  +0x40/+0x50/+0x60 matrix rows, +0x70 position. **Row +0x50 is the facing direction.**
- GET_ENTITY_HEADING (BA3B... / the "heading" native we use) does not match the facing direction;
  use row +0x50 instead. The spawned ped's own facing still uses it (wrong).
- Deleting spawned peds (our Delete) doesn't remove them; they stay in the world.
- The spec chosen for a model (first match in the spec table) works; the model key FBF1DAE41545B75D
  is shared by the player and many ambient peds.

## Plan (original)

1. Port the trainer's vehicle approach to peds in VINet's native side: fill the descriptor the way
   the command above does, call 0x140c4ff40 with our own done/fail/wanted closures (wanted always
   true, done records the entity pointer), turn the entity pointer into a 16-byte handle with
   0x1402a6520(entity, out, 2). Check code bytes at every address first (as the trainer does) so a
   different build refuses instead of crashing.
2. Start from the "at entity" form: spawn next to the player using the player ped as the entity.
3. Expose `World.CreatePedAsync(spec, near)` in VINet; test with a key in game.
4. Later: the coordinate form (perschar creators) and a proper spec <-> model mapping.
