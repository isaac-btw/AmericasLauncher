// SPDX-License-Identifier: GPL-2.0-only
namespace AmericasLauncher.Services;

/// <summary>Which runtime files the Runtime windows offer for the graphics card in this PC.</summary>
public static class RuntimeFilter
{
    // Named one by one, so a component that is added later is offered to everyone until it is listed here.
    private static readonly HashSet<string> NvidiaOnly = new(StringComparer.OrdinalIgnoreCase)
    {
        "DLSS", "DLSSRR", "DLSSINT8", "Streamline", "MFG", "DLSSLATEWARP", DlssNeuralRendering.Key
    };

    /// <summary>False for NVIDIA's files on an AMD or Intel card. A card that was not recognized is offered everything.</summary>
    public static bool FitsGpu(string key, HardwareDetect.GpuFamily family) =>
        family is not (HardwareDetect.GpuFamily.Amd or HardwareDetect.GpuFamily.Intel) || !NvidiaOnly.Contains(key);

    /// <summary>The same for the detected graphics card.</summary>
    public static bool FitsGpu(string key) => FitsGpu(key, HardwareDetect.Current.Gpu.Family);
}
