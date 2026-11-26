using FaultLens.Domain.Common;
using Pgvector;

namespace FaultLens.Domain.Entities;

public sealed class RunbookEntry : BaseEntity
{
    public RunbookEntry()
    {
    }

    public required string Title { get; set; }
    public required string Symptoms { get; set; }
    public required string ResolutionSteps { get; set; }
    public Vector? Embedding { get; set; }
}
