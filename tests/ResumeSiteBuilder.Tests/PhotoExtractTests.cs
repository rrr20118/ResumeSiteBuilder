using System.IO.Compression;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Writer;

namespace ResumeSiteBuilder.Tests;

public class PhotoExtractTests
{
    // 產生純色 PNG（虛構圖片）
    private static byte[] Png(int w, int h)
    {
        static byte[] Be(int v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];
        static uint Crc(byte[] d)
        {
            uint c = 0xFFFFFFFF;
            foreach (var b in d) { c ^= b; for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; }
            return ~c;
        }
        static void Chunk(Stream s, string type, byte[] data)
        {
            s.Write(Be(data.Length));
            var td = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
            s.Write(td);
            s.Write(Be((int)Crc(td)));
        }
        var raw = new MemoryStream();
        for (var y = 0; y < h; y++) { raw.WriteByte(0); for (var x = 0; x < w; x++) raw.Write([120, 150, 200]); }
        var z = new MemoryStream();
        using (var zs = new ZLibStream(z, CompressionLevel.Fastest, true)) zs.Write(raw.ToArray());
        var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(ms, "IHDR", [.. Be(w), .. Be(h), 8, 2, 0, 0, 0]);
        Chunk(ms, "IDAT", z.ToArray());
        Chunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static string TempDir() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "pex-" + Guid.NewGuid().ToString("N"))).FullName;

    private static string MakePdf(string dir, params (int W, int H, PdfRectangle Rect)[] images)
    {
        var b = new PdfDocumentBuilder();
        var page = b.AddPage(595, 842);
        foreach (var (w, h, r) in images) page.AddPng(Png(w, h), r);
        var path = Path.Combine(dir, "resume.pdf");
        File.WriteAllBytes(path, b.Build());
        return path;
    }

    [Fact]
    public void 取出直式的大頭照()
    {
        var dir = TempDir();
        try
        {
            var pdf = MakePdf(dir,
                (300, 60, new PdfRectangle(50, 780, 350, 840)),   // 橫幅 logo，不要
                (120, 160, new PdfRectangle(450, 650, 570, 810))); // 大頭照
            var saved = PhotoHelper.ExtractFromPdf(pdf, dir);
            Assert.NotNull(saved);
            Assert.Equal(saved, PhotoHelper.Find(dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void 已經有照片就不覆蓋()
    {
        var dir = TempDir();
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "photo.jpg"), [1, 2, 3]);
            var pdf = MakePdf(dir, (120, 160, new PdfRectangle(450, 650, 570, 810)));
            Assert.Null(PhotoHelper.ExtractFromPdf(pdf, dir));
            Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(dir, "photo.jpg")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void 整頁背景圖不當成大頭照()
    {
        var dir = TempDir();
        try
        {
            var pdf = MakePdf(dir, (200, 280, new PdfRectangle(0, 0, 595, 842)));
            Assert.Null(PhotoHelper.ExtractFromPdf(pdf, dir));
        }
        finally { Directory.Delete(dir, true); }
    }
}
