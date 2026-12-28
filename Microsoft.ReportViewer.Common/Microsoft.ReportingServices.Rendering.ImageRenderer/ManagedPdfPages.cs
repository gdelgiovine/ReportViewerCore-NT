using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Printing;
using System.IO;

namespace Microsoft.ReportingServices.Rendering.ImageRenderer
{
    // Use the NT vector recorder directly, one physical RDL page at a time.
    // The existing RDL renderer still determines all geometry, data and pagination.
    internal sealed class ManagedPdfPages : IDisposable
    {
        private readonly Stream output;
        private readonly MemoryStream buffer;
        private readonly PrintDocument document;
        private readonly PdfPrintController controller;
        private readonly List<ManagedPdfLink> links = new List<ManagedPdfLink>();
        private readonly Dictionary<string, ManagedPdfLabelPoint> labelPoints = new Dictionary<string, ManagedPdfLabelPoint>(StringComparer.Ordinal);
        private readonly List<SizeF> pageSizes = new List<SizeF>();
        private PrintEventArgs printEvent;
        private PrintPageEventArgs pageEvent;
        private PDFLabel documentMapRoot;

        internal ManagedPdfPages(Stream output, string name)
        {
            this.output = output;
            buffer = new MemoryStream();
            document = new PrintDocument { DocumentName = name };
            controller = new PdfPrintController(buffer, leaveOpen: true) { VectorPages = true };
            document.PrintController = controller;
        }

        internal void SetDocumentMap(PDFLabel root)
        {
            documentMapRoot = root;
        }

        internal void AddLink(RectangleF rectangle, string uri)
        {
            if (string.IsNullOrEmpty(uri) || pageSizes.Count == 0) return;
            links.Add(new ManagedPdfLink
            {
                PageIndex = pageSizes.Count - 1,
                Rectangle = rectangle,
                Uri = uri
            });
        }

        internal void AddLabelPoint(string uniqueName, PointF point)
        {
            if (string.IsNullOrEmpty(uniqueName) || pageSizes.Count == 0) return;
            if (!labelPoints.ContainsKey(uniqueName))
            {
                labelPoints.Add(uniqueName, new ManagedPdfLabelPoint
                {
                    PageIndex = pageSizes.Count - 1,
                    Point = point
                });
            }
        }

        internal void Start()
        {
            printEvent = new PrintEventArgs();
            controller.OnStartPrint(document, printEvent);
        }

        internal System.Drawing.Graphics BeginPage(float widthMm, float heightMm)
        {
            int width = Math.Max(1, (int)Math.Round(widthMm * 100 / 25.4f));
            int height = Math.Max(1, (int)Math.Round(heightMm * 100 / 25.4f));
            var settings = new PageSettings
            {
                PaperSize = new PaperSize("RDL", width, height),
                Margins = new Margins(0, 0, 0, 0)
            };
            var bounds = new Rectangle(0, 0, width, height);
            pageEvent = new PrintPageEventArgs(null, bounds, bounds, settings);
            pageSizes.Add(new SizeF(widthMm, heightMm));
            return controller.OnStartPage(document, pageEvent);
        }

        internal void EndPage()
        {
            controller.OnEndPage(document, pageEvent);
            pageEvent = null;
        }

        internal void Finish()
        {
            if (printEvent == null) return;
            var args = printEvent;
            printEvent = null;
            controller.OnEndPrint(document, args);
            byte[] pdf = buffer.ToArray();
            if (pdf.Length > 0)
            {
                pdf = ManagedPdfPostProcessor.Append(pdf, links, documentMapRoot, labelPoints, pageSizes);
                output.Write(pdf, 0, pdf.Length);
                output.Flush();
            }
        }

        public void Dispose()
        {
            try
            {
                if (printEvent != null)
                {
                    printEvent.Cancel = true;
                    Finish();
                }
            }
            finally
            {
                document.Dispose();
                buffer.Dispose();
            }
        }
    }
}
