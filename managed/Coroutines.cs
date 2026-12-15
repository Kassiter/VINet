// Sequential script code: a coroutine is an iterator method that yields what it waits for.
//
//     IEnumerator Scene() {
//         var req = World.RequestPed(model, at, heading);
//         yield return Wait.Until(() => req.IsDone, 15000);
//         yield return Wait.Ms(3000);
//         yield return Wait.Ticks(1);
//         yield return null;                 // next tick
//         yield return OtherCoroutine();     // runs it to the end first
//     }
//     StartCoroutine(Scene());               // from a Script
//
// The runtime steps every coroutine once per tick, after the scripts' OnTick. An exception stops that
// coroutine and is logged. On unload every coroutine is stopped (its finally blocks run), before
// the scripts' OnUnload.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;

namespace VINet
{
    /// <summary>Something a coroutine waits for.</summary>
    public abstract class Wait
    {
        internal abstract bool Done();

        /// <summary>Wall-clock milliseconds.</summary>
        public static Wait Ms(int ms) { return new MsWait(ms); }
        /// <summary>Script ticks (frames).</summary>
        public static Wait Ticks(int n) { return new TickWait(n); }
        /// <summary>Until the condition is true (checked once per tick), or timeoutMs has passed (-1 = no
        /// limit). Check the condition again after it, to tell the two apart.</summary>
        public static Wait Until(Func<bool> condition, int timeoutMs = -1) { return new UntilWait(condition, timeoutMs); }

        sealed class MsWait : Wait
        {
            readonly Stopwatch _sw = Stopwatch.StartNew(); readonly int _ms;
            public MsWait(int ms) { _ms = ms; }
            internal override bool Done() { return _sw.ElapsedMilliseconds >= _ms; }
        }
        sealed class TickWait : Wait
        {
            readonly long _until;
            public TickWait(int n) { _until = Engine.Ticks + Math.Max(1, n); }
            internal override bool Done() { return Engine.Ticks >= _until; }
        }
        sealed class UntilWait : Wait
        {
            readonly Func<bool> _cond; readonly Stopwatch _sw = Stopwatch.StartNew(); readonly int _timeout;
            public UntilWait(Func<bool> c, int t) { _cond = c; _timeout = t; }
            internal override bool Done() { return _cond() || (_timeout >= 0 && _sw.ElapsedMilliseconds >= _timeout); }
        }
    }

    /// <summary>A running coroutine. Stop() ends it (its finally blocks run).</summary>
    public sealed class Coroutine
    {
        internal readonly Stack<IEnumerator> Stack = new Stack<IEnumerator>();
        internal Wait Waiting;
        public readonly string Name;
        public readonly Script Owner;
        public bool IsRunning { get; private set; }

        internal Coroutine(Script owner, IEnumerator body, string name)
        {
            Owner = owner; Name = name ?? (owner == null ? "coroutine" : owner.GetType().Name);
            Stack.Push(body); IsRunning = true;
        }

        public void Stop()
        {
            if (!IsRunning) return;
            IsRunning = false;
            while (Stack.Count > 0) {
                var it = Stack.Pop() as IDisposable;
                try { if (it != null) it.Dispose(); }
                catch (Exception e) { Log.Write("coroutine " + Name + ": cleanup threw: " + e.Message); }
            }
        }

        /// <summary>One step: returns false when finished.</summary>
        internal bool Step()
        {
            if (!IsRunning) return false;
            try {
                if (Waiting != null) { if (!Waiting.Done()) return true; Waiting = null; }
                while (Stack.Count > 0) {
                    IEnumerator top = Stack.Peek();
                    if (!top.MoveNext()) {
                        var d = Stack.Pop() as IDisposable; if (d != null) d.Dispose();
                        continue;                                                  // resume the caller
                    }
                    object y = top.Current;
                    if (y == null) return true;                                    // next tick
                    var w = y as Wait;
                    if (w != null) { Waiting = w; return true; }
                    var nested = y as IEnumerator;
                    if (nested != null) { Stack.Push(nested); continue; }
                    var other = y as Coroutine;
                    if (other != null) { Waiting = Wait.Until(() => !other.IsRunning); return true; }
                    throw new InvalidOperationException("coroutine yielded " + y.GetType().Name + "; yield a Wait, an IEnumerator, a Coroutine or null");
                }
                IsRunning = false;
                return false;
            } catch (Exception e) {
                Log.Write("coroutine " + Name + " threw: " + e);
                Stop();
                return false;
            }
        }
    }

    public static class Coroutines
    {
        static readonly List<Coroutine> _running = new List<Coroutine>();
        static readonly List<Coroutine> _started = new List<Coroutine>();

        /// <summary>Starts a coroutine; its first step runs on the next runtime tick.</summary>
        public static Coroutine Start(IEnumerator body, Script owner = null, string name = null)
        {
            if (body == null) throw new ArgumentNullException("body");
            var c = new Coroutine(owner, body, name);
            _started.Add(c);
            return c;
        }

        public static int Count { get { return _running.Count + _started.Count; } }

        /// <summary>Stops every coroutine the script started.</summary>
        public static void StopAll(Script owner)
        {
            foreach (var c in _running) if (c.Owner == owner) c.Stop();
            foreach (var c in _started) if (c.Owner == owner) c.Stop();
        }

        internal static void Tick()
        {
            if (_started.Count > 0) { _running.AddRange(_started); _started.Clear(); }
            for (int i = 0; i < _running.Count; i++)
                if (!_running[i].Step()) { _running.RemoveAt(i); i--; }
        }

        internal static void StopEverything()
        {
            int n = Count;
            foreach (var c in _running) c.Stop();
            foreach (var c in _started) c.Stop();
            _running.Clear(); _started.Clear();
            if (n > 0) Log.Write("stopped " + n + " coroutine(s)");
        }
    }
}
