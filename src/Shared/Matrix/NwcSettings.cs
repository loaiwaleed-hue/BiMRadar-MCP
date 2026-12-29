using System;
using System.Collections.Generic;

namespace BIMRadar.Mcp.Shared.Matrix
{
    /// <summary>
    /// How the NWC of one model is exported. The values of a new one are what 'Update Navisworks' always used, so nothing
    /// has to be set. Element ids are not here: they are always written, Show in Revit needs them.
    /// </summary>
    public sealed class NwcSettings
    {
        public bool SharedCoordinates = true;
        public bool ConvertProperties = true;
        public bool DivideByLevel = true;
        public bool RoomGeometry;
        public bool RoomAsAttribute = true;
        public bool Parts;
        public bool Urls = true;
        public bool MissingMaterials = true;
        public bool Lights;
        public bool CadFormats = true;
        /// <summary>all, elements or none.</summary>
        public string Parameters = "all";
        public double Faceting = 1;

        public const double MinFaceting = 0.1, MaxFaceting = 10;

        /// <summary>The arguments of export_nwc.</summary>
        public void Apply(Dictionary<string, object> args)
        {
            args["coordinates"] = SharedCoordinates ? "shared" : "internal";
            args["convert_properties"] = ConvertProperties;
            args["divide_by_level"] = DivideByLevel;
            args["room_geometry"] = RoomGeometry;
            args["room_attribute"] = RoomAsAttribute;
            args["parts"] = Parts;
            args["urls"] = Urls;
            args["missing_materials"] = MissingMaterials;
            args["lights"] = Lights;
            args["cad_formats"] = CadFormats;
            args["parameters"] = Parameters;
            args["faceting_factor"] = Faceting;
        }

        public Dictionary<string, object> ToJson()
        {
            var d = new Dictionary<string, object>();
            Apply(d);
            return d;
        }

        /// <summary>What is missing or damaged keeps its value of a new one.</summary>
        public static NwcSettings FromJson(object json)
        {
            var s = new NwcSettings();
            var d = json as Dictionary<string, object>;
            if (d == null) { return s; }
            Func<string, bool, bool> flag = (key, otherwise) => { object v; return d.TryGetValue(key, out v) && v is bool ? (bool)v : otherwise; };
            Func<string, object> get = key => { object v; return d.TryGetValue(key, out v) ? v : null; };
            s.SharedCoordinates = !"internal".Equals(get("coordinates"));
            s.ConvertProperties = flag("convert_properties", s.ConvertProperties);
            s.DivideByLevel = flag("divide_by_level", s.DivideByLevel);
            s.RoomGeometry = flag("room_geometry", s.RoomGeometry);
            s.RoomAsAttribute = flag("room_attribute", s.RoomAsAttribute);
            s.Parts = flag("parts", s.Parts);
            s.Urls = flag("urls", s.Urls);
            s.MissingMaterials = flag("missing_materials", s.MissingMaterials);
            s.Lights = flag("lights", s.Lights);
            s.CadFormats = flag("cad_formats", s.CadFormats);
            string parameters = get("parameters") as string;
            if (parameters == "all" || parameters == "elements" || parameters == "none") { s.Parameters = parameters; }
            object factor = get("faceting_factor");
            if (factor != null)
            {
                try { s.Faceting = Clamp(Convert.ToDouble(factor, System.Globalization.CultureInfo.InvariantCulture)); }
                catch (Exception) { } // not a number: keeps 1
            }
            return s;
        }

        public static double Clamp(double factor)
        {
            return double.IsNaN(factor) ? 1 : Math.Max(MinFaceting, Math.Min(MaxFaceting, factor));
        }
    }
}
