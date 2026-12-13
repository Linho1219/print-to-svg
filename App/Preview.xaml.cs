using PrintToSvg;
using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Text.Json;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using System.Diagnostics;

record Options(int Mode = 1, double Margin = 0, bool White = false, bool Outline = true);
partial class Preview : Window
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern int GetCurrentPackageFamilyName(ref int length, StringBuilder family);
    static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static readonly string Config = Path.Combine(Local, "PrintToSvg", "settings.json");
    static void Report(Exception error, string stage)
    {
        var message = UI.Text("Error", stage, error.Message);
        try
        {
            int length = 256;
            var family = new StringBuilder(length);
            var root = GetCurrentPackageFamilyName(ref length, family) == 0
                ? Path.Combine(Local, "Packages", family.ToString(), "LocalState")
                : Path.GetDirectoryName(Config)!;
            var folder = Directory.CreateDirectory(Path.Combine(root, "Logs"));
            var log = Path.Combine(folder.FullName, $"error-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Environment.ProcessId}.log");
            File.WriteAllText(log, $"{DateTimeOffset.Now:O} {stage}\n{error}");
            message += "\n\n" + UI.Text("Log") + "\n" + log;
        }
        catch (Exception logError) { message += "\n" + UI.Text("LogError", logError.Message); }
        MessageBox.Show(message, "Print to SVG", MessageBoxButton.OK, MessageBoxImage.Error);
    }
    [STAThread]
    public static int Main(string[] args)
    {
#pragma warning disable WPF0001
        var app = new Application { ThemeMode = ThemeMode.System };
#pragma warning restore WPF0001
        try
        {
            if (args.FirstOrDefault() is "--test" or "--check")
                return Tests.Run(args.Skip(1).FirstOrDefault(), args[0] == "--check");
            string? file = args.FirstOrDefault(File.Exists);
            bool job = false;
            int length = 256;
            var family = new StringBuilder(length);
            if (file == null && GetCurrentPackageFamilyName(ref length, family) == 0)
            {
                var inbox = Path.Combine(Local, "Packages", family.ToString(), "LocalState");
                if (Directory.Exists(inbox))
                    foreach (var path in Directory.EnumerateFiles(inbox, "*.oxps"))
                    {
                        try { File.Move(path, path + ".active"); }
                        catch (IOException) { continue; }
                        file = path + ".active"; job = true; break;
                    }
            }
            if (file == null)
            {
                var open = new OpenFileDialog { Filter = "XPS / OpenXPS|*.xps;*.oxps;*.active" };
                if (open.ShowDialog() != true) return 0;
                file = open.FileName;
            }
            using (var doc = new Document(file)) app.Run(new Preview(doc));
            if (job) File.Delete(file);
            return 0;
        }
        catch (Exception ex)
        {
            if (args.FirstOrDefault() is "--test" or "--check")
            {
                Console.Error.WriteLine(ex);
                return 1;
            }
            Report(ex, UI.Text("OpenError"));
            return 1;
        }
    }
    readonly Document doc;
    readonly Surface view = new();
    readonly Rect[] selections;
    readonly int[] rotations;
    Sheet sourcePage = null!;
    readonly DispatcherTimer toastTimer = new() { Interval = TimeSpan.FromSeconds(2.6) };
    int index;
    double MarginValue => double.TryParse(PaddingMm.Text, out var n) && double.IsFinite(n) && n >= 0 ? n : 0;
    internal Preview(Document source)
    {
        InitializeComponent();
        doc = source;
        selections = Enumerable.Repeat(Rect.Empty, doc.Count).ToArray();
        rotations = new int[doc.Count];
        Host.Children.Add(view);
        Options options = new();
        try { options = JsonSerializer.Deserialize<Options>(File.ReadAllText(Config)) ?? options; } catch (IOException) { } catch (JsonException) { }
        Mode.SelectedIndex = Math.Clamp(options.Mode, 0, 2);
        White.IsChecked = options.White;
        Outline.IsChecked = options.Outline;
        toastTimer.Tick += (_, _) => { toastTimer.Stop(); Toast.Visibility = Visibility.Collapsed; };
        Closed += (_, _) => toastTimer.Stop();
        PaddingMm.Text = options.Margin.ToString();
        Mode.SelectionChanged += (_, _) => Refresh();
        PaddingMm.TextChanged += (_, _) => Refresh();
        White.Click += (_, _) => Refresh();
        view.Changed = Refresh;
        view.Selected = r => { selections[index] = r; Mode.SelectedIndex = 2; Refresh(); };
        PreviewKeyDown += (_, e) =>
        {
            if (view.IsMouseCaptured) { e.Handled = view.Nudge(e.Key); return; }
            if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) Save(this, e);
            else if (Keyboard.Modifiers == ModifierKeys.None && !Scope.IsDropDownOpen && !Mode.IsDropDownOpen
                     && e.Key is Key.PageUp or Key.PageDown)
            {
                var target = index + (e.Key == Key.PageUp ? -1 : 1);
                if (target >= 0 && target < doc.Count) Navigate(target);
            }
            else return;
            e.Handled = true;
        };
        ShowPage(0);
    }
    void ShowPage(int i)
    {
        sourcePage = doc.Load(i);
        index = i;
        view.Page = sourcePage.Rotate(rotations[i]);
        Back.IsEnabled = i > 0;
        Next.IsEnabled = i + 1 < doc.Count;
        Number.Text = UI.Text("Page", i + 1, doc.Count);
        view.Fit();
    }
    void Refresh()
    {
        if (view.Page == null) return;
        var r = view.Page.Crop(Mode.SelectedIndex, selections[index], MarginValue);
        view.Crop = r;
        view.White = White.IsChecked == true;
        view.InvalidateVisual();
        PaddingMm.IsEnabled = Mode.SelectedIndex != 0;
        SizeLabel.Text = $"{r.Width * 25.4 / 96:0.##} × {r.Height * 25.4 / 96:0.##} mm";
        Zoom.Text = $"{view.Scale:P0}";
        Warning.Text = doc.Warnings.Count == 0 ? "" : UI.Text("Warning", string.Join(", ", doc.Warnings));
    }
    void Navigate(int i) { try { ShowPage(i); } catch (Exception e) { Report(e, UI.Text("PreviewError", i + 1, doc.Count)); } }
    void Previous(object s, RoutedEventArgs e) => Navigate(index - 1);
    void Forward(object s, RoutedEventArgs e) => Navigate(index + 1);
    void Larger(object s, RoutedEventArgs e) => view.ZoomAt(1.25);
    void Smaller(object s, RoutedEventArgs e) => view.ZoomAt(.8);
    void Fit(object s, RoutedEventArgs e) => view.Fit();
    void RotateCounterclockwise(object s, RoutedEventArgs e) => RotatePage(-1);
    void RotateClockwise(object s, RoutedEventArgs e) => RotatePage(1);
    void RotatePage(int turns)
    {
        if (!selections[index].IsEmpty)
        {
            var transform = new MatrixTransform(Sheet.QuarterTurn(view.Page!.Paper, turns));
            selections[index] = transform.TransformBounds(selections[index]);
        }
        rotations[index] = (rotations[index] + turns) & 3;
        view.Page = sourcePage.Rotate(rotations[index]);
        view.Fit();
    }
    void Save(object s, RoutedEventArgs e)
    {
        string stage = UI.Text("PrepareError");
        try
        {
            bool all = Scope.SelectedIndex == 1 && doc.Count > 1;
            var dialog = new SaveFileDialog { Filter = "SVG|*.svg", FileName = UI.Text("Untitled"), OverwritePrompt = !all, Title = all ? UI.Text("Batch") : UI.Text("Export") };
            if (dialog.ShowDialog(this) != true) return;
            var prefix = Path.ChangeExtension(dialog.FileName, null);
            var files = all ? Enumerable.Range(0, doc.Count).ToDictionary(i => i, i => $"{prefix}-{i + 1:D2}.svg") :
                new Dictionary<int, string> { { index, dialog.FileName } };
            if (all && files.Values.Any(File.Exists)) throw new IOException(UI.Text("Conflict"));
            foreach (var (i, path) in files)
            {
                stage = UI.Text("ExportError", i + 1, doc.Count);
                var sheet = i == index ? view.Page! : doc.Load(i).Rotate(rotations[i]);
                var svg = Svg.Render(sheet, sheet.Crop(Mode.SelectedIndex, selections[i], MarginValue), White.IsChecked == true, Outline.IsChecked == true);
                using var output = new FileStream(path, all ? FileMode.CreateNew : FileMode.Create, FileAccess.Write);
                svg.Save(output);
            }
            stage = UI.Text("SaveError");
            Directory.CreateDirectory(Path.GetDirectoryName(Config)!);
            File.WriteAllText(Config, JsonSerializer.Serialize(new Options(Mode.SelectedIndex, MarginValue, White.IsChecked == true, Outline.IsChecked == true)));
            Refresh();
            toastTimer.Stop();
            ToastMessage.Text = files.Count == 1 ? UI.Text("SavedOne") : UI.Text("SavedMany", files.Count);
            Toast.Visibility = Visibility.Visible;
            toastTimer.Start();
        }
        catch (Exception ex) { Report(ex, stage); }
    }
}

sealed class Surface : FrameworkElement
{
    [DllImport("user32.dll")]
    static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out System.Drawing.Point p);
    public bool Nudge(Key key)
    {
        if (!IsMouseCaptured || !GetCursorPos(out var p)) return false;
        switch (key)
        {
            case Key.Left: p.X--; break;
            case Key.Right: p.X++; break;
            case Key.Up: p.Y--; break;
            case Key.Down: p.Y++; break;
            default: return false;
        }
        return SetCursorPos(p.X, p.Y);
    }
    static DrawingBrush MakeCheckerboard()
    {
        var tiles = new DrawingGroup();
        using (var dc = tiles.Open())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 20, 20));
            var gray = new SolidColorBrush(Color.FromRgb(226, 226, 226));
            dc.DrawRectangle(gray, null, new Rect(0, 0, 10, 10));
            dc.DrawRectangle(gray, null, new Rect(10, 10, 10, 10));
        }
        var brush = new DrawingBrush(tiles)
        {
            TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, 20, 20)
        };
        brush.Freeze();
        return brush;
    }
    static readonly DrawingBrush Checkerboard = MakeCheckerboard();
    readonly Stopwatch animation = new();
    double fromScale, targetScale;
    Point anchor;
    public Sheet? Page;
    public Rect Crop;
    public bool White;
    public double Scale = 1;
    public Action Changed = () => { };
    public Action<Rect> Selected = _ => { };
    Point origin, start, last;
    bool selecting;
    Point Center => new(ActualWidth / 2, ActualHeight / 2);
    public Surface()
    {
        SizeChanged += (_, _) => Fit();
        Cursor = Cursors.Cross;
        Unloaded += (_, _) => StopZoom();
        MouseWheel += (_, e) =>
        {
            if (IsMouseCaptured) return;
            var factor = Math.Pow(1.2, e.Delta / 120d);
            anchor = e.GetPosition(this);
            if (!SystemParameters.ClientAreaAnimation) { ZoomAt(factor, anchor); return; }
            fromScale = Scale;
            targetScale = Math.Clamp((animation.IsRunning ? targetScale : Scale) * factor, .001, 100);
            if (!animation.IsRunning) CompositionTarget.Rendering += Animate;
            animation.Restart();
        };
        MouseDown += (_, e) =>
        {
            StopZoom();
            selecting = e.ChangedButton == MouseButton.Left;
            start = last = e.GetPosition(this);
            CaptureMouse();
        };
        MouseMove += (_, e) =>
        {
            if (!IsMouseCaptured || Page == null) return;
            var p = e.GetPosition(this);
            if (selecting)
            {
                var box = new Rect(new Point((start.X - origin.X) / Scale, (start.Y - origin.Y) / Scale), new Point((p.X - origin.X) / Scale, (p.Y - origin.Y) / Scale));
                box.Intersect(Page.Paper);
                if (box.Width > 0 && box.Height > 0) Selected(box);
            }
            else { origin += p - last; InvalidateVisual(); }
            last = p;
        };
        MouseUp += (_, _) => ReleaseMouseCapture();
    }
    public void Fit()
    {
        StopZoom();
        if (Page == null) return;
        Scale = Math.Max(.001, Math.Min((ActualWidth - 50) / Page.Paper.Width, (ActualHeight - 50) / Page.Paper.Height));
        origin = Center - new Vector(Page.Paper.Width, Page.Paper.Height) * Scale / 2;
        Changed();
    }
    public void ZoomAt(double factor, Point? center = null)
    {
        StopZoom();
        var p = center ?? Center;
        ApplyZoom(Math.Clamp(Scale * factor, .001, 100), p);
    }
    void Animate(object? sender, EventArgs e)
    {
        var t = Math.Min(1, animation.Elapsed.TotalMilliseconds / 150);
        ApplyZoom(targetScale + (fromScale - targetScale) * Math.Pow(1 - t, 3), anchor);
        if (t >= 1) StopZoom();
    }
    void StopZoom()
    {
        if (!animation.IsRunning) return;
        CompositionTarget.Rendering -= Animate;
        animation.Reset();
    }
    void ApplyZoom(double scale, Point p)
    {
        origin = p + (origin - p) * (scale / Scale);
        Scale = scale;
        Changed();
    }
    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (Page == null) return;
        dc.DrawRectangle(White ? Brushes.White : Checkerboard, null,
            new Rect(origin.X, origin.Y, Page.Paper.Width * Scale, Page.Paper.Height * Scale));
        dc.PushTransform(new MatrixTransform(Scale, 0, 0, Scale, origin.X, origin.Y));
        dc.PushClip(new RectangleGeometry(Page.Paper));
        dc.DrawDrawing(Page.Art);
        if (Crop != Page.Paper)
        {
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(105, 60, 60, 60)), null,
                new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(Page.Paper), new RectangleGeometry(Crop)));
            dc.DrawRectangle(null, new Pen(Brushes.DodgerBlue, 2 / Scale), Crop);
        }
        dc.Pop(); dc.Pop();
    }
}
