using System;
using System.Collections.Concurrent;
using System.Threading;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>Result of asking the host to wake up the single worker (Revit's API thread).</summary>
    public enum RaiseResult { Accepted, Denied }

    /// <summary>
    /// Many caller threads, ONE worker. Callers Submit work and block; the worker (Revit's API thread, woken by
    /// an ExternalEvent) calls Drain, which runs the queued items strictly one after another.
    /// Each Submit has a timeout: an item the worker never started is abandoned (it can never run later) and the
    /// caller gets a "busy" error; an item that is running but too slow gets a "timeout" error.
    /// No Revit types in here, so the logic is unit-tested with a fake worker thread.
    /// </summary>
    public sealed class SerialQueue<TContext>
    {
        private const int Pending = 0, Running = 1, Abandoned = 2;

        private sealed class Item
        {
            internal Func<TContext, object> Work;
            internal string Name;
            internal object Result;
            internal RpcException Error;
            internal int State;
            internal readonly ManualResetEventSlim Done = new ManualResetEventSlim(false);
        }

        private readonly ConcurrentQueue<Item> _queue = new ConcurrentQueue<Item>();
        private readonly Func<RaiseResult> _raise;
        private readonly Action<string> _logError;
        private readonly object _raiseGate = new object(); // Raise calls from several threads are serialized
        private long _served;
        private readonly string _host;

        /// <param name="raise">Wakes the worker (ExternalEvent.Raise). May throw; Denied means "cannot run now".</param>
        /// <param name="logError">Optional sink for unexpected work exceptions.</param>
        /// <param name="hostName">Application named in the messages.</param>
        public SerialQueue(Func<RaiseResult> raise, Action<string> logError, string hostName = "Revit")
        {
            _host = hostName;
            if (raise == null) { throw new ArgumentNullException("raise"); }
            _raise = raise;
            _logError = logError;
        }

        /// <summary>Optional: true while BIMRadar's own Yes/No question is open, so the errors can say so.</summary>
        public Func<bool> AwaitingClick { get; set; }

        /// <summary>The text for that, also for a host that words its own busy error.</summary>
        public static string ClickNeeded(string host) { return "BIMRadar is waiting for a click on Yes or No in " + host + "."; }

        public long Served { get { return Interlocked.Read(ref _served); } }

        /// <summary>Called from any caller thread. Blocks until the work ran on the worker or the timeout hit.</summary>
        /// <param name="timeoutMs">How long the request may wait to START; also the run limit unless runTimeoutMs is longer.</param>
        /// <param name="runTimeoutMs">Optional longer limit (from the submit) for work that is known to run long; 0 = timeoutMs.</param>
        public object Submit(string name, Func<TContext, object> work, int timeoutMs, int runTimeoutMs = 0)
        {
            var item = new Item { Name = name, Work = work };
            _queue.Enqueue(item);

            RaiseResult raised;
            try
            {
                lock (_raiseGate) { raised = _raise(); }
            }
            catch (Exception ex)
            {
                Interlocked.CompareExchange(ref item.State, Abandoned, Pending);
                throw new RpcException(ErrorCodes.InternalError, "Could not wake " + _host + "'s API thread: " + ex.Message);
            }

            if (raised == RaiseResult.Denied)
            {
                Interlocked.CompareExchange(ref item.State, Abandoned, Pending);
                throw BusyError(timeoutMs);
            }

            if (!item.Done.Wait(timeoutMs))
            {
                if (Interlocked.CompareExchange(ref item.State, Abandoned, Pending) == Pending)
                {
                    throw BusyError(timeoutMs);
                }
                // Already started on the worker but still running: a long tool gets the rest of its run limit.
                int total = Math.Max(timeoutMs, runTimeoutMs);
                if (total == timeoutMs || !item.Done.Wait(total - timeoutMs))
                {
                    throw new RpcException(ErrorCodes.Timeout, (Asking ? ClickNeeded(_host) + " " : "") +
                        "Tool '" + name + "' started but did not finish within " + (total / 1000) + " s.");
                }
            }

            if (item.Error != null) { throw item.Error; }
            return item.Result;
        }

        /// <summary>Called ON the worker thread: runs every queued item, one at a time.</summary>
        public void Drain(TContext context)
        {
            Item item;
            while (_queue.TryDequeue(out item))
            {
                if (Interlocked.CompareExchange(ref item.State, Running, Pending) != Pending)
                {
                    continue; // abandoned by a caller that timed out
                }

                try
                {
                    item.Result = item.Work(context);
                }
                catch (RpcException ex)
                {
                    item.Error = ex;
                }
                catch (Exception ex)
                {
                    if (_logError != null) { _logError("Work item '" + item.Name + "' failed: " + ex); }
                    item.Error = new RpcException(ErrorCodes.ToolFailed,
                        "Tool '" + item.Name + "' failed: " + ex.GetType().Name + ": " + ex.Message);
                }
                finally
                {
                    Interlocked.Increment(ref _served);
                    item.Done.Set();
                }
            }

            // An item enqueued while we were finishing might have been coalesced into this run by the host's
            // event; make sure it is not stranded.
            if (!_queue.IsEmpty)
            {
                try { lock (_raiseGate) { _raise(); } }
                catch (Exception ex) { if (_logError != null) { _logError("Re-raise failed: " + ex.Message); } }
            }
        }

        /// <summary>Fails everything still queued (listener stopped). Waiting callers are released.</summary>
        public void Shutdown(string message)
        {
            Item item;
            while (_queue.TryDequeue(out item))
            {
                if (Interlocked.CompareExchange(ref item.State, Abandoned, Pending) == Pending)
                {
                    item.Error = new RpcException(ErrorCodes.InternalError, message);
                    item.Done.Set();
                }
            }
        }

        private bool Asking { get { return AwaitingClick != null && AwaitingClick(); } }

        private RpcException BusyError(int timeoutMs)
        {
            if (Asking)
            {
                return new RpcException(ErrorCodes.Busy, ClickNeeded(_host) + " The request did not start within "
                    + (timeoutMs / 1000) + " s. Click Yes or No, then retry.");
            }
            return new RpcException(ErrorCodes.Busy,
                _host + " is busy (a modal dialog is open or a command is running); the request did not start within "
                + (timeoutMs / 1000) + " s. Close the dialog or wait for the command to finish, then retry.");
        }
    }
}
