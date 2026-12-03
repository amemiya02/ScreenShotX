namespace ScreenShotX.App.Fluent;

/// <summary>
/// The XAML application object: the Fluent control styles, and the type information the XAML
/// compiler generates for them. Created by <see cref="XamlHost"/>; it never runs a message loop.
/// </summary>
public partial class FluentApp : Microsoft.UI.Xaml.Application
{
    // The resources cannot be loaded here: XAML is not running on the thread yet when the
    // application object has to be made.
    public FluentApp() { }

    internal void LoadResources() => InitializeComponent();
}
