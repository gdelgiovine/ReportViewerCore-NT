using System.Drawing;
using System.Windows.Forms;
using System.Windows.Forms.Platform.Headless;

namespace ReportViewerCore.NT.Demo;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--selftest")
            return SelfTest(args);
        Application.Run(new DemoForm());
        return 0;
    }

    // Esecuzione senza display: renderizza il viewer, esporta il PDF e salva un PNG della finestra.
    private static int SelfTest(string[] args)
    {
        if (args.Length < 4 || args.Length > 5)
        {
            Console.Error.WriteLine("Uso: --selftest <scenario> <pdf> <png> [legacy]");
            return 2;
        }
        var scenario = DemoReports.Find(args[1]);
        bool managed = args.Length < 5 || args[4] != "legacy";
        Application.SetPlatform(new HeadlessPlatform(new Size(1100, 800)));
        if (!TryRenderViewer(scenario, managed, out var bitmap, out int pageCount, out string status))
            return 1;
        using (bitmap)
        {
            var (pdf, elapsed) = DemoReports.RenderPdf(scenario, managed);
            File.WriteAllBytes(args[2], pdf);
            bitmap.Save(args[3], System.Drawing.Imaging.ImageFormat.Png);
            int pdfPages = PdfFacts.Read(pdf).Pages;
            Console.WriteLine($"Viewer: {status}");
            Console.WriteLine($"PDF: {pdfPages} pagine, {pdf.Length} byte in {elapsed.TotalSeconds:F2} s -> {args[2]}");
            // La paginazione interattiva usa InteractiveHeight, quella PDF l'area stampabile: l'RDLC li tiene allineati.
            if (pageCount != pdfPages)
            {
                Console.Error.WriteLine($"Paginazione diversa: viewer {pageCount} pagine, PDF {pdfPages} pagine.");
                return 1;
            }
            if (!managed)
                return 0;
            // Il testo NT e quello legacy devono essere identici pixel per pixel nell'area del report.
            if (!TryRenderViewer(scenario, managed: false, out var legacyBitmap, out _, out _))
                return 1;
            using (legacyBitmap)
            {
                int differing = CountDifferingPixels(bitmap, legacyBitmap, out int total);
                Console.WriteLine($"Confronto viewer NT/legacy: {differing}/{total} pixel diversi.");
                if (differing > 0)
                {
                    Console.Error.WriteLine($"Differenze grafiche nel viewer: {differing} pixel diversi dal rendering legacy.");
                    return 1;
                }
            }
            return 0;
        }
    }

    private static bool TryRenderViewer(ReportScenario scenario, bool managed, out Bitmap bitmap, out int pageCount, out string status)
    {
        bitmap = null!;
        pageCount = 0;
        status = string.Empty;
        using var form = new DemoForm();
        form.SetManaged(managed);
        form.SelectScenario(scenario.Key);
        form.Show();
        if (!form.WaitForRender(TimeSpan.FromSeconds(120)))
        {
            Console.Error.WriteLine("Timeout del rendering nel viewer.");
            return false;
        }
        if (form.RenderError is { } error)
        {
            Console.Error.WriteLine(error);
            return false;
        }
        pageCount = form.PageCount;
        status = form.StatusText;
        bitmap = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bitmap, new Rectangle(0, 0, bitmap.Width, bitmap.Height));
        return true;
    }

    // Confronta pixel per pixel l'area del report (barra di stato esclusa, contiene il testo di stato).
    private static int CountDifferingPixels(Bitmap first, Bitmap second, out int total)
    {
        const int left = 8;
        const int top = 104;
        const int right = 1092;
        const int bottom = 760;
        int differing = 0;
        total = 0;
        int maxX = Math.Min(Math.Min(right, first.Width), second.Width);
        int maxY = Math.Min(Math.Min(bottom, first.Height), second.Height);
        for (int y = top; y < maxY; y++)
        {
            for (int x = left; x < maxX; x++)
            {
                total++;
                if (first.GetPixel(x, y) != second.GetPixel(x, y))
                    differing++;
            }
        }
        return differing;
    }
}