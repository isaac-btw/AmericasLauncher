// SPDX-License-Identifier: GPL-2.0-only
using System.Runtime.InteropServices;

namespace AmericasLauncher.Services;

public sealed record NvidiaGpuInfo(string Name, ulong DedicatedVideoMemoryBytes)
{
    // 16 GB NVIDIA GPUs report ~15.5-15.9 GiB in DXGI DedicatedVideoMemory due to WDDM/GSP reservation,
    // while 12 GB GPUs report <= 12 GiB. A 15 GiB threshold reliably separates 16 GB+ cards from <=12 GB cards.
    public const ulong SixteenGbThresholdBytes = 15UL * 1024 * 1024 * 1024;

    public int RecommendedShaderHeapMb => DedicatedVideoMemoryBytes >= SixteenGbThresholdBytes ? 2048 : 1024;
    public double DedicatedVideoMemoryGiB => DedicatedVideoMemoryBytes / (1024.0 * 1024.0 * 1024.0);
    public int ApproxVramGb => (int)Math.Round(DedicatedVideoMemoryGiB, MidpointRounding.AwayFromZero);
}

/// <summary>
/// Detects NVIDIA GPUs and their dedicated VRAM using DXGI (avoiding WMI's 4 GB 32-bit AdapterRAM limit).
/// </summary>
public static class GpuVramService
{
    private const uint NvidiaVendorId = 0x10DEu;
    private const uint DxgiAdapterFlagSoftware = 2u;
    private const int DxgiErrorNotFound = unchecked((int)0x887A0002);

    public static NvidiaGpuInfo? DetectNvidiaGpu()
    {
        IDXGIFactory1? factory = null;
        try
        {
            var factoryGuid = typeof(IDXGIFactory1).GUID;
            if (CreateDXGIFactory1(ref factoryGuid, out factory) < 0 || factory == null)
                return null;

            NvidiaGpuInfo? best = null;
            for (uint index = 0; ; index++)
            {
                var hr = factory.EnumAdapters1(index, out var adapter);
                if (hr == DxgiErrorNotFound || hr < 0 || adapter == null)
                    break;

                try
                {
                    if (adapter.GetDesc1(out var desc) < 0)
                        continue;
                    if ((desc.Flags & DxgiAdapterFlagSoftware) != 0)
                        continue;
                    if (desc.VendorId != NvidiaVendorId)
                        continue;

                    var vram = (ulong)desc.DedicatedVideoMemory;
                    if (best == null || vram > best.DedicatedVideoMemoryBytes)
                    {
                        var name = string.IsNullOrWhiteSpace(desc.Description)
                            ? "NVIDIA GPU"
                            : desc.Description.Trim();
                        best = new NvidiaGpuInfo(name, vram);
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(adapter);
                }
            }

            return best;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (factory != null)
                Marshal.ReleaseComObject(factory);
        }
    }

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IDXGIFactory1? ppFactory);

    [ComImport]
    [Guid("770aae78-f26f-4dba-a829-253c83d1b387")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIFactory1
    {
        void SetPrivateData();
        void SetPrivateDataInterface();
        void GetPrivateData();
        void GetParent();
        void EnumAdapters();
        void MakeWindowAssociation();
        void GetWindowAssociation();
        void CreateSwapChain();
        void CreateSoftwareAdapter();

        [PreserveSig]
        int EnumAdapters1(
            uint adapter,
            [MarshalAs(UnmanagedType.Interface)] out IDXGIAdapter1? ppAdapter);

        [PreserveSig]
        int IsCurrent();
    }

    [ComImport]
    [Guid("29038f61-3839-4626-91fd-086879011a05")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIAdapter1
    {
        void SetPrivateData();
        void SetPrivateDataInterface();
        void GetPrivateData();
        void GetParent();
        void EnumOutputs();
        void GetDesc();
        void CheckInterfaceSupport();

        [PreserveSig]
        int GetDesc1(out DXGI_ADAPTER_DESC1 pDesc);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DXGI_ADAPTER_DESC1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public uint AdapterLuidLow;
        public int AdapterLuidHigh;
        public uint Flags;
    }
}
