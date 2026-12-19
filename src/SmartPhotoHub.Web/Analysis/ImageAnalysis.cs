using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace SmartPhotoHub.Web.Analysis;

public interface IImageAnalyzer
{
    Task<AnalysisResult> AnalyzeAsync(byte[] bytes, CancellationToken ct);
}
public sealed record AnalysisResult(string Description, double? DescriptionConfidence, IReadOnlyList<AnalysisTag> Tags, string Provider);
public sealed record AnalysisTag(string Name, double Confidence);

public sealed class LocalImageAnalyzer(HttpClient http) : IImageAnalyzer
{
    public async Task<AnalysisResult> AnalyzeAsync(byte[] bytes, CancellationToken ct)
    {
        using var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var response = await http.PostAsync("analyze", file, ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<AnalysisResult>(cancellationToken: ct);
        return result is null ? throw new InvalidOperationException("Локальна модель не повернула результат.") :
            result with { Provider = "Local" };
    }
}
