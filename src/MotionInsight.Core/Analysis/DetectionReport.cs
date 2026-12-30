using MotionInsight.Core.Models;

namespace MotionInsight.Core.Analysis;

/// <summary>
/// Represents a contiguous region of flagged samples.
/// </summary>
public sealed record DetectionEvent(
    int StartIndex,
    int EndIndex,
    double StartTime,
    double EndTime)
{
    public int SampleCount =>
        EndIndex - StartIndex + 1;

    public double DurationSeconds =>
        EndTime - StartTime;
}

/// <summary>
/// Evaluates anomaly predictions against synthetic ground truth.
/// </summary>
public sealed record DetectionReport(
    int TruePositives,
    int FalsePositives,
    int TrueNegatives,
    int FalseNegatives,
    IReadOnlyList<DetectionEvent> Events)
{
    public double? Precision =>
        TruePositives + FalsePositives > 0
            ? (double)TruePositives /
              (TruePositives + FalsePositives)
            : null;

    public double? Recall =>
        TruePositives + FalseNegatives > 0
            ? (double)TruePositives /
              (TruePositives + FalseNegatives)
            : null;

    public double? F1Score =>
        2 * TruePositives + FalsePositives
            + FalseNegatives > 0
            ? 2.0 * TruePositives /
              (2 * TruePositives + FalsePositives
                  + FalseNegatives)
            : null;

    public double? FalsePositiveRate =>
        FalsePositives + TrueNegatives > 0
            ? (double)FalsePositives /
              (FalsePositives + TrueNegatives)
            : null;

    public static DetectionReport Create(
        IReadOnlyList<TelemetrySample> samples,
        IReadOnlyList<bool> predictions)
    {
        if (samples.Count != predictions.Count)
        {
            throw new ArgumentException(
                "Samples and predictions must have equal lengths.");
        }

        int tp = 0;
        int fp = 0;
        int tn = 0;
        int fn = 0;

        var events = new List<DetectionEvent>();

        int eventStart = -1;

        for (int i = 0; i < samples.Count; i++)
        {
            bool predicted = predictions[i];
            bool actual = samples[i].IsInjectedAnomaly;

            if (predicted && actual)
                tp++;
            else if (predicted && !actual)
                fp++;
            else if (!predicted && actual)
                fn++;
            else
                tn++;

            // Start a new detected event.
            if (predicted && eventStart == -1)
            {
                eventStart = i;
            }

            // Close the current detected event.
            if (!predicted && eventStart != -1)
            {
                events.Add(new DetectionEvent(
                    eventStart,
                    i - 1,
                    samples[eventStart].TimeSeconds,
                    samples[i - 1].TimeSeconds));

                eventStart = -1;
            }
        }

        // Handle an event ending at the final sample.
        if (eventStart != -1)
        {
            int last = samples.Count - 1;

            events.Add(new DetectionEvent(
                eventStart,
                last,
                samples[eventStart].TimeSeconds,
                samples[last].TimeSeconds));
        }

        return new DetectionReport(
            tp, fp, tn, fn, events.AsReadOnly());
    }
}