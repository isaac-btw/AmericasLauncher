// SPDX-License-Identifier: GPL-2.0-only
using AmericasLauncher.Services;

static void Check(bool condition, string reason)
{
    if (!condition) throw new InvalidOperationException(reason);
}

var root = Directory.CreateTempSubdirectory("storage-scan-");
try
{
    var runner = root.CreateSubdirectory("runner é");
    var cache = runner.CreateSubdirectory("cache");
    var pipelines = cache.CreateSubdirectory("pipelines");
    var file = Path.Combine(pipelines.FullName, "compiled.bin");
    File.WriteAllBytes(file, new byte[100]);
    File.WriteAllBytes(Path.Combine(cache.FullName, "shader"), new byte[20]);
    File.WriteAllBytes(Path.Combine(runner.FullName, "build"), new byte[30]);
    File.WriteAllBytes(Path.Combine(runner.CreateSubdirectory("cache-old").FullName, "other"), new byte[40]);

    var scan = new StorageScan();
    Check(scan.Measure(Path.Combine(root.FullName, "missing")) == null, "Missing folder reported as empty");
    Check(scan.Measure(root.CreateSubdirectory("empty").FullName) == 0, "Empty folder missing");
    Check(scan.Measure(pipelines.FullName + Path.DirectorySeparatorChar) == 100, "Incorrect pipeline size");
    // A change between visits distinguishes reuse from a second traversal of the child.
    File.WriteAllBytes(file, new byte[200]);
    Check(scan.Measure(pipelines.FullName) == 100, "Duplicate path was scanned again");
    Check(scan.Measure(cache.FullName) == 120, "Pipeline subtree counted twice or rescanned");
    Check(scan.Measure(runner.FullName) == 190, "A sibling was skipped or a nested cache counted twice");
    Check(new StorageScan().Measure(runner.FullName) == 290, "Refresh reused a previous result");

    using var cancel = new CancellationTokenSource();
    var stopped = new StorageScan(cancel.Token);
    cancel.Cancel();
    try
    {
        stopped.Measure(runner.FullName);
        throw new Exception("Cancelled scan continued");
    }
    catch (OperationCanceledException ex) when (ex.CancellationToken == cancel.Token) { }

    var link = Path.Combine(runner.FullName, "linked");
    var other = root.CreateSubdirectory("unrelated");
    File.WriteAllBytes(Path.Combine(other.FullName, "keep"), new byte[900]);
    try { Directory.CreateSymbolicLink(link, other.FullName); }
    catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
    {
        Console.WriteLine("Skipped link checks because directory links are unavailable.");
    }
    if (Directory.Exists(link))
    {
        Check(new StorageScan().Measure(link) == null, "Followed a linked root");
        Check(new StorageScan().Measure(runner.FullName) == 290, "Followed a linked subdirectory");
        Console.WriteLine("Linked roots and nested links skipped.");
    }
    Console.WriteLine("Storage totals, nesting, reuse, missing and empty folders, refresh and cancellation passed.");
}
finally { root.Delete(recursive: true); }
