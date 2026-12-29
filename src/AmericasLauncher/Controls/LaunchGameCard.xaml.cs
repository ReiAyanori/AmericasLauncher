// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace AmericasLauncher.Controls;

public partial class LaunchGameCard : Button
{
    internal event Action? FavoriteClicked;

    internal void SetSelected(bool selected) => Tag = selected ? "Selected" : null;

    internal LaunchGameCard(string title, string description, ImageSource? icon, bool selected, bool favorite)
    {
        InitializeComponent();
        TitleText.Text = title;
        DescriptionText.Text = description;
        AutomationProperties.SetName(this, title);
        SetSelected(selected);
        Star.DataContext = favorite;
        StarGlyph.Text = favorite ? "\uE735" : "\uE734";
        Star.ToolTip = favorite ? "Remove from favourites" : "Add to favourites";
        if (icon != null)
        {
            TileBackground.Background = new ImageBrush(icon) { Stretch = Stretch.Uniform };
            StatusBadge.Visibility = Visibility.Collapsed;
        }
    }

    private void Star_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        FavoriteClicked?.Invoke();
    }
}
