using System;
using System.Drawing;
using System.Drawing.Printing;
using System.IO;

namespace Microsoft.ReportingServices.Rendering.ImageRenderer
{
    // Use the NT vector recorder directly, one physical RDL page at a time.
    // The existing RDL renderer still determines all geometry, data and pagination.
    internal sealed class ManagedPdfPages : IDisposable
    {
        private readonly PrintDocument document;
        private readonly PdfPrintController controller;
        private PrintEventArgs printEvent;
        private PrintPageEventArgs pageEvent;

        internal ManagedPdfPages(Stream output, string name)
        {
            document = new PrintDocument { DocumentName = name };
            controller = new PdfPrintController(output, leaveOpen: true) { VectorPages = true };
            document.PrintController = controller;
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
            }
        }
    }
}
