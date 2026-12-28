<#
  The class ShapeCallback makes at run time is called by Navisworks through COM. This checks that part without Navisworks,
  on .NET Framework as there: a COM pointer to the interface is asked for and its method is called through the pointer.
  Run with Windows PowerShell 5.1.
#>
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -eq 'Core') { throw 'Run this with Windows PowerShell (powershell.exe).' }
$source = Get-Content (Join-Path $PSScriptRoot '..\src\BIMRadar.Mcp.Navisworks\Pure\ShapeCallback.cs') -Raw
$test = @'
namespace ShapeCheck
{
    using System.Runtime.InteropServices;

    [ComVisible(true), Guid("3b0c2f64-52a5-4c3e-9d0e-4f1f6f0b9a11"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface ICorner { object coord { get; } }

    [ComVisible(true), Guid("3b0c2f64-52a5-4c3e-9d0e-4f1f6f0b9a12"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface IShapes
    {
        void Triangle([MarshalAs(UnmanagedType.Interface)] ICorner a, [MarshalAs(UnmanagedType.Interface)] ICorner b, [MarshalAs(UnmanagedType.Interface)] ICorner c);
        void Line([MarshalAs(UnmanagedType.Interface)] ICorner a, [MarshalAs(UnmanagedType.Interface)] ICorner b);
    }

    [ComVisible(true)]
    public sealed class Corner : ICorner { private readonly float[] _v; public Corner(float x) { _v = new[] { x, x + 1, x + 2 }; } public object coord { get { return _v; } } }

    public static class Check
    {
        public static double Sum;
        public static void Triangle(object a, object b, object c) { foreach (object o in new[] { a, b, c }) { foreach (float f in (System.Array)o) { Sum += f; } } }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int Three(System.IntPtr self, System.IntPtr a, System.IntPtr b, System.IntPtr c);

        public static double Run()
        {
            object made = BIMRadar.Mcp.Navisworks.Pure.ShapeCallback.Create(typeof(IShapes), "Triangle", "coord", typeof(Check).GetMethod("Triangle"));
            System.IntPtr shapes = Marshal.GetComInterfaceForObject(made, typeof(IShapes));
            var corners = new[] { new Corner(1), new Corner(10), new Corner(100) };
            var pointers = System.Array.ConvertAll(corners, c => Marshal.GetComInterfaceForObject(c, typeof(ICorner)));
            // IUnknown and IDispatch take the first seven places of the table.
            System.IntPtr table = Marshal.ReadIntPtr(shapes), method = Marshal.ReadIntPtr(table, 7 * System.IntPtr.Size);
            var call = (Three)Marshal.GetDelegateForFunctionPointer(method, typeof(Three));
            int result = call(shapes, pointers[0], pointers[1], pointers[2]);
            if (result != 0) { Marshal.ThrowExceptionForHR(result); }
            return Sum;
        }
    }
}
'@
Add-Type -TypeDefinition ($source + "`n" + $test) -Language CSharp
$sum = [ShapeCheck.Check]::Run()
if ($sum -ne 342) { throw "The callback was called with other values: $sum" }
'The generated shape callback works through COM.'
