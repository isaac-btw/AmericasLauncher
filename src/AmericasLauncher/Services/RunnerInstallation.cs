// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AmericasLauncher.Models;

namespace AmericasLauncher.Services;

public sealed class RunnerSnapshot
{
    public string Id { get; set; } = "";
    public string Tag { get; set; } = "";
    public string Executable { get; set; } = "";
    public ReleaseArtifact? Artifact { get; set; }
    public string? DownloadSha256 { get; set; }
    public Dictionary<string, string> Files { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class RunnerInstallationState
{
    public string TransactionId { get; set; } = "";
    public RunnerSnapshot? Installed { get; set; }
    public RunnerSnapshot? Previous { get; set; }
}

public sealed class RunnerTransaction
{
    public string Id { get; set; } = "";
    public RunnerSnapshot Before { get; set; } = new();
    public string[] AffectedFiles { get; set; } = [];
}

/// <summary>
/// Only distribution-owned files are touched. Backups and a write-ahead journal survive process interruption.
/// Configuration, profiles, saves and caches are neither snapshotted nor restored.
/// </summary>
public sealed class RunnerInstallation
{
    private readonly RunnerDistribution _distribution;
    private readonly string _target;
    private readonly string _storage;
    private readonly Action<string>? _fault; // deterministic failure injection; no production caller
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public RunnerInstallation(RunnerDistribution distribution, string target, string storageRoot, Action<string>? fault = null)
    {
        _distribution = distribution;
        _target = Path.GetFullPath(target);
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(_target.ToUpperInvariant())));
        _storage = Path.Combine(storageRoot, distribution.Id, key);
        _fault = fault;
    }

    private string StateFile => Path.Combine(_storage, "state.json");
    private string JournalFile => Path.Combine(_storage, "transaction.json");
    public string NewStagingDirectory()
    {
        RejectLinks(_storage);
        Directory.CreateDirectory(_storage);
        return Path.Combine(_storage, "stage-" + Guid.NewGuid().ToString("N"));
    }

    public void CleanStaging(string path)
    {
        var full = Path.GetFullPath(path);
        if (Path.GetDirectoryName(full) != _storage || !Path.GetFileName(full).StartsWith("stage-", StringComparison.Ordinal))
            throw new InvalidOperationException("Not an owned staging directory.");
        RejectLinks(full);
        try { if (Directory.Exists(full)) Directory.Delete(full, recursive: true); } catch (IOException) { /* retry cleanup manually */ }
    }

    private FileStream Lock()
    {
        RejectLinks(_storage);
        Directory.CreateDirectory(_storage);
        return new FileStream(Path.Combine(_storage, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    public RunnerInstallationState Read()
    {
        using var guard = Lock();
        Recover();
        return ReadState();
    }

    private RunnerInstallationState ReadState() => File.Exists(StateFile)
        ? JsonSerializer.Deserialize<RunnerInstallationState>(File.ReadAllText(StateFile)) ?? throw new InvalidDataException("Invalid installation state.")
        : new();

    public void Activate(string payload, ReleaseArtifact artifact, string sha256, string legacyTag)
    {
        using var guard = Lock();
        Recover();
        var state = ReadState();
        var names = Directory.GetFiles(payload).Select(Path.GetFileName).Cast<string>().ToArray();
        if (names.Length == 0 || names.Any(n => !_distribution.ManagedFiles.Contains(n, StringComparer.OrdinalIgnoreCase)))
            throw new InvalidDataException("Unexpected payload.");
        var executable = _distribution.Zip ? _distribution.RequiredFiles[0] : artifact.Name;
        foreach (var name in _distribution.Zip ? _distribution.RequiredFiles : new[] { executable })
            RunnerArtifactValidator.VerifyExecutable(Path.Combine(payload, name));
        var next = Snapshot(payload, names, artifact.Tag, executable, artifact, sha256);
        var oldExe = state.Installed?.Executable ?? (_distribution.Id == "nvidia" && !File.Exists(Path.Combine(_target, "darner.exe")) ? "victory.exe" : executable);
        var before = Snapshot(_target, _distribution.ManagedFiles, state.Installed?.Tag ?? legacyTag, oldExe,
            state.Installed?.Artifact, state.Installed?.DownloadSha256);
        Apply(before, next);
    }

    public void Rollback()
    {
        using var guard = Lock();
        Recover();
        var state = ReadState();
        var previous = state.Previous ?? throw new InvalidOperationException("No previous installation is available.");
        VerifySnapshot(previous);
        var current = state.Installed ?? throw new InvalidOperationException("No active installation.");
        // Preserve the actual current binaries as the next rollback point, but never snapshot user data.
        var before = Snapshot(_target, _distribution.ManagedFiles, current.Tag, current.Executable, current.Artifact, current.DownloadSha256);
        Apply(before, previous);
    }

    private void Apply(RunnerSnapshot before, RunnerSnapshot next)
    {
        VerifySnapshot(next);
        RejectLinks(_target);
        Directory.CreateDirectory(_target);
        var affected = before.Files.Keys.Union(next.Files.Keys, StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var name in affected) CheckTarget(name);
        var transaction = new RunnerTransaction { Id = Guid.NewGuid().ToString("N"), Before = before, AffectedFiles = affected };
        AtomicJson(JournalFile, transaction);
        try
        {
            foreach (var name in affected)
            {
                _fault?.Invoke("before:" + name);
                RestoreFile(next, name);
                _fault?.Invoke("after:" + name);
            }
            _fault?.Invoke("commit");
            AtomicJson(StateFile, new RunnerInstallationState
            {
                TransactionId = transaction.Id, Installed = next,
                Previous = before.Files.ContainsKey(before.Executable) && _distribution.RequiredFiles.All(before.Files.ContainsKey) ? before : null
            });
        }
        catch
        {
            // If recovery itself fails (e.g. a locked executable), retain the journal and block launches until retried.
            Recover();
            throw;
        }
        // State commit is the transaction boundary. A leftover journal is harmless and resolved on the next read.
        try { File.Delete(JournalFile); } catch (IOException) { }
    }

    private void Recover()
    {
        if (!File.Exists(JournalFile)) return;
        var journal = JsonSerializer.Deserialize<RunnerTransaction>(File.ReadAllText(JournalFile))
            ?? throw new InvalidDataException("Invalid recovery journal.");
        if (ReadState().TransactionId != journal.Id)
        {
            VerifySnapshot(journal.Before, requireExecutable: false);
            foreach (var name in journal.AffectedFiles) RestoreFile(journal.Before, name);
        }
        File.Delete(JournalFile);
    }

    private RunnerSnapshot Snapshot(string source, IEnumerable<string> names, string tag, string executable, ReleaseArtifact? artifact, string? hash)
    {
        var snapshot = new RunnerSnapshot { Id = Guid.NewGuid().ToString("N"), Tag = tag, Executable = executable, Artifact = artifact, DownloadSha256 = hash };
        var directory = SnapshotDirectory(snapshot);
        RejectLinks(directory);
        Directory.CreateDirectory(directory);
        foreach (var rawName in names)
        {
            CheckName(rawName);
            var name = _distribution.ManagedFiles.Single(n => string.Equals(n, rawName, StringComparison.OrdinalIgnoreCase));
            var file = Path.Combine(source, rawName);
            if (!File.Exists(file)) continue;
            RejectLinks(file);
            var copy = Path.Combine(directory, name);
            File.Copy(file, copy);
            snapshot.Files[name] = Hash(copy);
        }
        return snapshot;
    }

    private void VerifySnapshot(RunnerSnapshot snapshot, bool requireExecutable = true)
    {
        var directory = SnapshotDirectory(snapshot);
        foreach (var (name, expected) in snapshot.Files)
        {
            CheckName(name);
            var file = Path.Combine(directory, name);
            RejectLinks(file);
            if (Hash(file) != expected) throw new InvalidDataException("Backup integrity check failed.");
        }
        if (requireExecutable)
        {
            CheckName(snapshot.Executable);
            if (!snapshot.Files.ContainsKey(snapshot.Executable)) throw new InvalidDataException("Backup has no executable.");
            RunnerArtifactValidator.VerifyExecutable(Path.Combine(directory, snapshot.Executable));
            foreach (var name in _distribution.RequiredFiles)
            {
                if (!snapshot.Files.ContainsKey(name)) throw new InvalidDataException("Backup is missing a required runner file.");
                RunnerArtifactValidator.VerifyExecutable(Path.Combine(directory, name));
            }
        }
    }

    private string SnapshotDirectory(RunnerSnapshot snapshot)
    {
        if (!Guid.TryParseExact(snapshot.Id, "N", out _)) throw new InvalidDataException("Invalid backup identifier.");
        return Path.Combine(_storage, "snapshots", snapshot.Id);
    }

    private void RestoreFile(RunnerSnapshot snapshot, string name)
    {
        CheckTarget(name);
        var target = Path.Combine(_target, name);
        if (!snapshot.Files.ContainsKey(name)) { File.Delete(target); return; }
        // Atomic replacement on the target volume. The game directory itself is never renamed or deleted.
        var part = Path.Combine(_target, ".americas-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.Copy(Path.Combine(SnapshotDirectory(snapshot), name), part);
            File.Move(part, target, overwrite: true);
        }
        finally { if (File.Exists(part)) File.Delete(part); }
    }

    private void CheckName(string name)
    {
        if (!_distribution.ManagedFiles.Contains(name, StringComparer.OrdinalIgnoreCase)) throw new InvalidDataException("Unmanaged file in transaction.");
    }
    private void CheckTarget(string name) { CheckName(name); RejectLinks(Path.Combine(_target, name)); }
    private static void RejectLinks(string path)
    {
        for (var current = Path.GetFullPath(path); current != null; current = Path.GetDirectoryName(current))
            if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Runner transactions do not follow symbolic links or junctions.");
    }
    private static string Hash(string path) { using var file = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(file)); }
    private static void AtomicJson<T>(string path, T value)
    {
        var part = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var file = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { JsonSerializer.Serialize(file, value, JsonOptions); file.Flush(flushToDisk: true); }
            File.Move(part, path, overwrite: true);
        }
        finally { if (File.Exists(part)) File.Delete(part); }
    }
}
