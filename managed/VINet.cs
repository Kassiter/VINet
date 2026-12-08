// VINet.dll - managed side of the VINet host (.NET Framework 4.8).
//
// VINet.Host.dll (host/Host.cs) loads this assembly from bytes into a reloadable AppDomain and calls
// Runtime.Start / Tick / Stop. Rebuild while the game runs and press Insert (or just wait: the host
// notices the new file) to reload. Natives are called through ScriptHookVI.dll's exports, packed per the layout strings in
// Natives.cs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace VINet
{
    /// <summary>Native calls go through VINet.asi, which runs them on the game's script thread (managed
    /// code runs on VINet's own thread: the CLR can't run on ScriptHookVI's thread-hopping fiber).
    /// Logging and lookups go straight to ScriptHookVI.</summary>
    internal static class Shvi
    {
        const string Dll = "ScriptHookVI.dll", Host = "VINet.asi";
        [DllImport(Host, EntryPoint = "vnNativeInit")] public static extern void nativeInit(ulong hash);
        [DllImport(Host, EntryPoint = "vnNativePush64")] public static extern void nativePush64(ulong value);
        [DllImport(Host, EntryPoint = "vnNativeCall")] public static extern IntPtr nativeCall();
        [DllImport(Host)] public static extern int vnSpawnPedInVehicle([In] ulong[] veh, ulong model, int seat, [Out] ulong[] handle);
        [DllImport(Host)] public static extern int vnSpawnPed(ulong model, float x, float y, float z, float heading, [In] ulong[] near, [Out] ulong[] handle, out uint spec,
            [In] uint[] pokes, int npokes, int flag);
        [DllImport(Host)] public static extern int vnSpawnPedAsync(ulong model, float x, float y, float z, float heading, [In] ulong[] near, out int requestId, out uint spec,
            [In] uint[] pokes, int npokes);
        [DllImport(Host)] public static extern int vnSpawnPedPoll(int requestId, [Out] ulong[] handle, out int doneCount, out int failCount);
        [DllImport(Host)] public static extern int vnGameCall(uint rva, [In] ulong[] args, out ulong ret);
        [DllImport(Host)] public static extern ulong vnGameBase();
        [DllImport(Dll, CharSet = CharSet.Ansi)] public static extern void shviLog(string text);
        [DllImport(Dll)] public static extern int shviNativeExists(ulong hash);
    }

    /// <summary>An entity handle: 16 opaque bytes in this game. Pass back exactly as returned.</summary>
    public struct Entity : IEquatable<Entity>
    {
        public ulong Lo, Hi;
        public Entity(ulong lo, ulong hi) { Lo = lo; Hi = hi; }
        public bool IsNull { get { return Lo == 0; } }
        public bool Equals(Entity o) { return Lo == o.Lo && Hi == o.Hi; }
        public override bool Equals(object o) { return o is Entity && Equals((Entity)o); }
        public override int GetHashCode() { return Lo.GetHashCode() ^ Hi.GetHashCode(); }
        public override string ToString() { return string.Format("{0:x}:{1:x}", Lo, Hi); }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Vector3
    {
        public float X, Y, Z, W;
        public Vector3(float x, float y, float z) { X = x; Y = y; Z = z; W = 0; }
        public float DistanceTo(Vector3 o) { float dx = X - o.X, dy = Y - o.Y, dz = Z - o.Z; return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz); }
        public override string ToString() { return string.Format("{0:F2}, {1:F2}, {2:F2}", X, Y, Z); }
    }

    /// <summary>The result slots of the last native call (valid until the next call).</summary>
    public struct NativeResult
    {
        readonly IntPtr _p;
        internal NativeResult(IntPtr p) { _p = p; }
        public int Int { get { return Marshal.ReadInt32(_p); } }
        public uint UInt { get { return (uint)Marshal.ReadInt32(_p); } }
        public ulong ULong { get { return (ulong)Marshal.ReadInt64(_p); } }
        public bool Bool { get { return (Marshal.ReadInt32(_p) & 0xFF) != 0; } }
        public float Float { get { return BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(_p)), 0); } }
        public Entity Entity { get { return new Entity((ulong)Marshal.ReadInt64(_p), (ulong)Marshal.ReadInt64(_p, 8)); } }
        public Vector3 Vector3 { get { return (Vector3)Marshal.PtrToStructure(_p, typeof(Vector3)); } }
    }

    /// <summary>A 16-byte scratch buffer for E / X / I arguments (out or in-out pointers).</summary>
    public sealed class Ref
    {
        internal readonly IntPtr Ptr;
        public Ref() { Ptr = Marshal.AllocHGlobal(16); Clear(); }
        public Ref(Entity e) : this() { Entity = e; }
        ~Ref() { Marshal.FreeHGlobal(Ptr); }
        public void Clear() { Marshal.WriteInt64(Ptr, 0); Marshal.WriteInt64(Ptr, 8, 0); }
        public Entity Entity {
            get { return new Entity((ulong)Marshal.ReadInt64(Ptr), (ulong)Marshal.ReadInt64(Ptr, 8)); }
            set { Marshal.WriteInt64(Ptr, (long)value.Lo); Marshal.WriteInt64(Ptr, 8, (long)value.Hi); }
        }
        public int Int { get { return Marshal.ReadInt32(Ptr); } }
    }

    public static class Native
    {
        /// <summary>Log each call's name before making it, so a crash points at the native.</summary>
        public static bool TraceCalls = true;

        /// <summary>Calls a native, packing args per its layout. Throws (without calling) on a mismatch.</summary>
        public static NativeResult Invoke(NativeInfo n, params object[] args)
        {
            string layout = n.Layout;
            int gt = layout.IndexOf('>');
            string codes = gt < 0 ? layout : layout.Substring(0, gt);
            int need = 0; foreach (char c in codes) if (c != 'q') need++;
            if (args.Length != need)
                throw new ArgumentException(string.Format("{0}: layout {1} takes {2} args, got {3}", n.Name, layout, need, args.Length));
            if (TraceCalls) Log.Write("call " + n.Name + (n.Confidence == Confidence.Confirmed ? "" : " [" + n.Confidence + "]"));

            Shvi.nativeInit(n.Hash);
            int a = 0;
            foreach (char c in codes) {
                switch (c) {
                    case 'q': Shvi.nativePush64(0); break;
                    case 'e': { var e = (Entity)args[a++]; Shvi.nativePush64(e.Lo); Shvi.nativePush64(e.Hi); break; }
                    case 'w': {
                        var v = (Vector3)args[a++];
                        Shvi.nativePush64(Bits(v.X) | ((ulong)Bits(v.Y) << 32));
                        Shvi.nativePush64(Bits(v.Z));
                        break;
                    }
                    case 'i': Shvi.nativePush64((ulong)(long)Convert.ToInt32(args[a++])); break;
                    case 'u': Shvi.nativePush64(Convert.ToUInt32(args[a++])); break;
                    case 'K': Shvi.nativePush64(Convert.ToUInt64(args[a++])); break;
                    case 'f': Shvi.nativePush64(Bits(Convert.ToSingle(args[a++]))); break;
                    case 'b': Shvi.nativePush64((bool)args[a++] ? 1UL : 0UL); break;
                    case 'E': case 'X': case 'I': Shvi.nativePush64((ulong)((Ref)args[a++]).Ptr.ToInt64()); break;
                    default: throw new ArgumentException(n.Name + ": unknown layout code " + c);
                }
            }
            return new NativeResult(Shvi.nativeCall());
        }

        static uint Bits(float f) { return (uint)BitConverter.ToInt32(BitConverter.GetBytes(f), 0); }
    }

    /// <summary>Hash of a name, the game's case-insensitive one-at-a-time hash (joaat).</summary>
    public static class Joaat
    {
        public static uint Of(string s)
        {
            uint h = 0;
            foreach (char ch in s.ToLowerInvariant()) { h += (byte)ch; h += h << 10; h ^= h >> 6; }
            h += h << 3; h ^= h >> 11; h += h << 15;
            return h;
        }
    }

    // ---------------------------------------------------------------- SHVDN-style API (first pieces)

    public class GameEntity
    {
        public readonly Entity Handle;
        public GameEntity(Entity handle) { Handle = handle; }
        public bool IsNull { get { return Handle.IsNull; } }
        public Vector3 Position { get { return Native.Invoke(N.GET_ENTITY_COORDS, Handle, false).Vector3; } }
        public float Heading { get { return Native.Invoke(N.GET_ENTITY_HEADING, Handle).Float; } }
        public int Health { get { return Native.Invoke(N.GET_ENTITY_HEALTH, Handle).Int; } }
        public uint Model { get { return Native.Invoke(N.GET_ENTITY_MODEL, Handle).UInt; } }
        /// <summary>The whole 64-bit value GET_ENTITY_MODEL returns (the game's model key).</summary>
        public ulong ModelKey { get { return Native.Invoke(N.GET_ENTITY_MODEL, Handle).ULong; } }
        public bool IsDead { get { return Native.Invoke(N.IS_ENTITY_DEAD, Handle).Bool; } }
        public void MarkAsMission() { Native.Invoke(N.SET_ENTITY_AS_MISSION_ENTITY, Handle, true, true); }
        public void MarkAsNoLongerNeeded() { Native.Invoke(N.SET_ENTITY_AS_NO_LONGER_NEEDED, new Ref(Handle)); }
        public void Delete() { Native.Invoke(N.DELETE_ENTITY, new Ref(Handle)); }
        public override string ToString() { return Handle.ToString(); }
    }

    public sealed class Ped : GameEntity
    {
        public Ped(Entity handle) : base(handle) { Task = new PedTasks(this); }
        public readonly PedTasks Task;
        public bool IsPlayer { get { return Native.Invoke(N.IS_PED_A_PLAYER, Handle).Bool; } }
        public bool IsHuman { get { return Native.Invoke(N.IS_PED_HUMAN, Handle).Bool; } }
        public bool IsDeadOrDying { get { return Native.Invoke(N.IS_PED_DEAD_OR_DYING, Handle, true).Bool; } }
        public uint RelationshipGroup {
            get { return Native.Invoke(N.GET_PED_RELATIONSHIP_GROUP_HASH, Handle).UInt; }
            set { Native.Invoke(N.SET_PED_RELATIONSHIP_GROUP_HASH, Handle, value); }
        }
        public int GroupIndex { get { return Native.Invoke(N.GET_PED_GROUP_INDEX, Handle).Int; } }
        public void JoinGroup(int group) { Native.Invoke(N.SET_PED_AS_GROUP_MEMBER, Handle, group); }
        public void LeaveGroup() { Native.Invoke(N.REMOVE_PED_FROM_GROUP, Handle); }
        public bool BlockPermanentEvents { set { Native.Invoke(N.SET_BLOCKING_OF_NON_TEMPORARY_EVENTS, Handle, value); } }
        public bool KeepTask { set { Native.Invoke(N.SET_PED_KEEP_TASK, Handle, value); } }
        public void SetCombatAttribute(int attribute, bool on) { Native.Invoke(N.SET_PED_COMBAT_ATTRIBUTES, Handle, attribute, on); }
    }

    public sealed class PedTasks
    {
        readonly Ped _ped;
        internal PedTasks(Ped ped) { _ped = ped; }
        /// <summary>Follow an entity at an offset. speed ~1 walk, ~2 run, ~3 sprint (GTA V scale).</summary>
        public void FollowToOffsetOf(GameEntity target, Vector3 offset, float speed, float stoppingRange)
        {
            Native.Invoke(N.TASK_FOLLOW_TO_OFFSET_OF_ENTITY, _ped.Handle, target.Handle, offset, speed, -1, stoppingRange,
                true, false, false, false, false, false);
        }
        public void ClearAll() { Native.Invoke(N.CLEAR_PED_TASKS, _ped.Handle, true, false); }
    }

    public static class Game
    {
        public static Ped PlayerPed { get { return new Ped(Native.Invoke(N.PLAYER_PED_ID).Entity); } }
        public static long Ticks { get { return Engine.Ticks; } }
    }

    public static class World
    {
        /// <summary>The closest ped to a point, or null. May return the player; check IsPlayer.</summary>
        public static Ped GetClosestPed(Vector3 at, float radius)
        {
            var found = new Ref();
            bool ok = Native.Invoke(N.GET_CLOSEST_PED, at, radius, true, true, found, false, true, false, -1).Bool;
            return ok && !found.Entity.IsNull ? new Ped(found.Entity) : null;
        }

        /// <summary>Creates a ped right away (the game's single-player path, see docs/ped-spawning.md).
        /// The model must be loaded (Model.Request). Returns null on failure; LastSpawnResult says why:
        /// -1 unknown model, -2 model not loaded, -3 refused, -100 unknown game build, -300 crashed and
        /// was caught.</summary>
        public static Ped CreatePed(ulong modelKey, Vector3 at, float heading)
        {
            var h = new ulong[2];
            Entity me = Game.PlayerPed.Handle;
            var pokes = new List<uint>();
            foreach (var kv in SpawnPokes) { pokes.Add(kv.Key); pokes.Add(kv.Value); }
            LastSpawnResult = Shvi.vnSpawnPed(modelKey, at.X, at.Y, at.Z, heading, new[] { me.Lo, me.Hi }, h, out LastSpawnSpec,
                pokes.ToArray(), SpawnPokes.Count, SpawnFlag);
            return LastSpawnResult == 0 && h[0] != 0 ? new Ped(new Entity(h[0], h[1])) : null;
        }
        public static int LastSpawnResult;
        public static uint LastSpawnSpec;
        /// <summary>Experiment knobs (hot-reloadable): bytes written into the creation descriptor before
        /// the factory runs, and the game's "spawn flag" value (-1 = 0).</summary>
        public static readonly Dictionary<uint, uint> SpawnPokes = new Dictionary<uint, uint>();
        public static int SpawnFlag = -1;

        /// <summary>Creates a ped in a vehicle seat with the game's own function (-1 = driver).</summary>
        public static Ped CreatePedInVehicle(GameEntity vehicle, ulong modelKey, int seat)
        {
            var h = new ulong[2];
            LastSpawnResult = Shvi.vnSpawnPedInVehicle(new[] { vehicle.Handle.Lo, vehicle.Handle.Hi }, modelKey, seat, h);
            return LastSpawnResult == 0 && h[0] != 0 ? new Ped(new Entity(h[0], h[1])) : null;
        }

        /// <summary>The closest vehicle to a point, or null.</summary>
        public static GameEntity GetClosestVehicle(Vector3 at, float radius, int flags)
        {
            Entity e = Native.Invoke(N.GET_CLOSEST_VEHICLE, at, radius, 0u, flags).Entity;
            return e.IsNull ? null : new GameEntity(e);
        }
    }

    public static class ModelLoader
    {
        public static void Request(ulong key) { Native.Invoke(N.REQUEST_MODEL_RAW, key, false); }
        public static bool IsLoaded(ulong key) { return Native.Invoke(N.HAS_MODEL_LOADED_RAW, key).Bool; }
    }

    public static class Keys
    {
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        static readonly bool[] _down = new bool[256];

        /// <summary>True once per press, only while the game's window has focus.</summary>
        public static bool JustPressed(int vk)
        {
            uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid);
            bool focus = pid == (uint)Process.GetCurrentProcess().Id;
            bool d = focus && (GetAsyncKeyState(vk) & 0x8000) != 0;
            bool pressed = d && !_down[vk];
            _down[vk] = d;
            return pressed;
        }
    }

    // ---------------------------------------------------------------- host

    public abstract class Script
    {
        public abstract void OnTick();
        /// <summary>Called before the scripts are reloaded or the game closes VINet: clean up what you made.</summary>
        public virtual void OnUnload() { }
    }

    public static class Log
    {
        static string _path;
        public static string Folder { get; private set; }
        internal static void Open(string folder) { Folder = folder; _path = Path.Combine(folder, "VINet.log"); }

        public static void Write(string text)
        {
            string line = DateTime.Now.ToString("HH:mm:ss.fff") + " " + text;
            try { if (_path != null) File.AppendAllText(_path, line + Environment.NewLine, Encoding.UTF8); } catch { }
            try { Shvi.shviLog("VINet: " + text); } catch { }
            if (!text.StartsWith("call ") && !text.StartsWith("tick ")) UI.Notify(text);   // not the per-call / position spam
        }
    }

    /// <summary>Script time, for scripts.</summary>
    public static class Engine
    {
        internal static long TickCount;
        public static long Ticks { get { return TickCount; } }
    }

    /// <summary>Loaded by VINet.Host.dll in a reloadable AppDomain (see host/Host.cs).</summary>
    public sealed class Runtime : VINetHost.IScriptRuntime
    {
        readonly List<Script> _scripts = new List<Script>();

        // Game controls blocked while the F6 menu is open (the arrows otherwise open the phone).
        static readonly uint[] MenuBlockedControls = BuildBlocked();
        static uint[] BuildBlocked()
        {
            string[] names = {
                "INPUT_PHONE", "INPUT_PHONE_UP", "INPUT_PHONE_DOWN", "INPUT_PHONE_LEFT", "INPUT_PHONE_RIGHT", "INPUT_PHONE_SELECT", "INPUT_PHONE_CANCEL",
                "INPUT_CELLPHONE_UP", "INPUT_CELLPHONE_DOWN", "INPUT_CELLPHONE_LEFT", "INPUT_CELLPHONE_RIGHT", "INPUT_CELLPHONE_SELECT", "INPUT_CELLPHONE_CANCEL",
                "INPUT_GAME_MENU_UP", "INPUT_GAME_MENU_DOWN", "INPUT_GAME_MENU_LEFT", "INPUT_GAME_MENU_RIGHT", "INPUT_GAME_MENU_ACCEPT", "INPUT_GAME_MENU_CANCEL",
                "INPUT_FRONTEND_UP", "INPUT_FRONTEND_DOWN", "INPUT_FRONTEND_LEFT", "INPUT_FRONTEND_RIGHT", "INPUT_FRONTEND_ACCEPT", "INPUT_FRONTEND_CANCEL",
                "INPUT_REVEAL_HUD", "INPUT_OPEN_WHEEL_MENU", "INPUT_SELECT_NEXT_WEAPON", "INPUT_SELECT_PREV_WEAPON", "INPUT_ENTER",
            };
            var r = new uint[names.Length];
            for (int i = 0; i < names.Length; i++) r[i] = Joaat.Of(names[i]);
            return r;
        }

        public void Start(string folder)
        {
            Log.Open(folder);
            var recruit = new RecruitTest(); var spawn = new SpawnTest();
            _scripts.Add(new PlayerPositionLogger());
            _scripts.Add(recruit);
            _scripts.Add(spawn);
            UI.Title = "VINet";
            UI.Menu.Add(new MenuItem { Label = "Spawn ped in front", Key = "F9", OnSelect = spawn.Spawn });
            UI.Menu.Add(new MenuItem { Label = "Spawn experiment", Key = "F11", OnChange = spawn.ChangeExperiment, Value = () => spawn.ExperimentName });
            UI.Menu.Add(new MenuItem { Label = "Delete spawned peds", Key = "F10", OnSelect = spawn.DeleteAll, Value = () => spawn.Count.ToString() });
            UI.Menu.Add(new MenuItem { Label = "Dump spawned vs model source", OnSelect = spawn.DumpCompare });
            UI.Menu.Add(new MenuItem { Label = "Poke spawned ped", OnChange = spawn.ChangePoke, OnSelect = spawn.ApplyPoke, Value = () => spawn.PokeName });
            UI.Menu.Add(new MenuItem { Label = "Recruit nearest ped", Key = "F7", OnSelect = recruit.Recruit });
            UI.Menu.Add(new MenuItem { Label = "Release recruits", Key = "F8", OnSelect = recruit.ReleaseAll, Value = () => recruit.Count.ToString() });
            UI.Menu.Add(new MenuItem { Label = "Reload scripts", Key = "Insert", OnSelect = () => UI.Notify("press Insert to reload (or rebuild: it reloads by itself)") });
            UI.Start();
            UI.Notify("VINet scripts loaded - F6 menu", System.Drawing.Color.FromArgb(240, 165, 58));
            Log.Write(string.Format("scripts started on thread {0}, CLR {1}, {2} script(s)",
                GetCurrentThreadId(), Environment.Version, _scripts.Count));
        }

        public void Tick()
        {
            Engine.TickCount++;
            if (Engine.TickCount == 1) CheckNatives();
            UI.Tick();
            if (UI.MenuOpen) {
                bool was = Native.TraceCalls; Native.TraceCalls = false;
                try { foreach (uint c in MenuBlockedControls) Native.Invoke(N.DISABLE_CONTROL_ACTION, 0, c, true); }
                catch (Exception e) { Log.Write("menu control block failed: " + e.Message); }
                finally { Native.TraceCalls = was; }
            }
            foreach (var s in _scripts) {
                try { s.OnTick(); }
                catch (Exception e) { Log.Write(s.GetType().Name + " threw: " + e); }
            }
        }

        public void Stop()
        {
            foreach (var s in _scripts) {
                try { s.OnUnload(); }
                catch (Exception e) { Log.Write(s.GetType().Name + ".OnUnload threw: " + e); }
            }
            UI.Stop();
            Log.Write("scripts stopped");
        }

        /// <summary>Logs every native in N.All that the game's table doesn't have (a wrong hash).</summary>
        static void CheckNatives()
        {
            try {
                int missing = 0;
                foreach (var n in N.All)
                    if (Shvi.shviNativeExists(n.Hash) == 0) { missing++; Log.Write(string.Format("native missing: {0} {1:X16}", n.Name, n.Hash)); }
                Log.Write(string.Format("natives checked: {0} of {1} found", N.All.Length - missing, N.All.Length));
            } catch (EntryPointNotFoundException) {
                Log.Write("natives not checked: this ScriptHookVI has no shviNativeExists");
            }
        }

        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    }
}
