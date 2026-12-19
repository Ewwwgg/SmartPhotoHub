using Azure;
using Azure.AI.Vision.ImageAnalysis;

namespace SmartPhotoHub.Web.Analysis;

public sealed class AzureImageAnalyzer : IImageAnalyzer
{
    private readonly ImageAnalysisClient? client;

    public AzureImageAnalyzer(IConfiguration config)
    {
        var key = config["Vision:ApiKey"];
        if (string.IsNullOrWhiteSpace(key)
            || !Uri.TryCreate(config["Vision:Endpoint"], UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsDefaultPort
            || uri.UserInfo.Length != 0
            || uri.AbsolutePath != "/"
            || uri.Query.Length != 0
            || uri.Fragment.Length != 0
            || !uri.IdnHost.EndsWith(".cognitiveservices.azure.com", StringComparison.OrdinalIgnoreCase)
            || uri.IdnHost.Count(c => c == '.') != 3)
            return;

        var options = new ImageAnalysisClientOptions();
        options.Diagnostics.IsLoggingContentEnabled = false;
        options.Retry.MaxRetries = 0;
        client = new ImageAnalysisClient(uri, new AzureKeyCredential(key), options);
    }

    internal AzureImageAnalyzer(ImageAnalysisClient testableClient) => client = testableClient;

    public async Task<AnalysisResult> AnalyzeAsync(byte[] bytes, CancellationToken ct)
    {
        if (client is null)
            throw new InvalidOperationException("Azure AI Vision не налаштовано. Перевірте HTTPS endpoint і секрет.");

        // The SDK has a lower payload ceiling than the local upload mode.
        if (bytes.Length > 6_000_000)
            throw new InvalidOperationException("Оброблене фото завелике для Azure AI Vision. Зменшіть файл.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        ImageAnalysisResult result;
        try
        {
            result = (await client.AnalyzeAsync(BinaryData.FromBytes(bytes),
                VisualFeatures.Caption | VisualFeatures.Tags,
                new ImageAnalysisOptions { Language = "en", GenderNeutralCaption = true },
                timeout.Token)).Value;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException("Azure AI Vision не відповів вчасно. Спробуйте пізніше.");
        }
        catch (RequestFailedException ex)
        {
            // Do not log SDK exception messages or response bodies; they are not UI data.
            throw new InvalidOperationException(ex.Status switch
            {
                400 => "Azure AI Vision не прийняв зображення або Caption недоступний у регіоні ресурсу.",
                401 or 403 => "Azure AI Vision відхилив доступ. Перевірте конфігурацію ресурсу.",
                429 => "Досягнуто ліміту Azure AI Vision. Спробуйте пізніше.",
                _ => "Azure AI Vision тимчасово недоступний."
            });
        }

        var caption = result.Caption;
        if (caption is null || string.IsNullOrWhiteSpace(caption.Text))
            throw new InvalidOperationException("Azure AI Vision не повернув опис для цього фото.");

        IReadOnlyList<AnalysisTag> tags = result.Tags?.Values
            .Where(t => !string.IsNullOrWhiteSpace(t.Name) && t.Confidence is >= 0 and <= 1)
            .OrderByDescending(t => t.Confidence)
            .Select(t => new AnalysisTag(t.Name, t.Confidence))
            .DistinctBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .Take(25)
            .ToArray() ?? [];

        return new AnalysisResult(caption.Text, caption.Confidence is >= 0 and <= 1
            ? caption.Confidence : null, tags, "Azure");
    }
}
