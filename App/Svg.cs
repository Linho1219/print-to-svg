using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

static class Svg
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly XNamespace S = "http://www.w3.org/2000/svg";
    static string F(double n) => n.ToString("G15", Inv);
    static XAttribute Attr(string name, object value) => new(name, value);
    static void Paint(XElement x, string name, Brush? b)
    {
        if (b is not SolidColorBrush brush) { x.SetAttributeValue(name, "none"); return; }
        var c = brush.Color;
        x.SetAttributeValue(name, $"#{c.R:X2}{c.G:X2}{c.B:X2}");
        var alpha = c.A / 255d * b.Opacity;
        if (alpha < 1) x.SetAttributeValue(name + "-opacity", F(alpha));
    }
    static XElement Path(Geometry g)
    {
        var path = PathGeometry.CreateFromGeometry(g);
        var transform = path.Transform;
        if (transform?.Value.IsIdentity == false)
        {
            path = path.Clone();
            path.Transform = Transform.Identity;
        }
        var d = path.ToString(Inv);
        if (d.StartsWith("F1") || d.StartsWith("F0")) d = d[2..];
        var x = new XElement(S + "path", Attr("d", d));
        if (transform?.Value.IsIdentity == false)
            x.SetAttributeValue("transform", $"matrix({transform.Value.ToString(Inv)})");
        if (path.FillRule == FillRule.EvenOdd)
        {
            x.SetAttributeValue("fill-rule", "evenodd");
            x.SetAttributeValue("clip-rule", "evenodd");
        }
        return x;
    }
    static XElement Text(GlyphRun run, string text)
    {
        var font = run.GlyphTypeface;
        var family = font.FamilyNames.TryGetValue(CultureInfo.GetCultureInfo("en-US"), out var name)
            ? name : font.FamilyNames.Values.First();
        var xs = new string[text.Length];
        var ys = new string[text.Length];
        var x = run.BaselineOrigin.X;
        for (int i = 0; i < text.Length; i++)
        {
            var offset = run.GlyphOffsets?[i] ?? default;
            xs[i] = F(x + offset.X);
            ys[i] = F(run.BaselineOrigin.Y - offset.Y);
            x += run.AdvanceWidths[i];
        }
        var element = new XElement(S + "text", new XAttribute(XNamespace.Xml + "space", "preserve"),
            Attr("font-family", family), Attr("font-size", F(run.FontRenderingEmSize)),
            Attr("font-weight", font.Weight.ToOpenTypeWeight()), Attr("x", string.Join(" ", xs)),
            Attr("y", ys.All(y => y == ys[0]) ? ys[0] : string.Join(" ", ys)), text);
        if (font.Style != FontStyles.Normal) element.SetAttributeValue("font-style", "italic");
        return element;
    }
    public static XElement Render(Sheet sheet, Rect r, bool white, bool outline = true)
    {
        var defs = new XElement(S + "defs");
        var svg = new XElement(S + "svg", Attr("width", F(r.Width * 25.4 / 96) + "mm"), Attr("height", F(r.Height * 25.4 / 96) + "mm"),
            Attr("viewBox", string.Join(" ", new[] { r.X, r.Y, r.Width, r.Height }.Select(F))), Attr("overflow", "hidden"), defs);
        if (white) svg.Add(new XElement(S + "rect", Attr("x", r.X), Attr("y", r.Y), Attr("width", r.Width), Attr("height", r.Height), Attr("fill", "white")));
        int id = 0;
        void Draw(Drawing drawing, XElement parent)
        {
            switch (drawing)
            {
                case DrawingGroup group:
                    var container = parent;
                    if (group.Opacity != 1 || group.Transform?.Value.IsIdentity == false || group.ClipGeometry != null)
                    {
                        container = new XElement(S + "g");
                        parent.Add(container);
                        if (group.Opacity != 1) container.SetAttributeValue("opacity", group.Opacity);
                        if (group.Transform?.Value.IsIdentity == false) container.SetAttributeValue("transform", $"matrix({group.Transform.Value.ToString(Inv)})");
                        if (group.ClipGeometry is { } clip)
                        {
                            var key = "c" + (++id);
                            defs.Add(new XElement(S + "clipPath", Attr("id", key), Path(clip)));
                            container.SetAttributeValue("clip-path", $"url(#{key})");
                        }
                    }
                    foreach (var child in group.Children) Draw(child, container);
                    break;
                case GeometryDrawing geo:
                    var x = !outline && sheet.TextRuns.TryGetValue(geo, out var glyphs)
                        ? Text(glyphs.Run, glyphs.Text) : Path(geo.Geometry);
                    Paint(x, "fill", geo.Brush);
                    if (geo.Pen is { } pen)
                    {
                        Paint(x, "stroke", pen.Brush);
                        x.SetAttributeValue("stroke-width", pen.Thickness);
                        x.SetAttributeValue("stroke-miterlimit", pen.MiterLimit);
                        x.SetAttributeValue("stroke-linejoin", pen.LineJoin.ToString().ToLowerInvariant());
                        x.SetAttributeValue("stroke-linecap", pen.StartLineCap switch { PenLineCap.Round => "round", PenLineCap.Square => "square", _ => "butt" });
                        if (pen.DashStyle.Dashes.Count > 0)
                        {
                            x.SetAttributeValue("stroke-dasharray", string.Join(" ", pen.DashStyle.Dashes.Select(a => F(a * pen.Thickness))));
                            x.SetAttributeValue("stroke-dashoffset", pen.DashStyle.Offset * pen.Thickness);
                        }
                    }
                    parent.Add(x);
                    break;
                case ImageDrawing img:
                    {
                        var png = new PngBitmapEncoder();
                        png.Frames.Add(BitmapFrame.Create((BitmapSource)img.ImageSource));
                        using var stream = new MemoryStream();
                        png.Save(stream);
                        parent.Add(new XElement(S + "image", Attr("x", img.Rect.X), Attr("y", img.Rect.Y),
                            Attr("width", img.Rect.Width), Attr("height", img.Rect.Height), Attr("preserveAspectRatio", "none"),
                            new XAttribute(XName.Get("href", "http://www.w3.org/1999/xlink"), "data:image/png;base64," + Convert.ToBase64String(stream.ToArray()))));
                        break;
                    }
            }
        }
        Draw(sheet.Art, svg);
        return svg;
    }
}


