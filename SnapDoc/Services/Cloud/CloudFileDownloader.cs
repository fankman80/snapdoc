using SnapDoc.Views;

namespace SnapDoc.Services.Cloud;

public static class CloudFileDownloader
{
    /// <summary>
    /// Lädt die gewählten Cloud-Dateien in targetDirectory und liefert sie als FileResult,
    /// damit die bestehende Import-Pipeline unverändert weiterarbeiten kann.
    /// </summary>
    public static async Task<List<FileResult>> DownloadAsync(
        IReadOnlyList<CloudFileSelection> files,
        string targetDirectory,
        Func<int, int, Task>? onProgress = null,
        CancellationToken ct = default)
    {
        var client = SaveManager.CurrentAuth?.GraphClient
                     ?? throw new InvalidOperationException("Nicht bei OneDrive angemeldet.");

        Directory.CreateDirectory(targetDirectory);
        var results = new List<FileResult>(files.Count);

        for (int i = 0; i < files.Count; i++)
        {
            var file = files[i];
            if (onProgress != null)
                await onProgress(i + 1, files.Count);

            // Neutraler lokaler Name: keine Sonderzeichen-Probleme, keine Kollision mit input_{n}.pdf
            string ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            string localPath = Path.Combine(targetDirectory, $"cloud_{i}{ext}");

            await using (var source = await client.Drives[file.DriveId].Items[file.ItemId].Content.GetAsync(cancellationToken: ct)
                                      ?? throw new IOException($"Download fehlgeschlagen: {file.FileName}"))
            await using (var dest = File.Create(localPath))
            {
                await source.CopyToAsync(dest, ct);
            }

            // Originalname behalten -> DisplayName bei Bildern bleibt sprechend
            results.Add(new FileResult(localPath, GetContentType(ext)) { FileName = file.FileName });
        }

        return results;
    }

    private static string GetContentType(string ext) => ext switch
    {
        ".pdf" => "application/pdf",
        ".png" => "image/png",
        _ => "image/jpeg"
    };
}