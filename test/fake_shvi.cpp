// A stand-in ScriptHookVI.dll for testing VINet outside the game. Same exports VINet uses; the
// script runs in its own fiber and scriptWait switches back to the caller's fiber, as in the game.
// It checks the argument slots of the natives the recruit test uses and counts mistakes.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdio.h>
#include <string.h>

#define EXPORT extern "C" __declspec(dllexport)

static void (*g_main)();
static thread_local void* g_callerFiber;   // per OS thread: the script fiber hops threads, as in the game
static void* g_scriptFiber;
static UINT64 g_hash;
static UINT64 g_args[32];
static int g_argc;
static UINT64 g_ret[4];
static int g_calls, g_errors, g_follows, g_releases;
static volatile DWORD g_scriptTid;   // the thread that runs fakeTick (the "game script thread")

const UINT64 PLAYER = 0x2, PLAYER_HI = 0x1234, NPC = 0x7, NPC_HI = 0x5678;

static void Bad(const char* what) { ++g_errors; printf("[fake] WRONG: %s (hash %016llX, %d slots)\n", what, g_hash, g_argc); }
static bool IsEnt(int i, UINT64 lo, UINT64 hi) { return g_args[i] == lo && g_args[i + 1] == hi; }

EXPORT void scriptRegister(HMODULE, void (*main)()) { g_main = main; }
EXPORT void scriptUnregister(HMODULE) {}
EXPORT void scriptWait(DWORD) { SwitchToFiber(g_callerFiber); }
EXPORT void nativeInit(UINT64 hash) { g_hash = hash; g_argc = 0; }
EXPORT void nativePush64(UINT64 v) { if (g_argc < 32) g_args[g_argc++] = v; }
EXPORT UINT64* nativeCall()
{
    ++g_calls;
    if (GetCurrentThreadId() != g_scriptTid) Bad("native called off the script thread");
    memset(g_ret, 0, sizeof g_ret);
    switch (g_hash) {
    case 0x6471F11FF69D8A77ull: g_ret[0] = PLAYER; g_ret[1] = PLAYER_HI; break;                 // PLAYER_PED_ID
    case 0x6C660BB25792A0F9ull: {                                                                // GET_ENTITY_COORDS
        if (g_argc != 3) Bad("GET_ENTITY_COORDS slots");
        float v[4] = { 100.5f, -200.25f, 30.0f, 0.0f };
        if (IsEnt(0, NPC, NPC_HI)) v[0] += 2;
        memcpy(g_ret, v, 16); break; }
    case 0x58807E9B3CC54789ull: {                                                                // GET_CLOSEST_PED wfbbEbbbi
        if (g_argc != 10) { Bad("GET_CLOSEST_PED slots"); break; }
        float r; memcpy(&r, &g_args[2], 4); if (r != 10.0f && r != 20.0f) Bad("GET_CLOSEST_PED radius");
        UINT64* out = (UINT64*)g_args[5]; out[0] = NPC; out[1] = NPC_HI; g_ret[0] = 1; break; }
    case 0x73934974EDACB3CBull: g_ret[0] = IsEnt(0, PLAYER, PLAYER_HI); break;                  // IS_PED_A_PLAYER
    case 0x566D8862467FF9E2ull: g_ret[0] = 1; break;                                            // IS_PED_HUMAN
    case 0x9D26A0FB82422FB7ull: g_ret[0] = IsEnt(0, PLAYER, PLAYER_HI) ? 0x6F0783F5 : 0x11111111; break;
    case 0x4B18598A0E9D1ECCull: g_ret[0] = 3; break;                                            // GET_PED_GROUP_INDEX
    case 0x7D62226D37F58B53ull: if (g_argc != 3 || g_args[2] != 0xA448EF1C) Bad("SET_PED_RELATIONSHIP_GROUP_HASH"); break;   // rel_player_ally
    case 0x9A24CE4A60CB7F01ull: ++g_follows; if (g_argc != 4 || !IsEnt(0, NPC, NPC_HI) || g_args[2] != 3) Bad("SET_PED_AS_GROUP_MEMBER"); break;
    case 0xCA847381CFB51BD1ull: {                                                                // TASK_FOLLOW_TO_OFFSET_OF_ENTITY
        ++g_follows;
        if (g_argc != 15 || !IsEnt(0, NPC, NPC_HI) || !IsEnt(2, PLAYER, PLAYER_HI)) Bad("TASK_FOLLOW_TO_OFFSET_OF_ENTITY");
        float sp; memcpy(&sp, &g_args[6], 4); if (sp != 2.0f) Bad("follow speed");
        if ((int)g_args[7] != -1) Bad("follow timeout");
        break; }
    case 0xE9D4698BB68E2D07ull: {                                                                // SET_ENTITY_AS_NO_LONGER_NEEDED (X)
        ++g_releases;
        UINT64* p = (UINT64*)g_args[0]; if (g_argc != 1 || p[0] != NPC || p[1] != NPC_HI) Bad("SET_ENTITY_AS_NO_LONGER_NEEDED"); break; }
    }
    return g_ret;
}
EXPORT void shviLog(const char* text) { printf("[shvi] %s\n", text); fflush(stdout); }
EXPORT UINT64 shviNativeByName(const char*) { return 0; }
struct ShviStatus { int size; int ready; int natives; int nativesSeen; int ticks; unsigned scriptThread; UINT64 tickNative; UINT64 gameBase; };
EXPORT void shviGetStatus(ShviStatus* s) { if (s && s->size >= (int)sizeof *s) s->gameBase = 0; }   // no game: spawning refuses

// Test driver entry points.
EXPORT int fakeHasScript() { return g_main != nullptr; }
EXPORT int fakeNativeCalls() { return g_calls; }
EXPORT int fakeErrors() { return g_errors + (g_follows >= 1 && g_follows == g_releases ? 0 : 100); }
EXPORT int fakeRecruitRounds() { return g_follows; }
static void WINAPI ScriptFiber(void*) { g_main(); for (;;) SwitchToFiber(g_callerFiber); }
EXPORT void fakeTick()
{
    g_scriptTid = GetCurrentThreadId();
    if (!g_callerFiber) g_callerFiber = ConvertThreadToFiber(nullptr);
    if (!g_scriptFiber) g_scriptFiber = CreateFiber(0, ScriptFiber, nullptr);
    SwitchToFiber(g_scriptFiber);
}
