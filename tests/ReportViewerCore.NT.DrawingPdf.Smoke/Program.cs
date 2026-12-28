using System.Drawing;
using System.Drawing.Printing;
using System.Text;

// Capability probe for a future portable RDL rendering surface; not an RDL renderer.
using var output = new MemoryStream();
using var document = new PrintDocument { DocumentName = "ReportViewerCore-NT drawing PDF probe" };
var controller = new PdfPrintController(output, leaveOpen: true) { VectorPages = true };
document.PrintController = controller;
var page = 0;
document.PrintPage += (_, args) =>
{
    var graphics = args.Graphics ?? throw new InvalidOperationException("No drawing surface.");
    using var font = new Font(FontFamily.GenericSansSerif, 14);
    graphics.DrawString($"Page {page + 1} — caffè", font, Brushes.Black, 50, 50);
    graphics.DrawRectangle(Pens.Black, 50, 100, 160, 80);
    args.HasMorePages = ++page < 2;
};
document.Print();
var pdf = output.ToArray();
if (!pdf.AsSpan().StartsWith("%PDF-"u8) || controller.PageCount != 2 || page != 2)
    throw new InvalidOperationException("Expected a complete two-page PDF.");
if (!Encoding.ASCII.GetString(pdf).Contains("%%EOF"))
    throw new InvalidOperationException("Incomplete PDF.");
Console.WriteLine("PASS SystemDrawing-NT vector PDF capability (two pages); not an RDL layout test.");
