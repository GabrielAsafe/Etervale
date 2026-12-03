using Microsoft.Xna.Framework;
using PristonTale.Engine3D.Diagnostics;
using PristonTale.Engine3D.IO;
using PristonTale.Engine3D.Rendering;
using PristonTale.Gameplay.UI.Input;

namespace PristonTale.Tests;

internal static class MobileIntegrationTests
{
    public static IEnumerable<(string, Func<Task>)> Cases()
    {
        yield return ("mobile integration editor saves only an accepted layout and cancels unsaved changes", Editor);
        yield return ("mobile integration moved controls stay in their half and share hit geometry", Geometry);
        yield return ("mobile integration layout and performance preferences survive settings persistence", SettingsAsync);
        yield return ("mobile integration graphics presets preserve non-rendering preferences", Graphics);
        yield return ("mobile integration scene scale dimensions and setting validation", Scaling);
        yield return ("mobile integration telemetry buffer stays bounded and preserves samples", Buffer);
        yield return ("mobile integration timing exposes the rolling sample count and median", Timing);
    }

    private static TouchContact At(TouchPhase phase, Point point, long finger = 1) => new(phase, 1, finger, point.X / 1000f, point.Y / 1000f);

    private static void Drag(MobileSticks sticks, Point start, Point end)
    {
        Assert.True(sticks.Consume(At(TouchPhase.Down, start), 1000, 1000), "editor leaked Down");
        Assert.True(sticks.Consume(At(TouchPhase.Move, end), 1000, 1000), "editor leaked Move");
        Assert.True(sticks.Consume(At(TouchPhase.Up, end), 1000, 1000), "editor leaked Up");
    }

    private static Task Editor()
    {
        var sticks = new MobileSticks();
        sticks.SetEnabled(true);
        sticks.BeginEditing();
        Drag(sticks, new Point(100, 500), new Point(150, 400));
        Assert.True(sticks.Layout != default && sticks.Movement == Vector2.Zero, "drag did not edit or moved character");
        var changed = sticks.Layout;
        Assert.True(sticks.Consume(At(TouchPhase.Down, MobileControlLayout.EditorButton(1000, 1000, 0).Center), 1000, 1000), "save leaked");
        Assert.True(sticks.TryTakeLayout(out var accepted) && accepted == changed && !sticks.Editing, "save did not publish layout");
        Assert.True(!sticks.TryTakeLayout(out _), "duplicate save");
        sticks.BeginEditing();
        Drag(sticks, new Point(900, 500), new Point(800, 350));
        sticks.Consume(At(TouchPhase.Down, MobileControlLayout.EditorButton(1000, 1000, 2).Center), 1000, 1000);
        Assert.True(!sticks.TryTakeLayout(out _) && sticks.Layout == accepted, "cancel altered accepted layout");
        sticks.BeginEditing();
        Drag(sticks, new Point(100, 500), new Point(0, 300));
        sticks.Reset();
        Assert.True(!sticks.Editing && sticks.Layout == accepted, "surface reset did not discard edit");
        return Task.CompletedTask;
    }

    private static Task Geometry()
    {
        foreach (var size in new[] { new Point(720, 1280), new Point(1920, 1080), new Point(320, 320), new Point(800, 600) })
        {
            var layout = new MobileControlLayout(1, -1, -1, 1);
            var viewport = new Rectangle(0, 0, size.X, size.Y);
            for (var index = 0; index < MobileShortcutBar.Count; index++)
            {
                var box = layout.ShortcutBounds(size.X, size.Y, index);
                Assert.True(viewport.Contains(box), "moved control outside screen");
                Assert.True(MobileShortcutBar.IsLeft(index) ? box.Right <= size.X / 2 : box.Left >= size.X / 2, "crossed group boundary");
                Assert.True(!box.Intersects(layout.StickBounds(size.X, size.Y, false)), "movement overlap");
                Assert.True(!box.Intersects(layout.StickBounds(size.X, size.Y, true)), "camera overlap");
                for (var other = 0; other < index; other++)
                {
                    Assert.True(!box.Intersects(layout.ShortcutBounds(size.X, size.Y, other)), "shortcut overlap");
                }
            }
        }
        var sticks = new MobileSticks();
        sticks.Configure(new MobileControlLayout(0.1f, -0.1f, 0, 0));
        sticks.SetEnabled(true);
        var potion = sticks.Layout.ShortcutBounds(1000, 1000, 0).Center;
        Assert.True(sticks.Consume(At(TouchPhase.Down, potion), 1000, 1000), "moved potion was not hit");
        Assert.True(sticks.TakeShortcuts() == MobileShortcutAction.Potion1, "moved potion sent wrong command");
        return Task.CompletedTask;
    }

    private static async Task SettingsAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), "etervale-mobile-settings-" + Guid.NewGuid().ToString("N"));
        try
        {
            var layout = new MobileControlLayout(0.1f, -0.2f, -0.1f, 0.3f);
            var settings = layout.Apply(new ClientSettings { SceneScalePercent = 75, PerformanceTelemetry = true });
            var store = new ClientSettingsStore(path, ConsoleClientLog.Instance);
            Assert.True(store.QueueSave(settings), "settings save rejected");
            await store.CompleteAsync();
            var reader = new ClientSettingsStore(path, ConsoleClientLog.Instance);
            try
            {
                Assert.True(reader.Load() == settings, "settings round trip lost mobile properties");
            }
            finally
            {
                await reader.CompleteAsync();
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static Task Graphics()
    {
        var initial = new ClientSettings { ServerAddress = "example.invalid", MusicEnabled = false, MobileLeftX = 0.3f, PerformanceTelemetry = true };
        var low = MobileGraphicsPolicy.Apply(initial, GraphicsQuality.Low);
        var medium = MobileGraphicsPolicy.Apply(low, GraphicsQuality.Medium);
        var high = MobileGraphicsPolicy.Apply(medium, GraphicsQuality.High);
        Assert.True(low.SceneScalePercent == 50 && low.MaxFps == 30 && !low.RealisticSky && !low.ShadowsEnabled, "low preset");
        Assert.True(medium.SceneScalePercent == 75 && medium.MaxFps == 60, "medium preset");
        Assert.True(high.SceneScalePercent == 100 && high.RealisticSky && high.ImageBasedLighting, "high preset");
        Assert.True(high.ServerAddress == initial.ServerAddress && !high.MusicEnabled && high.MobileLeftX == initial.MobileLeftX && high.PerformanceTelemetry,
            "mobile preset lost unrelated settings");
        Assert.True(initial.WithQuality(GraphicsQuality.Low).SceneScalePercent == 100, "desktop preset changed scale");
        return Task.CompletedTask;
    }

    private static Task Scaling()
    {
        Assert.True(SceneRenderScale.Dimension(1920, 50) == 960 && SceneRenderScale.Dimension(1080, 75) == 810, "wrong scaled dimensions");
        Assert.True(SceneRenderScale.Dimension(1, 25) == 1 && SceneRenderScale.Dimension(1920, 0) == 1920, "invalid dimension or scale");
        var initial = new ClientSettings();
        var scaled = initial with { SceneScalePercent = 75 };
        Assert.True(!scaled.HasSameRendering(initial) && scaled.HasSameDisplay(initial), "scale should be rendering only");
        var invalid = (initial with { SceneScalePercent = 60, MobileLeftX = float.NaN, MobileRightY = 3 }).Validate(ConsoleClientLog.Instance);
        Assert.True(invalid.SceneScalePercent == 100 && invalid.MobileLeftX == 0 && invalid.MobileRightY == 1, "invalid setting accepted");
        return Task.CompletedTask;
    }

    private static Task Buffer()
    {
        var buffer = new ClientPerformanceBuffer();
        var sample = default(ClientPerformanceSample);
        for (var i = 0; i < 15; i++)
        {
            Assert.True(buffer.TryPublish(sample with { Width = i }), "buffer full early");
        }
        Assert.True(!buffer.TryPublish(sample), "unbounded buffer");
        for (var i = 0; i < 15; i++)
        {
            Assert.True(buffer.TryRead(out var result) && result.Width == i, "sample order changed");
        }
        Assert.True(!buffer.TryRead(out _), "buffer not empty");
        for (var i = 0; i < 2048; i++)
        {
            buffer.TryPublish(sample);
            buffer.TryRead(out _);
        }
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 4096; i++)
        {
            buffer.TryPublish(sample);
            buffer.TryRead(out _);
        }
        Assert.True(GC.GetAllocatedBytesForCurrentThread() == before, "sample queue allocated");
        return Task.CompletedTask;
    }

    private static Task Timing()
    {
        var timing = new FrameTiming();
        var frequency = System.Diagnostics.Stopwatch.Frequency;
        var now = 10 * frequency;
        var ticks = frequency / 50;
        timing.RecordDraw(now - ticks, now);
        for (var i = 0; i < 50; i++)
        {
            now += ticks;
            timing.RecordDraw(now - ticks, now);
        }
        Assert.True(timing.TrySample(now, out var sample) && sample.FrameCount == 50 && Math.Abs(sample.FrameP50Ms - 20) < 0.01,
            "missing sample count or incorrect median");
        return Task.CompletedTask;
    }
}
