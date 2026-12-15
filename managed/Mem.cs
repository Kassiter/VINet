// Reading game memory from managed code, for reverse-engineering experiments that should hot-reload
// (no VINet.asi change). Reads are checked with VirtualQuery first, so a bad pointer gives null
// instead of an access violation (which .NET can't catch and would take the game down).
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace VINet
{
    public static class Mem
    {
        public static ulong Base { get { return Shvi.vnGameBase(); } }

        /// <summary>Calls the game function at base+rva (integer/pointer args only), on the game thread.</summary>
        public static ulong Call(uint rva, params ulong[] args)
        {
            var a = new ulong[8];
            Array.Copy(args, a, Math.Min(args.Length, 8));
            ulong ret;
            int r = Shvi.vnGameCall(rva, a, out ret);
            if (r != 0) throw new InvalidOperationException("vnGameCall " + rva.ToString("X") + " failed: " + r);
            return ret;
        }

        /// <summary>The game object behind a script handle (0 = none).</summary>
        public static ulong EntityPtr(Entity e)
        {
            if (Base == 0) return 0;                                    // unknown game build (or no game)
            IntPtr buf = Marshal.AllocHGlobal(16);
            try {
                Marshal.WriteInt64(buf, 0, (long)e.Lo); Marshal.WriteInt64(buf, 8, (long)e.Hi);
                return Call(0x04372d0, (ulong)buf.ToInt64());       // any entity (0x0d35050 adds a vehicle-only type check)
            } finally { Marshal.FreeHGlobal(buf); }
        }

        /// <summary>Copies game memory with ReadProcessMemory: a page freed by another thread mid-copy
        /// fails the call instead of raising an access violation. Use this off the game thread.</summary>
        public static byte[] ReadSafe(ulong addr, int len)
        {
            if (addr < 0x10000 || addr > 0x7FFFFFFFFFFF || len <= 0) return null;
            var b = new byte[len];
            IntPtr got;
            if (!ReadProcessMemory(GetCurrentProcess(), (IntPtr)(long)addr, b, (IntPtr)len, out got) || got.ToInt64() != len) return null;
            return b;
        }
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr process, IntPtr addr, [Out] byte[] buf, IntPtr len, out IntPtr read);

        /// <summary>VirtualQuery on one address: the region it's in and its state/protection/type.</summary>
        public static bool Query(ulong addr, out ulong start, out ulong size, out uint state, out uint protect, out uint type)
        {
            MEMORY_BASIC_INFORMATION mbi;
            start = size = 0; state = protect = type = 0;
            if (VirtualQuery((IntPtr)(long)addr, out mbi, (IntPtr)Marshal.SizeOf(typeof(MEMORY_BASIC_INFORMATION))) == IntPtr.Zero) return false;
            start = (ulong)mbi.BaseAddress.ToInt64(); size = (ulong)mbi.RegionSize.ToInt64();
            state = mbi.State; protect = mbi.Protect; type = mbi.Type;
            return true;
        }

        public static bool Readable(ulong addr, int len)
        {
            if (addr < 0x10000 || addr > 0x7FFFFFFFFFFF) return false;
            MEMORY_BASIC_INFORMATION mbi;
            ulong end = addr + (ulong)len;
            for (ulong a = addr; a < end; ) {
                if (VirtualQuery((IntPtr)(long)a, out mbi, (IntPtr)Marshal.SizeOf(typeof(MEMORY_BASIC_INFORMATION))) == IntPtr.Zero) return false;
                const uint MEM_COMMIT = 0x1000, PAGE_NOACCESS = 0x01, PAGE_GUARD = 0x100;
                if (mbi.State != MEM_COMMIT || (mbi.Protect & (PAGE_NOACCESS | PAGE_GUARD)) != 0 || mbi.Protect == 0) return false;
                a = (ulong)mbi.BaseAddress.ToInt64() + (ulong)mbi.RegionSize.ToInt64();
            }
            return true;
        }

        /// <summary>Copies len bytes from game memory, or null if any of it isn't readable.</summary>
        public static byte[] Read(ulong addr, int len)
        {
            if (!Readable(addr, len)) return null;
            var b = new byte[len];
            Marshal.Copy((IntPtr)(long)addr, b, 0, len);
            return b;
        }

        /// <summary>Writes a dump of an object: its first 'len' bytes, then 0x200 bytes behind every
        /// qword in it that points at readable memory outside the game image (one level deep).</summary>
        public static void Dump(string file, ulong obj, int len)
        {
            ulong imgLo = Base, imgHi = Base + 0x10000000;
            var sb = new StringBuilder();
            byte[] main = Read(obj, len);
            if (main == null) { File.WriteAllText(file, "unreadable " + obj.ToString("X")); return; }
            sb.AppendLine("obj " + obj.ToString("X") + " base " + imgLo.ToString("X"));
            Hex(sb, "", main);
            for (int off = 0; off + 8 <= main.Length; off += 8) {
                ulong p = BitConverter.ToUInt64(main, off);
                if (p >= imgLo && p < imgHi) continue;                               // vtables, code, globals
                byte[] sub = Read(p, 0x200);
                if (sub == null) continue;
                sb.AppendLine("== +" + off.ToString("X4") + " -> " + p.ToString("X"));
                Hex(sb, "  ", sub);
            }
            File.WriteAllText(file, sb.ToString());
        }

        static void Hex(StringBuilder sb, string indent, byte[] b)
        {
            for (int i = 0; i < b.Length; i += 16) {
                sb.Append(indent).Append(i.ToString("X4")).Append(':');
                for (int k = i; k < i + 16 && k < b.Length; ++k) sb.Append(' ').Append(b[k].ToString("X2"));
                sb.AppendLine();
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MEMORY_BASIC_INFORMATION
        {
            public IntPtr BaseAddress, AllocationBase; public uint AllocationProtect; public IntPtr RegionSize;
            public uint State, Protect, Type;
        }
        [DllImport("kernel32.dll")] static extern IntPtr VirtualQuery(IntPtr addr, out MEMORY_BASIC_INFORMATION mbi, IntPtr len);
    }
}
