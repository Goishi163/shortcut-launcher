using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace ShortcutLauncher
{
    internal enum Glyph { Text, TextWithFile, Link, All, Group, Ungrouped }

    /// <summary>Windows から取得できない種類のアイコンを描く。どの DPI でもぼやけないよう、画像ではなく図形で描く。</summary>
    internal static class Glyphs
    {
        private static readonly Color Blue = Color.FromArgb(37, 99, 235);
        private static readonly Color Amber = Color.FromArgb(217, 119, 6);
        private static readonly Color Gray = Color.FromArgb(113, 113, 122);

        /// <summary>32×32 の座標で描いたものを bounds に合わせて拡大縮小する。</summary>
        public static void Draw(Graphics g, Glyph glyph, Rectangle bounds)
        {
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TranslateTransform(bounds.X, bounds.Y);
            g.ScaleTransform(bounds.Width / 32f, bounds.Height / 32f);
            switch (glyph)
            {
                case Glyph.Text: DrawText(g); break;
                case Glyph.TextWithFile: DrawText(g); DrawClip(g); break;
                case Glyph.Link: DrawGlobe(g); break;
                case Glyph.All: DrawGrid(g); break;
                case Glyph.Group: DrawFolder(g, Amber, true); break;
                case Glyph.Ungrouped: DrawFolder(g, Gray, false); break;
            }
            g.Restore(state);
        }

        private static readonly Color[] TileColors =
        {
            Color.FromArgb(220, 38, 38), Color.FromArgb(194, 65, 12), Color.FromArgb(161, 98, 7), Color.FromArgb(77, 124, 15),
            Color.FromArgb(4, 120, 87), Color.FromArgb(14, 116, 144), Color.FromArgb(29, 78, 216), Color.FromArgb(109, 40, 217),
            Color.FromArgb(162, 28, 175), Color.FromArgb(190, 24, 93), Color.FromArgb(71, 85, 105), Color.FromArgb(120, 53, 15)
        };

        public static int TileColorCount { get { return TileColors.Length; } }

        /// <summary>色付きの四角に文字か絵文字を 1、2 文字入れる。</summary>
        public static void DrawTile(Graphics g, string text, int color, Rectangle bounds)
        {
            text = text.Replace("\uFE0F", ""); // 絵文字の表示指定。四角い記号が出ることがある。
            bool emoji = text.Length > 0 && !char.IsLetterOrDigit(text, 0);
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.TranslateTransform(bounds.X, bounds.Y);
            g.ScaleTransform(bounds.Width / 32f, bounds.Height / 32f);
            using (var fill = new SolidBrush(TileColors[color]))
            using (var tile = Round(1, 1, 30, 30, 6)) g.FillPath(fill, tile);
            if (!emoji)
                using (var font = new Font(SystemFonts.MessageBoxFont.Name, text.Length > 1 ? 13 : 18, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var format = new StringFormat(StringFormat.GenericTypographic)
                    { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip })
                    g.DrawString(text, font, Brushes.White, new RectangleF(0, 1, 32, 32), format);
            g.Restore(state);
            if (!emoji) return;
            // 絵文字は GDI+ の文字描画だと欠けることがあるので、GDI で描く。
            using (var font = new Font("Segoe UI Emoji", bounds.Height * 0.56f, FontStyle.Regular, GraphicsUnit.Pixel))
                TextRenderer.DrawText(g, text, font, bounds, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoClipping);
        }

        private static GraphicsPath Round(float x, float y, float w, float h, float r)
        {
            var p = new GraphicsPath();
            p.AddArc(x, y, r * 2, r * 2, 180, 90);
            p.AddArc(x + w - r * 2, y, r * 2, r * 2, 270, 90);
            p.AddArc(x + w - r * 2, y + h - r * 2, r * 2, r * 2, 0, 90);
            p.AddArc(x, y + h - r * 2, r * 2, r * 2, 90, 90);
            p.CloseFigure();
            return p;
        }

        private static Pen RoundPen(Color color, float width)
        {
            return new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        }

        /// <summary>文章を表す吹き出し。</summary>
        private static void DrawText(Graphics g)
        {
            using (var fill = new SolidBrush(Amber))
            using (var bubble = Round(2, 3, 28, 21, 5))
            using (var line = RoundPen(Color.White, 2.4f))
            {
                g.FillPath(fill, bubble);
                g.FillPolygon(fill, new[] { new PointF(7, 22), new PointF(7, 30), new PointF(15, 23) });
                g.DrawLine(line, 8, 9.5f, 24, 9.5f);
                g.DrawLine(line, 8, 13.8f, 24, 13.8f);
                g.DrawLine(line, 8, 18.1f, 16, 18.1f);
            }
        }

        /// <summary>右下に重ねるクリップの印。</summary>
        private static void DrawClip(Graphics g)
        {
            using (var edge = new SolidBrush(Color.White)) g.FillEllipse(edge, 14.5f, 14.5f, 17.5f, 17.5f);
            using (var fill = new SolidBrush(Blue)) g.FillEllipse(fill, 16, 16, 15, 15);
            using (var pen = RoundPen(Color.White, 1.5f))
            using (var p = new GraphicsPath())
            {
                p.AddLine(20.2f, 21.5f, 20.2f, 25);
                p.AddArc(20.2f, 21.6f, 6.6f, 6.6f, 180, -180);
                p.AddLine(26.8f, 24.9f, 26.8f, 21.2f);
                p.AddArc(22.4f, 19, 4.4f, 4.4f, 0, -180);
                p.AddLine(22.4f, 21.2f, 22.4f, 24.6f);
                p.AddArc(22.4f, 23.4f, 2.2f, 2.2f, 180, -180);
                p.AddLine(24.6f, 24.5f, 24.6f, 21.8f);
                g.DrawPath(pen, p);
            }
        }

        private static void DrawGlobe(Graphics g)
        {
            using (var fill = new SolidBrush(Blue)) g.FillEllipse(fill, 2, 2, 28, 28);
            using (var pen = RoundPen(Color.White, 1.8f))
            {
                g.DrawEllipse(pen, 10, 2.9f, 12, 26.2f);
                g.DrawLine(pen, 3, 16, 29, 16);
                g.DrawLine(pen, 5.5f, 9.5f, 26.5f, 9.5f);
                g.DrawLine(pen, 5.5f, 22.5f, 26.5f, 22.5f);
            }
        }

        private static void DrawGrid(Graphics g)
        {
            using (var fill = new SolidBrush(Blue))
                foreach (var p in new[] { new PointF(3, 3), new PointF(18, 3), new PointF(3, 18), new PointF(18, 18) })
                    using (var cell = Round(p.X, p.Y, 11, 11, 2.5f)) g.FillPath(fill, cell);
        }

        private static void DrawFolder(Graphics g, Color color, bool filled)
        {
            using (var p = new GraphicsPath())
            using (var pen = RoundPen(color, 2.6f))
            {
                p.AddLines(new[] { new PointF(3, 7), new PointF(12, 7), new PointF(15.5f, 11), new PointF(29, 11), new PointF(29, 26), new PointF(3, 26) });
                p.CloseFigure();
                if (filled) using (var fill = new SolidBrush(color)) g.FillPath(fill, p);
                else pen.DashPattern = new[] { 1.6f, 1.6f };
                g.DrawPath(pen, p);
            }
        }
    }
}
