// Loads VINet.asi next to the fake ScriptHookVI.dll and drives a few seconds of script ticks, with
// the recruit test set to recruit at tick 5 and release at tick 10.
// Pass: the position logger ran, and the fake saw every recruit/release native with the right slots.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdio.h>

int main()
{
    SetEnvironmentVariableW(L"VINET_TEST_RECRUIT", L"1");
    HMODULE fake = LoadLibraryW(L"ScriptHookVI.dll");
    if (!fake) { printf("FAIL: fake ScriptHookVI.dll not loaded (%lu)\n", GetLastError()); return 1; }
    auto hasScript = (int (*)())GetProcAddress(fake, "fakeHasScript");
    auto calls = (int (*)())GetProcAddress(fake, "fakeNativeCalls");
    auto errors = (int (*)())GetProcAddress(fake, "fakeErrors");
    auto tick = (void (*)())GetProcAddress(fake, "fakeTick");

    wchar_t asiPath[MAX_PATH];
    GetFullPathNameW(L"mods\\VINet.asi", MAX_PATH, asiPath, nullptr);
    HMODULE asi = LoadLibraryExW(asiPath, nullptr, LOAD_WITH_ALTERED_SEARCH_PATH);
    if (!asi) { printf("FAIL: VINet.asi not loaded (%lu)\n", GetLastError()); return 1; }
    if (!hasScript()) { printf("FAIL: VINet.asi registered no script\n"); return 1; }

    // Tick from two OS threads in turn, as the game does (its script threads take turns calling the
    // hooked native, so ScriptHookVI's script fiber hops between them).
    struct Run { void (*tick)(); int ticks; } run = { tick, 0 };
    auto worker = [](void* p) -> DWORD {
        Run* r = (Run*)p; DWORD start = GetTickCount();
        while (GetTickCount() - start < 1500) { r->tick(); ++r->ticks; Sleep(16); }
        return 0;
    };
    for (int i = 0; i < 2; ++i) {
        HANDLE t = CreateThread(nullptr, 0, worker, &run, 0, nullptr);
        WaitForSingleObject(t, INFINITE); CloseHandle(t);
        if (i == 0) {   // "rebuild" VINet.dll: the host should notice and reload the scripts
            HANDLE f = CreateFileW(L"mods\\VINet.dll", FILE_WRITE_ATTRIBUTES, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_EXISTING, 0, nullptr);
            if (f == INVALID_HANDLE_VALUE) { printf("FAIL: VINet.dll is locked (%lu)\n", GetLastError()); return 1; }
            FILETIME ft; GetSystemTimeAsFileTime(&ft); SetFileTime(f, nullptr, nullptr, &ft); CloseHandle(f);
        }
    }
    int ticks = run.ticks;
    printf("ticks %d, native calls %d, errors %d\n", ticks, calls(), errors());
    auto reloads = (int (*)())GetProcAddress(fake, "fakeRecruitRounds");
    bool ok = calls() >= 20 && errors() == 0 && reloads && reloads() == 2;
    if (reloads) printf("recruit/release rounds %d (2 = the reload happened)\n", reloads());
    printf(ok ? "PASS\n" : "FAIL\n");
    return ok ? 0 : 1;
}
