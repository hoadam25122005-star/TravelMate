using System.Text;
using SkiaSharp;

namespace TravelMate;

public static class Documents
{
    public const int MaxSize = 8 * 1024 * 1024;

    public static void MapDocuments(this RouteGroupBuilder api)
    {
        var routes = api.MapGroup("/trips/{id:guid}/documents");
        routes.MapGet("", (Guid id, Store store, HttpContext http) =>
            TripRules.Read(store, http, id, trip => trip.Documents));
        routes.MapPost("", async (Guid id, IFormFile file, Store store, HttpContext http) =>
        {
            store.Read(state => TripRules.Find(state, id, Auth.User(http), "Editor").Id);
            if (file.Length is <= 0 or > MaxSize)
                throw new ApiError(400, "Tệp phải có dung lượng từ 1 byte đến 8 MB.");
            var name = TripRules.Required(Path.GetFileName(file.FileName.Replace('\\', '/')), 180, "Tên tệp");
            using var bytes = new MemoryStream((int)file.Length);
            await file.CopyToAsync(bytes, http.RequestAborted);
            var content = Validate(bytes.ToArray(), file.ContentType, Path.GetExtension(name));
            var metadata = new TripDocument(Guid.NewGuid(), name, file.ContentType, content.Length);
            return TripRules.Write(store, http, id, "document.upload", (trip, tx) =>
            {
                if (trip.Documents.Count >= 40 || trip.Documents.Sum(d => (long)d.Size) + content.Length > 64 * 1024 * 1024)
                    throw new ApiError(409, "Mỗi chuyến đi lưu tối đa 40 tệp và 64 MB.");
                tx.PutFile(metadata.Id, content);
                trip.Documents.Add(metadata);
                return Results.Created($"/api/trips/{id}/documents/{metadata.Id}", metadata);
            });
        }).DisableAntiforgery();
        routes.MapGet("/{documentId:guid}", (Guid id, Guid documentId, Store store, HttpContext http) =>
        {
            var metadata = TripRules.Read(store, http, id, trip => trip.Documents.Find(d => d.Id == documentId)) ??
                throw new ApiError(404, "Không tìm thấy tệp.");
            return Results.File(store.ReadFile(metadata.Id), metadata.ContentType, metadata.Name);
        });
        routes.MapDelete("/{documentId:guid}", (Guid id, Guid documentId, Store store, HttpContext http) =>
            TripRules.Write(store, http, id, "document.delete", (trip, tx) =>
            {
                if (trip.Documents.RemoveAll(d => d.Id == documentId) == 0)
                    throw new ApiError(404, "Không tìm thấy tệp.");
                tx.DeleteFile(documentId);
                for (var i = 0; i < trip.Expenses.Count; i++)
                    if (trip.Expenses[i].ReceiptId == documentId)
                        trip.Expenses[i] = trip.Expenses[i] with { ReceiptId = null };
                return Results.NoContent();
            }));
    }

    private static byte[] Validate(byte[] bytes, string mime, string extension)
    {
        extension = extension.ToLowerInvariant();
        if (mime == "application/pdf" && extension == ".pdf")
        {
            var tail = Encoding.ASCII.GetString(bytes.AsSpan(Math.Max(0, bytes.Length - 1024))).TrimEnd();
            if (bytes.AsSpan().StartsWith("%PDF-"u8) && tail.EndsWith("%%EOF", StringComparison.Ordinal))
                return bytes;
        }
        else if ((mime == "image/png" && extension == ".png") ||
            (mime == "image/jpeg" && extension is ".jpeg" or ".jpg"))
        {
            using var stream = new SKMemoryStream(bytes);
            using var codec = SKCodec.Create(stream);
            var format = mime == "image/png" ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg;
            if (codec is not null && codec.EncodedFormat == format &&
                (long)codec.Info.Width * codec.Info.Height is > 0 and <= 12_000_000)
            {
                using var bitmap = new SKBitmap(codec.Info.WithColorType(SKColorType.Bgra8888));
                if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) == SKCodecResult.Success)
                {
                    using var encoded = bitmap.Encode(format, 90);
                    if (encoded is not null && encoded.Size <= MaxSize) return encoded.ToArray();
                }
            }
        }
        throw new ApiError(400, "Chỉ chấp nhận tệp PDF, PNG hoặc JPEG hợp lệ, tối đa 8 MB.");
    }
}
