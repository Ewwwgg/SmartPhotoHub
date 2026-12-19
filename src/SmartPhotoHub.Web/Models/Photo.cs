namespace SmartPhotoHub.Web.Models;

public sealed class Photo
{
    public int Id { get; set; }
    public Guid StorageId { get; set; }
    public string FileName { get; set; } = "";
    public string Description { get; set; } = "";
    public double? DescriptionConfidence { get; set; }
    public DateTimeOffset UploadedAt { get; set; }
    public string Provider { get; set; } = "";
    public string MimeType { get; set; } = "";
    public byte[] ImageBytes { get; set; } = [];
    public string? DemoKey { get; set; }
    public ICollection<PhotoTag> Tags { get; set; } = [];
}

public sealed class PhotoTag
{
    public int Id { get; set; }
    public int PhotoId { get; set; }
    public Photo Photo { get; set; } = null!;
    public string Name { get; set; } = "";
    public double Confidence { get; set; }
}

public sealed record GalleryView(IReadOnlyList<Photo> Photos, string? Query, string? Tag,
    IReadOnlyList<string> PopularTags, string Provider);
