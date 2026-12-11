// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using AmericasLauncher.Services;
using Xunit;

namespace AmericasLauncher.Tests;

public sealed class IniDocumentTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "al-ini-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void Get_And_Set_Are_Section_Scoped_And_Case_Insensitive()
    {
        var input = """
            [picture]
            # keep this comment
            resolution = 1920x1080 ; inline note
            ray_tracing = off

            [untested]
            ray_tracing = hardware
            """.Replace("\r\n", "\n");

        var doc = IniDocument.Parse(input);

        Assert.Equal("1920x1080", doc.Get("PICTURE", "RESOLUTION"));
        Assert.Equal("off", doc.Get("picture", "ray_tracing"));
        Assert.Equal("hardware", doc.Get("untested", "ray_tracing"));

        doc.Set("untested", "RAY_TRACING", "software");
        doc.Set("picture", "frame_rate", "60");

        var reparsed = IniDocument.Parse(doc.ToString());
        Assert.Equal("off", reparsed.Get("picture", "ray_tracing"));
        Assert.Equal("software", reparsed.Get("untested", "ray_tracing"));
        Assert.Equal("60", reparsed.Get("picture", "frame_rate"));
        Assert.Contains("# keep this comment", doc.ToString());
        Assert.Contains("; inline note", doc.ToString());
    }

    [Fact]
    public void Set_Creates_Missing_Section_At_End_And_Preserves_Existing_Formatting()
    {
        var doc = IniDocument.Parse("[picture]\r\ngamma = 15\r\n");
        doc.Set("memory", "stream_budget", "4096");

        var text = doc.ToString();
        Assert.Contains("\r\n", text);
        Assert.Contains("[memory]\r\nstream_budget = 4096\r\n", text);
        Assert.Equal("15", doc.Get("picture", "gamma"));
        Assert.Equal("4096", doc.Get("memory", "stream_budget"));
    }

    [Fact]
    public void SaveAtomic_Writes_Utf8_Without_Bom_And_RoundTrips()
    {
        var path = Path.Combine(_tempDir, "nested", "options.ini");
        var doc = IniDocument.Load(path);
        doc.Set("gpu", "wave_lanes", "64");
        doc.SaveAtomic(path);

        var bytes = File.ReadAllBytes(path);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);

        var loaded = IniDocument.Load(path);
        Assert.Equal("64", loaded.Get("gpu", "wave_lanes"));
    }

    [Fact]
    public void Remove_Deletes_Key_Only_In_Target_Section()
    {
        var doc = IniDocument.Parse("[a]\nkey = 1\n[b]\nkey = 2\n");
        Assert.True(doc.Remove("a", "key"));
        Assert.Null(doc.Get("a", "key"));
        Assert.Equal("2", doc.Get("b", "key"));
    }
}
