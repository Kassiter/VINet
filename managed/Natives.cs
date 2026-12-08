// GTA VI 1.0.2.1 natives used by VINet so far: hash, argument layout, and how sure we are.
//
// Layout string: one code per argument, then '>' and the return code.
//   e  entity handle, 2 slots (16 bytes, pass back exactly as returned)
//   w  vector, 2 slots ({x, y} then {z, 0})
//   i  int, 1 slot (sign-extended)     u  hash / uint, 1 slot (zero-extended)
//   f  float, 1 slot                    b  bool, 1 slot
//   q  unused filler slot (0)           E / X  pointer to a 16-byte entity buffer (out / in-out)
//   I  pointer to an int (out)          n  no return value
//   K  64-bit value, 1 slot (ulong)
//
// Confidence:
//   Confirmed  - used successfully in game by ScriptHookVI (its built-in table) or by us.
//   Observed   - the hash is in the game's native table and the layout comes from the handler's own
//                argument reads. Not yet called by us.
//
// Hashes are the ones stored in the game's own handlers (what ScriptHookVI's nativeCall looks up).
// Community native lists may use other hashes for the same handlers: never paste a hash here without
// checking it is in the game's own table (VINet logs "native missing" at the first tick otherwise).
//   Guess      - name or layout inferred only.
// Names are community names. Hashes are tied to build 1.0.2.1.
namespace VINet
{
    public enum Confidence { Guess, Observed, Confirmed }

    public sealed class NativeInfo
    {
        public readonly string Name; public readonly ulong Hash; public readonly string Layout; public readonly Confidence Confidence;
        public NativeInfo(string name, ulong hash, string layout, Confidence c) { Name = name; Hash = hash; Layout = layout; Confidence = c; }
    }

    public static class N
    {
        // Player
        public static readonly NativeInfo PLAYER_PED_ID = new NativeInfo("PLAYER_PED_ID", 0x6471F11FF69D8A77, ">e", Confidence.Confirmed);
        public static readonly NativeInfo GET_PLAYER_PED = new NativeInfo("GET_PLAYER_PED", 0x2DFE46C8D8A0DAA1, "i>e", Confidence.Observed);

        // Entity
        public static readonly NativeInfo GET_ENTITY_COORDS = new NativeInfo("GET_ENTITY_COORDS", 0x6C660BB25792A0F9, "eb>w", Confidence.Confirmed);
        public static readonly NativeInfo GET_ENTITY_HEADING = new NativeInfo("GET_ENTITY_HEADING", 0x91D0AAF83DCF226A, "e>f", Confidence.Confirmed);
        public static readonly NativeInfo GET_ENTITY_HEALTH = new NativeInfo("GET_ENTITY_HEALTH", 0x158C3F087DC97878, "e>i", Confidence.Confirmed);
        public static readonly NativeInfo GET_ENTITY_MODEL = new NativeInfo("GET_ENTITY_MODEL", 0x6DEF2C9A2589560C, "e>u", Confidence.Confirmed);
        public static readonly NativeInfo IS_ENTITY_DEAD = new NativeInfo("IS_ENTITY_DEAD", 0x18AFB44582A4E077, "e>b", Confidence.Confirmed);
        public static readonly NativeInfo SET_ENTITY_AS_MISSION_ENTITY = new NativeInfo("SET_ENTITY_AS_MISSION_ENTITY", 0xF7D1A79123E63D77, "ebb>n", Confidence.Confirmed);
        public static readonly NativeInfo SET_ENTITY_AS_NO_LONGER_NEEDED = new NativeInfo("SET_ENTITY_AS_NO_LONGER_NEEDED", 0xE9D4698BB68E2D07, "X>n", Confidence.Confirmed);
        public static readonly NativeInfo DELETE_ENTITY = new NativeInfo("DELETE_ENTITY", 0x42E65B68B32C7387, "X>n", Confidence.Observed);

        // Ped
        public static readonly NativeInfo IS_PED_A_PLAYER = new NativeInfo("IS_PED_A_PLAYER", 0x73934974EDACB3CB, "e>b", Confidence.Confirmed);
        public static readonly NativeInfo IS_PED_HUMAN = new NativeInfo("IS_PED_HUMAN", 0x566D8862467FF9E2, "e>b", Confidence.Confirmed);
        public static readonly NativeInfo IS_PED_DEAD_OR_DYING = new NativeInfo("IS_PED_DEAD_OR_DYING", 0x7736AFC7CCE82124, "eb>b", Confidence.Observed);
        public static readonly NativeInfo GET_CLOSEST_PED = new NativeInfo("GET_CLOSEST_PED", 0x58807E9B3CC54789, "wfbbEbbbi>b", Confidence.Confirmed);
        public static readonly NativeInfo SET_BLOCKING_OF_NON_TEMPORARY_EVENTS = new NativeInfo("SET_BLOCKING_OF_NON_TEMPORARY_EVENTS", 0x9268240B607556B2, "eb>n", Confidence.Confirmed);
        public static readonly NativeInfo SET_PED_KEEP_TASK = new NativeInfo("SET_PED_KEEP_TASK", 0xF043FD1068E2C789, "eb>n", Confidence.Confirmed);
        public static readonly NativeInfo SET_PED_COMBAT_ATTRIBUTES = new NativeInfo("SET_PED_COMBAT_ATTRIBUTES", 0xF86A1FE660886B8C, "eib>n", Confidence.Observed);

        // Relationships and groups
        public static readonly NativeInfo GET_PED_RELATIONSHIP_GROUP_HASH = new NativeInfo("GET_PED_RELATIONSHIP_GROUP_HASH", 0x9D26A0FB82422FB7, "e>u", Confidence.Confirmed);
        public static readonly NativeInfo SET_PED_RELATIONSHIP_GROUP_HASH = new NativeInfo("SET_PED_RELATIONSHIP_GROUP_HASH", 0x7D62226D37F58B53, "eu>n", Confidence.Confirmed);
        public static readonly NativeInfo SET_RELATIONSHIP_BETWEEN_GROUPS = new NativeInfo("SET_RELATIONSHIP_BETWEEN_GROUPS", 0xC8A5C85240DA1476, "iuu>n", Confidence.Observed);
        public static readonly NativeInfo GET_PED_GROUP_INDEX = new NativeInfo("GET_PED_GROUP_INDEX", 0x4B18598A0E9D1ECC, "e>i", Confidence.Confirmed);
        public static readonly NativeInfo SET_PED_AS_GROUP_MEMBER = new NativeInfo("SET_PED_AS_GROUP_MEMBER", 0x9A24CE4A60CB7F01, "eiq>n", Confidence.Confirmed);
        public static readonly NativeInfo REMOVE_PED_FROM_GROUP = new NativeInfo("REMOVE_PED_FROM_GROUP", 0x04EB943D128BFF80, "e>n", Confidence.Confirmed);

        // Tasks
        public static readonly NativeInfo TASK_FOLLOW_TO_OFFSET_OF_ENTITY = new NativeInfo("TASK_FOLLOW_TO_OFFSET_OF_ENTITY", 0xCA847381CFB51BD1, "eewfifbbbbbb>n", Confidence.Confirmed);
        public static readonly NativeInfo CLEAR_PED_TASKS = new NativeInfo("CLEAR_PED_TASKS", 0xE9500D321E10C3ED, "ebb>n", Confidence.Confirmed);

        // Models (handler code wraps the same commands as IS_MODEL_VALID / model lookup 0x1400bf810).
        public static readonly NativeInfo IS_MODEL_VALID = new NativeInfo("IS_MODEL_VALID", 0xF848F103C6D37271, "u>b", Confidence.Observed);
        public static readonly NativeInfo REQUEST_MODEL = new NativeInfo("REQUEST_MODEL", 0x9DB903CF05D701C5, "ub>n", Confidence.Observed);
        public static readonly NativeInfo HAS_MODEL_LOADED = new NativeInfo("HAS_MODEL_LOADED", 0x622A2E49ED7C4747, "u>b", Confidence.Observed);
        public static readonly NativeInfo SET_MODEL_AS_NO_LONGER_NEEDED = new NativeInfo("SET_MODEL_AS_NO_LONGER_NEEDED", 0xD742B065B5269106, "u>n", Confidence.Observed);
        // Vehicles, coordinates, visibility (spawn test).
        public static readonly NativeInfo GET_CLOSEST_VEHICLE = new NativeInfo("GET_CLOSEST_VEHICLE", 0xC9BAE7E4AD0BA2FC, "wfui>e", Confidence.Observed);
        public static readonly NativeInfo IS_VEHICLE_SEAT_FREE = new NativeInfo("IS_VEHICLE_SEAT_FREE", 0x355B131B1FAD3E4E, "ei>b", Confidence.Observed);
        public static readonly NativeInfo GET_VEHICLE_MAX_NUMBER_OF_PASSENGERS = new NativeInfo("GET_VEHICLE_MAX_NUMBER_OF_PASSENGERS", 0xEA19D1F9563AA0E3, "e>i", Confidence.Observed);
        // ScriptHookVI's in-game-tested teleport (its trainer uses it on the player).
        public static readonly NativeInfo SET_ENTITY_COORDS = new NativeInfo("SET_ENTITY_COORDS", 0xA3DF0FC3F6E71CA9, "ewfbbf>n", Confidence.Confirmed);
        public static readonly NativeInfo SET_ENTITY_HEADING = new NativeInfo("SET_ENTITY_HEADING", 0xBA3B9AE430D463F9, "ef>n", Confidence.Observed);
        public static readonly NativeInfo DOES_ENTITY_HAVE_DRAWABLE = new NativeInfo("DOES_ENTITY_HAVE_DRAWABLE", 0x5650E9B5DFB780F2, "e>b", Confidence.Observed);
        public static readonly NativeInfo IS_ENTITY_VISIBLE = new NativeInfo("IS_ENTITY_VISIBLE", 0x805BFB3500369134, "e>b", Confidence.Observed);
        public static readonly NativeInfo SET_ENTITY_VISIBLE = new NativeInfo("SET_ENTITY_VISIBLE", 0x37B27ED0E86B4B03, "eb>n", Confidence.Observed);
        // Same natives with the whole 64-bit model key in the slot (GTA VI model keys can be 64-bit).
        public static readonly NativeInfo REQUEST_MODEL_RAW = new NativeInfo("REQUEST_MODEL", 0x9DB903CF05D701C5, "Kb>n", Confidence.Observed);
        public static readonly NativeInfo HAS_MODEL_LOADED_RAW = new NativeInfo("HAS_MODEL_LOADED", 0x622A2E49ED7C4747, "K>b", Confidence.Observed);
        // "Spec" twins: same commands, but the argument is a spec hash looked up in table 0x1401a3430
        // whose record starts with the model hash. Names are ours.
        public static readonly NativeInfo REQUEST_SPEC = new NativeInfo("REQUEST_SPEC", 0xDF53BC95D788C9F5, "u>n", Confidence.Guess);
        public static readonly NativeInfo HAS_SPEC_LOADED = new NativeInfo("HAS_SPEC_LOADED", 0x6123E19EF13A5583, "u>b", Confidence.Guess);
        public static readonly NativeInfo IS_SPEC_VALID = new NativeInfo("IS_SPEC_VALID", 0xB48A4EDED52CC46D, "u>b", Confidence.Guess);
        public static readonly NativeInfo SET_SPEC_AS_NO_LONGER_NEEDED = new NativeInfo("SET_SPEC_AS_NO_LONGER_NEEDED", 0xFA3EA7E79BDE845D, "u>n", Confidence.Guess);
        // Best CREATE_PED candidate: spec hash -> model, checks model type 6 (ped), reaches the entity
        // handle maker. Slots: 16 bytes (vector or entity), spec, int, bool, bool, bool, qword, int.
        // Returns 8 bytes, not a 16-byte entity. Do not call until the trace shows real arguments.
        public static readonly NativeInfo CREATE_PED_CANDIDATE = new NativeInfo("CREATE_PED_CANDIDATE", 0xC66E5C39D8F38065, "wuibbbqi>q", Confidence.Guess);

        // Used by the F6 menu to keep the arrow keys from opening the phone. Name and layout as in GTA V's
        // native of the same name; hash and slot count checked against the game's table; works in game.
        public static readonly NativeInfo DISABLE_CONTROL_ACTION = new NativeInfo("DISABLE_CONTROL_ACTION", 0xF863094301664992, "iub>n", Confidence.Confirmed);

        public static readonly NativeInfo[] All = {
            PLAYER_PED_ID, GET_PLAYER_PED, GET_ENTITY_COORDS, GET_ENTITY_HEADING, GET_ENTITY_HEALTH, GET_ENTITY_MODEL,
            IS_ENTITY_DEAD, SET_ENTITY_AS_MISSION_ENTITY, SET_ENTITY_AS_NO_LONGER_NEEDED, DELETE_ENTITY,
            IS_PED_A_PLAYER, IS_PED_HUMAN, IS_PED_DEAD_OR_DYING, GET_CLOSEST_PED, SET_BLOCKING_OF_NON_TEMPORARY_EVENTS,
            SET_PED_KEEP_TASK, SET_PED_COMBAT_ATTRIBUTES, GET_PED_RELATIONSHIP_GROUP_HASH, SET_PED_RELATIONSHIP_GROUP_HASH,
            SET_RELATIONSHIP_BETWEEN_GROUPS, GET_PED_GROUP_INDEX, SET_PED_AS_GROUP_MEMBER, REMOVE_PED_FROM_GROUP,
            TASK_FOLLOW_TO_OFFSET_OF_ENTITY, CLEAR_PED_TASKS,
            IS_MODEL_VALID, REQUEST_MODEL, HAS_MODEL_LOADED, SET_MODEL_AS_NO_LONGER_NEEDED,
            GET_CLOSEST_VEHICLE, IS_VEHICLE_SEAT_FREE, GET_VEHICLE_MAX_NUMBER_OF_PASSENGERS, SET_ENTITY_COORDS, SET_ENTITY_HEADING,
            IS_ENTITY_VISIBLE, SET_ENTITY_VISIBLE, DOES_ENTITY_HAVE_DRAWABLE, REQUEST_MODEL_RAW, HAS_MODEL_LOADED_RAW,
            REQUEST_SPEC, HAS_SPEC_LOADED, IS_SPEC_VALID, SET_SPEC_AS_NO_LONGER_NEEDED, CREATE_PED_CANDIDATE,
            DISABLE_CONTROL_ACTION,
        };
    }
}
