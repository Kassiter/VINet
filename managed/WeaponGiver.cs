// Giving weapons. The script native (F6B90B9A3B4F8493, "VI_GIVE_ITEM_TO_PED_ASYNC") ends in a script
// callback a mod can't supply, so - like the ScriptHookVI trainer's GiveWeapon - we run its two inner
// steps: 0x14192da80(who, options, out) turns the options into a request, 0x14192d2a0(result, who,
// &other, request) queues it on the ped's inventory. Options (0x30 bytes): +0x10 weapon spec hash
// (joaat("weaponspec_...")), +0x18 ammo mode (1 = the amount at +0x1C), +0x1C amount. Each call runs
// through vnGameCall: game thread, native lock, crash guard. Code bytes are checked first. The game
// keeps its carry limit (e.g. two long guns): a request for a full slot is refused.
using System;
using System.Runtime.InteropServices;

namespace VINet
{
    public static class WeaponGiver
    {
        const uint RvaParse = 0x192da80, RvaGive = 0x192d2a0;
        static readonly byte[] SigParse = { 0x41, 0x57, 0x41, 0x56, 0x41, 0x55, 0x41, 0x54, 0x56, 0x57, 0x55, 0x53, 0x48, 0x81, 0xEC, 0x28, 0x02, 0x00, 0x00 };
        static readonly byte[] SigGive = { 0x41, 0x56, 0x56, 0x57, 0x53, 0x48, 0x81, 0xEC, 0xA8, 0x01, 0x00, 0x00 };
        const int BlockSize = 0x140;

        static IntPtr _raw;
        static bool? _codeOk;
        static bool CodeOk()
        {
            if (_codeOk.HasValue) return _codeOk.Value;
            ulong b = Mem.Base;
            _codeOk = b != 0 && Same(Mem.Read(b + RvaParse, SigParse.Length), SigParse) && Same(Mem.Read(b + RvaGive, SigGive.Length), SigGive);
            if (!_codeOk.Value) Log.Write("give weapon: code check failed (unknown game build)");
            return _codeOk.Value;
        }
        static bool Same(byte[] a, byte[] b)
        {
            if (a == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>Returns the inventory request id (&gt; 0), or: -100 unknown build, -11 the options
        /// were rejected, -12 an item variant this path doesn't handle, -13 the inventory didn't take it
        /// (slot full / unknown weapon), -300 the game call crashed (caught).</summary>
        public static int Give(Ped ped, uint spec, int ammo)
        {
            if (ped == null || ped.IsNull) return -1;
            if (!CodeOk()) return -100;
            // Five 32-byte-aligned blocks: who (the handle), options, out, request, result.
            // One block set, kept for the process lifetime and reused, as the trainer does with statics
            // (in case the game reads them after the call).
            if (_raw == IntPtr.Zero) _raw = Marshal.AllocHGlobal(BlockSize * 5 + 32 + 16);
            {
                long a = (_raw.ToInt64() + 31) & ~31L;
                ulong who = (ulong)a, opts = who + BlockSize, outp = opts + BlockSize, req = outp + BlockSize, res = req + BlockSize, other = res + BlockSize;
                for (int i = 0; i < BlockSize * 5 + 16; i++) Marshal.WriteByte((IntPtr)(a + i), 0);
                Marshal.WriteInt64((IntPtr)(long)who, (long)ped.Handle.Lo);
                Marshal.WriteInt64((IntPtr)(long)(who + 8), (long)ped.Handle.Hi);
                Marshal.WriteInt32((IntPtr)(long)(opts + 0x10), (int)spec);
                Marshal.WriteInt32((IntPtr)(long)(opts + 0x18), 1);
                Marshal.WriteInt32((IntPtr)(long)(opts + 0x1C), ammo);
                Marshal.WriteInt64((IntPtr)(long)(outp + 0x78), 0xA1212100);           // as the native prepares it
                Marshal.WriteInt32((IntPtr)(long)other, -1);

                ulong ok;
                try { ok = Mem.Call(RvaParse, who, opts, outp); }
                catch (Exception e) { Log.Write("give weapon: request build threw: " + e.Message); return -300; }
                if ((ok & 0xFF) == 0) return -11;
                byte kind = Marshal.ReadByte((IntPtr)(long)outp);
                if (kind == 1) return -12;
                Marshal.WriteByte((IntPtr)(long)req, kind);
                byte[] tail = new byte[0x5B];
                Marshal.Copy((IntPtr)(long)(outp + 0x28), tail, 0, tail.Length);
                Marshal.Copy(tail, 0, (IntPtr)(long)(req + 0x28), tail.Length);
                Marshal.WriteInt32((IntPtr)(long)res, -1);
                try { Mem.Call(RvaGive, res, who, other, req); }
                catch (Exception e) { Log.Write("give weapon: queue threw: " + e.Message); return -300; }
                int result = Marshal.ReadInt32((IntPtr)(long)res);
                return result <= 0 ? -13 : result;
            }
        }
    }
}
