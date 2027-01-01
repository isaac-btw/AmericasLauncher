// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Global mod likes UI:
/// - Adds a thumb-up count badge in the top-right corner of each mod's mini card.
/// - Adds a localized "Like" toggle button at the far right of each mod detail action bar.
/// - Sorts the "All" tab by like count descending (ties keep original order).
/// - Supports liking and unliking with optimistic UI and Cloudflare Workers + D1 sync.
/// </summary>
public partial class MainWindow
{
    private sealed record ModLikeEntry(
        string ModId,
        string ModName,
        RadioButton Pick,
        WrapPanel OriginalGroup,
        int OriginalIndex,
        FrameworkElement Detail,
        TextBlock BadgeText,
        Button LikeButton);

    private readonly List<ModLikeEntry> _modLikeEntries = [];
    private readonly HashSet<string> _modLikeInFlight = new(StringComparer.OrdinalIgnoreCase);
    private WrapPanel? _allModsSortedPanel;
    private bool _modLikesInitialized;
    private bool _modLikesFetching;
    private DateTime _modLikesLastFetchUtc;

    private string EnsureModLikesClientId()
    {
        if (string.IsNullOrWhiteSpace(_config.ModLikesClientId))
        {
            _config.ModLikesClientId = Guid.NewGuid().ToString("N");
            _configService.Save(_config);
        }
        return _config.ModLikesClientId;
    }

    private int GetModLikeCount(string modId) =>
        _config.ModLikeCounts.TryGetValue(modId, out var c) ? Math.Max(0, c) : 0;

    private bool IsModLiked(string modId) =>
        _config.LikedModIds.Contains(modId);

    private void InitializeModLikes()
    {
        if (_modLikesInitialized || ModsListScroll == null || ModGroupTrainers == null) return;
        _modLikesInitialized = true;

        var detailByPick = ModPickDetailMap().ToDictionary(x => x.Pick, x => x.Detail);
        var entries = AllModStatusEntries();

        foreach (var (name, pick, _) in entries)
        {
            if (pick == null) continue;
            if (pick.Parent is not WrapPanel originalWrap) continue;
            if (!detailByPick.TryGetValue(pick, out var detail)) continue;

            var modId = ModLikesService.NormalizeModId(name);
            // Capture the exact XAML index inside the group's WrapPanel so returning from All never reorders cards.
            var actualIndex = originalWrap.Children.IndexOf(pick);

            var badgeText = InjectMiniCardLikeBadge(pick, modId);
            var likeBtn = InjectDetailLikeButton(detail, modId);

            var entry = new ModLikeEntry(modId, name, pick, originalWrap, actualIndex, detail, badgeText, likeBtn);
            _modLikeEntries.Add(entry);
            UpdateModLikeVisual(entry);
        }

        if (ModsListScroll.Content is StackPanel container)
        {
            _allModsSortedPanel = new WrapPanel { ItemWidth = 280, Visibility = Visibility.Collapsed };
            container.Children.Insert(0, _allModsSortedPanel);
        }

        ApplyModGroupLayout(all: ModGroupAllTab?.IsChecked == true);

        if (_config.ModLikesLastFetchUtc is { } savedTs)
            _modLikesLastFetchUtc = savedTs;
    }

    private TextBlock InjectMiniCardLikeBadge(RadioButton pick, string modId)
    {
        var text = new TextBlock
        {
            Text = $"👍 {GetModLikeCount(modId)}",
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeBrushes.Get("Text.Muted"),
        };
        var badge = new Border
        {
            Child = text,
            Background = ThemeBrushes.Get("Surface.Inset"),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(5, 1, 5, 1),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -2, -2, 0),
            IsHitTestVisible = false,
        };

        if (pick.Content is Panel existing)
        {
            var grid = new Grid();
            pick.Content = null;
            grid.Children.Add(existing);
            grid.Children.Add(badge);
            pick.Content = grid;
        }
        return text;
    }

    private Button InjectDetailLikeButton(FrameworkElement detail, string modId)
    {
        var btn = new Button
        {
            Content = Localizer.T("Like"),
            Tag = "\uE8E1", // Segoe MDL2/Fluent Icons ThumbsUp glyph
            Style = (Style)FindResource("CompactDockButton"),
            Margin = new Thickness(12, 2, 0, 2),
            Padding = new Thickness(12, 0, 12, 0),
            ToolTip = Localizer.T("Like"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        btn.Click += (_, _) => _ = ToggleModLikeAsync(modId);

        var actionBar = FindActionWrapPanel(detail);
        if (actionBar != null)
        {
            // Wrap action row in a DockPanel so the Like button sits cleanly at the far right.
            if (actionBar.Parent is StackPanel parentStack)
            {
                var pos = parentStack.Children.IndexOf(actionBar);
                if (pos >= 0)
                {
                    parentStack.Children.RemoveAt(pos);
                    var dock = new DockPanel { LastChildFill = true };
                    DockPanel.SetDock(btn, Dock.Right);
                    dock.Children.Add(btn);
                    dock.Children.Add(actionBar);
                    parentStack.Children.Insert(pos, dock);
                }
            }
            else
            {
                actionBar.Children.Add(btn);
            }
        }
        return btn;
    }

    private static WrapPanel? FindActionWrapPanel(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is WrapPanel wp && wp.Children.OfType<Button>().Any())
                return wp;
            if (child is FrameworkElement fe && FindActionWrapPanel(fe) is { } found)
                return found;
        }
        return null;
    }

    private void UpdateModLikeVisual(ModLikeEntry entry)
    {
        var liked = IsModLiked(entry.ModId);
        var count = GetModLikeCount(entry.ModId);
        entry.BadgeText.Text = $"👍 {count}";
        entry.BadgeText.Foreground = liked ? ThemeBrushes.Get("Accent.Gold") : ThemeBrushes.Get("Text.Muted");
        entry.LikeButton.Content = Localizer.T("Like");
        entry.LikeButton.ToolTip = Localizer.T("Like");
        entry.LikeButton.Tag = "\uE8E1";
        entry.LikeButton.BorderBrush = liked ? ThemeBrushes.Get("Accent.Gold") : ThemeBrushes.Get("Border.Input");
        entry.LikeButton.Background = liked ? ThemeBrushes.Get("Badge.InfoSurface") : Brushes.Transparent;
        entry.LikeButton.Foreground = liked ? ThemeBrushes.Get("Accent.Gold") : ThemeBrushes.Get("Text.Heading");
        entry.LikeButton.IsEnabled = !_modLikeInFlight.Contains(entry.ModId);
    }

    private async Task ToggleModLikeAsync(string modId)
    {
        // Prevent double-click races on the same mod.
        if (!_modLikeInFlight.Add(modId)) return;

        var clientId = EnsureModLikesClientId();
        var previousLiked = IsModLiked(modId);
        var previousCount = GetModLikeCount(modId);
        var nowLiked = !previousLiked;

        if (nowLiked)
        {
            _config.LikedModIds.Add(modId);
            _config.ModLikeCounts[modId] = previousCount + 1;
        }
        else
        {
            _config.LikedModIds.Remove(modId);
            _config.ModLikeCounts[modId] = Math.Max(0, previousCount - 1);
        }
        _configService.Save(_config);

        foreach (var entry in _modLikeEntries.Where(e => e.ModId == modId))
            UpdateModLikeVisual(entry);

        try
        {
            if (ModLikesService.IsConfigured)
            {
                var serverCount = await ModLikesService.SetLikeAsync(modId, clientId, nowLiked);
                if (serverCount.HasValue)
                {
                    _config.ModLikeCounts[modId] = serverCount.Value;
                    _configService.Save(_config);
                }
                else
                {
                    // Revert optimistic change if the server rejected or failed to respond.
                    if (previousLiked) _config.LikedModIds.Add(modId);
                    else _config.LikedModIds.Remove(modId);
                    _config.ModLikeCounts[modId] = previousCount;
                    _configService.Save(_config);
                }
            }
        }
        finally
        {
            _modLikeInFlight.Remove(modId);
            foreach (var entry in _modLikeEntries.Where(e => e.ModId == modId))
                UpdateModLikeVisual(entry);
            // Keep the list stable while clicking; re-sort when the user switches tabs or after server sync.
            if (!ModLikesService.IsConfigured)
                ApplyModGroupLayout(all: ModGroupAllTab?.IsChecked == true);
        }
    }

    private async Task RefreshModLikesFromServerAsync(bool force = false)
    {
        if (_modLikesFetching || !ModLikesService.IsConfigured) return;
        if (!force && (DateTime.UtcNow - _modLikesLastFetchUtc).TotalMinutes < 15) return;
        _modLikesFetching = true;
        try
        {
            var counts = await ModLikesService.FetchAllAsync();
            if (counts == null) return;
            _modLikesLastFetchUtc = DateTime.UtcNow;
            _config.ModLikesLastFetchUtc = _modLikesLastFetchUtc;

            // Replace cached counts with the authoritative server snapshot so stale local test counts clear cleanly.
            var next = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var (id, count) in counts)
                next[id] = Math.Max(0, count);
            _config.ModLikeCounts = next;
            _configService.Save(_config);

            foreach (var entry in _modLikeEntries)
                UpdateModLikeVisual(entry);
            ApplyModGroupLayout(all: ModGroupAllTab?.IsChecked == true);
        }
        finally
        {
            _modLikesFetching = false;
        }
    }

    private void ApplyModGroupLayout(bool all)
    {
        if (!_modLikesInitialized || _allModsSortedPanel == null) return;
        (StackPanel Group, RadioButton Tab)[] groups =
        [
            (ModGroupTrainers, ModGroupTrainersTab),
            (ModGroupPcFixes, ModGroupPcFixesTab),
            (ModGroupPhone, ModGroupPhoneTab),
            (ModGroupFun, ModGroupFunTab),
            (ModGroupMultiplayer, ModGroupMultiplayerTab),
        ];

        var query = (ModSearchBox?.Text ?? "").Trim();
        bool MatchesSearch(ModLikeEntry e) =>
            Models.ModRunnerSupport.Supports(e.Pick.Name, _modRunnerId) && (query.Length == 0 || e.ModName.Contains(query, StringComparison.OrdinalIgnoreCase) || Localizer.T(e.ModName).Contains(query, StringComparison.OrdinalIgnoreCase));

        if (all)
        {
            foreach (var (group, _) in groups)
                group.Visibility = Visibility.Collapsed;

            _allModsSortedPanel.Children.Clear();
            var sorted = _modLikeEntries
                .Select((entry, i) => (Entry: entry, Order: i, Count: GetModLikeCount(entry.ModId)))
                .Where(x => MatchesSearch(x.Entry))
                .OrderByDescending(x => x.Count)
                .ThenBy(x => x.Order)
                .ToList();

            foreach (var item in sorted)
            {
                if (item.Entry.Pick.Parent is Panel p)
                    p.Children.Remove(item.Entry.Pick);
                item.Entry.Pick.Visibility = Visibility.Visible;
                _allModsSortedPanel.Children.Add(item.Entry.Pick);
            }
            _allModsSortedPanel.Visibility = Visibility.Visible;
        }
        else
        {
            _allModsSortedPanel.Visibility = Visibility.Collapsed;
            _allModsSortedPanel.Children.Clear();

            // Return cards to their own group and sort each group by like count descending (ties keep original order).
            foreach (var groupItems in _modLikeEntries.GroupBy(e => e.OriginalGroup))
            {
                var targetGroup = groupItems.Key;
                var sortedGroup = groupItems
                    .Where(MatchesSearch)
                    .OrderByDescending(e => GetModLikeCount(e.ModId))
                    .ThenBy(e => e.OriginalIndex)
                    .ToList();

                targetGroup.Children.Clear();
                foreach (var item in sortedGroup)
                {
                    if (item.Pick.Parent is Panel p && !ReferenceEquals(p, targetGroup))
                        p.Children.Remove(item.Pick);
                    item.Pick.Visibility = Visibility.Visible;
                    targetGroup.Children.Add(item.Pick);
                }
            }

            foreach (var (group, tab) in groups)
                group.Visibility = tab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }

        // Do not show the detail of a hidden or incompatible mod after changing the filter.
        var visible = _modLikeEntries.Where(e => MatchesSearch(e) &&
            (all || e.OriginalGroup.Parent is StackPanel group && group.Visibility == Visibility.Visible)).ToList();
        if (ModRunnerFilterCount != null)
            ModRunnerFilterCount.Text = $"{visible.Count} matching mods";
        if (ModRunnerEmptyText != null)
            ModRunnerEmptyText.Visibility = visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!visible.Any(e => e.Pick.IsChecked == true))
        {
            foreach (var entry in _modLikeEntries)
            {
                entry.Pick.IsChecked = false;
                entry.Detail.Visibility = Visibility.Collapsed;
            }
            if (visible.Count > 0) visible[0].Pick.IsChecked = true;
        }
    }
}
