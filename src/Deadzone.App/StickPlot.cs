using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Deadzone.Core.Models;

namespace Deadzone.App;

/// <summary>Draw all moving parts together. The scale and ticks stay cached across samples.</summary>
public sealed class StickPlot : FrameworkElement
{
    private const double Center = 110, Radius = 96;
    private static readonly Point Origin = new(Center, Center);
    private static readonly Brush Field = Solid("#0F1620"), Core = Solid("#295447"), Rim = Solid("#34436F");
    private static readonly Brush Mint = Solid("#66E6C2"), Amber = Solid("#FFBB74");
    private static readonly Pen Border = Line("#51627A"), Major = Line("#8799B2", 1.5),
        Minor = Line("#485973"), Axis = Line("#3B4B60"), Outer = Line("#9AAFFF", 1.5),
        Inner = Line("#66E6C2", 1.4), Raw = Line("#FFBB74", 2.1), Outline = Line("#0D1118", 1.6);
    private static readonly DrawingGroup Grid = CreateGrid();
    private readonly List<Point> _samples = new(100);
    private StickVector _raw, _output;
    private float _inner, _outer;
    private bool _preview;
    public event Action<StickVector>? PreviewChanged;

    public bool Preview
    {
        get => _preview;
        set
        {
            _preview = value;
            if (!value && IsMouseCaptured) ReleaseMouseCapture();
            Focusable = value;
            Cursor = value ? Cursors.Cross : Cursors.Arrow;
            ToolTip = value
                ? "Drag to preview input. Use the arrow keys to fine-tune. Double-click or press Home to center."
                : "The amber ring is physical input. The solid green dot is corrected output.";
        }
    }

    public void Update(StickVector raw, StickVector output, float inner, float outer)
    {
        if ((_raw, _output, _inner, _outer) == (raw, output, inner, outer)) return;
        (_raw, _output, _inner, _outer) = (raw, output, inner, outer);
        InvalidateVisual();
    }

    public void Sample(StickVector value)
    {
        _samples.Add(Map(value));
        InvalidateVisual();
    }

    public void ClearSamples()
    {
        if (_samples.Count == 0) return;
        _samples.Clear();
        InvalidateVisual();
    }

    private static Point Map(StickVector value)
    {
        // Some physical pads reach beyond the unit circle on diagonals.
        double factor = Radius / Math.Max(1, Math.Sqrt(value.X * value.X + value.Y * value.Y));
        return new(Center + value.X * factor, Center - value.Y * factor);
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        dc.DrawEllipse(_outer > 0 ? Rim : Field, Border, Origin, Radius, Radius);
        if (_outer > 0)
        {
            double full = (1 - _outer) * Radius;
            dc.DrawEllipse(Field, Outer, Origin, full, full);
        }
        dc.DrawDrawing(Grid);
        if (_inner > 0) dc.DrawEllipse(Core, Inner, Origin, _inner * Radius, _inner * Radius);
        foreach (var p in _samples) dc.DrawEllipse(Amber, null, p, 1.8, 1.8);
        var raw = Map(_raw);
        var output = Map(_output);
        dc.DrawLine(Inner, Origin, output);
        dc.DrawEllipse(null, Raw, raw, 8, 8);
        dc.DrawEllipse(Mint, Outline, output, 5.5, 5.5);
    }

    private static DrawingGroup CreateGrid()
    {
        var grid = new DrawingGroup();
        using (var dc = grid.Open())
        {
            for (int i = 0; i < 64; ++i)
            {
                double angle = i * Math.PI / 32;
                var direction = new Vector(Math.Cos(angle), Math.Sin(angle));
                bool major = i % 8 == 0;
                dc.DrawLine(major ? Major : Minor, Origin + direction * 100, Origin + direction * (major ? 107 : 103));
            }
            dc.DrawEllipse(null, Axis, Origin, Radius / 2, Radius / 2);
            dc.DrawLine(Axis, new Point(Center, 14), new Point(Center, 206));
            dc.DrawLine(Axis, new Point(14, Center), new Point(206, Center));
        }
        grid.Freeze();
        return grid;
    }

    private static Brush Solid(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    private static Pen Line(string color, double width = 1)
    {
        var pen = new Pen(Solid(color), width);
        pen.Freeze();
        return pen;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!Preview) return;
        Focus();
        if (e.ClickCount == 2) PreviewChanged?.Invoke(default);
        else
        {
            CaptureMouse();
            MovePoint(e.GetPosition(this));
        }
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsMouseCaptured && Preview) MovePoint(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!Preview) return;
        Point p = Map(_raw);
        switch (e.Key)
        {
            case Key.Up:    p.Y -= Radius / 100; break;
            case Key.Down:  p.Y += Radius / 100; break;
            case Key.Left:  p.X -= Radius / 100; break;
            case Key.Right: p.X += Radius / 100; break;
            case Key.Home:  p = Origin; break;
            default: return;
        }
        MovePoint(p);
        e.Handled = true;
    }

    private void MovePoint(Point point)
    {
        Vector v = (point - Origin) / Radius;
        if (v.Length > 1) v.Normalize();
        PreviewChanged?.Invoke(new((float)v.X, (float)-v.Y));
    }
}
