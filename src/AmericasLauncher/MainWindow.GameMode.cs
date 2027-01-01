// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace AmericasLauncher;

/// <summary>
/// Reduces launcher CPU, GPU, and RAM usage while a game is actively running
/// (tracked via <see cref="_playRuns"/>). Controlled by Settings -> General ->
/// "Limit usage while playing" (enabled by default).
/// </summary>
public partial class MainWindow
{
    private bool _gameModeLimited;
    private static readonly TimeSpan DetectTickInGame = TimeSpan.FromSeconds(20);

    [DllImport("psapi.dll")]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    private void LimitUsageWhilePlaying_Changed(object sender, RoutedEventArgs e)
    {
        if (LimitUsageWhilePlayingToggle == null || _config == null || _configService == null) return;
        var enabled = LimitUsageWhilePlayingToggle.IsChecked == true;
        if (_config.LimitUsageWhilePlaying == enabled) return;
        _config.LimitUsageWhilePlaying = enabled;
        _configService.Save(_config);
        UpdateGameModeLimit();
    }

    private void UpdateGameModeLimit()
    {
        var shouldLimit = _config.LimitUsageWhilePlaying && _playRuns.Count > 0;
        if (shouldLimit == _gameModeLimited) return;
        _gameModeLimited = shouldLimit;

        // Do not lower the launcher's priority class here: Windows passes BelowNormal on to every game started from it.

        if (_detectTimer != null)
            _detectTimer.Interval = shouldLimit ? DetectTickInGame : DetectTick;

        try
        {
            RenderOptions.ProcessRenderMode = shouldLimit ? RenderMode.SoftwareOnly : RenderMode.Default;
        }
        catch { }

        if (shouldLimit)
            TrimLauncherMemory();
    }

    private void TrimLauncherMemory()
    {
        try
        {
            _mapArchive?.TrimCache();
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
            using var proc = Process.GetCurrentProcess();
            EmptyWorkingSet(proc.Handle);
        }
        catch { }
    }
}
