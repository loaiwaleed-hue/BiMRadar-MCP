using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks
{
    /// <summary>
    /// Runs tool calls on the Navisworks main thread (the .NET API is not thread safe): pipe threads queue work in
    /// the Shared SerialQueue, which is drained by BeginInvoke on a hidden control created on that thread.
    /// Posted messages are also delivered while a modal dialog pumps messages, so work is refused as "busy" while
    /// the main window is disabled.
    /// </summary>
    internal sealed class MainThreadDispatcher
    {
        private readonly Control _control;
        private readonly SerialQueue<object> _queue;
        private bool _draining;

        /// <summary>Must be constructed on the Navisworks main thread.</summary>
        internal MainThreadDispatcher()
        {
            _control = new Control();
            IntPtr created = _control.Handle; // the handle binds the control to this thread
            Logger.Info("nw", "Dispatcher control created (handle " + created + ").");
            _queue = new SerialQueue<object>(Raise, msg => Logger.Error("nw", msg), "Navisworks");
            _queue.AwaitingClick = () => NavisWrites.DialogConfirm.Open;
        }

        internal long RequestsServed { get { return _queue.Served; } }

        internal object Execute(string name, Func<object> work, int timeoutMs, int runTimeoutMs = 0)
        {
            return _queue.Submit(name, ignored =>
            {
                if (MainWindowBlocked())
                {
                    throw new RpcException(ErrorCodes.Busy, NavisWrites.DialogConfirm.Open
                        ? SerialQueue<object>.ClickNeeded("Navisworks") + " Click Yes or No, then retry."
                        : "Navisworks is busy (a dialog is open); close it, then retry.");
                }
                return work();
            }, timeoutMs, runTimeoutMs);
        }

        /// <summary>Releases waiting callers. The control stays: it belongs to the main thread for the process lifetime.</summary>
        internal void Shutdown() { _queue.Shutdown("BIMRadar MCP was stopped."); }

        private RaiseResult Raise()
        {
            if (!_control.IsHandleCreated) { throw new InvalidOperationException("The dispatcher control is gone."); }
            _control.BeginInvoke(new Action(Drain));
            return RaiseResult.Accepted;
        }

        private void Drain()
        {
            // A tool that pumps messages must not start the next one inside itself; the outer loop picks it up.
            if (_draining) { return; }
            _draining = true;
            try { _queue.Drain(null); }
            finally { _draining = false; }
        }

        private static bool MainWindowBlocked()
        {
            IntPtr main = Process.GetCurrentProcess().MainWindowHandle;
            return main != IntPtr.Zero && !IsWindowEnabled(main);
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowEnabled(IntPtr window);
    }
}
