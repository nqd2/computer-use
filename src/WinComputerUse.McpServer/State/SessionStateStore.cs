using System.Collections.Concurrent;
using WinComputerUse.McpServer.Models;

namespace WinComputerUse.McpServer.State;

public sealed class SessionStateStore
{
    private readonly ConcurrentDictionary<long, WindowSnapshot> _snapshots = new();
    private readonly ConcurrentDictionary<string, WindowSnapshot> _byScreenshotId = new();

    public void SaveSnapshot(WindowSnapshot snapshot)
    {
        _snapshots[snapshot.WindowId] = snapshot;
        if (!string.IsNullOrEmpty(snapshot.ScreenshotId))
        {
            _byScreenshotId[snapshot.ScreenshotId] = snapshot;
        }
    }

    public WindowSnapshot? GetLatest(long windowId)
    {
        return _snapshots.TryGetValue(windowId, out var snap) ? snap : null;
    }

    public WindowSnapshot? GetByScreenshotId(string screenshotId)
    {
        return _byScreenshotId.TryGetValue(screenshotId, out var snap) ? snap : null;
    }

    public void MarkStale(long windowId)
    {
        if (_snapshots.TryGetValue(windowId, out var snap))
        {
            var stale = snap with { IsStale = true };
            _snapshots[windowId] = stale;
            if (!string.IsNullOrEmpty(stale.ScreenshotId))
            {
                _byScreenshotId[stale.ScreenshotId] = stale;
            }
        }
    }

    public void Clear()
    {
        _snapshots.Clear();
        _byScreenshotId.Clear();
    }
}
