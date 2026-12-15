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
        public static readonly NativeInfo GET_PED_GROUP_INDEX = new NativeInfo("GET_PED_GROUP_INDEX", 0x4B18598A0E9D1ECC, "e>e", Confidence.Observed);
        public static readonly NativeInfo SET_PED_AS_GROUP_MEMBER = new NativeInfo("SET_PED_AS_GROUP_MEMBER", 0x9A24CE4A60CB7F01, "ee>n", Confidence.Observed);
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
        // A3DF0FC3F6E71CA9 is _SET_ENTITY_COORDS_AND_HEADING_NO_OFFSET (entity, pos, heading in radians,
        // bool, bool, float) per the modpapi NativeDB; it used to be named SET_ENTITY_COORDS here.
        public static readonly NativeInfo SET_ENTITY_COORDS_AND_HEADING = new NativeInfo("_SET_ENTITY_COORDS_AND_HEADING_NO_OFFSET", 0xA3DF0FC3F6E71CA9, "ewfbbf>n", Confidence.Confirmed);
        public static readonly NativeInfo SET_ENTITY_COORDS = SET_ENTITY_COORDS_AND_HEADING;
        public static readonly NativeInfo DOES_ENTITY_EXIST = new NativeInfo("DOES_ENTITY_EXIST", 0xD1F0E9882BD42914, "e>b", Confidence.Observed);
        public static readonly NativeInfo IS_ENTITY_A_MISSION_ENTITY = new NativeInfo("IS_ENTITY_A_MISSION_ENTITY", 0xB24B442EEC7E6F09, "e>b", Confidence.Observed);
        public static readonly NativeInfo DOES_ENTITY_BELONG_TO_THIS_SCRIPT = new NativeInfo("DOES_ENTITY_BELONG_TO_THIS_SCRIPT", 0x341ECCCD9DD4E67F, "e>b", Confidence.Observed);
        public static readonly NativeInfo DELETE_PED = new NativeInfo("DELETE_PED", 0x066C9A3A33F10EBF, "X>n", Confidence.Observed);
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

        // Names from the modpapi NativeDB (CC BY 4.0; its keys are the game's own hashes), checked against
        // the game's table; layouts from the handlers' argument reads. Blips are ints.
        public static readonly NativeInfo DOES_BLIP_EXIST = new NativeInfo("DOES_BLIP_EXIST", 0xBF7F4C4E327D05E8, "i>b", Confidence.Observed);
        public static readonly NativeInfo REMOVE_BLIP = new NativeInfo("REMOVE_BLIP", 0xB8555AB50D3C3625, "X>n", Confidence.Observed);
        public static readonly NativeInfo DISABLE_CONTROL_ACTION = new NativeInfo("DISABLE_CONTROL_ACTION", 0xF863094301664992, "iub>n", Confidence.Observed);
        public static readonly NativeInfo GET_PED_RELATIONSHIP_GROUP_DEFAULT_HASH = new NativeInfo("GET_PED_RELATIONSHIP_GROUP_DEFAULT_HASH", 0xE84E1C71BD022F0F, "e>u", Confidence.Observed);
        public static readonly NativeInfo GET_PLAYER_INTERACTION_TARGET_ENTITY = new NativeInfo("GET_PLAYER_INTERACTION_TARGET_ENTITY", 0x3CD0DB1EC11E0857, "iEbb>b", Confidence.Observed);

        // Groups, combat and weapons (2026-12-08): hashes from the modpapi NativeDB, all present in the game's table
        // (shvi_map); layouts from each handler's argument reads. Groups
        // are 16-byte entity handles in VI (GET_PED_GROUP_INDEX returns one, SET_PED_AS_GROUP_MEMBER
        // reads two), not ints as in GTA V.
        public static readonly NativeInfo GET_PLAYER_INDEX = new NativeInfo("GET_PLAYER_INDEX", 0x26A8372BB81C7A4F, ">i", Confidence.Observed);
        public static readonly NativeInfo SET_ENTITY_INVINCIBLE = new NativeInfo("SET_ENTITY_INVINCIBLE", 0x3BD903475A3C78C9, "eb>n", Confidence.Observed);
        public static readonly NativeInfo SET_ENTITY_HEALTH = new NativeInfo("SET_ENTITY_HEALTH", 0x742054EA53D89812, "eiebb>n", Confidence.Observed);
        public static readonly NativeInfo SET_ENTITY_MAX_HEALTH = new NativeInfo("SET_ENTITY_MAX_HEALTH", 0x7A68274AE9918309, "ei>n", Confidence.Observed);
        public static readonly NativeInfo GET_ENTITY_MAX_HEALTH = new NativeInfo("GET_ENTITY_MAX_HEALTH", 0x92E8F3C3EA28A89F, "e>i", Confidence.Observed);
        public static readonly NativeInfo SET_PED_MAX_HEALTH = new NativeInfo("SET_PED_MAX_HEALTH", 0xB0CBE62C0A09C873, "ei>n", Confidence.Observed);
        public static readonly NativeInfo GET_PED_MAX_HEALTH = new NativeInfo("GET_PED_MAX_HEALTH", 0x17CDB10CB8FF5BE9, "e>i", Confidence.Observed);
        public static readonly NativeInfo SET_PED_ACCURACY = new NativeInfo("SET_PED_ACCURACY", 0xE2B62149851047A3, "ei>n", Confidence.Observed);
        public static readonly NativeInfo SET_PED_COMBAT_ABILITY = new NativeInfo("SET_PED_COMBAT_ABILITY", 0xC94D0257389DD3F2, "ei>n", Confidence.Observed);
        public static readonly NativeInfo SET_PED_COMBAT_MOVEMENT = new NativeInfo("SET_PED_COMBAT_MOVEMENT", 0x65042FA8B2635EFF, "ei>n", Confidence.Observed);
        public static readonly NativeInfo SET_PED_SHOOT_RATE = new NativeInfo("SET_PED_SHOOT_RATE", 0x66F8AD239EB25FDD, "ei>n", Confidence.Observed);
        public static readonly NativeInfo SET_PED_FLEE_ATTRIBUTES = new NativeInfo("SET_PED_FLEE_ATTRIBUTES", 0x837128368F5D2EEC, "eib>n", Confidence.Observed);
        public static readonly NativeInfo SET_PED_CONFIG_FLAG = new NativeInfo("SET_PED_CONFIG_FLAG", 0x40BE3B9CE6EC01B3, "eib>n", Confidence.Observed);
        public static readonly NativeInfo SET_PED_CAN_RAGDOLL = new NativeInfo("SET_PED_CAN_RAGDOLL", 0xA95AB1D54ED7C88F, "eb>n", Confidence.Observed);
        public static readonly NativeInfo IS_PED_GROUP_MEMBER = new NativeInfo("IS_PED_GROUP_MEMBER", 0xCB98EE6E644FE1C7, "eeb>b", Confidence.Observed);
        public static readonly NativeInfo DOES_GROUP_EXIST = new NativeInfo("DOES_GROUP_EXIST", 0x060BF4418394F3DD, "e>b", Confidence.Observed);
        public static readonly NativeInfo GET_PED_AS_GROUP_LEADER = new NativeInfo("GET_PED_AS_GROUP_LEADER", 0x2A016C13A3319724, "e>e", Confidence.Observed);
        public static readonly NativeInfo SET_GROUP_SEPARATION_RANGE = new NativeInfo("SET_GROUP_SEPARATION_RANGE", 0x73011B1BBEFD387A, "ef>n", Confidence.Observed);
        public static readonly NativeInfo SET_GROUP_FORMATION = new NativeInfo("SET_GROUP_FORMATION", 0x508173E131D0A03C, "ei>n", Confidence.Observed);
        public static readonly NativeInfo SET_PED_CAN_TELEPORT_TO_GROUP_LEADER = new NativeInfo("SET_PED_CAN_TELEPORT_TO_GROUP_LEADER", 0x4C0DB9B8D1D0BDBF, "eeb>n", Confidence.Observed);
        public static readonly NativeInfo ADD_RELATIONSHIP_GROUP = new NativeInfo("ADD_RELATIONSHIP_GROUP", 0xD6A6DBC9C781CF9A, "uI>b", Confidence.Observed);
        public static readonly NativeInfo TASK_COMBAT_PED = new NativeInfo("TASK_COMBAT_PED", 0xF8453B7B0E991B7B, "eeuiii>n", Confidence.Observed);
        public static readonly NativeInfo TASK_COMBAT_HATED_TARGETS = new NativeInfo("TASK_COMBAT_HATED_TARGETS", 0x5D642A687E7D4A9E, "ewfiiiuf>n", Confidence.Observed);
        public static readonly NativeInfo TASK_WANDER_STANDARD = new NativeInfo("TASK_WANDER_STANDARD", 0xD8B095E444631F88, "efi>n", Confidence.Observed);
        public static readonly NativeInfo TASK_GO_TO_ENTITY = new NativeInfo("TASK_GO_TO_ENTITY", 0x14F2E77D95F8EDBA, "eeiff>n", Confidence.Observed);
        public static readonly NativeInfo CLEAR_PED_TASKS_IMMEDIATELY = new NativeInfo("CLEAR_PED_TASKS_IMMEDIATELY", 0x834CDF67555CB075, "ebb>n", Confidence.Observed);
        public static readonly NativeInfo SET_CURRENT_PED_WEAPON = new NativeInfo("SET_CURRENT_PED_WEAPON", 0xAB6883F352096D4D, "eubibbi>n", Confidence.Observed);
        public static readonly NativeInfo GET_CURRENT_PED_WEAPON = new NativeInfo("GET_CURRENT_PED_WEAPON", 0x465FE2ABC5781BB4, "eIib>b", Confidence.Observed);
        public static readonly NativeInfo HAS_PED_GOT_WEAPON = new NativeInfo("HAS_PED_GOT_WEAPON", 0x770BD74372134FD0, "euib>b", Confidence.Observed);
        public static readonly NativeInfo SET_PED_INFINITE_AMMO_CLIP = new NativeInfo("SET_PED_INFINITE_AMMO_CLIP", 0x494358BE0455E1F9, "eb>n", Confidence.Observed);
        /// <summary>Weapon loadout by (loadout key, collection) hashes; values unknown, not wrapped yet.</summary>
        public static readonly NativeInfo GIVE_WEAPON_COLLECTION_TO_PED = new NativeInfo("_GIVE_WEAPON_COLLECTION_TO_PED", 0x338DA2FB7665FB50, "euu>n", Confidence.Observed);

        // Vehicles and combat (2026-12-08): NativeDB names, layouts from the handlers.
        public static readonly NativeInfo IS_PED_IN_ANY_VEHICLE = new NativeInfo("IS_PED_IN_ANY_VEHICLE", 0xE2DA35F466854298, "ebbb>b", Confidence.Observed);
        public static readonly NativeInfo GET_VEHICLE_PED_IS_USING = new NativeInfo("GET_VEHICLE_PED_IS_USING", 0xE5D157829F6B52FE, "eb>e", Confidence.Observed);
        public static readonly NativeInfo GET_PED_IN_VEHICLE_SEAT = new NativeInfo("GET_PED_IN_VEHICLE_SEAT", 0x8F49AC9944BF22DD, "ei>e", Confidence.Observed);
        public static readonly NativeInfo TASK_ENTER_VEHICLE = new NativeInfo("TASK_ENTER_VEHICLE", 0xB92F63573DF1AF55, "eeiifi>n", Confidence.Observed);
        public static readonly NativeInfo TASK_LEAVE_ANY_VEHICLE = new NativeInfo("TASK_LEAVE_ANY_VEHICLE", 0xC090DDB8AFB2AB20, "eii>n", Confidence.Observed);
        public static readonly NativeInfo IS_PED_IN_COMBAT = new NativeInfo("IS_PED_IN_COMBAT", 0x9959D871B7A60E03, "ee>b", Confidence.Observed);
        public static readonly NativeInfo IS_PED_IN_MELEE_COMBAT = new NativeInfo("IS_PED_IN_MELEE_COMBAT", 0xE152AEA6B1DF64D3, "e>b", Confidence.Observed);
        public static readonly NativeInfo IS_PED_GETTING_INTO_A_VEHICLE = new NativeInfo("IS_PED_GETTING_INTO_A_VEHICLE", 0xA8DDB87144F9D4D4, "e>b", Confidence.Observed);
        public static readonly NativeInfo REGISTER_HATED_TARGETS_AROUND_PED = new NativeInfo("REGISTER_HATED_TARGETS_AROUND_PED", 0x407CAB016DDD0CFF, "efb>n", Confidence.Observed);
        public static readonly NativeInfo CREATE_GROUP = new NativeInfo("CREATE_GROUP", 0xF011E5C26FC8F141, ">e", Confidence.Observed);
        public static readonly NativeInfo REMOVE_GROUP = new NativeInfo("REMOVE_GROUP", 0x89508FAC714D096F, "e>n", Confidence.Observed);
        public static readonly NativeInfo SET_PED_AS_GROUP_LEADER = new NativeInfo("SET_PED_AS_GROUP_LEADER", 0xAB9A0431D587E69F, "eeb>n", Confidence.Observed);
        public static readonly NativeInfo IS_PED_GROUP_LEADER = new NativeInfo("IS_PED_GROUP_LEADER", 0xF3E3D5CA78749769, "ee>b", Confidence.Observed);
        public static readonly NativeInfo GET_RELATIONSHIP_BETWEEN_PEDS = new NativeInfo("GET_RELATIONSHIP_BETWEEN_PEDS", 0xF1508EDE145A52C5, "ee>u", Confidence.Observed);
        /// <summary>Unnamed; the game's scripts call it on a group right after adding a member (handler -> 0x144be2e00).</summary>
        public static readonly NativeInfo GROUP_AFTER_JOIN_851C = new NativeInfo("_0x851C5AEB9521BC54", 0x851C5AEB9521BC54, "e>n", Confidence.Observed);
        // Blips, scenarios (2026-12-08). Layouts from the handlers' argument reads; BLIP_ADD_FOR_ENTITY's
        // arguments as the game's scripts pass them (trace: 0x977EADA5, ped, 0x48C76438, 0, zero vector, true).
        public static readonly NativeInfo BLIP_ADD_FOR_ENTITY = new NativeInfo("BLIP_ADD_FOR_ENTITY", 0x2591839EDC08B3D0, "ueuiwb>i", Confidence.Observed);
        public static readonly NativeInfo TASK_USE_NEAREST_SCENARIO_TO_COORD = new NativeInfo("TASK_USE_NEAREST_SCENARIO_TO_COORD", 0x9991D4F1CDD40215, "ewfibbbb>n", Confidence.Guess);
        // Ped tasks: layouts from the handlers' argument reads (xmmword = entity, dword = int).
        public static readonly NativeInfo TASK_STAND_STILL = new NativeInfo("TASK_STAND_STILL", 0x126CE6A66E641EC1, "ei>n", Confidence.Observed);
        // The name the focus prompt shows for an entity, as a text-label hash; out = name type.
        public static readonly NativeInfo GET_DISCOVERABLE_NAME_HASH_AND_TYPE_FOR_ENTITY = new NativeInfo("GET_DISCOVERABLE_NAME_HASH_AND_TYPE_FOR_ENTITY", 0xC4007492FEC69C85, "eI>u", Confidence.Observed);
        public static readonly NativeInfo TASK_GUARD_CURRENT_POSITION = new NativeInfo("TASK_GUARD_CURRENT_POSITION", 0x8D1C034BB5A75B85, "effb>n", Confidence.Observed);
        public static readonly NativeInfo GET_MELEE_TARGET_FOR_PED = new NativeInfo("GET_MELEE_TARGET_FOR_PED", 0xED6802C6E75C1611, "e>e", Confidence.Observed);

        // World queries for placing peds (2026-12-11): NativeDB names, layouts from the handlers'
        // argument reads (xmmword = vector, qword = out pointer). Out vectors are 16 bytes.
        public static readonly NativeInfo GET_SAFE_COORD_FOR_PED = new NativeInfo("GET_SAFE_COORD_FOR_PED", 0x75BE663549E37178, "wbXi>b", Confidence.Observed);
        public static readonly NativeInfo GET_GROUND_Z_AND_NORMAL_FOR_3D_COORD = new NativeInfo("GET_GROUND_Z_AND_NORMAL_FOR_3D_COORD", 0x9CE61954D5D63565, "wXX>b", Confidence.Observed);
        public static readonly NativeInfo TASK_WANDER_IN_AREA = new NativeInfo("TASK_WANDER_IN_AREA", 0x5C5F0CEA1FABCB93, "ewfffb>n", Confidence.Observed);
        public static readonly NativeInfo IS_SPHERE_VISIBLE = new NativeInfo("IS_SPHERE_VISIBLE", 0x05D67639D16BE4A0, "wf>b", Confidence.Observed);
        public static readonly NativeInfo GET_CLOCK_HOURS = new NativeInfo("GET_CLOCK_HOURS", 0x3D4E6E6637D30DF7, ">i", Confidence.Observed);

        // Waypoint and collision. Names and layouts from the modpapi NativeDB
        // (CC BY 4.0), hashes checked against the game's table.
        public static readonly NativeInfo IS_WAYPOINT_ACTIVE = new NativeInfo("IS_WAYPOINT_ACTIVE", 0x3954A11BDFD4E440, ">b", Confidence.Observed);
        public static readonly NativeInfo GET_WAYPOINT_COORDS = new NativeInfo("_GET_WAYPOINT_COORDS", 0x3C0878C4D64CF2F8, ">w", Confidence.Observed);
        public static readonly NativeInfo REQUEST_COLLISION_AT_COORD = new NativeInfo("REQUEST_COLLISION_AT_COORD", 0x9D5FCC36F5C8DF0E, "w>n", Confidence.Observed);
        public static readonly NativeInfo HAS_COLLISION_LOADED_AROUND_ENTITY = new NativeInfo("HAS_COLLISION_LOADED_AROUND_ENTITY", 0xAD4630A3414E9FF6, "e>b", Confidence.Observed);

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
            
            DOES_BLIP_EXIST, REMOVE_BLIP,
            DISABLE_CONTROL_ACTION,
            GET_PED_RELATIONSHIP_GROUP_DEFAULT_HASH, GET_PLAYER_INTERACTION_TARGET_ENTITY,
            DOES_ENTITY_EXIST, IS_ENTITY_A_MISSION_ENTITY, DOES_ENTITY_BELONG_TO_THIS_SCRIPT, DELETE_PED,
            GET_PLAYER_INDEX, SET_ENTITY_INVINCIBLE, SET_ENTITY_HEALTH, SET_ENTITY_MAX_HEALTH, GET_ENTITY_MAX_HEALTH,
            SET_PED_MAX_HEALTH, GET_PED_MAX_HEALTH, SET_PED_ACCURACY, SET_PED_COMBAT_ABILITY, SET_PED_COMBAT_MOVEMENT,
            SET_PED_SHOOT_RATE, SET_PED_FLEE_ATTRIBUTES, SET_PED_CONFIG_FLAG, SET_PED_CAN_RAGDOLL, IS_PED_GROUP_MEMBER,
            DOES_GROUP_EXIST, GET_PED_AS_GROUP_LEADER, SET_GROUP_SEPARATION_RANGE, SET_GROUP_FORMATION,
            SET_PED_CAN_TELEPORT_TO_GROUP_LEADER, ADD_RELATIONSHIP_GROUP, TASK_COMBAT_PED, TASK_COMBAT_HATED_TARGETS,
            TASK_WANDER_STANDARD, TASK_GO_TO_ENTITY, CLEAR_PED_TASKS_IMMEDIATELY, SET_CURRENT_PED_WEAPON,
            GET_CURRENT_PED_WEAPON, HAS_PED_GOT_WEAPON, SET_PED_INFINITE_AMMO_CLIP, GIVE_WEAPON_COLLECTION_TO_PED,
            IS_PED_IN_ANY_VEHICLE, GET_VEHICLE_PED_IS_USING, GET_PED_IN_VEHICLE_SEAT, TASK_ENTER_VEHICLE, TASK_LEAVE_ANY_VEHICLE,
            IS_PED_IN_COMBAT, IS_PED_IN_MELEE_COMBAT, GET_MELEE_TARGET_FOR_PED, IS_PED_GETTING_INTO_A_VEHICLE, REGISTER_HATED_TARGETS_AROUND_PED,
            CREATE_GROUP, REMOVE_GROUP, GROUP_AFTER_JOIN_851C, SET_PED_AS_GROUP_LEADER, IS_PED_GROUP_LEADER, GET_RELATIONSHIP_BETWEEN_PEDS,
            BLIP_ADD_FOR_ENTITY, TASK_USE_NEAREST_SCENARIO_TO_COORD, TASK_STAND_STILL, TASK_GUARD_CURRENT_POSITION, GET_DISCOVERABLE_NAME_HASH_AND_TYPE_FOR_ENTITY,
            GET_SAFE_COORD_FOR_PED, GET_GROUND_Z_AND_NORMAL_FOR_3D_COORD, TASK_WANDER_IN_AREA, IS_SPHERE_VISIBLE, GET_CLOCK_HOURS,
            IS_WAYPOINT_ACTIVE, GET_WAYPOINT_COORDS, REQUEST_COLLISION_AT_COORD, HAS_COLLISION_LOADED_AROUND_ENTITY,
        };
    }
}
