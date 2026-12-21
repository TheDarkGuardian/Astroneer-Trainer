using System.Globalization;
using System.Windows;
using System.Windows.Media;
using AstroneerTrainer.Engine;

namespace AstroneerTrainer.Overlay;

public sealed class TracerCanvas : FrameworkElement
{
    private static readonly Typeface LabelTypeface = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface HudTypeface = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    private static readonly Brush PillBgBrush = Freeze(new SolidColorBrush(Color.FromArgb(208, 10, 14, 24)));
    private static readonly Brush HudBgBrush = Freeze(new SolidColorBrush(Color.FromArgb(190, 10, 14, 24)));
    private static readonly Brush WhiteBrush = Freeze(new SolidColorBrush(Color.FromRgb(244, 247, 255)));
    private static readonly Brush MutedBrush = Freeze(new SolidColorBrush(Color.FromRgb(168, 182, 206)));
    private static readonly Brush ShadowBrush = Freeze(new SolidColorBrush(Color.FromArgb(145, 0, 0, 0)));

    private static readonly Color ColorWaypoint = Color.FromRgb(52, 211, 153);     // #34D399 (Pinned Waypoint / Eski Ölüm Yeri)
    private static readonly Color ColorCorpse = Color.FromRgb(255, 91, 110);       // #FF5B6E
    private static readonly Color ColorRuby = Color.FromRgb(255, 77, 148);         // #FF4D94 (Ruby)
    private static readonly Color ColorPriority = Color.FromRgb(255, 209, 102);    // #FFD166 (Jetpack / Hoverboard / RTG)
    private static readonly Color ColorPlatform = Color.FromRgb(255, 169, 77);     // #FFA94D (Orta / Büyük / XL Platform)
    private static readonly Color ColorEquipment = Color.FromRgb(42, 245, 210);    // #2AF5D2 (Tools / Generators / Canisters)
    private static readonly Color ColorResource = Color.FromRgb(192, 132, 252);    // #C084FC (Astronium / Resources)

    private static readonly Brush BrushWaypoint = Freeze(new SolidColorBrush(ColorWaypoint));
    private static readonly Brush BrushCorpse = Freeze(new SolidColorBrush(ColorCorpse));
    private static readonly Brush BrushRuby = Freeze(new SolidColorBrush(ColorRuby));
    private static readonly Brush BrushPriority = Freeze(new SolidColorBrush(ColorPriority));
    private static readonly Brush BrushPlatform = Freeze(new SolidColorBrush(ColorPlatform));
    private static readonly Brush BrushEquipment = Freeze(new SolidColorBrush(ColorEquipment));
    private static readonly Brush BrushResource = Freeze(new SolidColorBrush(ColorResource));

    private static readonly Pen ShadowLinePen = FreezePen(Color.FromArgb(100, 0, 0, 0), 3.0);
    private static readonly Pen DarkOutlinePen = FreezePen(Color.FromArgb(220, 6, 9, 16), 2.6);
    private static readonly Pen HudBorderPen = FreezePen(Color.FromArgb(150, 42, 245, 210), 1.0);

    private static readonly Pen LineWaypoint = FreezePen(Color.FromArgb(230, 52, 211, 153), 2.1);
    private static readonly Pen LineCorpse = FreezePen(Color.FromArgb(195, 255, 91, 110), 1.8);
    private static readonly Pen LineRuby = FreezePen(Color.FromArgb(225, 255, 77, 148), 2.0);
    private static readonly Pen LinePriority = FreezePen(Color.FromArgb(210, 255, 209, 102), 1.9);
    private static readonly Pen LinePlatform = FreezePen(Color.FromArgb(185, 255, 169, 77), 1.65);
    private static readonly Pen LineEquipment = FreezePen(Color.FromArgb(145, 42, 245, 210), 1.35);
    private static readonly Pen LineResource = FreezePen(Color.FromArgb(115, 192, 132, 252), 1.15);

    private static readonly Pen BorderWaypoint = FreezePen(ColorWaypoint, 1.6);
    private static readonly Pen BorderCorpse = FreezePen(ColorCorpse, 1.3);
    private static readonly Pen BorderRuby = FreezePen(ColorRuby, 1.5);
    private static readonly Pen BorderPriority = FreezePen(ColorPriority, 1.4);
    private static readonly Pen BorderPlatform = FreezePen(ColorPlatform, 1.3);
    private static readonly Pen BorderEquipment = FreezePen(ColorEquipment, 1.15);
    private static readonly Pen BorderResource = FreezePen(ColorResource, 1.0);

    private TracerFrame? _frame;
    private bool _showLines = true;
    private string _hotkeyHint = "Num 4";
    private double _dpiScale = 1.0;

    public TracerCanvas()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = false;
    }

    public void UpdateFrame(TracerFrame? frame, bool showLines, string hotkeyHint)
    {
        _frame = frame;
        _showLines = showLines;
        _hotkeyHint = string.IsNullOrWhiteSpace(hotkeyHint) ? "Num 4" : hotkeyHint;
        _dpiScale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        TracerFrame? frame = _frame;
        if (frame is null || !frame.IsActive)
            return;

        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 100 || h < 100)
            return;

        // UE4 FRotationMatrix axes from FRotator(Pitch, Yaw, Roll)
        double pRad = frame.Pitch * (Math.PI / 180.0);
        double yRad = frame.Yaw * (Math.PI / 180.0);
        double rRad = frame.Roll * (Math.PI / 180.0);

        double sp = Math.Sin(pRad), cp = Math.Cos(pRad);
        double sy = Math.Sin(yRad), cy = Math.Cos(yRad);
        double sr = Math.Sin(rRad), cr = Math.Cos(rRad);

        // Forward (X), Right (Y), Up (Z)
        double fx = cp * cy;
        double fy = cp * sy;
        double fz = sp;

        double rx = sr * sp * cy - cr * sy;
        double ry = sr * sp * sy + cr * cy;
        double rz = -sr * cp;

        double ux = -(cr * sp * cy + sr * sy);
        double uy = cy * sr - cr * sp * sy;
        double uz = cr * cp;

        double halfW = w * 0.5;
        double halfH = h * 0.5;
        double fovRad = Math.Clamp(frame.Fov, 30f, 150f) * (Math.PI / 180.0);
        double focal = halfW / Math.Tan(fovRad * 0.5);

        Point tracerOrigin = new(halfW, h - 14.0);
        var usedLabelRects = new List<Rect>(frame.Items.Count);

        foreach (TracerItemSample item in frame.Items)
        {
            double dx = item.WorldX - frame.CamX;
            double dy = item.WorldY - frame.CamY;
            double dz = item.WorldZ - frame.CamZ;

            double depth = dx * fx + dy * fy + dz * fz;
            double camRight = dx * rx + dy * ry + dz * rz;
            double camUp = dx * ux + dy * uy + dz * uz;

            var (accentBrush, linePen, borderPen) = GetCategoryStyle(item.Category);
            bool isPriority = item.Category is TrackedItemCategory.PriorityGear or TrackedItemCategory.Ruby or TrackedItemCategory.Platform or TrackedItemCategory.Corpse or TrackedItemCategory.Waypoint;
            string label = $"{item.DisplayName}  {MathF.Round(item.DistanceMeters):0} m";

            bool projectedOnScreen = false;
            double sx = 0, syPos = 0;

            if (depth > 5.0)
            {
                sx = halfW + (camRight * focal / depth);
                syPos = halfH - (camUp * focal / depth);
                projectedOnScreen = sx >= 16 && sx <= w - 16 && syPos >= 16 && syPos <= h - 16;
            }

            if (projectedOnScreen)
            {
                Point target = new(sx, syPos);

                if (_showLines)
                {
                    dc.DrawLine(ShadowLinePen, tracerOrigin, target);
                    dc.DrawLine(linePen, tracerOrigin, target);
                }

                DrawDiamondMarker(dc, target, isPriority ? 7.5 : 5.5, accentBrush, borderPen);
                DrawLabelPill(dc, label, target.X, target.Y - (isPriority ? 26 : 22), w, h, accentBrush, borderPen, isPriority, usedLabelRects);
            }
            else
            {
                // Off-screen directional indicator clamped cleanly to screen border
                double dirX = camRight;
                double dirY = -camUp;
                double len = Math.Sqrt(dirX * dirX + dirY * dirY);
                if (len < 1e-4)
                {
                    dirX = 0;
                    dirY = 1;
                }
                else
                {
                    dirX /= len;
                    dirY /= len;
                }

                double maxEdgeX = halfW - 44.0;
                double maxEdgeY = halfH - 42.0;
                double tX = Math.Abs(dirX) > 1e-5 ? maxEdgeX / Math.Abs(dirX) : double.PositiveInfinity;
                double tY = Math.Abs(dirY) > 1e-5 ? maxEdgeY / Math.Abs(dirY) : double.PositiveInfinity;
                double t = Math.Min(tX, tY);

                Point edgePt = new(halfW + dirX * t, halfH + dirY * t);
                DrawEdgeArrow(dc, edgePt, dirX, dirY, isPriority ? 9.5 : 7.5, accentBrush);

                // Place compact label slightly inward from the arrow so it never clips off-screen
                double labelX = edgePt.X - dirX * 42.0;
                double labelY = edgePt.Y - dirY * 22.0;
                DrawLabelPill(dc, label, labelX, labelY, w, h, accentBrush, borderPen, isPriority, usedLabelRects);
            }
        }

        // Top-center compact status pill
        DrawHudBadge(dc, w, frame.Items.Count);
    }

    private void DrawDiamondMarker(DrawingContext dc, Point center, double r, Brush fillBrush, Pen borderPen)
    {
        var geom = new StreamGeometry();
        using (StreamGeometryContext ctx = geom.Open())
        {
            ctx.BeginFigure(new Point(center.X, center.Y - r), true, true);
            ctx.LineTo(new Point(center.X + r, center.Y), true, false);
            ctx.LineTo(new Point(center.X, center.Y + r), true, false);
            ctx.LineTo(new Point(center.X - r, center.Y), true, false);
        }
        geom.Freeze();

        dc.DrawGeometry(null, DarkOutlinePen, geom);
        dc.DrawGeometry(PillBgBrush, borderPen, geom);
        dc.DrawEllipse(fillBrush, null, center, 2.2, 2.2);
    }

    private static void DrawEdgeArrow(DrawingContext dc, Point tip, double dirX, double dirY, double size, Brush fill)
    {
        double perpX = -dirY;
        double perpY = dirX;
        Point back = new(tip.X - dirX * size * 1.45, tip.Y - dirY * size * 1.45);
        Point left = new(back.X + perpX * size * 0.78, back.Y + perpY * size * 0.78);
        Point right = new(back.X - perpX * size * 0.78, back.Y - perpY * size * 0.78);

        var geom = new StreamGeometry();
        using (StreamGeometryContext ctx = geom.Open())
        {
            ctx.BeginFigure(tip, true, true);
            ctx.LineTo(left, true, false);
            ctx.LineTo(right, true, false);
        }
        geom.Freeze();

        dc.DrawGeometry(fill, DarkOutlinePen, geom);
    }

    private void DrawLabelPill(
        DrawingContext dc,
        string text,
        double centerX,
        double centerY,
        double viewW,
        double viewH,
        Brush accentBrush,
        Pen borderPen,
        bool isPriority,
        List<Rect> usedRects)
    {
        var ft = new FormattedText(
            text,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            isPriority ? HudTypeface : LabelTypeface,
            isPriority ? 12.5 : 11.5,
            isPriority ? accentBrush : WhiteBrush,
            _dpiScale);

        double padX = 7.0;
        double padY = 3.0;
        double boxW = ft.Width + padX * 2.0;
        double boxH = ft.Height + padY * 2.0;

        double left = Math.Clamp(centerX - boxW * 0.5, 10.0, Math.Max(10.0, viewW - boxW - 10.0));
        double top = Math.Clamp(centerY - boxH * 0.5, 42.0, Math.Max(42.0, viewH - boxH - 12.0));

        // Gentle vertical nudge to avoid stacking overlapping pills directly on top of each other
        Rect rect = new(left, top, boxW, boxH);
        for (int tries = 0; tries < 6; tries++)
        {
            bool overlaps = false;
            foreach (Rect used in usedRects)
            {
                if (used.IntersectsWith(rect))
                {
                    overlaps = true;
                    break;
                }
            }
            if (!overlaps)
                break;

            top -= (boxH + 3.0);
            if (top < 42.0)
                top = Math.Min(viewH - boxH - 12.0, centerY + boxH * (tries + 1));
            rect = new Rect(left, top, boxW, boxH);
        }

        usedRects.Add(rect);

        dc.DrawRoundedRectangle(PillBgBrush, borderPen, rect, 5.0, 5.0);
        dc.DrawText(ft, new Point(rect.Left + padX, rect.Top + padY));
    }

    private void DrawHudBadge(DrawingContext dc, double viewW, int count)
    {
        string text = $"TRACER AKTİF  •  {count} eşya  •  {_hotkeyHint}: Kapat";
        var ft = new FormattedText(
            text,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            HudTypeface,
            11.5,
            WhiteBrush,
            _dpiScale);

        double padX = 12.0;
        double padY = 4.5;
        double dotSpace = 12.0;
        double boxW = ft.Width + padX * 2.0 + dotSpace;
        double boxH = ft.Height + padY * 2.0;
        Rect rect = new((viewW - boxW) * 0.5, 10.0, boxW, boxH);

        dc.DrawRoundedRectangle(HudBgBrush, HudBorderPen, rect, 12.0, 12.0);
        dc.DrawEllipse(BrushEquipment, null, new Point(rect.Left + padX + 3.0, rect.Top + boxH * 0.5), 3.5, 3.5);
        dc.DrawText(ft, new Point(rect.Left + padX + dotSpace, rect.Top + padY));
    }

    private static (Brush Brush, Pen Line, Pen Border) GetCategoryStyle(TrackedItemCategory cat) => cat switch
    {
        TrackedItemCategory.Waypoint => (BrushWaypoint, LineWaypoint, BorderWaypoint),
        TrackedItemCategory.Corpse => (BrushCorpse, LineCorpse, BorderCorpse),
        TrackedItemCategory.Ruby => (BrushRuby, LineRuby, BorderRuby),
        TrackedItemCategory.PriorityGear => (BrushPriority, LinePriority, BorderPriority),
        TrackedItemCategory.Platform => (BrushPlatform, LinePlatform, BorderPlatform),
        TrackedItemCategory.Equipment => (BrushEquipment, LineEquipment, BorderEquipment),
        _ => (BrushResource, LineResource, BorderResource)
    };

    private static Brush Freeze(SolidColorBrush b)
    {
        b.Freeze();
        return b;
    }

    private static Pen FreezePen(Color c, double thickness)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        var p = new Pen(b, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        p.Freeze();
        return p;
    }
}
