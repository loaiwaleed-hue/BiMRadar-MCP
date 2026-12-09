using System;

namespace BIMRadar.Mcp.Revit.Dispatch
{
    /// <summary>Thrown by a tool for an expected failure; Code is one of BIMRadar.Mcp.Shared.ErrorCodes.</summary>
    internal sealed class ToolException : Exception
    {
        internal int Code { get; private set; }

        internal ToolException(int code, string message) : base(message)
        {
            Code = code;
        }
    }
}
