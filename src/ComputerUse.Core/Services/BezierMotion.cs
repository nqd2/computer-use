namespace ComputerUse.Core.Services;

public readonly record struct MotionPoint(int X, int Y, int DelayMs);

public static class BezierMotion
{
    public static double EaseInOutCubic(double t) =>
        t < 0.5 ? 4.0 * t * t * t : 1.0 - Math.Pow(-2.0 * t + 2.0, 3.0) / 2.0;

    /// <summary>
    /// Generates human-like adaptive glide waypoints along a subtle perpendicular quadratic Bezier arc
    /// (140ms..320ms depending on distance, 12..32 steps, EaseInOutCubic).
    /// </summary>
    public static List<MotionPoint> GenerateGlidePath(int startX, int startY, int targetX, int targetY)
    {
        double dx = targetX - startX;
        double dy = targetY - startY;
        double dist = Math.Sqrt(dx * dx + dy * dy);

        if (dist < 4.0)
        {
            return [new MotionPoint(targetX, targetY, 0)];
        }

        double durationMs = Math.Clamp(120.0 + dist * 0.16, 140.0, 320.0);
        int steps = Math.Clamp((int)Math.Round(durationMs / 10.0), 12, 32);
        int stepDelayMs = Math.Max(6, (int)Math.Round(durationMs / steps));

        double arcMagnitude = Math.Min(22.0, dist * 0.06);
        double nx = -dy / dist;
        double ny = dx / dist;
        double ctrlX = (startX + targetX) * 0.5 + nx * arcMagnitude;
        double ctrlY = (startY + targetY) * 0.5 + ny * arcMagnitude;

        var points = new List<MotionPoint>(steps + 1);
        for (int i = 1; i <= steps; i++)
        {
            double t = EaseInOutCubic((double)i / steps);
            double omt = 1.0 - t;

            double px = omt * omt * startX + 2.0 * omt * t * ctrlX + t * t * targetX;
            double py = omt * omt * startY + 2.0 * omt * t * ctrlY + t * t * targetY;

            points.Add(new MotionPoint((int)Math.Round(px), (int)Math.Round(py), i < steps ? stepDelayMs : 0));
        }

        if (points[^1].X != targetX || points[^1].Y != targetY)
        {
            points.Add(new MotionPoint(targetX, targetY, 0));
        }

        return points;
    }

    /// <summary>
    /// Generates smooth EaseInOutCubic linear interpolation waypoints for a drag gesture.
    /// </summary>
    public static List<MotionPoint> GenerateDragPath(int startX, int startY, int endX, int endY, int steps = 22, int stepDelayMs = 11)
    {
        int clampedSteps = Math.Max(1, steps);
        var points = new List<MotionPoint>(clampedSteps);
        for (int i = 1; i <= clampedSteps; i++)
        {
            double t = (double)i / clampedSteps;
            double eased = EaseInOutCubic(t);
            int curX = (int)Math.Round(startX + (endX - startX) * eased);
            int curY = (int)Math.Round(startY + (endY - startY) * eased);
            points.Add(new MotionPoint(curX, curY, stepDelayMs));
        }
        return points;
    }
}
