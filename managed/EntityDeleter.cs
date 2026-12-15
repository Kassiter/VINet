// Deleting entities. DELETE_ENTITY (handler 0x143c06ff0 -> 0x145abee50(handle*, force=0)) only
// deletes an entity that has a script component (0x144e8f430(entity+0x10, [0x14aae383c])) owned by
// the calling script thread (component vfunc +0x38 == current thread's +0x378, from 0x140a54d90);
// otherwise it just zeroes the caller's handle and the entity stays. Then by type (byte +0x30):
// 3 = ped -> 0x141a23380, 2 -> 0x141d291e0(e, 0), 4 -> 0x1419bb030.
// Peds we create through the async request may not be owned by the thread ScriptHookVI runs us on,
// so Delete() tries, in order: SET_ENTITY_AS_MISSION_ENTITY + DELETE_ENTITY; the same delete with
// force=1 (skips the owner check); for a ped, the ped delete function directly. Each step is
// checked with DOES_ENTITY_EXIST and logged. Addresses: build 930.048.020, code bytes checked first.
using System;

namespace VINet
{
    public static class EntityDeleter
    {
        const uint RvaHandleToEntity = 0x0350170, RvaComponent = 0x4e8f430, RvaDelete = 0x5abee50,
                   RvaPedDelete = 0x1a23380, RvaCurrentThread = 0x0a54d90, RvaComponentId = 0xaae383c,
                   RvaRegister = 0x0cb5900;

        /// <summary>OFF by default. Calling the game's ped delete function (0x141a23380) directly removes
        /// a ped with no script component, but it crashed the game right after (2026-12-08, F10 on an
        /// async-spawned ped: DOES_ENTITY_EXIST went false, the game died before the next tick). The
        /// ped is still referenced elsewhere (population/streaming?), so this skips required cleanup.</summary>
        public static bool AllowUnsafePedDelete = false;

        /// <summary>OFF by default. Making our async peds belong to the script (Claim, and the
        /// registration at spawn in VINet.asi) and the forced delete call game functions directly.
        /// 2026-12-08: Claim crashed inside the game function once (-300), the game hung on the next
        /// spawn; in a fresh game Claim + DELETE_ENTITY removed the ped and the game crashed seconds
        /// later. Off: Delete only uses DELETE_ENTITY on peds that already belong to the script, else
        /// the hide/move/release fallback. Set it through the property so VINet.asi follows.</summary>
        public static bool AllowExperimentalOwnership {
            get { return _experimental; }
            set { _experimental = value; try { Shvi.vnSetRegisterOnSpawn(value ? 1 : 0); } catch (Exception) { } }
        }
        static bool _experimental;

        static readonly uint[] SigRvas = { RvaHandleToEntity, RvaComponent, RvaDelete, RvaPedDelete, RvaCurrentThread, RvaRegister };
        static readonly byte[][] Sigs = {
            new byte[] { 0x56, 0x48, 0x83, 0xEC, 0x20, 0xE8, 0x56, 0x71, 0x0E, 0x00, 0x48, 0x85 },
            new byte[] { 0xE9, 0x0B, 0x00, 0x00, 0x00, 0xCC, 0xCC, 0xCC, 0xCC, 0xCC, 0xCC, 0xCC },
            new byte[] { 0x56, 0x57, 0x53, 0x48, 0x83, 0xEC, 0x30, 0x48, 0x89, 0xCE, 0x48, 0x8B },
            new byte[] { 0x56, 0x57, 0x48, 0x83, 0xEC, 0x28, 0x8B, 0xB9, 0x9C, 0x00, 0x00, 0x00 },
            new byte[] { 0x56, 0x48, 0x83, 0xEC, 0x30, 0x48, 0x8D, 0x74, 0x24, 0x2C, 0x48, 0x89 },
            new byte[] { 0x41, 0x57, 0x41, 0x56, 0x56, 0x57, 0x55, 0x53, 0x48, 0x83, 0xEC, 0x38 },
        };
        static bool? _codeOk;
        static bool CodeOk()
        {
            if (_codeOk.HasValue) return _codeOk.Value;
            ulong b = Mem.Base; bool ok = b != 0;
            for (int i = 0; ok && i < SigRvas.Length; i++) {
                byte[] have = Mem.Read(b + SigRvas[i], 12);
                if (have == null) { ok = false; break; }
                for (int k = 0; k < 12; k++) if (have[k] != Sigs[i][k]) { ok = false; break; }
                if (!ok) Log.Write("delete: code check failed at " + SigRvas[i].ToString("X"));
            }
            _codeOk = ok;
            return ok;
        }

        public static bool Delete(GameEntity e)
        {
            if (e == null || e.Handle.IsNull) return true;
            bool was = Native.TraceCalls; Native.TraceCalls = false;
            try {
                if (!e.Exists) { Log.Write("delete " + e + ": already gone"); return true; }
                // Not ours: give it a script component owned by this thread's handler (Claim), as the
                // game's create path does. SET_ENTITY_AS_MISSION_ENTITY only as a last resort: it does
                // nothing for our async peds' population type.
                bool ours = Native.Invoke(N.DOES_ENTITY_BELONG_TO_THIS_SCRIPT, e.Handle).Bool;
                if (!ours && AllowExperimentalOwnership) {
                    Claim(e);
                    if (!Native.Invoke(N.DOES_ENTITY_BELONG_TO_THIS_SCRIPT, e.Handle).Bool)
                        Native.Invoke(N.SET_ENTITY_AS_MISSION_ENTITY, e.Handle, true, true);
                }
                bool oursNow = Native.Invoke(N.DOES_ENTITY_BELONG_TO_THIS_SCRIPT, e.Handle).Bool;
                if (oursNow) {
                    Native.Invoke(N.DELETE_ENTITY, new Ref(e.Handle));
                    if (!e.Exists) { Log.Write("delete " + e + ": DELETE_ENTITY ok (ours before " + ours + ", before delete " + oursNow + ")"); return true; }
                    Log.Write("delete " + e + ": DELETE_ENTITY left it");
                } else {
                    Log.Write("delete " + e + ": doesn't belong to this script, DELETE_ENTITY skipped");
                }

                if (AllowExperimentalOwnership) {
                    Diagnose(e);
                    if (CodeOk()) {
                        var r = new Ref(e.Handle);
                        Mem.Call(RvaDelete, (ulong)r.Ptr.ToInt64(), 1);
                        if (!e.Exists) { Log.Write("delete " + e + ": forced delete (owner check skipped) ok"); return true; }
                    }
                }

                if (AllowUnsafePedDelete && CodeOk()) {
                    ulong ent = EntityOf(e.Handle);
                    byte[] type = ent == 0 ? null : Mem.Read(ent + 0x30, 1);
                    if (type != null && type[0] == 3) {
                        ulong res = Mem.Call(RvaPedDelete, ent);
                        if (!e.Exists) { Log.Write("delete " + e + ": ped delete function ok (returned " + (res & 0xFF) + ")"); return true; }
                        Log.Write("delete " + e + ": ped delete function returned " + (res & 0xFF) + ", still exists");
                    }
                }

                // Safe fallback: hide it, drop it out of the world and hand it back to the game, which
                // cleans up peds nobody needs. Not an instant delete, but it can't crash.
                Vector3 p = e.Position;
                Native.Invoke(N.SET_ENTITY_VISIBLE, e.Handle, false);
                Native.Invoke(N.SET_ENTITY_COORDS_AND_HEADING, e.Handle, new Vector3(p.X, p.Y, p.Z - 200f), 0f, false, false, 0.0f);
                Native.Invoke(N.SET_ENTITY_AS_NO_LONGER_NEEDED, new Ref(e.Handle));
                Log.Write("delete " + e + ": no delete path works for this entity; hidden, moved 200 m down and released to the game (exists " + e.Exists + ")");
                return false;
            } catch (Exception ex) {
                Log.Write("delete " + e + " threw: " + ex.Message);
                return false;
            } finally { Native.TraceCalls = was; }
        }

        /// <summary>Makes the entity belong to the calling script: registers it with the current script
        /// thread's handler (0x140cb5900(entity, 0, 0, 0, handler, 0); the handler is thread +0x378, as
        /// 0x140a54d90 returns). Does nothing if it already has a script component. Logs the result.</summary>
        public static bool Claim(GameEntity e)
        {
            if (e == null || e.Handle.IsNull || !AllowExperimentalOwnership || !CodeOk()) return false;
            bool was = Native.TraceCalls; Native.TraceCalls = false;
            try {
                ulong ent = EntityOf(e.Handle);
                if (ent == 0) { Log.Write("claim " + e + ": no entity"); return false; }
                ulong before = Component(ent);
                ulong handler = Mem.Call(RvaCurrentThread);
                if (before == 0 && handler != 0) Mem.Call(RvaRegister, ent, 0, 0, 0, handler, 0);
                ulong after = Component(ent);
                bool ours = Native.Invoke(N.DOES_ENTITY_BELONG_TO_THIS_SCRIPT, e.Handle).Bool;
                Log.Write(string.Format("claim {0}: component {1:X} -> {2:X}, handler {3:X}, belongs to this script {4}",
                    e, before, after, handler, ours));
                return ours;
            } catch (Exception ex) {
                Log.Write("claim " + e + " threw: " + ex.Message);
                return false;
            } finally { Native.TraceCalls = was; }
        }

        static ulong Component(ulong ent)
        {
            byte[] idb = Mem.Read(Mem.Base + RvaComponentId, 4);
            return idb == null ? 0 : Mem.Call(RvaComponent, ent + 0x10, BitConverter.ToUInt32(idb, 0));
        }

        static ulong EntityOf(Entity h)
        {
            var r = new Ref(h);
            return Mem.Call(RvaHandleToEntity, (ulong)r.Ptr.ToInt64());
        }

        /// <summary>Logs why DELETE_ENTITY left the entity: mission/ownership state and the script
        /// component the game checks.</summary>
        static void Diagnose(GameEntity e)
        {
            try {
                bool mission = Native.Invoke(N.IS_ENTITY_A_MISSION_ENTITY, e.Handle).Bool;
                bool ours = Native.Invoke(N.DOES_ENTITY_BELONG_TO_THIS_SCRIPT, e.Handle).Bool;
                string extra = "";
                if (CodeOk()) {
                    ulong b = Mem.Base, ent = EntityOf(e.Handle);
                    byte[] t = ent == 0 ? null : Mem.Read(ent + 0x30, 1);
                    byte[] idb = Mem.Read(b + RvaComponentId, 4);
                    ulong comp = ent == 0 || idb == null ? 0 : Mem.Call(RvaComponent, ent + 0x10, BitConverter.ToUInt32(idb, 0));
                    ulong owner = 0;
                    if (comp != 0) {
                        byte[] vt = Mem.Read(comp + 8, 8);
                        byte[] fn = vt == null ? null : Mem.Read(BitConverter.ToUInt64(vt, 0) + 0x38, 8);
                        if (fn != null) owner = Mem.Call((uint)(BitConverter.ToUInt64(fn, 0) - b), comp + 8);
                    }
                    ulong cur = Mem.Call(RvaCurrentThread);
                    extra = string.Format(", entity {0:X}, type {1}, script component {2:X}, owner {3:X}, current thread {4:X}",
                        ent, t == null ? "?" : t[0].ToString(), comp, owner, cur);
                }
                Log.Write(string.Format("delete {0}: still exists after DELETE_ENTITY; mission {1}, belongs to this script {2}{3}", e, mission, ours, extra));
            } catch (Exception ex) { Log.Write("delete diagnose threw: " + ex.Message); }
        }
    }
}
