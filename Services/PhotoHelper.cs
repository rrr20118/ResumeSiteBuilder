namespace ResumeSiteBuilder.Services;

/// <summary>
/// 大頭照：在履歷所在資料夾尋找 photo.jpg / png / webp / gif，複製到輸出資料夾。
/// JPEG 會移除 EXIF / XMP（APP1）與註解區段 —— 手機照片常含 GPS 座標與裝置資訊，不應公開到網站上。
/// </summary>
public static class PhotoHelper
{
    private static readonly string[] Extensions = ["jpg", "jpeg", "png", "webp", "gif"];

    public static string? Find(string directory)
        => Extensions.Select(e => Path.Combine(directory, "photo." + e)).FirstOrDefault(File.Exists);

    public static (string FileName, bool StrippedMetadata) CopyToOutput(string source, string outputDir)
    {
        var ext = Path.GetExtension(source).ToLowerInvariant();
        var name = "photo" + ext;
        var bytes = File.ReadAllBytes(source);
        var stripped = false;
        if (ext is ".jpg" or ".jpeg")
        {
            var clean = StripJpegMetadata(bytes);
            stripped = clean.Length != bytes.Length;
            bytes = clean;
        }
        Directory.CreateDirectory(outputDir);
        File.WriteAllBytes(Path.Combine(outputDir, name), bytes);
        return (name, stripped);
    }

    /// <summary>逐段讀取 JPEG 標記，丟棄 APP1（0xFFE1，EXIF/XMP）與 COM（0xFFFE）。格式不如預期時原樣保留。</summary>
    private static byte[] StripJpegMetadata(byte[] src)
    {
        if (src.Length < 4 || src[0] != 0xFF || src[1] != 0xD8) return src;
        using var ms = new MemoryStream(src.Length);
        ms.Write(src, 0, 2);
        var i = 2;
        while (i + 4 <= src.Length)
        {
            if (src[i] != 0xFF) return src;
            var marker = src[i + 1];
            if (marker == 0xDA) // SOS：之後是壓縮影像資料，整段保留
            {
                ms.Write(src, i, src.Length - i);
                return ms.ToArray();
            }
            var len = (src[i + 2] << 8) | src[i + 3];
            if (len < 2 || i + 2 + len > src.Length) return src;
            if (marker != 0xE1 && marker != 0xFE) ms.Write(src, i, 2 + len);
            i += 2 + len;
        }
        return src;
    }
}
