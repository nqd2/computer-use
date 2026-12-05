using WinComputerUse.McpServer.Models;
using WinComputerUse.McpServer.State;
using Xunit;

namespace WinComputerUse.Tests;

public sealed class SessionStateStoreTests
{
    [Fact]
    public void TracksSnapshotsAndMarksStale()
    {
        var store = new SessionStateStore();
        var snap = new WindowSnapshot(
            WindowId: 1234,
            ScreenshotId: "shot_1234_abc",
            OriginX: 100,
            OriginY: 50,
            ImageWidth: 800,
            ImageHeight: 600,
            ScaleX: 1.5,
            ScaleY: 1.5,
            Elements: new Dictionary<int, IndexedElement>(),
            CapturedAt: DateTimeOffset.UtcNow,
            IsStale: false
        );

        store.SaveSnapshot(snap);

        var fetched = store.GetByScreenshotId("shot_1234_abc");
        Assert.NotNull(fetched);
        Assert.False(fetched!.IsStale);

        store.MarkStale(1234);

        var afterStale = store.GetLatest(1234);
        Assert.NotNull(afterStale);
        Assert.True(afterStale!.IsStale);
        Assert.True(store.GetByScreenshotId("shot_1234_abc")!.IsStale);
    }
}
