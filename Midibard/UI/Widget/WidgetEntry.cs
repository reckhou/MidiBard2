using System;

using Dalamud.Interface;

namespace MidiBard;

/// <summary>
/// Page metadata plus a lazily created instance. Reading <see cref="Title"/> or <see cref="Icon"/> does not create the widget.
/// </summary>
public sealed class WidgetEntry
{
    private readonly Func<string> _title;
    private readonly Func<Widget> _factory;
    private Widget? _instance;

    public string Id { get; }
    public string Title => _title();
    public FontAwesomeIcon Icon { get; }

    public bool IsCreated => _instance != null;
    public Widget Instance => _instance ??= _factory();

    public WidgetEntry(string id, Func<string> title, FontAwesomeIcon icon, Func<Widget> factory)
    {
        Id = id;
        _title = title;
        Icon = icon;
        _factory = factory;
    }
}
