using System;
#if NAVISWORKS
using Logger = BIMRadar.Mcp.Navisworks.Logger; // these two files are also compiled into the Navisworks plugin
#endif
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace BIMRadar.Mcp.Revit.Transport
{
    /// <summary>Restricts a file to the current Windows user (protected DACL, no inherited entries).</summary>
    internal static class UserOnlyAcl
    {
        internal static void RestrictFile(string path)
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    var security = new FileSecurity();
                    security.SetAccessRuleProtection(true, false);
                    security.AddAccessRule(new FileSystemAccessRule(id.User, FileSystemRights.FullControl, AccessControlType.Allow));
                    var info = new FileInfo(path);
#if NETFRAMEWORK
                    info.SetAccessControl(security);
#else
                    FileSystemAclExtensions.SetAccessControl(info, security);
#endif
                }
            }
            catch (Exception ex)
            {
                Logger.Error("-", "Could not restrict ACL of " + path + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>Restricts a directory (and everything created in it) to the current Windows user.</summary>
        internal static void RestrictDirectory(string path)
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    var security = new DirectorySecurity();
                    security.SetAccessRuleProtection(true, false);
                    security.AddAccessRule(new FileSystemAccessRule(id.User, FileSystemRights.FullControl,
                        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                    var info = new DirectoryInfo(path);
#if NETFRAMEWORK
                    info.SetAccessControl(security);
#else
                    FileSystemAclExtensions.SetAccessControl(info, security);
#endif
                }
            }
            catch (Exception ex)
            {
                Logger.Error("-", "Could not restrict ACL of directory " + path + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }
}
