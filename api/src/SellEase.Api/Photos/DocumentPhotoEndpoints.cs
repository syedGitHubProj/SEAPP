using Microsoft.AspNetCore.Mvc;
using SellEase.Api.Auth;
using SellEase.Api.Common;
using SellEase.Api.Data;
using SellEase.Api.Domain;

namespace SellEase.Api.Photos;

/// <summary>
/// Photos kept as records: factory invoices and proof of delivery. Manager and Admin upload one first,
/// then point a goods receipt or delivery at it. Files are never removed.
/// </summary>
public static class DocumentPhotoEndpoints
{
    public sealed record DocumentPhotoDto(Guid Id, string Url);

    public static string UrlOf(Guid id) => $"/api/documents/photos/{id}";

    public static void MapDocumentPhotoEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/documents/photos").RequireAuthorization(Permissions.OperationsManage);

        group.MapPost("/", async (IFormFile? file, AppDbContext db, IPhotoStore store, ICurrentUser me, CancellationToken ct) =>
        {
            if (file is null || file.Length == 0) return Problem("file", "required");
            if (file.Length > ImageFiles.MaxBytes) return Problem("file", "tooLarge");

            var head = new byte[12];
            await using (var peek = file.OpenReadStream())
                await peek.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, ct);
            if (ImageFiles.Detect(head) is not { } type) return Problem("file", "notAPhoto");

            var id = Guid.CreateVersion7();
            var photo = new DocumentPhoto
            {
                Id = id,
                StorageKey = $"documents/{id}.{type.Extension}",
                ContentType = type.ContentType,
                SizeBytes = file.Length,
                UploadedById = me.Id!.Value,
            };
            await using (var content = file.OpenReadStream())
                await store.SaveAsync(photo.StorageKey, content, type.ContentType, ct);
            db.DocumentPhotos.Add(photo);
            await db.SaveChangesAsync(ct);
            return Results.Created(UrlOf(id), new DocumentPhotoDto(id, UrlOf(id)));
        })
        // Uploads come from the SellEase website itself; the session cookie is SameSite=Lax.
        .DisableAntiforgery()
        .WithMetadata(new RequestSizeLimitAttribute(ImageFiles.MaxBytes + 1024 * 1024));

        group.MapGet("/{id:guid}", async (Guid id, AppDbContext db, IPhotoStore store, HttpContext http, CancellationToken ct) =>
        {
            var photo = await db.DocumentPhotos.FindAsync([id], ct);
            if (photo is null) return Results.NotFound();
            var stream = await store.OpenAsync(photo.StorageKey, ct);
            if (stream is null) return Results.NotFound();
            http.Response.Headers.CacheControl = "private, max-age=2592000, immutable";
            return Results.Stream(stream, photo.ContentType);
        });
    }

    private static IResult Problem(string field, string code) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [code] });
}
