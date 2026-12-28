namespace Fuse.AgentProtocol;

/// <summary>Allowlisted metadata only. Never forward the Docker response or its labels wholesale.</summary>
public sealed record DockerWorkload(string ContainerId, string Name, string Image, string? Project = null,
    string? Service = null, Guid? InstanceId = null, bool InvalidHint = false)
{
    public bool IsValid() =>
        ContainerId is { Length: 64 } && ContainerId.All(char.IsAsciiHexDigitLower) &&
        Identifier(Name) && (Project is null || Identifier(Project)) && (Service is null || Identifier(Service)) &&
        Image is { Length: > 0 and <= 320 } && Image.All(c => char.IsAsciiLetterOrDigit(c) || "._-/:@[]".Contains(c)) &&
        InstanceId != Guid.Empty && !(InvalidHint && InstanceId.HasValue);

    private static bool Identifier(string? value) => value is { Length: > 0 and <= 128 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-');
}

public sealed record DockerReport(string Coverage, DockerWorkload[] Items)
{
    public const int MaxItems = 50;

    public bool IsValid() => Items is { Length: <= MaxItems } &&
        (Coverage is "complete" or "limited" || (Coverage == "unavailable" && Items.Length == 0)) &&
        Items.All(w => w is not null && w.IsValid()) &&
        Items.Select(w => w.ContainerId).Distinct(StringComparer.Ordinal).Count() == Items.Length;
}
