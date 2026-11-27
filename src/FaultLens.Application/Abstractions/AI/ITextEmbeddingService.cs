namespace FaultLens.Application.Abstractions.AI;

public interface ITextEmbeddingService
{
    Task<float[]?> GenerateEmbeddingAsync(
        string text,
        CancellationToken cancellationToken = default);
}