using System;
using System.Collections.Generic;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>JSON-RPC-style error codes used on the pipe.</summary>
    public static class ErrorCodes
    {
        public const int ParseError = -32700;
        public const int InvalidRequest = -32600;
        public const int MethodNotFound = -32601;
        public const int InvalidParams = -32602;
        public const int InternalError = -32603;

        public const int Unauthorized = -32001;
        public const int Busy = -32002;       // Revit busy: modal dialog or a command is running
        public const int NoDocument = -32003; // no document open in Revit
        public const int Timeout = -32004;    // tool started but did not finish in time
        public const int ToolFailed = -32005; // tool threw
        public const int Disabled = -32006;   // permission gate is off in settings.json (no model access happened)
    }

    /// <summary>An error that maps 1:1 to the error object of a response.</summary>
    public sealed class RpcException : Exception
    {
        public int Code { get; private set; }
        /// <summary>Request id when it is known (so the error response can echo it); may be null.</summary>
        public object Id { get; private set; }

        public RpcException(int code, string message) : this(code, message, null) { }

        public RpcException(int code, string message, object id) : base(message)
        {
            Code = code;
            Id = id;
        }
    }

    /// <summary>One request message: {"id":..,"method":"..","params":{..}}.</summary>
    public sealed class Request
    {
        public object Id { get; set; }
        public string Method { get; set; }
        public Dictionary<string, object> Params { get; set; }

        /// <summary>Parses one line. Throws <see cref="RpcException"/> (with the id when readable).</summary>
        public static Request Parse(string line)
        {
            object root;
            try
            {
                root = Json.Parse(line);
            }
            catch (JsonParseException ex)
            {
                throw new RpcException(ErrorCodes.ParseError, "Invalid JSON: " + ex.Message);
            }

            var obj = root as Dictionary<string, object>;
            if (obj == null)
            {
                throw new RpcException(ErrorCodes.InvalidRequest, "A request must be a JSON object.");
            }

            object id = null;
            obj.TryGetValue("id", out id);
            if (id != null && !(id is string) && !(id is long) && !(id is double))
            {
                throw new RpcException(ErrorCodes.InvalidRequest, "'id' must be a string or a number.");
            }

            if (!obj.ContainsKey("id"))
            {
                throw new RpcException(ErrorCodes.InvalidRequest, "Missing 'id'.", null);
            }

            object method;
            if (!obj.TryGetValue("method", out method) || !(method is string) || ((string)method).Length == 0)
            {
                throw new RpcException(ErrorCodes.InvalidRequest, "Missing or invalid 'method'.", id);
            }

            var prms = new Dictionary<string, object>(StringComparer.Ordinal);
            object rawParams;
            if (obj.TryGetValue("params", out rawParams) && rawParams != null)
            {
                var asObj = rawParams as Dictionary<string, object>;
                if (asObj == null)
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "'params' must be an object.", id);
                }
                prms = asObj;
            }

            return new Request { Id = id, Method = (string)method, Params = prms };
        }
    }

    /// <summary>Builds response lines: {"id":..,"result":..} or {"id":..,"error":{"code":..,"message":..}}.</summary>
    public static class Envelope
    {
        public static string Result(object id, object result)
        {
            var d = new Dictionary<string, object>();
            d["id"] = id;
            d["result"] = result;
            return Json.Serialize(d);
        }

        public static string Error(object id, int code, string message)
        {
            var err = new Dictionary<string, object>();
            err["code"] = code;
            err["message"] = message;
            var d = new Dictionary<string, object>();
            d["id"] = id;
            d["error"] = err;
            return Json.Serialize(d);
        }
    }
}
