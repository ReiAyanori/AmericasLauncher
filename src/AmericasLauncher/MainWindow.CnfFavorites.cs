// SPDX-License-Identifier: GPL-2.0-only
using AmericasLauncher.Models;

namespace AmericasLauncher;

public partial class MainWindow
{
    private bool ToggleRunnerFavorite(RunnerCard card)
    {
        card.IsFavorite = !card.IsFavorite;
        SetRunnerFavorite(card.RunnerId, card.IsFavorite);
        return card.IsFavorite;
    }

    private void SetRunnerFavorite(string key, bool favorite)
    {
        _config.FavoriteRunnerIds.RemoveAll(saved => SameId(saved, key));
        if (favorite) _config.FavoriteRunnerIds.Add(key);
        _configService.Save(_config);
    }
}
