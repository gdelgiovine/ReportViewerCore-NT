# This project is not supported/developed by Microsoft

This project is a recompilation of WinForms ReportViewer (part of Microsoft SQL Server Reporting Services) for .NET 10 and .NET 11.

The control is built against [WinForms-NT](https://winforms-nt.org/), so it runs on any .NET 10+ target framework (not only `net*-windows`). Reference the `IceTeaGroup.WinForms-NT` package and do not set `UseWindowsForms`.

Sources and examples are available at https://github.com/lkosson/reportviewercore/

# Building

Every build of `Microsoft.ReportViewer.WinForms.csproj` also packs the NuGet package (`GeneratePackageOnBuild`), using the configuration that was just built (Debug or Release). The package is written to `..\artifacts` and, when the folder exists, copied to the local feed (`D:\LocalNuget` by default, override with `-p:LocalNuGetFeed=<path>`).