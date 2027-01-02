using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;

namespace ShortcutLauncher
{
    /// <summary>
    /// アイコンに使われる範囲の SVG を画像にする。.NET Framework には SVG を描く機能がないため。
    /// 図形、線、文字、グラデーションに対応し、フィルターや切り抜きは無視する。
    /// </summary>
    internal sealed class SvgImage
    {
        private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.Singleline;
        private static readonly Regex Number = new Regex(@"[+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?", Options);
        private static readonly Regex Transform = new Regex(@"(\w+)\s*\(([^)]*)\)", Options);
        private static readonly string[] Inherited =
        {
            "fill", "stroke", "stroke-width", "stroke-linecap", "stroke-linejoin", "fill-rule", "fill-opacity", "stroke-opacity",
            "font-size", "font-weight", "font-family", "text-anchor", "dominant-baseline", "color", "visibility"
        };
        private static readonly string[] Defaults = { "fill", "black", "stroke", "none", "stroke-width", "1", "font-size", "16" };

        private readonly Dictionary<string, XmlElement> _ids = new Dictionary<string, XmlElement>();
        private readonly Dictionary<string, string> _rules = new Dictionary<string, string>(); // ".名前" や要素名 → 宣言
        private RectangleF _view;
        private Graphics _g;
        private int _drawn;

        /// <summary>size×size の画像を作る。読めないか、描くものがなければ null。</summary>
        public static Bitmap Render(byte[] data, int size)
        {
            var document = new XmlDocument { XmlResolver = null };
            try
            {
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
                // 名前空間の宣言が抜けた接頭辞(xlink: など)があっても読めるようにする。
                var names = new XmlNamespaceManager(new NameTable());
                foreach (var prefix in new[] { "xlink", "inkscape", "sodipodi", "sketch" }) names.AddNamespace(prefix, "urn:" + prefix);
                using (var reader = XmlReader.Create(new MemoryStream(data), settings, new XmlParserContext(null, names, null, XmlSpace.None)))
                    document.Load(reader);
            }
            catch (XmlException) { return null; }
            var root = document.DocumentElement;
            return root == null || root.LocalName != "svg" ? null : new SvgImage().Draw(root, size);
        }

        private Bitmap Draw(XmlElement root, int size)
        {
            foreach (XmlElement e in root.GetElementsByTagName("*"))
            {
                string id = e.GetAttribute("id");
                if (id.Length > 0) _ids[id] = e;
                if (e.LocalName == "style") ReadRules(e.InnerText);
            }
            var box = Numbers(root.GetAttribute("viewBox"));
            if (box.Length == 4 && box[2] > 0 && box[3] > 0) _view = new RectangleF(box[0], box[1], box[2], box[3]);
            else
            {
                float w = Length(root.GetAttribute("width"), 0, 0), h = Length(root.GetAttribute("height"), 0, 0);
                _view = new RectangleF(0, 0, w > 0 ? w : 100, h > 0 ? h : 100);
            }

            var image = new Bitmap(size, size);
            using (_g = Graphics.FromImage(image))
            {
                _g.SmoothingMode = SmoothingMode.AntiAlias;
                _g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float scale = Math.Min(size / _view.Width, size / _view.Height);
                _g.TranslateTransform((size - _view.Width * scale) / 2, (size - _view.Height * scale) / 2);
                _g.ScaleTransform(scale, scale);
                _g.TranslateTransform(-_view.X, -_view.Y);
                var style = new Dictionary<string, string>();
                for (int i = 0; i < Defaults.Length; i += 2) style[Defaults[i]] = Defaults[i + 1];
                DrawElement(root, style, 1, 0);
            }
            if (_drawn > 0) return image;
            image.Dispose();
            return null;
        }

        private void ReadRules(string css)
        {
            css = Regex.Replace(css, @"/\*.*?\*/", "", Options);
            css = Regex.Replace(css, @"@[^{;]*(?:;|\{(?>[^{}]+|\{[^{}]*\})*\})", "", Options); // ダークモード用の指定など
            foreach (Match m in Regex.Matches(css, @"([^{}]+)\{([^{}]*)\}", Options))
                foreach (var selector in m.Groups[1].Value.Split(','))
                {
                    string key = selector.Trim(), old;
                    _rules[key] = (_rules.TryGetValue(key, out old) ? old + ";" : "") + m.Groups[2].Value;
                }
        }

        private Dictionary<string, string> StyleOf(XmlElement e, Dictionary<string, string> parent)
        {
            var style = Inherited.Where(parent.ContainsKey).ToDictionary(k => k, k => parent[k]);
            Action<string, string> set = (key, value) =>
            {
                value = value.Replace("!important", "").Trim();
                if (value.Length > 0 && value != "inherit") style[key] = value;
            };
            foreach (XmlAttribute a in e.Attributes) set(a.Name, a.Value);
            var declarations = new List<string>();
            string rule;
            if (_rules.TryGetValue(e.LocalName, out rule)) declarations.Add(rule);
            foreach (var c in e.GetAttribute("class").Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
                if (_rules.TryGetValue("." + c, out rule)) declarations.Add(rule);
            if (_rules.TryGetValue("#" + e.GetAttribute("id"), out rule)) declarations.Add(rule);
            declarations.Add(e.GetAttribute("style"));
            foreach (var d in string.Join(";", declarations).Split(';'))
            {
                int colon = d.IndexOf(':');
                if (colon > 0) set(d.Substring(0, colon).Trim(), d.Substring(colon + 1));
            }
            return style;
        }

        private void DrawElement(XmlElement e, Dictionary<string, string> parent, float opacity, int depth)
        {
            if (depth > 20 || _drawn > 2000) return;
            var s = StyleOf(e, parent);
            if (Get(s, "display") == "none" || Get(s, "visibility") == "hidden") return;
            opacity *= Opacity(Get(s, "opacity"));
            var state = _g.Save();
            try
            {
                if (depth > 0) ApplyTransform(Get(s, "transform"));
                switch (e.LocalName)
                {
                    case "svg":
                    case "g":
                    case "a":
                    case "symbol":
                        foreach (XmlNode child in e.ChildNodes)
                            if (child is XmlElement && child.LocalName != "symbol") DrawElement((XmlElement)child, s, opacity, depth + 1);
                        break;
                    case "use":
                        XmlElement used;
                        string href = e.Attributes.Cast<XmlAttribute>().Where(a => a.LocalName == "href").Select(a => a.Value).FirstOrDefault() ?? "";
                        if (!_ids.TryGetValue(href.TrimStart('#'), out used)) break;
                        _g.TranslateTransform(X(s, "x"), Y(s, "y"));
                        DrawElement(used, s, opacity, depth + 1);
                        break;
                    case "text": DrawText(e, s, opacity); break;
                    default:
                        using (var path = Shape(e.LocalName, s)) if (path != null) Paint(path, s, opacity, e.LocalName != "line");
                        break;
                }
            }
            finally { _g.Restore(state); }
        }

        // ---- 図形 ----

        private GraphicsPath Shape(string name, Dictionary<string, string> s)
        {
            var p = new GraphicsPath(Get(s, "fill-rule") == "evenodd" ? FillMode.Alternate : FillMode.Winding);
            switch (name)
            {
                case "rect":
                    float x = X(s, "x"), y = Y(s, "y"), w = X(s, "width"), h = Y(s, "height");
                    if (w <= 0 || h <= 0) break;
                    float rx = s.ContainsKey("rx") ? X(s, "rx") : Y(s, "ry"), ry = s.ContainsKey("ry") ? Y(s, "ry") : rx;
                    rx = Math.Min(rx, w / 2); ry = Math.Min(ry, h / 2);
                    if (rx <= 0 || ry <= 0) { p.AddRectangle(new RectangleF(x, y, w, h)); break; }
                    p.AddArc(x, y, rx * 2, ry * 2, 180, 90);
                    p.AddArc(x + w - rx * 2, y, rx * 2, ry * 2, 270, 90);
                    p.AddArc(x + w - rx * 2, y + h - ry * 2, rx * 2, ry * 2, 0, 90);
                    p.AddArc(x, y + h - ry * 2, rx * 2, ry * 2, 90, 90);
                    p.CloseFigure();
                    break;
                case "circle":
                case "ellipse":
                    float a = X(s, name == "circle" ? "r" : "rx"), b = name == "circle" ? a : Y(s, "ry");
                    if (a > 0 && b > 0) p.AddEllipse(X(s, "cx") - a, Y(s, "cy") - b, a * 2, b * 2);
                    break;
                case "line": p.AddLine(X(s, "x1"), Y(s, "y1"), X(s, "x2"), Y(s, "y2")); break;
                case "polyline":
                case "polygon":
                    var n = Numbers(Get(s, "points"));
                    var points = Enumerable.Range(0, n.Length / 2).Select(i => new PointF(n[i * 2], n[i * 2 + 1])).ToArray();
                    if (points.Length < 2) break;
                    p.AddLines(points);
                    if (name == "polygon") p.CloseFigure();
                    break;
                case "path": AddPath(p, Get(s, "d")); break;
            }
            if (p.PointCount > 0) return p;
            p.Dispose();
            return null;
        }

        private static void AddPath(GraphicsPath p, string d)
        {
            int at = 0;
            char command = '\0';
            PointF now = PointF.Empty, start = PointF.Empty, control = PointF.Empty;
            char previous = '\0';
            bool ok = true;
            Action skip = () => { while (at < d.Length && (char.IsWhiteSpace(d[at]) || d[at] == ',')) at++; };
            Func<float> num = () =>
            {
                skip();
                var m = Number.Match(d, at);
                if (!m.Success || m.Index != at) { ok = false; return 0; }
                at += m.Length;
                return Parse(m.Value);
            };
            Func<bool> flag = () => // 円弧の 0/1 は "01" のように続けて書かれることがある
            {
                skip();
                if (at >= d.Length || (d[at] != '0' && d[at] != '1')) { ok = false; return false; }
                return d[at++] == '1';
            };
            while (ok)
            {
                skip();
                if (at >= d.Length) return;
                if (char.IsLetter(d[at])) command = d[at++];
                else if (command == 'M') command = 'L';
                else if (command == 'm') command = 'l';
                else if (command == '\0' || command == 'z' || command == 'Z') return;
                bool relative = char.IsLower(command);
                float ox = relative ? now.X : 0, oy = relative ? now.Y : 0;
                char c = char.ToUpperInvariant(command);
                PointF p1, p2, end;
                switch (c)
                {
                    case 'M':
                        end = new PointF(ox + num(), oy + num());
                        if (!ok) return;
                        p.StartFigure();
                        start = now = end;
                        break;
                    case 'L':
                    case 'H':
                    case 'V':
                        end = c == 'H' ? new PointF(ox + num(), now.Y) : c == 'V' ? new PointF(now.X, oy + num()) : new PointF(ox + num(), oy + num());
                        if (!ok) return;
                        p.AddLine(now, end);
                        now = end;
                        break;
                    case 'C':
                    case 'S':
                        p1 = c == 'C' ? new PointF(ox + num(), oy + num())
                            : previous == 'C' || previous == 'S' ? new PointF(2 * now.X - control.X, 2 * now.Y - control.Y) : now;
                        p2 = new PointF(ox + num(), oy + num());
                        end = new PointF(ox + num(), oy + num());
                        if (!ok) return;
                        p.AddBezier(now, p1, p2, end);
                        control = p2; now = end;
                        break;
                    case 'Q':
                    case 'T':
                        p1 = c == 'Q' ? new PointF(ox + num(), oy + num())
                            : previous == 'Q' || previous == 'T' ? new PointF(2 * now.X - control.X, 2 * now.Y - control.Y) : now;
                        end = new PointF(ox + num(), oy + num());
                        if (!ok) return;
                        p.AddBezier(now, new PointF(now.X + (p1.X - now.X) * 2 / 3, now.Y + (p1.Y - now.Y) * 2 / 3),
                            new PointF(end.X + (p1.X - end.X) * 2 / 3, end.Y + (p1.Y - end.Y) * 2 / 3), end);
                        control = p1; now = end;
                        break;
                    case 'A':
                        float rx = num(), ry = num(), angle = num();
                        bool large = flag(), sweep = flag();
                        end = new PointF(ox + num(), oy + num());
                        if (!ok) return;
                        AddArc(p, now, rx, ry, angle, large, sweep, end);
                        now = end;
                        break;
                    case 'Z':
                        p.CloseFigure();
                        now = start;
                        break;
                    default: return;
                }
                previous = c;
            }
        }

        /// <summary>SVG の円弧(両端と半径の指定)を 90 度以下のベジェ曲線に分けて加える。</summary>
        private static void AddArc(GraphicsPath p, PointF from, double rx, double ry, double degrees, bool large, bool sweep, PointF to)
        {
            rx = Math.Abs(rx); ry = Math.Abs(ry);
            if (from == to) return;
            if (rx < 1e-6 || ry < 1e-6) { p.AddLine(from, to); return; }
            double phi = degrees * Math.PI / 180, cos = Math.Cos(phi), sin = Math.Sin(phi);
            double dx = (from.X - to.X) / 2.0, dy = (from.Y - to.Y) / 2.0;
            double x1 = cos * dx + sin * dy, y1 = -sin * dx + cos * dy;
            double over = x1 * x1 / (rx * rx) + y1 * y1 / (ry * ry);
            if (over > 1) { rx *= Math.Sqrt(over); ry *= Math.Sqrt(over); }
            double den = rx * rx * y1 * y1 + ry * ry * x1 * x1;
            double k = Math.Sqrt(Math.Max(0, (rx * rx * ry * ry - den) / den)) * (large == sweep ? -1 : 1);
            double cx1 = k * rx * y1 / ry, cy1 = -k * ry * x1 / rx;
            double cx = cos * cx1 - sin * cy1 + (from.X + to.X) / 2.0, cy = sin * cx1 + cos * cy1 + (from.Y + to.Y) / 2.0;
            double a = Math.Atan2((y1 - cy1) / ry, (x1 - cx1) / rx), b = Math.Atan2((-y1 - cy1) / ry, (-x1 - cx1) / rx) - a;
            if (sweep && b < 0) b += 2 * Math.PI;
            if (!sweep && b > 0) b -= 2 * Math.PI;
            int parts = Math.Max(1, (int)Math.Ceiling(Math.Abs(b) / (Math.PI / 2) - 1e-6));
            double step = b / parts, t = 4.0 / 3 * Math.Tan(step / 4);
            Func<double, double, PointF> map = (ux, uy) =>
                new PointF((float)(cos * rx * ux - sin * ry * uy + cx), (float)(sin * rx * ux + cos * ry * uy + cy));
            for (int i = 0; i < parts; i++, a += step)
            {
                double c1 = Math.Cos(a), s1 = Math.Sin(a), c2 = Math.Cos(a + step), s2 = Math.Sin(a + step);
                p.AddBezier(map(c1, s1), map(c1 - t * s1, s1 + t * c1), map(c2 + t * s2, s2 - t * c2), map(c2, s2));
            }
        }

        private void DrawText(XmlElement e, Dictionary<string, string> s, float opacity)
        {
            string text = Regex.Replace(e.InnerText, @"\s+", " ").Trim().Replace("\uFE0F", "");
            if (text.Length == 0) return;
            float size = Length(Get(s, "font-size"), 16, 16);
            if (size <= 0) return;
            bool emoji = text.Any(c => char.IsSurrogate(c) || (c >= 0x2300 && c < 0x2C00));
            string weight = Get(s, "font-weight");
            bool bold = weight.StartsWith("bold") || (weight.Length > 0 && Length(weight, 0, 0) >= 600);
            using (var font = new Font(emoji ? "Segoe UI Emoji" : SystemFonts.MessageBoxFont.Name, 10, bold && !emoji ? FontStyle.Bold : FontStyle.Regular))
            using (var path = new GraphicsPath(FillMode.Winding))
            {
                var family = font.FontFamily;
                float em = family.GetEmHeight(font.Style), ascent = size * family.GetCellAscent(font.Style) / em, descent = size * family.GetCellDescent(font.Style) / em;
                float x = X(s, "x", size) + X(s, "dx", size), y = Y(s, "y", size) + Y(s, "dy", size);
                string baseline = Get(s, "dominant-baseline");
                if (baseline == "middle" || baseline == "central") y += (ascent - descent) / 2;
                else if (baseline == "hanging" || baseline == "text-before-edge") y += ascent;
                using (var format = new StringFormat(StringFormat.GenericTypographic))
                {
                    string anchor = Get(s, "text-anchor");
                    format.Alignment = anchor == "middle" ? StringAlignment.Center : anchor == "end" ? StringAlignment.Far : StringAlignment.Near;
                    path.AddString(text, family, (int)font.Style, size, new PointF(x, y - ascent), format);
                }
                if (path.PointCount > 0) Paint(path, s, opacity, true);
            }
        }

        // ---- 色 ----

        private void Paint(GraphicsPath path, Dictionary<string, string> s, float opacity, bool fillable)
        {
            if (fillable)
                using (var brush = MakeBrush(Get(s, "fill"), s, opacity * Opacity(Get(s, "fill-opacity")), path))
                    if (brush != null) { _g.FillPath(brush, path); _drawn++; }
            float width = X(s, "stroke-width");
            if (width <= 0) return;
            using (var brush = MakeBrush(Get(s, "stroke"), s, opacity * Opacity(Get(s, "stroke-opacity")), path))
            {
                if (brush == null) return;
                using (var pen = new Pen(brush, width))
                {
                    string cap = Get(s, "stroke-linecap"), join = Get(s, "stroke-linejoin");
                    pen.StartCap = pen.EndCap = cap == "round" ? LineCap.Round : cap == "square" ? LineCap.Square : LineCap.Flat;
                    pen.LineJoin = join == "round" ? LineJoin.Round : join == "bevel" ? LineJoin.Bevel : LineJoin.MiterClipped;
                    _g.DrawPath(pen, path);
                    _drawn++;
                }
            }
        }

        private Brush MakeBrush(string value, Dictionary<string, string> s, float opacity, GraphicsPath path)
        {
            var url = Regex.Match(value, @"^url\(\s*[""']?#([^""')]+)[""']?\s*\)\s*(.*)$", Options);
            if (url.Success)
            {
                XmlElement gradient;
                if (_ids.TryGetValue(url.Groups[1].Value, out gradient)) return Gradient(gradient, opacity, path);
                value = url.Groups[2].Value;
            }
            var color = ParseColor(value, s);
            return color == null || color.Value.A * opacity < 1 ? null : new SolidBrush(Fade(color.Value, opacity));
        }

        private Brush Gradient(XmlElement e, float opacity, GraphicsPath path)
        {
            var chain = new List<XmlElement> { e }; // 別のグラデーションを参照して、色や向きを借りることがある
            XmlElement next;
            while (chain.Count < 5 && _ids.TryGetValue((chain.Last().Attributes.Cast<XmlAttribute>().Where(a => a.LocalName == "href")
                       .Select(a => a.Value).FirstOrDefault() ?? "").TrimStart('#'), out next)) chain.Add(next);
            var stops = new List<KeyValuePair<float, Color>>();
            foreach (var stop in chain.Select(c => c.ChildNodes.OfType<XmlElement>().Where(x => x.LocalName == "stop").ToList()).FirstOrDefault(l => l.Count > 0)
                                 ?? new List<XmlElement>())
            {
                var style = StyleOf(stop, new Dictionary<string, string>());
                var color = ParseColor(style.ContainsKey("stop-color") ? style["stop-color"] : "black", style) ?? Color.Black;
                float at = Math.Max(stops.Count > 0 ? stops.Last().Key : 0, Math.Min(1, Length(Get(style, "offset"), 1, 0)));
                stops.Add(new KeyValuePair<float, Color>(at, Fade(color, opacity * Opacity(Get(style, "stop-opacity")))));
            }
            if (stops.Count == 0) return null;
            var box = path.GetBounds();
            if (e.LocalName != "linearGradient" || stops.Count == 1 || box.Width <= 0 || box.Height <= 0)
                return new SolidBrush(stops[stops.Count / 2].Value); // 円形のグラデーションは中間の色で塗る

            Func<string, string> attribute = name => chain.Select(c => c.GetAttribute(name)).FirstOrDefault(v => v.Length > 0) ?? "";
            bool user = attribute("gradientUnits") == "userSpaceOnUse";
            float w = user ? _view.Width : 1, h = user ? _view.Height : 1;
            var points = new[]
            {
                new PointF(Length(attribute("x1"), w, 0), Length(attribute("y1"), h, 0)),
                new PointF(Length(attribute("x2"), w, w), Length(attribute("y2"), h, 0))
            };
            using (var m = ParseTransform(attribute("gradientTransform"))) m.TransformPoints(points);
            if (!user) for (int i = 0; i < 2; i++) points[i] = new PointF(box.X + points[i].X * box.Width, box.Y + points[i].Y * box.Height);
            float dx = points[1].X - points[0].X, dy = points[1].Y - points[0].Y, length2 = dx * dx + dy * dy;
            if (length2 < 1e-6f) return new SolidBrush(stops.Last().Value);

            // GDI+ のグラデーションは端の外で繰り返すので、図形全体を覆うまで両端を延ばし、外側は端の色にする。
            var corners = new[] { new PointF(box.Left, box.Top), new PointF(box.Right, box.Top), new PointF(box.Left, box.Bottom), new PointF(box.Right, box.Bottom) }
                .Select(c => ((c.X - points[0].X) * dx + (c.Y - points[0].Y) * dy) / length2).ToList();
            float min = Math.Min(0, corners.Min()) - 0.5f, max = Math.Max(1, corners.Max()) + 0.5f;
            var all = new List<KeyValuePair<float, Color>> { new KeyValuePair<float, Color>(0, stops[0].Value) };
            all.AddRange(stops.Select(x => new KeyValuePair<float, Color>((x.Key - min) / (max - min), x.Value)));
            all.Add(new KeyValuePair<float, Color>(1, stops.Last().Value));
            return new LinearGradientBrush(new PointF(points[0].X + dx * min, points[0].Y + dy * min),
                new PointF(points[0].X + dx * max, points[0].Y + dy * max), Color.Black, Color.Black)
            {
                InterpolationColors = new ColorBlend(all.Count) { Positions = all.Select(x => x.Key).ToArray(), Colors = all.Select(x => x.Value).ToArray() }
            };
        }

        private static Color Fade(Color c, float opacity) { return Color.FromArgb((int)Math.Round(c.A * opacity), c); }

        private static Color? ParseColor(string value, Dictionary<string, string> s)
        {
            value = value.Trim().ToLowerInvariant();
            if (value == "currentcolor") value = Get(s, "color").ToLowerInvariant();
            if (value == "none" || value == "transparent") return null;
            if (value.Length == 0 || value == "currentcolor") return Color.Black;
            if (value[0] == '#')
            {
                string hex = value.Substring(1);
                if (hex.Length == 3 || hex.Length == 4) hex = string.Concat(hex.Select(c => new string(c, 2)));
                uint n;
                if ((hex.Length != 6 && hex.Length != 8) || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n)) return Color.Black;
                return hex.Length == 6 ? Color.FromArgb(255, Color.FromArgb((int)n)) : Color.FromArgb((int)(n & 255), Color.FromArgb((int)(n >> 8)));
            }
            var parts = Regex.Matches(value, @"([+-]?[\d.]+)(%?)", Options).Cast<Match>().ToList();
            if (value.StartsWith("rgb") && parts.Count >= 3)
            {
                var v = parts.Select((m, i) => Parse(m.Groups[1].Value) * (m.Groups[2].Length == 0 ? 1 : i < 3 ? 2.55f : 0.01f)).ToList();
                return Color.FromArgb(Byte(v.Count > 3 ? v[3] * 255 : 255), Byte(v[0]), Byte(v[1]), Byte(v[2]));
            }
            if (value.StartsWith("hsl") && parts.Count >= 3)
            {
                float hue = Parse(parts[0].Groups[1].Value), sat = Parse(parts[1].Groups[1].Value) / 100, light = Parse(parts[2].Groups[1].Value) / 100;
                Func<float, int> channel = n =>
                {
                    float k = ((n + hue / 30) % 12 + 12) % 12;
                    return Byte(255 * (light - sat * Math.Min(light, 1 - light) * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1))));
                };
                return Color.FromArgb(channel(0), channel(8), channel(4));
            }
            var named = Color.FromName(value);
            return named.IsKnownColor ? Color.FromArgb(named.ToArgb()) : Color.Black;
        }

        private static int Byte(float value) { return (int)Math.Max(0, Math.Min(255, Math.Round(value))); }

        // ---- 値の読み取り ----

        private static string Get(Dictionary<string, string> s, string key)
        {
            string value;
            return s.TryGetValue(key, out value) ? value : "";
        }

        private float X(Dictionary<string, string> s, string key, float em = 16) { return Length(Get(s, key), _view.Width, 0, em); }

        private float Y(Dictionary<string, string> s, string key, float em = 16) { return Length(Get(s, key), _view.Height, 0, em); }

        private static float Length(string value, float whole, float missing, float em = 16)
        {
            var m = Number.Match(value);
            if (!m.Success) return missing;
            string unit = value.Substring(m.Index + m.Length).Trim();
            return Parse(m.Value) * (unit.StartsWith("%") ? whole / 100 : unit.StartsWith("em") || unit.StartsWith("rem") ? em : 1);
        }

        private static float Opacity(string value) { return Math.Max(0, Math.Min(1, Length(value, 1, 1))); }

        private static float Parse(string value)
        {
            double n;
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out n);
            return (float)Math.Max(-1e6, Math.Min(1e6, n)); // 極端な値で GDI+ が例外を出さないように
        }

        private static float[] Numbers(string value) { return Number.Matches(value).Cast<Match>().Select(m => Parse(m.Value)).ToArray(); }

        private void ApplyTransform(string value)
        {
            if (value.Length == 0) return;
            using (var m = ParseTransform(value)) _g.MultiplyTransform(m);
        }

        private static Matrix ParseTransform(string value)
        {
            var result = new Matrix();
            foreach (Match t in Transform.Matches(value))
            {
                var n = Numbers(t.Groups[2].Value);
                if (n.Length == 0) continue;
                switch (t.Groups[1].Value)
                {
                    case "translate": result.Translate(n[0], n.Length > 1 ? n[1] : 0); break;
                    case "scale": result.Scale(n[0], n.Length > 1 ? n[1] : n[0]); break;
                    case "rotate":
                        if (n.Length > 2) result.RotateAt(n[0], new PointF(n[1], n[2])); else result.Rotate(n[0]);
                        break;
                    case "skewX": result.Shear((float)Math.Tan(n[0] * Math.PI / 180), 0); break;
                    case "skewY": result.Shear(0, (float)Math.Tan(n[0] * Math.PI / 180)); break;
                    case "matrix":
                        if (n.Length == 6) using (var m = new Matrix(n[0], n[1], n[2], n[3], n[4], n[5])) result.Multiply(m);
                        break;
                }
            }
            return result;
        }
    }
}
