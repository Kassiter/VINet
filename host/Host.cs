// VINet.Host.dll - the part of VINet that stays loaded for the whole game session.
//
// VINet.asi calls Entry.Init once (in the default AppDomain). Everything else - the API and the
// scripts in VINet.dll - runs in a child AppDomain that is loaded from a copy of the file's bytes, so
// VINet.dll is never locked: rebuild it while the game runs, and the host unloads the old domain and
// loads the new one (on Insert, or by itself when the file changes), like ScriptHookVDotNet's reload.
//
// Keep this file small and stable: changing it (or VINet.asi) still needs a game restart.
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace VINetHost
{
    /// <summary>What VINet.dll's runtime implements. Shared by both AppDomains.</summary>
    public interface IScriptRuntime
    {
        void Start(string folder);
        void Tick();
        void Stop();
    }

    /// <summary>Lives in the child domain: loads VINet.dll from bytes and forwards calls to it.</summary>
    public sealed class Loader : MarshalByRefObject
    {
        IScriptRuntime _runtime;

        public override object InitializeLifetimeService() { return null; }   // never expires

        public string Load(string folder)
        {
            string dll = Path.Combine(folder, "VINet.dll"), pdb = Path.ChangeExtension(dll, ".pdb");
            Assembly asm = File.Exists(pdb) ? Assembly.Load(File.ReadAllBytes(dll), File.ReadAllBytes(pdb))
                                            : Assembly.Load(File.ReadAllBytes(dll));
            Type t = asm.GetType("VINet.Runtime", true);
            _runtime = (IScriptRuntime)Activator.CreateInstance(t);
            _runtime.Start(folder);
            return asm.GetName().Version.ToString();
        }

        public void Tick() { _runtime.Tick(); }
        public void Stop() { if (_runtime != null) _runtime.Stop(); }
    }

    public static class Entry
    {
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate void TickFn();

        const int VK_INSERT = 0x2D;
        static TickFn _tick;                 // kept alive: the native side holds its pointer
        static string _folder, _dll, _log;
        static AppDomain _domain;
        static Loader _loader;
        static DateTime _loadedStamp, _seenStamp;
        static long _ticks, _seenAt;
        static bool _insertDown, _broken;
        static int _generation;

        /// <summary>Called by VINet.asi through ExecuteInDefaultAppDomain. arg = the Bridge address in hex.</summary>
        public static int Init(string arg)
        {
            try {
                _folder = Path.GetDirectoryName(typeof(Entry).Assembly.Location);
                _dll = Path.Combine(_folder, "VINet.dll");
                _log = Path.Combine(_folder, "VINet.log");
                IntPtr bridge = new IntPtr(long.Parse(arg, System.Globalization.NumberStyles.HexNumber));
                if (Marshal.ReadInt32(bridge) < 16) { Log("bridge too small"); return 2; }
                // The game's AppDomain has the game folder as its base, so this assembly was loaded
                // by path. Without this, the Loader proxy's type can't be matched to it by name and
                // the cast in Load fails.
                AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
                    new AssemblyName(e.Name).Name == typeof(Entry).Assembly.GetName().Name ? typeof(Entry).Assembly : null;
                Load();
                _tick = Tick;
                Marshal.WriteIntPtr(bridge, 8, Marshal.GetFunctionPointerForDelegate(_tick));
                return 0;
            } catch (Exception e) {
                Log("host Init failed: " + e);
                return 1;
            }
        }

        static void Tick()
        {
            _ticks++;
            if (InsertJustPressed()) { Log("reload requested (Insert)"); Reload(); }
            else if (_ticks % 30 == 0 && FileChangedAndSettled()) { Log("VINet.dll changed on disk; reloading"); Reload(); }
            if (_loader == null || _broken) return;
            try { _loader.Tick(); }
            catch (Exception e) { _broken = true; Log("scripts stopped after an error (press Insert to reload): " + e); }
        }

        static void Load()
        {
            _generation++;
            var setup = new AppDomainSetup { ApplicationBase = _folder };
            _domain = AppDomain.CreateDomain("VINet scripts " + _generation, null, setup);
            _loader = (Loader)_domain.CreateInstanceAndUnwrap(typeof(Loader).Assembly.FullName,typeof(Loader).FullName);
            _loadedStamp = _seenStamp = Stamp();
            try {
                string version = _loader.Load(_folder);
                _broken = false;
                Log(string.Format("scripts loaded (generation {0}, VINet.dll {1})", _generation, version));
            } catch (Exception e) {
                _broken = true;
                Log("loading VINet.dll failed (fix it, rebuild; it reloads by itself): " + e);
            }
        }

        static void Reload()
        {
            if (_loader != null && !_broken) {
                try { _loader.Stop(); } catch (Exception e) { Log("scripts' unload threw: " + e); }
            }
            if (_domain != null) {
                try { AppDomain.Unload(_domain); } catch (Exception e) { Log("unloading the old scripts failed: " + e.Message); }
            }
            _domain = null; _loader = null;
            Load();
        }

        // A rebuild writes the file in steps: wait until its time stamp has been still for ~0.5 s.
        static bool FileChangedAndSettled()
        {
            DateTime now = Stamp();
            if (now == _loadedStamp) return false;
            if (now != _seenStamp) { _seenStamp = now; _seenAt = Environment.TickCount; return false; }
            return Environment.TickCount - _seenAt > 500;
        }

        static DateTime Stamp() { try { return File.GetLastWriteTimeUtc(_dll); } catch { return DateTime.MinValue; } }

        static bool InsertJustPressed()
        {
            bool down = (GetAsyncKeyState(VK_INSERT) & 0x8000) != 0 && GameHasFocus();
            bool just = down && !_insertDown;
            _insertDown = down;
            return just;
        }

        static bool GameHasFocus()
        {
            uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid);
            return pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        }

        static void Log(string text)
        {
            try { File.AppendAllText(_log, DateTime.Now.ToString("HH:mm:ss.fff") + " [host] " + text + Environment.NewLine, Encoding.UTF8); } catch { }
            try { shviLog("VINet: [host] " + text); } catch { }
        }

        [DllImport("ScriptHookVI.dll", CharSet = CharSet.Ansi)] static extern void shviLog(string text);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    }
}
