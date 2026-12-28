using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Microsoft.ReportingServices.Rendering.RichText
{
	internal class RevertingDeviceContext : IDisposable
	{
		private Win32DCSafeHandle m_hdc;

		private Matrix m_matrix;

		private Win32.XFORM m_oldXForm;

		private Win32.XFORM m_xForm;

		private int m_oldMode;

		private Graphics m_graphics;

		private GraphicsUnit m_pageUnits;

		private float m_pageScale;

		internal Win32DCSafeHandle Hdc => m_hdc;

		internal Win32.XFORM XForm => m_xForm;

		internal RevertingDeviceContext(Graphics g, float dpi)
		{
			m_graphics = g;
			m_matrix = m_graphics.Transform;
			m_pageUnits = m_graphics.PageUnit;
			m_pageScale = m_graphics.PageScale;
			SetupGraphics(dpi);
		}

		public void Dispose()
		{
			if (m_matrix != null)
			{
				if (!Win32.SetWorldTransform(m_hdc, ref m_oldXForm))
				{
					Marshal.ThrowExceptionForHR(Marshal.GetHRForLastWin32Error());
				}
				if (Win32.SetGraphicsMode(m_hdc, m_oldMode) == 0)
				{
					Marshal.ThrowExceptionForHR(Marshal.GetHRForLastWin32Error());
				}
				m_matrix.Dispose();
				m_matrix = null;
			}
			if (!m_hdc.IsInvalid)
			{
				m_graphics.ReleaseHdc();
			}
			m_graphics.PageScale = m_pageScale;
			m_graphics.PageUnit = m_pageUnits;
			GC.SuppressFinalize(this);
		}

		private void SetupGraphics(float dpi)
		{
			m_graphics.PageUnit = GraphicsUnit.Pixel;
			m_graphics.PageScale = 1f;
			Rectangle deviceClip = GetDeviceClipBounds(m_graphics, m_matrix);
			m_hdc = new Win32DCSafeHandle(m_graphics.GetHdc(), ownsHandle: false);
			IntersectClip(m_hdc, deviceClip);
			m_oldXForm = default(Win32.XFORM);
			if (m_matrix != null)
			{
				m_xForm = new Win32.XFORM(m_matrix, m_pageUnits, dpi);
				m_oldMode = Win32.SetGraphicsMode(m_hdc, 2);
				if (!Win32.GetWorldTransform(m_hdc, ref m_oldXForm))
				{
					Marshal.ThrowExceptionForHR(Marshal.GetHRForLastWin32Error());
				}
				if (!Win32.SetWorldTransform(m_hdc, ref m_xForm))
				{
					Marshal.ThrowExceptionForHR(Marshal.GetHRForLastWin32Error());
				}
			}
			else
			{
				m_xForm = Win32.XFORM.Identity;
			}
		}

		// The device context returned by Graphics.GetHdc does not inherit the clip of the graphics
		// (System.Drawing.Managed hands out the pixels of the target surface as a plain device context),
		// so GDI text would be drawn outside the area the graphics is allowed to paint.
		internal static void IntersectClip(Win32DCSafeHandle hdc, Rectangle deviceClip)
		{
			if (hdc == null || hdc.IsInvalid || deviceClip.IsEmpty || deviceClip.Width <= 0 || deviceClip.Height <= 0)
			{
				return;
			}
			Win32.IntersectClipRect(hdc, deviceClip.Left, deviceClip.Top, deviceClip.Right, deviceClip.Bottom);
		}

		internal static Rectangle GetDeviceClipBounds(Graphics g, Matrix matrix)
		{
			bool disposeMatrix = false;
			if (g == null)
			{
				return Rectangle.Empty;
			}
			if (matrix == null)
			{
				matrix = g.Transform;
				disposeMatrix = true;
			}
			try
			{
				RectangleF visibleClipBounds = g.VisibleClipBounds;
				if (visibleClipBounds.Width <= 0f || visibleClipBounds.Height <= 0f)
				{
					return Rectangle.Empty;
				}
				PointF[] array = new PointF[2]
				{
					new PointF(visibleClipBounds.Left, visibleClipBounds.Top),
					new PointF(visibleClipBounds.Right, visibleClipBounds.Bottom)
				};
				matrix.TransformPoints(array);
				const int maxCoordinate = 10000000;
				int left = Clamp((int)Math.Ceiling(Math.Min(array[0].X, array[1].X)));
				int top = Clamp((int)Math.Ceiling(Math.Min(array[0].Y, array[1].Y)));
				int right = Clamp((int)Math.Floor(Math.Max(array[0].X, array[1].X)));
				int bottom = Clamp((int)Math.Floor(Math.Max(array[0].Y, array[1].Y)));
				if (right <= left || bottom <= top)
				{
					return Rectangle.Empty;
				}
				return Rectangle.FromLTRB(left, top, right, bottom);
				int Clamp(int value)
				{
					if (value < -maxCoordinate)
					{
						return -maxCoordinate;
					}
					return (value > maxCoordinate) ? maxCoordinate : value;
				}
			}
			finally
			{
				if (disposeMatrix)
				{
					matrix.Dispose();
				}
			}
		}
	}
}
