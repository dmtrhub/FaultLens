using FaultLens.Domain.Common;

namespace FaultLens.Domain.Entities;

public sealed class ReleaseDeployment : BaseEntity
{
    public ReleaseDeployment()
    {
    }

    public required string ServiceName { get; set; }
    public required string Environment { get; set; }
    public required string Version { get; set; }
    public string? CommitSha { get; set; }
    public string? ChangeSummary { get; set; }
    public DateTimeOffset DeployedAt { get; set; }
}
