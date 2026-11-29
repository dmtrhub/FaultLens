using FaultLens.Application.Abstractions.AI;

namespace FaultLens.IntegrationTests;

internal sealed class FakeDeterministicEmbeddingService : ITextEmbeddingService
{
    public Task<float[]?> GenerateEmbeddingAsync(string text, CancellationToken cancellationToken = default)
    {
        var vector = new float[768];
        var seed = unchecked((text ?? string.Empty).GetHashCode());

        for (var i = 0; i < vector.Length; i++)
        {
            var value = Math.Sin(seed + (i * 0.137));
            vector[i] = (float)value;
        }

        var norm = Math.Sqrt(vector.Sum(x => (double)x * x));
        if (norm > 0)
        {
            for (var i = 0; i < vector.Length; i++)
            {
                vector[i] = (float)(vector[i] / norm);
            }
        }

        return Task.FromResult<float[]?>(vector);
    }
}