using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using FaultLens.Application.Abstractions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FaultLens.Infrastructure.AI;

public sealed class OpenAiIncidentTriageService : IIncidentTriageService
{
    private readonly HttpClient _httpClient;
    private readonly OpenAiOptions _options;
    private readonly ILogger<OpenAiIncidentTriageService> _logger;

    public OpenAiIncidentTriageService(
        HttpClient httpClient,
        IOptions<OpenAiOptions> options,
        ILogger<OpenAiIncidentTriageService> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<IncidentTriageResult> TriageAsync(
        IncidentTriageContext context,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            _logger.LogDebug("OpenAi:ApiKey is not configured; using fallback triage for Incident {IncidentId}.", context.IncidentId);
            return BuildFallbackTriage(context);
        }

        var endpoint = $"{_options.BaseUrl.TrimEnd('/')}/chat/completions";
        var prompt = BuildUserPrompt(context);

        var requestPayload = new
        {
            model = _options.ChatModel,
            temperature = 0.2,
            response_format = new { type = "json_object" },
            messages = new object[]
            {
                new
                {
                    role = "system",
                    content = """
                    You are FaultLens, an incident triage assistant for backend engineering teams.
                    Analyze the incident context, recent deployment, and matching runbook.
                    Respond strictly as a JSON object with two keys:
                    - "triageSummary": concise 1-2 sentence operational summary and immediate next check.
                    - "rootCauseSummary": concise 1-2 sentence assessment of the most likely root cause based on evidence (never invent facts missing from context).
                    """
                },
                new
                {
                    role = "user",
                    content = prompt
                }
            }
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
                    "OpenAI chat completion failed with status {StatusCode} for Incident {IncidentId}: {Body}",
                    (int)response.StatusCode,
                    context.IncidentId,
                    errorBody);
                return BuildFallbackTriage(context);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

            var content = doc.RootElement
                .GetProperty("choices")[0]
                .GetProperty("message")
                .GetProperty("content")
                .GetString();

            if (string.IsNullOrWhiteSpace(content))
            {
                return BuildFallbackTriage(context);
            }

            using var parsedDoc = JsonDocument.Parse(content);
            var root = parsedDoc.RootElement;

            var triageSummary = root.TryGetProperty("triageSummary", out var triageProp)
                ? triageProp.GetString()
                : null;

            var rootCauseSummary = root.TryGetProperty("rootCauseSummary", out var causeProp)
                ? causeProp.GetString()
                : null;

            if (string.IsNullOrWhiteSpace(triageSummary) || string.IsNullOrWhiteSpace(rootCauseSummary))
            {
                return BuildFallbackTriage(context);
            }

            return new IncidentTriageResult(
                TriageSummary: triageSummary.Trim(),
                RootCauseSummary: rootCauseSummary.Trim());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Error during AI triage for Incident {IncidentId}; using fallback.", context.IncidentId);
            return BuildFallbackTriage(context);
        }
    }

    private static string BuildUserPrompt(IncidentTriageContext context)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Service: {context.ServiceName}");
        sb.AppendLine($"Environment: {context.Environment}");
        sb.AppendLine($"Severity: {context.Severity}");
        sb.AppendLine($"Linked log count: {context.LinkedLogCount}");
        sb.AppendLine($"Occurred at (UTC): {context.OccurredAt:O}");
        sb.AppendLine($"Title: {context.Title}");
        sb.AppendLine($"Sample message: {context.SampleMessage}");

        if (!string.IsNullOrWhiteSpace(context.SampleStackTrace))
        {
            var trimmedStack = context.SampleStackTrace.Length > 1500
                ? context.SampleStackTrace[..1500] + "..."
                : context.SampleStackTrace;
            sb.AppendLine($"Sample stack trace:\n{trimmedStack}");
        }

        if (!string.IsNullOrWhiteSpace(context.LatestDeploymentVersion))
        {
            sb.AppendLine(
                $"Latest deployment: version {context.LatestDeploymentVersion}" +
                (string.IsNullOrWhiteSpace(context.LatestDeploymentCommitSha) ? "" : $" (commit {context.LatestDeploymentCommitSha})") +
                (context.LatestDeploymentAt.HasValue ? $" at {context.LatestDeploymentAt:O}" : ""));
        }

        if (!string.IsNullOrWhiteSpace(context.MatchedRunbookTitle))
        {
            sb.AppendLine($"Closest runbook: {context.MatchedRunbookTitle}");
            if (!string.IsNullOrWhiteSpace(context.MatchedRunbookResolution))
            {
                sb.AppendLine($"Runbook steps: {context.MatchedRunbookResolution}");
            }
        }

        return sb.ToString();
    }

    private static IncidentTriageResult BuildFallbackTriage(IncidentTriageContext context)
    {
        var deploymentNote = !string.IsNullOrWhiteSpace(context.LatestDeploymentVersion)
            ? $" Recent deployment {context.LatestDeploymentVersion} may be related."
            : string.Empty;

        var runbookNote = !string.IsNullOrWhiteSpace(context.MatchedRunbookTitle)
            ? $" Closest matching runbook: '{context.MatchedRunbookTitle}'."
            : string.Empty;

        var triageSummary =
            $"{context.Severity} incident in {context.ServiceName} ({context.Environment}) with {context.LinkedLogCount} linked log(s).{runbookNote}";

        var rootCauseSummary =
            $"Observed error '{context.SampleMessage}'.{deploymentNote} Manual inspection of logs and dependencies is required (fallback triage without LLM response).";

        return new IncidentTriageResult(triageSummary, rootCauseSummary);
    }
}