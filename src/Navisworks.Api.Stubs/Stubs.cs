// Declarations only (see the project file). Signatures and their verification status: docs/verification/N1a.md, N1b.md, N1c.md and T57.md.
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
        public DocumentParts.DocumentCurrentSelection CurrentSelection { get { throw null; } }
        public Transaction BeginTransaction(string displayName) { throw null; }
        public bool TryOpenFile(string fileName) { throw null; }
        public bool TryAppendFile(string fileName) { throw null; }
        public DocumentParts.DocumentGrids Grids { get { throw null; } }
        public DocumentParts.DocumentSelectionSets SelectionSets { get { throw null; } }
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
        public ModelItem RootItem { get { throw null; } }
    }

    public class ModelItem
    {
        private ModelItem() { }
        public string DisplayName { get { throw null; } }
        public string ClassDisplayName { get { throw null; } }
        public Guid InstanceGuid { get { throw null; } }
        public ModelItem Parent { get { throw null; } }
        public ModelItemEnumerableCollection Children { get { throw null; } }
        public PropertyCategoryCollection PropertyCategories { get { throw null; } }
    }

    // The collections below are only enumerated through the non-generic IEnumerable (except ModelItemCollection,
    // which CopyFrom takes as IEnumerable<ModelItem>).
    public class ModelItemEnumerableCollection : System.Collections.IEnumerable
    {
        private ModelItemEnumerableCollection() { }
        public System.Collections.IEnumerator GetEnumerator() { throw null; }
    }

    public class ModelItemCollection : System.Collections.Generic.IEnumerable<ModelItem>
    {
        public ModelItemCollection() { }
        public int Count { get { throw null; } }
        public void Add(ModelItem item) { throw null; }
        public System.Collections.Generic.IEnumerator<ModelItem> GetEnumerator() { throw null; }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() { throw null; }
    }

    public class PropertyCategoryCollection : System.Collections.IEnumerable
    {
        private PropertyCategoryCollection() { }
        public System.Collections.IEnumerator GetEnumerator() { throw null; }
    }

    public class PropertyCategory
    {
        private PropertyCategory() { }
        public string DisplayName { get { throw null; } }
        public DataPropertyCollection Properties { get { throw null; } }
    }

    public class DataPropertyCollection : System.Collections.IEnumerable
    {
        private DataPropertyCollection() { }
        public System.Collections.IEnumerator GetEnumerator() { throw null; }
    }

    public class DataProperty
    {
        private DataProperty() { }
        public string DisplayName { get { throw null; } }
        public VariantData Value { get { throw null; } }
    }

    public class VariantData
    {
        private VariantData() { }
        public static VariantData FromDisplayString(string value) { throw null; }
        public static VariantData FromBoolean(bool value) { throw null; }
        public static VariantData FromInt32(int value) { throw null; }
        public static VariantData FromDouble(double value) { throw null; }
        public bool IsNone { get { throw null; } }
        public bool IsDisplayString { get { throw null; } }
        public bool IsIdentifierString { get { throw null; } }
        public bool IsBoolean { get { throw null; } }
        public bool IsNamedConstant { get { throw null; } }
        public bool IsDateTime { get { throw null; } }
        public bool IsInt32 { get { throw null; } }
        public bool IsDouble { get { throw null; } }
        public bool IsDoubleLength { get { throw null; } }
        public bool IsDoubleArea { get { throw null; } }
        public bool IsDoubleVolume { get { throw null; } }
        public bool IsDoubleAngle { get { throw null; } }
        public string ToDisplayString() { throw null; }
        public string ToIdentifierString() { throw null; }
        public bool ToBoolean() { throw null; }
        public NamedConstant ToNamedConstant() { throw null; }
        public DateTime ToDateTime() { throw null; }
        public int ToInt32() { throw null; }
        public double ToDouble() { throw null; }
        public double ToDoubleLength() { throw null; }
        public double ToDoubleArea() { throw null; }
        public double ToDoubleVolume() { throw null; }
        public double ToDoubleAngle() { throw null; }
    }

    // Saved items and comments (used by the clash plugin, docs/verification/N1c.md).
    public class SavedItem
    {
        protected SavedItem() { }
        public string DisplayName { get { throw null; } set { throw null; } }
        public Guid Guid { get { throw null; } }
        public CommentCollection Comments { get { throw null; } }
        public SavedItem CreateCopy() { throw null; }
    }

    // Selection sets, search sets and their folders (docs/verification/N2.md).
    public class FolderItem : GroupItem
    {
        public FolderItem() { }
    }

    public class SelectionSet : SavedItem
    {
        public SelectionSet(Search search) { }
        public SelectionSet(ModelItemCollection selectedItems) { }
        public bool HasSearch { get { throw null; } }
        public Search Search { get { throw null; } }
        public ModelItemCollection ExplicitModelItems { get { throw null; } }
    }

    public class SelectionSource
    {
        private SelectionSource() { }
    }

    public class SelectionSourceCollection
    {
        public SelectionSourceCollection() { }
        public void Add(SelectionSource item) { throw null; }
    }

    public class GroupItem : SavedItem
    {
        protected GroupItem() { }
        public SavedItemCollection Children { get { throw null; } }
    }

    public class SavedItemCollection : System.Collections.IEnumerable
    {
        private SavedItemCollection() { }
        public SavedItem this[int index] { get { throw null; } }
        public System.Collections.IEnumerator GetEnumerator() { throw null; }
    }

    public class CommentCollection : System.Collections.IEnumerable
    {
        public CommentCollection() { }
        public void Add(Comment item) { throw null; }
        public System.Collections.IEnumerator GetEnumerator() { throw null; }
    }

    // Parsed by name at run time.
    public enum CommentStatus { }

    public class Comment
    {
        public Comment(string body, CommentStatus status) { }
        public string Body { get { throw null; } }
        public string Author { get { throw null; } }
        // CreationDate is read by name (its real type is not DateTime? in 2024): docs/verification/N1c.md.
    }

    public class Point3D
    {
        private Point3D() { }
        public double X { get { throw null; } }
        public double Y { get { throw null; } }
        public double Z { get { throw null; } }
    }

    public class GridSystem
    {
        private GridSystem() { }
        public GridIntersection ClosestIntersection(Point3D point) { throw null; }
    }

    public class GridIntersection
    {
        private GridIntersection() { }
        public string DisplayName { get { throw null; } }
        public GridLevel Level { get { throw null; } }
    }

    public class GridLevel
    {
        private GridLevel() { }
        public string DisplayName { get { throw null; } }
    }

    public class NamedConstant
    {
        private NamedConstant() { }
        public string DisplayName { get { throw null; } }
    }

    public class Search
    {
        public Search() { }
        public Selection Selection { get { throw null; } }
        public SearchLocations Locations { get { throw null; } set { throw null; } }
        public SearchConditionCollection SearchConditions { get { throw null; } }
        public ModelItemCollection FindAll(Document document, bool reportProgress) { throw null; }
    }

    public class Selection
    {
        private Selection() { }
        public void SelectAll() { throw null; }
        public void CopyFrom(System.Collections.Generic.IEnumerable<ModelItem> items) { throw null; }
        public void CopyFrom(SelectionSourceCollection sources) { throw null; }
    }

    // Parsed by name at run time, so no member values are needed (and none can be baked in wrongly).
    public enum SearchLocations { }

    public class SearchConditionCollection
    {
        private SearchConditionCollection() { }
        public void Add(SearchCondition item) { throw null; }
        public void AddGroup(System.Collections.Generic.IEnumerable<SearchCondition> group) { throw null; }
    }

    public class SearchCondition
    {
        private SearchCondition() { }
        public static SearchCondition HasPropertyByDisplayName(string categoryDisplayName, string propertyDisplayName) { throw null; }
        public SearchCondition EqualValue(VariantData value) { throw null; }
        public SearchCondition DisplayStringContains(string value) { throw null; }
        public SearchCondition Negate() { throw null; }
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

namespace Autodesk.Navisworks.Api.DocumentParts
{
    public class DocumentCurrentSelection
    {
        private DocumentCurrentSelection() { }
        public ModelItemCollection SelectedItems { get { throw null; } }
        public void CopyFrom(System.Collections.Generic.IEnumerable<ModelItem> items) { throw null; }
        public void Clear() { throw null; }
    }
}

namespace Autodesk.Navisworks.Api.DocumentParts
{
    public class DocumentGrids
    {
        private DocumentGrids() { }
        public GridSystem ActiveSystem { get { throw null; } }
    }
}

namespace Autodesk.Navisworks.Api.Plugins
{
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class PluginAttribute : Attribute
    {
        public PluginAttribute(string name, string developerId) { }
        public string DisplayName { get; set; }
        public string ToolTip { get; set; }
    }

    // Dock pane (docs/verification/N3.md). Its other members (Visible, FindPlugin, LoadPlugin) are called by name.
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class DockPanePluginAttribute : Attribute
    {
        public DockPanePluginAttribute(int preferredWidth, int preferredHeight) { }
        public bool FixedSize { get; set; }
    }

    public abstract class DockPanePlugin : Plugin
    {
        public virtual System.Windows.Forms.Control CreateControlPane() { throw null; }
        public virtual void DestroyControlPane(System.Windows.Forms.Control pane) { throw null; }
    }

    // Ribbon (docs/verification/N1f.md).
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class RibbonLayoutAttribute : Attribute
    {
        public RibbonLayoutAttribute(string xamlFile) { }
    }

    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public sealed class RibbonTabAttribute : Attribute
    {
        public RibbonTabAttribute(string id) { }
        public string Id { get { throw null; } }
        public string DisplayName { get; set; }
        public bool LoadForCanExecute { get; set; }
    }

    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public sealed class CommandAttribute : Attribute
    {
        public CommandAttribute(string id) { }
        public string Id { get { throw null; } }
        public string Icon { get; set; }
        public string LargeIcon { get; set; }
        public string ToolTip { get; set; }
        public string DisplayName { get; set; }
        public string ExtendedToolTip { get; set; }
        public bool CallCanExecute { get; set; }
    }

    // Not used by the plugin (CanExecuteCommand is not overridden), so whether the real type is a class or a
    // struct has no effect on the compiled plugin.
    public class CommandState
    {
        public CommandState() { }
        public CommandState(bool isEnabled) { }
    }

    public abstract class Plugin
    {
    }

    public abstract class CommandHandlerPlugin : Plugin
    {
        public abstract int ExecuteCommand(string commandId, params string[] parameters);
        public virtual CommandState CanExecuteCommand(string commandId) { throw null; }
    }

    public abstract class EventWatcherPlugin : Plugin
    {
        public abstract void OnLoaded();
        public abstract void OnUnloading();
    }
}

namespace Autodesk.Navisworks.Api.DocumentParts
{
    public class DocumentSelectionSets
    {
        private DocumentSelectionSets() { }
        public FolderItem RootItem { get { throw null; } }
        public void InsertCopy(GroupItem parent, int index, SavedItem item) { throw null; }
        public void ReplaceWithCopy(GroupItem parent, int index, SavedItem item) { throw null; }
        public bool Remove(GroupItem parent, SavedItem item) { throw null; }
        public SelectionSource CreateSelectionSource(SavedItem item) { throw null; }
    }
}
