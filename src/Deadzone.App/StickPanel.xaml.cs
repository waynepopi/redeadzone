using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Deadzone.Core.Models;
using Deadzone.Core.Processing;

namespace Deadzone.App;

public partial class StickPanel : UserControl
{
    private bool _loading, _online, _sampling;
    private int _suggestion, _previousSecond = -1;
    private long _sampleStart, _clearAfter;
    private float _peak;
    private (int X, int Y)? _rawText, _outputText;
    private int _activePercent = -1, _lastLimit = -1;
    public float MinimumInner => (float)(Inner.Value / 100);
    public float OuterZone => (float)(Outer.Value / 100);
    public bool Automatic => Auto.IsChecked == true;
    public StickVector PreviewInput { get; private set; }
    public event Action? TuningChanged;

    public StickPanel()
    {
        InitializeComponent();
        Inner.ValueChanged += (_, _) => OnChange();
        Outer.ValueChanged += (_, _) => OnChange();
        Auto.Click += (_, _) => OnChange();
        Plot.PreviewChanged += value => PreviewInput = value;
    }

    public void SetTitle(string title)
    {
        Heading.Text = title;
        AutomationProperties.SetName(Plot, title + " position");
        AutomationProperties.SetName(Inner, title + " inner zone percent");
        AutomationProperties.SetName(Outer, title + " outer zone percent");
        AutomationProperties.SetName(Auto, title + " auto-adjust inner zone");
        AutomationProperties.SetName(Analyze, title + " test drift");
    }

    public void LoadProfile(float inner, float outer, bool automatic, bool online)
    {
        _online = online;
        _loading = true;
        Inner.Value = Percent(inner);
        // Reset the bound before assigning a new profile, then update the
        // full-output label from that profile's actual (possibly clamped) value.
        Outer.Maximum = Math.Max(0, 99 - Inner.Value);
        Outer.Value = Percent(outer);
        UpdateRange();
        Auto.IsChecked = automatic;
        Plot.Preview = !online;
        PreviewInput = default;
        _loading = false;
        ClearTest();
        _lastLimit = -1;
        Render(default, default, MinimumInner, .15f);
    }

    private void UpdateRange()
    {
        Outer.Maximum = Math.Max(0, 99 - Inner.Value);
        Outer.IsEnabled = Outer.Maximum > 0;
        FullText.Text = Inner.Value == 100 ? "Stick disabled" : $"Full output at {100 - Outer.Value:0}%";
    }

    private void OnChange()
    {
        if (_loading) return;
        _loading = true; // An inner edit may also reduce the outer maximum.
        UpdateRange();
        _loading = false;
        ClearTest();
        _lastLimit = -1;
        TuningChanged?.Invoke();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        LoadProfile(.08f, 0, false, _online);
        TuningChanged?.Invoke();
    }

    public void Render(StickVector raw, StickVector output, float effective, float limit)
    {
        Plot.Update(raw, output, effective, OuterZone);
        ShowAxes(RawAxes, raw, ref _rawText);
        ShowAxes(OutputAxes, output, ref _outputText);
        int percent = Percent(effective);
        if (_activePercent != percent || _lastLimit != Percent(limit))
        {
            _activePercent = percent;
            _lastLimit = Percent(limit);
            ActiveText.Text = $"Active inner  {percent}%";
            if (!_sampling && Apply.Visibility != Visibility.Visible) Describe();
        }

        if (_sampling) Sample(raw);
        else if (_clearAfter != 0 && Environment.TickCount64 >= _clearAfter)
        {
            _clearAfter = 0;
            Plot.ClearSamples();
        }
    }

    private static int Percent(float value) => (int)Math.Round(value * 100);
    private static void ShowAxes(TextBlock label, StickVector value, ref (int X, int Y)? previous)
    {
        // Only the numeric readout is rounded. Drawing, sampling and output
        // all retain the original input, even for a single hardware step.
        static int Milli(float v) => (int)MathF.Round(v * 1000, MidpointRounding.AwayFromZero);
        static char Sign(int v) => v > 0 ? '+' : v < 0 ? '-' : ' ';
        int x = Milli(value.X), y = Milli(value.Y);
        if (previous == (x, y)) return;
        previous = (x, y);
        label.Text = string.Create(CultureInfo.InvariantCulture,
            $"X {Sign(x)}{Math.Abs(x / 1000d):F3}  Y {Sign(y)}{Math.Abs(y / 1000d):F3}");
    }

    private void Describe()
    {
        int ceiling = Math.Min(_lastLimit, 99 - Percent(OuterZone));
        Feedback.Text = Inner.Value >= 100 ? "Reduce the inner zone to enable movement."
            : !Automatic ? "Manual control" : ceiling <= Inner.Value
            ? "No adjustment room above the inner zone."
            : $"Auto range   {Inner.Value:0}% – {ceiling}%";
    }

    private void ClearTest()
    {
        _sampling = false;
        _clearAfter = 0;
        Plot.ClearSamples();
        Analyze.Content = "Test drift";
        Analyze.IsEnabled = _online;
        Analyze.ToolTip = _online ? "Release this stick for three seconds to measure its drift."
            : "Connect a controller to measure drift.";
        Apply.Visibility = Visibility.Collapsed;
        Describe();
    }

    private void Analyze_Click(object sender, RoutedEventArgs e)
    {
        bool cancel = _sampling;
        ClearTest();
        if (cancel || !_online) return;
        _peak = 0;
        _previousSecond = -1;
        _sampleStart = Environment.TickCount64;
        _sampling = true;
        Analyze.Content = "Cancel";
        Analyze.ToolTip = "Stop the measurement without applying anything.";
    }

    private void Sample(StickVector raw)
    {
        Plot.Sample(raw);
        _peak = Math.Max(_peak, raw.X * raw.X + raw.Y * raw.Y);
        long elapsed = Environment.TickCount64 - _sampleStart;
        if (elapsed < 3000)
        {
            int seconds = 3 - (int)(elapsed / 1000);
            if (seconds != _previousSecond) Feedback.Text = $"Leave the stick at rest for {seconds} s…";
            _previousSecond = seconds;
            return;
        }

        _sampling = false;
        Analyze.Content = "Test drift";
        Analyze.ToolTip = "Release this stick for three seconds to measure its drift.";
        _clearAfter = Environment.TickCount64 + 2000;
        float radius = MathF.Sqrt(_peak);
        _suggestion = Percent(DeadzoneSuggestion.Calculate(radius));
        if (_suggestion >= 100)
        {
            Feedback.Text = "Stick reached the edge. Release it and try again.";
            return;
        }
        Feedback.Text = $"Peak drift  {radius * 100:0.0}%";
        Apply.Content = $"Set inner to {_suggestion}%";
        Apply.Visibility = Visibility.Visible;
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (!_online) return;
        Inner.Value = _suggestion;
        ClearTest();
    }
}
