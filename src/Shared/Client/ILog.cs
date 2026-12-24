namespace BIMRadar.Mcp.Shared
{
    /// <summary>Where the pipe client writes what it does. Never receives the session token.</summary>
    internal interface ILog
    {
        void Info(string message);
        void Error(string message);
    }
}
