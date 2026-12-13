// SPDX-License-Identifier: GPL-2.0-only
using AmericasLauncher.Services;

var root = Directory.CreateTempSubdirectory("runner-folder-tests-").FullName;
try
{
    var source = Directory.CreateDirectory(Path.Combine(root, "saves é")).FullName;
    var target = Path.Combine(root, "destination");
    string Slot(string folder) => Path.Combine(folder, "data", "slot.dat");
    var data = Directory.CreateDirectory(Path.Combine(source, "data")).FullName;
    Directory.CreateDirectory(Path.Combine(source, "empty"));
    File.WriteAllText(Slot(source), "player");
    var total = FolderTransfer.Measure(source);
    var quiet = new Report(_ => { });
    void Check(bool good)
    {
        if (!good) throw new Exception("Unexpected transfer result.");
    }
    void Reject(Action action)
    {
        try { action(); }
        catch (IOException) { return; }
        throw new Exception("Expected a move to be refused.");
    }

    Check(total == 6);
    Reject(() => FolderTransfer.Move(source, data, quiet, total, allowEmpty: true));
    Reject(() => FolderTransfer.Move(source, source, quiet, total));
    Reject(() => FolderTransfer.CopyThenRemove(source, target, new Report(_ => throw new IOException("Interrupted")), total));
    Check(!Directory.Exists(target) && File.ReadAllText(Slot(source)) == "player");
    var arriving = Path.Combine(source, "new.txt");
    Reject(() => FolderTransfer.CopyThenRemove(source, target, new Report(_ => File.WriteAllText(arriving, "new")), total));
    Check(!Directory.Exists(target) && File.ReadAllText(arriving) == "new" && File.ReadAllText(Slot(source)) == "player");

    var existing = Path.Combine(target, "other.txt");
    Reject(() => FolderTransfer.CopyThenRemove(source, target, new Report(_ =>
    {
        Directory.CreateDirectory(target);
        File.WriteAllText(existing, "other");
    }), total));
    Reject(() => FolderTransfer.Move(source, target, quiet, total));
    Reject(() => FolderTransfer.Move(source, target, quiet, total, allowEmpty: true));
    Check(File.ReadAllText(existing) == "other" && File.ReadAllText(Slot(source)) == "player");
    var link = Path.Combine(source, "linked");
    try { Directory.CreateSymbolicLink(link, target); }
    catch (UnauthorizedAccessException) { Console.WriteLine("Symbolic links unavailable."); }
    catch (IOException ex) when ((ex.HResult & 0xffff) == 1314) { Console.WriteLine("Symbolic links unavailable."); }
    if (Directory.Exists(link))
    {
        try
        {
            Reject(() => FolderTransfer.Measure(source));
            Reject(() => FolderTransfer.CopyThenRemove(source, Path.Combine(root, "copy"), quiet, total));
            Reject(() => FolderTransfer.Move(source, Path.Combine(link, "child"), quiet, total));
            Check(File.ReadAllText(existing) == "other");
        }
        finally { Directory.Delete(link); }
        Console.WriteLine("Linked source and destination checks passed.");
    }
    var destination = Directory.CreateDirectory(Path.Combine(root, "empty target")).FullName;
    var last = 0L;
    FolderTransfer.CopyThenRemove(source, destination, new Report(p => last = p.Done), FolderTransfer.Measure(source), true);
    Check(last == 9 && !Directory.Exists(source) && File.ReadAllText(Slot(destination)) == "player");
    Check(File.ReadAllText(Path.Combine(destination, "new.txt")) == "new" && Directory.Exists(Path.Combine(destination, "empty")));
    Check(!Directory.EnumerateDirectories(root, "*.partial").Any());
    FolderTransfer.Move(destination, source, quiet, last);
    Check(!Directory.Exists(destination) && File.ReadAllText(Slot(source)) == "player");

    // Windows lets the copy read a file that is locked for deletion. Keep the complete copy and report the original.
    using (File.Open(Slot(source), FileMode.Open, FileAccess.Read, FileShare.Read))
    {
        try
        {
            FolderTransfer.CopyThenRemove(source, destination, quiet, last);
            throw new Exception("Expected incomplete cleanup");
        }
        catch (FolderTransfer.LeftoverException) { }
    }
    Check(File.ReadAllText(Slot(destination)) == "player" && File.ReadAllText(Slot(source)) == "player");
    Check(File.ReadAllText(Path.Combine(destination, "new.txt")) == "new" && File.ReadAllText(existing) == "other");
    Console.WriteLine("Same-volume move and staged copy, cancellation, new source files, occupied destination, cleanup failure and empty directories passed.");

    // Git marks its object files read-only on Windows. Exercise the cross-drive path on one volume.
    var checkout = Path.Combine(root, "checkout");
    var moved = Path.Combine(root, "moved");
    var pack = Path.Combine(".git", "objects", "pack");
    Directory.CreateDirectory(Path.Combine(checkout, pack));
    string[] files = [Path.Combine(pack, "pack-a.idx"), Path.Combine(pack, "pack-a.pack"),
        Path.Combine(pack, "pack-a.rev"), "read-only.txt"];
    foreach (var name in files)
    {
        var file = new FileInfo(Path.Combine(checkout, name));
        File.WriteAllText(file.FullName, name);
        file.IsReadOnly = true;
    }
    bool Preserved(string dir) => files.All(name => new FileInfo(Path.Combine(dir, name)).IsReadOnly
        && File.ReadAllText(Path.Combine(dir, name)) == name);
    var bytes = FolderTransfer.Measure(checkout);
    Reject(() => FolderTransfer.CopyThenRemove(checkout, moved, new Report(p =>
    {
        if (p.Done == bytes) throw new IOException("Interrupted after copying Git objects.");
    }), bytes));
    Check(Preserved(checkout) && !Directory.Exists(moved) && !Directory.EnumerateDirectories(root, "*.partial").Any());
    FolderTransfer.CopyThenRemove(checkout, moved, quiet, bytes);
    Check(!Directory.Exists(checkout) && Preserved(moved));
    using (File.Open(Path.Combine(moved, "read-only.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
    {
        try
        {
            FolderTransfer.CopyThenRemove(moved, checkout, quiet, bytes);
            throw new Exception("Expected a warning for a locked read-only file.");
        }
        catch (FolderTransfer.LeftoverException ex) { Check(ex.Message.Contains(moved) && ex.Message.Contains(checkout)); }
    }
    Check(Preserved(checkout) && Preserved(moved));
    Console.WriteLine("Read-only Git packs and regular files, interrupted copy and genuine sharing violation passed.");

    // A new read-only file can have the same size and timestamp as the one we copied.
    var changing = Directory.CreateDirectory(Path.Combine(root, "changing")).FullName;
    var original = Path.Combine(changing, "a.rev");
    var copied = Path.Combine(root, "copied");
    var aside = Path.Combine(root, "aside.rev");
    File.WriteAllText(original, "old");
    new FileInfo(original).IsReadOnly = true;
    File.WriteAllText(Path.Combine(changing, "z"), "last");
    try
    {
        FolderTransfer.CopyThenRemove(changing, copied, new Report(p =>
        {
            if (p.Done != p.Total) return;
            File.Move(original, aside);
            File.WriteAllText(original, "new");
            File.SetLastWriteTimeUtc(original, File.GetLastWriteTimeUtc(aside));
            new FileInfo(original).IsReadOnly = true;
        }), FolderTransfer.Measure(changing));
        throw new Exception("Expected a warning for a replaced read-only file.");
    }
    catch (FolderTransfer.LeftoverException) { }
    Check(File.ReadAllText(original) == "new" && new FileInfo(original).IsReadOnly
        && File.ReadAllText(Path.Combine(copied, "a.rev")) == "old");
    Console.WriteLine("A read-only replacement with identical length and write time stayed untouched.");

    // The shared runners picker moves known checkouts, never their parent or unrecognized siblings.
    var shared = Directory.CreateDirectory(Path.Combine(root, "shared")).FullName;
    var builds = Directory.CreateDirectory(Path.Combine(shared, "sources")).FullName;
    var other = Path.Combine(root, "new", "sources");
    var keep = Path.Combine(builds, "keep.me");
    File.WriteAllText(keep, "unrelated");
    var plan = new[] { "a", "b" }.Select(name =>
    {
        var dir = Directory.CreateDirectory(Path.Combine(builds, name)).FullName;
        File.WriteAllText(Path.Combine(dir, "build"), name);
        return new FolderMigration.Part(dir, Path.Combine(other, name));
    }).ToList();
    bool Intact() => plan.All(item => File.Exists(Path.Combine(item.From, "build"))) && File.ReadAllText(keep) == "unrelated";
    var occupied = Path.Combine(Directory.CreateDirectory(plan[1].To).FullName, "existing");
    File.WriteAllText(occupied, "unrelated");
    async Task Refuse(List<FolderMigration.Part> moves, Action? save = null)
    {
        try { await FolderMigration.RunAsync(moves, save ?? (() => throw new Exception("Unexpected commit.")), quiet); }
        catch (IOException) { return; }
        throw new Exception("Expected migration to fail.");
    }
    await Refuse(plan);
    Check(Intact() && !Directory.Exists(plan[0].To) && File.ReadAllText(occupied) == "unrelated");
    File.Delete(occupied);
    await Refuse([plan[0], new(plan[1].From, plan[0].To)]);
    await Refuse([new(plan[0].From, Path.Combine(plan[0].From, "nested"))]);
    await Refuse([new(plan[0].From, builds)]);
    Check(Intact());
    await Refuse(plan, () =>
    {
        Check(plan.All(p => File.Exists(Path.Combine(p.To, "build"))));
        throw new IOException("Settings locked.");
    });
    Check(Intact() && plan.All(p => !File.Exists(Path.Combine(p.To, "build"))));
    var commits = 0;
    Check(await FolderMigration.RunAsync(plan, () => commits++, quiet) == null);
    Check(commits == 1 && File.Exists(keep) && plan.All(p => !Directory.Exists(p.From) && File.Exists(Path.Combine(p.To, "build"))));

    var exe = new FolderMigration.Part(Path.Combine(builds, "runner.exe"), Path.Combine(other, "runner.exe"), true);
    File.WriteAllText(exe.From, "inert");
    await Refuse([exe], () => throw new IOException("Settings locked."));
    Check(File.ReadAllText(exe.From) == "inert" && !File.Exists(exe.To) && File.Exists(keep));
    Console.WriteLine("Multi-folder preflight, overlap, settings rollback, executable-only rollback and retry passed.");

    var city = Directory.CreateDirectory(Path.Combine(root, "community")).FullName;
    var script = Path.Combine(Directory.CreateDirectory(Path.Combine(city, "bin")).FullName, "launch.ps1");
    File.WriteAllText(script, "# LARP_CACHE_DIR");
    Check(CnfCacheFile.Open(city) == null);
    File.WriteAllText(script, "# LARP_CACHE_DIR then user.env");
    var user = Path.Combine(city, "user.env");
    var customCache = Path.Combine(root, "folder = 二");
    var pipelines = Path.Combine(root, "compiled");
    CnfCacheFile Read() => CnfCacheFile.Open(city)!;
    Read().Save(CnfCacheFile.Cache, customCache);
    Check(File.ReadAllBytes(user).AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble));
    Check(Read().Get(CnfCacheFile.Cache) == customCache);
    var before = "# note\nLARP_FRAME_RATE=60\n larp_cache_dir = \"" + customCache + "\"\n; preserved";
    File.WriteAllText(user, before, System.Text.Encoding.Unicode);
    var stale = Read();
    Check(stale.Get(CnfCacheFile.Cache) == customCache);
    Read().Save(CnfCacheFile.Pipelines, pipelines);
    Reject(() => stale.Save(CnfCacheFile.Cache, ""));
    Check(File.ReadAllText(user) == before + "\nLARP_PIPELINE_CACHE_DIR=" + pipelines + "\n");
    Check(Read().Get(CnfCacheFile.Pipelines) == pipelines);
    Read().Save(CnfCacheFile.Cache, "");
    Check(File.ReadAllText(user) == "# note\nLARP_FRAME_RATE=60\n; preserved\nLARP_PIPELINE_CACHE_DIR=" + pipelines + "\n");
    Reject(() => Read().Save(CnfCacheFile.Cache, "relative"));
    Reject(() => Read().Save(CnfCacheFile.Cache, customCache + "\r\nOTHER=x"));
    File.WriteAllText(user, "LARP_CACHE_DIR=one\r\nlarp_cache_dir=two\r\n");
    Reject(() => Read().Save(CnfCacheFile.Cache, customCache));
    Check(File.ReadAllText(user) == "LARP_CACHE_DIR=one\r\nlarp_cache_dir=two\r\n");
    Check(File.ReadAllText(script) == "# LARP_CACHE_DIR then user.env");
    Console.WriteLine("Runner opt-in, new UTF-8, existing UTF-16, comments, separate overrides, reset and concurrent edits passed.");
}
finally { RunnerService.DeleteDirectorySafe(root); }

sealed class Report(Action<(long Done, long Total)> report) : IProgress<(long Done, long Total)>
{
    void IProgress<(long Done, long Total)>.Report((long Done, long Total) value) => report(value);
}
