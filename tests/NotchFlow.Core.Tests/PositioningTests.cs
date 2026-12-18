using NotchFlow.Core.Geometry;
using NotchFlow.Core.Positioning;
using NotchFlow.Core.Settings;

namespace NotchFlow.Core.Tests;

public class PositioningTests
{
    private static readonly MonitorInfo Primary = new("\\\\.\\DISPLAY1", new RectD(0, 0, 1920, 1080), new RectD(0, 0, 1920, 1032), 1.0, true);
    private static readonly MonitorInfo Right4K = new("\\\\.\\DISPLAY2", new RectD(1920, -200, 2560, 1440), new RectD(1920, -200, 2560, 1400), 1.5, false);
    private static readonly MonitorInfo Portrait = new("\\\\.\\DISPLAY3", new RectD(-1080, 0, 1080, 1920), new RectD(-1080, 0, 1080, 1880), 1.25, false);
    private static readonly IReadOnlyList<MonitorInfo> All = [Primary, Right4K, Portrait];

    [Fact]
    public void Anchor_is_top_centre_of_work_area()
    {
        var r = IslandPlacement.Anchor(Primary, new SizeD(160, 38), new PositionSettings { TopMargin = 10 });
        Assert.Equal(new RectD(880, 10, 160, 38), r);
    }

    [Fact]
    public void Anchor_offset_is_clamped_to_screen()
    {
        var r = IslandPlacement.Anchor(Primary, new SizeD(160, 38), new PositionSettings { HorizontalOffset = 5000 });
        Assert.Equal(1920 - 160, r.X);
    }

    [Fact]
    public void Saved_offset_is_per_monitor()
    {
        var settings = new PositionSettings { SavedHorizontalOffsets = new() { [Right4K.DeviceId] = -300 } };
        var r = IslandPlacement.Anchor(Right4K, new SizeD(200, 40), settings);
        Assert.Equal(1920 + 1280 - 100 - 300, r.X);
        Assert.Equal(-200 + settings.TopMargin, r.Y);
    }

    [Theory]
    [InlineData(MonitorSelection.Primary, 3000, 100, "\\\\.\\DISPLAY1")]
    [InlineData(MonitorSelection.CursorActive, 3000, 100, "\\\\.\\DISPLAY2")]
    [InlineData(MonitorSelection.CursorActive, -500, 500, "\\\\.\\DISPLAY3")]
    [InlineData(MonitorSelection.CursorActive, -9999, -9999, "\\\\.\\DISPLAY1")]
    public void Monitor_selection(MonitorSelection mode, double cx, double cy, string expected)
    {
        var m = IslandPlacement.SelectMonitor(All, new PositionSettings { Monitor = mode }, new PointD(cx, cy));
        Assert.Equal(expected, m.DeviceId);
    }

    [Fact]
    public void Specific_monitor_falls_back_to_primary_when_disconnected()
    {
        var m = IslandPlacement.SelectMonitor([Primary], new PositionSettings { Monitor = MonitorSelection.Specific, MonitorDeviceId = "gone" }, null);
        Assert.Same(Primary, m);
    }

    [Fact]
    public void Offscreen_rect_is_pulled_back_after_monitor_disconnect()
    {
        var lostOnOldMonitor = new RectD(4000, 300, 160, 38);
        var fixedRect = IslandPlacement.EnsureReachable(lostOnOldMonitor, [Primary]);
        Assert.True(Primary.WorkArea.Contains(fixedRect.Center));
    }

    [Fact]
    public void Partially_visible_rect_is_left_alone()
    {
        var r = new RectD(1900, 100, 160, 38); // 20 px on primary, the rest on DISPLAY2
        Assert.Equal(r, IslandPlacement.EnsureReachable(r, All));
    }

    [Fact]
    public void Follow_target_never_covers_cursor_even_in_corners()
    {
        var settings = new CursorSettings { IdleMode = IdleMode.FollowCursor, OffsetX = 24, OffsetY = 28 };
        var size = new SizeD(160, 38);
        foreach (var cursor in new[] { new PointD(5, 5), new PointD(1915, 1027), new PointD(1915, 5), new PointD(5, 1027), new PointD(960, 540) })
        {
            var target = CursorTracker.FollowTarget(cursor, size, Primary, settings);
            Assert.False(target.Inflate(CursorTracker.HotspotClearance - 0.01, CursorTracker.HotspotClearance - 0.01).Contains(cursor), $"cursor {cursor} covered by {target}");
            Assert.Equal(target, target.ClampInside(Primary.WorkArea));
        }
    }

    [Fact]
    public void Tracker_ignores_stationary_cursor_and_hover()
    {
        var t = new CursorTracker();
        var settings = new CursorSettings { IdleMode = IdleMode.FollowCursor };
        var anchor = IslandPlacement.Anchor(Primary, new SizeD(160, 38), new PositionSettings());
        Assert.NotNull(t.Update(new PointD(500, 500), anchor, Primary, settings, false));
        Assert.Null(t.Update(new PointD(500.2, 500.1), anchor, Primary, settings, false));
        Assert.Null(t.Update(new PointD(700, 500), anchor, Primary, settings, isPointerOverIsland: true));
    }

    [Fact]
    public void Magnetic_mode_only_moves_within_activation_distance()
    {
        var settings = new CursorSettings { IdleMode = IdleMode.Magnetic, ActivationDistance = 100, AttractionStrength = 0.5 };
        var anchor = new RectD(880, 10, 160, 38);
        Assert.Equal(anchor, CursorTracker.MagneticTarget(new PointD(200, 800), anchor, Primary, settings));
        var pulled = CursorTracker.MagneticTarget(new PointD(1100, 100), anchor, Primary, settings);
        Assert.True(pulled.X > anchor.X);
    }

    [Fact]
    public void Follow_mode_pauses_when_cursor_approaches_island_so_user_can_click_it()
    {
        var t = new CursorTracker();
        var settings = new CursorSettings { IdleMode = IdleMode.FollowCursor, OffsetX = 24, OffsetY = 28 };
        var anchor = IslandPlacement.Anchor(Primary, new SizeD(160, 38), new PositionSettings());
        var island = new RectD(524, 528, 160, 38);

        // Initial position near the island
        _ = t.Update(new PointD(500, 500), anchor, Primary, settings, false, island);

        // Cursor moves directly toward the island center (604, 547): tracker pauses instead of running away!
        var next = t.Update(new PointD(520, 520), anchor, Primary, settings, false, island);
        Assert.Null(next);
        Assert.True(t.IsPausedForCatch);

        // Moving far away resumes following cleanly
        var resumed = t.Update(new PointD(100, 100), anchor, Primary, settings, false, island);
        Assert.NotNull(resumed);
        Assert.False(t.IsPausedForCatch);
    }

    [Fact]
    public void Dip_physical_conversion()
    {
        Assert.Equal(240, Right4K.ToPhysical(160));
        Assert.Equal(160, Right4K.ToLogical(240));
    }
}
