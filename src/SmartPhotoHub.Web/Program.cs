using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using SmartPhotoHub.Web.Analysis;
using SmartPhotoHub.Web.Cloud;
using SmartPhotoHub.Web.Data;
using SmartPhotoHub.Web.Services;

var seedPath = args.FirstOrDefault(a => a.StartsWith("--seed-demo=", StringComparison.Ordinal))?["--seed-demo=".Length..];
var migrate = args.Contains("--migrate");
var builder = WebApplication.CreateBuilder(args.Where(a => a != "--migrate" &&
    !a.StartsWith("--seed-demo=", StringComparison.Ordinal)).ToArray());
builder.Configuration.AddSmartPhotoVault();
var connection = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connection)) throw new InvalidOperationException("Налаштуйте ConnectionStrings:DefaultConnection.");
builder.Services.AddDbContext<GalleryDb>(options => options.UseSqlServer(connection, sql => sql.EnableRetryOnFailure()));
builder.Services.AddControllersWithViews();
builder.Services.AddScoped<GalleryWriter>();
builder.Services.AddAntiforgery(o => o.Cookie.Name = "SmartPhotoHub.Antiforgery");
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddConcurrencyLimiter("uploads", x => { x.PermitLimit = 2; x.QueueLimit = 0; });
});
switch (builder.Configuration["Vision:Provider"])
{
    case "Azure":
        builder.Services.AddSingleton<IImageAnalyzer, AzureImageAnalyzer>();
        break;
    case "Local":
        if (!Uri.TryCreate(builder.Configuration["Vision:LocalEndpoint"], UriKind.Absolute, out var local)
            || !local.IsLoopback || local.Scheme != "http" || local.AbsolutePath != "/"
            || local.UserInfo.Length != 0 || local.Query.Length != 0 || local.Fragment.Length != 0)
            throw new InvalidOperationException("Локальна модель має бути доступна на loopback HTTP.");
        builder.Services.AddHttpClient<IImageAnalyzer, LocalImageAnalyzer>(http =>
            {
                http.BaseAddress = local;
                http.Timeout = TimeSpan.FromMinutes(3);
            }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
        break;
    default:
        throw new InvalidOperationException("Vision:Provider має бути Local або Azure.");
}
var app = builder.Build();
if (migrate || seedPath is not null)
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<GalleryDb>();
    if (migrate)
    {
        await db.Database.MigrateAsync();
        Console.WriteLine("Міграції SQL Server застосовано.");
    }
    if (seedPath is not null)
    {
        var files = Directory.EnumerateFiles(seedPath).Where(f => new[] { ".jpg", ".jpeg", ".png" }
            .Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)).OrderBy(x => x).ToArray();
        if (files.Length == 0) throw new InvalidOperationException("Демонстраційні фото не знайдено.");
        var writer = scope.ServiceProvider.GetRequiredService<GalleryWriter>();
        foreach (var p in files)
        {
            var file = Path.GetFileName(p);
            if (await db.Photos.AnyAsync(x => x.DemoKey == file)) continue;
            await using var stream = File.OpenRead(p);
            var photo = await writer.AddAsync(stream, stream.Length, file, file, CancellationToken.None);
            Console.WriteLine($"Демо: {photo.FileName} → {photo.Description} ({photo.Tags.Count} тегів; {photo.Provider})");
        }
    }
    return;
}
if (!app.Environment.IsDevelopment()) app.UseExceptionHandler("/error");
var uk = new CultureInfo("uk-UA");
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture(uk), SupportedCultures = [uk],
    SupportedUICultures = [uk], RequestCultureProviders = []
});
app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    ctx.Response.Headers["Content-Security-Policy"] = "default-src 'self'; form-action 'self'; frame-ancestors 'none'; object-src 'none'; base-uri 'none'";
    ctx.Response.Headers["Cache-Control"] = "no-store";
    await next();
});
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.MapControllers();
app.MapGet("/health/ready", async (GalleryDb db, CancellationToken ct) =>
    await db.Database.CanConnectAsync(ct) ? Results.Ok(new { database = "SQL Server" }) : Results.StatusCode(503));
app.Run();
