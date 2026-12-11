using System;
using System.Threading;
using System.Threading.Tasks;

namespace Spacewars.Runtime
{
    // Room pump owns the slot. Workers only receive captured immutable data.
    // Replacing an offer never starts a second job or strands work in the thread pool.
    internal sealed class LanFrameWork<T>
    {
        private Func<T> newest;
        private Task<T> running;

        internal void Offer(Func<T> prepare) => newest = prepare;

        internal void Pump(Action<T> publish, Func<bool> ready)
        {
            if (running != null)
            {
                if (!running.IsCompleted || !ready()) return;
                var done = running;
                running = null;
                publish(done.GetAwaiter().GetResult());
            }
            if (newest == null || !ready()) return;
            running = Task.Run(newest);
            newest = null;
        }

        internal void Reset()
        {
            if (running != null)
                _ = running.ContinueWith(task => { _ = task.Exception; }, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            running = null;
            newest = null;
        }
    }
}
