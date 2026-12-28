using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using System.Windows.Forms.Platform.Headless;
using Core = Microsoft.Reporting.NETCore;
using Forms = Microsoft.Reporting.WinForms;

// Exercise a real RDLC with the shared HPB and native viewer code, not a standalone drawing probe.
if (args.Length != 3) throw new ArgumentException("Expected RDLC path, mode, output path.");
bool managedMode = args[1] != "legacy" && !args[1].EndsWith("legacy", StringComparison.Ordinal);
AppContext.SetSwitch("ReportViewerCore.NT.ManagedTextLayout", managedMode);
var rows = new ReportItem[] { new("NT caffè office", 2m, 4), new("NT report item", 3m, 2) };
if (args[1] == "multipage")
    rows = Enumerable.Range(1, 150).Select(i => new ReportItem($"NT row {i:000}", i, 2)).ToArray();
else if (args[1].StartsWith("large", StringComparison.Ordinal))
    rows = Enumerable.Range(1, 10000).Select(i => new ReportItem($"NT row {i:00000}", i, 2)).ToArray();
const string title = "Managed report test";
if (args[1] == "viewer")
{
    Application.SetPlatform(new HeadlessPlatform(new Size(900, 600)));
    using var form = new Form { Width = 800, Height = 500 };
    using var viewer = new Forms.ReportViewer { Dock = DockStyle.Fill };
    viewer.LocalReport.ReportPath = args[0];
    viewer.LocalReport.DataSources.Add(new Forms.ReportDataSource("Items", rows));
    viewer.LocalReport.SetParameters(new Forms.ReportParameter("Title", title));
    Exception? error = null;
    bool complete = false;
    viewer.RenderingComplete += (_, e) => { error = e.Exception; complete = true; };
    viewer.ReportError += (_, e) => { error = e.Exception; e.Handled = true; complete = true; };
    form.Controls.Add(viewer);
    form.Show();
    viewer.RefreshReport();
    var timeout = System.Diagnostics.Stopwatch.StartNew();
    while (!complete && timeout.Elapsed < TimeSpan.FromSeconds(30))
    {
        Application.DoEvents();
        Thread.Sleep(10);
    }
    if (!complete) throw new TimeoutException("Native viewer did not complete.");
    if (error is not null) throw new InvalidOperationException("Native viewer failed.", error);
    if (viewer.GetTotalPages() < 1) throw new InvalidOperationException("Native viewer has no pages.");
    Application.DoEvents();
    Console.WriteLine("PASS managed native viewer RDLC rendering.");
    return;
}
if (args[1].StartsWith("formats", StringComparison.Ordinal))
{
    Directory.CreateDirectory(args[2]);
    byte[]? png = null;
    foreach (var (outputFormat, extension, magic) in new (string, string, byte[])[]
    {
        ("PNG", "png", new byte[] { 0x89, 0x50, 0x4E, 0x47 }),
        ("JPEG", "jpg", new byte[] { 0xFF, 0xD8, 0xFF }),
        ("GIF", "gif", "GIF8"u8.ToArray()),
        ("BMP", "bmp", "BM"u8.ToArray()),
        ("TIFF", "tif", new byte[] { 0x49, 0x49, 0x2A, 0x00 })
    })
    {
        byte[] image = RenderFormat(args[0], rows, title, "IMAGE", $"<DeviceInfo><OutputFormat>{outputFormat}</OutputFormat></DeviceInfo>");
        Assert(image.AsSpan().StartsWith(magic), $"IMAGE {outputFormat} has an unexpected header.");
        using var bitmap = Image.FromStream(new MemoryStream(image));
        Assert(bitmap.Width > 100 && bitmap.Height > 100, $"IMAGE {outputFormat} is too small: {bitmap.Width}x{bitmap.Height}.");
        File.WriteAllBytes(Path.Combine(args[2], $"report.{extension}"), image);
        Console.WriteLine($"IMAGE {outputFormat}: {image.Length} bytes, {bitmap.Width}x{bitmap.Height}");
        if (outputFormat == "PNG")
            png = image;
    }
    foreach (var (emfFormat, emfExtension) in new[] { ("EMF", "emf"), ("EMFPLUS", "emfplus") })
    {
        byte[] emf = RenderFormat(args[0], rows, title, "IMAGE", $"<DeviceInfo><OutputFormat>{emfFormat}</OutputFormat></DeviceInfo>");
        Assert(emf.Length > 44 && emf[40] == 0x20 && emf[41] == 0x45 && emf[42] == 0x4D && emf[43] == 0x46, $"IMAGE {emfFormat} does not have an EMF signature.");
        File.WriteAllBytes(Path.Combine(args[2], $"report.{emfExtension}"), emf);
        using var metafile = new Metafile(new MemoryStream(emf));
        Console.WriteLine($"IMAGE {emfFormat}: {emf.Length} bytes, {metafile.Width}x{metafile.Height} at {metafile.HorizontalResolution}x{metafile.VerticalResolution} dpi");
        // The recorded page has to fill the metafile frame exactly like the raster export fills its bitmap.
        RectangleF emfBounds = NormalizedContentBounds(metafile);
        RectangleF pngBounds = NormalizedContentBounds(Image.FromStream(new MemoryStream(png!)));
        Assert(Math.Abs(emfBounds.X - pngBounds.X) < 0.03f && Math.Abs(emfBounds.Y - pngBounds.Y) < 0.03f
            && Math.Abs(emfBounds.Width - pngBounds.Width) < 0.03f && Math.Abs(emfBounds.Height - pngBounds.Height) < 0.03f,
            $"IMAGE {emfFormat} content bounds {emfBounds} do not match the PNG export {pngBounds}.");
    }
    var manyRows = Enumerable.Range(1, 150).Select(i => new ReportItem($"NT row {i:000}", i, 2)).ToArray();
    byte[] tiff = RenderFormat(args[0], manyRows, title, "IMAGE", "<DeviceInfo><OutputFormat>TIFF</OutputFormat></DeviceInfo>");
    using (var tiffImage = Image.FromStream(new MemoryStream(tiff)))
    {
        int frames = tiffImage.GetFrameCount(System.Drawing.Imaging.FrameDimension.Page);
        Assert(frames > 1, $"Expected a multi-page TIFF, got {frames} frame(s).");
        Console.WriteLine($"IMAGE TIFF multipage: {tiff.Length} bytes, {frames} frames");
    }
    File.WriteAllBytes(Path.Combine(args[2], "report-multipage.tif"), tiff);
    foreach (var (format, extension, kind) in new (string, string, string)[]
    {
        ("EXCEL", "xls", "cfb"),
        ("EXCELOPENXML", "xlsx", "zip"),
        ("WORD", "doc", "cfb"),
        ("WORDOPENXML", "docx", "zip"),
        ("MHTML", "mht", "text"),
        ("CSV", "csv", "text")
    })
    {
        byte[] bytes = RenderFormat(args[0], rows, title, format, null);
        File.WriteAllBytes(Path.Combine(args[2], $"report.{extension}"), bytes);
        string text = kind == "text" ? Encoding.UTF8.GetString(bytes) : string.Empty;
        bool valid = kind switch
        {
            "cfb" => bytes.AsSpan().StartsWith(new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 })
                && (format == "EXCEL"
                    ? ContainsStreamName(bytes, "Workbook")
                    : ContainsStreamName(bytes, "WordDocument") && ContainsStreamName(bytes, "1Table") && ContainsStreamName(bytes, "Data")),
            "zip" => bytes.AsSpan().StartsWith("PK"u8),
            _ => text.Contains("MIME-Version", StringComparison.OrdinalIgnoreCase) || text.Contains("NT caff\u00e8 office", StringComparison.Ordinal)
        };
        Assert(valid, $"{format} output is not a valid {kind} payload.");
        Console.WriteLine($"{format}: {bytes.Length} bytes");
    }
    Console.WriteLine($"PASS RDLC export formats ({args[1]}).");
    return;
}
if (args[1] == "parity")
{
    var managedPdf = RenderPdf(args[0], rows, title, managed: true);
    var legacyPdf = RenderPdf(args[0], rows, title, managed: false);
    File.WriteAllBytes(args[2], managedPdf);
    File.WriteAllBytes(Path.ChangeExtension(args[2], null) + "-legacy.pdf", legacyPdf);
    var managed = PdfFacts.Read(managedPdf);
    var legacy = PdfFacts.Read(legacyPdf);
    Console.WriteLine($"managed PDF: {managed}");
    Console.WriteLine($"legacy PDF:  {legacy}");
    Assert(managed.Pages == legacy.Pages, $"Page count differs: managed {managed.Pages}, legacy {legacy.Pages}.");
    Assert(managed.TextShows == legacy.TextShows, $"Text run count differs: managed {managed.TextShows}, legacy {legacy.TextShows}.");
    Console.WriteLine($"PASS RDLC PDF parity ({managed.Pages} pages, {managed.TextShows} text runs).");
    return;
}
if (args[1] == "bookmarks")
{
    var managedPdf = RenderPdf(args[0], rows, title, managed: true);
    File.WriteAllBytes(args[2], managedPdf);
    string managedText = Encoding.Latin1.GetString(managedPdf);
    var bookmarkFacts = PdfFacts.Read(managedPdf);
    Console.WriteLine($"PDF facts: {bookmarkFacts}");
    Assert(bookmarkFacts.Pages > 0, "Managed PDF has no pages.");
    Assert(CountOf(managedText, "/Type /Outlines") == 1, "Managed PDF has no outline root.");
    Assert(managedText.Contains("/Annots ["), "Managed PDF page has no annotations.");
    Assert(managedText.Contains("/Subtype /Link"), "Managed PDF has no link annotation.");
    Assert(managedText.Contains("/URI (https://example.com/nt-pdf)"), "Managed PDF link annotation has no URI.");
    var managedBookmarks = PdfBookmarks(managedText);
    Assert(managedBookmarks.Count >= 4, $"Expected at least 4 bookmarks, got {managedBookmarks.Count}.");
    var managedTitles = managedBookmarks.Select(bookmark => bookmark.Title).ToList();
    Assert(managedTitles.Contains("Report title") && managedTitles.Contains("Link section"), "Managed PDF bookmarks are missing report labels.");
    Assert(managedTitles.Contains("NT caff\u00e8 office") && managedTitles.Contains("NT report item"), "Managed PDF bookmarks are missing group labels.");
    Assert(CountOf(managedText, "/XYZ") == managedBookmarks.Count, "Every bookmark needs a destination.");
    // The annotations are appended as an incremental update, so the file must still load and render.
    using (var pdfImage = System.Drawing.Image.FromStream(new MemoryStream(managedPdf)))
    {
        Assert(pdfImage.Width > 100 && pdfImage.Height > 100, $"Post-processed PDF does not load: {pdfImage.Width}x{pdfImage.Height}.");
    }
    var managedLinks = PdfLinkRects(managedText);
    Console.WriteLine($"managed bookmarks: {string.Join(" | ", managedBookmarks.Select(bookmark => $"{bookmark.Title}@{bookmark.X:0.#},{bookmark.Y:0.#}"))}");
    Console.WriteLine($"managed link rects: {string.Join(" | ", managedLinks.Select(rect => rect.ToString()))}");
    Assert(managedLinks.Count >= 1, "Managed PDF has no link annotation.");
    Assert(managedBookmarks.All(bookmark => bookmark.X > 0 && bookmark.X < 595 && bookmark.Y > 0 && bookmark.Y < 842), "Managed bookmark points outside the page.");
    Assert(managedLinks.All(rect => rect.Left > 0 && rect.Top > 0 && rect.Right < 595 && rect.Bottom < 842), "Managed link annotation lies outside the page.");
    // Labels on later pages have to reference the page object they were drawn on.
    var manyRows = Enumerable.Range(1, 150).Select(i => new ReportItem($"NT row {i:000}", i, 2)).ToArray();
    byte[] manyPdf = RenderPdf(args[0], manyRows, title, managed: true);
    string manyText = Encoding.Latin1.GetString(manyPdf);
    var manyFacts = PdfFacts.Read(manyPdf);
    var manyBookmarks = PdfBookmarks(manyText);
    Console.WriteLine($"multipage PDF facts: {manyFacts}, bookmarks={manyBookmarks.Count}, pages used={manyBookmarks.Select(bookmark => bookmark.PageObjectId).Distinct().Count()}");
    Assert(manyBookmarks.Count > managedBookmarks.Count, $"Multipage report produced only {manyBookmarks.Count} bookmarks.");
    Assert(manyBookmarks.Select(bookmark => bookmark.Title).Take(2).SequenceEqual(managedTitles.Take(2)), "Multipage bookmarks lost the report labels.");
    Assert(manyBookmarks.Select(bookmark => bookmark.PageObjectId).Distinct().Count() > 1, "Multipage bookmarks do not spread over the pages.");
    if (OperatingSystem.IsWindows())
    {
        // The legacy PDF writer needs GDI+, so the coordinate comparison only runs on Windows.
        var legacyPdf = RenderPdf(args[0], rows, title, managed: false);
        File.WriteAllBytes(Path.ChangeExtension(args[2], null) + "-legacy.pdf", legacyPdf);
        string legacyText = Encoding.Latin1.GetString(legacyPdf);
        var legacyBookmarks = PdfBookmarks(legacyText);
        Console.WriteLine($"legacy bookmarks:  {string.Join(" | ", legacyBookmarks.Select(bookmark => $"{bookmark.Title}@{bookmark.X:0.#},{bookmark.Y:0.#}"))}");
        Assert(managedTitles.SequenceEqual(legacyBookmarks.Select(bookmark => bookmark.Title)), "Managed PDF bookmarks differ from the legacy PDF writer.");
        for (int i = 0; i < managedBookmarks.Count; i++)
        {
            Assert(Math.Abs(managedBookmarks[i].X - legacyBookmarks[i].X) < 1.5f && Math.Abs(managedBookmarks[i].Y - legacyBookmarks[i].Y) < 1.5f,
                $"Bookmark '{managedBookmarks[i].Title}' points to {managedBookmarks[i].X:0.##},{managedBookmarks[i].Y:0.##} instead of {legacyBookmarks[i].X:0.##},{legacyBookmarks[i].Y:0.##}.");
        }
        var legacyLinks = PdfLinkRects(legacyText);
        Console.WriteLine($"legacy link rects:  {string.Join(" | ", legacyLinks.Select(rect => rect.ToString()))}");
        Assert(managedLinks.Count == legacyLinks.Count, $"Managed PDF has {managedLinks.Count} link(s), legacy has {legacyLinks.Count}.");
        for (int i = 0; i < managedLinks.Count; i++)
        {
            Assert(Math.Abs(managedLinks[i].Left - legacyLinks[i].Left) < 1.5f && Math.Abs(managedLinks[i].Bottom - legacyLinks[i].Bottom) < 1.5f
                && Math.Abs(managedLinks[i].Right - legacyLinks[i].Right) < 1.5f && Math.Abs(managedLinks[i].Top - legacyLinks[i].Top) < 1.5f,
                $"Link annotation {i} is at {managedLinks[i]} instead of {legacyLinks[i]}.");
        }
        var manyLegacyBookmarks = PdfBookmarks(Encoding.Latin1.GetString(RenderPdf(args[0], manyRows, title, managed: false)));
        Assert(manyBookmarks.Count == manyLegacyBookmarks.Count, $"Multipage bookmarks differ: managed {manyBookmarks.Count}, legacy {manyLegacyBookmarks.Count}.");
        Assert(manyBookmarks.Select(bookmark => bookmark.Title).SequenceEqual(manyLegacyBookmarks.Select(bookmark => bookmark.Title)), "Multipage bookmark titles differ from the legacy PDF writer.");
    }
    Assert(CountOf(manyText, "/Annots [") == 1, "Only the page with the hyperlink should carry annotations.");
    Console.WriteLine($"PASS managed PDF bookmarks and hyperlinks ({managedPdf.Length} bytes, {managedBookmarks.Count} bookmarks, {managedLinks.Count} link(s), {manyBookmarks.Count} multipage bookmarks).");
    return;
}
var stopwatch = Stopwatch.StartNew();
var pdf = RenderPdf(args[0], rows, title, managed: !args[1].EndsWith("legacy", StringComparison.Ordinal));
stopwatch.Stop();
if (!pdf.AsSpan().StartsWith("%PDF-"u8) || !Encoding.ASCII.GetString(pdf).Contains("%%EOF"))
    throw new InvalidOperationException("Incomplete RDLC PDF.");
File.WriteAllBytes(args[2], pdf);
var facts = PdfFacts.Read(pdf);
Console.WriteLine($"PDF facts: {facts}");
if (!args[1].EndsWith("legacy", StringComparison.Ordinal))
{
    Assert(facts.Pages > 0, "Managed PDF has no pages.");
    Assert(facts.EmbeddedFonts > 0, "Managed PDF has no embedded font program (/FontFile).");
    Assert(facts.SubsetFonts > 0, "Managed PDF has no subset font names (/ABCDEF+Name).");
    Assert(facts.ToUnicodeMaps > 0, "Managed PDF has no /ToUnicode map, text would not be searchable.");
    Assert(facts.TextShows > 0, "Managed PDF has no text showing operators.");
}
if (args[1] == "multipage")
    Assert(facts.Pages > 1, $"Expected multiple pages, got {facts.Pages}.");
if (args[1] == "content")
{
    Assert(facts.Images >= 1, "Expected image XObjects for the embedded PNG logo.");
    Assert(facts.AlphaImages >= 1, "Expected a soft mask for the transparent logo image.");
    Assert(facts.ImageDraws >= 1, "Expected image drawing operators.");
    Assert(facts.Rectangles > 0 || facts.PathSegments > 0, "Expected vector shape operators for the frame.");
}
if (args[1].StartsWith("large", StringComparison.Ordinal))
    Console.WriteLine($"Large report: rows={rows.Length}, bytes={pdf.Length}, pages={facts.Pages}, " +
        $"seconds={stopwatch.Elapsed.TotalSeconds:F1}, peakWorkingSetMB={Process.GetCurrentProcess().PeakWorkingSet64 / 1048576}.");
Console.WriteLine($"PASS RDLC PDF ({args[1]}, {pdf.Length} bytes).");

static byte[] RenderPdf(string path, ReportItem[] rows, string title, bool managed)
{
    AppContext.SetSwitch("ReportViewerCore.NT.ManagedTextLayout", managed);
    using var report = new Core.LocalReport();
    report.EnableHyperlinks = true;
    report.ReportPath = path;
    report.DataSources.Add(new Core.ReportDataSource("Items", rows));
    report.SetParameters(new Core.ReportParameter("Title", title));
    return report.Render("PDF");
}

static byte[] RenderFormat(string path, ReportItem[] rows, string title, string format, string? deviceInfo)
{
    using var report = new Core.LocalReport();
    report.ReportPath = path;
    report.DataSources.Add(new Core.ReportDataSource("Items", rows));
    report.SetParameters(new Core.ReportParameter("Title", title));
    return report.Render(format, deviceInfo ?? string.Empty);
}

static RectangleF NormalizedContentBounds(Image image)
{
    const int width = 794;
    int height = Math.Max(1, (int)Math.Round(width * (double)image.Height / image.Width));
    using var bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb);
    using (Graphics graphics = Graphics.FromImage(bitmap))
    {
        graphics.Clear(Color.White);
        graphics.DrawImage(image, new Rectangle(0, 0, width, height));
    }
    return NormalizedBitmapBounds(bitmap);
}

static RectangleF NormalizedBitmapBounds(Bitmap bitmap)
{
    BitmapData data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
    try
    {
        byte[] row = new byte[data.Stride];
        int left = bitmap.Width, top = bitmap.Height, right = -1, bottom = -1;
        for (int y = 0; y < bitmap.Height; y++)
        {
            Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, data.Stride);
            for (int x = 0; x < bitmap.Width; x++)
            {
                if (row[x * 3] > 250 && row[x * 3 + 1] > 250 && row[x * 3 + 2] > 250)
                    continue;
                if (x < left) left = x;
                if (x > right) right = x;
                if (y < top) top = y;
                bottom = y;
            }
        }
        Assert(right >= left && bottom >= top, "The exported page is blank.");
        return new RectangleF((float)left / bitmap.Width, (float)top / bitmap.Height, (float)(right - left) / bitmap.Width, (float)(bottom - top) / bitmap.Height);
    }
    finally
    {
        bitmap.UnlockBits(data);
    }
}

static bool ContainsStreamName(byte[] bytes, string name) =>
    bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(name)) >= 0;

static int CountOf(string text, string value)
{
    int count = 0;
    for (int index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        count++;
    return count;
}

static List<(string Title, int PageObjectId, float X, float Y)> PdfBookmarks(string text)
{
    var bookmarks = new List<(string Title, int PageObjectId, float X, float Y)>();
    const string marker = "/Title <";
    for (int index = text.IndexOf(marker, StringComparison.Ordinal); index >= 0; index = text.IndexOf(marker, index + marker.Length, StringComparison.Ordinal))
    {
        int hexStart = index + marker.Length;
        int hexEnd = text.IndexOf('>', hexStart);
        if (hexEnd < 0)
            break;
        int objectEnd = text.IndexOf(">>", hexEnd, StringComparison.Ordinal);
        if (objectEnd < 0)
            break;
        string hex = text.Substring(hexStart, hexEnd - hexStart);
        if (hex.Length < 4 || hex.Length % 2 != 0 || !hex.StartsWith("FEFF", StringComparison.OrdinalIgnoreCase))
            continue;
        string title = Encoding.BigEndianUnicode.GetString(Convert.FromHexString(hex[4..]));
        string entry = text.Substring(hexEnd, objectEnd - hexEnd);
        int destinationIndex = entry.IndexOf("/Dest [", StringComparison.Ordinal);
        float[]? destination = ReadNumbers(entry, "/XYZ ");
        if (destinationIndex < 0 || destination is null || destination.Length < 2)
            continue;
        string pageReference = entry[(destinationIndex + "/Dest [".Length)..].TrimStart();
        int pageObjectId = int.TryParse(pageReference.Split(' ')[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : -1;
        bookmarks.Add((title, pageObjectId, destination[0], destination[1]));
    }
    return bookmarks;
}

static List<RectangleF> PdfLinkRects(string text)
{
    var rects = new List<RectangleF>();
    const string marker = "/Subtype /Link";
    for (int index = text.IndexOf(marker, StringComparison.Ordinal); index >= 0; index = text.IndexOf(marker, index + marker.Length, StringComparison.Ordinal))
    {
        int rectIndex = text.IndexOf("/Rect [", index, StringComparison.Ordinal);
        if (rectIndex < 0)
            break;
        int rectEnd = text.IndexOf(']', rectIndex);
        if (rectEnd < 0)
            break;
        float[]? numbers = ReadNumbers(text.Substring(rectIndex, rectEnd - rectIndex), "/Rect [");
        if (numbers is null || numbers.Length < 4)
            continue;
        rects.Add(new RectangleF(numbers[0], numbers[1], numbers[2] - numbers[0], numbers[3] - numbers[1]));
    }
    return rects;
}

static float[]? ReadNumbers(string text, string marker)
{
    int start = text.IndexOf(marker, StringComparison.Ordinal);
    if (start < 0)
        return null;
    var numbers = new List<float>();
    foreach (string token in text[(start + marker.Length)..].Split(' ', StringSplitOptions.RemoveEmptyEntries))
    {
        if (token.StartsWith("null", StringComparison.Ordinal) || token.StartsWith("/", StringComparison.Ordinal) || token.StartsWith("]", StringComparison.Ordinal))
            break;
        if (!float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
            break;
        numbers.Add(value);
    }
    return numbers.Count == 0 ? null : numbers.ToArray();
}

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

public sealed record ReportItem(string Description, decimal Price, int Qty)
{
    public decimal Total => Price * Qty;
}
