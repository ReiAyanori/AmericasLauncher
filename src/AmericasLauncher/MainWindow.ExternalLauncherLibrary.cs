// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AmericasLauncher.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{
    // This file owns view presentation exclusively. Path selection, launch preflight,
    // save protection, registration and favorites still use the existing handlers.
    private ImageSource? _consoleWallpaper;
    private Grid? _consoleActiveLayer;
    private string? _consoleAccentKey, _consoleTitleKey;
    private int _consoleBackdropGeneration;
    private bool _consoleChromeActive;
    private readonly Dictionary<string, object> _consoleSidebarPrevious = new();
    private readonly HashSet<string> _consoleSidebarAdded = new();

    private static SolidColorBrush ConsoleBrush(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    private void ApplyConsoleChrome(bool enabled)
    {
        if (_consoleChromeActive == enabled) return;
        _consoleChromeActive = enabled;
        ConsoleBackdrop.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        SidebarBackdrop.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        NavPlayHeader.Visibility = NavLibraryHeader.Visibility = NavMoreHeader.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        if (enabled)
        {
            SidebarPanel.Background = ConsoleBrush("#73202A3B");
            SidebarPanel.BorderBrush = ConsoleBrush("#35FFFFFF");
            SidebarPanel.BorderThickness = new Thickness(1);
            SidebarPanel.CornerRadius = new CornerRadius(18);
            SidebarPanel.Margin = new Thickness(12, 14, 0, 14);
            foreach (var pair in new Dictionary<string,string> {
                ["Text.Heading"]="#FFFFFF", ["Text.Primary"]="#F6F8FF", ["Text.Secondary"]="#D4DFED",
                ["Text.Body"]="#E5EBF5", ["Text.Tertiary"]="#BAC7DB", ["Nav.Checked"]="#38FFFFFF",
                ["Nav.Hover"]="#20FFFFFF", ["Border.Divider"]="#00FFFFFF", ["Border.Subtle"]="#24FFFFFF",
                ["Accent.Light"]="#EBF3FF", ["Focus.Brush"]="#FFFFFF", ["Surface.Input"]="#30203249"
            })
            {
                if (SidebarPanel.Resources.Contains(pair.Key)) _consoleSidebarPrevious[pair.Key] = SidebarPanel.Resources[pair.Key];
                else _consoleSidebarAdded.Add(pair.Key);
                SidebarPanel.Resources[pair.Key] = ConsoleBrush(pair.Value);
            }
            _glowTimer?.Stop();
            if (_consoleWallpaper == null)
            {
                try
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri("pack://application:,,,/assets/background.jpg", UriKind.Absolute);
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    _consoleWallpaper = bitmap;
                }
                catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException)
                { /* Keep the neutral cinematic canvas if the bundled art is unavailable. */ }
            }
            ConsoleWallpaperA.Source = ConsoleWallpaperB.Source = _consoleWallpaper;
        }
        else
        {
            CloseExternalConfiguration(restoreFocus:false);
            SidebarPanel.Background = Brushes.Transparent;
            SidebarPanel.SetResourceReference(Border.BorderBrushProperty, "Border.Subtle");
            SidebarPanel.BorderThickness = new Thickness(0,0,1,0);
            SidebarPanel.CornerRadius = new CornerRadius(0);
            SidebarPanel.Margin = new Thickness(0);
            foreach (var key in _consoleSidebarAdded) SidebarPanel.Resources.Remove(key);
            foreach (var pair in _consoleSidebarPrevious) SidebarPanel.Resources[pair.Key] = pair.Value;
            _consoleSidebarAdded.Clear(); _consoleSidebarPrevious.Clear();
            if (IsActive) _glowTimer?.Start();
        }
    }

    private void RefreshExternalLaunchers()
    {
        LaunchGameCardList.Children.Clear();
        var favorites = new HashSet<string>(_config.FavoriteRunnerIds, StringComparer.OrdinalIgnoreCase);
        var launchers = _config.ExternalLaunchers.OrderByDescending(launcher => favorites.Contains(ExternalLauncherKey(launcher))).ToList();
        _selectedExternalFolder = (SelectedExternalLauncher ?? launchers.FirstOrDefault())?.Folder;
        ExternalGameTile? selected = null;
        foreach (var launcher in launchers)
        {
            var key = ExternalLauncherKey(launcher);
            var isSelected = SameExternalPath(launcher.Folder, _selectedExternalFolder ?? "");
            var tile = new ExternalGameTile(ExternalLauncherName(launcher), ReadLauncherIcon(launcher.LauncherExe),
                isSelected, favorites.Contains(key)) { DataContext = launcher };
            tile.SetCompact(ExternalLibraryView.ActualWidth < 700);
            if (isSelected) selected = tile;
            tile.Selected += () =>
            {
                _selectedExternalFolder = launcher.Folder;
                foreach (var row in LaunchGameCardList.Children.OfType<ExternalGameTile>()) row.SetSelected(row == tile);
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(tile.BringIntoView));
                ShowExternalLauncherDetails();
            };
            LaunchGameCardList.Children.Add(tile);
        }
        var add = new Button {
            Content = "+", FontSize=32, FontWeight=FontWeights.Light, Width=76, Height=76,
            Margin=new Thickness(0,0,12,0), VerticalAlignment=VerticalAlignment.Top,
            Style=(Style)FindResource("ConsoleGlassButton"), ToolTip=Localizer.T("Add Custom Runner")
        };
        AutomationProperties.SetName(add, Localizer.T("Add Custom Runner"));
        add.Click += AddExternalLauncher_Click;
        LaunchGameCardList.Children.Add(add);
        ShowExternalLauncherDetails();
        if (selected != null)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => { if (selected.IsVisible) selected.BringIntoView(); }));
    }

    private void ShowExternalLauncherDetails()
    {
        var launcher = SelectedExternalLauncher;
        var key = launcher?.Folder ?? "";
        bool changed = !string.Equals(key, _consoleTitleKey, StringComparison.OrdinalIgnoreCase);
        _consoleTitleKey = key;
        ExternalLauncherHeroTitle.Text = launcher == null ? Localizer.T("Launch Game") : ExternalLauncherName(launcher);
        ExternalLauncherFooter.Visibility = launcher == null ? Visibility.Collapsed : Visibility.Visible;
        var ready = launcher != null && File.Exists(launcher.LauncherExe);
        ExternalLaunchButton.IsEnabled = ready;
        ExternalLauncherStatusDot.Fill = ConsoleBrush(launcher == null ? "#ADC1DE" : ready ? "#76E2A9" : "#FFB07E");
        ExternalLauncherStatus.Text = Localizer.T(launcher == null ? "Add a custom runner in Launch Game first." :
            ready ? "Native launcher available" : "Launcher executable not found");
        ExternalGameStatus.Text = launcher == null ? "" : Localizer.T(
            !string.IsNullOrWhiteSpace(launcher.GameExe) && File.Exists(launcher.GameExe) ? "Game executable detected" : "Game executable not configured");
        if (changed && ConsoleMotion())
        {
            ExternalLauncherHero.BeginAnimation(OpacityProperty, new DoubleAnimation(0.55, 1, TimeSpan.FromMilliseconds(240))
                { EasingFunction=new CubicEase { EasingMode=EasingMode.EaseOut }, FillBehavior=FillBehavior.Stop });
            ExternalHeroShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(9, 0, TimeSpan.FromMilliseconds(240))
                { EasingFunction=new CubicEase { EasingMode=EasingMode.EaseOut }, FillBehavior=FillBehavior.Stop });
        }
        ChangeConsoleBackground(launcher);
        if (ExternalConfigurationOverlay.Visibility == Visibility.Visible) BuildExternalConfiguration();
    }

    private bool ConsoleMotion() => SystemParameters.ClientAreaAnimation && IsActive && WindowState != WindowState.Minimized;

    private void ChangeConsoleBackground(ExternalLauncher? launcher)
    {
        var name = launcher == null ? "" : ExternalLauncherName(launcher).ToLowerInvariant();
        var tint = name.Contains("continued") ? "#B35EA0" : name.Contains("vodka") ? "#F49857" :
            name.Contains("tequila") ? "#4E6AB8" : "#795D9E";
        if (_consoleAccentKey == tint && _consoleActiveLayer != null) return;
        _consoleAccentKey = tint;
        var next = _consoleActiveLayer == ConsoleBackdropA ? ConsoleBackdropB : ConsoleBackdropA;
        var previous = _consoleActiveLayer;
        (next == ConsoleBackdropA ? ConsoleTintA : ConsoleTintB).Background = ConsoleBrush(tint);
        int generation = ++_consoleBackdropGeneration;
        // Keep the previous layer opaque under the new one while opacity crossfades.
        if (previous != null) {
            previous.BeginAnimation(OpacityProperty, null);
            previous.Opacity = 1;
            Panel.SetZIndex(previous, 0);
        }
        Panel.SetZIndex(next, 1);
        next.BeginAnimation(OpacityProperty, null);
        next.Opacity = 1;
        _consoleActiveLayer = next;
        if (previous == null || !ConsoleMotion())
        {
            if (previous != null) previous.Opacity = 0;
            return;
        }
        var animation = new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(500))
            { EasingFunction=new SineEase { EasingMode=EasingMode.EaseInOut }, FillBehavior=FillBehavior.Stop };
        animation.Completed += (_,_) => { if (_consoleBackdropGeneration == generation) previous.Opacity = 0; };
        next.BeginAnimation(OpacityProperty, animation);
    }

    private void ExternalLibrary_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (ExternalLauncherHeroTitle == null || LaunchGameCardList == null || ExternalLaunchButton == null) return;
        var width = e.NewSize.Width;
        ExternalLauncherHeroTitle.FontSize = Math.Clamp(width / 15.0, 38, 64);
        foreach (var tile in LaunchGameCardList.Children.OfType<ExternalGameTile>()) tile.SetCompact(width < 700);
        ExternalLaunchButton.Width = width < 600 ? 184 : 224;
    }

    private void ExternalMore_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedExternalLauncher is not { } launcher) return;
        var menu = new ContextMenu { Background=ConsoleBrush("#F0212634"), Foreground=Brushes.White,
            BorderBrush=ConsoleBrush("#55FFFFFF"), BorderThickness=new Thickness(1), Padding=new Thickness(6),
            PlacementTarget=ExternalMoreButton, Placement=PlacementMode.Top, StaysOpen=false };
        void Entry(string caption, Action action)
        {
            var item = new MenuItem { Header=Localizer.T(caption), Foreground=Brushes.White, Padding=new Thickness(12,9,22,9) };
            item.Click += (_,_) => action();
            menu.Items.Add(item);
        }
        Entry("Runner configuration", OpenExternalConfiguration);
        Entry("Choose launcher EXE", () => ChooseExternalExecutable(launcher, game:false));
        Entry("Choose game EXE", () => ChooseExternalExecutable(launcher, game:true));
        Entry("Choose saves folder", () => ChooseExternalSaves(launcher));
        var key = ExternalLauncherKey(launcher);
        var favorite = _config.FavoriteRunnerIds.Any(saved => string.Equals(saved,key,StringComparison.OrdinalIgnoreCase));
        Entry(favorite ? "Remove from favourites" : "Add to favourites", () => { SetRunnerFavorite(key,!favorite); RefreshExternalLaunchers(); });
        menu.Items.Add(new Separator());
        Entry("Remove", () => RemoveExternalLauncher(launcher));
        ExternalMoreButton.ContextMenu = menu;
        menu.IsOpen = true;
    }

    private void RemoveExternalLauncher(ExternalLauncher launcher)
    {
        if (!CanEditExternalLauncher(launcher)) return;
        if (LocBox.Show("Remove this custom runner?", "Remove", MessageBoxButton.YesNo,
            MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        ExcludeDiscoveredLauncher(launcher.Folder);
        _config.ExternalLaunchers.Remove(launcher);
        SetRunnerFavorite(ExternalLauncherKey(launcher),false);
        CloseExternalConfiguration(restoreFocus:false);
        RefreshExternalLaunchers();
    }

    private void OpenExternalConfiguration()
    {
        if (SelectedExternalLauncher == null) return;
        BuildExternalConfiguration();
        ExternalConfigurationOverlay.Visibility = Visibility.Visible;
        if (ConsoleMotion())
            ExternalConfigurationPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0.6,1,TimeSpan.FromMilliseconds(220))
                { EasingFunction=new CubicEase { EasingMode=EasingMode.EaseOut }, FillBehavior=FillBehavior.Stop });
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => ExternalConfigCloseButton.Focus()));
    }

    private void BuildExternalConfiguration()
    {
        ExternalConfigRows.Children.Clear();
        if (SelectedExternalLauncher is not { } launcher) return;
        ExternalConfigTitle.Text = ExternalLauncherName(launcher);
        ExternalConfigIcon.Source = ReadLauncherIcon(launcher.LauncherExe);
        AddConfigRow("Launcher EXE", launcher.LauncherExe, "Choose launcher EXE", () => ChooseExternalExecutable(launcher,game:false));
        AddConfigRow("Game EXE", launcher.GameExe ?? Localizer.T("Not set"), "Choose game EXE", () => ChooseExternalExecutable(launcher,game:true));
        AddConfigRow("Saves", ExternalLauncherSaves(launcher) ?? Localizer.T("Not found"), "Choose saves folder", () => ChooseExternalSaves(launcher));
    }

    private void AddConfigRow(string title, string path, string actionLabel, Action action)
    {
        var row = new Grid { Margin=new Thickness(0,10,0,10) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(1,GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
        var info = new StackPanel { Margin=new Thickness(0,0,16,0), VerticalAlignment=VerticalAlignment.Center };
        info.Children.Add(new TextBlock { Text=Localizer.T(title), FontSize=14, FontWeight=FontWeights.SemiBold, Foreground=Brushes.White });
        info.Children.Add(new TextBlock { Text=path, FontSize=12, Foreground=ConsoleBrush("#B9C8D9"), TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,5,0,0), ToolTip=path });
        var button = new Button { Content=Localizer.T(actionLabel), Style=(Style)FindResource("ConsoleGlassButton"), MinHeight=44,
            VerticalAlignment=VerticalAlignment.Center, FontSize=13, Padding=new Thickness(14,0,14,0) };
        button.Click += (_,_) => action();
        Grid.SetColumn(button,1); row.Children.Add(info); row.Children.Add(button);
        ExternalConfigRows.Children.Add(row);
        ExternalConfigRows.Children.Add(new Border { Height=1, Background=ConsoleBrush("#17FFFFFF") });
    }

    private void CloseExternalConfiguration(bool restoreFocus=true)
    {
        if (ExternalConfigurationOverlay.Visibility != Visibility.Visible) return;
        ExternalConfigurationOverlay.Visibility = Visibility.Collapsed;
        ExternalConfigRows.Children.Clear();
        if (restoreFocus && ExternalMoreButton.IsVisible) ExternalMoreButton.Focus();
    }

    private void ExternalConfiguration_CloseClick(object sender, RoutedEventArgs e) => CloseExternalConfiguration();
    private void ExternalConfiguration_BackdropClick(object sender, MouseButtonEventArgs e) => CloseExternalConfiguration();
    private void ExternalConfiguration_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled=true; CloseExternalConfiguration(); }
    }

    private void LaunchSelectedExternalGame_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedExternalLauncher is { } launcher) OpenExternalLauncher(launcher);
    }

    private void ExternalLibrary_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer scroll || scroll.ScrollableWidth <= 0) return;
        scroll.ScrollToHorizontalOffset(Math.Clamp(scroll.HorizontalOffset - e.Delta * 0.7,0,scroll.ScrollableWidth));
        e.Handled=true;
    }
}
