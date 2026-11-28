using System.Collections.Generic;
using System.Threading;

namespace BetterThanCastle
{
    /// <summary>
    /// Named mod threads stay referenced for the whole process. Unity 5.6 Mono crashed in the GC finalizer thread (g_free, access
    /// violation) during the scene change after a session end, when ended mod threads (replay writer/snapshot, net diag ...) were
    /// collected; a referenced Thread object is never finalized. A handful of objects, no thread is kept running.
    /// </summary>
    internal static class BtcThreads
    {
        private static readonly List<Thread> _all = new List<Thread>();

        internal static void Keep(Thread t, string name)
        {
            if (t == null) return;
            t.Name = name;
            lock (_all) _all.Add(t);
        }
    }
}
