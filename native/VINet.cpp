// VINet.asi - starts the .NET Framework 4.8 runtime inside the game and runs managed scripts.
//
// Threads. ScriptHookVI runs each mod's script on a fiber, and that fiber hops between the game's
// script threads (whichever thread calls the hooked native runs the scripts). The CLR cannot run on
// such a fiber: it records each OS thread's stack, and managed code on another stack crashes the game
// (seen in game: crash at the first managed tick). So managed code runs on VINet's own ordinary
// thread, and the script fiber is only a servant:
//
//   script fiber (game thread)               managed thread (VINet's own)
//   ScriptMain: SetEvent(tick)  ----------->  Tick(): scripts run
//               wait for a request <-------  vnNativeCall(): request a native, wait
//               nativeCall on game thread ->  ... gets the result, carries on
//               wait for a request <-------  Tick() returns: "tick done"
//               scriptWait(0)
//
// The game thread is blocked while managed code runs, exactly as if it ran there, so natives are
// still only ever called from the game's script thread, between the game's own script updates.
//
// Load order: ScriptHookVI loads mods\VINet\VINet.asi -> DllMain registers ScriptMain -> on the
// first script tick ScriptMain starts the managed thread, which starts the CLR and calls
// VINet.Host.Init in VINet.dll (same folder); Init hands back a Tick function pointer.
// Nothing CLR-related happens in DllMain: starting a runtime under the loader lock deadlocks.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <metahost.h>
#include <stdio.h>
#include <string.h>
#include <math.h>
#include "main.h"

#pragma comment(lib, "mscoree.lib")

#define EXPORT extern "C" __declspec(dllexport)

// Shared with VINet.Host.Init (the managed side writes Tick; field order is the managed struct's).
struct Bridge {
    int size;
    int version;
    void (__stdcall *tick)();
};

static HMODULE g_self;
static Bridge g_bridge = { sizeof(Bridge), 2, nullptr };

// Hand-over between the two threads. Only one side runs at a time; the events order the memory.
enum { REQ_NATIVE = 1, REQ_TICK_DONE = 2, REQ_STARTED = 3, REQ_FAILED = 4, REQ_JOB = 5 };
static HANDLE g_evTick, g_evReq, g_evDone;
static volatile LONG g_req;
static DWORD g_managedTid;
static UINT64 g_hash, g_args[32], g_ret[4];
static int g_argc;
static int (*g_jobFn)(void*); static void* g_jobArg; static int g_jobRet;   // REQ_JOB: run on the game thread

// Waits for an auto-reset event: spins first (a hand-over normally takes microseconds), then blocks.
// Blocking straight away costs a scheduler wake-up per hand-over, up to ~15 ms on a busy machine,
// which slowed the game's scripts so much that loading stalled on a white screen.
static DWORD Await(HANDLE ev, DWORD ms)
{
    for (int i = 0; i < 4000; ++i) {
        if (WaitForSingleObject(ev, 0) == WAIT_OBJECT_0) return WAIT_OBJECT_0;
        YieldProcessor();
    }
    return WaitForSingleObject(ev, ms);
}

static void Say(const char* fmt, ...)
{
    char line[512];
    va_list a; va_start(a, fmt); vsnprintf(line, sizeof line, fmt, a); va_end(a);
    shviLog(line);
}

// ---- called by managed code (VINet.dll), on the managed thread

EXPORT void vnNativeInit(UINT64 hash) { g_hash = hash; g_argc = 0; }
EXPORT void vnNativePush64(UINT64 v) { if (g_argc < 32) g_args[g_argc++] = v; }
EXPORT UINT64* vnNativeCall()
{
    if (GetCurrentThreadId() != g_managedTid) { memset(g_ret, 0, sizeof g_ret); return g_ret; }   // not inside a tick
    g_req = REQ_NATIVE;
    SetEvent(g_evReq);
    Await(g_evDone, INFINITE);
    return g_ret;
}

// Runs fn(arg) on the game's script thread (from managed code, inside a tick) and returns its result.
static int RunOnGame(int (*fn)(void*), void* arg)
{
    if (GetCurrentThreadId() != g_managedTid) return -200;
    g_jobFn = fn; g_jobArg = arg; g_req = REQ_JOB;
    SetEvent(g_evReq);
    Await(g_evDone, INFINITE);
    return g_jobRet;
}

// ---- ped spawning (see docs/ped-spawning.md)
// GTA VI's ped-creating natives are asynchronous and want a callback in the calling script's own
// program, which a mod doesn't have. The game's single-player path for "create ped in vehicle"
// (0x144c0cc00) builds the ped synchronously; we do what it does, with our own transform instead of
// a vehicle's. Addresses are for title build 930.048.020 and are checked before use.
struct alignas(16) PedTransform { float right[4], forward[4], up[4], pos[4]; };
struct SpawnPedJob { UINT64 model; float x, y, z, heading; UINT64 ref[2]; UINT64 handle[2]; UINT32 spec; const UINT32* pokes; int npokes; int flag; };

struct Sig { UINT32 rva; UINT8 bytes[12]; };
static const Sig g_pedSigs[] = {
    { 0x0004b40, { 0x41, 0x57, 0x41, 0x56, 0x56, 0x57, 0x55, 0x53, 0x48, 0x83, 0xEC, 0x28 } },   // native lock enter
    { 0x4d9dab0, { 0x48, 0x8B, 0x01, 0xFF, 0x49, 0x10, 0x75, 0x2A, 0x49, 0xB8, 0x00, 0x00 } },   // native lock leave
    { 0x00bf810, { 0x56, 0x57, 0x55, 0x53, 0x48, 0x85, 0xC9, 0x74, 0x4B, 0x44, 0x8B, 0x15 } },   // model key -> info, index
    { 0x4e929d0, { 0x81, 0xE1, 0xFF, 0xFF, 0x3F, 0x00, 0x81, 0xF9, 0xFF, 0xFF, 0x3F, 0x00 } },   // model index -> info
    { 0x4f16110, { 0x41, 0x57, 0x41, 0x56, 0x41, 0x55, 0x41, 0x54, 0x56, 0x57, 0x55, 0x53 } },   // model loaded?
    { 0x09ac2e0, { 0x56, 0x57, 0x48, 0x83, 0xEC, 0x38, 0xC5, 0xF8, 0x29, 0x74, 0x24, 0x20 } },   // creation desc init
    { 0x3b6a750, { 0x56, 0x57, 0x53, 0x48, 0x83, 0xEC, 0x30, 0x80, 0x79, 0x08, 0x22, 0x48 } },   // ped factory
    { 0x128ac60, { 0x56, 0x53, 0x48, 0x83, 0xEC, 0x58, 0x44, 0x89, 0xC3, 0x41, 0x89, 0xD0 } },   // after-create step
    { 0x02a6520, { 0x41, 0x56, 0x56, 0x57, 0x53, 0x48, 0x83, 0xEC, 0x38, 0xC5, 0xF8, 0x57 } },   // entity -> script handle
    { 0x0cb5900, { 0x41, 0x57, 0x41, 0x56, 0x56, 0x57, 0x55, 0x53, 0x48, 0x83, 0xEC, 0x38 } },   // script registration
    { 0x50cb0e0, { 0x41, 0x57, 0x41, 0x56, 0x41, 0x55, 0x41, 0x54, 0x56, 0x57, 0x55, 0x53 } },   // desc field release
    { 0x4c0cc00, { 0x41, 0x57, 0x41, 0x56, 0x56, 0x57, 0x55, 0x53, 0x48, 0x81, 0xEC, 0xF8 } },   // the game's own path (layout check)
    { 0x01a3430, { 0x56, 0x48, 0x8B, 0x05, 0xE0, 0xCA, 0xC8, 0x09, 0x48, 0x85, 0xC0, 0x0F } },   // spec hash -> record (table at 0x9e2ff18)
    { 0x115b220, { 0x41, 0x57, 0x41, 0x56, 0x41, 0x54, 0x56, 0x57, 0x53, 0x48, 0x81, 0xEC } },   // spec record -> appearance
    { 0x0d35050, { 0x56, 0x48, 0x83, 0xEC, 0x20, 0xE8, 0x76, 0x22, 0x70, 0xFF, 0x48, 0x85 } },   // script handle -> entity
    { 0x0c4ff40, { 0x41, 0x57, 0x41, 0x56, 0x41, 0x55, 0x41, 0x54, 0x56, 0x57, 0x55, 0x53 } },   // ped request (async)
    { 0x4f61e80, { 0x56, 0x57, 0x53, 0x48, 0x83, 0xEC, 0x30, 0x48, 0x8D, 0x7C, 0x24, 0x2C } },   // current script id
    { 0x4f61f30, { 0x56, 0x48, 0x83, 0xEC, 0x20, 0x85, 0xC9, 0x75, 0x08, 0x31, 0xC0, 0x48 } },   // script id -> thread
    { 0x5f18a20, { 0x48, 0x85, 0xC9, 0x74, 0x12, 0xC5, 0xF8, 0x10, 0x02, 0xC5, 0xF8, 0x10 } },   // closure ctx copy, 28 bytes
    { 0x1b7b630, { 0x48, 0x85, 0xC9, 0x74, 0x10, 0x48, 0x8B, 0x42, 0x10, 0x48, 0x89, 0x41 } },   // closure ctx copy, 24 bytes
};

// The spec table (hash map: groups of 16 control bytes + 16 slots of 0x130 bytes; slot +0 = spec
// hash, slot +8 = the record, whose first qword is the model key). Finds a spec for a model key.
static UINT32 SpecForModel(UINT8* base, UINT64 model)
{
    UINT8* table = *(UINT8**)(base + 0x9e2ff18);
    if (!table) return 0;
    UINT32 groups = *(UINT32*)table; UINT8* g = *(UINT8**)(table + 8);
    if (!g || groups > 0x100000) return 0;
    for (UINT32 i = 0; i < groups; ++i, g += 0x1310)
        for (int k = 0; k < 16; ++k) {
            if (g[k] & 0x80) continue;                                        // empty or deleted
            UINT8* slot = g + 0x10 + k * 0x130;
            if (*(UINT64*)(slot + 8) == model) return *(UINT32*)slot;
        }
    return 0;
}

static UINT8* GameBase()
{
    ShviStatus st = {}; st.size = sizeof st;
    shviGetStatus(&st);
    UINT8* base = (UINT8*)st.gameBase;
    if (!base) return nullptr;
    for (auto& g : g_pedSigs) if (memcmp(base + g.rva, g.bytes, sizeof g.bytes)) return nullptr;
    return base;
}

static int SpawnPedNow(void* arg)
{
    SpawnPedJob* j = (SpawnPedJob*)arg;
    j->handle[0] = j->handle[1] = 0;
    UINT8* base = GameBase();
    if (!base) return -100;                                                   // unknown game build
    auto lockEnter   = (void (*)(void*))(base + 0x0004b40);
    auto lockLeave   = (void (*)(void*))(base + 0x4d9dab0);
    auto modelLookup = (void* (*)(UINT64, UINT32*, void*))(base + 0x00bf810);
    auto modelInfo   = (void* (*)(UINT32))(base + 0x4e929d0);
    auto modelLoaded = (bool (*)(UINT32))(base + 0x4f16110);
    auto descInit    = (void (*)(void*, UINT32*, PedTransform*))(base + 0x09ac2e0);
    auto pedFactory  = (void* (*)(void*))(base + 0x3b6a750);
    auto postCreate  = (void (*)(void*, UINT64, UINT64))(base + 0x128ac60);
    auto makeHandle  = (void (*)(void*, UINT64*, int))(base + 0x02a6520);
    auto registerPed = (void (*)(void*, int, UINT32, UINT64, UINT64, UINT8))(base + 0x0cb5900);
    auto releaseFld  = (void (*)(void*, void*))(base + 0x50cb0e0);
    void* nativeLock = base + 0xaad44e0;
    UINT8* spawnFlag = base + 0xaa552c8;                                      // set around the factory call by the game's path

    int result;
    lockEnter(nativeLock);
    UINT32 idx = 0x3fffff;
    if (!modelLookup(j->model, &idx, nullptr) || (idx & 0x3fffff) == 0x3fffff) result = -1;   // unknown model
    else if (!modelInfo(idx) || !modelLoaded(idx)) result = -2;                                 // not loaded: request it first
    else {
        float s = sinf(j->heading * 0.0174532925f), c = cosf(j->heading * 0.0174532925f);
        PedTransform t = { { c, s, 0, 0 }, { -s, c, 0, 0 }, { 0, 0, 1, 0 }, { j->x, j->y, j->z, 0 } };
        struct alignas(32) Desc { UINT8 raw[0x800]; };
        static Desc d; memset(&d, 0, sizeof d);
        descInit(&d, &idx, &t);
        *(UINT16*)(d.raw + 0) = 1; *(UINT32*)(d.raw + 4) = 7; *(UINT16*)(d.raw + 8) = 6;   // entity type: ped
        d.raw[0x60] = 0; d.raw[0x64] = 1; d.raw[0x69] = 1;
        // Appearance: the game's async path puts the spec hash at +0xa0 and an appearance object built
        // from the spec record at +0x98. Without them the ped exists and acts but has nothing to draw.
        auto specLookup = (UINT8* (*)(UINT32))(base + 0x01a3430);
        auto appearance = (void** (*)(UINT8*, UINT64, void*))(base + 0x115b220);
        auto handleToEnt = (void* (*)(UINT64*))(base + 0x0d35050);
        j->spec = SpecForModel(base, j->model);
        UINT8* rec = j->spec ? specLookup(j->spec) : nullptr;
        if (rec) {
            struct alignas(16) Params { UINT8 raw[0x80]; } prm; memset(&prm, 0, sizeof prm);
            UINT64 ref[2] = { j->ref[0], j->ref[1] };
            *(void**)(prm.raw + 0x10) = ref[0] ? handleToEnt(ref) : nullptr;
            *(UINT32*)(prm.raw + 0x18) = 0xFFFFFFFF;
            *(UINT32*)(prm.raw + 0x61) = 1;
            void** app = appearance(rec, j->model, &prm);
            if (app) *(void**)(d.raw + 0x98) = *app;
            *(UINT32*)(d.raw + 0xa0) = j->spec;
        }
        // Experiment knobs from managed code: (offset, byte) pairs written into the descriptor, and the
        // value of the flag the game sets around the factory call (-1 = leave 0).
        for (int i = 0; i < j->npokes; ++i) if (j->pokes[2 * i] < sizeof d.raw) d.raw[j->pokes[2 * i]] = (UINT8)j->pokes[2 * i + 1];
        *spawnFlag = j->flag >= 0 ? (UINT8)j->flag : 0;
        void* ped = pedFactory(&d);
        *spawnFlag = 0;
        if (!ped) result = -3;
        else {
            postCreate(ped, 0, 0);
            makeHandle(ped, j->handle, 2);
            registerPed(ped, 1, idx, 0, 0, 0);
            result = 0;
        }
        void** f1 = (void**)(d.raw + 0x130); if (*f1) releaseFld(*f1, f1); *f1 = nullptr;
        void** f2 = (void**)(d.raw + 0x110); if (*f2) { auto vt = *(void (***)(void*))*f2; vt[2](*f2); }
    }
    lockLeave(nativeLock);
    return result;
}

// ---- async ped spawn: the way the create-ped command does it when it isn't on the synchronous
// path. The game's request system (0x140c4ff40) streams what the ped needs (the direct factory call
// above skips that, and its peds act but don't render), creates it later and calls our "done"
// closure with the ped. Our "wanted" closure always says yes (the game's looks the request up in the
// calling script's promise table, where ours isn't). Managed code polls vnSpawnPedPoll.
struct Closure { void* ctx; void* invoke; void* copy; void* destroy; };
struct alignas(16) DoneCtx { UINT8 raw[0x20]; };                              // copied inline by 0x145f18a20 (28 bytes)
struct alignas(16) WantedCtx { UINT8 raw[0x20]; };                            // copied inline by 0x141b7b630 (24 bytes)
struct AsyncResult { volatile LONG id; void* volatile ped; volatile LONG state; LONG registered; };   // state 1 done, 2 failed
static AsyncResult g_async[32];
static volatile LONG g_asyncNext, g_asyncDone, g_asyncFail;

static AsyncResult* AsyncSlot(int id)
{
    for (auto& r : g_async) if (r.id == id && r.state) return &r;
    return nullptr;
}
static void AsyncRecord(int id, void* ped, LONG state)
{
    AsyncResult& r = g_async[InterlockedIncrement(&g_asyncNext) & 31];
    r.state = 0; r.id = id; r.ped = ped; r.registered = 0; r.state = state;
}
static void PedDone(void*, int id, void* ped) { InterlockedIncrement(&g_asyncDone); AsyncRecord(id, ped, 1); }
static void PedFail(void*, int id) { InterlockedIncrement(&g_asyncFail); AsyncRecord(id, nullptr, 2); }
static bool PedWanted(void*, int) { return true; }

static int SpawnPedAsyncNow(void* arg)
{
    SpawnPedJob* j = (SpawnPedJob*)arg;
    j->handle[0] = j->handle[1] = 0;
    UINT8* base = GameBase();
    if (!base) return -100;
    auto lockEnter   = (void (*)(void*))(base + 0x0004b40);
    auto lockLeave   = (void (*)(void*))(base + 0x4d9dab0);
    auto modelLookup = (void* (*)(UINT64, UINT32*, void*))(base + 0x00bf810);
    auto modelInfo   = (void* (*)(UINT32))(base + 0x4e929d0);
    auto modelLoaded = (bool (*)(UINT32))(base + 0x4f16110);
    auto descInit    = (void (*)(void*, UINT32*, PedTransform*))(base + 0x09ac2e0);
    auto releaseFld  = (void (*)(void*, void*))(base + 0x50cb0e0);
    auto specLookup  = (UINT8* (*)(UINT32))(base + 0x01a3430);
    auto appearance  = (void** (*)(UINT8*, UINT64, void*))(base + 0x115b220);
    auto handleToEnt = (void* (*)(UINT64*))(base + 0x0d35050);
    auto scriptId    = (void (*)(int*))(base + 0x4f61e80);
    auto scriptThread = (UINT8* (*)(int))(base + 0x4f61f30);
    auto request     = (int (*)(Closure*, Closure*, Closure*, void*, UINT16, void*))(base + 0x0c4ff40);
    void* nativeLock = base + 0xaad44e0;

    int result;
    lockEnter(nativeLock);
    UINT32 idx = 0x3fffff;
    if (!modelLookup(j->model, &idx, nullptr) || (idx & 0x3fffff) == 0x3fffff) result = -1;
    else if (!modelInfo(idx) || !modelLoaded(idx)) result = -2;
    else {
        int sid = 0; scriptId(&sid);
        UINT8* thr = sid ? scriptThread(sid) : nullptr;
        UINT32 threadVal = thr ? *(UINT32*)(thr + 0x348) : 0;

        float s = sinf(j->heading * 0.0174532925f), c = cosf(j->heading * 0.0174532925f);
        PedTransform t = { { c, s, 0, 0 }, { -s, c, 0, 0 }, { 0, 0, 1, 0 }, { j->x, j->y, j->z, 0 } };
        struct alignas(32) Desc { UINT8 raw[0x800]; };
        static Desc d; memset(&d, 0, sizeof d);
        descInit(&d, &idx, &t);
        *(UINT16*)(d.raw + 0) = 1; *(UINT32*)(d.raw + 4) = 7; d.raw[8] = 6;     // entity type: ped
        d.raw[0x60] = 0; d.raw[0x61] = 1; d.raw[0x64] = 1; d.raw[0x69] = 1; d.raw[0x6d] = 1;
        j->spec = SpecForModel(base, j->model);
        UINT8* rec = j->spec ? specLookup(j->spec) : nullptr;
        if (rec) {
            struct alignas(16) Params { UINT8 raw[0x80]; } prm; memset(&prm, 0, sizeof prm);
            UINT64 ref[2] = { j->ref[0], j->ref[1] };
            *(void**)(prm.raw + 0x10) = ref[0] ? handleToEnt(ref) : nullptr;
            *(UINT32*)(prm.raw + 0x18) = 0xFFFFFFFF;
            *(UINT32*)(prm.raw + 0x61) = 1;
            void** app = appearance(rec, j->model, &prm);
            if (app) *(void**)(d.raw + 0x98) = *app;
            *(UINT32*)(d.raw + 0xa0) = j->spec;
        }
        *(UINT32*)(d.raw + 0x154) = threadVal;
        d.raw[0x158] = 0;
        for (int i = 0; i < j->npokes; ++i) if (j->pokes[2 * i] < sizeof d.raw) d.raw[j->pokes[2 * i]] = (UINT8)j->pokes[2 * i + 1];

        static DoneCtx dctx; static WantedCtx wctx; static UINT8 fctx;
        Closure done   = { &dctx, (void*)PedDone,   base + 0x5f18a20, base + 0x0004380 };
        Closure fail   = { &fctx, (void*)PedFail,   base + 0x0004380, base + 0x0004380 };
        Closure wanted = { &wctx, (void*)PedWanted, base + 0x1b7b630, base + 0x0004380 };
        struct alignas(32) Zeros { UINT8 raw[32]; } z = {};
        int id = request(&done, &fail, &wanted, &d, 1, &z);
        result = id == -1 ? -3 : 0;
        j->handle[0] = (UINT64)(INT64)id;                                     // request id, for vnSpawnPedPoll
        void** f1 = (void**)(d.raw + 0x130); if (*f1) releaseFld(*f1, f1); *f1 = nullptr;
        void** f2 = (void**)(d.raw + 0x110); if (*f2) { auto vt = *(void (***)(void*))*f2; vt[2](*f2); }
    }
    lockLeave(nativeLock);
    return result;
}

/// Starts an async ped spawn. 0 = requested (request id in *requestId), -1/-2/-3/-100/-200 as vnSpawnPed.
EXPORT int vnSpawnPedAsync(UINT64 model, float x, float y, float z, float heading, const UINT64* ref, int* requestId, UINT32* spec,
                            const UINT32* pokes, int npokes)
{
    SpawnPedJob j = { model, x, y, z, heading, { ref ? ref[0] : 0, ref ? ref[1] : 0 }, { 0, 0 }, 0, pokes, npokes, -1 };
    int r = RunOnGame(SpawnPedAsyncNow, &j);
    if (requestId) *requestId = (int)(INT64)j.handle[0];
    if (spec) *spec = j.spec;
    return r;
}

// OFF by default (2026-12-08): registering our async peds with the script handler (0x140cb5900) was
// followed by a hang and a crash once those peds were deleted; see docs/ped-spawning.md.
static volatile LONG g_registerOnSpawn = 0;
EXPORT void vnSetRegisterOnSpawn(int on) { g_registerOnSpawn = on ? 1 : 0; }

struct PollJob { int id; UINT64 handle[2]; };
static int PollNow(void* arg)
{
    PollJob* p = (PollJob*)arg;
    AsyncResult* r = AsyncSlot(p->id);
    if (!r) return 0;                                                         // still pending
    if (r->state == 2 || !r->ped) return -3;                                  // the game gave up
    UINT8* base = GameBase();
    if (!base) return -100;
    ((void (*)(void*, UINT64*, int))(base + 0x02a6520))(r->ped, p->handle, 2);
    // Give the ped a script component owned by the current script thread, as the game's synchronous
    // create path (0x144c0cdc7) and SET_ENTITY_AS_MISSION_ENTITY (0x141852cc9: (e, 0, 0, 0, 0, 0)) do.
    // Without it DELETE_ENTITY can't delete the ped (no component -> it only clears the handle).
    if (!r->registered && g_registerOnSpawn) {
        auto lockEnter = (void (*)(void*))(base + 0x0004b40);
        auto lockLeave = (void (*)(void*))(base + 0x4d9dab0);
        auto registerEntity = (void (*)(void*, int, UINT32, UINT64, UINT64, UINT8))(base + 0x0cb5900);
        lockEnter(base + 0xaad44e0);
        __try { registerEntity(r->ped, 0, 0, 0, 0, 0); }
        __finally { lockLeave(base + 0xaad44e0); }
        r->registered = 1;
    }
    return 1;
}
/// 1 = created (handle in out), 0 = pending, -3 = failed. Also reports callback counts (debug).
EXPORT int vnSpawnPedPoll(int requestId, UINT64* out, int* doneCount, int* failCount)
{
    PollJob p = { requestId, { 0, 0 } };
    int r = RunOnGame(PollNow, &p);
    if (out) { out[0] = p.handle[0]; out[1] = p.handle[1]; }
    if (doneCount) *doneCount = g_asyncDone;
    if (failCount) *failCount = g_asyncFail;
    return r;
}

// ---- generic game call, for experiments from (hot-reloadable) managed code: calls base+rva with up
// to 8 integer/pointer arguments on the game thread, under the native lock, inside an SEH guard.
// Only for functions whose arguments are all integers or pointers.
struct GameCallJob { UINT32 rva; UINT64 a[8]; UINT64 ret; };
static int GameCallNow(void* arg)
{
    GameCallJob* j = (GameCallJob*)arg;
    UINT8* base = GameBase();
    if (!base) return -100;
    typedef UINT64 (*Fn)(UINT64, UINT64, UINT64, UINT64, UINT64, UINT64, UINT64, UINT64);
    auto lockEnter = (void (*)(void*))(base + 0x0004b40);
    auto lockLeave = (void (*)(void*))(base + 0x4d9dab0);
    lockEnter(base + 0xaad44e0);
    __try { j->ret = ((Fn)(base + j->rva))(j->a[0], j->a[1], j->a[2], j->a[3], j->a[4], j->a[5], j->a[6], j->a[7]); }
    __finally { lockLeave(base + 0xaad44e0); }                               // released even if it crashed
    return 0;
}
/// Returns 0 and the function's result in *ret; -100 unknown build, -200 not in a tick, -300 it crashed.
EXPORT int vnGameCall(UINT32 rva, const UINT64* args, UINT64* ret)
{
    GameCallJob j = { rva };
    for (int i = 0; i < 8; ++i) j.a[i] = args ? args[i] : 0;
    int r = RunOnGame(GameCallNow, &j);
    if (ret) *ret = j.ret;
    return r;
}
/// The game image base (0 = unknown build), for reading game memory from managed code.
EXPORT UINT64 vnGameBase() { return (UINT64)GameBase(); }

// The game's own "create ped in vehicle seat" (single-player, synchronous): fully sets the ped up,
// including whatever adds it to the world, which our free-standing version above misses.
struct SpawnInVehicleJob { UINT64 veh[2]; UINT64 model; int seat; UINT64 handle[2]; };
static int SpawnInVehicleNow(void* arg)
{
    SpawnInVehicleJob* j = (SpawnInVehicleJob*)arg;
    j->handle[0] = j->handle[1] = 0;
    UINT8* base = GameBase();
    if (!base) return -100;
    auto lockEnter = (void (*)(void*))(base + 0x0004b40);
    auto lockLeave = (void (*)(void*))(base + 0x4d9dab0);
    auto modelLookup = (void* (*)(UINT64, UINT32*, void*))(base + 0x00bf810);
    auto modelInfo = (void* (*)(UINT32))(base + 0x4e929d0);
    auto modelLoaded = (bool (*)(UINT32))(base + 0x4f16110);
    auto create = (void (*)(UINT64*, UINT64*, UINT64, int, UINT8, UINT8, UINT8))(base + 0x4c0cc00);
    int result;
    lockEnter(base + 0xaad44e0);
    UINT32 idx = 0x3fffff;
    if (!modelLookup(j->model, &idx, nullptr) || (idx & 0x3fffff) == 0x3fffff) result = -1;
    else if (!modelInfo(idx) || !modelLoaded(idx)) result = -2;
    else {
        UINT64 out[2] = { 0, 0 }, veh[2] = { j->veh[0], j->veh[1] };
        create(out, veh, j->model, j->seat, 0, 1, 0);
        j->handle[0] = out[0]; j->handle[1] = out[1];
        result = out[0] ? 0 : -3;
    }
    lockLeave(base + 0xaad44e0);
    return result;
}
EXPORT int vnSpawnPedInVehicle(const UINT64* veh, UINT64 model, int seat, UINT64* out)
{
    SpawnInVehicleJob j = { { veh[0], veh[1] }, model, seat, { 0, 0 } };
    int r = RunOnGame(SpawnInVehicleNow, &j);
    if (out) { out[0] = j.handle[0]; out[1] = j.handle[1]; }
    return r;
}

/// Creates a ped of 'model' (64-bit model key) at x, y, z facing 'heading' degrees. Call from managed
/// code during a tick. 0 = created, handle in out[0..1]; -1 unknown model, -2 model not loaded,
/// -3 the game refused, -100 unknown game build, -200 not inside a tick.
/// 'ref' = an entity near the spot (the player), used by the appearance setup. 'spec' gets the
/// spec hash found for the model (0 = none: the ped will have no appearance).
EXPORT int vnSpawnPed(UINT64 model, float x, float y, float z, float heading, const UINT64* ref, UINT64* out, UINT32* spec,
                       const UINT32* pokes, int npokes, int flag)
{
    SpawnPedJob j = { model, x, y, z, heading, { ref ? ref[0] : 0, ref ? ref[1] : 0 }, { 0, 0 }, 0, pokes, npokes, flag };
    int r = RunOnGame(SpawnPedNow, &j);
    if (out) { out[0] = j.handle[0]; out[1] = j.handle[1]; }
    if (spec) *spec = j.spec;
    return r;
}

// ---- managed thread

static bool StartManaged()
{
    wchar_t dll[MAX_PATH];
    GetModuleFileNameW(g_self, dll, MAX_PATH);
    wchar_t* slash = wcsrchr(dll, L'\\');
    if (!slash) return false;
    lstrcpyW(slash + 1, L"VINet.Host.dll");
    if (GetFileAttributesW(dll) == INVALID_FILE_ATTRIBUTES) { Say("VINet: %ls is missing", dll); return false; }

    ICLRMetaHost* meta = nullptr;
    ICLRRuntimeInfo* info = nullptr;
    ICLRRuntimeHost* host = nullptr;
    HRESULT hr = CLRCreateInstance(CLSID_CLRMetaHost, IID_PPV_ARGS(&meta));
    if (SUCCEEDED(hr)) hr = meta->GetRuntime(L"v4.0.30319", IID_PPV_ARGS(&info));
    if (SUCCEEDED(hr)) hr = info->GetInterface(CLSID_CLRRuntimeHost, IID_PPV_ARGS(&host));
    if (SUCCEEDED(hr)) hr = host->Start();
    if (FAILED(hr)) { Say("VINet: could not start .NET 4.8 (hr 0x%08lx)", (unsigned long)hr); return false; }

    wchar_t arg[32];
    swprintf(arg, 32, L"%llx", (unsigned long long)(UINT_PTR)&g_bridge);
    DWORD ret = 0;
    hr = host->ExecuteInDefaultAppDomain(dll, L"VINetHost.Entry", L"Init", arg, &ret);
    if (FAILED(hr) || ret != 0 || !g_bridge.tick) {
        Say("VINet: VINetHost.Entry.Init failed (hr 0x%08lx, returned %lu)", (unsigned long)hr, (unsigned long)ret);
        return false;
    }
    Say("VINet: .NET started on its own thread %lu, managed host ready", g_managedTid);
    return true;
}

static DWORD WINAPI ManagedThread(void*)
{
    g_managedTid = GetCurrentThreadId();
    bool ok = StartManaged();
    g_req = ok ? REQ_STARTED : REQ_FAILED;
    SetEvent(g_evReq);
    if (!ok) return 1;
    for (;;) {
        Await(g_evTick, INFINITE);
        g_bridge.tick();   // the managed side catches its own exceptions
        g_req = REQ_TICK_DONE;
        SetEvent(g_evReq);
    }
}

// ---- script fiber (game thread)

// Serves native requests until the managed side reports 'until'. False if it never does (hung).
static bool Serve(LONG until)
{
    for (;;) {
        if (Await(g_evReq, 10000) != WAIT_OBJECT_0) return false;
        LONG r = g_req;
        if (r == REQ_JOB) {
            __try { g_jobRet = g_jobFn(g_jobArg); } __except (EXCEPTION_EXECUTE_HANDLER) { g_jobRet = -300; }
            SetEvent(g_evDone);
            continue;
        }
        if (r != REQ_NATIVE) return r == until;
        nativeInit(g_hash);
        for (int i = 0; i < g_argc; ++i) nativePush64(g_args[i]);
        UINT64* res = nativeCall();
        if (res) memcpy(g_ret, res, sizeof g_ret); else memset(g_ret, 0, sizeof g_ret);
        SetEvent(g_evDone);
    }
}

static void ScriptMain()
{
    g_evTick = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    g_evReq = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    g_evDone = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    HANDLE t = (g_evTick && g_evReq && g_evDone) ? CreateThread(nullptr, 0, ManagedThread, nullptr, 0, nullptr) : nullptr;
    if (!t) { Say("VINet: could not start the managed thread (%lu)", GetLastError()); for (;;) scriptWait(10000); }
    CloseHandle(t);
    // Start-up does no native calls; wait for it without blocking the game.
    while (WaitForSingleObject(g_evReq, 0) != WAIT_OBJECT_0) scriptWait(0);
    if (g_req != REQ_STARTED) { for (;;) scriptWait(10000); }
    DWORD last = 0;
    for (;;) {
        // ScriptHookVI ticks up to 250 times a second; managed scripts need a frame's worth at most.
        if (GetTickCount() - last < 10) { scriptWait(0); continue; }
        last = GetTickCount();
        SetEvent(g_evTick);
        if (!Serve(REQ_TICK_DONE)) {
            Say("VINet: managed tick took over 10 s; VINet stops running scripts");
            for (;;) scriptWait(10000);
        }
        scriptWait(0);
    }
}

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH) {
        g_self = module;
        DisableThreadLibraryCalls(module);
        scriptRegister(module, ScriptMain);
    } else if (reason == DLL_PROCESS_DETACH) {
        scriptUnregister(module);
    }
    return TRUE;
}
