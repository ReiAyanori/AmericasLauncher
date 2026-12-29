// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace AmericasLauncher.Controls;

public partial class ExternalGameTile : UserControl
{
    internal event Action? Selected;
    internal event Action? FavoriteClicked;

    internal ExternalGameTile(string title, ImageSource? icon, bool selected, bool favorite)
    {
        InitializeComponent();
        TitleText.Text = title;
        NativeIcon.Source = icon;
        MissingIcon.Visibility = icon == null ? Visibility.Visible : Visibility.Collapsed;
        SetSelected(selected);
        FavoriteButton.Tag = favorite ? "Favorite" : null;
        FavoriteButton.Content = favorite ? "\uE735" : "\uE734";
        FavoriteButton.ToolTip = favorite ? "Remove from favourites" : "Add to favourites";
        AutomationProperties.SetName(FavoriteButton, favorite ? "Remove from favourites" : "Add to favourites");
        AutomationProperties.SetName(SelectButton, title);
    }

    internal void SetSelected(bool selected) => SelectButton.Tag = selected ? "Selected" : null;
    internal bool FocusSelection() => SelectButton.Focus();

    private void Select_Click(object sender, RoutedEventArgs e) => Selected?.Invoke();

    private void Favorite_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        FavoriteClicked?.Invoke();
    }
}
