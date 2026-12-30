using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using HelixToolkit.Wpf;
using MotionInsight.App.ViewModels;
using MotionInsight.App.Services;
using MotionInsight.Core.Models;
using MotionInsight.Core.Analysis;

namespace MotionInsight.App;

public partial class MainWindow : Window
{
    private MainViewModel _viewModel;

    private readonly PythonAnalysisService _aiService = new();

    private LinesVisual3D? _trajectory;
    private LinesVisual3D? _anomalyOverlay;

    public MainWindow()
    {
        InitializeComponent();

        _viewModel = new MainViewModel();

        DataContext = _viewModel;

        RenderTrajectory();
        RenderTelemetry();

        ScenarioSelector.SelectionChanged +=
            (_, _) => ChangeScenario();

    }

    private void OpenCalibration_Click(
        object sender,
        RoutedEventArgs e)
    {
        try
        {
            var window = new CalibrationWindow
            {
                Owner = this
            };

            window.ShowDialog();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                ex.Message,
                "Calibration Studio",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    /// <summary>
    /// Regenerates telemetry for the selected scenario.
    /// </summary>
    private void ChangeScenario()
    {
        FaultScenario scenario =
            ScenarioSelector.SelectedIndex switch
            {
                1 => FaultScenario.PositionDrift,
                2 => FaultScenario.MechanicalVibration,
                3 => FaultScenario.FeedRateAnomaly,
                _ => FaultScenario.Normal
            };

        _viewModel = new MainViewModel(scenario);

        DataContext = _viewModel;

        ClearAnomalyOverlay();

        AnomalyCountText.Text = "—";

        DiagnosticText.Text =
            "Select a scenario and run AI analysis.";

        DiagnosticText.Foreground =
            new SolidColorBrush(
                Color.FromRgb(148, 163, 184));

        SetStatus("System ready", "#34D399");

        RenderTrajectory();
        RenderTelemetry();
    }

    /// <summary>
    /// Runs the Python AI engine asynchronously.
    /// </summary>
    private async void AnalyzeButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        AnalyzeButton.IsEnabled = false;
        ScenarioSelector.IsEnabled = false;

        AnalyzeButton.Content = "Analyzing...";

        ClearAnomalyOverlay();
        RenderTrajectory();

        AnomalyCountText.Text = "—";

        DiagnosticText.Text =
            "Analyzing motion telemetry...";

        DiagnosticText.Foreground =
            new SolidColorBrush(
                Color.FromRgb(148, 163, 184));

        SetStatus("AI analysis in progress", "#38BDF8");

        try
        {
            var samples = _viewModel.Samples;

            var result = await Task.Run(
                () => _aiService.AnalyzeAsync(samples));

            var flags = result.Predictions
                .Select(p => p.IsAnomaly)
                .ToArray();

            int flaggedCount = flags.Count(flag => flag);

            var report = DetectionReport.Create(
                samples, flags);

            AnomalyCountText.Text =
                flaggedCount.ToString("N0");

            RenderAnomalies(result);

            string precision =
                report.Precision?.ToString("P1") ?? "N/A";

            string recall =
                report.Recall?.ToString("P1") ?? "N/A";

            string f1 =
                report.F1Score?.ToString("P1") ?? "N/A";

            string falsePositiveRate =
                report.FalsePositiveRate?.ToString("P2")
                ?? "N/A";

            string evaluation =
                $"Synthetic evaluation: " +
                $"Precision {precision} | " +
                $"Recall {recall} | " +
                $"F1 {f1} | " +
                $"FPR {falsePositiveRate}";

            if (flaggedCount == 0)
            {
                DiagnosticText.Text =
                    "No anomalies detected.\n" +
                    evaluation;

                DiagnosticText.Foreground =
                    new SolidColorBrush(
                        Color.FromRgb(52, 211, 153));
            }
            else
            {
                var primaryEvent = report.Events
                    .OrderByDescending(item => item.SampleCount)
                    .First();

                int isolatedFlags = report.Events
                    .Count(item => item.SampleCount == 1);

                double percentage =
                    100.0 * flaggedCount / samples.Count;

                DiagnosticText.Text =
                    $"{flaggedCount} flagged samples " +
                    $"({percentage:F1}%) | " +
                    $"{report.Events.Count} flagged regions | " +
                    $"{isolatedFlags} isolated flags.\n" +
                    $"Largest region: " +
                    $"{primaryEvent.StartTime:F2} – " +
                    $"{primaryEvent.EndTime:F2} s " +
                    $"({primaryEvent.SampleCount} samples).\n" +
                    evaluation;

                DiagnosticText.Foreground =
                    new SolidColorBrush(
                        Color.FromRgb(251, 191, 36));
            }

            SetStatus("AI analysis completed", "#34D399");
        }
        catch (Exception ex)
        {
            AnomalyCountText.Text = "—";

            ClearAnomalyOverlay();
            RenderTrajectory();

            DiagnosticText.Text =
                $"Analysis failed: {ex.Message}";

            DiagnosticText.Foreground =
                new SolidColorBrush(
                    Color.FromRgb(248, 113, 113));

            SetStatus("Analysis failed", "#F87171");
        }
        finally
        {
            AnalyzeButton.IsEnabled = true;
            ScenarioSelector.IsEnabled = true;

            AnalyzeButton.Content = "Run AI Analysis";
        }
    }
    /// <summary>
    /// Renders the commanded motion trajectory.
    /// </summary>
    private void RenderTrajectory()
    {
        if (_trajectory is not null)
        {
            MotionViewport.Children.Remove(_trajectory);
        }

        var points = new Point3DCollection();

        var samples = _viewModel.Samples;

        for (int i = 1; i < samples.Count; i++)
        {
            AddSegment(
                points,
                samples[i - 1].CommandedPosition,
                samples[i].CommandedPosition);
        }

        _trajectory = new LinesVisual3D
        {
            Points = points,
            Color = Color.FromRgb(56, 189, 248),
            Thickness = 2.5
        };

        MotionViewport.Children.Add(_trajectory);
    }

    /// <summary>
    /// Highlights detected anomalies on the 3D toolpath.
    /// </summary>
    private void RenderAnomalies(
        AnomalyAnalysisResult result)
    {
        ClearAnomalyOverlay();

        var samples = _viewModel.Samples;

        var normalPoints = new Point3DCollection();
        var anomalyPoints = new Point3DCollection();

        for (int i = 1; i < samples.Count; i++)
        {
            bool isAnomaly =
                result.Predictions[i - 1].IsAnomaly ||
                result.Predictions[i].IsAnomaly;

            var points = isAnomaly
                ? anomalyPoints
                : normalPoints;

            AddSegment(
                points,
                samples[i - 1].CommandedPosition,
                samples[i].CommandedPosition);
        }

        // Avoid overlapping normal and anomalous lines.
        if (_trajectory is not null)
        {
            _trajectory.Points = normalPoints;
        }

        if (anomalyPoints.Count == 0)
        {
            return;
        }

        _anomalyOverlay = new LinesVisual3D
        {
            Points = anomalyPoints,
            Color = Color.FromRgb(248, 113, 113),
            Thickness = 5.0
        };

        MotionViewport.Children.Add(_anomalyOverlay);
    }

    /// <summary>
    /// Removes previously detected anomaly segments.
    /// </summary>
    private void ClearAnomalyOverlay()
    {
        if (_anomalyOverlay is not null)
        {
            MotionViewport.Children.Remove(
                _anomalyOverlay);

            _anomalyOverlay = null;
        }
    }

    /// <summary>
    /// Converts two motion positions into a 3D segment.
    /// </summary>
    private static void AddSegment(
        Point3DCollection points,
        Position3D start,
        Position3D end)
    {
        points.Add(new Point3D(
            start.X, start.Y, start.Z));

        points.Add(new Point3D(
            end.X, end.Y, end.Z));
    }

    /// <summary>
    /// Updates the application status bar.
    /// </summary>
    private void SetStatus(string message, string color)
    {
        StatusText.Text = $"● {message}";

        StatusText.Foreground =
            new SolidColorBrush(
                (Color)ColorConverter.ConvertFromString(color));
    }

    /// <summary>
    /// Renders the telemetry time-series charts.
    /// </summary>
    private void RenderTelemetry()
    {
        var samples = _viewModel.Samples;

        double[] time = samples
            .Select(s => s.TimeSeconds)
            .ToArray();

        double[] trackingError = samples
            .Select(s => s.TrackingErrorMicrometers)
            .ToArray();

        double[] commandedVelocity = samples
            .Select(s => s.CommandedVelocity)
            .ToArray();

        double[] actualVelocity = samples
            .Select(s => s.ActualVelocity)
            .ToArray();

        // Position tracking error.
        TrackingErrorPlot.Plot.Clear();

        ConfigurePlot(
            TrackingErrorPlot.Plot,
            "Position Tracking Error",
            "Error (µm)");

        var errorLine =
            TrackingErrorPlot.Plot.Add.Scatter(
                time, trackingError);

        errorLine.Color =
            ScottPlot.Color.FromHex("#38BDF8");

        errorLine.LineWidth = 2;
        errorLine.MarkerSize = 0;

        TrackingErrorPlot.Plot.Axes.AutoScale();
        TrackingErrorPlot.Refresh();

        // Velocity profile.
        VelocityPlot.Plot.Clear();

        ConfigurePlot(
            VelocityPlot.Plot,
            "Velocity Profile",
            "Velocity (mm/s)");

        var commandedLine =
            VelocityPlot.Plot.Add.Scatter(
                time, commandedVelocity);

        commandedLine.Color =
            ScottPlot.Color.FromHex("#38BDF8");

        commandedLine.LegendText = "Commanded";
        commandedLine.LineWidth = 2;
        commandedLine.MarkerSize = 0;

        var actualLine =
            VelocityPlot.Plot.Add.Scatter(
                time, actualVelocity);

        actualLine.Color =
            ScottPlot.Color.FromHex("#34D399");

        actualLine.LegendText = "Actual";
        actualLine.LineWidth = 2;
        actualLine.MarkerSize = 0;

        VelocityPlot.Plot.ShowLegend();

        VelocityPlot.Plot.Legend.BackgroundColor =
            ScottPlot.Color.FromHex("#1E293B");

        VelocityPlot.Plot.Legend.FontColor =
            ScottPlot.Color.FromHex("#CBD5E1");

        VelocityPlot.Plot.Legend.OutlineColor =
            ScottPlot.Color.FromHex("#334155");

        VelocityPlot.Plot.Axes.AutoScale();
        VelocityPlot.Refresh();
    }

    /// <summary>
    /// Applies the application's dark chart theme.
    /// </summary>
    private static void ConfigurePlot(
        ScottPlot.Plot plot,
        string title,
        string yLabel)
    {
        plot.FigureBackground.Color =
            ScottPlot.Color.FromHex("#1E293B");

        plot.DataBackground.Color =
            ScottPlot.Color.FromHex("#111827");

        plot.Axes.Color(
            ScottPlot.Color.FromHex("#94A3B8"));

        plot.Grid.MajorLineColor =
            ScottPlot.Color.FromHex("#334155");

        plot.Title(title);
        plot.XLabel("Time (s)");
        plot.YLabel(yLabel);
    }
}