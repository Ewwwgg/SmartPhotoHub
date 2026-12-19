using System.Linq.Expressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using SmartPhotoHub.Web.Data;
using SmartPhotoHub.Web.Models;
using SmartPhotoHub.Web.Services;

namespace SmartPhotoHub.Web.Controllers;

[AutoValidateAntiforgeryToken]
public sealed class PhotosController(GalleryDb db, GalleryWriter writer, IConfiguration config) : Controller
{
    private const int FormLimit = GalleryWriter.MaxUpload + 65_536;
    private static readonly Expression<Func<Photo, Photo>> GalleryFields = p => new Photo
    {
        Id = p.Id, FileName = p.FileName, Description = p.Description, DescriptionConfidence = p.DescriptionConfidence,
        UploadedAt = p.UploadedAt, Provider = p.Provider,
        Tags = p.Tags.OrderByDescending(t => t.Confidence).ThenBy(t => t.Name)
            .Select(t => new PhotoTag { Id = t.Id, Name = t.Name, Confidence = t.Confidence }).ToList()
    };

    [HttpGet("/")]
    public async Task<IActionResult> Index(string? q, string? tag, CancellationToken ct)
    {
        q = Filter(q, 120);
        tag = Filter(tag, 80);
        IQueryable<Photo> photos = db.Photos.AsNoTracking();
        if (q is not null)
            photos = photos.Where(p => p.Description.Contains(q) || p.Tags.Any(t => t.Name.Contains(q)));
        if (tag is not null)
            photos = photos.Where(p => p.Tags.Any(t => t.Name == tag));
        var result = await photos.OrderByDescending(p => p.UploadedAt).ThenByDescending(p => p.Id)
            .Select(GalleryFields).Take(120).ToListAsync(ct);
        var popular = await db.PhotoTags.GroupBy(t => t.Name).OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
            .Select(g => g.Key).Take(14).ToListAsync(ct);
        return View(new GalleryView(result, q, tag, popular, config["Vision:Provider"] ?? "Local"));
    }

    [HttpGet("/photos/{id:int}")]
    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var photo = await db.Photos.AsNoTracking().Where(p => p.Id == id).Select(GalleryFields).SingleOrDefaultAsync(ct);
        return photo is null ? NotFound() : View(photo);
    }

    [HttpGet("/photos/{id:int}/image")]
    public async Task<IActionResult> PhotoImage(int id, CancellationToken ct)
    {
        var photo = await db.Photos.AsNoTracking().Where(p => p.Id == id)
            .Select(p => new { p.ImageBytes, p.MimeType }).SingleOrDefaultAsync(ct);
        return photo is null ? NotFound() : File(photo.ImageBytes, photo.MimeType);
    }

    [HttpGet("/photos/upload")]
    public IActionResult Upload() => View();

    [HttpPost("/photos/upload"), EnableRateLimiting("uploads"), RequestSizeLimit(FormLimit),
        RequestFormLimits(MultipartBodyLengthLimit = FormLimit)]
    public async Task<IActionResult> Upload([FromForm] IFormFile? file, CancellationToken ct)
    {
        if (file is null) return Reject("Оберіть фото JPEG або PNG.", 400);
        try
        {
            await using var stream = file.OpenReadStream();
            var photo = await writer.AddAsync(stream, file.Length, file.FileName, null, ct);
            return RedirectToAction(nameof(Details), new { id = photo.Id });
        }
        catch (InvalidPhotoException ex) { return Reject(ex.Message, 400); }
        catch (PhotoAnalysisUnavailableException)
        {
            return Reject("Аналіз фото зараз недоступний. Фото не збережено. Спробуйте пізніше.", 503);
        }
    }

    [HttpPost("/photos/{id:int}/delete")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var entity = await db.Photos.Where(p => p.Id == id).ExecuteDeleteAsync(ct);
        return entity == 0 ? NotFound() : RedirectToAction(nameof(Index));
    }

    [Route("/error")]
    public IActionResult Error()
    {
        Response.StatusCode = 500;
        return View();
    }

    private ViewResult Reject(string message, int status)
    {
        Response.StatusCode = status;
        ModelState.AddModelError("", message);
        return View("Upload");
    }

    private static string? Filter(string? value, int max)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim()[..Math.Min(value.Trim().Length, max)];
}
