using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MotionInsight.App;

public partial class CalibrationWindow
{
    private async void OpenSpatialMaps_Click(object sender, RoutedEventArgs e)
    {
        Selectors.IsEnabled = false;
        string previousStatus = StatusText.Text;
        StatusText.Text = "Rebuilding Gaussian Process spatial maps...";
        string output = Path.Combine(Path.GetTempPath(), $"MotionInsight_{Guid.NewGuid():N}.png");
        try
        {
            string scenario = Scenario;
            int seed = Seed, budget = Budget;
            string strategy = Adaptive ? "adaptive" : "uniform";
            var info = new ProcessStartInfo
            {
                FileName = Path.Combine(_root, ".venv", "Scripts", "python.exe"),
                UseShellExecute = false, RedirectStandardOutput = true,
                RedirectStandardError = true, CreateNoWindow = true
            };
            foreach (string arg in new[] { Path.Combine(_root, "src", "MotionInsight.AI", "calibration_maps.py"),
                scenario, seed.ToString(CultureInfo.InvariantCulture), budget.ToString(CultureInfo.InvariantCulture), strategy, output })
                info.ArgumentList.Add(arg);
            using var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start Python.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                throw new TimeoutException("Spatial map generation timed out.");
            }
            if (process.ExitCode != 0) throw new InvalidOperationException(await stderr);
            using var result = JsonDocument.Parse(await stdout);
            var row = result.RootElement;
            var xy = row.GetProperty("next_xy_mm");
            var brush = new SolidColorBrush(Color.FromRgb(241,245,249));
            var panel = new StackPanel { Margin = new Thickness(20) };
            panel.Children.Add(new TextBlock { Text = "Spatial calibration intelligence", FontSize = 26, FontWeight = FontWeights.SemiBold, Foreground = brush });
            panel.Children.Add(new TextBlock { Text = $"{scenario} | Seed {seed} | {budget} measurements | {strategy} sampling | GP fitted to acquired offsets", Foreground = brush, Margin = new Thickness(0,8,0,12), TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(new Image { Source = LoadImage(output), Stretch = Stretch.Uniform, Margin = new Thickness(0,0,0,12) });
            panel.Children.Add(new TextBlock { Text = $"Recommended next measurement: X {xy[0].GetDouble():F2} mm, Y {xy[1].GetDouble():F2} mm", Foreground = new SolidColorBrush(Color.FromRgb(251,191,36)), FontSize = 19, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(new TextBlock { Text = $"Estimated displacement: {row.GetProperty("predicted_offset_um").GetDouble():F3} µm | GP posterior std (per-axis RMS): {row.GetProperty("posterior_std_um").GetDouble():F3} µm | Acquisition score: {row.GetProperty("acquisition_score").GetDouble():F3}", Foreground = brush, Margin = new Thickness(0,8,0,8), TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(new TextBlock { Text = "White dots: acquired points. Orange cross: recommended next point. Each map has its own color scale. Estimated displacement is before correction, not residual validation error. Uncertainty is model-based, not a guaranteed bound. Acquisition combines uncertainty and estimated spatial curvature. Recommendation only; no new measurement is acquired and stored benchmark results are unchanged.", Foreground = brush, TextWrapping = TextWrapping.Wrap });
            var close = new Button { Content = "Close", HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(24,8,24,8), Margin = new Thickness(0,16,0,0) };
            panel.Children.Add(close);
            var window = new Window { Title = "MotionInsight | Spatial maps", Owner = this,
                Width = 1280, Height = 630, MinWidth = 740, MinHeight = 460,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.FromRgb(15,23,42)),
                Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
            close.Click += (_, _) => window.Close();
            window.ShowDialog();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Spatial maps", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            try { File.Delete(output); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            StatusText.Text = previousStatus;
            Selectors.IsEnabled = true;
        }
    }
}
