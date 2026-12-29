using System.Diagnostics;
using Microsoft.Win32;

namespace UltimateLogViewer.Services;

/// <summary>
/// Opens files in Explorer or in the default editor, and adds the app to the
/// "Open with" list for .log files. The registry entry is per user and optional.
/// </summary>
public static class ShellIntegration
{
    private const string ApplicationKeyName = "UltimateLogViewer.exe";
    private const string AppKeyPath = @"Software\Classes\Applications\" + ApplicationKeyName;

    public static bool IsOpenWithRegistered()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(AppKeyPath + @"\SupportedTypes");
            return key?.GetValue(".log") is not null;
        }
        catch
        {
            return false;
        }
    }

    public static void RegisterOpenWith()
    {
        string exePath = Application.ExecutablePath;
        using RegistryKey app = Registry.CurrentUser.CreateSubKey(AppKeyPath);
        app.SetValue("FriendlyAppName", "Ultimate Log Viewer");
        using (RegistryKey icon = app.CreateSubKey("DefaultIcon"))
        {
            icon.SetValue(string.Empty, "\"" + exePath + "\",0");
        }

        using (RegistryKey command = app.CreateSubKey(@"shell\open\command"))
        {
            command.SetValue(string.Empty, "\"" + exePath + "\" \"%1\"");
        }

        using (RegistryKey types = app.CreateSubKey("SupportedTypes"))
        {
            types.SetValue(".log", string.Empty);
        }
    }

    public static void UnregisterOpenWith()
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(AppKeyPath, throwOnMissingSubKey: false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // The entry stays if it cannot be removed. The app keeps working.
        }
    }

    public static bool RevealInExplorer(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
                return true;
            }

            string? folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
            {
                Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
                return true;
            }
        }
        catch
        {
            // If Explorer cannot start, nothing else changes.
        }

        return false;
    }

    public static bool OpenInDefaultEditor(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return false;
            }

            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return true;
        }
        catch
        {
            return false;
        }
    }
}
