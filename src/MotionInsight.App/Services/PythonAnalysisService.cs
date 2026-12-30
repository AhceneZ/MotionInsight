using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MotionInsight.Core.Models;
using MotionInsight.Core.Simulation;

namespace MotionInsight.App.Services;

public sealed record AnomalyPrediction(
    int Index,
    double Score,
    bool IsAnomaly);

public sealed record AnomalyAnalysisResult(
    double Threshold,
    AnomalyPrediction[] Predictions);

/// <summary>
/// Executes the Python anomaly detector and exchanges
/// motion telemetry through JSON.
/// </summary>
public sealed class PythonAnalysisService
{
    public async Task<AnomalyAnalysisResult> AnalyzeAsync(
        IReadOnlyList<TelemetrySample> samples)
    {
        string root = FindProjectRoot();

        string pythonPath = Path.Combine(
            root, ".venv", "Scripts", "python.exe");

        string scriptPath = Path.Combine(
            root, "src", "MotionInsight.AI",
            "anomaly_detection.py");

        if (!File.Exists(pythonPath))
        {
            throw new FileNotFoundException(
                "Python virtual environment not found.",
                pythonPath);
        }

        var generator = new TelemetryGenerator();

        // Independent normal training sequences.
        var trainingRuns = Enumerable.Range(1, 12)
            .Select(seed => ToSignals(
                generator.Generate(seed: seed)))
            .ToArray();

        // Separate normal calibration sequences.
        var calibrationRuns = Enumerable.Range(101, 4)
            .Select(seed => ToSignals(
                generator.Generate(seed: seed)))
            .ToArray();

        var request = new
        {
            trainingRuns,
            calibrationRuns,
            samples = ToSignals(samples)
        };

        string json = JsonSerializer.Serialize(request);

        // Configure the Python subprocess.
        var startInfo = new ProcessStartInfo
        {
            FileName = pythonPath,
            WorkingDirectory = root,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        startInfo.ArgumentList.Add(scriptPath);

        using var process = new Process
        {
            StartInfo = startInfo
        };

        using var timeout = new CancellationTokenSource(
            TimeSpan.FromSeconds(60));

        if (!process.Start())
        {
            throw new InvalidOperationException(
                "Unable to start the Python process.");
        }

        // Read both streams concurrently.
        Task<string> outputTask =
            process.StandardOutput.ReadToEndAsync();

        Task<string> errorTask =
            process.StandardError.ReadToEndAsync();

        try
        {
            // Send telemetry to Python.
            await process.StandardInput.WriteAsync(
                json.AsMemory(), timeout.Token);

            process.StandardInput.Close();

            // Wait without blocking the application.
            await process.WaitForExitAsync(timeout.Token);

            string output = await outputTask;
            string errors = await errorTask;

            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Python analysis failed: {errors}");
            }

            var options = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            };

            var result =
                JsonSerializer.Deserialize<AnomalyAnalysisResult>(
                    output, options);

            if (result is null ||
                result.Predictions is null ||
                result.Predictions.Length != samples.Count ||
                !double.IsFinite(result.Threshold))
            {
                throw new InvalidOperationException(
                    "Invalid response from Python.");
            }

            for (int i = 0; i < result.Predictions.Length; i++)
            {
                var prediction = result.Predictions[i];

                if (prediction is null ||
                    prediction.Index != i ||
                    !double.IsFinite(prediction.Score))
                {
                    throw new InvalidOperationException(
                        "Invalid anomaly prediction.");
                }
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            throw new TimeoutException(
                "AI analysis exceeded the time limit.");
        }
        catch
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            throw;
        }
    }

    /// <summary>
    /// Converts telemetry into the four input signals.
    /// Ground-truth labels are deliberately excluded.
    /// </summary>
    private static double[][] ToSignals(
        IReadOnlyList<TelemetrySample> samples)
    {
        return samples.Select(sample => new[]
        {
            (sample.ActualPosition.X -
             sample.CommandedPosition.X) * 1000.0,

            (sample.ActualPosition.Y -
             sample.CommandedPosition.Y) * 1000.0,

            (sample.ActualPosition.Z -
             sample.CommandedPosition.Z) * 1000.0,

            sample.ActualVelocity -
            sample.CommandedVelocity

        }).ToArray();
    }

    /// <summary>
    /// Locates the repository independently of the
    /// application's current working directory.
    /// </summary>
    private static string FindProjectRoot()
    {
        DirectoryInfo? directory =
            new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            string script = Path.Combine(
                directory.FullName,
                "src",
                "MotionInsight.AI",
                "anomaly_detection.py");

            if (File.Exists(script))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException(
            "MotionInsight project root not found.");
    }
}