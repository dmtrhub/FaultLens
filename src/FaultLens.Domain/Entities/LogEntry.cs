using FaultLens.Domain.Common;
using FaultLens.Domain.Enums;

namespace FaultLens.Domain.Entities;

public sealed class LogEntry : BaseEntity
{
    public LogEntry()
    {
    }

    public required string ServiceName { get; set; }
    public required string Environment { get; set; }
    public LogSeverity Severity { get; set; }
    public required string Message { get; set; }
    public string? StackTrace { get; set; }
    public string? PayloadJson { get; set; }
    public required string FingerprintHash { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}
