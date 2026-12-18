using Avalonia;
using Avalonia.Controls;

namespace Quest.Desktop;

/// <summary>Adds a story block's kind (Heading, Error...) as a style class, so styles can pick it up.</summary>
public sealed class KindClass : AvaloniaObject
{
    public static readonly AttachedProperty<string?> KindProperty =
        AvaloniaProperty.RegisterAttached<KindClass, Control, string?>("Kind");

    static KindClass()
    {
        KindProperty.Changed.AddClassHandler<Control>((control, e) =>
        {
            if (e.OldValue is string old)
            {
                control.Classes.Remove(old);
            }

            if (e.NewValue is string kind)
            {
                control.Classes.Add(kind);
            }
        });
    }

    public static string? GetKind(Control control) => control.GetValue(KindProperty);

    public static void SetKind(Control control, string? value) => control.SetValue(KindProperty, value);
}
