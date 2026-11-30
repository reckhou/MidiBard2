using System;
using System.Collections.Generic;

using Dalamud.Interface;

namespace MidiBard;

/// <summary>
/// Pages of one host window. Pages are registered as <see cref="WidgetEntry"/> (metadata + factory) and only
/// instantiated when first shown. Exactly one page is current; switching pages fires OnHide / OnShow.
/// </summary>
public sealed class WidgetManager
{
    private readonly List<WidgetEntry> _widgets = new();
    private WidgetEntry? _current;

    public IReadOnlyList<WidgetEntry> Widgets => _widgets;
    public WidgetEntry? Current => _current;
    public string? CurrentId => _current?.Id;

    public void Add(string id, string title, FontAwesomeIcon icon, Func<Widget> factory) =>
        _widgets.Add(new WidgetEntry(id, () => title, icon, factory));

    /// <summary>Use for localized titles, so a language change is picked up on the next frame.</summary>
    public void Add(string id, Func<string> title, FontAwesomeIcon icon, Func<Widget> factory) =>
        _widgets.Add(new WidgetEntry(id, title, icon, factory));

    public WidgetEntry? Find(string id)
    {
        foreach (var entry in _widgets)
        {
            if (entry.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
                return entry;
        }
        return null;
    }

    /// <summary>Makes the page current. Returns false if there is no such page.</summary>
    public bool Show(string id)
    {
        var entry = Find(id);
        if (entry == null)
            return false;

        if (_current == entry)
            return true;

        if (_current is { IsCreated: true })
            _current.Instance.Hide();

        _current = entry;
        entry.Instance.Show();
        return true;
    }

    /// <summary>Fires OnHide on the current page, e.g. when the host window closes. The next draw shows it again.</summary>
    public void HideCurrent()
    {
        if (_current is { IsCreated: true })
            _current.Instance.Hide();
    }

    /// <summary>Draws the current page, selecting the first one if none is current yet.</summary>
    public void DrawCurrent()
    {
        if (_current == null)
        {
            if (_widgets.Count == 0)
                return;
            Show(_widgets[0].Id);
        }

        // (re)show: after HideCurrent (host closed and reopened)
        _current!.Instance.Show();
        _current.Instance.DrawInternal();
    }
}
