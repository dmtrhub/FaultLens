using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using FaultLens.Application.Abstractions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FaultLens.Infrastructure.AI;

public sealed class OpenAiTextEmbeddingService : ITextEmbeddingService
{
    private readonly HttpClient _httpClient;
    private readonly OpenAiOptions _options;
    private readonly ILogger<OpenAiTextEmbeddingService> _logger;

    public OpenAiTextEmbeddingService(
        HttpClient httpClient,
        IOptions<OpenAiOptions> options,
        ILogger<OpenAiTextEmbeddingService> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<float[]?> GenerateEmbeddingAsync(
        string text,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            _logger.LogDebug("OpenAi:ApiKey is not configured; skipping embedding generation.");
            return null;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var endpoint = $"{_options.BaseUrl.TrimEnd('/')}/embeddings";
        var requestPayload = new
        {
            model = _options.EmbeddingModel,
            input = text
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        request.Content = new StringContent(
            JsonSerializer.Serialize(requestPayload),
            Encoding.UTF8,
            "application/json");

        try
        {
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogWarning(
                    "OpenAI embeddings request failed with status {StatusCode}: {Body}",
                    (int)response.StatusCode,
                    errorBody);
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

            var dataArray = doc.RootElement.GetProperty("data");
            if (dataArray.GetArrayLength() == 0)
            {
                return null;
            }

            var embeddingElement = dataArray[0].GetProperty("embedding");
            var result = new float[embeddingElement.GetArrayLength()];
            var index = 0;

            foreach (var item in embeddingElement.EnumerateArray())
            {
                result[index++] = item.GetSingle();
            }

            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Error while calling OpenAI embeddings endpoint; continuing without embedding.");
            return null;
        }
    }
}