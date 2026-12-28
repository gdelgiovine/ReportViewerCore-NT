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
using var report = new Core.LocalReport();
report.ReportPath = args[0];
report.DataSources.Add(new Core.ReportDataSource("Items", rows));
report.SetParameters(new Core.ReportParameter("Title", title));
var pdf = report.Render("PDF");
if (!pdf.AsSpan().StartsWith("%PDF-"u8) || !Encoding.ASCII.GetString(pdf).Contains("%%EOF"))
    throw new InvalidOperationException("Incomplete RDLC PDF.");
File.WriteAllBytes(args[2], pdf);
Console.WriteLine($"PASS RDLC PDF ({args[1]}, {pdf.Length} bytes).");

public sealed record ReportItem(string Description, decimal Price, int Qty)
{
    public decimal Total => Price * Qty;
}
