namespace ReportViewerCore.NT.Demo;

public sealed record ReportItem(string Description, decimal Price, int Qty)
{
    public decimal Total => Price * Qty;
}
