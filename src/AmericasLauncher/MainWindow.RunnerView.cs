// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

// Home shortcuts and Quick Play can still route to the built-in runner actions.
// Launch Game uses the same library rail for the user's registered launchers.
public partial class MainWindow
{
    private readonly RunnerSelectionState _selection = new();
    private string? _revealedRunnerId;

    // CNF and LMB have cards without profiles. Use _selection.Current when an action also applies to them.
    private RunnerProfile? SelectedProfile => _selection.Current?.Profile;

    private void SyncRunnerNavigation()
    {
        var launchPage = LaunchGameNavButton.IsChecked == true;
        var configurationPage = LauncherConfigurationNavButton.IsChecked == true;
        ExternalConfigurationView.Visibility = configurationPage ? Visibility.Visible : Visibility.Collapsed;
        if (launchPage || configurationPage)
        {
            _selection.LeaveRunnerPages();
            RunnerView.Visibility = launchPage ? Visibility.Visible : Visibility.Collapsed;
            RunnerRail.Visibility = LaunchGameLibrary.Visibility = ExternalLauncherDetails.Visibility = RunnerView.Visibility;
            RunnerDetails.Visibility = OtherRunnersLibrary.Visibility = OtherRunnersUpdates.Visibility = Visibility.Collapsed;
            if (launchPage) RefreshExternalLaunchers();
            else RefreshExternalConfiguration();
            return;
        }

        if (OtherRunnersNavButton.IsChecked == true)
        {
            // The previously selected row can be another CNF version while a
            // Launch Game installation still owns the shared panel.
            if (_selection.OtherRunnersCard is { } row && !CanRestoreCard(row))
            {
                RestoreOtherRunner(null);
                OtherRunnersBox.SelectedItem = _selection.OtherRunnersCard;
            }
            _selection.ShowOtherRunners();
            SyncPageRunnerStates();
        }
        else
        {
            _selection.LeaveRunnerPages();
            RunnerView.Visibility = Visibility.Collapsed;
        }
    }

    private bool CanRestoreCard(RunnerCard card) => _selection.CanRestoreCard(card, CnfHoldsPage);

    // A hidden runner can still be using the shared controls. Quick Play and
    // command-line launches check for active operations before switching panels.
    private bool RunnerPanelsBusy => _cnfBusy || _cnfRunning || _vodkaMoving || _lmbPanel?.IsBusy == true;

    private bool TryShowRunnerProfile(RunnerProfile profile) =>
        !RunnerPanelsBusy && _runnerRegistry.FindCard(profile.Id) is { } card && TryShowCard(card);

    // Page affects only which list to select and which sidebar button to activate.
    // The caller can start an operation only if its exact card became current.
    private bool TryShowCard(RunnerCard card)
    {
        if (card.Page == RunnerPage.OtherRunners && !_otherRunners.Contains(card)) return false;
        if (card.Cnf is { } variant && CnfHoldsPage && variant != CnfActive) return false;
        if (!card.IsLmb && !HideLmbPanel()) return false;
        if (card.Page == RunnerPage.LaunchGame)
        {
            LaunchGameNavButton.IsChecked = true;
            _selection.ShowLaunchGameCard(card);
        }
        else
        {
            SelectOtherRunner(card);
            OtherRunnersNavButton.IsChecked = true;
        }
        return _selection.Current == card;
    }

    // Home links open the runner's card and trigger its usual checks. Quick Play starts a game.
    private void HomeRunnerChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string runnerId }) return;
        // CNF can block a card change while waiting for input in its console.
        // The pending prompt can belong to a card on either runner page.
        if (CnfHoldsPage) OpenCnfCard(CnfActive);
        if (_runnerRegistry.FindCard(runnerId) is { } card) OpenRunnerCard(card);
    }

    private void OpenRunnerCard(RunnerCard card)
    {
        if (card.IsLmb) { SelectLmbRunner(); return; }
        if (CnfHoldsPage && card.Cnf != CnfActive)
        {
            LocBox.Show("Wait until CNF has finished.", "CNF", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var alreadySelected = _selection.Current == card;
        if (TryShowCard(card)) CheckClickedCard(card, alreadySelected);
    }

    // Selecting a profile already refreshes its version. Dedicated releases
    // and CNF need an explicit check on the first click as well as later ones.
    private void CheckClickedCard(RunnerCard card, bool alreadySelected)
    {
        if (_selection.Current != card || card.IsLmb) return;
        if (card.Cnf is { } variant)
        {
            var now = Environment.TickCount64;
            var repeated = _cnfLastClick.Runner == variant && now - _cnfLastClick.At < DoubleClickMs;
            _cnfLastClick = (variant, now);
            if (alreadySelected && repeated) return;
        }
        else if (!alreadySelected && DedicatedActionsFor(card.Profile) == null) return;

        _ = CheckSelectedRunnerAsync(card);
    }

    private void UpdateRunnerView()
    {
        ++_refreshCounter; // Ignore results still in flight for the previous card.
        if (_selection.Current is not { } card)
        {
            if (LaunchGameNavButton.IsChecked != true) RunnerView.Visibility = Visibility.Collapsed;
            RunnerConsole.BindLog(null);
            return;
        }

        if (LaunchGameNavButton.IsChecked != true && LauncherConfigurationNavButton.IsChecked != true)
        {
            OtherRunnersLibrary.Visibility = OtherRunnersUpdates.Visibility = Visibility.Collapsed;
            LaunchGameLibrary.Visibility = RunnerRail.Visibility = ExternalLauncherDetails.Visibility = Visibility.Collapsed;
            RunnerDetails.Visibility = RunnerView.Visibility = Visibility.Visible;
            Grid.SetColumn(RunnerDetails, 0);
            Grid.SetColumnSpan(RunnerDetails, 3);
        }
        LaunchBannerText.DataContext = card.Profile;

        ShowRunnerActions(card);
        BindRunnerConsole(card);

        if (card.IsLmb) EnsureLmbPanel();
        if (card.Cnf is { } runner) ShowCnfDetails(runner);
        else
        {
            RefreshRunnerCards();
            if (card.Profile is { } profile) ShowProfileDetails(profile);
        }
    }

    private void ShowProfileDetails(RunnerProfile profile)
    {
        if (_revealedRunnerId != profile.Id)
        {
            _revealedRunnerId = profile.Id;
            RevealBannerText(LaunchBannerText);
        }

        LaunchSummary.ScrollToTop();
        if (profile.Supports(RunnerCapability.FirstLaunchNotice)) UpdateVodkaFirstLaunchText(profile);
        UpdateRunnerLegendAndButtons(profile);
        _ = RefreshVersionAsync();
    }

    // The card determines which actions are available. A profile still uses the
    // standard action bar when its process owns a separate window for output.
    private void ShowRunnerActions(RunnerCard card)
    {
        LaunchSummary.Visibility = card.Profile != null ? Visibility.Visible : Visibility.Collapsed;
        Progress.Visibility = LaunchSummary.Visibility;
        CnfSummary.Visibility = card.Cnf != null ? Visibility.Visible : Visibility.Collapsed;
        CnfLmbHost.Visibility = card.IsLmb ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void RevealBannerText(FrameworkElement text)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var shift = new TranslateTransform(0, 10);
        text.RenderTransform = shift;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var time = TimeSpan.FromMilliseconds(220);
        text.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, time) { EasingFunction = ease });
        shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, time) { EasingFunction = ease });
    }

    private void RunnerDetails_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Reserve room for the input and two log lines even with the first-launch notice.
        var maxHeight = Math.Max(0, e.NewSize.Height - 116);
        LaunchSummary.MaxHeight = maxHeight;
        CnfSummary.MaxHeight = maxHeight;
        CnfLmbHost.MaxHeight = maxHeight;
    }
}
