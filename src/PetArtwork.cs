using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;

namespace AnbyPet
{
    internal enum PetExpression { Neutral, BlinkHalf, BlinkClosed, Attention }

    internal static class PetArtwork
    {
        internal const float SeatPortraitScale = 0.66f, SeatPortraitTop = 0.20f;
        private const int CanvasSize = 1254;
        private const int CachedPortraitSize = 627;
        private const double MinimumBurgerScale = 0.20;
        private const double WaitingBurgerScale = 0.78;
        private static readonly Rectangle BurgerBounds = Rectangle.FromLTRB(584, 700, 932, 1017);
        private static readonly Rectangle NearEye = Rectangle.FromLTRB(487, 528, 731, 692);
        private static readonly Rectangle FarEye = Rectangle.FromLTRB(803, 539, 975, 686);
        private static readonly Rectangle Eyes = Rectangle.Union(NearEye, FarEye);
        private static readonly Lazy<Bitmap> Full = new Lazy<Bitmap>(() => Load("PetFull", ReadPortrait));
        private static readonly Lazy<PortraitLayers> Portrait = new Lazy<PortraitLayers>(() => Load("PetEmpty", ReadLayers));
        private static readonly Lazy<Bitmap> Burger = new Lazy<Bitmap>(() => Load("PetBurger", ReadBurger));
        private static readonly Lazy<Bitmap> BlinkHalf = new Lazy<Bitmap>(() => Load("PetBlinkHalf", ReadEyes));
        private static readonly Lazy<Bitmap> BlinkClosed = new Lazy<Bitmap>(() => Load("PetBlinkClosed", ReadEyes));
        private static readonly Lazy<Bitmap> Attention = new Lazy<Bitmap>(() => Load("PetAttention", ReadEyes));
        private static readonly Lazy<Bitmap> SeatLegs = new Lazy<Bitmap>(() => Load("PetSeatLegs", source => new Bitmap(source)));
        private static readonly Rectangle PortraitBounds = new Rectangle(0, 0, CanvasSize, CanvasSize);
        private static readonly PointF NeckPivot = new PointF(690, 826);

        internal static Bitmap Render(int edge, double? percent, PetExpression expression = PetExpression.Neutral)
        {
            var result = new Bitmap(edge, edge, PixelFormat.Format32bppPArgb);
            try
            {
                using (var graphics = Graphics.FromImage(result))
                    DrawSeated(graphics, edge, percent, expression, PointF.Empty);
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }

        internal static void DrawSeated(Graphics graphics, int edge, double? percent, PetExpression expression, PointF turn)
        {
            if (PetLoungeArtwork.Draw(graphics, edge, percent, expression, turn, Burger.Value)) return;
            var legs = SeatLegs.Value;
            if (legs == null)
            {
                DrawTurned(graphics, edge, percent, expression, turn);
                return;
            }

            var state = graphics.Save();
            try
            {
                DrawBodyFrame(graphics, legs, edge);
                int portraitSize = Math.Max(1, (int)Math.Round(edge * SeatPortraitScale));
                graphics.TranslateTransform((edge - portraitSize) / 2, (int)Math.Round(edge * SeatPortraitTop));
                DrawTurned(graphics, portraitSize, percent, expression, turn);
            }
            finally { graphics.Restore(state); }
        }

        internal static Bitmap RenderFullBody(int edge, PetFullBodyPose pose)
        {
            return Load("FullBody" + pose, source =>
            {
                var result = new Bitmap(edge, edge, PixelFormat.Format32bppPArgb);
                try
                {
                    using (var graphics = Graphics.FromImage(result))
                    {
                        if (pose == PetFullBodyPose.LoungeBrace) PetLoungeArtwork.DrawBrace(graphics, source, edge);
                        else DrawBodyFrame(graphics, source, edge);
                    }
                    return result;
                }
                catch
                {
                    result.Dispose();
                    throw;
                }
            });
        }

        internal static void DrawLoungeCushion(Graphics graphics, int edge, float opacity)
        {
            PetLoungeArtwork.DrawCushion(graphics, edge, opacity);
        }

        internal static void DrawLoungeRestockBurger(Graphics graphics, int edge, double percent, float reveal)
        {
            PetLoungeArtwork.DrawRestockBurger(graphics, edge, Burger.Value, percent, reveal);
        }

        private static void DrawBodyFrame(Graphics graphics, Bitmap source, int edge)
        {
            int width = (int)Math.Round((double)source.Width * edge / source.Height);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            graphics.DrawImage(source, new Rectangle((edge - width) / 2, 0, width, edge));
        }

        private static void DrawTurned(Graphics graphics, int edge, double? percent, PetExpression expression, PointF turn)
        {
            if (edge <= 0) return;

            var state = graphics.Save();
            try
            {
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                float toPixels = edge / (float)CanvasSize;
                graphics.ScaleTransform(toPixels, toPixels);

                var layers = Portrait.Value;
                if (layers == null)
                {
                    var fallback = Full.Value;
                    if (fallback != null) graphics.DrawImage(fallback, PortraitBounds);
                    DrawExpression(graphics, expression);
                    return;
                }

                if (turn.IsEmpty)
                {
                    graphics.DrawImage(layers.Neutral, PortraitBounds);
                    DrawExpression(graphics, expression);
                }
                else
                {
                    graphics.DrawImage(layers.Body, PortraitBounds);
                    DrawHead(graphics, layers.Head, expression, turn);
                }

                if (!percent.HasValue || percent > 0) DrawBurger(graphics, percent);
            }
            finally { graphics.Restore(state); }
        }

        private static void DrawHead(Graphics graphics, Bitmap head, PetExpression expression, PointF turn)
        {
            var state = graphics.Save();
            try
            {
                using (var grip = ForegroundGrip())
                    graphics.SetClip(grip, CombineMode.Exclude);

                // Move the face, both eyes, hair and headset on one rigid transform.
                graphics.TranslateTransform(NeckPivot.X + turn.X * 8, NeckPivot.Y + turn.Y * 16);
                graphics.RotateTransform(turn.X * 2.45f);
                graphics.TranslateTransform(-NeckPivot.X, -NeckPivot.Y);
                graphics.DrawImage(head, PortraitBounds);
                DrawExpression(graphics, expression);
            }
            finally { graphics.Restore(state); }
        }

        private static void DrawExpression(Graphics graphics, PetExpression expression)
        {
            var eyes = ExpressionEyes(expression);
            if (eyes != null) graphics.DrawImage(eyes, Eyes);
        }

        private static Bitmap ExpressionEyes(PetExpression expression)
        {
            switch (expression)
            {
                case PetExpression.BlinkHalf: return BlinkHalf.Value;
                case PetExpression.BlinkClosed: return BlinkClosed.Value;
                case PetExpression.Attention: return Attention.Value;
                default: return null;
            }
        }

        private static void DrawBurger(Graphics graphics, double? percent)
        {
            var sprite = Burger.Value;
            if (sprite == null) return;

            bool waiting = !percent.HasValue;
            double scale = waiting ? WaitingBurgerScale :
                MinimumBurgerScale + (1 - MinimumBurgerScale) * Math.Min(100, percent.Value) / 100;
            int width = (int)Math.Round(BurgerBounds.Width * scale);
            int height = (int)Math.Round(BurgerBounds.Height * scale);
            var bounds = new Rectangle(
                BurgerBounds.X + (BurgerBounds.Width - width) / 2,
                BurgerBounds.Y + (BurgerBounds.Height - height) / 2,
                width, height);

            // The portrait holds its pose as the food changes size. The two grips stay in front.
            var state = graphics.Save();
            try
            {
                using (var grip = ForegroundGrip())
                using (var attributes = new ImageAttributes())
                {
                    graphics.SetClip(grip, CombineMode.Exclude);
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
                    graphics.DrawImage(sprite, bounds, 0, 0, sprite.Width, sprite.Height,
                        GraphicsUnit.Pixel, attributes);
                }
            }
            finally { graphics.Restore(state); }
        }

        private static GraphicsPath ForegroundGrip()
        {
            // Coordinates follow the outer contours of B's two foreground hands.
            var outline = new GraphicsPath();
            outline.AddBezier(628, 827, 676, 818, 705, 847, 701, 897);
            outline.AddBezier(701, 897, 700, 929, 682, 954, 660, 956);
            outline.AddBezier(660, 956, 671, 971, 670, 996, 642, 997);
            outline.AddBezier(642, 997, 590, 997, 549, 955, 551, 908);
            outline.AddBezier(551, 908, 551, 865, 587, 830, 628, 827);
            outline.CloseFigure();

            outline.StartFigure();
            outline.AddBezier(900, 820, 948, 817, 976, 857, 976, 903);
            outline.AddBezier(976, 903, 976, 955, 945, 982, 899, 986);
            outline.AddBezier(899, 986, 886, 985, 880, 967, 894, 935);
            outline.AddBezier(894, 935, 859, 916, 844, 890, 846, 866);
            outline.AddBezier(846, 866, 846, 838, 873, 820, 900, 820);
            outline.CloseFigure();
            return outline;
        }

        internal static T Load<T>(string name, Func<Bitmap, T> transform) where T : class
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("AnbyPet." + name + ".png"))
            {
                if (stream == null) return null;
                Bitmap bitmap;
                try { bitmap = new Bitmap(stream); }
                catch (ArgumentException) { return null; }
                using (bitmap) return transform(bitmap);
            }
        }

        private static Bitmap ReadPortrait(Bitmap source)
        {
            var bounds = new Rectangle(0, 0, source.Width, source.Height);
            return CopyRegion(source, bounds, new Size(CachedPortraitSize, CachedPortraitSize));
        }

        private static Bitmap ReadBurger(Bitmap source)
        {
            using (var normalized = CopyRegion(source, new Rectangle(0, 0, source.Width, source.Height), source.Size))
            {
                var area = new Rectangle(0, 0, normalized.Width, normalized.Height);
                var data = normalized.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                Rectangle visible;
                try
                {
                    var pixels = new int[normalized.Width * normalized.Height];
                    Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                    int left = normalized.Width, top = normalized.Height, right = -1, bottom = -1;
                    for (int y = 0; y < normalized.Height; y++)
                    {
                        for (int x = 0; x < normalized.Width; x++)
                        {
                            if ((uint)pixels[y * normalized.Width + x] >> 24 < 128) continue;
                            left = Math.Min(left, x);
                            top = Math.Min(top, y);
                            right = Math.Max(right, x);
                            bottom = Math.Max(bottom, y);
                        }
                    }
                    if (right < left) return null;
                    visible = Rectangle.Intersect(area, Rectangle.FromLTRB(left - 2, top - 2, right + 3, bottom + 3));
                }
                finally { normalized.UnlockBits(data); }

                return CopyRegion(normalized, visible, BurgerBounds.Size);
            }
        }

        private static Bitmap ReadEyes(Bitmap source)
        {
            // Keep changes local to the upper face, even if an input frame differs elsewhere.
            var authoredArea = RectangleF.FromLTRB(
                Eyes.Left * source.Width / (float)CanvasSize, Eyes.Top * source.Height / (float)CanvasSize,
                Eyes.Right * source.Width / (float)CanvasSize, Eyes.Bottom * source.Height / (float)CanvasSize);
            var patch = CopyRegion(source, authoredArea, Eyes.Size);
            try
            {
                FeatherEyes(patch);
                return patch;
            }
            catch
            {
                patch.Dispose();
                throw;
            }
        }

        private static void FeatherEyes(Bitmap patch)
        {
            var area = new Rectangle(0, 0, patch.Width, patch.Height);
            var data = patch.LockBits(area, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                var pixels = new int[patch.Width * patch.Height];
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                for (int y = 0; y < patch.Height; y++)
                {
                    for (int x = 0; x < patch.Width; x++)
                    {
                        int authoredX = Eyes.X + x;
                        int authoredY = Eyes.Y + y;
                        float opacity = Math.Max(EyeOpacity(NearEye, authoredX, authoredY),
                            EyeOpacity(FarEye, authoredX, authoredY));
                        int index = y * patch.Width + x;
                        int alpha = (int)(((uint)pixels[index] >> 24) * opacity + 0.5f);
                        pixels[index] = pixels[index] & 0x00ffffff | alpha << 24;
                    }
                }
                Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
            }
            finally { patch.UnlockBits(data); }
        }

        private static float EyeOpacity(Rectangle eye, int x, int y)
        {
            int margin = Math.Min(Math.Min(x - eye.Left, eye.Right - 1 - x),
                Math.Min(y - eye.Top, eye.Bottom - 1 - y));
            return Math.Max(0, Math.Min(1, margin / 12f));
        }

        private static Bitmap CopyRegion(Bitmap source, RectangleF area, Size size)
        {
            var result = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
            try
            {
                using (var graphics = Graphics.FromImage(result))
                {
                    graphics.CompositingMode = CompositingMode.SourceCopy;
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.DrawImage(source, new RectangleF(0, 0, size.Width, size.Height), area, GraphicsUnit.Pixel);
                }
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }

        private sealed class PortraitLayers
        {
            internal readonly Bitmap Neutral, Body, Head;

            internal PortraitLayers(Bitmap neutral, Bitmap body, Bitmap head)
            {
                Neutral = neutral;
                Body = body;
                Head = head;
            }
        }

        private static PortraitLayers ReadLayers(Bitmap source)
        {
            var neutral = ReadPortrait(source);
            Bitmap body = null, head = null;
            try
            {
                using (var mask = new Bitmap(neutral.Width, neutral.Height, PixelFormat.Format32bppArgb))
                {
                    using (var graphics = Graphics.FromImage(mask))
                    using (var boundary = HeadMask())
                    {
                        float scale = CachedPortraitSize / (float)CanvasSize;
                        graphics.ScaleTransform(scale, scale);
                        graphics.FillPath(Brushes.White, boundary);
                    }

                    int size = CachedPortraitSize;
                    var sourcePixels = ReadPixels(neutral);
                    var maskPixels = ReadPixels(mask);
                    var headPixels = new int[sourcePixels.Length];
                    var bodyPixels = new int[sourcePixels.Length];

                    for (int x = 0; x < size; x++)
                        SplitColumn(x, size, sourcePixels, maskPixels, headPixels, bodyPixels);

                    body = CreatePortrait(bodyPixels, size);
                    head = CreatePortrait(headPixels, size);
                }
                return new PortraitLayers(neutral, body, head);
            }
            catch
            {
                if (body != null) body.Dispose();
                if (head != null) head.Dispose();
                neutral.Dispose();
                throw;
            }
        }

        private static GraphicsPath HeadMask()
        {
            // This lower outline follows the end of the braid and the jaw.
            // Everything below it belongs to the stationary collar and hands.
            var path = new GraphicsPath();
            path.AddLines(new[]
            {
                new Point(0, 0), new Point(CanvasSize, 0), new Point(CanvasSize, 827),
                new Point(984, 826), new Point(955, 815), new Point(909, 814),
                new Point(842, 815), new Point(798, 823), new Point(728, 830),
                new Point(640, 827), new Point(579, 814), new Point(528, 805),
                new Point(502, 814), new Point(473, 836), new Point(455, 855),
                new Point(443, 891), new Point(422, 912), new Point(377, 918),
                new Point(349, 896), new Point(330, 858), new Point(302, 834),
                new Point(0, 816)
            });
            path.CloseFigure();
            return path;
        }

        private static void SplitColumn(int x, int size, int[] source, int[] mask, int[] head, int[] body)
        {
            int y = 0;
            while (y < size && ((uint)mask[y * size + x] >> 24) != 0)
            {
                int index = y * size + x;
                head[index] = source[index];
                y++;
            }

            // Extend already opaque collar pixels under the jaw. The overlap is
            // stationary and prevents a transparent gap when the head tilts.
            const int overlap = 13;
            int join = y;
            if (join + 2 < size)
            {
                int neck = source[(join + 2) * size + x];
                int authoredX = x * CanvasSize / size;
                if ((uint)neck >> 24 < 224 && authoredX >= 798 && authoredX <= 826)
                {
                    // The small pocket beside the right collar places its
                    // opaque edge farther below the jaw than the main join.
                    for (int yBelow = join + 3; yBelow < size && yBelow <= join + overlap; yBelow++)
                    {
                        neck = source[yBelow * size + x];
                        if ((uint)neck >> 24 >= 224) break;
                    }
                }
                if ((uint)neck >> 24 >= 224)
                {
                    for (int distance = 1; distance <= overlap && distance <= join; distance++)
                    {
                        int index = (join - distance) * size + x;
                        if ((uint)source[index] >> 24 < 128) continue;
                        int alpha = Math.Min(255, (overlap + 1 - distance) * 51);
                        body[index] = neck & 0x00ffffff | alpha << 24;
                    }
                }
            }
            for (; y < size; y++)
            {
                int index = y * size + x;
                body[index] = source[index];
            }
        }

        private static int[] ReadPixels(Bitmap bitmap)
        {
            var bounds = new Rectangle(Point.Empty, bitmap.Size);
            var data = bitmap.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var pixels = new int[bounds.Width * bounds.Height];
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                return pixels;
            }
            finally { bitmap.UnlockBits(data); }
        }

        private static Bitmap CreatePortrait(int[] pixels, int size)
        {
            var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            try
            {
                var data = bitmap.LockBits(new Rectangle(0, 0, size, size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try { Marshal.Copy(pixels, 0, data.Scan0, pixels.Length); }
                finally { bitmap.UnlockBits(data); }
                return bitmap;
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
        }
    }
}
