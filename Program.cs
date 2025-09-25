using System.Globalization;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.QuickTime;
using Microsoft.AspNetCore.Http.Features;
using Directory = System.IO.Directory;

var builder = WebApplication.CreateBuilder(args);

// uploads grandes
builder.Services.Configure<FormOptions>(o =>
{
    o.MultipartBodyLengthLimit = long.MaxValue;
    o.ValueLengthLimit = int.MaxValue;
    o.MultipartHeadersLengthLimit = int.MaxValue;
});

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

// =================== SSE endpoint ===================
app.MapGet("/progress/{jobId}", async (HttpContext ctx, string jobId) =>
{
    ctx.Response.Headers.CacheControl = "no-cache";
    ctx.Response.Headers.Append("X-Accel-Buffering", "no");
    ctx.Response.ContentType = "text/event-stream";

    var channel = ProgressBus.GetOrCreate(jobId);
    await foreach (var msg in channel.Reader.ReadAllAsync(ctx.RequestAborted))
    {
        await ctx.Response.WriteAsync($"data: {msg}\n\n", ctx.RequestAborted);
        await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
    }
});

// =================== Organizador ===================
string[] fotoExt = { ".jpg", ".jpeg", ".png", ".gif", ".heic", ".bmp", ".tiff", ".tif", ".webp" };
string[] videoExt = { ".mp4", ".mov", ".m4v", ".avi", ".mkv", ".wmv", ".flv", ".3gp" };
CultureInfo culture = CultureInfo.GetCultureInfo("pt-BR");

var webroot = app.Environment.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
var defaultOutput = Path.Combine(webroot, "organized");
Directory.CreateDirectory(defaultOutput);

app.MapPost("/organize", async (HttpRequest req) =>
{
    var sizeFeature = req.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
    if (sizeFeature is not null) sizeFeature.MaxRequestBodySize = null;

    var jobId = req.Query["jobId"].FirstOrDefault() ?? req.Form["jobId"].FirstOrDefault() ?? Guid.NewGuid().ToString("N");
    ProgressBus.GetOrCreate(jobId);

    try
    {
        await ProgressBus.SendAsync(jobId, new { type = "step", name = "listando", message = "Listando arquivos..." });

        var form = await req.ReadFormAsync();

        // subpasta de destino (no servidor)
        var destFolderName = (form["destFolderName"].FirstOrDefault() ?? "").Trim();
        string destRoot = defaultOutput;
        if (!string.IsNullOrEmpty(destFolderName))
        {
            foreach (var c in Path.GetInvalidFileNameChars()) destFolderName = destFolderName.Replace(c, '_');
            destFolderName = destFolderName.Replace("..", "_");
            destRoot = Path.Combine(defaultOutput, destFolderName);
        }
        Directory.CreateDirectory(destRoot);

        var files = form.Files;
        var tmpDir = Path.Combine(Path.GetTempPath(), "media-organizer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);

        var candidates = new List<string>();
        if (files?.Count > 0)
        {
            foreach (var f in files)
            {
                if (f.Length <= 0) continue;
                var ext = Path.GetExtension(f.FileName).ToLowerInvariant();
                if (!fotoExt.Contains(ext) && !videoExt.Contains(ext)) continue;

                var savePath = Path.Combine(tmpDir, Path.GetFileName(f.FileName));
                using var fs = File.Create(savePath);
                await f.CopyToAsync(fs);
                candidates.Add(savePath);
            }
        }

        if (candidates.Count == 0)
        {
            ProgressBus.Complete(jobId);
            return Results.Json(new { ok = false, message = "Nenhum arquivo válido encontrado. Selecione arquivos ou uma pasta para upload." });
        }

        await ProgressBus.SendAsync(jobId, new { type = "step", name = "categorizando", message = "Categorizando por data..." });

        var byExt = new Dictionary<string, (int count, long size)>(StringComparer.OrdinalIgnoreCase);
        long totalBytes = 0;
        foreach (var p in candidates)
        {
            var ext = Path.GetExtension(p).ToLowerInvariant();
            var len = new FileInfo(p).Length;
            totalBytes += len;
            if (!byExt.TryGetValue(ext, out var t)) t = (0, 0);
            t.count++; t.size += len;
            byExt[ext] = t;
        }

        await ProgressBus.SendAsync(jobId, new
        {
            type = "metrics",
            totalFiles = candidates.Count,
            totalBytes,
            byExt = byExt.OrderByDescending(kv => kv.Value.size)
                         .Select(kv => new { ext = kv.Key, count = kv.Value.count, size = kv.Value.size })
        });

        await ProgressBus.SendAsync(jobId, new { type = "step", name = "copiando", message = "Copiando arquivos para o destino..." });

        int processed = 0, moved = 0, skipped = 0;
        long bytesProcessed = 0;

        foreach (var path in candidates.Distinct())
        {
            long fileLen = 0;  // captura antes de mover
            try
            {
                var fi = new FileInfo(path);
                fileLen = fi.Length;

                var ext = fi.Extension.ToLowerInvariant();
                if (!fotoExt.Contains(ext) && !videoExt.Contains(ext)) { skipped++; continue; }

                var dt = GetBestDate(path) ?? fi.CreationTime;
                var year = dt.Year.ToString();
                var monthNumber = dt.ToString("MM", culture); // <<< mês numérico (01..12)

                // 👉 agora ANO/MM (numérico)
                var targetDir = Path.Combine(destRoot, year, monthNumber);
                Directory.CreateDirectory(targetDir);

                var fileName = fi.Name;
                var targetPath = Path.Combine(targetDir, fileName);
                if (File.Exists(targetPath))
                {
                    var baseName = Path.GetFileNameWithoutExtension(fileName);
                    var newName = $"{baseName}_{dt:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}{ext}";
                    targetPath = Path.Combine(targetDir, newName);
                }

                File.Move(path, targetPath);
                moved++;
            }
            catch
            {
                skipped++;
            }
            finally
            {
                if (fileLen > 0) bytesProcessed += fileLen;
                processed++;

                await ProgressBus.SendAsync(jobId, new
                {
                    type = "progress",
                    step = "copiando",
                    processed,
                    total = candidates.Count,
                    bytesProcessed,
                    totalBytes,
                    percent = (double)bytesProcessed / Math.Max(1, totalBytes) * 100.0,
                    file = Path.GetFileName(path)
                });
            }
        }

        try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); } catch { }

        await ProgressBus.SendAsync(jobId, new { type = "step", name = "finalizando", message = "Finalizando..." });
        await ProgressBus.SendAsync(jobId, new { type = "done", moved, skipped, destRoot });
        ProgressBus.Complete(jobId);

        return Results.Json(new { ok = true, moved, skipped, destRoot });
    }
    catch (Exception ex)
    {
        await ProgressBus.SendAsync(jobId, new { type = "error", message = ex.Message });
        ProgressBus.Complete(jobId);
        return Results.Json(new { ok = false, message = ex.Message });
    }

    static DateTime? GetBestDate(string filePath)
    {
        try
        {
            var directories = ImageMetadataReader.ReadMetadata(filePath);

            var subIfd = directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();
            if (subIfd != null && subIfd.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out var dto))
                return dto;

            var qtMovie = directories.OfType<QuickTimeMovieHeaderDirectory>().FirstOrDefault();
            if (qtMovie != null && qtMovie.TryGetDateTime(QuickTimeMovieHeaderDirectory.TagCreated, out var qtCreated))
                return qtCreated;

            var qtTrack = directories.OfType<QuickTimeTrackHeaderDirectory>().FirstOrDefault();
            if (qtTrack != null && qtTrack.TryGetDateTime(QuickTimeTrackHeaderDirectory.TagCreated, out var qtTrackCreated))
                return qtTrackCreated;
        }
        catch { }
        return null;
    }
});

app.Run();
