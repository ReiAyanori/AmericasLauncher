// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AmericasLauncher.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{
    // The native launcher library owns only presentation. Launching, save-path validation
    // and configuration writes remain in MainWindow.ExternalLaunchers.cs.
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
            var favorite = favorites.Contains(key);
            var isSelected = SameExternalPath(launcher.Folder, _selectedExternalFolder ?? "");
            var tile = new ExternalGameTile(ExternalLauncherName(launcher), ReadLauncherIcon(launcher.LauncherExe), isSelected, favorite)
            {
                DataContext = launcher,
                ToolTip = launcher.LauncherExe,
            };
            if (isSelected) selected = tile;
            tile.Selected += () =>
            {
                _selectedExternalFolder = launcher.Folder;
                foreach (var row in LaunchGameCardList.Children.OfType<ExternalGameTile>())
                    row.SetSelected(row == tile);
                tile.BringIntoView();
                ShowExternalLauncherDetails();
            };
            tile.FavoriteClicked += () =>
            {
                SetRunnerFavorite(key, !favorite);
                RefreshExternalLaunchers();
                LaunchGameCardList.Children.OfType<ExternalGameTile>()
                    .FirstOrDefault(row => SameExternalPath((row.DataContext as ExternalLauncher)?.Folder ?? "", launcher.Folder))
                    ?.FocusSelection();
            };
            LaunchGameCardList.Children.Add(tile);
        }
        ShowExternalLauncherDetails();
        // Favorites reorder the horizontal strip; keep the selected tile on screen.
        if (selected != null)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (selected.IsVisible) selected.BringIntoView();
            }));
    }

    private void ShowExternalLauncherDetails()
    {
        ExternalLauncherDetailContent.Children.Clear();
        ExternalLauncherDetails.ScrollToTop();
        if (SelectedExternalLauncher is not { } launcher)
        {
            ExternalLauncherHeroTitle.Text = Localizer.T("Launch Game");
            ExternalLauncherHeroIcon.Source = null;
            ExternalLauncherHeroIcon.Visibility = Visibility.Collapsed;
            ExternalLauncherHeroFallback.Visibility = Visibility.Visible;
            ExternalLaunchButton.IsEnabled = false;
            ExternalLaunchButton.Visibility = ExternalLauncherFooter.Visibility = Visibility.Collapsed;
            ExternalLauncherDetailContent.Children.Add(LibraryText(Localizer.T("Add a custom runner in Launch Game first."), "Text.Secondary", 16));
            return;
        }

        ExternalLauncherHeroTitle.Text = ExternalLauncherName(launcher);
        var icon = ReadLauncherIcon(launcher.LauncherExe);
        ExternalLauncherHeroIcon.Source = icon;
        ExternalLauncherHeroIcon.Visibility = icon != null ? Visibility.Visible : Visibility.Collapsed;
        ExternalLauncherHeroFallback.Visibility = icon == null ? Visibility.Visible : Visibility.Collapsed;
        ExternalLaunchButton.Visibility = ExternalLauncherFooter.Visibility = Visibility.Visible;
        ExternalLaunchButton.IsEnabled = File.Exists(launcher.LauncherExe);

        var pathPanel = new StackPanel();
        pathPanel.Children.Add(LibraryText(Localizer.T("Launcher files"), "Text.Secondary", 12, FontWeights.SemiBold));
        pathPanel.Children.Add(LibraryPathRow(string.Format(Localizer.T("Launcher: {0}"), launcher.LauncherExe),
            "Choose launcher EXE", () => ChooseExternalExecutable(launcher, game: false)));
        pathPanel.Children.Add(LibraryPathRow(string.Format(Localizer.T("Game EXE: {0}"), launcher.GameExe ?? Localizer.T("Not set")),
            "Choose game EXE", () => ChooseExternalExecutable(launcher, game: true)));
        pathPanel.Children.Add(LibraryPathRow(string.Format(Localizer.T("Saves: {0}"), ExternalLauncherSaves(launcher) ?? Localizer.T("Not found")),
            "Choose saves folder", () => ChooseExternalSaves(launcher)));
        var remove = LibraryAction("Remove", () =>
        {
            if (!CanEditExternalLauncher(launcher)) return;
            if (LocBox.Show("Remove this custom runner?", "Remove", MessageBoxButton.YesNo,
                    MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            ExcludeDiscoveredLauncher(launcher.Folder);
            _config.ExternalLaunchers.Remove(launcher);
            SetRunnerFavorite(ExternalLauncherKey(launcher), false); // also saves the registration list
            RefreshExternalLaunchers();
        });
        remove.Margin = new Thickness(0, 14, 0, 0);
        remove.HorizontalAlignment = HorizontalAlignment.Left;
        pathPanel.Children.Add(remove);
        ExternalLauncherDetailContent.Children.Add(pathPanel);
    }

    private static TextBlock LibraryText(string text, string resource, double size, FontWeight? weight = null)
    {
        var block = new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size,
            FontWeight = weight ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center,
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, resource);
        return block;
    }

    private Border LibraryPathRow(string text, string actionLabel, Action action)
    {
        var grid = new Grid { Margin = new Thickness(0, 9, 0, 9) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var value = LibraryText(text, "Text.Primary", 13);
        value.Margin = new Thickness(0, 0, 18, 0);
        value.ToolTip = text;
        var button = LibraryAction(actionLabel, action);
        Grid.SetColumn(button, 1);
        grid.Children.Add(value);
        grid.Children.Add(button);
        var border = new Border { Child = grid, BorderThickness = new Thickness(0, 0, 0, 1) };
        border.SetResourceReference(Border.BorderBrushProperty, "Border.Divider");
        return border;
    }

    private Button LibraryAction(string label, Action action)
    {
        var button = new Button
        {
            Content = Localizer.T(label), Style = (Style)FindResource("CompactSecondaryButton"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        button.Click += (_, _) => action();
        return button;
    }

    private void LaunchSelectedExternalGame_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedExternalLauncher is { } launcher) OpenExternalLauncher(launcher);
    }

    private void ExternalLibrary_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer scroll || scroll.ScrollableWidth <= 0) return;
        // A regular mouse wheel moves the horizontal game strip; touch and trackpad
        // gestures continue to use the ScrollViewer's native horizontal panning.
        scroll.ScrollToHorizontalOffset(Math.Clamp(scroll.HorizontalOffset - e.Delta * 0.7, 0, scroll.ScrollableWidth));
        e.Handled = true;
    }
}
