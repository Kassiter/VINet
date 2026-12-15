// Sample scripts that ship with VINet: a position logger, a ped spawn test (F9/F10/F11) and a
// follower test (F7/F8). The offline test (test/) drives the follower test. Use them as examples of
// the API; your own scripts go next to them (anything in managed\ and managed\Samples\ is built).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace VINet
{

    /// <summary>Every 2 s for the first minute: the player's position.</summary>
    public sealed class PlayerPositionLogger : Script
    {
        readonly Stopwatch _clock = Stopwatch.StartNew();
        long _next;
        int _logged;

        public override void OnTick()
        {
            if (_logged >= 30 || _clock.ElapsedMilliseconds < _next) return;
            _next = _clock.ElapsedMilliseconds + 2000;
            bool trace = Native.TraceCalls; Native.TraceCalls = false;
            try {
                Ped me = Game.PlayerPed;
                if (me.IsNull) { Log.Write("no player ped yet (tick " + Engine.Ticks + ")"); return; }
                Log.Write(string.Format("tick {0}: player {1} at {2}", Engine.Ticks, me, me.Position));
                _logged++;
            } finally { Native.TraceCalls = trace; }
        }
    }

    /// <summary>
    /// F7: the closest human ped within 10 m joins the player as a follower (relationship group,
    /// player's group, follow task). F8: every recruit is released. Each native is logged before it
    /// is called, so a crash names the native at fault.
    /// </summary>
    /// <summary>F9: create a ped 3 m in front of the player, of the closest ped's model (or the
    /// player's). F10: delete the peds made so far.</summary>
    public sealed class SpawnTest : Script
    {
        // Visibility experiments (F11 cycles): the spawn flag the game sets around creation, and the
        // descriptor bytes the game's async path sets that the sync path doesn't.
        // Experiment 0 (default) is the async request: the game streams the ped's assets and creates it
        // a few frames later (see vnSpawnPedAsync). The rest call the factory directly.
        static readonly string[] Names = { "async request", "plain", "flag 1", "desc 61+6d", "desc 60", "flag 1 + 60 + 61 + 6d" };
        static readonly int[] Flags = { -1, -1, 1, -1, -1, 1 };
        static readonly uint[][] Pokes = { new uint[0], new uint[0], new uint[0], new uint[] { 0x61, 1, 0x6d, 1 }, new uint[] { 0x60, 1 }, new uint[] { 0x60, 1, 0x61, 1, 0x6d, 1 } };
        static int _experiment;
        readonly List<Ped> _made = new List<Ped>();
        ulong _pending; bool _busy; long _pendingUntil;
        int _request = -1; long _requestUntil, _requestAt;
        Vector3 _requestPos; float _requestHeading;
        Ped _source;                                                          // the ambient ped whose model we copied

        /// <summary>Dumps the last spawned ped and the ambient ped it copied (same model) to
        /// dump_spawned.txt / dump_source.txt in the VINet folder, for diffing.</summary>
        public void DumpCompare()
        {
            if (_made.Count == 0) { UI.Notify("spawn a ped first (F9)"); return; }
            Ped mine = _made[_made.Count - 1], me = Game.PlayerPed;
            // An ambient ped: the closest one to a point behind the player (ours stand in front).
            float r = me.Heading * 0.0174532925f; Vector3 p = me.Position;
            var behind = new Vector3 { X = p.X + (float)Math.Sin(r) * 2f, Y = p.Y - (float)Math.Cos(r) * 2f, Z = p.Z };
            Ped amb = World.GetClosestPed(behind, 15f);
            if (amb != null && (amb.IsPlayer || _made.Exists(m => m.Handle.Equals(amb.Handle)))) amb = null;
            int n = 0;
            n += DumpOne("spawned", mine);
            n += DumpOne("player", me);
            if (amb != null) n += DumpOne("ambient", amb);
            UI.Notify("dumped " + n + " peds" + (amb == null ? " (no ambient ped behind you)" : ""));
        }

        // Bit pokes on the spawned ped's entity record (first 0x100 bytes from Mem.EntityPtr), from the
        // spawned-vs-player dump diff. Each one: offset, mask, set (true) or clear (false).
        static readonly string[] PokeNames = { "clear +19 bit 40", "set +B1 bit 40", "set +95 bit 08", "all three" };
        static readonly int[][] PokeOps = {
            new[] { 0x19, 0x40, 0 }, new[] { 0xB1, 0x40, 1 }, new[] { 0x95, 0x08, 1 },
            new[] { 0x19, 0x40, 0, 0xB1, 0x40, 1, 0x95, 0x08, 1 } };
        static int _poke;
        public string PokeName { get { return _poke + ": " + PokeNames[_poke]; } }
        public void ChangePoke(int d) { _poke = (_poke + d + PokeNames.Length) % PokeNames.Length; }
        public void ApplyPoke()
        {
            if (_made.Count == 0) { UI.Notify("spawn a ped first (F9)"); return; }
            Ped mine = _made[_made.Count - 1];
            ulong a = Mem.EntityPtr(mine.Handle);
            if (a == 0 || !Mem.Readable(a, 0x100)) { UI.Notify("poke: ped is gone"); return; }
            var ops = PokeOps[_poke];
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i + 2 < ops.Length; i += 3) {
                var addr = (IntPtr)(long)(a + (ulong)ops[i]);
                byte before = Marshal.ReadByte(addr);
                byte after = ops[i + 2] != 0 ? (byte)(before | ops[i + 1]) : (byte)(before & ~ops[i + 1]);
                Marshal.WriteByte(addr, after);
                sb.AppendFormat(" +{0:X2}: {1:X2}->{2:X2}", ops[i], before, after);
            }
            Log.Write("poke " + PokeName + " on " + mine + ":" + sb);
        }

        static int DumpOne(string name, Ped ped)
        {
            ulong a = Mem.EntityPtr(ped.Handle);
            Log.Write(string.Format("dump {0}: {1} -> {2:X}, model {3:X16}, at {4}", name, ped, a, ped.ModelKey, ped.Position));
            if (a == 0) return 0;
            Mem.Dump(Path.Combine(Log.Folder, "dump_" + name + ".txt"), a, 0x1000);
            return 1;
        }

        public override void OnTick()
        {
            if ((Environment.GetEnvironmentVariable("VINET_TEST_RECRUIT") == "1" && Engine.Ticks == 15)) Spawn();
            if (Keys.JustPressed(0x78)) Spawn();                 // F9
            if (Keys.JustPressed(0x79)) DeleteAll();             // F10
            if (Keys.JustPressed(0x7A)) ChangeExperiment(1);     // F11
            if (_busy) TrySpawn();
            if (_request >= 0) PollRequest();
        }

        public override void OnUnload()
        {
            foreach (var p in _made) p.Delete();
            if (_made.Count > 0) Log.Write("deleted " + _made.Count + " spawned ped(s) on unload");
            _made.Clear();
        }

        public int Count { get { return _made.Count; } }
        public string ExperimentName { get { return _experiment + ": " + Names[_experiment]; } }
        public void ChangeExperiment(int d)
        {
            _experiment = (_experiment + d + Names.Length) % Names.Length;
            Log.Write("spawn experiment " + ExperimentName);
        }
        public void DeleteAll()
        {
            Log.Write("--- delete spawned: " + _made.Count);
            int gone = 0;
            foreach (var p in _made) if (p.Delete()) gone++;
            Log.Write(string.Format("deleted {0} of {1} spawned ped(s)", gone, _made.Count));
            UI.SetStatus("deleted", gone + " of " + _made.Count);
            _made.Clear();
        }

        public void Spawn()
        {
            Log.Write("--- spawn");
            Ped me = Game.PlayerPed;
            if (me.IsNull) { Log.Write("no player ped"); return; }
            Ped near = World.GetClosestPed(me.Position, 20f);
            bool ours = near != null && _made.Exists(p => p.Handle.Equals(near.Handle));
            Ped from = near != null && !ours && !near.IsPlayer && near.IsHuman ? near
                     : _source != null ? _source : me;                        // don't copy our own (invisible) peds
            if (from != me) _source = from;
            _pending = from.ModelKey;
            _busy = true;
            _pendingUntil = Engine.Ticks + 300;
            Log.Write(string.Format("model key {0:X16} from {1}", _pending, from == me ? "the player" : "ped " + from));
            ModelLoader.Request(_pending);
        }

        void TrySpawn()
        {
            Ped me = Game.PlayerPed;
            float h = me.Heading, r = h * 0.0174532925f;
            Vector3 p = me.Position;
            var at = new Vector3 { X = p.X - (float)Math.Sin(r) * 3f, Y = p.Y + (float)Math.Cos(r) * 3f, Z = p.Z };
            // GET_ENTITY_HEADING's value doesn't match where the ped faces; the entity record's matrix
            // row +0x50 does (checked in game: a ped placed along it lands in front).
            byte[] fwd = Mem.Read(Mem.EntityPtr(me.Handle) + 0x50, 8);
            if (fwd != null) {
                float fx = BitConverter.ToSingle(fwd, 0), fy = BitConverter.ToSingle(fwd, 4);
                float len = (float)Math.Sqrt(fx * fx + fy * fy);
                if (len > 0.5f) { at.X = p.X + fx / len * 3f; at.Y = p.Y + fy / len * 3f; }
            }
            if (!ModelLoader.IsLoaded(_pending) && Engine.Ticks < _pendingUntil) return;      // still loading
            _busy = false;

            if (_experiment == 0) {
                int id; uint spec;
                int res = Shvi.vnSpawnPedAsync(_pending, at.X, at.Y, at.Z, h + 180f, new[] { me.Handle.Lo, me.Handle.Hi }, out id, out spec, new uint[0], 0);
                Log.Write(string.Format("[async] request result {0}, id {1}, spec {2:X8}", res, id, spec));
                // Direction diagnostics: heading vs the player's entity-record matrix rows (+40, +50).
                byte[] m = Mem.Read(Mem.EntityPtr(me.Handle) + 0x40, 0x20);
                if (m != null) Log.Write(string.Format("[pos] player {0}, heading {1:F1}, row40 ({2:F2}, {3:F2}), row50 ({4:F2}, {5:F2}), target {6}",
                    p, h, BitConverter.ToSingle(m, 0), BitConverter.ToSingle(m, 4), BitConverter.ToSingle(m, 16), BitConverter.ToSingle(m, 20), at));
                UI.SetStatus("last spawn", string.Format("async: result {0}, request {1}, spec {2:X8}", res, id, spec));
                if (res == 0) { _request = id; _requestPos = at; _requestHeading = h + 180f; _requestAt = Engine.Ticks; _requestUntil = Engine.Ticks + 1000; UI.SetStatus("spawned ped", "waiting for the game..."); }
                return;
            }
            World.SpawnFlag = Flags[_experiment];
            World.SpawnPokes.Clear();
            for (int i = 0; i + 1 < Pokes[_experiment].Length; i += 2) World.SpawnPokes[Pokes[_experiment][i]] = Pokes[_experiment][i + 1];
            Ped ped = World.CreatePed(_pending, at, h + 180f);
            Log.Write(string.Format("[experiment {0}: {1}] spawn result {2}, spec", _experiment, Names[_experiment], World.LastSpawnResult) + string.Format(" {0:X8}", World.LastSpawnSpec));
            UI.SetStatus("last spawn", string.Format("result {0}, spec {1:X8}, {2}", World.LastSpawnResult, World.LastSpawnSpec, Names[_experiment]));
            if (ped != null) {
                bool vis = Native.Invoke(N.IS_ENTITY_VISIBLE, ped.Handle).Bool, draw = Native.Invoke(N.DOES_ENTITY_HAVE_DRAWABLE, ped.Handle).Bool;
                Log.Write(string.Format("ped {0} at {1}, visible {2}, has drawable {3}", ped, ped.Position, vis, draw));
                UI.SetStatus("spawned ped", string.Format("{0:F1} m away, visible {1}, drawable {2}", ped.Position.DistanceTo(Game.PlayerPed.Position), vis, draw));
                _made.Add(ped);
            }
        }

        void PollRequest()
        {
            var h = new ulong[2]; int done, fail;
            int r = Shvi.vnSpawnPedPoll(_request, h, out done, out fail);
            if (r == 0 && Engine.Ticks < _requestUntil) return;
            long waited = Engine.Ticks - _requestAt;
            if (r != 1 || h[0] == 0) {
                Log.Write(string.Format("[async] request {0}: {1} after {2} ticks (callbacks: done {3}, failed {4})", _request, r == 0 ? "timed out" : "failed " + r, waited, done, fail));
                UI.SetStatus("spawned ped", string.Format("request {0} {1} (done {2}, failed {3})", _request, r == 0 ? "timed out" : "failed", done, fail));
                _request = -1;
                return;
            }
            _request = -1;
            var ped = new Ped(new Entity(h[0], h[1]));
            // The request puts the ped at the reference entity (the player), not at our transform.
            Log.Write(string.Format("[async] script-owned: belongs to this script {0}, mission entity {1}",
                Native.Invoke(N.DOES_ENTITY_BELONG_TO_THIS_SCRIPT, ped.Handle).Bool, Native.Invoke(N.IS_ENTITY_A_MISSION_ENTITY, ped.Handle).Bool));
            if (!Native.Invoke(N.DOES_ENTITY_BELONG_TO_THIS_SCRIPT, ped.Handle).Bool) EntityDeleter.Claim(ped);
            // Heading natives take radians in this game (PlaceAt converts from degrees).
            ped.PlaceAt(_requestPos, _requestHeading);
            {
                Vector3 f = ped.ForwardVector, pf = Game.PlayerPed.ForwardVector;
                float want = _requestHeading * 0.0174532925f;
                Log.Write(string.Format("[async] placed at {0} (wanted {1}), heading {2:F1} (wanted {3:F1}), facing ({4:F2}, {5:F2}) wanted ({6:F2}, {7:F2}), player facing ({8:F2}, {9:F2})",
                    ped.Position, _requestPos, ped.Heading, GameEntity.NormalizeRadians(want) * 57.2957795f, f.X, f.Y, -(float)Math.Sin(want), (float)Math.Cos(want), pf.X, pf.Y));
            }
            // The game hides a ped created in the camera's view (no pop-in) until the camera looks
            // away: bit 0x40 of entity record +0x19. Clear it so the ped shows where we put it.
            ulong rec = Mem.EntityPtr(ped.Handle);
            if (rec != 0 && Mem.Readable(rec + 0x19, 1)) {
                var at19 = (IntPtr)(long)(rec + 0x19);
                byte b19 = Marshal.ReadByte(at19);
                Marshal.WriteByte(at19, (byte)(b19 & ~0x40));
                Log.Write(string.Format("[async] unhide: +19 {0:X2} -> {1:X2}", b19, b19 & ~0x40));
            }
            bool vis = Native.Invoke(N.IS_ENTITY_VISIBLE, ped.Handle).Bool, draw = Native.Invoke(N.DOES_ENTITY_HAVE_DRAWABLE, ped.Handle).Bool;
            Log.Write(string.Format("[async] ped {0} after {1} ticks at {2}, visible {3}, has drawable {4}", ped, waited, ped.Position, vis, draw));
            UI.SetStatus("spawned ped", string.Format("async, {0:F1} m away after {1} ticks, visible {2}", ped.Position.DistanceTo(Game.PlayerPed.Position), waited, vis));
            _made.Add(ped);
        }
    }

    public sealed class RecruitTest : Script
    {

        readonly List<Ped> _recruits = new List<Ped>();
        /// <summary>The most recent recruit, or null.</summary>
        public Ped Last { get { return _recruits.Count == 0 ? null : _recruits[_recruits.Count - 1]; } }
        readonly bool _auto = Environment.GetEnvironmentVariable("VINET_TEST_RECRUIT") == "1";

        public override void OnTick()
        {
            bool recruit = (_auto && Engine.Ticks == 5) || Keys.JustPressed(0x76);    // F7
            bool release = (_auto && Engine.Ticks == 10) || Keys.JustPressed(0x77);   // F8
            if (recruit) Recruit();
            if (release) ReleaseAll();
        }

        public void Recruit()
        {
            Log.Write("--- recruit");
            Ped me = Game.PlayerPed;
            if (me.IsNull) { Log.Write("no player ped"); return; }
            Vector3 at = me.Position;
            Ped ped = World.FocusedPed(); string how = "focused";
            if (ped == null) { ped = World.GetClosestPed(at, 10f); how = "closest"; }
            Log.Write(ped == null ? "no focused ped, and none within 10 m (the closest-ped search skips people in scenarios: look at the person first)" : "target: " + how + " ped " + ped);
            if (ped == null) { UI.Notify("look at a person first"); return; }
            if (ped.Handle.Equals(me.Handle) || ped.IsPlayer) { Log.Write("closest ped is the player"); return; }
            if (_recruits.Exists(r => r.Handle.Equals(ped.Handle))) { Log.Write("already a recruit"); return; }
            Log.Write(string.Format("ped {0} at {1} ({2:F1} m), human {3}, dead {4}, model {5:X8}",
                ped, ped.Position, ped.Position.DistanceTo(at), ped.IsHuman, ped.IsDead, ped.Model));

            ped.MarkAsMission();
            // Follower setup: rel_player_ally (companion with the
            // player, hate with rel_player_enemy), the player's group + 0x851C5AEB9521BC54, no task
            // of ours and events not blocked, so the game's group AI follows, drives and fights.
            uint myGroup = me.RelationshipGroup, ally = Joaat.Of("rel_player_ally");
            Log.Write(string.Format("player relationship group {0:X8}, ped's {1:X8}", myGroup, ped.RelationshipGroup));
            World.SetRelationship(0, ally, myGroup);
            World.SetRelationship(5, ally, Joaat.Of("rel_player_enemy"));
            ped.RelationshipGroup = ally;
            ped.Task.ClearAll();
            ped.KeepTask = false;
            ped.BlockPermanentEvents = false;
            Entity group = me.Group;
            Log.Write("player group " + group + ", exists " + Native.Invoke(N.DOES_GROUP_EXIST, group).Bool);
            if (!group.IsNull) {
                ped.LeaveGroup();
                ped.JoinGroup(group);
                Native.Invoke(N.GROUP_AFTER_JOIN_851C, group);
                Log.Write("in player group: " + ped.IsInGroup(group));
            }
            _recruits.Add(ped);
            Log.Write(string.Format("recruited {0}; now {1} recruit(s), ped's group {2:X8}", ped, _recruits.Count, ped.RelationshipGroup));
        }

        public override void OnUnload() { if (_recruits.Count > 0) ReleaseAll(); }
        public int Count { get { return _recruits.Count; } }

        public void ReleaseAll()
        {
            Log.Write("--- release: " + _recruits.Count + " recruit(s)");
            foreach (var ped in _recruits) {
                ped.Task.ClearAll();
                ped.LeaveGroup();
                ped.KeepTask = false;
                ped.BlockPermanentEvents = false;
                ped.MarkAsNoLongerNeeded();
            }
            _recruits.Clear();
        }
    }
}
