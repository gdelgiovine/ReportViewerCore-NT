using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using System.Windows.Forms.Platform.Headless;
using Core = Microsoft.Reporting.NETCore;
using Forms = Microsoft.Reporting.WinForms;

// Exercise a real RDLC with the shared HPB and native viewer code, not a standalone drawing probe.
if (args.Length != 3) throw new ArgumentException("Expected RDLC path, mode, output path.");
AppContext.SetSwitch("ReportViewerCore.NT.ManagedTextLayout", args[1] != "legacy");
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

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

public sealed record ReportItem(string Description, decimal Price, int Qty)
{
    public decimal Total => Price * Qty;
}
