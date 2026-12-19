using Avalonia;
using Avalonia.Controls;

namespace Quest.App;

/// <summary>Adds a story block's or chip's kind (Heading, Error, Direction...) as a style class, so styles can pick it up.</summary>
public sealed class KindClass : AvaloniaObject
{
    public static readonly AttachedProperty<object?> KindProperty =
        AvaloniaProperty.RegisterAttached<KindClass, Control, object?>("Kind");

    static KindClass()
    {
        KindProperty.Changed.AddClassHandler<Control>((control, e) =>
        {
            if (e.OldValue?.ToString() is { Length: > 0 } old)
            {
                control.Classes.Remove(old);
            }

            if (e.NewValue?.ToString() is { Length: > 0 } kind)
            {
                control.Classes.Add(kind);
            }
        });
    }

    public static object? GetKind(Control control) => control.GetValue(KindProperty);

    public static void SetKind(Control control, object? value) => control.SetValue(KindProperty, value);
}
