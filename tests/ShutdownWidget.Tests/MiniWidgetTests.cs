using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ShutdownWidget.Core;

namespace ShutdownWidget.Tests;

internal static class MiniWidgetTests
{
    public static IEnumerable<(string Name, Func<Task> Body)> All()
    {
        yield return ("34 MiniSceneRules maps idle and scheduling to the idle scene", Scene_IdleStates);
        yield return ("35 MiniSceneRules maps active countdown states to the active scene", Scene_ActiveStates);
        yield return ("36 MiniSceneRules tooltip reflects state and remaining time", Tooltip_Text);
        yield return ("37 MiniSceneRules progress fraction: 0 when idle, progress when running, 1 when finishing", Progress_Fraction);
        yield return ("38 WidgetPlacement mini window and expanded anchor round-trip exactly", Placement_RoundTrips);
        yield return ("39 WidgetPlacement default anchor and expanded clamp keep prior rules", Placement_ExpandedRules);
        yield return ("40 WidgetPlacement clamps the mini window inside the virtual screen", Placement_ClampsMini);
        yield return ("41 WidgetPlacement separates click from drag with a 4 DIP threshold", Placement_DragThreshold);
        yield return ("42 WidgetPlacement keeps the expanded card on screen when expanding from mini", Placement_ExpandedVisible);
    }

    private static Task Scene_IdleStates()
    {
        Check.Equal(MiniScene.Idle, MiniSceneRules.SceneFor(CountdownState.Idle), "Idle -> idle scene");
        Check.Equal(MiniScene.Idle, MiniSceneRules.SceneFor(CountdownState.Scheduling), "Scheduling -> idle scene");
        Check.False(MiniSceneRules.IsCountdownActive(CountdownState.Idle), "Idle is not active");
        Check.False(MiniSceneRules.IsCountdownActive(CountdownState.Scheduling), "Scheduling is not active");
        return Task.CompletedTask;
    }

    private static Task Scene_ActiveStates()
    {
        Check.Equal(MiniScene.Active, MiniSceneRules.SceneFor(CountdownState.Running), "Running -> active scene");
        Check.Equal(MiniScene.Active, MiniSceneRules.SceneFor(CountdownState.Cancelling), "Cancelling -> active scene");
        Check.Equal(MiniScene.Active, MiniSceneRules.SceneFor(CountdownState.Finishing), "Finishing -> active scene");
        Check.True(MiniSceneRules.IsCountdownActive(CountdownState.Running), "Running is active");
        Check.True(MiniSceneRules.IsCountdownActive(CountdownState.Cancelling), "Cancelling is active");
        Check.True(MiniSceneRules.IsCountdownActive(CountdownState.Finishing), "Finishing is active");
        return Task.CompletedTask;
    }

    private static Task Tooltip_Text()
    {
        Check.Equal("定时关机 · 待设定 · 点击展开", MiniSceneRules.Tooltip(CountdownState.Idle, TimeSpan.Zero), "Idle tooltip");
        Check.Equal("定时关机 · 正在设置计划 · 点击展开", MiniSceneRules.Tooltip(CountdownState.Scheduling, TimeSpan.Zero), "Scheduling tooltip");
        Check.Equal("定时关机 · 倒计时 00:01:57 · 点击展开", MiniSceneRules.Tooltip(CountdownState.Running, TimeSpan.FromSeconds(117)), "Running tooltip");
        Check.Equal("定时关机 · 倒计时 00:01:57 · 点击展开", MiniSceneRules.Tooltip(CountdownState.Running, TimeSpan.FromMilliseconds(116_001)), "Running tooltip rounds up");
        Check.Equal("定时关机 · 倒计时 00:00:09 · 点击展开", MiniSceneRules.Tooltip(CountdownState.Cancelling, TimeSpan.FromSeconds(9)), "Cancelling tooltip");
        Check.Equal("定时关机 · 正在关机 · 点击展开", MiniSceneRules.Tooltip(CountdownState.Finishing, TimeSpan.Zero), "Finishing tooltip");
        return Task.CompletedTask;
    }

    private static Task Progress_Fraction()
    {
        Check.Near(0.0, MiniSceneRules.ProgressFraction(CountdownState.Idle, 55), 1e-9, "Idle has no ring");
        Check.Near(0.0, MiniSceneRules.ProgressFraction(CountdownState.Scheduling, 55), 1e-9, "Scheduling has no ring");
        Check.Near(0.38, MiniSceneRules.ProgressFraction(CountdownState.Running, 38), 1e-9, "Running uses progress");
        Check.Near(0.0, MiniSceneRules.ProgressFraction(CountdownState.Running, -5), 1e-9, "Running progress clamps low");
        Check.Near(1.0, MiniSceneRules.ProgressFraction(CountdownState.Running, 130), 1e-9, "Running progress clamps high");
        Check.Near(0.624, MiniSceneRules.ProgressFraction(CountdownState.Cancelling, 62.4), 1e-9, "Cancelling uses progress");
        Check.Near(1.0, MiniSceneRules.ProgressFraction(CountdownState.Finishing, 12), 1e-9, "Finishing ring is full");
        return Task.CompletedTask;
    }

    private static Task Placement_RoundTrips()
    {
        foreach (var (left, top) in new[] { (1280.0, 26.666666666666664), (-200.5, 40.25), (340.0, 910.0), (0.0, 0.0) })
        {
            var mini = WidgetPlacement.MiniWindowFromAnchor(left, top);
            var back = WidgetPlacement.AnchorFromMiniWindow(mini.Left, mini.Top);
            Check.Near(left, back.Left, 1e-9, $"anchor left round-trip from {left},{top}");
            Check.Near(top, back.Top, 1e-9, $"anchor top round-trip from {left},{top}");
        }

        var miniPos = WidgetPlacement.MiniWindowFromAnchor(1280, 26.666666666666664);
        Check.Near(1294, miniPos.Left, 1e-9, "mini left");
        Check.Near(40.666666666666664, miniPos.Top, 1e-9, "mini top");
        return Task.CompletedTask;
    }

    private static Task Placement_ExpandedRules()
    {
        var def = WidgetPlacement.DefaultAnchor(1707, 0);
        Check.Near(1707 - 420 + 16, def.Left, 1e-9, "default left");
        Check.Near(-18, def.Top, 1e-9, "default top");

        var clampedLeft = WidgetPlacement.ClampExpanded(-500, 5000, 0, 0, 2560, 1600);
        Check.Near(-420 + 120, clampedLeft.Left, 1e-9, "expanded left kept 120 DIP visible");
        Check.Near(1600 - 120, clampedLeft.Top, 1e-9, "expanded top kept 120 DIP visible");

        var clampedTopLeft = WidgetPlacement.ClampExpanded(-500, -500, 0, 0, 2560, 1600);
        Check.Near(-300, clampedTopLeft.Left, 1e-9, "expanded left min");
        Check.Near(-30, clampedTopLeft.Top, 1e-9, "expanded title bar stays reachable");

        var inBounds = WidgetPlacement.ClampExpanded(1280, 26.666666666666664, 0, 0, 2560, 1600);
        Check.Near(1280, inBounds.Left, 1e-9, "in-bounds anchor left unchanged");
        Check.Near(26.666666666666664, inBounds.Top, 1e-9, "in-bounds anchor top unchanged");
        return Task.CompletedTask;
    }

    private static Task Placement_ClampsMini()
    {
        var right = WidgetPlacement.ClampMini(9999, 9999, 0, 0, 1920, 1080);
        Check.Near(1920 - WidgetPlacement.MiniWindowSize, right.Left, 1e-9, "mini clamped at right edge");
        Check.Near(1080 - WidgetPlacement.MiniWindowSize, right.Top, 1e-9, "mini clamped at bottom edge");

        var left = WidgetPlacement.ClampMini(-50, -80, 0, 0, 1920, 1080);
        Check.Near(0, left.Left, 1e-9, "mini clamped at left edge");
        Check.Near(0, left.Top, 1e-9, "mini clamped at top edge");

        var inside = WidgetPlacement.ClampMini(800, 300, 0, 0, 1920, 1080);
        Check.Near(800, inside.Left, 1e-9, "mini in-bounds left unchanged");
        Check.Near(300, inside.Top, 1e-9, "mini in-bounds top unchanged");

        var tiny = WidgetPlacement.ClampMini(50, 50, 0, 0, 80, 60);
        Check.Near(0, tiny.Left, 1e-9, "tiny screen left safe");
        Check.Near(0, tiny.Top, 1e-9, "tiny screen top safe");
        return Task.CompletedTask;
    }

    private static Task Placement_DragThreshold()
    {
        Check.False(WidgetPlacement.IsDrag(0, 0), "no movement is a click");
        Check.False(WidgetPlacement.IsDrag(3, 0), "3 DIP is still a click");
        Check.False(WidgetPlacement.IsDrag(2.8, 2.8), "3.96 DIP is still a click");
        Check.True(WidgetPlacement.IsDrag(4.0, 0), "4 DIP is a drag");
        Check.True(WidgetPlacement.IsDrag(-3, 3), "-3,+3 DIP exceeds threshold");
        Check.True(WidgetPlacement.IsDrag(0, -5), "vertical drag");
        return Task.CompletedTask;
    }

    private static Task Placement_ExpandedVisible()
    {
        var def = WidgetPlacement.ClampExpandedVisible(1303, -18, 0, 0, 1707, 1067);
        Check.Near(1303, def.Left, 1e-9, "default anchor stays unchanged");
        Check.Near(-18, def.Top, 1e-9, "default top stays unchanged");

        var bottomRight = WidgetPlacement.ClampExpandedVisible(1500, 900, 0, 0, 1707, 1067);
        Check.Near(1707 - 420 + 30, bottomRight.Left, 1e-9, "card right edge stays visible");
        Check.Near(1067 - 540 + 30, bottomRight.Top, 1e-9, "card bottom edge stays visible");

        var off = WidgetPlacement.ClampExpandedVisible(-500, -500, 0, 0, 1707, 1067);
        Check.Near(-30, off.Left, 1e-9, "card left edge stays visible");
        Check.Near(-30, off.Top, 1e-9, "card top edge stays visible");

        var tiny = WidgetPlacement.ClampExpandedVisible(50, 50, 0, 0, 300, 200);
        Check.Near(-30, tiny.Left, 1e-9, "tiny screen left safe");
        Check.Near(-30, tiny.Top, 1e-9, "tiny screen top safe");
        return Task.CompletedTask;
    }
}
