using PrintToSvg;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Xml.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static class Tests
{
    static void CheckPrintTicketRotation()
    {
        var file = Path.GetTempFileName();
        try
        {
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Update))
            {
                void Add(string name, string xml)
                {
                    using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                    writer.Write(xml);
                }
                string Ticket(string orientation) =>
                    $"""
                    <f:PrintTicket xmlns:f="http://schemas.microsoft.com/windows/2003/08/printing/printschemaframework"
                                   xmlns:k="http://schemas.microsoft.com/windows/2003/08/printing/printschemakeywords">
                      <f:Feature name="k:PageOrientation"><f:Option name="k:{orientation}"/></f:Feature>
                    </f:PrintTicket>
                    """;
                string Relationship(string target) =>
                    $"""
                    <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                      <Relationship Id="ticket" Type="http://schemas.openxps.org/oxps/v1.0/printticket" Target="{target}"/>
                    </Relationships>
                    """;
                Add("job.fdseq", "<FixedDocumentSequence><DocumentReference Source='doc.fdoc'/></FixedDocumentSequence>");
                Add("_rels/job.fdseq.rels", Relationship("job.xml"));
                Add("job.xml", Ticket("Landscape"));
                Add("doc.fdoc", """
                    <FixedDocument><PageContent Source="1.fpage"/><PageContent Source="2.fpage"/>
                    <PageContent Source="3.fpage"/><PageContent Source="4.fpage"/></FixedDocument>
                    """);
                const string portrait = "<FixedPage Width='96' Height='192'/>";
                Add("1.fpage", portrait);
                Add("2.fpage", portrait);
                Add("3.fpage", "<FixedPage Width='192' Height='96'/>");
                Add("4.fpage", portrait);
                Add("_rels/2.fpage.rels", Relationship("portrait.xml"));
                Add("_rels/4.fpage.rels", Relationship("reverse.xml"));
                Add("portrait.xml", Ticket("Portrait"));
                Add("reverse.xml", Ticket("ReverseLandscape"));
            }
            using var doc = new Document(file);
            if (doc.Load(0).Art.Transform?.Value != new Matrix(0, 1, -1, 0, 192, 0) ||
                doc.Load(1).Paper.Width != 96 ||
                doc.Load(2).Art.Transform?.Value.IsIdentity == false ||
                doc.Load(3).Art.Transform?.Value != new Matrix(0, -1, 1, 0, 0, 96))
                throw new Exception("PrintTicket orientation or page override");
        }
        finally { File.Delete(file); }
    }

    public static int Run(string? sample, bool checkOnly = false)
    {
        // Multiple isolated preview windows share one dispatcher during tests.
        Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        if (sample != null)
        {
            using var real = new Document(sample);
            int editable = 0;
            for (int i = 0; i < real.Count; i++)
            {
                try
                {
                    var sheet = real.Load(i);
                    var svg = Svg.Render(sheet, sheet.Crop(1, Rect.Empty, 0), false);
                    if (checkOnly)
                    {
                        svg.Save(Stream.Null);
                        var mixed = Svg.Render(sheet, sheet.Paper, false, false);
                        editable += mixed.Descendants(mixed.Name.Namespace + "text").Count();
                        mixed.Save(Stream.Null);
                    }
                    else svg.Save($"{sample}.{i + 1}.svg");
                }
                catch (Exception ex) { throw new InvalidDataException(UI.Text("ConversionError", i + 1, real.Count), ex); }
            }
            Console.WriteLine($"Converted {real.Count} pages. Editable runs: {editable}. Unsupported: {string.Join(", ",real.Warnings)}");
        }
        var file = Path.GetTempFileName();
        try
        {
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Update))
            {
                void Add(string name, string data)
                {
                    using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                    writer.Write(data);
                }
                Add("A.fdseq", "<FixedDocumentSequence><DocumentReference Source='/D/doc.fdoc'/></FixedDocumentSequence>");
                Add("D/doc.fdoc", "<FixedDocument><PageContent Source='1.fpage'/><PageContent Source='2.fpage'/></FixedDocument>");
                Add("D/1.fpage", "<FixedPage Width='192' Height='96'><Path Data='M0,0 L192,0 192,96 0,96 Z' Fill='#FFFFFF'/><Canvas RenderTransform='1,0,0,1,5,0'><Path Stroke='#FF0000' StrokeThickness='2' Data='M10,10 L50,10 50,50 10,50 Z'/></Canvas></FixedPage>");
                Add("D/2.fpage/[0].piece", "<FixedPage Width='192' Height='96'><Glyphs FontUri='/arial.ttf' FontRenderingEmSize='16' OriginX='10' OriginY='40' Fill='#000000' UnicodeString='Test'/>");
                Add("D/2.fpage/[1].last.piece", """
                    <Glyphs FontUri='/second.ttf' FontRenderingEmSize='14' OriginX='10' OriginY='65' Fill='#000000' UnicodeString='Two'/>
                    <Path Data='M0,0 L8,0 8,8 0,8 Z'><Path.Fill>
                      <ImageBrush ImageSource='/pixel.png' Viewport='0,0,8,8' Viewbox='0,0,1,1'/>
                    </Path.Fill></Path></FixedPage>
                    """);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1, 1, 96, 96,
                    PixelFormats.Bgra32, null, new byte[] { 0, 0, 255, 255 }, 4)));
                using (var image = zip.CreateEntry("pixel.png").Open()) png.Save(image);
                zip.CreateEntryFromFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf"), "second.ttf");
                zip.CreateEntryFromFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf"), "arial.ttf");
            }
            using var doc = new Document(file);
            var page = doc.Load(0);
            if (doc.Count != 2 || page.Crop(1, Rect.Empty, 0) != new Rect(14, 9, 42, 42)) throw new Exception(page.Art.Bounds.ToString());
            var svg = Svg.Render(page, page.Paper, true);
            if ((string?)svg.Attribute("width") != "50.8mm" || !svg.ToString().Contains("matrix(")) throw new Exception(svg.ToString());
            var second = doc.Load(1);
            var content = Svg.Render(second, second.Paper, false).ToString();
            if (second.Art.Bounds.IsEmpty || !content.Contains("<path")) throw new Exception("glyph");
            if (!second.Art.IsFrozen || !content.Contains("data:image/png;base64,")) throw new Exception("PNG decoding");
            var editableSvg = Svg.Render(second, second.Paper, false, false);
            var text = editableSvg.Descendants(editableSvg.Name.Namespace + "text").First();
            if (text.Value != "Test" || text.Attribute("font-family") == null || content.Contains("<text")) throw new Exception("text mode");
            var clockwise = page.Rotate(1);
            var counterclockwise = page.Rotate(-1);
            if (clockwise.Paper != new Rect(0, 0, 96, 192) ||
                clockwise.Crop(1, Rect.Empty, 0) != new Rect(45, 14, 42, 42) ||
                counterclockwise.Crop(1, Rect.Empty, 0) != new Rect(9, 136, 42, 42) ||
                page.Rotate(4) != page)
                throw new Exception("Page rotation or rotated crop bounds");
            var rotatedTextPage = second.Rotate(1);
            var rotatedSvg = Svg.Render(rotatedTextPage, rotatedTextPage.Paper, false, false);
            if ((string?)rotatedSvg.Attribute("viewBox") != "0 0 96 192" ||
                (string?)rotatedSvg.Attribute("width") != "25.4mm" ||
                !rotatedSvg.Descendants(rotatedSvg.Name.Namespace + "text").Any() ||
                !rotatedSvg.Descendants(rotatedSvg.Name.Namespace + "image").Any())
                throw new Exception("Rotated SVG export");
            var original = CultureInfo.CurrentUICulture;
            try
            {
                foreach (var (culture, expected) in new[] { ("en-US", "Page 1 of 2"), ("zh-CN", "页面 1 / 2"), ("fr-FR", "Page 1 of 2") })
                {
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                    var localized = new Preview(doc);
                    if (localized.Number.Text != expected ||
                        localized.Outline.Content as string != (culture == "zh-CN" ? "文字转为路径" : "Convert text to paths"))
                        throw new Exception($"Preview localization failed for {culture}");
                    localized.Close();
                }
            }
            finally { CultureInfo.CurrentUICulture = original; }
            if (Environment.GetEnvironmentVariable("PRINT_TO_SVG_TEST_LANGUAGE") is { } language)
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            var window = new Preview(doc);
            window.Measure(new Size(1100, 740));
            window.Arrange(new Rect(0, 0, 1100, 740));
            if (window.Export.Style == null || window.Export.Style != window.TryFindResource("AccentButtonStyle"))
                throw new Exception("Fluent accent style unavailable");
            window.Mode.SelectedIndex = 0;
            var originalSize = window.SizeLabel.Text;
            window.RotateClockwiseButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            var rotatedSize = window.SizeLabel.Text;
            window.Next.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            if (rotatedSize == originalSize || window.SizeLabel.Text != originalSize)
                throw new Exception("Rotation must apply to the current page only");
            window.Back.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            if (window.SizeLabel.Text != rotatedSize) throw new Exception("Rotation lost after changing pages");
            window.RotateCounterclockwiseButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            if (window.SizeLabel.Text != originalSize) throw new Exception("Reverse rotation");
            if (Environment.GetEnvironmentVariable("PRINT_TO_SVG_TEST_PREVIEW") is { } previewPath)
            {
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.ShowActivated = false;
                window.ShowInTaskbar = false;
                window.Left = -30000;
                window.Show();
                window.UpdateLayout();
                // The desktop backdrop is absent when rendering offscreen.
                window.Background = window.Number.Foreground is SolidColorBrush fg && fg.Color.R > 128
                    ? new SolidColorBrush(Color.FromRgb(32, 32, 32)) : Brushes.WhiteSmoke;
                void PageKey(System.Windows.Input.Key key)
                {
                    var input = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                        PresentationSource.FromVisual(window), Environment.TickCount, key)
                    { RoutedEvent = UIElement.PreviewKeyDownEvent };
                    window.RaiseEvent(input);
                }
                PageKey(System.Windows.Input.Key.PageDown);
                if (window.Next.IsEnabled || !window.Back.IsEnabled) throw new Exception("Page Down");
                PageKey(System.Windows.Input.Key.PageUp);
                if (!window.Next.IsEnabled || window.Back.IsEnabled) throw new Exception("Page Up");
                var image = new RenderTargetBitmap(1100, 740, 96, 96, PixelFormats.Pbgra32);
                image.Render(window);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using var output = File.Create(previewPath);
                encoder.Save(output);
            }
            window.Close();
            CheckPrintTicketRotation();
            return 0;
        }
        finally { File.Delete(file); }
    }
}
