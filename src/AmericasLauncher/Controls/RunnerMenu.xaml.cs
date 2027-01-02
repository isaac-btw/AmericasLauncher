// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using System.Windows.Controls;

namespace AmericasLauncher.Controls;

/// <summary>The less used actions of a runner. The shared runner card, the CNF card and the LMB card each hold one.</summary>
public partial class RunnerMenu : UserControl
{
    private string? _runnerId;
    private Action? _gameSettings, _runtime, _shortcut;

    public RunnerMenu()
    {
        InitializeComponent();
        // StaysOpen="False" only reacts to the mouse. The keyboard and screen readers can leave the page too.
        IsVisibleChanged += (_, e) => { if (!(bool)e.NewValue) MenuPopup.IsOpen = false; };
    }

    /// <summary>Null hides an entry the runner does not have. Another runner closes the open menu; a refresh does not.</summary>
    internal void SetActions(string runnerId, Action? gameSettings, Action? runtime, Action createShortcut)
    {
        if (_runnerId != runnerId) MenuPopup.IsOpen = false;
        _runnerId = runnerId;
        (_gameSettings, _runtime, _shortcut) = (gameSettings, runtime, createShortcut);
        GameSettingsItem.Visibility = gameSettings == null ? Visibility.Collapsed : Visibility.Visible;
        RuntimeItem.Visibility = runtime == null ? Visibility.Collapsed : Visibility.Visible;
    }

    internal bool RuntimeEnabled { set => RuntimeItem.IsEnabled = value; }

    /// <summary>Why the player should open Runtime, or null. Marks both the menu button and its Runtime entry.</summary>
    internal void SetRuntimeNotice(string? notice)
    {
        AttentionDot.Visibility = notice == null ? Visibility.Collapsed : Visibility.Visible;
        MenuButton.ToolTip = notice ?? "More options";
        RuntimeItem.ToolTip = notice;
        if (notice == null) RuntimeItem.ClearValue(ForegroundProperty);
        else RuntimeItem.SetResourceReference(ForegroundProperty, "Status.AttentionStrong");
    }

    private void Menu_Click(object sender, RoutedEventArgs e) => MenuPopup.IsOpen = true;

    private void Item_Click(object sender, RoutedEventArgs e)
    {
        MenuPopup.IsOpen = false;
        (sender == GameSettingsItem ? _gameSettings : sender == RuntimeItem ? _runtime : _shortcut)?.Invoke();
    }
}
