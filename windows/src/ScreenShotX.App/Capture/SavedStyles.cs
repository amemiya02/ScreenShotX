namespace ScreenShotX.App.Capture;

/// <summary>
/// The style last used with each annotation tool, shared by the capture screen and pins and kept
/// in a file of the platform's own (spec 02 §2.7).
/// </summary>
internal static class SavedStyles
{
    private static string? _file;

    public static ToolStyles Current { get; private set; } = new();

    /// <summary>Where the styles are kept; setting it reads them. Null keeps them in memory only.</summary>
    public static string? File
    {
        get => _file;
        set
        {
            _file = value;
            Current = new ToolStyles();
            try
            {
                if (value is not null && System.IO.File.Exists(value)) Current = ToolStyles.FromJson(System.IO.File.ReadAllText(value));
            }
            catch (Exception ex)
            {
                Log.Error("The annotation styles could not be read", ex);
            }
        }
    }

    /// <summary>Writes the styles if they changed. Called when a capture ends, not at every turn of the wheel.</summary>
    public static void Save()
    {
        if (!Current.Changed || _file is not { } file) return;
        Current.Changed = false;
        try
        {
            SafeFile.WriteText(file, Current.ToJson());
        }
        catch (Exception ex)
        {
            Log.Error("The annotation styles could not be written", ex);
        }
    }
}
