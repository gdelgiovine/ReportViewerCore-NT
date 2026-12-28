using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Microsoft.Reporting.WinForms
{
    /// <summary>
    /// Keeps the device origin offset that Graphics.ResetTransform() discards when the drawing
    /// surface does not start at the control client origin (windowless hosts, e.g. WinForms-NT).
    /// On classic WinForms the incoming transform is the identity matrix, so the offset is zero
    /// and every method of this class is a no-op.
    /// </summary>
    internal static class DeviceOrigin
    {
        [ThreadStatic]
        private static bool t_hasOffset;

        [ThreadStatic]
        private static PointF t_offset;

        /// <param name="inPixels">True when the page is drawn in device pixels, false when drawn in millimeters.</param>
        internal static void Capture(Graphics g, bool inPixels)
        {
            t_hasOffset = false;
            t_offset = PointF.Empty;
            if (g == null)
            {
                return;
            }
            Matrix transform = g.Transform;
            if (transform == null)
            {
                return;
            }
            float x = transform.OffsetX;
            float y = transform.OffsetY;
            if (x == 0f && y == 0f)
            {
                return;
            }
            if (!inPixels)
            {
                x = Global.ToMillimeters(x, g.DpiX);
                y = Global.ToMillimeters(y, g.DpiY);
            }
            t_offset = new PointF(x, y);
            t_hasOffset = true;
        }

        /// <summary>
        /// Appends the device origin to the current transform, so that the offset is added in
        /// device space and is not affected by the page zoom and scroll transformations.
        /// </summary>
        internal static void Apply(Graphics g)
        {
            if (!t_hasOffset || g == null)
            {
                return;
            }
            g.TranslateTransform(t_offset.X, t_offset.Y, MatrixOrder.Append);
        }

        internal static void Clear()
        {
            t_hasOffset = false;
            t_offset = PointF.Empty;
        }
    }
}
