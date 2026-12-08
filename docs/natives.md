# Natives VINet knows (GTA VI build 1.0.2.1)

The natives VINet's API and samples call, starting with "a ped joins the player and follows" (`RecruitTest` in `managed/Samples/Samples.cs`: F7 recruit the closest ped within 10 m, F8 release). Source of truth in code: `managed/Natives.cs`.

## How GTA VI passes arguments (build 1.0.2.1)

Each native argument is one or more 8-byte slots:

- **Entity handles are 16 bytes (2 slots)** and opaque. Pass them back exactly as returned. A low half of 0 means "no entity".
- **Vectors are usually packed into 2 slots** (`{x, y}`, `{z, 0}`); a few natives take 3 float slots. This is decided per native.
- int, hash, float and bool are 1 slot each. Out-pointers (`Entity*`, `int*`) are 1 slot pointing at a 16-byte buffer.
- Some natives have extra filler slots GTA V didn't have (`q`).

Names are the community's names (mostly GTA V's names for the same natives). Hashes are the game's own. Argument layouts come from reading each native's handler code, and are checked in game before they are marked Confirmed. The community gta6-modding-sdk index was used as a reference while doing this; it has no licence, so **nothing is copied from it** and nothing from it should be pasted into this repository.

## Hashes: use the game's, not the SDK's

Each handler in the game stores its own 64-bit hash (what ScriptHookVI's `nativeCall` looks up). The gta6-modding-sdk index lists a **different** hash for every handler: none of its 6,842 hashes are in the game's table. Matching by handler address translates 6,828 of them (with a local script that is not part of this repository). Every hash in our table is the game's own, and VINet logs `native missing: ...` at the first tick for any hash the game doesn't have.

## Table

| Native | Hash | Layout | Confidence |
|---|---|---|---|
| PLAYER_PED_ID | 6471F11FF69D8A77 | `>e` | Confirmed (ScriptHookVI) |
| GET_ENTITY_COORDS | 6C660BB25792A0F9 | `eb>w` | Confirmed (ScriptHookVI) |
| GET_ENTITY_HEADING | 91D0AAF83DCF226A | `e>f` | Confirmed (ScriptHookVI) |
| GET_ENTITY_HEALTH | 158C3F087DC97878 | `e>i` | Confirmed (ScriptHookVI) |
| GET_ENTITY_MODEL | 6DEF2C9A2589560C | `e>u` | Confirmed in game |
| IS_ENTITY_DEAD | 18AFB44582A4E077 | `e>b` | Confirmed in game |
| SET_ENTITY_AS_MISSION_ENTITY | F7D1A79123E63D77 | `ebb>n` | Confirmed in game |
| SET_ENTITY_AS_NO_LONGER_NEEDED | E9D4698BB68E2D07 | `X>n` | Confirmed in game |
| DELETE_ENTITY | 42E65B68B32C7387 | `X>n` | Observed |
| IS_PED_A_PLAYER | 73934974EDACB3CB | `e>b` | Confirmed in game |
| IS_PED_HUMAN | 566D8862467FF9E2 | `e>b` | Confirmed in game |
| IS_PED_DEAD_OR_DYING | 7736AFC7CCE82124 | `eb>b` | Observed |
| GET_CLOSEST_PED | 58807E9B3CC54789 | `wfbbEbbbi>b` | Confirmed in game (extra bool vs GTA V) |
| SET_BLOCKING_OF_NON_TEMPORARY_EVENTS | 9268240B607556B2 | `eb>n` | Confirmed in game |
| SET_PED_KEEP_TASK | F043FD1068E2C789 | `eb>n` | Confirmed in game |
| SET_PED_COMBAT_ATTRIBUTES | F86A1FE660886B8C | `eib>n` | Observed |
| GET_PED_RELATIONSHIP_GROUP_HASH | 9D26A0FB82422FB7 | `e>u` | Confirmed in game |
| SET_PED_RELATIONSHIP_GROUP_HASH | 7D62226D37F58B53 | `eu>n` | Confirmed in game |
| SET_RELATIONSHIP_BETWEEN_GROUPS | C8A5C85240DA1476 | `iuu>n` | Observed |
| GET_PED_GROUP_INDEX | 4B18598A0E9D1ECC | `e>i` | Confirmed in game |
| SET_PED_AS_GROUP_MEMBER | 9A24CE4A60CB7F01 | `eiq>n` | Confirmed in game |
| REMOVE_PED_FROM_GROUP | 04EB943D128BFF80 | `e>n` | Confirmed in game |
| TASK_FOLLOW_TO_OFFSET_OF_ENTITY | CA847381CFB51BD1 | `eewfifbbbbbb>n` | Confirmed in game |
| CLEAR_PED_TASKS | E9500D321E10C3ED | `ebb>n` | Confirmed in game |

"Observed" = the hash is in the game's native table and the layout comes from the handler's argument reads; we haven't called it in game yet. "Confirmed in game" = called by VINet in game on 2026-12-07 (F7 recruit: the ped joined the player's relationship group and followed). F8 release confirmed too (the ped left).

## Gaps found

- **No named `CREATE_PED`** (see ped-spawning.md: creation is async, callback-based). Static search of the game code (handlers that reach both the model lookup `0x1400bf810` and the entity-handle maker `0x1402a6520`, with a ped-type check `== 6`) leaves one candidate: game hash `C66E5C39D8F38065` (SDK `N_270C7F9A3991A3C6`). Its arguments: 16 bytes (vector or entity), a **spec hash**, int, 3 bools, a qword, an int. It returns 8 bytes, not a 16-byte entity. The spec hash goes through a table (`0x1401a3430`) whose record starts with the model hash, so GTA VI spawns peds from specs, not raw models. Next: record real calls with ScriptHookVI's trace (`trace=1`) during a scene that spawns peds, then try it.
- **Models found:** `REQUEST_MODEL 9DB903CF05D701C5 (ub)`, `HAS_MODEL_LOADED 622A2E49ED7C4747`, `SET_MODEL_AS_NO_LONGER_NEEDED D742B065B5269106`, `IS_MODEL_VALID F848F103C6D37271`, plus four "spec" twins taking a spec hash (`REQUEST_SPEC DF53BC95D788C9F5`, `HAS_SPEC_LOADED 6123E19EF13A5583`, `IS_SPEC_VALID B48A4EDED52CC46D`, `SET_SPEC_AS_NO_LONGER_NEEDED FA3EA7E79BDE845D`; names ours).
- **No `GIVE_WEAPON_TO_PED`**: only `_GIVE_WEAPON_COLLECTION_TO_PED` (`euq>n`). Weapons in VI look inventory-based (`INVENTORY`, `ITEMDATABASE` namespaces).
- `TASK_COMBAT_HATED_TARGETS` has an odd layout (`efqfqqqqf`); left out until checked. Group membership should make followers fight anyway (it does in GTA V).
- Blips: `BLIP_ADD_FOR_ENTITY(Hash style, Entity)` needs a GTA VI blip style hash; none known yet.
