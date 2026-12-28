using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared;
using Autodesk.Navisworks.Api;

namespace BIMRadar.Mcp.Navisworks
{
    /// <summary>One Navisworks tool. Run is only ever called on the main thread.</summary>
    internal interface INavisTool
    {
        string Name { get; }
        string Description { get; }
        Dictionary<string, object> InputSchema { get; }
        PermissionLevel Level { get; }
        object Run(Dictionary<string, object> arguments);
    }

    /// <summary>Optional extras of a tool.</summary>
    internal interface INavisToolTraits
    {
        bool Irreversible { get; }
        /// <summary>Longer than the default request timeout; must stay below the server's 45 s.</summary>
        int TimeoutMs { get; }
    }

    /// <summary>A tool that may run for minutes once started; the server is told and waits for it.</summary>
    internal interface ILongRunningNavisTool
    {
        int RunTimeoutSeconds { get; }
    }

    /// <summary>open_file and append_files: the Revit-free logic is in Pure/FileOps.cs.</summary>
    internal sealed class FileTool : INavisTool, INavisToolTraits, ILongRunningNavisTool, IFileStore
    {
        private readonly bool _append;

        private FileTool(bool append) { _append = append; }

        internal static INavisTool[] Create() { return new INavisTool[] { new FileTool(false), new FileTool(true) }; }

        public string Name { get { return _append ? FileOps.AppendName : FileOps.OpenName; } }
        public string Description { get { return (_append ? FileOps.AppendDescription : FileOps.OpenDescription) + FileOps.PermissionText; } }
        public Dictionary<string, object> InputSchema { get { return FileOps.Schema(_append); } }
        public PermissionLevel Level { get { return PermissionLevel.Write; } }
        public bool Irreversible { get { return true; } }
        public int TimeoutMs { get { return 0; } }
        public int RunTimeoutSeconds { get { return 600; } }

        public object Run(Dictionary<string, object> arguments)
        {
            // Unlike the other tools these work on an empty document too.
            if (Application.ActiveDocument == null) { throw new RpcException(ErrorCodes.NoDocument, "Navisworks has no document window to load into."); }
            var settings = new SettingsStore(SettingsStore.DefaultPath());
            var ops = new FileOps(settings.Load, new JsonlAuditLog(JsonlAuditLog.DefaultDirectory()), new NavisWrites.DialogConfirm(), () => Environment.UserName);
            return ops.Run(this, _append, arguments);
        }

        // Read the document each time: loading a file may replace it.
        public bool HasContent { get { return !Application.ActiveDocument.IsClear; } }
        public string Title { get { return Application.ActiveDocument.Title; } }
        public bool TryOpen(string path) { return Application.ActiveDocument.TryOpenFile(path); }
        public bool TryAppend(string path) { return Application.ActiveDocument.TryAppendFile(path); }

        public IList<string> ModelFiles() { return LoadedModels(); }

        internal static IList<string> LoadedModels()
        {
            var files = new List<string>();
            foreach (object item in (System.Collections.IEnumerable)Application.ActiveDocument.Models)
            {
                var model = (Model)item;
                files.Add(string.IsNullOrEmpty(model.SourceFileName) ? model.FileName : model.SourceFileName);
            }
            return files;
        }
    }

    /// <summary>save_file and refresh_files: the Revit-free logic is in Pure/SaveOps.cs.</summary>
    internal sealed class SaveTool : INavisTool, INavisToolTraits, ILongRunningNavisTool, ISaveStore
    {
        private readonly bool _refresh;

        private SaveTool(bool refresh) { _refresh = refresh; }

        internal static INavisTool[] Create() { return new INavisTool[] { new SaveTool(false), new SaveTool(true) }; }

        public string Name { get { return _refresh ? SaveOps.RefreshName : SaveOps.SaveName; } }
        public string Description { get { return (_refresh ? SaveOps.RefreshDescription : SaveOps.SaveDescription) + SaveOps.PermissionText; } }
        public Dictionary<string, object> InputSchema { get { return _refresh ? SaveOps.RefreshSchema() : SaveOps.SaveSchema(); } }
        public PermissionLevel Level { get { return PermissionLevel.Write; } }
        public bool Irreversible { get { return true; } }
        public int TimeoutMs { get { return 0; } }
        public int RunTimeoutSeconds { get { return 600; } }

        public object Run(Dictionary<string, object> arguments)
        {
            ActiveDocument.Require();
            var settings = new SettingsStore(SettingsStore.DefaultPath());
            var ops = new SaveOps(settings.Load, new JsonlAuditLog(JsonlAuditLog.DefaultDirectory()), new NavisWrites.DialogConfirm(),
                () => Environment.UserName,
                () => ExportPlanner.DefaultFolder(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), DateTime.Now));
            return _refresh ? ops.Refresh(this, arguments) : ops.Save(this, arguments);
        }

        // Read the document each time: refreshing may replace it.
        public string Title { get { return Application.ActiveDocument.Title; } }

        public bool TrySave(string path)
        {
            Document doc = Application.ActiveDocument;
            // By name: which of the two exists is not verified.
            try { return !Equals(LooseCall.Invoke(doc, "TrySaveFile", path), false); }
            catch (MissingMethodException) { return !Equals(LooseCall.Invoke(doc, "SaveFile", path), false); }
        }

        public bool TryRefresh() { return Update(); }

        internal static bool Update() { return !Equals(LooseCall.Invoke(Application.ActiveDocument, "UpdateFiles"), false); }

        public IList<string> ModelFiles() { return FileTool.LoadedModels(); }
    }

    /// <summary>update_nwc: the Revit-free logic is FileOps.Update in Pure/FileOps.cs.</summary>
    internal sealed class NwcTool : INavisTool, INavisToolTraits, ILongRunningNavisTool, INwcStore
    {
        public string Name { get { return FileOps.UpdateName; } }
        public string Description { get { return FileOps.UpdateDescription; } }
        public Dictionary<string, object> InputSchema { get { return FileOps.UpdateSchema(); } }
        public PermissionLevel Level { get { return PermissionLevel.Write; } }
        public bool Irreversible { get { return true; } }
        public int TimeoutMs { get { return 0; } }
        public int RunTimeoutSeconds { get { return 600; } }

        public object Run(Dictionary<string, object> arguments)
        {
            if (Application.ActiveDocument == null) { throw new RpcException(ErrorCodes.NoDocument, "Navisworks has no document window to load into."); }
            var settings = new SettingsStore(SettingsStore.DefaultPath());
            var ops = new FileOps(settings.Load, new JsonlAuditLog(JsonlAuditLog.DefaultDirectory()), new NavisWrites.DialogConfirm(), () => Environment.UserName);
            return ops.Update(this, arguments);
        }

        // Read the document each time: loading a file may replace it.
        public bool HasContent { get { return !Application.ActiveDocument.IsClear; } }
        public string Title { get { return Application.ActiveDocument.Title; } }
        public string DocumentFile { get { return Application.ActiveDocument.FileName; } }
        public bool TryOpen(string path) { return Application.ActiveDocument.TryOpenFile(path); }
        public bool TryAppend(string path) { return Application.ActiveDocument.TryAppendFile(path); }
        public bool TryRefresh() { return SaveTool.Update(); }
        public IList<string> ModelFiles() { return FileTool.LoadedModels(); }

        public IList<LoadedFile> LoadedFiles()
        {
            Document doc = Application.ActiveDocument;
            var read = new NavisModel(doc);
            var files = new List<LoadedFile>();
            foreach (ModelEntry<ModelItem> model in read.Models)
            {
                string nwd = IsNwd(model.FileName) ? model.FileName : null;
                files.Add(new LoadedFile { FileName = model.FileName, SourceFileName = model.SourceFileName });
                Inside(read, model.Root, nwd, files, 0);
            }
            return files;
        }

        /// <summary>The file nodes below a model (an appended NWF or NWD holds further files). Only they are entered.</summary>
        private static void Inside(NavisModel read, ModelItem item, string nwd, List<LoadedFile> files, int depth)
        {
            foreach (ModelItem child in read.Children(item))
            {
                string name = child.DisplayName ?? "";
                bool isNwd = IsNwd(name);
                if (!isNwd && !name.EndsWith(".nwc", StringComparison.OrdinalIgnoreCase)
                    && !name.EndsWith(".nwf", StringComparison.OrdinalIgnoreCase)) { continue; }
                string source = null;
                foreach (PropertyRow row in read.Properties(child))
                {
                    if (row.Category == "Item" && row.Name == "Source File") { source = row.Value; }
                }
                files.Add(new LoadedFile { FileName = name, SourceFileName = source, InNwd = nwd });
                if (depth < 4) { Inside(read, child, nwd ?? (isNwd ? name : null), files, depth + 1); }
            }
        }

        private static bool IsNwd(string name) { return name != null && name.EndsWith(".nwd", StringComparison.OrdinalIgnoreCase); }

        public string ShareOf(string drive)
        {
            var remote = new System.Text.StringBuilder(1024);
            int length = remote.Capacity;
            return WNetGetConnection(drive, remote, ref length) == 0 ? remote.ToString() : null;
        }

        [System.Runtime.InteropServices.DllImport("mpr.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int WNetGetConnection(string localName, System.Text.StringBuilder remoteName, ref int length);
    }

    /// <summary>The viewpoint tools: document check, then the Revit-free logic in Pure/ViewpointOps.cs.</summary>
    internal sealed class ViewpointTool : INavisTool
    {
        private readonly Func<Document, Dictionary<string, object>, object> _run;

        private ViewpointTool(string name, string description, Dictionary<string, object> schema, PermissionLevel level,
            Func<Document, Dictionary<string, object>, object> run)
        {
            Name = name;
            Description = description;
            InputSchema = schema;
            Level = level;
            _run = run;
        }

        public string Name { get; private set; }
        public string Description { get; private set; }
        public Dictionary<string, object> InputSchema { get; private set; }
        public PermissionLevel Level { get; private set; }

        public object Run(Dictionary<string, object> arguments) { return _run(ActiveDocument.Require(), arguments); }

        internal static INavisTool[] Create()
        {
            return new INavisTool[]
            {
                new ViewpointTool("list_viewpoints", ViewpointSchemas.ListDescription, ViewpointSchemas.List(), PermissionLevel.Read,
                    (doc, a) => ViewpointQueries.List(new NavisViewpointStore(doc), a)),
                new ViewpointTool("go_to_viewpoint", ViewpointSchemas.GoToDescription, ViewpointSchemas.GoTo(), PermissionLevel.Read,
                    (doc, a) => ViewpointQueries.GoTo(new NavisViewpointStore(doc), a)),
                new ViewpointTool("save_viewpoint", ViewpointSchemas.SaveDescription, ViewpointSchemas.Save(), PermissionLevel.Write,
                    (doc, a) => ViewpointResults.Tidy(NavisWrites.Run<IViewpointStore>(doc, new NavisViewpointStore(doc),
                        new SaveViewpointOp(), a ?? new Dictionary<string, object>())))
            };
        }
    }

    internal sealed class GetDocumentInfoTool : INavisTool
    {
        public string Name { get { return "get_document_info"; } }

        public string Description
        {
            get { return "Open Navisworks document: file name and path, loaded models, units, Navisworks year, and whether this is Manage (Clash Detective API available)."; }
        }

        public Dictionary<string, object> InputSchema
        {
            get
            {
                return new Dictionary<string, object>
                {
                    { "type", "object" }, { "properties", new Dictionary<string, object>() }, { "additionalProperties", false }
                };
            }
        }

        public PermissionLevel Level { get { return PermissionLevel.Read; } }

        public object Run(Dictionary<string, object> arguments)
        {
            Document doc = ActiveDocument.Require();
            var models = new List<string>();
            foreach (object item in (System.Collections.IEnumerable)doc.Models)
            {
                var model = (Model)item;
                models.Add(string.IsNullOrEmpty(model.SourceFileName) ? model.FileName : model.SourceFileName);
            }
            object units = doc.Units;
            return DocumentSummary.Build(doc.FileName, doc.Title, units.ToString(), models,
                NavisworksProduct.Year, NavisworksProduct.ApiVersion.ToString(), NavisworksProduct.IsManage);
        }
    }

    /// <summary>A read tool of N1b: the document check, then the Revit-free logic in Pure/ReadTools.cs.</summary>
    internal sealed class ModelReadTool : INavisTool
    {
        private readonly Func<NavisModel, Dictionary<string, object>, object> _run;

        internal ModelReadTool(string name, string description, Dictionary<string, object> schema,
            Func<NavisModel, Dictionary<string, object>, object> run)
        {
            Name = name;
            Description = description;
            InputSchema = schema;
            _run = run;
        }

        public string Name { get; private set; }
        public string Description { get; private set; }
        public Dictionary<string, object> InputSchema { get; private set; }
        public PermissionLevel Level { get { return PermissionLevel.Read; } }

        public object Run(Dictionary<string, object> arguments)
        {
            return _run(new NavisModel(ActiveDocument.Require()), arguments);
        }
    }

    /// <summary>The set tools: document check, then the Revit-free logic in Pure/SetOps.cs.</summary>
    internal sealed class SetTool : INavisTool, INavisToolTraits
    {
        private readonly Func<Document, Dictionary<string, object>, object> _run;

        internal SetTool(string name, string description, Dictionary<string, object> schema, PermissionLevel level,
            Func<Document, Dictionary<string, object>, object> run)
        {
            Name = name;
            Description = description;
            InputSchema = schema;
            Level = level;
            _run = run;
        }

        public string Name { get; private set; }
        public string Description { get; private set; }
        public Dictionary<string, object> InputSchema { get; private set; }
        public PermissionLevel Level { get; private set; }
        public bool Irreversible { get { return false; } }
        /// <summary>Running searches over a large model takes longer than a read.</summary>
        public int TimeoutMs { get { return 40000; } }

        public object Run(Dictionary<string, object> arguments) { return _run(ActiveDocument.Require(), arguments); }

        internal static INavisTool[] Create()
        {
            return new INavisTool[]
            {
                new SetTool("list_sets", SetSchemas.ListDescription, SetSchemas.List(), PermissionLevel.Read,
                    (doc, a) => SetQueries<ModelItem>.List(new NavisSetStore(doc), a, ScanBudget.Default())),
                Write("create_search_set", SetSchemas.CreateSearchDescription, SetSchemas.CreateSearch(), PermissionLevel.Write,
                    doc => new CreateSearchSetOp<ModelItem>()),
                Write("create_selection_set", SetSchemas.CreateSelectionDescription, SetSchemas.CreateSelection(), PermissionLevel.Write,
                    doc => new CreateSelectionSetOp<ModelItem>(new NavisModel(doc), ReadToolList.Paths, ScanBudget.Default())),
                Write("delete_set", SetSchemas.DeleteDescription, SetSchemas.Delete(), PermissionLevel.Delete,
                    doc => new DeleteSetOp<ModelItem>())
            };
        }

        private static INavisTool Write(string name, string description, Dictionary<string, object> schema, PermissionLevel level,
            Func<Document, IWriteOp<ISetStore<ModelItem>>> op)
        {
            return new SetTool(name, description, schema, level,
                (doc, a) => ClashWriteOp<ModelItem>.Tidy(NavisWrites.Run<ISetStore<ModelItem>>(doc, new NavisSetStore(doc), op(doc),
                    a ?? new Dictionary<string, object>())));
        }
    }

    internal static class ActiveDocument
    {
        internal static Document Require()
        {
            Document doc = Application.ActiveDocument;
            if (doc == null || doc.IsClear)
            {
                throw new RpcException(ErrorCodes.NoDocument, "No model is open in Navisworks. Open or append a file, then try again.");
            }
            return doc;
        }
    }

    internal static class ReadToolList
    {
        // Shared by all calls (main thread only); entries are verified on use.
        private static readonly PathCache Cache = new PathCache();

        /// <summary>The clash tools share it, so ids they return resolve quickly in the read tools.</summary>
        internal static PathCache Paths { get { return Cache; } }

        internal static INavisTool[] Create()
        {
            return new INavisTool[]
            {
                new GetDocumentInfoTool(),
                new ModelReadTool("list_models", ReadSchemas.ListModelsDescription, ReadSchemas.ListModels(),
                    (m, a) => ReadTools<ModelItem>.ListModels(m, Cache, a)),
                new ModelReadTool("get_selection_tree", ReadSchemas.SelectionTreeDescription, ReadSchemas.SelectionTree(),
                    (m, a) => ReadTools<ModelItem>.SelectionTree(m, Cache, a, ScanBudget.Default())),
                new ModelReadTool("get_item_properties", ReadSchemas.ItemPropertiesDescription, ReadSchemas.ItemProperties(),
                    (m, a) => ReadTools<ModelItem>.ItemProperties(m, Cache, a, ScanBudget.Default())),
                new ModelReadTool("search_items", ReadSchemas.SearchDescription, ReadSchemas.Search(),
                    (m, a) => ReadTools<ModelItem>.Search(m, Cache, a, ScanBudget.Default())),
                new ModelReadTool("get_current_selection", ReadSchemas.CurrentSelectionDescription, ReadSchemas.CurrentSelection(),
                    (m, a) => ReadTools<ModelItem>.CurrentSelection(m, Cache, a)),
                new ModelReadTool("select_items", ReadSchemas.SelectItemsDescription, ReadSchemas.SelectItems(),
                    (m, a) => ReadTools<ModelItem>.SelectItems(m, Cache, a, ScanBudget.Default()))
            };
        }
    }

    /// <summary>
    /// Loads the clash tools from their own assembly, only when the Clash API itself loads (Manage). Keeping every
    /// Clash type out of this assembly means Navisworks can load and scan the plugin in Simulate.
    /// </summary>
    internal static class ClashLoader
    {
        private const string FileName = "BIMRadar.Mcp.Navisworks.Clash.dll";

        /// <summary>Why there are no clash tools; null when they are loaded.</summary>
        internal static string Note { get; private set; }

        private static INavisTool[] _tools;
        private static MethodInfo _store;

        /// <summary>The clash tools; loaded once, by the listener or by the Clashes panel.</summary>
        internal static INavisTool[] Load() { return _tools ?? (_tools = LoadOnce()); }

        /// <summary>The Clash Detective adapter for the Clashes panel; null when the Clash API is not there.</summary>
        internal static IClashStore<ModelItem> Store(Document doc)
        {
            Load();
            return _store == null ? null : (IClashStore<ModelItem>)_store.Invoke(null, new object[] { doc });
        }

        private static INavisTool[] LoadOnce()
        {
            if (!NavisworksProduct.IsManage)
            {
                Note = "Clash Detective tools (list_clash_tests, get_clash_results, create_clash_viewpoints and the others) are not available: this "
                    + "Navisworks has no Clash API. They need Navisworks Manage.";
                return new INavisTool[0];
            }
            try
            {
                Assembly plugin = typeof(ClashLoader).Assembly;
                // In case the host loaded us in a way that the second assembly's reference cannot find us again.
                AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
                    new AssemblyName(e.Name).Name == plugin.GetName().Name ? plugin : null;
                string path = Path.Combine(Path.GetDirectoryName(plugin.Location), FileName);
                Type type = Assembly.LoadFrom(path).GetType("BIMRadar.Mcp.Navisworks.Clash.ClashToolSet", true);
                MethodInfo create = type.GetMethod("Create", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                _store = type.GetMethod("Store", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                return (INavisTool[])create.Invoke(null, null);
            }
            catch (Exception ex)
            {
                Logger.Error("nw", "Loading the clash tools failed: " + ex);
                Note = "Clash Detective tools could not be loaded; see the BIMRadar log (" + ex.GetType().Name + ").";
                return new INavisTool[0];
            }
        }
    }

    /// <summary>Facts about the running product, read from the loaded API assembly.</summary>
    internal static class NavisworksProduct
    {
        private static bool? _isManage;

        internal static Version ApiVersion { get { return typeof(Application).Assembly.GetName().Version; } }

        internal static int Year { get { return DocumentSummary.YearFromMajorVersion(ApiVersion.Major); } }

        /// <summary>True when the Clash API assembly, which ships with Manage, loads from the API's folder.</summary>
        internal static bool IsManage
        {
            get
            {
                if (!_isManage.HasValue)
                {
                    try
                    {
                        string dir = Path.GetDirectoryName(typeof(Application).Assembly.Location);
                        string clash = Path.Combine(dir, "Autodesk.Navisworks.Clash.dll");
                        _isManage = File.Exists(clash) && Assembly.LoadFrom(clash) != null;
                    }
                    catch (Exception ex)
                    {
                        Logger.Info("nw", "Clash API not available: " + ex.Message);
                        _isManage = false;
                    }
                }
                return _isManage.Value;
            }
        }
    }

    /// <summary>Connects the pipe session (Shared) to the tools and the main-thread dispatcher.</summary>
    internal sealed class NavisworksBackend : IToolBackend, IToolListNote
    {
        private static readonly INavisTool[] Tools = AllTools();

        public string ToolListNote { get { return ClashLoader.Note; } }

        private static INavisTool[] AllTools()
        {
            var list = new List<INavisTool>(ReadToolList.Create());
            list.AddRange(SetTool.Create());
            list.AddRange(FileTool.Create());
            list.AddRange(RulesTool.Create());
            list.AddRange(SaveTool.Create());
            list.Add(new NwcTool());
            list.AddRange(ViewpointTool.Create());
            list.AddRange(ClashLoader.Load());
            return list.ToArray();
        }

        private readonly MainThreadDispatcher _dispatcher;
        private readonly Func<Dictionary<string, object>> _info;
        private readonly Func<int> _timeoutMs;

        internal NavisworksBackend(MainThreadDispatcher dispatcher, Func<Dictionary<string, object>> info, Func<int> timeoutMs)
        {
            _dispatcher = dispatcher;
            _info = info;
            _timeoutMs = timeoutMs;
        }

        public IList<object> ListTools()
        {
            McpSettings settings = new SettingsStore(SettingsStore.DefaultPath()).Load();
            var list = new List<object>();
            foreach (INavisTool t in Tools)
            {
                var traits = t as INavisToolTraits;
                var slow = t as ILongRunningNavisTool;
                var d = new Dictionary<string, object>
                {
                    { "name", t.Name },
                    // The file tools word their permission themselves: the shared text promises an undo step.
                    // save_file and refresh_files the same. The rules tools too: their file is not part of the document's Undo.
                    { "description", t is FileTool || t is SaveTool || t is NwcTool || t is RulesTool ? t.Description : ToolDescriptions.Decorate(t.Description, t.Level, false) },
                    { "inputSchema", t.InputSchema },
                    { "readOnly", t.Level == PermissionLevel.Read },
                    { "permission", PermissionGate.Label(t.Level) },
                    { "irreversible", traits != null && traits.Irreversible },
                    { "enabled", PermissionGate.IsOpen(t.Level, settings) }
                };
                if (slow != null) { d["timeoutSeconds"] = slow.RunTimeoutSeconds; }
                list.Add(d);
            }
            return list;
        }

        public object CallTool(string name, Dictionary<string, object> arguments)
        {
            foreach (INavisTool tool in Tools)
            {
                if (tool.Name != name) { continue; }
                ArgumentCheck.Check(tool.InputSchema, arguments);
                var traits = tool as INavisToolTraits;
                var slow = tool as ILongRunningNavisTool;
                return _dispatcher.Execute(name, () => tool.Run(arguments), Math.Max(_timeoutMs(), traits == null ? 0 : traits.TimeoutMs),
                    slow == null ? 0 : slow.RunTimeoutSeconds * 1000);
            }
            // In Simulate a clash tool is "unknown": say why.
            throw new RpcException(ErrorCodes.InvalidParams, "Unknown tool '" + name + "'. Use tools/list to see the available tools."
                + (ClashLoader.Note == null ? "" : " " + ClashLoader.Note));
        }

        public Dictionary<string, object> ServerInfo() { return _info(); }
    }
}
