using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Microsoft.Reporting.WinForms;

namespace ReportViewerCore.NT.Demo;

// Finestra di test: mostra gli RDLC con il layout testo gestito NT e permette l'esportazione PDF vettoriale.
internal sealed class DemoForm : Form
{
    private readonly ReportViewer viewer = new() { Dock = DockStyle.Fill };
    private readonly ComboBox scenarioBox = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox managedBox = new() { Text = "Testo NT (ManagedTextLayout)", AutoSize = true, Checked = true };

    private readonly Button exportButton = new() { Text = "Esporta PDF...", Location = new Point(660, 8), Size = new Size(130, 28) };
    private readonly Label statusLabel = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Text = "Pronto." };
    private readonly Stopwatch renderStopwatch = new();
    private bool initialized;
    private bool renderComplete;
    private Exception? renderError;

    public DemoForm()
    {
        Text = "ReportViewerCore NT - report con testo gestito e PDF vettoriale";
        MinimumSize = new Size(900, 500);
        Size = new Size(1100, 800);
        StartPosition = FormStartPosition.CenterScreen;
        // Conteggio pagine reale: in modalità stimata il viewer mostra 2 pagine finché non si sfoglia il report.
        viewer.PageCountMode = PageCountMode.Actual;

        var toolbar = new Panel { Dock = DockStyle.Top, Height = 44 };
        var caption = new Label { Text = "Report:", AutoSize = true, Location = new Point(12, 15) };
        scenarioBox.Location = new Point(70, 11);
        scenarioBox.Width = 340;
        foreach (var scenario in DemoReports.Scenarios)
            scenarioBox.Items.Add(scenario.DisplayName);
        scenarioBox.SelectedIndex = 0;
        managedBox.Location = new Point(426, 13);
        toolbar.Controls.AddRange(new Control[] { caption, scenarioBox, managedBox, exportButton });

        var statusBar = new Panel { Dock = DockStyle.Bottom, Height = 28 };
        statusLabel.Padding = new Padding(8, 0, 8, 0);
        statusBar.Controls.Add(statusLabel);

        Controls.Add(viewer);
        Controls.Add(statusBar);
        Controls.Add(toolbar);

        viewer.RenderingComplete += OnRenderingComplete;
        viewer.ReportError += OnReportError;
        scenarioBox.SelectedIndexChanged += (_, _) => LoadCurrentReport();
        managedBox.CheckedChanged += (_, _) => LoadCurrentReport();
        exportButton.Click += (_, _) => ExportPdf();
    }

    internal bool RenderComplete => renderComplete;

    internal Exception? RenderError => renderError;

    internal int PageCount => viewer.GetTotalPages();

    internal string StatusText => statusLabel.Text;

    internal void SelectScenario(string key)
    {
        int index = Array.FindIndex(DemoReports.Scenarios, s => s.Key == key);
        if (index < 0)
            throw new ArgumentException($"Scenario sconosciuto: '{key}'.", nameof(key));
        scenarioBox.SelectedIndex = index;
    }

    internal void SetManaged(bool managed)
    {
        managedBox.Checked = managed;
    }

    internal bool WaitForRender(TimeSpan timeout)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!renderComplete && stopwatch.Elapsed < timeout)
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }
        return renderComplete;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        initialized = true;
        LoadCurrentReport();
    }

    private ReportScenario CurrentScenario => DemoReports.Scenarios[Math.Max(scenarioBox.SelectedIndex, 0)];

    private void LoadCurrentReport()
    {
        if (!initialized)
            return;
        var scenario = CurrentScenario;
        renderComplete = false;
        renderError = null;
        AppContext.SetSwitch(DemoReports.ManagedSwitch, managedBox.Checked);
        statusLabel.Text = $"Rendering di {scenario.DisplayName}...";
        renderStopwatch.Restart();
        viewer.LocalReport.ReportPath = DemoReports.PathFor(scenario);
        viewer.LocalReport.DataSources.Clear();
        viewer.LocalReport.DataSources.Add(new ReportDataSource("Items", DemoReports.CreateRows(scenario.RowCount)));
        viewer.LocalReport.SetParameters(new ReportParameter("Title", scenario.Title));
        viewer.RefreshReport();
    }

    private void OnRenderingComplete(object sender, RenderingCompleteEventArgs e)
    {
        renderStopwatch.Stop();
        renderComplete = true;
        renderError = e.Exception;
        UpdateStatus();
    }

    private void OnReportError(object sender, ReportErrorEventArgs e)
    {
        renderStopwatch.Stop();
        renderComplete = true;
        renderError = e.Exception;
        e.Handled = true;
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        if (renderError is not null)
        {
            statusLabel.Text = "Errore: " + renderError.Message;
            return;
        }
        var scenario = CurrentScenario;
        // Su Windows il viewer resta sul testo legacy (identico al rendering originale), il PDF usa il backend NT.
        string textPath = !managedBox.Checked ? "legacy" : OperatingSystem.IsWindows() ? "viewer legacy, PDF NT" : "NT gestito";
        statusLabel.Text = $"{scenario.DisplayName} - {viewer.GetTotalPages()} pagine - " +
            $"rendering {renderStopwatch.Elapsed.TotalSeconds:F2} s - testo {textPath}";
    }

    private void ExportPdf()
    {
        var scenario = CurrentScenario;
        using var dialog = new SaveFileDialog
        {
            Title = "Esporta PDF vettoriale NT",
            Filter = "PDF (*.pdf)|*.pdf",
            FileName = scenario.Key + ".pdf",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        try
        {
            var (bytes, elapsed) = DemoReports.RenderPdf(scenario, managedBox.Checked);
            File.WriteAllBytes(dialog.FileName, bytes);
            statusLabel.Text = $"PDF esportato: {dialog.FileName} ({bytes.Length} byte, {elapsed.TotalSeconds:F2} s)";
        }
        catch (Exception ex)
        {
            statusLabel.Text = "Esportazione PDF non riuscita: " + ex.Message;
        }
    }
}
