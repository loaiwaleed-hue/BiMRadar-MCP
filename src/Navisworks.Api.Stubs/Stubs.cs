// Declarations only (see the project file). Signatures and their verification status: docs/verification/N1a.md.
using System;

namespace Autodesk.Navisworks.Api
{
    public static class Application
    {
        public static Document ActiveDocument { get { throw null; } }
    }

    public class Document : IDisposable
    {
        private Document() { }
        public string FileName { get { throw null; } }
        public string Title { get { throw null; } }
        public Units Units { get { throw null; } }
        public DocumentParts.DocumentModels Models { get { throw null; } }
        public bool IsClear { get { throw null; } }
        public string NextUndo { get { throw null; } }
        public bool IsUndoDisabled { get { throw null; } }
        public Transaction BeginTransaction(string displayName) { throw null; }
        public void Rollback() { throw null; }
        public void Dispose() { throw null; }
    }

    public sealed class Transaction : IDisposable
    {
        private Transaction() { }
        public void Commit() { throw null; }
        public void Dispose() { throw null; }
    }

    // Only ever boxed and turned into text, so no member values are needed (and none can be baked in wrongly).
    public enum Units { }

    public class Model
    {
        private Model() { }
        public string FileName { get { throw null; } }
        public string SourceFileName { get { throw null; } }
    }
}

namespace Autodesk.Navisworks.Api.DocumentParts
{
    // Enumerated through the non-generic IEnumerable only.
    public class DocumentModels : System.Collections.IEnumerable
    {
        private DocumentModels() { }
        public System.Collections.IEnumerator GetEnumerator() { throw null; }
    }
}

namespace Autodesk.Navisworks.Api.Plugins
{
    // Order as documented; the numeric value of AddIn is an assumption to verify (docs/verification/N1a.md).
    public enum AddInLocation { None, AddIn }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class PluginAttribute : Attribute
    {
        public PluginAttribute(string name, string developerId) { }
        public string DisplayName { get; set; }
        public string ToolTip { get; set; }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class AddInPluginAttribute : Attribute
    {
        public AddInPluginAttribute(AddInLocation location) { }
    }

    public abstract class Plugin
    {
    }

    public abstract class AddInPlugin : Plugin
    {
        public abstract int Execute(params string[] parameters);
    }

    public abstract class EventWatcherPlugin : Plugin
    {
        public abstract void OnLoaded();
        public abstract void OnUnloading();
    }
}
