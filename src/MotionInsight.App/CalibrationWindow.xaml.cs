using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using HelixToolkit.Wpf;

namespace MotionInsight.App;

public partial class CalibrationWindow : Window
{
    private readonly string _root;
    private readonly JsonElement _data;
    private readonly List<Visual3D> _scene = new();
    private readonly List<Mark> _marks = new();
    private bool _updating;
    private sealed record Mark(double X, double Y, double Dx, double Dy)
    {
        public double Magnitude => Math.Sqrt(Dx * Dx + Dy * Dy);
        public override string ToString() => $"X {X:F1}, Y {Y:F1} mm | {Magnitude:F1} µm";
    }

    public CalibrationWindow()
    {
        InitializeComponent();
        _root = FindRoot();
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(OutputFolder, "visual_calibration_results.json")));
        _data = document.RootElement.Clone();
        SeedBox.ItemsSource = new[] { 11, 22, 33 };
        BudgetBox.ItemsSource = new[] { 16, 25, 36, 49, 64, 81, 100 };
        ScenarioBox.SelectedIndex = 1;
        SeedBox.SelectedIndex = 0;
        BudgetBox.SelectedItem = 49;
        StrategyBox.SelectedIndex = 1;
        foreach (var box in new[] { ScenarioBox, SeedBox, BudgetBox, StrategyBox })
            box.SelectionChanged += (_, _) => RefreshCase();
        PointBox.SelectionChanged += (_, _) => { if (!_updating) RefreshPoint(); };
        RefreshCase();
    }

    private string OutputFolder => Path.Combine(_root, "src", "MotionInsight.AI", "visual_calibration_output");
    private string Scenario => ((ComboBoxItem)ScenarioBox.SelectedItem).Content.ToString()!;
    private int Seed => (int)SeedBox.SelectedItem;
    private int Budget => (int)BudgetBox.SelectedItem;
    private bool Adaptive => StrategyBox.SelectedIndex == 1;

    private static string FindRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "src", "MotionInsight.AI", "visual_calibration_output", "visual_calibration_results.json")))
                return dir.FullName;
        throw new FileNotFoundException("Run visual_calibration.py before opening the calibration workspace.");
    }

    private bool Matches(JsonElement row) => row.GetProperty("scenario").GetString() == Scenario
        && row.GetProperty("seed").GetInt32() == Seed && row.GetProperty("points").GetInt32() == Budget;
    private JsonElement Result(string method) => _data.GetProperty("results").EnumerateArray()
        .Single(row => Matches(row) && row.GetProperty("method").GetString() == method);
    private static double Value(JsonElement row, string key) => row.GetProperty(key).GetDouble();

    private void RefreshCase()
    {
        if (_updating) return;
        _updating = true;
        try
        {
            var data = _data.GetProperty("measurements").EnumerateArray().Single(Matches);
            string prefix = Adaptive ? "adaptive" : "uniform";
            var xy = data.GetProperty(prefix + "_xy_mm").EnumerateArray().ToArray();
            var offsets = data.GetProperty(prefix + "_offsets_um").EnumerateArray().ToArray();
            _marks.Clear();
            for (int i = 0; i < xy.Length; i++)
                _marks.Add(new Mark(xy[i][0].GetDouble(), xy[i][1].GetDouble(), offsets[i][0].GetDouble(), offsets[i][1].GetDouble()));
            PointBox.ItemsSource = _marks.ToArray();
            PointBox.SelectedIndex = _marks.IndexOf(_marks.OrderByDescending(p => p.Magnitude).First());
            var rbf = Result("RBF"); var gp = Result("Adaptive GP");
            double r = Value(rbf, "rms_um"), a = Value(gp, "rms_um");
            RbfText.Text = $"{r:F3} µm";
            AdaptiveText.Text = $"{a:F3} µm";
            double delta = (r - a) / r * 100;
            ComparisonText.Text = delta >= 0 ? $"Adaptive GP has {delta:F1}% lower RMS in this case." : $"RBF has lower RMS; Adaptive GP is {Math.Abs(delta):F1}% higher in this case.";
            OtherMetricsText.Text = $"Linear RMS: {Value(Result("Linear"), "rms_um"):F3} µm | Uniform GP: {Value(Result("Uniform GP"), "rms_um"):F3} µm\n" +
                $"P95 residual: RBF {Value(rbf, "p95_um"):F3} µm | Adaptive GP {Value(gp, "p95_um"):F3} µm\n" +
                "Target: RMS ≤ 1 µm (illustrative, not a hardware specification).";
            StatusText.Text = $"Loaded benchmark | {Scenario}, seed {Seed}, {Budget} measurements | 1,500 independent validation points per case";
        }
        finally { _updating = false; }
        RefreshPoint();
    }

    private void RefreshPoint()
    {
        CameraImage.Source = MaskImage.Source = OverlayImage.Source = null;
        InspectionStatus.Text = "Click Inspect mark to replay the exact synthetic acquisition.";
        if (PointBox.SelectedItem is Mark p)
            SelectedText.Text = $"Nominal XY: ({p.X:F2}, {p.Y:F2}) mm\nMeasured offset: ΔX {p.Dx:F3} µm | ΔY {p.Dy:F3} µm | |e| {p.Magnitude:F3} µm";
        RenderPlate();
    }

    private void AddVisual(Visual3D visual) { PlateViewport.Children.Add(visual); _scene.Add(visual); }
    private void AddLines(Point3DCollection points, string color, double thickness)
    {
        if (points.Count > 0)
            AddVisual(new LinesVisual3D { Points = points, Color = (Color)ColorConverter.ConvertFromString(color), Thickness = thickness });
    }
    private static void Segment(Point3DCollection points, double x1, double y1, double x2, double y2, double z = 0.2)
    { points.Add(new Point3D(x1, y1, z)); points.Add(new Point3D(x2, y2, z)); }

    private void RenderPlate()
    {
        foreach (var visual in _scene) PlateViewport.Children.Remove(visual);
        _scene.Clear();
        var mesh = new MeshGeometry3D
        {
            Positions = new Point3DCollection { new(-50,-50,0), new(50,-50,0), new(50,50,0), new(-50,50,0) },
            TriangleIndices = new Int32Collection { 0,1,2,0,2,3 }
        };
        var material = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(75, 85, 99)));
        AddVisual(new ModelVisual3D { Content = new GeometryModel3D(mesh, material) { BackMaterial = material } });
        var grid = new Point3DCollection();
        for (int i = -50; i <= 50; i += 10) { Segment(grid, i,-50,i,50,0.05); Segment(grid,-50,i,50,i,0.05); }
        AddLines(grid, "#64748B", 0.7);
        var bins = new[] { new Point3DCollection(), new Point3DCollection(), new Point3DCollection() };
        var vectors = new Point3DCollection();
        foreach (var p in _marks)
        {
            var points = bins[p.Magnitude <= 10 ? 0 : p.Magnitude <= 25 ? 1 : 2];
            Segment(points, p.X-0.85,p.Y,p.X+0.85,p.Y);
            Segment(points, p.X,p.Y-0.85,p.X,p.Y+0.85);
            // 1 µm = .001 mm, with 100x exaggeration for visual inspection.
            Segment(vectors, p.X,p.Y,p.X+p.Dx*0.1,p.Y+p.Dy*0.1,0.35);
        }
        AddLines(vectors, "#CBD5E1", 1.2);
        AddLines(bins[0], "#38BDF8", 3); AddLines(bins[1], "#FBBF24", 3); AddLines(bins[2], "#F87171", 3);
        if (PointBox.SelectedItem is Mark s)
        {
            var square = new Point3DCollection();
            Segment(square,s.X-2,s.Y-2,s.X+2,s.Y-2,0.5); Segment(square,s.X+2,s.Y-2,s.X+2,s.Y+2,0.5);
            Segment(square,s.X+2,s.Y+2,s.X-2,s.Y+2,0.5); Segment(square,s.X-2,s.Y+2,s.X-2,s.Y-2,0.5);
            AddLines(square,"#FFFFFF",2.5);
        }
    }

    private async void Inspect_Click(object sender, RoutedEventArgs e)
    {
        if (PointBox.SelectedItem is not Mark mark) return;
        Selectors.IsEnabled = false;
        InspectionStatus.Text = "Replaying camera acquisition...";
        CameraImage.Source = MaskImage.Source = OverlayImage.Source = null;
        try
        {
            var info = new ProcessStartInfo
            {
                FileName = Path.Combine(_root, ".venv", "Scripts", "python.exe"),
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
            };
            foreach (string arg in new[] { Path.Combine(_root,"src","MotionInsight.AI","inspect_calibration_mark.py"), Scenario,
                Seed.ToString(CultureInfo.InvariantCulture), mark.X.ToString("R", CultureInfo.InvariantCulture), mark.Y.ToString("R", CultureInfo.InvariantCulture) })
                info.ArgumentList.Add(arg);
            using var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start Python.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { if (!process.HasExited) process.Kill(entireProcessTree: true); throw new TimeoutException("Camera replay timed out."); }
            if (process.ExitCode != 0) throw new InvalidOperationException(await stderr);
            using var result = JsonDocument.Parse(await stdout);
            var offset = result.RootElement.GetProperty("offset_um");
            double dx = offset[0].GetDouble() - mark.Dx, dy = offset[1].GetDouble() - mark.Dy;
            double difference = Math.Sqrt(dx*dx+dy*dy);
            if (!double.IsFinite(difference) || difference > 0.01) throw new InvalidOperationException("Replayed measurement does not match stored benchmark. Re-run visual_calibration.py.");
            var folder = Path.Combine(OutputFolder, "inspection");
            CameraImage.Source = LoadImage(Path.Combine(folder,"camera.png"));
            MaskImage.Source = LoadImage(Path.Combine(folder,"mask.png"));
            OverlayImage.Source = LoadImage(Path.Combine(folder,"overlay.png"));
            InspectionStatus.Text = $"Replay verified | Difference from benchmark: {difference:F6} µm | 2 µm/pixel";
        }
        catch (Exception ex) { InspectionStatus.Text = "Inspection failed: " + ex.Message; }
        finally { Selectors.IsEnabled = true; }
    }

    private static BitmapImage LoadImage(string path)
    {
        using var stream = File.OpenRead(path);
        var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream; image.EndInit(); image.Freeze(); return image;
    }
}
