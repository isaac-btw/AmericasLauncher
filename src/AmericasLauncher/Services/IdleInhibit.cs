// SPDX-License-Identifier: GPL-2.0-only
#if AVALONIA
using Tmds.DBus.Protocol;

namespace AmericasLauncher.Services;

/// <summary>
/// Linux: keeps the screen from dimming, blanking or locking while a game runs (Steam does this for its games,
/// umu-run does not). Through the desktop portal, else org.freedesktop.ScreenSaver; both end with the connection.
/// </summary>
public static class IdleInhibit
{
    /// <summary>Held until disposed. Null if no desktop service answered.</summary>
    public static async Task<IDisposable?> HoldAsync(string reason)
    {
        if (DBusAddress.Session is not { } address) return null;
        var bus = new DBusConnection(address);
        try
        {
            await bus.ConnectAsync();
            try { await bus.CallMethodAsync(Portal(bus, reason)); }
            catch (DBusErrorReplyException) { await bus.CallMethodAsync(ScreenSaver(bus, reason)); }
            return bus;
        }
        catch (Exception)
        {
            bus.Dispose();
            return null;
        }
    }

    private static MessageBuffer Portal(DBusConnection bus, string reason)
    {
        using var w = bus.GetMessageWriter();
        w.WriteMethodCallHeader("org.freedesktop.portal.Desktop", "/org/freedesktop/portal/desktop", "org.freedesktop.portal.Inhibit", "Inhibit", "sua{sv}", MessageFlags.None);
        w.WriteString("");
        w.WriteUInt32(8);   // idle
        var options = w.WriteDictionaryStart();
        w.WriteDictionaryEntryStart();
        w.WriteString("reason");
        w.WriteVariantString(reason);
        w.WriteDictionaryEnd(options);
        return w.CreateMessage();
    }

    private static MessageBuffer ScreenSaver(DBusConnection bus, string reason)
    {
        using var w = bus.GetMessageWriter();
        w.WriteMethodCallHeader("org.freedesktop.ScreenSaver", "/org/freedesktop/ScreenSaver", "org.freedesktop.ScreenSaver", "Inhibit", "ss", MessageFlags.None);
        w.WriteString("AmericasLauncher");
        w.WriteString(reason);
        return w.CreateMessage();
    }
}
#endif
