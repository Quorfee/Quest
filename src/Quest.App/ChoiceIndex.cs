using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace Quest.App;

/// <summary>Turns a choice into its place in a drop-down whose items are in the same order, and back.</summary>
public sealed class ChoiceIndex : IValueConverter
{
    public static readonly ChoiceIndex Colours = new(typeof(ColourChoice));

    public static readonly ChoiceIndex Fonts = new(typeof(FontChoice));

    private readonly Type _choices;

    private ChoiceIndex(Type choices) => _choices = choices;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Enum ? System.Convert.ToInt32(value, CultureInfo.InvariantCulture) : -1;

    // A drop-down briefly has nothing selected while it's being set up; that isn't a choice.
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int index and >= 0 ? Enum.ToObject(_choices, index) : BindingOperations.DoNothing;
}
