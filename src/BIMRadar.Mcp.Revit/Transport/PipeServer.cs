using System;
#if NAVISWORKS
using Logger = BIMRadar.Mcp.Navisworks.Logger; // these two files are also compiled into the Navisworks plugin
#endif
using System.Collections.Concurrent;
using System.Linq;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Transport
{
    /// <summary>
    /// Named-pipe listener: \\.\pipe\BIMRadarMcp-&lt;pid&gt;, ACL = current Windows user only, network denied.
    /// Several clients can be connected at once (up to MaxClients, e.g. two Claude Desktop processes plus a test
    /// script): one accept thread keeps a pending pipe instance ready, and every connected client gets its own
    /// serving thread, its own RpcSession and its own hello/token handshake.
    /// Serving threads never call the Revit API: all tool calls go through the Dispatcher, whose single queue and
    /// single ExternalEvent run them one at a time on Revit's API thread.
    /// Messages are newline-delimited JSON; the protocol itself lives in the Shared RpcSession.
    /// </summary>
    internal sealed class PipeServer
    {
        private const int MaxLineChars = 1024 * 1024; // 1M characters per message
        internal const int MaxClients = 8;

        private readonly string _pipeName;
        private readonly string _token;
        private readonly IToolBackend _backend;
        private readonly string _route;

        private Thread _thread;
        private CancellationTokenSource _cts;
        private volatile NamedPipeServerStream _pending;
        private readonly ConcurrentDictionary<int, NamedPipeServerStream> _clients = new ConcurrentDictionary<int, NamedPipeServerStream>();
        private readonly ConcurrentDictionary<int, Thread> _clientThreads = new ConcurrentDictionary<int, Thread>();
        private int _nextClientId;
        private long _requests;

        internal PipeServer(string pipeName, string token, IToolBackend backend, string route)
        {
            _pipeName = pipeName;
            _token = token;
            _backend = backend;
            _route = route;
        }

        internal string PipeName { get { return _pipeName; } }
        internal int ClientCount { get { return _clients.Count; } }
        internal long RequestsHandled { get { return Interlocked.Read(ref _requests); } }

        internal void Start()
        {
            _cts = new CancellationTokenSource();
            _thread = new Thread(Loop) { IsBackground = true, Name = "BIMRadar MCP pipe accept" };
            _thread.Start();
            Logger.Info(_route, "Pipe listener started on \\\\.\\pipe\\" + _pipeName + ": local only (network denied), current user only, up to "
                + MaxClients + " clients.");
        }

        internal void Stop()
        {
            if (_cts == null) { return; }
            _cts.Cancel();
            try { NamedPipeServerStream p = _pending; if (p != null) { p.Dispose(); } } catch { }
            // Disconnect every connected client: disposing the pipe unblocks its serving thread.
            foreach (var kv in _clients.ToArray())
            {
                try { kv.Value.Dispose(); } catch { }
            }
            if (_thread != null && !_thread.Join(3000))
            {
                Logger.Error(_route, "Pipe accept thread did not stop within 3 s (background thread, it will end with Revit).");
            }
            foreach (var kv in _clientThreads.ToArray())
            {
                if (!kv.Value.Join(1000))
                {
                    Logger.Error(_route, "A pipe client thread did not stop within 1 s (background thread, it will end with Revit).");
                }
            }
            Logger.Info(_route, "Pipe listener stopped; all clients disconnected.");
        }

        private NamedPipeServerStream CreatePipe()
        {
            using (WindowsIdentity id = WindowsIdentity.GetCurrent())
            {
                var security = new PipeSecurity();
                // Deny rules are evaluated first: nobody coming in over the network (SMB, \\<pc>\pipe\...) gets in,
                // not even the same account from another machine. Then allow the current user locally.
                security.AddAccessRule(new PipeAccessRule(
                    new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
                security.AddAccessRule(new PipeAccessRule(id.User, PipeAccessRights.FullControl, AccessControlType.Allow));
#if NETFRAMEWORK
                return new NamedPipeServerStream(_pipeName, PipeDirection.InOut, MaxClients, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous, 0, 0, security);
#else
                return NamedPipeServerStreamAcl.Create(_pipeName, PipeDirection.InOut, MaxClients, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous, 0, 0, security);
#endif
            }
        }

        private void Loop()
        {
            while (!_cts.IsCancellationRequested)
            {
                // The pending instance counts toward the pipe's instance limit, so only listen while there is room.
                if (_clients.Count >= MaxClients)
                {
                    _cts.Token.WaitHandle.WaitOne(200);
                    continue;
                }

                NamedPipeServerStream pipe = null;
                try
                {
                    pipe = CreatePipe();
                    _pending = pipe;
                    pipe.WaitForConnectionAsync(_cts.Token).Wait();
                }
                catch (Exception ex)
                {
                    if (pipe != null) { try { pipe.Dispose(); } catch { } }
                    _pending = null;
                    if (_cts.IsCancellationRequested) { break; }
                    Logger.Error(_route, "Pipe accept failed: " + ex.GetType().Name + ": " + ex.Message);
                    _cts.Token.WaitHandle.WaitOne(1000);
                    continue;
                }
                _pending = null;

                int id = Interlocked.Increment(ref _nextClientId);
                _clients[id] = pipe;
                var t = new Thread(() => RunClient(id, pipe)) { IsBackground = true, Name = "BIMRadar MCP pipe client " + id };
                _clientThreads[id] = t;
                t.Start();
            }
        }

        private void RunClient(int id, NamedPipeServerStream pipe)
        {
            try
            {
                Serve(id, pipe);
            }
            catch (Exception ex)
            {
                if (!_cts.IsCancellationRequested)
                {
                    Logger.Error(_route, "Pipe client " + id + " ended with error: " + ex.GetType().Name + ": " + ex.Message);
                }
            }
            finally
            {
                NamedPipeServerStream removed;
                _clients.TryRemove(id, out removed);
                Thread ignored;
                _clientThreads.TryRemove(id, out ignored);
                try { if (pipe.IsConnected) { pipe.Disconnect(); } } catch { }
                try { pipe.Dispose(); } catch { }
            }
        }

        private void Serve(int id, NamedPipeServerStream pipe)
        {
            Logger.Info(_route, "Pipe client " + id + " connected (" + _clients.Count + " connected).");
            var utf8 = new UTF8Encoding(false);
            var session = new RpcSession(_backend, _token);

            using (var reader = new StreamReader(pipe, utf8, false, 4096, true))
            using (var writer = new StreamWriter(pipe, utf8, 4096, true) { AutoFlush = true, NewLine = "\n" })
            {
                var lines = new BoundedLineReader(reader, MaxLineChars);
                while (!_cts.IsCancellationRequested)
                {
                    string line;
                    bool close;
                    string response;
                    try
                    {
                        line = lines.ReadLine();
                    }
                    catch (LineTooLongException ex)
                    {
                        // Never buffered more than MaxLineChars; reject and drop the connection.
                        writer.WriteLine(Envelope.Error(null, ErrorCodes.InvalidRequest, ex.Message));
                        Logger.Error(_route, "Pipe client " + id + " sent an oversized message; connection closed.");
                        break;
                    }
                    if (line == null) { break; }
                    if (line.Length == 0) { continue; }

                    response = session.HandleLine(line, out close);

                    Interlocked.Increment(ref _requests);
                    writer.WriteLine(response);
                    if (close)
                    {
                        Logger.Info(_route, "Pipe client " + id + " rejected or closed (unauthorized/invalid first message).");
                        break;
                    }
                }
            }
            Logger.Info(_route, "Pipe client " + id + " disconnected.");
        }
    }
}
