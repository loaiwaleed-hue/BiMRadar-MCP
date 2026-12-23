using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        /// <summary>Stands in for Revit: one API thread that wakes on a coalescing signal (like ExternalEvent.Raise).</summary>
        private sealed class FakeApiThread : IDisposable
        {
            private readonly AutoResetEvent _signal = new AutoResetEvent(false);
            private readonly Thread _thread;
            private volatile bool _stop;
            internal readonly SerialQueue<object> Queue;
            internal volatile bool Blocked;      // simulates a modal dialog: the thread does not process wake-ups
            internal volatile bool DenyRaise;
            internal int ThreadId;

            internal FakeApiThread()
            {
                Queue = new SerialQueue<object>(() =>
                {
                    if (DenyRaise) { return RaiseResult.Denied; }
                    _signal.Set();
                    return RaiseResult.Accepted;
                }, null);
                _thread = new Thread(() =>
                {
                    ThreadId = Thread.CurrentThread.ManagedThreadId;
                    while (!_stop)
                    {
                        _signal.WaitOne(50);
                        if (_stop) { break; }
                        if (Blocked) { _signal.Set(); Thread.Sleep(10); continue; }
                        Queue.Drain(null);
                    }
                }) { IsBackground = true };
                _thread.Start();
            }

            public void Dispose() { _stop = true; _signal.Set(); _thread.Join(2000); }
        }

        private static void RegisterSerialQueue()
        {
            Add("queue: one caller gets its result, computed on the worker thread", () =>
            {
                using (var api = new FakeApiThread())
                {
                    object r = api.Queue.Submit("t", ctx => (object)Thread.CurrentThread.ManagedThreadId, 2000);
                    Equal(api.ThreadId, (int)r, "ran on API thread");
                    Equal(1L, api.Queue.Served, "served");
                }
            });

            Add("queue: 16 concurrent callers run strictly one at a time, on one thread, all get their own result", () =>
            {
                using (var api = new FakeApiThread())
                {
                    int inside = 0, overlaps = 0;
                    var threads = new HashSet<int>();
                    var results = new int[16];
                    var errors = new List<Exception>();
                    var callers = new List<Thread>();
                    var start = new ManualResetEventSlim(false);
                    for (int i = 0; i < 16; i++)
                    {
                        int n = i;
                        var t = new Thread(() =>
                        {
                            try
                            {
                                start.Wait();
                                for (int k = 0; k < 5; k++)
                                {
                                    object r = api.Queue.Submit("t" + n, ctx =>
                                    {
                                        if (Interlocked.Increment(ref inside) != 1) { Interlocked.Increment(ref overlaps); }
                                        lock (threads) { threads.Add(Thread.CurrentThread.ManagedThreadId); }
                                        Thread.Sleep(1);
                                        Interlocked.Decrement(ref inside);
                                        return n * 100 + k;
                                    }, 20000);
                                    if ((int)r != n * 100 + k) { throw new Exception("wrong result for caller " + n); }
                                    results[n]++;
                                }
                            }
                            catch (Exception ex) { lock (errors) { errors.Add(ex); } }
                        });
                        callers.Add(t);
                        t.Start();
                    }
                    start.Set();
                    foreach (var t in callers) { t.Join(); }
                    Equal(0, errors.Count, "errors: " + string.Join("; ", errors.Select(e => e.Message)));
                    Equal(0, overlaps, "overlapping executions");
                    Equal(1, threads.Count, "distinct worker threads");
                    Equal(80L, api.Queue.Served, "served");
                    True(results.All(x => x == 5), "every caller finished all its calls");
                }
            });

            Add("queue: a caller whose item never started gets Busy, and the item never runs afterwards", () =>
            {
                using (var api = new FakeApiThread())
                {
                    api.Blocked = true;
                    int ran = 0;
                    var ex = Throws<RpcException>(() => api.Queue.Submit("slow", ctx => { Interlocked.Increment(ref ran); return null; }, 200));
                    Equal(ErrorCodes.Busy, ex.Code, "code");
                    api.Blocked = false;
                    api.Queue.Submit("next", ctx => null, 2000);
                    Equal(0, ran, "abandoned item ran");
                }
            });

            Add("queue: an item still running at the timeout gives Timeout (not Busy); other callers then proceed", () =>
            {
                using (var api = new FakeApiThread())
                {
                    var ex = Throws<RpcException>(() => api.Queue.Submit("long", ctx => { Thread.Sleep(600); return null; }, 150));
                    Equal(ErrorCodes.Timeout, ex.Code, "code");
                    object r = api.Queue.Submit("after", ctx => "ok", 5000);
                    Equal("ok", r, "later call");
                }
            });

            Add("queue: a started long item is waited for beyond the start limit; one that never started is not", () =>
            {
                using (var api = new FakeApiThread())
                {
                    object r = api.Queue.Submit("slow", ctx => { Thread.Sleep(600); return (object)"done"; }, 200, 5000);
                    Equal("done", r, "waited past the start limit");
                    RpcException late = Throws<RpcException>(() => api.Queue.Submit("slower", ctx => { Thread.Sleep(900); return null; }, 100, 300));
                    Equal(ErrorCodes.Timeout, late.Code, "run limit");
                    Thread.Sleep(900);
                    api.Blocked = true;
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    RpcException busy = Throws<RpcException>(() => api.Queue.Submit("t", ctx => null, 200, 60000));
                    Equal(ErrorCodes.Busy, busy.Code, "not started is busy");
                    True(clock.ElapsedMilliseconds < 30000, "did not wait the run limit");
                }
            });

            Add("queue: the raise is denied -> Busy, nothing runs", () =>
            {
                using (var api = new FakeApiThread())
                {
                    api.DenyRaise = true;
                    int ran = 0;
                    var ex = Throws<RpcException>(() => api.Queue.Submit("x", ctx => { ran++; return null; }, 500));
                    Equal(ErrorCodes.Busy, ex.Code, "code");
                    api.DenyRaise = false;
                    api.Queue.Submit("y", ctx => null, 2000);
                    Equal(0, ran, "ran");
                }
            });

            Add("queue: a tool failure reaches only its own caller; RpcException codes are kept", () =>
            {
                using (var api = new FakeApiThread())
                {
                    var e1 = Throws<RpcException>(() => api.Queue.Submit("bad", ctx => { throw new InvalidOperationException("boom"); }, 2000));
                    Equal(ErrorCodes.ToolFailed, e1.Code, "generic failure code");
                    True(e1.Message.Contains("boom"), "message");
                    var e2 = Throws<RpcException>(() => api.Queue.Submit("nodoc", ctx => { throw new RpcException(ErrorCodes.NoDocument, "no doc"); }, 2000));
                    Equal(ErrorCodes.NoDocument, e2.Code, "kept code");
                    Equal("fine", api.Queue.Submit("good", ctx => "fine", 2000), "queue still alive");
                }
            });

            Add("queue: Shutdown releases waiting callers with an error", () =>
            {
                using (var api = new FakeApiThread())
                {
                    api.Blocked = true;
                    RpcException caught = null;
                    var t = new Thread(() =>
                    {
                        try { api.Queue.Submit("w", ctx => null, 20000); }
                        catch (RpcException ex) { caught = ex; }
                    });
                    t.Start();
                    Thread.Sleep(150);
                    api.Queue.Shutdown("stopped");
                    True(t.Join(3000), "waiter released");
                    True(caught != null && caught.Message == "stopped", "error text");
                }
            });

            Add("queue: an item enqueued while a drain is finishing is not stranded (re-raise)", () =>
            {
                int raises = 0;
                var q = new SerialQueue<object>(() => { Interlocked.Increment(ref raises); return RaiseResult.Accepted; }, null);
                // Worker is driven by hand. The first item enqueues a second one from inside the drain
                // (a caller that raced with the drain), so after the drain the queue is non-empty.
                var second = new Thread(() => q.Submit("second", c => "b", 5000));
                int stage = 0;
                var first = new Thread(() => q.Submit("first", c =>
                {
                    second.Start();
                    while (Volatile.Read(ref raises) < 2) { Thread.Sleep(1); }
                    stage = 1;
                    return "a";
                }, 5000));
                first.Start();
                while (Volatile.Read(ref raises) < 1) { Thread.Sleep(1); }
                var drain = new Thread(() => q.Drain(null));
                drain.Start();
                drain.Join(3000);
                // 'second' was queued after the dequeue loop ended or during it; either way a further raise (or run) must exist.
                // Wake-up for whatever is left:
                int guard = 0;
                while (q.Served < 2 && guard++ < 200) { q.Drain(null); Thread.Sleep(5); }
                Equal(2L, q.Served, "both ran");
                Equal(1, stage, "first completed");
                first.Join(3000); second.Join(3000);
            });
        }
    }
}
