using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ScottPlot.WPF;

namespace MotionInsight.App;

public partial class CalibrationWindow
{
    private void OpenOptimizer_Click(object sender, RoutedEventArgs e)
    {
        string scenario = Scenario;
        int seed = Seed;
        var foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249));
        var muted = new SolidColorBrush(Color.FromRgb(148, 163, 184));
        var panel = new StackPanel { Margin = new Thickness(20) };
        void Text(string value, double size = 14, Brush? brush = null)
        {
            panel.Children.Add(new TextBlock { Text = value, FontSize = size,
                Foreground = brush ?? foreground, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10) });
        }
        Text("Progressive calibration optimization", 26);
        Text($"{scenario} | Seed {seed} | Fresh synthetic acquisitions | No hardware connected", 13, muted);
        Text("Each method starts with 16 marks. Set a maximum fitting budget and a measured RMS target. Each checkpoint acquires 24 verification marks, counted separately. Verification marks are not used to fit the correction model.", 13, muted);
        var controls = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
        var target = new TextBox { Text = "1.0", Width = 75, Margin = new Thickness(8, 0, 18, 0), VerticalContentAlignment = VerticalAlignment.Center };
        var budget = new ComboBox { ItemsSource = new[] { 16, 25, 36, 49, 64, 81, 100 }, SelectedItem = 100,
            Width = 90, Margin = new Thickness(8, 0, 18, 0) };
        var run = new Button { Content = "Run comparison", Padding = new Thickness(18, 8, 18, 8), Background = new SolidColorBrush(Color.FromRgb(56, 189, 248)) };
        controls.Children.Add(new TextBlock { Text = "Target RMS (µm)", Foreground = foreground, VerticalAlignment = VerticalAlignment.Center });
        controls.Children.Add(target);
        controls.Children.Add(new TextBlock { Text = "Max. fitting marks", Foreground = foreground, VerticalAlignment = VerticalAlignment.Center });
        controls.Children.Add(budget); controls.Children.Add(run); panel.Children.Add(controls);
        var status = new TextBlock { Foreground = muted, Text = "Ready.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,0,0,10) };
        panel.Children.Add(status);
        var plot = new WpfPlot { Height = 290, Visibility = Visibility.Collapsed, Margin = new Thickness(0,0,0,12) };
        panel.Children.Add(plot);
        var results = new StackPanel(); panel.Children.Add(results);
        Text("Stopping is based on camera verification only. The separate 1,500-point noiseless simulator audit is performed after stopping, never used to choose points or stop. Verification is a noisy estimate, not a guarantee. Counts exclude physical travel, computation and setup time; they are not measured cycle times or hardware specifications.", 12, muted);
        var window = new Window { Owner = this, Title = "MotionInsight | Calibration optimizer", Width = 1120, Height = 780,
            MinWidth = 780, MinHeight = 500, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.FromRgb(15,23,42)),
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
        bool busy = false;
        window.Closing += (_, args) => { if (busy) args.Cancel = true; };
        run.Click += async (_, _) =>
        {
            if (!double.TryParse(target.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double tolerance)
                || !double.IsFinite(tolerance) || tolerance <= 0)
            { status.Text = "Enter a positive finite RMS target."; return; }
            int max = (int)budget.SelectedItem;
            busy = true; controls.IsEnabled = false;
            plot.Visibility = Visibility.Collapsed; results.Children.Clear();
            status.Text = "Acquiring virtual marks and checking corrections...";
            try
            {
                var info = new ProcessStartInfo { FileName = Path.Combine(_root,".venv","Scripts","python.exe"), UseShellExecute = false,
                    RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
                foreach (string arg in new[] { Path.Combine(_root,"src","MotionInsight.AI","progressive_calibration.py"), scenario,
                    seed.ToString(CultureInfo.InvariantCulture), max.ToString(CultureInfo.InvariantCulture), tolerance.ToString("R",CultureInfo.InvariantCulture) })
                    info.ArgumentList.Add(arg);
                using var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start Python.");
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
                var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
                try { await process.WaitForExitAsync(timeout.Token); }
                catch (OperationCanceledException) { if (!process.HasExited) process.Kill(entireProcessTree:true); throw new TimeoutException("Calibration timed out."); }
                if (process.ExitCode != 0) throw new InvalidOperationException(await stderr);
                using var document = JsonDocument.Parse(await stdout);
                plot.Plot.Clear();
                plot.Plot.FigureBackground.Color = ScottPlot.Color.FromHex("#1E293B");
                plot.Plot.DataBackground.Color = ScottPlot.Color.FromHex("#111827");
                plot.Plot.Axes.Color(ScottPlot.Color.FromHex("#CBD5E1"));
                plot.Plot.Grid.MajorLineColor = ScottPlot.Color.FromHex("#334155");
                plot.Plot.Title("Measured verification RMS vs. total acquisitions");
                plot.Plot.XLabel("Total marks (fitting + verification)"); plot.Plot.YLabel("RMS (µm)");
                string[] colors = { "#FBBF24", "#94A3B8", "#38BDF8" }; int color = 0; double maxX = 40;
                foreach (var item in document.RootElement.GetProperty("results").EnumerateArray())
                {
                    string name = item.GetProperty("method").GetString()!;
                    var steps = item.GetProperty("steps").EnumerateArray().ToArray();
                    var x = steps.Select(s=>s.GetProperty("total_marks").GetDouble()).ToArray();
                    var y = steps.Select(s=>s.GetProperty("verification_rms_um").GetDouble()).ToArray();
                    maxX = Math.Max(maxX, x.Max());
                    var series = plot.Plot.Add.Scatter(x,y); series.Color = ScottPlot.Color.FromHex(colors[color++]);
                    series.LineWidth = 2; series.MarkerSize = 5; series.LegendText = name;
                    var last = steps.Last(); var audit = item.GetProperty("audit");
                    bool reached = item.GetProperty("target_reached").GetBoolean();
                    bool auditReached = item.GetProperty("audit_target_reached").GetBoolean();
                    var summary = new TextBlock { Foreground = foreground, TextWrapping = TextWrapping.Wrap, FontSize = 14,
                        Text = $"{name} — {(reached ? "Measured target reached" : "Budget exhausted; measured target not reached")}\n" +
                            $"Fitting: {last.GetProperty("points").GetInt32()} | Verification: {last.GetProperty("verification_marks").GetInt32()} | Total: {last.GetProperty("total_marks").GetInt32()} marks\n" +
                            $"Measured RMS: {last.GetProperty("verification_rms_um").GetDouble():F3} µm | Independent synthetic audit RMS: {audit.GetProperty("rms_um").GetDouble():F3} µm | P95: {audit.GetProperty("p95_um").GetDouble():F3} µm\n" +
                            $"Audit target {(auditReached ? "met" : "not met")}{(reached != auditReached ? " — verification and audit disagree" : "")}" };
                    results.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(30,41,59)), CornerRadius = new CornerRadius(6), Padding = new Thickness(12), Margin = new Thickness(0,0,0,8), Child = summary });
                }
                var limit = plot.Plot.Add.Scatter(new[] {40.0,maxX+1},new[] {tolerance,tolerance});
                limit.Color = ScottPlot.Color.FromHex("#34D399"); limit.LineWidth = 1; limit.MarkerSize = 0; limit.LegendText = "Target";
                plot.Plot.ShowLegend(); plot.Plot.Legend.BackgroundColor = ScottPlot.Color.FromHex("#1E293B");
                plot.Plot.Legend.FontColor = ScottPlot.Color.FromHex("#CBD5E1"); plot.Plot.Axes.AutoScale();
                plot.Visibility = Visibility.Visible; plot.Refresh(); status.Text = "Comparison complete. Each strategy stopped independently.";
            }
            catch (Exception ex) { status.Text = $"Comparison failed: {ex.Message}"; }
            finally { busy = false; controls.IsEnabled = true; }
        };
        window.ShowDialog();
    }
}
