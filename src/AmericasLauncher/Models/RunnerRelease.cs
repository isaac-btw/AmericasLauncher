// SPDX-License-Identifier: GPL-2.0-only
namespace AmericasLauncher.Models;

public enum ReleaseChannel { Stable, Experimental }

public sealed class RunnerReleasePolicy
{
    public ReleaseChannel Channel { get; set; } = ReleaseChannel.Stable;
    public string? PinnedTag { get; set; }
    public bool ExperimentalAcknowledged { get; set; }
}

public sealed record ReleaseArtifact(long? ReleaseId, string Tag, bool Prerelease,
    DateTimeOffset PublishedAt, string ReleaseUrl, long? AssetId, string Name,
    string DownloadUrl, long? Size, string? UpdatedAt, string? Digest)
{
    public bool Classified { get; init; } = true;
    public string Label => Classified ? Tag + (Prerelease ? " (Experimental)" : " (Stable)") : Tag;
    public override string ToString() => Label;
}

public enum ArtifactStatus { Unknown, Unchanged, NewRelease, ChangedArtifact, Pinned }

public static class ReleaseSelection
{
    public static IEnumerable<ReleaseArtifact> ForChannel(IEnumerable<ReleaseArtifact> releases, ReleaseChannel channel) =>
        releases.Where(r => channel == ReleaseChannel.Experimental || !r.Prerelease);

    public static ReleaseArtifact? Latest(IEnumerable<ReleaseArtifact> releases, RunnerReleasePolicy policy) =>
        ForChannel(releases, policy.Channel).FirstOrDefault(r => policy.PinnedTag == null || r.Tag == policy.PinnedTag);

    public static ArtifactStatus Compare(ReleaseArtifact? installed, ReleaseArtifact candidate, RunnerReleasePolicy policy)
    {
        if (policy.PinnedTag != null && candidate.Tag != policy.PinnedTag) return ArtifactStatus.Pinned;
        if (installed == null) return ArtifactStatus.Unknown;
        if (installed.Tag != candidate.Tag) return ArtifactStatus.NewRelease;
        if ((installed.ReleaseId != null && candidate.ReleaseId != null && installed.ReleaseId != candidate.ReleaseId) ||
            (installed.AssetId != null && candidate.AssetId != null && installed.AssetId != candidate.AssetId) ||
            (installed.Size != null && candidate.Size != null && installed.Size != candidate.Size) ||
            (installed.UpdatedAt != null && candidate.UpdatedAt != null && installed.UpdatedAt != candidate.UpdatedAt) ||
            (installed.Digest != null && candidate.Digest != null && !string.Equals(installed.Digest, candidate.Digest, StringComparison.OrdinalIgnoreCase)))
            return ArtifactStatus.ChangedArtifact;
        // A tag/URL alone cannot establish that the installed artifact is unchanged.
        if (installed.AssetId == null || candidate.AssetId == null || installed.Size == null || candidate.Size == null ||
            installed.UpdatedAt == null || candidate.UpdatedAt == null ||
            (installed.Digest == null) != (candidate.Digest == null)) return ArtifactStatus.Unknown;
        return ArtifactStatus.Unchanged;
    }
}
