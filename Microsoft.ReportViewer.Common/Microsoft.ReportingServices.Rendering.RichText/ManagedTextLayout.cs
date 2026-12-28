using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using Microsoft.ReportingServices.Rendering.RPLProcessing;

namespace Microsoft.ReportingServices.Rendering.RichText
{
    // An opt-in managed backend. The legacy Windows path is untouched.
    // Unicode shaping and glyph drawing are delegated to SystemDrawing-NT;
    // no Uniscribe glyph IDs are fabricated or passed to the legacy PDF writer.
    internal static class ManagedTextLayout
    {
        internal static bool Enabled =>
            AppContext.TryGetSwitch("ReportViewerCore.NT.ManagedTextLayout", out bool enabled) && enabled;

        internal static void Validate(string text)
        {
            // The initial paragraph adapter supports LTR Latin/common text only.
            // Do not silently mis-order scripts that require bidi itemization.
            foreach (char c in text)
            {
                if (c <= '\u024f' || (c >= '\u0300' && c <= '\u036f') ||
                    (c >= '\u1e00' && c <= '\u1eff') ||
                    (c >= '\u2000' && c <= '\u2027') ||
                    (c >= '\u2030' && c <= '\u205e') ||
                    (c >= '\u20a0' && c <= '\u20cf') ||
                    c == '\u2212' || c == '\u25aa' || c == '\u25e6')
                    continue;
                throw new NotSupportedException("Managed report layout currently supports horizontal Latin LTR text only.");
            }
        }

        internal static StringFormat CreateFormat()
        {
            var format = (StringFormat)StringFormat.GenericTypographic.Clone();
            format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip |
                StringFormatFlags.MeasureTrailingSpaces;
            return format;
        }

        internal static SCRIPT_LOGATTR[] Breaks(string text)
        {
            Validate(text);
            var result = new SCRIPT_LOGATTR[text.Length];
            foreach (int i in StringInfo.ParseCombiningCharacters(text))
            {
                bool whitespace = char.IsWhiteSpace(text[i]) && text[i] != '\u00a0' && text[i] != '\u202f';
                bool softBreak = i > 0 && (text[i - 1] == '-' || text[i - 1] == ' ');
                result[i] = SCRIPT_LOGATTR.Managed(whitespace, softBreak);
            }
            return result;
        }

        internal static int[] Measure(string text, Font font, Graphics graphics)
        {
            var widths = new int[text.Length];
            // Newlines are consumed by the existing report line breaker, not shaped.
            string content = text.TrimEnd('\r', '\n');
            if (content.Length == 0) return widths;
            int[] starts = StringInfo.ParseCombiningCharacters(content);
            using var format = CreateFormat();
            // The full run is shaped for each range batch, retaining kerning/ligatures.
            // Use cumulative endpoints so rounding is not accumulated per character.
            float total = graphics.MeasureString(content, font, new SizeF(10000000, 10000000), format).Width;
            var bounds = new RectangleF(0, 0, Math.Max(total + 100, 100), 10000000);
            int previous = 0;
            for (int first = 0; first < starts.Length; first += 32)
            {
                int count = Math.Min(32, starts.Length - first);
                var ranges = new CharacterRange[count];
                for (int j = 0; j < count; j++)
                {
                    int k = first + j;
                    int end = k + 1 == starts.Length ? content.Length : starts[k + 1];
                    ranges[j] = new CharacterRange(starts[k], end - starts[k]);
                }
                format.SetMeasurableCharacterRanges(ranges);
                Region[] regions = graphics.MeasureCharacterRanges(content, font, bounds, format);
                try
                {
                    for (int j = 0; j < count; j++)
                    {
                        int k = first + j;
                        float endpoint = k + 1 == starts.Length ? total : regions[j].GetBounds(graphics).Right;
                        int next = Math.Max(previous, (int)Math.Round(endpoint));
                        widths[starts[k]] = next - previous;
                        previous = next;
                    }
                }
                finally
                {
                    foreach (Region region in regions) region.Dispose();
                }
            }
            return widths;
        }

        internal static int GraphemeBoundary(string text, int index, bool forceFirst = false)
        {
            if (index >= text.Length || text.Length == 0) return text.Length;
            int[] starts = StringInfo.ParseCombiningCharacters(text);
            int boundary = 0;
            foreach (int start in starts)
            {
                if (start > index) break;
                boundary = start;
            }
            if (boundary == 0 && forceFirst)
                return starts.Length > 1 ? starts[1] : text.Length;
            return boundary;
        }

        internal static void Draw(TextRun run, Win32DCSafeHandle hdc, FontCache fonts, int x, int baseline)
        {
            Graphics graphics = hdc.ManagedGraphics ??
                throw new NotSupportedException("Managed report text requires a SystemDrawing-NT graphics surface.");
            CachedFont cached = run.GetCachedFont(hdc, fonts);
            using var format = CreateFormat();
            using var brush = new SolidBrush(run.TextRunProperties.Color);
            FontStyle style = cached.Font.Style;
            if (run.TextRunProperties.TextDecoration == RPLFormat.TextDecorations.Underline)
                style |= FontStyle.Underline;
            using var font = new Font(cached.Font.FontFamily, cached.Font.SizeInPoints, style, GraphicsUnit.Point);
            float scale = graphics.PageUnit == GraphicsUnit.Millimeter ? 25.4f / fonts.Dpi : 1f;
            float y = (baseline - cached.GetAscent(hdc, fonts)) * scale;
            graphics.DrawString(run.Text.TrimEnd('\r', '\n'), font, brush, x * scale, y, format);
        }
    }
}
