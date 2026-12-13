// SPDX-License-Identifier: GPL-2.0-only
using AmericasLauncher.Services;
using System.Security.AccessControl;
using System.Security.Principal;

static void Check(bool condition, string reason)
{
    if (!condition) throw new InvalidOperationException(reason);
}

static StorageSize Measured(long bytes) => new(FolderState.Available, bytes);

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
    Check(scan.Measure(Path.Combine(root.FullName, "missing")).State == FolderState.Missing, "Missing folder reported as empty");
    Check(scan.Measure(root.CreateSubdirectory("empty").FullName) == Measured(0), "Empty folder missing");
    Check(scan.Measure(file).State == FolderState.Unavailable, "A file in place of a folder looked missing");
    Check(scan.Measure("invalid\0path").State == FolderState.Unavailable, "Invalid path looked missing");
    Check(scan.Measure(pipelines.FullName + Path.DirectorySeparatorChar) == Measured(100), "Incorrect pipeline size");
    // A change between visits distinguishes reuse from a second traversal of the child.
    File.WriteAllBytes(file, new byte[200]);
    Check(scan.Measure(pipelines.FullName) == Measured(100), "Duplicate path was scanned again");
    Check(scan.Measure(cache.FullName) == Measured(120), "Pipeline subtree counted twice or rescanned");
    Check(scan.Measure(runner.FullName) == Measured(190), "A sibling was skipped or a nested cache counted twice");
    Check(new StorageScan().Measure(runner.FullName) == Measured(290), "Refresh reused a previous result");

    if (OperatingSystem.IsWindows())
    {
        // Deny only listing this temporary directory. File attributes remain visible.
        using var identity = WindowsIdentity.GetCurrent();
        var permissions = pipelines.GetAccessControl(AccessControlSections.Access);
        var previous = permissions.GetSecurityDescriptorBinaryForm();
        permissions.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.ListDirectory, AccessControlType.Deny));
        try
        {
            pipelines.SetAccessControl(permissions);
            var denied = new StorageScan();
            Check(StorageScan.CheckFolder(pipelines.FullName) == FolderState.Unavailable, "Unreadable root looked available");
            Check(denied.Measure(pipelines.FullName).State == FolderState.Unavailable, "Denied listing returned a size");
            Check(denied.Measure(cache.FullName).State == FolderState.Unavailable, "Partial cache size accepted");
            Check(denied.Measure(runner.FullName).State == FolderState.Unavailable, "Partial runner size accepted");
            Check(denied.Measure(Path.Combine(runner.FullName, "cache-old")) == Measured(40), "One failure blocked a sibling");
        }
        finally
        {
            permissions.SetSecurityDescriptorBinaryForm(previous, AccessControlSections.Access);
            pipelines.SetAccessControl(permissions);
        }
        Check(StorageScan.CheckFolder(pipelines.FullName) == FolderState.Available, "Folder stayed unavailable");
        Check(new StorageScan().Measure(runner.FullName) == Measured(290), "Refresh did not recover from denied access");
        Console.WriteLine("Denied listing, partial size rejection, sibling isolation and recovery passed.");
    }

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
        Check(StorageScan.CheckFolder(link) == FolderState.Available, "A readable linked folder cannot be opened");
        var size = new StorageScan().Measure(link, _ => throw new Exception("Inspected a linked runner for cleanup"));
        Check(size.State == FolderState.Linked, "Followed a linked root or showed it as missing");
        Check(new StorageScan().Measure(runner.FullName) == Measured(290), "Followed a linked subdirectory");
        Console.WriteLine("Linked roots and nested links skipped.");
    }
    Console.WriteLine("Storage totals, nesting, reuse, missing and empty folders, refresh and cancellation passed.");
}
finally { root.Delete(recursive: true); }
