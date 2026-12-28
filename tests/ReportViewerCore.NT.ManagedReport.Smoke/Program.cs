using System.Diagnostics;
using System.Drawing;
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
    }
    if (OperatingSystem.IsWindows())
    {
        byte[] emf = RenderFormat(args[0], rows, title, "IMAGE", "<DeviceInfo><OutputFormat>EMF</OutputFormat></DeviceInfo>");
        Assert(emf.Length > 44 && emf[40] == 0x20 && emf[41] == 0x45 && emf[42] == 0x4D && emf[43] == 0x46, "IMAGE EMF does not have an EMF signature.");
        File.WriteAllBytes(Path.Combine(args[2], "report.emf"), emf);
        Console.WriteLine($"IMAGE EMF: {emf.Length} bytes");
    }
    else
    {
        Console.WriteLine("IMAGE EMF: skipped (Windows only).");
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

static bool ContainsStreamName(byte[] bytes, string name) =>
    bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(name)) >= 0;

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

public sealed record ReportItem(string Description, decimal Price, int Qty)
{
    public decimal Total => Price * Qty;
}
