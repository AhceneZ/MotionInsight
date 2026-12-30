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
    private void OpenDecision_Click(object sender, RoutedEventArgs e)
    {
        Brush white = new SolidColorBrush(Color.FromRgb(241,245,249));
        Brush muted = new SolidColorBrush(Color.FromRgb(148,163,184));
        Brush blue = new SolidColorBrush(Color.FromRgb(56,189,248));
        var panel = new StackPanel { Margin = new Thickness(20) };
        TextBlock AddText(string text, double size, Brush color)
        {
            var t = new TextBlock { Text = text, FontSize = size, Foreground = color,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,0,0,10) };
            panel.Children.Add(t); return t;
        }
        AddText("Calibration decision support", 27, white);
        AddText("Fixed-budget synthetic visual benchmark | 9 cases | 4 methods | 7 tested budgets", 13, muted);
        AddText("Choose a target RMS and the minimum number of cases that must satisfy it. The assistant compares every tested budget; it does not use a single favorable example.", 14, white);
        var controls = new WrapPanel { Margin = new Thickness(0,0,0,12) };
        var target = new TextBox { Text="1.0", Width=75, Margin=new Thickness(8,0,18,0), VerticalContentAlignment=VerticalAlignment.Center };
        var required = new ComboBox { ItemsSource=Enumerable.Range(1,9).Reverse().ToArray(), SelectedItem=9, Width=75, Margin=new Thickness(8,0,18,0) };
        var run = new Button { Content="Evaluate strategies", Background=blue, Padding=new Thickness(14,8,14,8) };
        controls.Children.Add(new TextBlock { Text="Target RMS (µm)", Foreground=white, VerticalAlignment=VerticalAlignment.Center });
        controls.Children.Add(target);
        controls.Children.Add(new TextBlock { Text="Required cases (of 9)", Foreground=white, VerticalAlignment=VerticalAlignment.Center });
        controls.Children.Add(required); controls.Children.Add(run); panel.Children.Add(controls);
        var status=AddText("Ready.",14,muted);
        var recommendation=AddText("",20,blue);
        var plot=new WpfPlot { Height=300, Visibility=Visibility.Collapsed, Margin=new Thickness(0,0,0,12) };
        panel.Children.Add(plot);
        var results=new StackPanel(); panel.Children.Add(results);
        AddText("Retrospective independent simulator audit RMS, not a live stopping criterion. Counts are fitting marks only; verification, travel and compute costs are excluded. Nine synthetic cases do not establish industrial reliability. No commercial hardware performance comparison is implied.",12,muted);
        var window=new Window { Owner=this, Title="MotionInsight | Benchmark decision support", Width=1100, Height=830,
            MinWidth=750, MinHeight=500, WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Background=new SolidColorBrush(Color.FromRgb(15,23,42)),
            Content=new ScrollViewer { Content=panel, VerticalScrollBarVisibility=ScrollBarVisibility.Auto } };
        bool busy=false;
        window.Closing += (_,args)=>{ if(busy) args.Cancel=true; };
        run.Click += async (_,_)=>
        {
            if(!double.TryParse(target.Text.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out double tolerance)
                || !double.IsFinite(tolerance) || tolerance<=0)
            { status.Text="Enter a positive finite target."; return; }
            int minCases=(int)required.SelectedItem;
            busy=true; controls.IsEnabled=false; recommendation.Text=""; results.Children.Clear(); plot.Visibility=Visibility.Collapsed;
            status.Text="Evaluating stored independent validation results...";
            try
            {
                var info=new ProcessStartInfo { FileName=Path.Combine(_root,".venv","Scripts","python.exe"), UseShellExecute=false,
                    RedirectStandardOutput=true, RedirectStandardError=true, CreateNoWindow=true };
                foreach(string arg in new[]{Path.Combine(_root,"src","MotionInsight.AI","calibration_decision.py"),
                    tolerance.ToString("R",CultureInfo.InvariantCulture),minCases.ToString(CultureInfo.InvariantCulture)}) info.ArgumentList.Add(arg);
                using var process=Process.Start(info) ?? throw new InvalidOperationException("Could not start Python.");
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var stdout=process.StandardOutput.ReadToEndAsync(); var stderr=process.StandardError.ReadToEndAsync();
                try { await process.WaitForExitAsync(timeout.Token); }
                catch(OperationCanceledException) { if(!process.HasExited) process.Kill(entireProcessTree:true); throw new TimeoutException("Benchmark analysis timed out."); }
                if(process.ExitCode!=0) throw new InvalidOperationException(await stderr);
                using var document=JsonDocument.Parse(await stdout);
                var report=document.RootElement;
                var best=report.GetProperty("recommendation");
                if(best.ValueKind==JsonValueKind.Null) recommendation.Text="No tested strategy satisfies the requested target and coverage.";
                else
                {
                    recommendation.Text=$"Recommended on this benchmark: {best.GetString()} — {report.GetProperty("recommended_budget").GetInt32()} fitting marks.";
                    var savings=report.GetProperty("reduction_vs_rbf_pct");
                    if(savings.ValueKind!=JsonValueKind.Null) recommendation.Text+=$"\n{ savings.GetDouble():F1}% fewer fitting marks than RBF at the same target and required coverage.";
                }
                plot.Plot.Clear();
                plot.Plot.FigureBackground.Color=ScottPlot.Color.FromHex("#1E293B");
                plot.Plot.DataBackground.Color=ScottPlot.Color.FromHex("#111827");
                plot.Plot.Axes.Color(ScottPlot.Color.FromHex("#CBD5E1"));
                plot.Plot.Grid.MajorLineColor=ScottPlot.Color.FromHex("#334155");
                plot.Plot.Title("Cases meeting RMS target vs. fitting marks");
                plot.Plot.XLabel("Fitting marks"); plot.Plot.YLabel("Cases passed (of 9)");
                string[] colors={"#64748B","#FBBF24","#A78BFA","#38BDF8"}; int index=0;
                foreach(var method in report.GetProperty("methods").EnumerateArray())
                {
                    string name=method.GetProperty("method").GetString()!;
                    var rows=method.GetProperty("budgets").EnumerateArray().ToArray();
                    var line=plot.Plot.Add.Scatter(rows.Select(r=>r.GetProperty("points").GetDouble()).ToArray(),rows.Select(r=>r.GetProperty("cases_passed").GetDouble()).ToArray());
                    line.Color=ScottPlot.Color.FromHex(colors[index++]); line.LineWidth=2; line.MarkerSize=5; line.LegendText=name;
                    var min=method.GetProperty("minimum");
                    string text;
                    if(min.ValueKind==JsonValueKind.Null)
                        text=$"{name} | No eligible tested budget. Best coverage: {rows.Max(r=>r.GetProperty("cases_passed").GetInt32())}/9.";
                    else text=$"{name} | {min.GetProperty("points").GetInt32()} fitting marks | {min.GetProperty("cases_passed").GetInt32()}/9 cases passed\nMean RMS: {min.GetProperty("mean_rms_um").GetDouble():F3} µm | Worst case RMS: {min.GetProperty("worst_case_rms_um").GetDouble():F3} µm";
                    results.Children.Add(new Border { Background=new SolidColorBrush(Color.FromRgb(30,41,59)), CornerRadius=new CornerRadius(6), Padding=new Thickness(10), Margin=new Thickness(0,0,0,6),
                        Child=new TextBlock { Text=text, Foreground=white, TextWrapping=TextWrapping.Wrap, FontSize=14 } });
                }
                var threshold=plot.Plot.Add.Scatter(new[]{16.0,100.0},new[]{(double)minCases,(double)minCases});
                threshold.Color=ScottPlot.Color.FromHex("#34D399"); threshold.LineWidth=1; threshold.MarkerSize=0; threshold.LegendText="Required coverage";
                plot.Plot.ShowLegend(); plot.Plot.Legend.BackgroundColor=ScottPlot.Color.FromHex("#1E293B"); plot.Plot.Legend.FontColor=ScottPlot.Color.FromHex("#CBD5E1");
                plot.Plot.Axes.AutoScale(); plot.Visibility=Visibility.Visible; plot.Refresh();
                status.Text=$"Comparison complete | RMS ≤ {tolerance:G} µm | Required: {minCases}/9 cases.";
            }
            catch(Exception ex) { status.Text="Evaluation failed: "+ex.Message; recommendation.Text=""; results.Children.Clear(); plot.Visibility=Visibility.Collapsed; }
            finally { busy=false; controls.IsEnabled=true; }
        };
        window.ShowDialog();
    }
}
