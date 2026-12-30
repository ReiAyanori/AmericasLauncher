// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Services;

namespace AmericasLauncher.Controls;

/// <summary>Displays the already ranked PortWatch race on a common percentage axis.</summary>
public partial class PortRaceChart : UserControl
{
    public PortRaceChart() => InitializeComponent();

    public void SetEntries(IReadOnlyList<RaceEntry> entries) => Entries.ItemsSource = entries;

    private void OpenPortWatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string url } && url.StartsWith(PortStatusService.ReportUrlPrefix, StringComparison.Ordinal))
            ExternalLink.Open(url);
    }
}
