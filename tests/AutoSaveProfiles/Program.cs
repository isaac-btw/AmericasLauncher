using System.IO.Compression;
using AmericasLauncher.Services;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void WriteSave(string folder, string value)
{
    Directory.CreateDirectory(folder);
    File.WriteAllText(Path.Combine(folder, "progress.txt"), value);
}

static void WriteArchive(string path, string value)
{
    using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
    using var writer = new StreamWriter(archive.CreateEntry("saves/progress.txt").Open());
    writer.Write(value);
}

var root = Directory.CreateTempSubdirectory();
try
{
    var live = Path.Combine(root.FullName, "runner", "data", "saves");
    var profiles = Path.Combine(root.FullName, "launcher", "profiles", "runner");
    var exportZip = Path.Combine(root.FullName, "export.zip");
    var githubZip = Path.Combine(root.FullName, "github.zip");
    var invalidZip = Path.Combine(root.FullName, "invalid.zip");

    WriteArchive(exportZip, "export-at-export-time");
    WriteArchive(githubZip, "github-start");
    WriteSave(live, "export-progress");

    AutoSaveProfiles.Activate(live, profiles, "My export", "GitHub save", githubZip);
    Check(File.ReadAllText(Path.Combine(live, "progress.txt")) == "github-start",
        "Installing a GitHub save should load its starting snapshot");

    WriteSave(live, "github-progress");
    AutoSaveProfiles.Activate(live, profiles, "GitHub save", "My export", exportZip);
    Check(File.ReadAllText(Path.Combine(live, "progress.txt")) == "export-progress",
        "Returning to an export should restore progress made after exporting it");

    WriteSave(live, "new export progress");
    AutoSaveProfiles.Activate(live, profiles, "My export", "GitHub save", githubZip);
    Check(File.ReadAllText(Path.Combine(live, "progress.txt")) == "github-progress",
        "Switching back should also restore progress made in the GitHub save");

    WriteSave(live, "still in the same profile");
    AutoSaveProfiles.Activate(live, profiles, "GitHub save", "GitHub save", githubZip);
    Check(File.ReadAllText(Path.Combine(live, "progress.txt")) == "still in the same profile",
        "Reinstalling the active profile must not reset its live progress");

    using (var archive = ZipFile.Open(invalidZip, ZipArchiveMode.Create))
        archive.CreateEntry("saves/../../outside.txt");
    try
    {
        AutoSaveProfiles.Activate(live, profiles, null, "Invalid save", invalidZip);
        throw new InvalidOperationException("Accepted a save zip with a path traversal entry");
    }
    catch (InvalidDataException)
    {
    }
    Check(File.ReadAllText(Path.Combine(live, "progress.txt")) == "still in the same profile",
        "A rejected archive must leave the active saves intact");
}
finally
{
    root.Delete(recursive: true);
}

Console.WriteLine("Auto Save profile checks passed.");
