using Microsoft.ReportingServices.Interfaces;
using Microsoft.ReportingServices.Rendering.HPBProcessing;
using Microsoft.ReportingServices.Rendering.RichText;
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.IO;
using System.Linq;

namespace Microsoft.ReportingServices.Rendering.ImageRenderer
{
	internal sealed class MetafileGraphics : Graphics
	{
		private class BoolRef
		{
			public bool IsValid;

			public bool Value;
		}

		private static BoolRef m_isAnamorphicResult = new BoolRef();

		private static object m_syncRoot = new object();

		private Metafile m_metafile;

		internal MetafileGraphics(float dpiX, float dpiY)
			: base(dpiX, dpiY)
		{
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing && m_metafile != null)
			{
				ExecuteSync(delegate
				{
					m_metafile.Dispose();
				});
				m_metafile = null;
			}
			base.Dispose(disposing);
		}

		internal override void CacheHdc(bool createNewHdc)
		{
			base.CacheHdc(createNewHdc: true);
		}

		internal override void ReleaseCachedHdc(bool releaseHdc)
		{
			base.ReleaseCachedHdc(releaseHdc: true);
		}

		internal override void ExecuteSync(SynchronizedOperation synchronizedOperation)
		{
			lock (m_syncRoot)
			{
				synchronizedOperation();
			}
		}

		internal override void Save(Stream outputStream, PaginationSettings.FormatEncoding outputFormat)
		{
			if (m_metafile != null)
			{
				ExecuteSync(delegate
				{
					m_metafile.Dispose();
				});
				m_metafile = null;
			}
			outputStream.Flush();
			(outputStream as IRenderStream)?.Finish();
		}

		internal void NewPage(Stream stream, PaginationSettings.FormatEncoding outputFormat, float pageWidth, float pageHeight, int dpiX, int dpiY)
		{
			if (m_graphicsBase != null)
			{
				ReleaseCachedHdc(releaseHdc: true);
				m_graphicsBase.Dispose();
				m_graphicsBase = null;
			}
			// Outside Windows there is no device context: the managed metafile ignores the reference handle and
			// records against its 96 dpi display reference device.
			System.Drawing.Graphics graphics = OperatingSystem.IsWindows() ? CreateMetafileGraphics() : null;
			IntPtr hdc = graphics != null ? graphics.GetHdc() : IntPtr.Zero;
			EmfType emfType = EmfType.EmfPlusOnly;
			if (outputFormat == PaginationSettings.FormatEncoding.EMF)
			{
				emfType = EmfType.EmfPlusDual;
			}
			try
			{
				RectangleF rect = CalculateMetafileRectangle(pageWidth, pageHeight, dpiX, dpiY);
				ExecuteSync(delegate
				{
					m_metafile = new Metafile(stream, hdc, rect, MetafileFrameUnit.Pixel, emfType);
					m_graphicsBase = System.Drawing.Graphics.FromImage(m_metafile);
					Graphics.SetGraphicsProperties(m_graphicsBase);
					m_managedSurface = ManagedMode;
				});
			}
			finally
			{
				if (graphics != null)
				{
					if (hdc != IntPtr.Zero)
					{
						graphics.ReleaseHdc(hdc);
					}
					graphics.Dispose();
					graphics = null;
				}
			}
		}

		internal System.Drawing.Graphics CreateMetafileGraphics()
		{
			if (OperatingSystem.IsWindows() && IsAspectRatioMetafileAnamorphic())
			{
				string[] logicalPrinters = new string[2]
				{
					"Microsoft Print to PDF",
					"Microsoft XPS Document Writer"
				};
				string text = PrinterSettings.InstalledPrinters.OfType<string>().FirstOrDefault((string name) => logicalPrinters.Contains(name));
				if (!string.IsNullOrEmpty(text))
				{
					return new PrinterSettings
					{
						PrinterName = text
					}.CreateMeasurementGraphics();
				}
			}
			return System.Drawing.Graphics.FromImage(m_imageBase);
		}

		internal static bool IsAspectRatioMetafileAnamorphic()
		{
			if (!OperatingSystem.IsWindows())
			{
				// Only the Windows printer metafiles report different horizontal and vertical resolutions.
				return false;
			}
			if (!m_isAnamorphicResult.IsValid)
			{
				lock (m_isAnamorphicResult)
				{
					using (Stream stream = new MemoryStream())
					{
						using (Bitmap image = new Bitmap(2, 2))
						{
							using (System.Drawing.Graphics graphics = System.Drawing.Graphics.FromImage(image))
							{
								IntPtr hdc = graphics.GetHdc();
								try
								{
									using (Metafile metafile = new Metafile(stream, hdc, new System.Drawing.Rectangle(0, 0, 100, 100), MetafileFrameUnit.GdiCompatible, EmfType.EmfPlusDual))
									{
										using (System.Drawing.Graphics graphics2 = System.Drawing.Graphics.FromImage(metafile))
										{
											graphics2.DrawRectangle(Pens.Black, new System.Drawing.Rectangle(0, 0, 10, 10));
										}
										float verticalResolution = metafile.VerticalResolution;
										float horizontalResolution = metafile.HorizontalResolution;
										m_isAnamorphicResult.IsValid = true;
										m_isAnamorphicResult.Value = (Math.Abs((verticalResolution - horizontalResolution) / horizontalResolution * 100f) > 3f);
									}
								}
								finally
								{
									graphics.ReleaseHdc(hdc);
								}
							}
						}
					}
				}
			}
			return m_isAnamorphicResult.Value;
		}

		private static RectangleF CalculateMetafileRectangle(float pageWidth, float pageHeight, float DpiX, float DpiY)
		{
			// The frame is stated in the same device pixels the page is drawn with, so it always matches the page
			// extent whatever reference device the metafile gets. The legacy code converted those pixels to
			// 0.01 mm with the device caps of the reference DC, which on a managed (SystemDrawing-NT) DC report a
			// screen-like physical size and shrink the recorded page inside the frame.
			double num = SharedRenderer.ConvertToPixels(pageWidth, DpiX);
			double num2 = SharedRenderer.ConvertToPixels(pageHeight, DpiY);
			return new RectangleF(0f, 0f, (float)num, (float)num2);
		}
	}
}
