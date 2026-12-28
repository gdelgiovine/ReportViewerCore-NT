# ReportViewer Core
This project is a port of Microsoft Reporting Services (Report Viewer) to .NET 6+. It is feature-complete and ready for production use, but keep in mind it is not officially supported by Microsoft.

For version history and recent fixes, see [changelog](CHANGELOG.md).

# Why
With WinForms inclusion in .NET Core 3.1 and .NET 5 as a replacement for .NET Framework, it became feasible to port existing business desktop applications to .NET Core SDK to benefit from new C# and JIT features. Microsoft team stated on multiple occasions (https://github.com/dotnet/aspnetcore/issues/1528, https://github.com/dotnet/aspnetcore/issues/12666, https://github.com/dotnet/aspnetcore/issues/22304, https://github.com/dotnet/docs/issues/9607) that there are no plans to have official Reporting Services / ReportViewer package for .NET Core, which is a showstopper for applications using this technology for printing and reporting. The goal of this project is to provide transitional solution for such applications, until existing reports are reimplemented using more modern technology.

# How to use
You should be able to replace references to Report Viewer in your WinForms project with ones provided in this repo and use `Microsoft.Reporting.WinForms.ReportViewer` as usual. See project `ReportViewerCore.Sample.WinForms` for a simplified example using local report processing and `ReportViewerCore.Sample.WinFormsServer` for remote processing using Reporting Services server.

The WinForms projects (`Microsoft.ReportViewer.WinForms` and the two WinForms samples) target [WinForms-NT](https://winforms-nt.org/) instead of the Windows-only Windows Forms implementation. Your application project therefore needs:

 * a `net10.0` (or later) target framework, without the `-windows` suffix,
 * no `<UseWindowsForms>true</UseWindowsForms>` property,
 * a package reference to `IceTeaGroup.WinForms-NT` (which brings in `IceTeaGroup.SystemDrawing-NT`, the managed `System.Drawing` implementation used for all report rendering).

```xml
<PropertyGroup>
  <OutputType>WinExe</OutputType>
  <TargetFramework>net10.0</TargetFramework>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="IceTeaGroup.WinForms-NT" Version="1.0.0-preview.27" />
  <ProjectReference Include="..\Microsoft.ReportViewer.WinForms\Microsoft.ReportViewer.WinForms.csproj" />
</ItemGroup>
```

`ReportViewerCore.NETCore` is not a WinForms project, but it references the same managed `IceTeaGroup.SystemDrawing-NT` drawing library, so no `System.Drawing.Common`, GDI+ or `libgdiplus` dependency is required.

For ASP.NET Core applications, add reference to `Microsoft.Reporting.NETCore`, which is based on WinForms version with stripped UI, and load/render report programmatically. See project `ReportViewerCore.Console` for an example or use following code as a starting point:

    Stream reportDefinition; // your RDLC from file or resource
    IEnumerable dataSource; // your datasource for the report
    
    LocalReport report = new LocalReport();
    report.LoadReportDefinition(reportDefinition);
    report.DataSources.Add(new ReportDataSource("source", dataSource));
    report.SetParameters(new[] { new ReportParameter("Parameter1", "Parameter value") });
    byte[] pdf = report.Render("PDF");

For consuming Reporting Services (server-side) reports, use:

    ServerReport report = new ServerReport();
    report.ReportServerCredentials.NetworkCredentials = new NetworkCredential("login", "password", "DOMAIN");
    report.ReportServerUrl = new Uri("http://localhost/ReportServer");
    report.ReportPath = "/Invoice";
    report.SetParameters(new[] { new ReportParameter("Date", DateTime.Now.Date.ToString()) });
    byte[] pdf = report.Render("PDF");

or see project `ReportViewerCore.WinFormsServer` for more complete example.

There is no interactive, web-based report viewer provided in this project, but there are `HTML4.0` and `HTML5` rendering formats available. `HTML5` format has been modified to also work without JavaScript. See `ReportViewerCore.Sample.AspNetCore` project for a simple demo.

# Designing new reports

Visual Studio 2019 (version 16.9 and similar) does not include Report Designer by default. There is an extension provided by Microsoft called "[Microsoft RDLC Report Designer](https://marketplace.visualstudio.com/items?itemName=ProBITools.MicrosoftRdlcReportDesignerforVisualStudio-18001)" you need to be able to open and modify your reports. For Visual Studio 2022, you need "[Microsoft RDLC Report Designer 2022](https://marketplace.visualstudio.com/items?itemName=ProBITools.MicrosoftRdlcReportDesignerforVisualStudio2022)" extension.

Even after installing the extension, new dataset wizard fails to show classes from your project and .NET Core projects don't have `.datasource` file support either. The workaround is to create and add `.xsd` file to your project with definitions of types you want to use in your reports. You can either create this file by hand or use the following snippet to produce one for all the classes you need:

    var types = new[] { typeof(ReportItemClass1), typeof(ReportItemClass2), typeof(ReportItemClass3) };
    var xri = new System.Xml.Serialization.XmlReflectionImporter();
    var xss = new System.Xml.Serialization.XmlSchemas();
    var xse = new System.Xml.Serialization.XmlSchemaExporter(xss);
    foreach (var type in types)
    {
        var xtm = xri.ImportTypeMapping(type);
        xse.ExportTypeMapping(xtm);
    }
    using var sw = new System.IO.StreamWriter("ReportItemSchemas.xsd", false, Encoding.UTF8);
    for (int i = 0; i < xss.Count; i++)
    {
        var xs = xss[i];
        xs.Id = "ReportItemSchemas";
        xs.Write(sw);
    }

After including `ReportItemSchemas.xsd` file in your project, Report Designer should see a new datasource called `ReportItemSchemas` which you can use to add a dataset to your report.

# What works
 * RDLC file loading and compiling
 * Local data sources
 * Parameter passing
 * All rendering formats, including PDF and XLS
 * WinForms report preview
 * Remote processing using Reporting Services
 * Linux and MacOS support (all export formats rendered natively by the managed NT backend, no Wine required)
 * MSChart control

# Supported rendering formats

All formats are supported on Windows and, with the managed NT backend (`ReportViewerCore.NT.ManagedTextLayout` switch on, see "Experimental managed report text (NT)" below), on Linux and Mac OS as well. The NT backend is selected automatically on every platform other than Windows, so no Wine and no Win32 library is involved.

 * HTML4.0 / HTML5 / MHTML
 * PDF - vector, searchable, fonts subsetted and embedded; the CI job verifies it with `poppler-utils`
 * IMAGE - PNG, JPEG, GIF, BMP, TIFF (including multi-page TIFF) through the managed raster page surface, and EMF/EMFPLUS through the NT metafile recorder (played back by `SystemDrawing-NT` as well, so they work on every platform)
 * EXCEL (Microsoft Excel 97/2003) - BIFF8 `.xls` written by the managed Compound File writer, no Ole32
 * EXCELOPENXML (Microsoft Excel Open XML)
 * WORD (Microsoft Word 97/2003) - `.doc` written by the managed Compound File writer, no Ole32
 * WORDOPENXML (Microsoft Word Open XML)
 * CSV
 * XML

# Linux rendering

**Wine is not needed any more.** All the export formats (PDF, IMAGE raster formats, EMF/EMFPLUS, EXCEL, EXCELOPENXML, WORD, WORDOPENXML, MHTML, CSV, XML) are rendered entirely by `SystemDrawing-NT` and the managed renderers, so they run unchanged on Linux, Mac OS and Windows. The Linux CI job renders real RDLC reports in every format and checks the output with `poppler-utils`, `file`, `unzip` and `grep`.

The EMF/EMFPLUS metafile is recorded by the NT metafile recorder (`Metafile` created over the stream with the page frame stated in device pixels) and played back by `SystemDrawing-NT`, so it no longer needs Windows GDI. The EMF is a few MB, instead of the hundreds of MB produced by the legacy GDI text path.

The legacy text path (switch off) measures and draws text through Win32 GDI and Uniscribe on Windows; on other platforms the managed backend is selected automatically, so the switch has no effect there.

Historically Wine 5.0 or newer was required to run the Windows build of .NET on Linux for the legacy renderers (`wine64 ~/dotnet-windows/dotnet.exe YourApplication.dll`); that workaround is no longer needed.

# What doesn't work
 * Spatial SQL types. Those require `Microsoft.SqlServer.Types` package, which is available only in .NET Framework. Reports using SqlGeography won't load.
 * Expression sandboxing and code security. Do not load and run reports from untrusted sources.
 * Interactive web report preview. It is closely tied to WebForms and ASP.NET architecture and porting it to ASP.NET Core would involve rewriting significant portions of the codebase.
 * WinForms control designer. To use ReportViewer in your WinForms project, add the control programmatically, as in `ReportViewerCore.Sample.WinForms\ReportViewerForm.cs`.
 * Single .exe deployment. Roslyn needs to be able to reference .NET and ReportViewer assemblies at runtime. When compiled to a single file, those are unavailable and any non-trivial report won't compile.
 * Map control. Not really tested, but included in project anyway.
 * Non-Windows platforms: Microsoft [deprecated](https://aka.ms/systemdrawingnonwindows) `System.Drawing.Common` on non-Windows platforms and removed it in .NET 7. This repository does not depend on it any more (all rendering goes through the managed `SystemDrawing-NT`), so images and drawing work on Linux without `libgdiplus`. The only remaining non-Windows limitation is the legacy text backend, described in `Linux rendering`.

If you get `Version conflict detected for "Microsoft.CodeAnalysis.Common"` error when adding this NuGet package, try first adding `Microsoft.CodeAnalysis.CSharp.Workspaces 3.6.0` or `Microsoft.CodeAnalysis.Common 3.6.0` (manually selecting version 3.6.0) package to your project. For .NET 5 use 3.8.0 version. For .NET 6 use 4.0.1.

# Reporting bugs

Before reporting issue, please make sure that your problem occurs only when using this package, i.e. it doesn't happen on original Report Viewer. When filing an issue, include full exception stack trace and - where possible - provide relevant RDLC or a sample project.

# Sources
Source code for this project comes from decompiling Report Viewer for WinForms, version 15.0.1404.0 using ILSpy. Original Reporting Services use external Visual Basic and `System.CodeDom` compilation, both of which are not available in .NET Core. Those have been replaced with Roslyn Visual Basic compiler. References to .NET Framework assemblies have been updated to NuGet packages where possible. References to unavailable assemblies, such as `Microsoft.SqlServer.Types`, have been removed along with functionalities that depend on them. Sources are intentionally left formatted as decompiled by ILSpy.

Project `Microsoft.ReportViewer.WinForms` is mostly one-to-one recompilation of original ReportViewer for WinForms. Project `Microsoft.ReportViewer.NETCore` is heavilly stripped down version suitable for web applications, web services and batch processing.

# Binary package
A precompiled package is available as `ReportViewerCore.NETCore` and `ReportViewerCore.WinForms` at nuget.org: [ReportViewerCore.NETCore](https://www.nuget.org/packages/ReportViewerCore.NETCore/), [ReportViewerCore.WinForms](https://www.nuget.org/packages/ReportViewerCore.WinForms/). Legal aspects of redistributing binary package are uncertain. Feel free to compile this project on your own. You'll need Visual Studio 2022 (Community version will do) and .NET 6 SDK. Reference either `Microsoft.ReportViewer.NETCore.dll` or `Microsoft.ReportViewer.WinForms.dll` in your solution.

# License
Reporting Services is a free Microsoft product. While decompiling and modifying it for compatibility reasons is legal in my local jurisdiction, redistributing modified version most likely is not. Use at your own risk.


### Experimental managed report text (NT)

Enable explicitly at application startup, before constructing or rendering reports:

```csharp
AppContext.SetSwitch("ReportViewerCore.NT.ManagedTextLayout", true);
```

This selects the SystemDrawing-NT measuring and drawing backend for horizontal Latin LTR rich text, including accents and grapheme-safe forced wrapping. The PDF path uses the existing RDL hard-page paginator and NT vector printing, not Aspose, PDFium or an HTML-to-PDF conversion. The legacy Windows path is unchanged unless explicitly enabled.

The backend is chosen per font cache, not globally: on Windows the interactive viewer keeps the legacy GDI/Uniscribe text backend, so on-screen text is pixel-identical to the original renderer, while the PDF export, the raster export surfaces (IMAGE, which uses the managed raster page surface) and every platform other than Windows, where the legacy Win32 APIs do not exist, use the managed SystemDrawing-NT backend.

When the managed backend does draw to a raster surface it uses grid-fitted smoothing and the ClearType subpixel order read from the desktop settings; without the subpixel order SystemDrawing-NT falls back to grayscale coverage, which looks heavier. Both settings only affect raster surfaces: the PDF page graphics is a vector recorder and produces the same file regardless of them.

Verified by the managed report CI job on Linux (the Windows-only modes, `legacy` and `parity`, and the WinForms-NT demo self-test are run locally on Windows), using real RDLC reports rendered by `tests/ReportViewerCore.NT.ManagedReport.Smoke` (modes `managed`, `viewer`, `multipage`, `content`, `bookmarks`, `large`, `formats`):

- text and shapes are emitted as vector operations, with a `/ToUnicode` map per font so the text stays searchable and selectable;
- every used font is subsetted and embedded as a TrueType program (`/FontFile2`);
- reports paginate into the expected number of pages;
- embedded images, including PNG images with alpha, are drawn as image XObjects with a soft mask (`/SMask`) for transparency;
- charts are produced by the existing charting code and embedded as images;
- the managed and the legacy renderer agree on page count and on the number of rendered text runs;
- document map labels (report items and group labels) become PDF bookmarks in an `/Outlines` tree and hyperlinks become `/Link` annotations, appended to the managed PDF as an incremental update; the `bookmarks` mode renders `Bookmarks.rdlc` and checks the bookmark titles, their `/Dest` coordinates and the link rectangles against the legacy writer;
- the `formats` mode exports PNG, JPEG, GIF, BMP, TIFF, multi-page TIFF, EMF, EMFPLUS, XLS, XLSX, DOC, DOCX, MHTML and CSV for both `Report.rdlc` and `Content.rdlc` (images and chart included), validates each payload, reloads the EMF/EMFPLUS metafiles with `SystemDrawing-NT` and compares their normalized content bounds with the PNG export, and writes everything to disk; the Linux CI job then checks the files with `file`, `identify`, `unzip` and `grep`, and the CFB writer output has been verified byte for byte with Windows `StgOpenStorage`.

RTL/complex scripts, rotated text, selection/search highlighting and the legacy PDF writer options are not yet supported; this is an experimental path, not a parity claim. RDL style transparency (`#AARRGGBB` colors, `Transparency` and `BackgroundImageTransparency`) is rejected by the report validator or ignored by the renderer in both the managed and the legacy path; only alpha inside images is honored. The `large` mode renders 10,000 rows and prints render time and peak working set for both renderers.

The managed PDF is generated entirely by NT. Poppler utilities (`pdftotext`, `pdffonts`, `pdfinfo`, `pdfimages`) are used only by the Linux CI job to independently verify searchable text, font embedding, images and page count; they are not referenced, shipped, or invoked by the product.

#### WinForms-NT demo

`tests/ReportViewerCore.NT.WinForms.Demo` is a WinForms-NT window that shows the same RDLC reports through the native `ReportViewer`: pick a scenario (content with image, chart and shapes, simple, multipage with 150 rows, large with 10,000 rows), clear `Testo NT (ManagedTextLayout)` to export the PDF with the legacy renderer, and use **Esporta PDF...** for the vector PDF. The status bar prints the page count reported by the viewer, the render time and the active text path: on Windows the viewer always draws with the legacy text backend (identical to the original rendering) while the PDF uses the managed NT backend when the switch is on.

```
dotnet run --project tests\ReportViewerCore.NT.WinForms.Demo -c Release
```

The viewer paginates interactively, as the original Report Viewer does: interactive (soft) page breaks use `InteractiveHeight`, which defaults to `PageHeight` and ignores the page margins, while the PDF renderer uses the printable area (page size minus margins). The reports used by the demo and the smoke tests (`Report.rdlc`, `Content.rdlc`) set `InteractiveHeight` to the printable height (`25.7cm` for A4 with `2cm` margins), so the viewer and the exported PDF break on the same pages; `--selftest` fails when the viewer page count differs from the PDF page count.

The demo also runs without a display: it renders the viewer headlessly, exports the PDF and saves a PNG of the window. In NT mode --selftest also renders the same report with the legacy text path and compares the report area pixel by pixel (the status bar, which prints the active text path, is excluded); on Windows the two images must be identical, so any layout or glyph regression in the viewer fails the check.

```
dotnet run --project tests\ReportViewerCore.NT.WinForms.Demo -c Release -- --selftest content out\content.pdf out\content.png
dotnet run --project tests\ReportViewerCore.NT.WinForms.Demo -c Release -- --selftest multipage out\multipage.pdf out\multipage.png legacy
```
