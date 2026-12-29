using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AnbyPet
{
    internal sealed class PanelMenu : ContextMenuStrip
    {
        private static readonly ToolStripRenderer SharedRenderer = new MenuRenderer();
        private readonly MenuAppearance appearance;
        private Control anchor;

        internal PanelMenu(string label)
        {
            AccessibleName = label;
            appearance = new MenuAppearance(this);
        }

        internal static ToolStripMenuItem CreateGroup(string label, bool showChecks = false)
        {
            var group = new ToolStripMenuItem(label);
            var submenu = (ToolStripDropDownMenu)group.DropDown;
            submenu.ShowCheckMargin = showChecks;
            var menu = new MenuAppearance(submenu);
            group.DropDownOpening += delegate
            {
                var owner = group.Owner;
                if (owner != null && owner.IsHandleCreated)
                    menu.ScaleTo(PetDisplays.WindowScale(owner.Handle));
            };
            return group;
        }

        internal void ShowFrom(Control button)
        {
            anchor = button;
            using (PetDisplays.PhysicalCoordinates.Enter())
            {
                appearance.ScaleTo(PetDisplays.WindowScale(button.Handle));
                Show(button, new Point(button.Width, button.Height), ToolStripDropDownDirection.BelowLeft);
            }
        }

        protected override void OnOpening(CancelEventArgs e)
        {
            if (anchor == null)
            {
                using (PetDisplays.PhysicalCoordinates.Enter())
                {
                    var display = PetDisplays.AtCursor();
                    if (display.Handle != IntPtr.Zero) appearance.ScaleTo(display.Scale());
                }
            }
            base.OnOpening(e);
            if (e.Cancel) anchor = null;
        }

        protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
        {
            if (anchor != null && anchor.IsHandleCreated)
            {
                using (PetDisplays.PhysicalCoordinates.Enter())
                {
                    var button = PetDisplays.WindowBounds(anchor.Handle);
                    var work = PetDisplays.ForBounds(button).WorkArea;
                    if (!work.IsEmpty)
                    {
                        var size = new Size(Math.Min(width, work.Width), Math.Min(height, work.Height));
                        int gap = (int)Math.Round(4 * PetDisplays.WindowScale(anchor.Handle));
                        int top = button.Bottom + gap;
                        if (top + size.Height > work.Bottom) top = button.Top - gap - size.Height;
                        var bounds = PetDisplays.Fit(work, new Point(button.Right - size.Width, top), size);
                        base.SetBoundsCore(bounds.X, bounds.Y, bounds.Width, bounds.Height, specified);
                        return;
                    }
                }
            }
            base.SetBoundsCore(x, y, width, height, specified);
        }

        protected override void OnClosed(ToolStripDropDownClosedEventArgs e)
        {
            anchor = null;
            base.OnClosed(e);
        }

        private sealed class MenuAppearance
        {
            private readonly ToolStripDropDownMenu menu;
            private Font font;

            internal MenuAppearance(ToolStripDropDownMenu menu)
            {
                this.menu = menu;
                menu.ShowImageMargin = false;
                menu.BackColor = Board.Canvas;
                menu.ForeColor = Board.Ink;
                menu.Renderer = SharedRenderer;
                menu.Disposed += delegate
                {
                    if (font != null) font.Dispose();
                };
                ScaleTo(1);
            }

            internal void ScaleTo(double scale)
            {
                int pixels = (int)Math.Round(14 * scale);
                if (font != null && font.Size == pixels) return;
                var previous = font;
                font = PetTheme.Font(pixels, FontStyle.Regular);
                menu.Font = font;
                if (previous != null) previous.Dispose();
            }
        }

        private sealed class MenuRenderer : ToolStripProfessionalRenderer
        {
            internal MenuRenderer() : base(new MenuColors()) { RoundedEdges = false; }

            protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
            {
                using (var fill = new SolidBrush(Board.Canvas)) e.Graphics.FillRectangle(fill, e.AffectedBounds);
            }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                if (!(e.Item.Selected || e.Item.Pressed) || !e.Item.Enabled) return;
                var area = new Rectangle(Point.Empty, e.Item.Size);
                area.Inflate(-3, -1);
                PetTheme.FillRounded(e.Graphics, area, 5, Board.Surface);
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Enabled ? Board.Ink : Board.Muted;
                base.OnRenderItemText(e);
            }

            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
            {
                e.ArrowColor = e.Item.Enabled && e.Item.Selected ? Board.Lime : Board.Muted;
                base.OnRenderArrow(e);
            }

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                int center = e.Item.Height / 2;
                using (var pen = new Pen(Board.Divider))
                    e.Graphics.DrawLine(pen, 8, center, Math.Max(8, e.Item.Width - 8), center);
            }

            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                var area = Rectangle.Intersect(e.ImageRectangle, new Rectangle(Point.Empty, e.Item.Size));
                if (area.Width <= 2 || area.Height <= 2) return;
                int length = Math.Max(3, Math.Min(area.Width, area.Height) / 3);
                float x = area.Left + area.Width / 2f - length / 2f;
                float y = area.Top + area.Height / 2f;
                var saved = e.Graphics.Save();
                try
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var mark = new Pen(e.Item.Enabled ? Board.Lime : Board.Muted, Math.Max(1f, length / 4f)))
                    {
                        mark.StartCap = mark.EndCap = LineCap.Round;
                        mark.LineJoin = LineJoin.Round;
                        e.Graphics.DrawLines(mark, new[]
                        {
                            new PointF(x, y),
                            new PointF(x + length * 0.4f, y + length * 0.37f),
                            new PointF(x + length, y - length * 0.42f)
                        });
                    }
                }
                finally { e.Graphics.Restore(saved); }
            }
        }

        private sealed class MenuColors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Board.Canvas; } }
            public override Color MenuBorder { get { return Board.Divider; } }
            public override Color MenuItemBorder { get { return Board.Divider; } }
            public override Color MenuItemSelected { get { return Board.Surface; } }
        }
    }
}
