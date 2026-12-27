using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using BIMRadar.Mcp.Navisworks.Pure;
using Autodesk.Navisworks.Api;

namespace BIMRadar.Mcp.Navisworks
{
    /// <summary>
    /// The open document as the read tools see it. The only place (with Tools.cs) that touches the model API.
    /// Collections are enumerated through the non-generic IEnumerable, so their exact types matter less.
    /// Main thread only. API assumptions: docs/verification/N1b.md.
    /// </summary>
    internal sealed class NavisModel : INavisModel<ModelItem>
    {
        private readonly Document _doc;

        internal NavisModel(Document doc) { _doc = doc; }

        public IEnumerable<ModelItem> Roots
        {
            get
            {
                foreach (object m in (IEnumerable)_doc.Models) { yield return ((Model)m).RootItem; }
            }
        }

        public IList<ModelEntry<ModelItem>> Models
        {
            get
            {
                var list = new List<ModelEntry<ModelItem>>();
                foreach (object item in (IEnumerable)_doc.Models)
                {
                    var m = (Model)item;
                    list.Add(new ModelEntry<ModelItem> { FileName = m.FileName, SourceFileName = m.SourceFileName, Root = m.RootItem });
                }
                return list;
            }
        }

        public IEnumerable<ModelItem> Children(ModelItem item) { return Items((IEnumerable)item.Children); }
        public ModelItem Parent(ModelItem item) { return item.Parent; }
        public Guid InstanceGuid(ModelItem item) { return item.InstanceGuid; }
        public bool Same(ModelItem a, ModelItem b) { return Equals(a, b); }
        public string DisplayName(ModelItem item) { return item.DisplayName; }
        public string ClassName(ModelItem item) { return item.ClassDisplayName; }

        public IList<PropertyRow> Properties(ModelItem item)
        {
            var rows = new List<PropertyRow>();
            foreach (object c in (IEnumerable)item.PropertyCategories)
            {
                var category = (PropertyCategory)c;
                string categoryName = category.DisplayName;
                foreach (object p in (IEnumerable)category.Properties)
                {
                    var property = (DataProperty)p;
                    bool numeric;
                    string value = Display(property.Value, out numeric);
                    rows.Add(new PropertyRow(categoryName, property.DisplayName, value, numeric));
                }
            }
            return rows;
        }

        public IEnumerable<ModelItem> FindHavingProperty(string category, string property)
        {
            try
            {
                return Find(category, property);
            }
            catch (Exception ex)
            {
                // Includes a member of our stubs that does not exist in this version: walking the tree still works.
                Logger.Error("nw", "Navisworks search failed, scanning instead: " + ex.GetType().Name + ": " + ex.Message);
                return null;
            }
        }

        // Not inlined, so that a missing API member fails here, inside the caller's try.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private IEnumerable<ModelItem> Find(string category, string property)
        {
            var search = new Search();
            search.Selection.SelectAll();
            // Parsed by name so that no numeric enum value is compiled in from our stubs.
            search.Locations = (SearchLocations)Enum.Parse(typeof(SearchLocations), "DescendantsAndSelf");
            search.SearchConditions.Add(SearchCondition.HasPropertyByDisplayName(category, property));
            return Items((IEnumerable)search.FindAll(_doc, false));
        }

        /// <summary>
        /// The items under one model that have the property. A failing search throws: "not found" would be taken as
        /// "this model has no such parameter".
        /// </summary>
        internal IEnumerable<ModelItem> FindHavingPropertyIn(ModelItem root, string category, string property)
        {
            var search = new Search();
            search.Selection.CopyFrom(new[] { root });
            search.Locations = (SearchLocations)Enum.Parse(typeof(SearchLocations), "DescendantsAndSelf");
            search.SearchConditions.Add(SearchCondition.HasPropertyByDisplayName(category, property));
            return Items((IEnumerable)search.FindAll(_doc, false));
        }

        public int SelectionCount { get { return _doc.CurrentSelection.SelectedItems.Count; } }

        public IEnumerable<ModelItem> Selection { get { return Items((IEnumerable)_doc.CurrentSelection.SelectedItems); } }

        public void Select(IList<ModelItem> items)
        {
            if (items.Count == 0)
            {
                _doc.CurrentSelection.Clear();
                return;
            }
            var collection = new ModelItemCollection();
            foreach (ModelItem item in items) { collection.Add(item); }
            _doc.CurrentSelection.CopyFrom(collection);
        }

        private static IEnumerable<ModelItem> Items(IEnumerable source)
        {
            foreach (object item in source) { yield return (ModelItem)item; }
        }

        /// <summary>The value without the type prefix that VariantData.ToString() adds. Numbers are in the units Navisworks holds.</summary>
        private static string Display(VariantData v, out bool numeric)
        {
            numeric = false;
            if (v == null || v.IsNone) { return ""; }
            if (v.IsDisplayString) { return v.ToDisplayString(); }
            if (v.IsIdentifierString) { return v.ToIdentifierString(); }
            if (v.IsBoolean) { return v.ToBoolean() ? "Yes" : "No"; }
            if (v.IsNamedConstant) { return v.ToNamedConstant().DisplayName; }
            if (v.IsDateTime) { return v.ToDateTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture); }
            numeric = true;
            if (v.IsInt32) { return v.ToInt32().ToString(CultureInfo.InvariantCulture); }
            if (v.IsDouble) { return Number(v.ToDouble()); }
            if (v.IsDoubleLength) { return Number(v.ToDoubleLength()); }
            if (v.IsDoubleArea) { return Number(v.ToDoubleArea()); }
            if (v.IsDoubleVolume) { return Number(v.ToDoubleVolume()); }
            if (v.IsDoubleAngle) { return Number(v.ToDoubleAngle()); }
            numeric = false;
            return v.ToString();
        }

        private static string Number(double d) { return d.ToString("0.##########", CultureInfo.InvariantCulture); }
    }
}
