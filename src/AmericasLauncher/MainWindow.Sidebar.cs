using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AmericasLauncher.Services;

namespace AmericasLauncher;

// Collapsible sidebar: the full menu (232 px) or an icon rail (68 px). Only the look changes; every
// nav item, handler and page stays the same. The choice is saved in AppConfig.SidebarCollapsed.
public partial class MainWindow
{
    private const double SidebarExpandedWidth = 232;
    private const double SidebarCollapsedWidth = 68;
    private int _sidebarAnimGeneration;

    private void SidebarToggle_Click(object sender, RoutedEventArgs e)
    {
        _config.SidebarCollapsed = !_config.SidebarCollapsed;
        _configService.Save(_config);
        ApplySidebarState(animate: true);
    }

    private void ApplySidebarState(bool animate)
    {
        int gen = ++_sidebarAnimGeneration;
        bool collapsed = _config.SidebarCollapsed;
        bool doAnimate = animate && SystemParameters.ClientAreaAnimation;
        double target = collapsed ? SidebarCollapsedWidth : SidebarExpandedWidth;

        if (doAnimate)
        {
            var duration = TimeSpan.FromMilliseconds(220);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var anim = new DoubleAnimation(target, duration) { EasingFunction = ease };
            anim.Completed += (_, _) =>
            {
                if (_sidebarAnimGeneration != gen) return;
                SidebarPanel.BeginAnimation(WidthProperty, null);
                SidebarPanel.Width = target;
            };
            SidebarPanel.BeginAnimation(WidthProperty, anim);
            AnimateSidebarContents(collapsed, duration, ease, gen);
        }
        else
        {
            SidebarPanel.BeginAnimation(WidthProperty, null);
            SidebarPanel.Width = target;
            ApplySidebarContentsImmediate(collapsed);
        }

        var tip = collapsed ? "Expand menu" : "Collapse menu";
        SidebarToggleButton.ToolTip = Localizer.T(tip);
        AutomationProperties.SetName(SidebarToggleButton, Localizer.T(tip));
    }

    private void ApplySidebarContentsImmediate(bool collapsed)
    {
        SetImmediateVisible(SidebarBrandLeft, !collapsed);
        SidebarToggleButton.BeginAnimation(MarginProperty, null);
        SidebarToggleButton.HorizontalAlignment = collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        SidebarToggleButton.Margin = new Thickness(0);

        if (collapsed)
        {
            SettingsRailDot.SetBinding(VisibilityProperty, new Binding(nameof(Visibility)) { Source = SettingsUpdateDot });
            SettingsRailDot.BeginAnimation(OpacityProperty, null);
            SettingsRailDot.Opacity = 1;
        }
        else
        {
            SettingsRailDot.BeginAnimation(OpacityProperty, null);
            BindingOperations.ClearBinding(SettingsRailDot, VisibilityProperty);
            SettingsRailDot.Visibility = Visibility.Collapsed;
            SettingsRailDot.Opacity = 1;
        }

        SetHeaderImmediate(NavPlayHeader, NavPlayLabel, NavPlayDivider, collapsed);
        SetHeaderImmediate(NavLibraryHeader, NavLibraryLabel, NavLibraryDivider, collapsed);
        SetHeaderImmediate(NavMoreHeader, NavMoreLabel, NavMoreDivider, collapsed);

        ApplyToolbarImmediate(collapsed);

        foreach (var item in SidebarNavItems())
            SetNavItemState(item, collapsed, animate: false, TimeSpan.Zero, null, _sidebarAnimGeneration);

    }

    private void AnimateSidebarContents(bool collapsed, TimeSpan duration, IEasingFunction ease, int gen)
    {
        var hideSpan = TimeSpan.FromMilliseconds(110);
        var showSpan = TimeSpan.FromMilliseconds(180);
        var showDelay = TimeSpan.FromMilliseconds(40);

        FadeElement(SidebarBrandLeft, !collapsed, collapsed ? hideSpan : showSpan, ease, gen, collapsed ? null : showDelay);
        SidebarToggleButton.HorizontalAlignment = collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        AnimateMargin(SidebarToggleButton, new Thickness(0), duration, ease, gen);

        if (collapsed)
        {
            SettingsRailDot.BeginAnimation(OpacityProperty, null);
            SettingsRailDot.Opacity = 0;
            SettingsRailDot.SetBinding(VisibilityProperty, new Binding(nameof(Visibility)) { Source = SettingsUpdateDot });
            SettingsRailDot.BeginAnimation(OpacityProperty,
                new DoubleAnimation(1, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease, BeginTime = TimeSpan.FromMilliseconds(80) });
        }
        else
        {
            var dotFade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(90)) { EasingFunction = ease };
            dotFade.Completed += (_, _) =>
            {
                if (_sidebarAnimGeneration != gen) return;
                SettingsRailDot.BeginAnimation(OpacityProperty, null);
                BindingOperations.ClearBinding(SettingsRailDot, VisibilityProperty);
                SettingsRailDot.Visibility = Visibility.Collapsed;
                SettingsRailDot.Opacity = 1;
            };
            SettingsRailDot.BeginAnimation(OpacityProperty, dotFade);
        }

        AnimateHeader(NavPlayHeader, NavPlayLabel, NavPlayDivider, collapsed, duration, hideSpan, showSpan, showDelay, ease, gen);
        AnimateHeader(NavLibraryHeader, NavLibraryLabel, NavLibraryDivider, collapsed, duration, hideSpan, showSpan, showDelay, ease, gen);
        AnimateHeader(NavMoreHeader, NavMoreLabel, NavMoreDivider, collapsed, duration, hideSpan, showSpan, showDelay, ease, gen);

        AnimateToolbar(collapsed, duration, ease, gen);

        foreach (var item in SidebarNavItems())
            SetNavItemState(item, collapsed, animate: true, duration, ease, gen);

    }

    private void SetHeaderImmediate(Grid header, UIElement label, UIElement? divider, bool collapsed)
    {
        header.BeginAnimation(HeightProperty, null);
        SetImmediateVisible(label, !collapsed);
        if (divider != null) SetImmediateVisible(divider, collapsed);
        header.Height = collapsed && divider == null ? 0 : double.NaN;
    }

    private void AnimateHeader(Grid header, UIElement label, UIElement? divider, bool collapsed,
        TimeSpan duration, TimeSpan hideSpan, TimeSpan showSpan, TimeSpan showDelay, IEasingFunction ease, int gen)
    {
        double fromH = header.ActualHeight;
        double toH;
        if (collapsed)
        {
            FadeElement(label, false, hideSpan, ease, gen);
            if (divider != null)
            {
                FadeElement(divider, true, TimeSpan.FromMilliseconds(160), ease, gen, TimeSpan.FromMilliseconds(50));
                divider.Measure(new Size(SidebarCollapsedWidth, double.PositiveInfinity));
                toH = divider.DesiredSize.Height;
            }
            else
            {
                toH = 0;
            }
        }
        else
        {
            if (divider != null) FadeElement(divider, false, hideSpan, ease, gen);
            FadeElement(label, true, showSpan, ease, gen, showDelay);
            label.Measure(new Size(SidebarExpandedWidth, double.PositiveInfinity));
            toH = label.DesiredSize.Height;
        }

        header.BeginAnimation(HeightProperty, null);
        header.Height = fromH;
        var hAnim = new DoubleAnimation(fromH, toH, duration) { EasingFunction = ease };
        hAnim.Completed += (_, _) =>
        {
            if (_sidebarAnimGeneration != gen) return;
            header.BeginAnimation(HeightProperty, null);
            header.Height = collapsed && divider == null ? 0 : double.NaN;
        };
        header.BeginAnimation(HeightProperty, hAnim);
    }

    private void ApplyToolbarImmediate(bool collapsed)
    {
        SidebarToolbar.BeginAnimation(HeightProperty, null);
        SidebarToolbar.Height = 36;
        QuitButton.HorizontalAlignment = collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        SetMarginImmediate(QuitButton, new Thickness(0));
    }

    private void AnimateToolbar(bool collapsed, TimeSpan duration, IEasingFunction ease, int gen) =>
        ApplyToolbarImmediate(collapsed);

    private static void SetImmediateVisible(UIElement element, bool visible)
    {
        element.BeginAnimation(OpacityProperty, null);
        element.Opacity = 1;
        element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void SetMarginImmediate(FrameworkElement element, Thickness margin)
    {
        element.BeginAnimation(MarginProperty, null);
        element.Margin = margin;
    }

    private void AnimateMargin(FrameworkElement element, Thickness to, TimeSpan duration, IEasingFunction ease, int gen)
    {
        var from = element.Margin;
        element.BeginAnimation(MarginProperty, null);
        element.Margin = from;
        var anim = new ThicknessAnimation(from, to, duration) { EasingFunction = ease };
        anim.Completed += (_, _) =>
        {
            if (_sidebarAnimGeneration != gen) return;
            element.BeginAnimation(MarginProperty, null);
            element.Margin = to;
        };
        element.BeginAnimation(MarginProperty, anim);
    }

    private void FadeElement(UIElement element, bool show, TimeSpan duration, IEasingFunction ease, int gen, TimeSpan? beginTime = null)
    {
        if (show)
        {
            if (element.Visibility != Visibility.Visible)
            {
                element.BeginAnimation(OpacityProperty, null);
                element.Opacity = 0;
                element.Visibility = Visibility.Visible;
            }
            element.BeginAnimation(OpacityProperty,
                new DoubleAnimation(1, duration) { EasingFunction = ease, BeginTime = beginTime ?? TimeSpan.Zero });
        }
        else
        {
            if (element.Visibility != Visibility.Visible) return;
            var anim = new DoubleAnimation(0, duration) { EasingFunction = ease, BeginTime = beginTime ?? TimeSpan.Zero };
            anim.Completed += (_, _) =>
            {
                if (_sidebarAnimGeneration != gen) return;
                element.Visibility = Visibility.Collapsed;
                element.BeginAnimation(OpacityProperty, null);
                element.Opacity = 1;
            };
            element.BeginAnimation(OpacityProperty, anim);
        }
    }

    // Top to bottom in SidebarContent. Also used for controller navigation.
    private RadioButton[] SidebarNavItems() =>
    [
        LaunchGameNavButton,
        SaveNavButton,
        PortStatusNavButton, SettingsNavButton
    ];

    // Icon items keep their icon (and the Settings update dot); every other child is the label.
    // Launch sub-pages swap their name for a short monogram. The label's text stays the tooltip,
    // bound live so a language change still shows up.
    private readonly Dictionary<ContentControl, object?> _navOriginalTips = new();

    private void SetNavItemState(ContentControl item, bool collapsed, bool animate, TimeSpan duration, IEasingFunction? ease, int gen)
    {
        TextBlock? label = null;
        if (item.Content is Panel row and not Grid)
        {
            item.Tag = collapsed ? "Rail" : null;
            // The first child is the icon and stays pinned; the rest is the label (and badge / update dot).
            for (int i = 1; i < row.Children.Count; i++)
            {
                var child = row.Children[i];
                label ??= child as TextBlock ?? (child as Panel)?.Children.OfType<TextBlock>().FirstOrDefault();
                if (animate && ease != null)
                {
                    var span = collapsed ? TimeSpan.FromMilliseconds(110) : TimeSpan.FromMilliseconds(180);
                    TimeSpan? delay = collapsed ? null : TimeSpan.FromMilliseconds(40);
                    FadeElement(child, !collapsed, span, ease, gen, delay);
                }
                else
                {
                    SetImmediateVisible(child, !collapsed);
                }
            }
        }
        else if (item.Content is Grid sub)
        {
            // The monogram shows in the rail and everything else in the full menu. The name is a TextBlock, or
            // (Larp Based) a row with the name and its "New" badge: that row has to go too, or it sits under the monogram.
            foreach (UIElement child in sub.Children)
            {
                bool mono = child is TextBlock { Tag: "Monogram" };
                if (!mono) label ??= child as TextBlock ?? (child as Panel)?.Children.OfType<TextBlock>().FirstOrDefault();
                bool show = mono == collapsed;
                if (animate && ease != null)
                {
                    var span = show ? TimeSpan.FromMilliseconds(140) : TimeSpan.FromMilliseconds(95);
                    TimeSpan? delay = show ? TimeSpan.FromMilliseconds(65) : null;
                    FadeElement(child, show, span, ease, gen, delay);
                }
                else
                {
                    SetImmediateVisible(child, show);
                }
            }

            AnimateSubNavChrome(item, collapsed, animate, duration, ease, gen);
        }

        if (label == null) return;
        if (collapsed)
        {
            if (!_navOriginalTips.ContainsKey(item)) _navOriginalTips[item] = item.ReadLocalValue(ToolTipProperty);
            var tip = new ToolTip { Placement = System.Windows.Controls.Primitives.PlacementMode.Right };
            tip.SetBinding(ContentControl.ContentProperty, new Binding(nameof(TextBlock.Text)) { Source = label });
            item.ToolTip = tip;
            item.SetBinding(AutomationProperties.NameProperty, new Binding(nameof(TextBlock.Text)) { Source = label });
        }
        else if (_navOriginalTips.Remove(item, out var original))
        {
            if (original == DependencyProperty.UnsetValue) item.ClearValue(ToolTipProperty);
            else item.ToolTip = original;
            BindingOperations.ClearBinding(item, AutomationProperties.NameProperty);
        }
    }

    private void AnimateSubNavChrome(ContentControl item, bool collapsed, bool animate, TimeSpan duration, IEasingFunction? ease, int gen)
    {
        // Guard FindName: collapsed items can have no applied template yet.
        item.ApplyTemplate();
        bool hasTemplateTree = VisualTreeHelper.GetChildrenCount(item) > 0;
        var root = hasTemplateTree ? item.Template?.FindName("Root", item) as Border : null;
        var indicator = hasTemplateTree ? item.Template?.FindName("Indicator", item) as Border : null;

        if (!animate || ease == null || root == null || indicator == null)
        {
            if (root != null)
            {
                root.BeginAnimation(MarginProperty, null);
                root.BeginAnimation(Border.PaddingProperty, null);
            }
            indicator?.BeginAnimation(MarginProperty, null);
            item.Tag = collapsed ? "Rail" : null;
            return;
        }

        var fromRootMargin = root.Margin;
        var fromRootPadding = root.Padding;
        var fromIndMargin = indicator.Margin;
        if (!collapsed) item.Tag = null;

        var toRootMargin = collapsed ? new Thickness(0) : new Thickness(32, 0, 0, 0);
        var toRootPadding = collapsed ? new Thickness(4, 0, 4, 0) : new Thickness(12, 0, 12, 0);
        var toIndMargin = collapsed ? new Thickness(0, 8, 0, 8) : new Thickness(21, 5, 0, 5);

        root.BeginAnimation(MarginProperty, null);
        root.BeginAnimation(Border.PaddingProperty, null);
        indicator.BeginAnimation(MarginProperty, null);

        var rootMarginAnim = new ThicknessAnimation(fromRootMargin, toRootMargin, duration) { EasingFunction = ease };
        rootMarginAnim.Completed += (_, _) =>
        {
            if (_sidebarAnimGeneration != gen) return;
            item.Tag = collapsed ? "Rail" : null;
            root.BeginAnimation(MarginProperty, null);
            root.BeginAnimation(Border.PaddingProperty, null);
            indicator.BeginAnimation(MarginProperty, null);
        };
        root.BeginAnimation(MarginProperty, rootMarginAnim);
        root.BeginAnimation(Border.PaddingProperty, new ThicknessAnimation(fromRootPadding, toRootPadding, duration) { EasingFunction = ease });
        indicator.BeginAnimation(MarginProperty, new ThicknessAnimation(fromIndMargin, toIndMargin, duration) { EasingFunction = ease });
    }
}
