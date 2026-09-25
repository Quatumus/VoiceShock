using System;
using System.Globalization;
using Avalonia.Data.Converters;

namespace VoiceShock.Converters;

/// <summary>
/// Converts a string to a bool by comparing it to the ConverterParameter.
/// Used to highlight the active navigation item:
/// Classes.active="{Binding CurrentPageName, Converter={StaticResource StringEquals}, ConverterParameter=Words}"
/// </summary>
public class StringEqualsConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is string valueString &&
               parameter is string parameterString &&
               string.Equals(valueString, parameterString, StringComparison.Ordinal);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}