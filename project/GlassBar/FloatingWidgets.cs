using System.Drawing;
using GlassBar.WidgetSdk;

namespace GlassBar;

internal sealed partial class Controller
{
    private readonly Dictionary<string, WidgetWindow> floating = [];
    private WidgetSlot? drag;
    private WidgetWindow? preview;
    private Point offset;
    private IGlassWidget? returning;
    internal bool MovingWidget => drag != null;

    internal bool Detached(string id) => floating.ContainsKey(id);

    internal IGlassWidget? TakeWidget(string id)
    {
        if (returning?.Id != id)
            return null;
        var item = returning;
        returning = null;
        return item;
    }

    internal void MoveWidget(WidgetSlot source, Point origin, Point cursor)
    {
        if (stopping || !Config.Enabled || (drag != null && drag != source))
            return;
        if (drag == null)
        {
            if (floating.TryGetValue(source.Item.Id, out preview))
                offset = preview.Offset(origin);
            else
            {
                preview = new WidgetWindow(this, source.Item, source.Instance);
                offset = new(-1, -1);
            }
            drag = source;
        }
        preview!.Move(cursor, offset);
    }

    internal void EndDrag(WidgetSlot source, bool cancel)
    {
        if (drag != source || preview == null)
            return;
        var window = preview;
        preview = null;
        drag = null;
        var id = source.Item.Id;
        bool existing = Detached(id);
        bool dock =
            !cancel
            && Desktop.GetCursorPos(out var cursor)
            && bars.Values.Any(b => b.OverDock(cursor));
        if (cancel || dock || stopping || !Config.Visible(id))
        {
            if (!existing)
                window.Release();
            else if (dock)
                DockWidget(id);
            else if (Config.Floating.TryGetValue(id, out var pos))
                window.Move(new(pos.X, pos.Y), Point.Empty);
            return;
        }
        if (!existing)
        {
            source.Yield();
            window.Adopt();
            floating[id] = window;
        }
        Config.Floating[id] = window.Position;
        Save();
    }

    internal void DockWidget(string id)
    {
        if (stopping || !floating.Remove(id, out var window))
            return;
        returning = window.Yield();
        window.Release();
        Config.Floating.Remove(id);
        Save();
        try
        {
            returning?.Dispose();
        }
        catch (Exception e)
        {
            Program.Log(e);
        }
        returning = null;
    }

    private void CloseWidgets()
    {
        if (drag != null)
            EndDrag(drag, true);
        foreach (var window in floating.Values)
            window.Release();
        floating.Clear();
    }

    private void RefreshWidgets()
    {
        if (drag != null && !Config.Visible(drag.Item.Id))
            EndDrag(drag, true);
        foreach (var id in floating.Keys.ToArray())
        {
            var window = floating[id];
            if (Config.Visible(id))
                window.Apply();
            else
            {
                floating.Remove(id);
                window.Release();
            }
        }
        RestoreWidgets();
    }

    private void RestoreWidgets()
    {
        if (!Config.Enabled || Displays.Count == 0)
            return;
        foreach (var item in Widgets.Items)
        {
            if (
                !Config.Visible(item.Id)
                || !Config.Floating.TryGetValue(item.Id, out var pos)
                || pos == null
            )
                continue;
            try
            {
                if (!floating.TryGetValue(item.Id, out var window))
                    floating[item.Id] = window = new WidgetWindow(this, item);
                else if (window.OnScreen(Displays))
                    continue;
                window.Move(new(pos.X, pos.Y), Point.Empty);
            }
            catch (Exception e)
            {
                if (floating.Remove(item.Id, out var broken))
                    broken.Release();
                Program.Log(e);
            }
        }
    }
}
