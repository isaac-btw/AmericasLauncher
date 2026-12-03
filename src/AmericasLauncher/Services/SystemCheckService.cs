// SPDX-License-Identifier: GPL-2.0-only
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace AmericasLauncher.Services;

public enum CheckState { Ok, Info, Warn }

/// <summary>One line of the System Check: what was looked at, what was found, and why it matters for the frame rate.</summary>
public sealed record CheckItem(string Label, string Value, CheckState State, string Hint = "");

/// <summary>
/// Looks at the parts of the PC that the runners lean on hardest: the graphics card and its driver, Resizable BAR and the
/// PCIe link (every frame copies a lot between the CPU and the card), the CPU, memory, Windows' GPU scheduling (DLSS frame
/// generation needs it), Game Mode and the power plan. It only reads; it changes nothing.
/// </summary>
public static class SystemCheckService
{
    public static async Task<List<CheckItem>> RunAsync(CancellationToken ct = default)
    {
        var items = new List<CheckItem>();
        var gpus = DxgiAdapters();
        items.AddRange(GpuItems(gpus));
        if (gpus.Any(g => g.VendorId == 0x10DE))
            items.AddRange(await NvidiaItemsAsync(ct));
        else if (gpus.Count > 0)
            items.Add(new("Resizable BAR", "Not checked", CheckState.Info,
                "Only checked on Nvidia cards. Make sure Resizable BAR (Smart Access Memory) is on in the BIOS."));

        items.Add(CpuItem());
        items.Add(MemoryItem());
        items.Add(WindowsItem());
        items.Add(GpuSchedulingItem(gpus));
        items.Add(GameModeItem());
        items.Add(await PowerPlanItemAsync(ct));
        return items;
    }

    // ---------------------------------------------------------------- graphics cards

    private sealed record Gpu(string Name, uint VendorId, ulong DedicatedBytes, string Driver);

    private static IEnumerable<CheckItem> GpuItems(List<Gpu> gpus)
    {
        if (gpus.Count == 0)
        {
            yield return new("Graphics card", "Not found", CheckState.Warn,
                "DirectX did not list a graphics card. Install the newest driver of your card.");
            yield break;
        }
        foreach (var g in gpus)
            yield return new("Graphics card", $"{g.Name} ({FormatGb(g.DedicatedBytes)} VRAM, driver {g.Driver})",
                g.DedicatedBytes < 6UL * 1024 * 1024 * 1024 && !IsIntegrated(g) ? CheckState.Warn : CheckState.Ok,
                g.DedicatedBytes < 6UL * 1024 * 1024 * 1024 && !IsIntegrated(g)
                    ? "Less than 6 GB of video memory: lower the resolution and texture settings."
                    : "");

        var dedicated = gpus.Where(g => !IsIntegrated(g)).ToList();
        if (dedicated.Count > 0 && gpus.Any(IsIntegrated))
            yield return new("Two graphics cards", "Built-in + dedicated", CheckState.Warn,
                "This PC also has a built-in graphics chip. If the game is slow, make sure it runs on " +
                dedicated[0].Name + ": Windows Settings > System > Display > Graphics, add the runner's exe and pick High performance.");
    }

    /// <summary>A built-in chip: Intel, or an AMD/other one with almost no video memory of its own.</summary>
    private static bool IsIntegrated(Gpu g) =>
        g.VendorId == 0x8086 && g.DedicatedBytes < 2UL * 1024 * 1024 * 1024
        || g.VendorId != 0x10DE && g.DedicatedBytes <= 1UL * 1024 * 1024 * 1024;

    private static async Task<IEnumerable<CheckItem>> NvidiaItemsAsync(CancellationToken ct)
    {
        var smi = new[]
        {
            Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvidia-smi.exe"),
        }.FirstOrDefault(File.Exists);
        if (smi == null)
            return new[] { new CheckItem("Resizable BAR", "Not checked", CheckState.Info, "nvidia-smi.exe was not found (it comes with the Nvidia driver).") };

        var list = new List<CheckItem>();
        // gen.max and width.max are what this card and this board can do together; the current ones drop while idle.
        var csv = await ProcessRunner.RunAndCaptureAsync(smi,
            "--query-gpu=name,pcie.link.gen.max,pcie.link.width.max,pcie.link.width.current --format=csv,noheader,nounits", null, ct);
        foreach (var line in csv.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var f = line.Split(',').Select(s => s.Trim()).ToArray();
            if (f.Length < 4 || !int.TryParse(f[1], out var gen) || !int.TryParse(f[2], out var width)) continue;
            var gbps = width * gen switch { 1 => 0.25, 2 => 0.5, 3 => 0.985, 4 => 1.97, 5 => 3.94, _ => 7.88 };
            var slow = gbps < 15;
            list.Add(new("PCIe link", $"Gen{gen} x{width} (~{gbps:0.#} GB/s)" + (f.Length > 3 && int.TryParse(f[3], out var cur) && cur < width ? $", now x{cur}" : ""),
                slow ? CheckState.Warn : CheckState.Ok,
                slow
                    ? "The link between the board and the card is slower than Gen3 x16. The runners copy a lot between the CPU and the card every frame, so this costs FPS. Put the card in the first full-length (x16) slot, and check that no other card or M.2 drive shares its lanes."
                    : ""));
        }

        // BAR1 is the part of the video memory the CPU can reach directly: 256 MB means Resizable BAR is off.
        var q = await ProcessRunner.RunAndCaptureAsync(smi, "-q -d MEMORY", null, ct);
        var bar1 = Regex.Match(q, @"BAR1 Memory Usage\s*\r?\n\s*Total\s*:\s*(\d+)\s*MiB", RegexOptions.IgnoreCase);
        if (bar1.Success && long.TryParse(bar1.Groups[1].Value, out var mib))
        {
            var off = mib <= 256;
            list.Add(new("Resizable BAR", off ? $"Off (BAR1 {mib} MiB)" : $"On (BAR1 {FormatGb((ulong)mib * 1024 * 1024)})",
                off ? CheckState.Warn : CheckState.Ok,
                off
                    ? "The CPU can only reach 256 MB of the card's memory at once, so the runners' uploads take a slow path. Turn on Above 4G Decoding and Resizable BAR (Re-Size BAR) in the BIOS, and turn off CSM. Very old boards and CPUs may not have it."
                    : ""));
        }
        else
            list.Add(new("Resizable BAR", "Unknown", CheckState.Info, "nvidia-smi did not report BAR1."));
        return list;
    }

    // ---------------------------------------------------------------- CPU, memory, Windows

    private static CheckItem CpuItem()
    {
        var name = (Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", null) as string)?.Trim()
                   ?? "Unknown CPU";
        var threads = Environment.ProcessorCount;
        var avx2 = System.Runtime.Intrinsics.X86.Avx2.IsSupported;
        var avx512 = System.Runtime.Intrinsics.X86.Avx512F.IsSupported;
        var value = $"{name}, {threads} threads, " + (avx512 ? "AVX-512" : avx2 ? "AVX2" : "no AVX2");
        if (!avx2)
            return new("CPU", value, CheckState.Warn, "This CPU has no AVX2. The runners translate the game on the CPU and need a recent, fast one.");
        if (threads < 8)
            return new("CPU", value, CheckState.Warn, "Fewer than 8 threads: the runners do a lot of work on the CPU, and the game will be CPU-bound.");
        return new("CPU", value, CheckState.Ok);
    }

    private static CheckItem MemoryItem()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref status))
            return new("Memory", "Unknown", CheckState.Info);
        var total = status.TotalPhys;
        return total < 15UL * 1024 * 1024 * 1024
            ? new("Memory", FormatGb(total), CheckState.Warn, "Less than 16 GB of memory: close other programs before you play.")
            : new("Memory", FormatGb(total), CheckState.Ok);
    }

    private static CheckItem WindowsItem()
    {
        var build = Environment.OSVersion.Version.Build;
        const string key = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        var display = Registry.GetValue(key, "DisplayVersion", null) as string ?? "";
        var ubr = Registry.GetValue(key, "UBR", null) is int u ? "." + u : "";
        var value = $"Windows {(build >= 22000 ? "11" : "10")} {display} (build {build}{ubr})".Replace("  ", " ");
        return build >= 22000
            ? new("Windows", value, CheckState.Ok)
            : new("Windows", value, CheckState.Info, "Windows 10: the runners need the D3D12 Agility SDK, which the launcher adds when it builds them.");
    }

    // ---------------------------------------------------------------- Windows graphics settings

    private static CheckItem GpuSchedulingItem(List<Gpu> gpus)
    {
        // HwSchMode: 2 = on, 1 = off. Missing: Windows and the driver decide (it cannot be told from here).
        var mode = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", null) as int?;
        var nvidia = gpus.Any(g => g.VendorId == 0x10DE);
        if (mode == 2) return new("GPU scheduling (HAGS)", "On", CheckState.Ok);
        var value = mode == 1 ? "Off" : "Windows default (not set)";
        return new("GPU scheduling (HAGS)", value, nvidia && mode == 1 ? CheckState.Warn : CheckState.Info,
            (nvidia ? "DLSS frame generation (Darner's Play with Framegen) needs it. " : "") +
            "Windows Settings > System > Display > Graphics > Change default graphics settings > Hardware-accelerated GPU scheduling: On, then restart the PC.");
    }

    private static CheckItem GameModeItem()
    {
        // AutoGameModeEnabled: 0 = off; missing or 1 = on (Windows' default).
        var v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "AutoGameModeEnabled", null) as int?;
        return v == 0
            ? new("Game Mode", "Off", CheckState.Info, "Windows Settings > Gaming > Game Mode: On keeps background work away from the game.")
            : new("Game Mode", "On", CheckState.Ok);
    }

    private static async Task<CheckItem> PowerPlanItemAsync(CancellationToken ct)
    {
        var output = await ProcessRunner.RunAndCaptureAsync("powercfg.exe", "/getactivescheme", null, ct);
        var m = Regex.Match(output, @"([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})\s*(?:\((.*)\))?", RegexOptions.IgnoreCase);
        if (!m.Success) return new("Power plan", "Unknown", CheckState.Info);
        var name = m.Groups[2].Success ? m.Groups[2].Value.Trim() : m.Groups[1].Value;
        return m.Groups[1].Value.ToLowerInvariant() switch
        {
            "a1841308-3541-4fab-bc81-f71556f20b4a" => new("Power plan", name, CheckState.Warn,
                "Power saver slows the CPU down. Pick Balanced or High performance (Control Panel > Power Options)."),
            "381b4222-f694-41f0-9685-ff5bb260df2e" => new("Power plan", name, CheckState.Info,
                "Balanced is fine on most PCs. On a laptop, plug it in and pick Best performance in Windows Settings > System > Power."),
            _ => new("Power plan", name, CheckState.Ok),
        };
    }

    // ---------------------------------------------------------------- DXGI (the graphics cards Windows offers to games)

    private static List<Gpu> DxgiAdapters()
    {
        var result = new List<Gpu>();
        IntPtr factoryPtr = IntPtr.Zero;
        try
        {
            var iid = typeof(IDXGIFactory1).GUID;
            if (CreateDXGIFactory1(ref iid, out factoryPtr) < 0 || factoryPtr == IntPtr.Zero) return result;
            var factory = (IDXGIFactory1)Marshal.GetObjectForIUnknown(factoryPtr);
            try
            {
                for (uint i = 0; i < 16; i++)
                {
                    if (factory.EnumAdapters1(i, out var adapter) < 0 || adapter == null) break;   // DXGI_ERROR_NOT_FOUND: no more
                    try
                    {
                        if (adapter.GetDesc1(out var d) < 0) continue;
                        if ((d.Flags & 2) != 0) continue;   // DXGI_ADAPTER_FLAG_SOFTWARE (Microsoft Basic Render Driver)
                        // The user-mode driver version, as four 16-bit parts (for example 32.0.15.9140).
                        var iidDevice = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
                        var driver = adapter.CheckInterfaceSupport(ref iidDevice, out var umd) >= 0
                            ? FormatDriver(umd, d.VendorId)
                            : "unknown";
                        result.Add(new Gpu(d.Description.Trim(), d.VendorId, (ulong)d.DedicatedVideoMemory, driver));
                    }
                    finally { Marshal.ReleaseComObject(adapter); }
                }
            }
            finally { Marshal.ReleaseComObject(factory); }
        }
        catch { /* DXGI missing or refused: the check shows no card */ }
        finally
        {
            if (factoryPtr != IntPtr.Zero) Marshal.Release(factoryPtr);
        }
        return result;
    }

    /// <summary>32.0.15.9140 -> "32.0.15.9140 (591.40)" for Nvidia, whose own number is the last five digits.</summary>
    private static string FormatDriver(long umd, uint vendor)
    {
        var a = (umd >> 48) & 0xFFFF; var b = (umd >> 32) & 0xFFFF; var c = (umd >> 16) & 0xFFFF; var e = umd & 0xFFFF;
        var full = $"{a}.{b}.{c}.{e}";
        if (vendor != 0x10DE) return full;
        var digits = (c % 10).ToString(CultureInfo.InvariantCulture) + e.ToString("D4", CultureInfo.InvariantCulture);
        return $"{digits[..3]}.{digits[3..]}";
    }

    private static string FormatGb(ulong bytes) =>
        (bytes / (1024.0 * 1024 * 1024)).ToString(bytes >= 10UL * 1024 * 1024 * 1024 ? "0" : "0.#", CultureInfo.InvariantCulture) + " GB";

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr factory);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DxgiAdapterDesc1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint VendorId, DeviceId, SubSysId, Revision;
        public nuint DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public uint LuidLow;
        public int LuidHigh;
        public uint Flags;
    }

    // The vtables in declaration order: IUnknown is implied, then IDXGIObject, then each derived interface.
    [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIFactory1
    {
        [PreserveSig] int SetPrivateData(ref Guid name, uint size, IntPtr data);
        [PreserveSig] int SetPrivateDataInterface(ref Guid name, IntPtr unknown);
        [PreserveSig] int GetPrivateData(ref Guid name, ref uint size, IntPtr data);
        [PreserveSig] int GetParent(ref Guid riid, out IntPtr parent);
        [PreserveSig] int EnumAdapters(uint index, out IntPtr adapter);
        [PreserveSig] int MakeWindowAssociation(IntPtr window, uint flags);
        [PreserveSig] int GetWindowAssociation(out IntPtr window);
        [PreserveSig] int CreateSwapChain(IntPtr device, IntPtr desc, out IntPtr swapChain);
        [PreserveSig] int CreateSoftwareAdapter(IntPtr module, out IntPtr adapter);
        [PreserveSig] int EnumAdapters1(uint index, out IDXGIAdapter1? adapter);
        [PreserveSig] int IsCurrent();
    }

    [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIAdapter1
    {
        [PreserveSig] int SetPrivateData(ref Guid name, uint size, IntPtr data);
        [PreserveSig] int SetPrivateDataInterface(ref Guid name, IntPtr unknown);
        [PreserveSig] int GetPrivateData(ref Guid name, ref uint size, IntPtr data);
        [PreserveSig] int GetParent(ref Guid riid, out IntPtr parent);
        [PreserveSig] int EnumOutputs(uint index, out IntPtr output);
        [PreserveSig] int GetDesc(IntPtr desc);
        [PreserveSig] int CheckInterfaceSupport(ref Guid interfaceName, out long umdVersion);
        [PreserveSig] int GetDesc1(out DxgiAdapterDesc1 desc);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
