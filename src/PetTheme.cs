using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace AnbyPet
{
    internal static class PetTheme
    {
        internal static readonly Color Canvas = Color.FromArgb(19, 25, 22);
        internal static readonly Color Surface = Color.FromArgb(30, 40, 34);
        internal static readonly Color Raised = Color.FromArgb(42, 55, 45);
        internal static readonly Color Ink = Color.FromArgb(245, 249, 240);
        internal static readonly Color Muted = Color.FromArgb(175, 191, 179);
        internal static readonly Color Lime = Color.FromArgb(211, 247, 114);
        internal static readonly Color Amber = Color.FromArgb(255, 199, 121);
        internal static readonly Color Divider = Color.FromArgb(60, 76, 65);

        internal static Font Font(int pixels, FontStyle style)
        {
            return new Font("Microsoft YaHei UI", Math.Max(1, pixels), style, GraphicsUnit.Pixel);
        }

        internal static GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
        {
            var path = new GraphicsPath();
            if (bounds.Width <= 0 || bounds.Height <= 0) return path;

            int diameter = Math.Min(Math.Min(bounds.Width, bounds.Height), 2 * radius);
            if (diameter < 2)
            {
                path.AddRectangle(bounds);
                return path;
            }

            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal static void FillRounded(Graphics graphics, Rectangle bounds, int radius, Color color)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            var smoothing = graphics.SmoothingMode;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                using (var path = RoundedRectangle(bounds, radius))
                using (var brush = new SolidBrush(color))
                    graphics.FillPath(brush, path);
            }
            finally { graphics.SmoothingMode = smoothing; }
        }

        internal static void DrawCard(Graphics graphics, Rectangle bounds, int radius, Color fill, Color border)
        {
            if (bounds.Width <= 1 || bounds.Height <= 1) return;
            var smoothing = graphics.SmoothingMode;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                using (var outline = RoundedRectangle(new Rectangle(bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1), radius))
                using (var brush = new SolidBrush(fill))
                using (var pen = new Pen(border))
                {
                    graphics.FillPath(brush, outline);
                    graphics.DrawPath(pen, outline);
                }
            }
            finally { graphics.SmoothingMode = smoothing; }
        }
    }
}
