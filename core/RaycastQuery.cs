using System.Collections.Generic;

namespace MechanicusVr.Core
{
    // Main thread, synchronous, query-only. Results belong to the caller until
    // the next query. Never lend this data to a dispatched pointer event.
    internal abstract class RaycastQuery<TSystem, TData, THit>
        where TSystem : class where TData : class
    {
        readonly List<THit> hits = new List<THit>();
        TSystem owner;
        TData saved;
        bool running;

        protected abstract TData Create(TSystem system);
        protected abstract bool TryReset(TData data);
        protected abstract void Cast(TSystem system, TData data, float x, float y, List<THit> results);

        public void Clear()
        {
            owner = null;
            saved = null;
            hits.Clear();
        }

        public List<THit> Query(TSystem system, float x, float y, bool reuse)
        {
            if (running)
            {
                var nested = new List<THit>();
                Cast(system, Create(system), x, y, nested);
                return nested;
            }

            var data = reuse && ReferenceEquals(owner, system) ? saved : null;
            Clear();
            running = true;
            try
            {
                if (data == null || !TryReset(data)) data = Create(system);
                Cast(system, data, x, y, hits);
                // Do not keep a partially updated pointer if a raycaster threw.
                if (reuse)
                {
                    owner = system;
                    saved = data;
                }
                return hits;
            }
            finally { running = false; }
        }
    }
}
