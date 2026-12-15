using System;
using System.Globalization;
using Autodesk.Revit.DB;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.Write
{
    /// <summary>
    /// Converts between the tool contract (mm, m2, m3, degrees, plain numbers, text, true/false) and the values Revit stores
    /// (internal units, feet and radians). The AI never has to guess units; anything not covered is refused, not guessed.
    /// </summary>
    internal static class ParameterValues
    {
        /// <summary>Unit the tool contract uses for a spec; null when the spec is not a unit-bearing one or is unsupported.</summary>
        internal static ForgeTypeId ContractUnit(ForgeTypeId spec, out string label, out bool unsupported)
        {
            label = null;
            unsupported = false;
            if (spec == null) { return null; }
            if (spec.Equals(SpecTypeId.Length)) { label = "mm"; return UnitTypeId.Millimeters; }
            if (spec.Equals(SpecTypeId.Area)) { label = "m2"; return UnitTypeId.SquareMeters; }
            if (spec.Equals(SpecTypeId.Volume)) { label = "m3"; return UnitTypeId.CubicMeters; }
            if (spec.Equals(SpecTypeId.Angle)) { label = "degrees"; return UnitTypeId.Degrees; }
            if (UnitUtils.IsMeasurableSpec(spec)) { unsupported = true; }
            return null;
        }

        internal static ForgeTypeId SpecOf(Parameter p)
        {
            try { return p.Definition.GetDataType(); } catch (Exception) { return null; }
        }

        internal static bool IsYesNo(Parameter p)
        {
            ForgeTypeId spec = SpecOf(p);
            return spec != null && spec.Equals(SpecTypeId.Boolean.YesNo);
        }

        /// <summary>The parameter's current value in contract units (for the preview "before").</summary>
        internal static object Read(Parameter p)
        {
            switch (p.StorageType)
            {
                case StorageType.String:
                    return p.AsString() ?? "";
                case StorageType.Integer:
                    return IsYesNo(p) ? (object)(p.AsInteger() != 0) : (object)(long)p.AsInteger();
                case StorageType.Double:
                {
                    string label; bool unsupported;
                    ForgeTypeId unit = ContractUnit(SpecOf(p), out label, out unsupported);
                    double v = p.AsDouble();
                    return Math.Round(unit != null ? UnitUtils.ConvertFromInternalUnits(v, unit) : v, 6);
                }
                default:
                    return null;
            }
        }

        /// <summary>
        /// Checks the requested value against the parameter and returns what to pass to Parameter.Set (internal units).
        /// Throws ArgumentException with a clear message when it cannot be used.
        /// </summary>
        internal static object ToStorage(Parameter p, object value, out object shownAfter, out bool unchanged)
        {
            unchanged = false;
            switch (p.StorageType)
            {
                case StorageType.String:
                {
                    if (!(value is string))
                    {
                        throw new ArgumentException("'" + p.Definition.Name + "' is a text parameter: give the value as a string.");
                    }
                    string s = (string)value;
                    shownAfter = s;
                    unchanged = string.Equals(p.AsString() ?? "", s, StringComparison.Ordinal);
                    return s;
                }
                case StorageType.Integer:
                {
                    int n;
                    if (IsYesNo(p))
                    {
                        if (value is bool) { n = (bool)value ? 1 : 0; }
                        else if (value is long && ((long)value == 0 || (long)value == 1)) { n = (int)(long)value; }
                        else { throw new ArgumentException("'" + p.Definition.Name + "' is a Yes/No parameter: use true or false."); }
                        shownAfter = n != 0;
                    }
                    else
                    {
                        if (!(value is long) || (long)value > int.MaxValue || (long)value < int.MinValue)
                        {
                            throw new ArgumentException("'" + p.Definition.Name + "' is a whole-number parameter: give an integer.");
                        }
                        n = (int)(long)value;
                        shownAfter = (long)n;
                    }
                    unchanged = p.AsInteger() == n;
                    return n;
                }
                case StorageType.Double:
                {
                    double d;
                    if (value is long) { d = (long)value; }
                    else if (value is double) { d = (double)value; }
                    else { throw new ArgumentException("'" + p.Definition.Name + "' is a number parameter: give a number."); }
                    if (double.IsNaN(d) || double.IsInfinity(d)) { throw new ArgumentException("The value is not a finite number."); }

                    string label; bool unsupported;
                    ForgeTypeId spec = SpecOf(p);
                    ForgeTypeId unit = ContractUnit(spec, out label, out unsupported);
                    if (unsupported)
                    {
                        throw new ArgumentException("'" + p.Definition.Name + "' uses a unit type this tool does not support yet (" + spec.TypeId
                            + "). Supported: lengths in mm, areas in m2, volumes in m3, angles in degrees, plain numbers.");
                    }
                    double internalValue = unit != null ? UnitUtils.ConvertToInternalUnits(d, unit) : d;
                    shownAfter = Math.Round(d, 6);
                    unchanged = Math.Abs(p.AsDouble() - internalValue) < 1e-9;
                    return internalValue;
                }
                default:
                    throw new ArgumentException("'" + p.Definition.Name + "' stores " + p.StorageType
                        + " values (such as element references); this tool cannot set that kind of parameter yet.");
            }
        }

        /// <summary>Calls the matching Parameter.Set overload.</summary>
        internal static bool Set(Parameter p, object storageValue)
        {
            if (storageValue is string) { return p.Set((string)storageValue); }
            if (storageValue is int) { return p.Set((int)storageValue); }
            return p.Set((double)storageValue);
        }

        internal static string Unit(Parameter p)
        {
            if (p.StorageType != StorageType.Double) { return null; }
            string label; bool unsupported;
            ContractUnit(SpecOf(p), out label, out unsupported);
            return label;
        }

        internal static string Describe(object v)
        {
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }
    }
}
