using PrintToSvg;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using System.Globalization;

record Sheet(Rect Paper, DrawingGroup Art)
{
    public Dictionary<GeometryDrawing, (GlyphRun Run, string Text)> TextRuns { get; } = new();
    public Rect Crop(int mode, Rect manual, double mm)
    {
        var r = mode switch { 1 => Art.Bounds, 2 => manual, _ => Paper };
        if (r.IsEmpty || r.Width <= 0 || r.Height <= 0) return Paper;
        r.Inflate(mm * 96 / 25.4, mm * 96 / 25.4);
        r.Intersect(Paper);
        return r.IsEmpty || r.Width <= 0 || r.Height <= 0 ? Paper : r;
    }
}

// Read package parts only. Never instantiate XAML from a spool file.
sealed class Document : IDisposable
{
    readonly ZipArchive zip;
    readonly Dictionary<string, List<ZipArchiveEntry>> parts = new(StringComparer.OrdinalIgnoreCase);
    Stream Open(string part, bool seekable = false)
    {
        var entries = parts[part];
        if (entries.Count == 1 && !seekable) return entries[0].Open();
        var buffer = new MemoryStream();
        foreach (var entry in entries.Count == 1 ? entries.AsEnumerable() : entries.OrderBy(e => int.Parse(e.Name.Split(']')[0][1..])))
        {
            using var piece = entry.Open();
            piece.CopyTo(buffer);
        }
        buffer.Position = 0;
        return buffer;
    }
    readonly Dictionary<string, Uri> fonts = new();
    readonly DirectoryInfo temp = Directory.CreateTempSubdirectory("PrintToSvg-");
    readonly List<string> pages = new();
    public int Count => pages.Count;
    public HashSet<string> Warnings { get; } = new();
    static string Resolve(string part, string src) =>
        Uri.UnescapeDataString(new Uri(new Uri("https://package/" + part), src).AbsolutePath.TrimStart('/'));
    static string A(XElement e, string k, string fallback = "") => (string?)e.Attribute(k) ?? fallback;
    static double N(XElement e, string k, double fallback = 0) =>
        e.Attribute(k) is { } a ? double.Parse(a.Value, CultureInfo.InvariantCulture) : fallback;
    static IEnumerable<XElement> Children(XElement e, string name) => e.Elements().Where(x => x.Name.LocalName == name);
    XElement Read(string part)
    {
        using var stream = Open(part);
        return XElement.Load(stream);
    }
    public Document(string file)
    {
        zip = ZipFile.OpenRead(file);
        try
        {
            // The Windows spooler interleaves XML parts as [0].piece ... [n].last.piece.
            foreach (var entry in zip.Entries)
            {
                var key = Uri.UnescapeDataString(entry.FullName);
                if (entry.Name.EndsWith(".piece", StringComparison.OrdinalIgnoreCase) && entry.Name.StartsWith('['))
                    key = key[..key.LastIndexOf('/')];
                if (!parts.TryGetValue(key, out var list)) parts[key] = list = new();
                list.Add(entry);
            }
            var seq = parts.Keys.FirstOrDefault(k => k.EndsWith(".fdseq", StringComparison.OrdinalIgnoreCase));
            if (seq is null || !parts.ContainsKey(seq)) throw new InvalidDataException(UI.Text("NoSequence"));
            foreach (var d in Children(Read(seq), "DocumentReference"))
            {
                var doc = Resolve(seq, A(d, "Source"));
                foreach (var p in Children(Read(doc), "PageContent")) pages.Add(Resolve(doc, A(p, "Source")));
            }
            if (Count == 0) throw new InvalidDataException(UI.Text("Empty"));
        }
        catch { Dispose(); throw; }
    }
    public void Dispose()
    {
        zip.Dispose();
        try { temp.Delete(true); } catch (IOException) { }
    }
    Uri Font(string part)
    {
        if (fonts.TryGetValue(part, out var uri)) return uri;
        using var src = Open(part);
        using var buf = new MemoryStream();
        src.CopyTo(buf);
        var data = buf.ToArray();
        if (part.EndsWith(".odttf", StringComparison.OrdinalIgnoreCase))
        {
            var key = Convert.FromHexString(Guid.Parse(Path.GetFileNameWithoutExtension(part)).ToString("N"));
            for (int i = 0; i < 32; i++) data[i] ^= key[15 - i % 16];
        }
        // WPF caches a directory's font collection on first access.
        var folder = temp.CreateSubdirectory(fonts.Count.ToString());
        var path = Path.Combine(folder.FullName, "outline.ttf");
        File.WriteAllBytes(path, data);
        return fonts[part] = new Uri(path);
    }
    GlyphRun ReadGlyphs(XElement e, string part)
    {
        var glyphs = new Glyphs
        {
            FontUri = Font(Resolve(part, A(e, "FontUri").Split('#')[0])),
            FontRenderingEmSize = N(e, "FontRenderingEmSize"),
            OriginX = N(e, "OriginX"),
            OriginY = N(e, "OriginY"),
            BidiLevel = (int)N(e, "BidiLevel"),
            IsSideways = A(e, "IsSideways").Equals("true", StringComparison.OrdinalIgnoreCase),
            UnicodeString = A(e, "UnicodeString"),
            Indices = A(e, "Indices"),
            StyleSimulations = Enum.Parse<StyleSimulations>(A(e, "StyleSimulations", "None"))
        };
        return glyphs.ToGlyphRun();
    }
    public Sheet Load(int index)
    {
        var part = pages[index];
        var page = Read(part);
        var paper = new Rect(0, 0, N(page, "Width"), N(page, "Height"));
        var sheet = new Sheet(paper, new DrawingGroup());
        var resources = new Dictionary<string, XElement>();
        var seen = new HashSet<string>();
        void Resources(XElement root)
        {
            foreach (var x in root.Descendants())
            {
                if (x.Name.LocalName == "ResourceDictionary" && x.Attribute("Source") is { } src)
                {
                    var key = Resolve(part, src.Value);
                    if (seen.Add(key)) Resources(Read(key));
                }
                if (x.Attributes().FirstOrDefault(a => a.Name.LocalName == "Key") is { } attr) resources[attr.Value] = x;
            }
        }
        Resources(page);
        XElement? Property(XElement e, string k)
        {
            var s = A(e, k);
            return s.StartsWith("{StaticResource ") ? resources[s[16..^1].Trim()] :
                Children(e, e.Name.LocalName + "." + k).FirstOrDefault()?.Elements().FirstOrDefault();
        }
        Geometry Shape(XElement e, string k)
        {
            var p = Property(e, k);
            if (p == null) return Geometry.Parse(A(e, k));
            if (p.Attribute("Figures") == null) throw new NotSupportedException(UI.Text("PathFigure"));
            var g = Geometry.Parse((A(p, "FillRule") == "NonZero" ? "F1 " : "") + A(p, "Figures")).Clone();
            if (p.Attribute("Transform") != null) g.Transform = new MatrixTransform(Matrix.Parse(A(p, "Transform")));
            return g;
        }
        Brush? Paint(XElement e, string k)
        {
            var b = Property(e, k);
            var color = b == null ? A(e, k) : A(b, "Color");
            if (color == "")
            {
                if (b != null) Warnings.Add(b.Name.LocalName);
                return null;
            }
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            if (b != null) brush.Opacity = N(b, "Opacity", 1);
            return brush;
        }
        void Image(DrawingGroup group, Geometry shape, XElement b)
        {
            // WPF defers decoding non-seekable ZIP streams, leaving the page unfreezable.
            using var input = Open(Resolve(part, A(b, "ImageSource")), seekable: true);
            var bitmap = BitmapFrame.Create(input, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var view = Rect.Parse(A(b, "Viewport"));
            var box = Rect.Parse(A(b, "Viewbox"));
            var sx = view.Width / box.Width;
            var sy = view.Height / box.Height;
            var layer = new DrawingGroup { ClipGeometry = shape };
            var image = new DrawingGroup { Opacity = N(b, "Opacity", 1), ClipGeometry = new RectangleGeometry(view) };
            if (b.Attribute("Transform") != null) image.Transform = new MatrixTransform(Matrix.Parse(A(b, "Transform")));
            image.Children.Add(new ImageDrawing(bitmap, new Rect(view.X - box.X * sx, view.Y - box.Y * sy, bitmap.Width * sx, bitmap.Height * sy)));
            layer.Children.Add(image);
            group.Children.Add(layer);
        }
        bool firstMark = true;
        void Visit(XElement e, DrawingGroup parent)
        {
            var type = e.Name.LocalName;
            if (type.Contains('.')) return;
            if (type is not ("Path" or "Canvas" or "Glyphs" or "FixedPage")) { Warnings.Add(type); return; }
            if (e.Attribute("OpacityMask") != null || Property(e, "OpacityMask") != null) Warnings.Add("OpacityMask");
            var group = new DrawingGroup { Opacity = N(e, "Opacity", 1) };
            if (group.Opacity == 0) return;
            var tr = Property(e, "RenderTransform");
            var m = tr == null ? A(e, "RenderTransform") : A(tr, "Matrix");
            if (m != "") group.Transform = new MatrixTransform(Matrix.Parse(m));
            if (e.Attribute("Clip") != null || Property(e, "Clip") != null) group.ClipGeometry = Shape(e, "Clip");
            if (type is "Canvas" or "FixedPage")
            {
                foreach (var child in e.Elements()) Visit(child, group);
            }
            else
            {
                var run = type == "Glyphs" ? ReadGlyphs(e, part) : null;
                var geo = run?.BuildGeometry() ?? Shape(e, "Data");
                bool first = firstMark;
                firstMark = false;
                var fill = Property(e, "Fill");
                if (fill?.Name.LocalName == "ImageBrush") Image(group, geo, fill);
                else
                {
                    var brush = Paint(e, "Fill");
                    Pen? pen = null;
                    if (Paint(e, "Stroke") is { } stroke)
                    {
                        pen = new Pen(stroke, N(e, "StrokeThickness", 1))
                        {
                            StartLineCap = Enum.Parse<PenLineCap>(A(e, "StrokeStartLineCap", "Flat")),
                            EndLineCap = Enum.Parse<PenLineCap>(A(e, "StrokeEndLineCap", "Flat")),
                            DashCap = Enum.Parse<PenLineCap>(A(e, "StrokeDashCap", "Flat")),
                            LineJoin = Enum.Parse<PenLineJoin>(A(e, "StrokeLineJoin", "Miter")),
                            MiterLimit = N(e, "StrokeMiterLimit", 10)
                        };
                        if (e.Attribute("StrokeDashArray") != null) pen.DashStyle = new DashStyle(DoubleCollection.Parse(A(e, "StrokeDashArray")), N(e, "StrokeDashOffset"));
                    }
                    // Only remove an unambiguous, untransformed white paper underlay.
                    if (first && pen == null && brush is SolidColorBrush solid && solid.Color == Colors.White
                        && solid.Opacity == 1 && e.Parent == page && group.Transform == null
                        && group.ClipGeometry == null && group.Opacity == 1 && geo.Bounds == paper
                        && Math.Abs(geo.GetArea() - paper.Width * paper.Height) < .01) return;
                    if (brush != null || pen != null)
                    {
                        var drawing = new GeometryDrawing(brush, pen, geo);
                        group.Children.Add(drawing);
                        var text = A(e, "UnicodeString");
                        if (run != null && text.Length > 0 && !run.IsSideways && run.BidiLevel == 0
                            && run.GlyphIndices.Count == text.Length && !text.Any(char.IsSurrogate)
                            && (run.ClusterMap == null || run.ClusterMap.Select((v, i) => v == i).All(v => v)))
                            sheet.TextRuns[drawing] = (run, text);
                    }
                }
            }
            if (group.Children.Count > 0) parent.Children.Add(group);
        }
        Visit(page, sheet.Art);
        sheet.Art.Freeze();
        return sheet;
    }
}
