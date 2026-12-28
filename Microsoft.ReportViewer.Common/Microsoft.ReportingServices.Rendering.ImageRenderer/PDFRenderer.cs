using Microsoft.ReportingServices.Interfaces;
using Microsoft.ReportingServices.OnDemandReportRendering;
using Microsoft.ReportingServices.Rendering.HPBProcessing;
using Microsoft.ReportingServices.Rendering.RPLProcessing;
using Microsoft.ReportingServices.Rendering.RichText;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;

namespace Microsoft.ReportingServices.Rendering.ImageRenderer
{
	internal sealed class PDFRenderer : RendererBase
	{
		private bool m_humanReadablePDF;

		private bool m_printOnOpen;

		private bool m_test;

		private FontEmbedding m_embedFonts = FontEmbedding.Subset;

		private const string FONT_EMBEDDING_NONE = "None";

		private const string FONT_EMBEDDING_SUBSET = "Subset";

		public override string LocalizedName => ImageRendererRes.PDFLocalizedName;

		protected override void Render(Microsoft.ReportingServices.OnDemandReportRendering.Report report, NameValueCollection deviceInfo, Hashtable renderProperties, CreateAndRegisterStream createAndRegisterStream)
		{
            if (ManagedTextLayout.Enabled)
            {
                RenderManaged(report, deviceInfo, renderProperties, createAndRegisterStream);
                return;
            }
			PaginationSettings paginationSettings = new PaginationSettings(report, deviceInfo);
			paginationSettings.UseEmSquare = true;
			paginationSettings.MeasureTextDpi = 1000;
			paginationSettings.UseGenericDefault = false;
			if (paginationSettings.DynamicImageDpiX == 96)
			{
				paginationSettings.DynamicImageDpiX = 300;
			}
			if (paginationSettings.DynamicImageDpiY == 96)
			{
				paginationSettings.DynamicImageDpiY = 300;
			}
			BufferedStream bufferedStream;
			using (Microsoft.ReportingServices.Rendering.HPBProcessing.HPBProcessing hPBProcessing = new Microsoft.ReportingServices.Rendering.HPBProcessing.HPBProcessing(report, paginationSettings, createAndRegisterStream, ref renderProperties))
			{
				hPBProcessing.SetContext(hPBProcessing.PaginationSettings.StartPage, hPBProcessing.PaginationSettings.EndPage);
				using (Renderer renderer = new Renderer(physicalPagination: true))
				{
					bufferedStream = new BufferedStream(createAndRegisterStream(report.Name, "pdf", null, "application/pdf", willSeek: false, StreamOper.CreateAndRegister));
					using (PDFWriter pDFWriter = new PDFWriter(renderer, bufferedStream, disposeRenderer: false, createAndRegisterStream, hPBProcessing.PaginationSettings.DpiX, hPBProcessing.PaginationSettings.DpiY))
					{
						pDFWriter.HumanReadablePDF = m_humanReadablePDF;
						pDFWriter.PrintOnOpen = m_printOnOpen;
						pDFWriter.Test = m_test;
						pDFWriter.EmbedFonts = m_embedFonts;
						if (report.HasDocumentMap)
						{
							DocumentMap documentMap = null;
							try
							{
								documentMap = report.DocumentMap;
								if (documentMap != null)
								{
									if (documentMap.MoveNext())
									{
										DocumentMapNode current = documentMap.Current;
										HandleDocumentMap(documentMap, pDFWriter.DocumentMapRootLabel = new PDFLabel(current.Id, current.Label), 1);
									}
									if (pDFWriter.DocumentMapRootLabel.Children == null || pDFWriter.DocumentMapRootLabel.Children.Count == 0)
									{
										pDFWriter.DocumentMapRootLabel = null;
									}
									else
									{
										pDFWriter.DocumentMapLabelPoints = new Dictionary<string, PDFPagePoint>();
									}
								}
							}
							finally
							{
								documentMap?.Dispose();
							}
						}
						int num = hPBProcessing.PaginationSettings.StartPage;
						pDFWriter.BeginReport(hPBProcessing.PaginationSettings.MeasureTextDpi, hPBProcessing.PaginationSettings.MeasureTextDpi);
						while (true)
						{
							hPBProcessing.GetNextPage(out RPLReport rplReport);
							if (rplReport == null)
							{
								break;
							}
							renderer.ProcessPage(rplReport, num, hPBProcessing.SharedFontCache, hPBProcessing.GlyphCache);
							rplReport.Release();
							rplReport = null;
							num++;
						}
						pDFWriter.EndReport();
					}
				}
			}
			bufferedStream.Flush();
		}

        private void RenderManaged(Microsoft.ReportingServices.OnDemandReportRendering.Report report, NameValueCollection deviceInfo, Hashtable renderProperties, CreateAndRegisterStream createAndRegisterStream)
        {
            if (m_printOnOpen || m_humanReadablePDF || m_test || m_embedFonts != FontEmbedding.Subset)
                throw new NotSupportedException("The experimental NT PDF renderer does not yet support the legacy PDF writer options.");
            var settings = new PaginationSettings(report, deviceInfo);
            settings.UseEmSquare = false;
            settings.MeasureTextDpi = 96;
            settings.UseGenericDefault = false;
            PDFLabel documentMapRoot = CreateDocumentMapRoot(report);
            using var pagination = new Microsoft.ReportingServices.Rendering.HPBProcessing.HPBProcessing(report, settings, createAndRegisterStream, ref renderProperties);
            pagination.SetContext(settings.StartPage, settings.EndPage);
            using var renderer = new Renderer(physicalPagination: true);
            Stream output = createAndRegisterStream(report.Name, "pdf", null, "application/pdf", willSeek: false, StreamOper.CreateAndRegister);
            using var writer = new ImageWriter(renderer, output, disposeRenderer: false, createAndRegisterStream, settings.DpiX, settings.DpiY);
            writer.UseManagedPdf(report.Name, documentMapRoot);
            writer.BeginReport(settings.MeasureTextDpi, settings.MeasureTextDpi);
            int page = settings.StartPage;
            while (true)
            {
                pagination.GetNextPage(out RPLReport rpl);
                if (rpl == null) break;
                try { renderer.ProcessPage(rpl, page++, pagination.SharedFontCache, pagination.GlyphCache); }
                finally { rpl.Release(); }
            }
            writer.EndReport();
        }

        private static PDFLabel CreateDocumentMapRoot(Microsoft.ReportingServices.OnDemandReportRendering.Report report)
        {
            if (!report.HasDocumentMap)
            {
                return null;
            }
            DocumentMap documentMap = null;
            try
            {
                documentMap = report.DocumentMap;
                if (documentMap == null || !documentMap.MoveNext())
                {
                    return null;
                }
                DocumentMapNode current = documentMap.Current;
                PDFLabel root = new PDFLabel(current.Id, current.Label);
                HandleDocumentMap(documentMap, root, 1);
                if (root.Children == null || root.Children.Count == 0)
                {
                    return null;
                }
                return root;
            }
            finally
            {
                documentMap?.Dispose();
            }
        }

        private static void HandleDocumentMap(DocumentMap documentMap, PDFLabel currentLabel, int currentLevel)
		{
			while (documentMap.MoveNext())
			{
				DocumentMapNode current = documentMap.Current;
				PDFLabel pDFLabel = new PDFLabel(current.Id, current.Label);
				if (current.Level > currentLevel)
				{
					if (currentLabel.Children == null)
					{
						currentLabel.Children = new List<PDFLabel>();
					}
					currentLabel.Children.Add(pDFLabel);
					pDFLabel.Parent = currentLabel;
					currentLevel++;
				}
				else if (current.Level == currentLevel)
				{
					currentLabel.Parent.Children.Add(pDFLabel);
					pDFLabel.Parent = currentLabel.Parent;
				}
				else
				{
					for (int num = currentLevel - current.Level; num >= 0; num--)
					{
						currentLabel = currentLabel.Parent;
					}
					currentLabel.Children.Add(pDFLabel);
					pDFLabel.Parent = currentLabel;
					currentLevel = current.Level;
				}
				currentLabel = pDFLabel;
			}
		}

		private static FontEmbedding ParseDeviceInfoFontEmbedding(string fontEmbeddingValue, FontEmbedding defaultValue)
		{
			if (string.Compare(fontEmbeddingValue, "None", StringComparison.OrdinalIgnoreCase) == 0)
			{
				return FontEmbedding.None;
			}
			if (string.Compare(fontEmbeddingValue, "Subset", StringComparison.OrdinalIgnoreCase) == 0)
			{
				return FontEmbedding.Subset;
			}
			return defaultValue;
		}

		protected override void ParseDeviceInfo(ref NameValueCollection deviceInfo)
		{
			if (deviceInfo == null)
			{
				return;
			}
			for (int i = 0; i < deviceInfo.Count; i++)
			{
				string text = deviceInfo.Keys[i];
				string text2 = deviceInfo[i];
				switch (text.ToUpper(CultureInfo.InvariantCulture))
				{
				case "HUMANREADABLEPDF":
					m_humanReadablePDF = RendererBase.ParseDeviceInfoBoolean(text2, defaultValue: false);
					break;
				case "PRINTONOPEN":
					m_printOnOpen = RendererBase.ParseDeviceInfoBoolean(text2, defaultValue: false);
					break;
				case "EMBEDFONTS":
					m_embedFonts = ParseDeviceInfoFontEmbedding(text2, FontEmbedding.Subset);
					break;
				case "TEST":
					m_test = RendererBase.ParseDeviceInfoBoolean(text2, defaultValue: false);
					break;
				}
			}
		}
	}
}

