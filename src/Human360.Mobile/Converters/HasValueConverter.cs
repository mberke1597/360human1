using System.Globalization;

namespace Human360.Mobile.Converters;

/// <summary>True when the value is not null and, for strings, not empty. Drives IsVisible on messages.</summary>
public sealed class HasValueConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            null => false,
            string text => text.Length > 0,
            _ => true,
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
