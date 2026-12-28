using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ChargeHold.Core.Models;
using Wpf.Ui.Appearance;

namespace ChargeHold.UI.Controls;

public class BatteryGraphControl : FrameworkElement
{
    public static readonly DependencyProperty PointsProperty =
        DependencyProperty.Register(
            nameof(Points),
            typeof(IEnumerable<BatteryTelemetryPoint>),
            typeof(BatteryGraphControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GraphModeProperty =
        DependencyProperty.Register(
            nameof(GraphMode),
            typeof(string),
            typeof(BatteryGraphControl),
            new FrameworkPropertyMetadata("Watts", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ThresholdPercentageProperty =
        DependencyProperty.Register(
            nameof(ThresholdPercentage),
            typeof(int),
            typeof(BatteryGraphControl),
            new FrameworkPropertyMetadata(80, FrameworkPropertyMetadataOptions.AffectsRender));

    public IEnumerable<BatteryTelemetryPoint>? Points
    {
        get => (IEnumerable<BatteryTelemetryPoint>?)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public string GraphMode
    {
        get => (string)GetValue(GraphModeProperty);
        set => SetValue(GraphModeProperty, value);
    }

    public int ThresholdPercentage
    {
        get => (int)GetValue(ThresholdPercentageProperty);
        set => SetValue(ThresholdPercentageProperty, value);
    }

    private Point? _hoverPoint;
    private BatteryTelemetryPoint? _hoverTelemetry;

    public BatteryGraphControl()
    {
        ClipToBounds = true;
        MouseMove += OnMouseMove;
        MouseLeave += OnMouseLeave;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        _hoverPoint = e.GetPosition(this);
        InvalidateVisual();
    }

    private void OnMouseLeave(object sender, MouseEventArgs e)
    {
        _hoverPoint = null;
        _hoverTelemetry = null;
        InvalidateVisual();
    }

    private static bool IsLightTheme()
    {
        try
        {
            return ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Light;
        }
        catch
        {
            return false;
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        double width = ActualWidth;
        double height = ActualHeight;

        if (width <= 60 || height <= 40) return;

        bool lightTheme = IsLightTheme();
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var boldTypeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        double marginLeft = 44;
        double marginRight = 16;
        double marginTop = 18;
        double marginBottom = 22;

        double plotW = Math.Max(10, width - marginLeft - marginRight);
        double plotH = Math.Max(10, height - marginTop - marginBottom);

        // Theme-aware brushes (FIXED: Light theme visibility!)
        var textBrush = new SolidColorBrush(lightTheme
            ? Color.FromArgb(190, 71, 85, 105)
            : Color.FromArgb(180, 180, 188, 200));
        textBrush.Freeze();

        var subtleGridPen = new Pen(new SolidColorBrush(lightTheme
            ? Color.FromArgb(30, 15, 23, 42)
            : Color.FromArgb(32, 255, 255, 255)), 1);
        subtleGridPen.Freeze();

        var pointsList = Points?.ToList() ?? new List<BatteryTelemetryPoint>();
        if (pointsList.Count == 0)
        {
            var noDataText = new FormattedText("Waiting for battery telemetry...", CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, typeface, 11, textBrush, dpi);
            dc.DrawText(noDataText, new Point((width - noDataText.Width) / 2, (height - noDataText.Height) / 2));
            return;
        }

        if (GraphMode == "Watts")
        {
            RenderWattsMode(dc, pointsList, marginLeft, marginTop, plotW, plotH, dpi, typeface, boldTypeface, textBrush, subtleGridPen);
        }
        else
        {
            RenderPercentageMode(dc, pointsList, marginLeft, marginTop, plotW, plotH, dpi, typeface, boldTypeface, textBrush, subtleGridPen);
        }

        if (_hoverPoint.HasValue && _hoverTelemetry != null && _hoverPoint.Value.X >= marginLeft && _hoverPoint.Value.X <= marginLeft + plotW)
        {
            RenderHoverTooltip(dc, _hoverPoint.Value, _hoverTelemetry, marginLeft, plotW, plotH, marginTop, dpi, boldTypeface, lightTheme);
        }
    }

    private void RenderWattsMode(DrawingContext dc, List<BatteryTelemetryPoint> pts,
        double left, double top, double w, double h, double dpi,
        Typeface tf, Typeface boldTf, Brush textBrush, Pen gridPen)
    {
        double maxW = 35.0;
        double minW = -25.0;

        foreach (var p in pts)
        {
            if (p.RateWatts > maxW) maxW = p.RateWatts + 5.0;
            if (p.RateWatts < minW) minW = p.RateWatts - 5.0;
        }

        double range = Math.Max(20.0, maxW - minW);
        double zeroY = Math.Clamp(top + ((maxW - 0) / range) * h, top, top + h);

        var zeroPen = new Pen(new SolidColorBrush(Color.FromArgb(110, 16, 185, 129)), 1.4)
        {
            DashStyle = DashStyles.Dash
        };
        zeroPen.Freeze();

        dc.DrawLine(zeroPen, new Point(left, zeroY), new Point(left + w, zeroY));
        var zeroText = new FormattedText("0 W", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 9.5, textBrush, dpi);
        dc.DrawText(zeroText, new Point(left - zeroText.Width - 6, zeroY - 6));

        double topWatts = Math.Round(maxW / 10.0) * 10.0;
        double topGridY = top + ((maxW - topWatts) / range) * h;
        if (topGridY > top && Math.Abs(topGridY - zeroY) > 20)
        {
            dc.DrawLine(gridPen, new Point(left, topGridY), new Point(left + w, topGridY));
            var topText = new FormattedText($"+{topWatts:F0}W", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 9.5, textBrush, dpi);
            dc.DrawText(topText, new Point(left - topText.Width - 6, topGridY - 6));
        }

        double botWatts = Math.Round(minW / 10.0) * 10.0;
        double botGridY = top + ((maxW - botWatts) / range) * h;
        if (botGridY < top + h && Math.Abs(botGridY - zeroY) > 20)
        {
            dc.DrawLine(gridPen, new Point(left, botGridY), new Point(left + w, botGridY));
            var botText = new FormattedText($"{botWatts:F0}W", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 9.5, textBrush, dpi);
            dc.DrawText(botText, new Point(left - botText.Width - 6, botGridY - 6));
        }

        int count = pts.Count;
        var screenCoords = new Point[count];
        for (int i = 0; i < count; i++)
        {
            double px = count == 1 ? left + w : left + ((double)i / (count - 1)) * w;
            double py = top + ((maxW - pts[i].RateWatts) / range) * h;
            screenCoords[i] = new Point(px, Math.Clamp(py, top, top + h));
        }

        UpdateHoverSelection(pts, screenCoords);

        var fillGeometry = new StreamGeometry();
        using (var ctx = fillGeometry.Open())
        {
            ctx.BeginFigure(new Point(screenCoords[0].X, zeroY), true, true);
            foreach (var p in screenCoords)
            {
                ctx.LineTo(p, true, true);
            }
            ctx.LineTo(new Point(screenCoords[count - 1].X, zeroY), true, true);
        }
        fillGeometry.Freeze();

        var areaBrush = new LinearGradientBrush(
            Color.FromArgb(65, 16, 185, 129),
            Color.FromArgb(20, 245, 158, 11),
            new Point(0, 0),
            new Point(0, 1));
        areaBrush.Freeze();
        dc.DrawGeometry(areaBrush, null, fillGeometry);

        var greenPen = new Pen(new SolidColorBrush(Color.FromRgb(16, 185, 129)), 2);
        greenPen.Freeze();
        var amberPen = new Pen(new SolidColorBrush(Color.FromRgb(245, 158, 11)), 2);
        amberPen.Freeze();

        for (int i = 0; i < count - 1; i++)
        {
            dc.DrawLine(pts[i + 1].RateWatts < 0 ? amberPen : greenPen, screenCoords[i], screenCoords[i + 1]);
        }

        var lastPt = screenCoords[count - 1];
        Color dotColor = pts[count - 1].RateWatts < 0 ? Color.FromRgb(245, 158, 11) : Color.FromRgb(16, 185, 129);
        var haloBrush = new SolidColorBrush(Color.FromArgb(60, dotColor.R, dotColor.G, dotColor.B));
        haloBrush.Freeze();
        var dotBrush = new SolidColorBrush(dotColor);
        dotBrush.Freeze();

        dc.DrawEllipse(haloBrush, null, lastPt, 6, 6);
        dc.DrawEllipse(dotBrush, null, lastPt, 3.5, 3.5);

        DrawTimeMarkers(dc, pts, left, top + h, w, tf, textBrush, dpi);
    }

    private void RenderPercentageMode(DrawingContext dc, List<BatteryTelemetryPoint> pts,
        double left, double top, double w, double h, double dpi,
        Typeface tf, Typeface boldTf, Brush textBrush, Pen gridPen)
    {
        int[] gridPercentages = { 100, 75, 50, 25 };
        foreach (int p in gridPercentages)
        {
            double gy = top + ((100.0 - p) / 100.0) * h;
            dc.DrawLine(gridPen, new Point(left, gy), new Point(left + w, gy));
            var pText = new FormattedText($"{p}%", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 9.5, textBrush, dpi);
            dc.DrawText(pText, new Point(left - pText.Width - 6, gy - 6));
        }

        if (ThresholdPercentage > 0 && ThresholdPercentage <= 100)
        {
            double thY = top + ((100.0 - ThresholdPercentage) / 100.0) * h;
            var thPen = new Pen(new SolidColorBrush(Color.FromArgb(165, 16, 185, 129)), 1.5)
            {
                DashStyle = DashStyles.Dash
            };
            thPen.Freeze();
            dc.DrawLine(thPen, new Point(left, thY), new Point(left + w, thY));

            var thBrush = new SolidColorBrush(Color.FromRgb(16, 185, 129));
            thBrush.Freeze();
            var thText = new FormattedText($"{ThresholdPercentage}% Limit", CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, boldTf, 9.5, thBrush, dpi);
            dc.DrawText(thText, new Point(left + w - thText.Width - 4, Math.Max(top - 2, thY - 14)));
        }

        int count = pts.Count;
        var screenCoords = new Point[count];
        for (int i = 0; i < count; i++)
        {
            double px = count == 1 ? left + w : left + ((double)i / (count - 1)) * w;
            double py = top + ((100.0 - pts[i].Percentage) / 100.0) * h;
            screenCoords[i] = new Point(px, Math.Clamp(py, top, top + h));
        }

        UpdateHoverSelection(pts, screenCoords);

        double botY = top + h;
        var fillGeometry = new StreamGeometry();
        using (var ctx = fillGeometry.Open())
        {
            ctx.BeginFigure(new Point(screenCoords[0].X, botY), true, true);
            foreach (var p in screenCoords)
            {
                ctx.LineTo(p, true, true);
            }
            ctx.LineTo(new Point(screenCoords[count - 1].X, botY), true, true);
        }
        fillGeometry.Freeze();

        var areaBrush = new LinearGradientBrush(
            Color.FromArgb(70, 16, 185, 129),
            Color.FromArgb(6, 16, 185, 129),
            new Point(0, 0),
            new Point(0, 1));
        areaBrush.Freeze();
        dc.DrawGeometry(areaBrush, null, fillGeometry);

        var linePen = new Pen(new SolidColorBrush(Color.FromRgb(16, 185, 129)), 2);
        linePen.Freeze();
        for (int i = 0; i < count - 1; i++)
        {
            dc.DrawLine(linePen, screenCoords[i], screenCoords[i + 1]);
        }

        var lastPt = screenCoords[count - 1];
        var haloBrush = new SolidColorBrush(Color.FromArgb(60, 16, 185, 129));
        haloBrush.Freeze();
        var dotBrush = new SolidColorBrush(Color.FromRgb(16, 185, 129));
        dotBrush.Freeze();

        dc.DrawEllipse(haloBrush, null, lastPt, 6, 6);
        dc.DrawEllipse(dotBrush, null, lastPt, 3.5, 3.5);

        DrawTimeMarkers(dc, pts, left, top + h, w, tf, textBrush, dpi);
    }

    private void UpdateHoverSelection(List<BatteryTelemetryPoint> pts, Point[] screenCoords)
    {
        if (!_hoverPoint.HasValue) return;
        int closestIdx = 0;
        double minDistance = double.MaxValue;
        for (int i = 0; i < screenCoords.Length; i++)
        {
            double dist = Math.Abs(screenCoords[i].X - _hoverPoint.Value.X);
            if (dist < minDistance)
            {
                minDistance = dist;
                closestIdx = i;
            }
        }
        _hoverTelemetry = pts[closestIdx];
    }

    private static void DrawTimeMarkers(DrawingContext dc, List<BatteryTelemetryPoint> pts, double left, double y, double w,
        Typeface tf, Brush textBrush, double dpi)
    {
        // FIXED: Render actual sample timestamps instead of hardcoded "10m ago"
        var firstTime = pts[0].Timestamp.ToLocalTime();
        var midTime = pts[pts.Count / 2].Timestamp.ToLocalTime();
        var span = pts[^1].Timestamp - pts[0].Timestamp;
        string fmt = span.TotalMinutes < 3 ? "HH:mm:ss" : "HH:mm";

        var startText = new FormattedText(firstTime.ToString(fmt), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 9, textBrush, dpi);
        dc.DrawText(startText, new Point(left, y + 4));

        var midText = new FormattedText(midTime.ToString(fmt), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 9, textBrush, dpi);
        dc.DrawText(midText, new Point(left + (w - midText.Width) / 2, y + 4));

        var nowText = new FormattedText("Now", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 9, textBrush, dpi);
        dc.DrawText(nowText, new Point(left + w - nowText.Width, y + 4));
    }

    private static void RenderHoverTooltip(DrawingContext dc, Point mousePos, BatteryTelemetryPoint p,
        double left, double plotW, double plotH, double top, double dpi, Typeface boldTf, bool lightTheme)
    {
        var crossPen = new Pen(new SolidColorBrush(lightTheme
            ? Color.FromArgb(110, 15, 23, 42)
            : Color.FromArgb(100, 255, 255, 255)), 1)
        {
            DashStyle = DashStyles.Dash
        };
        crossPen.Freeze();
        dc.DrawLine(crossPen, new Point(mousePos.X, top), new Point(mousePos.X, top + plotH));

        string rateStr = p.RateWatts > 0 ? $"+{p.RateWatts:F1}W" : $"{p.RateWatts:F1}W";
        string timeStr = p.Timestamp.ToLocalTime().ToString("HH:mm:ss");
        string tip = $"{timeStr} • {p.Percentage}% • {rateStr}";

        var tipFormatted = new FormattedText(tip, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            boldTf, 10, Brushes.White, dpi);

        double tipW = tipFormatted.Width + 16;
        double tipH = tipFormatted.Height + 8;
        double tipX = Math.Clamp(mousePos.X - tipW / 2, left, left + plotW - tipW);
        double tipY = top + 4;

        var tipBg = new SolidColorBrush(Color.FromArgb(230, 15, 23, 42));
        tipBg.Freeze();
        var tipBorder = new Pen(new SolidColorBrush(Color.FromArgb(150, 16, 185, 129)), 1);
        tipBorder.Freeze();

        dc.DrawRoundedRectangle(tipBg, tipBorder, new Rect(tipX, tipY, tipW, tipH), 6, 6);
        dc.DrawText(tipFormatted, new Point(tipX + 8, tipY + 4));
    }
}
