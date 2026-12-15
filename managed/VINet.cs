// VINet.dll - managed side of the VINet host (.NET Framework 4.8).
//
// VINet.Host.dll (host/Host.cs) loads this assembly from bytes into a reloadable AppDomain and calls
// Runtime.Start / Tick / Stop. Rebuild while the game runs and press Insert (or just wait: the host
// notices the new file) to reload. Natives are called through ScriptHookVI.dll's exports, packed per the layout strings in
// Natives.cs.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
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
        [DllImport(Host)] public static extern void vnSetRegisterOnSpawn(int on);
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
        public bool IsNull { get { return Lo == 0 && Hi == 0; } }   // the player's group handle has Lo 0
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
        public float Float { get { return BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(Ptr)), 0); } }
        public Vector3 Vector3 { get { return (Vector3)Marshal.PtrToStructure(Ptr, typeof(Vector3)); } }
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
        // Two wrappers of the same handle are the same entity (List.Contains / Remove, dictionaries).
        public override bool Equals(object o) { var g = o as GameEntity; return g != null && Handle.Equals(g.Handle); }
        public override int GetHashCode() { return Handle.GetHashCode(); }
        public bool IsNull { get { return Handle.IsNull; } }
        public Vector3 Position { get { return Native.Invoke(N.GET_ENTITY_COORDS, Handle, false).Vector3; } }
        /// <summary>Heading in degrees (0-360, GTA convention: facing = (-sin h, cos h)). The game's own
        /// heading natives work in radians in this game; this converts.</summary>
        public float Heading {
            get { return HeadingRadians * 57.2957795f; }
            set { HeadingRadians = value * 0.0174532925f; }
        }
        public float HeadingRadians {
            get { return Native.Invoke(N.GET_ENTITY_HEADING, Handle).Float; }
            set { Native.Invoke(N.SET_ENTITY_HEADING, Handle, NormalizeRadians(value)); }
        }
        internal static float NormalizeRadians(float r)
        {
            const float TwoPi = 6.28318531f;
            r %= TwoPi; if (r < 0) r += TwoPi;
            return r;
        }
        /// <summary>Where the entity faces (matrix row +0x50 of its record), or (0,0,0) if unreadable.</summary>
        public Vector3 ForwardVector {
            get {
                byte[] b = Mem.Read(Mem.EntityPtr(Handle) + 0x50, 12);
                return b == null ? new Vector3() : new Vector3(BitConverter.ToSingle(b, 0), BitConverter.ToSingle(b, 4), BitConverter.ToSingle(b, 8));
            }
        }
        public bool Exists { get { return !Handle.IsNull && Native.Invoke(N.DOES_ENTITY_EXIST, Handle).Bool; } }
        /// <summary>Moves the entity to a point and turns it (degrees), in one call.</summary>
        public void PlaceAt(Vector3 at, float headingDegrees)
        {
            float r = NormalizeRadians(headingDegrees * 0.0174532925f);
            Native.Invoke(N.SET_ENTITY_COORDS_AND_HEADING, Handle, at, r, false, false, 0.0f);
            Native.Invoke(N.SET_ENTITY_HEADING, Handle, r);
        }
        public int Health { get { return Native.Invoke(N.GET_ENTITY_HEALTH, Handle).Int; } }
        public uint Model { get { return Native.Invoke(N.GET_ENTITY_MODEL, Handle).UInt; } }
        /// <summary>The whole 64-bit value GET_ENTITY_MODEL returns (the game's model key).</summary>
        public ulong ModelKey { get { return Native.Invoke(N.GET_ENTITY_MODEL, Handle).ULong; } }
        public bool IsDead { get { return Native.Invoke(N.IS_ENTITY_DEAD, Handle).Bool; } }
        public void MarkAsMission() { Native.Invoke(N.SET_ENTITY_AS_MISSION_ENTITY, Handle, true, true); }
        public void MarkAsNoLongerNeeded() { Native.Invoke(N.SET_ENTITY_AS_NO_LONGER_NEEDED, new Ref(Handle)); }
        /// <summary>Removes the entity from the world. Returns true when it no longer exists.</summary>
        public bool Delete() { return EntityDeleter.Delete(this); }
        /// <summary>Script data on this entity (EntityData), dropped once the entity is gone.</summary>
        public void SetData(string key, object value) { EntityData.Set(Handle, key, value); }
        public T GetData<T>(string key, T fallback = default(T)) { return EntityData.Get(Handle, key, fallback); }
        public bool HasData(string key) { return EntityData.Has(Handle, key); }
        public bool RemoveData(string key) { return EntityData.Remove(Handle, key); }
        /// <summary>A map blip on this entity, made the way the game's scripts make ped blips
        /// (BLIP_ADD_FOR_ENTITY with style 0x977EADA5 and 0x48C76438). Returns the blip, 0 on failure.
        /// Remove it with Blips.Remove.</summary>
        public int AddBlip(uint style = 0x977EADA5, uint kind = 0x48C76438)
        {
            int b = Native.Invoke(N.BLIP_ADD_FOR_ENTITY, style, Handle, kind, 0, new Vector3(0, 0, 0), true).Int;
            return b == -1 ? 0 : b;
        }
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
        /// <summary>The ped's group: a 16-byte handle in this game (not an int as in GTA V). For the
        /// player this is the player's group, which followers join.</summary>
        public Entity Group { get { return Native.Invoke(N.GET_PED_GROUP_INDEX, Handle).Entity; } }
        public void JoinGroup(Entity group) { Native.Invoke(N.SET_PED_AS_GROUP_MEMBER, Handle, group); }
        public void LeaveGroup() { Native.Invoke(N.REMOVE_PED_FROM_GROUP, Handle); }
        public bool IsInGroup(Entity group) { return Native.Invoke(N.IS_PED_GROUP_MEMBER, Handle, group, false).Bool; }
        /// <summary>Whether the ped warps to the group leader when left far behind.</summary>
        public void SetCanTeleportToLeader(Entity group, bool on) { Native.Invoke(N.SET_PED_CAN_TELEPORT_TO_GROUP_LEADER, Handle, group, on); }
        public uint DefaultRelationshipGroup {
            get { return Native.Invoke(N.GET_PED_RELATIONSHIP_GROUP_DEFAULT_HASH, Handle).UInt; }
        }
        public int MaxHealth {
            get { return Native.Invoke(N.GET_PED_MAX_HEALTH, Handle).Int; }
            set { Native.Invoke(N.SET_PED_MAX_HEALTH, Handle, value); }
        }
        /// <summary>SET_ENTITY_HEALTH (killer none). Health is on the game's scale (see MaxHealth).</summary>
        public new int Health {
            get { return base.Health; }
            set { Native.Invoke(N.SET_ENTITY_HEALTH, Handle, value, new Entity(0, 0), false, false); }
        }
        public bool Invincible { set { Native.Invoke(N.SET_ENTITY_INVINCIBLE, Handle, value); } }
        /// <summary>0-100.</summary>
        public int Accuracy { set { Native.Invoke(N.SET_PED_ACCURACY, Handle, value); } }
        /// <summary>GTA V scale: 0 poor, 1 average, 2 professional (unverified in VI).</summary>
        public int CombatAbility { set { Native.Invoke(N.SET_PED_COMBAT_ABILITY, Handle, value); } }
        /// <summary>GTA V scale: 0 stationary, 1 defensive, 2 will advance, 3 will retreat (unverified in VI).</summary>
        public int CombatMovement { set { Native.Invoke(N.SET_PED_COMBAT_MOVEMENT, Handle, value); } }
        public int ShootRate { set { Native.Invoke(N.SET_PED_SHOOT_RATE, Handle, value); } }
        public void SetFleeAttributes(int flags, bool on) { Native.Invoke(N.SET_PED_FLEE_ATTRIBUTES, Handle, flags, on); }
        /// <summary>Flag ids are VI's own; GTA V's numbers don't carry over.</summary>
        public void SetConfigFlag(int flag, bool on) { Native.Invoke(N.SET_PED_CONFIG_FLAG, Handle, flag, on); }
        public bool CanRagdoll { set { Native.Invoke(N.SET_PED_CAN_RAGDOLL, Handle, value); } }
        /// <summary>The weapon hash in hand, or 0.</summary>
        public uint CurrentWeapon {
            get { var r = new Ref(); return Native.Invoke(N.GET_CURRENT_PED_WEAPON, Handle, r, 0, true).Bool ? (uint)r.Int : 0u; }
        }
        public bool HasWeapon(uint weapon) { return Native.Invoke(N.HAS_PED_GOT_WEAPON, Handle, weapon, 0, false).Bool; }
        /// <summary>Puts a weapon the ped already carries in its hands.</summary>
        public void EquipWeapon(uint weapon) { Native.Invoke(N.SET_CURRENT_PED_WEAPON, Handle, weapon, true, 0, false, false, 0); }
        public bool InfiniteAmmoClip { set { Native.Invoke(N.SET_PED_INFINITE_AMMO_CLIP, Handle, value); } }
        public bool IsInAnyVehicle { get { return Native.Invoke(N.IS_PED_IN_ANY_VEHICLE, Handle, false, false, false).Bool; } }
        /// <summary>The vehicle the ped is in (or using), or null.</summary>
        public GameEntity CurrentVehicle {
            get { Entity v = Native.Invoke(N.GET_VEHICLE_PED_IS_USING, Handle, false).Entity; return v.IsNull ? null : new GameEntity(v); }
        }
        public bool IsInCombatWith(Ped target) { return Native.Invoke(N.IS_PED_IN_COMBAT, Handle, target.Handle).Bool; }
        public bool IsInMeleeCombat { get { return Native.Invoke(N.IS_PED_IN_MELEE_COMBAT, Handle).Bool; } }
        /// <summary>Who the ped is fighting hand to hand, or null.</summary>
        public Ped MeleeTarget {
            get { Entity t = Native.Invoke(N.GET_MELEE_TARGET_FOR_PED, Handle).Entity; return t.IsNull ? null : new Ped(t); }
        }
        /// <summary>Gives a weapon by spec name, e.g. "weaponspec_pistol_military_default" (see
        /// WeaponGiver). Returns the inventory request id (&gt; 0) or a negative code; logs it.</summary>
        public int GiveWeapon(string specName, int ammo)
        {
            int r = WeaponGiver.Give(this, Joaat.Of(specName), ammo);
            Log.Write(string.Format("give weapon {0} ({1:X8}), ammo {2}, to {3}: {4}", specName, Joaat.Of(specName), ammo, this, r));
            return r;
        }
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
        public void ClearAllImmediately() { Native.Invoke(N.CLEAR_PED_TASKS_IMMEDIATELY, _ped.Handle, false, false); }
        /// <summary>Attack one ped. The style/flag arguments are left at 0 (meaning unverified).</summary>
        public void Combat(Ped target) { Native.Invoke(N.TASK_COMBAT_PED, _ped.Handle, target.Handle, 0u, 0, 0, 0); }
        /// <summary>Fight whoever the ped's relationship group hates, around a point.</summary>
        public void CombatHatedTargets(Vector3 center, float radius, int durationMs)
        {
            Native.Invoke(N.TASK_COMBAT_HATED_TARGETS, _ped.Handle, center, 0f, durationMs, 0, 0, 0u, radius);
        }
        public void GoTo(GameEntity target, int timeoutMs, float speed, float slowDownDistance)
        {
            Native.Invoke(N.TASK_GO_TO_ENTITY, _ped.Handle, target.Handle, timeoutMs, speed, slowDownDistance);
        }
        /// <summary>Wander around (e.g. a released follower walking off).</summary>
        public void Wander() { Native.Invoke(N.TASK_WANDER_STANDARD, _ped.Handle, 0f, 0); }
        /// <summary>Wander within radius m of center, pausing minWait..maxWait s between walks
        /// (GTA V meaning of the two floats, unverified in VI).</summary>
        public void WanderInArea(Vector3 center, float radius, float minWait, float maxWait)
        { Native.Invoke(N.TASK_WANDER_IN_AREA, _ped.Handle, center, radius, minWait, maxWait, false); }
        /// <summary>Stand still for durationMs (-1 = until another task).</summary>
        public void StandStill(int durationMs) { Native.Invoke(N.TASK_STAND_STILL, _ped.Handle, durationMs); }
        /// <summary>Guard the current spot: patrol within maxPatrol m, defend within defendRadius m.</summary>
        public void GuardCurrentPosition(float maxPatrol, float defendRadius, bool setDefensiveArea)
        { Native.Invoke(N.TASK_GUARD_CURRENT_POSITION, _ped.Handle, maxPatrol, defendRadius, setDefensiveArea); }
        /// <summary>Use the nearest scenario point within radius (layout guessed from the handler).</summary>
        public void UseNearestScenario(Vector3 at, float radius, int durationMs = -1)
        {
            Native.Invoke(N.TASK_USE_NEAREST_SCENARIO_TO_COORD, _ped.Handle, at, radius, durationMs, false, false, false, false);
        }
        /// <summary>Get into a vehicle seat (GTA V numbering assumed: -1 driver, 0+ passengers).
        /// speed ~1 walk, ~2 run. flag 1 = normal entry (GTA V meaning, unverified).</summary>
        public void EnterVehicle(GameEntity vehicle, int seat, int timeoutMs, float speed)
        {
            Native.Invoke(N.TASK_ENTER_VEHICLE, _ped.Handle, vehicle.Handle, timeoutMs, seat, speed, 1);
        }
        public void LeaveVehicle() { Native.Invoke(N.TASK_LEAVE_ANY_VEHICLE, _ped.Handle, 0, 0); }
    }

    public static class Game
    {
        public static Ped PlayerPed { get { return new Ped(Native.Invoke(N.PLAYER_PED_ID).Entity); } }
        public static long Ticks { get { return Engine.Ticks; } }
    }

    public static class World
    {
        /// <summary>The closest ped to a point, or null. May return the player; check IsPlayer.</summary>
        /// <summary>The ped the player is focused on (GET_PLAYER_INTERACTION_TARGET_ENTITY, trying the
        /// flag combinations the inspector uses), or null.</summary>
        public static Ped FocusedPed()
        {
            Ped me = Game.PlayerPed;
            bool[][] tries = { new[] { false, false }, new[] { true, false }, new[] { true, true } };
            foreach (var t in tries) {
                var r = new Ref();
                if (Native.Invoke(N.GET_PLAYER_INTERACTION_TARGET_ENTITY, 0, r, t[0], t[1]).Bool && !r.Entity.IsNull && !r.Entity.Equals(me.Handle))
                    return new Ped(r.Entity);
            }
            return null;
        }

        // Note: like GTA V's, GET_CLOSEST_PED skips scenario peds (people standing around chatting,
        // leaning, etc.) unless SET_SCENARIO_PEDS_CAN_BE_RETURNED_BY_NEXT_COMMAND was called first,
        // and that native isn't in VI's table. Prefer FocusedPed() to pick a specific person.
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

        /// <summary>SET_RELATIONSHIP_BETWEEN_GROUPS both ways. GTA V values: 0 companion, 1 respect,
        /// 2 like, 3 neutral, 4 dislike, 5 hate.</summary>
        public static void SetRelationship(int relationship, uint groupA, uint groupB)
        {
            Native.Invoke(N.SET_RELATIONSHIP_BETWEEN_GROUPS, relationship, groupA, groupB);
            Native.Invoke(N.SET_RELATIONSHIP_BETWEEN_GROUPS, relationship, groupB, groupA);
        }

        /// <summary>Spawns a ped through the game's async request: wait on IsDone (see PedRequest).
        /// Heading in degrees. The ped belongs to the calling script, so Delete works on it.</summary>
        public static PedRequest RequestPed(ulong modelKey, Vector3 at, float heading)
        {
            return new PedRequest(modelKey, at, heading, true);
        }

        /// <summary>RequestPed, but with showNow false the ped keeps the game's "hidden until the
        /// camera looks away" state, as ambient population does (no pop-in).</summary>
        public static PedRequest RequestPed(ulong modelKey, Vector3 at, float heading, bool showNow)
        {
            return new PedRequest(modelKey, at, heading, showNow);
        }

        /// <summary>A spot near at where a ped can stand (GET_SAFE_COORD_FOR_PED). flags: GTA V's
        /// GSC_FLAG_* meaning, unverified in VI; 0 = any.</summary>
        public static bool GetSafeCoordForPed(Vector3 at, bool onGround, int flags, out Vector3 result)
        {
            var r = new Ref();
            bool ok = Native.Invoke(N.GET_SAFE_COORD_FOR_PED, at, onGround, r, flags).Bool;
            result = r.Vector3;
            return ok && (result.X != 0f || result.Y != 0f);
        }

        /// <summary>Ground height under at (searching down from at.Z), or false. The out value is read
        /// as a float at the start of the 16-byte buffer, as GTA V's GET_GROUND_Z_FOR_3D_COORD wrote it.</summary>
        public static bool GetGroundZ(Vector3 at, out float z)
        {
            var zr = new Ref(); var nr = new Ref();
            bool ok = Native.Invoke(N.GET_GROUND_Z_AND_NORMAL_FOR_3D_COORD, at, zr, nr).Bool;
            z = zr.Float;
            return ok;
        }

        /// <summary>Is any part of a sphere on screen.</summary>
        public static bool IsSphereVisible(Vector3 at, float radius) { return Native.Invoke(N.IS_SPHERE_VISIBLE, at, radius).Bool; }

        /// <summary>The in-game hour, 0..23.</summary>
        public static int ClockHours { get { return Native.Invoke(N.GET_CLOCK_HOURS).Int; } }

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

    public static class Blips
    {
        public static bool Exists(int blip) { return blip != 0 && blip != -1 && Native.Invoke(N.DOES_BLIP_EXIST, blip).Bool; }
        public static void Remove(int blip)
        {
            if (Exists(blip)) Native.Invoke(N.REMOVE_BLIP, new Ref(new Entity((ulong)(uint)blip, 0)));
        }
    }

    public abstract class Script
    {
        public abstract void OnTick();
        /// <summary>Called before the scripts are reloaded or the game closes VINet: clean up what you made.</summary>
        public virtual void OnUnload() { }
        /// <summary>Runs an iterator as a coroutine (see Coroutines.cs): yield return Wait.Ms(n),
        /// Wait.Ticks(n), Wait.Until(cond), another IEnumerator, or null for the next tick.</summary>
        public Coroutine StartCoroutine(IEnumerator body, string name = null) { return Coroutines.Start(body, this, name); }
        public void StopCoroutines() { Coroutines.StopAll(this); }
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
        /// <summary>VINet's folder (mods\VINet). Script DLLs live in its scripts\ subfolder.</summary>
        public static string Folder { get; internal set; }
    }

    /// <summary>Loads script DLLs from mods\VINet\scripts\ (from bytes, so they're never locked) and
    /// makes one of each public non-abstract Script subclass that has a parameterless constructor.
    /// Script DLLs compile against VINet.Api.dll: VINet's assembly is named VINet.Api (installed as
    /// VINet.dll for the host), so the runtime never finds a second copy on disk and every
    /// reference resolves to the VINet already loaded here. A script DLL reloads with VINet: after
    /// changing one, rewrite VINet.dll's time stamp (the script's build does).</summary>
    public static class ScriptLoader
    {
        public static void LoadAll(string dir, List<Script> into)
        {
            Assembly api = typeof(Script).Assembly;
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) => new AssemblyName(e.Name).Name == api.GetName().Name ? api : null;
            if (!Directory.Exists(dir)) return;
            foreach (string dll in Directory.GetFiles(dir, "*.dll")) {
                try {
                    string pdb = Path.ChangeExtension(dll, ".pdb");
                    Assembly asm = File.Exists(pdb) ? Assembly.Load(File.ReadAllBytes(dll), File.ReadAllBytes(pdb)) : Assembly.Load(File.ReadAllBytes(dll));
                    int n = 0;
                    foreach (Type t in asm.GetTypes()) {
                        if (!t.IsPublic || t.IsAbstract || !typeof(Script).IsAssignableFrom(t) || t.GetConstructor(Type.EmptyTypes) == null) continue;
                        try { into.Add((Script)Activator.CreateInstance(t)); n++; }
                        catch (Exception e) { Log.Write("script " + t.FullName + " failed to start: " + (e.InnerException ?? e)); }
                    }
                    Log.Write(string.Format("loaded {0}: {1} script(s)", Path.GetFileName(dll), n));
                } catch (Exception e) { Log.Write("loading " + Path.GetFileName(dll) + " failed: " + e); }
            }
        }
    }

    /// <summary>Loaded by VINet.Host.dll in a reloadable AppDomain (see host/Host.cs).</summary>
    public sealed class Runtime : VINetHost.IScriptRuntime
    {
        readonly List<Script> _scripts = new List<Script>();

        public void Start(string folder)
        {
            Engine.Folder = folder;
            Log.Open(folder);
            EntityDeleter.AllowExperimentalOwnership = false;                     // also resets VINet.asi after a reload
            ScriptLoader.LoadAll(Path.Combine(folder, "scripts"), _scripts);   // script DLLs first
            var recruit = new RecruitTest(); var spawn = new SpawnTest();
            _scripts.Add(new PlayerPositionLogger());
            _scripts.Add(recruit);
            _scripts.Add(spawn);
            UI.Start();
            UI.Notify("VINet scripts loaded", System.Drawing.Color.FromArgb(240, 165, 58));
            Log.Write(string.Format("scripts started on thread {0}, CLR {1}, {2} script(s)",
                GetCurrentThreadId(), Environment.Version, _scripts.Count));
        }

        public void Tick()
        {
            Engine.TickCount++;
            if (Engine.TickCount == 1) CheckNatives();
            ContextPrompt.Tick();
            foreach (var s in _scripts) {
                try { s.OnTick(); }
                catch (Exception e) { Log.Write(s.GetType().Name + " threw: " + e); }
            }
            Coroutines.Tick();
            EntityData.Tick();
        }

        public void Stop()
        {
            Coroutines.StopEverything();
            foreach (var s in _scripts) {
                try { s.OnUnload(); }
                catch (Exception e) { Log.Write(s.GetType().Name + ".OnUnload threw: " + e); }
            }
            EntityData.Reset();
            ContextPrompt.Reset();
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
