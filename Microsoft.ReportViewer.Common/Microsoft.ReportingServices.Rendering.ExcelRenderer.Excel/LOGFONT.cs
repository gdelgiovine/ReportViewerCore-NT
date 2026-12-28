using System.Runtime.InteropServices;

namespace Microsoft.ReportingServices.Rendering.ExcelRenderer.Excel
{
	// CharSet.Unicode (not Auto) so the layout matches LOGFONTW on every platform: outside
	// Windows, CharSet.Auto would marshal lfFaceName as ANSI and change the structure size.
	[StructLayout(LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
	internal class LOGFONT
	{
		public int lfHeight;

		public int lfWidth;

		public int lfEscapement;

		public int lfOrientation;

		public int lfWeight;

		public byte lfItalic;

		public byte lfUnderline;

		public byte lfStrikeOut;

		public byte lfCharSet;

		public byte lfOutPrecision;

		public byte lfClipPrecision;

		public byte lfQuality;

		public byte lfPitchAndFamily;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
		public string lfFaceName;
	}
}
