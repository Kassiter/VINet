// Per-entity data for scripts: key/value pairs attached to an entity handle (the GTA V "decorator"
// idea, kept on our side). Entries for entities that no longer exist are dropped by Sweep, which the
// runtime runs every SweepTicks ticks; everything is dropped when the scripts unload.
using System;
using System.Collections.Generic;

namespace VINet
{
    public static class EntityData
    {
        /// <summary>How often (in ticks) the runtime drops entries of entities that no longer exist.</summary>
        public static int SweepTicks = 120;

        static readonly Dictionary<Entity, Dictionary<string, object>> _data = new Dictionary<Entity, Dictionary<string, object>>();

        public static void Set(Entity e, string key, object value)
        {
            if (e.IsNull || key == null) return;
            Dictionary<string, object> d;
            if (!_data.TryGetValue(e, out d)) { d = new Dictionary<string, object>(); _data[e] = d; }
            d[key] = value;
        }

        public static bool TryGet<T>(Entity e, string key, out T value)
        {
            Dictionary<string, object> d; object o;
            if (key != null && _data.TryGetValue(e, out d) && d.TryGetValue(key, out o) && o is T) { value = (T)o; return true; }
            value = default(T);
            return false;
        }

        public static T Get<T>(Entity e, string key, T fallback = default(T))
        {
            T v;
            return TryGet(e, key, out v) ? v : fallback;
        }

        public static bool Has(Entity e, string key)
        {
            Dictionary<string, object> d;
            return key != null && _data.TryGetValue(e, out d) && d.ContainsKey(key);
        }

        public static bool Remove(Entity e, string key)
        {
            Dictionary<string, object> d;
            if (key == null || !_data.TryGetValue(e, out d) || !d.Remove(key)) return false;
            if (d.Count == 0) _data.Remove(e);
            return true;
        }

        /// <summary>Drops everything stored for the entity.</summary>
        public static bool Clear(Entity e) { return _data.Remove(e); }

        /// <summary>Entities that have data.</summary>
        public static int Count { get { return _data.Count; } }

        /// <summary>Entities that have the key, e.g. every ped tagged "sample.role".</summary>
        public static List<Entity> With(string key)
        {
            var r = new List<Entity>();
            foreach (var kv in _data) if (kv.Value.ContainsKey(key)) r.Add(kv.Key);
            return r;
        }

        /// <summary>Drops the entries of entities that no longer exist (DOES_ENTITY_EXIST). Returns how
        /// many were dropped.</summary>
        public static int Sweep()
        {
            if (_data.Count == 0) return 0;
            var gone = new List<Entity>();
            bool was = Native.TraceCalls; Native.TraceCalls = false;
            try {
                foreach (var e in _data.Keys)
                    if (!Native.Invoke(N.DOES_ENTITY_EXIST, e).Bool) gone.Add(e);
            } finally { Native.TraceCalls = was; }
            foreach (var e in gone) _data.Remove(e);
            return gone.Count;
        }

        internal static void Tick()
        {
            if (SweepTicks > 0 && Engine.Ticks % SweepTicks == 0) {
                try { Sweep(); } catch (Exception ex) { Log.Write("EntityData sweep threw: " + ex.Message); }
            }
        }

        internal static void Reset() { _data.Clear(); }
    }
}
