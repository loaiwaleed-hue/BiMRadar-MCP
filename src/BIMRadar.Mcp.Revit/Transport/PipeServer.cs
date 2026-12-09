using System;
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
    /// Named-pipe listener on a background thread: \\.\pipe\BIMRadarMcp-&lt;pid&gt;, ACL = current Windows user only.
    /// One client at a time (maxInstances = 1): a second client gets "pipe busy" until the first disconnects.
    /// Messages are newline-delimited JSON; the protocol itself lives in the Shared RpcSession.
    /// This thread never calls the Revit API: tool calls go through the Dispatcher.
    /// </summary>
    internal sealed class PipeServer
    {
        private const int MaxLineChars = 1024 * 1024; // 1M characters per message

        private readonly string _pipeName;
        private readonly string _token;
        private readonly IToolBackend _backend;
        private readonly string _route;

        private Thread _thread;
        private CancellationTokenSource _cts;
        private volatile NamedPipeServerStream _current;
        private volatile bool _clientConnected;
        private long _requests;

        internal PipeServer(string pipeName, string token, IToolBackend backend, string route)
        {
            _pipeName = pipeName;
            _token = token;
            _backend = backend;
            _route = route;
        }

        internal string PipeName { get { return _pipeName; } }
        internal bool ClientConnected { get { return _clientConnected; } }
        internal long RequestsHandled { get { return Interlocked.Read(ref _requests); } }

        internal void Start()
        {
            _cts = new CancellationTokenSource();
            _thread = new Thread(Loop) { IsBackground = true, Name = "BIMRadar MCP pipe" };
            _thread.Start();
            Logger.Info(_route, "Pipe listener started on \\\\.\\pipe\\" + _pipeName + ": local only (network denied), current user only.");
        }

        internal void Stop()
        {
            if (_cts == null) { return; }
            _cts.Cancel();
            try { NamedPipeServerStream s = _current; if (s != null) { s.Dispose(); } } catch { }
            if (_thread != null && !_thread.Join(3000))
            {
                Logger.Error(_route, "Pipe thread did not stop within 3 s (background thread, it will end with Revit).");
            }
            Logger.Info(_route, "Pipe listener stopped.");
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
                return new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous, 0, 0, security);
#else
                return NamedPipeServerStreamAcl.Create(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous, 0, 0, security);
#endif
            }
        }

        private void Loop()
        {
            while (!_cts.IsCancellationRequested)
            {
                NamedPipeServerStream pipe = null;
                try
                {
                    pipe = CreatePipe();
                    _current = pipe;
                    pipe.WaitForConnectionAsync(_cts.Token).Wait();
                }
                catch (Exception ex)
                {
                    if (pipe != null) { try { pipe.Dispose(); } catch { } }
                    _current = null;
                    if (_cts.IsCancellationRequested) { break; }
                    Logger.Error(_route, "Pipe accept failed: " + ex.GetType().Name + ": " + ex.Message);
                    _cts.Token.WaitHandle.WaitOne(1000);
                    continue;
                }

                try
                {
                    Serve(pipe);
                }
                catch (Exception ex)
                {
                    if (!_cts.IsCancellationRequested)
                    {
                        Logger.Error(_route, "Pipe client ended with error: " + ex.GetType().Name + ": " + ex.Message);
                    }
                }
                finally
                {
                    _clientConnected = false;
                    try { if (pipe.IsConnected) { pipe.Disconnect(); } } catch { }
                    try { pipe.Dispose(); } catch { }
                    _current = null;
                }
            }
        }

        private void Serve(NamedPipeServerStream pipe)
        {
            _clientConnected = true;
            Logger.Info(_route, "Pipe client connected.");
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
                        Logger.Error(_route, "Pipe client sent an oversized message; connection closed.");
                        break;
                    }
                    if (line == null) { break; }
                    if (line.Length == 0) { continue; }

                    response = session.HandleLine(line, out close);

                    Interlocked.Increment(ref _requests);
                    writer.WriteLine(response);
                    if (close)
                    {
                        Logger.Info(_route, "Pipe client rejected or closed (unauthorized/invalid first message).");
                        break;
                    }
                }
            }
            Logger.Info(_route, "Pipe client disconnected.");
        }
    }
}
