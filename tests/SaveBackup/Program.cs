// SPDX-License-Identifier: GPL-2.0-only
// Checks the save scanner and the 10-slot backup store against the sample saves in saves/ of the repository.
// Run: dotnet run --project tests/SaveBackup
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using AmericasLauncher.Services;

static void Check(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException("FAILED: " + description);
    Console.WriteLine("ok   " + description);
}

var repo = AppContext.BaseDirectory;
while (!Directory.Exists(Path.Combine(repo, "saves")) || !File.Exists(Path.Combine(repo, "saves", "index.json")))
    repo = Path.GetDirectoryName(repo) ?? throw new DirectoryNotFoundException("saves/ of the repository");
var samples = Path.Combine(repo, "saves");
var work = Path.Combine(Path.GetTempPath(), "SaveBackupTest-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(work);

try
{
    // Unpack a sample zip's saves/ folder the way a runner has it.
    string Unpack(string name)
    {
        var dir = Path.Combine(work, "src", Path.GetFileNameWithoutExtension(name));
        var tmp = dir + ".x";
        ZipFile.ExtractToDirectory(Path.Combine(samples, name), tmp);
        Directory.Move(Path.Combine(tmp, "saves"), dir);
        Directory.Delete(tmp, true);
        return dir;
    }

    // ---- Scanner ----
    var s20 = SaveScanner.Scan(Unpack("%20 Story.zip"));
    var s50 = SaveScanner.Scan(Unpack("%50 Story.zip"));
    var s70 = SaveScanner.Scan(Unpack("%70 Story.zip"));
    var s100Dir = Unpack("%100 Story.zip");
    var s100 = SaveScanner.Scan(s100Dir);
    var ch1 = SaveScanner.Scan(Unpack("Chapter 1 - Jason House.zip"));

    Check(s100.HasSaves && s100.Slots.Count == 6, "%100 Story has 6 save slots");
    Check(s100.Title == "The End of the Road", "Title is the newest slot's mission, without (Autosave)");
    Check(SaveScanner.FormatProgress(s100.Progress) == "100%", "Finished story shows 100%");
    Check(s100.SavedAtUtc == new DateTime(2026, 12, 1, 0, 37, 16, DateTimeKind.Utc), "Save time comes from the header");
    Check(s100.Slots.Single(x => x.Container == "SARC0015").IsAutosave, "SARC0015 is the autosave");
    Check(ch1.Progress < s20.Progress && s20.Progress < s50.Progress && s50.Progress < s70.Progress && s70.Progress < s100.Progress,
        "Progress rises with the story: Chapter 1 < 20% < 50% < 70% < 100% saves");

    var emptyDir = Path.Combine(work, "src", "empty");
    Directory.CreateDirectory(emptyDir);
    Check(!SaveScanner.Scan(emptyDir).HasSaves, "An empty folder has no saves");

    var zipped = SaveScanner.ScanZip(Path.Combine(samples, "%100 Story.zip"));
    Check(zipped.Progress == s100.Progress && zipped.SavedAtUtc == s100.SavedAtUtc && zipped.Slots.Count == s100.Slots.Count, "Scanning the zip gives the same as the folder");

    // ---- Store ----
    var store = new SaveBackupStore(Path.Combine(work, "backups"));
    var hash100 = SaveScanner.ContentHash(s100Dir);
    var first = store.Create(s100Dir, "Darner", hash100, s100, manual: false);
    Check(first.Outcome == SaveBackupStore.Outcome.Created, "First backup is made");
    Check(SaveScanner.ZipContentHash(store.PathOf(first.Entry!)) == hash100, "Backup zip has the same content hash as the folder");
    Check(SaveScanner.ScanZip(store.PathOf(first.Entry!)).Progress == s100.Progress, "Backup zip reads back the same progress");
    Check(store.Create(s100Dir, "Darner", hash100, s100, manual: false).Outcome == SaveBackupStore.Outcome.Unchanged, "An unchanged save is not backed up twice");

    store.SetLocked(first.Entry!, true);
    // 11 more different saves: one file changed each time.
    var marker = Path.Combine(s100Dir, "marker.txt");
    for (int i = 0; i < 11; i++)
    {
        File.WriteAllText(marker, "change " + i);
        var r = store.Create(s100Dir, "Darner", SaveScanner.ContentHash(s100Dir), s100, manual: i % 2 == 0);
        Check(r.Outcome == SaveBackupStore.Outcome.Created, "Backup " + (i + 2) + " is made");
        Thread.Sleep(10);
    }
    var list = store.List();
    Check(list.Count == SaveBackupStore.SlotCount, "Never more than 10 backups");
    Check(list.Any(e => e.File == first.Entry!.File), "The locked oldest backup survived the rotation");
    Check(Directory.EnumerateFiles(store.Root, "backup-*.zip").Count() == SaveBackupStore.SlotCount, "Rotated zips are deleted from disk");

    foreach (var e in list) store.SetLocked(e, true);
    File.WriteAllText(marker, "all locked");
    Check(store.Create(s100Dir, "Darner", SaveScanner.ContentHash(s100Dir), s100, manual: false).Outcome == SaveBackupStore.Outcome.AllLocked,
        "No backup when all 10 slots are locked");

    var victim = store.List().Last();
    store.Delete(victim);
    Check(store.List().Count == 9 && !File.Exists(store.PathOf(victim)), "Delete removes the entry and its zip");

    File.Delete(Path.Combine(store.Root, "index.json"));
    var recovered = store.List();
    Check(recovered.Count == 9 && recovered.All(e => e.Locked && e.Source == "Recovered"), "A lost index is rebuilt from the zips, locked");
    Check(recovered.Any(e => e.Progress == s100.Progress && e.Title == "The End of the Road"), "Recovered backups keep progress and title");

    // ---- Shifted header blobs (issue #1203: extra blobs before Save Game Header) ----
    static byte[] BuildManifest(params string[] entries)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        foreach (var entry in entries)
        {
            var bytes = Encoding.UTF8.GetBytes(entry);
            bw.Write(bytes.Length);
            bw.Write(bytes);
        }
        return ms.ToArray();
    }

    static byte[] BuildHeader(long unixSeconds, uint rawProgress, string title)
    {
        var header = new byte[296];
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(16), unixSeconds);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(24), rawProgress);
        Encoding.Unicode.GetBytes(title).CopyTo(header, 36);
        return header;
    }

    var modernSaves = Path.Combine(work, "src", "modern");
    var s0 = Directory.CreateDirectory(Path.Combine(modernSaves, "0009000000000001", "00000000-0000-0000-0000-00007952987a", "SARC0000~f3a9b4e1a0576c96", "v1")).FullName;
    File.WriteAllBytes(Path.Combine(s0, "0"), new byte[1024]);
    File.WriteAllBytes(Path.Combine(s0, "1"), BuildHeader(1797300000, 0x04189375, "Gone Fishing"));
    File.WriteAllBytes(Path.Combine(s0, "manifest"), BuildManifest("SARC0000", "SARC0000", "Save Game Data", "Save Game Header"));

    // Simulate a Vodka slot with extra Leonida Exchange blobs shifting Save Game Data -> 15 and Save Game Header -> 16.
    var s15 = Directory.CreateDirectory(Path.Combine(modernSaves, "0009000000000001", "00000000-0000-0000-0000-00007952987a", "SARC0015~f3ad35e1a05a7da0", "v855")).FullName;
    var manifestNames = new List<string> { "SARC0015", "SARC0015" };
    for (int i = 0; i < 15; i++)
    {
        var blobName = i == 0 ? "Leonida Exchange 0.1" : $"Leonida Exchange 0.1 p{i + 1}";
        manifestNames.Add(blobName);
        File.WriteAllBytes(Path.Combine(s15, i.ToString()), new byte[4096]);
    }
    manifestNames.Add("Save Game Data");
    manifestNames.Add("Save Game Header");
    File.WriteAllBytes(Path.Combine(s15, "15"), new byte[422032]);
    File.WriteAllBytes(Path.Combine(s15, "16"), BuildHeader(1798049763, 0x3eb42000, "(Autosave) Thrillbillies"));
    File.WriteAllBytes(Path.Combine(s15, "manifest"), BuildManifest(manifestNames.ToArray()));
    File.WriteAllBytes(Path.Combine(s15, "blobs"), [17, 0, 0, 0]);

    var modern = SaveScanner.Scan(modernSaves, identifySlots: true);
    Check(modern.HasSaves && modern.Slots.Count == 2, "Modern SARC save with shifted Save Game Header is counted alongside legacy slot");
    var modernSlot = modern.Slots.Single(x => x.Container == "SARC0015");
    Check(modern.Title == "Thrillbillies" && modernSlot.Version == 855 && modernSlot.IsAutosave, "Newest shifted SARC slot supplies title and version");
    Check(SaveScanner.FormatProgress(modern.Progress) == "24.5%", "Shifted SARC slot progress is parsed accurately");
    Check(modern.SavedAtUtc == DateTimeOffset.FromUnixTimeSeconds(1798049763).UtcDateTime, "Shifted SARC slot timestamp matches header");
    Check(modernSlot.Identity.Contains(Path.Combine("v855", "16"), StringComparison.OrdinalIgnoreCase), "Slot identity points to manifest header blob 16");

    var modernZipPath = Path.Combine(work, "modern.zip");
    ZipFile.CreateFromDirectory(modernSaves, modernZipPath, CompressionLevel.NoCompression, includeBaseDirectory: true);
    var modernZipped = SaveScanner.ScanZip(modernZipPath);
    Check(modernZipped.Slots.Count == 2 && modernZipped.Title == "Thrillbillies"
        && modernZipped.Progress == modern.Progress && modernZipped.SavedAtUtc == modern.SavedAtUtc,
        "Zip scanner resolves shifted Save Game Header identically to folder scanner");

    // Fallback when manifest is absent or corrupt.
    File.Delete(Path.Combine(s15, "manifest"));
    var fallbackDir = SaveScanner.Scan(modernSaves);
    Check(fallbackDir.Slots.Count == 2 && fallbackDir.Title == "Thrillbillies", "Missing manifest falls back to locating the 296-byte header blob");
    File.WriteAllBytes(Path.Combine(s15, "manifest"), [0xff, 0xff, 0xff, 0xff]);
    var corruptDir = SaveScanner.Scan(modernSaves);
    Check(corruptDir.Slots.Count == 2 && corruptDir.Title == "Thrillbillies", "Corrupt manifest falls back cleanly without throwing");

    var corruptZipPath = Path.Combine(work, "corrupt.zip");
    ZipFile.CreateFromDirectory(modernSaves, corruptZipPath, CompressionLevel.NoCompression, includeBaseDirectory: true);
    var corruptZip = SaveScanner.ScanZip(corruptZipPath);
    Check(corruptZip.Slots.Count == 2 && corruptZip.Title == "Thrillbillies", "Zip scanner falls back cleanly when manifest is corrupt");

    Console.WriteLine("All save backup checks passed.");
}
finally
{
    try { Directory.Delete(work, true); } catch { }
}
