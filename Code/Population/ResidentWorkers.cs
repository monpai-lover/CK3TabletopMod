using System;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace CK3TabletopMod
{
    // Reuse threads for the game's already-parallel phases. The calling thread
    // participates, so a worker that has not yet woken up never delays a frame.
    // No work outlives Run, including in the exception and cancellation paths.
    internal sealed class ResidentWorkers : IDisposable
    {
        readonly object gate = new object();
        // A completed batch has one waiter. Signal that owner separately
        // so it need not compete with sleepers from the dispatch queue.
        readonly object joined = new object();
        readonly Thread[] workers;
        int generation, running, cursor, end, helpers;
        bool open, closed;
        CancellationToken cancel;
        Action<int> update;
        ExceptionDispatchInfo failure;

        internal int Started { get; private set; }
        // Preparation and dispatch are both owned by the game thread.
        // An early save can complete a partially constructed pool on demand.
        internal ResidentWorkers(int count,bool gradual=false)
        {
            workers=new Thread[count];
            if (!gradual) StartAll();
        }

        internal void PrepareNext()
        {
            if (closed) throw new ObjectDisposedException(nameof(ResidentWorkers));
            if (Started>=workers.Length) return;
            var thread=new Thread(Loop) { IsBackground=true, Name="CK3 WorldBox batch "+Started };
            thread.Start();
            workers[Started++]=thread;
        }

        void StartAll()
        {
            try { while (Started<workers.Length) PrepareNext(); }
            catch { Dispose(); throw; }
        }

        void Loop()
        {
            int seen = 0;
            while (true)
            {
                lock (gate)
                {
                    while (!closed && (!open || generation == seen)) Monitor.Wait(gate);
                    if (closed) return;
                    seen = generation;
                    // If other lanes have claimed every slot there is no
                    // need to enter the join counter on this generation.
                    if (running>=helpers || Volatile.Read(ref cursor)>=end-1) continue;
                    running++;
                }
                Consume();
                lock (gate)
                {
                    if (--running == 0 && !open)
                        lock (joined) Monitor.Pulse(joined);
                }
            }
        }

        void Consume()
        {
            try
            {
                int index;
                while ((index = Interlocked.Increment(ref cursor)) < end)
                {
                    if (cancel.IsCancellationRequested || Volatile.Read(ref failure) != null) return;
                    update(index);
                }
            }
            catch (Exception e)
            {
                Interlocked.CompareExchange(ref failure,ExceptionDispatchInfo.Capture(e),null);
            }
        }

        // The optional owner action can emit a finished buffer while workers
        // fill the other one. Even a failed write must join every worker.
        internal void Run(int count, Action<int> work, CancellationToken token, Action onOwner = null, int maxHelpers = int.MaxValue)
        {
            if (Started<workers.Length) StartAll();
            lock (gate)
            {
                if (closed) throw new ObjectDisposedException(nameof(ResidentWorkers));
                if (update != null) throw new InvalidOperationException("Nested batch dispatch");
                end = count;
                cursor = -1;
                cancel = token;
                update = work;
                failure = null;
                open = true;
                generation++;
                // Sharing a pool avoids destroying and restarting the
                // threads when two adjacent jobs need different widths.
                helpers=Math.Min(Math.Min(workers.Length,count),maxHelpers);
                if(helpers==workers.Length) Monitor.PulseAll(gate);
                else for(int i=0;i<helpers;i++) Monitor.Pulse(gate);
            }
            if (onOwner != null && !token.IsCancellationRequested)
            {
                try { onOwner(); }
                catch (Exception e)
                {
                    Interlocked.CompareExchange(ref failure,ExceptionDispatchInfo.Capture(e),null);
                }
            }
            Consume();
            // Threads finishing adjacent stripes often arrive together.
            // Permit a short handoff before blocking. The locked join is
            // still mandatory, including cancellation and exceptions.
            if(workers.Length<=5)
                for (int i=0; i<96 && Volatile.Read(ref running)!=0; i++) Thread.SpinWait(12);
            bool waiting;
            lock (gate)
            {
                open = false;
                waiting = running != 0;
                if (!waiting)
                {
                    update = null;
                    cancel = default(CancellationToken);
                }
            }
            if (waiting)
            {
                // Closing the gate prevents new claims. A finisher may still
                // signal before the owner parks. Check the count while holding
                // the signal lock and always release it before rejoining gate.
                lock (joined)
                    while (Volatile.Read(ref running) != 0) Monitor.Wait(joined);
                lock (gate)
                {
                    update = null;
                    cancel = default(CancellationToken);
                }
            }
            failure?.Throw();
            token.ThrowIfCancellationRequested();
        }

        public void Dispose()
        {
            lock (gate)
            {
                closed = true;
                Monitor.PulseAll(gate);
            }
            foreach (var worker in workers) worker?.Join();
        }
    }
}
