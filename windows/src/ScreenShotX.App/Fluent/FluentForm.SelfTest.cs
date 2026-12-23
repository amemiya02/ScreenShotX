using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace ScreenShotX.App.Fluent;

internal sealed partial class FluentForm
{
    public void UpdateLayout() => _main.XamlRoot?.Content.UpdateLayout();

    /// <summary>How much of the content is out of sight, or how much room is left over when negative.</summary>
    public double Overflow => ((FrameworkElement)_scroller.Content).ActualHeight - _scroller.ActualHeight;

    public void PressMain() => Press(_main);

    public void PressCancel() => Press(_cancel);

    private static void Press(Button button) =>
        ((IInvokeProvider)new ButtonAutomationPeer(button)
            .GetPattern(PatternInterface.Invoke)).Invoke();
}
