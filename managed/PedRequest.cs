// World.RequestPed: the async ped spawn (docs/ped-spawning.md) as one object a script can wait on.
// Loads the model, sends the request, polls it, then claims the ped for the calling script, places
// and turns it, and shows it right away (clears the "hidden until off-screen" bit).
//
//     var req = World.RequestPed(model, at, heading);
//     yield return Wait.Until(() => req.IsDone, 15000);
//     if (req.Ped != null) ...
using System;
using System.Runtime.InteropServices;

namespace VINet
{
    public sealed class PedRequest
    {
        public readonly ulong ModelKey;
        public readonly Vector3 At;
        public readonly float Heading;
        /// <summary>false: keep the "hidden until off-screen" state (ambient spawns).</summary>
        public readonly bool ShowNow;
        /// <summary>The ped once created, else null.</summary>
        public Ped Ped { get; private set; }
        /// <summary>Why it failed, or null.</summary>
        public string Error { get; private set; }

        int _state;                 // 0 loading model, 1 waiting for the game, 2 done, 3 failed
        int _id;
        long _until, _lastPoll = -1;

        internal PedRequest(ulong model, Vector3 at, float heading, bool showNow)
        {
            ModelKey = model; At = at; Heading = heading; ShowNow = showNow;
            ModelLoader.Request(model);
            _until = Engine.Ticks + 300;
        }

        /// <summary>True when the ped is there or the request failed. Reading it advances the request
        /// (at most once per tick), so waiting on it is enough.</summary>
        public bool IsDone { get { Poll(); return _state >= 2; } }
        public bool Succeeded { get { return IsDone && Ped != null; } }

        void Fail(string why) { Error = why; _state = 3; Log.Write("ped request: " + why); }

        void Poll()
        {
            if (_state >= 2 || _lastPoll == Engine.Ticks) return;
            _lastPoll = Engine.Ticks;
            try {
                if (_state == 0) {
                    if (!ModelLoader.IsLoaded(ModelKey) && Engine.Ticks < _until) return;
                    Ped me = Game.PlayerPed;
                    if (me.IsNull) { Fail("no player ped"); return; }
                    uint spec;
                    int res = Shvi.vnSpawnPedAsync(ModelKey, At.X, At.Y, At.Z, Heading, new[] { me.Handle.Lo, me.Handle.Hi }, out _id, out spec, new uint[0], 0);
                    if (res != 0) { Fail(string.Format("request refused ({0}), model {1:X16}", res, ModelKey)); return; }
                    _state = 1; _until = Engine.Ticks + 1000;
                    return;
                }
                var h = new ulong[2]; int done, failed;
                int r = Shvi.vnSpawnPedPoll(_id, h, out done, out failed);
                if (r == 0) { if (Engine.Ticks >= _until) Fail("request " + _id + " timed out"); return; }
                if (r != 1 || h[0] == 0) { Fail("request " + _id + " failed (" + r + ")"); return; }
                var ped = new Ped(new Entity(h[0], h[1]));
                if (!Native.Invoke(N.DOES_ENTITY_BELONG_TO_THIS_SCRIPT, ped.Handle).Bool) EntityDeleter.Claim(ped);
                ped.PlaceAt(At, Heading);
                ulong rec = Mem.EntityPtr(ped.Handle);
                if (ShowNow && rec != 0 && Mem.Readable(rec + 0x19, 1)) {
                    var at19 = (IntPtr)(long)(rec + 0x19);
                    Marshal.WriteByte(at19, (byte)(Marshal.ReadByte(at19) & ~0x40));
                }
                Ped = ped; _state = 2;
            } catch (Exception e) { Fail("threw: " + e.Message); }
        }
    }
}
