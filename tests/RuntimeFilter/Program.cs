// SPDX-License-Identifier: GPL-2.0-only
using AmericasLauncher.Services;

// What the Runtime windows offer for a graphics card. A wrong answer hides a file the player needs, and the window
// gives no sign that it did.
string[] keys = ["D3D12", "SDL3", "DLSS", "DLSSRR", "DLSSINT8", "Streamline", "MFG", "FSR", "XeSS", "DLSSLATEWARP", "DLSSNR"];
const string everything = "D3D12,SDL3,DLSS,DLSSRR,DLSSINT8,Streamline,MFG,FSR,XeSS,DLSSLATEWARP,DLSSNR";
const string withoutNvidia = "D3D12,SDL3,FSR,XeSS";

Equal(Offered(0x1002, 0x7590, "AMD Radeon RX 9060 XT"), withoutNvidia, "an AMD card");
Equal(Offered(0x8086, 0xE20B, "Intel(R) Arc(TM) B580 Graphics"), withoutNvidia, "an Intel card");
Equal(Offered(0x10DE, 0x2684, "NVIDIA GeForce RTX 4090"), everything, "an NVIDIA card also uses FSR and XeSS");
Equal(Offered(0x1B36, 0x0100, "Unknown DirectX 12 GPU"), everything, "a card that is not recognized hides nothing");
Equal(Offered(0, 0, "Unknown DirectX 12 GPU"), everything, "a failed detection hides nothing");
if (!RuntimeFilter.FitsGpu("NewComponent", HardwareDetect.GpuFamily.Amd))
    throw new Exception("FAILED: a component without a rule is offered");
Console.WriteLine("Runtime filter checks passed.");

string[] Offered(uint vendor, uint device, string name)
{
    var gpu = HardwareDetect.ClassifyGpu(vendor, device, name, 16_000, 16_000, 16_000, false, false, true, true);
    return keys.Where(key => RuntimeFilter.FitsGpu(key, gpu.Family)).ToArray();
}

static void Equal(string[] actual, string expected, string what)
{
    if (string.Join(",", actual) != expected) throw new Exception($"FAILED: {what}: \"{string.Join(",", actual)}\" instead of \"{expected}\"");
}
