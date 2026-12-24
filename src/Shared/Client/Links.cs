using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading.Tasks;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>The pipe exists but did not accept the connection in time (Revit not responding, or its pipe client limit is reached).</summary>
    internal sealed class LinkBusyException : Exception
    {
        internal LinkBusyException(string message) : base(message) { }
    }

    /// <summary>The session's pipe does not exist / cannot be opened (Revit closed, or MCP stopped).</summary>
    internal sealed class LinkUnavailableException : Exception
    {
        internal LinkUnavailableException(string message) : base(message) { }
    }

    /// <summary>The message could not be sent at all (stale connection). Safe to reconnect and send again.</summary>
    internal sealed class LinkBrokenBeforeSendException : Exception
    {
        internal LinkBrokenBeforeSendException(string message) : base(message) { }
    }

    /// <summary>The connection died after the message was sent: whether Revit ran it is unknown. Never retried.</summary>
    internal sealed class LinkClosedException : Exception
    {
        internal LinkClosedException(string message) : base(message) { }
        internal LinkClosedException(string message, bool timedOut) : base(message) { TimedOut = timedOut; }

        /// <summary>No answer in time (as opposed to a closed or broken pipe).</summary>
        internal bool TimedOut { get; private set; }
    }

    /// <summary>One open connection to a Revit session pipe: send one request line, get one response line.</summary>
    internal interface IRevitLink : IDisposable
    {
        string Send(string requestLine);
    }

    /// <summary>A link that can wait longer for one answer (a tool that reports a long run limit).</summary>
    internal interface ITimedLink : IRevitLink
    {
        string Send(string requestLine, int responseTimeoutMs);
    }

    /// <summary>Opens connections. This is the seam that tests replace with a fake.</summary>
    internal interface ILinkFactory
    {
        /// <summary>Throws <see cref="LinkBusyException"/> or <see cref="LinkUnavailableException"/>.</summary>
        IRevitLink Connect(SessionInfo session);
    }

    internal sealed class PipeLinkFactory : ILinkFactory
    {
        private readonly int _responseTimeoutMs;

        internal PipeLinkFactory() : this(PipeLink.ResponseTimeoutMs) { }

        /// <summary>A caller that a person is waiting for passes a shorter limit.</summary>
        internal PipeLinkFactory(int responseTimeoutMs) { _responseTimeoutMs = responseTimeoutMs; }

        public IRevitLink Connect(SessionInfo session)
        {
            AppProfile app = AppProfile.For(session.App) ?? AppProfile.Revit;
            return PipeLink.Open(session.PipeName, app.Name, _responseTimeoutMs);
        }
    }

    /// <summary>Real named-pipe client (Windows). One request at a time; replies are bounded newline-delimited lines.</summary>
    internal sealed class PipeLink : ITimedLink
    {
        private const int ConnectTimeoutMs = 2000;
        internal const int ResponseTimeoutMs = 45000; // Revit's own per-request timeout is 30 s
        private const int MaxLineChars = 8 * 1024 * 1024;

        private readonly NamedPipeClientStream _pipe;
        private readonly StreamWriter _writer;
        private readonly BoundedLineReader _lines;
        private readonly string _app;

        private readonly int _defaultWaitMs;

        private PipeLink(NamedPipeClientStream pipe, string app, int defaultWaitMs)
        {
            _defaultWaitMs = defaultWaitMs;
            _app = app;
            _pipe = pipe;
            var utf8 = new UTF8Encoding(false);
            _writer = new StreamWriter(pipe, utf8, 4096, true) { AutoFlush = true, NewLine = "\n" };
            _lines = new BoundedLineReader(new StreamReader(pipe, utf8, false, 4096, true), MaxLineChars);
        }

        internal static IRevitLink Open(string pipeName, string app, int responseTimeoutMs)
        {
            if (!PipeExists(pipeName))
            {
                throw new LinkUnavailableException("The pipe \\\\.\\pipe\\" + pipeName + " does not exist.");
            }

            var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.None);
            try
            {
                pipe.Connect(ConnectTimeoutMs);
            }
            catch (TimeoutException)
            {
                pipe.Dispose();
                // The pipe exists but never accepted us: the application is not servicing it (modal dialog / long command) or all of its client slots are taken.
                throw new LinkBusyException("Connect timed out on an existing pipe: " + app + " is not responding or its pipe client limit is reached.");
            }
            catch (Exception ex)
            {
                pipe.Dispose();
                throw new LinkUnavailableException("Could not open the pipe: " + ex.Message);
            }
            return new PipeLink(pipe, app, responseTimeoutMs);
        }

        private static bool PipeExists(string pipeName)
        {
            try
            {
                foreach (string p in Directory.EnumerateFiles(@"\\.\pipe\"))
                {
                    if (string.Equals(Path.GetFileName(p), pipeName, StringComparison.OrdinalIgnoreCase)) { return true; }
                }
                return false;
            }
            catch (Exception)
            {
                return true; // cannot enumerate: let Connect decide
            }
        }

        public string Send(string requestLine) { return Send(requestLine, _defaultWaitMs); }

        public string Send(string requestLine, int responseTimeoutMs)
        {
            try
            {
                _writer.WriteLine(requestLine);
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException)
            {
                throw new LinkBrokenBeforeSendException(ex.Message);
            }

            Task<string> read = Task.Run(() => _lines.ReadLine());
            bool finished;
            try { finished = read.Wait(responseTimeoutMs); }
            catch (AggregateException ex)
            {
                Dispose();
                throw new LinkClosedException("Connection to " + _app + " failed while waiting for the answer: " + ex.GetBaseException().Message);
            }
            if (!finished)
            {
                Dispose();
                throw new LinkClosedException("No answer from " + _app + " within " + (responseTimeoutMs / 1000) + " s.", true);
            }
            if (read.Result == null)
            {
                throw new LinkClosedException(_app + " closed the connection.");
            }
            return read.Result;
        }

        public void Dispose()
        {
            try { _pipe.Dispose(); } catch { }
        }
    }
}
