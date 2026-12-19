using SkiaSharp;
using SmartPhotoHub.Web.Analysis;
using SmartPhotoHub.Web.Data;
using SmartPhotoHub.Web.Models;

namespace SmartPhotoHub.Web.Services;

public sealed class InvalidPhotoException(string message) : Exception(message);
public sealed class PhotoAnalysisUnavailableException : Exception;

public sealed class GalleryWriter(GalleryDb db, IImageAnalyzer analyzer, ILogger<GalleryWriter> logger)
{
    public const int MaxUpload = 8 * 1024 * 1024;
    private const int MaxPixels = 12_000_000;

    public async Task<Photo> AddAsync(Stream source, long length, string fileName, string? demoKey, CancellationToken ct)
    {
        var name = Path.GetFileName(fileName.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200 || name.Any(char.IsControl))
            throw new InvalidPhotoException("Назва файлу недійсна або надто довга.");
        if (length is < 1 or > MaxUpload)
            throw new InvalidPhotoException("Виберіть непорожній файл розміром не більше 8 МБ.");
        var extension = Path.GetExtension(name).ToLowerInvariant();
        if (extension is not (".jpg" or ".jpeg" or ".png"))
            throw new InvalidPhotoException("Підтримуються лише файли JPEG і PNG.");

        using var input = new MemoryStream((int)length);
        await source.CopyToAsync(input, ct);
        if (input.Length != length) throw new InvalidPhotoException("Не вдалося прочитати файл.");
        using var data = SKData.CreateCopy(input.ToArray());
        using var codec = SKCodec.Create(data);
        if (codec is null) throw new InvalidPhotoException("Файл пошкоджено або його формат не підтримується.");
        var isJpeg = codec.EncodedFormat == SKEncodedImageFormat.Jpeg;
        var isPng = codec.EncodedFormat == SKEncodedImageFormat.Png;
        if ((!isJpeg || extension is not (".jpg" or ".jpeg")) && (!isPng || extension != ".png"))
            throw new InvalidPhotoException("Вміст файлу не відповідає розширенню JPEG або PNG.");
        if (codec.FrameCount > 1) throw new InvalidPhotoException("Анімовані зображення не підтримуються.");
        var info = codec.Info;
        if (info.Width <= 50 || info.Height <= 50 || (long)info.Width * info.Height > MaxPixels)
            throw new InvalidPhotoException("Розміри фото: більше 50 × 50 та до 12 мегапікселів.");
        var spec = new SKImageInfo(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var decoded = new SKBitmap(spec);
        if (codec.GetPixels(spec, decoded.GetPixels()) != SKCodecResult.Success)
            throw new InvalidPhotoException("Не вдалося декодувати вміст зображення.");
        var scale = 1600.0 / Math.Max(decoded.Width, decoded.Height);
        using var resized = scale < 1
            ? decoded.Resize(new SKImageInfo((int)(decoded.Width * scale), (int)(decoded.Height * scale), spec.ColorType,
                spec.AlphaType), new SKSamplingOptions(SKFilterMode.Linear))
            : null;
        if (scale < 1 && resized is null) throw new InvalidPhotoException("Не вдалося зменшити зображення.");
        var normalized = resized ?? decoded;
        if (normalized.Width <= 50 || normalized.Height <= 50)
            throw new InvalidPhotoException("Фото надто вузьке для аналізу після зменшення.");
        using var stripped = normalized.Encode(isJpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, 85);
        if (stripped is null || stripped.Size > MaxUpload)
            throw new InvalidPhotoException("Не вдалося підготувати зображення в межах 8 МБ.");
        var bytes = stripped.ToArray();
        var mimeType = isJpeg ? "image/jpeg" : "image/png";

        AnalysisResult analyzed;
        try
        {
            analyzed = await analyzer.AnalyzeAsync(bytes, ct);
            if (string.IsNullOrWhiteSpace(analyzed.Description) || analyzed.Tags is null)
                throw new InvalidOperationException("Incomplete image analysis.");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is not OutOfMemoryException)
        {
            logger.LogWarning("Image analysis failed ({ErrorType}); no photo was saved.", ex.GetType().Name);
            throw new PhotoAnalysisUnavailableException();
        }

        var description = analyzed.Description.Trim();
        var photo = new Photo
        {
            StorageId = Guid.NewGuid(), FileName = name, ImageBytes = bytes, MimeType = mimeType,
            UploadedAt = DateTimeOffset.UtcNow, Description = description.Length > 1000 ? description[..1000] : description,
            DescriptionConfidence = analyzed.DescriptionConfidence is >= 0 and <= 1 ? analyzed.DescriptionConfidence : null,
            Provider = analyzed.Provider.StartsWith("Azure", StringComparison.OrdinalIgnoreCase) ? "Azure" : "Local",
            DemoKey = demoKey,
            Tags = analyzed.Tags.Where(t => t is not null && !string.IsNullOrWhiteSpace(t.Name)
                    && t.Name.Trim().Length <= 80 && t.Confidence is >= 0 and <= 1)
                .GroupBy(t => t.Name.Trim().ToLowerInvariant(), StringComparer.Ordinal)
                .Select(g => new PhotoTag { Name = g.Key, Confidence = g.Max(t => t.Confidence) })
                .OrderByDescending(t => t.Confidence).ThenBy(t => t.Name, StringComparer.Ordinal).Take(32).ToList()
        };
        db.Photos.Add(photo);
        await db.SaveChangesAsync(ct);
        return photo;
    }
}
