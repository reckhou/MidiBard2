namespace MidiBard;

/// <summary>
/// A page of UI content. Title and icon live on <see cref="WidgetEntry"/>, so listing widgets never instantiates them.
/// Dependencies are passed explicitly through the constructor by the factory that creates the widget.
/// </summary>
public abstract class Widget
{
    internal bool IsShown { get; private set; }

    internal void Show()
    {
        if (this.IsShown)
            return;

        this.IsShown = true;
        this.OnShow();
    }

    internal void Hide()
    {
        if (!this.IsShown)
            return;

        this.IsShown = false;
        this.OnHide();
    }

    internal void DrawInternal()
    {
        if (this.IsShown)
            this.Draw();
    }

    public abstract void Draw();

    /// <summary>Optional second line under the page title.</summary>
    public virtual string? Subtitle => null;

    public virtual void OnShow() { }
    public virtual void OnHide() { }
}
