# This project is not supported/developed by Microsoft

This project is aimed at porting Microsoft SQL Server Reporting Services (Report Viewer) to .NET 10 and .NET 11. Sources and examples are available at https://github.com/lkosson/reportviewercore/

# Basic usage


    Stream reportDefinition; // your RDLC from file or resource
    IEnumerable dataSource; // your datasource for the report
    
    LocalReport report = new LocalReport();
    report.LoadReportDefinition(reportDefinition);
    report.DataSources.Add(new ReportDataSource("source", dataSource));
    report.SetParameters(new[] { new ReportParameter("Parameter1", "Parameter value") });
    byte[] pdf = report.Render("PDF");

# Building

Every build of `Microsoft.ReportViewer.NETCore.csproj` also packs the NuGet package (`GeneratePackageOnBuild`), using the configuration that was just built (Debug or Release). The package is written to `..\artifacts` and, when the folder exists, copied to the local feed (`D:\LocalNuget` by default, override with `-p:LocalNuGetFeed=<path>`).
