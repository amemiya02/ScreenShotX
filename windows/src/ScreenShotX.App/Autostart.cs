using Microsoft.Win32;

namespace ScreenShotX.App;

/// <summary>
/// Starting with Windows (spec 05 §5.1). The state lives where Windows keeps it, in the current
/// user's Run key, not in the settings file: it belongs to this machine and this copy of the program.
/// </summary>
internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private static string Command => $"\"{Environment.ProcessPath}\"";

    /// <summary>True if this copy of the program is the one started at sign-in.</summary>
    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(Strings.AppName) is string value && string.Equals(value, Command, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                Log.Error("The autostart entry could not be read", ex);
                return false;
            }
        }
    }

    public static bool Set(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue(Strings.AppName, Command);
            else key.DeleteValue(Strings.AppName, throwOnMissingValue: false);
            Log.Info(enabled ? "Starting with Windows: on" : "Starting with Windows: off");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("The autostart entry could not be changed", ex);
            return false;
        }
    }
}
