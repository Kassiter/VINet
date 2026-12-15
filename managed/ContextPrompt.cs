// Context prompt: extra actions shown next to the game's own ped interaction prompt (bottom right:
// "GREET  Space", "TAUNT  B", then the ped's name). While the player is focused on a ped
// (GET_PLAYER_INTERACTION_TARGET_ENTITY), every registered action whose label isn't null for that
// ped is drawn as a row in the game's style (right-aligned caps, key badge), stacked just above the
// game's rows; pressing its key runs it on the script tick.
//
// Why not the game's prompt itself: its creation native (CREATE_INTERACTION_PROMPT_WITH_PARAMS)
// takes a script Value and script callbacks, so it can't be driven from outside a game script.
//
// Keys are read from the keyboard (game window focused). Which keyboard keys VI binds
// on foot isn't known, so pick one the game doesn't use and say so in the log.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VINet
{
    public static class ContextPrompt
    {
        sealed class Entry { public int Vk; public string KeyName; public Func<Ped, string> Label; public Action<Ped> OnPress; }
        sealed class Row { public string Label, Key; }

        static readonly List<Entry> _entries = new List<Entry>();
        static volatile Row[] _rows = new Row[0];
        static Ped _target;
        static long _ticks;

        /// <summary>Adds an action. label(ped) returns the text to show (shown in caps), or null to hide
        /// it for that ped. vk is the Windows virtual key, keyName what the badge says.</summary>
        public static void Add(int vk, string keyName, Func<Ped, string> label, Action<Ped> onPress)
        {
            _entries.Add(new Entry { Vk = vk, KeyName = keyName, Label = label, OnPress = onPress });
            Log.Write(string.Format("context prompt: key {0} (vk {1:X2}) registered", keyName, vk));
        }

        /// <summary>The ped the prompt is showing for, or null.</summary>
        public static Ped Target { get { return _target; } }

        internal static void Reset() { _entries.Clear(); _rows = new Row[0]; _target = null; }

        /// <summary>Script tick: find the focused ped (every 3rd tick), build the rows, run pressed keys.</summary>
        internal static void Tick()
        {
            if (_entries.Count == 0) return;
            _ticks++;
            bool was = Native.TraceCalls; Native.TraceCalls = false;
            try {
                if (_ticks % 3 == 0) {
                    Ped t = World.FocusedPed();
                    if (t != null && (!t.Exists || t.IsDeadOrDying)) t = null;
                    _target = t;
                    var rows = new List<Row>();
                    if (t != null) foreach (var e in _entries) {
                        string s = null; try { s = e.Label(t); } catch (Exception x) { Log.Write("context prompt label threw: " + x.Message); }
                        if (s != null) rows.Add(new Row { Label = s.ToUpperInvariant(), Key = e.KeyName });
                    }
                    _rows = rows.ToArray();
                }
                if (_target == null || _rows.Length == 0) return;
                foreach (var e in _entries) {
                    if (!VINet.Keys.JustPressed(e.Vk)) continue;
                    string s = null; try { s = e.Label(_target); } catch { }
                    if (s == null) continue;
                    Log.Write(string.Format("context prompt: {0} ({1}) on {2}", s, e.KeyName, _target));
                    try { e.OnPress(_target); } catch (Exception x) { Log.Write("context prompt action threw: " + x); }
                    _ticks = 2;                                                   // refresh the rows next tick
                }
            } finally { Native.TraceCalls = was; }
        }

        // ---- drawing (UI thread): a per-pixel-alpha layered window over the game's bottom right.

        internal sealed class PromptWindow : Form
        {
            // Measured on the game at 2560x1440: rows every 70 px, "GREET" centred at y 1220, text
            // ending at x 2455, key badge centred at x 2490, about 36 px tall.
            const float Pitch = 70f / 1440f, FirstRowY = 1220f / 1440f, TextRight = 2455f / 2560f, BadgeX = 2490f / 2560f, BadgeH = 36f / 1440f, Em = 40f / 1440f;
            readonly Timer _timer = new Timer { Interval = 50 };
            string _drawn = "";
            bool _shown;

            public PromptWindow()
            {
                FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true;
                StartPosition = FormStartPosition.Manual; Location = new Point(-32000, -32000); Size = new Size(1, 1);
                _timer.Tick += (s, e) => Step(); _timer.Start();
            }

            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get {
                    var cp = base.CreateParams;
                    cp.ExStyle |= 0x80000 | 0x20 | 0x8 | 0x8000000 | 0x80;          // layered, transparent, topmost, noactivate, toolwindow
                    return cp;
                }
            }

            void Step()
            {
                Row[] rows = _rows;
                IntPtr game = GameWindow();
                uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid);
                bool focus = pid == (uint)Process.GetCurrentProcess().Id;
                if (game == IntPtr.Zero || !focus || rows.Length == 0) {
                    if (_shown) { ShowWindow(Handle, 0); _shown = false; _drawn = ""; }
                    return;
                }
                RECT r; GetClientRect(game, out r);
                int cw = r.Right - r.Left, ch = r.Bottom - r.Top;
                var origin = new POINT { X = 0, Y = 0 }; ClientToScreen(game, ref origin);
                int w = (int)(cw * 0.32f), pitch = (int)(ch * Pitch), h = pitch * rows.Length;
                int right = (int)(cw * BadgeX + ch * BadgeH * 2);                 // room for a wide badge
                int left = right - w, bottom = (int)(ch * FirstRowY - pitch / 2f);
                string key = string.Join("|", Array.ConvertAll(rows, x => x.Label + "/" + x.Key)) + "@" + cw + "x" + ch + "+" + origin.X + "," + origin.Y;
                if (key == _drawn && _shown) return;
                _drawn = key; _shown = true;
                using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb)) {
                    using (var g = Graphics.FromImage(bmp)) {
                        g.Clear(Color.Transparent);
                        g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                        float em = ch * Em, bh = ch * BadgeH;
                        using (var font = MakeFont(em)) using (var keyFont = MakeFont(bh * 0.62f)) {
                            for (int i = 0; i < rows.Length; i++) {
                                float cy = h - pitch * (i + 0.5f);                    // row 0 nearest the game's rows
                                float textRight = cw * TextRight - left, badgeCx = cw * BadgeX - left;
                                SizeF ks = g.MeasureString(rows[i].Key, keyFont);
                                float bw = Math.Max(bh, ks.Width + bh * 0.35f);
                                var badge = new RectangleF(badgeCx - bw / 2, cy - bh / 2, bw, bh);
                                using (var path = Rounded(badge, bh * 0.18f)) {
                                    using (var sh = new SolidBrush(Color.FromArgb(90, 0, 0, 0))) { g.TranslateTransform(1.5f, 1.5f); g.FillPath(sh, path); g.ResetTransform(); }
                                    g.FillPath(Brushes.White, path);
                                }
                                var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                                using (var dark = new SolidBrush(Color.FromArgb(20, 20, 20))) g.DrawString(rows[i].Key, keyFont, dark, badge, center);
                                var rightFmt = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
                                var tr = new RectangleF(0, cy - pitch / 2f, textRight, pitch);
                                using (var sh = new SolidBrush(Color.FromArgb(140, 0, 0, 0))) g.DrawString(rows[i].Label, font, sh, new RectangleF(tr.X + 2, tr.Y + 2, tr.Width, tr.Height), rightFmt);
                                g.DrawString(rows[i].Label, font, Brushes.White, tr, rightFmt);
                            }
                        }
                    }
                    Push(bmp, origin.X + left, origin.Y + bottom - h);
                }
            }

            static Font MakeFont(float px)
            {
                foreach (string fam in new[] { "Bahnschrift SemiBold Condensed", "Bahnschrift Condensed", "Arial Narrow", "Segoe UI" }) {
                    try { var f = new Font(fam, px, FontStyle.Bold, GraphicsUnit.Pixel); if (f.Name == fam) return f; f.Dispose(); } catch { }
                }
                return new Font("Segoe UI", px, FontStyle.Bold, GraphicsUnit.Pixel);
            }

            static GraphicsPath Rounded(RectangleF r, float rad)
            {
                var p = new GraphicsPath(); float d = rad * 2;
                p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                p.CloseFigure(); return p;
            }

            void Push(Bitmap bmp, int x, int y)
            {
                IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen);
                IntPtr hbmp = bmp.GetHbitmap(Color.FromArgb(0)), old = SelectObject(mem, hbmp);
                try {
                    var size = new SIZE { cx = bmp.Width, cy = bmp.Height }; var src = new POINT(); var pos = new POINT { X = x, Y = y };
                    var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
                    UpdateLayeredWindow(Handle, screen, ref pos, ref size, mem, ref src, 0, ref blend, 2);
                    SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10 | 0x40);   // NOSIZE NOMOVE NOACTIVATE SHOWWINDOW
                } finally {
                    SelectObject(mem, old); DeleteObject(hbmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen);
                }
            }

            static IntPtr GameWindow()
            {
                IntPtr best = IntPtr.Zero; int bestArea = 0; uint me = (uint)Process.GetCurrentProcess().Id;
                EnumWindows((hw, l) => {
                    uint p; GetWindowThreadProcessId(hw, out p);
                    if (p != me || !IsWindowVisible(hw)) return true;
                    RECT rc; GetClientRect(hw, out rc);
                    int area = (rc.Right - rc.Left) * (rc.Bottom - rc.Top);
                    if (area > bestArea && area > 640 * 360) { best = hw; bestArea = area; }
                    return true;
                }, IntPtr.Zero);
                return best;
            }

            [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
            [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
            [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
            [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
            delegate bool EnumProc(IntPtr h, IntPtr l);
            [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
            [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
            [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
            [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
            [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
            [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
            [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
            [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
            [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
            [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
            [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref POINT pos, ref SIZE size, IntPtr src, ref POINT srcPos, int key, ref BLENDFUNCTION blend, int flags);
            [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
            [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
            [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
            [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        }
    }
}
