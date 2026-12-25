using Microsoft.UI.Xaml;
namespace DpclColorPicker;
public partial class App : Application {
    private readonly string[] _args;
    public App(string[] args) { _args = args; InitializeComponent(); }
    protected override void OnLaunched(LaunchActivatedEventArgs args) {
        var w = new PickerWindow(_args); w.Activate();
    }
}