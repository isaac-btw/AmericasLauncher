// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

static void Check(bool value, string message)
{
    if (!value) throw new InvalidOperationException(message);
}

using var reader = new StreamReader(typeof(ConfigService).Assembly.GetManifestResourceStream("Data/runners.json")!);
var vodka = ConfigService.ParseRunners(reader.ReadToEnd())!.Single(p => p.Id == "vodka");
var steps = VodkaBuild.Steps(vodka).ToArray();
Check(steps.Select(s => s.Command).SequenceEqual(vodka.BuildCommands.Skip(1)), "Wrong commands after folding the target");
Check(steps[0].UseV3 && steps.Skip(1).All(s => !s.UseV3), "Only the Cargo step should request v3");

foreach (var other in new[]
{
    new RunnerProfile { Id = "custom", BuildCommands = vodka.BuildCommands },
    new RunnerProfile { Id = "vodka", BuildCommands = ["set RUSTFLAGS=-C opt-level=2", vodka.BuildCommands[1]] },
    new RunnerProfile { Id = "vodka", BuildCommands = [vodka.BuildCommands[0], "cargo build --release"] }
})
{
    var original = VodkaBuild.Steps(other).ToArray();
    Check(original.All(s => !s.UseV3) && original.Select(s => s.Command).SequenceEqual(other.BuildCommands),
        "Changed another runner or a hand-edited command");
}

const string key = "CARGO_ENCODED_RUSTFLAGS";
const string link = "-Clink-arg=C:\\Build Tools\\exports.obj\u001f-Clink-arg=/EXPORT:D3D12SDKVersion,DATA";
var agility = new Dictionary<string, string?> { [key] = link };
Check(VodkaBuild.CommandEnvironment(false, agility) == agility, "Changed a non-Cargo step");
Check(VodkaBuild.CargoEnvironment(null, false, null, null) == null, "Enabled v3 on an unsupported CPU");
Check(VodkaBuild.CargoEnvironment(agility, false, null, null)?[key] == link, "Lost Agility on an older CPU");
Check(VodkaBuild.CargoEnvironment(null, true, "custom", null) == null, "Replaced inherited RUSTFLAGS");
Check(VodkaBuild.CargoEnvironment(null, true, null, "custom") == null, "Replaced inherited encoded flags");
Check(VodkaBuild.CargoEnvironment(agility, true, "-C opt-level=2", null)?[key] == "-C\u001fopt-level=2\u001f" + link,
    "Failed to combine plain flags with Agility");
Check(VodkaBuild.CargoEnvironment(agility, true, "ignored", "custom")?[key] == "custom\u001f" + link,
    "Encoded flags should take precedence");

// Select Version can download an older release than the one built: the status must not call it newer.
static VodkaSource.State Source(string tag, string builtTag, string head = "b", string built = "a") =>
    new(VodkaSource.Version, tag, "", head, built, builtTag);
Check(VodkaSource.Compare(Source("v0.7.3", "v0.7.5")) == VodkaSource.BuildDifference.Older, "A downgrade was not older");
Check(VodkaSource.Compare(Source("v0.7.5", "v0.7.3")) == VodkaSource.BuildDifference.Newer, "An update was not newer");
Check(VodkaSource.Compare(Source("v0.7.5", "v0.7.5-rc.2")) == VodkaSource.BuildDifference.Newer, "A release was not newer than its rc");
Check(VodkaSource.Compare(Source("v0.7.5-rc.9", "v0.7.5-rc.10")) == VodkaSource.BuildDifference.Older, "rc.9 was not older than rc.10");
Check(VodkaSource.Compare(Source("v0.7.5-rc.2", "v0.7.5-rc.1a")) == VodkaSource.BuildDifference.Older, "A number was not before a label with letters");
Check(VodkaSource.Compare(Source("v0.7.5-rc.1a", "v0.7.5-rc.2")) == VodkaSource.BuildDifference.Newer, "A label with letters was not after a number");
Check(VodkaSource.Compare(Source("", "v0.7.5")) == VodkaSource.BuildDifference.Different, "Experimental source was given an order");
Check(VodkaSource.Compare(Source("v0.7.5", "")) == VodkaSource.BuildDifference.Different, "A build without a tag was given an order");
Check(VodkaSource.Compare(Source("v0.7.5", "v0.7.5")) == VodkaSource.BuildDifference.Different, "A retagged commit was given an order");
Check(VodkaSource.Compare(Source("v0.7.3", "v0.7.5", "a", "A")) == VodkaSource.BuildDifference.None, "The built source still needed a build");
Check(VodkaSource.Compare(Source("v0.7.3", "v0.7.5", "", "a")) == VodkaSource.BuildDifference.None, "No source still needed a build");
Check(VodkaSource.CompareTags("v1.10.0", "v1.9.9") > 0 && VodkaSource.CompareTags("1.2", "v1.2.0") == 0
    && VodkaSource.CompareTags("main", "v1.0.0") == 0, "Wrong tag order");

// Run the bundled command in a fresh shell with a stub Cargo. Never build or download a runner.
var root = Directory.CreateTempSubdirectory("Vodka build ");
try
{
    File.WriteAllText(Path.Combine(root.FullName, "cargo.cmd"), "@echo [%RUSTFLAGS%][%CARGO_ENCODED_RUSTFLAGS%]\r\n");
    string RunCargo(IReadOnlyDictionary<string, string?>? environment)
    {
        var start = new ProcessStartInfo("cmd.exe", "/d /c " + steps[0].Command)
        {
            WorkingDirectory = root.FullName,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        start.Environment["PATH"] = root.FullName;
        start.Environment.Remove("RUSTFLAGS");
        start.Environment.Remove(key);
        if (environment != null) LaunchOptionsService.Apply(start.Environment, environment);
        using var cargo = Process.Start(start)!;
        var flags = cargo.StandardOutput.ReadToEnd().Trim();
        cargo.WaitForExit();
        Check(cargo.ExitCode == 0, "Stub Cargo failed");
        return flags;
    }

    Check(RunCargo(VodkaBuild.CargoEnvironment(agility, true, null, null)) == "[][-C\u001ftarget-cpu=x86-64-v3\u001f" + link + "]",
        "Lost the target or the Agility arguments");
    Check(agility[key] == link, "Modified the original Agility arguments");
    Check(RunCargo(VodkaBuild.CargoEnvironment(null, true, null, null)) == "[-C target-cpu=x86-64-v3][]",
        "Retry without Agility lost the CPU target");
    Console.WriteLine("Vodka build checks passed.");
}
finally
{
    root.Delete(recursive: true);
}
