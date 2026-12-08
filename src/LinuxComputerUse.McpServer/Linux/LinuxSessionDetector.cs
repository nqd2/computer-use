namespace LinuxComputerUse.McpServer.Linux;

public enum LinuxSessionType
{
    Unknown,
    Hyprland,
    X11
}

public static class LinuxSessionDetector
{
    public static LinuxSessionType Detect(Func<string, string?>? getEnv = null)
    {
        var env = getEnv ?? Environment.GetEnvironmentVariable;

        string? hyprSig = env("HYPRLAND_INSTANCE_SIGNATURE");
        if (!string.IsNullOrWhiteSpace(hyprSig))
        {
            return LinuxSessionType.Hyprland;
        }

        string? xdgDesktop = env("XDG_CURRENT_DESKTOP");
        if (!string.IsNullOrWhiteSpace(xdgDesktop) &&
            xdgDesktop.Contains("Hyprland", StringComparison.OrdinalIgnoreCase))
        {
            return LinuxSessionType.Hyprland;
        }

        string? display = env("DISPLAY");
        if (!string.IsNullOrWhiteSpace(display))
        {
            return LinuxSessionType.X11;
        }

        return LinuxSessionType.Unknown;
    }
}
