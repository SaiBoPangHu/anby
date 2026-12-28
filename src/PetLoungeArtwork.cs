using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace AnbyPet
{
    internal static class PetLoungeArtwork
    {
        private const int Width = 1312, Height = 1199;
        private const int ArtEdge = 210, VisibleWidth = 198, Baseline = 203;
        private static readonly Size CacheSize = new Size(656, 600);
        private static readonly Rectangle Source = new Rectangle(0, 0, Width, Height);
        private static readonly Rectangle Crop = new Rectangle(47, 37, 1211, 1134);
        private static readonly Rectangle FoodBounds = Rectangle.FromLTRB(501, 532, 683, 702);
        private static readonly PointF Neck = new PointF(463f, 615f);
        private static readonly Lazy<Layers> Artwork = new Lazy<Layers>(LoadArtwork);
        private static readonly Lazy<Bitmap> Cushion = new Lazy<Bitmap>(() => PetArtwork.Load("LoungeCushion", Normalize));

        internal static bool Available { get { return Artwork.Value != null; } }

        internal static PointF LookCenter
        {
            get
            {
                var position = Placement(ArtEdge);
                float scale = position.Width / Width;
                return new PointF((position.X + 568 * scale) / ArtEdge,
                    (position.Y + 468 * scale) / ArtEdge);
            }
        }

        internal static bool Draw(Graphics graphics, int edge, double? percent, PetExpression expression,
            PointF turn, Bitmap burger)
        {
            var layers = Artwork.Value;
            if (layers == null) return false;

            bool full = percent >= 100;
            bool neutral = turn.IsEmpty;
            bool blink = expression == PetExpression.BlinkClosed && layers.Blink != null;
            var state = graphics.Save();
            try
            {
                Translate(graphics, edge);
                if (neutral)
                {
                    DrawLayer(graphics, full ? layers.Approved : layers.Empty);
                    if (blink) DrawLayer(graphics, layers.Blink);
                }
                else
                {
                    DrawLayer(graphics, layers.Body);
                    DrawHead(graphics, layers, blink, turn);
                }

                if (full && !neutral) DrawLayer(graphics, layers.FullBurger);
                else if (!full && (!percent.HasValue || percent > 0d))
                    DrawBurger(graphics, percent, burger);
                return true;
            }
            finally { graphics.Restore(state); }
        }

        internal static void DrawBrace(Graphics graphics, Bitmap source, int edge)
        {
            var state = graphics.Save();
            try
            {
                Translate(graphics, edge);
                DrawLayer(graphics, source);
            }
            finally { graphics.Restore(state); }
        }

        internal static Bitmap LoadActivityFrame(string name)
        {
            return PetArtwork.Load(name, Normalize);
        }

        internal static void DrawActivityFrame(Graphics graphics, int edge, Bitmap image, Point[] region, float top)
        {
            var state = graphics.Save();
            try
            {
                Translate(graphics, edge);
                if (region != null)
                {
                    using (var outline = new GraphicsPath())
                    {
                        outline.AddPolygon(region);
                        graphics.SetClip(outline, CombineMode.Intersect);
                    }
                    graphics.SetClip(new RectangleF(0, top, Width, Height - top), CombineMode.Intersect);
                    // Replace the previous pose even where the new outlines leave clear space.
                    graphics.CompositingMode = CompositingMode.SourceCopy;
                }
                DrawLayer(graphics, image);
            }
            finally { graphics.Restore(state); }
        }

        internal static void DrawRestockBurger(Graphics graphics, int edge, Bitmap burger, double percent, float reveal)
        {
            if (burger == null || percent <= 0 || reveal <= 0) return;

            float size = (float)BurgerScale(percent);
            float width = FoodBounds.Width * size, height = FoodBounds.Height * size;
            // Start below the sloping paper lip, then peek out of the opening.
            float x = 615 - width * .5f - 15 * reveal;
            float y = 770 - (15 + height * .80f) * reveal;
            var state = graphics.Save();
            try
            {
                Translate(graphics, edge);
                using (var opening = new GraphicsPath())
                {
                    opening.AddPolygon(new[]
                    {
                        new Point(548, 614), new Point(685, 614), new Point(685, 724),
                        new Point(657, 747), new Point(610, 765), new Point(564, 752)
                    });
                    graphics.SetClip(opening, CombineMode.Intersect);
                }
                graphics.DrawImage(burger, new RectangleF(x, y, width, height),
                    new RectangleF(0, 0, burger.Width, burger.Height), GraphicsUnit.Pixel);
            }
            finally { graphics.Restore(state); }
        }

        internal static void DrawCushion(Graphics graphics, int edge, float opacity)
        {
            var cushion = Cushion.Value;
            if (cushion == null || opacity <= 0) return;
            var state = graphics.Save();
            try
            {
                Translate(graphics, edge);
                if (opacity >= 1f) DrawLayer(graphics, cushion);
                else
                {
                    using (var attributes = new ImageAttributes())
                    {
                        attributes.SetColorMatrix(new ColorMatrix { Matrix33 = opacity });
                        graphics.DrawImage(cushion, Source, 0, 0, cushion.Width, cushion.Height,
                            GraphicsUnit.Pixel, attributes);
                    }
                }
            }
            finally { graphics.Restore(state); }
        }

        private static RectangleF Placement(int edge)
        {
            float scale = edge * (VisibleWidth / (float)ArtEdge) / Crop.Width;
            float left = (edge - Crop.Width * scale) / 2f - Crop.Left * scale;
            float top = edge * (Baseline / (float)ArtEdge) - Crop.Bottom * scale;
            return new RectangleF(left, top, Width * scale, Height * scale);
        }

        private static void Translate(Graphics graphics, int edge)
        {
            var bounds = Placement(edge);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            graphics.TranslateTransform(bounds.X, bounds.Y);
            graphics.ScaleTransform(bounds.Width / Width, bounds.Height / Height);
        }

        private static void DrawLayer(Graphics graphics, Bitmap bitmap)
        {
            graphics.DrawImage(bitmap, Source, 0, 0, bitmap.Width, bitmap.Height, GraphicsUnit.Pixel);
        }

        private static void DrawHead(Graphics graphics, Layers layers, bool blink, PointF turn)
        {
            var state = graphics.Save();
            try
            {
                using (var hands = Grips()) graphics.SetClip(hands, CombineMode.Exclude);
                graphics.TranslateTransform(Neck.X + turn.X * 8f, Neck.Y + turn.Y * 14f);
                graphics.RotateTransform(turn.X * 1.6f);
                graphics.TranslateTransform(-Neck.X, -Neck.Y);
                DrawLayer(graphics, layers.Head);
                if (blink) DrawLayer(graphics, layers.Blink);
            }
            finally { graphics.Restore(state); }
        }

        private static void DrawBurger(Graphics graphics, double? percent, Bitmap burger)
        {
            if (burger == null) return;
            bool waiting = !percent.HasValue;
            double scale = waiting ? 0.78 : BurgerScale(percent.Value);
            int width = (int)Math.Round(FoodBounds.Width * scale);
            int height = (int)Math.Round(FoodBounds.Height * scale);
            var bounds = new Rectangle(FoodBounds.X + (FoodBounds.Width - width) / 2,
                FoodBounds.Y + (FoodBounds.Height - height) / 2, width, height);

            var state = graphics.Save();
            try
            {
                using (var hands = Grips()) graphics.SetClip(hands, CombineMode.Exclude);
                using (var attributes = new ImageAttributes())
                {
                    if (waiting)
                    {
                        attributes.SetColorMatrix(new ColorMatrix(new[]
                        {
                            new[] { 0.24f, 0.24f, 0.24f, 0f, 0f },
                            new[] { 0.49f, 0.49f, 0.49f, 0f, 0f },
                            new[] { 0.09f, 0.09f, 0.09f, 0f, 0f },
                            new[] { 0f, 0f, 0f, 1f, 0f },
                            new[] { 0.04f, 0.04f, 0.04f, 0f, 1f }
                        }));
                    }
                    graphics.DrawImage(burger, bounds, 0, 0, burger.Width, burger.Height,
                        GraphicsUnit.Pixel, attributes);
                }
            }
            finally { graphics.Restore(state); }
        }

        private static double BurgerScale(double percent)
        {
            return 0.20 + 0.80 * Math.Min(percent, 100d) / 100d;
        }

        private static Layers LoadArtwork()
        {
            var approved = PetArtwork.Load("LoungeIdle", Normalize);
            if (approved == null) return null;

            using (var emptySource = PetArtwork.Load("LoungeEmpty", Normalize))
            using (var blinkSource = PetArtwork.Load("LoungeBlink", Normalize))
            using (var food = BurgerOutline())
            using (var hands = Grips())
            {
                if (emptySource == null)
                {
                    approved.Dispose();
                    return null;
                }

                // Use the approved pixels everywhere except the area revealed by a smaller burger.
                var empty = new Bitmap(approved);
                using (var graphics = BeginLayer(empty))
                {
                    graphics.SetClip(food);
                    graphics.SetClip(hands, CombineMode.Exclude);
                    DrawLayer(graphics, emptySource);
                }

                var fullBurger = Canvas();
                using (var graphics = BeginLayer(fullBurger))
                {
                    graphics.SetClip(food);
                    graphics.SetClip(hands, CombineMode.Exclude);
                    DrawLayer(graphics, approved);
                }
                var blink = blinkSource == null ? null : EyePatch(blinkSource);
                Bitmap body, head;
                SplitBody(empty, hands, out body, out head);
                return new Layers(approved, empty, fullBurger, blink, body, head);
            }
        }

        private static Bitmap EyePatch(Bitmap source)
        {
            var patch = Canvas();
            var near = RectangleF.FromLTRB(378, 418, 548, 529);
            var far = RectangleF.FromLTRB(598, 399, 716, 505);
            using (var clip = new GraphicsPath())
            using (var graphics = BeginLayer(patch))
            {
                clip.AddRectangle(near);
                clip.AddRectangle(far);
                graphics.SetClip(clip);
                DrawLayer(graphics, source);
            }

            var pixels = ReadPixels(patch);
            for (int y = 0; y < CacheSize.Height; y++)
            {
                for (int x = 0; x < CacheSize.Width; x++)
                {
                    int index = y * CacheSize.Width + x;
                    if ((uint)pixels[index] >> 24 == 0) continue;
                    float authoredX = (x + 0.5f) * Width / CacheSize.Width;
                    float authoredY = (y + 0.5f) * Height / CacheSize.Height;
                    float opacity = Math.Max(Feather(near, authoredX, authoredY), Feather(far, authoredX, authoredY));
                    int alpha = (int)(((uint)pixels[index] >> 24) * opacity + 0.5f);
                    pixels[index] = pixels[index] & 0x00ffffff | alpha << 24;
                }
            }
            WritePixels(patch, pixels);
            return patch;
        }

        private static float Feather(RectangleF area, float x, float y)
        {
            float margin = Math.Min(Math.Min(x - area.Left, area.Right - x),
                Math.Min(y - area.Top, area.Bottom - y));
            return Math.Max(0f, Math.Min(1f, margin / 10f));
        }

        private static void SplitBody(Bitmap neutral, GraphicsPath hands, out Bitmap body, out Bitmap head)
        {
            int width = CacheSize.Width, height = CacheSize.Height;
            int[] source = ReadPixels(neutral);
            var bodyPixels = new int[source.Length];
            var headPixels = new int[source.Length];
            int[] headBoundary, foreground;
            using (var mask = Canvas())
            using (var grip = Canvas())
            using (var path = HeadBoundary())
            {
                using (var graphics = BeginLayer(mask)) graphics.FillPath(Brushes.White, path);
                using (var graphics = BeginLayer(grip)) graphics.FillPath(Brushes.White, hands);
                headBoundary = ReadPixels(mask);
                foreground = ReadPixels(grip);
            }

            // Keep a hidden overlap of stationary collar/cushion under the moving jaw.
            const int overlap = 13;
            for (int x = 0; x < width; x++)
            {
                int join = 0;
                while (join < height && (uint)headBoundary[join * width + x] >> 24 != 0) join++;
                int below = 0;
                for (int y = join; y < height && y < join + overlap; y++)
                {
                    below = source[y * width + x];
                    if ((uint)below >> 24 >= 224) break;
                }

                for (int y = 0; y < height; y++)
                {
                    int index = y * width + x;
                    if (y >= join || (uint)foreground[index] >> 24 != 0)
                    {
                        bodyPixels[index] = source[index];
                        continue;
                    }
                    headPixels[index] = source[index];
                    if (y < join - overlap || (uint)below >> 24 < 224 || (uint)source[index] >> 24 < 128)
                        continue;
                    int alpha = Math.Min(255, (overlap + 1 - (join - y)) * 51);
                    bodyPixels[index] = below & 0x00ffffff | alpha << 24;
                }
            }

            body = Canvas();
            head = Canvas();
            WritePixels(body, bodyPixels);
            WritePixels(head, headPixels);
        }

        private static GraphicsPath HeadBoundary()
        {
            var path = new GraphicsPath();
            path.AddPolygon(new[]
            {
                new Point(0, 0), new Point(Width, 0), new Point(Width, 525), new Point(799, 525),
                new Point(773, 559), new Point(750, 589), new Point(710, 613), new Point(660, 635),
                new Point(622, 651), new Point(583, 655), new Point(537, 647), new Point(483, 630),
                new Point(439, 622), new Point(398, 611), new Point(363, 626), new Point(353, 662),
                new Point(348, 713), new Point(333, 729), new Point(303, 731), new Point(287, 714),
                new Point(278, 687), new Point(260, 667), new Point(234, 649), new Point(196, 644),
                new Point(169, 625), new Point(150, 591), new Point(135, 569), new Point(99, 557),
                new Point(0, 556)
            });
            return path;
        }

        private static GraphicsPath BurgerOutline()
        {
            var path = new GraphicsPath();
            // Include the dark baked outline and stop outside the grip occlusion.
            path.AddBeziers(new[]
            {
                new Point(498, 604), new Point(502, 582), new Point(504, 566), new Point(515, 564),
                new Point(529, 568), new Point(543, 553), new Point(554, 549),
                new Point(564, 549), new Point(575, 558), new Point(590, 544),
                new Point(599, 542), new Point(609, 543), new Point(612, 529),
                new Point(622, 524), new Point(649, 533), new Point(660, 548),
                new Point(683, 566), new Point(689, 588), new Point(684, 610),
                new Point(687, 641), new Point(676, 674), new Point(659, 693),
                new Point(636, 705), new Point(574, 709), new Point(551, 698),
                new Point(535, 686), new Point(543, 654), new Point(528, 635),
                new Point(517, 624), new Point(510, 620), new Point(498, 604)
            });
            path.CloseFigure();
            return path;
        }

        private static GraphicsPath Grips()
        {
            var path = new GraphicsPath();
            path.AddBeziers(new[]
            {
                new Point(519, 598), new Point(543, 593), new Point(566, 607), new Point(570, 632),
                new Point(575, 649), new Point(565, 657), new Point(554, 667),
                new Point(557, 677), new Point(562, 694), new Point(546, 696),
                new Point(525, 697), new Point(479, 684), new Point(478, 659),
                new Point(471, 632), new Point(492, 605), new Point(519, 598)
            });
            path.CloseFigure();
            path.StartFigure();
            path.AddBeziers(new[]
            {
                new Point(673, 581), new Point(690, 575), new Point(713, 595), new Point(718, 617),
                new Point(725, 639), new Point(715, 660), new Point(703, 672),
                new Point(691, 683), new Point(663, 688), new Point(660, 678),
                new Point(657, 670), new Point(671, 650), new Point(669, 647),
                new Point(653, 638), new Point(637, 622), new Point(642, 607),
                new Point(643, 591), new Point(656, 581), new Point(673, 581)
            });
            path.CloseFigure();
            return path;
        }

        private static Bitmap Canvas()
        {
            return new Bitmap(CacheSize.Width, CacheSize.Height, PixelFormat.Format32bppArgb);
        }

        private static Graphics BeginLayer(Bitmap target)
        {
            var graphics = Graphics.FromImage(target);
            graphics.ScaleTransform(CacheSize.Width / (float)Width, CacheSize.Height / (float)Height);
            return graphics;
        }

        private static Bitmap Normalize(Bitmap source)
        {
            var bitmap = Canvas();
            try
            {
                using (var graphics = Graphics.FromImage(bitmap))
                {
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.PixelOffsetMode = PixelOffsetMode.Half;
                    graphics.DrawImage(source, new Rectangle(Point.Empty, CacheSize),
                        0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
                }
                return bitmap;
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
        }

        private static int[] ReadPixels(Bitmap bitmap)
        {
            var data = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), ImageLockMode.ReadOnly,
                PixelFormat.Format32bppArgb);
            try
            {
                var pixels = new int[CacheSize.Width * CacheSize.Height];
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                return pixels;
            }
            finally { bitmap.UnlockBits(data); }
        }

        private static void WritePixels(Bitmap bitmap, int[] pixels)
        {
            var data = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), ImageLockMode.WriteOnly,
                PixelFormat.Format32bppArgb);
            try { Marshal.Copy(pixels, 0, data.Scan0, pixels.Length); }
            finally { bitmap.UnlockBits(data); }
        }

        private sealed class Layers
        {
            internal readonly Bitmap Approved, Empty, FullBurger, Blink, Body, Head;

            internal Layers(Bitmap approved, Bitmap empty, Bitmap fullBurger, Bitmap blink, Bitmap body, Bitmap head)
            {
                Approved = approved;
                Empty = empty;
                FullBurger = fullBurger;
                Blink = blink;
                Body = body;
                Head = head;
            }

        }
    }
}
