// On-screen UI for VINet: a notification feed and a status panel, drawn in a
// click-through, always-on-top window over the game (the same technique as ScriptHookVI's trainer).
// It lives in VINet.dll, so it hot-reloads with the scripts.
//
// Threads: the window has its own UI thread and only draws; scripts post to it from the script tick.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace VINet
{
    public static class UI
    {
        sealed class Note { public string Text; public long At; public Color Color; }

        static readonly object _lock = new object();
        static readonly List<Note> _feed = new List<Note>();
        static readonly SortedDictionary<string, string> _status = new SortedDictionary<string, string>();
        static Overlay _form;
        static Form _promptForm;
        static Thread _thread;
        static readonly Stopwatch _clock = Stopwatch.StartNew();

        /// <summary>A line in the feed (top left), shown for a few seconds.</summary>
        public static void Notify(string text) { Notify(text, Color.FromArgb(230, 232, 236)); }
        public static void Notify(string text, Color color)
        {
            lock (_lock) {
                _feed.Add(new Note { Text = text, At = _clock.ElapsedMilliseconds, Color = color });
                if (_feed.Count > 40) _feed.RemoveAt(0);
            }
        }

        /// <summary>A named value in the status panel (null removes it).</summary>
        public static void SetStatus(string name, string value)
        {
            lock (_lock) { if (value == null) _status.Remove(name); else _status[name] = value; }
        }

        internal static void Start()
        {
            _thread = new Thread(() => {
                try {
                    _form = new Overlay();
                    _promptForm = new ContextPrompt.PromptWindow();
                    _promptForm.Show();
                    Application.Run(_form);
                } catch (Exception e) { Log.Write("UI thread failed: " + e.Message); }
            });
            _thread.IsBackground = true;
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
        }

        internal static void Stop()
        {
            var f = _form;
            if (f != null) {
                var pf = _promptForm;
                try { f.BeginInvoke(new Action(() => { if (pf != null) pf.Close(); f.Close(); Application.ExitThread(); })); } catch { }
            }
            if (_thread != null) _thread.Join(1000);
        }

        // ---- drawing (UI thread)

        sealed class Overlay : Form
        {
            const int W = 460, ROW = 24, PAD = 10;
            readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer { Interval = 50 };
            readonly Font _font = new Font("Segoe UI", 10f), _bold = new Font("Segoe UI", 10f, FontStyle.Bold), _small = new Font("Segoe UI", 8.5f);
            readonly Color _text = Color.FromArgb(230, 232, 236), _dim = Color.FromArgb(141, 149, 163), _acc = Color.FromArgb(240, 165, 58);
            bool _shown;

            public Overlay()
            {
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                TopMost = true;
                StartPosition = FormStartPosition.Manual;
                BackColor = Color.FromArgb(20, 22, 26);
                Opacity = 0.92;
                DoubleBuffered = true;
                Size = new Size(W, ROW);
                Location = new Point(-32000, -32000);
                _timer.Tick += (s, e) => Step();
                _timer.Start();
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get {
                    const int WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20, WS_EX_TOPMOST = 0x8, WS_EX_NOACTIVATE = 0x8000000, WS_EX_TOOLWINDOW = 0x80;
                    var cp = base.CreateParams;
                    cp.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
                    return cp;
                }
            }

            void Step()
            {
                IntPtr game = GameWindow();
                uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid);
                bool focus = pid == (uint)Process.GetCurrentProcess().Id;
                int h = Measure();
                if (game != IntPtr.Zero && focus && h > 0) {
                    var p = new POINT { X = 40, Y = 40 }; ClientToScreen(game, ref p);
                    SetWindowPos(Handle, (IntPtr)(-1), p.X, p.Y, W, h, (uint)(0x10 | (_shown ? 0 : 0x40)));   // NOACTIVATE, SHOWWINDOW
                    _shown = true;
                    Invalidate();
                } else if (_shown) { ShowWindow(Handle, 0); _shown = false; }
            }

            static List<Note> VisibleNotes()
            {
                long now = _clock.ElapsedMilliseconds;
                List<Note> recent;
                lock (_lock) recent = _feed.FindAll(n => now - n.At < 8000);
                return recent.Count <= 8 ? recent : recent.GetRange(recent.Count - 8, 8);
            }

            int Measure()
            {
                int rows = VisibleNotes().Count;
                int status; lock (_lock) status = _status.Count;
                int h = 0;
                if (status > 0) h += status * 18 + PAD;
                if (rows > 0) h += rows * 20 + PAD;
                return h;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                int y = 0;
                KeyValuePair<string, string>[] st; lock (_lock) { st = new KeyValuePair<string, string>[_status.Count]; _status.CopyTo(st, 0); }
                if (st.Length > 0) {
                    using (var b = new SolidBrush(Color.FromArgb(200, 32, 35, 41))) g.FillRectangle(b, 0, 0, W, st.Length * 18 + PAD / 2);
                    foreach (var kv in st) { DrawT(g, kv.Key, _small, _dim, PAD, y, 140); DrawT(g, kv.Value, _small, _text, PAD + 140, y, W - 2 * PAD - 140); y += 18; }
                    y += PAD;
                }
                foreach (var n in VisibleNotes()) { DrawT(g, n.Text, _small, n.Color, PAD, y, W - 2 * PAD); y += 20; }
            }

            static void DrawT(Graphics g, string s, Font f, Color c, int x, int y, int w)
            {
                TextRenderer.DrawText(g, s, f, new Rectangle(x, y, w, ROW), c, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            }
            static void DrawTRight(Graphics g, string s, Font f, Color c, int x, int y, int w)
            {
                TextRenderer.DrawText(g, s, f, new Rectangle(x, y, w, ROW), c, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            }

            static IntPtr GameWindow()
            {
                IntPtr best = IntPtr.Zero; int bestArea = 0; uint me = (uint)Process.GetCurrentProcess().Id;
                EnumWindows((h, l) => {
                    uint pid; GetWindowThreadProcessId(h, out pid);
                    if (pid != me || !IsWindowVisible(h)) return true;
                    RECT r; GetClientRect(h, out r);
                    int area = (r.Right - r.Left) * (r.Bottom - r.Top);
                    if (area > bestArea && area > 640 * 360) { best = h; bestArea = area; }
                    return true;
                }, IntPtr.Zero);
                return best;
            }

            [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
            [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
            delegate bool EnumProc(IntPtr h, IntPtr l);
            [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
            [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
            [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
            [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
            [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
            [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
            [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
            [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        }
    }
}
