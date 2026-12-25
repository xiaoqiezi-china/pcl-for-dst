using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Globalization.NumberFormatting;
using Windows.UI;
namespace DpclColorPicker;
public sealed class PickerWindow : Window {
    private readonly string _output;
    private readonly ColorPicker _picker;
    public PickerWindow(string[] args) {
        _output = args.Length > 0 ? args[0] : "";
        Color initial = Color.FromArgb(255, 255, 215, 0);
        if (args.Length > 1) {
            var s = args[1].Trim().TrimStart('#');
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
            if (s.Length == 6 && uint.TryParse(s, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var v))
                initial = Color.FromArgb(255, (byte)(v >> 16), (byte)(v >> 8), (byte)v);
            else if (s.Length == 8 && uint.TryParse(s, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out v))
                initial = Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
        }
        Title = "调整高对比度亮色";
        // 固定为适合完整 ColorPicker 的紧凑对话框尺寸，避免使用 WinUI 默认的大窗口。
        AppWindow.Resize(new Windows.Graphics.SizeInt32(540, 760));
        var root = new Grid { Background = new SolidColorBrush(Color.FromArgb(255, 32, 32, 32)), RequestedTheme = ElementTheme.Dark };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _picker = new ColorPicker {
            Color = initial,
            IsAlphaEnabled = false,
            IsAlphaSliderVisible = false,
            IsAlphaTextInputVisible = false,
            IsHexInputVisible = true,
            IsColorChannelTextInputVisible = true,
            IsColorSpectrumVisible = true,
            IsColorSliderVisible = true,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(20, 16, 20, 8)
        };
        Grid.SetRow(_picker, 0);
        root.Children.Add(_picker);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 8, 20, 16) };
        var cancel = new Button { Content = "取消", MinWidth = 88 };
        var ok = new Button { Content = "确定", MinWidth = 88 };
        ok.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        cancel.Click += (_, _) => Close();
        ok.Click += (_, _) => {
            if (!String.IsNullOrEmpty(_output)) {
                var c = _picker.Color;
                System.IO.File.WriteAllText(_output, $"0x{c.R:X2}{c.G:X2}{c.B:X2}");
            }
            Close();
        };
        buttons.Children.Add(cancel); buttons.Children.Add(ok);
        Grid.SetRow(buttons, 1);
        root.Children.Add(buttons);
        Content = root;
        Closed += (_, _) => Application.Current.Exit();
    }
}