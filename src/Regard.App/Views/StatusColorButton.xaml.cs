using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Regard.App.Helpers;
using Regard.App.ViewModels;

namespace Regard.App.Views;

/// <summary>
/// Picks the color of a status without typing a hex code: swatch button, color picker and preset colors in a flyout.
/// <see cref="Hex"/> is the <c>#RRGGBB</c> value (two-way); a warning shows when black or white text on the color has less than 4.5:1.
/// </summary>
public sealed partial class StatusColorButton : UserControl
{
    public static readonly DependencyProperty HexProperty =
        DependencyProperty.Register(nameof(Hex), typeof(string), typeof(StatusColorButton),
            new PropertyMetadata("#546E7A", (d, e) => ((StatusColorButton)d).OnHexChanged((string?)e.NewValue)));

    private bool _syncing;

    public StatusColorButton()
    {
        InitializeComponent();
        var name = L10n.Get("Status.PickColor");
        AutomationProperties.SetName(PickButton, name);
        ToolTipService.SetToolTip(PickButton, name);
        foreach (var hex in StatusColors.Presets)
        {
            var preset = hex;
            var button = new Button
            {
                Width = 26, Height = 26, Padding = new Thickness(0), CornerRadius = new CornerRadius(4),
                Background = StatusBadge.Fill(preset), BorderBrush = (Brush)Application.Current.Resources["ControlStrokeColorDefaultBrush"],
            };
            AutomationProperties.SetName(button, preset);
            ToolTipService.SetToolTip(button, preset);
            button.Click += (_, _) => Hex = preset;
            PresetGrid.Children.Add(button);
        }
        OnHexChanged(Hex);
    }

    public string Hex
    {
        get => (string)GetValue(HexProperty);
        set => SetValue(HexProperty, value);
    }

    private void OnHexChanged(string? hex)
    {
        Swatch.Background = StatusBadge.Fill(hex);
        var warning = StatusColors.Warning(hex);
        WarningText.Text = warning;
        WarningText.Visibility = Ui.Show(warning.Length > 0);
        if (_syncing) return;
        _syncing = true;
        try { Picker.Color = Ui.ParseColor(hex); }
        finally { _syncing = false; }
    }

    private void Flyout_Opening(object? sender, object e)
    {
        _syncing = true;
        try { Picker.Color = Ui.ParseColor(Hex); }
        finally { _syncing = false; }
    }

    private void Picker_ColorChanged(ColorPicker sender, ColorChangedEventArgs args)
    {
        if (_syncing) return;
        var c = args.NewColor;
        _syncing = true;
        try { Hex = ContrastMath.ToHex(c.R, c.G, c.B); }
        finally { _syncing = false; }
    }
}
