using System.Security.Cryptography;

namespace FluentInk.InkEngine;

public static class VietnameseModelManager
{
    private const string Revision = "f1973b930f907c378f6e3152ce9d8658724b228a";
    private const string BaseUrl = $"https://huggingface.co/vudang449/vietocr-vietnamese-handwriting/resolve/{Revision}";

    private static readonly (string Name, string Sha256, long ApproxBytes)[] Files =
    [
        ("encoder_fp16.onnx", "76D0F32DB0B8E2E9FE511FC8F2FABC4714279056446F71E019889252A33CC585", 47_500_000),
        ("decoder_fp16.onnx", "9074104E8BF7F78DA53F5FC003CAE1EF4C54B4C811069FA893C41980D13531C1", 26_500_000),
        ("vocab.txt", "17F72CC46A4C2AC47BDE547964DF342D5B110EB325B3018940DF173F43438DA1", 2_000),
    ];

    public static bool IsInstalled(string? directory = null)
    {
        var folder = directory ?? HandwritingRecognizer.VietnameseModelDirectory;
        return Files.All(f => File.Exists(Path.Combine(folder, f.Name)));
    }

    public static long InstalledBytes(string? directory = null)
    {
        var folder = directory ?? HandwritingRecognizer.VietnameseModelDirectory;
        long total = 0;
        foreach (var file in Files)
        {
            var path = Path.Combine(folder, file.Name);
            if (File.Exists(path))
                total += new FileInfo(path).Length;
        }
        return total;
    }

    public static async Task DownloadAsync(
        IProgress<(string FileName, double Fraction)>? progress,
        CancellationToken cancellationToken,
        string? directory = null
    )
    {
        var folder = directory ?? HandwritingRecognizer.VietnameseModelDirectory;
        Directory.CreateDirectory(folder);
        VietnameseModelCache.Release();
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };

        long totalExpected = Files.Sum(f => f.ApproxBytes);
        long completedWeight = 0;

        foreach (var (name, sha256, approxBytes) in Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var destination = Path.Combine(folder, name);
            if (File.Exists(destination) && await VerifyHashAsync(destination, sha256, cancellationToken))
            {
                completedWeight += approxBytes;
                progress?.Report((name, Math.Clamp((double)completedWeight / totalExpected, 0, 1)));
                continue;
            }

            var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using var response = await http.GetAsync($"{BaseUrl}/{name}", HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                response.EnsureSuccessStatusCode();
                long contentLength = response.Content.Headers.ContentLength ?? approxBytes;
                await using (var remote = await response.Content.ReadAsStreamAsync(cancellationToken))
                await using (var local = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var buffer = new byte[65536];
                    long downloaded = 0;
                    int read;
                    while ((read = await remote.ReadAsync(buffer, cancellationToken)) > 0)
                    {
                        await local.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                        downloaded += read;
                        double fileFrac = contentLength > 0 ? Math.Clamp((double)downloaded / contentLength, 0, 1) : 0.5;
                        double overall = (completedWeight + approxBytes * fileFrac) / totalExpected;
                        progress?.Report((name, Math.Clamp(overall, 0, 1)));
                    }
                    await local.FlushAsync(cancellationToken);
                }

                if (!await VerifyHashAsync(temporary, sha256, cancellationToken))
                    throw new InvalidDataException($"Mã kiểm tra SHA-256 của {name} không khớp.");

                File.Move(temporary, destination, overwrite: true);
                completedWeight += approxBytes;
                progress?.Report((name, Math.Clamp((double)completedWeight / totalExpected, 0, 1)));
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }
    }

    public static void Uninstall(string? directory = null)
    {
        var folder = directory ?? HandwritingRecognizer.VietnameseModelDirectory;
        VietnameseModelCache.Release();
        foreach (var (name, _, _) in Files)
        {
            var path = Path.Combine(folder, name);
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    private static async Task<bool> VerifyHashAsync(string path, string expectedHex, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).Equals(expectedHex, StringComparison.OrdinalIgnoreCase);
    }
}
