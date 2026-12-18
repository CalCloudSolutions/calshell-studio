using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Xml.Linq;

namespace CalShell.App.Services;

internal static class WindowsElevation
{
    public const string AdministratorWindowArgument = "--administrator-window";
    private const int AppModelErrorNoPackage = 15700;
    private const int ErrorInsufficientBuffer = 122;

    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    internal static string GetCalShellPath()
    {
        var executable = Environment.ProcessPath;
        if (executable is null || !Path.IsPathFullyQualified(executable)
            || !string.Equals(Path.GetFileName(executable), "CalShell.exe", StringComparison.OrdinalIgnoreCase)
            || !File.Exists(executable))
            throw new InvalidOperationException("Start CalShell.exe directly to use this option.");
        return executable;
    }

    public static Process OpenAdministratorWindow()
    {
        uint length = 0;
        var result = GetCurrentPackageFullName(ref length, IntPtr.Zero);
        if (result != AppModelErrorNoPackage)
        {
            if (result != ErrorInsufficientBuffer) throw new Win32Exception(result);
            if (!PackageAllowsElevation())
                throw new NotSupportedException("This package uses standard permissions. Open the portable edition to use an administrator window.");
        }

        var executable = GetCalShellPath();

        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Path.GetDirectoryName(executable)!
        };
        // Start with an empty workspace. In particular, never pass script text or trust across elevation.
        start.ArgumentList.Add(AdministratorWindowArgument);
        return Process.Start(start) ?? throw new InvalidOperationException("Windows did not return a process for the administrator window.");
    }

    private static bool PackageAllowsElevation()
    {
        XNamespace foundation = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
        XNamespace restricted = "http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities";
        var manifest = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "AppxManifest.xml"));
        return manifest.Root?.Element(foundation + "Capabilities")?.Elements(restricted + "Capability")
            .Any(capability => (string?)capability.Attribute("Name") == "allowElevation") == true;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, IntPtr packageFullName);
}
