// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AmericasLauncher.Controls;

public partial class ExternalGameTile : UserControl
{
    internal event Action? Selected;
    private bool _selected, _compact;
    private bool _initialized;

    internal ExternalGameTile(string title, ImageSource? icon, bool selected, bool favorite)
    {
        InitializeComponent();
        TitleText.Text = title;
        SelectButton.ToolTip = title;
        NativeIcon.Source = icon;
        MissingIcon.Visibility = icon == null ? Visibility.Visible : Visibility.Collapsed;
        FavoriteMark.Visibility = favorite ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(SelectButton, title);
        SetSelected(selected);
        _initialized = true;
    }

    internal void SetSelected(bool selected)
    {
        _selected = selected;
        SelectButton.Tag = selected ? "Selected" : null;
        TitleText.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
        Resize(animate: _initialized);
    }

    internal void SetCompact(bool compact)
    {
        if (_compact == compact) return;
        _compact = compact;
        Resize(animate: false);
    }

    private void Resize(bool animate)
    {
        double size = _selected ? (_compact ? 94 : 108) : (_compact ? 68 : 78);
        bool motion = animate && SystemParameters.ClientAreaAnimation && IsVisible && Window.GetWindow(this)?.IsActive == true;
        AnimateSize(this, WidthProperty, size + 4, motion);
        AnimateSize(SelectButton, WidthProperty, size, motion);
        AnimateSize(SelectButton, HeightProperty, size, motion);
    }

    private static void AnimateSize(FrameworkElement item, DependencyProperty property, double target, bool motion)
    {
        var from = (double)item.GetValue(property);
        item.BeginAnimation(property, null);
        item.SetValue(property, target);
        if (motion && !double.IsNaN(from) && Math.Abs(from - target) > 0.1)
            item.BeginAnimation(property, new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(280))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }

    internal bool FocusSelection() => SelectButton.Focus();
    private void Select_Click(object sender, RoutedEventArgs e) => Selected?.Invoke();
}
