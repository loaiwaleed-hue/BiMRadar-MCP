using System;
using System.Collections.Generic;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>What the pipe session needs from the Revit side (implemented there; faked in tests).</summary>
    public interface IToolBackend
    {
        /// <summary>One dictionary per tool: name, description, inputSchema, readOnly.</summary>
        IList<object> ListTools();

        /// <summary>Runs a tool. Throws <see cref="RpcException"/> for errors the client should see.</summary>
        object CallTool(string name, Dictionary<string, object> arguments);

        Dictionary<string, object> ServerInfo();
    }

    /// <summary>Optional: a backend that has something to say about its tool list (e.g. why some tools are absent).</summary>
    public interface IToolListNote
    {
        string ToolListNote { get; }
    }

    /// <summary>
    /// Protocol state of ONE pipe connection: the first message must be "hello" with the session token,
    /// then tools/list, tools/call and ping are served. Pure logic: no I/O.
    /// </summary>
    public sealed class RpcSession
    {
        private readonly IToolBackend _backend;
        private readonly string _token;

        public RpcSession(IToolBackend backend, string expectedToken)
        {
            _backend = backend;
            _token = expectedToken;
        }

        public bool Authenticated { get; private set; }

        /// <summary>Handles one request line and returns the response line. close = drop the connection afterwards.</summary>
        public string HandleLine(string line, out bool close)
        {
            close = false;
            Request req;
            try
            {
                req = Request.Parse(line);
            }
            catch (RpcException ex)
            {
                close = !Authenticated;
                return Envelope.Error(ex.Id, ex.Code, ex.Message);
            }

            if (!Authenticated)
            {
                string tokenGiven = null;
                object t;
                if (req.Params.TryGetValue("token", out t)) { tokenGiven = t as string; }

                if (req.Method != "hello" || !Auth.TokensEqual(_token, tokenGiven))
                {
                    close = true;
                    return Envelope.Error(req.Id, ErrorCodes.Unauthorized,
                        "Unauthorized: the first message must be 'hello' with the session token from the discovery file.");
                }
                Authenticated = true;
                return Envelope.Result(req.Id, _backend.ServerInfo());
            }

            try
            {
                switch (req.Method)
                {
                    case "hello":
                        return Envelope.Result(req.Id, _backend.ServerInfo());

                    case "ping":
                        return Envelope.Result(req.Id, new Dictionary<string, object>());

                    case "tools/list":
                        var list = new Dictionary<string, object>();
                        list["tools"] = _backend.ListTools();
                        var noted = _backend as IToolListNote;
                        if (noted != null && !string.IsNullOrEmpty(noted.ToolListNote)) { list["note"] = noted.ToolListNote; }
                        return Envelope.Result(req.Id, list);

                    case "tools/call":
                        object name;
                        if (!req.Params.TryGetValue("name", out name) || !(name is string) || ((string)name).Length == 0)
                        {
                            throw new RpcException(ErrorCodes.InvalidParams, "tools/call needs a string 'name'.", req.Id);
                        }
                        var args = new Dictionary<string, object>(StringComparer.Ordinal);
                        object rawArgs;
                        if (req.Params.TryGetValue("arguments", out rawArgs) && rawArgs != null)
                        {
                            var asObj = rawArgs as Dictionary<string, object>;
                            if (asObj == null)
                            {
                                throw new RpcException(ErrorCodes.InvalidParams, "'arguments' must be an object.", req.Id);
                            }
                            args = asObj;
                        }
                        return Envelope.Result(req.Id, _backend.CallTool((string)name, args));

                    default:
                        throw new RpcException(ErrorCodes.MethodNotFound, "Unknown method '" + req.Method + "'.", req.Id);
                }
            }
            catch (RpcException ex)
            {
                return Envelope.Error(req.Id, ex.Code, ex.Message);
            }
            catch (Exception ex)
            {
                return Envelope.Error(req.Id, ErrorCodes.InternalError, ex.GetType().Name + ": " + ex.Message);
            }
        }
    }
}
