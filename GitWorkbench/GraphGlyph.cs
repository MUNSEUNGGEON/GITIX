using System.Windows;
using System.Windows.Media;

namespace GitWorkbench;

public sealed class GraphGlyph : FrameworkElement
{
    public static readonly DependencyProperty RowProperty = DependencyProperty.Register(nameof(Row), typeof(object), typeof(GraphGlyph),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ContinuousProperty = DependencyProperty.Register(nameof(Continuous), typeof(bool), typeof(GraphGlyph),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty AccentProperty = RegisterBrush("Accent");
    private static readonly DependencyProperty InfoProperty = RegisterBrush("Info");
    private static readonly DependencyProperty SuccessProperty = RegisterBrush("Success");
    public object? Row { get => GetValue(RowProperty); set => SetValue(RowProperty, value); }
    public bool Continuous { get => (bool)GetValue(ContinuousProperty); set => SetValue(ContinuousProperty, value); }

    public GraphGlyph()
    {
        SetResourceReference(AccentProperty, "Gitix.AccentBrush");
        SetResourceReference(InfoProperty, "Gitix.InfoBrush");
        SetResourceReference(SuccessProperty, "Gitix.SuccessBrush");
    }

    private static DependencyProperty RegisterBrush(string name) => DependencyProperty.Register(
        name, typeof(Brush), typeof(GraphGlyph), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    protected override void OnRender(DrawingContext drawing)
    {
        if (Row is not HistoryRow row) return;
        var accent = (Brush)GetValue(AccentProperty);
        var info = (Brush)GetValue(InfoProperty);
        var success = (Brush)GetValue(SuccessProperty);
        Brush Color(int lane) => (lane % 3) switch { 1 => info, 2 => success, _ => accent };
        double top = -1.5, bottom = ActualHeight + 1.5, center = ActualHeight / 2;
        double spacing = Math.Min(11, Math.Max(0, ActualWidth - 14) / Math.Max(1, row.LaneCount - 1));
        double X(int lane) => 7 + lane * spacing;
        drawing.PushClip(new RectangleGeometry(new Rect(0, top, ActualWidth, bottom - top)));
        if (Continuous)
        {
            foreach (var edge in row.In)
                drawing.DrawLine(new Pen(Color(edge.From), 1.25), new Point(X(edge.From), top), new Point(X(edge.To), center));
            foreach (var edge in row.Out)
                drawing.DrawLine(new Pen(Color(edge.To), 1.25), new Point(X(edge.From), center), new Point(X(edge.To), bottom));
        }
        int nodeLane = Continuous ? row.Lane : 0;
        drawing.DrawEllipse(Color(nodeLane), null, new Point(X(nodeLane), center), 3.3, 3.3);
        drawing.Pop();
    }
}
