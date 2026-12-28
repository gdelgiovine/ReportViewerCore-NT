using System.Diagnostics;
using System.Globalization;
using System.IO;
using Core = Microsoft.Reporting.NETCore;

namespace ReportViewerCore.NT.Demo;

internal sealed record ReportScenario(string Key, string DisplayName, string FileName, int RowCount, string Title);

internal static class DemoReports
{
    public const string ManagedSwitch = "ReportViewerCore.NT.ManagedTextLayout";

    public static readonly ReportScenario[] Scenarios =
    {
        new("content", "Contenuti NT: immagini, grafico, forme", "Content.rdlc", 2, "NT demo - contenuti"),
        new("simple", "Report semplice", "Report.rdlc", 2, "NT demo - semplice"),
        new("multipage", "Multipagina (150 righe)", "Report.rdlc", 150, "NT demo - multipagina"),
        new("large", "Grande (10.000 righe)", "Report.rdlc", 10000, "NT demo - grande"),
    };

    public static ReportScenario Find(string key) =>
        Scenarios.FirstOrDefault(s => s.Key == key) ?? throw new ArgumentException($"Scenario sconosciuto: '{key}'.", nameof(key));

    public static string PathFor(ReportScenario scenario) => Path.Combine(AppContext.BaseDirectory, scenario.FileName);

    public static ReportItem[] CreateRows(int count)
    {
        if (count <= 2)
            return new[] { new ReportItem("NT caffè office", 2m, 4), new ReportItem("NT report item", 3m, 2) };
        string format = count >= 10000 ? "00000" : "000";
        return Enumerable.Range(1, count)
            .Select(i => new ReportItem($"NT row {i.ToString(format, CultureInfo.InvariantCulture)}", i, 2))
            .ToArray();
    }

    // Esporta con una LocalReport dedicata, così l'esportazione non disturba il rendering del viewer.
    public static (byte[] Bytes, TimeSpan Elapsed) RenderPdf(ReportScenario scenario, bool managed)
    {
        AppContext.SetSwitch(ManagedSwitch, managed);
        using var report = new Core.LocalReport();
        report.ReportPath = PathFor(scenario);
        report.DataSources.Add(new Core.ReportDataSource("Items", CreateRows(scenario.RowCount)));
        report.SetParameters(new Core.ReportParameter("Title", scenario.Title));
        var stopwatch = Stopwatch.StartNew();
        byte[] bytes = report.Render("PDF");
        stopwatch.Stop();
        return (bytes, stopwatch.Elapsed);
    }
}
